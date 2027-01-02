using IndustrialPark.ArchiveEditors;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.Undo;

public sealed class UndoBufferErrorHandlingTests
{
    private sealed class DelegateReversibleAction(string name, Action onUndo, Action onRedo) : IReversibleAction
    {
        public void Undo() => onUndo?.Invoke();
        public void Redo() => onRedo?.Invoke();
        public override string ToString() => name;
    }

    private sealed class HeadlessNotificationHarness
    {
        private static readonly FieldInfo RefreshCoordinatorField =
            typeof(ArchiveEditor).GetField("refreshCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!;

        public ArchiveEditor Editor { get; }
        public ArchiveRefreshCoordinator RefreshCoordinator { get; }
        public List<ArchiveRefreshKind> StateChangedNotifications { get; } = [];
        public int RefreshFlushedCount { get; private set; }
        public int ChangesMadeCount { get; private set; }

        public HeadlessNotificationHarness()
        {
            Editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            RefreshCoordinator = new ArchiveRefreshCoordinator(
                flush => flush(),
                () => true,
                _ => RefreshFlushedCount++);
            RefreshCoordinatorField.SetValue(Editor, RefreshCoordinator);

            Editor.ArchiveStateChanged += kind =>
            {
                StateChangedNotifications.Add(kind);
                Editor.MarkArchiveChanged();
                RefreshCoordinator.RequestRefresh(kind);
            };

            Editor.ChangesMade += () => ChangesMadeCount++;
        }

        public void ResetCounts()
        {
            StateChangedNotifications.Clear();
            RefreshFlushedCount = 0;
            ChangesMadeCount = 0;
        }
    }

    [Fact]
    public void Undo_WhenActionThrows_PreservesIndexStateSkipsEventsAndPropagatesException()
    {
        var undoBuffer = new UndoBuffer();
        var log = new List<string>();
        bool shouldThrow = true;

        undoBuffer.AddAction(new MultiAction(null, [
            new DelegateReversibleAction("first", () => log.Add("undo:first"), () => log.Add("redo:first"))
        ]));
        undoBuffer.AddAction(new MultiAction(null, [
            new DelegateReversibleAction(
                "second",
                () =>
                {
                    if (shouldThrow)
                        throw new InvalidOperationException("undo failure");
                    log.Add("undo:second");
                },
                () => log.Add("redo:second"))
        ]));

        int changedCount = 0;
        int undoneCount = 0;
        undoBuffer.Changed += () => changedCount++;
        undoBuffer.ActionUndone += _ => undoneCount++;

        bool canUndoBefore = undoBuffer.CanUndo;
        bool canRedoBefore = undoBuffer.CanRedo;
        string snapshotBefore = undoBuffer.ToString();

        var ex = Assert.Throws<InvalidOperationException>(() => undoBuffer.Undo());
        Assert.Equal("undo failure", ex.Message);

        Assert.Equal(canUndoBefore, undoBuffer.CanUndo);
        Assert.Equal(canRedoBefore, undoBuffer.CanRedo);
        Assert.Equal(snapshotBefore, undoBuffer.ToString());
        Assert.Equal(0, changedCount);
        Assert.Equal(0, undoneCount);
        Assert.Empty(log);

        // Once the error condition clears, Undo() targets the exact same entry ("second")
        shouldThrow = false;
        undoBuffer.Undo();
        Assert.Equal(["undo:second"], log);
        Assert.Equal(1, changedCount);
        Assert.Equal(1, undoneCount);
        Assert.True(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);
    }

    [Fact]
    public void Redo_WhenActionThrows_PreservesIndexStateSkipsEventsAndPropagatesException()
    {
        var undoBuffer = new UndoBuffer();
        var log = new List<string>();
        bool shouldThrow = true;

        undoBuffer.AddAction(new MultiAction(null, [
            new DelegateReversibleAction("first", () => log.Add("undo:first"), () => log.Add("redo:first"))
        ]));
        undoBuffer.AddAction(new MultiAction(null, [
            new DelegateReversibleAction(
                "second",
                () => log.Add("undo:second"),
                () =>
                {
                    if (shouldThrow)
                        throw new InvalidOperationException("redo failure");
                    log.Add("redo:second");
                })
        ]));

        undoBuffer.Undo();
        log.Clear();

        int changedCount = 0;
        int redoneCount = 0;
        undoBuffer.Changed += () => changedCount++;
        undoBuffer.ActionRedone += _ => redoneCount++;

        bool canUndoBefore = undoBuffer.CanUndo;
        bool canRedoBefore = undoBuffer.CanRedo;
        string snapshotBefore = undoBuffer.ToString();

        var ex = Assert.Throws<InvalidOperationException>(() => undoBuffer.Redo());
        Assert.Equal("redo failure", ex.Message);

        Assert.Equal(canUndoBefore, undoBuffer.CanUndo);
        Assert.Equal(canRedoBefore, undoBuffer.CanRedo);
        Assert.Equal(snapshotBefore, undoBuffer.ToString());
        Assert.Equal(0, changedCount);
        Assert.Equal(0, redoneCount);
        Assert.Empty(log);

        // Once the error condition clears, Redo() targets the exact same entry ("second")
        shouldThrow = false;
        undoBuffer.Redo();
        Assert.Equal(["redo:second"], log);
        Assert.Equal(1, changedCount);
        Assert.Equal(1, redoneCount);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
    }

    [Fact]
    public void UndoAndRedo_ReentrancyGuard_BlocksNestedCallsAndResetsAfterSuccessAndFailure()
    {
        var undoBuffer = new UndoBuffer();
        var log = new List<string>();
        bool throwOnSecondUndo = false;
        bool throwOnSecondRedo = false;

        undoBuffer.AddAction(new MultiAction(null, [
            new DelegateReversibleAction("first", () => log.Add("undo:first"), () => log.Add("redo:first"))
        ]));
        undoBuffer.AddAction(new MultiAction(null, [
            new DelegateReversibleAction(
                "second",
                () =>
                {
                    log.Add("undo:second:start");
                    // Re-entrant Undo/Redo calls while action.Undo() is in flight must be ignored
                    undoBuffer.Undo();
                    undoBuffer.Redo();
                    if (throwOnSecondUndo)
                        throw new InvalidOperationException("reentrant undo fail");
                    log.Add("undo:second:end");
                },
                () =>
                {
                    log.Add("redo:second:start");
                    // Re-entrant Redo/Undo calls while action.Redo() is in flight must be ignored
                    undoBuffer.Redo();
                    undoBuffer.Undo();
                    if (throwOnSecondRedo)
                        throw new InvalidOperationException("reentrant redo fail");
                    log.Add("redo:second:end");
                })
        ]));

        int listenerReentrancyAttempts = 0;
        bool observedCanUndoInChanged = false;
        bool observedCanRedoInChanged = false;

        undoBuffer.Changed += () =>
        {
            observedCanUndoInChanged = undoBuffer.CanUndo;
            observedCanRedoInChanged = undoBuffer.CanRedo;
            listenerReentrancyAttempts++;
            undoBuffer.Undo();
            undoBuffer.Redo();
        };
        undoBuffer.ActionUndone += _ => undoBuffer.Undo();
        undoBuffer.ActionRedone += _ => undoBuffer.Redo();

        // 1. Re-entrant calls during normal Undo and its events are blocked, and CanUndo/CanRedo reflect post-commit state
        undoBuffer.Undo();
        Assert.Equal(["undo:second:start", "undo:second:end"], log);
        Assert.Equal(1, listenerReentrancyAttempts);
        Assert.True(observedCanUndoInChanged);
        Assert.True(observedCanRedoInChanged);
        Assert.True(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);

        // 2. Guard reset after normal Undo allows subsequent Redo, which also blocks nested calls
        log.Clear();
        throwOnSecondRedo = true;
        Assert.Throws<InvalidOperationException>(() => undoBuffer.Redo());
        Assert.Equal(["redo:second:start"], log);
        Assert.True(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);

        // 3. Guard reset after throwing Redo allows Redo to succeed
        log.Clear();
        throwOnSecondRedo = false;
        undoBuffer.Redo();
        Assert.Equal(["redo:second:start", "redo:second:end"], log);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);

        // 4. Guard reset after throwing Undo allows Undo to succeed
        log.Clear();
        throwOnSecondUndo = true;
        Assert.Throws<InvalidOperationException>(() => undoBuffer.Undo());
        Assert.Equal(["undo:second:start"], log);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);

        log.Clear();
        throwOnSecondUndo = false;
        undoBuffer.Undo();
        Assert.Equal(["undo:second:start", "undo:second:end"], log);
        Assert.True(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);

        // 5. Subsequent Undo reaches "first"
        log.Clear();
        undoBuffer.Undo();
        Assert.Equal(["undo:first"], log);
        Assert.False(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);
    }

    [Fact]
    public void MultiAction_PartialFailureInUndoAndRedo_NotifiesArchiveEditorAndFlushesMutationBatch()
    {
        var harness = new HeadlessNotificationHarness();
        var undoBuffer = new UndoBuffer();
        var log = new List<string>();
        bool failSecondUndo = true;
        bool failSecondRedo = true;

        // MultiAction.Undo runs in reverse order: sub2 then sub1.
        // MultiAction.Redo runs in forward order: sub1 then sub2.
        var multi = new MultiAction(harness.Editor, [
            new DelegateReversibleAction(
                "sub1",
                () =>
                {
                    if (failSecondUndo)
                        throw new InvalidOperationException("sub1 undo failed after sub2 completed");
                    log.Add("undo:sub1");
                },
                () => log.Add("redo:sub1")),
            new DelegateReversibleAction(
                "sub2",
                () => log.Add("undo:sub2"),
                () =>
                {
                    if (failSecondRedo)
                        throw new InvalidOperationException("sub2 redo failed after sub1 completed");
                    log.Add("redo:sub2");
                })
        ]);

        undoBuffer.AddAction(multi);
        string snapshotBeforeUndo = undoBuffer.ToString();

        // Undo: sub2 completes, sub1 throws -> NotifyArchiveStateChanged still fires and mutation batch flushes
        var undoEx = Assert.Throws<InvalidOperationException>(() => undoBuffer.Undo());
        Assert.Equal("sub1 undo failed after sub2 completed", undoEx.Message);
        Assert.Equal(["undo:sub2"], log);
        Assert.Single(harness.StateChangedNotifications);
        Assert.Equal(1, harness.RefreshFlushedCount);
        Assert.Equal(1, harness.ChangesMadeCount);
        Assert.Equal(snapshotBeforeUndo, undoBuffer.ToString());
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);

        // Allow Undo to succeed cleanly, then test partial failure on Redo
        log.Clear();
        harness.ResetCounts();
        failSecondUndo = false;
        undoBuffer.Undo();
        Assert.Equal(["undo:sub2", "undo:sub1"], log);
        Assert.Single(harness.StateChangedNotifications);
        Assert.Equal(1, harness.RefreshFlushedCount);

        log.Clear();
        harness.ResetCounts();
        string snapshotBeforeRedo = undoBuffer.ToString();

        // Redo: sub1 completes, sub2 throws -> NotifyArchiveStateChanged still fires and mutation batch flushes
        var redoEx = Assert.Throws<InvalidOperationException>(() => undoBuffer.Redo());
        Assert.Equal("sub2 redo failed after sub1 completed", redoEx.Message);
        Assert.Equal(["redo:sub1"], log);
        Assert.Single(harness.StateChangedNotifications);
        Assert.Equal(1, harness.RefreshFlushedCount);
        Assert.Equal(1, harness.ChangesMadeCount);
        Assert.Equal(snapshotBeforeRedo, undoBuffer.ToString());
        Assert.False(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);
    }

    [Fact]
    public void MultiAction_FirstSubActionThrowsOrEmpty_HandlesNotificationConsistentlyWithoutSecondaryErrors()
    {
        var harness = new HeadlessNotificationHarness();

        // Empty MultiAction with real ArchiveEditor and with null ArchiveEditor
        var emptyWithEditor = new MultiAction(harness.Editor, []);
        emptyWithEditor.Undo();
        emptyWithEditor.Redo();
        Assert.Empty(harness.StateChangedNotifications);
        Assert.Equal(0, harness.RefreshFlushedCount);

        var emptyWithNullEditor = new MultiAction(null, []);
        emptyWithNullEditor.Undo();
        emptyWithNullEditor.Redo();

        // First sub-action throws on Undo (last element) and Redo (first element) before any earlier sub-action completes
        var throwingWithEditor = new MultiAction(harness.Editor, [
            new DelegateReversibleAction(
                "first",
                () => { },
                () => throw new InvalidOperationException("first redo threw")),
            new DelegateReversibleAction(
                "second",
                () => throw new InvalidOperationException("first undo threw"),
                () => { })
        ]);

        var undoEx = Assert.Throws<InvalidOperationException>(() => throwingWithEditor.Undo());
        Assert.Equal("first undo threw", undoEx.Message);
        Assert.Empty(harness.StateChangedNotifications);

        var redoEx = Assert.Throws<InvalidOperationException>(() => throwingWithEditor.Redo());
        Assert.Equal("first redo threw", redoEx.Message);
        Assert.Empty(harness.StateChangedNotifications);

        // Same behavior with null ArchiveEditor (no NullReferenceException in finally)
        var partialWithNullEditor = new MultiAction(null, [
            new DelegateReversibleAction("first", () => throw new InvalidOperationException("second undo threw"), () => { }),
            new DelegateReversibleAction("second", () => { }, () => throw new InvalidOperationException("second redo threw"))
        ]);

        Assert.Equal("second undo threw", Assert.Throws<InvalidOperationException>(() => partialWithNullEditor.Undo()).Message);
        Assert.Equal("second redo threw", Assert.Throws<InvalidOperationException>(() => partialWithNullEditor.Redo()).Message);
    }
}
