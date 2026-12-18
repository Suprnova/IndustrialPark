using EvilHop.Serialization;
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

    public static Asset ConvertRecordToAsset(AssetRecord record, bool testBuild, out AssetError error, GameVersion? gameOverride = null)
    {
        ArgumentNullException.ThrowIfNull(record);

        var assetKind = record.AssetKind;
        var resolvedGame = gameOverride ?? record.Game
            ?? throw new InvalidDataException($"Asset '{record.AssetName}' [{record.AssetID:X8}] has an unknown game.");
        var platform = record.Platform
            ?? throw new InvalidDataException($"Asset '{record.AssetName}' [{record.AssetID:X8}] has an unknown platform.");
        if (record.Game != resolvedGame || record.Data is null)
            record = record with { Game = resolvedGame, Data = record.Data ?? [] };
        error = new AssetError() { reason = ErrorReason.NoError, assetType = assetKind, assetID = record.AssetID, assetName = record.AssetName };

        Asset newAsset;
        try
        {
            newAsset = ConvertRecordToAsset(record, resolvedGame, platform, ref error);
        }
        catch (Exception ex)
        {
            error.reason = ErrorReason.ParseException;
            error.exception = ex.Message;
            newAsset = new AssetGeneric(record);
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
            if (!BuiltDataMatches(record.Data, built, isSndiV2))
            {
                error.reason = ErrorReason.CannotBuild;
                newAsset = new AssetGeneric(record);
                newAsset.SetGame(resolvedGame);
#if DEBUG
                string folder = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "build_test_out");
                if (!Directory.Exists(folder))
                    Directory.CreateDirectory(folder);
                string assetName = $"[{record.AssetType}] {record.AssetName}";
                File.WriteAllBytes(Path.Combine(folder, assetName + " correct"), record.Data);
                File.WriteAllBytes(Path.Combine(folder, assetName + " incorct"), built);
#endif
            }
        }

        if ((newAsset is AssetGeneric or AssetGenericBase or DynaGeneric) && error.reason == ErrorReason.NoError)
            error.reason = ErrorReason.NotImplemented;

        return newAsset;
    }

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

    public static Asset ConvertHeaderToAsset(Section_AHDR AHDR, bool testBuild, out AssetError error, GameVersion? gameOverride = null) =>
        ConvertRecordToAsset(FromAHDR(AHDR, gameOverride), testBuild, out error, gameOverride);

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

    private static Asset ConvertRecordToAsset(AssetRecord record, GameVersion game, Platform platform, ref AssetError error)
    {
        var assetKind = record.AssetKind;
        var assetType = assetKind.AssetType;

        if (record.Data is null || record.Data.Length == 0)
        {
            if (platform == Platform.GameCube && game >= GameVersion.Incredibles && (assetType is AssetType.Sound or AssetType.StreamingSound))
                return new AssetSound(record);

            error.reason = ErrorReason.NoData;
            return new AssetGeneric(record);
        }

        // intention is to, eventually, be able to read asset data directly from the hip stream, avoiding copy of the data into a byte array
        // will require inspecting asset readers and serializers to make uses of BaseStream.Position and BaseStream.Length agnostic to this
        using var reader = EndianIO.CreateReader(record.Data, platform);

        if (record.IsDyna)
            return ConvertRecordToDYNA(record, reader);

        if (assetKind.IsJspInfo)
            return new AssetJSP_INFO(record, reader);

        if (!assetType.IsKnownAssetType())
            return new AssetGeneric(record);

        return assetType switch
        {
            AssetType.Animation when game == GameVersion.N100F && record.AssetName.EndsWith("mp") => new AssetGeneric(record),
            AssetType.Animation when game >= GameVersion.ROTU => new AssetANIM_V2(record, reader),
            AssetType.Animation => new AssetANIM_V1(record, reader),
            AssetType.BSP or AssetType.JSP => new AssetJSP(record),
            AssetType.Model => new AssetMODL(record),
            AssetType.Texture or AssetType.StreamingTexture => new AssetRWTX(record, reader),
            AssetType.SoundInfo when platform == Platform.GameCube && game < GameVersion.Incredibles => new AssetSNDI_GCN_V1(record, reader),
            AssetType.SoundInfo when platform == Platform.GameCube => new AssetSNDI_GCN_V2(record, reader),
            AssetType.SoundInfo when platform == Platform.Xbox => new AssetSNDI_XBOX(record, reader),
            AssetType.SoundInfo when platform == Platform.PlayStation2 => new AssetSNDI_PS2(record, reader),
            AssetType.AnimationList => new AssetALST(record, reader),
            AssetType.Boulder => new AssetBOUL(record, reader),
            AssetType.Button => new AssetBUTN(record, reader),
            AssetType.Camera => new AssetCAM(record, reader),
            AssetType.CameraCurve => new AssetCCRV(record, reader),
            AssetType.Counter => new AssetCNTR(record, reader),
            AssetType.CollisionTable => new AssetCOLL(record, reader),
            AssetType.Conditional => new AssetCOND(record, reader),
            AssetType.Credits => new AssetCRDT(record, reader),
            AssetType.Cutscene => new AssetCSN(record, reader),
            AssetType.DestructibleAsset => new AssetDEST(record, reader),
            AssetType.Dispatcher => new AssetDPAT(record, reader),
            AssetType.DiscoFloor => new AssetDSCO(record, reader),
            AssetType.DestructibleObject => new AssetDSTR(record, reader),
            AssetType.Duplicator => new AssetDUPC(record, reader),
            AssetType.ElectricArcGenerator => new AssetEGEN(record, reader),
            AssetType.Environment => new AssetENV(record, reader),
            AssetType.Fly => new AssetFLY(record, reader),
            AssetType.Fog => new AssetFOG(record, reader),
            AssetType.Group => new AssetGRUP(record, reader),
            AssetType.Gust => new AssetGUST(record, reader),
            AssetType.Hangable => new AssetHANG(record, reader),
            AssetType.JawDataTable => new AssetJAW(record, reader),
            AssetType.Light => new AssetLITE(record, reader),
            AssetType.LightKit => new AssetLKIT(record, reader),
            AssetType.LODTable => new AssetLODT(record, reader),
            AssetType.SurfaceMapper => new AssetMAPR(record, reader),
            AssetType.ModelInfo => new AssetMINF(record, reader),
            AssetType.Marker => new AssetMRKR(record, reader),
            AssetType.MovePoint => new AssetMVPT(record, reader),
            AssetType.NPC => new AssetNPC(record, reader),
            AssetType.OneLiner => new AssetONEL(record, reader),
            AssetType.ParticleEmitter => new AssetPARE(record, reader),
            AssetType.ParticleEmitterProperty => new AssetPARP(record, reader),
            AssetType.ParticleSystem => new AssetPARS(record, reader, game),
            AssetType.Pendulum => new AssetPEND(record, reader),
            AssetType.ProgressScript => new AssetPGRS(record, reader),
            AssetType.PipeInfoTable => new AssetPIPT(record, reader),
            AssetType.Pickup => new AssetPKUP(record, reader),
            AssetType.Platform => new AssetPLAT(record, reader),
            AssetType.Player => new AssetPLYR(record, reader),
            AssetType.Portal => new AssetPORT(record, reader),
            AssetType.Script => new AssetSCRP(record, reader),
            AssetType.SoundEffect => new AssetSDFX(record, reader),
            AssetType.SoundFX => new AssetSFX(record, reader),
            AssetType.SoundGroup => new AssetSGRP(record, reader),
            EvilHopExtensions.AssetTypeTrack or AssetType.SimpleObject => new AssetSIMP(record, reader),
            AssetType.SimpleShadowTable => new AssetSHDW(record, reader),
            AssetType.Shrapnel => new AssetSHRP(record, reader),
            AssetType.Surface => new AssetSURF(record, reader),
            AssetType.Text => new AssetTEXT(record, reader),
            AssetType.Trigger => new AssetTRIG(record, reader),
            AssetType.Timer => new AssetTIMR(record, reader),
            AssetType.ThrowableTable => new AssetTRWT(record, reader),
            AssetType.PickupTypes => new AssetTPIK(record, reader),
            AssetType.UI => new AssetUI(record, reader),
            AssetType.UIFont => new AssetUIFT(record, reader),
            AssetType.Villain => new AssetVIL(record, reader),
            AssetType.Volume => new AssetVOLU(record, reader),
            AssetType.ZipLine => new AssetZLIN(record, reader),

            AssetType.Sound or AssetType.StreamingSound => new AssetSound(record),
            AssetType.SlideProperty or AssetType.SceneSettings => new AssetGenericBase(record, reader),
            AssetType.BinkVideo or AssetType.CutsceneStreamingSound or AssetType.MorphTarget or AssetType.RawImage or EvilHopExtensions.AssetTypeUIFN => new AssetGeneric(record),
            _ => new AssetGeneric(record),
        };
    }

    private static AssetDYNA ConvertRecordToDYNA(AssetRecord record, EndianReader reader)
    {
        reader.BaseStream.Position += 8;
        DynamicKind type = (DynamicKind)reader.ReadUInt32();
        reader.BaseStream.Position -= 12;

        return type switch
        {
            DynamicKind.AudioConversation => new DynaAudioConversation(record, reader),
            DynamicKind.Checkpoint => new DynaCheckpoint(record, reader),
            DynamicKind.CameraPreset => new DynaCameraPreset(record, reader),
            DynamicKind.EnemySBBucketOTron => new DynaEnemyBucketOTron(record, reader),
            DynamicKind.EnemySBCritter => new DynaEnemyCritter(record, reader),
            DynamicKind.EnemySBStandard => new DynaEnemyStandard(record, reader),
            DynamicKind.EnemySBSupplyCrate => new DynaEnemySupplyCrate(record, reader),
            DynamicKind.EnemySBTurret => new DynaEnemyTurret(record, reader),
            DynamicKind.IncrediblesIcon => new DynaIncrediblesIcon(record, reader),
            DynamicKind.JSPExtraData => new DynaJSPExtraData(record, reader),
            DynamicKind.Unknown1 => new DynaSceneProperties(record, reader),
            DynamicKind.EffectFlamethrower => new DynaEffectFlamethrower(record, reader),
            DynamicKind.EffectLensFlareElement => new DynaEffectLensFlare(record, reader),
            DynamicKind.EffectLensFlareSource => new DynaEffectLensFlareSource(record, reader),
            DynamicKind.EffectLightning => new DynaEffectLightning(record, reader),
            DynamicKind.EffectRumble => new DynaEffectRumble(record, reader),
            DynamicKind.EffectRumbleSphericalEmitter => new DynaEffectRumbleSphere(record, reader),
            DynamicKind.EffectScreenFade => new DynaEffectScreenFade(record, reader),
            DynamicKind.EffectSplash => new DynaEffectSplash(record, reader),
            DynamicKind.EffectGrass => new DynaEffectGrass(record, reader),
            DynamicKind.EffectSmokeEmitter => new DynaEffectSmokeEmitter(record, reader),
            DynamicKind.EffectSparkEmitter => new DynaEffectSparkEmitter(record, reader),
            DynamicKind.EffectSpotlight => new DynaEffectSpotlight(record, reader),
            DynamicKind.EffectUberLaser => new DynaEffectUberLaser(record, reader),
            DynamicKind.EffectWaterBody => new DynaEffectWaterBody(record, reader),
            DynamicKind.EffectParticleGenerator => new DynaEffectParticleGenerator(record, reader),
            DynamicKind.BoulderGenerator => new DynaGObjectBoulderGen(record, reader),
            DynamicKind.BusStop => new DynaGObjectBusStop(record, reader),
            DynamicKind.CameraTweak => new DynaGObjectCamTweak(record, reader),
            DynamicKind.Flythrough => new DynaGObjectFlythrough(record, reader),
            DynamicKind.Grapple => new DynaGObjectGrapple(record, reader),
            DynamicKind.Hangable => new DynaGObjectHangable(record, reader),
            DynamicKind.INPickup => new DynaGObjectInPickup(record, reader),
            DynamicKind.NPCSettings => new DynaGObjectNPCSettings(record, reader),
            DynamicKind.Ring => new DynaGObjectRing(record, reader),
            DynamicKind.RingControl => new DynaGObjectRingControl(record, reader),
            DynamicKind.RubbleGenerator => new DynaGObjectRubbleGenerator(record, reader),
            DynamicKind.Taxi => new DynaGObjectTaxi(record, reader),
            DynamicKind.Teleport => new DynaGObjectTeleport(record, reader),
            DynamicKind.Turret => new DynaGObjectTurret(record, reader),
            DynamicKind.Vent => new DynaGObjectVent(record, reader),
            DynamicKind.VentType => new DynaGObjectVentType(record, reader),
            DynamicKind.BungeeDrop => new DynaGObjectBungeeDrop(record, reader),
            DynamicKind.BungeeHook => new DynaGObjectBungeeHook(record, reader),
            DynamicKind.CameraParamAsset => new DynaGObjectCameraParamAsset(record, reader),
            DynamicKind.DashCameraSpline => new DynaGObjectDashCameraSpline(record, reader),
            DynamicKind.FlameEmitter => new DynaGObjectFlameEmitter(record, reader),
            DynamicKind.LaserBeam => new DynaGObjectLaserBeam(record, reader),
            DynamicKind.TalkBox => new DynaGObjectTalkBox(record, reader),
            DynamicKind.TextBox => new DynaGObjectTextBox(record, reader),
            DynamicKind.TrainCar => new DynaGObjectTrainCar(record, reader),
            DynamicKind.TrainJunction => new DynaGObjectTrainJunction(record, reader),
            DynamicKind.HUDImage => new DynaHudImage(record, reader),
            DynamicKind.HUDMeterFont => new DynaHudMeterFont(record, reader),
            DynamicKind.HUDMeterUnit => new DynaHudMeterUnit(record, reader),
            DynamicKind.HUDModel => new DynaHudModel(record, reader),
            DynamicKind.HUDText => new DynaHudText(record, reader),
            DynamicKind.InteractionLaunch => new DynaInteractionLaunch(record, reader),
            DynamicKind.InteractionLift => new DynaInteractionLift(record, reader),
            DynamicKind.InteractionTurn => new DynaInteractionTurn(record, reader),
            DynamicKind.LogicReference => new DynaLogicReference(record, reader),
            DynamicKind.LogicFunctionGenerator => new DynaLogicFunctionGenerator(record, reader),
            DynamicKind.NPCGroup => new DynaNPCGroup(record, reader),
            DynamicKind.Pointer => new DynaPointer(record, reader),
            DynamicKind.UIBox => new DynaUIBox(record, reader),
            DynamicKind.UIController => new DynaUIController(record, reader),
            DynamicKind.UIImage => new DynaUIImage(record, reader),
            DynamicKind.UIModel => new DynaUIModel(record, reader),
            DynamicKind.UIText => new DynaUIText(record, reader),
            DynamicKind.UITextUserString => new DynaUITextUserString(record, reader),
            DynamicKind.InterestPointer => new DynaInterestPointer(record, reader),
            DynamicKind.CameraBinaryPOI => new DynaCameraBinary(record, reader),
            DynamicKind.EffectLightEffectFlicker => new DynaEffectLightFlicker(record, reader),
            DynamicKind.EffectLightEffectStrobe => new DynaEffectLightStrobe(record, reader),
            DynamicKind.EffectScreenWarp => new DynaEffectScreenWarp(record, reader),
            DynamicKind.EffectLight => new DynaEffectLight(record, reader),
            DynamicKind.BulletMark => new DynaGObjectBulletMark(record, reader),
            DynamicKind.BulletTime => new DynaGObjectBulletTime(record, reader),
            DynamicKind.RbandCameraAsset => new DynaGObjectCameraRband(record, reader),
            DynamicKind.NPCCoverPoint => new DynaNPCCoverpoint(record, reader),
            DynamicKind.NPCNPCCustomAV => new DynaNPCCustomAV(record, reader),
            DynamicKind.AnalogDeflection => new DynaAnalogDeflection(record, reader),
            DynamicKind.AnalogDirection => new DynaAnalogDirection(record, reader),
            DynamicKind.CameraTransitionTime => new DynaCameraTransitionTime(record, reader),
            DynamicKind.CarryingCarryablePropertyGenericUseProperty => new DynaCarryablePropertyGeneric(record, reader),
            DynamicKind.CarryingCarryablePropertyUsePropertyAttract => new DynaCarryablePropertyAttract(record, reader),
            DynamicKind.CarryingCarryablePropertyUsePropertyRepel => new DynaCarryablePropertyRepel(record, reader),
            DynamicKind.CarryingCarryablePropertyUsePropertySwipe => new DynaCarryablePropertySwipe(record, reader),
            DynamicKind.ContextObjectPoleSwing => new DynaCObjectPoleSwing(record, reader),
            DynamicKind.ContextObjectSpringboard => new DynaCObjectSpringBoard(record, reader),
            DynamicKind.ContextObjectTightrope => new DynaCObjectTightrope(record, reader),
            DynamicKind.EnemyNPCGate => new DynaNpcGate(record, reader),
            DynamicKind.EnemyNPCWalls => new DynaNpcWalls(record, reader),
            DynamicKind.EnemyRATSLeftArm => new DynaEnemyRATSLeftArm(record, reader),
            DynamicKind.EnemyRATSRightArm => new DynaEnemyRATSRightArm(record, reader),
            DynamicKind.EnemyRATSSwarmBug => new DynaEnemyRATSSwarmBug(record, reader),
            DynamicKind.EnemyRATSSwarmOwl => new DynaEnemyRATSSwarmOwl(record, reader),
            DynamicKind.EnemyRATSThief => new DynaEnemyRATSThief(record, reader),
            DynamicKind.EnemyRATSWaiter => new DynaEnemyRATSWaiter(record, reader),
            DynamicKind.HUDCompassObject => new DynaHudCompassObject(record, reader),
            DynamicKind.HUDCompassSystem => new DynaHudCompassSystem(record, reader),
            DynamicKind.LogicMission => new DynaLogicMission(record, reader),
            DynamicKind.LogicTask => new DynaLogicTask(record, reader),
            DynamicKind.PourWidget => new DynaPourWidget(record, reader),
            DynamicKind.Twiddler => new DynaTwiddler(record, reader),
            DynamicKind.EnemyIN2Bomber => new DynaEnemyIN2Bomber(record, reader),
            DynamicKind.EnemyIN2BossUnderminerDrill => new DynaEnemyIN2BossUnderminerDrill(record, reader),
            DynamicKind.EnemyIN2BossUnderminerUM => new DynaEnemyIN2BossUnderminerUM(record, reader),
            DynamicKind.EnemyIN2Chicken => new DynaEnemyIN2Chicken(record, reader),
            DynamicKind.EnemyIN2Driller => new DynaEnemyIN2Driller(record, reader),
            DynamicKind.EnemyIN2Enforcer => new DynaEnemyIN2Enforcer(record, reader),
            DynamicKind.EnemyIN2Humanoid => new DynaEnemyIN2Humanoid(record, reader),
            DynamicKind.Unknown3 => new DynaEnemyIN2Rat(record, reader),
            DynamicKind.EnemyIN2RobotTank => new DynaEnemyIN2RobotTank(record, reader),
            DynamicKind.EnemyIN2Scientist => new DynaEnemyIN2Scientist(record, reader),
            DynamicKind.EnemyIN2Shooter => new DynaEnemyIN2Shooter(record, reader),

            DynamicKind.Unknown5 => new DynaEffectBossBrain(record, reader),
            DynamicKind.FreezableObject => new DynaGObjectFreezableObject(record, reader),
            DynamicKind.Unknown4 => new DynaInteractionIceBridge(record, reader),
            DynamicKind.InteractionSwitchLever => new DynaInteractionSwitchLever(record, reader),

            DynamicKind.EffectRumbleBoxEmitter or EvilHopExtensions.DynamicKindWaterHose or EvilHopExtensions.DynamicKindEnemySB or EvilHopExtensions.DynamicKindCameraTransitionPath or DynamicKind.CarryingCarryableObject or DynamicKind.Unknown2 => new DynaGeneric(record, type, reader),
            _ when !type.IsKnownDynamicKind() || EvilHopStoragePolicy.IsOptInDynamicKind(type) => new DynaGeneric(record, type, reader),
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
                ? AssetHost.FromRecord(record, preferEvilHop: true, legacyFallback: r => ConvertRecordToAsset(r, false, out _), formatProfile: host.FormatProfile)
                : AssetHost.FromLegacy(ConvertRecordToAsset(record, false, out _), host.Platform, record.Alignment, formatProfile: host.FormatProfile);

            if (previousAssetID != record.AssetID)
                duplicatedHost.SyncEmbeddedSelfIds(force: true);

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

            if (host.LegacyAsset is AssetSound || host.AssetType is AssetType.Sound or AssetType.StreamingSound)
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
        IArchivePromptService promptService = null,
        FormatProfile formatProfile = null) =>
        ClipboardToAssetHosts(
            sessionPlatform,
            sessionGame,
            updateRefs,
            replaceExisting,
            exists,
            isTemplate,
            clipboard,
            promptService,
            formatProfile)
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
        IArchivePromptService promptService = null,
        FormatProfile formatProfile = null)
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

            var host = Archive.CreateAssetHostForStorage(record, sessionGame, sessionPlatform, testBuild: false, out _, formatProfile);

            if (previousAssetID != record.AssetID)
                host.SyncEmbeddedSelfIds(force: true);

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
                host.AssetType == AssetType.BSP ||
                host.AssetType == AssetType.JSP ||
                host.AssetType == AssetType.Texture ||
                host.AssetType == AssetType.StreamingTexture ||
                host.AssetType == AssetType.RawImage ||
                host.AssetType == AssetType.BinkVideo ||
                host.AssetKind.IsJspInfo ||
                host.SupportState == EvilHop.Assets.SupportState.Untyped)
            {
                result.Add($"[{AssetTypeContainer.AssetTypeToString(host.AssetKind)}] {host.AssetName}");
            }
        }
        return result;
    }

    public static AssetFlags AssetFlagsFromAssetType(AssetKind assetKind) =>
        AssetFlagsFromAssetType(assetKind, GameVersion.BFBB, Platform.GameCube);

    public static AssetFlags AssetFlagsFromAssetType(AssetKind assetKind, GameVersion game, Platform platform)
    {
        if (assetKind.IsDynamic)
            return EvilHop.Assets.AssetDefaults.FlagsOf(AssetType.Dynamic, game, platform);
        if (assetKind.IsJspInfo)
            return EvilHop.Assets.AssetDefaults.FlagsOf(AssetType.JSP, game, platform);
        return EvilHop.Assets.AssetDefaults.FlagsOf(assetKind.AssetType, game, platform);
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
