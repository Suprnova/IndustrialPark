using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

internal static class ArchiveEditorAsyncGuard
{
    internal static bool CanContinue(
        bool isDisposed,
        bool disposing,
        bool isClosing,
        bool requireArchive = false,
        object archive = null,
        object expectedArchive = null)
    {
        if (isDisposed || disposing || isClosing)
            return false;

        if (expectedArchive != null)
            return ReferenceEquals(archive, expectedArchive);

        return !requireArchive || archive != null;
    }

    internal static bool TryPromptWithArchiveGuard<TArchive, TResult>(
        Func<bool> isBusy,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<bool> isClosing,
        Func<TArchive> getCurrentArchive,
        Func<TArchive, (bool Confirmed, TResult Value)> showDialog,
        out TArchive targetArchive,
        out TResult dialogResult)
        where TArchive : class
    {
        targetArchive = null;
        dialogResult = default;

        if (isBusy?.Invoke() == true)
            return false;

        TArchive capturedArchive = getCurrentArchive != null ? getCurrentArchive() : null;
        if (!CanContinue(
                isDisposed?.Invoke() ?? false,
                isDisposing?.Invoke() ?? false,
                isClosing?.Invoke() ?? false,
                requireArchive: true,
                archive: capturedArchive))
        {
            return false;
        }

        if (showDialog == null)
            return false;

        var (confirmed, value) = showDialog(capturedArchive);
        if (!confirmed)
            return false;

        TArchive currentArchive = getCurrentArchive != null ? getCurrentArchive() : null;
        if (!CanContinue(
                isDisposed?.Invoke() ?? false,
                isDisposing?.Invoke() ?? false,
                isClosing?.Invoke() ?? false,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: capturedArchive))
        {
            return false;
        }

        targetArchive = capturedArchive;
        dialogResult = value;
        return true;
    }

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
