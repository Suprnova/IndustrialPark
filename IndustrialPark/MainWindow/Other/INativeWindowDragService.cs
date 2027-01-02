using System;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Abstracts native Win32 mouse capture release and title-bar window dragging for undocked editor windows.
/// </summary>
internal interface INativeWindowDragService
{
    void ReleaseCapture();
    void BeginTitleBarDrag(IntPtr windowHandle);
}
