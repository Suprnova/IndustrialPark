using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Models;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace IndustrialPark;

public sealed record SceneExportResult(
    string[] TextureNames,
    IReadOnlyList<string> FailedAssets,
    IReadOnlyList<string> SkippedAssets,
    IReadOnlyList<string> Warnings);

public sealed record SceneExportModelPayload(
    byte[] Data,
    string[] TextureNames);

public sealed record SceneExportItem(
    string AssetName,
    string DisplayName,
    SceneExportModelPayload Payload,
    Matrix World)
{
    public byte[] Data => Payload.Data;
    public string[] TextureNames => Payload.TextureNames;
}

public sealed class SceneExportSnapshot
{
    public SceneExportSnapshot(
        IReadOnlyList<SceneExportItem> items,
        IReadOnlyList<string> failedAssets,
        IReadOnlyList<string> skippedAssets,
        IReadOnlyList<string> warnings)
    {
        Items = items ?? [];
        FailedAssets = failedAssets ?? [];
        SkippedAssets = skippedAssets ?? [];
        Warnings = warnings ?? [];
    }

    public IReadOnlyList<SceneExportItem> Items { get; }
    public IReadOnlyList<string> FailedAssets { get; }
    public IReadOnlyList<string> SkippedAssets { get; }
    public IReadOnlyList<string> Warnings { get; }
}

internal static class SceneExportService
{
    public static bool TryResolveExportableModel(
        AssetRenderer owner,
        ConcurrentDictionary<uint, IModelResourceAdapter> modelAdapters,
        IAssetRenderAdapter renderAdapter,
        out AssetMODL modl,
        out string assetName,
        out Matrix world,
        out string skippedAssetName)
    {
        modl = null;
        assetName = null;
        world = Matrix.Identity;
        skippedAssetName = null;

        if (renderAdapter == null || !renderAdapter.TryGetExportableModel(owner, out uint modelAssetId, out assetName, out world))
            return false;

        string fallbackName = !string.IsNullOrEmpty(assetName)
            ? assetName
            : GetAdapterDisplayName(renderAdapter);

        if (!modelAdapters.TryGetValue(modelAssetId, out var modelAdapter))
        {
            skippedAssetName = fallbackName;
            return false;
        }

        modl = modelAdapter.ResolveExportableModl(owner);
        if (modl == null)
        {
            skippedAssetName = fallbackName;
            return false;
        }

        return true;
    }

    public static string GetAdapterDisplayName(IAssetRenderAdapter adapter) =>
        adapter?.TargetAsset switch
        {
            AssetHost host => !string.IsNullOrEmpty(host.AssetName) ? host.AssetName : host.AssetID.ToString("X8"),
            Asset asset => !string.IsNullOrEmpty(asset.assetName) ? asset.assetName : asset.ToString(),
            _ => adapter != null ? adapter.AssetID.ToString("X8") : string.Empty
        };

    public static SceneExportSnapshot CaptureSceneExportSnapshot(
        AssetRenderer owner,
        ConcurrentDictionary<uint, IModelResourceAdapter> modelAdapters)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(modelAdapters);

        List<SceneExportItem> items = new List<SceneExportItem>();
        List<string> failedAssets = new List<string>();
        List<string> skippedAssets = new List<string>();
        List<string> warnings = new List<string>();
        Dictionary<uint, SceneExportModelPayload> modelPayloads = new Dictionary<uint, SceneExportModelPayload>();

        bool previousTreatStuffAsByteArray = ReadFileMethods.treatStuffAsByteArray;
        try
        {
            var jspAdapters = owner.GetJspRenderAdaptersSnapshot();
            var adapters = owner.GetRenderAdaptersSnapshot();

            foreach (var jspAdapter in jspAdapters)
            {
                var v = jspAdapter?.JspAsset;
                if (v == null)
                    continue;

                string displayName = v.ToString();
                try
                {
                    string[] jspTextures = v.Textures;
                    string[] textures = jspTextures != null ? jspTextures.ToArray() : [];
                    byte[] dataCopy = v.Data != null
                        ? v.Data.ToArray()
                        : throw new InvalidDataException("JSP asset data is null.");
                    items.Add(new SceneExportItem(v.assetName, displayName, new SceneExportModelPayload(dataCopy, textures), Matrix.Identity));
                }
                catch (Exception e)
                {
                    failedAssets.Add(displayName);
                    warnings.Add($"Unable to export asset {displayName}: {e.Message}");
                }
            }

            foreach (var adapter in adapters)
            {
                string displayName = GetAdapterDisplayName(adapter);
                try
                {
                    if (!TryResolveExportableModel(owner, modelAdapters, adapter, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName))
                    {
                        if (skippedAssetName != null)
                            skippedAssets.Add(skippedAssetName);
                        continue;
                    }

                    if (!modelPayloads.TryGetValue(modl.assetID, out SceneExportModelPayload payload))
                    {
                        string[] modlTextures = modl.Textures;
                        string[] textures = modlTextures != null ? modlTextures.ToArray() : [];
                        byte[] dataCopy = modl.Data != null
                            ? modl.Data.ToArray()
                            : throw new InvalidDataException("Model asset data is null.");
                        payload = new SceneExportModelPayload(dataCopy, textures);
                        modelPayloads[modl.assetID] = payload;
                    }

                    items.Add(new SceneExportItem(assetName, displayName, payload, world));
                }
                catch (Exception e)
                {
                    failedAssets.Add(displayName);
                    warnings.Add($"Unable to export asset {displayName}: {e.Message}");
                }
            }
        }
        finally
        {
            ReadFileMethods.treatStuffAsByteArray = previousTreatStuffAsByteArray;
        }

        return new SceneExportSnapshot(items, failedAssets, skippedAssets, warnings);
    }

    public static SceneExportResult ExportScene(
        AssetRenderer owner,
        ConcurrentDictionary<uint, IModelResourceAdapter> modelAdapters,
        string folderName,
        ExportFormatDescription format,
        string textureExtension,
        IProgress<IndustrialPark.Async.OperationProgress> progress,
        CancellationToken cancellationToken)
    {
        SceneExportSnapshot snapshot = CaptureSceneExportSnapshot(owner, modelAdapters);
        return ExportScene(snapshot, folderName, format, textureExtension, progress, cancellationToken);
    }

    public static SceneExportResult ExportScene(
        SceneExportSnapshot snapshot,
        string folderName,
        ExportFormatDescription format,
        string textureExtension,
        IProgress<IndustrialPark.Async.OperationProgress> progress,
        CancellationToken cancellationToken,
        Action<string, RWSection[], Matrix> exportModel = null,
        Func<byte[], RWSection[]> readRenderWareFile = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        List<string> textureNamesList = new List<string>();
        HashSet<string> seenTextureNames = new HashSet<string>();
        Dictionary<SceneExportModelPayload, RWSection[]> parsedSectionsCache =
            new Dictionary<SceneExportModelPayload, RWSection[]>(ReferenceEqualityComparer.Instance);
        List<string> failedAssets = new List<string>(snapshot.FailedAssets);
        List<string> skippedAssets = new List<string>(snapshot.SkippedAssets);
        List<string> warnings = new List<string>(snapshot.Warnings);

        Func<byte[], RWSection[]> parseRenderWareFile = readRenderWareFile
            ?? (data => RenderWareModelSectionUtility.ReadSections(data, out RWVersion _, treatStuffAsByteArray: false));
        using AssimpContext assimpContext = exportModel == null && snapshot.Items.Count > 0
            ? new AssimpContext()
            : null;

        int total = snapshot.Items.Count;
        int completed = 0;
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in snapshot.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string progressLabel = !string.IsNullOrEmpty(item.AssetName) ? item.AssetName : item.DisplayName;
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, progressLabel));
            try
            {
                foreach (string textureName in item.TextureNames)
                {
                    if (seenTextureNames.Add(textureName))
                        textureNamesList.Add(textureName);
                }

                if (!parsedSectionsCache.TryGetValue(item.Payload, out RWSection[] sections))
                {
                    sections = parseRenderWareFile(item.Payload.Data);
                    parsedSectionsCache[item.Payload] = sections;
                }

                string extension = format != null && !string.IsNullOrWhiteSpace(format.FileExtension)
                    ? "." + format.FileExtension.TrimStart('.')
                    : null;
                string filePath = ExportPathSanitizer.CombineSafeUniquePath(
                    folderName,
                    item.AssetName,
                    usedFileNames,
                    extension);

                if (exportModel != null)
                {
                    exportModel(filePath, sections, item.World);
                }
                else
                {
                    Assimp_IO.ExportAssimp(
                        assimpContext,
                        filePath,
                        sections, true, format, textureExtension, item.World);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                failedAssets.Add(item.DisplayName);
                warnings.Add($"Unable to export asset {item.DisplayName}: {e.Message}");
            }

            completed++;
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, progressLabel));
        }

        if (skippedAssets.Count > 0)
            warnings.Add("Unable to export the following assets due to missing models:\n" + string.Join("\n", skippedAssets));

        return new SceneExportResult(textureNamesList.ToArray(), failedAssets, skippedAssets, warnings);
    }

    public static IEnumerable<AssetJSP> GetSelectedJSPs(AssetRenderer owner)
    {
        foreach (var jspAdapter in owner.GetJspRenderAdaptersSnapshot())
        {
            var jsp = jspAdapter?.JspAsset;
            if (jsp != null && jsp.isSelected)
                yield return jsp;
        }
    }
}
