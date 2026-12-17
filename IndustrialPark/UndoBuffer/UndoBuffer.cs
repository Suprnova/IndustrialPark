using IndustrialPark.ArchiveEditors;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace IndustrialPark.Undo;

public class UndoBuffer
{
    public const int DefaultMaxActionCount = 200;
    public const long DefaultMaxSerializedBytes = 256L * 1024 * 1024;

    private readonly record struct UndoEntry(MultiAction Action, long SerializedBytes);

    private sealed class ActiveTransaction
    {
        public int Depth { get; set; }
        public List<IReversibleAction> Actions { get; } = [];
    }

    private readonly List<UndoEntry> entries = [];
    private readonly Dictionary<ArchiveEditor, ActiveTransaction> currentArchiveTransactions = new();
    private ActiveTransaction nullArchiveTransaction;
    private readonly Action<string> diagnosticCallback;
    private int currentIndex = -1;
    private long currentSerializedBytes = 0;

    public int MaxActionCount { get; }
    public long MaxSerializedBytes { get; }
    public int ActionCount => entries.Count;
    public long EstimatedSerializedBytes => currentSerializedBytes;

    public bool CanUndo => currentIndex >= 0;
    public bool CanRedo => currentIndex < entries.Count - 1;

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
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxActionCount, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxSerializedBytes, 0);

        MaxActionCount = maxActionCount;
        MaxSerializedBytes = maxSerializedBytes;
        this.diagnosticCallback = diagnosticCallback ?? (static message => Debug.WriteLine(message));
    }

    public void Undo()
    {
        if (CanUndo)
        {
            var action = entries[currentIndex--].Action;
            action.Undo();
            Changed?.Invoke();
            ActionUndone?.Invoke(action);
        }
    }

    public void Redo()
    {
        if (CanRedo)
        {
            var action = entries[++currentIndex].Action;
            action.Redo();
            Changed?.Invoke();
            ActionRedone?.Invoke(action);
        }
    }

    public void RemoveActionsOfArchive(ArchiveEditor archiveEditor)
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].Action.archiveEditor == archiveEditor)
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

    public void BeginTransaction(ArchiveEditor archive)
    {
        if (TryGetTransaction(archive, out var transaction))
        {
            transaction.Depth++;
            return;
        }

        SetTransaction(archive, new ActiveTransaction { Depth = 1 });
    }

    public void AddActionToTransaction(ArchiveEditor archive, IReversibleAction action)
    {
        if (action == null)
            return;

        if (TryGetTransaction(archive, out var transaction))
            transaction.Actions.Add(action);
    }

    public void EndTransaction(ArchiveEditor archive)
    {
        if (TryGetTransaction(archive, out var transaction))
        {
            transaction.Depth--;
            if (transaction.Depth > 0)
                return;

            RemoveTransaction(archive);
            AddAction(new MultiAction(archive, transaction.Actions));
        }
        else
        {
            diagnosticCallback?.Invoke("You are trying to finish a transaction that has not started.");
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

    private bool TryGetTransaction(ArchiveEditor archive, out ActiveTransaction transaction)
    {
        if (archive == null)
        {
            transaction = nullArchiveTransaction;
            return transaction != null;
        }

        return currentArchiveTransactions.TryGetValue(archive, out transaction);
    }

    private void SetTransaction(ArchiveEditor archive, ActiveTransaction transaction)
    {
        if (archive == null)
            nullArchiveTransaction = transaction;
        else
            currentArchiveTransactions[archive] = transaction;
    }

    private void RemoveTransaction(ArchiveEditor archive)
    {
        if (archive == null)
            nullArchiveTransaction = null;
        else
            currentArchiveTransactions.Remove(archive);
    }
}
