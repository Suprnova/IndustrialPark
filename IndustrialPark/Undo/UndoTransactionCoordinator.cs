using IndustrialPark.ArchiveEditors;
using IndustrialPark.Undo.Actions;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Undo;

internal class UndoTransactionCoordinator<TParticipant>(
    Action<IReadOnlyList<TParticipant>, IReadOnlyList<IReversibleAction>> commitCallback,
    Action<string> diagnosticCallback = null)
    where TParticipant : class
{
    private sealed class ActiveTransaction
    {
        public List<IReversibleAction> Actions { get; } = [];
        public List<TParticipant> Participants { get; } = [];
        public int Depth { get; set; }
        public bool IncludesNull { get; set; }
        public bool Invalidated { get; set; }
        public ActiveTransaction MergedInto { get; set; }

        public ActiveTransaction ResolveRoot()
        {
            var current = this;
            while (current.MergedInto != null)
                current = current.MergedInto;
            return current;
        }

        public void AddParticipant(TParticipant participant)
        {
            if (participant != null && !Participants.Contains(participant))
                Participants.Add(participant);
        }
    }

    private sealed class MultiArchiveTransactionScope(
        UndoTransactionCoordinator<TParticipant> owner,
        ActiveTransaction transaction) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            owner.EndTransactionHandle(transaction);
        }
    }

    private readonly Dictionary<TParticipant, ActiveTransaction> activeTransactions = new();
    private ActiveTransaction nullActiveTransaction;

    public bool HasActiveTransaction(TParticipant archive) =>
        archive == null ? nullActiveTransaction != null : activeTransactions.ContainsKey(archive);

    [OverloadResolutionPriority(1)]
    public void BeginTransaction(TParticipant archive) => BeginTransactionInternal(archive);

    public void BeginTransaction(IEnumerable<TParticipant> archives) => BeginTransactionInternal(archives);

    [OverloadResolutionPriority(1)]
    public IDisposable BeginTransactionScope(TParticipant archive) =>
        new MultiArchiveTransactionScope(this, BeginTransactionInternal(archive));

    public IDisposable BeginTransactionScope(IEnumerable<TParticipant> archives) =>
        new MultiArchiveTransactionScope(this, BeginTransactionInternal(archives));

    private ActiveTransaction BeginTransactionInternal(TParticipant archive)
    {
        if (archive == null)
        {
            if (nullActiveTransaction is { Depth: > 0 })
            {
                nullActiveTransaction.Depth++;
                return nullActiveTransaction;
            }
            return nullActiveTransaction = new ActiveTransaction { Depth = 1, IncludesNull = true };
        }

        if (activeTransactions.TryGetValue(archive, out var existing) && existing.Depth > 0)
        {
            existing.Depth++;
            return existing;
        }

        var tx = new ActiveTransaction { Depth = 1 };
        tx.AddParticipant(archive);
        activeTransactions[archive] = tx;
        return tx;
    }

    private ActiveTransaction BeginTransactionInternal(IEnumerable<TParticipant> archives)
    {
        var distinctParticipants = CollectDistinctParticipants(archives);
        if (distinctParticipants.Count == 0)
            return BeginTransactionInternal((TParticipant)null);
        if (distinctParticipants.Count == 1)
            return BeginTransactionInternal(distinctParticipants[0]);

        ActiveTransaction primary = null;
        for (int i = 0; i < distinctParticipants.Count; i++)
        {
            if (!activeTransactions.TryGetValue(distinctParticipants[i], out var existing) || existing.Depth <= 0)
                continue;

            if (primary == null)
                primary = existing;
            else if (!ReferenceEquals(primary, existing))
                MergeTransactionInto(existing, primary);
        }

        primary = primary == null ? new ActiveTransaction { Depth = 1 } : IncrementDepth(primary);
        for (int i = 0; i < distinctParticipants.Count; i++)
        {
            var participant = distinctParticipants[i];
            primary.AddParticipant(participant);
            activeTransactions[participant] = primary;
        }
        return primary;
    }

    private static ActiveTransaction IncrementDepth(ActiveTransaction tx)
    {
        tx.Depth++;
        return tx;
    }

    private void MergeTransactionInto(ActiveTransaction source, ActiveTransaction target)
    {
        target.Actions.AddRange(source.Actions);
        target.Depth += source.Depth;
        if (source.IncludesNull)
        {
            target.IncludesNull = true;
            nullActiveTransaction = target;
        }

        for (int i = 0; i < source.Participants.Count; i++)
        {
            var participant = source.Participants[i];
            target.AddParticipant(participant);
            activeTransactions[participant] = target;
        }

        source.Actions.Clear();
        source.Depth = 0;
        source.MergedInto = target;
    }

    public void AddActionToTransaction(TParticipant archive, IReversibleAction action)
    {
        if (action == null)
            return;

        if (archive == null)
            nullActiveTransaction?.Actions.Add(action);
        else if (activeTransactions.TryGetValue(archive, out var tx))
            tx.Actions.Add(action);
    }

    [OverloadResolutionPriority(1)]
    public void EndTransaction(TParticipant archive)
    {
        var tx = FindActiveTransaction(archive);
        if (tx == null || tx.Depth <= 0)
        {
            diagnosticCallback?.Invoke("You are trying to finish a transaction that has not started.");
            return;
        }
        CommitOrDecrementTransaction(tx);
    }

    public void EndTransaction(IEnumerable<TParticipant> archives)
    {
        var distinctParticipants = CollectDistinctParticipants(archives);
        if (distinctParticipants.Count == 0)
        {
            EndTransaction((TParticipant)null);
            return;
        }
        if (distinctParticipants.Count == 1)
        {
            EndTransaction(distinctParticipants[0]);
            return;
        }

        ActiveTransaction tx = null;
        for (int i = 0; i < distinctParticipants.Count; i++)
        {
            if (activeTransactions.TryGetValue(distinctParticipants[i], out var found) && found.Depth > 0)
            {
                tx = found;
                break;
            }
        }

        if (tx == null)
        {
            diagnosticCallback?.Invoke("You are trying to finish a transaction that has not started.");
            return;
        }
        CommitOrDecrementTransaction(tx);
    }

    private void EndTransactionHandle(ActiveTransaction handle)
    {
        if (handle == null)
            return;

        var tx = handle.ResolveRoot();
        if (tx.Invalidated)
            return;

        if (tx.Depth <= 0)
        {
            diagnosticCallback?.Invoke("You are trying to finish a transaction that has not started.");
            return;
        }
        CommitOrDecrementTransaction(tx);
    }

    private void CommitOrDecrementTransaction(ActiveTransaction tx)
    {
        tx.Depth--;
        if (tx.Depth > 0)
            return;

        DetachTransaction(tx);
        commitCallback?.Invoke(tx.Participants, tx.Actions);
    }

    private void DetachTransaction(ActiveTransaction tx)
    {
        if (tx.IncludesNull && ReferenceEquals(nullActiveTransaction, tx))
            nullActiveTransaction = null;

        for (int i = 0; i < tx.Participants.Count; i++)
        {
            var participant = tx.Participants[i];
            if (activeTransactions.TryGetValue(participant, out var current) && ReferenceEquals(current, tx))
                activeTransactions.Remove(participant);
        }
    }

    public void RemoveTransaction(TParticipant archive)
    {
        var tx = FindActiveTransaction(archive);
        if (tx == null)
            return;

        DetachTransaction(tx);
        tx.Actions.Clear();
        tx.Depth = 0;
        tx.Invalidated = true;
    }

    private ActiveTransaction FindActiveTransaction(TParticipant archive) =>
        archive == null
            ? nullActiveTransaction
            : (activeTransactions.TryGetValue(archive, out var found) ? found : null);

    private static List<TParticipant> CollectDistinctParticipants(IEnumerable<TParticipant> archives)
    {
        var distinct = new List<TParticipant>();
        if (archives != null)
        {
            foreach (var participant in archives)
            {
                if (participant != null && !distinct.Contains(participant))
                    distinct.Add(participant);
            }
        }
        return distinct;
    }
}

internal sealed class UndoTransactionCoordinator(
    Action<MultiAction> commitAction,
    Action<string> diagnosticCallback = null)
    : UndoTransactionCoordinator<ArchiveEditor>(
        (participants, actions) =>
        {
            MultiAction multiAction = participants.Count switch
            {
                0 => new MultiAction((ArchiveEditor)null, actions),
                1 => new MultiAction(participants[0], actions),
                _ => new MultiAction(participants, actions)
            };
            commitAction?.Invoke(multiAction);
        },
        diagnosticCallback);
