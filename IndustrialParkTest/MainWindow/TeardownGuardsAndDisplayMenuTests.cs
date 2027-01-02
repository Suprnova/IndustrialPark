using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;
using Color = System.Drawing.Color;

namespace IndustrialParkTest.MainWindow;

[Collection("Asset reference display")]
public class TeardownGuardsAndDisplayMenuTests
{
    private sealed class StubWindow(IntPtr handle) : IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    private sealed class ThrowingWindow : IWin32Window
    {
        public IntPtr Handle => throw new ObjectDisposedException(nameof(ThrowingWindow));
    }

    private static readonly FieldInfo RendererDisposedField =
        typeof(SharpRenderer).GetField("disposed", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo RendererRecoveryField =
        typeof(SharpRenderer).GetField("_recoveryState", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static SharpRenderer CreateRenderer(
        bool disposed = false,
        bool deviceLost = false,
        bool hasDevice = false,
        bool hasCamera = false,
        bool hasVisibility = false,
        bool hasSceneState = false,
        bool hasAssets = false)
    {
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        RendererDisposedField.SetValue(renderer, disposed);
        RendererRecoveryField.SetValue(
            renderer,
            deviceLost
                ? new DeviceRecoverySnapshot(DeviceRecoveryState.Recovering, DxgiDeviceLossKind.DeviceRemoved, 1, 5, 1000)
                : DeviceRecoverySnapshot.Active);

        if (hasDevice)
            renderer.device = (SharpDevice)RuntimeHelpers.GetUninitializedObject(typeof(SharpDevice));
        if (hasCamera)
            renderer.Camera = new SharpCamera();
        if (hasVisibility)
            typeof(SharpRenderer).GetField("<Visibility>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(renderer, new AssetVisibilityState());
        if (hasSceneState)
            typeof(SharpRenderer).GetField("<SceneState>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(renderer, new SceneStateService());
        if (hasAssets)
            renderer.Assets = (AssetRenderer)RuntimeHelpers.GetUninitializedObject(typeof(AssetRenderer));

        renderer.colors = RendererColors.Default;
        renderer.backgroundColor = new Color4(0.1f, 0.2f, 0.3f, 1.0f);
        return renderer;
    }

    private static AssetHost CreateMarkerHost(string name, float x, float y, float z)
    {
        var marker = new MarkerAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Position = new System.Numerics.Vector3(x, y, z)
        };
        return AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);
    }

    #region LiveFormGuard

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, true)]
    public void LiveFormGuard_IsLiveState_EvaluatesPresenceDisposedAndDisposing(
        bool hasInstance,
        bool isDisposed,
        bool disposing,
        bool expected)
    {
        Assert.Equal(expected, LiveFormGuard.IsLiveState(hasInstance, isDisposed, disposing));
    }

    [Fact]
    public void LiveFormGuard_NullControlAndNullMainForm_ReturnFalseWithoutThrowing()
    {
        Assert.False(LiveFormGuard.IsLive(null));
        Assert.False(LiveFormGuard.IsHandleReady(null));
        Assert.False(LiveFormGuard.TryGetLive<MainForm>(null, out var liveOut));
        Assert.Null(liveOut);

        var previousMainForm = Program.MainForm;
        try
        {
            Program.MainForm = null;
            Assert.False(LiveFormGuard.TryGetLiveMainForm(out var mainOut));
            Assert.Null(mainOut);
        }
        finally
        {
            Program.MainForm = previousMainForm;
        }
    }

    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, false, false, true, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, false, false, true, true)]
    public void LiveFormGuard_IsHandleReadyState_EvaluatesPresenceDisposedDisposingAndHandle(
        bool hasInstance,
        bool isDisposed,
        bool disposing,
        bool isHandleCreated,
        bool expected)
    {
        Assert.Equal(expected, LiveFormGuard.IsHandleReadyState(hasInstance, isDisposed, disposing, isHandleCreated));
    }

    [Fact]
    public void LiveFormGuard_IsHandleReady_ReturnsFalseWithoutThrowingOnUninitializedControl()
    {
        var uninitializedMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        var uninitializedControl = (Control)RuntimeHelpers.GetUninitializedObject(typeof(Control));

        Assert.True(LiveFormGuard.IsLive(uninitializedMainForm));
        Assert.True(LiveFormGuard.IsLive(uninitializedControl));
        Assert.False(LiveFormGuard.IsHandleReady(uninitializedMainForm));
        Assert.False(LiveFormGuard.IsHandleReady(uninitializedControl));
    }

    #endregion

    #region ToolWindowPresenter

    [Fact]
    public void ToolWindowPresenter_ResolveShowOwner_ResolvesDisposedOrDeadOwnersAndPreventsSelfOwnership()
    {
        var targetWindow = new StubWindow(new IntPtr(100));
        var liveOwner = new StubWindow(new IntPtr(101));
        var fallbackActive = new StubWindow(new IntPtr(202));
        var fallbackMain = new StubWindow(new IntPtr(303));
        var deadOwner = new StubWindow(IntPtr.Zero);
        var throwingOwner = new ThrowingWindow();

        // Live preferred owner is preserved.
        Assert.Same(
            liveOwner,
            ToolWindowPresenter.ResolveShowOwner(
                targetWindow,
                liveOwner,
                owner => ModalOwnerResolver.Resolve(owner, () => fallbackActive, () => fallbackMain)));

        // Dead (zero-handle) and throwing (disposed) preferred owners fall back safely.
        Assert.Same(
            fallbackActive,
            ToolWindowPresenter.ResolveShowOwner(
                targetWindow,
                deadOwner,
                owner => ModalOwnerResolver.Resolve(owner, () => fallbackActive, () => fallbackMain)));

        Assert.Same(
            fallbackMain,
            ToolWindowPresenter.ResolveShowOwner(
                targetWindow,
                throwingOwner,
                owner => ModalOwnerResolver.Resolve(owner, () => deadOwner, () => fallbackMain)));

        Assert.Null(
            ToolWindowPresenter.ResolveShowOwner(
                targetWindow,
                throwingOwner,
                owner => ModalOwnerResolver.Resolve(owner, () => deadOwner, () => throwingOwner)));

        // Resolving the target window as its own owner returns null so Form.Show() is used safely.
        Assert.Null(
            ToolWindowPresenter.ResolveShowOwner(
                targetWindow,
                deadOwner,
                owner => ModalOwnerResolver.Resolve(owner, () => targetWindow, () => fallbackMain)));
    }

    [Fact]
    public void ToolWindowPresenter_ShowOrActivateExisting_ReturnsFalseForNullInstance()
    {
        var throwingOwner = new ThrowingWindow();
        Assert.False(ToolWindowPresenter.ShowOrActivateExisting(null, throwingOwner));
    }

    #endregion

    #region ViewControls Teardown Guards

    [Fact]
    public void ViewControls_InitializePresetFlags_HandlesUnavailableAndLivePresetLookup()
    {
        var shortcuts = new List<ViewControls.ShortcutInfo>
        {
            new("W / A / S / D", "Move camera", "Camera"),
            new("Copy selected assets", "Selection", KeyboardAction.Copy),
            new("Save all", "Tools", KeyboardAction.SaveAllOpenHIPs),
        };

        // Unavailable MainForm (null lookup): non-action shortcuts stay preset, editable ones do not throw.
        ViewControls.InitializePresetFlags(shortcuts, isKeyBindPreset: null);
        Assert.True(shortcuts[0].IsPreset);
        Assert.False(shortcuts[1].IsPreset);
        Assert.False(shortcuts[2].IsPreset);

        // Live MainForm lookup sets preset flags accurately.
        ViewControls.InitializePresetFlags(shortcuts, action => action == KeyboardAction.SaveAllOpenHIPs);
        Assert.True(shortcuts[0].IsPreset);
        Assert.False(shortcuts[1].IsPreset);
        Assert.True(shortcuts[2].IsPreset);
    }

    [Fact]
    public void ViewControls_RefreshKeybindCacheCore_ClearsCacheAndSkipsLookupWhenUnavailable()
    {
        var shortcuts = new List<ViewControls.ShortcutInfo>
        {
            new("Copy selected assets", "Selection", KeyboardAction.Copy),
            new("Paste assets", "Editing", KeyboardAction.Paste),
        };
        var cache = new Dictionary<KeyboardAction, (MainForm.KeyBinding Binding, string Formatted)>
        {
            [KeyboardAction.Copy] = (new MainForm.KeyBinding(Keys.C, Keys.Control), "Ctrl + C")
        };

        // Unavailable MainForm clears stale cache without throwing.
        ViewControls.RefreshKeybindCacheCore(shortcuts, cache, getKeyBind: null, b => b == null ? null : $"{b.Modifiers}+{b.Key}");
        Assert.Empty(cache);

        // Live lookup populates cache.
        var copyBinding = new MainForm.KeyBinding(Keys.C, Keys.Control);
        ViewControls.RefreshKeybindCacheCore(
            shortcuts,
            cache,
            action => action == KeyboardAction.Copy ? copyBinding : null,
            b => b == null ? null : $"{b.Modifiers}+{b.Key}");
        Assert.Equal(2, cache.Count);
        Assert.Same(copyBinding, cache[KeyboardAction.Copy].Binding);
        Assert.Equal("Control+C", cache[KeyboardAction.Copy].Formatted);
        Assert.Null(cache[KeyboardAction.Paste].Binding);
    }

    [Fact]
    public void ViewControls_ResetAndCellMouseKeybindCore_BlockMutationsWhenMainFormUnavailable()
    {
        bool clearedSearch = false;
        bool resetAllCalled = false;
        bool classicPassed = false;
        bool refreshed = false;

        // Unavailable MainForm blocks buttonDefaults without clearing search text.
        Assert.False(ViewControls.TryResetKeyBindsCore(
            isMainFormLive: false,
            searchText: "classic",
            clearSearchText: () => clearedSearch = true,
            resetKeyBinds: c => { resetAllCalled = true; classicPassed = c; },
            refreshUi: () => refreshed = true));
        Assert.False(clearedSearch);
        Assert.False(resetAllCalled);
        Assert.False(refreshed);

        // Live MainForm clears "classic" search text and resets with classic = true.
        Assert.True(ViewControls.TryResetKeyBindsCore(
            isMainFormLive: true,
            searchText: "classic",
            clearSearchText: () => clearedSearch = true,
            resetKeyBinds: c => { resetAllCalled = true; classicPassed = c; },
            refreshUi: () => refreshed = true));
        Assert.True(clearedSearch);
        Assert.True(resetAllCalled);
        Assert.True(classicPassed);
        Assert.True(refreshed);

        // Cell mouse clicks (right/middle) exit safely when MainForm is unavailable.
        var editable = new ViewControls.ShortcutInfo("Copy", "Selection", KeyboardAction.Copy);
        KeyboardAction? resetAction = null;
        KeyboardAction? removedAction = null;
        int uiRefreshes = 0;

        Assert.False(ViewControls.TryHandleCellMouseKeybindCore(
            MouseButtons.Right, editable, isMainFormLive: false,
            a => resetAction = a, a => removedAction = a, () => uiRefreshes++));
        Assert.False(ViewControls.TryHandleCellMouseKeybindCore(
            MouseButtons.Middle, editable, isMainFormLive: false,
            a => resetAction = a, a => removedAction = a, () => uiRefreshes++));
        Assert.Null(resetAction);
        Assert.Null(removedAction);
        Assert.Equal(0, uiRefreshes);

        // Live MainForm executes right-click reset and middle-click remove.
        Assert.True(ViewControls.TryHandleCellMouseKeybindCore(
            MouseButtons.Right, editable, isMainFormLive: true,
            a => resetAction = a, a => removedAction = a, () => uiRefreshes++));
        Assert.Equal(KeyboardAction.Copy, resetAction);
        Assert.Null(removedAction);

        Assert.True(ViewControls.TryHandleCellMouseKeybindCore(
            MouseButtons.Middle, editable, isMainFormLive: true,
            a => resetAction = a, a => removedAction = a, () => uiRefreshes++));
        Assert.Equal(KeyboardAction.Copy, removedAction);
        Assert.Equal(2, uiRefreshes);
    }

    #endregion

    #region AboutBox Teardown Guards

    [Fact]
    public void AboutBox_ProgrammaticUpdateSuppressionAndTeardownGuards_PreventUnintendedCallbacks()
    {
        bool isUpdating = false;
        bool callbackInvoked = false;
        bool? observedCheckedValue = null;

        // Programmatic update sets flag during update and always resets it afterward (even on exception).
        AboutBox.RunProgrammaticCheckUpdate(ref isUpdating, () =>
        {
            Assert.True(isUpdating);
            Assert.False(AboutBox.TryForwardCheckForUpdatesChanged(
                isUpdating,
                isMainFormLive: true,
                isChecked: true,
                v => { callbackInvoked = true; observedCheckedValue = v; }));
        });
        Assert.False(isUpdating);
        Assert.False(callbackInvoked);

        // Unavailable MainForm blocks both CheckedChanged and ViewControls click.
        Assert.False(AboutBox.TryForwardCheckForUpdatesChanged(
            isUpdatingCheckState: false,
            isMainFormLive: false,
            isChecked: true,
            v => { callbackInvoked = true; observedCheckedValue = v; }));
        Assert.False(callbackInvoked);

        KeyboardAction? handledAction = null;
        Assert.False(AboutBox.TryForwardViewControlsClick(
            isMainFormLive: false,
            a => handledAction = a));
        Assert.Null(handledAction);

        // Live MainForm with non-programmatic user interaction forwards both callbacks.
        Assert.True(AboutBox.TryForwardCheckForUpdatesChanged(
            isUpdatingCheckState: false,
            isMainFormLive: true,
            isChecked: true,
            v => { callbackInvoked = true; observedCheckedValue = v; }));
        Assert.True(callbackInvoked);
        Assert.Equal(true, observedCheckedValue);

        Assert.True(AboutBox.TryForwardViewControlsClick(
            isMainFormLive: true,
            a => handledAction = a));
        Assert.Equal(KeyboardAction.ViewControls, handledAction);
    }

    #endregion

    #region ConnectMarkers Teardown Guards

    [Fact]
    public void ConnectMarkers_TryPlaceTemplatesFromGlobals_ExitsSafelyWhenMainFormOrArchiveManagerUnavailable()
    {
        var hostA = CreateMarkerHost("MRKR_A", 0f, 0f, 0f);
        var hostB = CreateMarkerHost("MRKR_B", 10f, 0f, 0f);
        var parameters = new ConnectMarkers.LayoutParameters(MarkerLayoutMode.Line, 5m, 0m, 180m);

        var connector = ConnectMarkers.CreateHeadlessForTesting(
            () => [hostA, hostB],
            () => parameters);

        Assert.True(connector.SetupConnectMarkers());
        Assert.Equal(5, connector.CurrentPositions.Count);

        var archiveManager = (ArchiveEditorManager)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditorManager));
        bool templateQueried = false;
        bool onPlacedCalled = false;

        // Unavailable MainForm (null/disposed/disposing) exits without querying template or mutating state.
        Assert.False(connector.TryPlaceTemplatesFromGlobals(
            isMainFormLive: false,
            getCurrentTemplate: () => { templateQueried = true; return AssetTemplate.Null; },
            archiveManager: archiveManager,
            deleteMarkersAfterPlacing: true,
            onPlaced: () => onPlacedCalled = true));

        // Null ArchiveManager exits without querying template or mutating state.
        Assert.False(connector.TryPlaceTemplatesFromGlobals(
            isMainFormLive: true,
            getCurrentTemplate: () => { templateQueried = true; return AssetTemplate.Null; },
            archiveManager: null,
            deleteMarkersAfterPlacing: true,
            onPlaced: () => onPlacedCalled = true));

        Assert.False(templateQueried);
        Assert.False(onPlacedCalled);
        Assert.Equal(5, connector.CurrentPositions.Count);
        Assert.Same(hostA, connector.CurrentMarkerA);
        Assert.Same(hostB, connector.CurrentMarkerB);
    }

    #endregion

    #region MainForm_DisplayMenu Guards and Post-Modal Color Helper

    [Fact]
    public void MainForm_EvaluateRendererLive_DistinguishesLiveRendererFromDeviceLossAndTeardown()
    {
        var disposedRenderer = CreateRenderer(disposed: true, hasDevice: true);
        var deviceLostRenderer = CreateRenderer(disposed: false, deviceLost: true, hasDevice: true);
        var noDeviceRenderer = CreateRenderer(disposed: false, deviceLost: false, hasDevice: false);
        var readyRenderer = CreateRenderer(disposed: false, deviceLost: false, hasDevice: true);

        // Null or disposed renderer
        Assert.False(MainForm.EvaluateRendererLive(false, false, null));
        Assert.False(MainForm.EvaluateRendererDeviceReady(false, false, null));
        Assert.False(MainForm.EvaluateRendererLive(false, false, disposedRenderer));
        Assert.False(MainForm.EvaluateRendererDeviceReady(false, false, disposedRenderer));

        // Transient device loss: renderer is still live, only device is not ready.
        Assert.True(MainForm.EvaluateRendererLive(false, false, deviceLostRenderer));
        Assert.False(MainForm.EvaluateRendererDeviceReady(false, false, deviceLostRenderer));

        // Missing device: renderer is still live, only device is not ready.
        Assert.True(MainForm.EvaluateRendererLive(false, false, noDeviceRenderer));
        Assert.False(MainForm.EvaluateRendererDeviceReady(false, false, noDeviceRenderer));

        // Fully ready
        Assert.True(MainForm.EvaluateRendererLive(false, false, readyRenderer));
        Assert.True(MainForm.EvaluateRendererDeviceReady(false, false, readyRenderer));

        // Disposed or disposing MainForm blocks both
        Assert.False(MainForm.EvaluateRendererLive(true, false, readyRenderer));
        Assert.False(MainForm.EvaluateRendererDeviceReady(true, false, readyRenderer));
        Assert.False(MainForm.EvaluateRendererLive(false, true, readyRenderer));
        Assert.False(MainForm.EvaluateRendererDeviceReady(false, true, readyRenderer));
    }

    [Fact]
    public void MainForm_TryGetLiveRendererAssets_GuardsNullDisposedNullAssetsAndLiveStates()
    {
        var disposedRenderer = CreateRenderer(disposed: true, hasAssets: true);
        var noAssetsRenderer = CreateRenderer(disposed: false, hasAssets: false);
        var deviceLostWithAssetsRenderer = CreateRenderer(disposed: false, deviceLost: true, hasAssets: true);
        var readyRenderer = CreateRenderer(disposed: false, deviceLost: false, hasAssets: true);

        // Null renderer
        Assert.False(MainForm.TryGetLiveRendererAssets(false, false, null, out SharpRenderer activeRenderer));
        Assert.Null(activeRenderer);

        // Disposed renderer
        Assert.False(MainForm.TryGetLiveRendererAssets(false, false, disposedRenderer, out activeRenderer));
        Assert.Null(activeRenderer);

        // Live renderer with null Assets
        Assert.False(MainForm.TryGetLiveRendererAssets(false, false, noAssetsRenderer, out activeRenderer));
        Assert.Null(activeRenderer);

        // Disposed or disposing form blocks even when renderer and Assets are live
        Assert.False(MainForm.TryGetLiveRendererAssets(true, false, readyRenderer, out activeRenderer));
        Assert.Null(activeRenderer);
        Assert.False(MainForm.TryGetLiveRendererAssets(false, true, readyRenderer, out activeRenderer));
        Assert.Null(activeRenderer);

        // Live renderer with Assets succeeds (including during transient device loss)
        Assert.True(MainForm.TryGetLiveRendererAssets(false, false, deviceLostWithAssetsRenderer, out activeRenderer));
        Assert.Same(deviceLostWithAssetsRenderer, activeRenderer);

        Assert.True(MainForm.TryGetLiveRendererAssets(false, false, readyRenderer, out activeRenderer));
        Assert.Same(readyRenderer, activeRenderer);
    }

    [Fact]
    public void MainForm_TryPickAndApplyRendererColorCore_GuardsPreAndPostModalStateAndPassesOwner()
    {
        var ownerWindow = new StubWindow(new IntPtr(777));

        // 1. Pre-modal guard blocks when renderer is unavailable.
        bool getCalled = false;
        bool pickCalled = false;
        bool applyCalled = false;

        Assert.False(MainForm.TryPickAndApplyRendererColorCore(
            isRendererLive: () => false,
            getRenderer: () => null,
            owner: ownerWindow,
            getInitialColor: _ => { getCalled = true; return Vector4.One; },
            pickColor: (_, _) => { pickCalled = true; return (DialogResult.OK, Color.Red); },
            applyColor: (_, _) => applyCalled = true));
        Assert.False(getCalled);
        Assert.False(pickCalled);
        Assert.False(applyCalled);

        // 2. Dialog cancel passes owner and skips applyColor.
        var renderer = CreateRenderer(deviceLost: true); // Live even during transient device loss.
        IWin32Window observedOwner = null;

        Assert.False(MainForm.TryPickAndApplyRendererColorCore(
            isRendererLive: () => MainForm.EvaluateRendererLive(false, false, renderer),
            getRenderer: () => renderer,
            owner: ownerWindow,
            getInitialColor: r => r.selectedColor,
            pickColor: (_, owner) => { observedOwner = owner; return (DialogResult.Cancel, Color.Blue); },
            applyColor: (_, _) => applyCalled = true));
        Assert.Same(ownerWindow, observedOwner);
        Assert.False(applyCalled);

        // 3. Renderer disposed while modal dialog is open skips applyColor.
        Assert.False(MainForm.TryPickAndApplyRendererColorCore(
            isRendererLive: () => MainForm.EvaluateRendererLive(false, false, renderer),
            getRenderer: () => renderer,
            owner: ownerWindow,
            getInitialColor: r => r.selectedColor,
            pickColor: (_, owner) =>
            {
                observedOwner = owner;
                RendererDisposedField.SetValue(renderer, true);
                return (DialogResult.OK, Color.Green);
            },
            applyColor: (_, _) => applyCalled = true));
        Assert.Same(ownerWindow, observedOwner);
        Assert.False(applyCalled);

        // 4. MainForm disposed while modal dialog is open skips applyColor.
        var closingRenderer = CreateRenderer();
        bool formDisposed = false;

        Assert.False(MainForm.TryPickAndApplyRendererColorCore(
            isRendererLive: () => MainForm.EvaluateRendererLive(formDisposed, false, closingRenderer),
            getRenderer: () => closingRenderer,
            owner: ownerWindow,
            getInitialColor: r => r.normalColor,
            pickColor: (_, owner) =>
            {
                observedOwner = owner;
                formDisposed = true;
                return (DialogResult.OK, Color.Yellow);
            },
            applyColor: (_, _) => applyCalled = true));
        Assert.Same(ownerWindow, observedOwner);
        Assert.False(applyCalled);

        // 5. Live before and after with DialogResult.OK applies color and passes owner.
        var okRenderer = CreateRenderer(deviceLost: true);
        Color appliedColor = Color.Empty;

        Assert.True(MainForm.TryPickAndApplyRendererColorCore(
            isRendererLive: () => MainForm.EvaluateRendererLive(false, false, okRenderer),
            getRenderer: () => okRenderer,
            owner: ownerWindow,
            getInitialColor: r => r.mvptColor,
            pickColor: (_, owner) => { observedOwner = owner; return (DialogResult.OK, Color.Cyan); },
            applyColor: (r, color) => { appliedColor = color; r.SetMvptColor(color); }));
        Assert.Same(ownerWindow, observedOwner);
        Assert.Equal(Color.Cyan, appliedColor);
    }

    [Fact]
    public void MainForm_DisplayToggleHelpers_RevertCheckOnClickAndSkipManualToggleWhenBlocked()
    {
        // CheckOnClick=true item: WinForms toggles Checked from true -> false before Click;
        // when guard blocks, TryApplyCheckOnClickToggle reverts Checked back to true and skips apply.
        bool checkOnClickChecked = false;
        bool applied = false;

        Assert.False(MainForm.TryApplyCheckOnClickToggle(
            isAvailable: false,
            getChecked: () => checkOnClickChecked,
            setChecked: v => checkOnClickChecked = v,
            apply: _ => applied = true));
        Assert.True(checkOnClickChecked);
        Assert.False(applied);

        // When available (e.g. IsRendererLive during transient device loss), CheckOnClick applies new state.
        checkOnClickChecked = false;
        var renderer = CreateRenderer(deviceLost: true, hasVisibility: true, hasSceneState: true);
        Assert.True(MainForm.TryApplyCheckOnClickToggle(
            isAvailable: MainForm.EvaluateRendererLive(false, false, renderer) && renderer.Visibility != null,
            getChecked: () => checkOnClickChecked,
            setChecked: v => checkOnClickChecked = v,
            apply: isChecked => renderer.Visibility.LightKitHidden = !isChecked));
        Assert.False(checkOnClickChecked);
        Assert.True(renderer.Visibility.LightKitHidden);

        // Manual-toggle item (CheckOnClick=false): when guard blocks, Checked is not mutated and apply is skipped.
        bool manualChecked = false;
        applied = false;

        Assert.False(MainForm.TryApplyManualToggle(
            isAvailable: false,
            getChecked: () => manualChecked,
            setChecked: v => manualChecked = v,
            apply: _ => applied = true));
        Assert.False(manualChecked);
        Assert.False(applied);

        // When available, manual toggle flips Checked and applies new state.
        Assert.True(MainForm.TryApplyManualToggle(
            isAvailable: MainForm.EvaluateRendererLive(false, false, renderer) && renderer.SceneState != null,
            getChecked: () => manualChecked,
            setChecked: v => manualChecked = v,
            apply: isChecked => renderer.SceneState.RenderBasedOnLodt = isChecked));
        Assert.True(manualChecked);
        Assert.True(renderer.SceneState.RenderBasedOnLodt);
    }

    #endregion

    #region MainForm_Keybinds Lifecycle and Readiness Guards

    [Fact]
    public void MainForm_TryApplyCursorShape_SkipsCursorAccessWhenOwnerNotLiveAndAppliesWhenLive()
    {
        bool defaultQueried = false;
        bool crosshairQueried = false;
        bool currentQueried = false;
        bool cursorSet = false;

        // Disposing/disposed owner must never read or write owner.Cursor.
        Assert.False(MainForm.TryApplyCursorShape(
            isOwnerLive: false,
            ViewportCursorShape.Crosshair,
            getDefaultCursor: () => { defaultQueried = true; return "default"; },
            getCrosshairCursor: () => { crosshairQueried = true; return "cross"; },
            getCurrentCursor: () => { currentQueried = true; return "default"; },
            setCursor: _ => cursorSet = true));
        Assert.False(defaultQueried);
        Assert.False(crosshairQueried);
        Assert.False(currentQueried);
        Assert.False(cursorSet);

        // Live owner updates cursor only when shape differs from current cursor.
        string current = "default";
        int setCount = 0;

        Assert.True(MainForm.TryApplyCursorShape(
            isOwnerLive: true,
            ViewportCursorShape.Crosshair,
            () => "default",
            () => "cross",
            () => current,
            c => { current = c; setCount++; }));
        Assert.Equal("cross", current);
        Assert.Equal(1, setCount);

        // Setting the same shape again does not redundantly write owner.Cursor.
        Assert.True(MainForm.TryApplyCursorShape(
            isOwnerLive: true,
            ViewportCursorShape.Crosshair,
            () => "default",
            () => "cross",
            () => current,
            c => { current = c; setCount++; }));
        Assert.Equal(1, setCount);

        // Restoring default cursor shape updates owner.Cursor back to default.
        Assert.True(MainForm.TryApplyCursorShape(
            isOwnerLive: true,
            ViewportCursorShape.Default,
            () => "default",
            () => "cross",
            () => current,
            c => { current = c; setCount++; }));
        Assert.Equal("default", current);
        Assert.Equal(2, setCount);
    }

    [Fact]
    public void MainForm_EvaluateViewportAndCameraReadiness_DistinguishesLifecycleStates()
    {
        var disposedRenderer = CreateRenderer(disposed: true, hasCamera: true, hasAssets: true);
        var noCameraRenderer = CreateRenderer(disposed: false, hasCamera: false, hasAssets: true);
        var noAssetsRenderer = CreateRenderer(disposed: false, hasCamera: true, hasAssets: false);
        var readyRenderer = CreateRenderer(disposed: false, hasCamera: true, hasAssets: true);
        var gizmoManager = (GizmoManager)RuntimeHelpers.GetUninitializedObject(typeof(GizmoManager));

        // Camera readiness requires live form, live renderer, and non-null Camera.
        Assert.False(MainForm.EvaluateRendererCameraReady(false, false, null));
        Assert.False(MainForm.EvaluateRendererCameraReady(false, false, disposedRenderer));
        Assert.False(MainForm.EvaluateRendererCameraReady(false, false, noCameraRenderer));
        Assert.False(MainForm.EvaluateRendererCameraReady(true, false, readyRenderer));
        Assert.False(MainForm.EvaluateRendererCameraReady(false, true, readyRenderer));
        Assert.True(MainForm.EvaluateRendererCameraReady(false, false, readyRenderer));

        // Assets readiness requires live form, live renderer, and non-null Assets.
        Assert.False(MainForm.EvaluateRendererAssetsReady(false, false, null));
        Assert.False(MainForm.EvaluateRendererAssetsReady(false, false, disposedRenderer));
        Assert.False(MainForm.EvaluateRendererAssetsReady(false, false, noAssetsRenderer));
        Assert.False(MainForm.EvaluateRendererAssetsReady(true, false, readyRenderer));
        Assert.False(MainForm.EvaluateRendererAssetsReady(false, true, readyRenderer));
        Assert.True(MainForm.EvaluateRendererAssetsReady(false, false, readyRenderer));

        // Viewport input readiness requires handle-ready renderPanel, live form/renderer, and non-null GizmoManager.
        Assert.False(MainForm.EvaluateViewportInputReady(false, false, renderPanelHandleReady: false, readyRenderer, gizmoManager));
        Assert.False(MainForm.EvaluateViewportInputReady(true, false, renderPanelHandleReady: true, readyRenderer, gizmoManager));
        Assert.False(MainForm.EvaluateViewportInputReady(false, true, renderPanelHandleReady: true, readyRenderer, gizmoManager));
        Assert.False(MainForm.EvaluateViewportInputReady(false, false, renderPanelHandleReady: true, null, gizmoManager));
        Assert.False(MainForm.EvaluateViewportInputReady(false, false, renderPanelHandleReady: true, disposedRenderer, gizmoManager));
        Assert.False(MainForm.EvaluateViewportInputReady(false, false, renderPanelHandleReady: true, readyRenderer, null));
        Assert.True(MainForm.EvaluateViewportInputReady(false, false, renderPanelHandleReady: true, readyRenderer, gizmoManager));
    }

    [Fact]
    public void MainForm_CompleteScreenUnclicked_FinishesGizmoMovementEvenWithoutRenderPanelHandle()
    {
        // Null gizmoManager exits cleanly without calling any callbacks.
        bool finished = false;
        bool resumed = false;
        MainForm.CompleteScreenUnclicked(
            hasGizmoManager: false,
            isMovingGizmo: () => true,
            finishGizmoMovement: () => finished = true,
            isFlyMode: true,
            canResumeFlyMode: true,
            resumeFlyMode: () => resumed = true);
        Assert.False(finished);
        Assert.False(resumed);

        // Non-null gizmoManager still finishes gizmo movement even when renderPanel lacks a handle,
        // while skipping renderPanel.PointToClient / fly-mode resume.
        MainForm.CompleteScreenUnclicked(
            hasGizmoManager: true,
            isMovingGizmo: () => true,
            finishGizmoMovement: () => finished = true,
            isFlyMode: true,
            canResumeFlyMode: false,
            resumeFlyMode: () => resumed = true);
        Assert.True(finished);
        Assert.False(resumed);

        // Live handle-ready renderPanel resumes fly mode after finishing gizmo drag.
        finished = false;
        resumed = false;
        MainForm.CompleteScreenUnclicked(
            hasGizmoManager: true,
            isMovingGizmo: () => true,
            finishGizmoMovement: () => finished = true,
            isFlyMode: true,
            canResumeFlyMode: true,
            resumeFlyMode: () => resumed = true);
        Assert.True(finished);
        Assert.True(resumed);

        // When not moving a gizmo, finish still runs and fly-mode resume is skipped.
        finished = false;
        resumed = false;
        MainForm.CompleteScreenUnclicked(
            hasGizmoManager: true,
            isMovingGizmo: () => false,
            finishGizmoMovement: () => finished = true,
            isFlyMode: true,
            canResumeFlyMode: true,
            resumeFlyMode: () => resumed = true);
        Assert.True(finished);
        Assert.False(resumed);
    }

    #endregion
}
