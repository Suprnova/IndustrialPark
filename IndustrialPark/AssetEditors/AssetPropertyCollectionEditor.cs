using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using System.Numerics;
using System.Reflection;

namespace IndustrialPark.Assets;

public interface ICollectionEditorService
{
    Array EditCollection(GameVersion game, Type elementType, Array items, AssetPropertyCollectionOptionsAttribute options);
}

[AttributeUsage(AttributeTargets.Property)]
public class AssetPropertyCollectionOptionsAttribute : Attribute
{
    public bool AllowAdd { get; set; }
    public bool AllowRemove { get; set; }
    public bool AllowReorder { get; set; }
    public bool AllowCopy { get; set; }
    public bool AllowSearch { get; set; }

    public AssetPropertyCollectionOptionsAttribute(bool allowAdd = true, bool allowRemove = true, bool allowCopy = true, bool allowReorder = true, bool allowSearch = false)
    {
        AllowAdd = allowAdd;
        AllowRemove = allowRemove;
        AllowReorder = allowReorder;
        AllowCopy = allowCopy;
        AllowSearch = allowSearch;
    }
}

public class AssetPropertyCollectionEditor : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context)
    {
        return UITypeEditorEditStyle.Modal;
    }

    internal static GameVersion ResolveGameVersion(object instance, IServiceProvider provider = null)
    {
        object target = UnwrapTarget(instance);

        if (target is AssetHost host)
            return host.Game;

        if (target is GenericAssetDataContainer container)
            return container.game;

        if (target is ILinkContextProvider instanceContextProvider)
            return instanceContextProvider.GetLinkEditContext(null).Game;

        if (provider?.GetService(typeof(ILinkContextProvider)) is ILinkContextProvider serviceContextProvider)
            return serviceContextProvider.GetLinkEditContext(null).Game;

        return default;
    }

    internal static Endianness ResolveEndianness(object instance, IServiceProvider provider = null)
    {
        object target = UnwrapTarget(instance);

        if (target is AssetHost host)
            return host.Platform.Endianness();

        if (target is ILinkContextProvider instanceContextProvider)
            return instanceContextProvider.GetLinkEditContext(null).IsBigEndian ? Endianness.Big : Endianness.Little;

        if (provider?.GetService(typeof(ILinkContextProvider)) is ILinkContextProvider serviceContextProvider)
            return serviceContextProvider.GetLinkEditContext(null).IsBigEndian ? Endianness.Big : Endianness.Little;

        return Endianness.Little;
    }

    internal static Platform? ResolvePlatform(object instance, IServiceProvider provider = null)
    {
        object target = UnwrapTarget(instance);

        if (target is AssetHost host)
            return host.Platform;

        if (target is ILinkContextProvider instanceContextProvider)
            return instanceContextProvider.GetLinkEditContext(null).Platform;

        if (provider?.GetService(typeof(ILinkContextProvider)) is ILinkContextProvider serviceContextProvider)
            return serviceContextProvider.GetLinkEditContext(null).Platform;

        return null;
    }

    private static object UnwrapTarget(object instance) =>
        MultiTargetEditorHelper.UnwrapTarget(instance);

    private static readonly ConcurrentDictionary<Type, Func<object, Type, Array>> ImmutableArrayCopiers = new();
    private static readonly ConcurrentDictionary<Type, Func<Array, object>> ImmutableArrayBuilders = new();
    private static readonly ConcurrentDictionary<Type, Func<object, int>> ImmutableArrayLengthGetters = new();
    private static readonly ConcurrentDictionary<Type, Func<Array, Array>> PrimitiveWrappers = new();
    private static readonly ConcurrentDictionary<Type, Func<Array, Array>> PrimitiveUnwrappers = new();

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

    private static bool TryGetGenericListElementType(Type type, out Type elementType)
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
                MethodInfo method = typeof(AssetPropertyCollectionEditor)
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

    internal static bool IsPrimitiveWrappedType(Type type) =>
        type != null && (type.IsPrimitive || type.IsEnum || type == typeof(decimal));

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
                MethodInfo method = typeof(AssetPropertyCollectionEditor)
                    .GetMethod(nameof(WrapPrimitives), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(t);
                return (Func<Array, Array>)Delegate.CreateDelegate(typeof(Func<Array, Array>), method);
            });
            return wrapDelegate(array);
        }
        return array;
    }

    internal static object UnwrapEditedResult(Array result, Type originalElementType, object originalValue) =>
        ApplyEditedResult(result, originalElementType, originalValue);

    internal static object ApplyEditedResult(Array result, Type originalElementType, object originalValue) =>
        ApplyEditedResult(result, originalElementType, originalValue, out _);

    internal static object ApplyEditedResult(Array result, Type originalElementType, object originalValue, out bool mutatedInPlace) =>
        ApplyEditedResult(result, originalElementType, originalValue, null, out mutatedInPlace);

    private static Array UnwrapEditedArray(Array result, Type originalElementType)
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
                MethodInfo method = typeof(AssetPropertyCollectionEditor)
                    .GetMethod(nameof(UnwrapPrimitives), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(t);
                return (Func<Array, Array>)Delegate.CreateDelegate(typeof(Func<Array, Array>), method);
            });
            unwrapped = unwrapDelegate(result);
        }

        return unwrapped;
    }

    internal static object ApplyEditedResult(Array result, Type originalElementType, object originalValue, Type targetPropertyType, out bool mutatedInPlace)
    {
        if (result == null)
        {
            mutatedInPlace = false;
            return originalValue;
        }

        Array unwrapped = UnwrapEditedArray(result, originalElementType);

        Type effectiveTargetType = targetPropertyType ?? originalValue?.GetType();

        if (TryGetImmutableArrayElementType(effectiveTargetType, out Type immutableElementType) ||
            (originalValue != null && TryGetImmutableArrayElementType(originalValue.GetType(), out immutableElementType)))
        {
            var builder = ImmutableArrayBuilders.GetOrAdd(immutableElementType, static t =>
            {
                MethodInfo method = typeof(AssetPropertyCollectionEditor)
                    .GetMethod(nameof(CreateImmutableArrayFromArray), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(t);
                return (Func<Array, object>)Delegate.CreateDelegate(typeof(Func<Array, object>), method);
            });
            mutatedInPlace = false;
            return builder(unwrapped);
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

            if (TryGetGenericListElementType(effectiveTargetType, out Type listElementType))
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

    public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
    {
        AssetPropertyCollectionOptionsAttribute options = null;
        if (context?.PropertyDescriptor?.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)] is AssetPropertyCollectionOptionsAttribute options1)
            options = options1;

        var editorService = provider?.GetService(typeof(ICollectionEditorService)) as ICollectionEditorService;
        Platform? platform = ResolvePlatform(context?.Instance, provider);
        Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> openEditor =
            editorService != null
                ? editorService.EditCollection
                : (g, t, items, opts) => CollectionEditor.Get(g, platform, t, items, opts);

        List<Physical.IParticleSystemAsset> particleTargets = MultiTargetEditorHelper.UnwrapTargets(context?.Instance)
            .OfType<Physical.IParticleSystemAsset>()
            .ToList();
        if (particleTargets.Count > 0 &&
            string.Equals(context?.PropertyDescriptor?.Name, nameof(Physical.IParticleSystemAsset.CommandData), StringComparison.Ordinal))
        {
            return EditParticleSystemCommands(particleTargets, context?.Instance, provider, options, value, openEditor);
        }

        object seedValue = value;
        if (seedValue == null && MultiTargetEditorHelper.TryGetFirstTargetPropertyValue(context, out object firstTargetValue))
            seedValue = firstTargetValue;

        Type propertyType = context?.PropertyDescriptor?.PropertyType;
        if (!TryResolveCollectionElementType(seedValue, propertyType, out Type originalElementType))
            return value;

        GameVersion game = ResolveGameVersion(context?.Instance, provider);
        Array sourceArray = CopyToTypedArray(seedValue, originalElementType);
        Array editableArray = WrapForEditing(sourceArray);
        if (ReferenceEquals(editableArray, sourceArray))
            CloneElementsInPlace(editableArray);

        Array result = openEditor(game, editableArray.GetType().GetElementType(), editableArray, options);
        if (result == null)
            return value;

        Type effectiveTargetType = propertyType ?? seedValue?.GetType();
        bool isImmutableOrArray =
            TryGetImmutableArrayElementType(effectiveTargetType, out _) ||
            (effectiveTargetType?.IsArray == true);

        if (!isImmutableOrArray)
        {
            List<IList> targetLists = CollectMutableTargetLists(context, value);
            if (targetLists.Count > 0)
            {
                Array unwrapped = UnwrapEditedArray(result, originalElementType);
                bool clonePerTarget = targetLists.Count > 1;
                for (int i = 0; i < targetLists.Count; i++)
                {
                    IList targetList = targetLists[i];
                    targetList.Clear();
                    foreach (object item in unwrapped)
                        targetList.Add(clonePerTarget ? MultiTargetEditorHelper.CloneElement(item) : item);
                }

                if (provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier inPlaceNotifier)
                    inPlaceNotifier.NotifyPropertyChanged();

                if (targetLists.Count > 1 && context?.PropertyDescriptor is { IsReadOnly: false })
                    return value;

                return value ?? targetLists[0];
            }
        }

        object applied = ApplyEditedResult(result, originalElementType, value, propertyType, out bool mutatedInPlace);
        IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);
        if (isImmutableOrArray && rawTargets.Count > 1)
        {
            if (!TryCommitMultiTargetImmutableOrArray(context, rawTargets, options, applied, out int updatedCount, out string multiValidationError))
            {
                if (editorService == null && !string.IsNullOrEmpty(multiValidationError))
                    MessageBox.Show("Unable to update collection: " + multiValidationError);
                return value;
            }

            if (updatedCount > 0 && provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier multiNotifier)
                multiNotifier.NotifyPropertyChanged();

            return value;
        }

        if (!TryValidateImmutableArrayCommit(context, options, value, applied, out string validationError))
        {
            if (editorService == null && !string.IsNullOrEmpty(validationError))
                MessageBox.Show("Unable to update collection: " + validationError);
            return value;
        }

        if (mutatedInPlace && provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier notifier)
            notifier.NotifyPropertyChanged();

        return applied;
    }

    private static Func<object, int> GetImmutableArrayLengthGetter(Type elementType) =>
        ImmutableArrayLengthGetters.GetOrAdd(elementType, static t =>
        {
            MethodInfo method = typeof(AssetPropertyCollectionEditor)
                .GetMethod(nameof(GetImmutableArrayLength), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(t);
            return (Func<object, int>)Delegate.CreateDelegate(typeof(Func<object, int>), method);
        });

    private static bool TryCommitMultiTargetImmutableOrArray(
        ITypeDescriptorContext context,
        IReadOnlyList<object> rawTargets,
        AssetPropertyCollectionOptionsAttribute options,
        object candidateValue,
        out int updatedCount,
        out string errorMessage)
    {
        updatedCount = 0;
        errorMessage = null;

        bool isImmutableArray = TryGetImmutableArrayElementType(candidateValue?.GetType(), out Type immutableElementType);
        Func<object, int> lengthGetter = isImmutableArray ? GetImmutableArrayLengthGetter(immutableElementType) : null;
        int candidateImmutableLength = isImmutableArray ? lengthGetter(candidateValue) : -1;
        Array candidateArray = candidateValue as Array;

        var writableTargets = new List<(PropertyDescriptor Descriptor, object Owner, object OriginalValue)>(rawTargets.Count);

        for (int i = 0; i < rawTargets.Count; i++)
        {
            if (!MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(
                    context?.PropertyDescriptor,
                    rawTargets[i],
                    out PropertyDescriptor targetProp,
                    out object owner))
            {
                continue;
            }

            object targetOriginal = targetProp.GetValue(owner);

            if (isImmutableArray &&
                targetOriginal != null &&
                TryGetImmutableArrayElementType(targetOriginal.GetType(), out Type targetElementType) &&
                targetElementType == immutableElementType)
            {
                int targetOriginalLength = lengthGetter(targetOriginal);
                if (targetOriginalLength >= 0 &&
                    targetOriginalLength != candidateImmutableLength &&
                    options is { AllowAdd: false, AllowRemove: false })
                {
                    errorMessage = $"Collection length is fixed at {targetOriginalLength} elements (cannot change to {candidateImmutableLength}).";
                    return false;
                }
            }
            else if (candidateArray != null &&
                     targetOriginal is Array targetOriginalArray &&
                     targetOriginalArray.Length != candidateArray.Length &&
                     options is { AllowAdd: false, AllowRemove: false })
            {
                errorMessage = $"Collection length is fixed at {targetOriginalArray.Length} elements (cannot change to {candidateArray.Length}).";
                return false;
            }

            if (!targetProp.IsReadOnly)
                writableTargets.Add((targetProp, owner, targetOriginal));
        }

        var appliedTargets = new List<(PropertyDescriptor Descriptor, object Owner, object OriginalValue)>(writableTargets.Count);
        for (int i = 0; i < writableTargets.Count; i++)
        {
            var (targetProp, owner, targetOriginal) = writableTargets[i];
            try
            {
                object perTargetValue = MultiTargetEditorHelper.CloneElement(candidateValue);
                targetProp.SetValue(owner, perTargetValue);
                appliedTargets.Add((targetProp, owner, targetOriginal));
            }
            catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException argEx)
            {
                RollbackTargets(appliedTargets);
                errorMessage = argEx.Message;
                return false;
            }
            catch (ArgumentException argEx)
            {
                RollbackTargets(appliedTargets);
                errorMessage = argEx.Message;
                return false;
            }
        }

        updatedCount = appliedTargets.Count;
        return true;
    }

    private static List<IList> CollectMutableTargetLists(ITypeDescriptorContext context, object value)
    {
        var result = new List<IList>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);
        for (int i = 0; i < rawTargets.Count; i++)
        {
            if (MultiTargetEditorHelper.TryGetTargetPropertyValue(context, rawTargets[i], out object targetValue) &&
                targetValue is IList targetList &&
                !targetList.IsReadOnly &&
                !targetList.IsFixedSize &&
                seen.Add(targetList))
            {
                result.Add(targetList);
            }
        }

        if (result.Count == 0 && value is IList valueList && !valueList.IsReadOnly && !valueList.IsFixedSize && seen.Add(valueList))
            result.Add(valueList);

        return result;
    }

    internal static bool TryValidateImmutableArrayCommit(
        ITypeDescriptorContext context,
        AssetPropertyCollectionOptionsAttribute options,
        object originalValue,
        object candidateValue,
        out string errorMessage)
    {
        errorMessage = null;
        if (candidateValue == null || ReferenceEquals(originalValue, candidateValue))
            return true;

        if (!TryGetImmutableArrayElementType(candidateValue.GetType(), out Type elementType))
            return true;

        if (originalValue != null &&
            (!TryGetImmutableArrayElementType(originalValue.GetType(), out Type originalElementType) ||
             originalElementType != elementType))
        {
            return true;
        }

        Func<object, int> lengthGetter = GetImmutableArrayLengthGetter(elementType);

        int candidateLength = lengthGetter(candidateValue);
        IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);

        if (rawTargets.Count == 0)
        {
            if (originalValue != null)
            {
                int originalLength = lengthGetter(originalValue);
                if (originalLength >= 0 && originalLength != candidateLength && options is { AllowAdd: false, AllowRemove: false })
                {
                    errorMessage = $"Collection length is fixed at {originalLength} elements (cannot change to {candidateLength}).";
                    return false;
                }
            }
            return true;
        }

        var targetsToProbe = new List<(PropertyDescriptor Descriptor, object Owner, object OriginalValue)>(rawTargets.Count);

        for (int i = 0; i < rawTargets.Count; i++)
        {
            if (!MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(
                    context?.PropertyDescriptor,
                    rawTargets[i],
                    out PropertyDescriptor targetProp,
                    out object owner))
            {
                continue;
            }

            object targetOriginal = targetProp.GetValue(owner);
            int targetOriginalLength = -1;
            if (targetOriginal != null &&
                TryGetImmutableArrayElementType(targetOriginal.GetType(), out Type targetElementType) &&
                targetElementType == elementType)
            {
                targetOriginalLength = lengthGetter(targetOriginal);
                if (targetOriginalLength >= 0 && targetOriginalLength != candidateLength)
                {
                    if (options is { AllowAdd: false, AllowRemove: false })
                    {
                        errorMessage = $"Collection length is fixed at {targetOriginalLength} elements (cannot change to {candidateLength}).";
                        return false;
                    }
                }
            }

            if (!targetProp.IsReadOnly && (targetOriginalLength < 0 || targetOriginalLength != candidateLength))
                targetsToProbe.Add((targetProp, owner, targetOriginal));
        }

        var appliedTargets = new List<(PropertyDescriptor Descriptor, object Owner, object OriginalValue)>(targetsToProbe.Count);
        bool clonePerTarget = rawTargets.Count > 1;
        try
        {
            for (int i = 0; i < targetsToProbe.Count; i++)
            {
                var (targetProp, owner, targetOriginal) = targetsToProbe[i];
                try
                {
                    object probeValue = clonePerTarget
                        ? MultiTargetEditorHelper.CloneElement(candidateValue)
                        : candidateValue;
                    targetProp.SetValue(owner, probeValue);
                    appliedTargets.Add((targetProp, owner, targetOriginal));
                }
                catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException argEx)
                {
                    errorMessage = argEx.Message;
                    return false;
                }
                catch (ArgumentException argEx)
                {
                    errorMessage = argEx.Message;
                    return false;
                }
            }

            return true;
        }
        finally
        {
            RollbackTargets(appliedTargets);
        }
    }

    private static void CloneElementsInPlace(Array array)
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

    private static void RollbackTargets(List<(PropertyDescriptor Descriptor, object Owner, object OriginalValue)> appliedTargets)
    {
        for (int i = appliedTargets.Count - 1; i >= 0; i--)
        {
            var (descriptor, owner, originalValue) = appliedTargets[i];
            try
            {
                descriptor.SetValue(owner, originalValue);
            }
            catch
            {
                // Best-effort rollback when restoring pre-validation value.
            }
        }
    }

    private static object EditParticleSystemCommands(
        IReadOnlyList<Physical.IParticleSystemAsset> particleTargets,
        object instance,
        IServiceProvider provider,
        AssetPropertyCollectionOptionsAttribute options,
        object originalValue,
        Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> openEditor)
    {
        Physical.IParticleSystemAsset primaryTarget = particleTargets[0];
        GameVersion game = ResolveGameVersion(instance, provider);
        Endianness endianness = ResolveEndianness(instance, provider);
        byte[] rawBytes = originalValue as byte[] ?? primaryTarget.CommandData;

        ParticleCommand[] decoded = EvilHopParticleCommandAdapter.DecodeCommands(
            rawBytes,
            primaryTarget.CommandCount,
            game,
            endianness);

        Array result = openEditor(game, typeof(ParticleCommand), decoded, options);
        if (result == null)
            return originalValue;

        ParticleCommand[] edited = result.Cast<ParticleCommand>().ToArray();
        byte[] encoded = EvilHopParticleCommandAdapter.EncodeCommands(edited, endianness);
        byte commandCount = (byte)Math.Min(edited.Length, byte.MaxValue);

        for (int i = 0; i < particleTargets.Count; i++)
        {
            particleTargets[i].CommandCount = commandCount;
            particleTargets[i].CommandData = i == 0 ? encoded : (byte[])encoded.Clone();
        }

        if (particleTargets.Count > 1)
        {
            if (provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier notifier)
                notifier.NotifyPropertyChanged();
            return originalValue;
        }

        return encoded;
    }
}