using IndustrialPark.Undo;
using IndustrialPark.Undo.Actions;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest.Undo;

public sealed class UndoTransactionTargetTests
{
    private sealed class DelegateReversibleAction(string name, Action onUndo, Action onRedo) : IReversibleAction
    {
        public void Undo() => onUndo?.Invoke();
        public void Redo() => onRedo?.Invoke();
        public override string ToString() => name;
    }

    private sealed class TrackingDisposable(string id, List<string> log, bool throwOnDispose = false) : IDisposable
    {
        public void Dispose()
        {
            log.Add($"dispose:{id}");
            if (throwOnDispose)
                throw new InvalidOperationException($"dispose failed:{id}");
        }
    }

    private sealed class FakeUndoTransactionTarget : IUndoTransactionTarget
    {
        public Func<MultiAction, bool> IsBusyPredicate { get; set; } = static _ => false;
        public Func<MultiAction, IDisposable> BeginBatchFunc { get; set; } = static _ => null;
        public int BusyCheckCount { get; private set; }
        public int BeginBatchCount { get; private set; }

        public bool IsTargetBusyOrClosing(MultiAction action)
        {
            BusyCheckCount++;
            return IsBusyPredicate(action);
        }

        public IDisposable BeginMutationBatches(MultiAction action)
        {
            BeginBatchCount++;
            return BeginBatchFunc(action);
        }
    }

    [Fact]
    public void UndoBuffer_WithFakeTarget_GatesBusyAndWrapsUndoRedoInMutationBatches()
    {
        var log = new List<string>();
        bool isBusy = false;
        var target = new FakeUndoTransactionTarget
        {
            IsBusyPredicate = _ => isBusy,
            BeginBatchFunc = _ =>
            {
                log.Add("batch:open");
                return new TrackingDisposable("batch", log);
            }
        };

        var undoBuffer = new UndoBuffer(
            UndoBuffer.DefaultMaxActionCount,
            UndoBuffer.DefaultMaxSerializedBytes,
            diagnosticCallback: null,
            transactionTarget: target);

        undoBuffer.AddAction(new MultiAction(null, [
            new DelegateReversibleAction("edit", () => log.Add("action:undo"), () => log.Add("action:redo"))
        ]));

        // Busy target blocks CanUndo and Undo without opening a batch.
        isBusy = true;
        Assert.False(undoBuffer.CanUndo);
        undoBuffer.Undo();
        Assert.Equal(0, target.BeginBatchCount);
        Assert.Empty(log);

        // Idle target runs Undo inside mutation batch.
        isBusy = false;
        Assert.True(undoBuffer.CanUndo);
        undoBuffer.Undo();
        Assert.Equal(["batch:open", "action:undo", "dispose:batch"], log);
        Assert.False(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);

        // Busy target blocks CanRedo and Redo without opening a batch.
        log.Clear();
        isBusy = true;
        Assert.False(undoBuffer.CanRedo);
        undoBuffer.Redo();
        Assert.Equal(1, target.BeginBatchCount);
        Assert.Empty(log);

        // Idle target runs Redo inside mutation batch.
        isBusy = false;
        Assert.True(undoBuffer.CanRedo);
        undoBuffer.Redo();
        Assert.Equal(["batch:open", "action:redo", "dispose:batch"], log);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
    }

    [Fact]
    public void UndoBuffer_WhenBatchBeginOrDisposeThrows_PreservesIndexSkipsEventsAndResetsReentrancyGuard()
    {
        var log = new List<string>();
        bool failBegin = true;
        bool failDispose = false;
        var target = new FakeUndoTransactionTarget
        {
            BeginBatchFunc = _ =>
            {
                if (failBegin)
                    throw new InvalidOperationException("batch open failed");
                log.Add("batch:open");
                return new TrackingDisposable("batch", log, throwOnDispose: failDispose);
            }
        };

        var undoBuffer = new UndoBuffer(
            UndoBuffer.DefaultMaxActionCount,
            UndoBuffer.DefaultMaxSerializedBytes,
            diagnosticCallback: null,
            transactionTarget: target);

        undoBuffer.AddAction(new MultiAction(null, [
            new DelegateReversibleAction("edit", () => log.Add("action:undo"), () => log.Add("action:redo"))
        ]));

        int changedCount = 0;
        int undoneCount = 0;
        undoBuffer.Changed += () => changedCount++;
        undoBuffer.ActionUndone += _ => undoneCount++;

        // 1. BeginMutationBatches throws -> action does not run, index and events stay intact.
        var openEx = Assert.Throws<InvalidOperationException>(() => undoBuffer.Undo());
        Assert.Equal("batch open failed", openEx.Message);
        Assert.Empty(log);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
        Assert.Equal(0, changedCount);
        Assert.Equal(0, undoneCount);

        // 2. Batch Dispose throws -> index and events stay intact, and re-entrancy guard resets.
        failBegin = false;
        failDispose = true;
        var disposeEx = Assert.Throws<InvalidOperationException>(() => undoBuffer.Undo());
        Assert.Equal("dispose failed:batch", disposeEx.Message);
        Assert.Equal(["batch:open", "action:undo", "dispose:batch"], log);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
        Assert.Equal(0, changedCount);
        Assert.Equal(0, undoneCount);

        // 3. Subsequent Undo succeeds once target stops throwing.
        log.Clear();
        failDispose = false;
        undoBuffer.Undo();
        Assert.Equal(["batch:open", "action:undo", "dispose:batch"], log);
        Assert.False(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);
        Assert.Equal(1, changedCount);
        Assert.Equal(1, undoneCount);
    }

    [Fact]
    public void ArchiveEditorUndoTarget_BeginMutationBatches_DisposesOpenedBatchesInReverseOrderOnFailure()
    {
        var log = new List<string>();
        string[] targets = ["editor-1", "editor-2", "editor-3"];

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ArchiveEditorUndoTarget.BeginMutationBatches(
                targets,
                name =>
                {
                    log.Add($"open:{name}");
                    if (name == "editor-3")
                        throw new InvalidOperationException("editor-3 busy");
                    return new TrackingDisposable(name, log);
                }));

        Assert.Equal("editor-3 busy", ex.Message);
        Assert.Equal(
            ["open:editor-1", "open:editor-2", "open:editor-3", "dispose:editor-2", "dispose:editor-1"],
            log);
    }

    [Fact]
    public void ArchiveEditorUndoTarget_CompositeDisposable_DisposesInReverseOrderEvenWhenOneThrows()
    {
        var log = new List<string>();
        string[] targets = ["editor-1", "editor-2", "editor-3"];

        var composite = ArchiveEditorUndoTarget.BeginMutationBatches(
            targets,
            name => new TrackingDisposable(name, log, throwOnDispose: name == "editor-2"));

        Assert.NotNull(composite);

        var ex = Assert.Throws<InvalidOperationException>(() => composite.Dispose());
        Assert.Equal("dispose failed:editor-2", ex.Message);
        Assert.Equal(["dispose:editor-3", "dispose:editor-2", "dispose:editor-1"], log);
    }
}
