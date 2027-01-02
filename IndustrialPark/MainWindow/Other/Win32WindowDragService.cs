using System;
using System.Runtime.InteropServices;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Win32 implementation of <see cref="INativeWindowDragService"/> backed by user32.dll P/Invoke.
/// </summary>
internal sealed class Win32WindowDragService : INativeWindowDragService
{
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    public static Win32WindowDragService Instance { get; } = new();

    private Win32WindowDragService()
    {
    }

    [DllImport("user32.dll", EntryPoint = "ReleaseCapture")]
    private static extern bool ReleaseCaptureNative();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public void ReleaseCapture() => ReleaseCaptureNative();

    public void BeginTitleBarDrag(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero)
            return;

        ReleaseCaptureNative();
        SendMessage(windowHandle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }
}
