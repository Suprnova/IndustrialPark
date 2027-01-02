using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors.Other;

internal readonly record struct ArchiveEditorMenuStateInput(
    bool AutoLayers,
    int SelectedLayerIndex,
    int LayerCount,
    int SelectedItemCount,
    bool HasPositionableSelection,
    bool HasTextures,
    bool HasSounds,
    bool HasModels,
    GameVersion Game,
    bool HasArchive = true,
    bool LegacySave = false);

internal readonly record struct ArchiveEditorMenuState(
    bool HasArchive,
    bool CanCreateNewArchive,
    bool CanOpenArchive,
    bool CanCloseArchive,
    bool AutoLayersEnabled,
    bool CanRenameLayer,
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
    internal static ArchiveEditorMenuState EmptyMenuState { get; } = new(
        HasArchive: false,
        CanCreateNewArchive: true,
        CanOpenArchive: true,
        CanCloseArchive: true,
        AutoLayersEnabled: false,
        CanRenameLayer: false,
        CanImportAssetsToLayer: false,
        CanExportTextures: false,
        CanExportSounds: false,
        CanRemoveLayer: false,
        CanMoveLayerUp: false,
        CanMoveLayerDown: false,
        CanEditAsset: false,
        CanViewSelectedAsset: false,
        CanEditSingleAsset: false,
        CanBuildCollisionTree: false,
        CanUseColl36: false);

    internal static ArchiveEditorMenuState ComputeEmptyMenuState() => EmptyMenuState;

    internal static ArchiveEditorMenuState ComputeMenuState(ArchiveEditorMenuStateInput? input)
    {
        if (!input.HasValue || !input.Value.HasArchive)
            return EmptyMenuState;

        var value = input.Value;
        bool autoLayersEnabled = !value.LegacySave;
        bool canRenameLayer = !value.LegacySave && !value.AutoLayers && value.SelectedLayerIndex != -1;
        bool canImportAssetsToLayer = value.AutoLayers || value.SelectedLayerIndex != -1;
        bool canRemoveLayer = !value.AutoLayers && value.SelectedLayerIndex != -1;
        bool canMoveLayerUp = !value.AutoLayers && value.LayerCount > 1 && value.SelectedLayerIndex > 0;
        bool canMoveLayerDown = !value.AutoLayers && value.LayerCount > 1 && value.SelectedLayerIndex != -1 && value.SelectedLayerIndex < value.LayerCount - 1;
        bool canEditAsset = value.SelectedItemCount != 0;
        bool canEditSingleAsset = value.SelectedItemCount == 1;
        bool canUseColl36 = value.Game >= GameVersion.Incredibles;

        return new ArchiveEditorMenuState(
            HasArchive: true,
            CanCreateNewArchive: true,
            CanOpenArchive: true,
            CanCloseArchive: true,
            AutoLayersEnabled: autoLayersEnabled,
            CanRenameLayer: canRenameLayer,
            CanImportAssetsToLayer: canImportAssetsToLayer,
            CanExportTextures: value.HasTextures,
            CanExportSounds: value.HasSounds,
            CanRemoveLayer: canRemoveLayer,
            CanMoveLayerUp: canMoveLayerUp,
            CanMoveLayerDown: canMoveLayerDown,
            CanEditAsset: canEditAsset,
            CanViewSelectedAsset: canEditAsset && value.HasPositionableSelection,
            CanEditSingleAsset: canEditSingleAsset,
            CanBuildCollisionTree: value.HasModels,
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
            return ExportPathSanitizer.SanitizeFileName(Path.GetFileName(assetFileName));

        return ExportPathSanitizer.SanitizeFileName(assetName);
    }

    internal static string ResolveRawSoundExportFileName(string assetName, Platform platform, GameVersion game)
    {
        string extension =
            (platform == Platform.GameCube && game < GameVersion.Incredibles) ? ".DSP" :
            (platform == Platform.Xbox) ? ".WAV" :
            (platform == Platform.PlayStation2) ? ".VAG" :
            "";

        if (extension.Length > 0 &&
            !string.IsNullOrEmpty(assetName) &&
            assetName.Contains(extension, StringComparison.OrdinalIgnoreCase))
        {
            return ExportPathSanitizer.SanitizeFileName(assetName);
        }

        return ExportPathSanitizer.SanitizeFileNameWithExtension(assetName, extension);
    }

    internal static string FormatCopyAssetNames(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return $"\"{string.Join("\", \"", names)}\"";
    }

    internal static string FormatSelectionCountLabel(int selectedCount, int totalCount) =>
        $"{selectedCount}/{totalCount} assets selected";
}
