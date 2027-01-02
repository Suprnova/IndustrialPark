using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Reflection-based deep cloner for multi-target editor values so multi-selected assets
/// never alias mutable objects or arrays.
/// </summary>
internal static class MultiTargetValueCloner
{
    private static readonly Func<object, object> MemberwiseCloneDelegate =
        (Func<object, object>)Delegate.CreateDelegate(
            typeof(Func<object, object>),
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!);

    private static readonly ConcurrentDictionary<Type, bool> ImmutableTypeCache = new();
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> MutableFieldsCache = new();
    private static readonly Func<Type, FieldInfo[]> ComputeMutableFieldsDelegate = ComputeMutableFields;

    /// <summary>
    /// Deep-clones mutable reference-type elements so multi-selected assets never alias mutable objects or arrays.
    /// Returns immutable values (primitives, enums, strings, immutable structs) as-is.
    /// </summary>
    internal static object CloneElement(object item)
    {
        if (item == null)
            return null;

        Type type = item.GetType();
        if (IsImmutableType(type))
            return item;

        if (item is Array array)
        {
            if (IsImmutableType(type.GetElementType()))
                return (Array)array.Clone();

            var arrayVisited = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
            return CloneCore(item, arrayVisited);
        }

        if (GetMutableFields(type).Length == 0)
            return MemberwiseCloneDelegate(item);

        var visited = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        return CloneCore(item, visited);
    }

    private static bool IsImmutableType(Type type)
    {
        if (type == null)
            return true;

        if (ImmutableTypeCache.TryGetValue(type, out bool cached))
            return cached;

        bool result = ComputeIsImmutableType(type, visiting: null);
        ImmutableTypeCache.TryAdd(type, result);
        return result;
    }

    private static bool ComputeIsImmutableType(Type type, HashSet<Type> visiting)
    {
        if (type == null)
            return true;

        if (ImmutableTypeCache.TryGetValue(type, out bool cached))
            return cached;

        if (type.IsPrimitive ||
            type.IsEnum ||
            type == typeof(string) ||
            type == typeof(decimal) ||
            type == typeof(DateTime) ||
            type == typeof(DateTimeOffset) ||
            type == typeof(TimeSpan) ||
            type == typeof(Guid) ||
            typeof(Type).IsAssignableFrom(type) ||
            typeof(MemberInfo).IsAssignableFrom(type) ||
            typeof(Assembly).IsAssignableFrom(type) ||
            typeof(Delegate).IsAssignableFrom(type))
        {
            return true;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            visiting ??= new HashSet<Type>();
            if (!visiting.Add(type))
                return true;

            try
            {
                return ComputeIsImmutableType(type.GetGenericArguments()[0], visiting);
            }
            finally
            {
                visiting.Remove(type);
            }
        }

        if (type.IsValueType)
        {
            visiting ??= new HashSet<Type>();
            if (!visiting.Add(type))
                return true;

            try
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (!ComputeIsImmutableType(field.FieldType, visiting))
                        return false;
                }
                return true;
            }
            finally
            {
                visiting.Remove(type);
            }
        }

        return false;
    }

    private static FieldInfo[] GetMutableFields(Type type) =>
        MutableFieldsCache.GetOrAdd(type, ComputeMutableFieldsDelegate);

    private static FieldInfo[] ComputeMutableFields(Type type)
    {
        List<FieldInfo> mutableFields = null;
        for (Type current = type; current != null && current != typeof(object); current = current.BaseType)
        {
            FieldInfo[] fields = current.GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                if (!IsImmutableType(field.FieldType))
                {
                    mutableFields ??= new List<FieldInfo>();
                    mutableFields.Add(field);
                }
            }
        }

        return mutableFields == null ? Array.Empty<FieldInfo>() : mutableFields.ToArray();
    }

    private static object CloneCore(object item, Dictionary<object, object> visited)
    {
        if (item == null)
            return null;

        Type type = item.GetType();
        if (IsImmutableType(type))
            return item;

        if (!type.IsValueType && visited.TryGetValue(item, out object existing))
            return existing;

        if (item is Array array)
        {
            Type elementType = type.GetElementType();
            if (IsImmutableType(elementType))
            {
                Array shallowCopy = (Array)array.Clone();
                visited[item] = shallowCopy;
                return shallowCopy;
            }

            if (array.Rank == 1)
            {
                Array copy = Array.CreateInstance(elementType!, array.Length);
                visited[item] = copy;
                for (int i = 0; i < array.Length; i++)
                    copy.SetValue(CloneCore(array.GetValue(i), visited), i);
                return copy;
            }

            Array multiCopy = (Array)array.Clone();
            visited[item] = multiCopy;
            int[] indices = new int[array.Rank];
            CloneMultiDimensionalArray(array, multiCopy, indices, 0, visited);
            return multiCopy;
        }

        object clone = MemberwiseCloneDelegate(item);
        if (!type.IsValueType)
            visited[item] = clone;

        FieldInfo[] mutableFields = GetMutableFields(type);
        for (int i = 0; i < mutableFields.Length; i++)
        {
            FieldInfo field = mutableFields[i];
            object fieldValue = field.GetValue(item);
            if (fieldValue == null)
                continue;

            field.SetValue(clone, CloneCore(fieldValue, visited));
        }

        return clone;
    }

    private static void CloneMultiDimensionalArray(
        Array source,
        Array target,
        int[] indices,
        int dimension,
        Dictionary<object, object> visited)
    {
        int lower = source.GetLowerBound(dimension);
        int upper = source.GetUpperBound(dimension);
        for (int i = lower; i <= upper; i++)
        {
            indices[dimension] = i;
            if (dimension == source.Rank - 1)
            {
                target.SetValue(CloneCore(source.GetValue(indices), visited), indices);
            }
            else
            {
                CloneMultiDimensionalArray(source, target, indices, dimension + 1, visited);
            }
        }
    }
}
