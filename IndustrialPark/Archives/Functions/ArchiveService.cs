using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.Archives;

public static class ArchiveService
{
    public static ArchivePackageMetadata GeneratePackage(Platform platform, GameVersion game, DateTime fileDate, string dateString)
    {
        int createdDate = (int)((DateTimeOffset)fileDate).ToUnixTimeSeconds();
        int modifiedDate = (int)((DateTimeOffset)DateTime.Now).ToUnixTimeSeconds();
        PackFlags flags = PackFlags.Default;
        ClientVersion clientVersion = game == GameVersion.N100F ? ClientVersion.N100FRelease : ClientVersion.Default;
        ArchivePlatformMetadata plat = null;

        switch (game)
        {
            case GameVersion.N100F:
                break;
            case GameVersion.BFBB:
                string targetPlatform = "";
                string targetPlatformName = "";
                switch (platform)
                {
                    case Platform.GameCube:
                        flags = PackFlags.Platform | PackFlags.LanguageUSCommon | PackFlags.NTSC | PackFlags.GameCube | PackFlags.Default;
                        targetPlatform = "GC";
                        targetPlatformName = "GameCube";
                        break;
                    case Platform.PlayStation2:
                        flags = PackFlags.Platform | PackFlags.LanguageUSCommon | PackFlags.NTSC | PackFlags.PlayStation2 | PackFlags.Default;
                        targetPlatform = "P2";
                        targetPlatformName = "PlayStation 2";
                        break;
                    case Platform.Xbox:
                        flags = PackFlags.Platform | PackFlags.LanguageUSCommon | PackFlags.NTSC | PackFlags.Xbox | PackFlags.Default;
                        targetPlatform = "XB";
                        targetPlatformName = "Xbox";
                        break;
                }
                plat = new ArchivePlatformMetadata
                {
                    PlatformId = targetPlatform,
                    PlatformName = targetPlatformName,
                    Region = "NTSC",
                    Language = "US Common",
                    GameName = "Sponge Bob"
                };
                break;
            case GameVersion.Incredibles:
            case GameVersion.TSSM:
            case GameVersion.ROTU:
            case GameVersion.Ratatouille:
                string incTarget = platform switch
                {
                    Platform.Xbox => "BX",
                    Platform.GameCube => "GC",
                    Platform.PlayStation2 => "PS2",
                    _ => ""
                };
                plat = new ArchivePlatformMetadata
                {
                    PlatformId = incTarget,
                    Region = "NTSC",
                    Language = "US",
                    GameName = "Incredibles"
                };
                break;
        }

        return new ArchivePackageMetadata
        {
            SubVersion = 2,
            ClientVersion = clientVersion,
            CompatVersion = 1,
            Flags = flags,
            CreatedDate = createdDate,
            CreatedDateString = dateString ?? "",
            ModifiedDate = modifiedDate,
            Platform = plat
        };
    }

    public static ArchiveContainer BuildContainer(ArchiveSession session, IEnumerable<Asset> assets, LayerRepository layerManager) =>
        BuildContainer(session, assets.Select(asset => AssetHost.FromLegacy(asset, session.Platform, asset.alignment)), layerManager);

    public static ArchiveContainer BuildContainer(ArchiveSession session, IEnumerable<AssetHost> hosts, LayerRepository layerManager)
    {
        var hostList = hosts as IList<AssetHost> ?? hosts.ToList();
        var assetRecords = new List<AssetRecord>(hostList.Count);

        foreach (var host in hostList)
        {
            if (host.LegacyAsset != null)
            {
                host.LegacyAsset.SetGame(session.Game);
                if (host.LegacyAsset is AssetSNDI_PS2 sndips2)
                    sndips2.OrderEntries();
            }
            else if (host.EvilHopAsset is EvilHop.Assets.SoundInfoAsset evilSndi)
            {
                EvilHopSoundInfoAdapter.NormalizeEntryOrder(evilSndi, session.Game, session.Platform);
            }

            assetRecords.Add(host.ToAssetRecord(session.Game, session.Platform));
        }

        var layers = layerManager.AutoLayers
            ? LayerService.BuildLayers(hostList, session.Game).Select(l => l.ToLayerEntry()).ToList()
            : layerManager.ToLayerEntries().ToList();

        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = Convert.ToInt32(layerManager.AutoLayers),
            ScoobyPlatform = session.Platform,
            IncrediblesGame = session.Game,
            LayerNames = layerManager.GetLayerNames()
        };

        session.SetModDate((int)((DateTimeOffset)DateTime.Now).ToUnixTimeSeconds());

        return new ArchiveContainer(session.Game, session.Platform, session.Package, assetRecords, layers, hipb);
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
            var sortedList = archive.GetLayerAssetIDs(i).OrderBy(u => ArchiveAssetOrdering.GetCompareValue(records[u], archive.Game)).ToList();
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
