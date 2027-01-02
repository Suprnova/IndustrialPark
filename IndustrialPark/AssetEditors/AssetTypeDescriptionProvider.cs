using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing.Design;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilDynamicAsset = EvilHop.Assets.DynamicAsset;
using EvilPayloadAsset = EvilHop.Assets.PayloadAsset;

namespace IndustrialPark.AssetEditors;

public sealed class AssetTypeDescriptionProvider : TypeDescriptionProvider
{
    private static readonly TypeMetadataOverride ConventionEvilHopTypeOverride = new()
    {
        TypeConverterType = typeof(EvilHopExpandableObjectConverter)
    };

    private static readonly TypeMetadataOverride ConventionEvilHopCollectionEditorOverride = new()
    {
        EditorType = typeof(AssetPropertyCollectionEditor),
        EditorBaseType = typeof(UITypeEditor)
    };

    private static readonly PropertyMetadataOverride ConventionEvilHopPhysicalOverride = new()
    {
        IsBrowsable = true,
        TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
    };

    private static readonly PropertyMetadataOverride ConventionEvilHopHiddenPhysicalOverride = new()
    {
        IsBrowsable = false
    };

    private static readonly PropertyMetadataOverride ConventionEvilHopDynamicPhysicalOverride = new()
    {
        Category = "Dynamic",
        IsBrowsable = true,
        TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
    };

    private readonly AssetMetadataRegistry registry;

    public AssetTypeDescriptionProvider(TypeDescriptionProvider parent, AssetMetadataRegistry registry = null)
        : base(parent)
    {
        this.registry = registry ?? AssetMetadataRegistry.Default;
    }

    internal AssetMetadataRegistry.ProviderCache GetCache() => registry.GetProviderCache();

    internal TypeConverter GetOrCreateConverter(Type converterType) =>
        GetCache().Converters.GetOrAdd(converterType, static type => (TypeConverter)Activator.CreateInstance(type));

    internal object GetOrCreateEditor(Type editorType) =>
        GetCache().Editors.GetOrAdd(editorType, static type => Activator.CreateInstance(type));

    private PropertyDescriptor[] GetOrCreateUnfilteredProperties(
        AssetMetadataRegistry.ProviderCache currentCache,
        Type targetType,
        ICustomTypeDescriptor baseDescriptor) =>
        currentCache.UnfilteredProperties.GetOrAdd(targetType, _ => BuildUnfilteredProperties(baseDescriptor, targetType));

    private PropertyDescriptorCollection GetOrCreateUnfilteredPropertyCollection(
        AssetMetadataRegistry.ProviderCache currentCache,
        Type targetType,
        ICustomTypeDescriptor baseDescriptor) =>
        currentCache.UnfilteredPropertyCollections.GetOrAdd(
            targetType,
            t => new PropertyDescriptorCollection(GetOrCreateUnfilteredProperties(currentCache, t, baseDescriptor), readOnly: true));

    private PropertyDescriptorCollection GetOrCreateProperties(
        Type targetType,
        ICustomTypeDescriptor baseDescriptor,
        Attribute[] attributes)
    {
        AssetMetadataRegistry.ProviderCache currentCache = GetCache();
        AttributeFilterKey filterKey = AttributeFilterKey.Create(attributes);

        if (filterKey.IsUnfiltered)
            return GetOrCreateUnfilteredPropertyCollection(currentCache, targetType, baseDescriptor);

        if (filterKey.IsBrowsableYes)
        {
            return currentCache.BrowsablePropertyCollections.GetOrAdd(
                targetType,
                t => BuildBrowsablePropertyCollection(currentCache, t, baseDescriptor));
        }

        return currentCache.FilteredPropertyCollections.GetOrAdd(
            (targetType, filterKey),
            key => BuildFilteredPropertyCollection(currentCache, key.TargetType, baseDescriptor, key.Filter.Attributes));
    }

    private PropertyDescriptorCollection BuildBrowsablePropertyCollection(
        AssetMetadataRegistry.ProviderCache currentCache,
        Type targetType,
        ICustomTypeDescriptor baseDescriptor)
    {
        PropertyDescriptor[] allProps = GetOrCreateUnfilteredProperties(currentCache, targetType, baseDescriptor);
        var result = new List<PropertyDescriptor>(allProps.Length);
        for (int i = 0; i < allProps.Length; i++)
        {
            PropertyDescriptor prop = allProps[i];
            if (prop.IsBrowsable)
                result.Add(prop);
        }

        return new PropertyDescriptorCollection(result.ToArray(), readOnly: true);
    }

    private PropertyDescriptorCollection BuildFilteredPropertyCollection(
        AssetMetadataRegistry.ProviderCache currentCache,
        Type targetType,
        ICustomTypeDescriptor baseDescriptor,
        Attribute[] filter)
    {
        PropertyDescriptor[] allProps = GetOrCreateUnfilteredProperties(currentCache, targetType, baseDescriptor);
        var result = new List<PropertyDescriptor>(allProps.Length);
        for (int i = 0; i < allProps.Length; i++)
        {
            PropertyDescriptor prop = allProps[i];
            if (MatchesAttributeFilter(prop, filter))
                result.Add(prop);
        }

        return new PropertyDescriptorCollection(result.ToArray(), readOnly: true);
    }

    private AttributeCollection GetOrCreateAttributes(
        Type targetType,
        ICustomTypeDescriptor baseDescriptor,
        TypeMetadataOverride typeOverride)
    {
        AssetMetadataRegistry.ProviderCache currentCache = GetCache();
        return currentCache.Attributes.GetOrAdd(
            targetType,
            _ => BuildMergedTypeAttributes(baseDescriptor?.GetAttributes() ?? AttributeCollection.Empty, typeOverride));
    }

    private static AttributeCollection BuildMergedTypeAttributes(
        AttributeCollection baseAttrs,
        TypeMetadataOverride typeOverride)
    {
        var list = new List<Attribute>(baseAttrs.Count + 2);
        foreach (Attribute attr in baseAttrs)
        {
            if (typeOverride.TypeConverterType != null && attr is TypeConverterAttribute)
                continue;
            if (typeOverride.EditorType != null && attr is EditorAttribute)
                continue;
            list.Add(attr);
        }

        if (typeOverride.TypeConverterType != null)
            list.Add(new TypeConverterAttribute(typeOverride.TypeConverterType));
        if (typeOverride.EditorType != null)
            list.Add(new EditorAttribute(typeOverride.EditorType, typeOverride.EditorBaseType ?? typeof(UITypeEditor)));

        return new AttributeCollection(list.ToArray());
    }

    private static bool MatchesAttributeFilter(PropertyDescriptor prop, Attribute[] filter)
    {
        if (filter == null || filter.Length == 0)
            return true;

        foreach (Attribute required in filter)
        {
            if (required == null)
                continue;

            if (required is BrowsableAttribute browsableFilter)
            {
                if (prop.IsBrowsable != browsableFilter.Browsable)
                    return false;
                continue;
            }

            if (required is ReadOnlyAttribute readOnlyFilter)
            {
                if (prop.IsReadOnly != readOnlyFilter.IsReadOnly)
                    return false;
                continue;
            }

            Attribute existing = prop.Attributes[required.GetType()];
            if (existing == null)
            {
                if (!required.IsDefaultAttribute())
                    return false;
            }
            else if (!existing.Match(required))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool IsEvilHopType(Type type)
    {
        if (type == null)
            return false;

        Type unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        string ns = unwrapped.Namespace;
        return ns != null &&
            (ns.Equals("EvilHop", StringComparison.Ordinal) || ns.StartsWith("EvilHop.", StringComparison.Ordinal));
    }

    internal static bool IsConventionEvilHopCollectionType(Type type)
    {
        if (type == null || type == typeof(string) || type == typeof(byte[]))
            return false;

        if (type.IsGenericType)
        {
            Type genericDef = type.GetGenericTypeDefinition();
            if (genericDef == typeof(ImmutableArray<>) || genericDef == typeof(IList<>))
                return true;
        }

        foreach (Type iface in type.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IList<>))
                return true;
        }

        return false;
    }

    internal static bool IsConventionExpandableEvilHopType(Type type)
    {
        if (type == null)
            return false;

        Type unwrapped = Nullable.GetUnderlyingType(type) ?? type;

        if (unwrapped.IsPrimitive || unwrapped.IsEnum || unwrapped == typeof(string))
            return false;

        if (unwrapped == typeof(EvilHop.Assets.Layer))
            return false;

        if (unwrapped.IsInterface || unwrapped.IsArray)
            return false;

        if (typeof(IEnumerable).IsAssignableFrom(unwrapped) || typeof(IList).IsAssignableFrom(unwrapped))
            return false;

        if (unwrapped.IsGenericType)
        {
            Type genericDef = unwrapped.GetGenericTypeDefinition();
            if (genericDef == typeof(ImmutableArray<>) ||
                genericDef == typeof(ReadOnlyMemory<>) ||
                genericDef == typeof(Memory<>))
            {
                return false;
            }
        }

        return IsEvilHopType(unwrapped);
    }

    private PropertyDescriptor[] BuildUnfilteredProperties(ICustomTypeDescriptor baseDescriptor, Type targetType)
    {
        PropertyDescriptorCollection baseProps = baseDescriptor.GetProperties();
        bool appendPayloadData = typeof(EvilPayloadAsset).IsAssignableFrom(targetType) &&
            baseProps.Find(PayloadDataPropertyDescriptor.PropertyName, ignoreCase: false) == null;
        var result = new PropertyDescriptor[baseProps.Count + (appendPayloadData ? 1 : 0)];
        bool isEvilHopTarget = IsEvilHopType(targetType);
        bool isEvilHopAsset = typeof(EvilAsset).IsAssignableFrom(targetType);

        for (int i = 0; i < baseProps.Count; i++)
        {
            PropertyDescriptor prop = baseProps[i];
            bool hasPropOverride = registry.TryGetPropertyOverrideWithOwner(
                targetType,
                prop.Name,
                out var propOverride,
                out var declaringOverrideType);
            bool hasPropTypeOverride = registry.TryGetTypeOverride(prop.PropertyType, out var propTypeOverride);

            if (isEvilHopAsset &&
                string.Equals(prop.Name, nameof(EvilAsset.Physical), StringComparison.Ordinal) &&
                prop.PropertyType.IsInterface &&
                hasPropOverride &&
                propOverride.IsBrowsable == false &&
                (declaringOverrideType == typeof(EvilAsset) ||
                 declaringOverrideType == typeof(EvilBaseAsset) ||
                 declaringOverrideType == typeof(EvilDynamicAsset)) &&
                EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(targetType, prop.PropertyType, registry))
            {
                propOverride = declaringOverrideType == typeof(EvilDynamicAsset)
                    ? ConventionEvilHopDynamicPhysicalOverride
                    : ConventionEvilHopPhysicalOverride;
                hasPropOverride = true;
            }
            else if (isEvilHopTarget &&
                !isEvilHopAsset &&
                !targetType.IsInterface &&
                !hasPropOverride &&
                string.Equals(prop.Name, nameof(EvilAsset.Physical), StringComparison.Ordinal) &&
                prop.PropertyType.IsInterface)
            {
                propOverride = EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(targetType, prop.PropertyType, registry)
                    ? ConventionEvilHopPhysicalOverride
                    : ConventionEvilHopHiddenPhysicalOverride;
                hasPropOverride = true;
            }

            if (!hasPropTypeOverride && propOverride?.EditorType == null)
            {
                if (propOverride?.TypeConverterType == null &&
                    IsConventionExpandableEvilHopType(prop.PropertyType))
                {
                    propTypeOverride = ConventionEvilHopTypeOverride;
                    hasPropTypeOverride = true;
                }
                else if (isEvilHopTarget &&
                    (propOverride?.IsBrowsable ?? prop.IsBrowsable) &&
                    IsConventionEvilHopCollectionType(prop.PropertyType))
                {
                    propTypeOverride = ConventionEvilHopCollectionEditorOverride;
                    hasPropTypeOverride = true;
                }
            }

            result[i] = (hasPropOverride || hasPropTypeOverride)
                ? new MetadataOverlayPropertyDescriptor(prop, propOverride, propTypeOverride, this, targetType)
                : prop;
        }

        if (appendPayloadData)
        {
            PropertyDescriptor payloadDataProp = new PayloadDataPropertyDescriptor();
            bool hasPropOverride = registry.TryGetPropertyOverrideWithOwner(
                targetType,
                payloadDataProp.Name,
                out var propOverride,
                out _);
            bool hasPropTypeOverride = registry.TryGetTypeOverride(payloadDataProp.PropertyType, out var propTypeOverride);

            result[baseProps.Count] = (hasPropOverride || hasPropTypeOverride)
                ? new MetadataOverlayPropertyDescriptor(payloadDataProp, propOverride, propTypeOverride, this, targetType)
                : payloadDataProp;
        }

        return result;
    }

    public override ICustomTypeDescriptor GetTypeDescriptor(Type objectType, object instance)
    {
        ICustomTypeDescriptor baseDescriptor = base.GetTypeDescriptor(objectType, instance);
        Type effectiveType = instance?.GetType() ?? objectType;
        if (effectiveType == null)
            return baseDescriptor;

        return new AssetRegistryCustomTypeDescriptor(baseDescriptor, effectiveType, registry, this);
    }

    internal static PropertyDescriptor CreateOverlayPropertyDescriptor(
        PropertyDescriptor inner,
        PropertyMetadataOverride propOverride,
        Type targetType,
        AssetMetadataRegistry registry = null)
    {
        if (inner == null || propOverride == null)
            return inner;

        AssetMetadataRegistry effectiveRegistry = registry ?? AssetMetadataRegistry.Default;
        effectiveRegistry.TryGetTypeOverride(inner.PropertyType, out var propTypeOverride);
        Type effectiveTargetType = targetType ?? inner.ComponentType;
        AssetTypeDescriptionProvider provider = effectiveRegistry.GetProviderCache().OverlayProviders.GetOrAdd(
            effectiveTargetType,
            static (type, reg) => new AssetTypeDescriptionProvider(TypeDescriptor.GetProvider(type), reg),
            effectiveRegistry);
        return new MetadataOverlayPropertyDescriptor(inner, propOverride, propTypeOverride, provider, effectiveTargetType);
    }

    internal static Type GetOverlayTargetType(PropertyDescriptor property)
    {
        while (property is DynamicTypeDescriptor.DynamicProperty dynamicProperty)
            property = dynamicProperty.InnerProperty;

        return property is MetadataOverlayPropertyDescriptor overlay ? overlay.TargetType : null;
    }

    private sealed class AssetRegistryCustomTypeDescriptor : CustomTypeDescriptor
    {
        private readonly ICustomTypeDescriptor parent;
        private readonly Type targetType;
        private readonly AssetMetadataRegistry registry;
        private readonly AssetTypeDescriptionProvider provider;

        public AssetRegistryCustomTypeDescriptor(
            ICustomTypeDescriptor parent,
            Type targetType,
            AssetMetadataRegistry registry,
            AssetTypeDescriptionProvider provider)
            : base(parent)
        {
            this.parent = parent;
            this.targetType = targetType;
            this.registry = registry;
            this.provider = provider;
        }

        public override AttributeCollection GetAttributes()
        {
            if (!registry.TryGetTypeOverride(targetType, out var typeOverride))
                return base.GetAttributes();

            return provider.GetOrCreateAttributes(targetType, parent, typeOverride);
        }

        public override TypeConverter GetConverter()
        {
            if (registry.TryGetTypeOverride(targetType, out var typeOverride) && typeOverride.TypeConverterType != null)
                return provider.GetOrCreateConverter(typeOverride.TypeConverterType);

            return base.GetConverter();
        }

        public override object GetEditor(Type editorBaseType)
        {
            if (editorBaseType != null &&
                registry.TryGetTypeOverride(targetType, out var typeOverride) &&
                typeOverride.EditorType != null &&
                editorBaseType.IsAssignableFrom(typeOverride.EditorBaseType ?? typeof(UITypeEditor)))
            {
                return provider.GetOrCreateEditor(typeOverride.EditorType);
            }

            return base.GetEditor(editorBaseType);
        }

        public override PropertyDescriptorCollection GetProperties() => GetProperties(null);

        public override PropertyDescriptorCollection GetProperties(Attribute[] attributes) =>
            provider.GetOrCreateProperties(targetType, parent, attributes);
    }
}
