using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class ViewportInputAndActionCoordinatorTests
{
    #region ViewportContextMenuCoordinator - Context Menu State

    [Fact]
    public void EvaluateContextMenuState_AllSevenItemsReflectUndoSelectionAndTargetLayerReadiness()
    {
        var allDisabled = ViewportContextMenuCoordinator.EvaluateContextMenuState(
            new ViewportContextMenuInput(
                CanUndo: false,
                CanRedo: false,
                HasSelectedAssetsInIdleEditor: false,
                HasTargetArchiveEditor: false,
                TargetHasArchive: false,
                TargetIsBusyOrClosing: false,
                TargetAutoLayers: false,
                TargetSelectedLayerIndex: -1));

        Assert.False(allDisabled.UndoEnabled);
        Assert.False(allDisabled.RedoEnabled);
        Assert.False(allDisabled.HideEnabled);
        Assert.False(allDisabled.CopyEnabled);
        Assert.False(allDisabled.PasteEnabled);
        Assert.False(allDisabled.EditDataEnabled);
        Assert.False(allDisabled.RemoveEnabled);

        var allEnabled = ViewportContextMenuCoordinator.EvaluateContextMenuState(
            new ViewportContextMenuInput(
                CanUndo: true,
                CanRedo: true,
                HasSelectedAssetsInIdleEditor: true,
                HasTargetArchiveEditor: true,
                TargetHasArchive: true,
                TargetIsBusyOrClosing: false,
                TargetAutoLayers: false,
                TargetSelectedLayerIndex: 2));

        Assert.True(allEnabled.UndoEnabled);
        Assert.True(allEnabled.RedoEnabled);
        Assert.True(allEnabled.HideEnabled);
        Assert.True(allEnabled.CopyEnabled);
        Assert.True(allEnabled.PasteEnabled);
        Assert.True(allEnabled.EditDataEnabled);
        Assert.True(allEnabled.RemoveEnabled);
    }

    [Theory]
    [InlineData(false, true, false, true, 0, false)]
    [InlineData(true, false, false, true, 0, false)]
    [InlineData(true, true, true, true, 0, false)]
    [InlineData(true, true, false, false, -1, false)]
    [InlineData(true, true, false, true, -1, true)]
    [InlineData(true, true, false, false, 0, true)]
    [InlineData(true, true, false, false, 5, true)]
    public void EvaluateContextMenuState_PasteRequiresIdleTargetWithArchiveAndLayerOrAutoLayers(
        bool hasTarget,
        bool hasArchive,
        bool isBusyOrClosing,
        bool autoLayers,
        int selectedLayerIndex,
        bool expectedPasteEnabled)
    {
        var state = ViewportContextMenuCoordinator.EvaluateContextMenuState(
            new ViewportContextMenuInput(
                CanUndo: false,
                CanRedo: true,
                HasSelectedAssetsInIdleEditor: false,
                HasTargetArchiveEditor: hasTarget,
                TargetHasArchive: hasArchive,
                TargetIsBusyOrClosing: isBusyOrClosing,
                TargetAutoLayers: autoLayers,
                TargetSelectedLayerIndex: selectedLayerIndex));

        Assert.False(state.UndoEnabled);
        Assert.True(state.RedoEnabled);
        Assert.False(state.HideEnabled);
        Assert.False(state.CopyEnabled);
        Assert.Equal(expectedPasteEnabled, state.PasteEnabled);
        Assert.False(state.EditDataEnabled);
        Assert.False(state.RemoveEnabled);
    }

    #endregion

    #region ViewportContextMenuCoordinator - Shift+Right-Click Template Placement

    [Theory]
    [InlineData(false, true, true, false, false, TemplatePlacementDecision.IgnoreRendererNotReady)]
    [InlineData(false, false, false, false, false, TemplatePlacementDecision.IgnoreRendererNotReady)]
    [InlineData(true, true, true, false, false, TemplatePlacementDecision.PlaceTemplate)]
    [InlineData(true, true, true, false, true, TemplatePlacementDecision.PlaceTemplate)]
    [InlineData(true, true, true, true, true, TemplatePlacementDecision.IgnoreTargetBusyOrClosing)]
    [InlineData(true, false, false, false, true, TemplatePlacementDecision.IgnoreTargetBusyOrClosing)]
    [InlineData(true, false, false, false, false, TemplatePlacementDecision.WarnNoTargetArchive)]
    [InlineData(true, true, false, false, false, TemplatePlacementDecision.WarnNoTargetArchive)]
    public void EvaluateTemplatePlacement_ComputesExpectedDecision(
        bool isRendererAssetsReady,
        bool hasTargetArchiveEditor,
        bool targetHasArchive,
        bool targetIsBusyOrClosing,
        bool hasBusyOrClosingTargetedArchive,
        TemplatePlacementDecision expected)
    {
        TemplatePlacementDecision actual = ViewportContextMenuCoordinator.EvaluateTemplatePlacement(
            isRendererAssetsReady,
            hasTargetArchiveEditor,
            targetHasArchive,
            targetIsBusyOrClosing,
            hasBusyOrClosingTargetedArchive);

        Assert.Equal(expected, actual);
    }

    #endregion

    #region KeyboardActionDispatcher - All 40 Routes, Camera Gating, and Shift-Copy

    [Theory]
    [InlineData(KeyboardAction.Copy, "CopySelectedAssets(False)")]
    [InlineData(KeyboardAction.Paste, "PasteAssets")]
    [InlineData(KeyboardAction.Delete, "DeleteSelectedAssets")]
    [InlineData(KeyboardAction.ResetCamera, "ResetCamera")]
    [InlineData(KeyboardAction.ResetRoll, "ResetCameraRoll")]
    [InlineData(KeyboardAction.ToggleMouseMode, "ToggleMouseMode")]
    [InlineData(KeyboardAction.NewArchiveEditor, "AddArchiveEditor")]
    [InlineData(KeyboardAction.OpenLevel, "OpenLevel")]
    [InlineData(KeyboardAction.SelectPreviousTemplate, "SelectPreviousTemplate")]
    [InlineData(KeyboardAction.SelectNextTemplate, "SelectNextTemplate")]
    [InlineData(KeyboardAction.OpenInternalEditors, "OpenInternalEditors")]
    [InlineData(KeyboardAction.OpenHeaderEditor, "OpenHeaderEditor")]
    [InlineData(KeyboardAction.OpenSelectedAssetArchiveEditor, "OpenSelectedAssetArchiveEditor")]
    [InlineData(KeyboardAction.CloseMostForms, "CloseMostForms")]
    [InlineData(KeyboardAction.HideSelectedAssets, "HideSelectedAssets")]
    [InlineData(KeyboardAction.UnhideAllAssets, "UnhideAllAssets")]
    [InlineData(KeyboardAction.DropSelectedAssets, "DropSelectedAssets")]
    [InlineData(KeyboardAction.CycleGizmoMode, "CycleGizmoMode")]
    [InlineData(KeyboardAction.RunGame, "RunGame")]
    [InlineData(KeyboardAction.ToggleCulling, "ToggleCulling")]
    [InlineData(KeyboardAction.ToggleFog, "ToggleFog")]
    [InlineData(KeyboardAction.ToggleWireframe, "ToggleWireframe")]
    [InlineData(KeyboardAction.ToggleHideInvisibleMeshes, "ToggleHideInvisibleMeshes")]
    [InlineData(KeyboardAction.ToggleLightKit, "ToggleLightKit")]
    [InlineData(KeyboardAction.ToggleMovementPreview, "ToggleMovementPreview")]
    [InlineData(KeyboardAction.ToggleVertexColors, "ToggleVertexColors")]
    [InlineData(KeyboardAction.ToggleUIMode, "ToggleUIMode")]
    [InlineData(KeyboardAction.ToggleTextures, "ToggleTextures")]
    [InlineData(KeyboardAction.IncreaseCameraSpeed, "IncreaseCameraSpeed")]
    [InlineData(KeyboardAction.DecreaseCameraSpeed, "DecreaseCameraSpeed")]
    [InlineData(KeyboardAction.IncreaseRotationSpeed, "IncreaseRotationSpeed")]
    [InlineData(KeyboardAction.DecreaseRotationSpeed, "DecreaseRotationSpeed")]
    [InlineData(KeyboardAction.ViewControls, "ViewControls")]
    [InlineData(KeyboardAction.ViewConfig, "ViewConfig")]
    [InlineData(KeyboardAction.ViewAbout, "ViewAbout")]
    [InlineData(KeyboardAction.SaveAllOpenHIPs, "SaveAllOpenHIPs")]
    [InlineData(KeyboardAction.BuildAndRunPS2ISO, "BuildAndRunPS2ISO")]
    [InlineData(KeyboardAction.CreateGameCubeBanner, "CreateGameCubeBanner")]
    [InlineData(KeyboardAction.OpenNewScriptEditor, "OpenNewScriptEditor")]
    [InlineData(KeyboardAction.OpenScriptEditor, "OpenScriptEditor")]
    public void KeyboardActionDispatcher_Dispatch_RoutesAll40Actions(KeyboardAction action, string expectedCall)
    {
        var target = new RecordingKeyboardActionTarget { IsRendererCameraReady = true };

        bool handled = KeyboardActionDispatcher.Dispatch(action, target, isShiftPressed: false);

        Assert.True(handled);
        Assert.Equal([expectedCall], target.Calls);
    }

    [Fact]
    public void KeyboardActionDispatcher_Dispatch_ForwardsShiftStateToCopy()
    {
        var target = new RecordingKeyboardActionTarget { IsRendererCameraReady = true };

        Assert.True(KeyboardActionDispatcher.Dispatch(KeyboardAction.Copy, target, isShiftPressed: false));
        Assert.True(KeyboardActionDispatcher.Dispatch(KeyboardAction.Copy, target, isShiftPressed: true));

        Assert.Equal(["CopySelectedAssets(False)", "CopySelectedAssets(True)"], target.Calls);
    }

    [Theory]
    [InlineData(KeyboardAction.ResetCamera)]
    [InlineData(KeyboardAction.ResetRoll)]
    [InlineData(KeyboardAction.IncreaseCameraSpeed)]
    [InlineData(KeyboardAction.DecreaseCameraSpeed)]
    [InlineData(KeyboardAction.IncreaseRotationSpeed)]
    [InlineData(KeyboardAction.DecreaseRotationSpeed)]
    public void KeyboardActionDispatcher_Dispatch_GatesCameraActionsWhenCameraNotReady(KeyboardAction action)
    {
        var target = new RecordingKeyboardActionTarget { IsRendererCameraReady = false };

        bool handled = KeyboardActionDispatcher.Dispatch(action, target, isShiftPressed: false);

        Assert.False(handled);
        Assert.Empty(target.Calls);
    }

    [Theory]
    [InlineData(KeyboardAction.None)]
    [InlineData(KeyboardAction.SnapToGrid)]
    [InlineData((KeyboardAction)999)]
    public void KeyboardActionDispatcher_Dispatch_IgnoresNonDispatchedActions(KeyboardAction action)
    {
        var target = new RecordingKeyboardActionTarget { IsRendererCameraReady = true };

        bool handled = KeyboardActionDispatcher.Dispatch(action, target, isShiftPressed: true);

        Assert.False(handled);
        Assert.Empty(target.Calls);
    }

    [Fact]
    public void KeyboardActionDispatcher_Dispatch_ThrowsOnNullTarget()
    {
        Assert.Throws<ArgumentNullException>((Action)(() =>
            KeyboardActionDispatcher.Dispatch(KeyboardAction.Copy, null, isShiftPressed: false)));
    }

    [Fact]
    public void KeyboardActionDispatcher_CoversEveryEnumValueExceptNoneAndSnapToGrid()
    {
        var allValues = Enum.GetValues<KeyboardAction>();
        var target = new RecordingKeyboardActionTarget { IsRendererCameraReady = true };
        int dispatchedCount = 0;

        foreach (KeyboardAction action in allValues)
        {
            target.Calls.Clear();
            bool handled = KeyboardActionDispatcher.Dispatch(action, target, isShiftPressed: false);
            if (action is KeyboardAction.None or KeyboardAction.SnapToGrid)
            {
                Assert.False(handled);
                Assert.Empty(target.Calls);
            }
            else
            {
                Assert.True(handled, $"Expected KeyboardAction.{action} to be dispatched.");
                Assert.Single(target.Calls);
                dispatchedCount++;
            }
        }

        Assert.Equal(40, dispatchedCount);
    }

    #endregion

    #region ToolWindowPresenter - Live-Form Launch and Owned Window Guards

    [Fact]
    public void ToolWindowPresenter_TryLaunchOwned_SkipsWhenOwnerNotLiveAndPresentsWhenLive()
    {
        bool factoryCalled = false;
        bool presentCalled = false;

        var skipped = ToolWindowPresenter.TryLaunchOwned(
            isOwnerLive: false,
            factory: () => { factoryCalled = true; return new FakeToolWindow(); },
            presentNew: _ => { presentCalled = true; return true; });

        Assert.Null(skipped);
        Assert.False(factoryCalled);
        Assert.False(presentCalled);

        var created = new FakeToolWindow();
        var launched = ToolWindowPresenter.TryLaunchOwned(
            isOwnerLive: true,
            factory: () => { factoryCalled = true; return created; },
            presentNew: w => { presentCalled = true; w.Visible = true; w.ActivatedCount++; return true; });

        Assert.Same(created, launched);
        Assert.True(factoryCalled);
        Assert.True(presentCalled);
        Assert.True(created.Visible);
        Assert.Equal(1, created.ActivatedCount);
    }

    [Fact]
    public void ToolWindowPresenter_TryShowNewOwned_AndTryShowOrActivateOwned_SkipNullOwnerWithoutCallingFactory()
    {
        bool openLevelFactoryCalled = false;
        bool scriptEditorFactoryCalled = false;

        Assert.Null(ToolWindowPresenter.TryShowNewOwned<Form>(null, () =>
        {
            openLevelFactoryCalled = true;
            return null;
        }));
        Assert.Null(ToolWindowPresenter.TryShowOrActivateOwned<Form>(null, () =>
        {
            scriptEditorFactoryCalled = true;
            return null;
        }));

        Assert.False(openLevelFactoryCalled);
        Assert.False(scriptEditorFactoryCalled);
    }

    [Fact]
    public void ToolWindowPresenter_PresentExistingWindow_HandlesLiveDisposedMinimizedAndHiddenStates()
    {
        // Null or disposed window returns false without touching state.
        var disposed = new FakeToolWindow { IsLive = false, IsMinimized = true, Visible = false };
        Assert.False(PresentFake(disposed, restoreIfMinimized: true));
        Assert.True(disposed.IsMinimized);
        Assert.Equal(0, disposed.ShownCount);
        Assert.Equal(0, disposed.ActivatedCount);

        Assert.False(PresentFake(null, restoreIfMinimized: true));

        // Live minimized and visible window is restored to normal and activated without re-showing.
        var minimizedVisible = new FakeToolWindow { IsLive = true, IsMinimized = true, Visible = true };
        Assert.True(PresentFake(minimizedVisible, restoreIfMinimized: true));
        Assert.False(minimizedVisible.IsMinimized);
        Assert.Equal(0, minimizedVisible.ShownCount);
        Assert.Equal(1, minimizedVisible.ActivatedCount);

        // When restoreIfMinimized is false, minimized state is preserved while still activating.
        var stayMinimized = new FakeToolWindow { IsLive = true, IsMinimized = true, Visible = true };
        Assert.True(PresentFake(stayMinimized, restoreIfMinimized: false));
        Assert.True(stayMinimized.IsMinimized);
        Assert.Equal(0, stayMinimized.ShownCount);
        Assert.Equal(1, stayMinimized.ActivatedCount);

        // Live hidden window is shown and activated.
        var hidden = new FakeToolWindow { IsLive = true, IsMinimized = false, Visible = false };
        Assert.True(PresentFake(hidden, restoreIfMinimized: true));
        Assert.True(hidden.Visible);
        Assert.Equal(1, hidden.ShownCount);
        Assert.Equal(1, hidden.ActivatedCount);
    }

    [Fact]
    public void ToolWindowPresenter_TryShowOrActivateExistingOrNew_SkipsDeadOwnerAndDisposedOwnedWindows()
    {
        // Dead owner never enumerates owned forms or invokes factory.
        bool enumerated = false;
        bool factoryCalled = false;
        var deadOwnerResult = ToolWindowPresenter.TryShowOrActivateExistingOrNew(
            isOwnerLive: false,
            getExistingWindows: () => { enumerated = true; return []; },
            isWindowLive: w => w.IsLive,
            presentExisting: w => PresentFake(w, restoreIfMinimized: true),
            factory: () => { factoryCalled = true; return new FakeToolWindow(); },
            presentNew: w => PresentFake(w, restoreIfMinimized: true));

        Assert.Null(deadOwnerResult);
        Assert.False(enumerated);
        Assert.False(factoryCalled);

        // Disposed owned form is skipped in favor of a subsequent live minimized owned form.
        var disposedOwned = new FakeToolWindow { IsLive = false, IsMinimized = true, Visible = false };
        var liveMinimizedOwned = new FakeToolWindow { IsLive = true, IsMinimized = true, Visible = true };

        var activatedExisting = ToolWindowPresenter.TryShowOrActivateExistingOrNew(
            isOwnerLive: true,
            getExistingWindows: () => [disposedOwned, liveMinimizedOwned],
            isWindowLive: w => w.IsLive,
            presentExisting: w => PresentFake(w, restoreIfMinimized: true),
            factory: () => { factoryCalled = true; return new FakeToolWindow(); },
            presentNew: w => PresentFake(w, restoreIfMinimized: true));

        Assert.Same(liveMinimizedOwned, activatedExisting);
        Assert.False(factoryCalled);
        Assert.Equal(0, disposedOwned.ActivatedCount);
        Assert.False(liveMinimizedOwned.IsMinimized);
        Assert.Equal(1, liveMinimizedOwned.ActivatedCount);

        // When all owned forms are disposed, a fresh live window is created, shown, and activated.
        var freshWindow = new FakeToolWindow { IsLive = true, IsMinimized = false, Visible = false };
        var createdFresh = ToolWindowPresenter.TryShowOrActivateExistingOrNew(
            isOwnerLive: true,
            getExistingWindows: () => [disposedOwned],
            isWindowLive: w => w.IsLive,
            presentExisting: w => PresentFake(w, restoreIfMinimized: true),
            factory: () => { factoryCalled = true; return freshWindow; },
            presentNew: w => PresentFake(w, restoreIfMinimized: true));

        Assert.Same(freshWindow, createdFresh);
        Assert.True(factoryCalled);
        Assert.True(freshWindow.Visible);
        Assert.Equal(1, freshWindow.ShownCount);
        Assert.Equal(1, freshWindow.ActivatedCount);
        Assert.Equal(0, freshWindow.DisposeCount);
    }

    [Fact]
    public void ToolWindowPresenter_TryLaunchOwned_DisposesCreatedWindowWhenPresentationFailsOrThrows()
    {
        var failedWindow = new FakeToolWindow();
        var failedResult = ToolWindowPresenter.TryLaunchOwned(
            isOwnerLive: true,
            factory: () => failedWindow,
            presentNew: _ => false);

        Assert.Null(failedResult);
        Assert.Equal(1, failedWindow.DisposeCount);
        Assert.False(failedWindow.IsLive);

        var throwingWindow = new FakeToolWindow();
        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() =>
            ToolWindowPresenter.TryLaunchOwned(
                isOwnerLive: true,
                factory: () => throwingWindow,
                presentNew: _ => throw new InvalidOperationException("show failed")));

        Assert.Equal("show failed", thrown.Message);
        Assert.Equal(1, throwingWindow.DisposeCount);
        Assert.False(throwingWindow.IsLive);
    }

    [Fact]
    public void ToolWindowPresenter_TryShowOrActivateExistingOrNew_DisposesCreatedWindowWhenPresentationFailsOrThrows()
    {
        var failedNew = new FakeToolWindow();
        var failedResult = ToolWindowPresenter.TryShowOrActivateExistingOrNew(
            isOwnerLive: true,
            getExistingWindows: () => Array.Empty<FakeToolWindow>(),
            isWindowLive: w => w.IsLive,
            presentExisting: _ => true,
            factory: () => failedNew,
            presentNew: _ => false);

        Assert.Null(failedResult);
        Assert.Equal(1, failedNew.DisposeCount);

        var throwingNew = new FakeToolWindow();
        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() =>
            ToolWindowPresenter.TryShowOrActivateExistingOrNew(
                isOwnerLive: true,
                getExistingWindows: () => Array.Empty<FakeToolWindow>(),
                isWindowLive: w => w.IsLive,
                presentExisting: _ => true,
                factory: () => throwingNew,
                presentNew: _ => throw new InvalidOperationException("present failed")));

        Assert.Equal("present failed", thrown.Message);
        Assert.Equal(1, throwingNew.DisposeCount);
    }

    [Fact]
    public void ToolWindowPresenter_ShowOrActivateSingleton_ReusesLiveAndDisposesNewOnFailureOrDeadState()
    {
        // Live existing singleton is reused without calling factory.
        var existing = new FakeToolWindow { IsLive = true, Visible = true };
        bool factoryCalled = false;
        var reused = ToolWindowPresenter.ShowOrActivateSingleton(
            existing,
            isWindowLive: w => w.IsLive,
            factory: () => { factoryCalled = true; return new FakeToolWindow(); },
            present: w => PresentFake(w, restoreIfMinimized: true));

        Assert.Same(existing, reused);
        Assert.False(factoryCalled);
        Assert.Equal(1, existing.ActivatedCount);
        Assert.Equal(0, existing.DisposeCount);

        // Existing singleton that fails presentation returns null instead of a dead instance.
        var failingExisting = new FakeToolWindow { IsLive = true };
        var failedExistingResult = ToolWindowPresenter.ShowOrActivateSingleton(
            failingExisting,
            isWindowLive: w => w.IsLive,
            factory: () => { factoryCalled = true; return new FakeToolWindow(); },
            present: _ => false);

        Assert.Null(failedExistingResult);
        Assert.False(factoryCalled);
        Assert.Equal(0, failingExisting.DisposeCount);

        // Newly created singleton is disposed and returns null when presentation returns false.
        var deadCurrent = new FakeToolWindow { IsLive = false };
        var failedNew = new FakeToolWindow { IsLive = true };
        var failedNewResult = ToolWindowPresenter.ShowOrActivateSingleton(
            deadCurrent,
            isWindowLive: w => w.IsLive,
            factory: () => failedNew,
            present: _ => false);

        Assert.Null(failedNewResult);
        Assert.Equal(1, failedNew.DisposeCount);

        // Newly created singleton that becomes dead during presentation is disposed and returns null.
        var closedDuringShow = new FakeToolWindow { IsLive = true };
        var closedDuringShowResult = ToolWindowPresenter.ShowOrActivateSingleton(
            null,
            isWindowLive: w => w.IsLive,
            factory: () => closedDuringShow,
            present: w =>
            {
                w.IsLive = false;
                return true;
            });

        Assert.Null(closedDuringShowResult);
        Assert.Equal(1, closedDuringShow.DisposeCount);

        // Newly created singleton is disposed when presentation throws.
        var throwingNew = new FakeToolWindow { IsLive = true };
        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() =>
            ToolWindowPresenter.ShowOrActivateSingleton(
                null,
                isWindowLive: w => w.IsLive,
                factory: () => throwingNew,
                present: _ => throw new InvalidOperationException("singleton show failed")));

        Assert.Equal("singleton show failed", thrown.Message);
        Assert.Equal(1, throwingNew.DisposeCount);
    }

    private static bool PresentFake(FakeToolWindow window, bool restoreIfMinimized) =>
        ToolWindowPresenter.PresentExistingWindow(
            window,
            isLive: window?.IsLive == true,
            restoreIfMinimized,
            isMinimized: w => w.IsMinimized,
            restoreNormal: w => w.IsMinimized = false,
            isVisible: w => w.Visible,
            showWindow: w =>
            {
                w.Visible = true;
                w.ShownCount++;
            },
            activateWindow: w => w.ActivatedCount++);

    private sealed class FakeToolWindow : IDisposable
    {
        public bool IsLive { get; set; } = true;
        public bool IsMinimized { get; set; }
        public bool Visible { get; set; }
        public int ShownCount { get; set; }
        public int ActivatedCount { get; set; }
        public int DisposeCount { get; private set; }

        public void Dispose()
        {
            DisposeCount++;
            IsLive = false;
        }
    }

    private sealed class RecordingKeyboardActionTarget : IKeyboardActionTarget
    {
        public bool IsRendererCameraReady { get; set; }
        public List<string> Calls { get; } = [];

        public void CopySelectedAssets(bool includeReferences) => Calls.Add($"CopySelectedAssets({includeReferences})");
        public void PasteAssets() => Calls.Add(nameof(PasteAssets));
        public void DeleteSelectedAssets() => Calls.Add(nameof(DeleteSelectedAssets));
        public void ResetCamera() => Calls.Add(nameof(ResetCamera));
        public void ResetCameraRoll() => Calls.Add(nameof(ResetCameraRoll));
        public void ToggleMouseMode() => Calls.Add(nameof(ToggleMouseMode));
        public void AddArchiveEditor() => Calls.Add(nameof(AddArchiveEditor));
        public void OpenLevel() => Calls.Add(nameof(OpenLevel));
        public void SelectPreviousTemplate() => Calls.Add(nameof(SelectPreviousTemplate));
        public void SelectNextTemplate() => Calls.Add(nameof(SelectNextTemplate));
        public void OpenInternalEditors() => Calls.Add(nameof(OpenInternalEditors));
        public void OpenHeaderEditor() => Calls.Add(nameof(OpenHeaderEditor));
        public void OpenSelectedAssetArchiveEditor() => Calls.Add(nameof(OpenSelectedAssetArchiveEditor));
        public void CloseMostForms() => Calls.Add(nameof(CloseMostForms));
        public void HideSelectedAssets() => Calls.Add(nameof(HideSelectedAssets));
        public void UnhideAllAssets() => Calls.Add(nameof(UnhideAllAssets));
        public void DropSelectedAssets() => Calls.Add(nameof(DropSelectedAssets));
        public void CycleGizmoMode() => Calls.Add(nameof(CycleGizmoMode));
        public void RunGame() => Calls.Add(nameof(RunGame));
        public void ToggleCulling() => Calls.Add(nameof(ToggleCulling));
        public void ToggleFog() => Calls.Add(nameof(ToggleFog));
        public void ToggleWireframe() => Calls.Add(nameof(ToggleWireframe));
        public void ToggleHideInvisibleMeshes() => Calls.Add(nameof(ToggleHideInvisibleMeshes));
        public void ToggleLightKit() => Calls.Add(nameof(ToggleLightKit));
        public void ToggleMovementPreview() => Calls.Add(nameof(ToggleMovementPreview));
        public void ToggleVertexColors() => Calls.Add(nameof(ToggleVertexColors));
        public void ToggleUIMode() => Calls.Add(nameof(ToggleUIMode));
        public void ToggleTextures() => Calls.Add(nameof(ToggleTextures));
        public void IncreaseCameraSpeed() => Calls.Add(nameof(IncreaseCameraSpeed));
        public void DecreaseCameraSpeed() => Calls.Add(nameof(DecreaseCameraSpeed));
        public void IncreaseRotationSpeed() => Calls.Add(nameof(IncreaseRotationSpeed));
        public void DecreaseRotationSpeed() => Calls.Add(nameof(DecreaseRotationSpeed));
        public void ViewControls() => Calls.Add(nameof(ViewControls));
        public void ViewConfig() => Calls.Add(nameof(ViewConfig));
        public void ViewAbout() => Calls.Add(nameof(ViewAbout));
        public void SaveAllOpenHIPs() => Calls.Add(nameof(SaveAllOpenHIPs));
        public void BuildAndRunPS2ISO() => Calls.Add(nameof(BuildAndRunPS2ISO));
        public void CreateGameCubeBanner() => Calls.Add(nameof(CreateGameCubeBanner));
        public void OpenNewScriptEditor() => Calls.Add(nameof(OpenNewScriptEditor));
        public void OpenScriptEditor() => Calls.Add(nameof(OpenScriptEditor));
    }

    #endregion
}
