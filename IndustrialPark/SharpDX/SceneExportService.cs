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

    public static SceneExportResult ExportScene(
        AssetRenderer owner,
        ConcurrentDictionary<uint, IModelResourceAdapter> modelAdapters,
        string folderName,
        ExportFormatDescription format,
        string textureExtension,
        IProgress<IndustrialPark.Async.OperationProgress> progress,
        CancellationToken cancellationToken)
    {
        List<string> textureNamesList = new List<string>();
        List<string> failedAssets = new List<string>();
        List<string> skippedAssets = new List<string>();
        List<string> warnings = new List<string>();

        var jsps = owner.GetRenderableJSPsSnapshot().ToList();
        var adapters = owner.GetRenderAdaptersSnapshot().ToList();
        int total = jsps.Count + adapters.Count;
        int completed = 0;

        foreach (var v in jsps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, v.assetName));
            try
            {
                textureNamesList.AddRange(v.Textures);
                Assimp_IO.ExportAssimp(
                    Path.Combine(folderName, v.assetName + "." + format.FileExtension),
                    ReadFileMethods.ReadRenderWareFile(v.Data), true, format, textureExtension, Matrix.Identity);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                failedAssets.Add(v.ToString());
                warnings.Add($"Unable to export asset {v}: {e.Message}");
            }

            completed++;
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, v.assetName));
        }

        foreach (var adapter in adapters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string displayName = GetAdapterDisplayName(adapter);
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, displayName));
            try
            {
                if (!TryResolveExportableModel(owner, modelAdapters, adapter, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName))
                {
                    if (skippedAssetName != null)
                        skippedAssets.Add(skippedAssetName);
                    completed++;
                    progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, displayName));
                    continue;
                }

                textureNamesList.AddRange(modl.Textures);

                Assimp_IO.ExportAssimp(
                    Path.Combine(folderName, assetName + "." + format.FileExtension),
                    ReadFileMethods.ReadRenderWareFile(modl.Data), true, format, textureExtension, world);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                failedAssets.Add(displayName);
                warnings.Add($"Unable to export asset {displayName}: {e.Message}");
            }

            completed++;
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, displayName));
        }

        if (skippedAssets.Count > 0)
            warnings.Add("Unable to export the following assets due to missing models:\n" + string.Join("\n", skippedAssets));

        return new SceneExportResult(textureNamesList.ToArray(), failedAssets, skippedAssets, warnings);
    }

    public static IEnumerable<AssetJSP> GetSelectedJSPs(AssetRenderer owner)
    {
        foreach (var jsp in owner.GetRenderableJSPsSnapshot())
            if (jsp.isSelected)
                yield return jsp;
    }
}
