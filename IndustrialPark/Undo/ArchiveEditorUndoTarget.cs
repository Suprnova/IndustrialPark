using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using IndustrialPark.Undo.Actions;

namespace IndustrialPark.Undo;

internal sealed class ArchiveEditorUndoTarget : IUndoTransactionTarget
{
    public static ArchiveEditorUndoTarget Instance { get; } = new();

    private sealed class CompositeDisposable(List<IDisposable> disposables) : IDisposable
    {
        public void Dispose()
        {
            Exception firstException = null;
            for (int i = disposables.Count - 1; i >= 0; i--)
            {
                try
                {
                    disposables[i]?.Dispose();
                }
                catch (Exception ex)
                {
                    firstException ??= ex;
                }
            }

            if (firstException != null)
                ExceptionDispatchInfo.Capture(firstException).Throw();
        }
    }

    public bool IsTargetBusyOrClosing(MultiAction action) => DefaultIsTargetBusyOrClosing(action);

    public IDisposable BeginMutationBatches(MultiAction action)
    {
        if (action == null)
            return null;

        return BeginMutationBatches(action.ArchiveEditors, static editor => editor.BeginMutationBatch());
    }

    internal static bool DefaultIsTargetBusyOrClosing(MultiAction action)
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

    internal static IDisposable BeginMutationBatches<TTarget>(
        IReadOnlyList<TTarget> targets,
        Func<TTarget, IDisposable> beginBatch)
    {
        if (targets == null || targets.Count == 0)
            return null;

        if (targets.Count == 1)
            return beginBatch(targets[0]);

        var batches = new List<IDisposable>(targets.Count);
        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                var batch = beginBatch(targets[i]);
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
}
