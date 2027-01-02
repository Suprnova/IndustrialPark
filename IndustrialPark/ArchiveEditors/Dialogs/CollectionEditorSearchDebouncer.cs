using System;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    internal interface ISearchDebounceTimer : IDisposable
    {
        event EventHandler Tick;
        bool Enabled { get; }
        void Start();
        void Stop();
    }

    internal sealed class WinFormsSearchDebounceTimer : ISearchDebounceTimer
    {
        private readonly System.Windows.Forms.Timer timer;
        private bool isDisposed;

        public WinFormsSearchDebounceTimer(System.Windows.Forms.Timer timer)
        {
            this.timer = timer ?? throw new ArgumentNullException(nameof(timer));
        }

        public event EventHandler Tick
        {
            add => timer.Tick += value;
            remove => timer.Tick -= value;
        }

        public bool Enabled => !isDisposed && timer.Enabled;

        public void Start()
        {
            if (!isDisposed)
                timer.Start();
        }

        public void Stop()
        {
            if (!isDisposed)
                timer.Stop();
        }

        public void Dispose()
        {
            if (isDisposed)
                return;

            isDisposed = true;
            timer.Stop();
            timer.Dispose();
        }
    }

    internal sealed class CollectionEditorSearchDebouncer : IDisposable
    {
        private readonly ISearchDebounceTimer timer;
        private readonly Action applySearch;
        private readonly Func<bool> canApply;
        private bool hasPendingSearch;
        private bool isDisposed;

        public CollectionEditorSearchDebouncer(
            ISearchDebounceTimer timer,
            Action applySearch,
            Func<bool> canApply = null)
        {
            this.timer = timer ?? throw new ArgumentNullException(nameof(timer));
            this.applySearch = applySearch ?? throw new ArgumentNullException(nameof(applySearch));
            this.canApply = canApply ?? (() => true);
            this.timer.Tick += HandleTimerTick;
        }

        public bool HasPendingSearch => hasPendingSearch;

        public bool IsDisposed => isDisposed;

        public void NotifySearchTextChanged(string searchText)
        {
            if (isDisposed || !canApply())
            {
                CancelPending();
                return;
            }

            if (string.IsNullOrWhiteSpace(searchText))
            {
                CancelPending();
                applySearch();
                return;
            }

            hasPendingSearch = true;
            timer.Stop();
            timer.Start();
        }

        public void FlushPending()
        {
            if (isDisposed || !hasPendingSearch)
                return;

            hasPendingSearch = false;
            timer.Stop();

            if (canApply())
                applySearch();
        }

        public void CancelPending()
        {
            hasPendingSearch = false;
            if (!isDisposed)
                timer.Stop();
        }

        internal void HandleTimerTick(object sender, EventArgs e)
        {
            if (!isDisposed)
                timer.Stop();

            if (isDisposed || !hasPendingSearch)
                return;

            hasPendingSearch = false;
            if (canApply())
                applySearch();
        }

        public void Dispose()
        {
            if (isDisposed)
                return;

            isDisposed = true;
            hasPendingSearch = false;
            timer.Tick -= HandleTimerTick;
            timer.Stop();
            timer.Dispose();
        }
    }
}
