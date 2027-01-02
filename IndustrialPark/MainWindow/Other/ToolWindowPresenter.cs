using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Reusable presenter for restoring, showing, and activating singleton and owned tool windows.
/// </summary>
internal static class ToolWindowPresenter
{
    private static TWindow PresentCreatedWithRollback<TWindow>(
        TWindow created,
        Func<TWindow, bool> presentNew)
        where TWindow : class
    {
        if (created == null)
            return null;

        bool presented = false;
        try
        {
            presented = presentNew(created);
        }
        finally
        {
            if (!presented && created is IDisposable disposable)
                disposable.Dispose();
        }

        return presented ? created : null;
    }

    internal static TWindow ShowOrActivateSingleton<TWindow>(
        TWindow current,
        Func<TWindow, bool> isWindowLive,
        Func<TWindow> factory,
        Func<TWindow, bool> present)
        where TWindow : class
    {
        ArgumentNullException.ThrowIfNull(isWindowLive);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(present);

        if (current != null && isWindowLive(current))
            return present(current) && isWindowLive(current) ? current : null;

        return PresentCreatedWithRollback(
            factory(),
            created => present(created) && isWindowLive(created));
    }

    internal static TForm ShowOrActivateSingleton<TForm>(
        TForm current,
        Func<TForm> factory,
        IWin32Window owner,
        bool restoreIfMinimized = true)
        where TForm : Form
    {
        ArgumentNullException.ThrowIfNull(factory);

        return ShowOrActivateSingleton(
            current,
            isWindowLive: LiveFormGuard.IsLive,
            factory: factory,
            present: instance => ShowOrActivateExisting(instance, owner, restoreIfMinimized));
    }

    internal static TWindow TryLaunchOwned<TWindow>(
        bool isOwnerLive,
        Func<TWindow> factory,
        Func<TWindow, bool> presentNew)
        where TWindow : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(presentNew);

        if (!isOwnerLive)
            return null;

        return PresentCreatedWithRollback(factory(), presentNew);
    }

    internal static TForm TryShowNewOwned<TForm>(
        Control owner,
        Func<TForm> factory,
        bool restoreIfMinimized = true)
        where TForm : Form
    {
        ArgumentNullException.ThrowIfNull(factory);

        return TryLaunchOwned(
            isOwnerLive: LiveFormGuard.IsLive(owner),
            factory: factory,
            presentNew: created => ShowOrActivateExisting(created, owner, restoreIfMinimized));
    }

    internal static TWindow TryShowOrActivateExistingOrNew<TWindow>(
        bool isOwnerLive,
        Func<IEnumerable<TWindow>> getExistingWindows,
        Func<TWindow, bool> isWindowLive,
        Func<TWindow, bool> presentExisting,
        Func<TWindow> factory,
        Func<TWindow, bool> presentNew)
        where TWindow : class
    {
        ArgumentNullException.ThrowIfNull(getExistingWindows);
        ArgumentNullException.ThrowIfNull(isWindowLive);
        ArgumentNullException.ThrowIfNull(presentExisting);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(presentNew);

        if (!isOwnerLive)
            return null;

        IEnumerable<TWindow> existingWindows = getExistingWindows();
        if (existingWindows != null)
        {
            foreach (TWindow existing in existingWindows)
            {
                if (existing != null && isWindowLive(existing) && presentExisting(existing))
                    return existing;
            }
        }

        return PresentCreatedWithRollback(factory(), presentNew);
    }

    internal static TForm TryShowOrActivateOwned<TForm>(
        Form owner,
        Func<TForm> factory,
        bool restoreIfMinimized = true)
        where TForm : Form
    {
        ArgumentNullException.ThrowIfNull(factory);

        return TryShowOrActivateExistingOrNew(
            isOwnerLive: LiveFormGuard.IsLive(owner),
            getExistingWindows: () => owner.OwnedForms.OfType<TForm>(),
            isWindowLive: LiveFormGuard.IsLive,
            presentExisting: existing => ShowOrActivateExisting(existing, owner, restoreIfMinimized),
            factory: factory,
            presentNew: created => ShowOrActivateExisting(created, owner, restoreIfMinimized));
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

    internal static bool PresentExistingWindow<TWindow>(
        TWindow instance,
        bool isLive,
        bool restoreIfMinimized,
        Func<TWindow, bool> isMinimized,
        Action<TWindow> restoreNormal,
        Func<TWindow, bool> isVisible,
        Action<TWindow> showWindow,
        Action<TWindow> activateWindow)
        where TWindow : class
    {
        ArgumentNullException.ThrowIfNull(isMinimized);
        ArgumentNullException.ThrowIfNull(restoreNormal);
        ArgumentNullException.ThrowIfNull(isVisible);
        ArgumentNullException.ThrowIfNull(showWindow);
        ArgumentNullException.ThrowIfNull(activateWindow);

        if (instance == null || !isLive)
            return false;

        if (restoreIfMinimized && isMinimized(instance))
            restoreNormal(instance);

        if (!isVisible(instance))
            showWindow(instance);

        activateWindow(instance);
        return true;
    }

    internal static bool ShowOrActivateExisting(
        Form instance,
        IWin32Window owner,
        bool restoreIfMinimized = true) =>
        PresentExistingWindow(
            instance,
            isLive: LiveFormGuard.IsLive(instance),
            restoreIfMinimized,
            isMinimized: f => f.WindowState == FormWindowState.Minimized,
            restoreNormal: f => f.WindowState = FormWindowState.Normal,
            isVisible: f => f.Visible,
            showWindow: f =>
            {
                IWin32Window resolvedOwner = ResolveShowOwner(f, owner);
                if (resolvedOwner != null)
                    f.Show(resolvedOwner);
                else
                    f.Show();
            },
            activateWindow: f => f.Activate());
}
