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

    private static object UnwrapTarget(object instance)
    {
        object target = instance;
        if (target is DynamicTypeDescriptor dtd)
            target = dtd.Component;
        else if (target is object[] array && array.Length > 0)
            target = array[0] is DynamicTypeDescriptor firstDtd ? firstDtd.Component : array[0];
        return target;
    }

    private static readonly ConcurrentDictionary<Type, Func<object, Type, Array>> ImmutableArrayCopiers = new();
    private static readonly ConcurrentDictionary<Type, Func<Array, object>> ImmutableArrayBuilders = new();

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

    internal static bool TryResolveCollectionElementType(object value, out Type elementType)
    {
        if (value == null)
        {
            elementType = null;
            return false;
        }

        Type valueType = value.GetType();
        if (TryGetImmutableArrayElementType(valueType, out elementType))
            return true;

        if (value is Array array)
        {
            elementType = valueType.GetElementType();
            return elementType != null;
        }

        if (value is IList)
        {
            foreach (Type iface in valueType.GetInterfaces())
            {
                if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IList<>))
                {
                    elementType = iface.GetGenericArguments()[0];
                    return true;
                }
            }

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

    internal static Array WrapForEditing(Array array)
    {
        Type elementType = array?.GetType().GetElementType();
        if (elementType == typeof(AssetID))
            return array.Cast<AssetID>().Select(x => new AssetIdWrapper(x)).ToArray();
        if (elementType == typeof(AssetId))
            return array.Cast<AssetId>().Select(x => new AssetIdWrapper(x.Value)).ToArray();
        return array;
    }

    internal static object UnwrapEditedResult(Array result, Type originalElementType, object originalValue) =>
        ApplyEditedResult(result, originalElementType, originalValue);

    internal static object ApplyEditedResult(Array result, Type originalElementType, object originalValue) =>
        ApplyEditedResult(result, originalElementType, originalValue, out _);

    internal static object ApplyEditedResult(Array result, Type originalElementType, object originalValue, out bool mutatedInPlace)
    {
        if (result == null)
        {
            mutatedInPlace = false;
            return originalValue;
        }

        Array unwrapped = result;
        if (result.GetType().GetElementType() == typeof(AssetIdWrapper))
        {
            if (originalElementType == typeof(AssetId))
                unwrapped = result.Cast<AssetIdWrapper>().Select(x => new AssetId((uint)x.Value)).ToArray();
            else
                unwrapped = result.Cast<AssetIdWrapper>().Select(x => x.Value).ToArray();
        }

        if (originalValue != null && TryGetImmutableArrayElementType(originalValue.GetType(), out Type immutableElementType))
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

        if (originalValue is Array)
        {
            mutatedInPlace = false;
            return unwrapped;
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
        return unwrapped;
    }

    public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
    {
        AssetPropertyCollectionOptionsAttribute options = null;
        if (context?.PropertyDescriptor?.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)] is AssetPropertyCollectionOptionsAttribute options1)
            options = options1;

        var editorService = provider?.GetService(typeof(ICollectionEditorService)) as ICollectionEditorService;
        Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> openEditor =
            editorService != null
                ? editorService.EditCollection
                : CollectionEditor.Get;

        object target = UnwrapTarget(context?.Instance);
        if (target is Physical.IParticleSystemAsset particlePhysical &&
            string.Equals(context?.PropertyDescriptor?.Name, nameof(Physical.IParticleSystemAsset.CommandData), StringComparison.Ordinal))
        {
            return EditParticleSystemCommands(particlePhysical, context?.Instance, provider, options, value, openEditor);
        }

        if (!TryResolveCollectionElementType(value, out Type originalElementType))
            return value;

        GameVersion game = ResolveGameVersion(context?.Instance, provider);
        Array sourceArray = CopyToTypedArray(value, originalElementType);
        Array editableArray = WrapForEditing(sourceArray);

        Array result = openEditor(game, editableArray.GetType().GetElementType(), editableArray, options);

        object applied = ApplyEditedResult(result, originalElementType, value, out bool mutatedInPlace);
        if (mutatedInPlace && provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier notifier)
            notifier.NotifyPropertyChanged();

        return applied;
    }

    private static object EditParticleSystemCommands(
        Physical.IParticleSystemAsset particlePhysical,
        object instance,
        IServiceProvider provider,
        AssetPropertyCollectionOptionsAttribute options,
        object originalValue,
        Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> openEditor)
    {
        GameVersion game = ResolveGameVersion(instance, provider);
        Endianness endianness = ResolveEndianness(instance, provider);
        byte[] rawBytes = originalValue as byte[] ?? particlePhysical.CommandData;

        ParticleCommand[] decoded = EvilHopParticleCommandAdapter.DecodeCommands(
            rawBytes,
            particlePhysical.CommandCount,
            game,
            endianness);

        Array result = openEditor(game, typeof(ParticleCommand), decoded, options);
        if (result == null)
            return originalValue;

        ParticleCommand[] edited = result.Cast<ParticleCommand>().ToArray();
        byte[] encoded = EvilHopParticleCommandAdapter.EncodeCommands(edited, endianness);
        particlePhysical.CommandCount = (byte)Math.Min(edited.Length, byte.MaxValue);
        particlePhysical.CommandData = encoded;
        return encoded;
    }
}