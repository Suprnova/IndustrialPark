using EvilHop.Assets;
using System;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Archives;

public sealed class EvilHopSpatialScaleHandler : IEvilHopScaleHandler
{
    public bool CanScale(Archive archive, AssetHost host) =>
        host.EvilHopAsset is VolumeAsset or TriggerAsset or MovePointAsset or SoundFXAsset
            or SoundEffectAsset or BoulderAsset or SoundGroupAsset or PickupAsset;

    public bool TryApplyScale(AssetHost assetHost, EvilHopScaleContext context)
    {
        var evil = assetHost.EvilHopAsset;
        var numFactor = context.NumFactor;
        var singleFactor = context.SingleFactor;

        if (evil is TriggerAsset trigger)
        {
            if (trigger.Kind != TriggerAsset.Shape.Box)
            {
                trigger.TriggerPosition0 *= numFactor;
                trigger.TriggerPosition1 = new NumVector3(
                    trigger.TriggerPosition1.X * singleFactor,
                    trigger.TriggerPosition1.Y * singleFactor,
                    trigger.TriggerPosition1.Z);
            }
            else
            {
                var p0 = trigger.TriggerPosition0 * numFactor;
                var p1 = trigger.TriggerPosition1 * numFactor;
                trigger.TriggerPosition0 = new NumVector3(
                    MathF.Min(p0.X, p1.X),
                    MathF.Min(p0.Y, p1.Y),
                    MathF.Min(p0.Z, p1.Z));
                trigger.TriggerPosition1 = new NumVector3(
                    MathF.Max(p0.X, p1.X),
                    MathF.Max(p0.Y, p1.Y),
                    MathF.Max(p0.Z, p1.Z));
                trigger.Position *= numFactor;
            }
            return true;
        }

        if (evil is VolumeAsset volume)
        {
            if (volume.Shape == null)
                return false;

            volume.Shape.Center *= numFactor;
            if (volume.Shape is VolumeAsset.Bound.Box box)
            {
                var lower = box.Lower * numFactor;
                var upper = box.Upper * numFactor;
                box.Lower = new NumVector3(
                    MathF.Min(lower.X, upper.X),
                    MathF.Min(lower.Y, upper.Y),
                    MathF.Min(lower.Z, upper.Z));
                box.Upper = new NumVector3(
                    MathF.Max(lower.X, upper.X),
                    MathF.Max(lower.Y, upper.Y),
                    MathF.Max(lower.Z, upper.Z));
            }
            else if (volume.Shape is VolumeAsset.Bound.Sphere sphere)
            {
                sphere.Radius *= singleFactor;
            }
            else if (volume.Shape is VolumeAsset.Bound.Cylinder cylinder)
            {
                cylinder.Radius *= singleFactor;
                cylinder.Height *= context.Factor.Y;
            }
            return true;
        }

        if (evil is MovePointAsset mvpt)
        {
            mvpt.Position *= numFactor;
            if (mvpt.ZoneRadius != -1)
                mvpt.ZoneRadius *= singleFactor;
            if (mvpt.ArenaRadius != -1)
                mvpt.ArenaRadius *= singleFactor;
            return true;
        }

        if (evil is SoundFXAsset sfx)
        {
            sfx.Position *= numFactor;
            sfx.OuterRadius *= singleFactor;
            sfx.InnerRadius *= singleFactor;
            return true;
        }

        if (evil is SoundEffectAsset soundEffect)
        {
            soundEffect.Position *= numFactor;
            return true;
        }

        if (evil is BoulderAsset boulder)
        {
            boulder.Position *= numFactor;
            boulder.Scale *= numFactor;
            boulder.OuterRadius *= singleFactor;
            boulder.InnerRadius *= singleFactor;
            return true;
        }

        if (evil is SoundGroupAsset sgrp)
        {
            sgrp.OuterRadius *= singleFactor;
            sgrp.InnerRadius *= singleFactor;
            return true;
        }

        if (evil is PickupAsset pkup)
        {
            pkup.Position *= numFactor;
            return true;
        }

        return false;
    }
}
