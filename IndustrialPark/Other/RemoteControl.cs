using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark
{
    public static class RemoteControl
    {
        public static readonly TimeSpan DefaultCloseTimeout = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan DefaultLaunchTimeout = TimeSpan.FromSeconds(10);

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

        internal static IProcessController ProcessController { get; set; } = DefaultProcessController.Instance;

        public static string FormatGameForHeavyModManager(GameVersion? game) => game switch
        {
            GameVersion.N100F => "Scooby",
            GameVersion.BFBB => "BFBB",
            GameVersion.Incredibles => "Incredibles",
            GameVersion.TSSM => "Incredibles",
            GameVersion.ROTU => "ROTU",
            GameVersion.Ratatouille => "RatProto",
            null => "Unknown",
            _ => throw new ArgumentOutOfRangeException(nameof(game), game, "Unsupported game for Heavy Mod Manager IPC."),
        };

        public static string FormatPlatformForHeavyModManager(Platform? platform) => platform switch
        {
            Platform.PlayStation2 => "PS2",
            Platform.GameCube => "GameCube",
            Platform.Xbox => "Xbox",
            null => "Unknown",
            _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unsupported platform for Heavy Mod Manager IPC."),
        };

        public static string BuildHeavyModManagerRunCommand(GameVersion? game, Platform? platform, string levelName, string modId) =>
            $"run {FormatGameForHeavyModManager(game)} {FormatPlatformForHeavyModManager(platform)} {levelName} {modId}";

        // try to run game
        public static void RunGame(GameVersion game, Platform platform, string hipFileName) =>
            RunGameAsync(game, platform, hipFileName).GetAwaiter().GetResult();

        public static async Task RunGameAsync(GameVersion game, Platform platform, string hipFileName, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var levelName = Path.GetFileNameWithoutExtension(hipFileName).ToUpper();
            var rootFolderName = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(hipFileName)));
            var filesPath = Path.Combine(rootFolderName, "files");
            var dolPath = Path.Combine(rootFolderName, "sys", "main.dol");
            var modJsonExists = File.Exists(Path.Combine(rootFolderName, "mod.json"));

            string hmmMessage;

            if (modJsonExists)
            {
                var modId = Path.GetFileNameWithoutExtension(rootFolderName);
                var message = BuildHeavyModManagerRunCommand(game, platform, levelName, modId);
                bool hmm = SendMessageToHeavyModManager(message);
                if (hmm)
                    return;
                hmmMessage = "Heavy Mod Manager is not running.";
            }
            else
            {
                hmmMessage = "Heavy Mod Manager mod not identified.";
            }

            if (!Directory.Exists(filesPath) || !File.Exists(dolPath))
                throw new Exception($"{hmmMessage}\nCould not find necessary game files for launching Dolphin.");

            var validIniNames = new string[] { "sb.ini", "sb04.ini", "sd2.ini", "in.ini", "in2.ini", "rats.ini" };
            var iniFileName = Directory.GetFiles(filesPath).FirstOrDefault(f => validIniNames.Contains(Path.GetFileName(f).ToLower()));
            if (string.IsNullOrEmpty(iniFileName) || !File.Exists(iniFileName))
                throw new Exception($"{hmmMessage}\nCould not find necessary game files for launching Dolphin.");

            if (!string.IsNullOrEmpty(DolphinPath) && File.Exists(DolphinPath))
            {
                ApplyBootLevelToIni(levelName, iniFileName);
                bool closed = await CloseDolphinAsync(DefaultCloseTimeout, cancellationToken).ConfigureAwait(false);
                if (!closed)
                    throw new TimeoutException("Timed out waiting for Dolphin to close.");

                cancellationToken.ThrowIfCancellationRequested();

                var startInfo = new ProcessStartInfo
                {
                    FileName = DolphinPath,
                };
                startInfo.ArgumentList.Add(dolPath);

                using var result = ProcessController.Start(startInfo);
                if (result != null)
                    return;
                throw new Exception($"{hmmMessage}\nError launching Dolphin from path.");
            }

            if (IsAssociated())
            {
                ApplyBootLevelToIni(levelName, iniFileName);
                await ExecuteDolAsync(dolPath, DefaultLaunchTimeout, cancellationToken).ConfigureAwait(false);
                return;
            }
            
            throw new Exception($"{hmmMessage}\nDolphin path not set.\n.dol extension has no file association.");
        }

        private static void ApplyBootLevelToIni(string levelName, string iniFileName)
        {
            string[] ini = File.ReadAllLines(iniFileName);
            for (int i = 0; i < ini.Length; i++)
                if (ini[i].StartsWith("BOOT"))
                {
                    ini[i] = "BOOT=" + levelName;
                    break;
                }
            File.WriteAllLines(iniFileName, ini);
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

        public static async Task ExecuteDolAsync(string dolPath, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            TimeSpan effectiveTimeout = timeout ?? DefaultLaunchTimeout;
            if (effectiveTimeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

            cancellationToken.ThrowIfCancellationRequested();

            using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            bool closed;
            try
            {
                closed = await CloseDolphinAsync(effectiveTimeout, linkedCts.Token).ConfigureAwait(false);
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

            ProcessStartInfo startInfo = new ProcessStartInfo()
            {
                FileName = dolPath,
                UseShellExecute = true,
            };

            using var process = ProcessController.Start(startInfo);
            if (process == null)
                throw new InvalidOperationException("Error launching Dolphin via .dol file association.");
        }

        public static bool CloseDolphin() => CloseDolphin(DefaultCloseTimeout);

        public static bool CloseDolphin(TimeSpan timeout)
        {
            if (timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

            var processes = ProcessController.GetProcessesByName("Dolphin");
            var deadline = DateTime.UtcNow + timeout;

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

                        int remainingMs = (int)Math.Ceiling((deadline - DateTime.UtcNow).TotalMilliseconds);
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

        public static async Task<bool> CloseDolphinAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            TimeSpan effectiveTimeout = timeout ?? DefaultCloseTimeout;
            if (effectiveTimeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

            cancellationToken.ThrowIfCancellationRequested();

            using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            var processes = ProcessController.GetProcessesByName("Dolphin");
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

        private const int WM_COPYDATA = 0x004A;

        [StructLayout(LayoutKind.Sequential)]
        private struct COPYDATASTRUCT
        {
            public IntPtr dwData;
            public int cbData;
            public IntPtr lpData;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, ref COPYDATASTRUCT lParam);

        public static bool SendMessageToHeavyModManager(string message)
        {
            IntPtr window = FindWindow(null, "Heavy Mod Manager");

            if (window == IntPtr.Zero)
                return false;

            IntPtr textPtr = Marshal.StringToHGlobalUni(message);

            try
            {
                var data = new COPYDATASTRUCT
                {
                    dwData = IntPtr.Zero,
                    cbData = (message.Length + 1) * sizeof(char),
                    lpData = textPtr
                };

                return SendMessage(window, WM_COPYDATA, IntPtr.Zero, ref data) != IntPtr.Zero;
            }
            finally
            {
                Marshal.FreeHGlobal(textPtr);
            }
        }

        public static string DolphinPath { get; set; }
    }
}
