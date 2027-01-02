using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Other
{
    internal interface IManagedProcess : IDisposable
    {
        bool HasExited { get; }
        bool CloseMainWindow();
        bool WaitForExit(int milliseconds);
        Task WaitForExitAsync(CancellationToken cancellationToken);
    }

    internal interface IProcessController
    {
        IManagedProcess[] GetProcessesByName(string processName);
        IManagedProcess Start(ProcessStartInfo startInfo);
    }

    internal static class DolphinProcessManager
    {
        private sealed class SystemManagedProcess : IManagedProcess
        {
            private readonly Process process;

            public SystemManagedProcess(Process process)
            {
                this.process = process;
            }

            public bool HasExited => process.HasExited;
            public bool CloseMainWindow() => process.CloseMainWindow();
            public bool WaitForExit(int milliseconds) => process.WaitForExit(milliseconds);
            public Task WaitForExitAsync(CancellationToken cancellationToken) => process.WaitForExitAsync(cancellationToken);
            public void Dispose() => process.Dispose();
        }

        private sealed class DefaultProcessController : IProcessController
        {
            public static readonly DefaultProcessController Instance = new();

            public IManagedProcess[] GetProcessesByName(string processName) =>
                Process.GetProcessesByName(processName)
                    .Select(p => (IManagedProcess)new SystemManagedProcess(p))
                    .ToArray();

            public IManagedProcess Start(ProcessStartInfo startInfo)
            {
                var process = Process.Start(startInfo);
                return process == null ? null : new SystemManagedProcess(process);
            }
        }

        internal static IProcessController DefaultController => DefaultProcessController.Instance;
        internal static IProcessController ProcessController { get; set; } = DefaultProcessController.Instance;

        internal static int GetRemainingWaitMilliseconds(TimeSpan timeout, TimeSpan elapsed)
        {
            TimeSpan remaining = timeout - elapsed;
            if (remaining <= TimeSpan.Zero)
                return 0;

            double totalMs = Math.Ceiling(remaining.TotalMilliseconds);
            if (totalMs >= int.MaxValue)
                return int.MaxValue;

            return (int)totalMs;
        }

        internal static bool CloseDolphin(TimeSpan timeout) =>
            CloseDolphin(timeout, ProcessController);

        internal static bool CloseDolphin(TimeSpan timeout, IProcessController processController)
        {
            if (timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

            var processes = (processController ?? DefaultProcessController.Instance).GetProcessesByName("Dolphin");
            var stopwatch = Stopwatch.StartNew();

            try
            {
                foreach (var p in processes)
                {
                    if (p == null)
                        continue;

                    try
                    {
                        if (p.HasExited)
                            continue;

                        p.CloseMainWindow();

                        int remainingMs = GetRemainingWaitMilliseconds(timeout, stopwatch.Elapsed);
                        if (remainingMs <= 0 || !p.WaitForExit(remainingMs))
                            return false;
                    }
                    catch (InvalidOperationException)
                    {
                    }
                    catch (Win32Exception)
                    {
                    }
                }

                return true;
            }
            finally
            {
                foreach (var p in processes)
                    p?.Dispose();
            }
        }

        internal static Task<bool> CloseDolphinAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            CloseDolphinAsync(timeout, ProcessController, cancellationToken);

        internal static async Task<bool> CloseDolphinAsync(
            TimeSpan? timeout,
            IProcessController processController,
            CancellationToken cancellationToken = default)
        {
            TimeSpan effectiveTimeout = timeout ?? RemoteControl.DefaultCloseTimeout;
            if (effectiveTimeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

            cancellationToken.ThrowIfCancellationRequested();

            using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            var processes = (processController ?? DefaultProcessController.Instance).GetProcessesByName("Dolphin");
            try
            {
                foreach (var p in processes)
                {
                    if (p == null)
                        continue;

                    if (linkedCts.Token.IsCancellationRequested)
                    {
                        if (cancellationToken.IsCancellationRequested)
                            throw new OperationCanceledException(cancellationToken);
                        return false;
                    }

                    try
                    {
                        if (p.HasExited)
                            continue;

                        p.CloseMainWindow();
                        await p.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        if (cancellationToken.IsCancellationRequested)
                            throw new OperationCanceledException(cancellationToken);
                        return false;
                    }
                    catch (InvalidOperationException)
                    {
                    }
                    catch (Win32Exception)
                    {
                    }
                }

                return true;
            }
            finally
            {
                foreach (var p in processes)
                    p?.Dispose();
            }
        }
    }
}
