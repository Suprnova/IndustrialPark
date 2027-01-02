using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Shared helper for custom <see cref="System.Drawing.Design.UITypeEditor"/> implementations
/// operating under WinForms <see cref="System.Windows.Forms.PropertyGrid"/> single- and multi-selection.
/// </summary>
internal static class MultiTargetEditorHelper
{
    private sealed class PropertyDescriptorCache(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<(Type TargetType, string PropertyName), PropertyDescriptor> Entries { get; } = new();
    }

    private static PropertyDescriptorCache _propertyDescriptorCache = new(AssetMetadataRegistry.Default.Version);

    private static PropertyDescriptorCache GetPropertyDescriptorCache()
    {
        long currentVersion = AssetMetadataRegistry.Default.Version;
        PropertyDescriptorCache current = Volatile.Read(ref _propertyDescriptorCache);
        if (current != null && current.Version == currentVersion)
            return current;

        var updated = new PropertyDescriptorCache(currentVersion);
        PropertyDescriptorCache previous = Interlocked.CompareExchange(ref _propertyDescriptorCache, updated, current);
        if (previous == current)
            return updated;

        return previous != null && previous.Version == currentVersion ? previous : updated;
    }

    internal static void ClearPropertyDescriptorCache()
    {
        Volatile.Write(ref _propertyDescriptorCache, new PropertyDescriptorCache(AssetMetadataRegistry.Default.Version));
    }

    /// <summary>
    /// Unwraps a single <see cref="DynamicTypeDescriptor"/> to its underlying component.
    /// </summary>
    internal static object UnwrapSingle(object item) =>
        item is DynamicTypeDescriptor dtd ? dtd.Component : item;

    /// <summary>
    /// Unwraps the primary target from <see cref="ITypeDescriptorContext.Instance"/>
    /// (single object, <see cref="DynamicTypeDescriptor"/>, or first element of <see cref="object"/>[]).
    /// </summary>
    internal static object UnwrapTarget(object instance)
    {
        if (instance is DynamicTypeDescriptor dtd)
            return dtd.Component;

        if (instance is object[] array)
        {
            for (int i = 0; i < array.Length; i++)
            {
                object unwrapped = UnwrapSingle(array[i]);
                if (unwrapped != null)
                    return unwrapped;
            }

            return null;
        }

        return instance;
    }

    /// <summary>
    /// Returns all non-null raw target instances from <see cref="ITypeDescriptorContext.Instance"/>,
    /// preserving <see cref="DynamicTypeDescriptor"/> wrappers for <see cref="ICustomTypeDescriptor.GetPropertyOwner"/>.
    /// </summary>
    internal static IReadOnlyList<object> GetRawTargets(ITypeDescriptorContext context) =>
        GetRawTargets(context?.Instance);

    /// <summary>
    /// Returns all non-null raw target instances from an instance object or <see cref="object"/>[].
    /// </summary>
    internal static IReadOnlyList<object> GetRawTargets(object instance)
    {
        if (instance == null)
            return Array.Empty<object>();

        if (instance is object[] array)
        {
            if (array.Length == 0)
                return Array.Empty<object>();

            var list = new List<object>(array.Length);
            for (int i = 0; i < array.Length; i++)
            {
                if (array[i] != null)
                    list.Add(array[i]);
            }
            return list;
        }

        return [instance];
    }

    /// <summary>
    /// Unwraps all non-null target components from <see cref="ITypeDescriptorContext.Instance"/>,
    /// supporting single objects, <see cref="DynamicTypeDescriptor"/>, and <see cref="object"/>[] arrays.
    /// </summary>
    internal static IReadOnlyList<object> UnwrapTargets(ITypeDescriptorContext context) =>
        UnwrapTargets(context?.Instance);

    /// <summary>
    /// Unwraps all non-null target components from an instance object, <see cref="DynamicTypeDescriptor"/>, or <see cref="object"/>[].
    /// </summary>
    internal static IReadOnlyList<object> UnwrapTargets(object instance)
    {
        if (instance == null)
            return Array.Empty<object>();

        if (instance is object[] array)
        {
            if (array.Length == 0)
                return Array.Empty<object>();

            var list = new List<object>(array.Length);
            for (int i = 0; i < array.Length; i++)
            {
                object unwrapped = UnwrapSingle(array[i]);
                if (unwrapped != null)
                    list.Add(unwrapped);
            }
            return list;
        }

        object single = UnwrapSingle(instance);
        return single != null ? [single] : Array.Empty<object>();
    }

    /// <summary>
    /// Resolves property type metadata from a non-null <paramref name="value"/> or falls back to
    /// <see cref="PropertyDescriptor.PropertyType"/> when WinForms <c>MergePropertyDescriptor</c> passes <see langword="null"/>.
    /// </summary>
    internal static Type ResolvePropertyType(ITypeDescriptorContext context, object value) =>
        value?.GetType() ?? context?.PropertyDescriptor?.PropertyType;

    /// <summary>
    /// Resolves the concrete <see cref="PropertyDescriptor"/> and property owner for a specific target.
    /// Supports standard descriptors, <see cref="DynamicTypeDescriptor"/>, WinForms <c>MergePropertyDescriptor</c>,
    /// and explicit interface implementations (such as EvilHop <c>Physical</c> interfaces).
    /// </summary>
    internal static bool TryResolvePropertyDescriptorForTarget(
        PropertyDescriptor propertyDescriptor,
        object rawTarget,
        out PropertyDescriptor targetDescriptor,
        out object propertyOwner)
    {
        targetDescriptor = null;
        propertyOwner = null;

        if (propertyDescriptor == null || rawTarget == null)
            return false;

        object unwrapped = UnwrapSingle(rawTarget);

        if (!IsMergePropertyDescriptor(propertyDescriptor))
        {
            if (rawTarget is ICustomTypeDescriptor ctd)
            {
                object owner = ctd.GetPropertyOwner(propertyDescriptor);
                if (owner != null && propertyDescriptor.ComponentType.IsInstanceOfType(owner))
                {
                    targetDescriptor = propertyDescriptor;
                    propertyOwner = owner;
                    return true;
                }
            }

            if (propertyDescriptor.ComponentType.IsInstanceOfType(rawTarget))
            {
                targetDescriptor = propertyDescriptor;
                propertyOwner = rawTarget;
                return true;
            }

            if (unwrapped != null && propertyDescriptor.ComponentType.IsInstanceOfType(unwrapped))
            {
                targetDescriptor = propertyDescriptor;
                propertyOwner = unwrapped;
                return true;
            }
        }

        string propertyName = propertyDescriptor.Name;
        if (string.IsNullOrEmpty(propertyName))
            return false;

        if (rawTarget is ICustomTypeDescriptor rawCtd)
        {
            PropertyDescriptor rawProp = TypeDescriptor.GetProperties(rawTarget)[propertyName];
            if (rawProp != null)
            {
                object owner = rawCtd.GetPropertyOwner(rawProp) ?? unwrapped ?? rawTarget;
                if (owner != null && rawProp.ComponentType.IsInstanceOfType(owner))
                {
                    targetDescriptor = rawProp;
                    propertyOwner = owner;
                    return true;
                }
            }

            if (unwrapped != null)
            {
                if (unwrapped is ICustomTypeDescriptor)
                {
                    PropertyDescriptor unwrappedProp = TypeDescriptor.GetProperties(unwrapped)[propertyName];
                    if (unwrappedProp != null && unwrappedProp.ComponentType.IsInstanceOfType(unwrapped))
                    {
                        targetDescriptor = unwrappedProp;
                        propertyOwner = unwrapped;
                        return true;
                    }

                    foreach (Type iface in unwrapped.GetType().GetInterfaces())
                    {
                        PropertyDescriptor ifaceProp = TypeDescriptor.GetProperties(iface)[propertyName];
                        if (ifaceProp != null && ifaceProp.ComponentType.IsInstanceOfType(unwrapped))
                        {
                            targetDescriptor = ifaceProp;
                            propertyOwner = unwrapped;
                            return true;
                        }
                    }
                }
                else
                {
                    PropertyDescriptor cachedUnwrappedProp = ResolveStandardTypePropertyDescriptor(unwrapped.GetType(), propertyName);
                    if (cachedUnwrappedProp != null)
                    {
                        targetDescriptor = cachedUnwrappedProp;
                        propertyOwner = unwrapped;
                        return true;
                    }
                }
            }

            return false;
        }

        PropertyDescriptor cachedRawProp = ResolveStandardTypePropertyDescriptor(rawTarget.GetType(), propertyName);
        if (cachedRawProp != null)
        {
            targetDescriptor = cachedRawProp;
            propertyOwner = rawTarget;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Reads the property value for a specific target using <see cref="TryResolvePropertyDescriptorForTarget"/>.
    /// </summary>
    internal static bool TryGetTargetPropertyValue(
        ITypeDescriptorContext context,
        object rawTarget,
        out object propertyValue)
    {
        if (TryResolvePropertyDescriptorForTarget(context?.PropertyDescriptor, rawTarget, out PropertyDescriptor targetProp, out object owner))
        {
            propertyValue = targetProp.GetValue(owner);
            return true;
        }

        propertyValue = null;
        return false;
    }

    /// <summary>
    /// Reads the property value from the first selected target in <paramref name="context"/>.
    /// </summary>
    internal static bool TryGetFirstTargetPropertyValue(
        ITypeDescriptorContext context,
        out object propertyValue)
    {
        IReadOnlyList<object> targets = GetRawTargets(context);
        if (targets.Count > 0 && TryGetTargetPropertyValue(context, targets[0], out propertyValue))
            return true;

        propertyValue = null;
        return false;
    }

    /// <summary>
    /// Deep-clones mutable reference-type elements so multi-selected assets never alias mutable objects or arrays.
    /// Returns immutable values (primitives, enums, strings, immutable structs) as-is.
    /// </summary>
    internal static object CloneElement(object item) =>
        MultiTargetValueCloner.CloneElement(item);

    private static bool IsMergePropertyDescriptor(PropertyDescriptor descriptor) =>
        descriptor != null && string.Equals(descriptor.GetType().Name, "MergePropertyDescriptor", StringComparison.Ordinal);

    private static PropertyDescriptor ResolveStandardTypePropertyDescriptor(Type targetType, string propertyName)
    {
        ConcurrentDictionary<(Type TargetType, string PropertyName), PropertyDescriptor> entries =
            GetPropertyDescriptorCache().Entries;
        var key = (targetType, propertyName);
        if (entries.TryGetValue(key, out PropertyDescriptor cached))
            return cached;

        PropertyDescriptor resolved = ComputeStandardTypePropertyDescriptor(targetType, propertyName);
        return entries.GetOrAdd(key, resolved);
    }

    private static PropertyDescriptor ComputeStandardTypePropertyDescriptor(Type targetType, string propertyName)
    {
        PropertyDescriptor directProp = TypeDescriptor.GetProperties(targetType)[propertyName];
        if (directProp != null && directProp.ComponentType.IsAssignableFrom(targetType))
            return directProp;

        foreach (Type iface in targetType.GetInterfaces())
        {
            PropertyDescriptor ifaceProp = TypeDescriptor.GetProperties(iface)[propertyName];
            if (ifaceProp != null && ifaceProp.ComponentType.IsAssignableFrom(targetType))
                return ifaceProp;
        }

        return null;
    }
}
