using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System.Collections.Generic;
using IndustrialPark.AssetEditors;
using EvilAssetId = EvilHop.Common.AssetId;

namespace IndustrialParkTest.TestInfrastructure;

internal static class LogicAssetHostTestFixtures
{
    public static AssetHost CreateTextHost(
        string name,
        string text = "",
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new TextAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Text = text ?? string.Empty
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateScriptHost(
        string name,
        float scaleFactor = 1f,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new ScriptAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            ScaleFactor = scaleFactor
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateProgressScriptHost(
        string name,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new ProgressScriptAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateFlyHost(
        string name,
        IEnumerable<FlyAsset.Key> keys = null,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new FlyAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name
        };
        if (keys != null)
        {
            foreach (var key in keys)
                asset.Keys.Add(key);
        }
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateFlyHost(
        string name,
        IEnumerable<FlyFrame> frames,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        return CreateFlyHost(name, FlyFrameHostCodec.ToFlyKeys(frames), game, platform, id);
    }

    public static AssetHost CreateSoundGroupHost(
        string name,
        float innerRadius = 8f,
        float outerRadius = 25f,
        IEnumerable<SoundGroupAsset.Entry> entries = null,
        GameVersion game = GameVersion.Incredibles,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new SoundGroupAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            InnerRadius = innerRadius,
            OuterRadius = outerRadius
        };
        if (entries != null)
        {
            foreach (var entry in entries)
                asset.Entries.Add(entry);
        }
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreatePickupTypesHost(
        string name,
        IEnumerable<PickupTypesAsset.Entry> entries = null,
        GameVersion game = GameVersion.Incredibles,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new PickupTypesAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Version = 3
        };
        if (entries != null)
        {
            foreach (var entry in entries)
                asset.Entries.Add(entry);
        }
        return AssetHost.FromEvilHop(asset, game, platform);
    }
}
