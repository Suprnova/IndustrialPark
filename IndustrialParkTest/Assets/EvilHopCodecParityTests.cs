#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EvilHop;
using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using Xunit;
using IndustrialPark.Other;
using EvilAsset = EvilHop.Assets.Asset;
using EvilArchive = EvilHop.Archive;

namespace IndustrialParkTest.Assets;

public class EvilHopCodecParityTests
{
    private static readonly GameVersion[] AllGames =
    [
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    private static readonly Platform[] BothEndianPlatforms =
    [
        Platform.PlayStation2, // Little-endian
        Platform.GameCube      // Big-endian
    ];

    private const short MaxDynamicVersionScan = 32;

    private static readonly HashSet<AssetType> RemovedLegacyAssetTypes =
    [
        AssetType.AnimationList,
        AssetType.AnimationTable,
        AssetType.AttackTable,
        AssetType.Boulder,
        AssetType.Button,
        AssetType.Camera,
        AssetType.CameraCurve,
        AssetType.CollisionTable,
        AssetType.Conditional,
        AssetType.Counter,
        AssetType.Credits,
        AssetType.CutsceneManager,
        AssetType.CutsceneTable,
        AssetType.DashTrack,
        AssetType.DestructibleAsset,
        AssetType.DestructibleObject,
        AssetType.DiscoFloor,
        AssetType.Dispatcher,
        AssetType.Duplicator,
        AssetType.ElectricArcGenerator,
        AssetType.Environment,
        AssetType.Fly,
        AssetType.Fog,
        AssetType.GrassMesh,
        AssetType.Group,
        AssetType.Gust,
        AssetType.Hangable,
        AssetType.JawDataTable,
        AssetType.Light,
        AssetType.LightKit,
        AssetType.LODTable,
        AssetType.LobMaster,
        AssetType.Marker,
        AssetType.ModelInfo,
        AssetType.MorphTarget,
        AssetType.MovePoint,
        AssetType.NavigationMesh,
        AssetType.NPC,
        AssetType.NPCSettings,
        AssetType.OneLiner,
        AssetType.ParticleEmitter,
        AssetType.ParticleEmitterProperty,
        AssetType.ParticleSystem,
        AssetType.Pendulum,
        AssetType.Pickup,
        AssetType.PickupTable,
        AssetType.PickupTypes,
        AssetType.PipeInfoTable,
        AssetType.Platform,
        AssetType.Player,
        AssetType.Portal,
        AssetType.ProgressScript,
        AssetType.Projectile,
        AssetType.ReactiveAnimation,
        AssetType.SceneSettings,
        AssetType.Script,
        AssetType.Shrapnel,
        AssetType.SimpleObject,
        AssetType.SimpleShadowTable,
        AssetType.SlideProperty,
        AssetType.SoundEffect,
        AssetType.SoundFX,
        AssetType.SoundGroup,
        AssetType.SoundInfo,
        AssetType.Spline,
        AssetType.SplinePath,
        AssetType.Subtitles,
        AssetType.Surface,
        AssetType.SurfaceMapper,
        AssetType.Text,
        AssetType.ThrowableTable,
        AssetType.Timer,
        AssetType.Trigger,
        AssetType.UI,
        AssetType.UIFont,
        AssetType.UIMotion,
        AssetType.Villain,
        AssetType.VillainProperties,
        AssetType.Volume,
        AssetType.Wireframe,
        AssetType.ZipLine
    ];

    private static readonly HashSet<DynamicKind> RemovedLegacyDynamicKinds =
    [
        DynamicKind.AnalogDeflection,
        DynamicKind.AnalogDirection,
        DynamicKind.AudioConversation,
        DynamicKind.BoulderGenerator,
        DynamicKind.BulletMark,
        DynamicKind.BulletTime,
        DynamicKind.BungeeDrop,
        DynamicKind.BungeeHook,
        DynamicKind.BusStop,
        DynamicKind.CameraBinaryPOI,
        DynamicKind.CameraParamAsset,
        DynamicKind.CameraPreset,
        DynamicKind.CameraTransitionTime,
        DynamicKind.CameraTweak,
        DynamicKind.CarryingCarryableObject,
        DynamicKind.CarryingCarryablePropertyGenericUseProperty,
        DynamicKind.CarryingCarryablePropertyUsePropertyAttract,
        DynamicKind.CarryingCarryablePropertyUsePropertyRepel,
        DynamicKind.CarryingCarryablePropertyUsePropertySwipe,
        DynamicKind.Checkpoint,
        DynamicKind.ContextObjectPoleSwing,
        DynamicKind.ContextObjectSpringboard,
        DynamicKind.ContextObjectTightrope,
        DynamicKind.DashCameraSpline,
        DynamicKind.EffectFlamethrower,
        DynamicKind.EffectGrass,
        DynamicKind.EffectLensFlareElement,
        DynamicKind.EffectLensFlareSource,
        DynamicKind.EffectLight,
        DynamicKind.EffectLightEffectFlicker,
        DynamicKind.EffectLightEffectStrobe,
        DynamicKind.EffectLightning,
        DynamicKind.EffectParticleGenerator,
        DynamicKind.EffectRumble,
        DynamicKind.EffectRumbleSphericalEmitter,
        DynamicKind.EffectScreenFade,
        DynamicKind.EffectScreenWarp,
        DynamicKind.EffectSmokeEmitter,
        DynamicKind.EffectSparkEmitter,
        DynamicKind.EffectSplash,
        DynamicKind.EffectSpotlight,
        DynamicKind.EffectUberLaser,
        DynamicKind.EffectWaterBody,
        DynamicKind.EnemyIN2Bomber,
        DynamicKind.EnemyIN2BossUnderminerDrill,
        DynamicKind.EnemyIN2BossUnderminerUM,
        DynamicKind.EnemyIN2Chicken,
        DynamicKind.EnemyIN2Driller,
        DynamicKind.EnemyIN2Enforcer,
        DynamicKind.EnemyIN2Humanoid,
        DynamicKind.EnemyIN2RobotTank,
        DynamicKind.EnemyIN2Scientist,
        DynamicKind.EnemyIN2Shooter,
        DynamicKind.EnemyNPCGate,
        DynamicKind.EnemyNPCWalls,
        DynamicKind.EnemyRATSLeftArm,
        DynamicKind.EnemyRATSRightArm,
        DynamicKind.EnemyRATSSwarmBug,
        DynamicKind.EnemyRATSSwarmOwl,
        DynamicKind.EnemyRATSThief,
        DynamicKind.EnemyRATSWaiter,
        DynamicKind.EnemySBBucketOTron,
        DynamicKind.EnemySBCastNCrew,
        DynamicKind.EnemySBCritter,
        DynamicKind.EnemySBDennis,
        DynamicKind.EnemySBFrogFish,
        DynamicKind.EnemySBMindy,
        DynamicKind.EnemySBNeptune,
        DynamicKind.EnemySBStandard,
        DynamicKind.EnemySBSupplyCrate,
        DynamicKind.EnemySBTurret,
        DynamicKind.FlameEmitter,
        DynamicKind.Flythrough,
        DynamicKind.FreezableObject,
        DynamicKind.Grapple,
        DynamicKind.Hangable,
        DynamicKind.HUDCompassObject,
        DynamicKind.HUDCompassSystem,
        DynamicKind.HUDImage,
        DynamicKind.HUDMeterFont,
        DynamicKind.HUDMeterUnit,
        DynamicKind.HUDModel,
        DynamicKind.HUDText,
        DynamicKind.INPickup,
        DynamicKind.IncrediblesIcon,
        DynamicKind.InteractionLaunch,
        DynamicKind.InteractionLift,
        DynamicKind.InteractionSwitchLever,
        DynamicKind.InteractionTurn,
        DynamicKind.InterestPointer,
        DynamicKind.JSPExtraData,
        DynamicKind.LaserBeam,
        DynamicKind.LogicFunctionGenerator,
        DynamicKind.LogicMission,
        DynamicKind.LogicReference,
        DynamicKind.LogicTask,
        DynamicKind.NPCCoverPoint,
        DynamicKind.NPCGroup,
        DynamicKind.NPCNPCCustomAV,
        DynamicKind.NPCSettings,
        DynamicKind.Pointer,
        DynamicKind.PourWidget,
        DynamicKind.RaceTimer,
        DynamicKind.RbandCameraAsset,
        DynamicKind.Ring,
        DynamicKind.RingControl,
        DynamicKind.RubbleGenerator,
        DynamicKind.TalkBox,
        DynamicKind.TaskBox,
        DynamicKind.Taxi,
        DynamicKind.Teleport,
        DynamicKind.TextBox,
        DynamicKind.TrainCar,
        DynamicKind.TrainJunction,
        DynamicKind.Turret,
        DynamicKind.Twiddler,
        DynamicKind.UIBox,
        DynamicKind.UIController,
        DynamicKind.UIImage,
        DynamicKind.UIModel,
        DynamicKind.UIText,
        DynamicKind.UITextUserString,
        DynamicKind.Vent,
        DynamicKind.VentType
    ];

    public static IEnumerable<object[]> TypedAssetTypeMatrix()
    {
        foreach (var assetType in Enum.GetValues<AssetType>())
        {
            foreach (var game in AllGames)
            {
                if (AssetSupport.Of(assetType, game) != SupportState.Typed)
                    continue;

                foreach (var platform in BothEndianPlatforms)
                    yield return [assetType, game, platform];
            }
        }
    }

    public static IEnumerable<object[]> TypedDynamicKindMatrix()
    {
        foreach (var dynamicKind in Enum.GetValues<DynamicKind>())
        {
            foreach (var game in AllGames)
            {
                for (short version = 0; version <= MaxDynamicVersionScan; version++)
                {
                    if (AssetSupport.Of(dynamicKind, game, version) != SupportState.Typed)
                        continue;

                    foreach (var platform in BothEndianPlatforms)
                        yield return [dynamicKind, game, version, platform];
                }
            }
        }
    }

    [Fact]
    public void CompletenessMetaTestCoversAllTypedAssetTypesAndDynamicKinds()
    {
        var typedAssetTypes = Enum.GetValues<AssetType>()
            .Where(at => AllGames.Any(g => AssetSupport.Of(at, g) == SupportState.Typed))
            .OrderBy(at => at.ToString(), StringComparer.Ordinal)
            .ToList();

        Assert.Equal(83, typedAssetTypes.Count);

        var missingAssetTypeBuilders = typedAssetTypes
            .Where(at => !EvilHopCodecParityFixtures.HasAssetTypeBuilder(at))
            .ToList();

        Assert.True(
            missingAssetTypeBuilders.Count == 0,
            "Missing synthetic fixture builders for EvilHop Typed AssetTypes: " +
            string.Join(", ", missingAssetTypeBuilders));

        var typedDynamicKinds = Enum.GetValues<DynamicKind>()
            .Where(dk => AllGames.Any(g =>
                Enumerable.Range(0, MaxDynamicVersionScan + 1)
                    .Any(v => AssetSupport.Of(dk, g, (short)v) == SupportState.Typed)))
            .OrderBy(dk => dk.ToString(), StringComparer.Ordinal)
            .ToList();

        Assert.Equal(124, typedDynamicKinds.Count);

        var missingDynamicBuilders = typedDynamicKinds
            .Where(dk => !EvilHopCodecParityFixtures.HasDynamicKindBuilder(dk))
            .ToList();

        Assert.True(
            missingDynamicBuilders.Count == 0,
            "Missing synthetic fixture builders for EvilHop Typed DynamicKinds: " +
            string.Join(", ", missingDynamicBuilders));

        // Verify no allowlist entry references a non-Typed codec.
        var typedAssetTypeSet = typedAssetTypes.ToHashSet();
        var orphanAssetAllowlist = EvilHopCodecParityAllowlist.AssetTypeDivergences
            .Where(d => !typedAssetTypeSet.Contains(d.AssetType))
            .ToList();
        Assert.Empty(orphanAssetAllowlist);

        var typedDynamicKindSet = typedDynamicKinds.ToHashSet();
        var orphanDynamicAllowlist = EvilHopCodecParityAllowlist.DynamicKindDivergences
            .Where(d => !typedDynamicKindSet.Contains(d.DynamicKind))
            .ToList();
        Assert.Empty(orphanDynamicAllowlist);

        // Verify all priority variable-length codecs carry non-empty payloads.
        AssertPriorityVariableLengthFixturesArePopulated();

        // Verify all typed DynamicKind fixtures carry populated non-default payloads.
        AssertTypedDynamicKindFixturesArePopulated(typedDynamicKinds);

        // Verify secondary concrete subclasses are registered (at least the 5 secondary CameraAsset subclasses).
        Assert.True(
            EvilHopCodecParityFixtures.RegisteredSecondarySubclasses.Count >= 5,
            $"Expected at least 5 secondary concrete subclasses, found {EvilHopCodecParityFixtures.RegisteredSecondarySubclasses.Count}.");
    }

    private static void AssertPriorityVariableLengthFixturesArePopulated()
    {
        var pars = Assert.IsType<ParticleSystemAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.ParticleSystem, GameVersion.BFBB, Platform.PlayStation2));
        Assert.NotEqual(0u, pars.ParentId.Value);
        Assert.NotEqual(0u, pars.TextureId.Value);
        Assert.NotEqual(ParticleSystemAsset.Behavior.None, pars.Flags);
        Assert.NotEmpty(pars.Physical.CommandData);

        var subtitles = Assert.IsType<SubtitlesAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.Subtitles, GameVersion.Incredibles, Platform.PlayStation2));
        Assert.NotEmpty(subtitles.Lines);

        var destructible = Assert.IsType<DestructibleAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.DestructibleAsset, GameVersion.Incredibles, Platform.PlayStation2));
        Assert.NotEmpty(destructible.States);
        Assert.Contains(destructible.States, s => s.AnimationIds.Count > 0);

        var camCurve = Assert.IsType<CameraCurveAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.CameraCurve, GameVersion.TSSM, Platform.PlayStation2));
        Assert.NotEmpty(camCurve.Beads);

        var splinePath = Assert.IsType<SplinePathAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.SplinePath, GameVersion.TSSM, Platform.PlayStation2));
        Assert.NotEmpty(splinePath.ForwardAssetIds);
        Assert.NotEmpty(splinePath.BackwardAssetIds);

        var collTable = Assert.IsType<CollisionTableAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.CollisionTable, GameVersion.BFBB, Platform.PlayStation2));
        Assert.NotEmpty(collTable.Entries);

        var lodTable = Assert.IsType<LODTableAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.LODTable, GameVersion.BFBB, Platform.PlayStation2));
        Assert.NotEmpty(lodTable.Entries);

        var pipeTable = Assert.IsType<PipeInfoTableAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.PipeInfoTable, GameVersion.BFBB, Platform.PlayStation2));
        Assert.NotEmpty(pipeTable.Entries);

        var shadowTable = Assert.IsType<SimpleShadowTableAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.SimpleShadowTable, GameVersion.BFBB, Platform.PlayStation2));
        Assert.NotEmpty(shadowTable.Entries);

        var pickupTable = Assert.IsType<PickupTableAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.PickupTable, GameVersion.BFBB, Platform.PlayStation2));
        Assert.NotEmpty(pickupTable.Entries);

        var script = Assert.IsType<ScriptAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.Script, GameVersion.BFBB, Platform.PlayStation2));
        Assert.NotEmpty(script.Events);

        var animTable = Assert.IsType<AnimationTableAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.AnimationTable, GameVersion.BFBB, Platform.PlayStation2));
        Assert.NotEmpty(animTable.Files);
        Assert.NotEmpty(animTable.States);

        var credits = Assert.IsType<CreditsAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.Credits, GameVersion.BFBB, Platform.PlayStation2));
        Assert.NotEmpty(credits.Sections);

        var progressScript = Assert.IsType<ProgressScriptAsset>(EvilHopCodecParityFixtures.CreateAsset(AssetType.ProgressScript, GameVersion.TSSM, Platform.PlayStation2));
        Assert.NotEmpty(progressScript.Events);
    }

    private static void AssertTypedDynamicKindFixturesArePopulated(IReadOnlyList<DynamicKind> typedDynamicKinds)
    {
        foreach (var dynamicKind in typedDynamicKinds)
        {
            var match = AllGames
                .SelectMany(g => Enumerable.Range(0, MaxDynamicVersionScan + 1)
                    .Where(v => AssetSupport.Of(dynamicKind, g, (short)v) == SupportState.Typed)
                    .Select(v => (Game: g, Version: (short)v)))
                .First();

            var fixture = EvilHopCodecParityFixtures.CreateDynamicAsset(dynamicKind, match.Game, match.Version, Platform.PlayStation2);
            var populatedBytes = CommitAndExtractBytes(fixture, match.Game, Platform.PlayStation2);

            // Build an uncustomized default instance of the exact same DynamicAsset subclass for comparison.
            var defaultInstance = (DynamicAsset)Activator.CreateInstance(fixture.GetType())!;
            defaultInstance.Physical.Version = match.Version;
            defaultInstance.Name = fixture.Name;
            defaultInstance.CalculateId();
            defaultInstance.IsEnabled = fixture.IsEnabled;
            defaultInstance.IsPersistent = fixture.IsPersistent;
            defaultInstance.VisibleDuringCutscenes = fixture.VisibleDuringCutscenes;
            defaultInstance.ReceivesShadows = fixture.ReceivesShadows;
            foreach (var link in fixture.Links)
                defaultInstance.Links.Add(link);
            var defaultBytes = CommitAndExtractBytes(defaultInstance, match.Game, Platform.PlayStation2);

            Assert.False(
                populatedBytes.AsSpan().SequenceEqual(defaultBytes),
                $"DynamicKind.{dynamicKind} fixture serialized identically to a default uncustomized instance.");

            if (fixture is RingControlDynamicAsset ringControl)
            {
                Assert.NotEmpty(ringControl.Rings);
                Assert.False(ringControl.Physical.Sounds.IsDefaultOrEmpty);
            }
            else if (fixture is TaskBoxDynamicAsset taskBox)
            {
                Assert.False(taskBox.Stages.IsDefaultOrEmpty);
                Assert.Contains(taskBox.Stages, id => id.Value != 0u);
            }
        }
    }

    [Theory]
    [MemberData(nameof(TypedAssetTypeMatrix))]
    public void AssetTypeBidirectionalParityMatchesEvilHop(AssetType assetType, GameVersion game, Platform platform)
    {
        var divergence = EvilHopCodecParityAllowlist.FindMatch(assetType, game, platform);
        var fixture = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);

        RunBidirectionalParityCheck(
            codecLabel: $"AssetType.{assetType}",
            fixture: fixture,
            assetType: assetType,
            dynamicKind: null,
            game: game,
            platform: platform,
            divergenceCategory: divergence?.Category,
            divergenceReason: divergence?.Reason);
    }

    [Theory]
    [MemberData(nameof(TypedDynamicKindMatrix))]
    public void DynamicKindBidirectionalParityMatchesEvilHop(DynamicKind dynamicKind, GameVersion game, short version, Platform platform)
    {
        var divergence = EvilHopCodecParityAllowlist.FindMatch(dynamicKind, game, version, platform);
        var fixture = EvilHopCodecParityFixtures.CreateDynamicAsset(dynamicKind, game, version, platform);

        RunBidirectionalParityCheck(
            codecLabel: $"DynamicKind.{dynamicKind}(v{version})",
            fixture: fixture,
            assetType: AssetType.Dynamic,
            dynamicKind: dynamicKind,
            game: game,
            platform: platform,
            divergenceCategory: divergence?.Category,
            divergenceReason: divergence?.Reason);
    }

    public static IEnumerable<object[]> SecondaryAssetSubclassMatrix()
    {
        foreach (var (assetType, variantName) in EvilHopCodecParityFixtures.RegisteredSecondarySubclasses)
        {
            foreach (var game in AllGames)
            {
                if (AssetSupport.Of(assetType, game) != SupportState.Typed)
                    continue;

                foreach (var platform in BothEndianPlatforms)
                    yield return [assetType, variantName, game, platform];
            }
        }
    }

    [Theory]
    [MemberData(nameof(SecondaryAssetSubclassMatrix))]
    public void AllSecondaryAssetSubclassesMatchEvilHopBidirectionally(
        AssetType assetType,
        string variantName,
        GameVersion game,
        Platform platform)
    {
        var divergence = EvilHopCodecParityAllowlist.FindMatch(assetType, game, platform);
        var fixture = EvilHopCodecParityFixtures.CreateAssetVariant(assetType, variantName, game, platform);

        RunBidirectionalParityCheck(
            codecLabel: $"AssetType.{assetType}({variantName})",
            fixture: fixture,
            assetType: assetType,
            dynamicKind: null,
            game: game,
            platform: platform,
            divergenceCategory: divergence?.Category,
            divergenceReason: divergence?.Reason);
    }

    [Fact]
    public void MutationInSerializedBytesFailsWithCodecGamePlatformAndByteOffset()
    {
        var game = GameVersion.BFBB;
        var platform = Platform.GameCube;
        var fixture = EvilHopCodecParityFixtures.CreateAsset(AssetType.Counter, game, platform);

        byte[] committedBytes = CommitAndExtractBytes(fixture, game, platform);
        byte[] mutated = committedBytes.ToArray();
        const int mutatedOffset = 5;
        mutated[mutatedOffset] ^= 0xFF;

        string? diff = CompareBytes("AssetType.Counter", game, platform, committedBytes, mutated);
        Assert.NotNull(diff);
        Assert.Contains("AssetType.Counter", diff);
        Assert.Contains(game.ToString(), diff);
        Assert.Contains(platform.ToString(), diff);
        Assert.Contains($"offset {mutatedOffset} (0x{mutatedOffset:X})", diff);
    }

    [Fact]
    public void ConvertRecordToAssetPreservesTssmGameVersion()
    {
        var game = GameVersion.TSSM;
        var platform = Platform.GameCube;
        var legacySource = new IndustrialPark.Assets.DynaEnemyIN2Rat("TSSM_RAT", SharpDX.Vector3.Zero);
        legacySource.SetGame(game);
        byte[] rawBytes = legacySource.Serialize(platform.Endianness());
        AssetRecord record = CreateAssetRecordForIndustrialPark(
            legacySource.assetName,
            legacySource.assetID,
            AssetType.Dynamic,
            DynamicKind.Unknown3,
            rawBytes,
            game,
            platform);

        IndustrialPark.Assets.Asset asset = AssetService.ConvertRecordToAsset(record, testBuild: true, out var error);

        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Equal(GameVersion.TSSM, asset.game);
    }

    private static void RunBidirectionalParityCheck(
        string codecLabel,
        EvilAsset fixture,
        AssetType assetType,
        DynamicKind? dynamicKind,
        GameVersion game,
        Platform platform,
        ParityDivergenceCategory? divergenceCategory,
        string? divergenceReason)
    {
        if (divergenceCategory == ParityDivergenceCategory.KnownEvilHopSerializationLimitation)
        {
            // EvilHop v0.9.0 partial serialization (e.g., CutsceneAsset) cannot be committed cleanly from a synthetic fixture.
            Assert.False(string.IsNullOrWhiteSpace(divergenceReason));
            return;
        }

        // 1. Commit fixture via EvilHop.Archive.OpenAssets() and read committed bytes via ReadAssets().
        byte[] evilHopBytes = CommitAndExtractBytes(fixture, game, platform);
        AssetRecord record = CreateAssetRecordForIndustrialPark(fixture.Name, fixture.Id.Value, assetType, dynamicKind, evilHopBytes, game, platform);

        if (divergenceCategory.HasValue)
        {
            // Verify allowlisted divergence still reproduces (without triggering DEBUG build_test_out writes).
            VerifyAllowlistedDivergenceStillReproduces(codecLabel, game, platform, record, evilHopBytes, divergenceCategory.Value, divergenceReason!);
            return;
        }

        // 2. For types whose unreachable legacy decoders were removed (EvilHop-only),
        //    verify legacy AssetService falls back to generic and EvilHop AssetHost round-trips losslessly.
        bool isRemovedLegacy = dynamicKind.HasValue
            ? RemovedLegacyDynamicKinds.Contains(dynamicKind.Value)
            : RemovedLegacyAssetTypes.Contains(assetType) ||
              (assetType == AssetType.Animation && game >= GameVersion.ROTU);

        byte[] ipBytes;
        if (isRemovedLegacy)
        {
            IndustrialPark.Assets.Asset fallbackAsset = AssetService.ConvertRecordToAsset(record, testBuild: false, out _);
            Assert.True(
                fallbackAsset is AssetGeneric or DynaGeneric,
                $"{codecLabel} [{game}/{platform}] expected removed legacy codec to fall back to AssetGeneric/DynaGeneric, got {fallbackAsset.GetType().Name}.");

            var host = AssetHost.FromRecord(record, preferEvilHop: true);
            Assert.True(host.IsEvilHopBacked, $"{codecLabel} [{game}/{platform}] should be EvilHop-backed.");
            Assert.Null(host.LoadDiagnostic);
            var hostRecord = host.ToAssetRecord(game, platform);
            ipBytes = hostRecord.Data;

            var secondHost = AssetHost.FromRecord(hostRecord, preferEvilHop: true);
            Assert.True(secondHost.IsEvilHopBacked, $"{codecLabel} [{game}/{platform}] second round-trip should be EvilHop-backed.");
            Assert.Null(secondHost.LoadDiagnostic);
            byte[] secondBytes = secondHost.ToAssetRecord(game, platform).Data;
            string? hostDiff = CompareBytes(codecLabel, game, platform, ipBytes, secondBytes);
            Assert.True(hostDiff == null, hostDiff);
        }
        else
        {
            // Load bytes through IndustrialPark AssetService.ConvertRecordToAsset(..., testBuild: true, out var error).
            IndustrialPark.Assets.Asset ipAsset = AssetService.ConvertRecordToAsset(record, testBuild: true, out var error);

            if (error.reason == ErrorReason.CannotBuild)
            {
                var diagnosticAsset = AssetService.ConvertRecordToAsset(record, testBuild: false, out _);
                byte[] diagnosticBytes = diagnosticAsset.Serialize(platform.Endianness());
                string? diagnosticDiff = CompareBytes(codecLabel, game, platform, evilHopBytes, diagnosticBytes);
                Assert.Fail(
                    $"{codecLabel} [{game}/{platform}] failed AssetService.ConvertRecordToAsset(testBuild: true): reason=CannotBuild. " +
                    (diagnosticDiff ?? "Serialized bytes matched when testBuild=false."));
            }

            Assert.True(
                error.reason == ErrorReason.NoError,
                $"{codecLabel} [{game}/{platform}] failed AssetService.ConvertRecordToAsset(testBuild: true): " +
                $"reason={error.reason}, exception={error.exception ?? "<none>"}");

            Assert.False(
                ipAsset is AssetGeneric or DynaGeneric,
                $"{codecLabel} [{game}/{platform}] fell back to {ipAsset.GetType().Name} instead of a typed IndustrialPark codec.");

            // 3. Re-serialize with IndustrialPark Asset.Serialize(endianness) and verify exact byte parity.
            ipBytes = ipAsset.Serialize(platform.Endianness());
            string? byteDiff = CompareBytes(codecLabel, game, platform, evilHopBytes, ipBytes);
            Assert.True(byteDiff == null, byteDiff);
        }

        // 4. Re-read IndustrialPark's serialized bytes through EvilHop.Archive.ReadAssets() with zero diagnostics.
        byte[] containerBytes = BuildSingleAssetArchiveBytes(fixture.Name, fixture.Id.Value, assetType, dynamicKind, ipBytes, game, platform);
        using var readStream = new MemoryStream(containerBytes);
        var reloadedArchive = EvilArchive.Load(readStream, Serializer.Create(game, platform));
        var reloadedView = reloadedArchive.ReadAssets();

        Assert.True(
            reloadedView.Diagnostics.Count == 0,
            $"{codecLabel} [{game}/{platform}] EvilHop.ReadAssets() reported diagnostics on IndustrialPark bytes: " +
            string.Join(" | ", reloadedView.Diagnostics.Select(d => d.ToString())));

        var reloadedAsset = Assert.Single(reloadedView.Layers.SelectMany(l => l.Assets), a => a.Id == fixture.Id);
        Assert.Equal(SupportState.Typed, reloadedAsset.Support);

        byte[] rereadBytes = reloadedView.GetBytes(reloadedAsset).ToArray();
        string? rereadDiff = CompareBytes($"{codecLabel} (EvilHop.ReadAssets)", game, platform, ipBytes, rereadBytes);
        Assert.True(rereadDiff == null, rereadDiff);
    }

    private static void VerifyAllowlistedDivergenceStillReproduces(
        string codecLabel,
        GameVersion game,
        Platform platform,
        AssetRecord record,
        byte[] evilHopBytes,
        ParityDivergenceCategory category,
        string reason)
    {
        if (category == ParityDivergenceCategory.KnownEvilHopSerializationLimitation)
        {
            // EvilHop v0.9.0 partial serialization (e.g., CutsceneAsset) cannot round-trip through AssetCSN.
            return;
        }

        IndustrialPark.Assets.Asset ipAsset = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);

        if (category == ParityDivergenceCategory.UnimplementedInIndustrialPark)
        {
            Assert.True(
                error.reason == ErrorReason.NotImplemented || ipAsset is AssetGeneric or DynaGeneric,
                $"{codecLabel} [{game}/{platform}] is allowlisted as UnimplementedInIndustrialPark ({reason}) but now parsed as {ipAsset.GetType().Name} with error={error.reason}. Remove it from EvilHopCodecParityAllowlist.");
            return;
        }

        if (error.reason != ErrorReason.NoError)
            return;

        byte[] ipBytes = ipAsset.Serialize(platform.Endianness());
        string? diff = CompareBytes(codecLabel, game, platform, evilHopBytes, ipBytes);
        Assert.True(
            diff != null,
            $"{codecLabel} [{game}/{platform}] is allowlisted as {category} ({reason}), but now matches EvilHop byte-for-byte! Remove this entry from EvilHopCodecParityAllowlist.");
    }

    private static byte[] CommitAndExtractBytes(EvilAsset fixture, GameVersion game, Platform platform)
    {
        var evilArchive = CreateEmptyEvilHopArchive(game, platform);

        using (var session = evilArchive.OpenAssets())
        {
            var layer = session.CreateLayer(LayerType.Default);
            layer.Add(fixture);
            session.Commit();
        }

        var view = evilArchive.ReadAssets();
        Assert.True(
            view.Diagnostics.Count == 0,
            $"EvilHop.ReadAssets() reported diagnostics immediately after Commit for {fixture.Name} [{game}/{platform}]: " +
            string.Join(" | ", view.Diagnostics.Select(d => d.ToString())));

        var committed = Assert.Single(view.Layers.SelectMany(l => l.Assets), a => a.Id == fixture.Id);
        return view.GetBytes(committed).ToArray();
    }

    private static EvilArchive CreateEmptyEvilHopArchive(GameVersion game, Platform platform)
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "parity");
        var container = new ArchiveContainer(game, platform, package, [], [], hipb: new ArchiveHipbMetadata());
        byte[] emptyBytes = adapter.SaveToBytes(container, includeHipb: false);

        using var ms = new MemoryStream(emptyBytes);
        return EvilArchive.Load(ms, Serializer.Create(game, platform));
    }

    private static byte[] BuildSingleAssetArchiveBytes(
        string assetName,
        uint assetId,
        AssetType assetType,
        DynamicKind? dynamicKind,
        byte[] payload,
        GameVersion game,
        Platform platform)
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "parity");

        var record = CreateAssetRecordForIndustrialPark(assetName, assetId, assetType, dynamicKind, payload, game, platform);
        var assets = new List<AssetRecord> { record };
        var layers = new List<ArchiveLayerEntry>
        {
            new()
            {
                Type = LayerType.Default,
                AssetIds = [record.AssetID],
                DebugValue = -1
            }
        };

        var container = new ArchiveContainer(game, platform, package, assets, layers, hipb: new ArchiveHipbMetadata());
        return adapter.SaveToBytes(container, includeHipb: false);
    }

    private static AssetRecord CreateAssetRecordForIndustrialPark(
        string assetName,
        uint assetId,
        AssetType assetType,
        DynamicKind? dynamicKind,
        byte[] payload,
        GameVersion game,
        Platform platform)
    {
        var kind = dynamicKind.HasValue ? AssetKind.FromDynamic(dynamicKind.Value) : (AssetKind)assetType;
        var flags = AssetService.AssetFlagsFromAssetType(kind);

        return new AssetRecord
        {
            AssetID = assetId,
            AssetKind = kind,
            Flags = flags,
            AssetName = assetName,
            AssetFileName = "",
            Checksum = 0,
            Data = payload,
            Game = game,
            Platform = platform,
            Alignment = 0,
            FileOffset = 0,
            FileSize = payload.Length,
            PlusValue = 0
        };
    }

    internal static string? CompareBytes(
        string codecLabel,
        GameVersion game,
        Platform platform,
        byte[] expected,
        byte[] actual)
    {
        int minLen = Math.Min(expected.Length, actual.Length);
        int firstDiff = -1;
        for (int i = 0; i < minLen; i++)
        {
            if (expected[i] != actual[i])
            {
                firstDiff = i;
                break;
            }
        }

        if (firstDiff == -1 && expected.Length == actual.Length)
            return null;

        if (firstDiff == -1)
            firstDiff = minLen;

        var sb = new StringBuilder();
        sb.Append($"{codecLabel} [{game}/{platform}] byte parity mismatch: ");
        sb.Append($"expected length {expected.Length}, actual length {actual.Length}; ");
        sb.Append($"first differing byte at offset {firstDiff} (0x{firstDiff:X})");

        if (firstDiff < expected.Length && firstDiff < actual.Length)
            sb.Append($" (expected 0x{expected[firstDiff]:X2}, actual 0x{actual[firstDiff]:X2})");

        int sliceStart = Math.Max(0, firstDiff - 8);
        int expectedSliceLen = Math.Min(24, Math.Max(0, expected.Length - sliceStart));
        int actualSliceLen = Math.Min(24, Math.Max(0, actual.Length - sliceStart));

        sb.AppendLine();
        sb.Append("  Expected @0x").Append(sliceStart.ToString("X")).Append(": ")
          .AppendLine(BitConverter.ToString(expected, sliceStart, expectedSliceLen));
        sb.Append("  Actual   @0x").Append(sliceStart.ToString("X")).Append(": ")
          .Append(BitConverter.ToString(actual, sliceStart, actualSliceLen));

        return sb.ToString();
    }
}
