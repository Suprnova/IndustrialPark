using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors.Other;

internal static class ShellAndClipboardHelper
{
    internal static bool TryOpenFileWithShell(
        string filePath,
        out string errorMessage,
        Func<ProcessStartInfo, IDisposable> processLauncher = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            errorMessage = "File path is empty.";
            return false;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = filePath,
            UseShellExecute = true
        };

        Func<ProcessStartInfo, IDisposable> launcher = processLauncher ?? (static info => Process.Start(info));

        try
        {
            using IDisposable process = launcher(startInfo);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    internal static bool TrySetClipboardText(
        string text,
        out string errorMessage,
        Action<string> clipboardSetter = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            errorMessage = "Clipboard text is empty.";
            return false;
        }

        Action<string> setter = clipboardSetter ?? Clipboard.SetText;

        try
        {
            setter(text);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }
}
