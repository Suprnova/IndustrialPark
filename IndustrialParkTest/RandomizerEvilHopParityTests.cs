using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Numerics;
using Xunit;
using EvilArchive = EvilHop.Archive;
using EvilLink = EvilHop.Assets.Link;
using LegacyLink = IndustrialPark.Assets.Link;
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class RandomizerEvilHopParityTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_parity_{Guid.NewGuid():N}");

    public RandomizerEvilHopParityTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void ApplyScale_And_ScalableAssetTypesOnArchive_ScaleEvilHopCommittedHosts_And_RoundTrip()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_scale.hip");
        var outputPath = Path.Combine(tempRoot, "bb01_scale_out.hip");

        var volu = CreateRawAssetFromEvilHop(
            new VolumeAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("VOLU_BOX")),
                Name = "VOLU_BOX",
                Shape = new VolumeAsset.Bound.Box
                {
                    Lower = new Vector3(10f, 20f, 30f),
                    Upper = new Vector3(12f, 22f, 32f)
                }
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Volume);
        var mvpt = CreateRawAssetFromEvilHop(
            new MovePointAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("MVPT_01")),
                Name = "MVPT_01",
                Position = new Vector3(4f, 6f, 8f),
                ZoneRadius = 5f,
                ArenaRadius = 10f
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.MovePoint);
        var sfx = CreateRawAssetFromEvilHop(
            new SoundFXAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SFX_01")),
                Name = "SFX_01",
                Position = new Vector3(2f, 4f, 6f),
                InnerRadius = 3f,
                OuterRadius = 12f
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.SoundFX);
        var boul = CreateRawAssetFromEvilHop(
            new BoulderAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BOUL_01")),
                Name = "BOUL_01",
                Position = new Vector3(1f, 2f, 3f),
                Scale = Vector3.One,
                InnerRadius = 2f,
                OuterRadius = 8f
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Boulder);
        var sgrpHost = WaveBTestFixtures.CreateSoundGroupHost("SGRP_01", 4f, 16f, game: GameVersion.Incredibles, platform: Platform.GameCube);
        var sgrp = new AssetGeneric(sgrpHost.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube));
        var pkup = CreateRawAssetFromEvilHop(
            new PickupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PKUP_01")),
                Name = "PKUP_01",
                Position = new Vector3(5f, 10f, 15f),
                Scale = Vector3.One,
                PickupHash = BKDRHash.Calculate("pickup_shiny_red")
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Pickup);
        var simp = new AssetSIMP("SIMP_01", new SharpVector3(3f, 6f, 9f), AssetTemplate.Simple_Object)
        {
            ScaleX = 1f,
            ScaleY = 1f,
            ScaleZ = 1f
        };
        var plyr = CreateRawAssetFromEvilHop(
            new PlayerAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PLYR_01")),
                Name = "PLYR_01",
                Position = new Vector3(7f, 8f, 9f),
                Scale = Vector3.One
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Player);
        var cam = CreateRawAssetFromEvilHop(
            new FollowCameraAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("CAM_01")),
                Name = "CAM_01",
                Position = new Vector3(10f, 20f, 30f),
                Forward = Vector3.UnitZ,
                Up = Vector3.UnitY,
                Left = Vector3.UnitX
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Camera);
        var lodt = WaveATestFixtures.CreateSyntheticLodt(
            "LODT_01",
            [
                new LODTableAsset.Entry
                {
                    BaseModelId = new AssetId(0x11111111),
                    NoRenderDistance = 50f,
                    Lod1Distance = 10f,
                    Lod2Distance = 20f,
                    Lod3Distance = 30f
                }
            ]);
        var flyHost = WaveBTestFixtures.CreateFlyHost(
            "FLY_01",
            [new FlyFrame { FrameNumber = 0, CameraPosition = new WireVector(1f, 2f, 3f) }],
            GameVersion.BFBB,
            Platform.GameCube);
        var fly = new AssetGeneric(flyHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube));
        var jsp = new AssetJSP("LEVEL_JSP", AssetType.JSP, BuildSyntheticClumpWithVerticesAndColors());
        var jspInfo = new AssetJSP_INFO("LEVEL_JSP_INFO", GameVersion.BFBB, Platform.GameCube)
        {
            JSP_AssetIDs = [jsp.assetID]
        };

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube,
            [volu, mvpt, sfx, boul, sgrp, pkup, simp, plyr, cam, lodt, fly, jsp, jspInfo]);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 101);

        // Promote and commit all EvilHop-supported hosts (simulating earlier randomizer passes).
        foreach (var id in new uint[]
        {
            volu.assetID, mvpt.assetID, sfx.assetID, boul.assetID, sgrp.assetID,
            pkup.assetID, simp.assetID, plyr.assetID, cam.assetID, lodt.assetID, fly.assetID, jsp.assetID
        })
        {
            var promoted = archive.GetAssetHost(id);
            if (promoted.IsEvilHopBacked)
                archive.CommitAssetHost(promoted);
        }

        // Core placeables must be EvilHop-backed; non-opt-in JSP stays legacy-backed.
        Assert.True(archive.GetHost(simp.assetID).IsEvilHopBacked);
        Assert.True(archive.GetHost(pkup.assetID).IsEvilHopBacked);
        Assert.True(archive.GetHost(boul.assetID).IsEvilHopBacked);
        Assert.True(archive.GetHost(mvpt.assetID).IsEvilHopBacked);
        Assert.True(archive.GetHost(cam.assetID).IsEvilHopBacked);
        Assert.False(archive.GetHost(jsp.assetID).IsEvilHopBacked);

        // Verify legacy archive.Assets no longer contains promoted EvilHop hosts.
        Assert.DoesNotContain(archive.Assets, a => a.assetID == simp.assetID);
        Assert.DoesNotContain(archive.Assets, a => a.assetID == pkup.assetID);

        // Verify ScalableAssetTypesOnArchive discovers EvilHop hosts AND legacy JSP_INFO.
        var scalableTypes = ArchiveModelTransformer.ScalableAssetTypesOnArchive(archive).ToHashSet();
        // Volume and SoundGroup are Untyped in BFBB and raw-preserved as AssetGeneric after AssetVOLU/AssetSGRP retirement;
        // EvilHop VolumeAsset/SoundGroupAsset scaling for supported games is verified in AssetTransformerTests/EvilHopScaleHandlerTests.
        Assert.DoesNotContain(AssetType.Volume, scalableTypes);
        Assert.Contains(AssetType.MovePoint, scalableTypes);
        Assert.Contains(AssetType.SoundFX, scalableTypes);
        Assert.Contains(AssetType.Boulder, scalableTypes);
        Assert.DoesNotContain(AssetType.SoundGroup, scalableTypes);
        Assert.Contains(AssetType.Pickup, scalableTypes);
        Assert.Contains(AssetType.SimpleObject, scalableTypes);
        Assert.Contains(AssetType.Camera, scalableTypes);
        Assert.Contains(AssetType.LODTable, scalableTypes);
        Assert.Contains(AssetType.Fly, scalableTypes);
        Assert.Contains(AssetType.JSP, scalableTypes);

        int simpNotified = 0;
        archive.GetHost(simp.assetID).AssetPropertyChanged += _ => simpNotified++;

        ArchiveModelTransformer.ApplyScale(archive, new SharpVector3(2f, 2f, 2f));
        Assert.Equal(1, simpNotified);

        if (archive.GetHost(jspInfo.assetID).TryGetLegacyAsset(out AssetJSP_INFO reloadedJspInfo))
            reloadedJspInfo.JSP_AssetIDs ??= [jsp.assetID];

        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
        var saved = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();

        var savedMvpt = saved.OfType<MovePointAsset>().Single(a => a.Id.Value == mvpt.assetID);
        Assert.Equal(new Vector3(8f, 12f, 16f), savedMvpt.Position);
        Assert.Equal(10f, savedMvpt.ZoneRadius);
        Assert.Equal(20f, savedMvpt.ArenaRadius);

        var savedSfx = saved.OfType<SoundFXAsset>().Single(a => a.Id.Value == sfx.assetID);
        Assert.Equal(new Vector3(4f, 8f, 12f), savedSfx.Position);
        Assert.Equal(6f, savedSfx.InnerRadius);
        Assert.Equal(24f, savedSfx.OuterRadius);

        var savedBoul = saved.OfType<BoulderAsset>().Single(a => a.Id.Value == boul.assetID);
        Assert.Equal(new Vector3(2f, 4f, 6f), savedBoul.Position);
        Assert.Equal(new Vector3(2f, 2f, 2f), savedBoul.Scale);
        Assert.Equal(4f, savedBoul.InnerRadius);
        Assert.Equal(16f, savedBoul.OuterRadius);

        var savedPkup = saved.OfType<PickupAsset>().Single(a => a.Id.Value == pkup.assetID);
        Assert.Equal(new Vector3(10f, 20f, 30f), savedPkup.Position);

        var savedSimp = saved.OfType<SimpleObjectAsset>().Single(a => a.Id.Value == simp.assetID);
        Assert.Equal(new Vector3(6f, 12f, 18f), savedSimp.Position);
        Assert.Equal(new Vector3(2f, 2f, 2f), savedSimp.Scale);

        // PlayerAsset receives position-only scaling (matching legacy AssetPLYR).
        var savedPlyr = saved.OfType<PlayerAsset>().Single(a => a.Id.Value == plyr.assetID);
        Assert.Equal(new Vector3(14f, 16f, 18f), savedPlyr.Position);
        Assert.Equal(Vector3.One, savedPlyr.Scale);

        var savedCam = saved.OfType<CameraAsset>().Single(a => a.Id.Value == cam.assetID);
        Assert.Equal(new Vector3(20f, 40f, 60f), savedCam.Position);

        var savedLodt = saved.OfType<LODTableAsset>().Single(a => a.Id.Value == lodt.assetID);
        Assert.Equal(100f, savedLodt.Entries[0].NoRenderDistance);
        Assert.Equal(20f, savedLodt.Entries[0].Lod1Distance);
        Assert.Equal(40f, savedLodt.Entries[0].Lod2Distance);
        Assert.Equal(60f, savedLodt.Entries[0].Lod3Distance);

        var savedFly = saved.OfType<FlyAsset>().Single(a => a.Id.Value == fly.assetID);
        Assert.Equal(new Vector3(2f, 4f, 6f), savedFly.Keys[0].Position);

        // Verify Volume and SoundGroup (both Untyped in BFBB, raw-preserved after AssetVOLU/AssetSGRP retirement) round-tripped intact.
        var reopened = OpenRandomizable(outputPath, GameVersion.BFBB, Platform.GameCube, 101);
        var savedVolu = Assert.IsType<AssetGeneric>(reopened.GetHost(volu.assetID).LegacyAsset);
        Assert.Equal(volu.Data, savedVolu.Data);
        var savedSgrp = Assert.IsType<AssetGeneric>(reopened.GetHost(sgrp.assetID).LegacyAsset);
        Assert.Equal(sgrp.Data, savedSgrp.Data);

        // JSP payload vertices scaled by 2x.
        var savedJspBytes = ReadPayloadBytes(saved.Single(a => a.Id.Value == jsp.assetID));
        var clump = Assert.IsType<Clump_0010>(ReadFileMethods.ReadRenderWareFile(savedJspBytes)[0]);
        var verts = clump.geometryList.geometryList[0].geometryStruct.morphTargets[0].vertices;
        Assert.Equal(2f, verts[0].X);
        Assert.Equal(4f, verts[0].Y);
        Assert.Equal(6f, verts[0].Z);
    }

    [Fact]
    public void ApplyBakeScale_SupportsEvilHopModelAndModelInfoHosts_ForUnproportionalAndVillainScales()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_bake.hip");

        var modl = new AssetMODL("BOX_MODL", BuildSyntheticClumpWithVerticesAndColors());
        var minf = WaveATestFixtures.CreateSyntheticMinf("VIL_MINF");
        var simp = new AssetSIMP("SIMP_UNPROP", new SharpVector3(1f, 2f, 3f), AssetTemplate.Simple_Object)
        {
            Model = modl.assetID
        };
        var vilModel = new VillainAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("VIL_BAKE")),
            Name = "VIL_BAKE",
            Position = new Vector3(4f, 5f, 6f),
            Scale = Vector3.One
        };
        vilModel.Physical.ModelId = new EvilHop.Common.AssetId(minf.assetID);
        var vil = CreateRawAssetFromEvilHop(vilModel, GameVersion.BFBB, Platform.GameCube, AssetType.Villain);

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [modl, minf, simp, vil]);
        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 102);

        // Commit all four as EvilHop-backed hosts.
        foreach (var id in new uint[] { modl.assetID, minf.assetID, simp.assetID, vil.assetID })
            archive.CommitAssetHost(archive.GetAssetHost(id));

        var host = new HeadlessArchiveHost(workspace: new TestWorkspaceHost([archive]));

        // Unproportional scale + bakeNpcsVilScales = true
        ArchiveModelTransformer.ApplyScale(
            archive,
            new SharpVector3(2f, 3f, 4f),
            bakeEntityUnproportionalScales: true,
            bakeNpcsVilScales: true,
            host: host);

        var evilSimp = Assert.IsType<SimpleObjectAsset>(archive.GetHost(simp.assetID).EvilHopAsset);
        Assert.NotEqual(modl.assetID, evilSimp.Physical.ModelId.Value);
        Assert.True(archive.TryGetHost(evilSimp.Physical.ModelId.Value, out var bakedModlHost));
        Assert.False(bakedModlHost.IsEvilHopBacked);
        Assert.True(bakedModlHost.TryGetPayloadBytes(out var bakedModlBytes));
        Assert.NotEmpty(bakedModlBytes);

        var evilVil = Assert.IsType<VillainAsset>(archive.GetHost(vil.assetID).EvilHopAsset);
        Assert.NotEqual(minf.assetID, evilVil.Physical.ModelId.Value);
        Assert.True(archive.TryGetHost(evilVil.Physical.ModelId.Value, out var bakedMinfHost));
        var bakedMinf = Assert.IsType<ModelInfoAsset>(bakedMinfHost.EvilHopAsset);
        Assert.Contains(bakedMinf.Parameters, p => (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
    }

    [Fact]
    public void Randomize_And_RandomizePoliceStation_WithSetScale_ScaleEvilHopCommittedHosts()
    {
        var path1 = Path.Combine(tempRoot, "bb01_rando_scale.hip");
        var pkup1 = CreateRawAssetFromEvilHop(
            new PickupAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PKUP_A")), Name = "PKUP_A", Position = new Vector3(1f, 2f, 3f), Scale = Vector3.One, PickupHash = BKDRHash.Calculate("pickup_shiny_red") },
            GameVersion.BFBB, Platform.GameCube, AssetType.Pickup);
        var pkup2 = CreateRawAssetFromEvilHop(
            new PickupAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PKUP_B")), Name = "PKUP_B", Position = new Vector3(4f, 5f, 6f), Scale = Vector3.One, PickupHash = BKDRHash.Calculate("pickup_shiny_yellow") },
            GameVersion.BFBB, Platform.GameCube, AssetType.Pickup);
        var simp = new AssetSIMP("SIMP_A", new SharpVector3(10f, 10f, 10f), AssetTemplate.Simple_Object);
        WriteSyntheticHip(path1, GameVersion.BFBB, Platform.GameCube, [pkup1, pkup2, simp]);

        var archive1 = OpenRandomizable(path1, GameVersion.BFBB, Platform.GameCube, 2026);
        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Pickups = true;
        settings.Colors = true;
        settings.Set_Scale = true;
        settings.scaleFactorX = 2f;
        settings.scaleFactorY = 2f;
        settings.scaleFactorZ = 2f;

        Assert.True(archive1.Randomize(settings));
        var scaledSimp = Assert.IsType<SimpleObjectAsset>(archive1.GetHost(simp.assetID).EvilHopAsset);
        Assert.Equal(new Vector3(20f, 20f, 20f), scaledSimp.Position);
        Assert.Equal(new Vector3(2f, 2f, 2f), scaledSimp.Scale);

        // Also verify RandomizePoliceStation scales EvilHop-committed hosts.
        var archive2 = OpenRandomizable(path1, GameVersion.BFBB, Platform.GameCube, 2026);
        Assert.True(archive2.RandomizePoliceStation(settings));
        var scaledSimp2 = Assert.IsType<SimpleObjectAsset>(archive2.GetHost(simp.assetID).EvilHopAsset);
        Assert.Equal(new Vector3(20f, 20f, 20f), scaledSimp2.Position);
    }

    [Fact]
    public void FindWhoTargetsHosts_FindsAllReferenceKinds_WithoutPromotingLegacyHosts()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_refs.hip");
        uint targetId = BKDRHash.Calculate("SHARED_TARGET");

        var simpModelRef = new AssetSIMP("SIMP_MODEL_REF", new SharpVector3(), AssetTemplate.Simple_Object) { Model = targetId };
        var simpSurfRef = new AssetSIMP("SIMP_SURF_REF", new SharpVector3(), AssetTemplate.Simple_Object) { Surface = targetId };
        var simpAnimRef = new AssetSIMP("SIMP_ANIM_REF", new SharpVector3(), AssetTemplate.Simple_Object) { Animation = targetId };
        var busStop = CreateRawAssetFromEvilHop(
            new BusStopDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BUS_REF")),
                Name = "BUS_REF",
                CameraId = new EvilHop.Common.AssetId(targetId),
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic);
        var grp = CreateRawAssetFromEvilHop(
            new GroupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("GRP_REF")),
                Name = "GRP_REF",
                Items = { new EvilHop.Common.AssetId(targetId) },
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Group);
        var untouchedLegacy = new AssetGeneric("UNTOUCHED_LEGACY", AssetType.RawImage, [1, 2, 3, 4]);

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube,
            [simpModelRef, simpSurfRef, simpAnimRef, busStop, grp, untouchedLegacy]);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 7);

        // Commit the referencing assets as EvilHop hosts, leaving untouchedLegacy as legacy.
        foreach (var id in new uint[] { simpModelRef.assetID, simpSurfRef.assetID, simpAnimRef.assetID, busStop.assetID, grp.assetID })
            archive.CommitAssetHost(archive.GetAssetHost(id));

        Assert.False(archive.GetHost(untouchedLegacy.assetID).IsEvilHopBacked);

        var targeting = archive.FindWhoTargetsHosts(targetId).Select(h => h.AssetID).ToHashSet();
        Assert.Contains(simpModelRef.assetID, targeting);
        Assert.Contains(simpSurfRef.assetID, targeting);
        Assert.Contains(simpAnimRef.assetID, targeting);
        Assert.Contains(busStop.assetID, targeting);
        Assert.Contains(grp.assetID, targeting);
        Assert.DoesNotContain(untouchedLegacy.assetID, targeting);

        // Base Archive.FindWhoTargetsHosts must NOT have promoted untouchedLegacy.
        Assert.False(archive.GetHost(untouchedLegacy.assetID).IsEvilHopBacked);
    }

    [Fact]
    public void EnsurePreferredHost_SkipsUntypedDynamicKind_And_SetDeltaToDriven_AvoidsUnrelatedDecode()
    {
        // 1. Incredibles Enemy:IN2:Rat is Untyped in EvilHop 0.9.0 -> EnsurePreferredHost returns legacy host directly.
        var incPath = Path.Combine(tempRoot, "inc_untyped.hip");
        var incEnemy = new DynaEnemyIN2Rat("INC_ENEMY", new SharpVector3(1f, 2f, 3f));
        WriteSyntheticHip(incPath, GameVersion.Incredibles, Platform.GameCube, [incEnemy]);

        var incArchive = OpenRandomizable(incPath, GameVersion.Incredibles, Platform.GameCube, 12);
        var enemyHost = incArchive.GetAssetHost(incEnemy.assetID);
        Assert.False(enemyHost.IsEvilHopBacked);
        Assert.Same(incArchive.GetHost(incEnemy.assetID), enemyHost);

        // 2. TSSM ShuffleFloatingBlocks -> SetDeltaToDriven moves driven entity without promoting unrelated legacy hosts.
        var tssmPath = Path.Combine(tempRoot, "fb01.hip");
        uint fbModelId = BKDRHash.Calculate("fb_platform");
        var plat1Model = new PlatformAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PLAT_1")), Name = "PLAT_1", Position = Vector3.Zero, Scale = Vector3.One };
        plat1Model.Physical.ModelId = new EvilHop.Common.AssetId(fbModelId);
        var plat1 = CreateRawAssetFromEvilHop(plat1Model, GameVersion.TSSM, Platform.GameCube, AssetType.Platform);
        var plat2Model = new PlatformAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PLAT_2")), Name = "PLAT_2", Position = new Vector3(100f, 0f, 0f), Scale = Vector3.One };
        plat2Model.Physical.ModelId = new EvilHop.Common.AssetId(fbModelId);
        var plat2 = CreateRawAssetFromEvilHop(plat2Model, GameVersion.TSSM, Platform.GameCube, AssetType.Platform);
        var drivenSimp = new AssetSIMP("DRIVEN_SIMP", new SharpVector3(10f, 5f, 0f), AssetTemplate.Simple_Object)
        {
            Links =
            [
                new LegacyLink(GameVersion.TSSM)
                {
                    EventReceiveTSSM = TSSMEvent.SceneBegin,
                    EventSendTSSM = TSSMEvent.Drivenby,
                    TargetAsset = plat1.assetID
                }
            ]
        };
        var unrelatedLegacy = new AssetGeneric("UNRELATED_LEGACY", AssetType.RawImage, [1, 2, 3, 4]);
        WriteSyntheticHip(tssmPath, GameVersion.TSSM, Platform.GameCube, [plat1, plat2, drivenSimp, unrelatedLegacy]);

        var tssmArchive = OpenRandomizable(tssmPath, GameVersion.TSSM, Platform.GameCube, 42);
        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.FloatingBlockChallenge = true;

        Assert.True(tssmArchive.Randomize(settings));

        // Unrelated legacy asset was never promoted to EvilHop by SetDeltaToDriven.
        Assert.False(tssmArchive.GetHost(unrelatedLegacy.assetID).IsEvilHopBacked);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void CutscenePasses_Kf01_B302_B303_CopyAndRemapLinksAcrossAllBackendCombinations(bool sourceEvil, bool targetEvil)
    {
        uint destTargetId = BKDRHash.Calculate("PROGRESSION_TARGET");
        uint argWidgetId = BKDRHash.Calculate("ARG_WIDGET");
        uint checkWidgetId = BKDRHash.Calculate("CHECK_WIDGET");

        // --- kf01: DisableCutscenes ---
        var kf01Dir = Path.Combine(tempRoot, $"kf01_{sourceEvil}_{targetEvil}");
        var kf01Path = Path.Combine(kf01Dir, "kf01.hip");
        var kf01Csnm = CreateCsnm("TUBELET_CUTSCENE_MGR", GameVersion.BFBB,
            new LegacyLink(GameVersion.BFBB)
            {
                EventReceiveBFBB = BFBBEvent.Done,
                EventSendBFBB = BFBBEvent.Enable,
                TargetAsset = destTargetId,
                Parameter1 = 0x12345678u,
                ArgumentAsset = argWidgetId,
                SourceCheckAsset = checkWidgetId
            },
            new LegacyLink(GameVersion.BFBB)
            {
                EventReceiveBFBB = BFBBEvent.Play,
                EventSendBFBB = BFBBEvent.Preload,
                TargetAsset = destTargetId
            });
        var kf01Fly = CreateRawAssetFromEvilHop(
            new FlythroughDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("KF01_FLYTHOUGH_WIDGET")),
                Name = "KF01_FLYTHOUGH_WIDGET",
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic);
        WriteSyntheticHip(kf01Path, GameVersion.BFBB, Platform.GameCube, [kf01Csnm, kf01Fly]);

        var kf01 = OpenRandomizable(kf01Path, GameVersion.BFBB, Platform.GameCube, 5);
        ConfigureBackend(kf01, kf01Csnm.assetID, sourceEvil);
        ConfigureBackend(kf01, kf01Fly.assetID, useEvilHop: true);

        var cutsceneSettings = new RandomizerSettings();
        cutsceneSettings.SetAllFalse();
        cutsceneSettings.disableCutscenes = true;
        Assert.True(kf01.Randomize(cutsceneSettings));
        var kf01ResultLinks = ReadHostLinks(kf01.GetHost(kf01Fly.assetID));
        var kf01Copied = Assert.Single(kf01ResultLinks);
        Assert.Equal((ushort)BFBBEvent.Stop, kf01Copied.Receive);
        Assert.Equal((ushort)BFBBEvent.Enable, kf01Copied.Send);
        Assert.Equal(destTargetId, kf01Copied.Target);
        Assert.Equal(0x12345678u, kf01Copied.Param1);
        Assert.Equal(argWidgetId, kf01Copied.Arg);
        Assert.Equal(checkWidgetId, kf01Copied.Check);

        // --- b302: KillFinalBossCutscenes ---
        var b302Dir = Path.Combine(tempRoot, $"b302_{sourceEvil}_{targetEvil}");
        var b302Path = Path.Combine(b302Dir, "b302.hip");
        var b302Disp = CreateRawAssetFromEvilHop(
            new DispatcherAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BOSS3_OPEN_DISP")),
                Name = "BOSS3_OPEN_DISP",
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dispatcher);
        var b302VilModel = new VillainAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BOSS_NPC")),
            Name = "BOSS_NPC",
            Position = Vector3.Zero,
            Scale = Vector3.One
        };
        b302VilModel.Links.Add(new EvilLink
        {
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Preload,
            DestinationAssetId = new EvilHop.Common.AssetId(BKDRHash.Calculate("BOSS3_TRANSITION_CSNMANAGER"))
        });
        var b302Vil = CreateRawAssetFromEvilHop(b302VilModel, GameVersion.BFBB, Platform.GameCube, AssetType.Villain);
        var b302Csnm = CreateCsnm("BOSS3_TRANSITION_CSNMANAGER", GameVersion.BFBB,
            new LegacyLink(GameVersion.BFBB)
            {
                EventReceiveBFBB = BFBBEvent.Play,
                EventSendBFBB = BFBBEvent.Visible,
                TargetAsset = destTargetId,
                Parameter1 = 0xAABBCCDDu
            },
            new LegacyLink(GameVersion.BFBB)
            {
                EventReceiveBFBB = BFBBEvent.Done,
                EventSendBFBB = BFBBEvent.Enable,
                TargetAsset = destTargetId
            });
        WriteSyntheticHip(b302Path, GameVersion.BFBB, Platform.GameCube, [b302Disp, b302Vil, b302Csnm]);

        var b302 = OpenRandomizable(b302Path, GameVersion.BFBB, Platform.GameCube, 6);
        ConfigureBackend(b302, b302Csnm.assetID, sourceEvil);
        ConfigureBackend(b302, b302Vil.assetID, targetEvil);

        Assert.True(b302.KillFinalBossCutscenes());
        var b302TimerHost = b302.Hosts.Single(h => h.AssetType == AssetType.Timer);
        var b302Links = ReadHostLinks(b302TimerHost);
        Assert.Equal(2, b302Links.Count);
        Assert.Contains(b302Links, l => l.Receive == (ushort)BFBBEvent.Run && l.Send == (ushort)BFBBEvent.Visible && l.Param1 == 0xAABBCCDDu);
        Assert.Contains(b302Links, l => l.Receive == (ushort)BFBBEvent.Expired && l.Send == (ushort)BFBBEvent.Enable);

        // --- b303: KillFinalBossCutscenes ---
        var b303Dir = Path.Combine(tempRoot, $"b303_{sourceEvil}_{targetEvil}");
        var b303Path = Path.Combine(b303Dir, "b303.hip");
        var b303Timer = CreateRawAssetFromEvilHop(
            new TimerAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("CUTSCN_TIMER")),
                Name = "CUTSCN_TIMER",
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Timer);
        var b303Csnm = CreateCsnm("WIN_GAME_CTSNMANAGER", GameVersion.BFBB,
            new LegacyLink(GameVersion.BFBB)
            {
                EventReceiveBFBB = BFBBEvent.Play,
                EventSendBFBB = BFBBEvent.Enable,
                TargetAsset = destTargetId
            },
            new LegacyLink(GameVersion.BFBB)
            {
                EventReceiveBFBB = BFBBEvent.Done,
                EventSendBFBB = BFBBEvent.Visible,
                TargetAsset = destTargetId
            },
            new LegacyLink(GameVersion.BFBB)
            {
                EventReceiveBFBB = BFBBEvent.Play,
                EventSendBFBB = BFBBEvent.Preload,
                TargetAsset = destTargetId
            });
        WriteSyntheticHip(b303Path, GameVersion.BFBB, Platform.GameCube, [b303Timer, b303Csnm]);

        var b303 = OpenRandomizable(b303Path, GameVersion.BFBB, Platform.GameCube, 7);
        ConfigureBackend(b303, b303Csnm.assetID, sourceEvil);
        ConfigureBackend(b303, b303Timer.assetID, useEvilHop: true);

        Assert.True(b303.KillFinalBossCutscenes());
        var b303Links = ReadHostLinks(b303.GetHost(b303Timer.assetID));
        Assert.Equal(2, b303Links.Count);
        Assert.Contains(b303Links, l => l.Receive == (ushort)BFBBEvent.Run && l.Send == (ushort)BFBBEvent.Enable);
        Assert.Contains(b303Links, l => l.Receive == (ushort)BFBBEvent.Expired && l.Send == (ushort)BFBBEvent.Visible);
    }

    [Fact]
    public void ShuffleBoxDynaTypes_And_ShuffleEnemyDynaTypes_CommitEvilHopMutations()
    {
        var path = Path.Combine(tempRoot, "tssm_enemy_commits.hip");
        var crateModel = new EnemySBSupplyCrateDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("CRATE_01")),
            Name = "CRATE_01",
            Position = new Vector3(1f, 2f, 3f)
        };
        crateModel.Physical.ModelId = new EvilHop.Common.AssetId((uint)EnemySupplyCrateType.crate_wood_bind);
        var crate = CreateRawAssetFromEvilHop(crateModel, GameVersion.TSSM, Platform.GameCube, AssetType.Dynamic);

        var enemyModel = new EnemySBStandardDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("ENEMY_01")),
            Name = "ENEMY_01",
            Position = new Vector3(4f, 5f, 6f)
        };
        enemyModel.Physical.ModelId = new EvilHop.Common.AssetId((uint)EnemyStandardType.fogger_de_bind);
        var enemy = CreateRawAssetFromEvilHop(enemyModel, GameVersion.TSSM, Platform.GameCube, AssetType.Dynamic);

        // Include stub model assets and empty utility/enemy import hips so ImportCrateType / ImportEnemyType succeed headlessly.
        var crateWoodModel = new AssetWithData("crate_wood_bind", AssetType.ModelInfo, []) { assetID = (uint)EnemySupplyCrateType.crate_wood_bind };
        var enemyFoggerDeModel = new AssetWithData("fogger_de_bind", AssetType.ModelInfo, []) { assetID = (uint)EnemyStandardType.fogger_de_bind };
        WriteSyntheticHip(path, GameVersion.TSSM, Platform.GameCube, [crate, enemy, crateWoodModel, enemyFoggerDeModel]);
        WriteSyntheticHip(Path.Combine(tempRoot, "MovieGame", "GameCube", "Utility", "crate_wood.hip"), GameVersion.TSSM, Platform.GameCube, []);
        WriteSyntheticHip(Path.Combine(tempRoot, "MovieGame", "GameCube", "Enemies", "fogger_desert.HIP"), GameVersion.TSSM, Platform.GameCube, []);

        var archive = OpenRandomizable(path, GameVersion.TSSM, Platform.GameCube, 99);
        int crateChanged = 0;
        int enemyChanged = 0;
        archive.GetHost(crate.assetID).AssetPropertyChanged += _ => crateChanged++;
        archive.GetHost(enemy.assetID).AssetPropertyChanged += _ => enemyChanged++;

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Enemy_Types = true;
        settings.Enemies_Allow_Any_Type = true;
        settings.EnemyProbabilitiesMovie = new EnemyProbabilitiesMovie
        {
            Fogger_Desert = 1,
            Fogger_Goofy = 0,
            Fogger_Junk = 0,
            Fogger_Plankton = 0,
            Fogger_Trench = 0,
            Fogger_Thug = 0,
            Fogger_Arena1 = 0,
            Fogger_Arena2 = 0,
            Fogger_Arena3 = 0,
            Slammer_Goofy = 0,
            Slammer_Desert = 0,
            Slammer_Thug = 0,
            Flinger_Desert = 0,
            Flinger_Trench = 0,
            Flinger_Junk = 0,
            Spinner_Thug = 0,
            Spinner_Junk = 0,
            Spinner_Plankton = 0,
            Popper_Trench = 0,
            Popper_Plankton = 0,
            Minimerv = 0,
            Mervyn = 0
        };

        // Also test Boxes (SupplyCrate) via Randomize (only WoodenTiki enabled -> selects crate_wood_bind already in archive).
        settings.Tiki_Types = true;
        settings.Tiki_Allow_Any_Type = false;
        settings.TikiProbabilities.WoodenTiki = 1;
        settings.TikiProbabilities.FloatingTiki = 0;
        settings.TikiProbabilities.ThunderTiki = 0;
        settings.TikiProbabilities.ShhhTiki = 0;
        settings.TikiProbabilities.StoneTiki = 0;

        Assert.True(archive.Randomize(settings));
        Assert.True(crateChanged > 0, "EvilHop EnemySBSupplyCrateDynamicAsset mutation must be committed.");
        Assert.True(enemyChanged > 0, "EvilHop EnemySBStandardDynamicAsset mutation must be committed.");

        // Also test non-veryRandom branch (Enemies_Allow_Any_Type = false).
        enemyChanged = 0;
        settings.Tiki_Types = false;
        settings.Enemies_Allow_Any_Type = false;
        Assert.True(archive.Randomize(settings));
        Assert.True(enemyChanged > 0, "EvilHop EnemySBStandardDynamicAsset non-veryRandom mutation must be committed.");
    }

    [Fact]
    public void RandomizeTextures_SkipsMissingPayloadHost_And_ReturnsFalseWhenFewerThanTwoValidRemain()
    {
        // Case 1: 2 valid texture hosts + 1 texture host with no payload -> shuffles the 2 valid hosts.
        var path1 = Path.Combine(tempRoot, "tex_partial.hip");
        byte[] dataA = [0x11, 0x22, 0x33, 0x44];
        byte[] dataB = [0x55, 0x66, 0x77, 0x88];
        var texA = new AssetWithData("TEX_A", AssetType.Texture, dataA);
        var texB = new AssetWithData("TEX_B", AssetType.Texture, dataB);
        WriteSyntheticHip(path1, GameVersion.BFBB, Platform.GameCube, [texA, texB]);

        var archive1 = OpenRandomizable(path1, GameVersion.BFBB, Platform.GameCube, 123);
        var emptyTexAsset = new EmptyAsset(AssetType.Texture) { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TEX_EMPTY")), Name = "TEX_EMPTY" };
        var emptyTexHost = AssetHost.FromEvilHop(emptyTexAsset, GameVersion.BFBB, Platform.GameCube);
        archive1.AddNewAssetHost(emptyTexHost, -1);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Textures = true;
        settings.Textures_Special = false;

        Assert.True(archive1.Randomize(settings));

        // Case 2: 1 valid texture host + 1 texture host with no payload -> returns false.
        var path2 = Path.Combine(tempRoot, "tex_insufficient.hip");
        var texOnly = new AssetWithData("TEX_ONLY", AssetType.Texture, dataA);
        WriteSyntheticHip(path2, GameVersion.BFBB, Platform.GameCube, [texOnly]);

        var archive2 = OpenRandomizable(path2, GameVersion.BFBB, Platform.GameCube, 123);
        archive2.AddNewAssetHost(emptyTexHost, -1);

        Assert.False(archive2.Randomize(settings));
    }

    [Fact]
    public void MigratedPasses_Disco_VertexColors_MonsterTokens_Gl03_And_ShuffleCameras_WorkOnEvilHopHosts()
    {
        // 1. RandomizeDisco on EvilHop DiscoFloorAsset
        var discoPath = Path.Combine(tempRoot, "disco.hip");
        var discoOut = Path.Combine(tempRoot, "disco_out.hip");
        var dscoModel = new DiscoFloorAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("DISCO_01")),
            Name = "DISCO_01"
        };
        var state0 = new DiscoFloorAsset.State();
        var state1 = new DiscoFloorAsset.State();
        for (int t = 0; t < 8; t++)
        {
            state0.Tiles.Add(DiscoFloorAsset.TileState.Off);
            state1.Tiles.Add(DiscoFloorAsset.TileState.Off);
        }
        dscoModel.States.Add(state0);
        dscoModel.States.Add(state1);
        var dsco = CreateRawAssetFromEvilHop(dscoModel, GameVersion.BFBB, Platform.GameCube, AssetType.DiscoFloor);
        WriteSyntheticHip(discoPath, GameVersion.BFBB, Platform.GameCube, [dsco]);
        var discoArchive = OpenRandomizable(discoPath, GameVersion.BFBB, Platform.GameCube, 55);
        discoArchive.CommitAssetHost(discoArchive.GetAssetHost(dsco.assetID));
        Assert.DoesNotContain(discoArchive.Assets, a => a.assetID == dsco.assetID);

        var discoSettings = new RandomizerSettings();
        discoSettings.SetAllFalse();
        discoSettings.Disco_Floors = true;
        Assert.True(discoArchive.Randomize(discoSettings));
        discoArchive.Save(discoOut);

        using (var fs = File.OpenRead(discoOut))
        {
            var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
            var savedDsco = Assert.Single(evil.ReadAssets().Layers.SelectMany(l => l.Assets).OfType<DiscoFloorAsset>());
            Assert.Equal(2, savedDsco.States.Count);
            Assert.Contains(savedDsco.States.SelectMany(s => s.Tiles), t => t != DiscoFloorAsset.TileState.Off);
        }

        // 2. ShuffleLevelModelColors (VertexColors = true) on non-promoted legacy JSP payload host
        var jspPath = Path.Combine(tempRoot, "vcolor.hip");
        var jspOut = Path.Combine(tempRoot, "vcolor_out.hip");
        var jsp = new AssetJSP("JSP_VCOLOR", AssetType.JSP, BuildSyntheticClumpWithVerticesAndColors());
        WriteSyntheticHip(jspPath, GameVersion.BFBB, Platform.GameCube, [jsp]);
        var jspArchive = OpenRandomizable(jspPath, GameVersion.BFBB, Platform.GameCube, 77);
        var jspHost = jspArchive.GetAssetHost(jsp.assetID);
        Assert.False(jspHost.IsEvilHopBacked);
        jspArchive.CommitAssetHost(jspHost);
        Assert.Contains(jspArchive.Assets, a => a.assetID == jsp.assetID);

        var vcSettings = new RandomizerSettings();
        vcSettings.SetAllFalse();
        vcSettings.Colors = true;
        vcSettings.brightColors = true;
        vcSettings.strongColors = false;
        vcSettings.VertexColors = true;

        Assert.True(jspArchive.Randomize(vcSettings));
        jspArchive.Save(jspOut);

        using (var fs = File.OpenRead(jspOut))
        {
            var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
            var savedJspBytes = ReadPayloadBytes(evil.ReadAssets().Layers.SelectMany(l => l.Assets).Single(a => a.Id.Value == jsp.assetID));
            var clump = Assert.IsType<Clump_0010>(ReadFileMethods.ReadRenderWareFile(savedJspBytes)[0]);
            var vc = clump.geometryList.geometryList[0].geometryStruct.vertexColors[0];
            Assert.Equal(180, vc.A);
            Assert.InRange(vc.R, 127, 255);
            Assert.InRange(vc.G, 127, 255);
            Assert.InRange(vc.B, 127, 255);
        }

        // 3. GetMonsterTokens storing AssetHost instances from EvilHop Model + Texture hosts
        var tokenPath = Path.Combine(tempRoot, "e001.hip");
        var tokenModl = new AssetMODL("token_ghost_modl", BuildSyntheticClumpWithVerticesAndColors("ghost_tex"));
        var tokenTex = new AssetWithData("ghost_tex.RW3", AssetType.Texture, [0xDE, 0xAD, 0xBE, 0xEF]);
        WriteSyntheticHip(tokenPath, GameVersion.N100F, Platform.GameCube, [tokenModl, tokenTex]);
        var tokenArchive = OpenRandomizable(tokenPath, GameVersion.N100F, Platform.GameCube, 88);
        tokenArchive.CommitAssetHost(tokenArchive.GetAssetHost(tokenModl.assetID));
        tokenArchive.CommitAssetHost(tokenArchive.GetAssetHost(tokenTex.assetID));

        var tokens = new Dictionary<uint, List<AssetHost>>();
        tokenArchive.GetMonsterTokens(tokens);
        Assert.True(tokens.ContainsKey(tokenModl.assetID));
        Assert.Equal(2, tokens[tokenModl.assetID].Count);
        Assert.Contains(tokens[tokenModl.assetID], h => ReferenceEquals(h, tokenArchive.GetHost(tokenModl.assetID)) && !h.IsEvilHopBacked);
        Assert.Contains(tokens[tokenModl.assetID], h => ReferenceEquals(h, tokenArchive.GetHost(tokenTex.assetID)) && !h.IsEvilHopBacked);

        // 4. VerifyPickupsBFBB gl03 clearing links on EvilHop host 0x0B48E8AC
        var gl03Path = Path.Combine(tempRoot, "gl03.hip");
        var gl03DynaModel = new BusStopDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(0x0B48E8ACu),
            Name = "GL03_DYNA",
        };
        gl03DynaModel.Links.Add(new EvilHop.Assets.Link
        {
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Disable,
            DestinationAssetId = new EvilHop.Common.AssetId(0xF70F6FEEu),
        });
        var gl03Dyna = CreateRawAssetFromEvilHop(gl03DynaModel, GameVersion.BFBB, Platform.GameCube, AssetType.Dynamic);
        var gl03Pkup1 = CreateRawAssetFromEvilHop(
            new PickupAsset { Id = new EvilHop.Common.AssetId(0xF70F6FEEu), Name = "GL03_PKUP_TARGET", Position = new Vector3(1f, 2f, 3f), Scale = Vector3.One, PickupHash = BKDRHash.Calculate("pickup_shiny_red") },
            GameVersion.BFBB, Platform.GameCube, AssetType.Pickup);
        var gl03Pkup2 = CreateRawAssetFromEvilHop(
            new PickupAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("GL03_PKUP_OTHER")), Name = "GL03_PKUP_OTHER", Position = new Vector3(4f, 5f, 6f), Scale = Vector3.One, PickupHash = BKDRHash.Calculate("pickup_shiny_yellow") },
            GameVersion.BFBB, Platform.GameCube, AssetType.Pickup);
        WriteSyntheticHip(gl03Path, GameVersion.BFBB, Platform.GameCube, [gl03Dyna, gl03Pkup1, gl03Pkup2]);
        var gl03 = OpenRandomizable(gl03Path, GameVersion.BFBB, Platform.GameCube, 91);
        gl03.CommitAssetHost(gl03.GetAssetHost(0x0B48E8ACu));
        Assert.DoesNotContain(gl03.Assets, a => a.assetID == 0x0B48E8ACu);

        var pkupSettings = new RandomizerSettings();
        pkupSettings.SetAllFalse();
        pkupSettings.Pickups = true;
        Assert.True(gl03.Randomize(pkupSettings));

        var clearedDyna = Assert.IsType<BusStopDynamicAsset>(gl03.GetHost(0x0B48E8ACu).EvilHopAsset);
        Assert.Empty(clearedDyna.Links);

        // 5. ShuffleCameras skipping EvilHop BusStop-targeted camera
        var camPath = Path.Combine(tempRoot, "cams.hip");
        var busCam = CreateRawAssetFromEvilHop(
            new FollowCameraAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BUS_CAM")), Name = "BUS_CAM", Position = new Vector3(999f, 999f, 999f), Forward = Vector3.UnitZ, Up = Vector3.UnitY, Left = Vector3.UnitX },
            GameVersion.BFBB, Platform.GameCube, AssetType.Camera);
        var freeCam1 = CreateRawAssetFromEvilHop(
            new FollowCameraAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("FREE_CAM_1")), Name = "FREE_CAM_1", Position = new Vector3(1f, 2f, 3f), Forward = Vector3.UnitZ, Up = Vector3.UnitY, Left = Vector3.UnitX },
            GameVersion.BFBB, Platform.GameCube, AssetType.Camera);
        var freeCam2 = CreateRawAssetFromEvilHop(
            new FollowCameraAsset { Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("FREE_CAM_2")), Name = "FREE_CAM_2", Position = new Vector3(10f, 20f, 30f), Forward = Vector3.UnitZ, Up = Vector3.UnitY, Left = Vector3.UnitX },
            GameVersion.BFBB, Platform.GameCube, AssetType.Camera);
        var busStop = CreateRawAssetFromEvilHop(
            new BusStopDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BUS_STOP")),
                Name = "BUS_STOP",
                CameraId = new EvilHop.Common.AssetId(busCam.assetID),
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic);
        WriteSyntheticHip(camPath, GameVersion.BFBB, Platform.GameCube, [busCam, freeCam1, freeCam2, busStop]);

        var camArchive = OpenRandomizable(camPath, GameVersion.BFBB, Platform.GameCube, 1234);
        camArchive.CommitAssetHost(camArchive.GetAssetHost(busStop.assetID));
        Assert.DoesNotContain(camArchive.Assets, a => a.assetID == busStop.assetID);

        var camSettings = new RandomizerSettings();
        camSettings.SetAllFalse();
        camSettings.Cameras = true;
        Assert.True(camArchive.Randomize(camSettings));

        // BusStop-targeted camera must NOT have moved.
        var savedBusCam = Assert.IsAssignableFrom<CameraAsset>(camArchive.GetAssetHost(busCam.assetID).EvilHopAsset);
        Assert.Equal(new Vector3(999f, 999f, 999f), savedBusCam.Position);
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

    private sealed class TestWorkspaceHost(IReadOnlyList<Archive> openArchives) : IArchiveWorkspaceHost
    {
        public IEnumerable<Archive> OpenArchives => openArchives;
        public Archive FindArchiveContainingAsset(uint assetID) => openArchives.FirstOrDefault(a => a.ContainsAsset(assetID));
        public Archive FindArchiveContainingAsset(IndustrialPark.Assets.Asset asset) => openArchives.FirstOrDefault(a => a.ContainsAsset(asset.assetID));
        public void CloseAssetEditor(IndustrialPark.Assets.Asset asset) { }
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private static void ConfigureBackend(RandomizableArchive archive, uint assetId, bool useEvilHop)
    {
        if (useEvilHop)
        {
            var promoted = archive.GetAssetHost(assetId);
            Assert.True(promoted.IsEvilHopBacked);
            archive.CommitAssetHost(promoted);
        }
        else
        {
            var host = archive.GetHost(assetId);
            if (host.IsEvilHopBacked)
            {
                var record = host.ToAssetRecord(archive.Game, archive.Platform);
                var legacy = AssetService.ConvertRecordToAsset(record, testBuild: false, out _);
                host = AssetHost.FromLegacy(legacy, archive.Platform, record.Alignment);
                archive.CommitAssetHost(host);
            }
            Assert.False(host.IsEvilHopBacked);
            Assert.NotNull(host.LegacyAsset);
        }
    }

    private static List<(ushort Receive, ushort Send, uint Target, uint Param1, uint Arg, uint Check)> ReadHostLinks(AssetHost host)
    {
        if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilHop.Assets.BaseAsset evilBase))
        {
            return evilBase.Links.Select(l => (
                unchecked((ushort)l.SourceEvent),
                unchecked((ushort)l.DestinationEvent),
                l.DestinationAssetId.Value,
                l.Params.Length > 0 ? l.Params[0] switch
                {
                    FloatParameter fp => BitConverter.SingleToUInt32Bits(fp.Value),
                    IntParameter ip => unchecked((uint)ip.Value),
                    AssetIdParameter ap => ap.Value.Value,
                    RawParameter rp when !rp.Bytes.IsDefault && rp.Bytes.Length == 4 =>
                        System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(rp.Bytes.AsSpan()),
                    _ => 0u
                } : 0u,
                l.ParamWidgetAssetId.Value,
                l.CheckAssetId.Value)).ToList();
        }

        if (host.TryGetLegacyAsset(out IndustrialPark.Assets.BaseAsset legacyBase))
        {
            return legacyBase.Links.Select(l => (
                l.EventReceiveID,
                l.EventSendID,
                (uint)l.TargetAsset,
                (uint)l.Parameter1,
                (uint)l.ArgumentAsset,
                (uint)l.SourceCheckAsset)).ToList();
        }

        return [];
    }

    private static AssetGeneric CreateCsnm(string name, GameVersion game, params LegacyLink[] links)
    {
        var evilCsnm = new CutsceneManagerAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name
        };
        foreach (var l in links)
        {
            evilCsnm.Links.Add(new EvilLink
            {
                SourceEvent = (short)l.EventReceiveID,
                DestinationEvent = (short)l.EventSendID,
                DestinationAssetId = new EvilHop.Common.AssetId((uint)l.TargetAsset),
                Params = ImmutableArray.Create<EvilHop.Assets.Parameter>(
                    new EvilHop.Assets.IntParameter((int)(uint)l.Parameter1),
                    new EvilHop.Assets.IntParameter((int)(uint)l.Parameter2),
                    new EvilHop.Assets.IntParameter((int)(uint)l.Parameter3),
                    new EvilHop.Assets.IntParameter((int)(uint)l.Parameter4)),
                ParamWidgetAssetId = new EvilHop.Common.AssetId((uint)l.ArgumentAsset),
                CheckAssetId = new EvilHop.Common.AssetId((uint)l.SourceCheckAsset)
            });
        }
        var data = AssetCodec.Write(evilCsnm, Serializer.Create(game, Platform.GameCube).Profile);
        var record = new AssetRecord(
            name,
            new AssetKind(AssetType.CutsceneManager),
            AssetFlags.None,
            data,
            game,
            Platform.GameCube);
        var csnm = Assert.IsType<AssetGeneric>(AssetService.ConvertRecordToAsset(record, testBuild: false, out _));
        return csnm;
    }

    private static byte[] BuildSyntheticClumpWithVerticesAndColors(string diffuseTextureName = null)
    {
        var material = new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                unusedFlags = 0,
                color = new RenderWareFile.Color(10, 20, 30, 255),
                unusedInt2 = 0,
                isTextured = diffuseTextureName != null ? 1 : 0,
                ambient = 1f,
                specular = 0f,
                diffuse = 1f
            },
            texture: diffuseTextureName != null
                ? new Texture_0006
                {
                    textureStruct = new TextureStruct_0001(),
                    diffuseTextureName = new String_0002(diffuseTextureName),
                    alphaTextureName = new String_0002(""),
                    textureExtension = new Extension_0003()
                }
                : null,
            materialExtension: new Extension_0003());

        var geometry = new Geometry_000F(
            materialList: new MaterialList_0008([material]),
            geometryStruct: new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYPRELIT,
                numTriangles = 1,
                numVertices = 3,
                numMorphTargets = 1,
                ambient = 1f,
                specular = 0f,
                diffuse = 1f,
                vertexColors =
                [
                    new RenderWareFile.Color(10, 20, 30, 180),
                    new RenderWareFile.Color(40, 50, 60, 180),
                    new RenderWareFile.Color(70, 80, 90, 180)
                ],
                triangles = [new Triangle { vertex1 = 0, vertex2 = 1, vertex3 = 2, materialIndex = 0 }],
                morphTargets =
                [
                    new MorphTarget
                    {
                        sphereCenter = new Vertex3(1f, 2f, 3f),
                        radius = 1f,
                        hasVertices = 1,
                        hasNormals = 0,
                        vertices =
                        [
                            new Vertex3(1f, 2f, 3f),
                            new Vertex3(4f, 5f, 6f),
                            new Vertex3(7f, 8f, 9f)
                        ]
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        var clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame { parentFrame = -1 }], [new Extension_0003()]),
            geometryList: new GeometryList_001A([geometry]),
            atomicList:
            [
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render),
                    atomicExtension = new Extension_0003()
                }
            ],
            clumpExtension: new Extension_0003());

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static byte[] ReadPayloadBytes(EvilHop.Assets.Asset asset)
    {
        var payload = Assert.IsAssignableFrom<PayloadAsset>(asset);
        using var ms = new MemoryStream();
        payload.SaveTo(ms);
        return ms.ToArray();
    }

    private static void WriteSyntheticHip(
        string filePath,
        GameVersion game,
        Platform platform,
        IReadOnlyList<IndustrialPark.Assets.Asset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath));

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
        new EvilHopContainerAdapter().Save(container, filePath, includeHipb: true);
    }

    private RandomizableArchive OpenRandomizable(string path, GameVersion game, Platform platform, int seed) =>
        RandomizableArchive.Open(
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
