using EvilHop.Assets;
using EvilHop.Common;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.Archives;

/// <summary>
/// Synchronizes writable physical discriminator bytes on polymorphic EvilHop effect dynamics
/// (such as <see cref="EffectParticleGeneratorDynamicAsset"/>) from their active concrete subtypes.
/// </summary>
internal static class EvilHopEffectDynamicSync
{
    internal static bool TryGetAttachType(EffectParticleGeneratorDynamicAsset.AttachData attach, out byte attachType)
    {
        switch (attach)
        {
            case EffectParticleGeneratorDynamicAsset.AttachData.Fixed:
                attachType = 0;
                return true;
            case EffectParticleGeneratorDynamicAsset.AttachData.Entity:
                attachType = 1;
                return true;
            case EffectParticleGeneratorDynamicAsset.AttachData.EntityTag:
                attachType = 2;
                return true;
            default:
                attachType = 0;
                return false;
        }
    }

    internal static bool TryGetMotionType(EffectParticleGeneratorDynamicAsset.MotionData motion, out byte motionType)
    {
        switch (motion)
        {
            case EffectParticleGeneratorDynamicAsset.MotionData.None:
                motionType = 0;
                return true;
            case EffectParticleGeneratorDynamicAsset.MotionData.Spiral:
                motionType = 1;
                return true;
            default:
                motionType = 0;
                return false;
        }
    }

    internal static bool TryGetVolumeType(EffectParticleGeneratorDynamicAsset.VolumeData volume, out byte volumeType)
    {
        switch (volume)
        {
            case EffectParticleGeneratorDynamicAsset.VolumeData.Point:
                volumeType = 0;
                return true;
            case EffectParticleGeneratorDynamicAsset.VolumeData.Sphere:
                volumeType = 1;
                return true;
            case EffectParticleGeneratorDynamicAsset.VolumeData.Circle:
                volumeType = 2;
                return true;
            case EffectParticleGeneratorDynamicAsset.VolumeData.Line:
                volumeType = 3;
                return true;
            case EffectParticleGeneratorDynamicAsset.VolumeData.Model:
                volumeType = 4;
                return true;
            case EffectParticleGeneratorDynamicAsset.VolumeData.Box:
                volumeType = 5;
                return true;
            default:
                volumeType = 0;
                return false;
        }
    }

    internal static bool TryGetSystemType(EffectParticleGeneratorDynamicAsset.SystemSettings settings, out byte systemType)
    {
        switch (settings)
        {
            case EffectParticleGeneratorDynamicAsset.SystemSettings.Dummy:
                systemType = 0;
                return true;
            case EffectParticleGeneratorDynamicAsset.SystemSettings.Waterfall:
                systemType = 1;
                return true;
            case EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallMist:
                systemType = 2;
                return true;
            case EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallSplash:
                systemType = 3;
                return true;
            case EffectParticleGeneratorDynamicAsset.SystemSettings.Snow:
                systemType = 4;
                return true;
            case EffectParticleGeneratorDynamicAsset.SystemSettings.Rain:
                systemType = 5;
                return true;
            case EffectParticleGeneratorDynamicAsset.SystemSettings.EarthDust:
                systemType = 6;
                return true;
            case EffectParticleGeneratorDynamicAsset.SystemSettings.Pop:
                systemType = 7;
                return true;
            case EffectParticleGeneratorDynamicAsset.SystemSettings.BurrowKickup:
                systemType = 8;
                return true;
            case EffectParticleGeneratorDynamicAsset.SystemSettings.Puffer:
                systemType = 9;
                return true;
            default:
                systemType = 0;
                return false;
        }
    }

    /// <summary>
    /// Updates <see cref="EffectParticleGeneratorDynamicAsset.Physical"/> discriminator bytes
    /// (<c>AttachType</c>, <c>MotionType</c>, <c>VolumeType</c>, <c>SystemType</c>) from any
    /// non-null concrete subtype assigned to the asset. Null properties leave their corresponding
    /// discriminator byte unchanged.
    /// </summary>
    internal static void SyncParticleGeneratorDiscriminators(EvilAsset asset)
    {
        if (asset is not EffectParticleGeneratorDynamicAsset pg)
            return;

        var physical = pg.Physical;
        if (TryGetAttachType(pg.Attach, out byte attachType))
            physical.AttachType = attachType;
        if (TryGetMotionType(pg.Motion, out byte motionType))
            physical.MotionType = motionType;
        if (TryGetVolumeType(pg.Volume, out byte volumeType))
            physical.VolumeType = volumeType;
        if (TryGetSystemType(pg.Settings, out byte systemType))
            physical.SystemType = systemType;
    }

    internal static bool TryGetPlatformType(Motion motion, out PlatformType platformType)
    {
        switch (motion)
        {
            case EntityMotion.ExtendRetract:
                platformType = PlatformType.ExtendRetract;
                return true;
            case EntityMotion.Orbit:
                platformType = PlatformType.Orbit;
                return true;
            case EntityMotion.Spline:
                platformType = PlatformType.Spline;
                return true;
            case EntityMotion.MovePoint:
                platformType = PlatformType.MovePoint;
                return true;
            case EntityMotion.Mechanism:
                platformType = PlatformType.Mechanism;
                return true;
            case EntityMotion.Pendulum:
                platformType = PlatformType.Pendulum;
                return true;
            case PlatformMotion.ConveyorBelt:
                platformType = PlatformType.ConveyorBelt;
                return true;
            case PlatformMotion.Falling:
                platformType = PlatformType.Falling;
                return true;
            case PlatformMotion.ForwardReturn:
                platformType = PlatformType.ForwardReturn;
                return true;
            case PlatformMotion.Breakaway:
                platformType = PlatformType.Breakaway;
                return true;
            case PlatformMotion.Springboard:
                platformType = PlatformType.Springboard;
                return true;
            case PlatformMotion.TeeterTotter:
                platformType = PlatformType.TeeterTotter;
                return true;
            case PlatformMotion.Paddle:
                platformType = PlatformType.Paddle;
                return true;
            case PlatformMotion.FullyManipulable:
                platformType = PlatformType.FullyManipulable;
                return true;
            default:
                platformType = default;
                return false;
        }
    }

    internal static bool IsCompatibleParticleEmitterKind(ParticleEmitterAsset.ShapeKind kind, ParticleEmitterShape shape) =>
        (kind, shape) switch
        {
            (ParticleEmitterAsset.ShapeKind.Point, ParticleEmitterShape.Point) => true,
            (ParticleEmitterAsset.ShapeKind.CircleEdge or ParticleEmitterAsset.ShapeKind.Circle or ParticleEmitterAsset.ShapeKind.OCircleEdge or ParticleEmitterAsset.ShapeKind.OCircle, ParticleEmitterShape.Circle) => true,
            (ParticleEmitterAsset.ShapeKind.RectEdge or ParticleEmitterAsset.ShapeKind.Rect, ParticleEmitterShape.Rectangle) => true,
            (ParticleEmitterAsset.ShapeKind.Line, ParticleEmitterShape.Line) => true,
            (ParticleEmitterAsset.ShapeKind.Volume, ParticleEmitterShape.Volume) => true,
            (ParticleEmitterAsset.ShapeKind.SphereEdge1 or ParticleEmitterAsset.ShapeKind.Sphere or ParticleEmitterAsset.ShapeKind.SphereEdge2 or ParticleEmitterAsset.ShapeKind.SphereEdge3, ParticleEmitterShape.Sphere) => true,
            (ParticleEmitterAsset.ShapeKind.OffsetPoint, ParticleEmitterShape.OffsetPoint) => true,
            (ParticleEmitterAsset.ShapeKind.VCylEdge, ParticleEmitterShape.Cylinder) => true,
            (ParticleEmitterAsset.ShapeKind.EntityBone, ParticleEmitterShape.EntityBone) => true,
            (ParticleEmitterAsset.ShapeKind.EntityBound, ParticleEmitterShape.EntityBound) => true,
            _ => false
        };

    internal static bool TryGetDefaultParticleEmitterKind(ParticleEmitterShape shape, out ParticleEmitterAsset.ShapeKind kind)
    {
        switch (shape)
        {
            case ParticleEmitterShape.Point:
                kind = ParticleEmitterAsset.ShapeKind.Point;
                return true;
            case ParticleEmitterShape.Circle:
                kind = ParticleEmitterAsset.ShapeKind.Circle;
                return true;
            case ParticleEmitterShape.Rectangle:
                kind = ParticleEmitterAsset.ShapeKind.Rect;
                return true;
            case ParticleEmitterShape.Line:
                kind = ParticleEmitterAsset.ShapeKind.Line;
                return true;
            case ParticleEmitterShape.Volume:
                kind = ParticleEmitterAsset.ShapeKind.Volume;
                return true;
            case ParticleEmitterShape.Sphere:
                kind = ParticleEmitterAsset.ShapeKind.Sphere;
                return true;
            case ParticleEmitterShape.OffsetPoint:
                kind = ParticleEmitterAsset.ShapeKind.OffsetPoint;
                return true;
            case ParticleEmitterShape.Cylinder:
                kind = ParticleEmitterAsset.ShapeKind.VCylEdge;
                return true;
            case ParticleEmitterShape.EntityBone:
                kind = ParticleEmitterAsset.ShapeKind.EntityBone;
                return true;
            case ParticleEmitterShape.EntityBound:
                kind = ParticleEmitterAsset.ShapeKind.EntityBound;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    internal static bool TryCreateParticleEmitterShapeForKind(ParticleEmitterAsset.ShapeKind kind, out ParticleEmitterShape shape)
    {
        switch (kind)
        {
            case ParticleEmitterAsset.ShapeKind.Point:
                shape = new ParticleEmitterShape.Point();
                return true;
            case ParticleEmitterAsset.ShapeKind.CircleEdge:
            case ParticleEmitterAsset.ShapeKind.Circle:
            case ParticleEmitterAsset.ShapeKind.OCircleEdge:
            case ParticleEmitterAsset.ShapeKind.OCircle:
                shape = new ParticleEmitterShape.Circle();
                return true;
            case ParticleEmitterAsset.ShapeKind.RectEdge:
            case ParticleEmitterAsset.ShapeKind.Rect:
                shape = new ParticleEmitterShape.Rectangle();
                return true;
            case ParticleEmitterAsset.ShapeKind.Line:
                shape = new ParticleEmitterShape.Line();
                return true;
            case ParticleEmitterAsset.ShapeKind.Volume:
                shape = new ParticleEmitterShape.Volume();
                return true;
            case ParticleEmitterAsset.ShapeKind.SphereEdge1:
            case ParticleEmitterAsset.ShapeKind.Sphere:
            case ParticleEmitterAsset.ShapeKind.SphereEdge2:
            case ParticleEmitterAsset.ShapeKind.SphereEdge3:
                shape = new ParticleEmitterShape.Sphere();
                return true;
            case ParticleEmitterAsset.ShapeKind.OffsetPoint:
                shape = new ParticleEmitterShape.OffsetPoint();
                return true;
            case ParticleEmitterAsset.ShapeKind.VCylEdge:
                shape = new ParticleEmitterShape.Cylinder();
                return true;
            case ParticleEmitterAsset.ShapeKind.EntityBone:
                shape = new ParticleEmitterShape.EntityBone();
                return true;
            case ParticleEmitterAsset.ShapeKind.EntityBound:
                shape = new ParticleEmitterShape.EntityBound();
                return true;
            default:
                shape = null;
                return false;
        }
    }

    internal static void SyncPlatformDiscriminator(PlatformAsset platform)
    {
        if (platform == null)
            return;

        if (TryGetPlatformType(platform.Motion, out PlatformType platformType))
            platform.Physical.PlatformType = platformType;
    }

    internal static void SyncParticleEmitterKindFromShape(ParticleEmitterAsset emitter)
    {
        if (emitter?.Shape == null)
            return;

        if (!IsCompatibleParticleEmitterKind(emitter.Kind, emitter.Shape) &&
            TryGetDefaultParticleEmitterKind(emitter.Shape, out ParticleEmitterAsset.ShapeKind defaultKind))
        {
            emitter.Kind = defaultKind;
        }
    }

    internal static void SyncParticleEmitterShapeFromKind(ParticleEmitterAsset emitter)
    {
        if (emitter == null)
            return;

        if (emitter.Shape != null && IsCompatibleParticleEmitterKind(emitter.Kind, emitter.Shape))
            return;

        if (TryCreateParticleEmitterShapeForKind(emitter.Kind, out ParticleEmitterShape shape))
            emitter.Shape = shape;
    }

    internal static bool TryGetLaserBeamColorAnimType(LaserBeamDynamicAsset.ColorAnimationData colorAnimation, out byte colorAnimType)
    {
        switch (colorAnimation)
        {
            case LaserBeamDynamicAsset.ColorAnimationData.None:
                colorAnimType = 0;
                return true;
            case LaserBeamDynamicAsset.ColorAnimationData.Pulse:
                colorAnimType = 1;
                return true;
            case LaserBeamDynamicAsset.ColorAnimationData.Flicker:
                colorAnimType = 2;
                return true;
            default:
                colorAnimType = 0;
                return false;
        }
    }

    internal static void SyncLaserBeamDiscriminator(LaserBeamDynamicAsset laserBeam)
    {
        if (laserBeam == null)
            return;

        if (TryGetLaserBeamColorAnimType(laserBeam.ColorAnimation, out byte colorAnimType))
            laserBeam.Physical.ColorAnimType = colorAnimType;
    }

    internal static bool UsesLegacyAnimationTableSoundEffect(GameVersion game) =>
        game is GameVersion.BFBB or GameVersion.N100F;

    internal static bool IsCompatibleAnimationTableEffectKind(
        AnimationTableAsset.EffectKind kind,
        AnimationTableAsset.EffectData data,
        GameVersion? game = null)
    {
        if (game.HasValue)
        {
            if (UsesLegacyAnimationTableSoundEffect(game.Value))
            {
                return (kind, data) switch
                {
                    (AnimationTableAsset.EffectKind.Sound, AnimationTableAsset.EffectData.Sound) => true,
                    (AnimationTableAsset.EffectKind.SoundGroup, AnimationTableAsset.EffectData.Raw) => true,
                    (AnimationTableAsset.EffectKind.None, AnimationTableAsset.EffectData.Raw) => true,
                    (_, AnimationTableAsset.EffectData.Raw) when kind is not AnimationTableAsset.EffectKind.Sound => true,
                    _ => false
                };
            }

            return (kind, data) switch
            {
                (AnimationTableAsset.EffectKind.Sound, AnimationTableAsset.EffectData.SoundGroup) => true,
                (AnimationTableAsset.EffectKind.SoundGroup, AnimationTableAsset.EffectData.SoundGroup) => true,
                (AnimationTableAsset.EffectKind.None, AnimationTableAsset.EffectData.Raw) => true,
                (_, AnimationTableAsset.EffectData.Raw) when kind is not (AnimationTableAsset.EffectKind.Sound or AnimationTableAsset.EffectKind.SoundGroup) => true,
                _ => false
            };
        }

        return (kind, data) switch
        {
            (AnimationTableAsset.EffectKind.Sound, AnimationTableAsset.EffectData.Sound) => true,
            (AnimationTableAsset.EffectKind.Sound, AnimationTableAsset.EffectData.SoundGroup) => true,
            (AnimationTableAsset.EffectKind.SoundGroup, AnimationTableAsset.EffectData.SoundGroup) => true,
            (AnimationTableAsset.EffectKind.None, AnimationTableAsset.EffectData.Raw) => true,
            (_, AnimationTableAsset.EffectData.Raw) when kind is not (AnimationTableAsset.EffectKind.Sound or AnimationTableAsset.EffectKind.SoundGroup) => true,
            _ => false
        };
    }

    internal static bool TryGetDefaultAnimationTableEffectKind(
        AnimationTableAsset.EffectData data,
        out AnimationTableAsset.EffectKind kind)
    {
        switch (data)
        {
            case AnimationTableAsset.EffectData.Sound:
                kind = AnimationTableAsset.EffectKind.Sound;
                return true;
            case AnimationTableAsset.EffectData.SoundGroup:
                kind = AnimationTableAsset.EffectKind.SoundGroup;
                return true;
            case AnimationTableAsset.EffectData.Raw:
                kind = AnimationTableAsset.EffectKind.None;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    internal static bool TryCreateAnimationTableEffectDataForKind(
        AnimationTableAsset.EffectKind kind,
        out AnimationTableAsset.EffectData data,
        GameVersion? game = null)
    {
        if (game.HasValue)
        {
            bool usesLegacySound = UsesLegacyAnimationTableSoundEffect(game.Value);
            data = kind switch
            {
                AnimationTableAsset.EffectKind.Sound => usesLegacySound
                    ? new AnimationTableAsset.EffectData.Sound()
                    : new AnimationTableAsset.EffectData.SoundGroup(),
                AnimationTableAsset.EffectKind.SoundGroup => usesLegacySound
                    ? new AnimationTableAsset.EffectData.Raw()
                    : new AnimationTableAsset.EffectData.SoundGroup(),
                _ => new AnimationTableAsset.EffectData.Raw()
            };
            return true;
        }

        switch (kind)
        {
            case AnimationTableAsset.EffectKind.Sound:
                data = new AnimationTableAsset.EffectData.Sound();
                return true;
            case AnimationTableAsset.EffectKind.SoundGroup:
                data = new AnimationTableAsset.EffectData.SoundGroup();
                return true;
            default:
                data = new AnimationTableAsset.EffectData.Raw();
                return true;
        }
    }

    internal static void SyncAnimationTableEffectKindFromData(
        AnimationTableAsset.Effect effect,
        GameVersion? game = null)
    {
        if (effect?.Data == null)
            return;

        if (!IsCompatibleAnimationTableEffectKind(effect.Kind, effect.Data, game) &&
            TryGetDefaultAnimationTableEffectKind(effect.Data, out AnimationTableAsset.EffectKind defaultKind))
        {
            effect.Kind = defaultKind;
        }
    }

    internal static void SyncAnimationTableEffectDataFromKind(
        AnimationTableAsset.Effect effect,
        GameVersion? game = null)
    {
        if (effect == null)
            return;

        if (effect.Data != null && IsCompatibleAnimationTableEffectKind(effect.Kind, effect.Data, game))
            return;

        if (TryCreateAnimationTableEffectDataForKind(effect.Kind, out AnimationTableAsset.EffectData data, game))
            effect.Data = data;
    }

    internal static void SyncAnimationTableDiscriminators(
        AnimationTableAsset animTable,
        GameVersion? game = null)
    {
        if (animTable?.States == null)
            return;

        foreach (AnimationTableAsset.State state in animTable.States)
        {
            if (state?.Effects == null)
                continue;

            foreach (AnimationTableAsset.Effect effect in state.Effects)
                SyncAnimationTableEffectKindFromData(effect, game);
        }
    }

    /// <summary>
    /// Synchronizes writable discriminators on polymorphic EvilHop assets
    /// (<see cref="EffectParticleGeneratorDynamicAsset"/>, <see cref="PlatformAsset"/>,
    /// <see cref="ParticleEmitterAsset"/>, <see cref="LaserBeamDynamicAsset"/>, and
    /// <see cref="AnimationTableAsset"/>) from their active concrete subtypes before serialization.
    /// Null polymorphic properties leave their corresponding discriminators unchanged.
    /// </summary>
    internal static void SyncPolymorphicDiscriminators(EvilAsset asset, GameVersion? game = null)
    {
        switch (asset)
        {
            case EffectParticleGeneratorDynamicAsset:
                SyncParticleGeneratorDiscriminators(asset);
                break;
            case PlatformAsset platform:
                SyncPlatformDiscriminator(platform);
                break;
            case ParticleEmitterAsset emitter:
                SyncParticleEmitterKindFromShape(emitter);
                break;
            case LaserBeamDynamicAsset laserBeam:
                SyncLaserBeamDiscriminator(laserBeam);
                break;
            case AnimationTableAsset animTable:
                SyncAnimationTableDiscriminators(animTable, game);
                break;
        }
    }
}
