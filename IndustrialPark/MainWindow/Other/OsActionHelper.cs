using System;
using System.ComponentModel;
using System.IO;
using System.Security;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Helpers for classifying and guarding OS/shell invocation failures.
/// </summary>
internal static class OsActionHelper
{
    internal static bool IsOsInvocationException(Exception ex) =>
        ex is UnauthorizedAccessException
            or SecurityException
            or Win32Exception
            or IOException;

    internal static bool TryRunOsAction(Action action, Action<Exception> onError = null)
    {
        if (action == null)
            return false;

        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (IsOsInvocationException(ex))
        {
            onError?.Invoke(ex);
            return false;
        }
    }
}
