using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark;

internal interface IPropertyGridRowBoundsProvider
{
    int RowCount { get; }
    Rectangle GetRowBounds(int index);
}

internal readonly record struct PropertyGridRowRange(int StartIndex, int EndIndex)
{
    public static PropertyGridRowRange Empty => new(0, 0);
    public bool IsEmpty => StartIndex >= EndIndex;
    public int Count => IsEmpty ? 0 : EndIndex - StartIndex;
}

internal static class PropertyGridViewportRangeFinder
{
    private const int MaxEmptyProbeDistance = 8;

    private enum ProbeResult : byte
    {
        Found,
        IntervalAllEmpty,
        ExceededProbeLimit,
    }

    public static PropertyGridRowRange FindVisibleRowRange(
        IPropertyGridRowBoundsProvider boundsProvider,
        Rectangle clientRect)
    {
        if (boundsProvider == null)
            throw new ArgumentNullException(nameof(boundsProvider));

        int count = boundsProvider.RowCount;
        if (count <= 0 || clientRect.IsEmpty || clientRect.Height <= 0)
            return PropertyGridRowRange.Empty;

        if (!TryFindFirstVisibleRow(boundsProvider, clientRect, count, out int startIndex))
            return LinearFallback(boundsProvider, clientRect, count);

        if (startIndex >= count)
            return PropertyGridRowRange.Empty;

        if (!TryFindEndVisibleRow(boundsProvider, clientRect, startIndex, count, out int endIndex))
            return LinearFallback(boundsProvider, clientRect, count);

        return endIndex <= startIndex
            ? PropertyGridRowRange.Empty
            : new PropertyGridRowRange(startIndex, endIndex);
    }

    private static bool TryFindFirstVisibleRow(
        IPropertyGridRowBoundsProvider boundsProvider,
        Rectangle clientRect,
        int count,
        out int startIndex)
    {
        int low = 0;
        int high = count - 1;
        int bestStart = count;
        int leftKnownIndex = -1;
        Rectangle leftKnownBounds = Rectangle.Empty;
        int rightKnownIndex = -1;
        Rectangle rightKnownBounds = Rectangle.Empty;

        while (low <= high)
        {
            int mid = low + ((high - low) >> 1);
            ProbeResult probe = TryFindNonEmptyNear(boundsProvider, mid, low, high, out int probeIndex, out Rectangle bounds);
            if (probe == ProbeResult.IntervalAllEmpty)
                break;
            if (probe == ProbeResult.ExceededProbeLimit)
            {
                startIndex = 0;
                return false;
            }

            if (IsNonMonotonic(probeIndex, bounds, leftKnownIndex, leftKnownBounds, rightKnownIndex, rightKnownBounds))
            {
                startIndex = 0;
                return false;
            }

            if (bounds.Bottom > clientRect.Top)
            {
                if (probeIndex < bestStart)
                    bestStart = probeIndex;
                rightKnownIndex = probeIndex;
                rightKnownBounds = bounds;
                high = Math.Min(mid, probeIndex) - 1;
            }
            else
            {
                leftKnownIndex = probeIndex;
                leftKnownBounds = bounds;
                low = Math.Max(mid, probeIndex) + 1;
            }
        }

        startIndex = bestStart;
        return true;
    }

    private static bool TryFindEndVisibleRow(
        IPropertyGridRowBoundsProvider boundsProvider,
        Rectangle clientRect,
        int startIndex,
        int count,
        out int endIndex)
    {
        int low = startIndex;
        int high = count - 1;
        int bestEnd = count;
        int leftKnownIndex = -1;
        Rectangle leftKnownBounds = Rectangle.Empty;
        int rightKnownIndex = -1;
        Rectangle rightKnownBounds = Rectangle.Empty;

        while (low <= high)
        {
            int mid = low + ((high - low) >> 1);
            ProbeResult probe = TryFindNonEmptyNear(boundsProvider, mid, low, high, out int probeIndex, out Rectangle bounds);
            if (probe == ProbeResult.IntervalAllEmpty)
                break;
            if (probe == ProbeResult.ExceededProbeLimit)
            {
                endIndex = count;
                return false;
            }

            if (IsNonMonotonic(probeIndex, bounds, leftKnownIndex, leftKnownBounds, rightKnownIndex, rightKnownBounds))
            {
                endIndex = count;
                return false;
            }

            if (bounds.Top >= clientRect.Bottom)
            {
                if (probeIndex < bestEnd)
                    bestEnd = probeIndex;
                rightKnownIndex = probeIndex;
                rightKnownBounds = bounds;
                high = Math.Min(mid, probeIndex) - 1;
            }
            else
            {
                leftKnownIndex = probeIndex;
                leftKnownBounds = bounds;
                low = Math.Max(mid, probeIndex) + 1;
            }
        }

        endIndex = bestEnd;
        return true;
    }

    private static ProbeResult TryFindNonEmptyNear(
        IPropertyGridRowBoundsProvider boundsProvider,
        int mid,
        int low,
        int high,
        out int foundIndex,
        out Rectangle foundBounds)
    {
        Rectangle midBounds = boundsProvider.GetRowBounds(mid);
        if (!midBounds.IsEmpty)
        {
            foundIndex = mid;
            foundBounds = midBounds;
            return ProbeResult.Found;
        }

        for (int offset = 1; offset <= MaxEmptyProbeDistance; offset++)
        {
            int left = mid - offset;
            bool leftInRange = left >= low;
            if (leftInRange)
            {
                Rectangle leftBounds = boundsProvider.GetRowBounds(left);
                if (!leftBounds.IsEmpty)
                {
                    foundIndex = left;
                    foundBounds = leftBounds;
                    return ProbeResult.Found;
                }
            }

            int right = mid + offset;
            bool rightInRange = right <= high;
            if (rightInRange)
            {
                Rectangle rightBounds = boundsProvider.GetRowBounds(right);
                if (!rightBounds.IsEmpty)
                {
                    foundIndex = right;
                    foundBounds = rightBounds;
                    return ProbeResult.Found;
                }
            }

            if (!leftInRange && !rightInRange)
            {
                foundIndex = -1;
                foundBounds = Rectangle.Empty;
                return ProbeResult.IntervalAllEmpty;
            }
        }

        foundIndex = -1;
        foundBounds = Rectangle.Empty;
        return (mid - MaxEmptyProbeDistance <= low && mid + MaxEmptyProbeDistance >= high)
            ? ProbeResult.IntervalAllEmpty
            : ProbeResult.ExceededProbeLimit;
    }

    private static bool IsNonMonotonic(
        int index,
        Rectangle bounds,
        int leftKnownIndex,
        Rectangle leftKnownBounds,
        int rightKnownIndex,
        Rectangle rightKnownBounds)
    {
        if (leftKnownIndex >= 0 && index > leftKnownIndex &&
            (bounds.Top < leftKnownBounds.Top || bounds.Bottom < leftKnownBounds.Bottom))
        {
            return true;
        }

        if (rightKnownIndex >= 0 && index < rightKnownIndex &&
            (bounds.Top > rightKnownBounds.Top || bounds.Bottom > rightKnownBounds.Bottom))
        {
            return true;
        }

        return false;
    }

    private static PropertyGridRowRange LinearFallback(
        IPropertyGridRowBoundsProvider boundsProvider,
        Rectangle clientRect,
        int count)
    {
        int firstVisible = -1;
        int lastVisible = -1;
        for (int i = 0; i < count; i++)
        {
            Rectangle bounds = boundsProvider.GetRowBounds(i);
            if (bounds.IsEmpty)
                continue;

            if (bounds.Bottom > clientRect.Top && bounds.Top < clientRect.Bottom)
            {
                if (firstVisible < 0)
                    firstVisible = i;
                lastVisible = i;
            }
        }

        return firstVisible < 0
            ? PropertyGridRowRange.Empty
            : new PropertyGridRowRange(firstVisible, lastVisible + 1);
    }
}

public interface IAssetReferenceNotifier
{
    event Action AssetReferencesChanged;
}

internal sealed class AssetReferenceRefreshCoordinator : IDisposable
{
    private readonly Func<bool> canSchedule;
    private readonly Func<bool> canRefresh;
    private readonly Action invalidateReferences;
    private readonly Func<Action, bool> postToUiThread;
    private readonly Action refresh;
    private IAssetReferenceNotifier subscribedNotifier;
    private int refreshPending;

    public AssetReferenceRefreshCoordinator(
        Func<bool> canSchedule,
        Func<bool> canRefresh,
        Action invalidateReferences,
        Func<Action, bool> postToUiThread,
        Action refresh)
    {
        this.canSchedule = canSchedule ?? throw new ArgumentNullException(nameof(canSchedule));
        this.canRefresh = canRefresh ?? throw new ArgumentNullException(nameof(canRefresh));
        this.invalidateReferences = invalidateReferences ?? throw new ArgumentNullException(nameof(invalidateReferences));
        this.postToUiThread = postToUiThread ?? throw new ArgumentNullException(nameof(postToUiThread));
        this.refresh = refresh ?? throw new ArgumentNullException(nameof(refresh));
    }

    public bool IsRefreshPending => Volatile.Read(ref refreshPending) != 0;

    public IAssetReferenceNotifier SubscribedNotifier => subscribedNotifier;

    public void Subscribe(IAssetReferenceNotifier notifier)
    {
        if (ReferenceEquals(subscribedNotifier, notifier))
            return;

        Unsubscribe();
        if (notifier == null)
            return;

        notifier.AssetReferencesChanged += OnAssetReferencesChanged;
        subscribedNotifier = notifier;
    }

    public void Unsubscribe()
    {
        if (subscribedNotifier != null)
        {
            subscribedNotifier.AssetReferencesChanged -= OnAssetReferencesChanged;
            subscribedNotifier = null;
        }

        Interlocked.Exchange(ref refreshPending, 0);
    }

    public bool OnAssetReferencesChangedCore()
    {
        if (!canSchedule())
            return false;

        if (Interlocked.CompareExchange(ref refreshPending, 1, 0) != 0)
            return false;

        bool posted = false;
        try
        {
            posted = postToUiThread(() =>
            {
                Interlocked.Exchange(ref refreshPending, 0);
                if (canRefresh())
                {
                    invalidateReferences();
                    refresh();
                }
            });
            return posted;
        }
        finally
        {
            if (!posted)
                Interlocked.Exchange(ref refreshPending, 0);
        }
    }

    private void OnAssetReferencesChanged() => OnAssetReferencesChangedCore();

    public void Dispose() => Unsubscribe();
}

public class AssetReferencePropertyGrid : PropertyGrid
{
    private readonly AssetReferenceStateCache referenceStateCache = new();
    private readonly AssetReferenceRefreshCoordinator referenceRefreshCoordinator;
    private IAssetReferenceNotifier assetReferenceNotifier;
    private ReferenceGridWindow gridWindow;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IAssetEditorService AssetEditorService { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ILinkEditorService LinkEditorService { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IArchiveContext ArchiveContext { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ILinkContextProvider LinkContextProvider { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IAssetPropertyChangeNotifier PropertyChangeNotifier { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IAssetReferenceNotifier AssetReferenceNotifier
    {
        get => assetReferenceNotifier;
        set
        {
            if (ReferenceEquals(assetReferenceNotifier, value))
                return;

            assetReferenceNotifier = value;
            if (gridWindow != null)
                referenceRefreshCoordinator.Subscribe(ResolveReferenceNotifier());
        }
    }

    public AssetReferencePropertyGrid()
    {
        AssetMetadataRegistration.EnsureRegistered();
        referenceRefreshCoordinator = new AssetReferenceRefreshCoordinator(
            canSchedule: () => IsHandleCreated && !IsDisposed && !Disposing,
            canRefresh: () => !IsDisposed && !Disposing,
            invalidateReferences: () => referenceStateCache.InvalidateReferences(),
            postToUiThread: action => UiThreadMarshaler.PostDeferred(this, action),
            refresh: Refresh);
        Site = new PropertyGridServiceSite(this);
    }

    private IAssetReferenceNotifier ResolveReferenceNotifier() =>
        assetReferenceNotifier ?? Program.ArchiveManager;

    private object ResolveInjectedService(Type service)
    {
        if (service == typeof(IAssetEditorService))
            return AssetEditorService ?? AssetServices.EditorService;
        if (service == typeof(ILinkEditorService))
            return LinkEditorService ?? AssetServices.LinkEditorService;
        if (service == typeof(IArchiveContext))
            return ArchiveContext ?? AssetServices.ArchiveContext;
        if (service == typeof(ILinkContextProvider))
            return LinkContextProvider;
        if (service == typeof(IAssetPropertyChangeNotifier))
            return PropertyChangeNotifier;
        return null;
    }

    protected override object GetService(Type service)
    {
        return ResolveInjectedService(service) ?? base.GetService(service);
    }

    private sealed class PropertyGridServiceSite : ISite
    {
        private readonly AssetReferencePropertyGrid _owner;

        public PropertyGridServiceSite(AssetReferencePropertyGrid owner)
        {
            _owner = owner;
        }

        public IComponent Component => _owner;
        public IContainer Container => null;
        public bool DesignMode => false;
        public string Name { get; set; }

        public object GetService(Type serviceType) => _owner.ResolveInjectedService(serviceType);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (DesignMode)
            return;
        Control gridView = Controls.Cast<Control>().Single(control => control.AccessibilityObject.Role == AccessibleRole.Table);
        gridWindow = new ReferenceGridWindow(this, gridView);
        referenceRefreshCoordinator.Subscribe(ResolveReferenceNotifier());
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        referenceRefreshCoordinator.Unsubscribe();
        gridWindow?.Dispose();
        gridWindow = null;
        base.OnHandleDestroyed(e);
    }

    protected override void OnSelectedObjectsChanged(EventArgs e)
    {
        referenceStateCache.InvalidateSelection();
        gridWindow?.InvalidateVisibleItems();
        base.OnSelectedObjectsChanged(e);
    }

    protected override void OnPropertyValueChanged(PropertyValueChangedEventArgs e)
    {
        referenceStateCache.InvalidatePropertyValues();
        gridWindow?.InvalidateVisibleItems();
        base.OnPropertyValueChanged(e);
    }

    protected override void OnPropertySortChanged(EventArgs e)
    {
        gridWindow?.InvalidateVisibleItems();
        base.OnPropertySortChanged(e);
    }

    public override void Refresh()
    {
        referenceStateCache.InvalidatePropertyValues();
        gridWindow?.InvalidateVisibleItems();
        base.Refresh();
    }

    private void ReferencesChanged()
    {
        referenceRefreshCoordinator.OnAssetReferencesChangedCore();
    }

    private static readonly ConcurrentDictionary<(Type ComponentType, string PropertyName), bool> validReferenceRequiredCache = new();

    private static void CollectVisibleItems(GridItem parent, List<GridItem> items)
    {
        foreach (GridItem item in parent.GridItems)
        {
            items.Add(item);
            if (item.Expanded)
                CollectVisibleItems(item, items);
        }
    }

    internal enum ReferenceState
    {
        Normal,
        NotLoaded,
        RequiredZero,
    }

    internal static bool IsAssetReferenceType(Type propertyType) =>
        propertyType == typeof(AssetID) || propertyType == typeof(AssetId);

    internal static bool TryGetAssetIdValue(object value, out uint rawId)
    {
        switch (value)
        {
            case AssetID assetID:
                rawId = assetID;
                return true;
            case AssetId evilHopAssetId:
                rawId = evilHopAssetId.Value;
                return true;
            default:
                rawId = 0;
                return false;
        }
    }

    internal static ReferenceState GetReferenceState(uint assetID, bool required) =>
        required && assetID == 0 ? ReferenceState.RequiredZero :
        AssetReferenceDisplay.IsMissing(assetID) ? ReferenceState.NotLoaded : ReferenceState.Normal;

    internal static bool IsValidReferenceRequired(PropertyDescriptor property, AttributeCollection attributes)
    {
        if (attributes[typeof(ValidReferenceRequiredAttribute)] == null)
            return false;

        // TypeDescriptor merges base property attributes even when AttributeUsage.Inherited is false.
        return validReferenceRequiredCache.GetOrAdd((property.ComponentType, property.Name), static key =>
            key.ComponentType.GetProperty(key.PropertyName) is not PropertyInfo declaration
            || declaration.IsDefined(typeof(ValidReferenceRequiredAttribute), inherit: false));
    }

    internal static ReferenceState ResolveReferenceState(
        PropertyDescriptor itemProperty,
        object itemValue,
        IEnumerable<string> propertyPath,
        IEnumerable<object> selectedObjects)
    {
        if (itemProperty == null || !IsAssetReferenceType(itemProperty.PropertyType))
            return ReferenceState.Normal;

        AttributeCollection attributes = itemProperty.Attributes;
        if (attributes[typeof(IgnoreReferenceDisplayAttribute)] != null)
            return ReferenceState.Normal;

        bool required = IsValidReferenceRequired(itemProperty, attributes);
        if (TryGetAssetIdValue(itemValue, out uint rawId))
            return GetReferenceState(rawId, required);

        if (selectedObjects == null || propertyPath == null)
            return ReferenceState.Normal;

        ReferenceState state = ReferenceState.Normal;
        foreach (object selected in selectedObjects)
        {
            object value = selected;
            PropertyDescriptor previousProperty = null;
            foreach (string name in propertyPath)
            {
                if (value == null)
                    break;
                PropertyDescriptor property = AssetReferenceStateCache.ResolveSegmentProperty(value, name, previousProperty);
                if (property == null)
                {
                    value = null;
                    break;
                }
                object owner = value is ICustomTypeDescriptor descriptor ? descriptor.GetPropertyOwner(property) : value;
                value = property.GetValue(owner);
                previousProperty = property;
            }
            if (TryGetAssetIdValue(value, out uint reference))
            {
                ReferenceState currentState = GetReferenceState(reference, required);
                if (currentState == ReferenceState.RequiredZero)
                    return currentState;
                if (currentState == ReferenceState.NotLoaded)
                    state = currentState;
            }
        }
        return state;
    }

    private ReferenceState GetReferenceState(GridItem item)
    {
        PropertyDescriptor itemProperty = item?.PropertyDescriptor;
        if (itemProperty == null || !IsAssetReferenceType(itemProperty.PropertyType))
            return ReferenceState.Normal;

        IReadOnlyList<string> path = referenceStateCache.BuildPropertyPath(item);
        if (TryGetAssetIdValue(item.Value, out _))
            return referenceStateCache.GetOrResolveSingleValue(itemProperty, path, item.Value);

        return referenceStateCache.GetOrResolve(itemProperty, path, SelectedObjects);
    }

    private sealed class ReferenceGridWindow : NativeWindow, IDisposable
    {
        private readonly AssetReferencePropertyGrid owner;
        private readonly Control view;
        private readonly Func<int> getLabelWidth;
        private readonly ToolTip referenceToolTip = new();
        private readonly List<Rectangle> missingBounds = [];
        private readonly List<GridItem> visibleItems = [];
        private readonly AccessibleRowBoundsProvider rowBoundsProvider;
        private GridItem cachedRoot;
        private int cachedAccessibleChildCount = -1;
        private bool visibleItemsDirty = true;
        private Point? mouseLocation;
        private TextBox editControl;
        private SolidBrush missingBrush;
        private Color missingBrushColor;
        private Font boldFont;
        private Font boldFontSource;

        private sealed class AccessibleRowBoundsProvider(Control view) : IPropertyGridRowBoundsProvider
        {
            private AccessibleObject accessible;
            private int rowCount;

            public int RowCount => rowCount;

            public void Reset(AccessibleObject accessibleObject, int count)
            {
                accessible = accessibleObject;
                rowCount = count;
            }

            public Rectangle GetRowBounds(int index)
            {
                Rectangle screenBounds = accessible?.GetChild(index)?.Bounds ?? Rectangle.Empty;
                return screenBounds.IsEmpty ? Rectangle.Empty : view.RectangleToClient(screenBounds);
            }
        }

        internal ReferenceGridWindow(AssetReferencePropertyGrid owner, Control view)
        {
            this.owner = owner;
            this.view = view;
            rowBoundsProvider = new AccessibleRowBoundsProvider(view);
            // WinForms has no per-row paint event. Only the splitter geometry requires its internal grid view.
            PropertyInfo labelWidthProperty = view.GetType().GetProperty("LabelWidth", BindingFlags.Instance | BindingFlags.Public)
                ?? throw new MissingMemberException(view.GetType().FullName, "LabelWidth");
            MethodInfo labelWidthGetter = labelWidthProperty.GetGetMethod()
                ?? throw new MissingMemberException(view.GetType().FullName, "LabelWidth");
            getLabelWidth = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), view, labelWidthGetter);
            AssignHandle(view.Handle);
            view.MouseMove += ViewMouseMove;
            view.MouseLeave += ViewMouseLeave;
        }

        public void Dispose()
        {
            view.MouseMove -= ViewMouseMove;
            view.MouseLeave -= ViewMouseLeave;
            referenceToolTip.Dispose();
            missingBrush?.Dispose();
            missingBrush = null;
            boldFont?.Dispose();
            boldFont = null;
            boldFontSource = null;
            editControl = null;
            visibleItems.Clear();
            cachedRoot = null;
            cachedAccessibleChildCount = -1;
            visibleItemsDirty = true;
            ReleaseHandle();
        }

        internal void InvalidateVisibleItems()
        {
            visibleItemsDirty = true;
        }

        private TextBox GetEditControl()
        {
            if (editControl != null && !editControl.IsDisposed && editControl.Parent == view)
                return editControl;

            editControl = null;
            ControlCollection controls = view.Controls;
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

        private Brush GetBackgroundBrush(ReferenceState state)
        {
            if (state == ReferenceState.RequiredZero)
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
            mouseLocation = e.Location;
            UpdateToolTip();
        }

        private void ViewMouseLeave(object sender, EventArgs e)
        {
            mouseLocation = null;
            UpdateToolTip();
        }

        private void UpdateToolTip()
        {
            bool overMissing = false;
            if (mouseLocation is Point location)
            {
                for (int i = 0; i < missingBounds.Count; i++)
                {
                    if (missingBounds[i].Contains(location))
                    {
                        overMissing = true;
                        break;
                    }
                }
            }

            string text = overMissing ? AssetReferenceDisplay.MissingToolTip : "";
            if (referenceToolTip.GetToolTip(view) != text)
                referenceToolTip.SetToolTip(view, text);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg is 0x0201 or 0x0203 or 0x0100) // WM_LBUTTONDOWN, WM_LBUTTONDBLCLK, WM_KEYDOWN
                visibleItemsDirty = true;

            base.WndProc(ref m);
            if (m.Msg == 0x000F)
            {
                using Graphics graphics = view.CreateGraphics();
                PaintReferences(graphics);
            }
            else if (m.Msg == 0x0318 && m.WParam != IntPtr.Zero)
            {
                using Graphics graphics = Graphics.FromHdc(m.WParam);
                PaintReferences(graphics);
            }
        }

        private void PaintReferences(Graphics graphics)
        {
            missingBounds.Clear();
            GridItem root = owner.SelectedGridItem;
            if (root == null)
            {
                cachedRoot = null;
                cachedAccessibleChildCount = -1;
                visibleItemsDirty = true;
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
            TextBox edit = GetEditControl();

            if (edit != null)
            {
                ReferenceState state = owner.GetReferenceState(owner.SelectedGridItem);
                string text = state == ReferenceState.NotLoaded ? AssetReferenceDisplay.MissingToolTip : "";
                if (referenceToolTip.GetToolTip(edit) != text)
                    referenceToolTip.SetToolTip(edit, text);
                if (state != ReferenceState.Normal)
                {
                    edit.BackColor = state == ReferenceState.RequiredZero ? Color.Red : AssetReferenceDisplay.MissingBackColor;
                    edit.ForeColor = state == ReferenceState.RequiredZero ? Color.White : AssetReferenceDisplay.MissingForeColor;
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

            TextFormatFlags format = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (owner.RightToLeft == RightToLeft.Yes)
                format |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;

            Rectangle clientRect = view.ClientRectangle;
            rowBoundsProvider.Reset(accessible, visibleItems.Count);
            PropertyGridRowRange visibleRange = PropertyGridViewportRangeFinder.FindVisibleRowRange(rowBoundsProvider, clientRect);
            for (int index = visibleRange.StartIndex; index < visibleRange.EndIndex; index++)
            {
                GridItem item = visibleItems[index];
                AccessibleObject child = accessible.GetChild(index);
                Rectangle screenBounds = child?.Bounds ?? Rectangle.Empty;
                if (screenBounds.IsEmpty)
                    continue;
                Rectangle row = view.RectangleToClient(screenBounds);
                if (row.Top >= clientRect.Bottom)
                    break;
                if (row.Bottom <= clientRect.Top)
                    continue;
                var valueBounds = Rectangle.Intersect(clientRect,
                    Rectangle.FromLTRB(valueLeft + 1, row.Top, row.Right, row.Bottom));
                if (valueBounds.IsEmpty)
                    continue;

                ReferenceState state = owner.GetReferenceState(item);
                if (state == ReferenceState.Normal)
                    continue;

                if (state == ReferenceState.NotLoaded)
                    missingBounds.Add(valueBounds);
                graphics.FillRectangle(GetBackgroundBrush(state), valueBounds);
                valueBounds.X += 2;
                valueBounds.Width -= 2;
                GridItem parent = item.Parent;
                while (parent?.GridItemType == GridItemType.Category)
                    parent = parent.Parent;
                object component = parent?.GridItemType == GridItemType.Root ? owner.SelectedObject : parent?.Value;
                if (component is ICustomTypeDescriptor descriptor)
                    component = descriptor.GetPropertyOwner(item.PropertyDescriptor);
                bool bold = component != null && item.PropertyDescriptor?.ShouldSerializeValue(component) == true;
                TextRenderer.DrawText(graphics, child.Value, bold ? GetBoldFont() : owner.Font, valueBounds,
                    state == ReferenceState.RequiredZero ? Color.White : AssetReferenceDisplay.MissingForeColor, format);
            }
            UpdateToolTip();
        }
    }
}
