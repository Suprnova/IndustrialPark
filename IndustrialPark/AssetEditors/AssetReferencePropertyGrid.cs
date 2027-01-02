using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark.AssetEditors;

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
            if (IsDisposed || Disposing)
                return;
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
        if (DesignMode || IsDisposed || Disposing)
            return;

        DisposeGridWindow();

        Control gridView = Controls.Cast<Control>()
            .FirstOrDefault(control => control.AccessibilityObject.Role == AccessibleRole.Table);
        if (gridView == null)
        {
            referenceRefreshCoordinator.Unsubscribe();
            return;
        }

        gridWindow = new ReferenceGridWindow(this, gridView);
        referenceRefreshCoordinator.Subscribe(ResolveReferenceNotifier());
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        referenceRefreshCoordinator.Unsubscribe();
        DisposeGridWindow();
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            referenceRefreshCoordinator.Dispose();
            DisposeGridWindow();
        }
        base.Dispose(disposing);
    }

    private void DisposeGridWindow()
    {
        ReferenceGridWindow existing = gridWindow;
        gridWindow = null;
        existing?.Dispose();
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

    private sealed class RequiredReferenceCache(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<(Type EffectiveTargetType, Type ComponentType, string PropertyName), bool> Entries { get; } = new();
    }

    private static RequiredReferenceCache validReferenceRequiredCache = new(AssetMetadataRegistry.Default.Version);

    private static RequiredReferenceCache GetValidReferenceRequiredCache()
    {
        long currentVersion = AssetMetadataRegistry.Default.Version;
        RequiredReferenceCache current = Volatile.Read(ref validReferenceRequiredCache);
        if (current != null && current.Version == currentVersion)
            return current;

        var updated = new RequiredReferenceCache(currentVersion);
        RequiredReferenceCache previous = Interlocked.CompareExchange(ref validReferenceRequiredCache, updated, current);
        if (previous == current)
            return updated;

        return previous != null && previous.Version == currentVersion ? previous : updated;
    }

    internal enum ReferenceState
    {
        Normal,
        NotLoaded,
        RequiredZero,
    }

    internal static bool IsAssetReferenceType(Type propertyType) =>
        propertyType == typeof(AssetID) || propertyType == typeof(AssetId);

    internal static bool IsAssetReferenceProperty(PropertyDescriptor property)
    {
        if (property == null)
            return false;

        Type unwrapped = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (IsAssetReferenceType(unwrapped))
            return true;

        return unwrapped == typeof(uint) && AssetReferenceMetadataResolver.IsAssetReference(property);
    }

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
            case uint rawUInt:
                rawId = rawUInt;
                return true;
            default:
                rawId = 0;
                return false;
        }
    }

    internal static ReferenceState GetReferenceState(uint assetID, bool required) =>
        required && assetID == 0 ? ReferenceState.RequiredZero :
        AssetReferenceDisplay.IsMissing(assetID) ? ReferenceState.NotLoaded : ReferenceState.Normal;

    internal static bool IsIgnoreReferenceDisplay(PropertyDescriptor property, AttributeCollection attributes) =>
        AssetReferenceMetadataResolver.IgnoreReferenceDisplay(property, attributes);

    internal static bool IsValidReferenceRequired(PropertyDescriptor property, AttributeCollection attributes)
    {
        if (property == null)
            return false;

        Type effectiveTargetType = AssetTypeDescriptionProvider.GetOverlayTargetType(property) ?? property.ComponentType;
        RequiredReferenceCache currentCache = GetValidReferenceRequiredCache();
        return currentCache.Entries.GetOrAdd(
            (effectiveTargetType, property.ComponentType, property.Name),
            static (_, state) => AssetReferenceMetadataResolver.IsValidReferenceRequired(state.Property, state.Attributes),
            (Property: property, Attributes: attributes));
    }

    internal static ReferenceState ResolveReferenceState(
        PropertyDescriptor itemProperty,
        object itemValue,
        IEnumerable<string> propertyPath,
        IEnumerable<object> selectedObjects)
    {
        if (!IsAssetReferenceProperty(itemProperty))
            return ReferenceState.Normal;

        AttributeCollection attributes = itemProperty.Attributes;
        if (IsIgnoreReferenceDisplay(itemProperty, attributes))
            return ReferenceState.Normal;

        bool required = IsValidReferenceRequired(itemProperty, attributes);
        if (TryGetAssetIdValue(itemValue, out uint rawId))
            return GetReferenceState(rawId, required);

        return AssetReferenceStateCache.ResolveAcrossSelectedObjects(
            propertyPath,
            selectedObjects,
            required,
            GetReferenceState);
    }

    internal ReferenceState GetReferenceState(GridItem item)
    {
        PropertyDescriptor itemProperty = item?.PropertyDescriptor;
        if (!IsAssetReferenceProperty(itemProperty))
            return ReferenceState.Normal;

        IReadOnlyList<string> path = referenceStateCache.BuildPropertyPath(item);
        if (TryGetAssetIdValue(item.Value, out _))
            return referenceStateCache.GetOrResolveSingleValue(itemProperty, path, item.Value);

        return referenceStateCache.GetOrResolve(itemProperty, path, SelectedObjects);
    }
}
