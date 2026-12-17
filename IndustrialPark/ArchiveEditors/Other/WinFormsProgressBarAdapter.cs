using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

internal sealed class WinFormsProgressBarAdapter : IAsyncProgressBar
{
    private readonly IWin32Window owner;
    private readonly ProgressBar progressBar;
    private bool closed;

    public WinFormsProgressBarAdapter(IWin32Window owner, string title, bool cancellable)
    {
        this.owner = owner;
        progressBar = new ProgressBar(title, cancellable);
        progressBar.CancelRequested += OnCancelRequested;
    }

    public event EventHandler CancelRequested;

    public CancellationToken CancellationToken => progressBar.CancellationToken;

    public IProgress<OperationProgress> CreateProgress() => progressBar.CreateProgress();

    public void SetProgressBar(int min, int max, int step)
    {
        if (!closed && !progressBar.IsDisposed)
            progressBar.SetProgressBar(min, max, step);
    }

    public void PerformStep(string label = "")
    {
        if (!closed && !progressBar.IsDisposed)
            progressBar.PerformStep(label);
    }

    public void ReportProgress(OperationProgress progress)
    {
        if (!closed && !progressBar.IsDisposed)
            progressBar.ReportProgress(progress);
    }

    public void Show()
    {
        if (closed || progressBar.IsDisposed)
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
            progressBar.Close();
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

internal sealed class CollectingPromptService : IArchivePromptService
{
    public List<string> Messages { get; } = [];

    public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None)
    {
        if (!string.IsNullOrEmpty(message))
            Messages.Add(message);
    }

    public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => false;

    public ArchiveHeaderEditResult? PromptEditArchiveHeader(
        Platform currentPlatform,
        GameVersion currentGame,
        int currentCreatedDate,
        string currentCreatedDateString) => null;

    public byte[] PromptChangeRenderWareVersion(
        string assetName,
        byte[] data,
        ref RenderWareFile.RWVersion? targetVersion,
        ref bool rememberForAll) => data;
}
