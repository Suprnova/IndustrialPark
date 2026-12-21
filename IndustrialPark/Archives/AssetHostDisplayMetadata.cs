using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.Linq;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using LegacyAsset = IndustrialPark.Assets.Asset;

namespace IndustrialPark.Archives;

/// <summary>
/// WinForms-free and SharpDX-free display metadata helpers for <see cref="AssetHost"/> instances,
/// supporting both transitional legacy assets and native EvilHop-backed assets.
/// </summary>
public static class AssetHostDisplayMetadata
{
    public static string FormatInfo(AssetHost host, Func<uint, string> formatAssetId = null)
    {
        if (host == null)
            return string.Empty;

        if (host.LegacyAsset != null)
            return host.LegacyAsset.AssetInfo ?? string.Empty;

        Func<uint, string> formatId = formatAssetId ?? DefaultFormatAssetId;

        return host.EvilHopAsset switch
        {
            CollisionTableAsset col => $"{col.Entries.Count} entries",
            JawDataTableAsset jaw => $"{jaw.Entries.Count} entries",
            LODTableAsset lod => $"{lod.Entries.Count} entries",
            PipeInfoTableAsset pipt => $"{pipt.Entries.Count} entries",
            SimpleShadowTableAsset shdw => $"{shdw.Entries.Count} entries",
            SoundInfoAsset sndi => FormatSoundInfo(sndi, host.Game, host.Platform),
            CameraCurveAsset ccrv => formatId(ccrv.CurveId1.Value),
            CreditsAsset crdt => $"{crdt.Duration} seconds",
            CutsceneTableAsset ctoc => $"{ctoc.Cutscenes.Count} cutscenes",
            OneLinerAsset onel => $"{onel.Entries.Count} entries",
            ReactiveAnimationAsset ranm => FormatItems(ranm.Rows.Count, "animation"),
            SubtitlesAsset subt => FormatItems(subt.Lines.Count, "line"),
            ThrowableTableAsset trwt => $"{trwt.Rows.Count} entries",
            VillainPropertiesAsset => string.Empty,

            // Wave 1 opted-in EvilHop types with legacy AssetInfo overrides:
            CounterAsset cntr => $"Count: {cntr.InitialValue}",
            TimerAsset timr => $"Time: {timr.Seconds}",
            PortalAsset port => port.SceneId ?? string.Empty,
            GustAsset gust => formatId(gust.VolumeId.Value),
            LobMasterAsset lobm => formatId(lobm.ProjectileId.Value),
            ProjectileAsset prjt => formatId(prjt.ModelId.Value),
            ParticleEmitterAsset pare => formatId(pare.PropId.Value == 0
                ? (pare.InlineProperties?.ParSysId.Value ?? 0u)
                : pare.PropId.Value),
            ParticleEmitterPropertyAsset parp => formatId(parp.ParSysId.Value),
            ParticleSystemAsset pars => formatId(pars.TextureId.Value),
            ShrapnelAsset shrp => $"{shrp.Frags.Count} entries",
            SplinePathAsset splp => formatId(splp.SplineId.Value),
            UIMotionAsset uim => $"{uim.Commands.Count} commands",
            LightKitAsset lkit => $"{lkit.Lights.Count} entries",
            PickupTableAsset pick => $"{pick.Entries.Count} entries",
            BusStopDynamicAsset bus => formatId(bus.MarkerId.Value),
            FlythroughDynamicAsset fly => formatId(fly.FlyId.Value),
            TaskBoxDynamicAsset task => formatId(task.TalkBoxId.Value),

            // Wave 2a non-rendered / editor-backed EvilHop types:
            AnimationAsset anim => FormatAnimationInfo(anim),
            AnimationListAsset => string.Empty,
            FlyAsset flyAsset => $"{flyAsset.Keys.Count} frames",
            FogAsset => string.Empty,
            GroupAsset grup => $"{grup.Items.Count} items",
            ModelInfoAsset minf => string.Join(", ", minf.ModelInstances.Select(r => formatId(r.ModelId.Value))),
            NPCSettingsAsset npcs => $"{npcs.Parameters.Count} parameters",
            ProgressScriptAsset pgrs => FormatItems(pgrs.Events.Count, "progress link"),
            ScriptAsset scrp => FormatItems(scrp.Events.Count, "timed link"),
            SoundGroupAsset sgrp => $"{sgrp.Entries.Count} entries",
            TextAsset text => text.Text ?? string.Empty,
            RingControlDynamicAsset ringControl => $"{ringControl.Rings.Count} rings",

            // Wave 2b rendered EntityAsset types:
            PlatformAsset plat => $"{FormatPlatformSubtype(plat.Physical.PlatformType)} {formatId(plat.Physical.ModelId.Value)}",
            TriggerAsset trig => trig.Kind.ToString(),
            PickupAsset pkup => FormatPickupInfo(pkup, formatId),
            UIFontAsset uift => formatId(uift.TextureId.Value),
            UIAsset ui => formatId(ui.TextureId.Value == 0 ? ui.Physical.ModelId.Value : ui.TextureId.Value),
            EvilEntityAsset entity => formatId(entity.Physical.ModelId.Value),

            // Wave 2b non-entity rendered types:
            DuplicatorAsset dupc => formatId(dupc.Template?.Physical.ModelId.Value ?? 0u),
            SoundFXAsset sfx => formatId(sfx.SoundId.Value),
            SoundEffectAsset sdfx => formatId(sdfx.SoundGroupId.Value),
            ZipLineAsset zlin => formatId(zlin.SplineId.Value),
            CameraAsset or DashTrackAsset or GrassMeshAsset or LightAsset or MarkerAsset or MovePointAsset or NavigationMeshAsset or SplineAsset or VolumeAsset or WireframeAsset => string.Empty,

            // Wave 2b rendered DynamicKind types:
            EnemySBBucketOTronDynamicAsset e => ((EnemyBucketOTronType)e.Physical.ModelId.Value).ToString(),
            EnemySBCastNCrewDynamicAsset e => ((EnemyCastNCrewType)e.Physical.ModelId.Value).ToString(),
            EnemySBCritterDynamicAsset e => ((EnemyCritterType)e.Physical.ModelId.Value).ToString(),
            EnemySBDennisDynamicAsset e => ((EnemyDennisType)e.Physical.ModelId.Value).ToString(),
            EnemySBFrogFishDynamicAsset e => ((EnemyFrogFishType)e.Physical.ModelId.Value).ToString(),
            EnemySBMindyDynamicAsset e => ((EnemyMindyType)e.Physical.ModelId.Value).ToString(),
            EnemySBNeptuneDynamicAsset e => ((EnemyNeptuneType)e.Physical.ModelId.Value).ToString(),
            EnemySBStandardDynamicAsset e => ((EnemyStandardType)e.Physical.ModelId.Value).ToString(),
            EnemySBSupplyCrateDynamicAsset e => ((EnemySupplyCrateType)e.Physical.ModelId.Value).ToString(),
            EnemySBTurretDynamicAsset e => ((EnemyTurretType)e.Physical.ModelId.Value).ToString(),
            TeleportDynamicAsset teleport => $"{formatId(teleport.MarkerId.Value)} {formatId(teleport.TargetId.Value)}",
            PointerDynamicAsset or RingDynamicAsset or InterestPointerDynamicAsset => string.Empty,

            // Wave 3a gameplay DynamicKind types:
            INPickupDynamicAsset inPickup => FormatInPickupInfo(inPickup, formatId),
            VentDynamicAsset vent => formatId(vent.VentTypeId.Value),
            CameraPresetDynamicAsset camPreset => formatId(camPreset.CheckpointId.Value),
            FreezableObjectDynamicAsset freezable => formatId(freezable.Physical.ModelId.Value),
            InteractionSwitchLeverDynamicAsset lever => formatId(lever.Physical.ModelId.Value),
            ContextObjectSpringboardDynamicAsset springboard => formatId(springboard.Physical.ModelId.Value),

            // Wave 3b enemy and NPC DynamicKind types:
            EnemyNPCGateDynamicAsset gate => formatId(gate.TriggerId.Value),
            EnemyNPCWallsDynamicAsset walls => formatId(walls.WallsGroupId.Value),
            EnemyIN2DynamicAsset or EnemyRATSDynamicAsset => string.Empty,

            // Wave 3c effect DynamicKind types:
            EffectParticleGeneratorDynamicAsset particleGenerator => formatId(particleGenerator.TextureId.Value),
            EffectRumbleSphericalEmitterDynamicAsset rumble => formatId(rumble.EffectId.Value),
            EffectSmokeEmitterDynamicAsset smokeEmitter => formatId(smokeEmitter.TextureId.Value),
            EffectFlamethrowerDynamicAsset or EffectLightDynamicAsset or EffectLightningDynamicAsset or EffectScreenWarpDynamicAsset => string.Empty,

            // Wave 4a v0.10.0 spatial DynamicKind types:
            TrainCarDynamicAsset trainCar => formatId(trainCar.Physical.ModelId.Value),
            CarryingCarryableObjectDynamicAsset carryable => formatId(carryable.Physical.ModelId.Value),
            HUDCompassObjectDynamicAsset compassObj => formatId(compassObj.ObjectId.Value),
            NPCCoverPointDynamicAsset coverPoint => formatId(coverPoint.ObjectId.Value),
            EffectSparkEmitterDynamicAsset or FlameEmitterDynamicAsset or IncrediblesIconDynamicAsset => string.Empty,

            // Wave 4b v0.10.0 UI and HUD DynamicKind types:
            UITextDynamicAsset uiText => formatId(uiText.TextId.Value),
            UIImageDynamicAsset uiImage => formatId(uiImage.TextureId.Value),
            UIModelDynamicAsset uiModel => formatId(uiModel.Physical.ModelId.Value),
            HUDTextDynamicAsset hudText => $"{formatId(hudText.TextBoxId.Value)} {formatId(hudText.TextId.Value)}",
            HUDModelDynamicAsset hudModel => formatId(hudModel.ModelId.Value),
            HUDImageDynamicAsset hudImage => formatId(hudImage.TextureId.Value),
            HUDCompassSystemDynamicAsset compassSystem => formatId(compassSystem.TextureId.Value),
            UIBoxDynamicAsset or UIControllerDynamicAsset or HUDMeterFontDynamicAsset or HUDMeterUnitDynamicAsset => string.Empty,

            // Wave 4c v0.10.0 gameplay, camera, carryable-property, interaction, and NPC DynamicKind types:
            BoulderGeneratorDynamicAsset boulderGen => formatId(boulderGen.ObjectId.Value),
            BulletMarkDynamicAsset bulletMark => formatId(bulletMark.TextureId.Value),
            BungeeDropDynamicAsset bungeeDrop => formatId(bungeeDrop.MarkerId.Value),
            BungeeHookDynamicAsset bungeeHook => formatId(bungeeHook.EntityId.Value),
            CameraBinaryPOIDynamicAsset camBinary => formatId(camBinary.TargetId.Value),
            CameraTransitionTimeDynamicAsset camTransition => formatId(camTransition.DestinationCameraId.Value),
            ContextObjectPoleSwingDynamicAsset poleSwing => formatId(poleSwing.PoleId.Value),
            ContextObjectTightropeDynamicAsset tightrope => formatId(tightrope.CurveId.Value),
            DashCameraSplineDynamicAsset dashCamSpline => formatId(dashCamSpline.SplineId.Value),
            GrappleDynamicAsset grapple => formatId(grapple.ObjectId.Value),
            HangableDynamicAsset hangable => formatId(hangable.ObjectId.Value),
            InteractionLaunchDynamicAsset launch => formatId(launch.LaunchObjectId.Value),
            JSPExtraDataDynamicAsset jspExtra => $"{formatId(jspExtra.JSPId.Value)} {formatId(jspExtra.GroupId.Value)}",
            LaserBeamDynamicAsset laserBeam => formatId(laserBeam.TargetId.Value),
            RubbleGeneratorDynamicAsset rubbleGen => $"{rubbleGen.Models.Count} models",
            TaxiDynamicAsset taxi => $"{formatId(taxi.MarkerId.Value)} {formatId(taxi.PortalId.Value)}",
            TextBoxDynamicAsset textBox => formatId(textBox.TextId.Value),
            TurretDynamicAsset turret => formatId(turret.BaseObjectId.Value),
            BulletTimeDynamicAsset or
            TrainJunctionDynamicAsset or
            VentTypeDynamicAsset or
            CameraParamAssetDynamicAsset or
            CameraTweakDynamicAsset or
            RbandCameraAssetDynamicAsset or
            CarryingCarryablePropertyGenericUsePropertyDynamicAsset or
            CarryingCarryablePropertyUsePropertyAttractDynamicAsset or
            CarryingCarryablePropertyUsePropertyRepelDynamicAsset or
            CarryingCarryablePropertyUsePropertySwipeDynamicAsset or
            InteractionLiftDynamicAsset or
            InteractionTurnDynamicAsset or
            NPCGroupDynamicAsset or
            NPCNPCCustomAVDynamicAsset or
            NPCSettingsDynamicAsset => string.Empty,

            // Wave 4d v0.10.0 effect, audio, logic, mission, and control DynamicKind types:
            AudioConversationDynamicAsset audioConv => formatId(audioConv.SoundGroupId.Value),
            CheckpointDynamicAsset checkpoint => formatId(checkpoint.TriggerId.Value),
            LogicReferenceDynamicAsset logicRef => formatId(logicRef.InitialId.Value),
            AnalogDeflectionDynamicAsset analogDeflection => formatId(analogDeflection.Physical.Stick),
            AnalogDirectionDynamicAsset analogDirection => formatId(analogDirection.Physical.Stick),
            TwiddlerDynamicAsset twiddler => formatId(twiddler.TwiddleeId.Value),
            EffectGrassDynamicAsset grass => formatId(grass.MeshId.Value),
            EffectLensFlareElementDynamicAsset lensFlareElement => formatId(lensFlareElement.TextureId.Value),
            EffectSpotlightDynamicAsset spotlight => formatId(spotlight.AttachToId.Value),
            EffectUberLaserDynamicAsset uberLaser => formatId(uberLaser.StartMarkerId.Value),
            EffectWaterBodyDynamicAsset waterBody => formatId(waterBody.BodyId.Value),
            EffectLensFlareSourceDynamicAsset or
            EffectLightEffectFlickerDynamicAsset or
            EffectLightEffectStrobeDynamicAsset or
            EffectRumbleDynamicAsset or
            EffectScreenFadeDynamicAsset or
            EffectSplashDynamicAsset or
            LogicFunctionGeneratorDynamicAsset or
            LogicMissionDynamicAsset or
            LogicTaskDynamicAsset or
            PourWidgetDynamicAsset => string.Empty,

            // PayloadAsset types:
            PayloadAsset payload => FormatPayloadInfo(payload, host.Game, host.Platform),

            _ => string.Empty
        };
    }

    public static string FormatLinkCount(AssetHost host)
    {
        if (host == null)
            return "-";

        if (host.LegacyAsset != null)
            return host.LegacyAsset.AssetInfoLinks;

        if (host.EvilHopAsset is EvilBaseAsset evilBase)
            return evilBase.Links.Count.ToString();

        return "-";
    }

    public static string GetIconSubtype(AssetHost host)
    {
        if (host == null)
            return null;

        if (host.LegacyAsset != null)
            return GetIconSubtype(host.LegacyAsset);

        return host.EvilHopAsset switch
        {
            PlatformAsset plat => FormatPlatformSubtype(plat.Physical.PlatformType),
            TriggerAsset trig => trig.Kind.ToString(),
            ButtonAsset butn => FormatButtonSubtype(butn.Kind),
            _ => null
        };
    }

    internal static string GetIconSubtype(LegacyAsset asset) => asset switch
    {
        AssetPLAT plat => plat.PlatformType.ToString(),
        AssetTRIG trig => trig.Shape.ToString(),
        AssetBUTN butn => butn.ActMethod.ToString(),
        _ => null
    };

    public static bool TryGetModelFileNameWithoutExtension(AssetHost host, out string alias)
    {
        alias = null;
        if (host == null)
            return false;

        if (host.LegacyAsset != null)
        {
            switch (host.LegacyAsset)
            {
                case AssetMODL modl:
                    alias = modl.fileNameWithoutExtension;
                    return !string.IsNullOrEmpty(alias);
                case AssetMINF minf:
                    alias = minf.fileNameWithoutExtension;
                    return !string.IsNullOrEmpty(alias);
                case IAssetWithModel iawm:
                    alias = iawm.fileNameWithoutExtension;
                    return !string.IsNullOrEmpty(alias);
                default:
                    return false;
            }
        }

        if (host.AssetType == AssetType.Model)
        {
            string name = host.AssetName;
            if (string.IsNullOrEmpty(name))
                return false;

            alias = name.Replace(".dff", "");
            return !string.IsNullOrEmpty(alias);
        }

        if (host.AssetType == AssetType.ModelInfo)
        {
            string name = host.AssetName;
            if (string.IsNullOrEmpty(name))
                return false;

            alias = name.Replace(".MINF", "");
            return !string.IsNullOrEmpty(alias);
        }

        return false;
    }

    private static string FormatSoundInfo(SoundInfoAsset sndi, GameVersion game, Platform platform) => platform switch
    {
        Platform.PlayStation2 => $"PS2, {sndi.Effects.Count + sndi.Streams.Count} entries",
        Platform.Xbox => $"Xbox, {sndi.Effects.Count + sndi.Streams.Count + sndi.Cutscenes.Count} entries",
        Platform.GameCube when game >= GameVersion.Incredibles => $"GameCube {game}, {sndi.Sounds.Count} entries",
        Platform.GameCube => $"GameCube {game}, {sndi.Effects.Count + sndi.Streams.Count + sndi.Cutscenes.Count} entries",
        _ => $"{sndi.Effects.Count + sndi.Streams.Count + sndi.Cutscenes.Count + sndi.Sounds.Count} entries"
    };

    private static string FormatPayloadInfo(PayloadAsset payload, GameVersion game, Platform platform)
    {
        int byteLength = payload.GetPayloadByteLength();
        if (payload.Type is AssetType.Sound or AssetType.StreamingSound)
        {
            string fileType = platform switch
            {
                Platform.GameCube when game >= GameVersion.Incredibles => "GameCube FSB3 ",
                Platform.GameCube => "GameCube DSP ",
                Platform.Xbox => "Xbox WAV ",
                Platform.PlayStation2 => "PS2 VAG ",
                _ => "Unknown "
            };
            return $"{fileType} {byteLength} B";
        }

        return $"{byteLength} B";
    }

    private static string FormatItems(int count, string name) =>
        count == 1 ? $"1 {name}" : $"{count} {name}s";

    private static string FormatAnimationInfo(AnimationAsset anim)
    {
        if (anim.Times == null || anim.Times.Count == 0)
            return string.Empty;

        return $"{anim.Times[^1]:F3} seconds";
    }

    private static string FormatPickupInfo(PickupAsset pkup, Func<uint, string> formatId)
    {
        uint pickupHash = pkup.PickupHash;
        if (Enum.IsDefined((PickupReference)pickupHash))
            return ((PickupReference)pickupHash).ToString().Replace('_', ' ');

        uint resolvedModel = SceneStateService.Default.TryGetPickupModel(pickupHash, out uint modelId) && modelId != 0
            ? modelId
            : pickupHash;
        return formatId(resolvedModel);
    }

    private static string FormatInPickupInfo(INPickupDynamicAsset inPickup, Func<uint, string> formatId)
    {
        uint typeHash = inPickup.Physical.TypeHash;
        uint resolvedId = AssetTPIK.tpikEntries.TryGetValue(typeHash, out var entry)
            ? entry.Model
            : typeHash;
        return $"game_object:IN_pickup {formatId(resolvedId)}";
    }

    private static string FormatPlatformSubtype(PlatformType platformType) => platformType switch
    {
        PlatformType.Falling => nameof(PlatType.FallingPlatform),
        PlatformType.ForwardReturn => nameof(PlatType.FR),
        PlatformType.Breakaway => nameof(PlatType.BreakawayPlatform),
        _ => platformType.ToString()
    };

    private static string FormatButtonSubtype(ButtonAsset.ButtonKind buttonKind) => buttonKind switch
    {
        ButtonAsset.ButtonKind.Latching => nameof(ButnActMethod.Button),
        ButtonAsset.ButtonKind.PressurePlate => nameof(ButnActMethod.PressurePlate),
        _ => buttonKind.ToString()
    };

    private static string DefaultFormatAssetId(uint assetId) => $"0x{assetId:X8}";
}
