using System;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Other;

internal static class LiveFormGuard
{
    internal static bool IsLiveState(bool hasInstance, bool isDisposed, bool disposing) =>
        hasInstance && !isDisposed && !disposing;

    internal static bool IsLive(Control control) =>
        control != null && IsLiveState(true, control.IsDisposed, control.Disposing);

    internal static bool IsHandleReadyState(bool hasInstance, bool isDisposed, bool disposing, bool isHandleCreated) =>
        IsLiveState(hasInstance, isDisposed, disposing) && isHandleCreated;

    internal static bool IsHandleReady(Control control)
    {
        if (!IsLive(control))
            return false;

        try
        {
            return IsHandleReadyState(true, false, false, control.IsHandleCreated);
        }
        catch (NullReferenceException)
        {
            // Uninitialized Control stubs (e.g., RuntimeHelpers.GetUninitializedObject)
            // lack an internal window wrapper in WinForms, causing IsHandleCreated to throw NRE.
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    internal static bool TryGetLive<TControl>(TControl control, out TControl liveControl)
        where TControl : Control
    {
        if (IsLive(control))
        {
            liveControl = control;
            return true;
        }

        liveControl = null;
        return false;
    }

    internal static bool TryGetLiveMainForm(out MainForm mainForm) =>
        TryGetLive(Program.MainForm, out mainForm);
}
