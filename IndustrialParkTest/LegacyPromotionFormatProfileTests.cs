using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Numerics;
using Xunit;
using Archive = IndustrialPark.Archives.Archive;
using LegacyAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

public class LegacyPromotionFormatProfileTests
{
    private static Archive CreateArchive(GameVersion game, Platform platform, FormatProfile formatProfile)
    {
        var archive = new Archive(
            platform,
            game,
            new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "Mon Jan 01 00:00:00 2024",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            formatProfile: formatProfile);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetTRIG CreateLegacyTrigger(string name, GameVersion game)
    {
        var trig = new AssetTRIG(name, new SharpDX.Vector3(20f, 35f, 50f), AssetTemplate.Box_Trigger)
        {
            Model = 0x11223344u,
            MinimumX = 10f,
            MinimumY = 20f,
            MinimumZ = 30f,
            MaximumX = 30f,
            MaximumY = 50f,
            MaximumZ = 70f,
            DirectionX = 0f,
            DirectionY = 1f,
            DirectionZ = 0f,
        };
        trig.TriggerFlags.FlagValueInt = 1u;
        trig.SetGame(game);
        return trig;
    }

    private static AssetBOUL CreateLegacyBoulder(string name, GameVersion game)
    {
        var boul = new AssetBOUL(name, new SharpDX.Vector3(12.5f, 24.25f, -8.75f))
        {
            Model = 0xAABBCCDDu,
            ScaleX = 1.5f,
            ScaleY = 2.0f,
            ScaleZ = 2.5f,
            Gravity = 9.8f,
            Mass = 42.5f,
            BounceFactor = 0.65f,
            Friction = 0.35f,
            StartFriction = 0.25f,
            MaxLinearVelocity = 55f,
            MaxAngularVelocity = 12f,
            Stickiness = 0.1f,
            BounceDamp = 0.2f,
            KillTimer = 15f,
            Hitpoints = 7,
            Sound = 0x55667788u,
            Volume = 0.8f,
            MinSoundVel = 2.5f,
            MaxSoundVel = 18.5f,
            InnerRadius = 3f,
            OuterRadius = 12f,
        };
        boul.SetGame(game);
        return boul;
    }

    private static DynaGeneric CreateLegacyRetailDyna<TEvilAsset>(
        string name,
        DynamicKind dynamicKind,
        GameVersion game,
        Platform platform,
        Action<TEvilAsset> configure,
        out int retailByteLength)
        where TEvilAsset : DynamicAsset
    {
        var retailProfile = Serializer.Create(game, platform).Profile;
        var templateRecord = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash(name),
            AssetName = name,
            AssetFileName = "",
            AssetType = AssetType.Dynamic,
            AssetKind = AssetKind.FromDynamic(dynamicKind),
            Flags = (AssetFlags)0x2u,
            Game = game,
            Platform = platform,
        };

        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            templateRecord, game, platform, out AssetRecord populated, retailProfile));

        var retailHost = AssetHost.FromRecord(populated, preferEvilHop: true, formatProfile: retailProfile);
        var typed = Assert.IsType<TEvilAsset>(retailHost.EvilHopAsset);
        configure(typed);
        byte[] retailBytes = AssetCodec.Write(typed, retailProfile);
        retailByteLength = retailBytes.Length;

        var retailRecord = populated with { Data = retailBytes, FileSize = retailBytes.Length };
        var legacy = AssetService.ConvertRecordToAsset(retailRecord, testBuild: false, out _);
        return Assert.IsType<DynaGeneric>(legacy);
    }

    private static void AssertVector3Close(Vector3 expected, Vector3 actual, float tolerance = 1e-3f)
    {
        Assert.InRange(MathF.Abs(expected.X - actual.X), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.Y - actual.Y), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.Z - actual.Z), 0f, tolerance);
    }

    private static void VerifyPromotedTrigger(AssetHost host, FormatProfile expectedProfile, int retailLength)
    {
        Assert.True(host.IsEvilHopBacked);
        Assert.False(host.IsTransitionalLegacyBacked);
        Assert.Null(host.LoadDiagnostic);
        Assert.Equal(expectedProfile, host.FormatProfile);
        Assert.NotEqual("GenericEntityAsset", host.EvilHopAsset.GetType().Name);

        var trig = Assert.IsType<TriggerAsset>(host.EvilHopAsset);
        Assert.Equal(0x11223344u, trig.Physical.ModelId.Value);
        AssertVector3Close(new Vector3(20f, 35f, 50f), trig.Position);
        AssertVector3Close(new Vector3(10f, 20f, 30f), trig.TriggerPosition0);
        AssertVector3Close(new Vector3(30f, 50f, 70f), trig.TriggerPosition1);

        var record = host.ToAssetRecord();
        Assert.True(record.Data.Length < retailLength, "Prototype trigger bytes should be shorter than retail layout.");

        var roundTripped = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: expectedProfile);
        Assert.True(roundTripped.IsEvilHopBacked);
        Assert.Null(roundTripped.LoadDiagnostic);
        Assert.Equal(expectedProfile, roundTripped.FormatProfile);
        var reread = Assert.IsType<TriggerAsset>(roundTripped.EvilHopAsset);
        Assert.Equal(0x11223344u, reread.Physical.ModelId.Value);
        AssertVector3Close(new Vector3(20f, 35f, 50f), reread.Position);
        AssertVector3Close(new Vector3(10f, 20f, 30f), reread.TriggerPosition0);
        AssertVector3Close(new Vector3(30f, 50f, 70f), reread.TriggerPosition1);
    }

    private static void VerifyPromotedBoulder(AssetHost host, FormatProfile expectedProfile, int retailLength)
    {
        Assert.True(host.IsEvilHopBacked);
        Assert.False(host.IsTransitionalLegacyBacked);
        Assert.Null(host.LoadDiagnostic);
        Assert.Equal(expectedProfile, host.FormatProfile);
        Assert.NotEqual("GenericEntityAsset", host.EvilHopAsset.GetType().Name);

        var boul = Assert.IsType<BoulderAsset>(host.EvilHopAsset);
        Assert.Equal(0xAABBCCDDu, boul.Physical.ModelId.Value);
        AssertVector3Close(new Vector3(12.5f, 24.25f, -8.75f), boul.Position);
        AssertVector3Close(new Vector3(1.5f, 2.0f, 2.5f), boul.Scale);
        Assert.Equal(9.8f, boul.Gravity, 3);
        Assert.Equal(42.5f, boul.Mass, 3);
        Assert.Equal(7u, boul.Hitpoints);
        Assert.Equal(3f, boul.InnerRadius, 3);
        Assert.Equal(12f, boul.OuterRadius, 3);

        var record = host.ToAssetRecord();
        Assert.True(record.Data.Length < retailLength, "BFBB leftover boulder bytes should be shorter than retail layout.");

        var roundTripped = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: expectedProfile);
        Assert.True(roundTripped.IsEvilHopBacked);
        Assert.Null(roundTripped.LoadDiagnostic);
        Assert.Equal(expectedProfile, roundTripped.FormatProfile);
        var reread = Assert.IsType<BoulderAsset>(roundTripped.EvilHopAsset);
        Assert.Equal(0xAABBCCDDu, reread.Physical.ModelId.Value);
        AssertVector3Close(new Vector3(12.5f, 24.25f, -8.75f), reread.Position);
        AssertVector3Close(new Vector3(1.5f, 2.0f, 2.5f), reread.Scale);
        Assert.Equal(9.8f, reread.Gravity, 3);
        Assert.Equal(42.5f, reread.Mass, 3);
        Assert.Equal(7u, reread.Hitpoints);
    }

    private static void VerifyPromotedUiBox(AssetHost host, FormatProfile expectedProfile, int retailLength)
    {
        Assert.True(host.IsEvilHopBacked);
        Assert.False(host.IsTransitionalLegacyBacked);
        Assert.Null(host.LoadDiagnostic);
        Assert.Equal(expectedProfile, host.FormatProfile);
        Assert.NotEqual("GenericEntityAsset", host.EvilHopAsset.GetType().Name);

        var uiBox = Assert.IsType<UIBoxDynamicAsset>(host.EvilHopAsset);
        Assert.Equal(12.5f, uiBox.Physical.BorderWidth);
        Assert.Equal((byte)1, uiBox.Physical.ForceAlphaWrite);

        var record = host.ToAssetRecord();
        Assert.Equal(retailLength - 4, record.Data.Length);

        var roundTripped = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: expectedProfile);
        Assert.True(roundTripped.IsEvilHopBacked);
        Assert.Null(roundTripped.LoadDiagnostic);
        Assert.Equal(expectedProfile, roundTripped.FormatProfile);
        var reread = Assert.IsType<UIBoxDynamicAsset>(roundTripped.EvilHopAsset);
        Assert.Equal(12.5f, reread.Physical.BorderWidth);
        Assert.Equal((byte)0, reread.Physical.ForceAlphaWrite);
    }

    private static void VerifyPromotedFlameEmitter(AssetHost host, FormatProfile expectedProfile, int retailLength)
    {
        Assert.True(host.IsEvilHopBacked);
        Assert.False(host.IsTransitionalLegacyBacked);
        Assert.Null(host.LoadDiagnostic);
        Assert.Equal(expectedProfile, host.FormatProfile);
        Assert.NotEqual("GenericEntityAsset", host.EvilHopAsset.GetType().Name);

        var flame = Assert.IsType<FlameEmitterDynamicAsset>(host.EvilHopAsset);
        AssertVector3Close(new Vector3(10f, 20f, 30f), flame.Physical.Location);
        Assert.Equal(0xCAFEBABEu, flame.SoundId.Value);

        var record = host.ToAssetRecord();
        Assert.Equal(retailLength - 4, record.Data.Length);

        var roundTripped = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: expectedProfile);
        Assert.True(roundTripped.IsEvilHopBacked);
        Assert.Null(roundTripped.LoadDiagnostic);
        Assert.Equal(expectedProfile, roundTripped.FormatProfile);
        var reread = Assert.IsType<FlameEmitterDynamicAsset>(roundTripped.EvilHopAsset);
        AssertVector3Close(new Vector3(10f, 20f, 30f), reread.Physical.Location);
        Assert.Equal(0u, reread.SoundId.Value);
    }

    [Fact]
    public void N100FPrototype_AllLegacyPromotionPaths_PreserveTypedTriggerAndRoundTrip()
    {
        var game = GameVersion.N100F;
        var platform = Platform.PlayStation2;
        var retailProfile = Serializer.Create(game, platform).Profile;
        var protoProfile = retailProfile with
        {
            EntityHasExtendedFields = false,
            TriggerHasDirectionAndFlags = false,
        };

        var retailRecord = AssetService.BuildAssetRecord(CreateLegacyTrigger("RETAIL_TRIG", game), platform);
        int retailLength = retailRecord.Data.Length;

        // 1. CreateAssetHostForStorage
        var storageHost = Archive.CreateAssetHostForStorage(CreateLegacyTrigger("TRIG_STORAGE", game), game, platform, protoProfile);
        VerifyPromotedTrigger(storageHost, protoProfile, retailLength);

        // 2. CreateDefaultAssetHost
        var defaultHost = Archive.CreateDefaultAssetHost(CreateLegacyTrigger("TRIG_DEFAULT", game), game, platform, protoProfile);
        VerifyPromotedTrigger(defaultHost, protoProfile, retailLength);

        using var archive = CreateArchive(game, platform, protoProfile);

        // 3. AddNewAsset
        var addNewTrig = CreateLegacyTrigger("TRIG_ADDNEW", game);
        archive.AddNewAsset(addNewTrig, 0);
        VerifyPromotedTrigger(archive.GetHost(addNewTrig.assetID), protoProfile, retailLength);

        // 4. AddMultipleAssetHosts
        var multiTrig = CreateLegacyTrigger("TRIG_MULTI", game);
        var legacyHost = AssetHost.FromLegacy(multiTrig, platform, multiTrig.alignment, retailProfile);
        var added = archive.AddMultipleAssetHosts([legacyHost], 0, overwrite: false);
        var promoted = Assert.Single(added);
        VerifyPromotedTrigger(promoted, protoProfile, retailLength);
        VerifyPromotedTrigger(archive.GetHost(multiTrig.assetID), protoProfile, retailLength);
    }

    [Fact]
    public void BfbbLeftover_AllLegacyPromotionPaths_PreserveTypedBoulderAndRoundTrip()
    {
        var game = GameVersion.BFBB;
        var platform = Platform.GameCube;
        var retailProfile = Serializer.Create(game, platform).Profile;
        var leftoverProfile = retailProfile with
        {
            EntityHasPadding = false,
            BoulderHasSoundFalloff = false,
        };

        var retailRecord = AssetService.BuildAssetRecord(CreateLegacyBoulder("RETAIL_BOUL", game), platform);
        int retailLength = retailRecord.Data.Length;

        // 1. CreateAssetHostForStorage
        var storageHost = Archive.CreateAssetHostForStorage(CreateLegacyBoulder("BOUL_STORAGE", game), game, platform, leftoverProfile);
        VerifyPromotedBoulder(storageHost, leftoverProfile, retailLength);

        // 2. CreateDefaultAssetHost
        var defaultHost = Archive.CreateDefaultAssetHost(CreateLegacyBoulder("BOUL_DEFAULT", game), game, platform, leftoverProfile);
        VerifyPromotedBoulder(defaultHost, leftoverProfile, retailLength);

        using var archive = CreateArchive(game, platform, leftoverProfile);

        // 3. AddNewAsset
        var addNewBoul = CreateLegacyBoulder("BOUL_ADDNEW", game);
        archive.AddNewAsset(addNewBoul, 0);
        VerifyPromotedBoulder(archive.GetHost(addNewBoul.assetID), leftoverProfile, retailLength);

        // 4. AddMultipleAssetHosts
        var multiBoul = CreateLegacyBoulder("BOUL_MULTI", game);
        var legacyHost = AssetHost.FromLegacy(multiBoul, platform, multiBoul.alignment, retailProfile);
        var added = archive.AddMultipleAssetHosts([legacyHost], 0, overwrite: false);
        var promoted = Assert.Single(added);
        VerifyPromotedBoulder(promoted, leftoverProfile, retailLength);
        VerifyPromotedBoulder(archive.GetHost(multiBoul.assetID), leftoverProfile, retailLength);
    }

    [Fact]
    public void IncrediblesPrototype_UIHasForceAlphaWriteFalse_AllLegacyPromotionPaths_PreserveUIBoxAndRoundTrip()
    {
        var game = GameVersion.Incredibles;
        var platform = Platform.GameCube;
        var retailProfile = Serializer.Create(game, platform).Profile;
        Assert.True(retailProfile.UIHasForceAlphaWrite);
        var protoProfile = retailProfile with { UIHasForceAlphaWrite = false };

        DynaGeneric MakeLegacyUiBox(string name, out int retailLen) =>
            CreateLegacyRetailDyna<UIBoxDynamicAsset>(
                name,
                DynamicKind.UIBox,
                game,
                platform,
                box =>
                {
                    box.Physical.BorderWidth = 12.5f;
                    box.Physical.ForceAlphaWrite = 1;
                },
                out retailLen);

        // 1. CreateAssetHostForStorage
        var storageHost = Archive.CreateAssetHostForStorage(MakeLegacyUiBox("UIBOX_STORAGE", out int retailLen), game, platform, protoProfile);
        VerifyPromotedUiBox(storageHost, protoProfile, retailLen);

        // 2. CreateDefaultAssetHost
        var defaultHost = Archive.CreateDefaultAssetHost(MakeLegacyUiBox("UIBOX_DEFAULT", out _), game, platform, protoProfile);
        VerifyPromotedUiBox(defaultHost, protoProfile, retailLen);

        using var archive = CreateArchive(game, platform, protoProfile);

        // 3. AddNewAsset
        var addNewBox = MakeLegacyUiBox("UIBOX_ADDNEW", out _);
        archive.AddNewAsset(addNewBox, 0);
        VerifyPromotedUiBox(archive.GetHost(addNewBox.assetID), protoProfile, retailLen);

        // 4. AddMultipleAssetHosts
        var multiBox = MakeLegacyUiBox("UIBOX_MULTI", out _);
        var legacyHost = AssetHost.FromLegacy(multiBox, platform, multiBox.alignment, retailProfile);
        var added = archive.AddMultipleAssetHosts([legacyHost], 0, overwrite: false);
        var promoted = Assert.Single(added);
        VerifyPromotedUiBox(promoted, protoProfile, retailLen);
        VerifyPromotedUiBox(archive.GetHost(multiBox.assetID), protoProfile, retailLen);
    }

    [Fact]
    public void IncrediblesPrototype_FlameEmitterHasSoundFalse_AllLegacyPromotionPaths_PreserveFlameEmitterAndRoundTrip()
    {
        var game = GameVersion.Incredibles;
        var platform = Platform.GameCube;
        var retailProfile = Serializer.Create(game, platform).Profile;
        Assert.True(retailProfile.FlameEmitterHasSound);
        var protoProfile = retailProfile with { FlameEmitterHasSound = false };

        DynaGeneric MakeLegacyFlame(string name, out int retailLen) =>
            CreateLegacyRetailDyna<FlameEmitterDynamicAsset>(
                name,
                DynamicKind.FlameEmitter,
                game,
                platform,
                flame =>
                {
                    flame.Physical.Location = new Vector3(10f, 20f, 30f);
                    flame.SoundId = new AssetId(0xCAFEBABEu);
                },
                out retailLen);

        // 1. CreateAssetHostForStorage
        var storageHost = Archive.CreateAssetHostForStorage(MakeLegacyFlame("FLAME_STORAGE", out int retailLen), game, platform, protoProfile);
        VerifyPromotedFlameEmitter(storageHost, protoProfile, retailLen);

        // 2. CreateDefaultAssetHost
        var defaultHost = Archive.CreateDefaultAssetHost(MakeLegacyFlame("FLAME_DEFAULT", out _), game, platform, protoProfile);
        VerifyPromotedFlameEmitter(defaultHost, protoProfile, retailLen);

        using var archive = CreateArchive(game, platform, protoProfile);

        // 3. AddNewAsset
        var addNewFlame = MakeLegacyFlame("FLAME_ADDNEW", out _);
        archive.AddNewAsset(addNewFlame, 0);
        VerifyPromotedFlameEmitter(archive.GetHost(addNewFlame.assetID), protoProfile, retailLen);

        // 4. AddMultipleAssetHosts
        var multiFlame = MakeLegacyFlame("FLAME_MULTI", out _);
        var legacyHost = AssetHost.FromLegacy(multiFlame, platform, multiFlame.alignment, retailProfile);
        var added = archive.AddMultipleAssetHosts([legacyHost], 0, overwrite: false);
        var promoted = Assert.Single(added);
        VerifyPromotedFlameEmitter(promoted, protoProfile, retailLen);
        VerifyPromotedFlameEmitter(archive.GetHost(multiFlame.assetID), protoProfile, retailLen);
    }

    [Fact]
    public void CreateDefaultAssetHost_WithEmptyLegacyRecordData_GeneratesDefaultsUnderResolvedProfile()
    {
        var game = GameVersion.N100F;
        var platform = Platform.PlayStation2;
        var protoProfile = Serializer.Create(game, platform).Profile with
        {
            EntityHasExtendedFields = false,
            TriggerHasDirectionAndFlags = false,
        };

        var emptyLegacy = new EmptyPayloadLegacyAsset("EMPTY_TRIG", AssetType.Trigger, game);
        var host = Archive.CreateDefaultAssetHost(emptyLegacy, game, platform, protoProfile);

        Assert.True(host.IsEvilHopBacked);
        Assert.Null(host.LoadDiagnostic);
        Assert.Equal(protoProfile, host.FormatProfile);
        Assert.IsType<TriggerAsset>(host.EvilHopAsset);

        // Confirm default bytes were generated with protoProfile (shorter than retail default).
        var retailDefault = Archive.CreateDefaultAssetHost(
            new EmptyPayloadLegacyAsset("EMPTY_TRIG_RETAIL", AssetType.Trigger, game),
            game,
            platform,
            Serializer.Create(game, platform).Profile);
        Assert.True(host.ToAssetRecord().Data.Length < retailDefault.ToAssetRecord().Data.Length);
    }

    [Fact]
    public void LegacyPromotionFallback_ReturnsLegacyHostTargetingResolvedProfile_AcrossAllThreePaths()
    {
        var game = GameVersion.Incredibles;
        var platform = Platform.GameCube;
        var retailProfile = Serializer.Create(game, platform).Profile;
        var protoProfile = retailProfile with { UIHasForceAlphaWrite = false };

        DynaGeneric MakeTruncatedUiBox(string name)
        {
            // Version 1 UIBox with truncated 2-byte body so EvilHop AssetCodec.Read produces a diagnostic and falls back.
            var valid = CreateLegacyRetailDyna<UIBoxDynamicAsset>(name, DynamicKind.UIBox, game, platform, _ => { }, out _);
            valid.Data = [0x00, 0x01];
            return valid;
        }

        // 1. CreateAssetHostForStorage
        var storageHost = Archive.CreateAssetHostForStorage(MakeTruncatedUiBox("BAD_UIBOX_1"), game, platform, protoProfile);
        Assert.False(storageHost.IsEvilHopBacked);
        Assert.True(storageHost.IsTransitionalLegacyBacked);
        Assert.Equal(protoProfile, storageHost.FormatProfile);

        // 2. CreateDefaultAssetHost
        var defaultHost = Archive.CreateDefaultAssetHost(MakeTruncatedUiBox("BAD_UIBOX_2"), game, platform, protoProfile);
        Assert.False(defaultHost.IsEvilHopBacked);
        Assert.True(defaultHost.IsTransitionalLegacyBacked);
        Assert.Equal(protoProfile, defaultHost.FormatProfile);

        // 3. AddMultipleAssetHosts
        using var archive = CreateArchive(game, platform, protoProfile);
        var badMulti = MakeTruncatedUiBox("BAD_UIBOX_3");
        var legacyHost = AssetHost.FromLegacy(badMulti, platform, badMulti.alignment, retailProfile);
        var added = archive.AddMultipleAssetHosts([legacyHost], 0, overwrite: false);
        var resultHost = Assert.Single(added);
        Assert.False(resultHost.IsEvilHopBacked);
        Assert.True(resultHost.IsTransitionalLegacyBacked);
        Assert.Equal(protoProfile, resultHost.FormatProfile);
    }

    [Fact]
    public void RetailArchive_LegacyPromotionRemainsUnchanged()
    {
        var game = GameVersion.BFBB;
        var platform = Platform.GameCube;
        var retailProfile = Serializer.Create(game, platform).Profile;

        var boul = CreateLegacyBoulder("RETAIL_BOUL_PARITY", game);
        var host = Archive.CreateAssetHostForStorage(boul, game, platform, retailProfile);

        Assert.True(host.IsEvilHopBacked);
        Assert.Null(host.LoadDiagnostic);
        Assert.Equal(retailProfile, host.FormatProfile);
        var evilBoul = Assert.IsType<BoulderAsset>(host.EvilHopAsset);
        AssertVector3Close(new Vector3(12.5f, 24.25f, -8.75f), evilBoul.Position);
        Assert.Equal(9.8f, evilBoul.Gravity, 3);
        Assert.Equal(7u, evilBoul.Hitpoints);
    }

    private sealed class EmptyPayloadLegacyAsset : LegacyAsset
    {
        public EmptyPayloadLegacyAsset(string assetName, AssetType assetType, GameVersion game)
            : base(assetName, assetType)
        {
            SetGame(game);
        }

        public override void Serialize(EndianWriter writer)
        {
            // Intentionally emit 0 bytes to exercise CreateDefaultAssetHost's empty-data default generation path.
        }
    }
}
