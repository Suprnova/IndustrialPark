using IndustrialPark.Other.Async;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (isClosingEditor ||
            e.CloseReason == CloseReason.WindowsShutDown ||
            e.CloseReason == CloseReason.FormOwnerClosing ||
            e.CloseReason == CloseReason.ApplicationExitCall)
        {
            teardownCoordinator?.BeginClosing();
            StopFindAssetDebounceTimer();
            SyncEditorUiEnabled(false);
            CancelAllAsyncOperations();
            base.OnFormClosing(e);
            return;
        }

        e.Cancel = true;
        Hide();
    }

    internal void StopFindAssetDebounceTimer() => findAssetDebounceTimer?.Stop();

    internal void SyncEditorUiEnabled(bool enabled)
    {
        bool effectiveEnabled = enabled && !IsBusyOrClosing;
        if (!effectiveEnabled)
        {
            StopFindAssetDebounceTimer();
            DismissAssetListContextMenu();
        }

        if (!IsDisposed && !Disposing)
            Enabled = effectiveEnabled;

        dockingController?.SetEnabled(effectiveEnabled);
    }

    private void DismissAssetListContextMenu()
    {
        if (contextMenuStrip_ListBoxAssets is { IsDisposed: false, Visible: true })
            contextMenuStrip_ListBoxAssets.Close(ToolStripDropDownCloseReason.CloseCalled);
    }

    private bool CanMutateSynchronously(bool requireArchive = true) =>
        ArchiveEditorAsyncGuard.CanMutateSynchronously(
            isBusyOrClosing: IsBusyOrClosing,
            requireArchive: requireArchive,
            hasArchive: HasArchive);

    private bool HasActiveAsyncOperation =>
        operationRunner.HasActiveOperation || (asyncOperationHost?.HasActiveGuardedOperation ?? false);

    private Task CancelAndDrainAllAsyncOperationsAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(
            operationRunner.CancelAndDrainAsync(cancellationToken),
            asyncOperationHost?.CancelAndDrainAsync(cancellationToken) ?? Task.CompletedTask);

    public void CloseArchiveEditor()
    {
        if (!HasActiveAsyncOperation)
        {
            teardownCoordinator.BeginClosing();
            SyncEditorUiEnabled(false);
            teardownCoordinator.CompleteCloseSynchronously(showProgressBar: true);
            FinalizeFormClose();
            return;
        }

        _ = CloseArchiveEditorAsync();
    }

    public Task CloseArchiveEditorAsync(CancellationToken cancellationToken = default) =>
        CloseArchiveEditorCoreAsync(
            teardownCoordinator,
            () => SyncEditorUiEnabled(false),
            FinalizeFormClose,
            cancellationToken);

    internal Task CloseArchiveEditorCoreAsync(
        ArchiveEditorTeardownCoordinator coordinator,
        Action disableUi,
        Action finalizeFormClose,
        CancellationToken cancellationToken = default)
    {
        Task closeTask = activeCloseTask;
        if (closeTask == null)
        {
            closeTask = ExecuteCloseArchiveEditorAsync(coordinator, disableUi, finalizeFormClose);
            activeCloseTask = closeTask;
        }

        return cancellationToken.CanBeCanceled
            ? closeTask.WaitAsync(cancellationToken)
            : closeTask;
    }

    private static async Task ExecuteCloseArchiveEditorAsync(
        ArchiveEditorTeardownCoordinator coordinator,
        Action disableUi,
        Action finalizeFormClose)
    {
        coordinator.BeginClosing();
        disableUi();

        try
        {
            await coordinator.CloseAsync(showProgressBar: true, CancellationToken.None);
        }
        finally
        {
            finalizeFormClose();
        }
    }

    private void FinalizeFormClose()
    {
        Program.MainForm?.CloseArchiveEditor(this);
        Program.MainForm?.UpdateTitleBar();
        if (!IsDisposed && !Disposing)
        {
            isClosingEditor = true;
            try
            {
                Close();
            }
            finally
            {
                isClosingEditor = false;
            }
        }
    }

    private void DisposeManagedResources() => teardownCoordinator?.DisposeSynchronously();

    private void ReportAsyncOperationError(string operationName, Exception error)
    {
        if (error == null || !CanContinueAsyncOperation())
            return;

        string message = string.IsNullOrWhiteSpace(operationName)
            ? $"Operation failed: {error.Message}"
            : $"Error during {operationName}: {error.Message}";
        MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private Task<bool> RunGuardedAsyncHandlerAsync(
        string operationName,
        Func<Task> action,
        bool requireArchive = false) =>
        ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => IsBusyOrClosing,
            canContinue: () => CanContinueAsyncOperation(requireArchive: requireArchive),
            action: action,
            onError: ex =>
            {
                Program.Logger?.Log(this, $"Unexpected error during {operationName}: {ex.Message}", true);
                ReportAsyncOperationError(operationName, ex);
            },
            isClosingOrDisposed: () => !CanContinueAsyncOperation());

    private void CancelAllAsyncOperations()
    {
        asyncOperationHost?.Cancel();
        operationRunner?.Cancel();
    }

    private void HandleAssetIconImageListChanged(ImageList imageList)
    {
        if (IsDisposed || Disposing)
            return;

        if (InvokeRequired)
        {
            UiThreadMarshaler.Post(this, () => ApplyAssetIconImageList(imageList));
            return;
        }

        ApplyAssetIconImageList(imageList);
    }

    private void ApplyAssetIconImageList(ImageList imageList)
    {
        if (IsDisposed || Disposing || listViewAssets == null || listViewAssets.IsDisposed)
            return;

        if (imageList is { Images.Count: > 0 })
        {
            AssetIconKeyIndex keyIndex = ReferenceEquals(imageList, AssetIconPackLoader.Shared.ImageList)
                ? AssetIconPackLoader.Shared.ImageKeyIndex
                : null;
            listViewAssets.SetSmallImageList(imageList, keyIndex);
        }
        else
        {
            listViewAssets.SetSmallImageList(null);
        }
    }

    internal void DisposeEditorUiResources()
    {
        StopFindAssetDebounceTimer();
        if (findAssetDebounceTimer != null)
            findAssetDebounceTimer.Tick -= FindAssetDebounceTimer_Tick;

        selectionCoordinator?.CancelPendingSelectionUpdate();
        filesizeStatusUpdater?.Invalidate();
        refreshCoordinator?.ClearPending();
        autocompleteTracker?.Clear();
        if (assetListController != null)
            ResetSearchFilterState();
        if (!IsDisposed && !Disposing && textBoxFindAsset != null && !textBoxFindAsset.IsDisposed)
            textBoxFindAsset.AutoCompleteCustomSource.Clear();

        ArchiveStateChanged -= HandleArchiveStateChanged;
        AssetIconPackLoader.Shared.ImageListChanged -= HandleAssetIconImageListChanged;
        if (hostPropertySubscriptions != null)
            ClearHostPropertySubscriptions(hostPropertySubscriptions);
        referencedTransformIndex?.Clear();
        Program.UndoBuffer?.RemoveActionsOfArchive(this);

        if (LiveFormGuard.IsLive(listViewAssets))
            listViewAssets.SetSmallImageList(null);
        if (AssetListDocked)
        {
            if (LiveFormGuard.TryGetLiveMainForm(out MainForm mainForm))
                mainForm.UndockAssetList();
            if (AssetListDocked)
                MoveAssetListBack(null);
        }
        CloseAndDisposeReportDialog(ref verifyResult);
        CloseAndDisposeReportDialog(ref convertResult);
        dockingController?.Dispose();
    }

    internal static void CloseAndDisposeReportDialog(ref ScrollableMessageBox dialog)
    {
        var existing = dialog;
        dialog = null;
        if (existing == null)
            return;

        if (!existing.IsDisposed && !existing.Disposing)
            existing.Close();
        if (!existing.IsDisposed)
            existing.Dispose();
    }

    private void DisposeArchiveAndResidualSubscriptions(bool showProgressBar)
    {
        var archiveToUnregister = archive;
        try
        {
            DisposeArchive(showProgressBar && !IsDisposed && !Disposing);
        }
        finally
        {
            ArchiveDisposalCoordinator.UnregisterArchiveSubscriptions(archiveToUnregister);
            historyManager?.Dispose();
            historyManager = null;
            ClearHostPropertySubscriptions(hostPropertySubscriptions);
            referencedTransformIndex.Clear();
        }
    }

    private void DisposeAsyncCoordinators()
    {
        asyncOperationHost?.Cancel();
        asyncOperationHost?.Dispose();
        operationRunner?.Cancel();
        operationRunner?.Dispose();
    }

    private bool TryPostDeferredTeardownToUiThread(Action action)
    {
        if (action == null)
            return false;

        Form mainForm = Program.MainForm;
        if (mainForm != null)
            return UiThreadMarshaler.Post(mainForm, action);

        if (!IsDisposed && !Disposing && UiThreadMarshaler.Post(this, action))
            return true;

        if (uiSyncContext == null)
            return false;

        try
        {
            uiSyncContext.Post(static state => ((Action)state)(), action);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void OnDeferredArchiveDisposalSkipped()
    {
        System.Diagnostics.Debug.WriteLine(
            "ArchiveEditor deferred archive disposal skipped because the UI thread dispatcher is unavailable.");
    }
}
