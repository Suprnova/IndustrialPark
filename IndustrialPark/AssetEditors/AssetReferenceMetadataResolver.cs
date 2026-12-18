using IndustrialPark.Assets;
using System;
using System.ComponentModel;
using System.Reflection;

namespace IndustrialPark;

internal static class AssetReferenceMetadataResolver
{
    public static bool IsValidReferenceRequired(
        Type targetType,
        Type viewType,
        PropertyInfo property,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        return IsValidReferenceRequired(targetType, viewType, property.Name, property, registry);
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

        bool? registered = ResolveFlag(
            targetType,
            viewType,
            propertyName,
            registry ?? AssetMetadataRegistry.Default,
            static o => o.IsValidReferenceRequired);
        if (registered.HasValue)
            return registered.Value;

        if (property != null)
            return property.IsDefined(typeof(ValidReferenceRequiredAttribute), inherit: false);

        Type lookupType = targetType ?? viewType;
        return lookupType?.GetProperty(propertyName) is PropertyInfo declaration
            && declaration.IsDefined(typeof(ValidReferenceRequiredAttribute), inherit: false);
    }

    public static bool IsValidReferenceRequired(
        PropertyDescriptor property,
        AttributeCollection attributes = null,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        Type targetType = AssetTypeDescriptionProvider.GetOverlayTargetType(property) ?? property.ComponentType;
        bool? registered = ResolveFlag(
            targetType,
            property.ComponentType,
            property.Name,
            registry ?? AssetMetadataRegistry.Default,
            static o => o.IsValidReferenceRequired);
        if (registered.HasValue)
            return registered.Value;

        AttributeCollection effectiveAttributes = attributes ?? property.Attributes;
        if (effectiveAttributes?[typeof(ValidReferenceRequiredAttribute)] == null)
            return false;

        // TypeDescriptor merges base property attributes even when AttributeUsage.Inherited is false.
        // Preserves legacy AssetTRIG.Model so it never inherits EntityAsset.Model's [ValidReferenceRequired].
        return property.ComponentType?.GetProperty(property.Name) is not PropertyInfo declaration
            || declaration.IsDefined(typeof(ValidReferenceRequiredAttribute), inherit: false);
    }

    public static bool IgnoreVerification(
        Type targetType,
        Type viewType,
        PropertyInfo property,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        return IgnoreVerification(targetType, viewType, property.Name, property, registry);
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

        bool? registered = ResolveFlag(
            targetType,
            viewType,
            propertyName,
            registry ?? AssetMetadataRegistry.Default,
            static o => o.IgnoreVerification);
        if (registered.HasValue)
            return registered.Value;

        if (property != null)
            return property.GetCustomAttribute<IgnoreVerificationAttribute>() != null;

        Type lookupType = targetType ?? viewType;
        return lookupType?.GetProperty(propertyName)?.GetCustomAttribute<IgnoreVerificationAttribute>() != null;
    }

    public static bool IgnoreReferenceDisplay(
        Type targetType,
        Type viewType,
        PropertyInfo property,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        bool? registered = ResolveFlag(
            targetType,
            viewType,
            property.Name,
            registry ?? AssetMetadataRegistry.Default,
            static o => o.IgnoreReferenceDisplay);
        if (registered.HasValue)
            return registered.Value;

        return property.GetCustomAttribute<IgnoreReferenceDisplayAttribute>() != null;
    }

    public static bool IgnoreReferenceDisplay(
        PropertyDescriptor property,
        AttributeCollection attributes = null,
        AssetMetadataRegistry registry = null)
    {
        if (property == null)
            return false;

        Type targetType = AssetTypeDescriptionProvider.GetOverlayTargetType(property) ?? property.ComponentType;
        bool? registered = ResolveFlag(
            targetType,
            property.ComponentType,
            property.Name,
            registry ?? AssetMetadataRegistry.Default,
            static o => o.IgnoreReferenceDisplay);
        if (registered.HasValue)
            return registered.Value;

        AttributeCollection effectiveAttributes = attributes ?? property.Attributes;
        return effectiveAttributes?[typeof(IgnoreReferenceDisplayAttribute)] != null;
    }

    private static bool? ResolveFlag(
        Type targetType,
        Type viewType,
        string propertyName,
        AssetMetadataRegistry registry,
        Func<PropertyMetadataOverride, bool?> selector)
    {
        if (targetType != null)
        {
            bool? targetDecision = registry.ResolvePropertyFlag(targetType, propertyName, selector);
            if (targetDecision.HasValue)
                return targetDecision.Value;
        }

        if (viewType != null && viewType != targetType)
        {
            bool? viewDecision = registry.ResolvePropertyFlag(viewType, propertyName, selector);
            if (viewDecision.HasValue)
                return viewDecision.Value;
        }

        return null;
    }
}
