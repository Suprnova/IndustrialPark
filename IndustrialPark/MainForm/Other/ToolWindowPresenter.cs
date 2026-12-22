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

        TForm instance = LiveFormGuard.IsLive(current)
            ? current
            : factory();

        ShowOrActivateExisting(instance, owner, restoreIfMinimized);
        return instance;
    }

    internal static IWin32Window ResolveShowOwner(
        IWin32Window targetWindow,
        IWin32Window owner,
        Func<IWin32Window, IWin32Window> ownerResolver = null)
    {
        IWin32Window resolved = ownerResolver != null
            ? ownerResolver(owner)
            : ModalOwnerResolver.Resolve(owner);

        return ReferenceEquals(resolved, targetWindow) ? null : resolved;
    }

    internal static bool ShowOrActivateExisting(
        Form instance,
        IWin32Window owner,
        bool restoreIfMinimized = true)
    {
        if (!LiveFormGuard.IsLive(instance))
            return false;

        if (restoreIfMinimized && instance.WindowState == FormWindowState.Minimized)
            instance.WindowState = FormWindowState.Normal;

        if (!instance.Visible)
        {
            IWin32Window resolvedOwner = ResolveShowOwner(instance, owner);
            if (resolvedOwner != null)
                instance.Show(resolvedOwner);
            else
                instance.Show();
        }

        instance.Activate();
        return true;
    }
}
