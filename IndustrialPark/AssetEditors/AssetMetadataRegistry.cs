using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Threading;

namespace IndustrialPark;

public sealed class PropertyMetadataOverride
{
    public string Category { get; init; }
    public string DisplayName { get; init; }
    public string Description { get; init; }
    public bool? IsBrowsable { get; init; }
    public bool? IsReadOnly { get; init; }
    public Type TypeConverterType { get; init; }
    public Type EditorType { get; init; }
    public Type EditorBaseType { get; init; } = typeof(UITypeEditor);
    public Attribute[] AdditionalAttributes { get; init; }
}

public sealed class TypeMetadataOverride
{
    public Type TypeConverterType { get; set; }
    public Type EditorType { get; set; }
    public Type EditorBaseType { get; set; } = typeof(UITypeEditor);
    public ConcurrentDictionary<string, PropertyMetadataOverride> Properties { get; } = new(StringComparer.Ordinal);
}

public sealed class AssetMetadataRegistry
{
    public static AssetMetadataRegistry Default { get; } = new();

    private readonly ConcurrentDictionary<Type, TypeMetadataOverride> typeOverrides = new();
    private long version;

    internal long Version => Volatile.Read(ref version);

    public void RegisterType(Type type, Type typeConverterType = null, Type editorType = null, Type editorBaseType = null)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));

        var entry = typeOverrides.GetOrAdd(type, static _ => new TypeMetadataOverride());
        if (typeConverterType != null)
            entry.TypeConverterType = typeConverterType;
        if (editorType != null)
        {
            entry.EditorType = editorType;
            entry.EditorBaseType = editorBaseType ?? typeof(UITypeEditor);
        }

        Interlocked.Increment(ref version);
        DynamicTypeDescriptor.ClearTypeMetadataCache();
        EvilHopPhysicalTypeConverter.ClearCache();
        AssetReferenceStateCache.ClearSegmentDescriptorCache();
        TypeDescriptor.Refresh(type);
    }

    public void RegisterProperty(Type type, string propertyName, PropertyMetadataOverride metadata)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));
        if (string.IsNullOrEmpty(propertyName))
            throw new ArgumentException("Property name is required.", nameof(propertyName));
        if (metadata == null)
            throw new ArgumentNullException(nameof(metadata));

        var entry = typeOverrides.GetOrAdd(type, static _ => new TypeMetadataOverride());
        entry.Properties[propertyName] = metadata;
        Interlocked.Increment(ref version);
        DynamicTypeDescriptor.ClearTypeMetadataCache();
        EvilHopPhysicalTypeConverter.ClearCache();
        AssetReferenceStateCache.ClearSegmentDescriptorCache();
        TypeDescriptor.Refresh(type);
    }

    public bool TryGetTypeOverride(Type type, out TypeMetadataOverride typeOverride)
    {
        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.TryGetValue(current, out var candidate) &&
                (candidate.TypeConverterType != null || candidate.EditorType != null))
            {
                typeOverride = candidate;
                return true;
            }
        }

        typeOverride = null;
        return false;
    }

    public bool TryGetPropertyOverride(Type type, string propertyName, out PropertyMetadataOverride propertyOverride) =>
        TryGetPropertyOverrideWithOwner(type, propertyName, out propertyOverride, out _);

    internal bool TryGetPropertyOverrideWithOwner(
        Type type,
        string propertyName,
        out PropertyMetadataOverride propertyOverride,
        out Type declaringOverrideType)
    {
        if (type == null || string.IsNullOrEmpty(propertyName))
        {
            propertyOverride = null;
            declaringOverrideType = null;
            return false;
        }

        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.TryGetValue(current, out var candidate) &&
                candidate.Properties.TryGetValue(propertyName, out propertyOverride))
            {
                declaringOverrideType = current;
                return true;
            }
        }

        propertyOverride = null;
        declaringOverrideType = null;
        return false;
    }

    public bool HasAnyOverrideForTypeHierarchy(Type type)
    {
        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.ContainsKey(current))
                return true;
        }
        return false;
    }
}
