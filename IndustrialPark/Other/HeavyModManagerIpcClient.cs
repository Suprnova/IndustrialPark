using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Other
{
    internal enum HeavyModManagerIpcStatus
    {
        NotRunning,
        Delivered,
        Rejected,
        TimedOut,
        Failed,
    }

    internal interface IHeavyModManagerIpc
    {
        HeavyModManagerIpcStatus SendMessage(string message, TimeSpan timeout);
    }

    internal static class HeavyModManagerIpcClient
    {
        private const uint WM_COPYDATA = 0x004A;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        internal const int ERROR_TIMEOUT = 1460;

        [StructLayout(LayoutKind.Sequential)]
        private struct COPYDATASTRUCT
        {
            public IntPtr dwData;
            public int cbData;
            public IntPtr lpData;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint Msg,
            IntPtr wParam,
            ref COPYDATASTRUCT lParam,
            uint fuFlags,
            uint uTimeout,
            out IntPtr lpdwResult);

        private sealed class DefaultHeavyModManagerIpc : IHeavyModManagerIpc
        {
            public static readonly DefaultHeavyModManagerIpc Instance = new();

            public HeavyModManagerIpcStatus SendMessage(string message, TimeSpan timeout)
            {
                ArgumentNullException.ThrowIfNull(message);
                uint timeoutMs = ToWin32TimeoutMilliseconds(timeout);

                IntPtr window = FindWindow(null, "Heavy Mod Manager");
                if (window == IntPtr.Zero)
                    return HeavyModManagerIpcStatus.NotRunning;

                IntPtr textPtr = Marshal.StringToHGlobalUni(message);

                try
                {
                    var data = new COPYDATASTRUCT
                    {
                        dwData = IntPtr.Zero,
                        cbData = (message.Length + 1) * sizeof(char),
                        lpData = textPtr
                    };

                    IntPtr sendResult = SendMessageTimeout(
                        window,
                        WM_COPYDATA,
                        IntPtr.Zero,
                        ref data,
                        SMTO_ABORTIFHUNG,
                        timeoutMs,
                        out IntPtr messageResult);

                    int lastError = sendResult == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
                    return InterpretSendMessageTimeoutResult(sendResult, messageResult, lastError);
                }
                finally
                {
                    Marshal.FreeHGlobal(textPtr);
                }
            }
        }

        internal static IHeavyModManagerIpc DefaultIpc => DefaultHeavyModManagerIpc.Instance;
        internal static IHeavyModManagerIpc HeavyModManagerIpc { get; set; } = DefaultHeavyModManagerIpc.Instance;

        internal static string FormatGame(GameVersion? game) => game switch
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

        internal static string FormatPlatform(Platform? platform) => platform switch
        {
            Platform.PlayStation2 => "PS2",
            Platform.GameCube => "GameCube",
            Platform.Xbox => "Xbox",
            null => "Unknown",
            _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unsupported platform for Heavy Mod Manager IPC."),
        };

        internal static string BuildRunCommand(GameVersion? game, Platform? platform, string levelName, string modId) =>
            $"run {FormatGame(game)} {FormatPlatform(platform)} {levelName} {modId}";

        internal static uint ToWin32TimeoutMilliseconds(TimeSpan timeout)
        {
            if (timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

            double totalMs = Math.Ceiling(timeout.TotalMilliseconds);
            if (totalMs >= uint.MaxValue)
                return uint.MaxValue;

            return (uint)Math.Max(1, totalMs);
        }

        internal static HeavyModManagerIpcStatus InterpretSendMessageTimeoutResult(
            IntPtr sendResult,
            IntPtr messageResult,
            int lastWin32Error)
        {
            if (sendResult == IntPtr.Zero)
                return lastWin32Error == ERROR_TIMEOUT
                    ? HeavyModManagerIpcStatus.TimedOut
                    : HeavyModManagerIpcStatus.Failed;

            return messageResult != IntPtr.Zero
                ? HeavyModManagerIpcStatus.Delivered
                : HeavyModManagerIpcStatus.Rejected;
        }

        internal static bool SendMessage(string message) =>
            SendMessage(message, RemoteControl.DefaultIpcTimeout) == HeavyModManagerIpcStatus.Delivered;

        internal static HeavyModManagerIpcStatus SendMessage(string message, TimeSpan timeout)
        {
            ArgumentNullException.ThrowIfNull(message);
            if (timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

            return (HeavyModManagerIpc ?? DefaultHeavyModManagerIpc.Instance).SendMessage(message, timeout);
        }

        internal static Task<HeavyModManagerIpcStatus> SendMessageAsync(
            string message,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) =>
            SendMessageAsync(
                message,
                HeavyModManagerIpc,
                timeout ?? RemoteControl.DefaultIpcTimeout,
                cancellationToken);

        internal static async Task<HeavyModManagerIpcStatus> SendMessageAsync(
            string message,
            IHeavyModManagerIpc heavyModManagerIpc,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(message);
            if (timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

            cancellationToken.ThrowIfCancellationRequested();

            var effectiveIpc = heavyModManagerIpc ?? DefaultHeavyModManagerIpc.Instance;
            var ipcTask = Task.Run(() => effectiveIpc.SendMessage(message, timeout), cancellationToken);
            if (!cancellationToken.CanBeCanceled)
                return await ipcTask.ConfigureAwait(false);

            try
            {
                return await ipcTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _ = ipcTask.ContinueWith(
                    static t => _ = t.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                throw;
            }
        }
    }
}
