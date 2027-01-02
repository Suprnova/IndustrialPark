using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using IndustrialPark.MainWindow;

namespace IndustrialPark.ArchiveEditors;

/// <summary>
/// This class provides a repository of asset names, which can be used to look up the name of an asset given its ID, application-wide.
/// </summary>
public class NameRepository
{
    private const int IoBufferSize = 16384;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializer Serializer = JsonSerializer.CreateDefault();

    private sealed record ArchiveSubscriptionHandlers(
        Action<AssetHost> HostAdded,
        AssetRepository.HostRemovedHandler HostRemoved);

    private readonly Dictionary<uint, string> nameDictionary;
    private readonly object saveLock = new();
    private readonly object subscriptionLock = new();
    private readonly Dictionary<Archive, ArchiveSubscriptionHandlers> archiveSubscriptions =
        new(ReferenceEqualityComparer.Instance);

    public bool Persistent { get; set; } = true;

    public NameRepository()
    {
        nameDictionary = new Dictionary<uint, string>();
    }

    public void Add(uint assetID, string name)
    {
        lock (nameDictionary)
            nameDictionary[assetID] = name;
    }

    public void Remove(uint assetID)
    {
        lock (nameDictionary)
            nameDictionary.Remove(assetID);
    }

    public string Get(uint assetID)
    {
        lock (nameDictionary)
            return nameDictionary.TryGetValue(assetID, out string value) ? value : $"0x{assetID:X8}";
    }

    public void Clear()
    {
        lock (nameDictionary)
            nameDictionary.Clear();
    }

    public bool AssetExists(uint assetID)
    {
        foreach (ArchiveEditor archiveEditor in Program.ArchiveEditors)
            if (archiveEditor.archive?.ContainsAsset(assetID) ?? false)
                return true;

        lock (nameDictionary)
            return nameDictionary.ContainsKey(assetID);
    }

    public void RegisterSubscriptions(Archive archive)
    {
        if (archive == null)
            return;

        Action<AssetHost> hostAddedHandler;
        AssetRepository.HostRemovedHandler hostRemovedHandler;
        lock (subscriptionLock)
        {
            if (archiveSubscriptions.ContainsKey(archive))
                return;

            hostAddedHandler = host =>
            {
                Add(host.AssetID, host.AssetName);
                if (host.Game >= GameVersion.Incredibles && AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(host, out var alias))
                    Add(new AssetID(alias), alias);
            };

            hostRemovedHandler = (host, isDisposing) =>
            {
                if (Persistent && isDisposing)
                    return;
                Remove(host.AssetID);
                if (AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(host, out var alias))
                    Remove(new AssetID(alias));
            };

            archiveSubscriptions[archive] = new ArchiveSubscriptionHandlers(hostAddedHandler, hostRemovedHandler);
        }

        archive.Subscriber.SubscribeToHostAdded(hostAddedHandler);
        archive.Subscriber.SubscribeToHostRemoved(hostRemovedHandler);
    }

    public void UnregisterSubscriptions(Archive archive)
    {
        if (archive == null)
            return;

        ArchiveSubscriptionHandlers handlers;
        lock (subscriptionLock)
        {
            if (!archiveSubscriptions.Remove(archive, out handlers))
                return;
        }

        archive.Subscriber.UnsubscribeFromHostAdded(handlers.HostAdded);
        archive.Subscriber.UnsubscribeFromHostRemoved(handlers.HostRemoved);
    }

    internal int RegisteredArchiveCount
    {
        get
        {
            lock (subscriptionLock)
                return archiveSubscriptions.Count;
        }
    }

    internal bool IsArchiveRegistered(Archive archive)
    {
        if (archive == null)
            return false;

        lock (subscriptionLock)
            return archiveSubscriptions.ContainsKey(archive);
    }

    public static string PathToNameRepository => Path.Combine(MainForm.PathToUserFolder, "name_repository.json");

    public void Save() => Save(PathToNameRepository);

    internal void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        Dictionary<uint, string> snapshot;
        lock (nameDictionary)
            snapshot = new Dictionary<uint, string>(nameDictionary);

        string directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string tempPath = Path.Combine(
            string.IsNullOrEmpty(directory) ? "." : directory,
            $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var streamWriter = new StreamWriter(tempPath, append: false, Utf8NoBom, IoBufferSize))
            using (var jsonWriter = new JsonTextWriter(streamWriter) { Formatting = Formatting.Indented })
            {
                Serializer.Serialize(jsonWriter, snapshot);
                jsonWriter.Flush();
                streamWriter.Flush();
            }

            lock (saveLock)
                File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
            }
            throw;
        }
    }

    public void Load() => Load(PathToNameRepository);

    internal void Load(string path, Action<string> logError = null)
    {
        if (!Persistent || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            Dictionary<uint, string> deserialized;
            using (var streamReader = new StreamReader(path, Utf8NoBom, detectEncodingFromByteOrderMarks: true, IoBufferSize))
            using (var jsonReader = new JsonTextReader(streamReader))
                deserialized = Serializer.Deserialize<Dictionary<uint, string>>(jsonReader);

            if (deserialized != null)
                lock (nameDictionary)
                    foreach (var kvp in deserialized.TakeLast(10000))
                        nameDictionary[kvp.Key] = kvp.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Action<string> logger = logError ?? (static message => Trace.WriteLine(message));
            logger($"Failed to load name repository from \"{path}\": {ex.Message}");
        }
    }

    public void Reset() => Reset(Program.ArchiveEditors.SelectMany(ae => ae.archive?.Hosts ?? []));

    internal void Reset(IEnumerable<AssetHost> hosts)
    {
        if (hosts == null)
        {
            Clear();
            return;
        }

        var entries = hosts.TryGetNonEnumeratedCount(out int count)
            ? new List<(uint AssetId, string Name)>(count)
            : new List<(uint AssetId, string Name)>();

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            entries.Add((host.AssetID, host.AssetName));
            if (host.Game >= GameVersion.Incredibles && AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(host, out var alias))
                entries.Add((new AssetID(alias), alias));
        }

        lock (nameDictionary)
        {
            nameDictionary.Clear();
            nameDictionary.EnsureCapacity(entries.Count);
            foreach (var (assetId, name) in entries)
                nameDictionary[assetId] = name;
        }
    }
}
