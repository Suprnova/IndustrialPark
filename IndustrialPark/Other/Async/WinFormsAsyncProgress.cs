using System;
using System.Threading;
using System.Windows.Forms;
using ProgressBar = IndustrialPark.MainWindow.Forms.ProgressBar;

namespace IndustrialPark.Other.Async;

internal sealed class WinFormsProgressHost : IAsyncProgressHost
{
    private readonly Control owner;
    private readonly Action<bool> setEnabled;

    public WinFormsProgressHost(Control owner, Action<bool> setEnabled = null)
    {
        this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
        this.setEnabled = setEnabled;
    }

    public bool IsDisposed => owner.IsDisposed || owner.Disposing;

    public void SetEnabled(bool enabled)
    {
        if (IsDisposed)
            return;

        if (setEnabled != null)
            setEnabled(enabled);
        else
            owner.Enabled = enabled;
    }
}

internal sealed class WinFormsProgressDialog : IProgressDialog
{
    private readonly IWin32Window owner;
    private readonly ProgressBar progressBar;
    private bool closed;

    public WinFormsProgressDialog(IWin32Window owner, string title, bool cancellable)
    {
        this.owner = owner;
        progressBar = new ProgressBar(title, cancellable);
        progressBar.CancelRequested += OnCancelRequested;
    }

    public event EventHandler CancelRequested;

    public CancellationToken CancellationToken => progressBar.CancellationToken;

    public bool IsDisposed => closed || progressBar.IsDisposed || progressBar.Disposing;

    public IProgress<OperationProgress> CreateProgress() => progressBar.CreateProgress();

    public void ReportProgress(OperationProgress progress)
    {
        if (!IsDisposed)
            progressBar.ReportProgress(progress);
    }

    public void Show()
    {
        if (IsDisposed)
            return;

        if (owner is Control ownerControl && !ownerControl.IsDisposed && ownerControl.IsHandleCreated)
            progressBar.Show(owner);
        else
            progressBar.Show();
    }

    public void Close()
    {
        if (closed)
            return;

        closed = true;
        if (!progressBar.IsDisposed)
            progressBar.CompleteAndClose();
    }

    public void Dispose()
    {
        progressBar.CancelRequested -= OnCancelRequested;
        Close();
        if (!progressBar.IsDisposed)
            progressBar.Dispose();
    }

    private void OnCancelRequested(object sender, EventArgs e) => CancelRequested?.Invoke(this, e);
}

internal sealed class WinFormsProgressDialogFactory : IProgressDialogFactory
{
    private readonly IWin32Window owner;

    public WinFormsProgressDialogFactory(IWin32Window owner = null)
    {
        this.owner = owner;
    }

    public IProgressDialog Create(string title, bool cancellable) =>
        new WinFormsProgressDialog(owner, title, cancellable);
}

internal static class WinFormsAsyncProgress
{
    public static AsyncProgressCoordinator CreateCoordinator(
        Control owner,
        AsyncOperationRunner sharedRunner = null,
        Action<bool> setEnabled = null,
        Func<bool> isExternalBusy = null,
        IProgressDialogFactory dialogFactory = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return new AsyncProgressCoordinator(
            host: new WinFormsProgressHost(owner, setEnabled),
            dialogFactory: dialogFactory ?? new WinFormsProgressDialogFactory(owner),
            sharedRunner: sharedRunner,
            isExternalBusy: isExternalBusy);
    }

    public static AsyncProgressCoordinator CreateDialogCoordinator(
        IWin32Window owner = null,
        AsyncOperationRunner sharedRunner = null)
    {
        IAsyncProgressHost host = owner is Control ownerControl
            ? new DisposedOnlyProgressHost(ownerControl)
            : null;
        return new AsyncProgressCoordinator(
            host: host,
            dialogFactory: new WinFormsProgressDialogFactory(owner),
            sharedRunner: sharedRunner);
    }

    private sealed class DisposedOnlyProgressHost(Control owner) : IAsyncProgressHost
    {
        public bool IsDisposed => owner.IsDisposed || owner.Disposing;
        public void SetEnabled(bool enabled) { }
    }
}
