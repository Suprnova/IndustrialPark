using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveEditorEmptyStateTests
{
    [Fact]
    public void ArchiveEditorMenuStateCoordinator_EmptyArchiveState_DisablesArchiveCommandsAndKeepsFileActionsEnabled()
    {
        var emptyFromMethod = ArchiveEditorMenuStateCoordinator.ComputeEmptyMenuState();
        var emptyFromNull = ArchiveEditorMenuStateCoordinator.ComputeMenuState(null);
        var emptyFromFlag = ArchiveEditorMenuStateCoordinator.ComputeMenuState(new ArchiveEditorMenuStateInput(
            AutoLayers: false,
            SelectedLayerIndex: 1,
            LayerCount: 3,
            SelectedItemCount: 1,
            HasPositionableSelection: true,
            HasTextures: true,
            HasSounds: true,
            HasModels: true,
            Game: GameVersion.Incredibles,
            HasArchive: false));

        foreach (var state in new[] { emptyFromMethod, emptyFromNull, emptyFromFlag })
        {
            Assert.False(state.HasArchive);
            Assert.True(state.CanCreateNewArchive);
            Assert.True(state.CanOpenArchive);
            Assert.True(state.CanCloseArchive);

            Assert.False(state.AutoLayersEnabled);
            Assert.False(state.CanRenameLayer);
            Assert.False(state.CanImportAssetsToLayer);
            Assert.False(state.CanExportTextures);
            Assert.False(state.CanExportSounds);
            Assert.False(state.CanRemoveLayer);
            Assert.False(state.CanMoveLayerUp);
            Assert.False(state.CanMoveLayerDown);
            Assert.False(state.CanEditAsset);
            Assert.False(state.CanViewSelectedAsset);
            Assert.False(state.CanEditSingleAsset);
            Assert.False(state.CanBuildCollisionTree);
            Assert.False(state.CanUseColl36);
        }
    }

    [Fact]
    public void ArchiveEditorMenuStateCoordinator_LoadedArchiveState_EnablesExpectedCommands()
    {
        var loaded = ArchiveEditorMenuStateCoordinator.ComputeMenuState(new ArchiveEditorMenuStateInput(
            AutoLayers: false,
            SelectedLayerIndex: 1,
            LayerCount: 3,
            SelectedItemCount: 1,
            HasPositionableSelection: true,
            HasTextures: true,
            HasSounds: true,
            HasModels: true,
            Game: GameVersion.Incredibles,
            HasArchive: true));

        Assert.True(loaded.HasArchive);
        Assert.True(loaded.CanCreateNewArchive);
        Assert.True(loaded.CanOpenArchive);
        Assert.True(loaded.CanCloseArchive);

        Assert.True(loaded.AutoLayersEnabled);
        Assert.True(loaded.CanRenameLayer);
        Assert.True(loaded.CanImportAssetsToLayer);
        Assert.True(loaded.CanExportTextures);
        Assert.True(loaded.CanExportSounds);
        Assert.True(loaded.CanRemoveLayer);
        Assert.True(loaded.CanMoveLayerUp);
        Assert.True(loaded.CanMoveLayerDown);
        Assert.True(loaded.CanEditAsset);
        Assert.True(loaded.CanViewSelectedAsset);
        Assert.True(loaded.CanEditSingleAsset);
        Assert.True(loaded.CanBuildCollisionTree);
        Assert.True(loaded.CanUseColl36);
    }

    [Fact]
    public void ArchiveEditorEmptyStateCoordinator_ResetToEmptyState_ClearsControlsInsideUiMutationAndResetsMetadata()
    {
        var events = new List<string>();
        bool inUiMutation = false;
        string selectionLabel = null;
        string title = "hb01.hip";
        string mainFormToolStripName = "hb01.hip";
        bool unsavedChanges = true;
        string fileSizeStatus = "1.2 MB";

        bool executed = ArchiveEditorEmptyStateCoordinator.ResetToEmptyState(new ArchiveEditorEmptyStateResetContext
        {
            IsUiDisposed = false,
            CancelPendingSelectionUpdate = () =>
            {
                Assert.False(inUiMutation);
                events.Add("CancelPendingSelectionUpdate");
            },
            RunInUiMutation = action =>
            {
                events.Add("BeginUiMutation");
                inUiMutation = true;
                try
                {
                    action();
                }
                finally
                {
                    inUiMutation = false;
                    events.Add("EndUiMutation");
                }
            },
            ClearAssetList = () =>
            {
                Assert.True(inUiMutation);
                events.Add("ClearAssetList");
            },
            ClearLayerControls = () =>
            {
                Assert.True(inUiMutation);
                events.Add("ClearLayerControls");
            },
            ClearAssetTypeFilter = () =>
            {
                Assert.True(inUiMutation);
                events.Add("ClearAssetTypeFilter");
            },
            ClearSelection = () =>
            {
                Assert.True(inUiMutation);
                events.Add("ClearSelection");
            },
            ClearSearchState = () =>
            {
                Assert.True(inUiMutation);
                events.Add("ClearSearchState");
            },
            SetSelectionCountStatus = label =>
            {
                Assert.True(inUiMutation);
                selectionLabel = label;
                events.Add("SetSelectionCountStatus");
            },
            ClearTargetFocus = () =>
            {
                Assert.False(inUiMutation);
                events.Add("ClearTargetFocus");
            },
            DisableMenuItems = () =>
            {
                Assert.False(inUiMutation);
                events.Add("DisableMenuItems");
            },
            MetadataReset = new ArchiveEditorMetadataResetContext
            {
                IsUiDisposed = false,
                SetTitle = value =>
                {
                    Assert.False(inUiMutation);
                    title = value;
                    events.Add("SetTitle");
                },
                SetMainFormToolStripItemName = value =>
                {
                    mainFormToolStripName = value;
                    events.Add("SetMainFormToolStripItemName");
                },
                SetUnsavedChanges = value =>
                {
                    unsavedChanges = value;
                    events.Add("SetUnsavedChanges");
                },
                UpdateFilePathStatus = () => events.Add("UpdateFilePathStatus"),
                SetFileSizeStatus = value =>
                {
                    fileSizeStatus = value;
                    events.Add("SetFileSizeStatus");
                },
                RefreshToolbarState = () => events.Add("RefreshToolbarState"),
                RefreshVisibilityButtons = () => events.Add("RefreshVisibilityButtons")
            }
        });

        Assert.True(executed);
        Assert.Equal("0/0 assets selected", selectionLabel);
        Assert.Equal(ArchiveEditorEmptyStateCoordinator.DefaultEditorTitle, title);
        Assert.Equal(ArchiveEditorEmptyStateCoordinator.DefaultEditorTitle, mainFormToolStripName);
        Assert.False(unsavedChanges);
        Assert.Equal(string.Empty, fileSizeStatus);

        Assert.Equal(
            [
                "CancelPendingSelectionUpdate",
                "BeginUiMutation",
                "ClearAssetList",
                "ClearLayerControls",
                "ClearAssetTypeFilter",
                "ClearSelection",
                "ClearSearchState",
                "SetSelectionCountStatus",
                "EndUiMutation",
                "ClearTargetFocus",
                "DisableMenuItems",
                "SetTitle",
                "SetMainFormToolStripItemName",
                "SetUnsavedChanges",
                "UpdateFilePathStatus",
                "SetFileSizeStatus",
                "RefreshToolbarState",
                "RefreshVisibilityButtons"
            ],
            events);
    }

    [Fact]
    public void ArchiveEditorEmptyStateCoordinator_ResetToEmptyState_SkipsCallbacksWhenDisposed()
    {
        int callbackCount = 0;

        bool executed = ArchiveEditorEmptyStateCoordinator.ResetToEmptyState(new ArchiveEditorEmptyStateResetContext
        {
            IsUiDisposed = true,
            CancelPendingSelectionUpdate = () => callbackCount++,
            RunInUiMutation = action =>
            {
                callbackCount++;
                action();
            },
            ClearAssetList = () => callbackCount++,
            ClearLayerControls = () => callbackCount++,
            ClearAssetTypeFilter = () => callbackCount++,
            ClearSelection = () => callbackCount++,
            ClearSearchState = () => callbackCount++,
            SetSelectionCountStatus = _ => callbackCount++,
            ClearTargetFocus = () => callbackCount++,
            DisableMenuItems = () => callbackCount++,
            MetadataReset = new ArchiveEditorMetadataResetContext
            {
                IsUiDisposed = false,
                SetTitle = _ => callbackCount++,
                SetMainFormToolStripItemName = _ => callbackCount++,
                SetUnsavedChanges = _ => callbackCount++,
                UpdateFilePathStatus = () => callbackCount++,
                SetFileSizeStatus = _ => callbackCount++,
                RefreshToolbarState = () => callbackCount++,
                RefreshVisibilityButtons = () => callbackCount++
            }
        });

        Assert.False(executed);
        Assert.Equal(0, callbackCount);
    }

    [Fact]
    public void ArchiveEditorEmptyStateCoordinator_ApplyMetadataReset_ForFileNew_ResetsTitleDirtyFlagStatusAndToolbars()
    {
        string title = "jf01.hop";
        string mainFormLabel = "jf01.hop";
        bool unsavedChanges = true;
        bool filePathUpdated = false;
        string fileSize = "4.8 MB";
        bool toolbarRefreshed = false;
        bool visibilityRefreshed = false;

        bool applied = ArchiveEditorEmptyStateCoordinator.ApplyMetadataReset(new ArchiveEditorMetadataResetContext
        {
            IsUiDisposed = false,
            SetTitle = value => title = value,
            SetMainFormToolStripItemName = value => mainFormLabel = value,
            SetUnsavedChanges = value => unsavedChanges = value,
            UpdateFilePathStatus = () => filePathUpdated = true,
            SetFileSizeStatus = value => fileSize = value,
            RefreshToolbarState = () => toolbarRefreshed = true,
            RefreshVisibilityButtons = () => visibilityRefreshed = true
        });

        Assert.True(applied);
        Assert.Equal("Archive Editor", title);
        Assert.Equal("Archive Editor", mainFormLabel);
        Assert.False(unsavedChanges);
        Assert.True(filePathUpdated);
        Assert.Equal(string.Empty, fileSize);
        Assert.True(toolbarRefreshed);
        Assert.True(visibilityRefreshed);
    }

    [Fact]
    public void ArchiveEditorEmptyStateCoordinator_ApplyMetadataReset_SkipsCallbacksWhenDisposed()
    {
        int callbackCount = 0;

        bool applied = ArchiveEditorEmptyStateCoordinator.ApplyMetadataReset(new ArchiveEditorMetadataResetContext
        {
            IsUiDisposed = true,
            SetTitle = _ => callbackCount++,
            SetMainFormToolStripItemName = _ => callbackCount++,
            SetUnsavedChanges = _ => callbackCount++,
            UpdateFilePathStatus = () => callbackCount++,
            SetFileSizeStatus = _ => callbackCount++,
            RefreshToolbarState = () => callbackCount++,
            RefreshVisibilityButtons = () => callbackCount++
        });

        Assert.False(applied);
        Assert.Equal(0, callbackCount);
    }

    [Fact]
    public void ArchiveEditorEmptyStateCoordinator_NullContext_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ArchiveEditorEmptyStateCoordinator.ResetToEmptyState(null));
        Assert.Throws<ArgumentNullException>(() => ArchiveEditorEmptyStateCoordinator.ApplyMetadataReset(null));
    }
}
