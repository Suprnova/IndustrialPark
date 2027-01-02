using IndustrialPark.Gizmos;
using System;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private void toolStripStatusLabel1_Click(object sender, EventArgs e)
    {
        viewConfigToolStripMenuItem.PerformClick();
    }

    private void positionToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.Position);

    private void rotationToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.Rotation);

    private void scaleToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.Scale);

    private void positionLocalToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.PositionLocal);

    private void noneToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.None);

    private void contextUndoToolStripMenuItem_Click(object sender, EventArgs e) => Program.UndoBuffer.Undo();

    private void contextRedoToolStripMenuItem_Click(object sender, EventArgs e) => Program.UndoBuffer.Redo();

    private void hideToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.HideSelectedAssets);

    private void copyToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.Copy);

    private void pasteToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.Paste);

    private void contextEditToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.OpenInternalEditors);

    private void removeToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.Delete);
}
