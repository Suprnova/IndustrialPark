using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilScriptAsset = EvilHop.Assets.ScriptAsset;
using LegacyLink = IndustrialPark.Assets.Link;

namespace IndustrialPark.ArchiveEditors;

public static class ScriptToTimerGroupConverter
{
    public static List<AssetHost> ConvertScriptHostToGroupOfTimerHosts(
        AssetHost host,
        Platform platform,
        Func<uint, bool> exists,
        FormatProfile formatProfile = null)
    {
        if (host == null)
            return [];

        LegacyLink[] timedLinks;
        LegacyLink[] normalLinks;

        if (host.EvilHopAsset is EvilScriptAsset evilScript)
        {
            bool isBigEndian = host.Platform.Endianness() == Endianness.Big;
            LinkType linkType = host.Game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed;
            timedLinks = LinkListCodec.ToIndustrialParkScriptLinks(evilScript.Events, host.Game, linkType, isBigEndian);
            normalLinks = LinkListCodec.ToIndustrialParkLinks(evilScript.Links, host.Game, LinkType.Normal, isBigEndian);
        }
        else if (host.LegacyAsset is AssetSCRP legacyScript)
        {
            timedLinks = legacyScript.TimedLinks ?? [];
            normalLinks = legacyScript.Links ?? [];
        }
        else
        {
            return [];
        }

        bool targetBigEndian = platform.Endianness() == Endianness.Big;
        var createdHosts = new List<AssetHost>();
        int num = 1;

        foreach (LegacyLink link in timedLinks)
        {
            AssetHost timerHost = AssetFactory.GenerateTemplateHosts(
                host.Game,
                platform,
                exists,
                AssetTemplate.Timer,
                $"{host.AssetName}_TIMER_{num:D2}",
                ignoreNumber: true,
                formatProfile: formatProfile)[0];

            var timer = (TimerAsset)timerHost.EvilHopAsset;
            timer.Seconds = link.Time;

            var timerLink = new LegacyLink(host.Game)
            {
                EventReceiveID = (ushort)BFBBEvent.Expired,
                EventSendID = link.EventSendID,
                TargetAsset = link.TargetAsset,
                ArgumentAsset = link.ArgumentAsset,
                Parameter1 = link.Parameter1,
                Parameter2 = link.Parameter2,
                Parameter3 = link.Parameter3,
                Parameter4 = link.Parameter4,
                ParameterKind1 = link.ParameterKind1,
                ParameterKind2 = link.ParameterKind2,
                ParameterKind3 = link.ParameterKind3,
                ParameterKind4 = link.ParameterKind4,
            };

            timer.Links.Clear();
            foreach (var evilLink in LinkListCodec.ToEvilHopLinks([timerLink], targetBigEndian))
                timer.Links.Add(evilLink);

            createdHosts.Add(timerHost);
            num++;
        }

        AssetHost groupHost = AssetFactory.GenerateTemplateHosts(
            host.Game,
            platform,
            exists,
            AssetTemplate.Group,
            $"{host.AssetName}_GROUP",
            ignoreNumber: true,
            formatProfile: formatProfile)[0];

        var group = (GroupAsset)groupHost.EvilHopAsset;
        group.Items.Clear();
        foreach (AssetHost timerHost in createdHosts)
            group.Items.Add(new EvilAssetId(timerHost.AssetID));

        group.Links.Clear();
        foreach (var evilLink in LinkListCodec.ToEvilHopLinks(normalLinks, targetBigEndian))
            group.Links.Add(evilLink);

        createdHosts.Insert(0, groupHost);
        return createdHosts;
    }

    public static List<IndustrialPark.Assets.Asset> ConvertScriptHostToGroupOfTimers(AssetHost host, Platform platform, Func<uint, bool> exists)
    {
        var timerHosts = ConvertScriptHostToGroupOfTimerHosts(host, platform, exists);
        return timerHosts
            .Select(h => h.LegacyAsset ?? AssetService.ConvertRecordToAsset(h.ToAssetRecord(host.Game, platform), testBuild: false, out _, host.Game))
            .ToList();
    }
}
