using System;
using System.Windows.Forms;

namespace IndustrialPark;

/// <summary>
/// Reusable presenter for restoring, showing, and activating singleton and owned tool windows.
/// </summary>
internal static class ToolWindowPresenter
{
    internal static TForm ShowOrActivateSingleton<TForm>(
        TForm current,
        Func<TForm> factory,
        IWin32Window owner,
        bool restoreIfMinimized = true)
        where TForm : Form
    {
        ArgumentNullException.ThrowIfNull(factory);

        TForm instance = current == null || current.IsDisposed || current.Disposing
            ? factory()
            : current;

        ShowOrActivateExisting(instance, owner, restoreIfMinimized);
        return instance;
    }

    internal static bool ShowOrActivateExisting(
        Form instance,
        IWin32Window owner,
        bool restoreIfMinimized = true)
    {
        if (instance == null || instance.IsDisposed || instance.Disposing)
            return false;

        if (restoreIfMinimized && instance.WindowState == FormWindowState.Minimized)
            instance.WindowState = FormWindowState.Normal;

        if (!instance.Visible)
            instance.Show(owner);

        instance.Activate();
        return true;
    }
}
