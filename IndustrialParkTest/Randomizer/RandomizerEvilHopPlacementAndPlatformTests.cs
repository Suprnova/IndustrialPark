using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Xunit;
using EvilArchive = EvilHop.Archive;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class RandomizerEvilHopPlacementAndPlatformTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_w1_{Guid.NewGuid():N}");

    public RandomizerEvilHopPlacementAndPlatformTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void Wave1_Bfbb_PlatSpeeds_Scales_PlaceableColors_InvisibleObjects_WidescreenMenu_RoundTrip()
    {
        var sourcePath = Path.Combine(tempRoot, "mnu4.hip");
        var outputPath = Path.Combine(tempRoot, "mnu4_out.hip");

        var conveyorModel = new PlatformAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("W1_CONVEYOR")),
            Name = "W1_CONVEYOR",
            Position = new Vector3(1f, 2f, 3f),
            Scale = Vector3.One,
            Motion = new PlatformMotion.ConveyorBelt { Speed = 5f }
        };
        conveyorModel.Physical.PlatformType = PlatformType.ConveyorBelt;
        var conveyor = CreateRawAssetFromEvilHop(conveyorModel, GameVersion.BFBB, Platform.GameCube, AssetType.Platform);

        var springboardModel = new PlatformAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("W1_SPRING")),
            Name = "W1_SPRING",
            Position = new Vector3(4f, 5f, 6f),
            Scale = Vector3.One,
            Motion = new PlatformMotion.Springboard
            {
                JumpHeights = [10f, 20f, 30f],
                BounceHeight = 40f
            }
        };
        springboardModel.Physical.PlatformType = PlatformType.Springboard;
        var springboard = CreateRawAssetFromEvilHop(springboardModel, GameVersion.BFBB, Platform.GameCube, AssetType.Platform);

        var mechPlatModel = new PlatformAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("W1_MECH")),
            Name = "W1_MECH",
            Position = new Vector3(7f, 8f, 9f),
            Scale = Vector3.One,
            Motion = new EntityMotion.Mechanism
            {
                SlideTime = 4f,
                RotateTime = 6f,
                ReturnDelay = 2f,
                PostReturnDelay = 2f
            }
        };
        mechPlatModel.Physical.PlatformType = PlatformType.Mechanism;
        var mechPlat = CreateRawAssetFromEvilHop(mechPlatModel, GameVersion.BFBB, Platform.GameCube, AssetType.Platform);

        var pend = CreateRawAssetFromEvilHop(
            new PendulumAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("W1_PEND")),
                Name = "W1_PEND",
                Position = new Vector3(10f, 11f, 12f),
                Scale = Vector3.One,
                Motion = new EntityMotion.Pendulum
                {
                    Length = 8f,
                    Period = 4f,
                    Phase = 1f,
                    Range = 2f
                }
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Pendulum);

        // Button should NOT have its motion speed mutated by ShufflePlatSpeeds.
        var buttonModel = new ButtonAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("W1_BUTN")),
            Name = "W1_BUTN",
            Position = new Vector3(13f, 14f, 15f),
            Scale = new Vector3(1f, 1f, 1f),
            Motion = new EntityMotion.Mechanism
            {
                SlideTime = 10f
            }
        };
        var button = CreateRawAssetFromEvilHop(buttonModel, GameVersion.BFBB, Platform.GameCube, AssetType.Button);

        // Track platform should be skipped by ShuffleScales.
        var trackPlatModel = new PlatformAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("W1_TRACK_PLAT")),
            Name = "W1_TRACK_PLAT",
            Position = Vector3.Zero,
            Scale = new Vector3(3f, 3f, 3f)
        };
        var trackPlat = CreateRawAssetFromEvilHop(trackPlatModel, GameVersion.BFBB, Platform.GameCube, AssetType.Platform);

        // Skydome SIMP should be skipped by ShuffleScales.
        uint skydomeId = BKDRHash.Calculate("W1_SKY");
        var skydome = SceneAssetHostTestFixtures.CreateSimpleObjectRaw(
            "W1_SKY",
            new SharpDX.Vector3(0f, 0f, 0f),
            id: skydomeId,
            configure: a =>
            {
                a.Scale = new Vector3(5f, 5f, 5f);
                a.Links.Add(new EvilHop.Assets.Link
                {
                    SourceEvent = (short)BFBBEvent.SceneBegin,
                    DestinationEvent = (short)BFBBEvent.SetSkyDome,
                    DestinationAssetId = new EvilHop.Common.AssetId(skydomeId)
                });
            });

        // Normal SIMP should be scaled, colored, and made invisible.
        var normalSimp = SceneAssetHostTestFixtures.CreateSimpleObjectRaw(
            "W1_SIMP",
            new SharpDX.Vector3(2f, 2f, 2f),
            configure: a =>
            {
                a.ColorMultiplier = new EvilHop.Primitives.Rgba(1f, 1f, 1f, 1f);
                a.EntityFlags = EntityFlags.Visible;
            });

        // Keep-visible SIMP should stay visible.
        var keepVisibleSimp = SceneAssetHostTestFixtures.CreateSimpleObjectRaw(
            "W1_KEEP_VIS",
            new SharpDX.Vector3(3f, 3f, 3f),
            modelId: BKDRHash.Calculate("trailer_hitch"),
            configure: a =>
            {
                a.ColorMultiplier = new EvilHop.Primitives.Rgba(1f, 1f, 1f, 1f);
                a.EntityFlags = EntityFlags.Visible;
            });

        // WidescreenMenu UI assets.
        var uiAssets = new List<IndustrialPark.Assets.Asset>
        {
            CreateUiRaw("AAA MNU4 CAUSTICS SURFACE UI", new Vector3(100f, 50f, 0f), scaleX: 3f),
            CreateUiRaw("BLUE ALPHA 1 BAMBOO UI", new Vector3(100f, 50f, 0f), scaleX: 3f),
            CreateUiRaw("BLUE ALPHA 2 BAMBOO UI", new Vector3(100f, 50f, 0f), scaleX: 3f),
            CreateUiRaw("BLUE ALPHA 3 BAMBOO UI", new Vector3(100f, 50f, 0f), scaleX: 3f),
            CreateUiRaw("BLUE ALPHA 1 UI", new Vector3(200f, 50f, 0f), width: 300),
            CreateUiRaw("BLUE ALPHA 2 UI", new Vector3(200f, 50f, 0f), width: 300),
            CreateUiRaw("BLUE ALPHA 3 UI", new Vector3(200f, 50f, 0f), width: 300),
        };

        var allInput = new List<IndustrialPark.Assets.Asset>
        {
            conveyor, springboard, mechPlat, pend, button, trackPlat, skydome, normalSimp, keepVisibleSimp
        };
        allInput.AddRange(uiAssets);

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, allInput);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 42);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.PlatformSpeed = true;
        settings.speedMin = 2.0f;
        settings.speedMax = 2.0f;
        settings.Scale_Of_Things = true;
        settings.scaleMin = 2.0f;
        settings.scaleMax = 2.0f;
        settings.Colors = true;
        settings.brightColors = true;
        settings.strongColors = false;
        settings.invisibleObjects = true;

        Assert.True(archive.Randomize(settings));
        Assert.True(archive.WidescreenMenu());

        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
        var assets = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();

        var savedConveyor = assets.OfType<PlatformAsset>().Single(a => a.Id.Value == conveyor.assetID);
        var conveyorMotion = Assert.IsType<PlatformMotion.ConveyorBelt>(savedConveyor.Motion);
        Assert.Equal(10f, conveyorMotion.Speed, 3);
        Assert.Equal(2f, savedConveyor.Scale.X, 3);

        var savedSpring = assets.OfType<PlatformAsset>().Single(a => a.Id.Value == springboard.assetID);
        var springMotion = Assert.IsType<PlatformMotion.Springboard>(savedSpring.Motion);
        Assert.Equal(20f, springMotion.JumpHeights[0], 3);
        Assert.Equal(40f, springMotion.JumpHeights[1], 3);
        Assert.Equal(60f, springMotion.JumpHeights[2], 3);
        Assert.Equal(80f, springMotion.BounceHeight, 3);

        var savedMech = assets.OfType<PlatformAsset>().Single(a => a.Id.Value == mechPlat.assetID);
        var mechMotion = Assert.IsType<EntityMotion.Mechanism>(savedMech.Motion);
        Assert.Equal(2f, mechMotion.SlideTime, 3);
        Assert.Equal(3f, mechMotion.RotateTime, 3);

        var savedPend = assets.OfType<PendulumAsset>().Single(a => a.Id.Value == pend.assetID);
        Assert.Equal(4f, savedPend.Motion.Length, 3);
        Assert.Equal(2f, savedPend.Motion.Period, 3);

        // Button motion speed untouched, scale doubled.
        var savedButton = assets.OfType<ButtonAsset>().Single(a => a.Id.Value == button.assetID);
        var btnMotion = Assert.IsType<EntityMotion.Mechanism>(savedButton.Motion);
        Assert.Equal(10f, btnMotion.SlideTime, 3);
        Assert.Equal(2f, savedButton.Scale.X, 3);

        // Track & skydome scales untouched.
        var savedTrack = assets.OfType<PlatformAsset>().Single(a => a.Id.Value == trackPlat.assetID);
        Assert.Equal(3f, savedTrack.Scale.X, 3);
        var savedSky = assets.OfType<SimpleObjectAsset>().Single(a => a.Id.Value == skydome.assetID);
        Assert.Equal(5f, savedSky.Scale.X, 3);

        // Normal SIMP invisible + bright color applied; keepVisible SIMP stayed visible.
        var savedSimp = assets.OfType<SimpleObjectAsset>().Single(a => a.Id.Value == normalSimp.assetID);
        Assert.Equal(0f, savedSimp.ColorMultiplier.A, 3);
        Assert.Equal(EntityFlags.None, savedSimp.EntityFlags);
        Assert.InRange(savedSimp.ColorMultiplier.R, 0.5f, 1.0f);

        var savedKeep = assets.OfType<SimpleObjectAsset>().Single(a => a.Id.Value == keepVisibleSimp.assetID);
        Assert.Equal(1f, savedKeep.ColorMultiplier.A, 3);

        // WidescreenMenu assertions.
        var savedScaledUi = assets.OfType<UIAsset>().Single(a => a.Id.Value == BKDRHash.Calculate("AAA MNU4 CAUSTICS SURFACE UI"));
        Assert.Equal(4f, savedScaledUi.Scale.X, 3);

        var savedWidenedUi = assets.OfType<UIAsset>().Single(a => a.Id.Value == BKDRHash.Calculate("BLUE ALPHA 1 UI"));
        Assert.Equal((ushort)400, savedWidenedUi.Width);
        Assert.Equal(93f, savedWidenedUi.Position.X, 3);
    }

    [Fact]
    public void Wave1_Tssm_ShuffleFloatingBlocks_SetDeltaToDriven_And_DynaColors_RoundTrip()
    {
        var sourcePath = Path.Combine(tempRoot, "fb01.hip");
        var outputPath = Path.Combine(tempRoot, "fb01_out.hip");

        var platA = CreatePlatformRaw("BLOCK_A", new Vector3(10f, 0f, 0f), "block_model", GameVersion.TSSM);
        var platB = CreatePlatformRaw("BLOCK_B", new Vector3(50f, 0f, 0f), "block_model", GameVersion.TSSM);
        var dizzyPlat = CreatePlatformRaw("DIZZY_BLOCK", new Vector3(99f, 0f, 0f), "block_model", GameVersion.TSSM);

        var drivenSimp = SceneAssetHostTestFixtures.CreateSimpleObjectRaw(
            "DRIVEN_PROP",
            new SharpDX.Vector3(12f, 5f, 0f),
            game: GameVersion.TSSM,
            configure: a => a.Links.Add(new EvilHop.Assets.Link
            {
                SourceEvent = (short)TSSMEvent.SceneBegin,
                DestinationEvent = (short)TSSMEvent.Drivenby,
                DestinationAssetId = new EvilHop.Common.AssetId(platA.assetID)
            }));

        var crateModel = new EnemySBSupplyCrateDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TSSM_CRATE")),
            Name = "TSSM_CRATE",
            Position = new Vector3(1f, 2f, 3f)
        };
        crateModel.Physical.ModelId = new EvilHop.Common.AssetId((uint)EnemySupplyCrateType.crate_wood_bind);
        var crate = CreateRawAssetFromEvilHop(crateModel, GameVersion.TSSM, Platform.GameCube, AssetType.Dynamic);

        var enemyModel = new EnemySBStandardDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TSSM_ENEMY")),
            Name = "TSSM_ENEMY",
            Position = new Vector3(4f, 5f, 6f)
        };
        enemyModel.Physical.ModelId = new EvilHop.Common.AssetId((uint)EnemyStandardType.fogger_gg_bind);
        var enemy = CreateRawAssetFromEvilHop(enemyModel, GameVersion.TSSM, Platform.GameCube, AssetType.Dynamic);

        WriteSyntheticHip(sourcePath, GameVersion.TSSM, Platform.GameCube, [platA, platB, dizzyPlat, drivenSimp, crate, enemy]);

        var archive = OpenRandomizable(sourcePath, GameVersion.TSSM, Platform.GameCube, 7);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.FloatingBlockChallenge = true;
        settings.Colors = true;
        settings.brightColors = true;
        settings.strongColors = false;

        Assert.True(archive.Randomize(settings));
        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.TSSM, Platform.GameCube));
        var assets = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();

        var savedA = assets.OfType<PlatformAsset>().Single(a => a.Id.Value == platA.assetID);
        var savedB = assets.OfType<PlatformAsset>().Single(a => a.Id.Value == platB.assetID);
        var savedDizzy = assets.OfType<PlatformAsset>().Single(a => a.Id.Value == dizzyPlat.assetID);
        var savedDriven = assets.OfType<SimpleObjectAsset>().Single(a => a.Id.Value == drivenSimp.assetID);

        // Dizzy block must remain untouched.
        Assert.Equal(99f, savedDizzy.Position.X, 3);

        // Driven prop must maintain its exact (+2, +5, 0) offset from BLOCK_A after shuffle.
        Assert.Equal(savedA.Position.X + 2f, savedDriven.Position.X, 3);
        Assert.Equal(savedA.Position.Y + 5f, savedDriven.Position.Y, 3);

        // Platforms A and B must have the original set of positions {10, 50}.
        Assert.Equal([10f, 50f], new[] { savedA.Position.X, savedB.Position.X }.OrderBy(x => x).ToArray());

        // TSSM Enemy:SB dynamics colored via Typed EvilHop models.
        var savedCrate = assets.OfType<EnemySBSupplyCrateDynamicAsset>().Single();
        var savedEnemy = assets.OfType<EnemySBStandardDynamicAsset>().Single();
        Assert.InRange(savedCrate.ColorMultiplier.R, 0.5f, 1.0f);
        Assert.InRange(savedEnemy.ColorMultiplier.G, 0.5f, 1.0f);
    }

    [Fact]
    public void Wave1_UntypedFallbacks_IncrediblesEnemySB_N100FBoulder_TssmDestructible_Work()
    {
        // 1. Incredibles Enemy:IN2:Rat (Untyped in EvilHop 0.9.0)
        var incPath = Path.Combine(tempRoot, "inc01.hip");
        var incEnemy = new DynaEnemyIN2Rat("INC_ENEMY", new SharpDX.Vector3(0f, 0f, 0f))
        {
            ColorRed = 0f,
            ColorGreen = 0f,
            ColorBlue = 0f
        };
        WriteSyntheticHip(incPath, GameVersion.Incredibles, Platform.GameCube, [incEnemy]);
        var incArchive = OpenRandomizable(incPath, GameVersion.Incredibles, Platform.GameCube, 11);
        Assert.Equal(SupportState.Untyped, incArchive.GetAssetHost(incEnemy.assetID).SupportState);

        var colorSettings = new RandomizerSettings();
        colorSettings.SetAllFalse();
        colorSettings.Colors = true;
        colorSettings.brightColors = true;
        Assert.True(incArchive.Randomize(colorSettings));
        var mutatedIncEnemy = incArchive.GetAsset<DynaEnemyIN2Rat>(incEnemy.assetID);
        Assert.InRange((float)mutatedIncEnemy.ColorRed, 0.5f, 1.0f);

        // 2. N100F Boulder (Untyped in EvilHop; preserved as raw AssetGeneric after legacy AssetBOUL retirement)
        var scoobyPath = Path.Combine(tempRoot, "b001.hip");
        var scoobyBoulder = CreateRawAssetFromEvilHop(
            new BoulderAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SCOOBY_BOUL")),
                Name = "SCOOBY_BOUL",
                Position = new Vector3(1f, 2f, 3f),
                Scale = Vector3.One
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Boulder);
        WriteSyntheticHip(scoobyPath, GameVersion.N100F, Platform.GameCube, [scoobyBoulder]);
        var scoobyArchive = OpenRandomizable(scoobyPath, GameVersion.N100F, Platform.GameCube, 12);
        Assert.Equal(SupportState.Untyped, scoobyArchive.GetAssetHost(scoobyBoulder.assetID).SupportState);
        Assert.IsType<AssetGeneric>(scoobyArchive.GetAsset(scoobyBoulder.assetID));

        // 3. TSSM DestructibleObject (Untyped in EvilHop; preserved as raw AssetGeneric after legacy AssetDSTR retirement)
        var tssmPath = Path.Combine(tempRoot, "bb02.hip");
        var tssmDstr = CreateRawAssetFromEvilHop(
            new DestructibleObjectAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TSSM_DSTR")),
                Name = "TSSM_DSTR",
                Position = new Vector3(1f, 2f, 3f),
                Scale = Vector3.One,
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.DestructibleObject);
        WriteSyntheticHip(tssmPath, GameVersion.TSSM, Platform.GameCube, [tssmDstr]);
        var tssmArchive = OpenRandomizable(tssmPath, GameVersion.TSSM, Platform.GameCube, 13);
        Assert.Equal(SupportState.Untyped, tssmArchive.GetAssetHost(tssmDstr.assetID).SupportState);
        Assert.IsType<AssetGeneric>(tssmArchive.GetAsset(tssmDstr.assetID));
    }

    private static AssetGeneric CreatePlatformRaw(string name, Vector3 position, string modelName, GameVersion game)
    {
        var plat = new PlatformAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Position = position,
            Scale = Vector3.One
        };
        plat.Physical.ModelId = new EvilHop.Common.AssetId(BKDRHash.Calculate(modelName));
        return CreateRawAssetFromEvilHop(plat, game, Platform.GameCube, AssetType.Platform);
    }

    private static AssetGeneric CreateUiRaw(string name, Vector3 position, float scaleX = 1f, ushort width = 0)
    {
        var ui = new UIAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Position = position,
            Scale = new Vector3(scaleX, 1f, 1f),
            Width = width
        };
        return CreateRawAssetFromEvilHop(ui, GameVersion.BFBB, Platform.GameCube, AssetType.UI);
    }

    private static AssetGeneric CreateRawAssetFromEvilHop(
        EvilHop.Assets.Asset evilAsset,
        GameVersion game,
        Platform platform,
        AssetType assetType)
    {
        byte[] data = AssetCodec.Write(evilAsset, Serializer.Create(game, platform).Profile);
        return new AssetGeneric(evilAsset.Name, assetType, data) { assetID = evilAsset.Id.Value };
    }

    private RandomizableArchive OpenRandomizable(string path, GameVersion game, Platform platform, int seed)
    {
        return RandomizableArchive.Open(
            path,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            },
            new Random(seed),
            tempRoot);
    }

    private static void WriteSyntheticHip(
        string outputPath,
        GameVersion game,
        Platform platform,
        IReadOnlyList<IndustrialPark.Assets.Asset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath));

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var records = new List<AssetRecord>(assets.Count);
        foreach (var asset in assets)
        {
            asset.SetGame(game);
            records.Add(AssetService.BuildAssetRecord(asset, platform));
        }

        var layers = LayerService.BuildLayers(assets, game).Select(l => l.ToLayerEntry()).ToList();
        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = []
        };

        var container = new ArchiveContainer(game, platform, package, records, layers, hipb);
        new EvilHopContainerAdapter().Save(container, outputPath, includeHipb: true);
    }
}
