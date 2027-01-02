using IndustrialPark.Other.Async;
using System;
using System.Windows.Forms;
using ProgressBar = IndustrialPark.MainWindow.Forms.ProgressBar;

namespace IndustrialPark.ArchiveEditors.Other;

internal sealed class WinFormsProgressSession : IArchiveIoProgressSession
{
    private readonly ProgressBar progressBar;
    private readonly IProgress<OperationProgress> progress;
    private bool closed;

    public WinFormsProgressSession(IWin32Window owner, string title, bool cancellable)
    {
        progressBar = new ProgressBar(title, cancellable);
        try
        {
            progress = progressBar.CreateProgress();
            progressBar.CancelRequested += OnProgressBarCancelRequested;
            if (owner is Control ownerControl && !ownerControl.IsDisposed && ownerControl.IsHandleCreated)
                progressBar.Show(owner);
            else
                progressBar.Show();
        }
        catch
        {
            progressBar.CancelRequested -= OnProgressBarCancelRequested;
            if (!progressBar.IsDisposed)
                progressBar.Dispose();
            throw;
        }
    }

    public IProgress<OperationProgress> Progress => progress;

    public event EventHandler CancelRequested;

    public void Report(OperationProgress value)
    {
        if (!closed && !progressBar.IsDisposed)
            progressBar.ReportProgress(value);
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
        progressBar.CancelRequested -= OnProgressBarCancelRequested;
        Close();
        if (!progressBar.IsDisposed)
            progressBar.Dispose();
    }

    private void OnProgressBarCancelRequested(object sender, EventArgs e)
    {
        CancelRequested?.Invoke(this, e);
    }
}
