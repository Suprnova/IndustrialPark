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
public sealed class RandomizerEvilHopPortTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_evilhop_{Guid.NewGuid():N}");

    public RandomizerEvilHopPortTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void RandomizableArchive_PortedBfbbPasses_MutateAndRoundTripThroughEvilHop070()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01.hip");
        var outputPath = Path.Combine(tempRoot, "bb01_out.hip");

        var timer = CreateRawAssetFromEvilHop(
            new TimerAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_TIMER")),
                Name = "PORT_TIMER",
                Seconds = 10.0f
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Timer);
        var surfModel = new SurfaceAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_SURF")),
            Name = "PORT_SURF"
        };
        surfModel.Uvfxs[0].TranslationSpeed = new Vector3(2.0f, 3.0f, 0f);
        var surf = CreateRawAssetFromEvilHop(surfModel, GameVersion.BFBB, Platform.GameCube, AssetType.Surface);

        var flyHost = LogicAssetHostTestFixtures.CreateFlyHost(
            "PORT_FLY",
            [
                new FlyFrame { FrameNumber = 0 },
                new FlyFrame { FrameNumber = 1 }
            ],
            GameVersion.BFBB,
            Platform.GameCube);
        var fly = new AssetGeneric(flyHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube));

        var boulder = CreateRawAssetFromEvilHop(
            new BoulderAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_BOUL")),
                Name = "PORT_BOUL",
                Position = new Vector3(1f, 2f, 3f),
                Scale = Vector3.One,
                Gravity = 9.8f,
                Mass = 5.0f,
                Bounce = 0.5f,
                Friction = 0.4f,
                StaticFriction = 0.3f,
                MaxVelocity = 20.0f,
                MaxAngularVelocity = 10.0f,
                Stickiness = 0.2f,
                BounceDamping = 0.1f,
                KillTimer = 15.0f,
                InnerRadius = 1.0f,
                OuterRadius = 2.0f
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Boulder);

        var pickup1 = CreateRawAssetFromEvilHop(
            new PickupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_PKUP_01")),
                Name = "PORT_PKUP_01",
                Position = new Vector3(10f, 20f, 30f),
                Scale = Vector3.One,
                PickupHash = BKDRHash.Calculate("pickup_shiny_red")
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Pickup);
        var pickup2 = CreateRawAssetFromEvilHop(
            new PickupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_PKUP_02")),
                Name = "PORT_PKUP_02",
                Position = new Vector3(40f, 50f, 60f),
                Scale = Vector3.One,
                PickupHash = BKDRHash.Calculate("pickup_shiny_blue")
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Pickup);
        var mvpt = CreateRawAssetFromEvilHop(
            new MovePointAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_MVPT")),
                Name = "PORT_MVPT",
                Position = new Vector3(5f, 6f, 7f),
                ArenaRadius = 8.0f,
                ZoneRadius = 4.0f,
                Delay = 2.0f
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.MovePoint);
        var cam1 = CreateRawAssetFromEvilHop(
            new FollowCameraAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_CAM_01")),
                Name = "PORT_CAM_01",
                Position = new Vector3(1f, 2f, 3f),
                Forward = Vector3.UnitZ,
                Up = Vector3.UnitY,
                Left = Vector3.UnitX
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Camera);
        var cam2 = CreateRawAssetFromEvilHop(
            new FollowCameraAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_CAM_02")),
                Name = "PORT_CAM_02",
                Position = new Vector3(4f, 5f, 6f),
                Forward = Vector3.UnitZ,
                Up = Vector3.UnitY,
                Left = Vector3.UnitX
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Camera);
        var busStop = CreateRawAssetFromEvilHop(
            new BusStopDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_BUSSTOP")),
                Name = "PORT_BUSSTOP",
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic);
        var lodt = SyntheticTableAssetFixtures.CreateSyntheticLodt(
            "PORT_LODT",
            [
                new LODTableAsset.Entry
                {
                    BaseModelId = new EvilHop.Common.AssetId(new AssetID("MODEL_A")),
                    NoRenderDistance = 100f,
                    Lod1Distance = 20f,
                    Lod2Distance = 40f,
                    Lod3Distance = 60f
                }
            ]);
        var portal = CreateRawAssetFromEvilHop(
            new PortalAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_WARP")),
                Name = "PORT_WARP",
                SceneId = "JF01",
                Angle = 45f,
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Portal);

        WriteSyntheticHip(
            sourcePath,
            GameVersion.BFBB,
            Platform.GameCube,
            [timer, surf, fly, boulder, pickup1, pickup2, mvpt, cam1, cam2, busStop, lodt, portal]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            },
            new Random(1337),
            tempRoot);

        // Verify AssetHost reports EvilHop-backed Typed support for all ported assets.
        foreach (var host in archive.GetAssetHosts())
        {
            Assert.True(host.IsEvilHopBacked, $"Expected {host.AssetName} ({host.AssetKind}) to be EvilHop-backed.");
            Assert.Equal(SupportState.Typed, host.SupportState);
        }

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Timers = true;
        settings.timerMin = 2.0f;
        settings.timerMax = 2.0f;
        settings.Texture_Animations = true;
        settings.surfMin = 2.0f;
        settings.surfMax = 2.0f;
        settings.disableFlythroughs = true;
        settings.BoulderSettings = true;
        settings.boulderMin = 2.0f;
        settings.boulderMax = 2.0f;
        settings.Pickups = true;
        settings.MovePoint_Radius = true;
        settings.mvptMin = 2.0f;
        settings.mvptMax = 2.0f;
        settings.Cameras = true;
        settings.PlayerCharacters = true;

        Assert.True(archive.Randomize(settings));
        Assert.True(archive.MultiplyLODT(2.5f));

        var warpNames = new List<string> { "GL01" };
        var warpOutput = new List<(string, string, string)>();
        var markerNames = new Dictionary<string, List<string>> { ["gl01"] = ["FROMHB01"] };
        Assert.Equal(["JF01"], archive.GetWarpNames([]));
        Assert.True(archive.SetWarpNames([], ref warpNames, ref warpOutput, ["GL01"], ref markerNames));

        archive.Save(outputPath);

        // Read back directly using EvilHop 0.9.0's Archive.Load + ReadAssets() to confirm on-disk validity.
        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
        var view = evilArchive.ReadAssets();
        var allAssets = view.Layers.SelectMany(l => l.Assets).ToList();

        var savedTimer = Assert.Single(allAssets.OfType<TimerAsset>());
        Assert.Equal(20.0f, savedTimer.Seconds, 3);

        var savedSurf = Assert.Single(allAssets.OfType<SurfaceAsset>());
        Assert.Equal(4.0f, savedSurf.Uvfxs[0].TranslationSpeed.X, 3);
        Assert.Equal(6.0f, savedSurf.Uvfxs[0].TranslationSpeed.Y, 3);

        var savedFly = Assert.Single(allAssets.OfType<FlyAsset>());
        Assert.Single(savedFly.Keys);

        var savedBoulder = Assert.Single(allAssets.OfType<BoulderAsset>());
        Assert.Equal(19.6f, savedBoulder.Gravity, 3);
        Assert.Equal(10.0f, savedBoulder.Mass, 3);

        var savedMvpt = Assert.Single(allAssets.OfType<MovePointAsset>());
        Assert.Equal(16.0f, savedMvpt.ArenaRadius, 3);
        Assert.Equal(8.0f, savedMvpt.ZoneRadius, 3);
        Assert.Equal(4.0f, savedMvpt.Delay, 3);

        var savedLodt = Assert.Single(allAssets.OfType<LODTableAsset>());
        Assert.Equal("lodt_doubled", savedLodt.FileName);
        Assert.Equal(250f, savedLodt.Entries[0].NoRenderDistance, 3);
        Assert.Equal(50f, savedLodt.Entries[0].Lod1Distance, 3);

        var savedPortal = Assert.Single(allAssets.OfType<PortalAsset>());
        Assert.Equal("GL01", savedPortal.SceneId);
        Assert.Equal(BKDRHash.Calculate("FROMHB01"), savedPortal.MarkerId.Value);
    }

    [Fact]
    public void RandomizableArchive_TssmEnemySBDynamicsAndRingsAndCounters_UseEvilHop070Models()
    {
        var sourcePath = Path.Combine(tempRoot, "am01.hip");
        var outputPath = Path.Combine(tempRoot, "am01_out.hip");

        var crateModel = new EnemySBSupplyCrateDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TEST_CRATE")),
            Name = "TEST_CRATE",
            Position = new Vector3(1f, 2f, 3f),
        };
        crateModel.Physical.ModelId = new EvilHop.Common.AssetId((uint)EnemySupplyCrateType.crate_wood_bind);
        var crate = CreateRawAssetFromEvilHop(crateModel, GameVersion.TSSM, Platform.GameCube, AssetType.Dynamic);

        var enemyModel = new EnemySBStandardDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TEST_ENEMY")),
            Name = "TEST_ENEMY",
            Position = new Vector3(4f, 5f, 6f),
        };
        enemyModel.Physical.ModelId = new EvilHop.Common.AssetId((uint)EnemyStandardType.fogger_gg_bind);
        var enemy = CreateRawAssetFromEvilHop(enemyModel, GameVersion.TSSM, Platform.GameCube, AssetType.Dynamic);
        var ringModel = new RingDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TEST_RING")),
            Name = "TEST_RING",
        };
        ringModel.Physical.Location = new Vector3(7f, 8f, 9f);
        ringModel.Physical.Scale = new Vector3(2f, 2f, 2f);
        ringModel.Physical.Radius = 5f;
        var ring = CreateRawAssetFromEvilHop(
            ringModel,
            GameVersion.TSSM,
            Platform.GameCube,
            AssetType.Dynamic);

        // Pre-populate MINF markers so ImportCrateType / ImportDynaEnemyTypes do not require external EditorFiles.
        var crateMinf = SyntheticTableAssetFixtures.CreateSyntheticMinf("crate_explode_bind.MINF", GameVersion.TSSM);
        var enemyMinf = SyntheticTableAssetFixtures.CreateSyntheticMinf("spinner_v1_bind.MINF", GameVersion.TSSM);

        var counters = new[]
        {
            "WAVE_1_COUNTER_01",
            "WAVE_1_DONE_COUNTER_01",
            "WAVE_2_COUNTER_01",
            "WAVE_2_DONE_COUNTER_01",
            "WAVE_3_COUNTER_01",
            "WAVE_3_DONE_COUNTER_01",
        }.Select(name => CreateRawAssetFromEvilHop(
            new CounterAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
                Name = name,
                InitialValue = 5
            },
            GameVersion.TSSM,
            Platform.GameCube,
            AssetType.Counter)).ToArray();

        var assets = new List<IndustrialPark.Assets.Asset> { crate, enemy, ring, crateMinf, enemyMinf };
        assets.AddRange(counters);

        WriteSyntheticHip(sourcePath, GameVersion.TSSM, Platform.GameCube, assets);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.TSSM,
                KnownPlatform = Platform.GameCube
            },
            new Random(2026),
            tempRoot);

        // Confirm TSSM Enemy:SB dynamics are hosted directly by EvilHop 0.9.0's typed models.
        var crateHost = archive.GetAssetHost(crate.assetID);
        Assert.True(crateHost.IsEvilHopBacked);
        Assert.True(crateHost.TryGetEvilHopAsset<EnemySBSupplyCrateDynamicAsset>(out _));

        var enemyHost = archive.GetAssetHost(enemy.assetID);
        Assert.True(enemyHost.IsEvilHopBacked);
        Assert.True(enemyHost.TryGetEvilHopAsset<EnemySBStandardDynamicAsset>(out _));

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Tiki_Types = true;
        settings.TikiProbabilities.WoodenTiki = 0;
        settings.TikiProbabilities.FloatingTiki = 0;
        settings.TikiProbabilities.ThunderTiki = 1; // crate_explode_bind
        settings.TikiProbabilities.ShhhTiki = 0;
        settings.TikiProbabilities.StoneTiki = 0;

        settings.Enemy_Types = true;
        settings.Enemies_Allow_Any_Type = true;
        settings.EnemyProbabilitiesMovie = new EnemyProbabilitiesMovie
        {
            Fogger_Goofy = 0,
            Fogger_Desert = -1,
            Fogger_Thug = -1,
            Fogger_Trench = -1,
            Fogger_Junk = -1,
            Fogger_Plankton = -1,
            Fogger_Arena1 = -1,
            Fogger_Arena2 = -1,
            Fogger_Arena3 = -1,
            Slammer_Goofy = -1,
            Slammer_Desert = -1,
            Slammer_Thug = -1,
            Flinger_Desert = -1,
            Flinger_Trench = -1,
            Flinger_Junk = -1,
            Spinner_Thug = 1, // spinner_v1_bind
            Spinner_Junk = -1,
            Spinner_Plankton = -1,
            Popper_Trench = -1,
            Popper_Plankton = -1,
            Minimerv = -1,
            Mervyn = -1
        };

        settings.RingSizes = true;
        settings.ringScaleMin = 2.0f;
        settings.ringScaleMax = 2.0f;
        settings.CombatArenaCounts = true;
        settings.combatMin = 12;
        settings.combatMax = 12;

        Assert.True(archive.Randomize(settings));
        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.TSSM, Platform.GameCube));
        var view = evilArchive.ReadAssets();
        var allAssets = view.Layers.SelectMany(l => l.Assets).ToList();

        var savedCrate = Assert.Single(allAssets.OfType<EnemySBSupplyCrateDynamicAsset>());
        Assert.Equal((uint)EnemySupplyCrateType.crate_explode_bind, savedCrate.Physical.ModelId.Value);

        var savedEnemy = Assert.Single(allAssets.OfType<EnemySBStandardDynamicAsset>());
        Assert.Equal((uint)EnemyStandardType.spinner_v1_bind, savedEnemy.Physical.ModelId.Value);
        Assert.Equal(12u, savedEnemy.Physical.EnemyFlags);

        var savedRing = Assert.Single(allAssets.OfType<RingDynamicAsset>());
        Assert.Equal(new Vector3(4f, 4f, 4f), savedRing.Physical.Scale);
        Assert.Equal(20f, savedRing.Physical.Radius, 3);

        var savedCounters = allAssets.OfType<CounterAsset>().ToList();
        Assert.Equal(6, savedCounters.Count);
        Assert.All(savedCounters, c => Assert.Equal((short)12, c.InitialValue));
    }

    [Fact]
    public void RandomizableArchive_ScoobySnackGatesAndFood_UseEvilHopPickupAsset()
    {
        var sourcePath = Path.Combine(tempRoot, "b001.hip");
        var outputPath = Path.Combine(tempRoot, "b001_out.hip");

        var snackGate = CreateRawAssetFromEvilHop(
            new PickupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SNACK_GATE_01")),
                Name = "SNACK_GATE_01",
                Position = new Vector3(1f, 2f, 3f),
                Scale = Vector3.One,
                PickupHash = (uint)PickupReference.Snack_Gate,
                PickupValue = 50
            },
            GameVersion.N100F,
            Platform.GameCube,
            AssetType.Pickup);
        var foodPickup = CreateRawAssetFromEvilHop(
            new PickupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("FOOD_01")),
                Name = "FOOD_01",
                Position = new Vector3(4f, 5f, 6f),
                Scale = Vector3.One,
                PickupHash = (uint)PickupReference.Sandwich
            },
            GameVersion.N100F,
            Platform.GameCube,
            AssetType.Pickup);

        WriteSyntheticHip(sourcePath, GameVersion.N100F, Platform.GameCube, [snackGate, foodPickup]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.N100F,
                KnownPlatform = Platform.GameCube
            },
            new Random(99),
            tempRoot);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.SnackGates = true;
        settings.snackReqMin = 2.0f;
        settings.snackReqMax = 2.0f;
        settings.Food = true;

        Assert.True(archive.Randomize(settings));
        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.N100F, Platform.GameCube));
        var pickups = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).OfType<PickupAsset>().ToList();

        var savedGate = pickups.Single(p => p.Name == "SNACK_GATE_01");
        Assert.Equal((short)100, savedGate.PickupValue);

        var savedFood = pickups.Single(p => p.Name == "FOOD_01");
        Assert.Contains((PickupReference)savedFood.PickupHash, RandomizerHelper.Food);
    }

    [Fact]
    public void RandomizableArchive_IncrediblesPickupPositions_PreservesRawAssetGenericAfterAssetPkupRetirement()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01.hip");
        var outputPath = Path.Combine(tempRoot, "bb01_out.hip");

        var pickup1 = CreateRawAssetFromEvilHop(
            new PickupAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("IN_PKUP_01")), Name = "IN_PKUP_01", Position = new Vector3(10f, 20f, 30f), Scale = Vector3.One, PickupHash = BKDRHash.Calculate("pickup_manliness_red") },
            GameVersion.TSSM, Platform.GameCube, AssetType.Pickup);
        var pickup2 = CreateRawAssetFromEvilHop(
            new PickupAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("IN_PKUP_02")), Name = "IN_PKUP_02", Position = new Vector3(40f, 50f, 60f), Scale = Vector3.One, PickupHash = BKDRHash.Calculate("pickup_manliness_blue") },
            GameVersion.TSSM, Platform.GameCube, AssetType.Pickup);

        WriteSyntheticHip(sourcePath, GameVersion.Incredibles, Platform.GameCube, [pickup1, pickup2]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.Incredibles,
                KnownPlatform = Platform.GameCube
            },
            new Random(42),
            tempRoot);

        // EvilHop marks Pickup as Untyped on Incredibles; after AssetPKUP retirement it is raw-preserved as AssetGeneric.
        var host1 = archive.GetAssetHost(pickup1.assetID);
        Assert.False(host1.IsEvilHopBacked);
        Assert.Equal(SupportState.Untyped, host1.SupportState);
        Assert.IsType<AssetGeneric>(archive.GetAsset(pickup1.assetID));

        archive.Save(outputPath);

        var reopened = RandomizableArchive.Open(
            outputPath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.Incredibles,
                KnownPlatform = Platform.GameCube
            },
            new Random(1),
            tempRoot);

        var saved1 = Assert.IsType<AssetGeneric>(reopened.GetAsset(pickup1.assetID));
        var saved2 = Assert.IsType<AssetGeneric>(reopened.GetAsset(pickup2.assetID));
        Assert.Equal(pickup1.Data, saved1.Data);
        Assert.Equal(pickup2.Data, saved2.Data);
    }

    [Fact]
    public void RandomizableArchive_N100FUntypedPasses_PreserveRawAssetsAndNotifyListeners()
    {
        var sourcePath = Path.Combine(tempRoot, "f001.hip");
        var outputPath = Path.Combine(tempRoot, "f001_out.hip");

        var flyHost = LogicAssetHostTestFixtures.CreateFlyHost(
            "SCOOBY_FLY",
            [
                new FlyFrame { FrameNumber = 0 },
                new FlyFrame { FrameNumber = 1 }
            ],
            GameVersion.BFBB,
            Platform.GameCube);
        var fly = new AssetGeneric(flyHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube));

        var boulder = CreateRawAssetFromEvilHop(
            new BoulderAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SCOOBY_BOUL")),
                Name = "SCOOBY_BOUL",
                Position = new Vector3(1f, 2f, 3f),
                Scale = Vector3.One,
                Gravity = 9.8f,
                Mass = 5.0f
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Boulder);

        WriteSyntheticHip(sourcePath, GameVersion.N100F, Platform.GameCube, [fly, boulder]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.N100F,
                KnownPlatform = Platform.GameCube
            },
            new Random(777),
            tempRoot);

        // Confirm Fly and Boulder are Untyped raw-preserved AssetGeneric hosts on N100F.
        foreach (var id in new[] { fly.assetID, boulder.assetID })
        {
            var host = archive.GetAssetHost(id);
            Assert.False(host.IsEvilHopBacked);
            Assert.Equal(SupportState.Untyped, host.SupportState);
            Assert.IsType<AssetGeneric>(archive.GetAsset(id));
        }

        // Verify CommitAssetHost notifies listeners for legacy-backed hosts.
        var legacyBoulderHost = archive.GetAssetHost(boulder.assetID);
        int hostNotified = 0;
        int legacyNotified = 0;
        legacyBoulderHost.AssetPropertyChanged += _ => hostNotified++;
        legacyBoulderHost.LegacyAsset.PropertyChanged += _ => legacyNotified++;
        archive.CommitAssetHost(legacyBoulderHost);
        Assert.Equal(1, hostNotified);
        Assert.Equal(1, legacyNotified);

        archive.Save(outputPath);

        var reopened = RandomizableArchive.Open(
            outputPath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.N100F,
                KnownPlatform = Platform.GameCube
            },
            new Random(1),
            tempRoot);

        var savedFly = Assert.IsType<AssetGeneric>(reopened.GetAsset(fly.assetID));
        Assert.Equal(fly.Data, savedFly.Data);

        var savedBoulder = Assert.IsType<AssetGeneric>(reopened.GetAsset(boulder.assetID));
        Assert.Equal(boulder.Data, savedBoulder.Data);
    }

    [Fact]
    public void RandomizableArchive_MultiplyLODT_ReturnsFalseWhenNoLodTablesOrAlreadyDoubled()
    {
        var emptySourcePath = Path.Combine(tempRoot, "empty_lodt.hip");
        var timer = CreateRawAssetFromEvilHop(
            new TimerAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("ONLY_TIMER")),
                Name = "ONLY_TIMER",
                Seconds = 5.0f
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Timer);
        WriteSyntheticHip(emptySourcePath, GameVersion.BFBB, Platform.GameCube, [timer]);

        var emptyArchive = RandomizableArchive.Open(
            emptySourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            },
            new Random(1),
            tempRoot);

        Assert.False(emptyArchive.MultiplyLODT(2.0f));

        var doubledSourcePath = Path.Combine(tempRoot, "already_doubled.hip");
        var doubledLodt = SyntheticTableAssetFixtures.CreateSyntheticLodt(
            "ALREADY_DOUBLED",
            [
                new LODTableAsset.Entry
                {
                    BaseModelId = new EvilHop.Common.AssetId(new AssetID("MODEL_X")),
                    NoRenderDistance = 100f
                }
            ]);
        doubledLodt.assetFileName = "lodt_doubled";
        WriteSyntheticHip(doubledSourcePath, GameVersion.BFBB, Platform.GameCube, [doubledLodt]);

        var doubledArchive = RandomizableArchive.Open(
            doubledSourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            },
            new Random(1),
            tempRoot);

        Assert.False(doubledArchive.MultiplyLODT(2.0f));
        var unchangedHost = doubledArchive.GetHost(doubledLodt.assetID);
        var unchanged = Assert.IsType<LODTableAsset>(unchangedHost.EvilHopAsset);
        Assert.Equal(100f, unchanged.Entries[0].NoRenderDistance, 3);
    }

    [Fact]
    public void RandomizableArchive_PreservesAlignmentAcrossOpenCommitAndSave()
    {
        var sourcePath = Path.Combine(tempRoot, "align_in.hip");
        var outputPath = Path.Combine(tempRoot, "align_out.hip");

        // BinkVideo is EvilHop Payload-backed and preserves custom Alignment = 64 on save;
        // DynaEnemyIN2Rat on Incredibles is Untyped (legacy-backed) and carries Alignment = -1 in HIP files.
        var enemy = new DynaEnemyIN2Rat("ALIGNED_ENEMY", default) { alignment = -1 };
        var binkRecord = new AssetRecord(
            "ALIGNED_BINK",
            new AssetKind(AssetType.BinkVideo),
            AssetFlags.SourceFile,
            [0x42, 0x49, 0x4B, 0x69],
            GameVersion.Incredibles,
            Platform.GameCube,
            alignment: 64);
        var bink = Assert.IsType<AssetGeneric>(AssetService.ConvertRecordToAsset(binkRecord, testBuild: false, out _));

        WriteSyntheticHip(sourcePath, GameVersion.Incredibles, Platform.GameCube, [enemy, bink]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.Incredibles,
                KnownPlatform = Platform.GameCube
            },
            new Random(5),
            tempRoot);

        // EvilHop-backed asset keeps custom Alignment = 64 across Open, GetAssetHost, CommitAssetHost, and Save.
        var binkHost = archive.GetAssetHost(bink.assetID);
        Assert.True(binkHost.IsEvilHopBacked);
        Assert.Equal(64, binkHost.Alignment);
        archive.CommitAssetHost(binkHost);
        Assert.Same(binkHost, archive.GetHost(bink.assetID));
        Assert.Equal(64, archive.GetHost(bink.assetID).Alignment);

        // Legacy-backed asset keeps Alignment = -1 across Open, GetAssetHost, CommitAssetHost, and Save.
        var enemyHost = archive.GetAssetHost(enemy.assetID);
        Assert.False(enemyHost.IsEvilHopBacked);
        Assert.True(enemyHost.IsTransitionalLegacyBacked);
        Assert.Equal(-1, enemyHost.Alignment);
        archive.CommitAssetHost(enemyHost);
        Assert.Equal(-1, archive.GetAsset(enemy.assetID).alignment);

        archive.Save(outputPath);

        var savedContainer = new EvilHopContainerAdapter().Load(outputPath);
        var savedEnemyRecord = Assert.Single(savedContainer.Assets, r => r.AssetID == enemy.assetID);
        var savedBinkRecord = Assert.Single(savedContainer.Assets, r => r.AssetID == bink.assetID);
        Assert.Equal(-1, savedEnemyRecord.Alignment);
        Assert.Equal(64, savedBinkRecord.Alignment);
    }

    [Fact]
    public void ShouldFillWithUnique_TreatsReversedSelfWarpsAsSameLevel()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01.hip");
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [CreateRawAssetFromEvilHop(
            new PortalAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_WARP")),
                Name = "PORT_WARP",
                SceneId = "JF01",
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Portal)]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            },
            new Random(42),
            tempRoot);

        Assert.True(archive.ShouldFillWithUnique([]));
        Assert.True(archive.ShouldFillWithUnique(["10bb"]));
        Assert.True(archive.ShouldFillWithUnique(["10BB", "bb01"]));
        Assert.False(archive.ShouldFillWithUnique(["10bb", "jf01"]));
        Assert.False(archive.ShouldFillWithUnique(["10fj"]));
    }

    [Fact]
    public void SetWarpNames_RefillsFromUnique_WhenOnlyReversedSelfWarpsRemain()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01.hip");
        var portal = CreateRawAssetFromEvilHop(
            new PortalAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_WARP")),
                Name = "PORT_WARP",
                SceneId = "JF01",
                Angle = 45f,
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Portal);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [portal]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            },
            new Random(123),
            tempRoot);

        var warpNames = new List<string> { "10bb" };
        var warpOutput = new List<(string, string, string)>();
        var unique = new HashSet<string> { "GL01" };
        var markerNames = new Dictionary<string, List<string>> { ["gl01"] = ["FROMHB01"] };

        Assert.True(archive.SetWarpNames([], ref warpNames, ref warpOutput, unique, ref markerNames));

        var portalHost = archive.GetAssetHost(portal.assetID);
        Assert.True(portalHost.TryGetEvilHopAsset(out PortalAsset updatedPortal));
        Assert.Equal("GL01", updatedPortal.SceneId);
        Assert.Equal(BKDRHash.Calculate("FROMHB01"), updatedPortal.MarkerId.Value);
        Assert.Single(warpOutput);
        Assert.Equal(("BB01", "JF01", "GL01"), warpOutput[0]);
        Assert.Empty(markerNames["gl01"]);
        Assert.Equal(["10bb"], warpNames);
    }

    [Fact]
    public void SetWarpNames_LeavesPortalUnmodifiedAndReturnsFalse_WhenNoValidDestinationExists()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01.hip");
        var originalMarkerId = BKDRHash.Calculate("FROMBB01");
        var portal = CreateRawAssetFromEvilHop(
            new PortalAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PORT_WARP")),
                Name = "PORT_WARP",
                SceneId = "JF01",
                Angle = 45f,
                MarkerId = new EvilHop.Common.AssetId(originalMarkerId),
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Portal);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [portal]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            },
            new Random(123),
            tempRoot);

        // Case 1: warpNames and unique contain only forward/reversed self-level entries
        var warpNames = new List<string> { "10bb" };
        var warpOutput = new List<(string, string, string)>();
        var unique = new HashSet<string> { "bb01", "10BB" };
        var markerNames = new Dictionary<string, List<string>> { ["jf01"] = ["FROMBB01"] };

        Assert.False(archive.SetWarpNames([], ref warpNames, ref warpOutput, unique, ref markerNames));

        var portalHost = archive.GetAssetHost(portal.assetID);
        Assert.True(portalHost.TryGetEvilHopAsset(out PortalAsset unchangedPortal));
        Assert.Equal("JF01", unchangedPortal.SceneId);
        Assert.Equal(45f, unchangedPortal.Angle, 3);
        Assert.Equal(originalMarkerId, unchangedPortal.MarkerId.Value);
        Assert.Empty(warpOutput);
        Assert.Equal(["FROMBB01"], markerNames["jf01"]);

        // Case 2: warpNames and unique are completely empty
        var emptyWarpNames = new List<string>();
        var emptyUnique = new HashSet<string>();
        Assert.False(archive.SetWarpNames([], ref emptyWarpNames, ref warpOutput, emptyUnique, ref markerNames));
        Assert.Equal("JF01", unchangedPortal.SceneId);
        Assert.Equal(45f, unchangedPortal.Angle, 3);
        Assert.Equal(originalMarkerId, unchangedPortal.MarkerId.Value);
        Assert.Empty(warpOutput);
        Assert.Equal(["FROMBB01"], markerNames["jf01"]);
    }

    private static void WriteSyntheticHip(
        string path,
        GameVersion game,
        Platform platform,
        IReadOnlyList<IndustrialPark.Assets.Asset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));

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
        new EvilHopContainerAdapter().Save(container, path, includeHipb: true);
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
}
