using IndustrialPark.ArchiveEditors;
using System;
using System.Threading;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.MainWindow.Other;

[Flags]
public enum WorkspaceBatchDirtyFlags
{
    None = 0,
    CloseAllState = 1 << 0,
    VisibilityButtons = 1 << 1,
    Toolbar = 1 << 2,
    SelectedStatus = 1 << 3,
    GizmoSelection = 1 << 4,
    SceneMatrices = 1 << 5,
}

public sealed class WorkspaceBatchCoordinator
{
    private readonly Func<IDisposable> beginPauseMatrixRecalculation;
    private readonly Func<bool> isDisposed;
    private readonly Func<bool> isRendererDisposed;
    private readonly Action updateCloseAllState;
    private readonly Action setupAssetVisibilityButtons;
    private readonly Action updateToolbarArchives;
    private readonly Action updateSelectedAssetStatusBarItem;
    private readonly Action refreshGizmoSelectedAssets;
    private readonly Action recalculateAllMatrices;

    private int batchDepth;
    private IDisposable activePauseScope;
    private bool activeFlushMatricesOnExit;
    private WorkspaceBatchDirtyFlags pendingDirtyFlags;

    public WorkspaceBatchCoordinator(
        Func<IDisposable> beginPauseMatrixRecalculation,
        Func<bool> isDisposed,
        Func<bool> isRendererDisposed,
        Action updateCloseAllState = null,
        Action setupAssetVisibilityButtons = null,
        Action updateToolbarArchives = null,
        Action updateSelectedAssetStatusBarItem = null,
        Action refreshGizmoSelectedAssets = null,
        Action recalculateAllMatrices = null)
    {
        this.beginPauseMatrixRecalculation = beginPauseMatrixRecalculation;
        this.isDisposed = isDisposed ?? (() => false);
        this.isRendererDisposed = isRendererDisposed ?? (() => false);
        this.updateCloseAllState = updateCloseAllState;
        this.setupAssetVisibilityButtons = setupAssetVisibilityButtons;
        this.updateToolbarArchives = updateToolbarArchives;
        this.updateSelectedAssetStatusBarItem = updateSelectedAssetStatusBarItem;
        this.refreshGizmoSelectedAssets = refreshGizmoSelectedAssets;
        this.recalculateAllMatrices = recalculateAllMatrices;
    }

    public bool IsBatching => batchDepth > 0;
    public int Depth => batchDepth;
    public WorkspaceBatchDirtyFlags PendingDirtyFlags => pendingDirtyFlags;

    public IDisposable BeginBatch(bool flushMatricesOnExit = true)
    {
        if (batchDepth == 0)
        {
            activeFlushMatricesOnExit = flushMatricesOnExit;
            if (!isRendererDisposed())
                activePauseScope = beginPauseMatrixRecalculation?.Invoke();
        }

        batchDepth++;
        return new BatchScope(this);
    }

    public void MarkDirty(WorkspaceBatchDirtyFlags flags)
    {
        if (flags == WorkspaceBatchDirtyFlags.None)
            return;

        if (IsBatching)
        {
            pendingDirtyFlags |= flags;
            return;
        }

        Flush(flags, allowMatrixFlush: true);
    }

    public void MarkEditorUpdate(EditorUpdateKind updateKind)
    {
        WorkspaceBatchDirtyFlags flags = ToDirtyFlags(updateKind);
        MarkDirty(flags);
    }

    public static WorkspaceBatchDirtyFlags ToDirtyFlags(EditorUpdateKind updateKind)
    {
        WorkspaceBatchDirtyFlags flags = WorkspaceBatchDirtyFlags.None;
        if (updateKind.HasFlag(EditorUpdateKind.CloseAllState))
            flags |= WorkspaceBatchDirtyFlags.CloseAllState;
        if (updateKind.HasFlag(EditorUpdateKind.VisibilityButtons))
            flags |= WorkspaceBatchDirtyFlags.VisibilityButtons;
        if (updateKind.HasFlag(EditorUpdateKind.Toolbar))
            flags |= WorkspaceBatchDirtyFlags.Toolbar;
        if (updateKind.HasFlag(EditorUpdateKind.SceneMatrices))
            flags |= WorkspaceBatchDirtyFlags.SceneMatrices;
        return flags;
    }

    private void EndBatch()
    {
        if (batchDepth <= 0)
            return;

        batchDepth--;
        if (batchDepth > 0)
            return;

        WorkspaceBatchDirtyFlags dirty = pendingDirtyFlags;
        pendingDirtyFlags = WorkspaceBatchDirtyFlags.None;

        bool flushMatrices = activeFlushMatricesOnExit;
        activeFlushMatricesOnExit = true;

        IDisposable pauseScope = activePauseScope;
        activePauseScope = null;

        try
        {
            pauseScope?.Dispose();
        }
        finally
        {
            Flush(dirty, allowMatrixFlush: flushMatrices);
        }
    }

    private void Flush(WorkspaceBatchDirtyFlags flags, bool allowMatrixFlush)
    {
        if (flags == WorkspaceBatchDirtyFlags.None || isDisposed())
            return;

        if (flags.HasFlag(WorkspaceBatchDirtyFlags.SelectedStatus))
            updateSelectedAssetStatusBarItem?.Invoke();
        if (flags.HasFlag(WorkspaceBatchDirtyFlags.GizmoSelection))
            refreshGizmoSelectedAssets?.Invoke();
        if (flags.HasFlag(WorkspaceBatchDirtyFlags.Toolbar))
            updateToolbarArchives?.Invoke();
        if (flags.HasFlag(WorkspaceBatchDirtyFlags.CloseAllState))
            updateCloseAllState?.Invoke();
        if (flags.HasFlag(WorkspaceBatchDirtyFlags.VisibilityButtons))
            setupAssetVisibilityButtons?.Invoke();
        if (allowMatrixFlush &&
            flags.HasFlag(WorkspaceBatchDirtyFlags.SceneMatrices) &&
            !isRendererDisposed())
        {
            recalculateAllMatrices?.Invoke();
        }
    }

    private sealed class BatchScope(WorkspaceBatchCoordinator owner) : IDisposable
    {
        private WorkspaceBatchCoordinator owner = owner;

        public void Dispose()
        {
            Interlocked.Exchange(ref owner, null)?.EndBatch();
        }
    }
}
