using IndustrialParkRandomizer.Helpers;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.Randomizer
{
    public enum RandomizerRunStatus
    {
        Succeeded,
        Canceled,
        Failed,
        Disposed,
        RejectedBusy
    }

    public sealed record RandomizerRunResult(
        RandomizerRunStatus Status,
        string Message = null,
        string Ini = null,
        string RemoveFiles = null,
        Exception Error = null)
    {
        public bool Succeeded => Status == RandomizerRunStatus.Succeeded;

        public static RandomizerRunResult Success(string message, string ini, string removeFiles) =>
            new(RandomizerRunStatus.Succeeded, message, ini, removeFiles);

        public static RandomizerRunResult Canceled(string message = "Canceled") =>
            new(RandomizerRunStatus.Canceled, message);

        public static RandomizerRunResult Failed(string message, Exception error = null) =>
            new(RandomizerRunStatus.Failed, message, Error: error);

        public static RandomizerRunResult Disposed(string message = null) =>
            new(RandomizerRunStatus.Disposed, message);

        public static RandomizerRunResult RejectedBusy() =>
            new(RandomizerRunStatus.RejectedBusy);
    }

    public sealed class RandomizerRunCoordinator
    {
        private readonly MainFormAsyncLifecycleCoordinator lifecycleCoordinator;
        private readonly object runCtsLock = new();
        private CancellationTokenSource activeRunCts;

        public RandomizerRunCoordinator(MainFormAsyncLifecycleCoordinator lifecycleCoordinator)
        {
            ArgumentNullException.ThrowIfNull(lifecycleCoordinator);
            this.lifecycleCoordinator = lifecycleCoordinator;
        }

        public bool IsRunning => lifecycleCoordinator.IsWorkspaceActionRunning;

        public void RequestCancel()
        {
            CancellationTokenSource cts;
            lock (runCtsLock)
            {
                cts = activeRunCts;
            }

            if (cts == null)
                return;

            try
            {
                if (!cts.IsCancellationRequested)
                    cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public static RandomizerRunResult MapEditorFilesPreflightStatus(UpdateStatus status) =>
            status switch
            {
                UpdateStatus.UserDeclined => RandomizerRunResult.Canceled("Canceled"),
                UpdateStatus.Error => RandomizerRunResult.Failed("Error"),
                _ => null
            };

        public async Task<RandomizerRunResult> RunAsync(
            Func<IProgressBar, CancellationToken, RandomizerRunResult> executeRandomizer,
            Action<RandomizerRunResult> writeOutputs = null,
            Func<IProgressBar> createProgress = null,
            Action<IProgressBar> closeProgress = null,
            Action<bool> setUiEnabled = null,
            Action<RandomizerRunResult> onCompleted = null,
            Func<bool> isUiDisposed = null,
            Func<CancellationToken, Task<RandomizerRunResult>> preflightAsync = null,
            Func<CancellationTokenSource, IProgressBar> createCancellableProgress = null,
            Func<bool> isCloseDeferred = null)
        {
            ArgumentNullException.ThrowIfNull(executeRandomizer);

            RandomizerRunResult finalResult = null;
            Exception unexpectedError = null;
            bool IsDisposedOrShuttingDown() =>
                lifecycleCoordinator.IsShutdownRequested ||
                isUiDisposed?.Invoke() == true ||
                isCloseDeferred?.Invoke() == true;

            WorkspaceActionStatus workspaceStatus = await lifecycleCoordinator.RunWorkspaceActionAsync(
                async ct =>
                {
                    IProgressBar progressBar = null;
                    bool uiDisabled = false;
                    CancellationTokenSource runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    CancellationToken runToken = runCts.Token;
                    lock (runCtsLock)
                    {
                        activeRunCts = runCts;
                    }

                    try
                    {
                        if (IsDisposedOrShuttingDown())
                        {
                            finalResult = RandomizerRunResult.Disposed();
                            return;
                        }

                        setUiEnabled?.Invoke(false);
                        uiDisabled = true;

                        if (preflightAsync != null)
                        {
                            try
                            {
                                RandomizerRunResult preflightResult = await preflightAsync(runToken);
                                if (IsDisposedOrShuttingDown())
                                {
                                    finalResult = RandomizerRunResult.Disposed();
                                }
                                else if (runToken.IsCancellationRequested)
                                {
                                    finalResult = RandomizerRunResult.Canceled();
                                }
                                else if (preflightResult != null)
                                {
                                    finalResult = preflightResult;
                                }
                            }
                            catch (OperationCanceledException)
                            {
                                finalResult = IsDisposedOrShuttingDown()
                                    ? RandomizerRunResult.Disposed()
                                    : RandomizerRunResult.Canceled();
                            }
                            catch (ObjectDisposedException)
                            {
                                finalResult = RandomizerRunResult.Disposed();
                            }
                            catch (Exception ex)
                            {
                                finalResult = IsDisposedOrShuttingDown()
                                    ? RandomizerRunResult.Disposed()
                                    : RandomizerRunResult.Failed($"Randomization failed: {ex.Message}", ex);
                            }
                        }

                        if (finalResult == null)
                        {
                            if (IsDisposedOrShuttingDown())
                            {
                                finalResult = RandomizerRunResult.Disposed();
                            }
                            else if (runToken.IsCancellationRequested)
                            {
                                finalResult = RandomizerRunResult.Canceled();
                            }
                            else
                            {
                                progressBar = createCancellableProgress?.Invoke(runCts)
                                    ?? createProgress?.Invoke()
                                    ?? NullProgressBar.Instance;

                                finalResult = await Task.Run(() =>
                                {
                                    if (IsDisposedOrShuttingDown())
                                        return RandomizerRunResult.Disposed();

                                    if (runToken.IsCancellationRequested)
                                        return RandomizerRunResult.Canceled();

                                    RandomizerRunResult runResult;
                                    try
                                    {
                                        runResult = executeRandomizer(progressBar, runToken)
                                            ?? RandomizerRunResult.Failed("Randomization returned no result.");
                                    }
                                    catch (OperationCanceledException)
                                    {
                                        return IsDisposedOrShuttingDown()
                                            ? RandomizerRunResult.Disposed()
                                            : RandomizerRunResult.Canceled();
                                    }
                                    catch (ObjectDisposedException)
                                    {
                                        return RandomizerRunResult.Disposed();
                                    }
                                    catch (Exception ex)
                                    {
                                        return IsDisposedOrShuttingDown()
                                            ? RandomizerRunResult.Disposed()
                                            : RandomizerRunResult.Failed($"Randomization failed: {ex.Message}", ex);
                                    }

                                    if (IsDisposedOrShuttingDown())
                                        return RandomizerRunResult.Disposed();

                                    if (runToken.IsCancellationRequested)
                                        return runResult.Status == RandomizerRunStatus.Canceled
                                            ? runResult
                                            : RandomizerRunResult.Canceled();

                                    if (runResult.Status == RandomizerRunStatus.Succeeded && runResult.Ini != null)
                                    {
                                        try
                                        {
                                            writeOutputs?.Invoke(runResult);
                                        }
                                        catch (OperationCanceledException)
                                        {
                                            return IsDisposedOrShuttingDown()
                                                ? RandomizerRunResult.Disposed()
                                                : RandomizerRunResult.Canceled();
                                        }
                                        catch (ObjectDisposedException)
                                        {
                                            return RandomizerRunResult.Disposed();
                                        }
                                        catch (Exception ex)
                                        {
                                            return IsDisposedOrShuttingDown()
                                                ? RandomizerRunResult.Disposed()
                                                : RandomizerRunResult.Failed($"Randomization failed: {ex.Message}", ex);
                                        }
                                    }

                                    return runResult;
                                }, CancellationToken.None);
                            }
                        }
                    }
                    finally
                    {
                        try
                        {
                            if (progressBar != null)
                                closeProgress?.Invoke(progressBar);
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                        catch (InvalidOperationException)
                        {
                        }

                        lock (runCtsLock)
                        {
                            if (ReferenceEquals(activeRunCts, runCts))
                                activeRunCts = null;
                        }
                        runCts.Dispose();

                        if (uiDisabled && !IsDisposedOrShuttingDown())
                        {
                            try
                            {
                                setUiEnabled?.Invoke(true);
                            }
                            catch (ObjectDisposedException)
                            {
                            }
                            catch (InvalidOperationException)
                            {
                            }
                        }
                    }

                    if (!IsDisposedOrShuttingDown() && finalResult != null && finalResult.Status != RandomizerRunStatus.Disposed)
                    {
                        onCompleted?.Invoke(finalResult);
                    }
                },
                isUiDisposed: isUiDisposed,
                onError: ex => unexpectedError = ex);

            if (unexpectedError != null)
            {
                return IsDisposedOrShuttingDown()
                    ? RandomizerRunResult.Disposed()
                    : RandomizerRunResult.Failed(
                        string.IsNullOrWhiteSpace(unexpectedError.Message)
                            ? "Randomization failed."
                            : $"Randomization failed: {unexpectedError.Message}",
                        unexpectedError);
            }

            if (workspaceStatus == WorkspaceActionStatus.Disposed)
                return RandomizerRunResult.Disposed();

            if (workspaceStatus == WorkspaceActionStatus.Canceled)
                return IsDisposedOrShuttingDown()
                    ? RandomizerRunResult.Disposed()
                    : RandomizerRunResult.Canceled();

            if (workspaceStatus == WorkspaceActionStatus.Failed)
                return IsDisposedOrShuttingDown()
                    ? RandomizerRunResult.Disposed()
                    : RandomizerRunResult.Failed("Randomization failed.");

            if (finalResult != null)
                return finalResult;

            return workspaceStatus switch
            {
                WorkspaceActionStatus.RejectedBusy => RandomizerRunResult.RejectedBusy(),
                WorkspaceActionStatus.RejectedShuttingDown or WorkspaceActionStatus.Disposed => RandomizerRunResult.Disposed(),
                WorkspaceActionStatus.Canceled => IsDisposedOrShuttingDown()
                    ? RandomizerRunResult.Disposed()
                    : RandomizerRunResult.Canceled(),
                _ => RandomizerRunResult.Failed("Randomization failed.")
            };
        }

        public static bool TryWriteOutputs(
            RandomizerRunResult result,
            bool isHmm,
            Mod mod,
            string modDir,
            string destinationDir,
            string gameIniName)
        {
            if (result == null || result.Status != RandomizerRunStatus.Succeeded || result.Ini == null)
                return false;

            if (isHmm)
            {
                ArgumentNullException.ThrowIfNull(mod);

                mod.RemoveFiles = result.RemoveFiles;
                mod.INIReplacements = result.Ini;

                if (!Directory.Exists(destinationDir))
                    Directory.CreateDirectory(destinationDir);

                File.WriteAllText(Path.Combine(modDir, "mod.json"), JsonConvert.SerializeObject(mod));
                return true;
            }

            var iniLocation = Path.Combine(destinationDir, gameIniName);
            if (!File.Exists(iniLocation))
                return false;

            var newIni = RandomizerIniPatcher.Apply(File.ReadAllLines(iniLocation), result.Ini);
            File.WriteAllLines(iniLocation, newIni);
            return true;
        }
    }
}
