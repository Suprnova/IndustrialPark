using IndustrialPark;
using IndustrialPark.Archives;
using System.Collections.Generic;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class ToolbarAndKeybindCoordinatorTests
{
    [Fact]
    public void TryToggleToolbarAssetType_AddsRemovesAndEnforcesMaxLimit()
    {
        var current = new List<AssetKind> { AssetType.Trigger, AssetType.Volume };

        Assert.True(ToolbarStateCoordinator.TryToggleToolbarAssetType(current, AssetType.MovePoint, true, out var added));
        Assert.Equal([AssetType.Trigger, AssetType.Volume, AssetType.MovePoint], added);

        Assert.True(ToolbarStateCoordinator.TryToggleToolbarAssetType(added, AssetType.Volume, false, out var removed));
        Assert.Equal([AssetType.Trigger, AssetType.MovePoint], removed);

        var full = new List<AssetKind>();
        for (int i = 0; i < ToolbarStateCoordinator.MaxToolbarAssetTypes; i++)
            full.Add((AssetType)i);

        Assert.False(ToolbarStateCoordinator.TryToggleToolbarAssetType(full, AssetType.Trigger, true, out var rejected));
        Assert.Null(rejected);
    }

    [Fact]
    public void FormatAssetTypeCountLabel_AndVisibilityTooltip_ReturnExpectedStrings()
    {
        Assert.Equal("3 of 10 selected", ToolbarStateCoordinator.FormatAssetTypeCountLabel(3));
        Assert.Contains("untick one to add another", ToolbarStateCoordinator.FormatAssetTypeCountLabel(10));
        Assert.Equal("Show Trigger", ToolbarStateCoordinator.FormatVisibilityButtonTooltip("Trigger", isHidden: true));
        Assert.Equal("Hide Trigger", ToolbarStateCoordinator.FormatVisibilityButtonTooltip("Trigger", isHidden: false));
    }

    [Fact]
    public void ResolveLayerDropdownState_AndArchiveUpdateKind_ComputeExpectedTransitions()
    {
        var noArchive = ToolbarStateCoordinator.ResolveLayerDropdownState(hasArchive: false, autoLayers: false);
        Assert.False(noArchive.Enabled);
        Assert.Equal("No active archive", noArchive.ToolTipText);

        var autoLayers = ToolbarStateCoordinator.ResolveLayerDropdownState(hasArchive: true, autoLayers: true);
        Assert.False(autoLayers.Enabled);
        Assert.Equal("This archive has no layers", autoLayers.ToolTipText);

        var activeLayers = ToolbarStateCoordinator.ResolveLayerDropdownState(hasArchive: true, autoLayers: false);
        Assert.True(activeLayers.Enabled);

        Assert.Equal(ToolbarArchiveUpdateKind.RefreshArchives, ToolbarStateCoordinator.DetermineArchiveUpdateKind(true, false));
        Assert.Equal(ToolbarArchiveUpdateKind.RefreshLayers, ToolbarStateCoordinator.DetermineArchiveUpdateKind(true, true));
        Assert.Equal(ToolbarArchiveUpdateKind.RefreshArchives, ToolbarStateCoordinator.DetermineArchiveUpdateKind(false, true));
        Assert.Equal(ToolbarArchiveUpdateKind.None, ToolbarStateCoordinator.DetermineArchiveUpdateKind(false, false));

        Assert.Equal("hb01.hip", ToolbarStateCoordinator.ResolveArchiveDisplayName(System.IO.Path.Combine("levels", "hb01.hip"), "fallback"));
        Assert.Equal("fallback", ToolbarStateCoordinator.ResolveArchiveDisplayName("", "fallback"));
    }

    [Theory]
    [InlineData(Keys.Z, Keys.Control, GlobalShortcutAction.Undo)]
    [InlineData(Keys.Y, Keys.Control, GlobalShortcutAction.Redo)]
    [InlineData(Keys.Z, Keys.Control | Keys.Shift, GlobalShortcutAction.Redo)]
    [InlineData(Keys.S, Keys.Control | Keys.Shift, GlobalShortcutAction.SaveAllOpenHips)]
    [InlineData(Keys.S, Keys.Control, GlobalShortcutAction.None)]
    public void ClassifyGlobalShortcut_MapsControlShortcuts(Keys keyCode, Keys modifiers, GlobalShortcutAction expected)
    {
        Assert.Equal(expected, MainFormKeybindPresets.ClassifyGlobalShortcut(keyCode, modifiers));
    }

    [Fact]
    public void ResolveCtrlNumberArchiveIndices_FiltersByArchiveCountAndRequiresCtrl()
    {
        var withoutCtrl = new HashSet<Keys> { Keys.D1, Keys.D2 };
        Assert.Empty(MainFormKeybindPresets.ResolveCtrlNumberArchiveIndices(withoutCtrl, 5));

        var withCtrl = new HashSet<Keys> { Keys.ControlKey, Keys.D1, Keys.D3, Keys.D9 };
        var indices = MainFormKeybindPresets.ResolveCtrlNumberArchiveIndices(withCtrl, 4);
        Assert.Contains(0, indices);
        Assert.Contains(2, indices);
        Assert.DoesNotContain(8, indices);
    }

    [Fact]
    public void ComputeCameraKeyboardStep_ComputesTranslationAndRotationDeltas()
    {
        var moveKeys = new HashSet<Keys> { Keys.W, Keys.A, Keys.E };
        var moveStep = MainFormKeybindPresets.ComputeCameraKeyboardStep(moveKeys, 2.0f);
        Assert.Equal(new CameraKeyboardStep(0f, 0f, 0f, 2.0f, 2.0f, 2.0f), moveStep);

        var rotKeys = new HashSet<Keys> { Keys.ControlKey, Keys.D, Keys.W, Keys.Q };
        var rotStep = MainFormKeybindPresets.ComputeCameraKeyboardStep(rotKeys, 1.5f);
        Assert.Equal(new CameraKeyboardStep(1.5f, -1.5f, 1.5f, 0f, 0f, 0f), rotStep);
    }

    [Fact]
    public void PresetFactories_ReturnNonEmptyModernAndClassicBindings()
    {
        Assert.NotEmpty(MainFormKeybindPresets.PresetBindings);
        Assert.NotEmpty(MainFormKeybindPresets.CreateModernBindings());
        Assert.NotEmpty(MainFormKeybindPresets.CreateClassicBindings());
    }
}
