using IndustrialPark.Async;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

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

    public Task CloseArchiveEditorAsync(CancellationToken cancellationToken = default)
    {
        if (activeCloseTask != null)
            return activeCloseTask;

        activeCloseTask = ExecuteCloseArchiveEditorAsync(cancellationToken);
        return activeCloseTask;
    }

    private async Task ExecuteCloseArchiveEditorAsync(CancellationToken cancellationToken)
    {
        teardownCoordinator.BeginClosing();
        SyncEditorUiEnabled(false);

        await teardownCoordinator.CloseAsync(showProgressBar: true, cancellationToken);
        FinalizeFormClose();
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
        MessageBox.Show(message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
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

        listViewAssets.SmallImageList = imageList is { Images.Count: > 0 } ? imageList : null;
    }

    internal void DisposeEditorUiResources()
    {
        StopFindAssetDebounceTimer();
        if (findAssetDebounceTimer != null)
            findAssetDebounceTimer.Tick -= FindAssetDebounceTimer_Tick;

        AssetIconPackLoader.Shared.ImageListChanged -= HandleAssetIconImageListChanged;
        if (listViewAssets != null && !listViewAssets.IsDisposed)
            listViewAssets.SmallImageList = null;
        if (AssetListDocked)
            Program.MainForm?.UndockAssetList();
        if (verifyResult != null)
        {
            var verifyBox = verifyResult;
            verifyResult = null;
            if (!verifyBox.IsDisposed) verifyBox.Close();
            if (!verifyBox.IsDisposed) verifyBox.Dispose();
        }
        dockingController?.Dispose();
    }

    private void DisposeArchiveAndResidualSubscriptions(bool showProgressBar)
    {
        DisposeArchive(showProgressBar && !IsDisposed && !Disposing);
        historyManager?.Dispose();
        historyManager = null;
        ClearHostPropertySubscriptions(hostPropertySubscriptions);
        referencedTransformIndex.Clear();
    }

    private void DisposeAsyncCoordinators()
    {
        asyncOperationHost?.Cancel();
        asyncOperationHost?.Dispose();
        operationRunner?.Cancel();
        operationRunner?.Dispose();
    }
}
