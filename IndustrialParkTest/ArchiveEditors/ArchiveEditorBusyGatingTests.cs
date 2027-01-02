using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveEditorBusyGatingTests
{
    private sealed class FakeWorkspaceEditor
    {
        public string Name { get; init; }
        public bool Targeted { get; set; }
        public bool HasArchive { get; set; } = true;
        public bool IsBusyOrClosing { get; set; }
        public List<AssetHost> Hosts { get; } = [];
        public List<AssetHost> SelectedHosts { get; } = [];
        public List<uint> RemovedIds { get; } = [];
        public List<AssetHost> HeaderEditedHosts { get; } = [];
        public int TransactionScopeCount { get; private set; }
        public int PropertyBatchCount { get; private set; }
        public int PasteCount { get; set; }
        public int UnhideAllCount { get; set; }
        public int ClearSelectionCount { get; set; }
        public List<HashSet<AssetHost>> HideCalls { get; } = [];
        public List<HashSet<AssetHost>> UnhideCalls { get; } = [];
        public List<IReadOnlyList<AssetHost>> SetSelectedCalls { get; } = [];

        public IDisposable BeginTransaction()
        {
            TransactionScopeCount++;
            return new NoOpDisposable();
        }

        public IDisposable BeginPropertyBatch()
        {
            PropertyBatchCount++;
            return new NoOpDisposable();
        }

        private sealed class NoOpDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }

    private sealed class RecordingReversibleAction(Action onUndo, Action onRedo) : IReversibleAction
    {
        public void Undo() => onUndo?.Invoke();
        public void Redo() => onRedo?.Invoke();
    }

    private static AssetHost CreateTestHost(string name, uint id)
    {
        var slide = new SlidePropertyAsset
        {
            Name = name,
            Id = new AssetId(id)
        };
        return AssetHost.FromEvilHop(slide, GameVersion.Incredibles, Platform.GameCube);
    }

    #region ArchiveEditorDockingController Enabled State Sync

    [Fact]
    public void DockingController_ResolveAndApplyEnabledState_PreservesAndUpdatesStateAcrossDockAndUndock()
    {
        bool containerEnabled = true;
        int applyCalls = 0;

        // Pre-dock disable: requestedEnabled = false
        bool tracked = ArchiveEditorDockingController.ResolveAndApplyEnabledState(
            currentEnabled: true,
            requestedEnabled: false,
            isContainerDisposed: false,
            value =>
            {
                containerEnabled = value;
                applyCalls++;
            });

        Assert.False(tracked);
        Assert.False(containerEnabled);
        Assert.Equal(1, applyCalls);

        // Dock without explicit override preserves disabled state
        tracked = ArchiveEditorDockingController.ResolveAndApplyEnabledState(
            currentEnabled: tracked,
            requestedEnabled: null,
            isContainerDisposed: false,
            value =>
            {
                containerEnabled = value;
                applyCalls++;
            });

        Assert.False(tracked);
        Assert.False(containerEnabled);
        Assert.Equal(2, applyCalls);

        // Return to idle re-enables container
        tracked = ArchiveEditorDockingController.ResolveAndApplyEnabledState(
            currentEnabled: tracked,
            requestedEnabled: true,
            isContainerDisposed: false,
            value =>
            {
                containerEnabled = value;
                applyCalls++;
            });

        Assert.True(tracked);
        Assert.True(containerEnabled);
        Assert.Equal(3, applyCalls);

        // Teardown with disposed container updates tracked state without touching disposed control
        tracked = ArchiveEditorDockingController.ResolveAndApplyEnabledState(
            currentEnabled: tracked,
            requestedEnabled: false,
            isContainerDisposed: true,
            value =>
            {
                containerEnabled = value;
                applyCalls++;
            });

        Assert.False(tracked);
        Assert.Equal(3, applyCalls);
    }

    #endregion

    #region ArchiveEditorShortcutRouter Busy Gating

    [Theory]
    [InlineData(Keys.Y, Keys.Control)]
    [InlineData(Keys.Z, Keys.Control | Keys.Shift)]
    [InlineData(Keys.Z, Keys.Control)]
    [InlineData(Keys.N, Keys.Control)]
    [InlineData(Keys.O, Keys.Control)]
    [InlineData(Keys.W, Keys.Control)]
    [InlineData(Keys.Delete, Keys.None)]
    [InlineData(Keys.S, Keys.Control)]
    [InlineData(Keys.I, Keys.Control)]
    [InlineData(Keys.D, Keys.Control)]
    [InlineData(Keys.C, Keys.Control)]
    [InlineData(Keys.V, Keys.Control)]
    [InlineData(Keys.G, Keys.Control)]
    [InlineData(Keys.H, Keys.Control)]
    [InlineData(Keys.A, Keys.Control)]
    [InlineData(Keys.F, Keys.Control)]
    public void ShortcutRouter_Resolve_ReturnsNone_WhenBusyOrClosing(Keys keyCode, Keys modifiers)
    {
        ArchiveEditorShortcutAction busyAction = ArchiveEditorShortcutRouter.Resolve(
            keyCode,
            modifiers,
            hasArchive: true,
            isSearchBoxFocused: false,
            isHandled: false,
            isBusyOrClosing: true);

        ArchiveEditorShortcutAction idleAction = ArchiveEditorShortcutRouter.Resolve(
            keyCode,
            modifiers,
            hasArchive: true,
            isSearchBoxFocused: false,
            isHandled: false,
            isBusyOrClosing: false);

        Assert.Equal(ArchiveEditorShortcutAction.None, busyAction);
        Assert.NotEqual(ArchiveEditorShortcutAction.None, idleAction);
    }

    #endregion

    #region ArchiveEditorAsyncGuard Synchronous Mutation Guards

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, false, false)]
    public void AsyncGuard_CanMutateSynchronously_EvaluatesBusyAndArchiveState(
        bool isBusyOrClosing,
        bool requireArchive,
        bool hasArchive,
        bool expected)
    {
        Assert.Equal(expected, ArchiveEditorAsyncGuard.CanMutateSynchronously(isBusyOrClosing, requireArchive, hasArchive));
    }

    [Fact]
    public void AsyncGuard_RunGuardedMutation_ExecutesOnlyWhenIdleAndValid()
    {
        int calls = 0;

        Assert.False(ArchiveEditorAsyncGuard.RunGuardedMutation(
            isBusyOrClosing: true,
            requireArchive: true,
            hasArchive: true,
            () => calls++));

        Assert.False(ArchiveEditorAsyncGuard.RunGuardedMutation(
            isBusyOrClosing: false,
            requireArchive: true,
            hasArchive: false,
            () => calls++));

        Assert.False(ArchiveEditorAsyncGuard.RunGuardedMutation(
            isBusyOrClosing: false,
            requireArchive: true,
            hasArchive: true,
            mutation: null));

        Assert.Equal(0, calls);

        Assert.True(ArchiveEditorAsyncGuard.RunGuardedMutation(
            isBusyOrClosing: false,
            requireArchive: true,
            hasArchive: true,
            () => calls++));

        Assert.Equal(1, calls);
    }

    [Fact]
    public void AsyncGuard_TryRunGuardedMutation_ReturnsResultOnlyWhenIdleAndValid()
    {
        Assert.False(ArchiveEditorAsyncGuard.TryRunGuardedMutation(
            isBusyOrClosing: true,
            requireArchive: true,
            hasArchive: true,
            () => 42,
            out int busyResult));
        Assert.Equal(0, busyResult);

        Assert.True(ArchiveEditorAsyncGuard.TryRunGuardedMutation(
            isBusyOrClosing: false,
            requireArchive: true,
            hasArchive: true,
            () => 42,
            out int idleResult));
        Assert.Equal(42, idleResult);
    }

    #endregion

    #region ArchiveWorkspaceCoordinator Busy Filtering

    [Fact]
    public void WorkspaceCoordinator_GetTargetArchiveEditor_SkipsBusyOrClosingEditors()
    {
        var busyTarget = new FakeWorkspaceEditor { Name = "busy", Targeted = true, HasArchive = true, IsBusyOrClosing = true };
        var idleTarget = new FakeWorkspaceEditor { Name = "idle", Targeted = true, HasArchive = true, IsBusyOrClosing = false };

        Assert.Null(ArchiveWorkspaceCoordinator.GetTargetArchiveEditor(
            [busyTarget],
            e => e.Targeted,
            e => e.HasArchive,
            e => e.IsBusyOrClosing));

        Assert.Same(idleTarget, ArchiveWorkspaceCoordinator.GetTargetArchiveEditor(
            [busyTarget, idleTarget],
            e => e.Targeted,
            e => e.HasArchive,
            e => e.IsBusyOrClosing));
    }

    [Fact]
    public void WorkspaceCoordinator_PasteToTargetEditor_BlocksBusyTargetWithoutWarning()
    {
        var busyTarget = new FakeWorkspaceEditor { Name = "busy", Targeted = true, IsBusyOrClosing = true };
        bool warningShown = false;

        bool pasted = ArchiveWorkspaceMutationCoordinator.PasteToTargetEditor(
            () => busyTarget,
            e => e.PasteCount++,
            () => warningShown = true,
            e => e.IsBusyOrClosing);

        Assert.False(pasted);
        Assert.Equal(0, busyTarget.PasteCount);
        Assert.False(warningShown);
    }

    [Fact]
    public void WorkspaceCoordinator_OpenHeaderEditor_SkipsBusyEditorAndUsesIdleEditor()
    {
        var hostBusy = CreateTestHost("BUSY_HOST", 0x1001u);
        var hostIdle = CreateTestHost("IDLE_HOST", 0x1002u);

        var busyEditor = new FakeWorkspaceEditor { Name = "busy", IsBusyOrClosing = true };
        busyEditor.SelectedHosts.Add(hostBusy);

        var idleEditor = new FakeWorkspaceEditor { Name = "idle", IsBusyOrClosing = false };
        idleEditor.SelectedHosts.Add(hostIdle);

        bool opened = ArchiveWorkspaceMutationCoordinator.OpenHeaderEditor(
            [busyEditor, idleEditor],
            e => e.SelectedHosts.Count > 0,
            e => e.SelectedHosts,
            (e, h) => e.HeaderEditedHosts.Add(h),
            e => e.IsBusyOrClosing);

        Assert.True(opened);
        Assert.Empty(busyEditor.HeaderEditedHosts);
        Assert.Same(hostIdle, Assert.Single(idleEditor.HeaderEditedHosts));
    }

    [Fact]
    public void WorkspaceCoordinator_DeleteHosts_SkipsBusyEditorAndDeletesFromIdleEditor()
    {
        var hostBusy = CreateTestHost("BUSY_DEL", 0x2001u);
        var hostIdle = CreateTestHost("IDLE_DEL", 0x2002u);

        var busyEditor = new FakeWorkspaceEditor { Name = "busy", IsBusyOrClosing = true };
        busyEditor.Hosts.Add(hostBusy);

        var idleEditor = new FakeWorkspaceEditor { Name = "idle", IsBusyOrClosing = false };
        idleEditor.Hosts.Add(hostIdle);

        ArchiveWorkspaceMutationCoordinator.DeleteHosts(
            [hostBusy, hostIdle],
            host => ReferenceEquals(host, hostBusy) ? busyEditor : idleEditor,
            e => e.BeginTransaction(),
            (e, ids) => e.RemovedIds.AddRange(ids),
            e => e.IsBusyOrClosing);

        Assert.Equal(0, busyEditor.TransactionScopeCount);
        Assert.Empty(busyEditor.RemovedIds);
        Assert.Equal(1, idleEditor.TransactionScopeCount);
        Assert.Equal([hostIdle.AssetID], idleEditor.RemovedIds);
    }

    [Fact]
    public void WorkspaceCoordinator_DropSelectedAssets_SkipsBusyEditorAndDropsIdleEditor()
    {
        var hostBusy = CreateTestHost("BUSY_DROP", 0x3001u);
        var hostIdle = CreateTestHost("IDLE_DROP", 0x3002u);

        var busyEditor = new FakeWorkspaceEditor { Name = "busy", IsBusyOrClosing = true };
        busyEditor.SelectedHosts.Add(hostBusy);

        var idleEditor = new FakeWorkspaceEditor { Name = "idle", IsBusyOrClosing = false };
        idleEditor.SelectedHosts.Add(hostIdle);

        var dropped = new List<AssetHost>();
        int invalidateCalls = 0;

        ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(
            [busyEditor, idleEditor],
            e => e.BeginPropertyBatch(),
            e => e.SelectedHosts,
            hosts => dropped.AddRange(hosts),
            () => invalidateCalls++,
            e => e.IsBusyOrClosing);

        Assert.Equal(0, busyEditor.PropertyBatchCount);
        Assert.Equal(1, idleEditor.PropertyBatchCount);
        Assert.Same(hostIdle, Assert.Single(dropped));
        Assert.Equal(1, invalidateCalls);

        // When only busy editors exist, DropSelectedAssets must be a complete no-op.
        dropped.Clear();
        ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(
            [busyEditor],
            e => e.BeginPropertyBatch(),
            e => e.SelectedHosts,
            hosts => dropped.AddRange(hosts),
            () => invalidateCalls++,
            e => e.IsBusyOrClosing);

        Assert.Empty(dropped);
        Assert.Equal(1, invalidateCalls);
    }

    [Fact]
    public void WorkspaceCoordinator_ToggleHideSelectedHosts_SkipsBusyEditorOnHideAndUnhide()
    {
        var hostBusy = CreateTestHost("BUSY_HIDE", 0x4001u);
        var hostIdle = CreateTestHost("IDLE_HIDE", 0x4002u);

        var busyEditor = new FakeWorkspaceEditor { Name = "busy", IsBusyOrClosing = true };
        busyEditor.Hosts.Add(hostBusy);
        busyEditor.SelectedHosts.Add(hostBusy);

        var idleEditor = new FakeWorkspaceEditor { Name = "idle", IsBusyOrClosing = false };
        idleEditor.Hosts.Add(hostIdle);
        idleEditor.SelectedHosts.Add(hostIdle);

        HashSet<AssetHost> latestHidden = null;

        // Hide: only idleEditor's host is hidden.
        ArchiveWorkspaceVisibilityCoordinator.ToggleHideSelectedHosts(
            [busyEditor, idleEditor],
            ref latestHidden,
            e => e.SelectedHosts,
            (e, h) => e.Hosts.Contains(h),
            (e, set) =>
            {
                e.HideCalls.Add([.. set]);
                e.SelectedHosts.Clear();
            },
            (e, set) => e.UnhideCalls.Add([.. set]),
            (e, subset) => e.SetSelectedCalls.Add(subset),
            e => e.IsBusyOrClosing);

        Assert.False(hostBusy.IsInvisible);
        Assert.True(hostIdle.IsInvisible);
        Assert.Empty(busyEditor.HideCalls);
        Assert.Single(idleEditor.HideCalls);

        // Now mark hostBusy as previously hidden too, keep busyEditor busy, and unhide:
        // only idleEditor's host should be unhidden; busyEditor's host remains untouched.
        hostBusy.IsInvisible = true;
        latestHidden.Add(hostBusy);

        ArchiveWorkspaceVisibilityCoordinator.ToggleHideSelectedHosts(
            [busyEditor, idleEditor],
            ref latestHidden,
            e => e.SelectedHosts,
            (e, h) => e.Hosts.Contains(h),
            (e, set) => e.HideCalls.Add([.. set]),
            (e, set) => e.UnhideCalls.Add([.. set]),
            (e, subset) => e.SetSelectedCalls.Add(subset),
            e => e.IsBusyOrClosing);

        Assert.True(hostBusy.IsInvisible);
        Assert.False(hostIdle.IsInvisible);
        Assert.Empty(busyEditor.UnhideCalls);
        Assert.Single(idleEditor.UnhideCalls);
        Assert.NotNull(latestHidden);
        Assert.Same(hostBusy, Assert.Single(latestHidden));
    }

    [Fact]
    public void WorkspaceCoordinator_UnhideAllAndPlaceTemplatesAt_SkipBusyEditors()
    {
        var busyEditor = new FakeWorkspaceEditor { Name = "busy", Targeted = true, HasArchive = true, IsBusyOrClosing = true };
        var idleEditor = new FakeWorkspaceEditor { Name = "idle", Targeted = false, HasArchive = true, IsBusyOrClosing = false };

        bool unhid = ArchiveWorkspaceVisibilityCoordinator.UnhideAllAssets(
            [busyEditor, idleEditor],
            e => e.HasArchive,
            e =>
            {
                e.UnhideAllCount++;
                return true;
            },
            e => e.IsBusyOrClosing);

        Assert.True(unhid);
        Assert.Equal(0, busyEditor.UnhideAllCount);
        Assert.Equal(1, idleEditor.UnhideAllCount);

        // PlaceTemplatesAt targeting a busy editor is blocked without warning.
        bool warningShown = false;
        int placeCalls = 0;
        bool placedOnBusy = ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
            [busyEditor, idleEditor],
            AssetTemplate.Marker,
            [Vector3.Zero],
            () => busyEditor,
            () => warningShown = true,
            (_, _, _) =>
            {
                placeCalls++;
                return [CreateTestHost("PLACED", 0x5001u)];
            },
            e => e.HasArchive,
            e => e.ClearSelectionCount++,
            e => e.IsBusyOrClosing);

        Assert.False(placedOnBusy);
        Assert.False(warningShown);
        Assert.Equal(0, placeCalls);
        Assert.Equal(0, idleEditor.ClearSelectionCount);

        // PlaceTemplatesAt targeting idleEditor succeeds and does not clear selection on busyEditor.
        bool placedOnIdle = ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
            [busyEditor, idleEditor],
            AssetTemplate.Marker,
            [Vector3.Zero],
            () => idleEditor,
            () => warningShown = true,
            (_, _, _) =>
            {
                placeCalls++;
                return [CreateTestHost("PLACED_IDLE", 0x5002u)];
            },
            e => e.HasArchive,
            e => e.ClearSelectionCount++,
            e => e.IsBusyOrClosing);

        Assert.True(placedOnIdle);
        Assert.Equal(1, placeCalls);
        Assert.Equal(0, busyEditor.ClearSelectionCount);
    }

    #endregion

    #region UndoBuffer Target Busy Checks

    [Fact]
    public void UndoBuffer_BlocksUndoAndRedo_WhenTargetIsBusyOrClosing_AndResumesWhenIdle()
    {
        bool targetBusy = false;
        var undoBuffer = new UndoBuffer(
            UndoBuffer.DefaultMaxActionCount,
            UndoBuffer.DefaultMaxSerializedBytes,
            diagnosticCallback: null,
            isTargetBusyOrClosing: _ => targetBusy);

        int undoCount = 0;
        int redoCount = 0;
        int changedCount = 0;
        int actionUndoneCount = 0;
        int actionRedoneCount = 0;

        undoBuffer.Changed += () => changedCount++;
        undoBuffer.ActionUndone += _ => actionUndoneCount++;
        undoBuffer.ActionRedone += _ => actionRedoneCount++;

        undoBuffer.AddAction(new MultiAction(null, [new RecordingReversibleAction(() => undoCount++, () => redoCount++)]));
        changedCount = 0;

        // While busy: CanUndo is false and Undo() is a no-op.
        targetBusy = true;
        Assert.False(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
        undoBuffer.Undo();
        Assert.Equal(0, undoCount);
        Assert.Equal(0, changedCount);
        Assert.Equal(0, actionUndoneCount);

        // Return to idle: Undo() succeeds.
        targetBusy = false;
        Assert.True(undoBuffer.CanUndo);
        undoBuffer.Undo();
        Assert.Equal(1, undoCount);
        Assert.Equal(1, changedCount);
        Assert.Equal(1, actionUndoneCount);
        Assert.False(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);

        // While busy again: CanRedo is false and Redo() is a no-op.
        targetBusy = true;
        Assert.False(undoBuffer.CanRedo);
        undoBuffer.Redo();
        Assert.Equal(0, redoCount);
        Assert.Equal(1, changedCount);
        Assert.Equal(0, actionRedoneCount);

        // Return to idle: Redo() succeeds.
        targetBusy = false;
        Assert.True(undoBuffer.CanRedo);
        undoBuffer.Redo();
        Assert.Equal(1, redoCount);
        Assert.Equal(2, changedCount);
        Assert.Equal(1, actionRedoneCount);
    }

    [Fact]
    public void UndoBuffer_AllowsUndoOfIdleEditorEntry_WhileDifferentEditorEntryIsBusy()
    {
        var busyAction = new MultiAction(null, [new RecordingReversibleAction(() => { }, () => { })]);
        int idleUndos = 0;
        var idleAction = new MultiAction(null, [new RecordingReversibleAction(() => idleUndos++, () => { })]);

        var undoBuffer = new UndoBuffer(
            UndoBuffer.DefaultMaxActionCount,
            UndoBuffer.DefaultMaxSerializedBytes,
            diagnosticCallback: null,
            isTargetBusyOrClosing: action => ReferenceEquals(action, busyAction));

        undoBuffer.AddAction(busyAction);
        undoBuffer.AddAction(idleAction);

        // Top action targets the idle editor, so undo is allowed.
        Assert.True(undoBuffer.CanUndo);
        undoBuffer.Undo();
        Assert.Equal(1, idleUndos);

        // Next action on stack targets the busy editor, so further undo is blocked, while redo of the idle entry remains allowed.
        Assert.False(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);
    }

    [Fact]
    public void ArchiveEditor_IsBusyOrClosing_DoesNotThrowOnUninitializedInstance_InUndoBuffer()
    {
        var uninitializedEditor = (ArchiveEditor)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));

        Assert.False(uninitializedEditor.IsBusyOrClosing);

        var undoBuffer = new UndoBuffer();
        undoBuffer.AddAction(new MultiAction(
            uninitializedEditor,
            [new RecordingReversibleAction(() => { }, () => { })]));

        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
    }

    #endregion

    #region Search Debounce Timer Teardown and Filter Guards

    private static Archive CreateHeadlessArchive() =>
        new(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UtcNow,
            string.Empty,
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

    private static void SetInstanceField<TTarget>(TTarget target, string fieldName, object value)
    {
        var field = typeof(TTarget).GetField(
            fieldName,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static readonly Action<Control, int> SetControlStateFlagDelegate = CreateSetControlStateFlagDelegate();

    private static Action<Control, int> CreateSetControlStateFlagDelegate()
    {
        var stateField = typeof(Control).GetField(
            "_state",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Unable to locate Control._state field.");

        var dm = new System.Reflection.Emit.DynamicMethod(
            "SetControlStateFlag",
            typeof(void),
            [typeof(Control), typeof(int)],
            typeof(Control),
            skipVisibility: true);
        var il = dm.GetILGenerator();
        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
        il.Emit(System.Reflection.Emit.OpCodes.Ldfld, stateField);
        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_1);
        il.Emit(System.Reflection.Emit.OpCodes.Or);
        il.Emit(System.Reflection.Emit.OpCodes.Stfld, stateField);
        il.Emit(System.Reflection.Emit.OpCodes.Ret);
        return (Action<Control, int>)dm.CreateDelegate(typeof(Action<Control, int>));
    }

    private static void SetControlStateFlag(Control control, int flagMask) =>
        SetControlStateFlagDelegate(control, flagMask);

    [Fact]
    public void SearchDebounce_UninitializedInstance_TeardownAndFilterCallsDoNotThrow()
    {
        var editor = (ArchiveEditor)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));

        Assert.False(editor.CanApplyAssetSearchFilter());

        var ex = Record.Exception((Action)(() =>
        {
            editor.StopFindAssetDebounceTimer();
            editor.DisposeEditorUiResources();
            editor.DisposeEditorUiResources();
            editor.textBoxFindAsset_TextChanged(null, EventArgs.Empty);
            editor.FindAssetDebounceTimer_Tick(null, EventArgs.Empty);
            editor.ApplyAssetSearchFilter();
        }));

        Assert.Null(ex);
    }

    [Fact]
    public async Task SearchDebounce_WhenBusy_GuardsTextChangedTickAndFilterExecution()
    {
        var editor = (ArchiveEditor)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
        var runner = new IndustrialPark.Other.Async.AsyncOperationRunner();
        var assetListController = new AssetListController();
        var archive = CreateHeadlessArchive();

        SetInstanceField(editor, "operationRunner", runner);
        SetInstanceField(editor, "assetListController", assetListController);
        editor.archive = archive;

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task activeOp = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(ct);
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task.WaitAsync(TestContext.Current.CancellationToken);

        try
        {
            Assert.True(editor.IsBusyOrClosing);
            Assert.False(editor.CanApplyAssetSearchFilter());

            var ex = Record.Exception((Action)(() =>
            {
                editor.textBoxFindAsset_TextChanged(null, EventArgs.Empty);
                editor.FindAssetDebounceTimer_Tick(null, EventArgs.Empty);
                editor.ApplyAssetSearchFilter();
            }));

            Assert.Null(ex);
            Assert.False(assetListController.IsSearchActive);
        }
        finally
        {
            release.TrySetResult();
            await activeOp;
            archive.Dispose();
            runner.Dispose();
        }
    }

    [Fact]
    public void SearchDebounce_WhenClosing_GuardsTextChangedTickAndFilterExecution()
    {
        var editor = (ArchiveEditor)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
        var coordinator = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => false,
            cancelOperations: null,
            cancelAndDrainAsync: null,
            disposeUiResources: editor.DisposeEditorUiResources,
            disposeArchiveAndSubscriptions: null,
            disposeCoordinators: null);
        var assetListController = new AssetListController();
        var archive = CreateHeadlessArchive();
        using var timer = new System.Windows.Forms.Timer { Interval = 150 };
        timer.Tick += editor.FindAssetDebounceTimer_Tick;

        SetInstanceField(editor, "teardownCoordinator", coordinator);
        SetInstanceField(editor, "assetListController", assetListController);
        SetInstanceField(editor, "findAssetDebounceTimer", timer);
        editor.archive = archive;

        try
        {
            coordinator.BeginClosing();

            Assert.True(editor.IsBusyOrClosing);
            Assert.False(editor.CanApplyAssetSearchFilter());

            var ex = Record.Exception((Action)(() =>
            {
                editor.textBoxFindAsset_TextChanged(null, EventArgs.Empty);
                editor.FindAssetDebounceTimer_Tick(null, EventArgs.Empty);
                editor.ApplyAssetSearchFilter();
                editor.DisposeEditorUiResources();
                editor.DisposeEditorUiResources();
            }));

            Assert.Null(ex);
            Assert.False(timer.Enabled);
            Assert.False(assetListController.IsSearchActive);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void SearchDebounce_WhenEditorDisposedOrDisposing_GuardsTextChangedTickAndFilterExecution()
    {
        // Control.States.Disposed = 0x00000800, Control.States.Disposing = 0x00001000
        const int ControlStateDisposed = 0x00000800;
        const int ControlStateDisposing = 0x00001000;

        foreach (int stateFlag in new[] { ControlStateDisposed, ControlStateDisposing })
        {
            var editor = (ArchiveEditor)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            var assetListController = new AssetListController();
            var archive = CreateHeadlessArchive();
            using var timer = new System.Windows.Forms.Timer { Interval = 150 };

            SetInstanceField(editor, "assetListController", assetListController);
            SetInstanceField(editor, "findAssetDebounceTimer", timer);
            editor.archive = archive;
            SetControlStateFlag(editor, stateFlag);

            try
            {
                Assert.True(editor.IsBusyOrClosing);
                Assert.False(editor.CanApplyAssetSearchFilter());

                var ex = Record.Exception((Action)(() =>
                {
                    editor.StopFindAssetDebounceTimer();
                    editor.SyncEditorUiEnabled(false);
                    editor.SyncEditorUiEnabled(true);
                    editor.textBoxFindAsset_TextChanged(null, EventArgs.Empty);
                    editor.FindAssetDebounceTimer_Tick(null, EventArgs.Empty);
                    editor.ApplyAssetSearchFilter();
                    editor.DisposeEditorUiResources();
                }));

                Assert.Null(ex);
                Assert.False(timer.Enabled);
                Assert.False(assetListController.IsSearchActive);
            }
            finally
            {
                archive.Dispose();
            }
        }
    }

    [Theory]
    [InlineData("assetListController")]
    [InlineData("textBoxFindAsset")]
    [InlineData("comboBoxLayers")]
    [InlineData("comboBoxLayerTypes")]
    [InlineData("comboBoxAssetTypes")]
    [InlineData("listViewAssets")]
    public void SearchDebounce_ApplyAssetSearchFilter_ReturnsSafelyWhenDependencyIsNullOrDisposed(string faultedField)
    {
        const int ControlStateDisposed = 0x00000800;

        var editor = (ArchiveEditor)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
        var archive = CreateHeadlessArchive();
        var assetListController = new AssetListController();
        var textBox = (TextBox)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(TextBox));
        var comboLayers = (ComboBox)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ComboBox));
        var comboLayerTypes = (ComboBox)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ComboBox));
        var comboAssetTypes = (ComboBox)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ComboBox));
        var listView = (AssetListView)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(AssetListView));

        editor.archive = archive;
        SetInstanceField(editor, "assetListController", assetListController);
        SetInstanceField(editor, "textBoxFindAsset", textBox);
        SetInstanceField(editor, "comboBoxLayers", comboLayers);
        SetInstanceField(editor, "comboBoxLayerTypes", comboLayerTypes);
        SetInstanceField(editor, "comboBoxAssetTypes", comboAssetTypes);
        SetInstanceField(editor, "listViewAssets", listView);

        try
        {
            Assert.True(editor.CanApplyAssetSearchFilter());

            // Case 1: null dependency
            SetInstanceField(editor, faultedField, null);
            Assert.False(editor.CanApplyAssetSearchFilter());
            Assert.Null(Record.Exception((Action)editor.ApplyAssetSearchFilter));

            // Case 2: disposed control (for control fields)
            Control controlToDispose = faultedField switch
            {
                "textBoxFindAsset" => textBox,
                "comboBoxLayers" => comboLayers,
                "comboBoxLayerTypes" => comboLayerTypes,
                "comboBoxAssetTypes" => comboAssetTypes,
                "listViewAssets" => listView,
                _ => null
            };

            if (controlToDispose != null)
            {
                SetControlStateFlag(controlToDispose, ControlStateDisposed);
                SetInstanceField(editor, faultedField, controlToDispose);
                Assert.True(controlToDispose.IsDisposed);
                Assert.False(editor.CanApplyAssetSearchFilter());
                Assert.Null(Record.Exception((Action)editor.ApplyAssetSearchFilter));
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    #endregion
}
