using System;
using System.Threading;

namespace IndustrialPark
{
    internal readonly record struct TreeScanLease(int RequestVersion, CancellationToken CancellationToken);

    internal readonly record struct SizeRefreshLease(int RequestVersion, int TreeScanVersion, CancellationToken CancellationToken);

    internal sealed class BuildIsoRefreshCoordinator : IDisposable
    {
        private readonly object syncLock = new();
        private readonly Func<bool> isBuilding;

        private CancellationTokenSource treeScanCts;
        private int treeScanRequestVersion;
        private CancellationTokenSource sizeRefreshCts;
        private int sizeRefreshRequestVersion;
        private bool disposed;

        public BuildIsoRefreshCoordinator(Func<bool> isBuilding)
        {
            this.isBuilding = isBuilding ?? throw new ArgumentNullException(nameof(isBuilding));
        }

        public bool IsBuilding => isBuilding();

        public bool IsDisposed
        {
            get
            {
                lock (syncLock)
                    return disposed;
            }
        }

        public bool CanApplyMutation
        {
            get
            {
                lock (syncLock)
                {
                    if (disposed)
                        return false;
                }

                return !isBuilding();
            }
        }

        internal int TreeScanVersion
        {
            get
            {
                lock (syncLock)
                    return treeScanRequestVersion;
            }
        }

        internal int SizeRefreshVersion
        {
            get
            {
                lock (syncLock)
                    return sizeRefreshRequestVersion;
            }
        }

        public bool TryBeginTreeScan(out TreeScanLease lease)
        {
            CancellationTokenSource oldTreeCts = null;
            CancellationTokenSource oldSizeCts = null;

            if (isBuilding())
            {
                lease = default;
                return false;
            }

            lock (syncLock)
            {
                if (disposed || isBuilding())
                {
                    lease = default;
                    return false;
                }

                sizeRefreshRequestVersion++;
                oldSizeCts = sizeRefreshCts;
                sizeRefreshCts = null;

                int requestVersion = ++treeScanRequestVersion;
                oldTreeCts = treeScanCts;
                treeScanCts = new CancellationTokenSource();
                lease = new TreeScanLease(requestVersion, treeScanCts.Token);
            }

            CancelAndDispose(oldSizeCts);
            CancelAndDispose(oldTreeCts);
            return true;
        }

        public bool CanCommitTreeScan(TreeScanLease lease)
        {
            if (lease.CancellationToken.IsCancellationRequested || isBuilding())
                return false;

            lock (syncLock)
                return !disposed && lease.RequestVersion == treeScanRequestVersion;
        }

        public bool TryBeginSizeRefresh(out SizeRefreshLease lease)
        {
            CancellationTokenSource oldSizeCts = null;

            if (isBuilding())
            {
                lease = default;
                return false;
            }

            lock (syncLock)
            {
                if (disposed || isBuilding())
                {
                    lease = default;
                    return false;
                }

                int scanVersion = treeScanRequestVersion;
                int requestVersion = ++sizeRefreshRequestVersion;
                oldSizeCts = sizeRefreshCts;
                sizeRefreshCts = new CancellationTokenSource();
                lease = new SizeRefreshLease(requestVersion, scanVersion, sizeRefreshCts.Token);
            }

            CancelAndDispose(oldSizeCts);
            return true;
        }

        public bool CanCommitSizeRefresh(SizeRefreshLease lease)
        {
            if (lease.CancellationToken.IsCancellationRequested || isBuilding())
                return false;

            lock (syncLock)
            {
                return !disposed &&
                    lease.RequestVersion == sizeRefreshRequestVersion &&
                    lease.TreeScanVersion == treeScanRequestVersion;
            }
        }

        public void CancelActiveRefreshes()
        {
            CancellationTokenSource oldTreeCts;
            CancellationTokenSource oldSizeCts;

            lock (syncLock)
            {
                treeScanRequestVersion++;
                sizeRefreshRequestVersion++;

                oldTreeCts = treeScanCts;
                treeScanCts = null;

                oldSizeCts = sizeRefreshCts;
                sizeRefreshCts = null;
            }

            CancelAndDispose(oldSizeCts);
            CancelAndDispose(oldTreeCts);
        }

        public void Dispose()
        {
            CancellationTokenSource oldTreeCts;
            CancellationTokenSource oldSizeCts;

            lock (syncLock)
            {
                if (disposed)
                    return;

                disposed = true;
                treeScanRequestVersion++;
                sizeRefreshRequestVersion++;

                oldTreeCts = treeScanCts;
                treeScanCts = null;

                oldSizeCts = sizeRefreshCts;
                sizeRefreshCts = null;
            }

            CancelAndDispose(oldSizeCts);
            CancelAndDispose(oldTreeCts);
        }

        private static void CancelAndDispose(CancellationTokenSource cts)
        {
            if (cts == null)
                return;

            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            cts.Dispose();
        }
    }
}
