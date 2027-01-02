using System;
using System.Collections.Concurrent;

namespace IndustrialPark.AssetEditors;

internal static class AssetMetadataHierarchyResolver
{
    private delegate bool PropertyOverrideExtractor<TValue>(PropertyMetadataOverride propertyOverride, out TValue value);

    private struct MostSpecificInterfaceCandidate<TValue>
    {
        public Type InterfaceType;
        public TValue Value;
        public bool HasValue;

        public void Consider(Type candidateInterface, TValue candidateValue)
        {
            if (InterfaceType == null || InterfaceType.IsAssignableFrom(candidateInterface))
            {
                InterfaceType = candidateInterface;
                Value = candidateValue;
                HasValue = true;
            }
        }
    }

    private static readonly ConcurrentDictionary<Type, Type[]> TypeInterfacesCache = new();

    private static Type[] GetCachedInterfaces(Type type) =>
        TypeInterfacesCache.GetOrAdd(type, static t => t.GetInterfaces());

    internal static bool TryGetTypeOverride(
        ConcurrentDictionary<Type, TypeMetadataOverride> typeOverrides,
        Type type,
        out TypeMetadataOverride typeOverride)
    {
        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.TryGetValue(current, out var candidate) &&
                (candidate.TypeConverterType != null || candidate.EditorType != null))
            {
                if (current != type &&
                    candidate.TypeConverterType != null &&
                    typeof(IEvilHopPolymorphicSubtypeConverter).IsAssignableFrom(candidate.TypeConverterType))
                {
                    continue;
                }

                typeOverride = candidate;
                return true;
            }
        }

        typeOverride = null;
        return false;
    }

    internal static bool TryGetPropertyOverrideWithOwner(
        ConcurrentDictionary<Type, TypeMetadataOverride> typeOverrides,
        Type type,
        string propertyName,
        out PropertyMetadataOverride propertyOverride,
        out Type declaringOverrideType)
    {
        return TryResolvePropertyOverride(
            typeOverrides,
            type,
            propertyName,
            static (PropertyMetadataOverride propOverride, out PropertyMetadataOverride value) =>
            {
                value = propOverride;
                return true;
            },
            out propertyOverride,
            out declaringOverrideType);
    }

    internal static AssetMetadataRegistry.ResolvedPropertyReferenceFlags ComputePropertyReferenceFlags(
        ConcurrentDictionary<Type, TypeMetadataOverride> typeOverrides,
        Type type,
        string propertyName)
    {
        bool? isValidReferenceRequired = null;
        bool? ignoreVerification = null;
        bool? ignoreReferenceDisplay = null;
        bool? isAssetReference = null;

        for (Type current = type; current != null; current = current.BaseType)
        {
            if (TryGetDeclaredPropertyOverride(typeOverrides, current, propertyName, out var propOverride))
            {
                if (!isValidReferenceRequired.HasValue && propOverride.IsValidReferenceRequired.HasValue)
                    isValidReferenceRequired = propOverride.IsValidReferenceRequired.Value;
                if (!ignoreVerification.HasValue && propOverride.IgnoreVerification.HasValue)
                    ignoreVerification = propOverride.IgnoreVerification.Value;
                if (!ignoreReferenceDisplay.HasValue && propOverride.IgnoreReferenceDisplay.HasValue)
                    ignoreReferenceDisplay = propOverride.IgnoreReferenceDisplay.Value;
                if (!isAssetReference.HasValue && propOverride.IsAssetReference.HasValue)
                    isAssetReference = propOverride.IsAssetReference.Value;

                if (isValidReferenceRequired.HasValue
                    && ignoreVerification.HasValue
                    && ignoreReferenceDisplay.HasValue
                    && isAssetReference.HasValue)
                {
                    return new AssetMetadataRegistry.ResolvedPropertyReferenceFlags(
                        isValidReferenceRequired,
                        ignoreVerification,
                        ignoreReferenceDisplay,
                        isAssetReference);
                }
            }
        }

        var ifaceRequired = new MostSpecificInterfaceCandidate<bool>();
        var ifaceIgnoreVerification = new MostSpecificInterfaceCandidate<bool>();
        var ifaceIgnoreReferenceDisplay = new MostSpecificInterfaceCandidate<bool>();
        var ifaceIsAssetReference = new MostSpecificInterfaceCandidate<bool>();

        foreach (Type iface in GetCachedInterfaces(type))
        {
            if (!TryGetDeclaredPropertyOverride(typeOverrides, iface, propertyName, out var propOverride))
                continue;

            if (!isValidReferenceRequired.HasValue && propOverride.IsValidReferenceRequired.HasValue)
                ifaceRequired.Consider(iface, propOverride.IsValidReferenceRequired.Value);

            if (!ignoreVerification.HasValue && propOverride.IgnoreVerification.HasValue)
                ifaceIgnoreVerification.Consider(iface, propOverride.IgnoreVerification.Value);

            if (!ignoreReferenceDisplay.HasValue && propOverride.IgnoreReferenceDisplay.HasValue)
                ifaceIgnoreReferenceDisplay.Consider(iface, propOverride.IgnoreReferenceDisplay.Value);

            if (!isAssetReference.HasValue && propOverride.IsAssetReference.HasValue)
                ifaceIsAssetReference.Consider(iface, propOverride.IsAssetReference.Value);
        }

        return new AssetMetadataRegistry.ResolvedPropertyReferenceFlags(
            isValidReferenceRequired ?? (ifaceRequired.HasValue ? ifaceRequired.Value : null),
            ignoreVerification ?? (ifaceIgnoreVerification.HasValue ? ifaceIgnoreVerification.Value : null),
            ignoreReferenceDisplay ?? (ifaceIgnoreReferenceDisplay.HasValue ? ifaceIgnoreReferenceDisplay.Value : null),
            isAssetReference ?? (ifaceIsAssetReference.HasValue ? ifaceIsAssetReference.Value : null));
    }

    internal static bool? ResolvePropertyFlag(
        ConcurrentDictionary<Type, TypeMetadataOverride> typeOverrides,
        Type type,
        string propertyName,
        Func<PropertyMetadataOverride, bool?> selector)
    {
        if (selector == null)
            return null;

        bool found = TryResolvePropertyOverride(
            typeOverrides,
            type,
            propertyName,
            (PropertyMetadataOverride propOverride, out bool flagValue) =>
            {
                bool? selected = selector(propOverride);
                if (selected.HasValue)
                {
                    flagValue = selected.Value;
                    return true;
                }

                flagValue = default;
                return false;
            },
            out bool resolved,
            out _);

        return found ? resolved : null;
    }

    internal static bool HasAnyOverrideForTypeHierarchy(
        ConcurrentDictionary<Type, TypeMetadataOverride> typeOverrides,
        Type type)
    {
        if (type == null)
            return false;

        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.ContainsKey(current))
                return true;
        }

        foreach (Type iface in GetCachedInterfaces(type))
        {
            if (typeOverrides.ContainsKey(iface))
                return true;
        }

        return false;
    }

    private static bool TryResolvePropertyOverride<TValue>(
        ConcurrentDictionary<Type, TypeMetadataOverride> typeOverrides,
        Type type,
        string propertyName,
        PropertyOverrideExtractor<TValue> extractor,
        out TValue value,
        out Type declaringOverrideType)
    {
        if (type == null || string.IsNullOrEmpty(propertyName))
        {
            value = default;
            declaringOverrideType = null;
            return false;
        }

        for (Type current = type; current != null; current = current.BaseType)
        {
            if (TryGetDeclaredPropertyOverride(typeOverrides, current, propertyName, out var propOverride) &&
                extractor(propOverride, out value))
            {
                declaringOverrideType = current;
                return true;
            }
        }

        var bestInterface = new MostSpecificInterfaceCandidate<TValue>();
        foreach (Type iface in GetCachedInterfaces(type))
        {
            if (TryGetDeclaredPropertyOverride(typeOverrides, iface, propertyName, out var propOverride) &&
                extractor(propOverride, out var candidateValue))
            {
                bestInterface.Consider(iface, candidateValue);
            }
        }

        if (bestInterface.HasValue)
        {
            value = bestInterface.Value;
            declaringOverrideType = bestInterface.InterfaceType;
            return true;
        }

        value = default;
        declaringOverrideType = null;
        return false;
    }

    private static bool TryGetDeclaredPropertyOverride(
        ConcurrentDictionary<Type, TypeMetadataOverride> typeOverrides,
        Type ownerType,
        string propertyName,
        out PropertyMetadataOverride propertyOverride)
    {
        if (typeOverrides.TryGetValue(ownerType, out var candidate) &&
            candidate.Properties.TryGetValue(propertyName, out propertyOverride))
        {
            return true;
        }

        propertyOverride = null;
        return false;
    }
}
