using EvilHop.Assets;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using IndustrialPark.Assets;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Wraps and unwraps primitive, <see cref="Vector3"/>, <see cref="AssetID"/>, and <see cref="AssetId"/>
/// elements for modal collection editing and converts edited arrays back into target collection types.
/// </summary>
internal static class CollectionElementWrapperAdapter
{
    private static readonly ConcurrentDictionary<Type, Func<Array, Array>> PrimitiveWrappers = new();
    private static readonly ConcurrentDictionary<Type, Func<Array, Array>> PrimitiveUnwrappers = new();

    internal static bool IsPrimitiveWrappedType(Type type) =>
        type != null && (type.IsPrimitive || type.IsEnum || type == typeof(decimal));

    internal static Array WrapForEditing(Array array)
    {
        Type elementType = array?.GetType().GetElementType();
        if (elementType == typeof(AssetID))
            return array.Cast<AssetID>().Select(x => new AssetIdWrapper(x)).ToArray();
        if (elementType == typeof(AssetId))
            return array.Cast<AssetId>().Select(x => new AssetIdWrapper(x.Value)).ToArray();
        if (elementType == typeof(Vector3))
            return array.Cast<Vector3>().Select(x => new Vector3Wrapper(x)).ToArray();
        if (IsPrimitiveWrappedType(elementType))
        {
            var wrapDelegate = PrimitiveWrappers.GetOrAdd(elementType, static t =>
            {
                MethodInfo method = typeof(CollectionElementWrapperAdapter)
                    .GetMethod(nameof(WrapPrimitives), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(t);
                return (Func<Array, Array>)Delegate.CreateDelegate(typeof(Func<Array, Array>), method);
            });
            return wrapDelegate(array);
        }
        return array;
    }

    internal static Array UnwrapEditedArray(Array result, Type originalElementType)
    {
        Array unwrapped = result;
        Type resultElementType = result.GetType().GetElementType();
        if (resultElementType == typeof(AssetIdWrapper))
        {
            if (originalElementType == typeof(AssetId))
                unwrapped = result.Cast<AssetIdWrapper>().Select(x => new AssetId((uint)x.Value)).ToArray();
            else
                unwrapped = result.Cast<AssetIdWrapper>().Select(x => x.Value).ToArray();
        }
        else if (resultElementType == typeof(Vector3Wrapper))
        {
            unwrapped = result.Cast<Vector3Wrapper>().Select(x => x != null ? x.ToVector3() : default).ToArray();
        }
        else if (resultElementType != null &&
                 resultElementType.IsGenericType &&
                 resultElementType.GetGenericTypeDefinition() == typeof(PrimitiveValueWrapper<>))
        {
            Type innerType = resultElementType.GetGenericArguments()[0];
            var unwrapDelegate = PrimitiveUnwrappers.GetOrAdd(innerType, static t =>
            {
                MethodInfo method = typeof(CollectionElementWrapperAdapter)
                    .GetMethod(nameof(UnwrapPrimitives), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(t);
                return (Func<Array, Array>)Delegate.CreateDelegate(typeof(Func<Array, Array>), method);
            });
            unwrapped = unwrapDelegate(result);
        }

        return unwrapped;
    }

    internal static object ApplyEditedResult(
        Array result,
        Type originalElementType,
        object originalValue,
        Type targetPropertyType,
        out bool mutatedInPlace)
    {
        if (result == null)
        {
            mutatedInPlace = false;
            return originalValue;
        }

        Array unwrapped = UnwrapEditedArray(result, originalElementType);

        Type effectiveTargetType = targetPropertyType ?? originalValue?.GetType();

        if (CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(effectiveTargetType, out Type immutableElementType) ||
            (originalValue != null && CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(originalValue.GetType(), out immutableElementType)))
        {
            mutatedInPlace = false;
            return CollectionTypeReflectionHelper.CreateImmutableArray(immutableElementType, unwrapped);
        }

        if (originalValue is IList list && !list.IsReadOnly && !list.IsFixedSize)
        {
            list.Clear();
            foreach (object item in unwrapped)
                list.Add(item);
            mutatedInPlace = true;
            return originalValue;
        }

        mutatedInPlace = false;

        if (effectiveTargetType != null)
        {
            if (effectiveTargetType.IsArray)
            {
                if (effectiveTargetType.IsInstanceOfType(unwrapped))
                    return unwrapped;

                Type arrayElementType = effectiveTargetType.GetElementType();
                if (arrayElementType != null)
                {
                    Array typedCopy = Array.CreateInstance(arrayElementType, unwrapped.Length);
                    for (int i = 0; i < unwrapped.Length; i++)
                        typedCopy.SetValue(unwrapped.GetValue(i), i);
                    return typedCopy;
                }

                return unwrapped;
            }

            if (!effectiveTargetType.IsAbstract &&
                !effectiveTargetType.IsInterface &&
                typeof(IList).IsAssignableFrom(effectiveTargetType) &&
                effectiveTargetType.GetConstructor(Type.EmptyTypes) != null &&
                Activator.CreateInstance(effectiveTargetType) is IList createdList &&
                !createdList.IsReadOnly &&
                !createdList.IsFixedSize)
            {
                foreach (object item in unwrapped)
                    createdList.Add(item);
                return createdList;
            }

            if (CollectionTypeReflectionHelper.TryGetGenericListElementType(effectiveTargetType, out Type listElementType))
            {
                var createdGenericList = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(listElementType));
                foreach (object item in unwrapped)
                    createdGenericList.Add(item);
                return createdGenericList;
            }

            if (effectiveTargetType == typeof(IList))
            {
                var createdObjectList = new List<object>(unwrapped.Length);
                foreach (object item in unwrapped)
                    createdObjectList.Add(item);
                return createdObjectList;
            }
        }

        return unwrapped;
    }

    internal static void CloneElementsInPlace(Array array)
    {
        if (array == null || array.Length == 0)
            return;

        for (int i = 0; i < array.Length; i++)
        {
            object item = array.GetValue(i);
            if (item != null)
                array.SetValue(MultiTargetEditorHelper.CloneElement(item), i);
        }
    }

    private static Array WrapPrimitives<T>(Array array)
    {
        var wrapped = new PrimitiveValueWrapper<T>[array.Length];
        for (int i = 0; i < array.Length; i++)
            wrapped[i] = new PrimitiveValueWrapper<T>((T)array.GetValue(i));
        return wrapped;
    }

    private static Array UnwrapPrimitives<T>(Array array)
    {
        var unwrapped = new T[array.Length];
        for (int i = 0; i < array.Length; i++)
        {
            var wrapper = (PrimitiveValueWrapper<T>)array.GetValue(i);
            unwrapped[i] = wrapper != null ? wrapper.Value : default;
        }
        return unwrapped;
    }
}
