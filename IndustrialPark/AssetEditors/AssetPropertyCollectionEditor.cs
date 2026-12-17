using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;

namespace IndustrialPark.Assets;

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
        object target = instance;
        if (target is DynamicTypeDescriptor dtd)
            target = dtd.Component;
        else if (target is object[] array && array.Length > 0)
            target = array[0] is DynamicTypeDescriptor firstDtd ? firstDtd.Component : array[0];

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

    internal static Array WrapForEditing(Array array)
    {
        Type elementType = array?.GetType().GetElementType();
        if (elementType == typeof(AssetID))
            return array.Cast<AssetID>().Select(x => new AssetIdWrapper(x)).ToArray();
        if (elementType == typeof(AssetId))
            return array.Cast<AssetId>().Select(x => new AssetIdWrapper(x.Value)).ToArray();
        return array;
    }

    internal static object UnwrapEditedResult(Array result, Type originalElementType, object originalValue)
    {
        if (result == null)
            return originalValue;

        if (result.GetType().GetElementType() == typeof(AssetIdWrapper))
        {
            if (originalElementType == typeof(AssetId))
                return result.Cast<AssetIdWrapper>().Select(x => new AssetId((uint)x.Value)).ToArray();
            return result.Cast<AssetIdWrapper>().Select(x => x.Value).ToArray();
        }

        return result;
    }

    public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
    {
        AssetPropertyCollectionOptionsAttribute options = null;
        if (context?.PropertyDescriptor?.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)] is AssetPropertyCollectionOptionsAttribute options1)
            options = options1;

        if (value is not Array array)
            return value;

        GameVersion game = ResolveGameVersion(context?.Instance, provider);
        Type originalElementType = array.GetType().GetElementType();
        Array editableArray = WrapForEditing(array);

        var result = CollectionEditor.Get(game, editableArray.GetType().GetElementType(), editableArray, options);

        return UnwrapEditedResult(result, originalElementType, value);
    }
}