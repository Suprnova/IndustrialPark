using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow.Forms
{
    internal enum OpenLevelImportGuardStatus
    {
        Busy,
        Disposed,
        CanceledByDuplicatePrompt,
        NoTargets,
        Completed,
    }

    /// <summary>
    /// Coordinates reentrancy gating, modal duplicate confirmation, post-prompt disposal checks,
    /// and post-prompt selection re-validation for the Open Level import workflow.
    /// </summary>
    internal sealed class OpenLevelImportGuard
    {
        private int busyState;

        public bool IsBusy => Volatile.Read(ref busyState) != 0;

        public IDisposable TryAcquire()
        {
            if (Interlocked.CompareExchange(ref busyState, 1, 0) != 0)
                return null;

            return new ReleaseScope(this);
        }

        public async Task<OpenLevelImportGuardStatus> RunImportAsync(
            Func<bool> isDisposed,
            Func<OpenLevelImportSelection> readSelection,
            Func<IWin32Window> resolveOwner,
            Func<IReadOnlyList<OpenLevelImportEntry>, Task> runImportAsync,
            Func<IWin32Window, DialogResult> confirmDuplicates = null)
        {
            ArgumentNullException.ThrowIfNull(readSelection);
            ArgumentNullException.ThrowIfNull(runImportAsync);

            using IDisposable lease = TryAcquire();
            if (lease == null)
                return OpenLevelImportGuardStatus.Busy;

            if (isDisposed?.Invoke() == true)
                return OpenLevelImportGuardStatus.Disposed;

            OpenLevelImportSelection selection = readSelection();

            if (OpenLevelCoordinator.HasDuplicateImportTargets(selection))
            {
                IWin32Window owner = resolveOwner?.Invoke();
                DialogResult result = confirmDuplicates != null
                    ? confirmDuplicates(owner)
                    : ShowDuplicateConfirmation(owner);

                if (result != DialogResult.Yes)
                    return OpenLevelImportGuardStatus.CanceledByDuplicatePrompt;

                if (isDisposed?.Invoke() == true)
                    return OpenLevelImportGuardStatus.Disposed;

                selection = readSelection();
            }

            if (isDisposed?.Invoke() == true)
                return OpenLevelImportGuardStatus.Disposed;

            IReadOnlyList<OpenLevelImportEntry> entries = OpenLevelCoordinator.BuildImportEntries(selection);
            if (entries.Count == 0)
                return OpenLevelImportGuardStatus.NoTargets;

            await runImportAsync(entries);
            return OpenLevelImportGuardStatus.Completed;
        }

        internal static DialogResult ShowDuplicateConfirmation(IWin32Window owner) =>
            MessageBox.Show(
                owner,
                "Are you sure you want to open duplicate files?",
                "Duplicate files detected",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

        private void Release()
        {
            Interlocked.Exchange(ref busyState, 0);
        }

        private sealed class ReleaseScope(OpenLevelImportGuard guard) : IDisposable
        {
            private int released;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref released, 1) == 0)
                    guard.Release();
            }
        }
    }
}
