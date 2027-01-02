using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.ComponentModel;
using IndustrialPark.Other;
using IndustrialPark.Assets;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Resolves <see cref="GameVersion"/>, <see cref="Endianness"/>, and <see cref="Platform"/>
/// context for collection editing from the target instance or <see cref="IServiceProvider"/>.
/// </summary>
internal static class CollectionEditorContextResolver
{
    internal static GameVersion ResolveGameVersion(object instance, IServiceProvider provider = null)
    {
        object target = MultiTargetEditorHelper.UnwrapTarget(instance);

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
        object target = MultiTargetEditorHelper.UnwrapTarget(instance);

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
        object target = MultiTargetEditorHelper.UnwrapTarget(instance);

        if (target is AssetHost host)
            return host.Platform;

        if (target is ILinkContextProvider instanceContextProvider)
            return instanceContextProvider.GetLinkEditContext(null).Platform;

        if (provider?.GetService(typeof(ILinkContextProvider)) is ILinkContextProvider serviceContextProvider)
            return serviceContextProvider.GetLinkEditContext(null).Platform;

        return null;
    }

    internal static FormatProfile ResolveFormatProfile(object instance, PropertyDescriptor propertyDescriptor = null)
    {
        if (instance is DynamicTypeDescriptor dtd && dtd.FormatProfile != null)
            return dtd.FormatProfile;

        if (instance is object[] array)
        {
            for (int i = 0; i < array.Length; i++)
            {
                if (array[i] is DynamicTypeDescriptor itemDtd && itemDtd.FormatProfile != null)
                    return itemDtd.FormatProfile;
            }
        }

        object target = MultiTargetEditorHelper.UnwrapTarget(instance);
        if (target is AssetHost host && host.FormatProfile != null)
            return host.FormatProfile;

        if (propertyDescriptor is FormatProfilePropertyDescriptor profileProp)
            return profileProp.FormatProfile;

        return null;
    }
}
