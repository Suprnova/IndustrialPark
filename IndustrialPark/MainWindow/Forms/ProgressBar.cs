using IndustrialPark.Other.Async;
using System;
using System.Threading;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.MainWindow.Forms
{
    public partial class ProgressBar : OwnerFocusForm, IProgressBar
    {
        private CancellationTokenSource cancellationTokenSource;
        private bool ownsCancellationTokenSource;
        private bool isCancellable;
        private bool allowProgrammaticClose;
        private bool cancelRequested;

        public event EventHandler CancelRequested;

        public CancellationToken CancellationToken => cancellationTokenSource?.Token ?? CancellationToken.None;

        public bool IsCancellationRequested => cancellationTokenSource?.IsCancellationRequested ?? false;

        public ProgressBar(string text) : this(text, cancellable: false)
        {
        }

        public ProgressBar(string text, bool cancellable)
        {
            InitializeComponent();
            Text = text;
            if (cancellable)
            {
                cancellationTokenSource = new CancellationTokenSource();
                ownsCancellationTokenSource = true;
                ConfigureCancelButton(true);
            }
            else
            {
                ConfigureCancelButton(false);
            }
        }

        public ProgressBar(string text, CancellationTokenSource cancellationTokenSource)
        {
            InitializeComponent();
            Text = text;
            BindCancellation(cancellationTokenSource);
        }

        public void BindCancellation(CancellationTokenSource cts)
        {
            if (ownsCancellationTokenSource)
            {
                cancellationTokenSource?.Dispose();
                ownsCancellationTokenSource = false;
            }

            cancellationTokenSource = cts;
            cancelRequested = false;
            ConfigureCancelButton(cts != null);
        }

        public void CompleteAndClose()
        {
            if (IsDisposed)
                return;

            allowProgrammaticClose = true;
            Close();
        }

        public IProgress<OperationProgress> CreateProgress() =>
            new Progress<OperationProgress>(ReportProgress);

        public void SetProgressBar(int min, int max, int step)
        {
            UiThreadMarshaler.Post(this, () =>
            {
                int safeMin = Math.Max(0, min);
                int safeMax = Math.Max(safeMin + 1, max);
                pBar.Style = ProgressBarStyle.Blocks;
                pBar.Minimum = safeMin;
                pBar.Maximum = safeMax;
                pBar.Step = Math.Max(1, step);
                pBar.Value = safeMin;
            });
        }

        public void PerformStep(string label = "")
        {
            UiThreadMarshaler.Post(this, () =>
            {
                pBar.Style = ProgressBarStyle.Blocks;
                pBar.PerformStep();
                int percent = pBar.Maximum > 0
                    ? (int)Math.Clamp((long)100 * pBar.Value / pBar.Maximum, 0, 100)
                    : 0;
                labelLoading.Text = string.IsNullOrEmpty(label)
                    ? $"Progress: {percent}%"
                    : $"Progress: {percent}% {label}";
            });
        }

        public void ReportProgress(OperationProgress progress)
        {
            if (progress == null)
                return;

            UiThreadMarshaler.Post(this, () =>
            {
                if (progress.IsIndeterminate)
                {
                    if (pBar.Style != ProgressBarStyle.Marquee)
                        pBar.Style = ProgressBarStyle.Marquee;
                    labelLoading.Text = string.IsNullOrEmpty(progress.Status) ? "Working..." : progress.Status;
                }
                else
                {
                    if (pBar.Style != ProgressBarStyle.Blocks)
                        pBar.Style = ProgressBarStyle.Blocks;
                    int safeMax = Math.Max(1, progress.Total);
                    pBar.Minimum = 0;
                    pBar.Maximum = safeMax;
                    pBar.Value = Math.Clamp(progress.Completed, 0, safeMax);
                    labelLoading.Text = string.IsNullOrEmpty(progress.Status)
                        ? $"Progress: {progress.Percent}%"
                        : $"Progress: {progress.Percent}% {progress.Status}";
                }
            });
        }

        private void ConfigureCancelButton(bool visible)
        {
            isCancellable = visible;
            buttonCancel.Visible = visible;
            buttonCancel.Enabled = visible;
            labelLoading.Width = visible ? 277 : 360;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            switch (ProgressBarClosePolicy.EvaluateCloseAction(allowProgrammaticClose, isCancellable, e.CloseReason))
            {
                case ProgressBarCloseAction.BlockClose:
                    e.Cancel = true;
                    break;
                case ProgressBarCloseAction.CancelOperationAndDeferClose:
                    e.Cancel = true;
                    RequestCancel();
                    break;
                case ProgressBarCloseAction.CancelOperationAndAllowClose:
                    RequestCancel();
                    break;
                case ProgressBarCloseAction.AllowClose:
                    break;
            }

            base.OnFormClosing(e);
        }

        private void buttonCancel_Click(object sender, EventArgs e)
        {
            RequestCancel();
        }

        private void RequestCancel()
        {
            if (!isCancellable || cancelRequested)
                return;

            cancelRequested = true;
            if (!IsDisposed && !Disposing)
            {
                buttonCancel.Enabled = false;
                labelLoading.Text = "Cancelling...";
            }

            try
            {
                cancellationTokenSource?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            CancelRequested?.Invoke(this, EventArgs.Empty);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (ownsCancellationTokenSource && cancellationTokenSource != null)
                {
                    try
                    {
                        cancellationTokenSource.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }

                    cancellationTokenSource.Dispose();
                    cancellationTokenSource = null;
                    ownsCancellationTokenSource = false;
                }

                components?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
