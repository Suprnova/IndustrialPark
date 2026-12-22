using EvilHop.Blocks;
using EvilHop.Serialization;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.Archives;

public static class ArchiveService
{
    public static ArchivePackageMetadata GeneratePackage(Platform platform, GameVersion game, DateTime fileDate, string dateString, FormatProfile formatProfile = null)
    {
        var resolvedProfile = ArchiveSession.ResolveFormatProfile(formatProfile, game, platform);
        var serializer = Serializer.Create(resolvedProfile);
        var evilArchive = EvilHop.Archive.Create(serializer);
        var packageBlock = evilArchive.Roots.OfType<Package>().First();

        int createdDate = (int)((DateTimeOffset)fileDate).ToUnixTimeSeconds();
        int modifiedDate = (int)((DateTimeOffset)DateTime.Now).ToUnixTimeSeconds();

        var clientVersion = game == GameVersion.N100F && !resolvedProfile.StreamDataHasPaddingField
            ? ClientVersion.N100FPrototype
            : packageBlock.Version.ClientVersion;

        ArchivePlatformMetadata plat = packageBlock.Platform != null
            ? new ArchivePlatformMetadata
            {
                PlatformId = packageBlock.Platform.PlatformId ?? "",
                PlatformName = packageBlock.Platform.PlatformName,
                Region = packageBlock.Platform.Region ?? "",
                Language = packageBlock.Platform.Language ?? "",
                GameName = packageBlock.Platform.GameName ?? ""
            }
            : null;

        return new ArchivePackageMetadata
        {
            SubVersion = packageBlock.Version.SubVersion,
            ClientVersion = clientVersion,
            CompatVersion = packageBlock.Version.CompatVersion,
            Flags = packageBlock.Flags.Flags,
            CreatedDate = createdDate,
            CreatedDateString = dateString ?? "",
            ModifiedDate = modifiedDate,
            Platform = plat
        };
    }

    public static ArchiveContainer BuildContainer(ArchiveSession session, IEnumerable<Asset> assets, LayerRepository layerManager) =>
        BuildContainer(session, assets.Select(asset => AssetHost.FromLegacy(asset, session.Platform, asset.alignment, session.FormatProfile)), layerManager);

    public static ArchiveContainer BuildContainer(
        ArchiveSession session,
        IEnumerable<AssetHost> hosts,
        LayerRepository layerManager,
        EvilHop.Archive evilHopArchive = null,
        EvilHop.Assets.AssetSession assetSession = null,
        bool deferEvilHopSerialization = false)
    {
        var hostList = hosts as IList<AssetHost> ?? hosts.ToList();
        var assetRecords = new List<AssetRecord>(hostList.Count);

        var layers = layerManager.AutoLayers
            ? LayerService.BuildLayers(hostList, session.Game).Select(l => l.ToLayerEntry()).ToList()
            : layerManager.ToLayerEntries().ToList();

        // A PS2 sound table lists its sounds in the order of the layer that holds them.
        var layerPositions = new Dictionary<uint, int>();
        if (session.Platform == Platform.PlayStation2)
            foreach (uint id in layers.SelectMany(layer => layer.AssetIds))
                layerPositions.TryAdd(id, layerPositions.Count);

        foreach (var host in hostList)
        {
            if (host.LegacyAsset != null)
            {
                host.LegacyAsset.SetGame(session.Game);
                if (host.LegacyAsset is AssetSNDI_PS2 sndips2)
                    sndips2.OrderEntries(layerPositions);
            }
            else if (host.EvilHopAsset is EvilHop.Assets.SoundInfoAsset evilSndi)
            {
                if (session.Platform == Platform.PlayStation2)
                    EvilHopSoundInfoAdapter.OrderPs2Entries(evilSndi, layerPositions);
                else
                    EvilHopSoundInfoAdapter.NormalizeEntryOrder(evilSndi, session.Game, session.Platform);
            }

            bool includePayload = !(deferEvilHopSerialization && (host.IsEvilHopBacked || host.HasBackingPayloadAsset));
            assetRecords.Add(host.ToAssetRecord(session.Game, session.Platform, includePayload: includePayload));
        }

        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = Convert.ToInt32(layerManager.AutoLayers),
            ScoobyPlatform = session.Platform,
            IncrediblesGame = session.Game,
            LayerNames = layerManager.GetLayerNames()
        };

        session.SetModDate((int)((DateTimeOffset)DateTime.Now).ToUnixTimeSeconds());

        return new ArchiveContainer(
            session.Game,
            session.Platform,
            session.Package,
            assetRecords,
            layers,
            hipb,
            evilHopArchive: evilHopArchive,
            formatProfile: session.FormatProfile)
        {
            AssetSession = layerManager.AutoLayers ? null : assetSession,
            AssetHosts = hostList as IReadOnlyList<AssetHost> ?? hostList.ToList()
        };
    }

    public static void LogAssetOrder(Archive archive, Dictionary<uint, AssetRecord> records)
    {
        var tempLog = new List<string>();
        var diff = false;
        for (int i = 0; i < archive.LayerCount; i++)
        {
            tempLog.Add(archive.GetLayerType(i).ToString());
            foreach (var u in archive.GetLayerAssetIDs(i))
            {
                var assetHost = archive.GetHost(u);
                string line = assetHost.AssetType.ToString();
                if (assetHost.LegacyAsset is AssetPLAT plat)
                    line += " " + plat.PlatformType.ToString();
                else if (assetHost.LegacyAsset is AssetDYNA dyna)
                    line += " " + dyna.Type.ToString();
                else if (assetHost.EvilHopAsset is EvilHop.Assets.PlatformAsset evilPlat)
                    line += " " + evilPlat.Physical.PlatformType.ToString();
                else if (assetHost.EvilHopAsset is EvilHop.Assets.DynamicAsset evilDyna)
                    line += " " + evilDyna.Kind.ToString();
                if (!tempLog.Contains(line))
                    tempLog.Add(line);
            }

            var list = archive.GetLayerAssetIDs(i);
            var sortedList = archive.GetLayerAssetIDs(i).OrderBy(u => ArchiveAssetOrdering.GetCompareValue(records[u], archive.FormatProfile)).ToList();
            if (!Enumerable.SequenceEqual(list, sortedList))
            {
                diff = true;
                tempLog.Add("sorting failed");
                var exp = "";
                foreach (var l in list)
                    exp += l.ToString("X8") + " ";
                var res = "";
                foreach (var l in sortedList)
                    res += l.ToString("X8") + " ";
                tempLog.Add(exp);
                tempLog.Add(res);
            }

            tempLog.Add("");
        }

        if (diff)
            File.WriteAllLines(Path.GetFileName(archive.CurrentFilePath) + "_orderlog.txt", tempLog.ToArray());
    }
}
