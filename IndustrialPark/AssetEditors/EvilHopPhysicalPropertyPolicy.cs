using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Deterministic structural field classification and exposure policy for EvilHop
/// <see cref="EvilHop.Assets.Asset.Physical"/> interfaces.
/// </summary>
internal static class EvilHopPhysicalPropertyPolicy
{
    private static readonly ConcurrentDictionary<Type, FrozenSet<string>> OwnerPropertyNamesCache = new();
    private static readonly ConcurrentDictionary<(Type OwnerAssetType, Type PhysicalInterfaceType), bool> NullRegistryExposedPhysicalPropertiesCache = new();
    internal static bool IsStructuralPropertyName(string propertyName)
    {
        if (string.IsNullOrEmpty(propertyName))
            return false;

        if (propertyName is "Count" or "Magic" or "Padding" or "Reserved" or "Unused" or "Length" or "Size")
            return true;

        if (propertyName.EndsWith("Count", StringComparison.Ordinal) ||
            propertyName.EndsWith("Pointer", StringComparison.Ordinal) ||
            propertyName.EndsWith("Size", StringComparison.Ordinal) ||
            propertyName.EndsWith("MaxIndex", StringComparison.Ordinal))
        {
            return true;
        }

        if (propertyName.Length > 3 &&
            propertyName.StartsWith("Num", StringComparison.Ordinal) &&
            char.IsUpper(propertyName[3]))
        {
            return true;
        }

        if (EndsWithPadDigits(propertyName))
            return true;

        return false;
    }

    internal static bool ShouldSuppressProperty(
        Type rootInterfaceType,
        Type declaringInterfaceType,
        string propertyName,
        AssetMetadataRegistry registry)
    {
        if (TryGetInterfacePropertyOverride(rootInterfaceType, declaringInterfaceType, propertyName, registry, out var propOverride) &&
            propOverride.IsBrowsable.HasValue)
        {
            return !propOverride.IsBrowsable.Value;
        }

        return IsStructuralPropertyName(propertyName);
    }

    internal static IReadOnlySet<string> GetOwnerPropertyNames(Type ownerComponentType)
    {
        if (ownerComponentType == null || ownerComponentType.IsInterface)
            return null;

        return OwnerPropertyNamesCache.GetOrAdd(ownerComponentType, static type => ComputeOwnerPropertyNames(type));
    }

    private static FrozenSet<string> ComputeOwnerPropertyNames(Type ownerComponentType)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (PropertyInfo prop in ownerComponentType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!string.Equals(prop.Name, nameof(EvilAsset.Physical), StringComparison.Ordinal))
                names.Add(prop.Name);
        }

        return names.ToFrozenSet(StringComparer.Ordinal);
    }

    internal static bool HasExposedPhysicalProperties(
        Type ownerAssetType,
        Type physicalInterfaceType,
        AssetMetadataRegistry registry)
    {
        if (ownerAssetType == null || physicalInterfaceType == null || !physicalInterfaceType.IsInterface)
            return false;

        if (physicalInterfaceType == typeof(EvilHop.Assets.Physical.IAsset) ||
            physicalInterfaceType == typeof(EvilHop.Assets.Physical.IBaseAsset) ||
            physicalInterfaceType == typeof(EvilHop.Assets.Physical.IDynamicAsset))
        {
            return false;
        }

        if (registry == null)
        {
            return NullRegistryExposedPhysicalPropertiesCache.GetOrAdd(
                (ownerAssetType, physicalInterfaceType),
                static key => ComputeHasExposedPhysicalProperties(key.OwnerAssetType, key.PhysicalInterfaceType, registry: null));
        }

        return registry.GetProviderCache().ExposedPhysicalProperties.GetOrAdd(
            (ownerAssetType, physicalInterfaceType),
            static (key, reg) => ComputeHasExposedPhysicalProperties(key.OwnerAssetType, key.PhysicalInterfaceType, reg),
            registry);
    }

    private static bool ComputeHasExposedPhysicalProperties(
        Type ownerAssetType,
        Type physicalInterfaceType,
        AssetMetadataRegistry registry)
    {
        IReadOnlySet<string> ownerPropertyNames = GetOwnerPropertyNames(ownerAssetType);
        var seenNames = new HashSet<string>(StringComparer.Ordinal);

        var interfacesToScan = new List<Type> { physicalInterfaceType };
        interfacesToScan.AddRange(physicalInterfaceType.GetInterfaces());

        foreach (Type iface in interfacesToScan)
        {
            if (iface == typeof(EvilHop.Assets.Physical.IAsset) ||
                iface == typeof(EvilHop.Assets.Physical.IBaseAsset) ||
                iface == typeof(EvilHop.Assets.Physical.IDynamicAsset))
            {
                continue;
            }

            foreach (PropertyInfo prop in iface.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!seenNames.Add(prop.Name))
                    continue;

                if (ownerPropertyNames != null && ownerPropertyNames.Contains(prop.Name))
                    continue;

                if (ShouldSuppressProperty(physicalInterfaceType, iface, prop.Name, registry))
                    continue;

                TryGetInterfacePropertyOverride(physicalInterfaceType, iface, prop.Name, registry, out var propOverride);

                bool isBrowsable = propOverride?.IsBrowsable ??
                    (prop.GetCustomAttribute<BrowsableAttribute>()?.Browsable ?? true);
                if (!isBrowsable)
                    continue;

                bool canWrite = prop.CanWrite && prop.SetMethod != null && prop.SetMethod.IsPublic;
                if (!canWrite)
                    continue;

                bool isReadOnly = propOverride?.IsReadOnly ??
                    (prop.GetCustomAttribute<ReadOnlyAttribute>()?.IsReadOnly ?? false);
                if (isReadOnly)
                    continue;

                return true;
            }
        }

        return false;
    }

    private static bool TryGetInterfacePropertyOverride(
        Type rootInterfaceType,
        Type declaringInterfaceType,
        string propertyName,
        AssetMetadataRegistry registry,
        out PropertyMetadataOverride propertyOverride)
    {
        if (registry == null)
        {
            propertyOverride = null;
            return false;
        }

        if (rootInterfaceType != null &&
            registry.TryGetPropertyOverride(rootInterfaceType, propertyName, out propertyOverride))
        {
            return true;
        }

        if (declaringInterfaceType != null &&
            declaringInterfaceType != rootInterfaceType &&
            registry.TryGetPropertyOverride(declaringInterfaceType, propertyName, out propertyOverride))
        {
            return true;
        }

        propertyOverride = null;
        return false;
    }

    private static bool EndsWithPadDigits(string name)
    {
        int i = name.Length - 1;
        if (i < 3 || !char.IsDigit(name[i]))
            return false;

        while (i >= 0 && char.IsDigit(name[i]))
            i--;

        return i >= 2 &&
            name[i - 2] == 'P' &&
            name[i - 1] == 'a' &&
            name[i] == 'd';
    }
}
