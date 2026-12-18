using EvilHop.Assets;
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
}
