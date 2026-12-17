using IndustrialPark.Async;
using System;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class ProgressBar : Form, IProgressBar
    {
        private CancellationTokenSource cancellationTokenSource;
        private bool ownsCancellationTokenSource;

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
            ConfigureCancelButton(cts != null);
        }

        public IProgress<OperationProgress> CreateProgress() =>
            new Progress<OperationProgress>(ReportProgress);

        public void SetProgressBar(int min, int max, int step)
        {
            if (IsDisposed || Disposing)
                return;

            if (IsHandleCreated && InvokeRequired)
            {
                SafeBeginInvoke(() => SetProgressBar(min, max, step));
                return;
            }

            int safeMin = Math.Max(0, min);
            int safeMax = Math.Max(safeMin + 1, max);
            pBar.Style = ProgressBarStyle.Blocks;
            pBar.Minimum = safeMin;
            pBar.Maximum = safeMax;
            pBar.Step = Math.Max(1, step);
            pBar.Value = safeMin;
        }

        public void PerformStep(string label = "")
        {
            if (IsDisposed || Disposing)
                return;

            if (IsHandleCreated && InvokeRequired)
            {
                SafeBeginInvoke(() => PerformStep(label));
                return;
            }

            pBar.Style = ProgressBarStyle.Blocks;
            pBar.PerformStep();
            int percent = pBar.Maximum > 0
                ? (int)Math.Clamp((long)100 * pBar.Value / pBar.Maximum, 0, 100)
                : 0;
            labelLoading.Text = string.IsNullOrEmpty(label)
                ? $"Progress: {percent}%"
                : $"Progress: {percent}% {label}";
        }

        public void ReportProgress(OperationProgress progress)
        {
            if (progress == null || IsDisposed || Disposing)
                return;

            if (IsHandleCreated && InvokeRequired)
            {
                SafeBeginInvoke(() => ReportProgress(progress));
                return;
            }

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
        }

        private void ConfigureCancelButton(bool visible)
        {
            buttonCancel.Visible = visible;
            buttonCancel.Enabled = visible;
            labelLoading.Width = visible ? 277 : 360;
        }

        private void buttonCancel_Click(object sender, EventArgs e)
        {
            RequestCancel();
        }

        private void RequestCancel()
        {
            if (!buttonCancel.Visible)
                return;

            buttonCancel.Enabled = false;
            labelLoading.Text = "Cancelling...";

            try
            {
                cancellationTokenSource?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            CancelRequested?.Invoke(this, EventArgs.Empty);
        }

        private void SafeBeginInvoke(Action action)
        {
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            try
            {
                BeginInvoke(action);
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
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
