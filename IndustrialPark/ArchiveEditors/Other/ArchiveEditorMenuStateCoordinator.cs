using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

internal readonly record struct ArchiveEditorMenuStateInput(
    bool AutoLayers,
    int SelectedLayerIndex,
    int LayerCount,
    int SelectedItemCount,
    bool HasPositionableSelection,
    bool HasTextures,
    bool HasSounds,
    bool HasModels,
    GameVersion Game);

internal readonly record struct ArchiveEditorMenuState(
    bool CanImportAssetsToLayer,
    bool CanExportTextures,
    bool CanExportSounds,
    bool CanRemoveLayer,
    bool CanMoveLayerUp,
    bool CanMoveLayerDown,
    bool CanEditAsset,
    bool CanViewSelectedAsset,
    bool CanEditSingleAsset,
    bool CanBuildCollisionTree,
    bool CanUseColl36);

internal static class ArchiveEditorMenuStateCoordinator
{
    internal static ArchiveEditorMenuState ComputeMenuState(ArchiveEditorMenuStateInput input)
    {
        bool canImportAssetsToLayer = input.AutoLayers || input.SelectedLayerIndex != -1;
        bool canRemoveLayer = !input.AutoLayers && input.SelectedLayerIndex != -1;
        bool canMoveLayerUp = !input.AutoLayers && input.LayerCount > 1 && input.SelectedLayerIndex > 0;
        bool canMoveLayerDown = !input.AutoLayers && input.LayerCount > 1 && input.SelectedLayerIndex != -1 && input.SelectedLayerIndex < input.LayerCount - 1;
        bool canEditAsset = input.SelectedItemCount != 0;
        bool canEditSingleAsset = input.SelectedItemCount == 1;
        bool canUseColl36 = input.Game >= GameVersion.Incredibles;

        return new ArchiveEditorMenuState(
            CanImportAssetsToLayer: canImportAssetsToLayer,
            CanExportTextures: input.HasTextures,
            CanExportSounds: input.HasSounds,
            CanRemoveLayer: canRemoveLayer,
            CanMoveLayerUp: canMoveLayerUp,
            CanMoveLayerDown: canMoveLayerDown,
            CanEditAsset: canEditAsset,
            CanViewSelectedAsset: canEditAsset && input.HasPositionableSelection,
            CanEditSingleAsset: canEditSingleAsset,
            CanBuildCollisionTree: input.HasModels,
            CanUseColl36: canUseColl36);
    }

    internal static LayerType[] GetLayerTypesForGame(GameVersion game) =>
        game >= GameVersion.Incredibles
            ? Enum.GetValues<LayerType>()
            : Enum.GetValues<LayerType>().Where(lt => lt != LayerType.TextureStream).ToArray();

    internal static string GetAssetTypeWarning(GameVersion game, IEnumerable<AssetKind> types)
    {
        if (types == null)
            return null;

        var typeList = types.Distinct().ToList();
        if (typeList.Count == 0)
            return null;

        var unsupported = typeList.Where(type => AssetTypes.IsSupported(game, type) == false).OrderBy(type => type.ToString()).ToList();
        if (unsupported.Count == 0)
            return null;

        var gameName = game.IsIncrediblesOrTssm() ? "SpongeBob Movie or The Incredibles" : game.ToString();
        return $"The following asset types are not known to be supported by {gameName}:\n{string.Join(", ", unsupported)}";
    }

    internal static string ResolveRawAssetExportFileName(string assetName, string assetFileName)
    {
        if (!string.IsNullOrWhiteSpace(assetFileName) &&
            string.Equals(Path.GetExtension(assetFileName), ".anm", StringComparison.OrdinalIgnoreCase))
            return Path.GetFileName(assetFileName);

        return assetName;
    }

    internal static string ResolveRawSoundExportFileName(string assetName, Platform platform, GameVersion game)
    {
        string extension =
            (platform == Platform.GameCube && game < GameVersion.Incredibles) ? ".DSP" :
            (platform == Platform.Xbox) ? ".WAV" :
            (platform == Platform.PlayStation2) ? ".VAG" :
            "";

        return (extension.Length > 0 && assetName.Contains(extension, StringComparison.OrdinalIgnoreCase))
            ? assetName
            : assetName + extension;
    }

    internal static string FormatCopyAssetNames(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return $"\"{string.Join("\", \"", names)}\"";
    }

    internal static string FormatSelectionCountLabel(int selectedCount, int totalCount) =>
        $"{selectedCount}/{totalCount} assets selected";
}
