using System;
using System.Windows.Forms;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.AssetEditors;

public abstract partial class InternalEditor
{
    public event EventHandler FormDropped;
    private bool isInDockingZone;

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        MainForm mainForm = this.Owner as MainForm;
        InternalEditorDockingHelper.ProcessDockingWindowMessage(
            m.Msg,
            IsDocked,
            LiveFormGuard.IsLive(mainForm),
            ref isInDockingZone,
            () => mainForm.IsPointerInDockingZone(),
            () => FormDropped?.Invoke(this, EventArgs.Empty));
    }
}
