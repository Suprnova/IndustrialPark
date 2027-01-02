using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using IndustrialPark.Other;
using Timer = System.Windows.Forms.Timer;
using ProgressBar = IndustrialPark.MainWindow.Forms.ProgressBar;

namespace IndustrialPark.ArchiveEditors.Other;

internal sealed class WinFormsProgressBarAdapter : IAsyncProgressBar
{
    private readonly IWin32Window owner;
    private readonly ProgressBar progressBar;
    private readonly Timer showTimer;
    private long dueAt = long.MaxValue;
    private bool closed;

    public WinFormsProgressBarAdapter(IWin32Window owner, string title, bool cancellable, int showDelayMilliseconds = 500)
    {
        this.owner = owner;
        progressBar = new ProgressBar(title, cancellable);
        progressBar.CancelRequested += OnCancelRequested;

        // Progress reported before the window is shown still needs a handle to reach it.
        _ = progressBar.Handle;

        showTimer = new Timer { Interval = showDelayMilliseconds };
        showTimer.Tick += (_, _) => ShowNow();
    }

    internal bool IsShown => progressBar.Visible;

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

    /// <summary>
    /// Shows the progress window after a short delay, unless it is closed by then. Quick work would only make it flash.
    /// </summary>
    public void Show()
    {
        if (closed || progressBar.IsDisposed)
            return;

        dueAt = Environment.TickCount64 + showTimer.Interval;
        showTimer.Start();
    }

    /// <summary>
    /// Shows the progress window if its delay has passed. Work that keeps the UI thread busy calls this as it goes,
    /// because the window can't appear by itself until that thread is free.
    /// </summary>
    public void ShowIfDue()
    {
        if (!closed && !IsShown && Environment.TickCount64 >= dueAt)
            ShowNow();
    }

    private void ShowNow()
    {
        // Wait while the work asks the user something, or the progress window would cover the question.
        if (Application.OpenForms.Cast<Form>().Any(form => form.Modal))
            return;

        showTimer.Stop();
        if (closed || progressBar.IsDisposed)
            return;

        progressBar.ShowDrawn(ModalOwnerResolver.Resolve(owner) is Control { IsHandleCreated: true } visibleOwner ? visibleOwner : null);
    }

    public void Close()
    {
        if (closed)
            return;

        closed = true;
        showTimer.Dispose();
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
