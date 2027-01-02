using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.Other;

public class OwnerFocusForm : Form
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr window, IntPtr area, IntPtr region, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, in int value, int size);

    private const uint RDW_INVALIDATE = 0x1;
    private const uint RDW_ALLCHILDREN = 0x80;
    private const uint RDW_UPDATENOW = 0x100;
    private const int DWMWA_CLOAK = 13;

    protected virtual bool HideOnUserClose => false;

    internal static bool ShouldHideOnClose(CloseReason closeReason, bool hideOnUserClose) =>
        hideOnUserClose && closeReason == CloseReason.UserClosing;

    protected virtual void OnHidingOnClose()
    {
    }

    /// <summary>
    /// Shows the form only once everything in it is drawn, so that it doesn't appear blank while the
    /// application is busy.
    /// </summary>
    /// <param name="owner">The window that owns the form.</param>
    public void ShowDrawn(IWin32Window owner)
    {
        if (!LiveFormGuard.IsLive(this))
            return;

        IWin32Window effectiveOwner = owner is Control ownerControl && !LiveFormGuard.IsLive(ownerControl)
            ? null
            : owner;

        bool cloaked = SetCloaked(true);
        try
        {
            if (!LiveFormGuard.IsLive(this))
                return;

            Show(effectiveOwner);
            if (LiveFormGuard.IsHandleReady(this))
                RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_UPDATENOW);
        }
        finally
        {
            if (cloaked && LiveFormGuard.IsHandleReady(this))
                SetCloaked(false);
        }
    }

    private bool SetCloaked(bool cloaked)
    {
        if (cloaked ? !LiveFormGuard.IsLive(this) : !LiveFormGuard.IsHandleReady(this))
            return false;

        DwmSetWindowAttribute(Handle, DWMWA_CLOAK, cloaked ? 1 : 0, sizeof(int));
        return true;
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!value && Visible)
            ActivateOwnerIfForeground();

        base.SetVisibleCore(value);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (ShouldHideOnClose(e.CloseReason, HideOnUserClose))
        {
            e.Cancel = true;
            OnHidingOnClose();
            Hide();
        }

        base.OnFormClosing(e);
        if (!e.Cancel && e.CloseReason == CloseReason.UserClosing)
            ActivateOwnerIfForeground();
    }

    private void ActivateOwnerIfForeground()
    {
        Form owner = Owner;
        if (TopLevel && IsHandleCreated && GetForegroundWindow() == Handle &&
            owner != null && owner.Visible && owner.Enabled && !owner.IsDisposed &&
            !owner.Disposing && owner.WindowState != FormWindowState.Minimized)
            owner.Activate();
    }
}
