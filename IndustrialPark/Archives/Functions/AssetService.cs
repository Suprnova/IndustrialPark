using HipHopFile;
using IndustrialPark.Assets;
using RenderWareFile;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace IndustrialPark.Archives;

public static class AssetService
{
    public static AssetRecord BuildAssetRecord(Asset asset, Platform platform)
    {
        var data = asset.Serialize(platform.Endianness());
        return new AssetRecord
        {
            AssetID = asset.assetID,
            AssetKind = asset.AssetKind,
            Flags = asset.flags,
            AssetName = asset.assetName,
            AssetFileName = asset.assetFileName,
            Checksum = asset.checksum,
            CustomAssetTypeCode = asset.assetType.IsKnownAssetType() ? null : asset.assetType.GetCode(),
            Data = data,
            Game = asset.game,
            Platform = platform,
            Alignment = asset.alignment,
            FileSize = data.Length
        };
    }

    public static Asset ConvertRecordToAsset(AssetRecord record, bool testBuild, out AssetError error) =>
        ConvertHeaderToAsset(ToAHDR(record), testBuild, out error, record.Game);

    internal static bool TryParseLegacyAssetTypeOrdinal(int raw, out AssetKind kind)
    {
        if (Enum.IsDefined(typeof(HipHopFile.AssetType), raw))
        {
            kind = Mappers.HipHopFileEnumMapper.KindFromHipHop((HipHopFile.AssetType)raw);
            return true;
        }

        kind = default;
        return false;
    }

    internal static Section_AHDR ToAHDR(AssetRecord record)
    {
        var data = record.Data ?? [];
        var hipType = Mappers.HipHopFileEnumMapper.ToHipHop(record.AssetKind, out string customCode);
        return new Section_AHDR(
            record.AssetID,
            hipType,
            Mappers.HipHopFileEnumMapper.ToHipHop(record.Flags),
            new Section_ADBG(record.Alignment, record.AssetName ?? "", record.AssetFileName ?? "", record.Checksum),
            data,
            Mappers.HipHopFileEnumMapper.ToHipHop(record.Game),
            Mappers.HipHopFileEnumMapper.ToHipHop(record.Platform))
        {
            fileOffset = record.FileOffset,
            fileSize = data.Length,
            plusValue = record.PlusValue,
            customAssetTypeCode = record.CustomAssetTypeCode ?? customCode
        };
    }

    internal static AssetRecord FromAHDR(Section_AHDR ahdr, GameVersion? gameOverride = null) =>
        new AssetRecord
        {
            AssetID = ahdr.assetID,
            AssetKind = Mappers.HipHopFileEnumMapper.KindFromAHDR(ahdr),
            Flags = Mappers.HipHopFileEnumMapper.FromHipHop(ahdr.flags),
            AssetName = ahdr.ADBG?.assetName ?? "",
            AssetFileName = ahdr.ADBG?.assetFileName ?? "",
            Checksum = ahdr.ADBG?.checksum ?? 0,
            CustomAssetTypeCode = ahdr.customAssetTypeCode,
            Data = ahdr.data ?? [],
            Game = gameOverride ?? Mappers.HipHopFileEnumMapper.FromHipHop(ahdr.Game)
                ?? throw new InvalidDataException($"Asset '{ahdr.ADBG?.assetName}' [{ahdr.assetID:X8}] has an unknown game."),
            Platform = Mappers.HipHopFileEnumMapper.FromHipHop(ahdr.Platform)
                ?? throw new InvalidDataException($"Asset '{ahdr.ADBG?.assetName}' [{ahdr.assetID:X8}] has an unknown platform."),
            Alignment = ahdr.ADBG?.alignment ?? 0,
            FileOffset = ahdr.fileOffset,
            FileSize = ahdr.data?.Length ?? ahdr.fileSize,
            PlusValue = ahdr.plusValue
        };

    public static Asset ConvertHeaderToAsset(Section_AHDR AHDR, bool testBuild, out AssetError error, GameVersion? gameOverride = null)
    {
        var assetKind = Mappers.HipHopFileEnumMapper.KindFromAHDR(AHDR);
        var resolvedGame = gameOverride ?? Mappers.HipHopFileEnumMapper.FromHipHop(AHDR.Game)
            ?? throw new InvalidDataException($"Asset '{AHDR.ADBG?.assetName}' [{AHDR.assetID:X8}] has an unknown game.");
        var platform = Mappers.HipHopFileEnumMapper.FromHipHop(AHDR.Platform)
            ?? throw new InvalidDataException($"Asset '{AHDR.ADBG?.assetName}' [{AHDR.assetID:X8}] has an unknown platform.");
        error = new AssetError() { reason = ErrorReason.NoError, assetType = assetKind, assetID = AHDR.assetID, assetName = AHDR.ADBG.assetName };

        Asset newAsset;
        try
        {
            newAsset = ConvertHeaderToAsset(AHDR, resolvedGame, ref error);
        }
        catch (Exception ex)
        {
            error.reason = ErrorReason.ParseException;
            error.exception = ex.Message;
            newAsset = new AssetGeneric(AHDR);
        }
        newAsset.SetGame(resolvedGame);

        if ((!assetKind.IsDynamic && !assetKind.AssetType.IsKnownAssetType()) ||
            (assetKind.IsDynamic && (!assetKind.DynamicKind.HasValue || !assetKind.DynamicKind.Value.IsKnownDynamicKind())))
            testBuild = false;

        // test if IP can build the same asset it read
        if (testBuild && !newAsset.SkipBuildTesting && error.reason == ErrorReason.NoError)
        {
            var endianness = platform.Endianness();
            var built = newAsset.Serialize(endianness);
            var isSndiV2 = newAsset is AssetSNDI_GCN_V2;
            if (!BuiltDataMatches(AHDR.data, built, isSndiV2))
            {
                error.reason = ErrorReason.CannotBuild;
                newAsset = new AssetGeneric(AHDR);
                newAsset.SetGame(resolvedGame);
#if DEBUG
                string folder = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "build_test_out");
                if (!Directory.Exists(folder))
                    Directory.CreateDirectory(folder);
                string assetName = $"[{AHDR.assetType}] {AHDR.ADBG.assetName}";
                File.WriteAllBytes(Path.Combine(folder, assetName + " correct"), AHDR.data);
                File.WriteAllBytes(Path.Combine(folder, assetName + " incorct"), built);
#endif
            }
        }

        if ((newAsset is AssetGeneric or AssetGenericBase or DynaGeneric) && error.reason == ErrorReason.NoError)
            error.reason = ErrorReason.NotImplemented;

        return newAsset;
    }

    private static bool BuiltDataMatches(byte[] existingData, byte[] builtData, bool isSndiV2)
    {
        // A previous error in SNDI building causes correct SNDI's to show up as an error.
        // This is caused by a wrong AssetID set in the first 4 bytes.
        // When serializing, the correct id will be written but testing fails with the existing data.
        // Happens with levels created before the fix commit (823f78662b1c4660c39d6dc6e8b8d71d9db8b033)
        // Skip asset id and test remaining data.
        if (isSndiV2)
            return Enumerable.SequenceEqual(existingData.Skip(4), builtData.Skip(4));
        return Enumerable.SequenceEqual(existingData, builtData);
    }

    private static Asset ConvertHeaderToAsset(Section_AHDR AHDR, GameVersion game, ref AssetError error)
    {
        var assetKind = Mappers.HipHopFileEnumMapper.KindFromAHDR(AHDR);
        var assetType = assetKind.AssetType;
        var platform = Mappers.HipHopFileEnumMapper.FromHipHop(AHDR.Platform)
            ?? throw new InvalidDataException($"Asset '{AHDR.ADBG?.assetName}' [{AHDR.assetID:X8}] has an unknown platform.");

        if (AHDR.data.Length == 0)
        {
            if (platform == Platform.GameCube && game >= GameVersion.Incredibles && (assetType is AssetType.Sound or AssetType.StreamingSound))
                return new AssetSound(AHDR);

            error.reason = ErrorReason.NoData;
            return new AssetGeneric(AHDR);
        }

        // intention is to, eventually, be able to read asset data directly from the hip stream, avoiding copy of the data into a byte array
        // will require inspecting asset readers and serializers to make uses of BaseStream.Position and BaseStream.Length agnostic to this
        using var reader = new EndianBinaryReader(AHDR.data, platform);

        if (AHDR.IsDyna)
            return ConvertHeaderToDYNA(AHDR, reader);

        if (assetKind.IsJspInfo)
            return new AssetJSP_INFO(AHDR, reader);

        if (!assetType.IsKnownAssetType())
            return new AssetGeneric(AHDR);

        return assetType switch
        {
            AssetType.Animation when game == GameVersion.N100F && AHDR.ADBG.assetName.EndsWith("mp") => new AssetGeneric(AHDR),
            AssetType.Animation when game >= GameVersion.ROTU => new AssetANIM_V2(AHDR, reader),
            AssetType.Animation => new AssetANIM_V1(AHDR, reader),
            AssetType.BSP or AssetType.JSP => new AssetJSP(AHDR),
            AssetType.Model => new AssetMODL(AHDR),
            AssetType.Texture or AssetType.StreamingTexture => new AssetRWTX(AHDR, reader),
            AssetType.SoundInfo when platform == Platform.GameCube && game < GameVersion.Incredibles => new AssetSNDI_GCN_V1(AHDR, reader),
            AssetType.SoundInfo when platform == Platform.GameCube => new AssetSNDI_GCN_V2(AHDR, reader),
            AssetType.SoundInfo when platform == Platform.Xbox => new AssetSNDI_XBOX(AHDR, reader),
            AssetType.SoundInfo when platform == Platform.PlayStation2 => new AssetSNDI_PS2(AHDR, reader),
            AssetType.Spline => new AssetSPLN(AHDR, reader),
            AssetType.SplinePath => new AssetSPLP(AHDR, reader),
            AssetType.Wireframe => new AssetWIRE(AHDR, reader),
            AssetType.AnimationList => new AssetALST(AHDR, reader),
            AssetType.AnimationTable => new AssetATBL(AHDR, reader),
            AssetType.AttackTable => new AssetATKT(AHDR, reader),
            AssetType.Boulder => new AssetBOUL(AHDR, reader),
            AssetType.Button => new AssetBUTN(AHDR, reader),
            AssetType.Camera => new AssetCAM(AHDR, reader),
            AssetType.CameraCurve => new AssetCCRV(AHDR, reader),
            AssetType.Counter => new AssetCNTR(AHDR, reader),
            AssetType.CollisionTable => new AssetCOLL(AHDR, reader),
            AssetType.Conditional => new AssetCOND(AHDR, reader),
            AssetType.Credits => new AssetCRDT(AHDR, reader),
            AssetType.Cutscene => new AssetCSN(AHDR, reader),
            AssetType.CutsceneTable => new AssetCTOC(AHDR, reader),
            AssetType.CutsceneManager => new AssetCSNM(AHDR, reader),
            AssetType.DestructibleAsset => new AssetDEST(AHDR, reader),
            AssetType.Dispatcher => new AssetDPAT(AHDR, reader),
            AssetType.DiscoFloor => new AssetDSCO(AHDR, reader),
            AssetType.DestructibleObject => new AssetDSTR(AHDR, reader),
            AssetType.DashTrack => new AssetDTRK(AHDR, reader),
            AssetType.Duplicator => new AssetDUPC(AHDR, reader),
            AssetType.ElectricArcGenerator => new AssetEGEN(AHDR, reader),
            AssetType.Environment => new AssetENV(AHDR, reader),
            AssetType.Fly => new AssetFLY(AHDR, reader),
            AssetType.Fog => new AssetFOG(AHDR, reader),
            AssetType.Group => new AssetGRUP(AHDR, reader),
            AssetType.GrassMesh => new AssetGRSM(AHDR, reader),
            AssetType.Gust => new AssetGUST(AHDR, reader),
            AssetType.Hangable => new AssetHANG(AHDR, reader),
            AssetType.JawDataTable => new AssetJAW(AHDR, reader),
            AssetType.Light => new AssetLITE(AHDR, reader),
            AssetType.LightKit => new AssetLKIT(AHDR, reader),
            AssetType.LobMaster => new AssetLOBM(AHDR, reader),
            AssetType.LODTable => new AssetLODT(AHDR, reader),
            AssetType.SurfaceMapper => new AssetMAPR(AHDR, reader),
            AssetType.ModelInfo => new AssetMINF(AHDR, reader),
            AssetType.Marker => new AssetMRKR(AHDR, reader),
            AssetType.MovePoint => new AssetMVPT(AHDR, reader),
            AssetType.NPC => new AssetNPC(AHDR, reader),
            AssetType.OneLiner => new AssetONEL(AHDR, reader),
            AssetType.ParticleEmitter => new AssetPARE(AHDR, reader),
            AssetType.ParticleEmitterProperty => new AssetPARP(AHDR, reader),
            AssetType.ParticleSystem => new AssetPARS(AHDR, reader, game),
            AssetType.Pendulum => new AssetPEND(AHDR, reader),
            AssetType.ProgressScript => new AssetPGRS(AHDR, reader),
            AssetType.PickupTable => new AssetPICK(AHDR, reader),
            AssetType.PipeInfoTable => new AssetPIPT(AHDR, reader),
            AssetType.Pickup => new AssetPKUP(AHDR, reader),
            AssetType.Platform => new AssetPLAT(AHDR, reader),
            AssetType.Player => new AssetPLYR(AHDR, reader),
            AssetType.Portal => new AssetPORT(AHDR, reader),
            AssetType.Projectile => new AssetPRJT(AHDR, reader),
            AssetType.ReactiveAnimation => new AssetRANM(AHDR, reader),
            AssetType.Script => new AssetSCRP(AHDR, reader),
            AssetType.SoundEffect => new AssetSDFX(AHDR, reader),
            AssetType.SoundFX => new AssetSFX(AHDR, reader),
            AssetType.SoundGroup => new AssetSGRP(AHDR, reader),
            EvilHopExtensions.AssetTypeTrack or AssetType.SimpleObject => new AssetSIMP(AHDR, reader),
            AssetType.SimpleShadowTable => new AssetSHDW(AHDR, reader),
            AssetType.Shrapnel => new AssetSHRP(AHDR, reader),
            AssetType.Surface => new AssetSURF(AHDR, reader),
            AssetType.Text => new AssetTEXT(AHDR, reader),
            AssetType.Trigger => new AssetTRIG(AHDR, reader),
            AssetType.Timer => new AssetTIMR(AHDR, reader),
            AssetType.ThrowableTable => new AssetTRWT(AHDR, reader),
            AssetType.PickupTypes => new AssetTPIK(AHDR, reader),
            AssetType.UI => new AssetUI(AHDR, reader),
            AssetType.UIFont => new AssetUIFT(AHDR, reader),
            AssetType.UIMotion => new AssetUIM(AHDR, reader),
            AssetType.Villain => new AssetVIL(AHDR, reader),
            AssetType.VillainProperties => new AssetVILP(AHDR, reader),
            AssetType.Volume => new AssetVOLU(AHDR, reader),
            AssetType.ZipLine => new AssetZLIN(AHDR, reader),

            AssetType.NavigationMesh => new AssetNGMS(AHDR, reader),
            AssetType.NPCSettings => new AssetNPCS(AHDR, reader),
            AssetType.Subtitles => new AssetSUBT(AHDR, reader),

            AssetType.Sound or AssetType.StreamingSound => new AssetSound(AHDR),
            AssetType.SlideProperty or AssetType.SceneSettings => new AssetGenericBase(AHDR, reader),
            AssetType.BinkVideo or AssetType.CutsceneStreamingSound or AssetType.MorphTarget or AssetType.RawImage or EvilHopExtensions.AssetTypeUIFN or AssetType.SoundInfo => new AssetGeneric(AHDR),
            _ => new AssetGeneric(AHDR),
        };
    }

    private static AssetDYNA ConvertHeaderToDYNA(Section_AHDR AHDR, EndianBinaryReader reader)
    {
        reader.BaseStream.Position += 8;
        DynamicKind type = (DynamicKind)reader.ReadUInt32();
        reader.BaseStream.Position -= 12;

        return type switch
        {
            DynamicKind.AudioConversation => new DynaAudioConversation(AHDR, reader),
            DynamicKind.Checkpoint => new DynaCheckpoint(AHDR, reader),
            DynamicKind.CameraPreset => new DynaCameraPreset(AHDR, reader),
            DynamicKind.EnemySBBucketOTron => new DynaEnemyBucketOTron(AHDR, reader),
            DynamicKind.EnemySBCastNCrew => new DynaEnemyCastNCrew(AHDR, reader),
            DynamicKind.EnemySBCritter => new DynaEnemyCritter(AHDR, reader),
            DynamicKind.EnemySBDennis => new DynaEnemyDennis(AHDR, reader),
            DynamicKind.EnemySBFrogFish => new DynaEnemyFrogFish(AHDR, reader),
            DynamicKind.EnemySBMindy => new DynaEnemyMindy(AHDR, reader),
            DynamicKind.EnemySBNeptune => new DynaEnemyNeptune(AHDR, reader),
            DynamicKind.EnemySBStandard => new DynaEnemyStandard(AHDR, reader),
            DynamicKind.EnemySBSupplyCrate => new DynaEnemySupplyCrate(AHDR, reader),
            DynamicKind.EnemySBTurret => new DynaEnemyTurret(AHDR, reader),
            DynamicKind.IncrediblesIcon => new DynaIncrediblesIcon(AHDR, reader),
            DynamicKind.JSPExtraData => new DynaJSPExtraData(AHDR, reader),
            DynamicKind.Unknown1 => new DynaSceneProperties(AHDR, reader),
            DynamicKind.EffectFlamethrower => new DynaEffectFlamethrower(AHDR, reader),
            DynamicKind.EffectLensFlareElement => new DynaEffectLensFlare(AHDR, reader),
            DynamicKind.EffectLensFlareSource => new DynaEffectLensFlareSource(AHDR, reader),
            DynamicKind.EffectLightning => new DynaEffectLightning(AHDR, reader),
            DynamicKind.EffectRumble => new DynaEffectRumble(AHDR, reader),
            DynamicKind.EffectRumbleSphericalEmitter => new DynaEffectRumbleSphere(AHDR, reader),
            DynamicKind.EffectScreenFade => new DynaEffectScreenFade(AHDR, reader),
            DynamicKind.EffectSplash => new DynaEffectSplash(AHDR, reader),
            DynamicKind.EffectGrass => new DynaEffectGrass(AHDR, reader),
            DynamicKind.EffectSmokeEmitter => new DynaEffectSmokeEmitter(AHDR, reader),
            DynamicKind.EffectSparkEmitter => new DynaEffectSparkEmitter(AHDR, reader),
            DynamicKind.EffectSpotlight => new DynaEffectSpotlight(AHDR, reader),
            DynamicKind.EffectUberLaser => new DynaEffectUberLaser(AHDR, reader),
            DynamicKind.EffectWaterBody => new DynaEffectWaterBody(AHDR, reader),
            DynamicKind.EffectParticleGenerator => new DynaEffectParticleGenerator(AHDR, reader),
            DynamicKind.BoulderGenerator => new DynaGObjectBoulderGen(AHDR, reader),
            DynamicKind.BusStop => new DynaGObjectBusStop(AHDR, reader),
            DynamicKind.CameraTweak => new DynaGObjectCamTweak(AHDR, reader),
            DynamicKind.Flythrough => new DynaGObjectFlythrough(AHDR, reader),
            DynamicKind.Grapple => new DynaGObjectGrapple(AHDR, reader),
            DynamicKind.Hangable => new DynaGObjectHangable(AHDR, reader),
            DynamicKind.INPickup => new DynaGObjectInPickup(AHDR, reader),
            DynamicKind.NPCSettings => new DynaGObjectNPCSettings(AHDR, reader),
            DynamicKind.RaceTimer => new DynaGObjectRaceTimer(AHDR, reader),
            DynamicKind.Ring => new DynaGObjectRing(AHDR, reader),
            DynamicKind.RingControl => new DynaGObjectRingControl(AHDR, reader),
            DynamicKind.RubbleGenerator => new DynaGObjectRubbleGenerator(AHDR, reader),
            DynamicKind.Taxi => new DynaGObjectTaxi(AHDR, reader),
            DynamicKind.Teleport => new DynaGObjectTeleport(AHDR, reader),
            DynamicKind.Turret => new DynaGObjectTurret(AHDR, reader),
            DynamicKind.Vent => new DynaGObjectVent(AHDR, reader),
            DynamicKind.VentType => new DynaGObjectVentType(AHDR, reader),
            DynamicKind.BungeeDrop => new DynaGObjectBungeeDrop(AHDR, reader),
            DynamicKind.BungeeHook => new DynaGObjectBungeeHook(AHDR, reader),
            DynamicKind.CameraParamAsset => new DynaGObjectCameraParamAsset(AHDR, reader),
            DynamicKind.DashCameraSpline => new DynaGObjectDashCameraSpline(AHDR, reader),
            DynamicKind.FlameEmitter => new DynaGObjectFlameEmitter(AHDR, reader),
            DynamicKind.LaserBeam => new DynaGObjectLaserBeam(AHDR, reader),
            DynamicKind.TalkBox => new DynaGObjectTalkBox(AHDR, reader),
            DynamicKind.TaskBox => new DynaGObjectTaskBox(AHDR, reader),
            DynamicKind.TextBox => new DynaGObjectTextBox(AHDR, reader),
            DynamicKind.TrainCar => new DynaGObjectTrainCar(AHDR, reader),
            DynamicKind.TrainJunction => new DynaGObjectTrainJunction(AHDR, reader),
            DynamicKind.HUDImage => new DynaHudImage(AHDR, reader),
            DynamicKind.HUDMeterFont => new DynaHudMeterFont(AHDR, reader),
            DynamicKind.HUDMeterUnit => new DynaHudMeterUnit(AHDR, reader),
            DynamicKind.HUDModel => new DynaHudModel(AHDR, reader),
            DynamicKind.HUDText => new DynaHudText(AHDR, reader),
            DynamicKind.InteractionLaunch => new DynaInteractionLaunch(AHDR, reader),
            DynamicKind.InteractionLift => new DynaInteractionLift(AHDR, reader),
            DynamicKind.InteractionTurn => new DynaInteractionTurn(AHDR, reader),
            DynamicKind.LogicReference => new DynaLogicReference(AHDR, reader),
            DynamicKind.LogicFunctionGenerator => new DynaLogicFunctionGenerator(AHDR, reader),
            DynamicKind.NPCGroup => new DynaNPCGroup(AHDR, reader),
            DynamicKind.Pointer => new DynaPointer(AHDR, reader),
            DynamicKind.UIBox => new DynaUIBox(AHDR, reader),
            DynamicKind.UIController => new DynaUIController(AHDR, reader),
            DynamicKind.UIImage => new DynaUIImage(AHDR, reader),
            DynamicKind.UIModel => new DynaUIModel(AHDR, reader),
            DynamicKind.UIText => new DynaUIText(AHDR, reader),
            DynamicKind.UITextUserString => new DynaUITextUserString(AHDR, reader),
            DynamicKind.InterestPointer => new DynaInterestPointer(AHDR, reader),
            DynamicKind.CameraBinaryPOI => new DynaCameraBinary(AHDR, reader),
            DynamicKind.EffectLightEffectFlicker => new DynaEffectLightFlicker(AHDR, reader),
            DynamicKind.EffectLightEffectStrobe => new DynaEffectLightStrobe(AHDR, reader),
            DynamicKind.EffectScreenWarp => new DynaEffectScreenWarp(AHDR, reader),
            DynamicKind.EffectLight => new DynaEffectLight(AHDR, reader),
            DynamicKind.BulletMark => new DynaGObjectBulletMark(AHDR, reader),
            DynamicKind.BulletTime => new DynaGObjectBulletTime(AHDR, reader),
            DynamicKind.RbandCameraAsset => new DynaGObjectCameraRband(AHDR, reader),
            DynamicKind.NPCCoverPoint => new DynaNPCCoverpoint(AHDR, reader),
            DynamicKind.NPCNPCCustomAV => new DynaNPCCustomAV(AHDR, reader),
            DynamicKind.AnalogDeflection => new DynaAnalogDeflection(AHDR, reader),
            DynamicKind.AnalogDirection => new DynaAnalogDirection(AHDR, reader),
            DynamicKind.CameraTransitionTime => new DynaCameraTransitionTime(AHDR, reader),
            DynamicKind.CarryingCarryablePropertyGenericUseProperty => new DynaCarryablePropertyGeneric(AHDR, reader),
            DynamicKind.CarryingCarryablePropertyUsePropertyAttract => new DynaCarryablePropertyAttract(AHDR, reader),
            DynamicKind.CarryingCarryablePropertyUsePropertyRepel => new DynaCarryablePropertyRepel(AHDR, reader),
            DynamicKind.CarryingCarryablePropertyUsePropertySwipe => new DynaCarryablePropertySwipe(AHDR, reader),
            DynamicKind.ContextObjectPoleSwing => new DynaCObjectPoleSwing(AHDR, reader),
            DynamicKind.ContextObjectSpringboard => new DynaCObjectSpringBoard(AHDR, reader),
            DynamicKind.ContextObjectTightrope => new DynaCObjectTightrope(AHDR, reader),
            DynamicKind.EnemyNPCGate => new DynaNpcGate(AHDR, reader),
            DynamicKind.EnemyNPCWalls => new DynaNpcWalls(AHDR, reader),
            DynamicKind.EnemyRATSLeftArm => new DynaEnemyRATSLeftArm(AHDR, reader),
            DynamicKind.EnemyRATSRightArm => new DynaEnemyRATSRightArm(AHDR, reader),
            DynamicKind.EnemyRATSSwarmBug => new DynaEnemyRATSSwarmBug(AHDR, reader),
            DynamicKind.EnemyRATSSwarmOwl => new DynaEnemyRATSSwarmOwl(AHDR, reader),
            DynamicKind.EnemyRATSThief => new DynaEnemyRATSThief(AHDR, reader),
            DynamicKind.EnemyRATSWaiter => new DynaEnemyRATSWaiter(AHDR, reader),
            DynamicKind.HUDCompassObject => new DynaHudCompassObject(AHDR, reader),
            DynamicKind.HUDCompassSystem => new DynaHudCompassSystem(AHDR, reader),
            DynamicKind.LogicMission => new DynaLogicMission(AHDR, reader),
            DynamicKind.LogicTask => new DynaLogicTask(AHDR, reader),
            DynamicKind.PourWidget => new DynaPourWidget(AHDR, reader),
            DynamicKind.Twiddler => new DynaTwiddler(AHDR, reader),
            DynamicKind.EnemyIN2Bomber => new DynaEnemyIN2Bomber(AHDR, reader),
            DynamicKind.EnemyIN2BossUnderminerDrill => new DynaEnemyIN2BossUnderminerDrill(AHDR, reader),
            DynamicKind.EnemyIN2BossUnderminerUM => new DynaEnemyIN2BossUnderminerUM(AHDR, reader),
            DynamicKind.EnemyIN2Chicken => new DynaEnemyIN2Chicken(AHDR, reader),
            DynamicKind.EnemyIN2Driller => new DynaEnemyIN2Driller(AHDR, reader),
            DynamicKind.EnemyIN2Enforcer => new DynaEnemyIN2Enforcer(AHDR, reader),
            DynamicKind.EnemyIN2Humanoid => new DynaEnemyIN2Humanoid(AHDR, reader),
            DynamicKind.Unknown3 => new DynaEnemyIN2Rat(AHDR, reader),
            DynamicKind.EnemyIN2RobotTank => new DynaEnemyIN2RobotTank(AHDR, reader),
            DynamicKind.EnemyIN2Scientist => new DynaEnemyIN2Scientist(AHDR, reader),
            DynamicKind.EnemyIN2Shooter => new DynaEnemyIN2Shooter(AHDR, reader),

            DynamicKind.Unknown5 => new DynaEffectBossBrain(AHDR, reader),
            DynamicKind.FreezableObject => new DynaGObjectFreezableObject(AHDR, reader),
            DynamicKind.Unknown4 => new DynaInteractionIceBridge(AHDR, reader),
            DynamicKind.InteractionSwitchLever => new DynaInteractionSwitchLever(AHDR, reader),

            DynamicKind.EffectRumbleBoxEmitter or EvilHopExtensions.DynamicKindWaterHose or EvilHopExtensions.DynamicKindEnemySB or EvilHopExtensions.DynamicKindCameraTransitionPath or DynamicKind.CarryingCarryableObject or DynamicKind.Unknown2 => new DynaGeneric(AHDR, type, reader),
            _ when !type.IsKnownDynamicKind() => new DynaGeneric(AHDR, type, reader),
            _ => throw new Exception("Unknown DYNA type: " + type.ToString("X8")),
        };
    }

    public static void ReplaceReferencesOn(Asset asset, Dictionary<uint, uint> references)
    {
        foreach ((uint oldAssetId, uint newAssetId) in references)
            asset.ReplaceReferences(oldAssetId, newAssetId);
    }

    public static void ReplaceReferencesOn(AssetHost host, Dictionary<uint, uint> references)
    {
        ArgumentNullException.ThrowIfNull(host);
        foreach ((uint oldAssetId, uint newAssetId) in references)
            host.ReplaceReferences(oldAssetId, newAssetId);
    }

    public static string GetUniqueAssetName(string assetName, uint assetID, bool forceNumber, bool ignoreNumber, Func<uint, bool> exists)
    {
        int candidateNumber = 0;
        char separator = '_';

        string suffix = "";
        if (assetName.EndsWith(".rw3", StringComparison.InvariantCultureIgnoreCase))
        {
            suffix = ".rw3";
            assetName = assetName.Replace(".rw3", "", StringComparison.InvariantCultureIgnoreCase);
        }

        while (exists(assetID) || forceNumber)
        {
            if (candidateNumber > 10000)
            {
                candidateNumber = 0;
                ignoreNumber = false;
                assetName = "ASSET_01";
            }

            forceNumber = false;
            candidateNumber++;

            if (!ignoreNumber)
            {
                var match = System.Text.RegularExpressions.Regex.Match(assetName, @"(\D?)(\d+)$");
                int len = 2;

                if (match.Success)
                {
                    separator = match.Groups[1].Value.FirstOrDefault('_');
                    assetName = assetName[..match.Index];
                    len = match.Length - 1;
                }

                assetName += $"{separator}{candidateNumber.ToString($"D{len}")}";
            }

            assetID = BKDRHash.Calculate(assetName + suffix);
        }

        return assetName + suffix;
    }

    public static IEnumerable<(Asset asset, int layerIndex)> DuplicateAssets(
        IEnumerable<Asset> assets,
        Platform platform,
        Func<uint, int> getLayer,
        Func<uint, bool> exists,
        bool updateReferences)
    {
        var result = new List<(Asset asset, int layerIndex)>();
        Dictionary<uint, uint> references = new Dictionary<uint, uint>();

        foreach (var asset in assets)
        {
            AssetRecord record = BuildAssetRecord(asset, platform);

            var previousAssetID = record.AssetID;

            var assetName = GetUniqueAssetName(record.AssetName, record.AssetID, false, false, exists);
            if (assetName != record.AssetName || record.AssetID == 0 || string.IsNullOrEmpty(record.AssetName))
            {
                record = record with
                {
                    AssetID = BKDRHash.Calculate(assetName ?? ""),
                    AssetName = assetName
                };
            }

            if (previousAssetID != record.AssetID)
                references.Add(previousAssetID, record.AssetID);

            result.Add((ConvertRecordToAsset(record, false, out _), getLayer(previousAssetID)));
        }

        if (updateReferences)
            foreach (var (asset, _) in result)
                ReplaceReferencesOn(asset, references);

        return result;
    }

    public static IEnumerable<(AssetHost host, int layerIndex)> DuplicateAssetHosts(
        IEnumerable<AssetHost> hosts,
        Func<uint, int> getLayer,
        Func<uint, bool> exists,
        bool updateReferences)
    {
        var result = new List<(AssetHost host, int layerIndex)>();
        var references = new Dictionary<uint, uint>();

        foreach (var host in hosts)
        {
            AssetRecord record = host.ToAssetRecord();
            var previousAssetID = record.AssetID;

            var assetName = GetUniqueAssetName(record.AssetName, record.AssetID, false, false, exists);
            if (assetName != record.AssetName || record.AssetID == 0 || string.IsNullOrEmpty(record.AssetName))
            {
                record = record with
                {
                    AssetID = BKDRHash.Calculate(assetName ?? ""),
                    AssetName = assetName
                };
            }

            if (previousAssetID != record.AssetID)
                references.Add(previousAssetID, record.AssetID);

            var duplicatedHost = host.IsEvilHopBacked
                ? AssetHost.FromRecord(record, preferEvilHop: true, legacyFallback: r => ConvertRecordToAsset(r, false, out _))
                : AssetHost.FromLegacy(ConvertRecordToAsset(record, false, out _), host.Platform, record.Alignment);

            result.Add((duplicatedHost, getLayer(previousAssetID)));
        }

        if (updateReferences)
            foreach (var (host, _) in result)
                ReplaceReferencesOn(host, references);

        return result;
    }

    public delegate bool TryGetAsset(uint u, out Asset asset);

    public static IEnumerable<Asset> GetAssetsAndHierarchy(IEnumerable<Asset> assets, IArchiveWorkspaceHost workspace = null)
    {
        workspace ??= ArchiveHostDefaults.Current.Workspace;
        List<Asset> result = [.. assets];

        for (int i = 0; i < result.Count; i++)
        {
            var hierarchy = result[i].GetHierarchy();
            foreach (var u in hierarchy)
                if (u != 0 && !result.Any(a => a.assetID == u) && workspace.FindArchiveContainingAsset(u) is Archive archive && archive.TryGetAsset(u, out Asset targetAsset))
                    result.Add(targetAsset);
        }

        return result;
    }

    public static IEnumerable<AssetHost> GetAssetHostsAndHierarchy(IEnumerable<AssetHost> hosts, IArchiveWorkspaceHost workspace = null)
    {
        workspace ??= ArchiveHostDefaults.Current.Workspace;
        List<AssetHost> result = [.. hosts];

        for (int i = 0; i < result.Count; i++)
        {
            var hierarchy = result[i].GetHierarchy();
            foreach (var u in hierarchy)
                if (u != 0 && !result.Any(h => h.AssetID == u) && workspace.FindArchiveContainingAsset(u) is Archive archive && archive.TryGetHost(u, out AssetHost targetHost))
                    result.Add(targetHost);
        }

        return result;
    }

    public static List<AssetClipboard> AssetsToClipboard(
        IEnumerable<Asset> assets,
        Platform sessionPlatform,
        Func<uint, byte[], byte[]> getSoundData,
        IArchivePromptService promptService = null) =>
        AssetHostsToClipboard(
            assets.Select(asset => AssetHost.FromLegacy(asset, sessionPlatform, asset.alignment)),
            sessionPlatform,
            getSoundData,
            promptService);

    public static List<AssetClipboard> AssetHostsToClipboard(
        IEnumerable<AssetHost> hosts,
        Platform sessionPlatform,
        Func<uint, byte[], byte[]> getSoundData,
        IArchivePromptService promptService = null)
    {
        promptService ??= ArchiveHostDefaults.Current.Prompts;
        var result = new List<AssetClipboard>();
        foreach (AssetHost host in hosts)
        {
            var record = host.ToAssetRecord(host.Game, sessionPlatform);

            if (host.LegacyAsset is AssetSound)
                try
                {
                    var soundData = getSoundData(record.AssetID, record.Data);
                    record = record with { Data = soundData, FileSize = soundData?.Length ?? 0 };
                }
                catch (Exception e)
                {
                    promptService.ShowMessage(e.Message + " The asset will be copied as it is.");
                }

            result.Add(new AssetClipboard(record, host.LegacyAsset is AssetJSP_INFO jspInfo ? jspInfo.JSP_AssetIDs : null, GetRWVersion(record), host.Game));
        }
        return result;
    }

    public static List<Asset> ClipboardToAssets(
        Platform sessionPlatform,
        GameVersion sessionGame,
        bool updateRefs,
        bool replaceExisting,
        Func<uint, bool> exists,
        bool isTemplate,
        List<AssetClipboard> clipboard,
        IArchivePromptService promptService = null) =>
        ClipboardToAssetHosts(
            sessionPlatform,
            sessionGame,
            updateRefs,
            replaceExisting,
            exists,
            isTemplate,
            clipboard,
            promptService)
            .Where(host => host.LegacyAsset != null)
            .Select(host => host.LegacyAsset)
            .ToList();

    public static List<AssetHost> ClipboardToAssetHosts(
        Platform sessionPlatform,
        GameVersion sessionGame,
        bool updateRefs,
        bool replaceExisting,
        Func<uint, bool> exists,
        bool isTemplate,
        List<AssetClipboard> clipboard,
        IArchivePromptService promptService = null)
    {
        promptService ??= ArchiveHostDefaults.Current.Prompts;
        var result = new List<AssetHost>();

        Dictionary<uint, uint> referenceUpdate = new Dictionary<uint, uint>();
        RWVersion? targetVersion = null;
        bool rememberForAll = false;

        for (int i = 0; i < clipboard.Count; i++)
        {
            AssetRecord record = clipboard[i].AHDR.ToAssetRecord(sessionPlatform, sessionGame);

            if (IsRenderWareStream(record.AssetKind) && RwVersionUtility.IsVersionMismatch(sessionPlatform, sessionGame, record.AssetType, clipboard[i].rwVersion))
            {
                var updatedData = promptService.PromptChangeRenderWareVersion(record.AssetName, record.Data, ref targetVersion, ref rememberForAll);
                record = record with { Data = updatedData, FileSize = updatedData?.Length ?? 0 };
            }

            uint previousAssetID = record.AssetID;

            if (exists(record.AssetID))
            {
                if (isTemplate || !replaceExisting)
                {
                    string uniqueName = GetUniqueAssetName(record.AssetName, record.AssetID, false, false, exists);
                    uint newAssetId = new AssetID(uniqueName);
                    record = record with
                    {
                        AssetName = uniqueName,
                        AssetID = newAssetId
                    };

                    referenceUpdate.Add(previousAssetID, newAssetId);
                }
            }

            var host = Archive.CreateAssetHostForStorage(record, sessionGame, sessionPlatform, testBuild: false, out _);

            if (host.LegacyAsset is AssetJSP_INFO jspInfo)
                jspInfo.JSP_AssetIDs = clipboard[i].jspExtraInfo;

            result.Add(host);
        }

        foreach (var host in result)
        {
            if (updateRefs || isTemplate)
                ReplaceReferencesOn(host, referenceUpdate);
        }

        return result;
    }

    public static IEnumerable<string> GetUnconvertableAssets(IEnumerable<Asset> assets)
    {
        var result = new List<string>();
        foreach (var asset in assets)
        {
            if (asset.assetType == AssetType.SoundInfo ||
                asset is AssetSound ||
                asset is AssetGeneric ||
                asset is AssetGenericBase ||
                asset is DynaGeneric ||
                asset is AssetJSP ||
                asset is AssetJSP_INFO ||
                (asset is AssetMODL modl && modl.IsNativeData) ||
                asset is AssetRWTX)
                result.Add($"[{AssetTypeContainer.AssetTypeToString(asset.AssetKind)}] {asset.assetName}");
        }
        return result;
    }

    public static IEnumerable<string> GetUnconvertableAssetHosts(IEnumerable<AssetHost> hosts)
    {
        var result = new List<string>();
        if (hosts == null)
            return result;

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            if (host.LegacyAsset != null)
            {
                result.AddRange(GetUnconvertableAssets([host.LegacyAsset]));
                continue;
            }

            if (host.AssetType == AssetType.SoundInfo ||
                host.AssetType == AssetType.Sound ||
                host.AssetType == AssetType.StreamingSound ||
                host.AssetType == AssetType.JSP ||
                host.AssetType == AssetType.Texture ||
                host.AssetKind.IsJspInfo ||
                host.SupportState == EvilHop.Assets.SupportState.Untyped)
            {
                result.Add($"[{AssetTypeContainer.AssetTypeToString(host.AssetKind)}] {host.AssetName}");
            }
        }
        return result;
    }

    public static AssetFlags AssetFlagsFromAssetType(AssetKind assetKind)
    {
        if (assetKind.IsDynamic)
            return AssetFlags.SourceVirtual;
        if (assetKind.IsJspInfo)
            return AssetFlags.SourceVirtual | AssetFlags.ReadTransform;
        return assetKind.AssetType switch
        {
            AssetType.AnimationList or AssetType.Boulder or AssetType.Button or AssetType.Camera or AssetType.Counter or AssetType.CollisionTable or
            AssetType.Conditional or AssetType.CutsceneManager or AssetType.CutsceneTable or AssetType.Dispatcher or AssetType.DiscoFloor or
            AssetType.DestructibleObject or AssetType.ElectricArcGenerator or AssetType.Environment or AssetType.Fog or AssetType.Hangable or
            AssetType.Group or AssetType.JawDataTable or AssetType.LODTable or AssetType.SurfaceMapper or AssetType.ModelInfo or
            AssetType.Marker or AssetType.MovePoint or AssetType.ParticleEmitter or AssetType.ParticleEmitterProperty or AssetType.ParticleSystem or
            AssetType.Pendulum or AssetType.PickupTable or AssetType.PipeInfoTable or AssetType.Pickup or AssetType.Platform or AssetType.Player or
            AssetType.Portal or AssetType.SoundFX or AssetType.SimpleShadowTable or AssetType.Shrapnel or AssetType.SimpleObject or AssetType.SoundInfo or
            AssetType.Surface or AssetType.Text or AssetType.Timer or AssetType.Trigger or AssetType.UI or AssetType.UIFont or
            AssetType.Villain or AssetType.VillainProperties => AssetFlags.SourceVirtual,

            AssetType.Cutscene or AssetType.Fly or AssetType.RawImage => AssetFlags.SourceFile,

            AssetType.Animation or AssetType.Credits or AssetType.Sound or AssetType.StreamingSound => AssetFlags.SourceFile | AssetFlags.WriteTransform,

            AssetType.BSP or AssetType.Model => AssetFlags.SourceFile | AssetFlags.ReadTransform,

            AssetType.AnimationTable or AssetType.JSP or AssetType.Texture or AssetType.StreamingTexture => AssetFlags.SourceVirtual | AssetFlags.ReadTransform,

            AssetType.LightKit => AssetFlags.SourceFile | AssetFlags.ReadTransform | AssetFlags.WriteTransform,
            _ => AssetFlags.None,
        };
    }

    public static List<Asset> FindWhoTargets(uint assetID, IArchiveWorkspaceHost workspace = null) =>
        [.. (workspace ?? ArchiveHostDefaults.Current.Workspace).OpenArchives.SelectMany(a => a?.FindWhoTargets(assetID) ?? [])];

    public static List<AssetHost> FindWhoTargetsHosts(uint assetID, IArchiveWorkspaceHost workspace = null) =>
        [.. (workspace ?? ArchiveHostDefaults.Current.Workspace).OpenArchives.SelectMany(a => a?.FindWhoTargetsHosts(assetID) ?? [])];

    public static bool HasWhoTargets(uint assetID, IArchiveWorkspaceHost workspace = null) =>
        (workspace ?? ArchiveHostDefaults.Current.Workspace).OpenArchives.Any(a => a != null && a.HasWhoTargets(assetID));

    /// <summary>
    /// Returns boolean if <see cref="AssetKind"/> is a RenderWare binary
    /// </summary>
    /// <param name="kind"></param>
    /// <returns></returns>
    private static bool IsRenderWareStream(AssetKind kind)
    {
        if (kind.IsJspInfo)
            return false;

        var type = kind.AssetType;
        if (type == AssetType.Model || type == AssetType.Texture || type == AssetType.StreamingTexture ||
            type == AssetType.BSP || type == AssetType.JSP)
            return true;
        return false;
    }

    /// <summary>
    /// Returns the version from a RenderWare binary.
    /// </summary>
    /// <param name="ahdr"></param>
    /// <returns>RenderWare version if successful. Undefined if no data or invalid version. null if not a renderware asset</returns>
    private static RWVersion? GetRWVersion(AssetRecord record)
    {
        if (IsRenderWareStream(record.AssetKind))
        {
            if (record.Data != null && record.Data.Length > 12)
            {
                RWVersion ver = new RWVersion(BitConverter.ToInt32(record.Data.Skip(8).Take(4).ToArray()));
                return RWVersion.IsValidRange(ver) ? ver : RWVersion.Undefined;
            }
            return RWVersion.Undefined;
        }
        return null;
    }

}
