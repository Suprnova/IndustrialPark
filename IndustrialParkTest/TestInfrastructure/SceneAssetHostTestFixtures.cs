using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System.Numerics;
using EvilAssetId = EvilHop.Common.AssetId;
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest.TestInfrastructure;

internal static class SceneAssetHostTestFixtures
{
    public static AssetHost CreateFogHost(
        string name,
        float startDistance = 10f,
        float endDistance = 100f,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new FogAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            StartDistance = startDistance,
            StopDistance = endDistance
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateMarkerHost(
        string name,
        SharpVector3? position = null,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new MarkerAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(pos.X, pos.Y, pos.Z)
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateMovePointHost(
        string name,
        SharpVector3? position = null,
        float zoneRadius = -1f,
        float delay = 0f,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new MovePointAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(pos.X, pos.Y, pos.Z),
            ZoneRadius = zoneRadius,
            Delay = delay
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateCameraHost(
        string name,
        SharpVector3? position = null,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new FollowCameraAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(pos.X, pos.Y, pos.Z),
            Forward = Vector3.UnitZ,
            Up = Vector3.UnitY,
            Left = Vector3.UnitX
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateTriggerHost(
        string name,
        TriggerAsset.Shape shape = TriggerAsset.Shape.Box,
        SharpVector3? position = null,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new TriggerAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Kind = shape,
            Position = new Vector3(pos.X, pos.Y, pos.Z),
            TriggerPosition0 = new Vector3(pos.X - 1f, pos.Y - 1f, pos.Z - 1f),
            TriggerPosition1 = new Vector3(pos.X + 1f, pos.Y + 1f, pos.Z + 1f)
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreatePlatformHost(
        string name,
        SharpVector3? position = null,
        uint modelId = 0,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new PlatformAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(pos.X, pos.Y, pos.Z),
            Scale = Vector3.One
        };
        asset.Physical.ModelId = new EvilAssetId(modelId);
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreatePickupHost(
        string name,
        SharpVector3? position = null,
        uint pickupHash = 0,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new PickupAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(pos.X, pos.Y, pos.Z),
            Scale = Vector3.One,
            PickupHash = pickupHash
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateBoulderHost(
        string name,
        SharpVector3? position = null,
        uint modelId = 0,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new BoulderAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(pos.X, pos.Y, pos.Z),
            Scale = Vector3.One
        };
        asset.Physical.ModelId = new EvilAssetId(modelId);
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateSimpleObjectHost(
        string name,
        SharpVector3? position = null,
        uint modelId = 0,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new SimpleObjectAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(pos.X, pos.Y, pos.Z),
            Scale = Vector3.One
        };
        asset.Physical.ModelId = new EvilAssetId(modelId);
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateSoundFxHost(
        string name,
        SharpVector3? position = null,
        bool positional = true,
        bool playFromEntity = false,
        uint attachId = 0,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new SoundFXAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(pos.X, pos.Y, pos.Z),
            Positional = positional,
            PlayFromEntity = playFromEntity,
            AttachId = new EvilAssetId(attachId)
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateLightKitHost(
        string name,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new LightKitAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateVolumeHost(
        string name,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new VolumeAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetHost CreateTeleportHost(
        string name,
        uint markerId = 0,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null)
    {
        var asset = new TeleportDynamicAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            MarkerId = new EvilAssetId(markerId)
        };
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    public static AssetGeneric CreateRawAssetFromEvilHop(
        EvilHop.Assets.Asset asset,
        GameVersion game,
        Platform platform,
        AssetType assetType)
    {
        var profile = EvilHop.Serialization.Serializer.Create(game, platform).Profile;
        byte[] data = EvilHop.Assets.AssetCodec.Write(asset, profile);
        return new AssetGeneric(asset.Name ?? string.Empty, assetType, data) { assetID = asset.Id.Value };
    }

    public static AssetGeneric CreateSimpleObjectRaw(
        string name,
        SharpVector3? position = null,
        uint modelId = 0,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        uint? id = null,
        uint surfaceId = 0,
        uint animationId = 0,
        System.Action<SimpleObjectAsset> configure = null)
    {
        var pos = position ?? SharpVector3.Zero;
        var asset = new SimpleObjectAsset
        {
            Id = new EvilAssetId(id ?? BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(pos.X, pos.Y, pos.Z),
            Scale = Vector3.One
        };
        if (modelId != 0)
            asset.Physical.ModelId = new EvilAssetId(modelId);
        if (surfaceId != 0)
            asset.Physical.SurfaceId = new EvilAssetId(surfaceId);
        if (animationId != 0)
            asset.Physical.AnimListId = new EvilAssetId(animationId);
        configure?.Invoke(asset);
        return CreateRawAssetFromEvilHop(asset, game, platform, AssetType.SimpleObject);
    }
}
