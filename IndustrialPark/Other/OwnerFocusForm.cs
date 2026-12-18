using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace IndustrialPark;

public class OwnerFocusForm : Form
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    protected virtual bool HideOnUserClose => false;

    internal static bool ShouldHideOnClose(CloseReason closeReason, bool hideOnUserClose) =>
        hideOnUserClose && closeReason == CloseReason.UserClosing;

    protected virtual void OnHidingOnClose()
    {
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
