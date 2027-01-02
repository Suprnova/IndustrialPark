using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Caches reflection delegates and resolves element types for <see cref="ImmutableArray{T}"/>,
/// arrays, and <see cref="IList"/> / <see cref="IList{T}"/> collections.
/// </summary>
internal static class CollectionTypeReflectionHelper
{
    private static readonly ConcurrentDictionary<Type, Func<object, Type, Array>> ImmutableArrayCopiers = new();
    private static readonly ConcurrentDictionary<Type, Func<Array, object>> ImmutableArrayBuilders = new();
    private static readonly ConcurrentDictionary<Type, Func<object, int>> ImmutableArrayLengthGetters = new();

    internal static bool TryGetImmutableArrayElementType(Type type, out Type elementType)
    {
        if (type != null && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            elementType = type.GetGenericArguments()[0];
            return true;
        }

        elementType = null;
        return false;
    }

    internal static bool TryGetGenericListElementType(Type type, out Type elementType)
    {
        if (type != null)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IList<>))
            {
                elementType = type.GetGenericArguments()[0];
                return true;
            }

            foreach (Type iface in type.GetInterfaces())
            {
                if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IList<>))
                {
                    elementType = iface.GetGenericArguments()[0];
                    return true;
                }
            }
        }

        elementType = null;
        return false;
    }

    internal static bool TryResolveCollectionElementType(object value, out Type elementType) =>
        TryResolveCollectionElementType(value, null, out elementType);

    internal static bool TryResolveCollectionElementType(object value, Type propertyType, out Type elementType)
    {
        Type targetType = value?.GetType() ?? propertyType;
        if (targetType == null)
        {
            elementType = null;
            return false;
        }

        if (TryGetImmutableArrayElementType(targetType, out elementType))
            return true;

        if (targetType.IsArray)
        {
            elementType = targetType.GetElementType();
            return elementType != null;
        }

        if (TryGetGenericListElementType(targetType, out elementType))
            return true;

        if (typeof(IList).IsAssignableFrom(targetType))
        {
            elementType = typeof(object);
            return true;
        }

        elementType = null;
        return false;
    }

    internal static Array CopyToTypedArray(object value, Type elementType)
    {
        ArgumentNullException.ThrowIfNull(elementType);

        if (value != null && TryGetImmutableArrayElementType(value.GetType(), out Type immutableElementType))
        {
            var copier = ImmutableArrayCopiers.GetOrAdd(immutableElementType, static t =>
            {
                MethodInfo method = typeof(CollectionTypeReflectionHelper)
                    .GetMethod(nameof(CopyImmutableArrayToTypedArray), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(t);
                return (Func<object, Type, Array>)Delegate.CreateDelegate(typeof(Func<object, Type, Array>), method);
            });
            return copier(value, elementType);
        }

        if (value is Array sourceArray)
        {
            if (sourceArray.GetType().GetElementType() == elementType)
            {
                Array copy = Array.CreateInstance(elementType, sourceArray.Length);
                Array.Copy(sourceArray, copy, sourceArray.Length);
                return copy;
            }
        }

        if (value is IList list)
        {
            Array copy = Array.CreateInstance(elementType, list.Count);
            for (int i = 0; i < list.Count; i++)
                copy.SetValue(list[i], i);
            return copy;
        }

        if (value is IEnumerable enumerable && value is not string)
        {
            var items = new ArrayList();
            foreach (object item in enumerable)
                items.Add(item);
            Array copy = Array.CreateInstance(elementType, items.Count);
            for (int i = 0; i < items.Count; i++)
                copy.SetValue(items[i], i);
            return copy;
        }

        return Array.CreateInstance(elementType, 0);
    }

    internal static object CreateImmutableArray(Type elementType, Array items)
    {
        ArgumentNullException.ThrowIfNull(elementType);

        var builder = ImmutableArrayBuilders.GetOrAdd(elementType, static t =>
        {
            MethodInfo method = typeof(CollectionTypeReflectionHelper)
                .GetMethod(nameof(CreateImmutableArrayFromArray), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(t);
            return (Func<Array, object>)Delegate.CreateDelegate(typeof(Func<Array, object>), method);
        });
        return builder(items);
    }

    internal static Func<object, int> GetImmutableArrayLengthGetter(Type elementType) =>
        ImmutableArrayLengthGetters.GetOrAdd(elementType, static t =>
        {
            MethodInfo method = typeof(CollectionTypeReflectionHelper)
                .GetMethod(nameof(GetImmutableArrayLength), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(t);
            return (Func<object, int>)Delegate.CreateDelegate(typeof(Func<object, int>), method);
        });

    private static Array CopyImmutableArrayToTypedArray<T>(object boxed, Type targetElementType)
    {
        var source = (ImmutableArray<T>)boxed;
        if (source.IsDefaultOrEmpty)
            return Array.CreateInstance(targetElementType, 0);

        if (targetElementType == typeof(T))
        {
            var typedCopy = new T[source.Length];
            source.CopyTo(typedCopy, 0);
            return typedCopy;
        }

        Array copy = Array.CreateInstance(targetElementType, source.Length);
        for (int i = 0; i < source.Length; i++)
            copy.SetValue(source[i], i);
        return copy;
    }

    private static object CreateImmutableArrayFromArray<T>(Array items)
    {
        if (items == null || items.Length == 0)
            return ImmutableArray<T>.Empty;

        if (items is T[] typedArray)
            return ImmutableArray.Create(typedArray);

        var builder = ImmutableArray.CreateBuilder<T>(items.Length);
        for (int i = 0; i < items.Length; i++)
            builder.Add((T)items.GetValue(i));
        return builder.MoveToImmutable();
    }

    private static int GetImmutableArrayLength<T>(object boxed)
    {
        var source = (ImmutableArray<T>)boxed;
        return source.IsDefault ? -1 : source.Length;
    }
}
