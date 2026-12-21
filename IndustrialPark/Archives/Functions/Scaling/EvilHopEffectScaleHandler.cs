using EvilHop.Assets;

namespace IndustrialPark.Archives;

public sealed class EvilHopEffectScaleHandler : IEvilHopScaleHandler
{
    public bool CanScale(Archive archive, AssetHost host) =>
        host.EvilHopAsset is EffectFlamethrowerDynamicAsset or EffectLightDynamicAsset
            or EffectLightningDynamicAsset or EffectParticleGeneratorDynamicAsset
            or EffectRumbleSphericalEmitterDynamicAsset or EffectScreenWarpDynamicAsset
            or EffectSmokeEmitterDynamicAsset or EffectSparkEmitterDynamicAsset
            or FlameEmitterDynamicAsset;

    public bool TryApplyScale(AssetHost assetHost, EvilHopScaleContext context)
    {
        var evil = assetHost.EvilHopAsset;
        var numFactor = context.NumFactor;
        var singleFactor = context.SingleFactor;

        if (evil is EffectFlamethrowerDynamicAsset flamethrower)
        {
            flamethrower.Physical.Position *= numFactor;
            return true;
        }

        if (evil is EffectLightDynamicAsset effectLight)
        {
            effectLight.Physical.Center *= numFactor;
            effectLight.Physical.Radius *= singleFactor;
            return true;
        }

        if (evil is EffectLightningDynamicAsset lightning)
        {
            lightning.Physical.StartPosition *= numFactor;
            lightning.Physical.EndPosition *= numFactor;
            return true;
        }

        if (evil is EffectParticleGeneratorDynamicAsset particleGenerator)
        {
            particleGenerator.Physical.Location *= numFactor;
            return true;
        }

        if (evil is EffectRumbleSphericalEmitterDynamicAsset rumble)
        {
            rumble.Physical.Position *= numFactor;
            rumble.Physical.Radius *= singleFactor;
            return true;
        }

        if (evil is EffectScreenWarpDynamicAsset screenWarp)
        {
            screenWarp.Physical.Position *= numFactor;
            screenWarp.Physical.Radius *= singleFactor;
            return true;
        }

        if (evil is EffectSmokeEmitterDynamicAsset smokeEmitter)
        {
            smokeEmitter.Physical.Location *= numFactor;
            return true;
        }

        if (evil is EffectSparkEmitterDynamicAsset sparkEmitter)
        {
            sparkEmitter.Physical.Position *= numFactor;
            return true;
        }

        if (evil is FlameEmitterDynamicAsset flameEmitter)
        {
            flameEmitter.Physical.Location *= numFactor;
            return true;
        }

        return false;
    }
}
