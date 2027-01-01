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

    private readonly List<UndoEntry> entries = [];
    private readonly Dictionary<ArchiveEditor, List<IReversibleAction>> currentArchiveTransactions = new();
    private readonly Dictionary<ArchiveEditor, int> currentArchiveTransactionDepths = new();
    private List<IReversibleAction> nullArchiveTransactionActions;
    private int nullArchiveTransactionDepth;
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

    private static bool DefaultIsTargetBusyOrClosing(MultiAction action) =>
        action?.archiveEditor?.IsBusyOrClosing == true;

    private bool IsTargetBusyOrClosing(MultiAction action) =>
        isTargetBusyOrClosing(action);

    public void Undo()
    {
        if (isExecutingUndoRedo || !CanUndo)
            return;

        isExecutingUndoRedo = true;
        try
        {
            var action = entries[currentIndex].Action;
            using (action.archiveEditor?.BeginMutationBatch())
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
            using (action.archiveEditor?.BeginMutationBatch())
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
        if (archive == null)
        {
            if (nullArchiveTransactionDepth > 0)
            {
                nullArchiveTransactionDepth++;
                return;
            }

            nullArchiveTransactionActions = [];
            nullArchiveTransactionDepth = 1;
            return;
        }

        if (currentArchiveTransactionDepths.TryGetValue(archive, out int depth) && depth > 0)
        {
            currentArchiveTransactionDepths[archive] = depth + 1;
            return;
        }

        currentArchiveTransactions[archive] = [];
        currentArchiveTransactionDepths[archive] = 1;
    }

    public void AddActionToTransaction(ArchiveEditor archive, IReversibleAction action)
    {
        if (action == null)
            return;

        if (archive == null)
        {
            nullArchiveTransactionActions?.Add(action);
            return;
        }

        if (currentArchiveTransactions.TryGetValue(archive, out var actions))
            actions.Add(action);
    }

    public void EndTransaction(ArchiveEditor archive)
    {
        if (archive == null)
        {
            if (nullArchiveTransactionDepth > 0 && nullArchiveTransactionActions != null)
            {
                nullArchiveTransactionDepth--;
                if (nullArchiveTransactionDepth > 0)
                    return;

                var actions = nullArchiveTransactionActions;
                nullArchiveTransactionActions = null;
                AddAction(new MultiAction(null, actions));
            }
            else
            {
                diagnosticCallback?.Invoke("You are trying to finish a transaction that has not started.");
            }
            return;
        }

        if (currentArchiveTransactionDepths.TryGetValue(archive, out int depth)
            && depth > 0
            && currentArchiveTransactions.TryGetValue(archive, out var archiveActions))
        {
            depth--;
            if (depth > 0)
            {
                currentArchiveTransactionDepths[archive] = depth;
                return;
            }

            currentArchiveTransactionDepths.Remove(archive);
            currentArchiveTransactions.Remove(archive);
            AddAction(new MultiAction(archive, archiveActions));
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

    private void RemoveTransaction(ArchiveEditor archive)
    {
        if (archive == null)
        {
            nullArchiveTransactionActions = null;
            nullArchiveTransactionDepth = 0;
        }
        else
        {
            currentArchiveTransactions.Remove(archive);
            currentArchiveTransactionDepths.Remove(archive);
        }
    }
}
