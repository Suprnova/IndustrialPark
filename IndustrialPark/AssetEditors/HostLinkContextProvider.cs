using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

internal sealed class HostLinkContextProvider : ILinkContextProvider
{
    private readonly AssetHost primaryHost;

    public HostLinkContextProvider(AssetHost host)
    {
        primaryHost = host;
    }

    public HostLinkContextProvider(IEnumerable<AssetHost> hosts)
    {
        primaryHost = hosts?.FirstOrDefault(h => h != null);
    }

    public LinkEditContext GetLinkEditContext(string propertyName)
    {
        if (primaryHost == null)
            return new LinkEditContext(GameVersion.BFBB, LinkType.Normal, 0, false);

        bool isBigEndian = primaryHost.Platform.Endianness() == Endianness.Big;

        if ((primaryHost.LegacyAsset is AssetSCRP && propertyName == nameof(AssetSCRP.TimedLinks)) ||
            (primaryHost.EvilHopAsset is ScriptAsset && propertyName == nameof(ScriptAsset.Events)))
            return new LinkEditContext(
                primaryHost.Game,
                primaryHost.Game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed,
                primaryHost.AssetID,
                isBigEndian,
                primaryHost.Platform);

        if ((primaryHost.LegacyAsset is AssetPGRS && propertyName == nameof(AssetPGRS.ProgressLinks)) ||
            (primaryHost.EvilHopAsset is ProgressScriptAsset && propertyName == nameof(ProgressScriptAsset.Events)))
            return new LinkEditContext(primaryHost.Game, LinkType.Progress, primaryHost.AssetID, isBigEndian, primaryHost.Platform);

        return new LinkEditContext(primaryHost.Game, LinkType.Normal, primaryHost.AssetID, isBigEndian, primaryHost.Platform);
    }
}
