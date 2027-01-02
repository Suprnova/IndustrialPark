using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.AssetEditors;

public sealed class EvilHopPhysicalTypeConverter : ExpandableObjectConverter
{
    private sealed class ConverterCache(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<(Type InterfaceType, Type OwnerComponentType, AttributeFilterKey Filter), PropertyDescriptorCollection> Properties { get; } = new();
        public ConcurrentDictionary<(PropertyDescriptorCollection BaseProperties, FrozenSet<string> HiddenProperties), PropertyDescriptorCollection> FilteredProperties { get; } = new();
    }

    private static ConverterCache cache = new(AssetMetadataRegistry.Default.Version);

    private static ConverterCache GetCache()
    {
        long currentVersion = AssetMetadataRegistry.Default.Version;
        ConverterCache current = Volatile.Read(ref cache);
        if (current != null && current.Version == currentVersion)
            return current;

        var updated = new ConverterCache(currentVersion);
        ConverterCache previous = Interlocked.CompareExchange(ref cache, updated, current);
        if (previous == current)
            return updated;

        return previous != null && previous.Version == currentVersion ? previous : updated;
    }

    internal static void ClearCache()
    {
        Volatile.Write(ref cache, new ConverterCache(AssetMetadataRegistry.Default.Version));
    }

    public override bool GetPropertiesSupported(ITypeDescriptorContext context) => true;

    public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes)
    {
        if (value == null)
            return PropertyDescriptorCollection.Empty;

        Type interfaceType = context?.PropertyDescriptor?.PropertyType;
        if (interfaceType == null || !interfaceType.IsInterface)
        {
            interfaceType = TypeDescriptor.GetProperties(value.GetType())[nameof(EvilAsset.Physical)]?.PropertyType;
        }

        if (interfaceType == null || !interfaceType.IsInterface)
            return base.GetProperties(context, value, attributes);

        Type ownerComponentType = ResolveOwnerComponentType(context, value);
        AttributeFilterKey filterKey = AttributeFilterKey.Create(attributes);
        ConverterCache currentCache = GetCache();
        PropertyDescriptorCollection baseProperties = currentCache.Properties.GetOrAdd(
            (interfaceType, ownerComponentType, filterKey),
            static (key, attrs) => BuildInterfaceProperties(key.InterfaceType, key.OwnerComponentType, attrs),
            attributes);

        return HideMissingFields(currentCache, baseProperties, ownerComponentType, context);
    }

    /// <summary>
    /// Leaves out the fields that the layout of any selected asset lacks.
    /// </summary>
    private static PropertyDescriptorCollection HideMissingFields(
        ConverterCache currentCache,
        PropertyDescriptorCollection baseProperties,
        Type ownerComponentType,
        ITypeDescriptorContext context)
    {
        FrozenSet<string> hiddenProperties = GetHiddenPhysicalProperties(ownerComponentType, context);
        if (hiddenProperties.Count == 0)
            return baseProperties;

        return currentCache.FilteredProperties.GetOrAdd(
            (baseProperties, hiddenProperties),
            static key => FilterProperties(key.BaseProperties, key.HiddenProperties));
    }

    private static FrozenSet<string> GetHiddenPhysicalProperties(Type ownerComponentType, ITypeDescriptorContext context)
    {
        object instance = context?.Instance;
        if (instance is DynamicTypeDescriptor singleDescriptor)
        {
            Type effectiveOwnerType = singleDescriptor.Component?.GetType() ?? ownerComponentType;
            return FormatProfileFieldPolicy.GetHiddenPhysicalProperties(effectiveOwnerType, singleDescriptor.FormatProfile);
        }

        if (instance is object[] selected)
        {
            bool foundDescriptor = false;
            FrozenSet<string> hidden = FrozenSet<string>.Empty;
            for (int i = 0; i < selected.Length; i++)
            {
                if (selected[i] is DynamicTypeDescriptor descriptor)
                {
                    foundDescriptor = true;
                    Type itemOwnerType = descriptor.Component?.GetType() ?? ownerComponentType;
                    FrozenSet<string> itemHidden = FormatProfileFieldPolicy.GetHiddenPhysicalProperties(itemOwnerType, descriptor.FormatProfile);
                    hidden = FormatProfileFieldPolicy.CombineHiddenProperties(hidden, itemHidden);
                }
            }

            if (foundDescriptor)
                return hidden;
        }

        if (context?.PropertyDescriptor is FormatProfilePropertyDescriptor profileProp)
        {
            if (profileProp.MultiProfiles != null)
            {
                FrozenSet<string> hidden = FrozenSet<string>.Empty;
                EvilHop.Serialization.FormatProfile[] profiles = profileProp.MultiProfiles;
                for (int i = 0; i < profiles.Length; i++)
                {
                    FrozenSet<string> itemHidden = FormatProfileFieldPolicy.GetHiddenPhysicalProperties(ownerComponentType, profiles[i]);
                    hidden = FormatProfileFieldPolicy.CombineHiddenProperties(hidden, itemHidden);
                }

                return hidden;
            }

            return FormatProfileFieldPolicy.GetHiddenPhysicalProperties(ownerComponentType, profileProp.FormatProfile);
        }

        return FrozenSet<string>.Empty;
    }

    private static PropertyDescriptorCollection FilterProperties(
        PropertyDescriptorCollection baseProperties,
        FrozenSet<string> hiddenProperties)
    {
        int count = baseProperties.Count;
        int keptCount = 0;
        for (int i = 0; i < count; i++)
        {
            if (!hiddenProperties.Contains(baseProperties[i].Name))
                keptCount++;
        }

        if (keptCount == count)
            return baseProperties;

        var filtered = new PropertyDescriptor[keptCount];
        int index = 0;
        for (int i = 0; i < count; i++)
        {
            PropertyDescriptor property = baseProperties[i];
            if (!hiddenProperties.Contains(property.Name))
                filtered[index++] = property;
        }

        return new PropertyDescriptorCollection(filtered, readOnly: true);
    }

    private static Type ResolveOwnerComponentType(ITypeDescriptorContext context, object value)
    {
        if (value is EvilAsset)
            return value.GetType();

        if (context?.Instance is EvilAsset assetInstance)
            return assetInstance.GetType();

        if (context?.Instance is ICustomTypeDescriptor customDescriptor)
        {
            object owner = customDescriptor.GetPropertyOwner(context.PropertyDescriptor);
            if (owner is EvilAsset unwrappedAsset)
                return unwrappedAsset.GetType();
            if (owner != null && !ReferenceEquals(owner, context.Instance))
                return owner.GetType();
        }

        if (context?.Instance is object[] multiInstances && multiInstances.Length > 0)
        {
            object first = multiInstances[0];
            if (first is EvilAsset firstAsset)
                return firstAsset.GetType();
            if (first is ICustomTypeDescriptor firstDescriptor)
            {
                object owner = firstDescriptor.GetPropertyOwner(context.PropertyDescriptor);
                if (owner is EvilAsset unwrappedFirst)
                    return unwrappedFirst.GetType();
            }
        }

        Type propComponentType = context?.PropertyDescriptor?.ComponentType;
        if (propComponentType != null && !propComponentType.IsInterface)
            return propComponentType;

        return value?.GetType();
    }

    private static PropertyDescriptorCollection BuildInterfaceProperties(
        Type interfaceType,
        Type ownerComponentType,
        Attribute[] attributes)
    {
        IReadOnlySet<string> ownerPropertyNames = EvilHopPhysicalPropertyPolicy.GetOwnerPropertyNames(ownerComponentType);
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var collected = new List<PropertyDescriptor>();

        var interfacesToScan = new List<Type> { interfaceType };
        interfacesToScan.AddRange(interfaceType.GetInterfaces());

        foreach (Type iface in interfacesToScan)
        {
            if (iface == typeof(EvilHop.Assets.Physical.IAsset) ||
                iface == typeof(EvilHop.Assets.Physical.IBaseAsset) ||
                iface == typeof(EvilHop.Assets.Physical.IDynamicAsset))
                continue;

            AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(iface);
            foreach (PropertyDescriptor prop in TypeDescriptor.GetProperties(iface, attributes))
            {
                if (!seenNames.Add(prop.Name))
                    continue;

                if (ownerPropertyNames != null && ownerPropertyNames.Contains(prop.Name))
                    continue;

                if (EvilHopPhysicalPropertyPolicy.ShouldSuppressProperty(interfaceType, iface, prop.Name, AssetMetadataRegistry.Default))
                    continue;

                PropertyDescriptor effectiveProp = prop;
                if (ownerComponentType != null &&
                    ownerComponentType != iface &&
                    AssetMetadataRegistry.Default.TryGetPropertyOverrideWithOwner(
                        ownerComponentType,
                        prop.Name,
                        out var ownerOverride,
                        out var ownerDeclaringType) &&
                    ownerDeclaringType != iface)
                {
                    effectiveProp = AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(
                        prop,
                        ownerOverride,
                        ownerComponentType,
                        AssetMetadataRegistry.Default);
                }

                collected.Add(effectiveProp);
            }
        }

        return new PropertyDescriptorCollection(collected.ToArray(), readOnly: true);
    }

    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(string) && value != null)
            return "(Physical)";

        return base.ConvertTo(context, culture, value, destinationType);
    }
}
