using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using EvilScriptAsset = EvilHop.Assets.ScriptAsset;

namespace IndustrialPark.ArchiveEditors;

public static class ScriptToTimerGroupConverter
{
    public static List<Asset> ConvertScriptHostToGroupOfTimers(AssetHost host, Platform platform, Func<uint, bool> exists)
    {
        if (host?.LegacyAsset is AssetSCRP legacyScript)
            return AssetFactory.ConvertScriptToGroupOfTimers(platform, legacyScript, exists);

        if (host?.EvilHopAsset is not EvilScriptAsset evilScript)
            return [];

        bool isBigEndian = host.Platform.Endianness() == Endianness.Big;
        LinkType linkType = host.Game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed;
        Link[] timedLinks = LinkListEditor.ToIndustrialParkScriptLinks(evilScript.Events, host.Game, linkType, isBigEndian);
        Link[] normalLinks = LinkListEditor.ToIndustrialParkLinks(evilScript.Links, host.Game, LinkType.Normal, isBigEndian);

        var assets = new List<Asset>();
        int num = 1;
        foreach (Link link in timedLinks)
        {
            var timer = (AssetTIMR)AssetFactory.GenerateTemplate(host.Game, platform, exists, AssetTemplate.Timer, $"{host.AssetName}_TIMER_{num:D2}", ignoreNumber: true)[0];
            timer.Time = link.Time;
            timer.Links = [
                new Link(timer.game)
                {
                    EventReceiveID = (ushort)BFBBEvent.Expired,
                    EventSendID = link.EventSendID,
                    TargetAsset = link.TargetAsset,
                    ArgumentAsset = link.ArgumentAsset,
                    Parameter1 = link.Parameter1,
                    Parameter2 = link.Parameter2,
                    Parameter3 = link.Parameter3,
                    Parameter4 = link.Parameter4,
                }
            ];
            assets.Add(timer);
            num++;
        }

        var group = (AssetGRUP)AssetFactory.GenerateTemplate(host.Game, platform, exists, AssetTemplate.Group, $"{host.AssetName}_GROUP", ignoreNumber: true)[0];
        group.Items = assets.Select(a => new AssetID(a.assetID)).ToArray();
        group.Links = normalLinks;
        assets.Insert(0, group);
        return assets;
    }
}
