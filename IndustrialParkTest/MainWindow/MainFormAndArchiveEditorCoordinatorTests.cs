using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class MainFormAndArchiveEditorCoordinatorTests
{
    [Fact]
    public void BuildTitleBarText_FormatsEmptySavedDirtyAndDebugStates()
    {
        Assert.Equal("Industrial Park v1.0",
            MainFormWorkspaceCoordinator.BuildTitleBarText([], "v1.0", isDebug: false));

        Assert.Equal("[hb01.hip, hb01.hop*] - Industrial Park v1.0 (Debug)",
            MainFormWorkspaceCoordinator.BuildTitleBarText(
                [new ArchiveTitleEntry("hb01.hip", false), new ArchiveTitleEntry("hb01.hop", true)],
                "v1.0",
                isDebug: true));
    }

    [Theory]
    [InlineData("hb01", true)]
    [InlineData("jf01", true)]
    [InlineData("boot", false)]
    [InlineData("font", false)]
    [InlineData("plat", false)]
    [InlineData("hb1", false)]
    [InlineData(null, false)]
    public void IsLaunchableStageLevelName_FiltersNonStageArchives(string levelName, bool expected)
    {
        Assert.Equal(expected, MainFormWorkspaceCoordinator.IsLaunchableStageLevelName(levelName));
    }

    [Fact]
    public void TemplateIndexCycling_WrapsAroundBounds()
    {
        Assert.Equal(-1, MainFormWorkspaceCoordinator.GetPreviousTemplateIndex(0, 0));
        Assert.Equal(-1, MainFormWorkspaceCoordinator.GetNextTemplateIndex(0, 0));

        Assert.Equal(2, MainFormWorkspaceCoordinator.GetPreviousTemplateIndex(0, 3));
        Assert.Equal(1, MainFormWorkspaceCoordinator.GetPreviousTemplateIndex(2, 3));

        Assert.Equal(1, MainFormWorkspaceCoordinator.GetNextTemplateIndex(0, 3));
        Assert.Equal(0, MainFormWorkspaceCoordinator.GetNextTemplateIndex(2, 3));
    }

    [Fact]
    public void UpdateRecentArchivePaths_DeduplicatesAndTrimsOldestEntries()
    {
        var updated = MainFormWorkspaceCoordinator.UpdateRecentArchivePaths(["a.hip", "b.hip"], "b.hip", maxCount: 2);
        Assert.Equal(["a.hip", "b.hip"], updated);

        var trimmed = MainFormWorkspaceCoordinator.UpdateRecentArchivePaths(["a.hip", "b.hip"], "c.hip", maxCount: 2);
        Assert.Equal(["b.hip", "c.hip"], trimmed);
    }

    [Fact]
    public void ArchiveEditorMenuStateCoordinator_ComputeMenuState_EvaluatesLayerAndSelectionRules()
    {
        var manualMiddleLayer = ArchiveEditorMenuStateCoordinator.ComputeMenuState(new ArchiveEditorMenuStateInput(
            AutoLayers: false,
            SelectedLayerIndex: 1,
            LayerCount: 3,
            SelectedItemCount: 1,
            HasPositionableSelection: true,
            HasTextures: true,
            HasSounds: false,
            HasModels: true,
            Game: GameVersion.Incredibles));

        Assert.True(manualMiddleLayer.AutoLayersEnabled);
        Assert.True(manualMiddleLayer.CanRenameLayer);
        Assert.True(manualMiddleLayer.CanImportAssetsToLayer);
        Assert.True(manualMiddleLayer.CanRemoveLayer);
        Assert.True(manualMiddleLayer.CanMoveLayerUp);
        Assert.True(manualMiddleLayer.CanMoveLayerDown);
        Assert.True(manualMiddleLayer.CanEditAsset);
        Assert.True(manualMiddleLayer.CanViewSelectedAsset);
        Assert.True(manualMiddleLayer.CanEditSingleAsset);
        Assert.True(manualMiddleLayer.CanExportTextures);
        Assert.False(manualMiddleLayer.CanExportSounds);
        Assert.True(manualMiddleLayer.CanBuildCollisionTree);
        Assert.True(manualMiddleLayer.CanUseColl36);

        var autoLayersMultiSelect = ArchiveEditorMenuStateCoordinator.ComputeMenuState(new ArchiveEditorMenuStateInput(
            AutoLayers: true,
            SelectedLayerIndex: -1,
            LayerCount: 1,
            SelectedItemCount: 2,
            HasPositionableSelection: false,
            HasTextures: false,
            HasSounds: true,
            HasModels: false,
            Game: GameVersion.BFBB));

        Assert.True(autoLayersMultiSelect.AutoLayersEnabled);
        Assert.False(autoLayersMultiSelect.CanRenameLayer);
        Assert.True(autoLayersMultiSelect.CanImportAssetsToLayer);
        Assert.False(autoLayersMultiSelect.CanRemoveLayer);
        Assert.False(autoLayersMultiSelect.CanMoveLayerUp);
        Assert.False(autoLayersMultiSelect.CanMoveLayerDown);
        Assert.True(autoLayersMultiSelect.CanEditAsset);
        Assert.False(autoLayersMultiSelect.CanViewSelectedAsset);
        Assert.False(autoLayersMultiSelect.CanEditSingleAsset);
        Assert.False(autoLayersMultiSelect.CanUseColl36);
    }

    [Theory]
    [InlineData(false, false, 0, true, true)]
    [InlineData(false, false, -1, true, false)]
    [InlineData(false, true, 0, true, false)]
    [InlineData(false, true, -1, true, false)]
    [InlineData(true, false, 0, false, false)]
    [InlineData(true, false, -1, false, false)]
    [InlineData(true, true, 0, false, false)]
    [InlineData(true, true, -1, false, false)]
    public void ArchiveEditorMenuStateCoordinator_ComputeMenuState_EvaluatesLegacySaveAndRenameLayerRules(
        bool legacySave,
        bool autoLayers,
        int selectedLayerIndex,
        bool expectedAutoLayersEnabled,
        bool expectedCanRenameLayer)
    {
        var state = ArchiveEditorMenuStateCoordinator.ComputeMenuState(new ArchiveEditorMenuStateInput(
            AutoLayers: autoLayers,
            SelectedLayerIndex: selectedLayerIndex,
            LayerCount: 2,
            SelectedItemCount: 0,
            HasPositionableSelection: false,
            HasTextures: false,
            HasSounds: false,
            HasModels: false,
            Game: GameVersion.BFBB,
            HasArchive: true,
            LegacySave: legacySave));

        Assert.Equal(expectedAutoLayersEnabled, state.AutoLayersEnabled);
        Assert.Equal(expectedCanRenameLayer, state.CanRenameLayer);
    }

    [Fact]
    public void ArchiveEditorMenuStateCoordinator_FormatsExportNamesAndLabels()
    {
        Assert.Equal("walk.anm", ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName("WALK", System.IO.Path.Combine("anm", "walk.anm")));
        Assert.Equal("HERO_MODL", ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName("HERO_MODL", System.IO.Path.Combine("models", "hero.dff")));

        Assert.Equal("sfx.DSP", ArchiveEditorMenuStateCoordinator.ResolveRawSoundExportFileName("sfx", Platform.GameCube, GameVersion.BFBB));
        Assert.Equal("sfx.dsp", ArchiveEditorMenuStateCoordinator.ResolveRawSoundExportFileName("sfx.dsp", Platform.GameCube, GameVersion.BFBB));
        Assert.Equal("sfx.WAV", ArchiveEditorMenuStateCoordinator.ResolveRawSoundExportFileName("sfx", Platform.Xbox, GameVersion.BFBB));
        Assert.Equal("sfx.VAG", ArchiveEditorMenuStateCoordinator.ResolveRawSoundExportFileName("sfx", Platform.PlayStation2, GameVersion.BFBB));

        Assert.Equal("\"A\", \"B\"", ArchiveEditorMenuStateCoordinator.FormatCopyAssetNames(["A", "B"]));
        Assert.Equal("3/10 assets selected", ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(3, 10));

        Assert.DoesNotContain(LayerType.TextureStream, ArchiveEditorMenuStateCoordinator.GetLayerTypesForGame(GameVersion.BFBB));
        Assert.Contains(LayerType.TextureStream, ArchiveEditorMenuStateCoordinator.GetLayerTypesForGame(GameVersion.Incredibles));
    }
}
