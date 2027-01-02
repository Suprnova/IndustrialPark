using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.ArchiveEditors.Other;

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

    public bool IsContainerEnabled { get; private set; } = true;

    public TableLayoutPanel Container => assetListContainer;

    internal int OriginalLayoutCount => originalLayouts.Count;

    internal static bool CanDockControls(
        bool controllerDisposed,
        bool isDocked,
        bool containerLive,
        bool destinationLive,
        bool allChildrenLive) =>
        !controllerDisposed && !isDocked && containerLive && destinationLive && allChildrenLive;

    internal static bool CanDetachChildFromContainer(bool containerLive, bool childLive) =>
        containerLive && childLive;

    internal static bool CanDetachContainerFromOrigin(bool originLive, bool containerLive) =>
        originLive && containerLive;

    internal static bool CanRestoreChildToSavedParent(bool childLive, bool savedParentLive) =>
        childLive && savedParentLive;

    internal static bool ResolveAndApplyEnabledState(
        bool currentEnabled,
        bool? requestedEnabled,
        bool isContainerDisposed,
        Action<bool> setContainerEnabled)
    {
        bool effectiveEnabled = requestedEnabled ?? currentEnabled;
        if (!isContainerDisposed)
            setContainerEnabled?.Invoke(effectiveEnabled);
        return effectiveEnabled;
    }

    public void SetEnabled(bool enabled)
    {
        IsContainerEnabled = ResolveAndApplyEnabledState(
            IsContainerEnabled,
            enabled,
            disposed || !LiveFormGuard.IsLive(assetListContainer),
            value => assetListContainer.Enabled = value);
    }

    public bool DockControls(
        Panel destination,
        Control assetTypesControl,
        Control findAssetControl,
        Control assetListControl,
        bool? isEnabled = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(assetTypesControl);
        ArgumentNullException.ThrowIfNull(findAssetControl);
        ArgumentNullException.ThrowIfNull(assetListControl);

        bool containerLive = !disposed && LiveFormGuard.IsLive(assetListContainer);
        IsContainerEnabled = ResolveAndApplyEnabledState(
            IsContainerEnabled,
            isEnabled,
            !containerLive,
            value => assetListContainer.Enabled = value);

        bool allChildrenLive =
            LiveFormGuard.IsLive(assetTypesControl) &&
            LiveFormGuard.IsLive(findAssetControl) &&
            LiveFormGuard.IsLive(assetListControl);

        if (!CanDockControls(
            controllerDisposed: disposed,
            isDocked: IsDocked,
            containerLive: containerLive,
            destinationLive: LiveFormGuard.IsLive(destination),
            allChildrenLive: allChildrenLive))
        {
            return false;
        }

        Control[] controls = [assetTypesControl, findAssetControl, assetListControl];

        originalLayouts.Clear();
        foreach (Control control in controls)
        {
            Control parent = LiveFormGuard.IsLive(control.Parent) ? control.Parent : null;
            originalLayouts[control] = new ControlLayout
            {
                Parent = parent,
                Index = parent != null ? parent.Controls.GetChildIndex(control) : 0,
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
        {
            if (LiveFormGuard.IsLive(control.Parent))
                control.Parent.Controls.Remove(control);
        }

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

    public bool UndockControls(
        Control origin,
        Control assetTypesControl,
        Control findAssetControl,
        Control assetListControl,
        bool? isEnabled = null)
    {
        bool containerLive = !disposed && LiveFormGuard.IsLive(assetListContainer);
        IsContainerEnabled = ResolveAndApplyEnabledState(
            IsContainerEnabled,
            isEnabled,
            !containerLive,
            value => assetListContainer.Enabled = value);

        if (!IsDocked)
            return false;

        Control[] controls = [assetTypesControl, findAssetControl, assetListControl];

        try
        {
            foreach (Control control in controls)
            {
                if (CanDetachChildFromContainer(containerLive, LiveFormGuard.IsLive(control)))
                    assetListContainer.Controls.Remove(control);
            }

            if (CanDetachContainerFromOrigin(LiveFormGuard.IsLive(origin), containerLive))
                origin.Controls.Remove(assetListContainer);

            foreach (Control control in controls)
            {
                if (control == null || !LiveFormGuard.IsLive(control))
                    continue;
                if (!originalLayouts.TryGetValue(control, out ControlLayout layout))
                    continue;

                if (CanRestoreChildToSavedParent(childLive: true, LiveFormGuard.IsLive(layout.Parent)))
                    layout.Parent.Controls.Add(control);

                control.Dock = layout.Dock;
                control.Anchor = layout.Anchor;
                control.Margin = layout.Margin;
                control.Bounds = layout.Bounds;
            }

            foreach (Control control in controls
                .Where(c => c != null && originalLayouts.ContainsKey(c))
                .OrderBy(c => originalLayouts[c].Index))
            {
                ControlLayout layout = originalLayouts[control];
                if (CanRestoreChildToSavedParent(LiveFormGuard.IsLive(control), LiveFormGuard.IsLive(layout.Parent)) &&
                    layout.Parent.Controls.Contains(control))
                {
                    layout.Parent.Controls.SetChildIndex(control, layout.Index);
                }
            }
        }
        finally
        {
            originalLayouts.Clear();
            IsDocked = false;
        }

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
