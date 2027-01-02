using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading;
using IndustrialPark.Other;

namespace IndustrialPark.Archives;

public sealed class TexturePngBatchExporter
{
    public static TexturePngBatchExporter Default { get; } = new TexturePngBatchExporter(TextureBitmapDecoder.Default);

    private readonly record struct TextureLookupKey(string Name, uint Rw3Id, uint PlainId);

    private readonly TextureBitmapDecoder decoder;

    public TexturePngBatchExporter(TextureBitmapDecoder decoder)
    {
        this.decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
    }

    public TexturePngExportSnapshot CapturePngExportSnapshot(IEnumerable<AssetRWTX> assets)
    {
        var entries = new List<TexturePngExportEntry>();
        var warnings = new List<string>();

        if (assets != null)
        {
            foreach (var asset in assets)
            {
                if (asset == null)
                    continue;

                try
                {
                    var cloned = TextureNativeCloner.Clone(asset.Native, baseMipOnly: true);
                    entries.Add(new TexturePngExportEntry(asset.assetName, cloned));
                }
                catch (Exception ex)
                {
                    warnings.Add($"Unable to export texture {asset.assetName}: {ex.Message}");
                }
            }
        }

        return new TexturePngExportSnapshot(entries, warnings);
    }

    public TexturePngExportSnapshot CapturePngExportSnapshot(
        IEnumerable<Archive> archives,
        IEnumerable<string> textureNames)
    {
        var entries = new List<TexturePngExportEntry>();
        var warnings = new List<string>();

        if (archives == null || textureNames == null)
            return new TexturePngExportSnapshot(entries, warnings);

        TextureLookupKey[] keys = PrecomputeTextureLookupKeys(textureNames);
        if (keys.Length == 0)
            return new TexturePngExportSnapshot(entries, warnings);

        bool[] resolved = new bool[keys.Length];
        int remaining = keys.Length;

        foreach (var archive in archives)
        {
            if (archive == null)
                continue;

            for (int i = 0; i < keys.Length; i++)
            {
                if (resolved[i])
                    continue;

                TextureLookupKey key = keys[i];
                AssetRWTX rwtx;
                if (archive.TryGetAsset(key.Rw3Id, out Asset asset) && asset is AssetRWTX rwtx1)
                    rwtx = rwtx1;
                else if (archive.TryGetAsset(key.PlainId, out asset) && asset is AssetRWTX rwtx2)
                    rwtx = rwtx2;
                else
                    continue;

                try
                {
                    var cloned = TextureNativeCloner.Clone(rwtx.Native, baseMipOnly: true);
                    entries.Add(new TexturePngExportEntry(key.Name, cloned));
                    resolved[i] = true;
                    if (--remaining == 0)
                        break;
                }
                catch (Exception ex)
                {
                    warnings.Add($"Unable to export texture {key.Name}: {ex.Message}");
                }
            }

            if (remaining == 0)
                break;
        }

        return new TexturePngExportSnapshot(entries, warnings);
    }

    public TexturePngReferenceSnapshot CapturePngReferenceSnapshot(IEnumerable<AssetRWTX> assets)
    {
        var entries = new List<TexturePngReferenceEntry>();

        if (assets != null)
        {
            foreach (var asset in assets)
            {
                if (asset == null)
                    continue;

                try
                {
                    entries.Add(new TexturePngReferenceEntry(asset.assetName, asset.Native));
                }
                catch (Exception ex)
                {
                    entries.Add(new TexturePngReferenceEntry(asset.assetName, null, ex.Message));
                }
            }
        }

        return new TexturePngReferenceSnapshot(entries);
    }

    public TexturePngExportSnapshot CapturePngExportSnapshot(
        TexturePngReferenceSnapshot referenceSnapshot,
        CancellationToken cancellationToken = default)
    {
        var entries = new List<TexturePngExportEntry>();
        var warnings = new List<string>();

        if (referenceSnapshot == null || referenceSnapshot.Count == 0)
            return new TexturePngExportSnapshot(entries, warnings);

        foreach (var entry in referenceSnapshot.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (entry.CaptureError != null)
            {
                warnings.Add($"Unable to export texture {entry.AssetName}: {entry.CaptureError}");
                continue;
            }

            try
            {
                var cloned = TextureNativeCloner.Clone(entry.Native, baseMipOnly: true);
                entries.Add(new TexturePngExportEntry(entry.AssetName, cloned));
            }
            catch (Exception ex)
            {
                warnings.Add($"Unable to export texture {entry.AssetName}: {ex.Message}");
            }
        }

        return new TexturePngExportSnapshot(entries, warnings);
    }

    public TextureArchiveReferenceSnapshot CaptureArchiveTextureReferences(IEnumerable<Archive> archives)
    {
        var archiveMaps = new List<IReadOnlyDictionary<uint, TextureArchiveReferenceEntry>>();

        if (archives != null)
        {
            foreach (var archive in archives)
            {
                if (archive == null)
                    continue;

                var map = new Dictionary<uint, TextureArchiveReferenceEntry>();
                foreach (var asset in archive.Assets)
                {
                    if (asset is AssetRWTX rwtx)
                    {
                        try
                        {
                            map.TryAdd(rwtx.assetID, new TextureArchiveReferenceEntry(rwtx.Native));
                        }
                        catch (Exception ex)
                        {
                            map.TryAdd(rwtx.assetID, new TextureArchiveReferenceEntry(null, ex.Message));
                        }
                    }
                }

                if (map.Count > 0)
                    archiveMaps.Add(map);
            }
        }

        return new TextureArchiveReferenceSnapshot(archiveMaps);
    }

    public TexturePngExportSnapshot CapturePngExportSnapshot(
        TextureArchiveReferenceSnapshot archiveTextures,
        IEnumerable<string> textureNames,
        CancellationToken cancellationToken = default)
    {
        var entries = new List<TexturePngExportEntry>();
        var warnings = new List<string>();

        if (archiveTextures == null || archiveTextures.Count == 0 || textureNames == null)
            return new TexturePngExportSnapshot(entries, warnings);

        TextureLookupKey[] keys = PrecomputeTextureLookupKeys(textureNames);
        if (keys.Length == 0)
            return new TexturePngExportSnapshot(entries, warnings);

        bool[] resolved = new bool[keys.Length];
        int remaining = keys.Length;

        foreach (var archiveMap in archiveTextures.ArchiveMaps)
        {
            cancellationToken.ThrowIfCancellationRequested();

            for (int i = 0; i < keys.Length; i++)
            {
                if (resolved[i])
                    continue;

                cancellationToken.ThrowIfCancellationRequested();

                TextureLookupKey key = keys[i];
                if (!archiveMap.TryGetValue(key.Rw3Id, out TextureArchiveReferenceEntry entry) &&
                    !archiveMap.TryGetValue(key.PlainId, out entry))
                    continue;

                if (entry.CaptureError != null)
                {
                    warnings.Add($"Unable to export texture {key.Name}: {entry.CaptureError}");
                    continue;
                }

                try
                {
                    var cloned = TextureNativeCloner.Clone(entry.Native, baseMipOnly: true);
                    entries.Add(new TexturePngExportEntry(key.Name, cloned));
                    resolved[i] = true;
                    if (--remaining == 0)
                        break;
                }
                catch (Exception ex)
                {
                    warnings.Add($"Unable to export texture {key.Name}: {ex.Message}");
                }
            }

            if (remaining == 0)
                break;
        }

        return new TexturePngExportSnapshot(entries, warnings);
    }

    public IReadOnlyList<string> ExportTexturesAsPng(
        TexturePngReferenceSnapshot referenceSnapshot,
        string folder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(referenceSnapshot);
        TexturePngExportSnapshot snapshot = CapturePngExportSnapshot(referenceSnapshot, cancellationToken);
        ExportTexturesAsPng(snapshot, folder, progress, cancellationToken);
        return snapshot.Warnings;
    }

    public void ExportTexturesAsPng(
        TexturePngExportSnapshot snapshot,
        string folder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var textures = snapshot.Entries.Select(entry => new NamedTexture(entry.Name, entry.Native)).ToList();
        ExportTexturesAsPngCore(textures, folder, progress, cancellationToken);
    }

    public void ExportTexturesAsPng(
        IEnumerable<AssetRWTX> assets,
        string folder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        ExportTexturesAsPngCore(
            assets.Select(asset => new NamedTexture(asset.assetName, asset.Native)).ToList(),
            folder,
            progress,
            cancellationToken);

    public void ExportTexturesAsPng(
        IEnumerable<Archive> archives,
        string[] textureNames,
        string folder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        var textures = new List<NamedTexture>();
        foreach (var archive in archives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var texture in TextureBitmapDecoder.FindTextures(archive, textureNames))
                textures.Add(texture);
        }
        ExportTexturesAsPngCore(textures, folder, progress, cancellationToken);
    }

    private void ExportTexturesAsPngCore(
        IEnumerable<NamedTexture> textures,
        string folder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        var textureList = textures as IList<NamedTexture> ?? textures.ToList();
        int total = textureList.Count;
        int completed = 0;

        var names = new HashSet<string>();
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fallback = new List<NamedTexture>();
        foreach (var texture in textureList)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!names.Add(texture.Name))
            {
                completed++;
                progress?.Report(OperationProgress.Create(completed, total, texture.Name));
                continue;
            }
            var decoded = decoder.DecodeNative(texture.Native, false);
            if (decoded.HasValue)
            {
                SavePng(texture.Name, decoded.Value, folder, usedFileNames);
                completed++;
                progress?.Report(OperationProgress.Create(completed, total, texture.Name));
            }
            else
            {
                fallback.Add(texture);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (fallback.Count > 0)
        {
            decoder.DecodeFallback(fallback, false, (name, texture) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                SavePng(name, texture, folder, usedFileNames);
                completed++;
                progress?.Report(OperationProgress.Create(completed, total, name));
            });
        }
    }

    private static void SavePng(string name, DecodedTexture texture, string folder, ISet<string> usedFileNames = null)
    {
        using var bitmap = TextureBitmapDecoder.CreateBitmap(texture);
        string destinationPath = usedFileNames != null
            ? ExportPathSanitizer.CombineSafeUniquePath(folder, name, usedFileNames, ".png")
            : ExportPathSanitizer.CombineSafePath(folder, name, ".png");
        bitmap.Save(destinationPath, ImageFormat.Png);
    }

    private static TextureLookupKey[] PrecomputeTextureLookupKeys(IEnumerable<string> textureNames)
    {
        var seen = new HashSet<string>();
        var keys = new List<TextureLookupKey>();
        foreach (string name in textureNames)
        {
            if (name == null || !seen.Add(name))
                continue;

            keys.Add(new TextureLookupKey(name, new AssetID(name + ".RW3"), new AssetID(name)));
        }

        return keys.ToArray();
    }
}
