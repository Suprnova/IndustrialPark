using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Other
{
    public static class RemoteControl
    {
        public static readonly TimeSpan DefaultCloseTimeout = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan DefaultLaunchTimeout = TimeSpan.FromSeconds(10);
        public static readonly TimeSpan DefaultIpcTimeout = TimeSpan.FromSeconds(5);

        internal const int ERROR_TIMEOUT = HeavyModManagerIpcClient.ERROR_TIMEOUT;

        internal static IProcessController ProcessController
        {
            get => DolphinProcessManager.ProcessController;
            set => DolphinProcessManager.ProcessController = value;
        }

        internal static IHeavyModManagerIpc HeavyModManagerIpc
        {
            get => HeavyModManagerIpcClient.HeavyModManagerIpc;
            set => HeavyModManagerIpcClient.HeavyModManagerIpc = value;
        }

        public static string DolphinPath { get; set; }

        public static string FormatGameForHeavyModManager(GameVersion? game) => HeavyModManagerIpcClient.FormatGame(game);
        public static string FormatPlatformForHeavyModManager(Platform? platform) => HeavyModManagerIpcClient.FormatPlatform(platform);
        public static string BuildHeavyModManagerRunCommand(GameVersion? game, Platform? platform, string levelName, string modId) =>
            HeavyModManagerIpcClient.BuildRunCommand(game, platform, levelName, modId);

        internal static string GetLevelNameFromHipPath(string hipFileName) => DolphinGameIniPatcher.GetLevelNameFromHipPath(hipFileName);
        internal static string ResolveGameRootDirectory(string hipFileName) => DolphinGameIniPatcher.ResolveGameRootDirectory(hipFileName);
        internal static string FindGameIniFile(IEnumerable<string> candidateFilePaths) => DolphinGameIniPatcher.FindGameIniFile(candidateFilePaths);
        internal static string[] ApplyBootLevelToIniLines(string[] iniLines, string levelName) => DolphinGameIniPatcher.ApplyBootLevelToIniLines(iniLines, levelName);

        internal static uint ToWin32TimeoutMilliseconds(TimeSpan timeout) => HeavyModManagerIpcClient.ToWin32TimeoutMilliseconds(timeout);
        internal static HeavyModManagerIpcStatus InterpretSendMessageTimeoutResult(IntPtr sendResult, IntPtr messageResult, int lastWin32Error) =>
            HeavyModManagerIpcClient.InterpretSendMessageTimeoutResult(sendResult, messageResult, lastWin32Error);

        public static bool SendMessageToHeavyModManager(string message) => HeavyModManagerIpcClient.SendMessage(message);
        internal static HeavyModManagerIpcStatus SendMessageToHeavyModManager(string message, TimeSpan timeout) =>
            HeavyModManagerIpcClient.SendMessage(message, timeout);
        internal static Task<HeavyModManagerIpcStatus> SendMessageToHeavyModManagerAsync(
            string message, TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            HeavyModManagerIpcClient.SendMessageAsync(message, timeout, cancellationToken);

        public static bool CloseDolphin() => DolphinProcessManager.CloseDolphin(DefaultCloseTimeout);
        public static bool CloseDolphin(TimeSpan timeout) => DolphinProcessManager.CloseDolphin(timeout);
        public static Task<bool> CloseDolphinAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            DolphinProcessManager.CloseDolphinAsync(timeout, cancellationToken);

        // try to run game
        public static void RunGame(GameVersion game, Platform platform, string hipFileName) =>
            RunGameAsync(game, platform, hipFileName).GetAwaiter().GetResult();

        public static Task RunGameAsync(GameVersion game, Platform platform, string hipFileName, CancellationToken cancellationToken = default) =>
            RunGameAsync(game, platform, hipFileName, HeavyModManagerIpc, ProcessController, DolphinPath, DefaultIpcTimeout, cancellationToken);

        internal static async Task RunGameAsync(
            GameVersion game,
            Platform platform,
            string hipFileName,
            IHeavyModManagerIpc heavyModManagerIpc,
            IProcessController processController,
            string dolphinPath,
            TimeSpan? ipcTimeout = null,
            CancellationToken cancellationToken = default,
            Func<bool> isDolAssociated = null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var effectiveIpc = heavyModManagerIpc ?? HeavyModManagerIpcClient.DefaultIpc;
            var effectiveProcessController = processController ?? DolphinProcessManager.DefaultController;
            TimeSpan effectiveIpcTimeout = ipcTimeout ?? DefaultIpcTimeout;
            Func<bool> effectiveIsDolAssociated = isDolAssociated ?? IsAssociated;

            var levelName = DolphinGameIniPatcher.GetLevelNameFromHipPath(hipFileName);
            var rootFolderName = DolphinGameIniPatcher.ResolveGameRootDirectory(hipFileName);
            var filesPath = Path.Combine(rootFolderName, "files");
            var dolPath = Path.Combine(rootFolderName, "sys", "main.dol");
            var modJsonExists = File.Exists(Path.Combine(rootFolderName, "mod.json"));

            string hmmMessage;

            if (modJsonExists)
            {
                var modId = Path.GetFileNameWithoutExtension(rootFolderName);
                var message = HeavyModManagerIpcClient.BuildRunCommand(game, platform, levelName, modId);
                HeavyModManagerIpcStatus ipcStatus = await HeavyModManagerIpcClient.SendMessageAsync(
                    message, effectiveIpc, effectiveIpcTimeout, cancellationToken).ConfigureAwait(false);

                switch (ipcStatus)
                {
                    case HeavyModManagerIpcStatus.Delivered:
                        return;
                    case HeavyModManagerIpcStatus.NotRunning:
                        hmmMessage = "Heavy Mod Manager is not running.";
                        break;
                    case HeavyModManagerIpcStatus.Rejected:
                        hmmMessage = "Heavy Mod Manager rejected the launch request.";
                        break;
                    case HeavyModManagerIpcStatus.TimedOut:
                        throw new TimeoutException(
                            $"Timed out after {effectiveIpcTimeout.TotalSeconds:0.#} seconds waiting for Heavy Mod Manager to respond. " +
                            "Check whether Heavy Mod Manager is busy, hung, or showing a modal dialog, then try again.");
                    case HeavyModManagerIpcStatus.Failed:
                        hmmMessage = "Failed to communicate with Heavy Mod Manager.";
                        break;
                    default:
                        throw new InvalidOperationException($"Unexpected Heavy Mod Manager IPC status: {ipcStatus}.");
                }
            }
            else
            {
                hmmMessage = "Heavy Mod Manager mod not identified.";
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (!Directory.Exists(filesPath) || !File.Exists(dolPath))
                throw new Exception($"{hmmMessage}\nCould not find necessary game files for launching Dolphin.");

            var iniFileName = DolphinGameIniPatcher.FindGameIniFile(Directory.GetFiles(filesPath));
            if (string.IsNullOrEmpty(iniFileName) || !File.Exists(iniFileName))
                throw new Exception($"{hmmMessage}\nCould not find necessary game files for launching Dolphin.");

            if (!string.IsNullOrEmpty(dolphinPath) && File.Exists(dolphinPath))
            {
                bool closed = await DolphinProcessManager.CloseDolphinAsync(
                    DefaultCloseTimeout, effectiveProcessController, cancellationToken).ConfigureAwait(false);
                if (!closed)
                    throw new TimeoutException("Timed out waiting for Dolphin to close.");

                cancellationToken.ThrowIfCancellationRequested();

                byte[] originalIniBytes = DolphinGameIniPatcher.ApplyBootLevelToIniWithBackup(levelName, iniFileName);
                bool launched = false;
                try
                {
                    var startInfo = new ProcessStartInfo { FileName = dolphinPath };
                    startInfo.ArgumentList.Add(dolPath);

                    using var result = effectiveProcessController.Start(startInfo);
                    if (result != null)
                    {
                        launched = true;
                        return;
                    }

                    throw new Exception($"{hmmMessage}\nError launching Dolphin from path.");
                }
                finally
                {
                    if (!launched)
                        DolphinGameIniPatcher.TryRestoreIni(iniFileName, originalIniBytes);
                }
            }

            if (effectiveIsDolAssociated())
            {
                byte[] originalIniBytes = null;
                await ExecuteDolAsync(
                    dolPath,
                    DefaultLaunchTimeout,
                    beforeLaunch: () => originalIniBytes = DolphinGameIniPatcher.ApplyBootLevelToIniWithBackup(levelName, iniFileName),
                    onLaunchFailed: () => DolphinGameIniPatcher.TryRestoreIni(iniFileName, originalIniBytes),
                    processController: effectiveProcessController,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                return;
            }

            throw new Exception($"{hmmMessage}\nDolphin path not set.\n.dol extension has no file association.");
        }

        private static bool IsAssociated()
        {
            // Check if any program is associated with .dol (preferably dolphin :)) to prevent a Win32Exception
            using RegistryKey extKey = Registry.ClassesRoot.OpenSubKey(".dol");
            return extKey != null && !string.IsNullOrEmpty(extKey.GetValue("") as string);
        }

        // This method attempts to close all open Dolphin instances, then launch the DOL of the game.
        // The operation is bounded by a 10-second timeout by default.
        public static void ExecuteDol(string dolPath) =>
            ExecuteDolAsync(dolPath, DefaultLaunchTimeout).GetAwaiter().GetResult();

        public static Task ExecuteDolAsync(string dolPath, TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            ExecuteDolAsync(dolPath, timeout, beforeLaunch: null, onLaunchFailed: null, processController: null, cancellationToken: cancellationToken);

        internal static Task ExecuteDolAsync(
            string dolPath, TimeSpan? timeout, Action beforeLaunch, Action onLaunchFailed, CancellationToken cancellationToken = default) =>
            ExecuteDolAsync(dolPath, timeout, beforeLaunch, onLaunchFailed, processController: null, cancellationToken: cancellationToken);

        internal static async Task ExecuteDolAsync(
            string dolPath,
            TimeSpan? timeout,
            Action beforeLaunch,
            Action onLaunchFailed,
            IProcessController processController,
            CancellationToken cancellationToken = default)
        {
            TimeSpan effectiveTimeout = timeout ?? DefaultLaunchTimeout;
            if (effectiveTimeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

            cancellationToken.ThrowIfCancellationRequested();

            var effectiveProcessController = processController ?? ProcessController ?? DolphinProcessManager.DefaultController;

            using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            bool closed;
            try
            {
                closed = await DolphinProcessManager.CloseDolphinAsync(
                    effectiveTimeout, effectiveProcessController, linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
            {
                throw new TimeoutException("Timed out waiting for Dolphin to close.");
            }

            if (!closed)
                throw new TimeoutException("Timed out waiting for Dolphin to close.");

            if (linkedCts.Token.IsCancellationRequested)
            {
                if (cancellationToken.IsCancellationRequested)
                    throw new OperationCanceledException(cancellationToken);
                throw new TimeoutException("Timed out launching Dolphin.");
            }

            beforeLaunch?.Invoke();
            bool launched = false;
            try
            {
                var startInfo = new ProcessStartInfo { FileName = dolPath, UseShellExecute = true };

                using var process = effectiveProcessController.Start(startInfo);
                if (process == null)
                    throw new InvalidOperationException("Error launching Dolphin via .dol file association.");

                launched = true;
            }
            finally
            {
                if (!launched)
                    onLaunchFailed?.Invoke();
            }
        }
    }
}
