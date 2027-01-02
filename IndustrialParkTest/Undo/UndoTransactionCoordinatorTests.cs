using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest.Undo;

public sealed class UndoTransactionCoordinatorTests
{
    private sealed class NamedAction(string name) : IReversibleAction
    {
        public string Name => name;
        public void Undo() { }
        public void Redo() { }
        public override string ToString() => name;
    }

    private sealed record CommittedTransaction(
        IReadOnlyList<string> Participants,
        IReadOnlyList<IReversibleAction> Actions);

    private static (
        UndoTransactionCoordinator<string> Coordinator,
        List<CommittedTransaction> Commits,
        List<string> Diagnostics)
        CreateCoordinator()
    {
        var commits = new List<CommittedTransaction>();
        var diagnostics = new List<string>();
        var coordinator = new UndoTransactionCoordinator<string>(
            (participants, actions) => commits.Add(new CommittedTransaction([.. participants], [.. actions])),
            diagnostics.Add);
        return (coordinator, commits, diagnostics);
    }

    [Fact]
    public void NestedSingleParticipantScopes_CommitOnlyWhenOutermostEnds()
    {
        var (coordinator, commits, diagnostics) = CreateCoordinator();
        var first = new NamedAction("first");
        var second = new NamedAction("second");

        Assert.False(coordinator.HasActiveTransaction("A"));

        using (coordinator.BeginTransactionScope("A"))
        {
            Assert.True(coordinator.HasActiveTransaction("A"));
            coordinator.AddActionToTransaction("A", first);

            using (coordinator.BeginTransactionScope("A"))
            {
                coordinator.AddActionToTransaction("A", second);
                Assert.Empty(commits);
            }

            Assert.True(coordinator.HasActiveTransaction("A"));
            Assert.Empty(commits);
        }

        Assert.False(coordinator.HasActiveTransaction("A"));
        Assert.Empty(diagnostics);
        var committed = Assert.Single(commits);
        Assert.Equal(["A"], committed.Participants);
        Assert.Equal<IReversibleAction>([first, second], committed.Actions);
    }

    [Fact]
    public void NullParticipantTransactions_SupportNestingAndEmptyEnumerableFallback()
    {
        var (coordinator, commits, diagnostics) = CreateCoordinator();
        var action1 = new NamedAction("null-1");
        var action2 = new NamedAction("null-2");

        Assert.False(coordinator.HasActiveTransaction(null));

        using (coordinator.BeginTransactionScope((string)null))
        {
            Assert.True(coordinator.HasActiveTransaction(null));
            coordinator.AddActionToTransaction(null, action1);

            using (coordinator.BeginTransactionScope([null, null]))
            {
                coordinator.AddActionToTransaction(null, action2);
                Assert.Empty(commits);
            }

            Assert.True(coordinator.HasActiveTransaction(null));
            Assert.Empty(commits);
        }

        Assert.False(coordinator.HasActiveTransaction(null));
        Assert.Empty(diagnostics);
        var committed = Assert.Single(commits);
        Assert.Empty(committed.Participants);
        Assert.Equal<IReversibleAction>([action1, action2], committed.Actions);
    }

    [Fact]
    public void UnionFindMerging_MergesDisjointActiveTransactionsIntoSingleCommit()
    {
        var (coordinator, commits, diagnostics) = CreateCoordinator();
        var aAction = new NamedAction("a-action");
        var bAction = new NamedAction("b-action");
        var cAction = new NamedAction("c-action");

        var scopeA = coordinator.BeginTransactionScope("A");
        coordinator.AddActionToTransaction("A", aAction);

        var scopeB = coordinator.BeginTransactionScope("B");
        coordinator.AddActionToTransaction("B", bAction);

        // Multi-participant scope merges A and B and adds C; total depth becomes 1 + 1 + 1 = 3.
        var scopeABC = coordinator.BeginTransactionScope(["A", "B", "C"]);
        coordinator.AddActionToTransaction("C", cAction);

        Assert.True(coordinator.HasActiveTransaction("A"));
        Assert.True(coordinator.HasActiveTransaction("B"));
        Assert.True(coordinator.HasActiveTransaction("C"));

        scopeABC.Dispose();
        Assert.Empty(commits);
        Assert.True(coordinator.HasActiveTransaction("A"));
        Assert.True(coordinator.HasActiveTransaction("B"));
        Assert.True(coordinator.HasActiveTransaction("C"));

        scopeB.Dispose();
        Assert.Empty(commits);

        scopeA.Dispose();
        Assert.Empty(diagnostics);
        Assert.False(coordinator.HasActiveTransaction("A"));
        Assert.False(coordinator.HasActiveTransaction("B"));
        Assert.False(coordinator.HasActiveTransaction("C"));

        var committed = Assert.Single(commits);
        Assert.Equal(["A", "B", "C"], committed.Participants);
        Assert.Equal<IReversibleAction>([aAction, bAction, cAction], committed.Actions);
    }

    [Fact]
    public void OutOfOrderScopeDisposal_AndDoubleDispose_CommitExactlyOnce()
    {
        var (coordinator, commits, diagnostics) = CreateCoordinator();
        var a1 = new NamedAction("a1");
        var b1 = new NamedAction("b1");

        var scopeA = coordinator.BeginTransactionScope("A");
        coordinator.AddActionToTransaction("A", a1);

        var scopeB = coordinator.BeginTransactionScope("B");
        coordinator.AddActionToTransaction("B", b1);

        var scopeAB = coordinator.BeginTransactionScope(["A", "B"]);

        // Dispose in out-of-order sequence: A first, then B (merged handle), then AB.
        scopeA.Dispose();
        scopeA.Dispose(); // Idempotent double-dispose must not decrement depth twice or emit diagnostics.
        Assert.Empty(commits);

        scopeB.Dispose();
        scopeB.Dispose();
        Assert.Empty(commits);

        scopeAB.Dispose();
        scopeAB.Dispose();

        Assert.Empty(diagnostics);
        Assert.False(coordinator.HasActiveTransaction("A"));
        Assert.False(coordinator.HasActiveTransaction("B"));

        var committed = Assert.Single(commits);
        Assert.Equal(["A", "B"], committed.Participants);
        Assert.Equal<IReversibleAction>([a1, b1], committed.Actions);
    }

    [Fact]
    public void RemoveTransaction_InvalidatesMergedTransactionAndSuppressesLateScopeDisposal()
    {
        var (coordinator, commits, diagnostics) = CreateCoordinator();
        var scopeA = coordinator.BeginTransactionScope("A");
        coordinator.AddActionToTransaction("A", new NamedAction("a-action"));

        var scopeAB = coordinator.BeginTransactionScope(["A", "B"]);
        coordinator.AddActionToTransaction("B", new NamedAction("b-action"));

        Assert.True(coordinator.HasActiveTransaction("A"));
        Assert.True(coordinator.HasActiveTransaction("B"));

        // Removing participant B invalidates the entire merged transaction and detaches both A and B.
        coordinator.RemoveTransaction("B");

        Assert.False(coordinator.HasActiveTransaction("A"));
        Assert.False(coordinator.HasActiveTransaction("B"));

        // Disposing previously captured scopes must be a silent no-op (no commit, no diagnostic).
        scopeAB.Dispose();
        scopeA.Dispose();

        Assert.Empty(commits);
        Assert.Empty(diagnostics);

        // New transactions on A and B work cleanly afterward.
        var fresh = new NamedAction("fresh");
        using (coordinator.BeginTransactionScope("A"))
        {
            coordinator.AddActionToTransaction("A", fresh);
        }

        var committed = Assert.Single(commits);
        Assert.Equal(["A"], committed.Participants);
        Assert.Equal<IReversibleAction>([fresh], committed.Actions);
    }

    [Fact]
    public void RemoveTransaction_NullParticipant_InvalidatesNullTransaction()
    {
        var (coordinator, commits, diagnostics) = CreateCoordinator();
        var scope = coordinator.BeginTransactionScope((string)null);
        coordinator.AddActionToTransaction(null, new NamedAction("null-action"));

        Assert.True(coordinator.HasActiveTransaction(null));
        coordinator.RemoveTransaction(null);
        Assert.False(coordinator.HasActiveTransaction(null));

        scope.Dispose();
        Assert.Empty(commits);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void EndTransaction_WithoutActiveTransaction_InvokesDiagnosticCallback()
    {
        var (coordinator, commits, diagnostics) = CreateCoordinator();

        coordinator.EndTransaction("A");
        coordinator.EndTransaction((string)null);
        coordinator.EndTransaction(["A", "B"]);

        Assert.Empty(commits);
        Assert.Equal(3, diagnostics.Count);
        Assert.All(diagnostics, msg => Assert.Contains("not started", msg, StringComparison.OrdinalIgnoreCase));
    }
}
