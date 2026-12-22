using System.Windows.Forms;

namespace IndustrialPark;

internal static class LiveFormGuard
{
    internal static bool IsLiveState(bool hasInstance, bool isDisposed, bool disposing) =>
        hasInstance && !isDisposed && !disposing;

    internal static bool IsLive(Control control) =>
        control != null && IsLiveState(true, control.IsDisposed, control.Disposing);

    internal static bool IsHandleReadyState(bool hasInstance, bool isDisposed, bool disposing, bool isHandleCreated) =>
        IsLiveState(hasInstance, isDisposed, disposing) && isHandleCreated;

    internal static bool IsHandleReady(Control control) =>
        control != null && IsHandleReadyState(true, control.IsDisposed, control.Disposing, control.IsHandleCreated);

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
