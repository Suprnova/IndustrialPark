using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using IndustrialPark.Other;

namespace IndustrialPark.AssetEditors;

public readonly record struct JspInfoGenerationInput(
    AssetJSP_INFO TargetAsset,
    GameVersion Game,
    Platform Platform,
    IReadOnlyList<byte[]> JspData);

public readonly record struct CutsceneExportInput(
    AssetCSN TargetAsset,
    string AssetName,
    Endianness Endianness,
    CutsceneExtractionSnapshot Snapshot);

public static class AssetTransferPreparationService
{
    public static bool TryPrepareJspInfoGeneration(
        Func<AssetJSP_INFO> getCurrentAsset,
        Func<GameVersion> getGame,
        Func<Platform> getPlatform,
        Func<IEnumerable<Asset>> getArchiveAssets,
        out JspInfoGenerationInput input,
        out Exception error)
    {
        ArgumentNullException.ThrowIfNull(getCurrentAsset);
        ArgumentNullException.ThrowIfNull(getGame);
        ArgumentNullException.ThrowIfNull(getPlatform);
        ArgumentNullException.ThrowIfNull(getArchiveAssets);

        try
        {
            var currentAsset = getCurrentAsset() ?? throw new InvalidOperationException("Current asset is not a JSPInfo asset.");
            var game = getGame();
            var platform = getPlatform();
            var jspIds = currentAsset.JSP_AssetIDs;
            var archiveAssets = getArchiveAssets() ?? Array.Empty<Asset>();
            var jspData = jspIds == null
                ? Array.Empty<byte[]>()
                : archiveAssets
                    .OfType<AssetJSP>()
                    .Where(a => jspIds.Contains(a.assetID))
                    .Select(a => a.Data?.ToArray())
                    .ToArray();

            input = new JspInfoGenerationInput(currentAsset, game, platform, jspData);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            input = default;
            error = ex;
            return false;
        }
    }

    public static bool TryPrepareCutsceneExport(
        Func<AssetCSN> getCurrentAsset,
        Func<Platform?> getPlatform,
        out CutsceneExportInput input,
        out Exception error)
    {
        ArgumentNullException.ThrowIfNull(getCurrentAsset);
        ArgumentNullException.ThrowIfNull(getPlatform);

        try
        {
            var currentAsset = getCurrentAsset() ?? throw new InvalidOperationException("Current asset is not a cutscene asset.");
            var platform = getPlatform() ?? throw new InvalidOperationException("Archive platform is not available.");
            var endianness = platform.Endianness();
            var snapshot = currentAsset.CaptureExtractionSnapshot(endianness);

            input = new CutsceneExportInput(currentAsset, currentAsset.assetName ?? string.Empty, endianness, snapshot);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            input = default;
            error = ex;
            return false;
        }
    }
}
