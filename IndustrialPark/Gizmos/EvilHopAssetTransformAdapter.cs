using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Rendering;

namespace IndustrialPark.Gizmos;

public static class EvilHopAssetTransformAdapter
{
    public static IAssetTransformAdapter Create(AssetHost host, SceneStateService sceneState = null)
    {
        if (host == null || !host.IsEvilHopBacked || host.EvilHopAsset == null)
            return null;

        return host.EvilHopAsset switch
        {
            TriggerAsset trigger => new EvilHopTriggerTransformAdapter(host, trigger),
            EvilHop.Assets.EntityAsset entity => new EvilHopEntityTransformAdapter(host, entity),
            CameraAsset camera => new EvilHopCameraTransformAdapter(host, camera),
            VolumeAsset volume => new EvilHopVolumeTransformAdapter(host, volume),
            SoundFXAsset sfx => new EvilHopSoundTransformAdapter(host, sfx),
            MovePointAsset movePoint => new EvilHopMovePointTransformAdapter(host, movePoint, sceneState),
            MarkerAsset marker => new EvilHopMarkerTransformAdapter(host, marker),
            LightAsset light => new EvilHopLightTransformAdapter(host, light),
            SoundEffectAsset soundEffect => new EvilHopSoundEffectTransformAdapter(host, soundEffect),
            ZipLineAsset zipLine => new EvilHopZipLineTransformAdapter(host, zipLine),
            DuplicatorAsset duplicator => new EvilHopDuplicatorTransformAdapter(host, duplicator),
            EnemySBDynamicAsset enemy => new EvilHopEnemySBTransformAdapter(host, enemy),
            EnemyIN2DynamicAsset enemy => new EvilHopEnemySBTransformAdapter(host, enemy),
            EnemyRATSDynamicAsset enemy => new EvilHopEnemySBTransformAdapter(host, enemy),
            TrainCarDynamicAsset trainCar => new EvilHopEnemySBTransformAdapter(host, trainCar),
            CarryingCarryableObjectDynamicAsset carryable => new EvilHopEnemySBTransformAdapter(host, carryable),
            PointerDynamicAsset pointer => new EvilHopPointerTransformAdapter(host, pointer),
            RingDynamicAsset ring => new EvilHopRingTransformAdapter(host, ring),
            TeleportDynamicAsset teleport => new EvilHopTeleportTransformAdapter(host, teleport),
            FreezableObjectDynamicAsset freezable => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => freezable.Physical.Position,
                pos => freezable.Physical.Position = pos),
            INPickupDynamicAsset inPickup => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => inPickup.Physical.Position,
                pos => inPickup.Physical.Position = pos),
            InteractionSwitchLeverDynamicAsset lever => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => lever.Physical.Position,
                pos => lever.Physical.Position = pos,
                () => new System.Numerics.Vector3(lever.Physical.Yaw, 0f, 0f),
                rot => lever.Physical.Yaw = rot.X,
                rotationInDegrees: false,
                yawOnly: true),
            InterestPointerDynamicAsset interestPointer => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => interestPointer.Physical.Position,
                pos => interestPointer.Physical.Position = pos,
                () => new System.Numerics.Vector3(interestPointer.Physical.Yaw, interestPointer.Physical.Pitch, interestPointer.Physical.Roll),
                rot =>
                {
                    interestPointer.Physical.Yaw = rot.X;
                    interestPointer.Physical.Pitch = rot.Y;
                    interestPointer.Physical.Roll = rot.Z;
                },
                rotationInDegrees: true),
            CameraPresetDynamicAsset camPreset => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => camPreset.Physical.Location,
                pos => camPreset.Physical.Location = pos,
                () => new System.Numerics.Vector3(camPreset.Physical.Yaw, camPreset.Physical.Pitch, camPreset.Physical.Roll),
                rot =>
                {
                    camPreset.Physical.Yaw = rot.X;
                    camPreset.Physical.Pitch = rot.Y;
                    camPreset.Physical.Roll = rot.Z;
                },
                rotationInDegrees: false),
            ContextObjectSpringboardDynamicAsset springboard => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => springboard.Physical.Position,
                pos => springboard.Physical.Position = pos,
                () => new System.Numerics.Vector3(springboard.Physical.Yaw, springboard.Physical.Pitch, springboard.Physical.Roll),
                rot =>
                {
                    springboard.Physical.Yaw = rot.X;
                    springboard.Physical.Pitch = rot.Y;
                    springboard.Physical.Roll = rot.Z;
                },
                rotationInDegrees: false),
            VentDynamicAsset vent => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => vent.Physical.Location,
                pos => vent.Physical.Location = pos,
                () => vent.Physical.Direction,
                rot => vent.Physical.Direction = rot,
                rotationInDegrees: false),
            EffectFlamethrowerDynamicAsset flamethrower => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => flamethrower.Physical.Position,
                pos => flamethrower.Physical.Position = pos,
                () => flamethrower.Physical.Rotation,
                rot => flamethrower.Physical.Rotation = rot,
                rotationInDegrees: true),
            EffectLightDynamicAsset effectLight => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => effectLight.Physical.Center,
                pos => effectLight.Physical.Center = pos),
            EffectLightningDynamicAsset lightning => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => lightning.Physical.StartPosition,
                pos => lightning.Physical.StartPosition = pos),
            EffectParticleGeneratorDynamicAsset particleGenerator => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => particleGenerator.Physical.Location,
                pos => particleGenerator.Physical.Location = pos,
                () => new System.Numerics.Vector3(
                    particleGenerator.Physical.Yaw,
                    particleGenerator.Physical.Pitch,
                    particleGenerator.Physical.Roll),
                rot =>
                {
                    particleGenerator.Physical.Yaw = rot.X;
                    particleGenerator.Physical.Pitch = rot.Y;
                    particleGenerator.Physical.Roll = rot.Z;
                },
                rotationInDegrees: false),
            EffectRumbleSphericalEmitterDynamicAsset rumble => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => rumble.Physical.Position,
                pos => rumble.Physical.Position = pos),
            EffectScreenWarpDynamicAsset screenWarp => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => screenWarp.Physical.Position,
                pos => screenWarp.Physical.Position = pos),
            EffectSmokeEmitterDynamicAsset smokeEmitter => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => smokeEmitter.Physical.Location,
                pos => smokeEmitter.Physical.Location = pos,
                () => smokeEmitter.Physical.Direction,
                rot => smokeEmitter.Physical.Direction = rot,
                rotationInDegrees: false),
            EffectSparkEmitterDynamicAsset sparkEmitter => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => sparkEmitter.Physical.Position,
                pos => sparkEmitter.Physical.Position = pos),
            FlameEmitterDynamicAsset flameEmitter => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => flameEmitter.Physical.Location,
                pos => flameEmitter.Physical.Location = pos),
            HUDCompassObjectDynamicAsset compassObj => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => compassObj.Physical.Location,
                pos => compassObj.Physical.Location = pos),
            IncrediblesIconDynamicAsset icon => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => icon.Physical.Position,
                pos => icon.Physical.Position = pos,
                () => new System.Numerics.Vector3(icon.Physical.Yaw, icon.Physical.Pitch, icon.Physical.Roll),
                rot =>
                {
                    icon.Physical.Yaw = rot.X;
                    icon.Physical.Pitch = rot.Y;
                    icon.Physical.Roll = rot.Z;
                },
                rotationInDegrees: true),
            NPCCoverPointDynamicAsset coverPoint => new EvilHopSpatialDynaTransformAdapter(
                host,
                () => coverPoint.Physical.Location,
                pos => coverPoint.Physical.Location = pos,
                () => new System.Numerics.Vector3(
                    coverPoint.Physical.DirectionYaw,
                    coverPoint.Physical.DirectionPitch,
                    coverPoint.Physical.DirectionRoll),
                rot =>
                {
                    coverPoint.Physical.DirectionYaw = rot.X;
                    coverPoint.Physical.DirectionPitch = rot.Y;
                    coverPoint.Physical.DirectionRoll = rot.Z;
                },
                rotationInDegrees: true),
            DashTrackAsset or
            GrassMeshAsset or
            NavigationMeshAsset => new EvilHopNonMovableTransformAdapter(host),
            _ => null
        };
    }
}
