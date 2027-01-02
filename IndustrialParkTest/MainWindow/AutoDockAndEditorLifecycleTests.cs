using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

[Collection("Asset reference display")]
public class AutoDockAndEditorLifecycleTests
{
    private sealed class TestPayloadAsset(EvilHop.Common.AssetType type) : PayloadAsset(type)
    {
    }

    private sealed class ThrowingCloseInternalEditor : InternalEditor
    {
        public bool ThrowOnClose;
        public int CloseCallCount { get; private set; }

        public ThrowingCloseInternalEditor(AssetHost host) : base(host, null)
        {
        }

        public void RaiseDeactivateForTest() => OnDeactivate(EventArgs.Empty);

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            CloseCallCount++;
            if (ThrowOnClose)
                throw new InvalidOperationException("Simulated editor close failure.");

            base.OnFormClosing(e);
        }
    }

    private sealed class CountingReversibleAction(Action onUndo = null, Action onRedo = null) : IReversibleAction
    {
        public int UndoCount { get; private set; }
        public int RedoCount { get; private set; }

        public void Undo()
        {
            UndoCount++;
            onUndo?.Invoke();
        }

        public void Redo()
        {
            RedoCount++;
            onRedo?.Invoke();
        }
    }

    #region Pure auto-dock selection planner tests

    [Fact]
    public void PlanAutoDockedHosts_CapsAtMaxDockedEditors_RetainingTrailingHosts()
    {
        var hosts = Enumerable.Range(1, 50)
            .Select(i => CreateDockableTextHost((uint)(0x81000000 + i), $"TEXT_{i:D2}"))
            .ToList();

        var planned = AutoDockPlanner.PlanAutoDockedHosts(hosts);

        Assert.Equal(MainForm.MaxDockedEditors, planned.Count);
        for (int i = 0; i < MainForm.MaxDockedEditors; i++)
            Assert.Same(hosts[50 - MainForm.MaxDockedEditors + i], planned[i]);
    }

    [Fact]
    public void PlanAutoDockedHosts_ExcludesNonDockableAssetsWithoutConsumingSlots()
    {
        var dockable = Enumerable.Range(1, 19)
            .Select(i => CreateDockableTextHost((uint)(0x82000000 + i), $"TEXT_{i:D2}"))
            .ToList();

        var jspInfo = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.JSP) { Id = new AssetId(0x82000099u), Name = "JSP_INFO" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: AssetKind.JspInfo);
        dockable.Add(jspInfo);

        var nonDockable = new List<AssetHost>
        {
            CreateNonDockableHost(0x82100001u, EvilHop.Common.AssetType.Sound, AssetType.Sound, "SND_1"),
            CreateNonDockableHost(0x82100002u, EvilHop.Common.AssetType.StreamingSound, AssetType.StreamingSound, "SNDS_1"),
            CreateNonDockableHost(0x82100003u, EvilHop.Common.AssetType.Model, AssetType.Model, "MODL_1"),
            CreateNonDockableHost(0x82100004u, EvilHop.Common.AssetType.BSP, AssetType.BSP, "BSP_1"),
            CreateNonDockableHost(0x82100005u, EvilHop.Common.AssetType.JSP, AssetType.JSP, "JSP_1"),
            CreateNonDockableHost(0x82100006u, EvilHop.Common.AssetType.Sound, AssetType.Sound, "SND_2"),
            CreateNonDockableHost(0x82100007u, EvilHop.Common.AssetType.StreamingSound, AssetType.StreamingSound, "SNDS_2"),
            CreateNonDockableHost(0x82100008u, EvilHop.Common.AssetType.Model, AssetType.Model, "MODL_2"),
            CreateNonDockableHost(0x82100009u, EvilHop.Common.AssetType.BSP, AssetType.BSP, "BSP_2"),
            CreateNonDockableHost(0x8210000Au, EvilHop.Common.AssetType.JSP, AssetType.JSP, "JSP_2"),
        };

        // Interleave 20 dockable and 10 non-dockable hosts, plus nulls, with non-dockable hosts at the end.
        var mixed = new List<AssetHost>();
        for (int i = 0; i < dockable.Count; i++)
        {
            mixed.Add(dockable[i]);
            if (i < nonDockable.Count)
                mixed.Add(nonDockable[i]);
            if (i == 10)
                mixed.Add(null);
        }
        mixed.Add(nonDockable[0]);
        mixed.Add(nonDockable[4]);

        var planned = AutoDockPlanner.PlanAutoDockedHosts(mixed);

        Assert.Equal(MainForm.MaxDockedEditors, planned.Count);
        Assert.All(planned, h => Assert.True(InternalEditorActionHelper.CanDockAssetEditor(h)));
        Assert.Same(jspInfo, planned[^1]);
        for (int i = 0; i < MainForm.MaxDockedEditors; i++)
            Assert.Same(dockable[dockable.Count - MainForm.MaxDockedEditors + i], planned[i]);
    }

    [Fact]
    public void PlanAutoDockedHosts_DeduplicatesHostsAndUnderlyingAssets_PreservingTrailingOrder()
    {
        var textAsset = new TextAsset { Id = new AssetId(0x83000001u), Name = "SHARED_EVILHOP" };
        var evilHost1 = AssetHost.FromEvilHop(textAsset, GameVersion.BFBB, Platform.GameCube);
        var evilHost2 = AssetHost.FromEvilHop(textAsset, GameVersion.BFBB, Platform.GameCube);

        var legacyAsset = new DynaEnemyIN2Rat("SHARED_LEGACY", Vector3.Zero);
        var legacyHost1 = AssetHost.FromLegacy(legacyAsset, Platform.GameCube, 0);
        var legacyHost2 = AssetHost.FromLegacy(legacyAsset, Platform.GameCube, 0);

        var distinctHost = CreateDockableTextHost(0x83000003u, "DISTINCT");

        var input = new[] { evilHost1, legacyHost1, distinctHost, evilHost2, distinctHost, legacyHost2 };

        var planned = AutoDockPlanner.PlanAutoDockedHosts(input, maxDockedEditors: 15);

        Assert.Equal(3, planned.Count);
        Assert.Same(evilHost2, planned[0]);
        Assert.Same(distinctHost, planned[1]);
        Assert.Same(legacyHost2, planned[2]);

        var capped = AutoDockPlanner.PlanAutoDockedHosts(input, maxDockedEditors: 2);
        Assert.Equal(2, capped.Count);
        Assert.Same(distinctHost, capped[0]);
        Assert.Same(legacyHost2, capped[1]);
    }

    [Fact]
    public void PlanAutoDockedHosts_HandlesNullEmptyAndNonPositiveCap()
    {
        var host = CreateDockableTextHost(0x84000001u, "TEXT_1");

        Assert.Empty(AutoDockPlanner.PlanAutoDockedHosts(null));
        Assert.Empty(AutoDockPlanner.PlanAutoDockedHosts(Array.Empty<AssetHost>()));
        Assert.Empty(AutoDockPlanner.PlanAutoDockedHosts([host], maxDockedEditors: 0));
        Assert.Empty(AutoDockPlanner.PlanAutoDockedHosts([host], maxDockedEditors: -5));
    }

    [Fact]
    public void EvictOverflowDockedEditors_HandlesNullAndNegativeCap()
    {
        var ex1 = Record.Exception(() => MainForm.EvictOverflowDockedEditors(null, MainForm.MaxDockedEditors));
        Assert.Null(ex1);

        var ex2 = Record.Exception(() => MainForm.EvictOverflowDockedEditors(null, -1));
        Assert.Null(ex2);
    }

    [Fact]
    public void HandleEditorDeactivate_NullOrDisposedMainFormOrEditor_DoesNotThrow()
    {
        Assert.Null(Record.Exception(() => AssetEditorManager.HandleEditorDeactivate(null, null)));

        var uninitializedMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        Assert.Null(Record.Exception(() => AssetEditorManager.HandleEditorDeactivate(null, uninitializedMainForm)));

        // Verify the Control.SetState(States.Disposed, bool) reflection target used by STA disposal tests.
        var setState = FindControlSetStateMethod();
        Assert.NotNull(setState);
        var flagType = setState.GetParameters()[0].ParameterType;
        if (flagType.IsEnum)
            Assert.NotNull(Enum.Parse(flagType, "Disposed"));
    }

    [Fact]
    public void HandleEditorKeyDown_SkipsNullEventHandledEventAndNullUndoBuffer()
    {
        var action = new CountingReversibleAction();
        var undoBuffer = new UndoBuffer();
        undoBuffer.AddAction(new MultiAction(null, [action]));

        // Null KeyEventArgs
        Assert.Null(Record.Exception(() => AssetEditorShortcutRouter.HandleEditorKeyDown(null, null, undoBuffer)));
        Assert.Equal(0, action.UndoCount);
        Assert.Equal(0, action.RedoCount);

        // Already handled KeyEventArgs
        var handledArgs = new KeyEventArgs(Keys.Control | Keys.Z) { Handled = true };
        AssetEditorShortcutRouter.HandleEditorKeyDown(null, handledArgs, undoBuffer);
        Assert.Equal(0, action.UndoCount);
        Assert.False(handledArgs.SuppressKeyPress);

        // Null UndoBuffer
        var nullBufferArgs = new KeyEventArgs(Keys.Control | Keys.Z);
        Assert.Null(Record.Exception(() => AssetEditorShortcutRouter.HandleEditorKeyDown(null, nullBufferArgs, null)));
        Assert.False(nullBufferArgs.Handled);
        Assert.False(nullBufferArgs.SuppressKeyPress);
    }

    [Fact]
    public void OpenWithRollback_CleansUpAndDisposesOnFailure()
    {
        var registered = new List<object>();
        var fakeEditor = new object();
        bool disposed = false;
        int cleanupCalls = 0;

        Assert.Throws<InvalidOperationException>(() =>
            AssetEditorLifecycleHelper.OpenWithRollback(
                fakeEditor,
                dockAndShow: _ => throw new InvalidOperationException("Simulated show failure."),
                register: ed => registered.Add(ed),
                cleanupOnFailure: ed =>
                {
                    cleanupCalls++;
                    registered.Remove(ed);
                },
                isDisposed: _ => disposed,
                disposeEditor: _ => disposed = true));

        Assert.Empty(registered);
        Assert.Equal(1, cleanupCalls);
        Assert.True(disposed);
    }

    [Fact]
    public void EvaluateExistingEditorAction_CoversAllBooleanCombinations()
    {
        foreach (bool isDocked in new[] { false, true })
        foreach (bool canBeDocked in new[] { false, true })
        foreach (bool forceDock in new[] { false, true })
        foreach (bool activateExisting in new[] { false, true })
        foreach (bool hasLiveMainForm in new[] { false, true })
        {
            ExistingEditorAction expected;
            if (!isDocked && canBeDocked && forceDock && hasLiveMainForm)
                expected = activateExisting ? ExistingEditorAction.DockAndActivate : ExistingEditorAction.Dock;
            else if (!activateExisting)
                expected = ExistingEditorAction.None;
            else if (isDocked && hasLiveMainForm)
                expected = ExistingEditorAction.SelectDockedTabAndActivate;
            else
                expected = ExistingEditorAction.Activate;

            var actual = AssetEditorLifecycleHelper.EvaluateExistingEditorAction(
                isDocked,
                canBeDocked,
                forceDock,
                activateExisting,
                hasLiveMainForm);

            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void IsMainFormLive_CoversAllBooleanCombinations()
    {
        foreach (bool hasMainForm in new[] { false, true })
        foreach (bool isDisposed in new[] { false, true })
        foreach (bool isDisposing in new[] { false, true })
        foreach (bool isClosingOrShuttingDown in new[] { false, true })
        {
            bool expected = hasMainForm && !isDisposed && !isDisposing && !isClosingOrShuttingDown;
            bool actual = AssetEditorLifecycleHelper.IsMainFormLive(
                hasMainForm,
                isDisposed,
                isDisposing,
                isClosingOrShuttingDown);

            Assert.Equal(expected, actual);
        }

        Assert.False(AssetEditorLifecycleHelper.IsMainFormLive(null));
    }

    [Fact]
    public void CanContinueBatchOpenAfterModal_CoversAllBooleanCombinations()
    {
        foreach (bool confirmed in new[] { false, true })
        foreach (bool hasMainForm in new[] { false, true })
        foreach (bool isDisposed in new[] { false, true })
        foreach (bool isDisposing in new[] { false, true })
        foreach (bool isClosingOrShuttingDown in new[] { false, true })
        {
            bool expected = confirmed && hasMainForm && !isDisposed && !isDisposing && !isClosingOrShuttingDown;
            bool actual = AssetEditorLifecycleHelper.CanContinueBatchOpenAfterModal(
                confirmed,
                hasMainForm,
                isDisposed,
                isDisposing,
                isClosingOrShuttingDown);

            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void CanOpenEditorForArchive_CoversAllBooleanCombinations()
    {
        foreach (bool hasArchiveEditor in new[] { false, true })
        foreach (bool isDisposed in new[] { false, true })
        foreach (bool isDisposing in new[] { false, true })
        foreach (bool isBusyOrClosing in new[] { false, true })
        foreach (bool hasArchive in new[] { false, true })
        {
            bool expected = hasArchiveEditor && !isDisposed && !isDisposing && !isBusyOrClosing && hasArchive;
            bool actual = AssetEditorLifecycleHelper.CanOpenEditorForArchive(
                hasArchiveEditor,
                isDisposed,
                isDisposing,
                isBusyOrClosing,
                hasArchive);

            Assert.Equal(expected, actual);
        }

        Assert.False(AssetEditorLifecycleHelper.CanOpenEditorForArchive(null));
    }

    [Fact]
    public void ExecuteBatchOpen_AbortsWhenMainFormClosesDuringConfirmation()
    {
        var hosts = new[]
        {
            CreateDockableTextHost(0x8E000001u, "BATCH_1"),
            CreateDockableTextHost(0x8E000002u, "BATCH_2"),
        };
        bool mainFormLive = true;
        var opened = new List<AssetHost>();

        int count = AssetEditorLifecycleHelper.ExecuteBatchOpen(
            hosts,
            requiresConfirmation: true,
            confirmOpen: () =>
            {
                // Simulate MainForm starting to close while the modal warning is displayed.
                mainFormLive = false;
                return true;
            },
            isMainFormLive: () => mainFormLive,
            openHost: opened.Add);

        Assert.Equal(0, count);
        Assert.Empty(opened);
    }

    [Fact]
    public void ExecuteBatchOpen_SkipsClosedArchiveHostsAndOpensRemainingLiveHosts()
    {
        var closedArchiveHost = CreateDockableTextHost(0x8E000011u, "CLOSED_ARCHIVE_HOST");
        var liveArchiveHost = CreateDockableTextHost(0x8E000012u, "LIVE_ARCHIVE_HOST");
        var hosts = new[] { closedArchiveHost, liveArchiveHost };

        bool archive1Open = true;
        bool archive2Open = true;
        var opened = new List<AssetHost>();

        AssetEditorLifecycleHelper.ExecuteBatchOpen(
            hosts,
            requiresConfirmation: true,
            confirmOpen: () =>
            {
                // Simulate archive 1 closing during the confirmation dialog while archive 2 remains live.
                archive1Open = false;
                return true;
            },
            isMainFormLive: () => true,
            openHost: host =>
            {
                bool hasLiveArchive = ReferenceEquals(host, closedArchiveHost)
                    ? AssetEditorLifecycleHelper.CanOpenEditorForArchive(archive1Open, false, false, false, archive1Open)
                    : AssetEditorLifecycleHelper.CanOpenEditorForArchive(archive2Open, false, false, false, archive2Open);

                if (hasLiveArchive)
                    opened.Add(host);
            });

        Assert.Single(opened);
        Assert.Same(liveArchiveHost, opened[0]);
    }

    [Fact]
    public void ExecuteBatchOpen_StopsMidLoopWhenMainFormClosesAndSkipsWhenDeclined()
    {
        var host1 = CreateDockableTextHost(0x8E000021u, "MID_1");
        var host2 = CreateDockableTextHost(0x8E000022u, "MID_2");
        var host3 = CreateDockableTextHost(0x8E000023u, "MID_3");

        bool mainFormLive = true;
        var opened = new List<AssetHost>();
        int count = AssetEditorLifecycleHelper.ExecuteBatchOpen(
            new[] { host1, host2, host3 },
            requiresConfirmation: false,
            confirmOpen: () => throw new InvalidOperationException("Confirmation should not be invoked."),
            isMainFormLive: () => mainFormLive,
            openHost: host =>
            {
                opened.Add(host);
                mainFormLive = false;
            });

        Assert.Equal(1, count);
        Assert.Single(opened);
        Assert.Same(host1, opened[0]);

        var declined = new List<AssetHost>();
        int declinedCount = AssetEditorLifecycleHelper.ExecuteBatchOpen(
            new[] { host1, host2 },
            requiresConfirmation: true,
            confirmOpen: () => false,
            isMainFormLive: () => true,
            openHost: declined.Add);

        Assert.Equal(0, declinedCount);
        Assert.Empty(declined);

        int emptyCount = AssetEditorLifecycleHelper.ExecuteBatchOpen(
            Array.Empty<AssetHost>(),
            requiresConfirmation: true,
            confirmOpen: () => throw new InvalidOperationException("Empty batch should not prompt."),
            isMainFormLive: () => true,
            openHost: _ => throw new InvalidOperationException("Empty batch should not open."));

        Assert.Equal(0, emptyCount);
    }

    [Fact]
    public void OpenAssetEditor_ReturnsWithoutCreatingEditorWhenArchiveEditorMissingOrMainFormClosing()
    {
        var previousMainForm = Program.MainForm;
        var previousArchiveManager = Program.ArchiveManager;
        try
        {
            var manager = new AssetEditorManager();
            var internalEditors = GetInternalEditorsList(manager);
            var host = CreateDockableTextHost(0x8E000031u, "DETACHED_HOST");

            // Case 1: ArchiveManager is null -> ArchiveEditorContainingAsset resolves null.
            Program.MainForm = null;
            Program.ArchiveManager = null;
            Assert.Null(Record.Exception(() => manager.OpenAssetEditor(host)));
            Assert.Empty(internalEditors);

            // Case 2: ArchiveEditor has null archive -> CanOpenEditorForArchive rejects it.
            var nullArchiveEditor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            Assert.False(AssetEditorLifecycleHelper.CanOpenEditorForArchive(nullArchiveEditor));

            // Case 3: MainForm is shutting down -> IsMainFormLive returns false and OpenAssetEditor returns early.
            var shuttingDownMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            using var coordinator = new MainFormAsyncLifecycleCoordinator();
            typeof(MainForm).GetField("lifecycleCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shuttingDownMainForm, coordinator);
            Assert.True(AssetEditorLifecycleHelper.IsMainFormLive(shuttingDownMainForm));

            coordinator.CancelShutdown();
            Assert.False(AssetEditorLifecycleHelper.IsMainFormLive(shuttingDownMainForm));

            Program.MainForm = shuttingDownMainForm;
            Assert.Null(Record.Exception(() => manager.OpenAssetEditor(host)));
            Assert.Empty(internalEditors);
        }
        finally
        {
            Program.MainForm = previousMainForm;
            Program.ArchiveManager = previousArchiveManager;
        }
    }

    [Theory]
    [InlineData(16, 15, true, DockedEvictionStepAction.EvictOldest)]
    [InlineData(15, 15, true, DockedEvictionStepAction.Stop)]
    [InlineData(14, 15, true, DockedEvictionStepAction.Stop)]
    [InlineData(16, 15, false, DockedEvictionStepAction.Stop)]
    [InlineData(1, 0, true, DockedEvictionStepAction.EvictOldest)]
    [InlineData(0, 0, true, DockedEvictionStepAction.Stop)]
    [InlineData(5, -1, true, DockedEvictionStepAction.Stop)]
    public void EvaluateEvictionStep_EnforcesCapAndClosableFormPreconditions(
        int currentCount,
        int maxDockedEditors,
        bool oldestTabHasClosableForm,
        DockedEvictionStepAction expected)
    {
        var actual = AssetEditorLifecycleHelper.EvaluateEvictionStep(
            currentCount,
            maxDockedEditors,
            oldestTabHasClosableForm);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(17, 16, 15, false)] // Shrunk, still over cap -> continue
    [InlineData(16, 15, 15, true)]  // Reached cap -> stop
    [InlineData(16, 14, 15, true)]  // Below cap -> stop
    [InlineData(16, 16, 15, true)]  // Cancelled close (no shrink) -> stop to prevent infinite loop
    [InlineData(16, 17, 15, true)]  // Count grew -> stop to prevent infinite loop
    [InlineData(5, 4, -1, true)]    // Negative cap -> stop
    public void ShouldStopEvictionAfterClose_GuardsInfiniteLoopAndStopsAtCap(
        int countBefore,
        int countAfter,
        int maxDockedEditors,
        bool expectedStop)
    {
        bool actualStop = AssetEditorLifecycleHelper.ShouldStopEvictionAfterClose(
            countBefore,
            countAfter,
            maxDockedEditors);

        Assert.Equal(expectedStop, actualStop);
    }

    [Theory]
    [InlineData(false, false, false, EditorCloseMode.None)]
    [InlineData(false, false, true, EditorCloseMode.None)]
    [InlineData(false, true, false, EditorCloseMode.None)]
    [InlineData(false, true, true, EditorCloseMode.None)]
    [InlineData(true, false, false, EditorCloseMode.Close)]
    [InlineData(true, false, true, EditorCloseMode.Close)]
    [InlineData(true, true, false, EditorCloseMode.Close)]
    [InlineData(true, true, true, EditorCloseMode.ForceClose)]
    public void EvaluateCloseMode_RoutesProgrammaticInternalEditorsToForceCloseAndUserCloseToClose(
        bool isAlive,
        bool isInternalEditor,
        bool isProgrammaticClose,
        EditorCloseMode expected)
    {
        var actual = AssetEditorLifecycleHelper.EvaluateCloseMode(isAlive, isInternalEditor, isProgrammaticClose);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CloseFormProgrammatically_NullForm_DoesNotThrow()
    {
        Assert.Null(Record.Exception(() => AssetEditorLifecycleHelper.CloseFormProgrammatically(null)));
    }

    private sealed class FakeCloseableEditor(string name, bool isMatch, bool isAlive = true)
    {
        public string Name { get; } = name;
        public bool IsMatch { get; } = isMatch;
        public bool IsAlive { get; set; } = isAlive;
    }

    [Fact]
    public void CloseMatching_SnapshotsMatches_HandlesReentrantMultiItemRemovalAndSiblingDisposal()
    {
        var deadMatch = new FakeCloseableEditor("dead", isMatch: true, isAlive: false);
        var liveMatchC = new FakeCloseableEditor("C", isMatch: true, isAlive: true);
        var liveOtherD = new FakeCloseableEditor("D", isMatch: false, isAlive: true);
        var liveMatchB = new FakeCloseableEditor("B", isMatch: true, isAlive: true);
        var liveMatchA = new FakeCloseableEditor("A", isMatch: true, isAlive: true);

        var editors = new List<FakeCloseableEditor> { deadMatch, liveMatchC, liveOtherD, liveMatchB, liveMatchA };
        var closedNames = new List<string>();

        int closedCount = AssetEditorLifecycleHelper.CloseMatching(
            editors,
            e => e.IsAlive,
            e => e.IsMatch,
            e =>
            {
                closedNames.Add(e.Name);
                e.IsAlive = false;
                editors.Remove(e);

                if (ReferenceEquals(e, liveMatchA))
                {
                    // Simulate synchronous FormClosing callback removing multiple entries and disposing a sibling.
                    liveMatchB.IsAlive = false;
                    editors.Remove(liveMatchB);
                    editors.Remove(liveOtherD);
                }
            });

        Assert.Equal(2, closedCount);
        Assert.Equal(["A", "C"], closedNames);
        Assert.Empty(editors);
    }

    [Fact]
    public void HandleEditorActivate_NullOrDisposedEditor_DoesNotThrow()
    {
        Assert.Null(Record.Exception(() => AssetEditorManager.HandleEditorActivate(null)));

        var disposedEditor = (ThrowingCloseInternalEditor)RuntimeHelpers.GetUninitializedObject(typeof(ThrowingCloseInternalEditor));
        MarkControlDisposed(disposedEditor);
        Assert.True(disposedEditor.IsDisposed);

        Assert.Null(Record.Exception(() => AssetEditorManager.HandleEditorActivate(disposedEditor)));
    }

    [Fact]
    public void NullManagerSingletons_OpenInternalEditorAndInternalEditorHandlers_DoNotThrow()
    {
        var previousArchiveManager = Program.ArchiveManager;
        var previousEditorManager = Program.EditorManager;
        try
        {
            Program.ArchiveManager = null;
            Program.EditorManager = null;

            var manager = new AssetEditorManager();
            Assert.Null(Record.Exception(() => manager.OpenInternalEditor(0x12345678u)));
            Assert.Null(Record.Exception(() => manager.OpenInternalEditors()));

            var editor = (ThrowingCloseInternalEditor)RuntimeHelpers.GetUninitializedObject(typeof(ThrowingCloseInternalEditor));
            var host = CreateDockableTextHost(0x8C000001u, "NULL_MANAGER_TEST");
            typeof(InternalEditor).GetField("assetHost", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(editor, host);

            var findCallers = typeof(InternalEditor).GetMethod("buttonFindCallers_Click", BindingFlags.Instance | BindingFlags.NonPublic);
            var editHeader = typeof(InternalEditor).GetMethod("editHeaderToolStripMenuItem_Click", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(findCallers);
            Assert.NotNull(editHeader);

            Assert.Null(Record.Exception(() => findCallers.Invoke(editor, [null, EventArgs.Empty])));
            Assert.Null(Record.Exception(() => editHeader.Invoke(editor, [null, EventArgs.Empty])));

            var replacementHost = CreateDockableTextHost(0x8C000002u, "NULL_MANAGER_REPLACED");
            bool edited = InternalEditorActionHelper.TryEditHeader(
                host,
                _ => replacementHost,
                newHost => Program.EditorManager?.OpenAssetEditor(newHost, default));
            Assert.True(edited);
        }
        finally
        {
            Program.ArchiveManager = previousArchiveManager;
            Program.EditorManager = previousEditorManager;
        }
    }

    #endregion

    #region STA WinForms lifecycle & docking hardening tests

    [Fact]
    public void EvictOverflowDockedEditors_EvictsOldestTabsDownToCap()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var tabControl = new TabControl();
            hostForm.Controls.Add(tabControl);

            var editors = new List<Form>();
            try
            {
                hostForm.Show();

                for (int i = 0; i < MainForm.MaxDockedEditors + 5; i++)
                {
                    var editor = new Form { TopLevel = false, Text = $"Editor_{i}" };
                    var page = new TabPage(editor.Text);
                    page.Controls.Add(editor);
                    tabControl.TabPages.Add(page);
                    editor.FormClosed += (_, _) =>
                    {
                        if (tabControl.TabPages.Contains(page))
                        {
                            page.Controls.Remove(editor);
                            tabControl.TabPages.Remove(page);
                            page.Dispose();
                        }
                    };
                    editor.Show();
                    editors.Add(editor);
                }

                Assert.Equal(MainForm.MaxDockedEditors + 5, tabControl.TabPages.Count);

                MainForm.EvictOverflowDockedEditors(tabControl, MainForm.MaxDockedEditors);

                Assert.Equal(MainForm.MaxDockedEditors, tabControl.TabPages.Count);
                for (int i = 0; i < 5; i++)
                    Assert.True(editors[i].IsDisposed);
                for (int i = 0; i < MainForm.MaxDockedEditors; i++)
                    Assert.Equal($"Editor_{i + 5}", tabControl.TabPages[i].Text);
            }
            finally
            {
                foreach (var editor in editors)
                {
                    if (!editor.IsDisposed)
                        editor.Dispose();
                }
            }
        });
    }

    [Fact]
    public void ClearDockedAssetEditors_AssetHostOverload_RestoresCollapseFlagOnExceptionAndAllowsCollapse()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var host1 = CreateDockableTextHost(0x85000001u, "THROW_EDITOR");
            var host2 = CreateDockableTextHost(0x85000002u, "NORMAL_EDITOR");
            var throwingEditor = new ThrowingCloseInternalEditor(host1) { ThrowOnClose = true };
            var normalEditor = new ThrowingCloseInternalEditor(host2);

            try
            {
                hostForm.Show();
                DockTestEditor(mainForm, tabControlRight, throwingEditor);
                DockTestEditor(mainForm, tabControlRight, normalEditor);
                splitContainer2.Panel2Collapsed = false;

                Assert.Throws<InvalidOperationException>((Action)(() =>
                    mainForm.ClearDockedAssetEditors(Array.Empty<AssetHost>())));

                Assert.True(GetCollapseFlag(mainForm));

                // Subsequent closures must still collapse the right dock panel once empty.
                throwingEditor.ThrowOnClose = false;
                mainForm.CloseTab(throwingEditor);
                Assert.False(splitContainer2.Panel2Collapsed);

                mainForm.CloseTab(normalEditor);
                Assert.True(splitContainer2.Panel2Collapsed);
            }
            finally
            {
                if (!throwingEditor.IsDisposed)
                    throwingEditor.Dispose();
                if (!normalEditor.IsDisposed)
                    normalEditor.Dispose();
            }
        });
    }

    [Fact]
    public void ClearDockedAssetEditors_LegacyAssetOverload_RestoresCollapseFlagOnExceptionAndAllowsCollapse()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var legacy1 = new DynaEnemyIN2Rat("THROW_LEGACY", Vector3.Zero);
            var legacy2 = new DynaEnemyIN2Rat("NORMAL_LEGACY", Vector3.Zero);
            var throwingEditor = new ThrowingCloseInternalEditor(AssetHost.FromLegacy(legacy1, Platform.GameCube, 0))
            {
                ThrowOnClose = true
            };
            var normalEditor = new ThrowingCloseInternalEditor(AssetHost.FromLegacy(legacy2, Platform.GameCube, 0));

            try
            {
                hostForm.Show();
                DockTestEditor(mainForm, tabControlRight, throwingEditor);
                DockTestEditor(mainForm, tabControlRight, normalEditor);
                splitContainer2.Panel2Collapsed = false;

                Assert.Throws<InvalidOperationException>((Action)(() =>
                    mainForm.ClearDockedAssetEditors(Array.Empty<IndustrialPark.Assets.Asset>())));

                Assert.True(GetCollapseFlag(mainForm));

                throwingEditor.ThrowOnClose = false;
                mainForm.CloseTab(throwingEditor);
                mainForm.CloseTab(normalEditor);
                Assert.True(splitContainer2.Panel2Collapsed);
            }
            finally
            {
                if (!throwingEditor.IsDisposed)
                    throwingEditor.Dispose();
                if (!normalEditor.IsDisposed)
                    normalEditor.Dispose();
            }
        });
    }

    [Fact]
    public void RunDockedBatchUpdate_DefersSelectedTabAndRecoversOnException()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var editor1 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x86000001u, "TAB_1"));
            var editor2 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x86000002u, "TAB_2"));
            var editor3 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x86000003u, "TAB_3"));

            try
            {
                hostForm.Show();

                TabPage selectedInsideBatch = null;
                mainForm.RunDockedBatchUpdate(() =>
                {
                    Assert.True(mainForm.IsDockedBatchUpdating);
                    mainForm.DockAssetEditor(editor1);
                    mainForm.DockAssetEditor(editor2);
                    mainForm.DockAssetEditor(editor3);
                    mainForm.SelectDockedTab(editor3);
                    selectedInsideBatch = tabControlRight.SelectedTab;
                });

                Assert.False(mainForm.IsDockedBatchUpdating);
                Assert.Equal(3, tabControlRight.TabPages.Count);
                Assert.NotSame(tabControlRight.TabPages[2], selectedInsideBatch);
                Assert.Same(tabControlRight.TabPages[2], tabControlRight.SelectedTab);

                Assert.Throws<InvalidOperationException>((Action)(() =>
                    mainForm.RunDockedBatchUpdate(() => throw new InvalidOperationException("batch failure"))));

                Assert.False(mainForm.IsDockedBatchUpdating);
            }
            finally
            {
                if (!editor1.IsDisposed)
                    editor1.Dispose();
                if (!editor2.IsDisposed)
                    editor2.Dispose();
                if (!editor3.IsDisposed)
                    editor3.Dispose();
            }
        });
    }

    [Fact]
    public void CloseEditor_AndFormClosing_UnsubscribeFormDroppedHandler()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            var previousEditorManager = Program.EditorManager;
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var manager = new AssetEditorManager();
            var editor1 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x87000001u, "UNSUB_1"));
            var editor2 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x87000002u, "UNSUB_2"));

            try
            {
                Program.MainForm = mainForm;
                Program.EditorManager = manager;
                hostForm.Show();

                // 1. Direct CloseEditor(InternalEditor) unsubscribes FormDropped.
                editor1.FormDropped += mainForm.editor_FormDropped;
                Assert.True(HasFormDroppedSubscriber(editor1, mainForm));

                manager.CloseEditor(editor1);
                Assert.False(HasFormDroppedSubscriber(editor1, mainForm));

                // 2. Closing via FormClosing unsubscribes FormDropped even when docked.
                editor2.FormDropped += mainForm.editor_FormDropped;
                editor2.FormClosing += (_, e) =>
                {
                    if (!e.Cancel)
                        manager.CloseEditor(editor2);
                };
                DockTestEditor(mainForm, tabControlRight, editor2);
                Assert.True(HasFormDroppedSubscriber(editor2, mainForm));

                editor2.Close();
                Assert.False(HasFormDroppedSubscriber(editor2, mainForm));
                Assert.Empty(tabControlRight.TabPages);
            }
            finally
            {
                Program.MainForm = previousMainForm;
                Program.EditorManager = previousEditorManager;
                if (!editor1.IsDisposed)
                    editor1.Dispose();
                if (!editor2.IsDisposed)
                    editor2.Dispose();
            }
        });
    }

    [Fact]
    public void Deactivate_AfterMainFormNullOrDisposed_DoesNotThrow()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            using var editor = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x88000001u, "DEACTIVATE_TEST"));
            try
            {
                editor.Deactivate += (_, _) => AssetEditorManager.HandleEditorDeactivate(editor, Program.MainForm);
                editor.Show();

                // Null MainForm
                Program.MainForm = null;
                Assert.Null(Record.Exception(() => editor.RaiseDeactivateForTest()));
                Assert.Equal(1.0, editor.Opacity);

                // Disposed MainForm
                var disposedMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
                MarkControlDisposed(disposedMainForm);
                Assert.True(disposedMainForm.IsDisposed);

                Program.MainForm = disposedMainForm;
                Assert.Null(Record.Exception(() => editor.RaiseDeactivateForTest()));
                Assert.Equal(1.0, editor.Opacity);
            }
            finally
            {
                Program.MainForm = previousMainForm;
            }
        });
    }

    [Fact]
    public void HandleEditorKeyDown_SkipsTextInputsIncludingNestedContainers()
    {
        RunOnSta(() =>
        {
            var action = new CountingReversibleAction();
            var undoBuffer = new UndoBuffer();
            undoBuffer.AddAction(new MultiAction(null, [action]));

            using var form = new Form();
            using var topTextBox = new TextBox();
            using var numericUpDown = new NumericUpDown();
            using var editableCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            using var simpleCombo = new ComboBox { DropDownStyle = ComboBoxStyle.Simple };
            using var nestedContainer = new UserControl();
            using var nestedTextBox = new TextBox();
            nestedContainer.Controls.Add(nestedTextBox);

            form.Controls.Add(topTextBox);
            form.Controls.Add(numericUpDown);
            form.Controls.Add(editableCombo);
            form.Controls.Add(simpleCombo);
            form.Controls.Add(nestedContainer);
            form.Show();

            void AssertSkipped(Control target, Control expectedActive = null)
            {
                form.ActiveControl = target;
                if (expectedActive != null && target is IContainerControl container)
                    container.ActiveControl = expectedActive;

                foreach (var keys in new[] { Keys.Control | Keys.Z, Keys.Control | Keys.Y, Keys.Control | Keys.Shift | Keys.Z })
                {
                    var args = new KeyEventArgs(keys);
                    AssetEditorShortcutRouter.HandleEditorKeyDown(form, args, undoBuffer);
                    Assert.False(args.Handled);
                    Assert.False(args.SuppressKeyPress);
                }
            }

            AssertSkipped(topTextBox);
            AssertSkipped(numericUpDown);
            AssertSkipped(editableCombo);
            AssertSkipped(simpleCombo);
            AssertSkipped(nestedContainer, nestedTextBox);

            // Also verify direct UpDownBase control without focusing its inner edit child.
            using var standaloneUpDown = new NumericUpDown();
            var directUpDownArgs = new KeyEventArgs(Keys.Control | Keys.Z);
            AssetEditorShortcutRouter.HandleEditorKeyDown(standaloneUpDown, directUpDownArgs, undoBuffer);
            Assert.False(directUpDownArgs.Handled);
            Assert.False(directUpDownArgs.SuppressKeyPress);

            Assert.Equal(0, action.UndoCount);
            Assert.Equal(0, action.RedoCount);
        });
    }

    [Fact]
    public void HandleEditorKeyDown_HandlesUndoAndRedoShortcutsOnNonTextControls()
    {
        RunOnSta(() =>
        {
            KeyEventArgs currentArgs = null;
            bool handledBeforeUndo = false;
            bool suppressBeforeUndo = false;
            bool handledBeforeRedo = false;
            bool suppressBeforeRedo = false;

            var action = new CountingReversibleAction(
                onUndo: () =>
                {
                    handledBeforeUndo = currentArgs.Handled;
                    suppressBeforeUndo = currentArgs.SuppressKeyPress;
                },
                onRedo: () =>
                {
                    handledBeforeRedo = currentArgs.Handled;
                    suppressBeforeRedo = currentArgs.SuppressKeyPress;
                });

            var undoBuffer = new UndoBuffer();
            undoBuffer.AddAction(new MultiAction(null, [action]));

            using var form = new Form();
            using var button = new Button();
            using var dropDownListCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            form.Controls.Add(button);
            form.Controls.Add(dropDownListCombo);
            form.Show();

            form.ActiveControl = button;

            // Ctrl+Z -> Undo
            currentArgs = new KeyEventArgs(Keys.Control | Keys.Z);
            AssetEditorShortcutRouter.HandleEditorKeyDown(form, currentArgs, undoBuffer);
            Assert.True(currentArgs.Handled);
            Assert.True(currentArgs.SuppressKeyPress);
            Assert.True(handledBeforeUndo);
            Assert.True(suppressBeforeUndo);
            Assert.Equal(1, action.UndoCount);
            Assert.Equal(0, action.RedoCount);

            // Ctrl+Y -> Redo
            currentArgs = new KeyEventArgs(Keys.Control | Keys.Y);
            AssetEditorShortcutRouter.HandleEditorKeyDown(form, currentArgs, undoBuffer);
            Assert.True(currentArgs.Handled);
            Assert.True(currentArgs.SuppressKeyPress);
            Assert.True(handledBeforeRedo);
            Assert.True(suppressBeforeRedo);
            Assert.Equal(1, action.UndoCount);
            Assert.Equal(1, action.RedoCount);

            // Undo again, then test Ctrl+Shift+Z -> Redo on non-editable DropDownList ComboBox
            form.ActiveControl = dropDownListCombo;
            currentArgs = new KeyEventArgs(Keys.Control | Keys.Z);
            AssetEditorShortcutRouter.HandleEditorKeyDown(form, currentArgs, undoBuffer);
            Assert.Equal(2, action.UndoCount);

            handledBeforeRedo = false;
            suppressBeforeRedo = false;
            currentArgs = new KeyEventArgs(Keys.Control | Keys.Shift | Keys.Z);
            AssetEditorShortcutRouter.HandleEditorKeyDown(form, currentArgs, undoBuffer);
            Assert.True(currentArgs.Handled);
            Assert.True(currentArgs.SuppressKeyPress);
            Assert.True(handledBeforeRedo);
            Assert.True(suppressBeforeRedo);
            Assert.Equal(2, action.RedoCount);

            // Unrelated shortcut must not be handled
            var unrelatedArgs = new KeyEventArgs(Keys.Control | Keys.A);
            AssetEditorShortcutRouter.HandleEditorKeyDown(form, unrelatedArgs, undoBuffer);
            Assert.False(unrelatedArgs.Handled);
            Assert.False(unrelatedArgs.SuppressKeyPress);
        });
    }

    [Fact]
    public void OpenMultiAssetEditor_HandlesNullAndDisposedMainForm_AndUnregistersOnDirectDispose()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            try
            {
                var manager = new AssetEditorManager();
                var multiEditorsField = typeof(AssetEditorManager).GetField("multiInternalEditors", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(multiEditorsField);
                var multiEditors = (List<InternalMultiAssetEditor>)multiEditorsField.GetValue(manager);
                Assert.NotNull(multiEditors);

                var host1 = CreateDockableTextHost(0x89000001u, "MULTI_TEXT_1");
                var host2 = CreateDockableTextHost(0x89000002u, "MULTI_TEXT_2");

                // 1. Null MainForm opens cleanly as unowned and direct Dispose() unregisters.
                Program.MainForm = null;
                manager.OpenMultiAssetEditor([host1, host2], null);
                Assert.Single(multiEditors);
                var editor1 = multiEditors[0];
                Assert.Null(editor1.Owner);

                editor1.Dispose();
                Assert.Empty(multiEditors);
                Assert.True(editor1.IsDisposed);

                // 2. Disposed MainForm blocks opening.
                var disposedMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
                MarkControlDisposed(disposedMainForm);
                Assert.True(disposedMainForm.IsDisposed);

                Program.MainForm = disposedMainForm;
                manager.OpenMultiAssetEditor([host1, host2], null);
                Assert.Empty(multiEditors);

                // 3. Closing MainForm blocks opening.
                var closingMainForm = CreateClosingMainForm();
                Assert.True(closingMainForm.IsClosingOrShuttingDown);

                Program.MainForm = closingMainForm;
                manager.OpenMultiAssetEditor([host1, host2], null);
                Assert.Empty(multiEditors);
            }
            finally
            {
                Program.MainForm = previousMainForm;
            }
        });
    }

    [Fact]
    public async System.Threading.Tasks.Task OpenInternalEditor_FindOpenableHostsByAssetId_SkipsBusyAndClosingArchives()
    {
        const uint sharedAssetId = 0x89000021u;

        var idleArchive = CreateHeadlessArchiveWithTextHost(sharedAssetId, "IDLE_HOST", out var idleHost);
        var closingArchive = CreateHeadlessArchiveWithTextHost(sharedAssetId, "CLOSING_HOST", out _);
        var busyArchive = CreateHeadlessArchiveWithTextHost(sharedAssetId, "BUSY_HOST", out _);

        var idleEditor = CreateHeadlessArchiveEditor(idleArchive);
        var closingEditor = CreateHeadlessArchiveEditor(closingArchive, markClosing: true);
        var busyEditor = CreateHeadlessArchiveEditor(busyArchive);
        var runner = new IndustrialPark.Other.Async.AsyncOperationRunner();
        typeof(ArchiveEditor).GetField("operationRunner", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(busyEditor, runner);

        var started = new System.Threading.Tasks.TaskCompletionSource(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new System.Threading.Tasks.TaskCompletionSource(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        var activeOp = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(ct);
        }, cancellationToken: TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);

        try
        {
            Assert.False(idleEditor.IsBusyOrClosing);
            Assert.True(closingEditor.IsBusyOrClosing);
            Assert.True(busyEditor.IsBusyOrClosing);

            var found = AssetEditorManager.FindOpenableHostsByAssetId(
                [null, closingEditor, busyEditor, idleEditor],
                sharedAssetId).ToList();

            var single = Assert.Single(found);
            Assert.Same(idleHost, single);
            Assert.Empty(AssetEditorManager.FindOpenableHostsByAssetId(null, sharedAssetId));
        }
        finally
        {
            release.TrySetResult();
            await activeOp;
            runner.Dispose();
            idleArchive.Dispose();
            closingArchive.Dispose();
            busyArchive.Dispose();
        }
    }

    [Fact]
    public void OpenMultiAssetEditor_GuardsEmptyHostsNonLiveMainFormAndBusyArchives()
    {
        var previousMainForm = Program.MainForm;
        var previousArchiveManager = Program.ArchiveManager;
        try
        {
            var manager = new AssetEditorManager();
            var multiEditorsField = typeof(AssetEditorManager).GetField("multiInternalEditors", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(multiEditorsField);
            var multiEditors = (List<InternalMultiAssetEditor>)multiEditorsField.GetValue(manager);
            Assert.NotNull(multiEditors);

            var detachedHost = CreateDockableTextHost(0x89000030u, "DETACHED_MULTI");

            // Null/empty host lists return early without opening.
            Program.MainForm = null;
            Program.ArchiveManager = null;
            manager.OpenMultiAssetEditor((IEnumerable<AssetHost>)null, null);
            manager.OpenMultiAssetEditor(Array.Empty<AssetHost>(), null);
            manager.OpenMultiAssetEditor((IEnumerable<IndustrialPark.Assets.Asset>)null, null);
            Assert.Empty(multiEditors);

            // Disposed and closing MainForm block before creating InternalMultiAssetEditor.
            var disposedMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            MarkControlDisposed(disposedMainForm);
            Program.MainForm = disposedMainForm;
            manager.OpenMultiAssetEditor([detachedHost], null);
            Assert.Empty(multiEditors);

            var closingMainForm = CreateClosingMainForm();
            Program.MainForm = closingMainForm;
            manager.OpenMultiAssetEditor([detachedHost], null);
            Assert.Empty(multiEditors);

            // ArchiveEditor guard: detached hosts pass when ArchiveManager is null or does not own them,
            // while busy/closing/disposed resolved ArchiveEditors block opening.
            Assert.True(AssetEditorManager.CanOpenMultiAssetEditorForArchives([detachedHost], explicitArchive: null, archiveManager: null));

            using var idleArchive = CreateHeadlessArchiveWithTextHost(0x89000031u, "LIVE_ARCH_HOST", out var idleHost);
            using var busyArchive = CreateHeadlessArchiveWithTextHost(0x89000032u, "BUSY_ARCH_HOST", out var busyHost);
            var idleEditor = CreateHeadlessArchiveEditor(idleArchive);
            var busyEditor = CreateHeadlessArchiveEditor(busyArchive, markClosing: true);

            var archiveManager = (ArchiveEditorManager)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditorManager));
            typeof(ArchiveEditorManager).GetField(nameof(ArchiveEditorManager.ArchiveEditors), BindingFlags.Instance | BindingFlags.Public)!
                .SetValue(archiveManager, new List<ArchiveEditor> { idleEditor, busyEditor });

            Assert.True(AssetEditorManager.CanOpenMultiAssetEditorForArchives([detachedHost], explicitArchive: null, archiveManager));
            Assert.True(AssetEditorManager.CanOpenMultiAssetEditorForArchives([idleHost], explicitArchive: null, archiveManager));
            Assert.False(AssetEditorManager.CanOpenMultiAssetEditorForArchives([idleHost, busyHost], explicitArchive: null, archiveManager));
            Assert.False(AssetEditorManager.CanOpenMultiAssetEditorForArchives([detachedHost], explicitArchive: busyArchive, archiveManager));

            Program.MainForm = null;
            Program.ArchiveManager = archiveManager;
            manager.OpenMultiAssetEditor([idleHost, busyHost], null);
            Assert.Empty(multiEditors);
        }
        finally
        {
            Program.MainForm = previousMainForm;
            Program.ArchiveManager = previousArchiveManager;
        }
    }

    private sealed class FakeReportDialog
    {
        public bool IsDisposed { get; set; }
        public int ShowCount { get; private set; }
        public int CloseCount { get; private set; }
        public int DisposeCount { get; private set; }
        public IWin32Window LastOwner { get; private set; }
        public bool ThrowOnShow { get; set; }

        public void Show(IWin32Window owner)
        {
            ShowCount++;
            LastOwner = owner;
            if (ThrowOnShow)
                throw new InvalidOperationException("report show failed");
        }

        public void Close()
        {
            CloseCount++;
        }

        public void Dispose()
        {
            DisposeCount++;
            IsDisposed = true;
        }
    }

    private sealed class StubReportOwner(IntPtr handle) : IWin32Window
    {
        public IntPtr Handle => handle;
    }

    [Fact]
    public void ArchiveEditor_ReportDialogHelper_GuardsBusyOrShutdownReplacesPreviousAndRollsBackOnShowFailure()
    {
        FakeReportDialog slot = null;
        var created = new List<FakeReportDialog>();
        var liveOwner = new StubReportOwner(new IntPtr(0x4321));

        bool InvokeShow(bool isBusyOrClosing, MainForm mainForm, IWin32Window resolvedOwner, bool throwOnShow = false) =>
            ArchiveEditor.TryShowReportDialog(
                ref slot,
                isBusyOrClosing: isBusyOrClosing,
                mainForm: mainForm,
                resolveOwner: () => resolvedOwner,
                createDialog: () =>
                {
                    var dialog = new FakeReportDialog { ThrowOnShow = throwOnShow };
                    created.Add(dialog);
                    return dialog;
                },
                showDialog: (d, owner) => d.Show(owner),
                isDisposed: d => d.IsDisposed,
                closeDialog: d => d.Close(),
                disposeDialog: d => d.Dispose());

        // 1. Busy/closing ArchiveEditor blocks display.
        Assert.False(InvokeShow(isBusyOrClosing: true, mainForm: null, resolvedOwner: liveOwner));
        Assert.Empty(created);
        Assert.Null(slot);

        // 2. Disposed or closing MainForm blocks display.
        var disposedMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        MarkControlDisposed(disposedMainForm);
        Assert.False(InvokeShow(isBusyOrClosing: false, mainForm: disposedMainForm, resolvedOwner: liveOwner));

        var closingMainForm = CreateClosingMainForm();
        Assert.False(InvokeShow(isBusyOrClosing: false, mainForm: closingMainForm, resolvedOwner: liveOwner));
        Assert.Empty(created);
        Assert.Null(slot);

        // 3. Null MainForm (unowned/standalone) displays and tracks the dialog.
        Assert.True(InvokeShow(isBusyOrClosing: false, mainForm: null, resolvedOwner: liveOwner));
        Assert.Single(created);
        Assert.Same(created[0], slot);
        Assert.Equal(1, created[0].ShowCount);
        Assert.Same(liveOwner, created[0].LastOwner);

        // 4. Showing a replacement closes and disposes the previous dialog.
        Assert.True(InvokeShow(isBusyOrClosing: false, mainForm: null, resolvedOwner: null));
        Assert.Equal(2, created.Count);
        Assert.Equal(1, created[0].CloseCount);
        Assert.Equal(1, created[0].DisposeCount);
        Assert.True(created[0].IsDisposed);
        Assert.Same(created[1], slot);
        Assert.Null(created[1].LastOwner);

        // 5. Show failure disposes the new dialog and leaves the slot null.
        Assert.Throws<InvalidOperationException>(() =>
            InvokeShow(isBusyOrClosing: false, mainForm: null, resolvedOwner: liveOwner, throwOnShow: true));
        Assert.Equal(3, created.Count);
        Assert.Equal(1, created[1].CloseCount);
        Assert.Equal(1, created[1].DisposeCount);
        Assert.Equal(1, created[2].DisposeCount);
        Assert.True(created[2].IsDisposed);
        Assert.Null(slot);
    }

    [Fact]
    public void ArchiveEditor_DisposeEditorUiResources_ClearsVerifyAndConvertReportDialogs()
    {
        var editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
        var verifyDialog = (ScrollableMessageBox)RuntimeHelpers.GetUninitializedObject(typeof(ScrollableMessageBox));
        var convertDialog = (ScrollableMessageBox)RuntimeHelpers.GetUninitializedObject(typeof(ScrollableMessageBox));
        MarkControlDisposed(verifyDialog);
        MarkControlDisposed(convertDialog);

        var verifyField = typeof(ArchiveEditor).GetField("verifyResult", BindingFlags.Instance | BindingFlags.NonPublic);
        var convertField = typeof(ArchiveEditor).GetField("convertResult", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(verifyField);
        Assert.NotNull(convertField);

        verifyField.SetValue(editor, verifyDialog);
        convertField.SetValue(editor, convertDialog);

        editor.DisposeEditorUiResources();

        Assert.Null(verifyField.GetValue(editor));
        Assert.Null(convertField.GetValue(editor));
    }

    private static MainForm CreateClosingMainForm()
    {
        var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        var coordinator = new MainFormAsyncLifecycleCoordinator();
        coordinator.CancelShutdown();
        typeof(MainForm).GetField("lifecycleCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(mainForm, coordinator);
        return mainForm;
    }

    private static IndustrialPark.Archives.Archive CreateHeadlessArchiveWithTextHost(uint assetId, string name, out AssetHost host)
    {
        var archive = new IndustrialPark.Archives.Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            fileDate: DateTime.UnixEpoch,
            dateString: "0",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        host = CreateDockableTextHost(assetId, name);
        archive.AddNewAssetHost(host, archive.GetOrCreateLayerOfType(LayerType.Default));
        return archive;
    }

    private static ArchiveEditor CreateHeadlessArchiveEditor(
        IndustrialPark.Archives.Archive archive,
        bool markClosing = false)
    {
        var editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
        editor.archive = archive;

        if (markClosing)
        {
            var coordinator = new ArchiveEditorTeardownCoordinator(
                hasActiveOperation: () => false,
                cancelOperations: () => { },
                cancelAndDrainAsync: _ => System.Threading.Tasks.Task.CompletedTask,
                disposeUiResources: () => { },
                disposeArchiveAndSubscriptions: _ => { },
                disposeCoordinators: () => { },
                tryPostToUiThread: _ => false);
            coordinator.BeginClosing();
            typeof(ArchiveEditor).GetField("teardownCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(editor, coordinator);
        }

        return editor;
    }

    [Fact]
    public void OpenMultiAssetEditor_RollsBackRegistrationWhenShowFails()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            try
            {
                var manager = new AssetEditorManager();
                var multiEditorsField = typeof(AssetEditorManager).GetField("multiInternalEditors", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(multiEditorsField);
                var multiEditors = (List<InternalMultiAssetEditor>)multiEditorsField.GetValue(manager);
                Assert.NotNull(multiEditors);

                // Uninitialized (non-disposed) MainForm causes Show(mainForm) to throw inside WinForms.
                var brokenMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
                Assert.False(brokenMainForm.IsDisposed);
                Assert.False(brokenMainForm.Disposing);
                Program.MainForm = brokenMainForm;

                var host1 = CreateDockableTextHost(0x89000003u, "MULTI_FAIL_1");
                var host2 = CreateDockableTextHost(0x89000004u, "MULTI_FAIL_2");

                Assert.ThrowsAny<Exception>(() => manager.OpenMultiAssetEditor([host1, host2], null));
                Assert.Empty(multiEditors);
            }
            finally
            {
                Program.MainForm = previousMainForm;
            }
        });
    }

    [Fact]
    public void OpenAutoDockedEditors_DocksExistingFloatingEditor_KeepsDockPanelOpenAndAvoidsDuplicateFormDropped()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            var previousEditorManager = Program.EditorManager;
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            splitContainer2.Panel2Collapsed = true;
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var manager = new AssetEditorManager { AutoDockSelectedAssetEditors = true };
            var host = CreateDockableTextHost(0x8A000001u, "FLOATING_AUTO_DOCK");
            var floatingEditor = new ThrowingCloseInternalEditor(host) { Text = host.AssetName };

            try
            {
                Program.MainForm = mainForm;
                Program.EditorManager = manager;
                hostForm.Show();

                floatingEditor.FormDropped += mainForm.editor_FormDropped;
                floatingEditor.FormClosing += (_, e) =>
                {
                    if (!e.Cancel)
                        manager.CloseEditor(floatingEditor);
                };
                floatingEditor.Show();
                floatingEditor.Opacity = 0.5f;

                var internalEditors = GetInternalEditorsList(manager);
                internalEditors.Add(floatingEditor);

                Assert.False(floatingEditor.IsDocked);
                Assert.True(splitContainer2.Panel2Collapsed);
                Assert.Equal(1, CountFormDroppedSubscribers(floatingEditor, mainForm));

                manager.OpenAutoDockedEditors([host], null);

                Assert.Single(internalEditors);
                Assert.Same(floatingEditor, internalEditors[0]);
                Assert.True(floatingEditor.IsDocked);
                Assert.True(floatingEditor.Visible);
                Assert.Equal(1.0, floatingEditor.Opacity);
                Assert.False(splitContainer2.Panel2Collapsed);
                Assert.Single(tabControlRight.TabPages);
                Assert.Same(tabControlRight.TabPages[0], tabControlRight.SelectedTab);
                Assert.True(tabControlRight.TabPages[0].Controls.Contains(floatingEditor));
                Assert.Equal(1, CountFormDroppedSubscribers(floatingEditor, mainForm));
            }
            finally
            {
                Program.MainForm = previousMainForm;
                Program.EditorManager = previousEditorManager;
                if (!floatingEditor.IsDisposed)
                    floatingEditor.Dispose();
            }
        });
    }

    [Fact]
    public void OpenAssetEditor_ForceDockOnExistingFloatingEditor_DocksWithoutDuplicateEditorOrSubscription()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            var previousEditorManager = Program.EditorManager;
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            splitContainer2.Panel2Collapsed = true;
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var manager = new AssetEditorManager();
            var host = CreateDockableTextHost(0x8A000002u, "FLOATING_FORCE_DOCK");
            var floatingEditor = new ThrowingCloseInternalEditor(host) { Text = host.AssetName };

            try
            {
                Program.MainForm = mainForm;
                Program.EditorManager = manager;
                hostForm.Show();

                floatingEditor.FormDropped += mainForm.editor_FormDropped;
                floatingEditor.Show();
                floatingEditor.Opacity = 0.5f;

                var internalEditors = GetInternalEditorsList(manager);
                internalEditors.Add(floatingEditor);

                manager.OpenAssetEditor(host, forceDock: true);

                Assert.Single(internalEditors);
                Assert.Same(floatingEditor, internalEditors[0]);
                Assert.True(floatingEditor.IsDocked);
                Assert.True(floatingEditor.Visible);
                Assert.Equal(1.0, floatingEditor.Opacity);
                Assert.False(splitContainer2.Panel2Collapsed);
                Assert.Single(tabControlRight.TabPages);
                Assert.Same(tabControlRight.TabPages[0], tabControlRight.SelectedTab);
                Assert.Equal(1, CountFormDroppedSubscribers(floatingEditor, mainForm));
            }
            finally
            {
                Program.MainForm = previousMainForm;
                Program.EditorManager = previousEditorManager;
                if (!floatingEditor.IsDisposed)
                    floatingEditor.Dispose();
            }
        });
    }

    [Fact]
    public void DockAssetEditor_WhenAlreadyDocked_SelectsExistingTabWithoutAddingDuplicate()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var editor1 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x8A000003u, "IDEMPOTENT_1")) { Text = "IDEMPOTENT_1" };
            var editor2 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x8A000004u, "IDEMPOTENT_2")) { Text = "IDEMPOTENT_2" };

            try
            {
                hostForm.Show();
                mainForm.DockAssetEditor(editor1);
                mainForm.DockAssetEditor(editor2);
                Assert.Equal(2, tabControlRight.TabPages.Count);
                Assert.Same(tabControlRight.TabPages[1], tabControlRight.SelectedTab);

                // Re-docking an already-docked editor must select its existing tab without adding a duplicate.
                mainForm.DockAssetEditor(editor1);

                Assert.Equal(2, tabControlRight.TabPages.Count);
                Assert.Same(tabControlRight.TabPages[0], tabControlRight.SelectedTab);
                Assert.True(editor1.IsDocked);
                Assert.True(editor1.Visible);
            }
            finally
            {
                if (!editor1.IsDisposed)
                    editor1.Dispose();
                if (!editor2.IsDisposed)
                    editor2.Dispose();
            }
        });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void EvictOverflowDockedEditors_ForceClosesPlayingOrRecordingFlyEditorAtOldestTab(bool isPlaying, bool isRecording)
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var flyHost = CreateDockableFlyHost(0x8B000001u, "EVICT_FLY");
            var flyEditor = new InternalFlyEditor(flyHost, null) { Text = flyHost.AssetName };
            var otherEditors = new List<Form>();

            try
            {
                hostForm.Show();
                DockTestEditor(mainForm, tabControlRight, flyEditor);
                SetFlyEditorState(flyEditor, isPlaying, isRecording);

                for (int i = 0; i < MainForm.MaxDockedEditors; i++)
                {
                    var editor = new Form { TopLevel = false, Text = $"Other_{i}" };
                    var page = new TabPage(editor.Text);
                    page.Controls.Add(editor);
                    tabControlRight.TabPages.Add(page);
                    editor.Show();
                    otherEditors.Add(editor);
                }

                Assert.Equal(MainForm.MaxDockedEditors + 1, tabControlRight.TabPages.Count);

                MainForm.EvictOverflowDockedEditors(tabControlRight, MainForm.MaxDockedEditors);
                Application.DoEvents();

                Assert.Equal(MainForm.MaxDockedEditors, tabControlRight.TabPages.Count);
                Assert.True(flyEditor.IsDisposed);
                Assert.False(flyEditor.IsPlaying);
                Assert.False(flyEditor.IsRecording);
            }
            finally
            {
                if (!flyEditor.IsDisposed)
                    flyEditor.Dispose();
                foreach (var editor in otherEditors)
                {
                    if (!editor.IsDisposed)
                        editor.Dispose();
                }
            }
        });
    }

    [Fact]
    public void ClearDockedAssetEditors_AssetHostOverload_ForceClosesPlayingOrRecordingFlyEditorNotInExcept()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var closeHost = CreateDockableFlyHost(0x8B000002u, "CLEAR_FLY_CLOSE");
            var keepHost = CreateDockableFlyHost(0x8B000003u, "CLEAR_FLY_KEEP");
            var flyToClose = new InternalFlyEditor(closeHost, null) { Text = closeHost.AssetName };
            var flyToKeep = new InternalFlyEditor(keepHost, null) { Text = keepHost.AssetName };

            try
            {
                hostForm.Show();
                DockTestEditor(mainForm, tabControlRight, flyToClose);
                DockTestEditor(mainForm, tabControlRight, flyToKeep);
                SetFlyEditorState(flyToClose, playing: true, recording: false);
                SetFlyEditorState(flyToKeep, playing: false, recording: true);

                mainForm.ClearDockedAssetEditors(new[] { keepHost });
                Application.DoEvents();

                Assert.True(flyToClose.IsDisposed);
                Assert.False(flyToClose.IsPlaying);
                Assert.False(flyToKeep.IsDisposed);
                Assert.True(flyToKeep.IsRecording);
                Assert.Single(tabControlRight.TabPages);
                Assert.True(tabControlRight.TabPages[0].Controls.Contains(flyToKeep));
            }
            finally
            {
                if (!flyToClose.IsDisposed)
                    flyToClose.Dispose();
                if (!flyToKeep.IsDisposed)
                    flyToKeep.Dispose();
            }
        });
    }

    [Fact]
    public void ClearDockedAssetEditors_LegacyAssetOverload_ForceClosesPlayingOrRecordingFlyEditorNotInExcept()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var closeFlyHost = LogicAssetHostTestFixtures.CreateFlyHost("EVIL_FLY_CLOSE");
            var keepFlyHost = LogicAssetHostTestFixtures.CreateFlyHost("EVIL_FLY_KEEP");
            var flyToClose = new InternalFlyEditor(closeFlyHost, null) { Text = "EVIL_FLY_CLOSE" };
            var flyToKeep = new InternalFlyEditor(keepFlyHost, null) { Text = "EVIL_FLY_KEEP" };

            try
            {
                hostForm.Show();
                DockTestEditor(mainForm, tabControlRight, flyToClose);
                DockTestEditor(mainForm, tabControlRight, flyToKeep);
                SetFlyEditorState(flyToClose, playing: false, recording: true);
                SetFlyEditorState(flyToKeep, playing: true, recording: false);

                mainForm.ClearDockedAssetEditors(new[] { keepFlyHost });
                Application.DoEvents();

                Assert.True(flyToClose.IsDisposed);
                Assert.False(flyToClose.IsRecording);
                Assert.False(flyToKeep.IsDisposed);
                Assert.True(flyToKeep.IsPlaying);
                Assert.Single(tabControlRight.TabPages);
                Assert.True(tabControlRight.TabPages[0].Controls.Contains(flyToKeep));
            }
            finally
            {
                if (!flyToClose.IsDisposed)
                    flyToClose.Dispose();
                if (!flyToKeep.IsDisposed)
                    flyToKeep.Dispose();
            }
        });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void MiddleClickTabClose_PreservesUserCloseCancellationForPlayingOrRecordingFlyEditor(bool isPlaying, bool isRecording)
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var flyHost = CreateDockableFlyHost(0x8B000004u, "MIDDLE_CLICK_FLY");
            var flyEditor = new InternalFlyEditor(flyHost, null) { Text = flyHost.AssetName };

            try
            {
                hostForm.Show();
                DockTestEditor(mainForm, tabControlRight, flyEditor);
                SetFlyEditorState(flyEditor, isPlaying, isRecording);

                var tabRect = tabControlRight.GetTabRect(0);
                int clickX = tabRect.Left + (tabRect.Width / 2);
                int clickY = tabRect.Top + (tabRect.Height / 2);
                var mouseClick = typeof(MainForm).GetMethod("tabControl1_MouseClick", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(mouseClick);

                mouseClick.Invoke(mainForm, [tabControlRight, new MouseEventArgs(MouseButtons.Middle, 1, clickX, clickY, 0)]);
                Application.DoEvents();

                Assert.False(flyEditor.IsDisposed);
                Assert.Equal(isPlaying, flyEditor.IsPlaying);
                Assert.Equal(isRecording, flyEditor.IsRecording);
                Assert.Single(tabControlRight.TabPages);
            }
            finally
            {
                if (!flyEditor.IsDisposed)
                    flyEditor.Dispose();
            }
        });
    }

    #endregion

    #region Helpers

    private static AssetHost CreateDockableTextHost(uint id, string name) =>
        AssetHost.FromEvilHop(
            new TextAsset { Id = new AssetId(id), Name = name },
            GameVersion.BFBB,
            Platform.GameCube);

    private static AssetHost CreateDockableFlyHost(uint id, string name) =>
        AssetHost.FromEvilHop(
            new FlyAsset { Id = new AssetId(id), Name = name },
            GameVersion.BFBB,
            Platform.GameCube);

    private static List<InternalEditor> GetInternalEditorsList(AssetEditorManager manager)
    {
        var field = typeof(AssetEditorManager).GetField("internalEditors", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var list = (List<InternalEditor>)field.GetValue(manager);
        Assert.NotNull(list);
        return list;
    }

    private static void SetFlyEditorState(InternalFlyEditor editor, bool playing, bool recording) =>
        editor.SetSessionState(playing, recording);

    private static AssetHost CreateNonDockableHost(uint id, EvilHop.Common.AssetType evilType, AssetType ipType, string name) =>
        AssetHost.FromEvilHop(
            new TestPayloadAsset(evilType) { Id = new AssetId(id), Name = name },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(ipType));

    private static MainForm CreateLightweightMainForm(TabControl tabControlRight, SplitContainer splitContainer2)
    {
        var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        typeof(MainForm).GetField("tabControlRight", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, tabControlRight);
        typeof(MainForm).GetField("splitContainer2", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, splitContainer2);
        typeof(MainForm).GetField("collapse", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, true);
        return mainForm;
    }

    private static void DockTestEditor(MainForm mainForm, TabControl tabControlRight, InternalEditor editor)
    {
        var page = new TabPage(editor.Text);
        editor.TopLevel = false;
        editor.FormBorderStyle = FormBorderStyle.None;
        editor.Dock = DockStyle.Fill;
        editor.IsDocked = true;
        page.Controls.Add(editor);
        tabControlRight.TabPages.Add(page);
        editor.Show();
        editor.FormClosed += (_, _) => mainForm.CloseTab(editor);
    }

    private static bool GetCollapseFlag(MainForm mainForm) =>
        (bool)typeof(MainForm).GetField("collapse", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(mainForm)!;

    private static int CountFormDroppedSubscribers(InternalEditor editor, MainForm mainForm)
    {
        var field = typeof(InternalEditor).GetField("FormDropped", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var multicast = (Delegate)field.GetValue(editor);
        if (multicast == null)
            return 0;

        return multicast.GetInvocationList().Count(d =>
            ReferenceEquals(d.Target, mainForm) && d.Method.Name == nameof(MainForm.editor_FormDropped));
    }

    private static bool HasFormDroppedSubscriber(InternalEditor editor, MainForm mainForm) =>
        CountFormDroppedSubscribers(editor, mainForm) > 0;

    private static MethodInfo FindControlSetStateMethod() =>
        typeof(Control).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .FirstOrDefault(m =>
                m.Name == "SetState" &&
                m.GetParameters().Length == 2 &&
                m.GetParameters()[1].ParameterType == typeof(bool));

    private static void MarkControlDisposed(Control control)
    {
        var setState = FindControlSetStateMethod();
        Assert.NotNull(setState);
        var flagType = setState.GetParameters()[0].ParameterType;
        object disposedFlag = flagType.IsEnum
            ? Enum.Parse(flagType, "Disposed")
            : 0x00000800;
        setState.Invoke(control, [disposedFlag, true]);
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);

            var previousArchiveManager = Program.ArchiveManager;
            var previousNameRepository = Program.NameRepository;
            var previousUndoBuffer = Program.UndoBuffer;
            try
            {
                Program.ArchiveManager = new ArchiveEditorManager();
                Program.NameRepository = new NameRepository();
                Program.UndoBuffer = new UndoBuffer();
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                Program.ArchiveManager = previousArchiveManager;
                Program.NameRepository = previousNameRepository;
                Program.UndoBuffer = previousUndoBuffer;
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "WinForms STA test did not complete within timeout.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    #endregion
}
