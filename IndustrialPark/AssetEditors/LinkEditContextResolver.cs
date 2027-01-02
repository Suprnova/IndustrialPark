using EvilHop.Assets;
using IndustrialPark.Archives;
using System;
using System.ComponentModel;
using IndustrialPark.Other;
using IndustrialPark.Assets;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using BaseAsset = IndustrialPark.Assets.BaseAsset;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Resolves <see cref="LinkEditContext"/> (<see cref="GameVersion"/>, <see cref="LinkType"/>,
/// owner asset ID, and endianness) from the descriptor target instance or <see cref="IServiceProvider"/>.
/// </summary>
internal static class LinkEditContextResolver
{
    internal static LinkEditContext ResolveLinkContext(ITypeDescriptorContext context, IServiceProvider provider)
    {
        object instance = MultiTargetEditorHelper.UnwrapTarget(context?.Instance);
        string propertyName = context?.PropertyDescriptor?.Name;

        if (instance is ILinkContextProvider contextProvider)
            return contextProvider.GetLinkEditContext(propertyName);

        if (provider?.GetService(typeof(ILinkContextProvider)) is ILinkContextProvider serviceProviderContext)
            return serviceProviderContext.GetLinkEditContext(propertyName);

        if (instance is AssetHost host)
        {
            bool isBigEndian = host.Platform.Endianness() == Endianness.Big;
            if (host.EvilHopAsset is ScriptAsset && propertyName == nameof(ScriptAsset.Events))
                return new LinkEditContext(host.Game, host.Game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed, host.AssetID, isBigEndian);

            if (host.EvilHopAsset is ProgressScriptAsset && propertyName == nameof(ProgressScriptAsset.Events))
                return new LinkEditContext(host.Game, LinkType.Progress, host.AssetID, isBigEndian);

            return new LinkEditContext(host.Game, LinkType.Normal, host.AssetID, isBigEndian);
        }

        if (instance is ScriptAsset evilScript && propertyName == nameof(ScriptAsset.Events))
            return new LinkEditContext(GameVersion.BFBB, LinkType.Timed, evilScript.Id.Value);

        if (instance is ProgressScriptAsset evilProgress && propertyName == nameof(ProgressScriptAsset.Events))
            return new LinkEditContext(GameVersion.BFBB, LinkType.Progress, evilProgress.Id.Value);

        if (instance is EvilBaseAsset evilBase)
            return new LinkEditContext(GameVersion.BFBB, LinkType.Normal, evilBase.Id.Value);

        if (instance is BaseAsset baseAsset)
            return new LinkEditContext(baseAsset.game, LinkType.Normal, baseAsset.assetID);

        return new LinkEditContext(GameVersion.BFBB, LinkType.Normal, 0);
    }
}
