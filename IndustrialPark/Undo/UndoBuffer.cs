using IndustrialPark.ArchiveEditors;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using IndustrialPark.Undo.Actions;

namespace IndustrialPark.Undo;

public class UndoBuffer
{
    public const int DefaultMaxActionCount = 200;
    public const long DefaultMaxSerializedBytes = 256L * 1024 * 1024;

    private readonly record struct UndoEntry(MultiAction Action, long SerializedBytes);

    private sealed class ActiveTransaction
    {
        public List<IReversibleAction> Actions { get; } = [];
        public List<ArchiveEditor> Participants { get; } = [];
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

        public void AddParticipant(ArchiveEditor editor)
        {
            if (editor != null && !Participants.Contains(editor))
                Participants.Add(editor);
        }
    }

    private sealed class MultiArchiveTransactionScope(UndoBuffer owner, ActiveTransaction transaction) : IDisposable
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

    private sealed class CompositeDisposable(List<IDisposable> disposables) : IDisposable
    {
        public void Dispose()
        {
            for (int i = disposables.Count - 1; i >= 0; i--)
                disposables[i]?.Dispose();
        }
    }

    private readonly List<UndoEntry> entries = [];
    private readonly Dictionary<ArchiveEditor, ActiveTransaction> activeTransactions = new();
    private ActiveTransaction nullActiveTransaction;
    private readonly Action<string> diagnosticCallback;
    private readonly Func<MultiAction, bool> isTargetBusyOrClosing;
    private int currentIndex = -1;
    private long currentSerializedBytes = 0;
    private bool isExecutingUndoRedo;

    public int MaxActionCount { get; }
    public long MaxSerializedBytes { get; }
    public int ActionCount => entries.Count;
    public long EstimatedSerializedBytes => currentSerializedBytes;

    public bool CanUndo => currentIndex >= 0 && !IsTargetBusyOrClosing(entries[currentIndex].Action);
    public bool CanRedo => currentIndex < entries.Count - 1 && !IsTargetBusyOrClosing(entries[currentIndex + 1].Action);

    internal bool HasActiveTransaction(ArchiveEditor archive) =>
        archive == null ? nullActiveTransaction != null : activeTransactions.ContainsKey(archive);

    /// <summary>
    /// Raised whenever CanUndo or CanRedo may have changed.
    /// </summary>
    public event Action Changed;
    public event Action<MultiAction> ActionAdded;
    public event Action<MultiAction> ActionUndone;
    public event Action<MultiAction> ActionRedone;

    public UndoBuffer(
        int maxActionCount = DefaultMaxActionCount,
        long maxSerializedBytes = DefaultMaxSerializedBytes,
        Action<string> diagnosticCallback = null)
        : this(maxActionCount, maxSerializedBytes, diagnosticCallback, DefaultIsTargetBusyOrClosing)
    {
    }

    internal UndoBuffer(
        int maxActionCount,
        long maxSerializedBytes,
        Action<string> diagnosticCallback,
        Func<MultiAction, bool> isTargetBusyOrClosing)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxActionCount, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxSerializedBytes, 0);

        MaxActionCount = maxActionCount;
        MaxSerializedBytes = maxSerializedBytes;
        this.diagnosticCallback = diagnosticCallback ?? (static message => Debug.WriteLine(message));
        this.isTargetBusyOrClosing = isTargetBusyOrClosing ?? DefaultIsTargetBusyOrClosing;
    }

    private static bool DefaultIsTargetBusyOrClosing(MultiAction action)
    {
        if (action == null)
            return false;

        var editors = action.ArchiveEditors;
        for (int i = 0; i < editors.Count; i++)
        {
            if (editors[i].IsBusyOrClosing)
                return true;
        }

        return false;
    }

    private bool IsTargetBusyOrClosing(MultiAction action) =>
        isTargetBusyOrClosing(action);

    private static IDisposable BeginMutationBatches(MultiAction action)
    {
        if (action == null)
            return null;

        var editors = action.ArchiveEditors;
        if (editors.Count == 0)
            return null;

        if (editors.Count == 1)
            return editors[0].BeginMutationBatch();

        var batches = new List<IDisposable>(editors.Count);
        try
        {
            for (int i = 0; i < editors.Count; i++)
            {
                var batch = editors[i].BeginMutationBatch();
                if (batch != null)
                    batches.Add(batch);
            }
        }
        catch
        {
            for (int i = batches.Count - 1; i >= 0; i--)
                batches[i].Dispose();
            throw;
        }

        return batches.Count switch
        {
            0 => null,
            1 => batches[0],
            _ => new CompositeDisposable(batches)
        };
    }

    public void Undo()
    {
        if (isExecutingUndoRedo || !CanUndo)
            return;

        isExecutingUndoRedo = true;
        try
        {
            var action = entries[currentIndex].Action;
            using (BeginMutationBatches(action))
            {
                action.Undo();
            }
            currentIndex--;
            Changed?.Invoke();
            ActionUndone?.Invoke(action);
        }
        finally
        {
            isExecutingUndoRedo = false;
        }
    }

    public void Redo()
    {
        if (isExecutingUndoRedo || !CanRedo)
            return;

        isExecutingUndoRedo = true;
        try
        {
            var action = entries[currentIndex + 1].Action;
            using (BeginMutationBatches(action))
            {
                action.Redo();
            }
            currentIndex++;
            Changed?.Invoke();
            ActionRedone?.Invoke(action);
        }
        finally
        {
            isExecutingUndoRedo = false;
        }
    }

    public void RemoveActionsOfArchive(ArchiveEditor archiveEditor)
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].Action.TargetsArchiveEditor(archiveEditor))
            {
                if (i <= currentIndex)
                    currentIndex--;
                currentSerializedBytes -= entries[i].SerializedBytes;
                entries.RemoveAt(i);
            }
        }
        RemoveTransaction(archiveEditor);
        Changed?.Invoke();
    }

    public override string ToString()
    {
        var result = new StringBuilder();
        if (currentIndex == -1)
            result.AppendLine("[Current State]");
        for (int i = 0; i < entries.Count; i++)
        {
            result.AppendLine(entries[i].Action.ToString().TrimEnd('\r', '\n'));
            if (currentIndex == i)
                result.AppendLine("[Current State]");
        }
        return result.ToString();
    }

    [OverloadResolutionPriority(1)]
    public void BeginTransaction(ArchiveEditor archive)
    {
        BeginTransactionInternal(archive);
    }

    public void BeginTransaction(IEnumerable<ArchiveEditor> archives)
    {
        BeginTransactionInternal(archives);
    }

    [OverloadResolutionPriority(1)]
    public IDisposable BeginTransactionScope(ArchiveEditor archive) =>
        new MultiArchiveTransactionScope(this, BeginTransactionInternal(archive));

    public IDisposable BeginTransactionScope(IEnumerable<ArchiveEditor> archives) =>
        new MultiArchiveTransactionScope(this, BeginTransactionInternal(archives));

    private ActiveTransaction BeginTransactionInternal(ArchiveEditor archive)
    {
        if (archive == null)
        {
            if (nullActiveTransaction != null && nullActiveTransaction.Depth > 0)
            {
                nullActiveTransaction.Depth++;
                return nullActiveTransaction;
            }

            nullActiveTransaction = new ActiveTransaction { Depth = 1, IncludesNull = true };
            return nullActiveTransaction;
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

    private ActiveTransaction BeginTransactionInternal(IEnumerable<ArchiveEditor> archives)
    {
        var distinctEditors = new List<ArchiveEditor>();
        if (archives != null)
        {
            foreach (var editor in archives)
            {
                if (editor != null && !distinctEditors.Contains(editor))
                    distinctEditors.Add(editor);
            }
        }

        if (distinctEditors.Count == 0)
            return BeginTransactionInternal((ArchiveEditor)null);

        if (distinctEditors.Count == 1)
            return BeginTransactionInternal(distinctEditors[0]);

        ActiveTransaction primary = null;
        for (int i = 0; i < distinctEditors.Count; i++)
        {
            var editor = distinctEditors[i];
            if (!activeTransactions.TryGetValue(editor, out var existing) || existing.Depth <= 0)
                continue;

            if (primary == null)
            {
                primary = existing;
            }
            else if (!ReferenceEquals(primary, existing))
            {
                MergeTransactionInto(existing, primary);
            }
        }

        if (primary == null)
        {
            primary = new ActiveTransaction { Depth = 1 };
        }
        else
        {
            primary.Depth++;
        }

        for (int i = 0; i < distinctEditors.Count; i++)
        {
            var editor = distinctEditors[i];
            primary.AddParticipant(editor);
            activeTransactions[editor] = primary;
        }

        return primary;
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

    public void AddActionToTransaction(ArchiveEditor archive, IReversibleAction action)
    {
        if (action == null)
            return;

        if (archive == null)
        {
            nullActiveTransaction?.Actions.Add(action);
            return;
        }

        if (activeTransactions.TryGetValue(archive, out var tx))
            tx.Actions.Add(action);
    }

    [OverloadResolutionPriority(1)]
    public void EndTransaction(ArchiveEditor archive)
    {
        ActiveTransaction tx = archive == null
            ? nullActiveTransaction
            : (activeTransactions.TryGetValue(archive, out var found) ? found : null);

        if (tx == null || tx.Depth <= 0)
        {
            diagnosticCallback?.Invoke("You are trying to finish a transaction that has not started.");
            return;
        }

        CommitOrDecrementTransaction(tx);
    }

    public void EndTransaction(IEnumerable<ArchiveEditor> archives)
    {
        var distinctEditors = new List<ArchiveEditor>();
        if (archives != null)
        {
            foreach (var editor in archives)
            {
                if (editor != null && !distinctEditors.Contains(editor))
                    distinctEditors.Add(editor);
            }
        }

        if (distinctEditors.Count == 0)
        {
            EndTransaction((ArchiveEditor)null);
            return;
        }

        if (distinctEditors.Count == 1)
        {
            EndTransaction(distinctEditors[0]);
            return;
        }

        ActiveTransaction tx = null;
        for (int i = 0; i < distinctEditors.Count; i++)
        {
            if (activeTransactions.TryGetValue(distinctEditors[i], out var found) && found.Depth > 0)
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

        MultiAction multiAction = tx.Participants.Count switch
        {
            0 => new MultiAction((ArchiveEditor)null, tx.Actions),
            1 => new MultiAction(tx.Participants[0], tx.Actions),
            _ => new MultiAction(tx.Participants, tx.Actions)
        };
        AddAction(multiAction);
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

    public void AddAction(MultiAction action)
    {
        if (action == null || action.IsEmpty)
            return;

        action.ConsolidateActions();
        if (action.IsEmpty)
            return;

        int redoCount = entries.Count - currentIndex - 1;
        if (redoCount > 0)
        {
            for (int i = currentIndex + 1; i < entries.Count; i++)
                currentSerializedBytes -= entries[i].SerializedBytes;
            entries.RemoveRange(currentIndex + 1, redoCount);
        }

        long entryBytes = action.EstimateSerializedBytes();
        entries.Add(new UndoEntry(action, entryBytes));
        currentSerializedBytes += entryBytes;
        currentIndex++;

        EvictOldestEntriesIfNeeded();

        Changed?.Invoke();
        ActionAdded?.Invoke(action);
    }

    private void EvictOldestEntriesIfNeeded()
    {
        int evictCount = 0;
        while (entries.Count - evictCount > MaxActionCount
            || (entries.Count - evictCount > 1 && currentSerializedBytes > MaxSerializedBytes))
        {
            currentSerializedBytes -= entries[evictCount].SerializedBytes;
            evictCount++;
        }

        if (evictCount > 0)
        {
            entries.RemoveRange(0, evictCount);
            currentIndex = Math.Max(-1, currentIndex - evictCount);
        }
    }

    private void RemoveTransaction(ArchiveEditor archive)
    {
        ActiveTransaction tx = archive == null
            ? nullActiveTransaction
            : (activeTransactions.TryGetValue(archive, out var found) ? found : null);

        if (tx == null)
            return;

        DetachTransaction(tx);
        tx.Actions.Clear();
        tx.Depth = 0;
        tx.Invalidated = true;
    }
}
