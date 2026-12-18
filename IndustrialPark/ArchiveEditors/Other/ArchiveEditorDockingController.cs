using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public sealed class ArchiveEditorDockingController : IDisposable
{
    private sealed class ControlLayout
    {
        public required Control Parent { get; init; }
        public required int Index { get; init; }
        public required DockStyle Dock { get; init; }
        public required Rectangle Bounds { get; init; }
        public required AnchorStyles Anchor { get; init; }
        public required Padding Margin { get; init; }
    }

    private readonly Dictionary<Control, ControlLayout> originalLayouts = new();
    private readonly TableLayoutPanel assetListContainer = new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        RowCount = 3,
        Margin = Padding.Empty,
        Padding = Padding.Empty
    };

    public bool IsDocked { get; private set; }

    public TableLayoutPanel Container => assetListContainer;

    public bool DockControls(Panel destination, Control assetTypesControl, Control findAssetControl, Control assetListControl)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(assetTypesControl);
        ArgumentNullException.ThrowIfNull(findAssetControl);
        ArgumentNullException.ThrowIfNull(assetListControl);

        if (IsDocked)
            return false;

        Control[] controls = [assetTypesControl, findAssetControl, assetListControl];

        originalLayouts.Clear();
        foreach (Control control in controls)
        {
            originalLayouts[control] = new ControlLayout
            {
                Parent = control.Parent,
                Index = control.Parent?.Controls.GetChildIndex(control) ?? 0,
                Dock = control.Dock,
                Bounds = control.Bounds,
                Anchor = control.Anchor,
                Margin = control.Margin
            };
        }

        assetListContainer.ColumnStyles.Clear();
        assetListContainer.RowStyles.Clear();
        assetListContainer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        assetListContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        assetListContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        assetListContainer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        foreach (Control control in controls)
            control.Parent?.Controls.Remove(control);

        destination.Controls.Add(assetListContainer);

        assetTypesControl.Dock = DockStyle.Fill;
        findAssetControl.Dock = DockStyle.Fill;
        assetListControl.Dock = DockStyle.Fill;

        assetTypesControl.Margin = new Padding(0);
        findAssetControl.Margin = new Padding(0);
        assetListControl.Margin = new Padding(0);

        assetListContainer.Controls.Add(assetTypesControl, 0, 0);
        assetListContainer.Controls.Add(findAssetControl, 0, 1);
        assetListContainer.Controls.Add(assetListControl, 0, 2);

        IsDocked = true;
        return true;
    }

    public bool UndockControls(Control origin, Control assetTypesControl, Control findAssetControl, Control assetListControl)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(assetTypesControl);
        ArgumentNullException.ThrowIfNull(findAssetControl);
        ArgumentNullException.ThrowIfNull(assetListControl);

        if (!IsDocked)
            return false;

        Control[] controls = [assetTypesControl, findAssetControl, assetListControl];

        foreach (Control control in controls)
            assetListContainer.Controls.Remove(control);

        origin.Controls.Remove(assetListContainer);

        foreach (Control control in controls)
        {
            ControlLayout layout = originalLayouts[control];
            layout.Parent?.Controls.Add(control);
            control.Dock = layout.Dock;
            control.Anchor = layout.Anchor;
            control.Margin = layout.Margin;
            control.Bounds = layout.Bounds;
        }

        foreach (Control control in controls.OrderBy(c => originalLayouts[c].Index))
        {
            ControlLayout layout = originalLayouts[control];
            layout.Parent?.Controls.SetChildIndex(control, layout.Index);
        }

        originalLayouts.Clear();
        IsDocked = false;
        return true;
    }

    private bool disposed;

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        if (!assetListContainer.IsDisposed)
            assetListContainer.Dispose();
    }
}
