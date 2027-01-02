using IndustrialPark.ArchiveEditors;
using IndustrialPark.Undo.Actions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace IndustrialPark.Undo;

public class UndoBuffer
{
    public const int DefaultMaxActionCount = 200;
    public const long DefaultMaxSerializedBytes = 256L * 1024 * 1024;

    private readonly record struct UndoEntry(MultiAction Action, long SerializedBytes);

    private sealed class DelegateUndoTransactionTarget(
        Func<MultiAction, bool> isTargetBusyOrClosing,
        IUndoTransactionTarget batchTarget) : IUndoTransactionTarget
    {
        public bool IsTargetBusyOrClosing(MultiAction action) => isTargetBusyOrClosing(action);
        public IDisposable BeginMutationBatches(MultiAction action) => batchTarget.BeginMutationBatches(action);
    }

    private readonly List<UndoEntry> entries = [];
    private readonly UndoTransactionCoordinator transactionCoordinator;
    private readonly IUndoTransactionTarget transactionTarget;
    private int currentIndex = -1;
    private long currentSerializedBytes = 0;
    private bool isExecutingUndoRedo;

    public int MaxActionCount { get; }
    public long MaxSerializedBytes { get; }
    public int ActionCount => entries.Count;
    public long EstimatedSerializedBytes => currentSerializedBytes;

    public bool CanUndo => currentIndex >= 0 && !transactionTarget.IsTargetBusyOrClosing(entries[currentIndex].Action);
    public bool CanRedo => currentIndex < entries.Count - 1 && !transactionTarget.IsTargetBusyOrClosing(entries[currentIndex + 1].Action);

    internal bool HasActiveTransaction(ArchiveEditor archive) =>
        transactionCoordinator.HasActiveTransaction(archive);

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
        : this(maxActionCount, maxSerializedBytes, diagnosticCallback, ArchiveEditorUndoTarget.Instance)
    {
    }

    internal UndoBuffer(
        int maxActionCount,
        long maxSerializedBytes,
        Action<string> diagnosticCallback,
        Func<MultiAction, bool> isTargetBusyOrClosing)
        : this(
            maxActionCount,
            maxSerializedBytes,
            diagnosticCallback,
            isTargetBusyOrClosing != null
                ? new DelegateUndoTransactionTarget(isTargetBusyOrClosing, ArchiveEditorUndoTarget.Instance)
                : ArchiveEditorUndoTarget.Instance)
    {
    }

    internal UndoBuffer(
        int maxActionCount,
        long maxSerializedBytes,
        Action<string> diagnosticCallback,
        IUndoTransactionTarget transactionTarget)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxActionCount, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxSerializedBytes, 0);

        MaxActionCount = maxActionCount;
        MaxSerializedBytes = maxSerializedBytes;
        var resolvedDiagnosticCallback = diagnosticCallback ?? (static message => Debug.WriteLine(message));
        transactionCoordinator = new UndoTransactionCoordinator(AddAction, resolvedDiagnosticCallback);
        this.transactionTarget = transactionTarget ?? ArchiveEditorUndoTarget.Instance;
    }

    public void Undo()
    {
        if (isExecutingUndoRedo || !CanUndo)
            return;

        isExecutingUndoRedo = true;
        try
        {
            var action = entries[currentIndex].Action;
            using (transactionTarget.BeginMutationBatches(action))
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
            using (transactionTarget.BeginMutationBatches(action))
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
        transactionCoordinator.RemoveTransaction(archiveEditor);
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
    public void BeginTransaction(ArchiveEditor archive) =>
        transactionCoordinator.BeginTransaction(archive);

    public void BeginTransaction(IEnumerable<ArchiveEditor> archives) =>
        transactionCoordinator.BeginTransaction(archives);

    [OverloadResolutionPriority(1)]
    public IDisposable BeginTransactionScope(ArchiveEditor archive) =>
        transactionCoordinator.BeginTransactionScope(archive);

    public IDisposable BeginTransactionScope(IEnumerable<ArchiveEditor> archives) =>
        transactionCoordinator.BeginTransactionScope(archives);

    public void AddActionToTransaction(ArchiveEditor archive, IReversibleAction action) =>
        transactionCoordinator.AddActionToTransaction(archive, action);

    [OverloadResolutionPriority(1)]
    public void EndTransaction(ArchiveEditor archive) =>
        transactionCoordinator.EndTransaction(archive);

    public void EndTransaction(IEnumerable<ArchiveEditor> archives) =>
        transactionCoordinator.EndTransaction(archives);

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
}
