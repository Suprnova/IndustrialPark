using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;

namespace IndustrialPark.AssetEditors;

internal static class AssetReferenceMetadataResolver
{
    private static readonly ConcurrentDictionary<PropertyInfo, AssetMetadataRegistry.ResolvedEffectiveReferenceFlags> FallbackPropertyAttributeFlagsCache = new();
    private static readonly ConcurrentDictionary<(Type LookupType, string PropertyName), PropertyInfo> LookupPropertyCache = new();

    internal static AssetMetadataRegistry.ResolvedEffectiveReferenceFlags ResolveEffectiveFlags(
        Type targetType,
        Type viewType,
        PropertyInfo property,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return default;

        AssetMetadataRegistry effectiveRegistry = registry ?? AssetMetadataRegistry.Default;
        AssetMetadataRegistry.ProviderCache cache = effectiveRegistry.GetProviderCache();
        return cache.ResolvedEffectivePropertyInfoFlags.GetOrAdd(
            (targetType, viewType, property),
            static (key, reg) => ComputeEffectiveFlags(key.TargetType, key.ViewType, key.Property.Name, key.Property, reg),
            effectiveRegistry);
    }

    internal static AssetMetadataRegistry.ResolvedEffectiveReferenceFlags ResolveEffectiveFlags(
        Type targetType,
        Type viewType,
        string propertyName,
        AssetMetadataRegistry registry = null)
    {
        if (string.IsNullOrEmpty(propertyName))
            return default;

        AssetMetadataRegistry effectiveRegistry = registry ?? AssetMetadataRegistry.Default;
        AssetMetadataRegistry.ProviderCache cache = effectiveRegistry.GetProviderCache();
        return cache.ResolvedEffectiveNamedPropertyFlags.GetOrAdd(
            (targetType, viewType, propertyName),
            static (key, reg) => ComputeEffectiveFlags(key.TargetType, key.ViewType, key.PropertyName, property: null, reg),
            effectiveRegistry);
    }

    public static bool IsValidReferenceRequired(
        Type targetType,
        Type viewType,
        PropertyInfo property,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        return ResolveEffectiveFlags(targetType, viewType, property, registry).IsValidReferenceRequired;
    }

    public static bool IsValidReferenceRequired(
        Type targetType,
        Type viewType,
        string propertyName,
        PropertyInfo property = null,
        AssetMetadataRegistry registry = null)
    {
        if (string.IsNullOrEmpty(propertyName))
            return false;

        if (property == null)
            return ResolveEffectiveFlags(targetType, viewType, propertyName, registry).IsValidReferenceRequired;

        if (string.Equals(propertyName, property.Name, StringComparison.Ordinal))
            return ResolveEffectiveFlags(targetType, viewType, property, registry).IsValidReferenceRequired;

        AssetMetadataRegistry.ResolvedPropertyReferenceFlags registered = ResolveRegisteredFlags(
            targetType,
            viewType,
            propertyName,
            registry ?? AssetMetadataRegistry.Default);
        return registered.IsValidReferenceRequired ?? GetFallbackPropertyAttributeFlags(property).IsValidReferenceRequired;
    }

    public static bool IsValidReferenceRequired(
        PropertyDescriptor property,
        AttributeCollection attributes = null,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        Type targetType = AssetTypeDescriptionProvider.GetOverlayTargetType(property) ?? property.ComponentType;
        bool? registered = ResolveRegisteredFlags(
            targetType,
            property.ComponentType,
            property.Name,
            registry ?? AssetMetadataRegistry.Default).IsValidReferenceRequired;
        if (registered.HasValue)
            return registered.Value;

        AttributeCollection effectiveAttributes = attributes ?? property.Attributes;
        if (effectiveAttributes?[typeof(ValidReferenceRequiredAttribute)] == null)
            return false;

        // TypeDescriptor merges base property attributes even when AttributeUsage.Inherited is false.
        // Preserves legacy AssetTRIG.Model so it never inherits EntityAsset.Model's [ValidReferenceRequired].
        PropertyInfo declaration = GetCachedProperty(property.ComponentType, property.Name);
        return declaration == null || GetFallbackPropertyAttributeFlags(declaration).IsValidReferenceRequired;
    }

    public static bool IgnoreVerification(
        Type targetType,
        Type viewType,
        PropertyInfo property,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        return ResolveEffectiveFlags(targetType, viewType, property, registry).IgnoreVerification;
    }

    public static bool IgnoreVerification(
        Type targetType,
        Type viewType,
        string propertyName,
        PropertyInfo property = null,
        AssetMetadataRegistry registry = null)
    {
        if (string.IsNullOrEmpty(propertyName))
            return false;

        if (property == null)
            return ResolveEffectiveFlags(targetType, viewType, propertyName, registry).IgnoreVerification;

        if (string.Equals(propertyName, property.Name, StringComparison.Ordinal))
            return ResolveEffectiveFlags(targetType, viewType, property, registry).IgnoreVerification;

        AssetMetadataRegistry.ResolvedPropertyReferenceFlags registered = ResolveRegisteredFlags(
            targetType,
            viewType,
            propertyName,
            registry ?? AssetMetadataRegistry.Default);
        return registered.IgnoreVerification ?? GetFallbackPropertyAttributeFlags(property).IgnoreVerification;
    }

    public static bool IgnoreReferenceDisplay(
        Type targetType,
        Type viewType,
        PropertyInfo property,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        return ResolveEffectiveFlags(targetType, viewType, property, registry).IgnoreReferenceDisplay;
    }

    public static bool IgnoreReferenceDisplay(
        PropertyDescriptor property,
        AttributeCollection attributes = null,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        Type targetType = AssetTypeDescriptionProvider.GetOverlayTargetType(property) ?? property.ComponentType;
        bool? registered = ResolveRegisteredFlags(
            targetType,
            property.ComponentType,
            property.Name,
            registry ?? AssetMetadataRegistry.Default).IgnoreReferenceDisplay;
        if (registered.HasValue)
            return registered.Value;

        AttributeCollection effectiveAttributes = attributes ?? property.Attributes;
        return effectiveAttributes?[typeof(IgnoreReferenceDisplayAttribute)] != null;
    }

    public static bool IsAssetReference(
        Type targetType,
        Type viewType,
        PropertyInfo property,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        return ResolveEffectiveFlags(targetType, viewType, property, registry).IsAssetReference;
    }

    public static bool IsAssetReference(
        PropertyDescriptor property,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        Type targetType = AssetTypeDescriptionProvider.GetOverlayTargetType(property) ?? property.ComponentType;
        bool? registered = ResolveRegisteredFlags(
            targetType,
            property.ComponentType,
            property.Name,
            registry ?? AssetMetadataRegistry.Default).IsAssetReference;
        return registered ?? false;
    }

    private static AssetMetadataRegistry.ResolvedEffectiveReferenceFlags ComputeEffectiveFlags(
        Type targetType,
        Type viewType,
        string propertyName,
        PropertyInfo property,
        AssetMetadataRegistry registry)
    {
        AssetMetadataRegistry.ResolvedPropertyReferenceFlags registered = ResolveRegisteredFlags(
            targetType,
            viewType,
            propertyName,
            registry);

        bool isAssetReference = registered.IsAssetReference ?? false;

        if (registered.IsValidReferenceRequired.HasValue
            && registered.IgnoreVerification.HasValue
            && registered.IgnoreReferenceDisplay.HasValue)
        {
            return new AssetMetadataRegistry.ResolvedEffectiveReferenceFlags(
                registered.IsValidReferenceRequired.Value,
                registered.IgnoreVerification.Value,
                registered.IgnoreReferenceDisplay.Value,
                isAssetReference);
        }

        PropertyInfo effectiveProperty = property ?? GetCachedProperty(targetType ?? viewType, propertyName);
        AssetMetadataRegistry.ResolvedEffectiveReferenceFlags fallback = effectiveProperty != null
            ? GetFallbackPropertyAttributeFlags(effectiveProperty)
            : default;

        return new AssetMetadataRegistry.ResolvedEffectiveReferenceFlags(
            registered.IsValidReferenceRequired ?? fallback.IsValidReferenceRequired,
            registered.IgnoreVerification ?? fallback.IgnoreVerification,
            registered.IgnoreReferenceDisplay ?? fallback.IgnoreReferenceDisplay,
            isAssetReference);
    }

    private static AssetMetadataRegistry.ResolvedPropertyReferenceFlags ResolveRegisteredFlags(
        Type targetType,
        Type viewType,
        string propertyName,
        AssetMetadataRegistry registry)
    {
        AssetMetadataRegistry.ResolvedPropertyReferenceFlags targetFlags = targetType != null
            ? registry.ResolvePropertyReferenceFlags(targetType, propertyName)
            : default;

        if (viewType == null || viewType == targetType)
            return targetFlags;

        if (targetFlags.IsValidReferenceRequired.HasValue
            && targetFlags.IgnoreVerification.HasValue
            && targetFlags.IgnoreReferenceDisplay.HasValue
            && targetFlags.IsAssetReference.HasValue)
        {
            return targetFlags;
        }

        AssetMetadataRegistry.ResolvedPropertyReferenceFlags viewFlags = registry.ResolvePropertyReferenceFlags(viewType, propertyName);
        return new AssetMetadataRegistry.ResolvedPropertyReferenceFlags(
            targetFlags.IsValidReferenceRequired ?? viewFlags.IsValidReferenceRequired,
            targetFlags.IgnoreVerification ?? viewFlags.IgnoreVerification,
            targetFlags.IgnoreReferenceDisplay ?? viewFlags.IgnoreReferenceDisplay,
            targetFlags.IsAssetReference ?? viewFlags.IsAssetReference);
    }

    private static PropertyInfo GetCachedProperty(Type lookupType, string propertyName)
    {
        if (lookupType == null || string.IsNullOrEmpty(propertyName))
            return null;

        return LookupPropertyCache.GetOrAdd(
            (lookupType, propertyName),
            static key => key.LookupType.GetProperty(key.PropertyName));
    }

    private static AssetMetadataRegistry.ResolvedEffectiveReferenceFlags GetFallbackPropertyAttributeFlags(PropertyInfo property) =>
        FallbackPropertyAttributeFlagsCache.GetOrAdd(property, static prop => new AssetMetadataRegistry.ResolvedEffectiveReferenceFlags(
            prop.IsDefined(typeof(ValidReferenceRequiredAttribute), inherit: false),
            prop.GetCustomAttribute<IgnoreVerificationAttribute>() != null,
            prop.GetCustomAttribute<IgnoreReferenceDisplayAttribute>() != null));
}
