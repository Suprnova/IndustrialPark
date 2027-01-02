using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace IndustrialPark.AssetEditors;

internal sealed class MissingReferenceBoundsTracker
{
    private static readonly Comparison<Rectangle> BoundsComparison = static (a, b) =>
        a.Top != b.Top ? a.Top.CompareTo(b.Top) :
        a.Left != b.Left ? a.Left.CompareTo(b.Left) :
        a.Bottom != b.Bottom ? a.Bottom.CompareTo(b.Bottom) :
        a.Right.CompareTo(b.Right);

    private List<Rectangle> bounds = [];
    private List<Rectangle> scratch = [];

    public int Count => bounds.Count;
    public IReadOnlyList<Rectangle> Bounds => bounds;

    public bool Clear()
    {
        if (bounds.Count == 0)
            return false;
        bounds.Clear();
        return true;
    }

    public bool ReplaceIntersecting(Rectangle clipRect, IReadOnlyList<Rectangle> replacementBounds)
    {
        if (clipRect.IsEmpty)
            return false;

        scratch.Clear();
        for (int i = 0; i < bounds.Count; i++)
        {
            if (!bounds[i].IntersectsWith(clipRect))
                scratch.Add(bounds[i]);
        }

        if (replacementBounds != null)
        {
            for (int i = 0; i < replacementBounds.Count; i++)
            {
                Rectangle candidate = replacementBounds[i];
                if (!candidate.IsEmpty && candidate.IntersectsWith(clipRect))
                    scratch.Add(candidate);
            }
        }

        scratch.Sort(BoundsComparison);
        if (bounds.Count == scratch.Count
            && CollectionsMarshal.AsSpan(bounds).SequenceEqual(CollectionsMarshal.AsSpan(scratch)))
            return false;

        (bounds, scratch) = (scratch, bounds);
        return true;
    }

    public bool Contains(Point location)
    {
        for (int i = 0; i < bounds.Count; i++)
        {
            if (bounds[i].Contains(location))
                return true;
        }
        return false;
    }

    public static bool ShouldUpdateToolTip(Point? mouseLocation, bool boundsChanged) =>
        mouseLocation.HasValue && boundsChanged;
}

internal sealed class ReferenceGridWindow : NativeWindow, IDisposable
{
    private const int WmPaint = 0x000F;
    private const int WmPrintClient = 0x0318;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUpdateRect(IntPtr hWnd, out RECT lpRect, [MarshalAs(UnmanagedType.Bool)] bool bErase);

    private readonly AssetReferencePropertyGrid owner;
    private readonly Control view;
    private readonly Func<int> getLabelWidth;
    private readonly ToolTip referenceToolTip = new();
    private readonly AssetReferenceGridWindowLifecycleCoordinator lifecycleCoordinator;
    private readonly MissingReferenceBoundsTracker missingBoundsTracker = new();
    private readonly List<Rectangle> paintedMissingBounds = [];
    private readonly List<GridItem> visibleItems = [];
    private readonly PropertyGridRowBoundsCache<AccessibleObject> rowBoundsCache;
    private AccessibleObject currentAccessible;
    private GridItem cachedRoot;
    private int cachedAccessibleChildCount = -1;
    private bool visibleItemsDirty = true;
    private Point? mouseLocation;
    private TextBox editControl;
    private SolidBrush missingBrush;
    private Color missingBrushColor;
    private Font boldFont;
    private Font boldFontSource;

    internal ReferenceGridWindow(AssetReferencePropertyGrid owner, Control view)
    {
        this.owner = owner;
        this.view = view;
        rowBoundsCache = new PropertyGridRowBoundsCache<AccessibleObject>(FetchAccessibleRow);
        // WinForms has no per-row paint event. Only the splitter geometry requires its internal grid view.
        PropertyInfo labelWidthProperty = view.GetType().GetProperty("LabelWidth", BindingFlags.Instance | BindingFlags.Public)
            ?? throw new MissingMemberException(view.GetType().FullName, "LabelWidth");
        MethodInfo labelWidthGetter = labelWidthProperty.GetGetMethod()
            ?? throw new MissingMemberException(view.GetType().FullName, "LabelWidth");
        getLabelWidth = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), view, labelWidthGetter);
        lifecycleCoordinator = new AssetReferenceGridWindowLifecycleCoordinator(
            isOwnerAlive: () => !owner.IsDisposed && !owner.Disposing,
            isViewAlive: () => !view.IsDisposed && !view.Disposing && view.IsHandleCreated,
            getViewHandle: () => view.IsHandleCreated ? view.Handle : IntPtr.Zero,
            assignHandle: AssignHandle,
            releaseHandle: ReleaseHandle,
            unsubscribeEvents: UnsubscribeViewEvents,
            disposeResources: DisposeOwnedResources);

        view.HandleCreated += ViewHandleCreated;
        view.HandleDestroyed += ViewHandleDestroyed;
        view.MouseMove += ViewMouseMove;
        view.MouseLeave += ViewMouseLeave;

        if (!view.IsDisposed && !view.Disposing)
        {
            if (!view.IsHandleCreated)
                _ = view.Handle;
            lifecycleCoordinator.OnViewHandleCreated();
        }
    }

    internal bool IsDisposed => lifecycleCoordinator.IsDisposed;

    public void Dispose() => lifecycleCoordinator.Dispose();

    private void ViewHandleCreated(object sender, EventArgs e)
    {
        visibleItemsDirty = true;
        lifecycleCoordinator.OnViewHandleCreated();
    }

    private void ViewHandleDestroyed(object sender, EventArgs e)
    {
        editControl = null;
        currentAccessible = null;
        visibleItemsDirty = true;
        lifecycleCoordinator.OnViewHandleDestroyed();
    }

    private void UnsubscribeViewEvents()
    {
        view.HandleCreated -= ViewHandleCreated;
        view.HandleDestroyed -= ViewHandleDestroyed;
        view.MouseMove -= ViewMouseMove;
        view.MouseLeave -= ViewMouseLeave;
    }

    private void DisposeOwnedResources()
    {
        referenceToolTip.Dispose();
        missingBrush?.Dispose();
        missingBrush = null;
        boldFont?.Dispose();
        boldFont = null;
        boldFontSource = null;
        editControl = null;
        currentAccessible = null;
        rowBoundsCache.Clear();
        missingBoundsTracker.Clear();
        paintedMissingBounds.Clear();
        visibleItems.Clear();
        cachedRoot = null;
        cachedAccessibleChildCount = -1;
        visibleItemsDirty = true;
        mouseLocation = null;
    }

    internal void InvalidateVisibleItems() => visibleItemsDirty = true;

    private (AccessibleObject Row, Rectangle Bounds) FetchAccessibleRow(int index)
    {
        AccessibleObject child = currentAccessible?.GetChild(index);
        Rectangle screenBounds = child?.Bounds ?? Rectangle.Empty;
        return (child, screenBounds.IsEmpty ? Rectangle.Empty : view.RectangleToClient(screenBounds));
    }

    private static void CollectVisibleItems(GridItem parent, List<GridItem> items)
    {
        foreach (GridItem item in parent.GridItems)
        {
            items.Add(item);
            if (item.Expanded)
                CollectVisibleItems(item, items);
        }
    }

    private TextBox GetEditControl()
    {
        if (editControl != null && !editControl.IsDisposed && editControl.Parent == view)
            return editControl;

        editControl = null;
        Control.ControlCollection controls = view.Controls;
        for (int i = 0; i < controls.Count; i++)
        {
            if (controls[i] is TextBox textBox && !textBox.IsDisposed)
            {
                editControl = textBox;
                break;
            }
        }
        return editControl;
    }

    private Brush GetBackgroundBrush(AssetReferencePropertyGrid.ReferenceState state)
    {
        if (state == AssetReferencePropertyGrid.ReferenceState.RequiredZero)
            return Brushes.Red;

        Color missingColor = AssetReferenceDisplay.MissingBackColor;
        if (missingBrush == null || missingBrushColor != missingColor)
        {
            missingBrush?.Dispose();
            missingBrush = new SolidBrush(missingColor);
            missingBrushColor = missingColor;
        }
        return missingBrush;
    }

    private Font GetBoldFont()
    {
        Font sourceFont = owner.Font;
        if (sourceFont.Bold)
            return sourceFont;

        if (boldFont == null || !ReferenceEquals(boldFontSource, sourceFont))
        {
            boldFont?.Dispose();
            boldFont = new Font(sourceFont, sourceFont.Style | FontStyle.Bold);
            boldFontSource = sourceFont;
        }
        return boldFont;
    }

    private void ViewMouseMove(object sender, MouseEventArgs e)
    {
        if (!lifecycleCoordinator.CanInteract)
            return;
        mouseLocation = e.Location;
        UpdateToolTip();
    }

    private void ViewMouseLeave(object sender, EventArgs e)
    {
        if (!lifecycleCoordinator.CanInteract)
            return;
        mouseLocation = null;
        UpdateToolTip();
    }

    private void UpdateToolTip()
    {
        if (!lifecycleCoordinator.CanInteract)
            return;
        bool overMissing = mouseLocation is Point location && missingBoundsTracker.Contains(location);
        string text = overMissing ? AssetReferenceDisplay.MissingToolTip : "";
        if (referenceToolTip.GetToolTip(view) != text)
            referenceToolTip.SetToolTip(view, text);
    }

    protected override void WndProc(ref Message m)
    {
        if (!lifecycleCoordinator.CanInteract)
        {
            base.WndProc(ref m);
            return;
        }

        if (m.Msg is 0x0201 or 0x0203 or 0x0100) // WM_LBUTTONDOWN, WM_LBUTTONDBLCLK, WM_KEYDOWN
            visibleItemsDirty = true;

        Rectangle updateRect = Rectangle.Empty;
        bool hasUpdateRect = false;
        if (m.Msg == WmPaint && GetUpdateRect(m.HWnd, out RECT rect, false))
        {
            hasUpdateRect = true;
            updateRect = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }

        base.WndProc(ref m);
        if (!lifecycleCoordinator.CanInteract)
            return;

        if (m.Msg == WmPaint)
        {
            if (!hasUpdateRect)
                return;
            Rectangle paintClip = Rectangle.Intersect(view.ClientRectangle, updateRect);
            if (paintClip.IsEmpty)
                return;
            using Graphics graphics = view.CreateGraphics();
            graphics.SetClip(paintClip);
            PaintReferences(graphics, paintClip);
        }
        else if (m.Msg == WmPrintClient && m.WParam != IntPtr.Zero)
        {
            Rectangle clientRect = view.ClientRectangle;
            if (clientRect.IsEmpty)
                return;
            using Graphics graphics = Graphics.FromHdc(m.WParam);
            PaintReferences(graphics, clientRect);
        }
    }

    private void PaintReferences(Graphics graphics, Rectangle paintClip)
    {
        if (!lifecycleCoordinator.CanInteract)
            return;
        GridItem root = owner.SelectedGridItem;
        if (root == null)
        {
            cachedRoot = null;
            cachedAccessibleChildCount = -1;
            visibleItemsDirty = true;
            bool cleared = missingBoundsTracker.Clear();
            if (MissingReferenceBoundsTracker.ShouldUpdateToolTip(mouseLocation, cleared))
                UpdateToolTip();
            return;
        }
        while (root.Parent != null)
            root = root.Parent;
        AccessibleObject accessible = view.AccessibilityObject;
        int accessibleChildCount = accessible.GetChildCount();
        if (visibleItemsDirty || !ReferenceEquals(cachedRoot, root) || cachedAccessibleChildCount != accessibleChildCount)
        {
            visibleItems.Clear();
            CollectVisibleItems(root, visibleItems);
            cachedRoot = root;
            cachedAccessibleChildCount = accessibleChildCount;
            visibleItemsDirty = false;
        }
        int valueLeft = getLabelWidth();
        UpdateEditControl(GetEditControl());

        TextFormatFlags format = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        if (owner.RightToLeft == RightToLeft.Yes)
            format |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;

        Rectangle clientRect = view.ClientRectangle;
        paintedMissingBounds.Clear();
        currentAccessible = accessible;
        rowBoundsCache.Reset(visibleItems.Count);
        try
        {
            PropertyGridRowRange visibleRange = PropertyGridViewportRangeFinder.FindVisibleRowRange(rowBoundsCache, paintClip);
            for (int index = visibleRange.StartIndex; index < visibleRange.EndIndex; index++)
            {
                GridItem item = visibleItems[index];
                (AccessibleObject child, Rectangle row) = rowBoundsCache.GetRow(index);
                if (child == null || row.IsEmpty)
                    continue;
                if (row.Top >= paintClip.Bottom)
                    break;
                if (row.Bottom <= paintClip.Top)
                    continue;
                Rectangle valueBounds = Rectangle.Intersect(clientRect,
                    Rectangle.FromLTRB(valueLeft + 1, row.Top, row.Right, row.Bottom));
                if (valueBounds.IsEmpty || !valueBounds.IntersectsWith(paintClip))
                    continue;

                AssetReferencePropertyGrid.ReferenceState state = owner.GetReferenceState(item);
                if (state == AssetReferencePropertyGrid.ReferenceState.Normal)
                    continue;
                if (state == AssetReferencePropertyGrid.ReferenceState.NotLoaded)
                    paintedMissingBounds.Add(valueBounds);
                graphics.FillRectangle(GetBackgroundBrush(state), valueBounds);
                valueBounds.X += 2;
                valueBounds.Width -= 2;
                object component = ResolveShouldSerializeComponent(
                    item.PropertyDescriptor,
                    owner.SelectedObject,
                    owner.SelectedObjects,
                    item.Parent);
                bool bold = component != null && item.PropertyDescriptor?.ShouldSerializeValue(component) == true;
                TextRenderer.DrawText(graphics, child.Value, bold ? GetBoldFont() : owner.Font, valueBounds,
                    state == AssetReferencePropertyGrid.ReferenceState.RequiredZero ? Color.White : AssetReferenceDisplay.MissingForeColor, format);
            }
        }
        finally
        {
            currentAccessible = null;
            rowBoundsCache.Clear();
        }

        bool boundsChanged = missingBoundsTracker.ReplaceIntersecting(paintClip, paintedMissingBounds);
        if (MissingReferenceBoundsTracker.ShouldUpdateToolTip(mouseLocation, boundsChanged))
            UpdateToolTip();
    }

    internal static object ResolveShouldSerializeComponent(
        PropertyDescriptor propertyDescriptor,
        object selectedObject,
        object[] selectedObjects,
        GridItem parent)
    {
        if (propertyDescriptor == null)
            return null;

        while (parent?.GridItemType == GridItemType.Category)
            parent = parent.Parent;

        object component;
        if (parent?.GridItemType == GridItemType.Root)
            component = selectedObjects is { Length: > 1 } ? selectedObjects : selectedObject;
        else
            component = parent?.Value;

        if (component is ICustomTypeDescriptor descriptor)
            component = descriptor.GetPropertyOwner(propertyDescriptor);

        if (component == null)
            return null;

        if (propertyDescriptor.ComponentType != null && !propertyDescriptor.ComponentType.IsInstanceOfType(component))
            return null;

        return component;
    }

    private void UpdateEditControl(TextBox edit)
    {
        if (edit == null || !lifecycleCoordinator.CanInteract)
            return;
        AssetReferencePropertyGrid.ReferenceState state = owner.GetReferenceState(owner.SelectedGridItem);
        string text = state == AssetReferencePropertyGrid.ReferenceState.NotLoaded ? AssetReferenceDisplay.MissingToolTip : "";
        if (referenceToolTip.GetToolTip(edit) != text)
            referenceToolTip.SetToolTip(edit, text);
        if (state != AssetReferencePropertyGrid.ReferenceState.Normal)
        {
            edit.BackColor = state == AssetReferencePropertyGrid.ReferenceState.RequiredZero ? Color.Red : AssetReferenceDisplay.MissingBackColor;
            edit.ForeColor = state == AssetReferencePropertyGrid.ReferenceState.RequiredZero ? Color.White : AssetReferenceDisplay.MissingForeColor;
        }
        else if (edit.BackColor == AssetReferenceDisplay.MissingBackColor
            || edit.BackColor == Color.Red
            || (missingBrush != null && edit.BackColor == missingBrushColor))
        {
            edit.BackColor = owner.ViewBackColor;
            edit.ForeColor = owner.SelectedGridItem.PropertyDescriptor?.IsReadOnly == true
                ? owner.DisabledItemForeColor : owner.ViewForeColor;
        }
    }
}
