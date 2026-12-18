using EvilHop.Assets;
using HipHopFile;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;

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

    internal static bool TryResolveCollectionElementType(object value, out Type elementType)
    {
        if (value == null)
        {
            elementType = null;
            return false;
        }

        if (value is Array array)
        {
            elementType = array.GetType().GetElementType();
            return elementType != null;
        }

        if (value is IList)
        {
            Type valueType = value.GetType();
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

    internal static object ApplyEditedResult(Array result, Type originalElementType, object originalValue)
    {
        if (result == null)
            return originalValue;

        Array unwrapped = result;
        if (result.GetType().GetElementType() == typeof(AssetIdWrapper))
        {
            if (originalElementType == typeof(AssetId))
                unwrapped = result.Cast<AssetIdWrapper>().Select(x => new AssetId((uint)x.Value)).ToArray();
            else
                unwrapped = result.Cast<AssetIdWrapper>().Select(x => x.Value).ToArray();
        }

        if (originalValue is Array)
            return unwrapped;

        if (originalValue is IList list && !list.IsReadOnly && !list.IsFixedSize)
        {
            list.Clear();
            foreach (object item in unwrapped)
                list.Add(item);
            return originalValue;
        }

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

        return ApplyEditedResult(result, originalElementType, value);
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