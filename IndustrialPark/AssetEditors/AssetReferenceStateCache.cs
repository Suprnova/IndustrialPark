using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using System.Windows.Forms;

namespace IndustrialPark;

internal sealed class AssetReferenceStateCache
{
    private readonly Func<uint, bool, AssetReferencePropertyGrid.ReferenceState> stateResolver;
    private readonly Dictionary<string, AssetReferencePropertyGrid.ReferenceState> cache = new(StringComparer.Ordinal);
    private readonly List<string> pathBuffer = [];
    private readonly StringBuilder keyBuilder = new();

    public AssetReferenceStateCache(
        Func<uint, bool, AssetReferencePropertyGrid.ReferenceState> stateResolver = null)
    {
        this.stateResolver = stateResolver ?? AssetReferencePropertyGrid.GetReferenceState;
    }

    public long SelectionGeneration { get; private set; }
    public long ReferenceGeneration { get; private set; }
    public long ValueGeneration { get; private set; }
    public int CachedEntryCount => cache.Count;

    public void InvalidateSelection()
    {
        SelectionGeneration++;
        cache.Clear();
    }

    public void InvalidatePropertyValues()
    {
        ValueGeneration++;
        cache.Clear();
    }

    public void InvalidateReferences()
    {
        ReferenceGeneration++;
        cache.Clear();
    }

    public IReadOnlyList<string> BuildPropertyPath(GridItem item)
    {
        pathBuffer.Clear();
        for (GridItem current = item; current != null; current = current.Parent)
        {
            if (current.PropertyDescriptor != null)
                pathBuffer.Add(current.PropertyDescriptor.Name);
        }
        pathBuffer.Reverse();
        return pathBuffer;
    }

    public AssetReferencePropertyGrid.ReferenceState GetOrResolveSingleValue(
        PropertyDescriptor itemProperty,
        IReadOnlyList<string> propertyPath,
        object itemValue)
    {
        return GetOrResolveSingleValue(itemProperty, propertyPath, itemValue, out _);
    }

    public AssetReferencePropertyGrid.ReferenceState GetOrResolveSingleValue(
        PropertyDescriptor itemProperty,
        IReadOnlyList<string> propertyPath,
        object itemValue,
        out bool cacheHit)
    {
        cacheHit = false;

        if (itemProperty == null || !AssetReferencePropertyGrid.IsAssetReferenceType(itemProperty.PropertyType))
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        AttributeCollection attributes = itemProperty.Attributes;
        if (attributes[typeof(IgnoreReferenceDisplayAttribute)] != null)
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        if (!AssetReferencePropertyGrid.TryGetAssetIdValue(itemValue, out uint rawId))
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        bool required = AssetReferencePropertyGrid.IsValidReferenceRequired(itemProperty, attributes);
        string cacheKey = BuildSingleValueCacheKey(itemProperty, required, propertyPath, rawId);
        if (cache.TryGetValue(cacheKey, out AssetReferencePropertyGrid.ReferenceState cachedState))
        {
            cacheHit = true;
            return cachedState;
        }

        AssetReferencePropertyGrid.ReferenceState resolved = stateResolver(rawId, required);
        cache[cacheKey] = resolved;
        return resolved;
    }

    public AssetReferencePropertyGrid.ReferenceState GetOrResolve(
        PropertyDescriptor itemProperty,
        IReadOnlyList<string> propertyPath,
        IEnumerable<object> selectedObjects)
    {
        return GetOrResolve(itemProperty, propertyPath, selectedObjects, out _);
    }

    public AssetReferencePropertyGrid.ReferenceState GetOrResolve(
        PropertyDescriptor itemProperty,
        IReadOnlyList<string> propertyPath,
        IEnumerable<object> selectedObjects,
        out bool cacheHit)
    {
        cacheHit = false;

        if (itemProperty == null || !AssetReferencePropertyGrid.IsAssetReferenceType(itemProperty.PropertyType))
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        AttributeCollection attributes = itemProperty.Attributes;
        if (attributes[typeof(IgnoreReferenceDisplayAttribute)] != null)
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        if (selectedObjects == null || propertyPath == null || propertyPath.Count == 0)
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        bool required = AssetReferencePropertyGrid.IsValidReferenceRequired(itemProperty, attributes);
        string cacheKey = BuildCacheKey(itemProperty, required, propertyPath);
        if (cache.TryGetValue(cacheKey, out AssetReferencePropertyGrid.ReferenceState cachedState))
        {
            cacheHit = true;
            return cachedState;
        }

        AssetReferencePropertyGrid.ReferenceState resolved = ResolveAcrossSelectedObjects(propertyPath, selectedObjects, required);
        cache[cacheKey] = resolved;
        return resolved;
    }

    private AssetReferencePropertyGrid.ReferenceState ResolveAcrossSelectedObjects(
        IReadOnlyList<string> propertyPath,
        IEnumerable<object> selectedObjects,
        bool required)
    {
        AssetReferencePropertyGrid.ReferenceState state = AssetReferencePropertyGrid.ReferenceState.Normal;
        foreach (object selected in selectedObjects)
        {
            object value = selected;
            for (int i = 0; i < propertyPath.Count; i++)
            {
                if (value == null)
                    break;

                string name = propertyPath[i];
                PropertyDescriptor property = TypeDescriptor.GetProperties(value)[name]
                    ?? TypeDescriptor.GetConverter(value).GetProperties(value)?[name];
                if (property == null)
                {
                    value = null;
                    break;
                }

                object owner = value is ICustomTypeDescriptor descriptor ? descriptor.GetPropertyOwner(property) : value;
                value = property.GetValue(owner);
            }

            if (AssetReferencePropertyGrid.TryGetAssetIdValue(value, out uint reference))
            {
                AssetReferencePropertyGrid.ReferenceState currentState = stateResolver(reference, required);
                if (currentState == AssetReferencePropertyGrid.ReferenceState.RequiredZero)
                    return currentState;
                if (currentState == AssetReferencePropertyGrid.ReferenceState.NotLoaded)
                    state = currentState;
            }
        }

        return state;
    }

    private string BuildSingleValueCacheKey(PropertyDescriptor itemProperty, bool required, IReadOnlyList<string> propertyPath, uint rawId)
    {
        keyBuilder.Clear();
        keyBuilder.Append('S');
        keyBuilder.Append('\u001F');
        keyBuilder.Append(itemProperty.ComponentType?.FullName ?? string.Empty);
        keyBuilder.Append('\u001F');
        keyBuilder.Append(itemProperty.Name ?? string.Empty);
        keyBuilder.Append('\u001F');
        keyBuilder.Append(required ? '1' : '0');
        keyBuilder.Append('\u001F');
        keyBuilder.Append(rawId);
        if (propertyPath != null)
        {
            for (int i = 0; i < propertyPath.Count; i++)
            {
                keyBuilder.Append('\u001F');
                keyBuilder.Append(propertyPath[i]);
            }
        }
        return keyBuilder.ToString();
    }

    private string BuildCacheKey(PropertyDescriptor itemProperty, bool required, IReadOnlyList<string> propertyPath)
    {
        keyBuilder.Clear();
        keyBuilder.Append(itemProperty.ComponentType?.FullName ?? string.Empty);
        keyBuilder.Append('\u001F');
        keyBuilder.Append(required ? '1' : '0');
        for (int i = 0; i < propertyPath.Count; i++)
        {
            keyBuilder.Append('\u001F');
            keyBuilder.Append(propertyPath[i]);
        }
        return keyBuilder.ToString();
    }
}
