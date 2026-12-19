using IndustrialPark.Archives;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace IndustrialPark.SaveFile;

internal readonly record struct ReportAssetEntry(
    uint AssetID,
    AssetKind AssetKind,
    string AssetName,
    bool HasBaseAsset,
    ushort BaseFlags,
    bool StateIsPersistent,
    bool IsPersistent);

internal sealed class ReportArchiveDescriptor
{
    internal ReportArchiveDescriptor(
        string filePath,
        string levelName,
        GameVersion game,
        Platform platform,
        ReportAssetEntry[] assets)
    {
        FilePath = filePath;
        LevelName = levelName;
        Game = game;
        Platform = platform;
        Assets = assets;
    }

    internal string FilePath { get; }
    internal string LevelName { get; }
    internal GameVersion Game { get; }
    internal Platform Platform { get; }
    internal ReportAssetEntry[] Assets { get; }
}

internal static class ReportArchiveCache
{
    internal const int MaxCacheEntries = 64;
    private const long MaxRacyHashBytes = 256 * 1024;
    private static readonly long RacyWindowTicks = TimeSpan.TicksPerSecond;

    private readonly record struct FileStamp(long Length, long LastWriteTimeUtcTicks);

    private sealed class CacheEntry
    {
        private long lastAccessed;

        internal CacheEntry(FileStamp stamp, bool hasContentHash, ulong contentHash, ReportArchiveDescriptor descriptor, long sequence)
        {
            Stamp = stamp;
            HasContentHash = hasContentHash;
            ContentHash = contentHash;
            Descriptor = descriptor;
            lastAccessed = sequence;
        }

        internal FileStamp Stamp { get; }
        internal bool HasContentHash { get; }
        internal ulong ContentHash { get; }
        internal ReportArchiveDescriptor Descriptor { get; }
        internal long LastAccessed => Volatile.Read(ref lastAccessed);

        internal void Touch(long sequence) => Volatile.Write(ref lastAccessed, sequence);
    }

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly ConcurrentDictionary<string, CacheEntry> Cache = new(PathComparer);
    private static readonly object EvictionLock = new();
    private static long accessClock;
    private static long openCount;

    internal static long OpenCount => Interlocked.Read(ref openCount);
    internal static int Count => Cache.Count;

    internal static void Clear()
    {
        Cache.Clear();
        Interlocked.Exchange(ref openCount, 0);
        Interlocked.Exchange(ref accessClock, 0);
    }

    internal static void ResetOpenCount() => Interlocked.Exchange(ref openCount, 0);

    internal static ReportArchiveDescriptor GetOrLoad(string path, Func<string, ReportArchiveDescriptor> loader)
    {
        string normalizedPath = Path.GetFullPath(path);
        var fileInfo = new FileInfo(normalizedPath);
        if (!fileInfo.Exists)
        {
            Cache.TryRemove(normalizedPath, out _);
            throw new FileNotFoundException("A game archive required for room reporting was not found.", path);
        }

        var stamp = new FileStamp(fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks);
        if (Cache.TryGetValue(normalizedPath, out var cached) && cached.Stamp == stamp)
        {
            if (!cached.HasContentHash || TryComputeContentHash(normalizedPath, out ulong currentHash) && currentHash == cached.ContentHash)
            {
                cached.Touch(Interlocked.Increment(ref accessClock));
                return cached.Descriptor;
            }
        }

        // Remove any stale entry before opening so failures never leave stale metadata cached.
        Cache.TryRemove(normalizedPath, out _);

        ulong contentHash = 0;
        bool hasContentHash = IsRacyStamp(stamp) && TryComputeContentHash(normalizedPath, out contentHash);

        Interlocked.Increment(ref openCount);
        var descriptor = loader(path);

        var entry = new CacheEntry(stamp, hasContentHash, contentHash, descriptor, Interlocked.Increment(ref accessClock));
        Store(normalizedPath, entry);
        return descriptor;
    }

    private static bool IsRacyStamp(FileStamp stamp) =>
        stamp.Length <= MaxRacyHashBytes &&
        Math.Abs(DateTime.UtcNow.Ticks - stamp.LastWriteTimeUtcTicks) < RacyWindowTicks;

    private static bool TryComputeContentHash(string normalizedPath, out ulong hash)
    {
        try
        {
            using var handle = File.OpenHandle(normalizedPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> buffer = stackalloc byte[4096];
            ulong h = 14695981039346656037UL;
            long offset = 0;
            int read;
            while ((read = RandomAccess.Read(handle, buffer, offset)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    h ^= buffer[i];
                    h *= 1099511628211UL;
                }
                offset += read;
            }
            hash = h;
            return true;
        }
        catch (FileNotFoundException)
        {
            hash = 0;
            return false;
        }
    }

    private static void Store(string normalizedPath, CacheEntry entry)
    {
        Cache[normalizedPath] = entry;
        if (Cache.Count <= MaxCacheEntries)
            return;

        lock (EvictionLock)
        {
            while (Cache.Count > MaxCacheEntries)
            {
                string oldestKey = null;
                long oldestAccess = long.MaxValue;
                foreach (KeyValuePair<string, CacheEntry> pair in Cache)
                {
                    if (PathComparer.Equals(pair.Key, normalizedPath))
                        continue;

                    long lastAccessed = pair.Value.LastAccessed;
                    if (lastAccessed < oldestAccess)
                    {
                        oldestAccess = lastAccessed;
                        oldestKey = pair.Key;
                    }
                }

                if (oldestKey == null)
                    break;

                Cache.TryRemove(oldestKey, out _);
            }
        }
    }
}
