using EvilHop.Assets;
using IndustrialPark.Archives;
using SharpDX;
using System;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Gizmos;

internal sealed class EvilHopEntityTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly EvilHop.Assets.EntityAsset entity;

    public EvilHopEntityTransformAdapter(AssetHost host, EvilHop.Assets.EntityAsset entity)
        : base(host)
    {
        this.entity = entity ?? throw new ArgumentNullException(nameof(entity));
    }

    public override bool CanRotate => true;
    public override bool CanScale => true;
    public override bool IsUiAsset => entity is UIAsset or UIFontAsset;

    public override Vector3 Position
    {
        get => ToSharp(entity.Position);
        set => entity.Position = ToNumerics(value);
    }

    public override Vector3 RotationEulerDegrees
    {
        get => RadiansToDegrees(entity.Angle);
        set => entity.Angle = DegreesToRadians(value);
    }

    public override Vector3 Scale
    {
        get => ToSharp(entity.Scale);
        set => entity.Scale = ToNumerics(value);
    }
}

internal sealed class EvilHopTriggerTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly TriggerAsset trigger;

    public EvilHopTriggerTransformAdapter(AssetHost host, TriggerAsset trigger)
        : base(host)
    {
        this.trigger = trigger ?? throw new ArgumentNullException(nameof(trigger));
    }

    public override bool CanRotate => true;
    public override bool CanScale => true;
    public override bool HasBoxBounds => trigger.Kind == TriggerAsset.Shape.Box;
    public override bool SyncTriggerMinimumWithPosition => trigger.Kind != TriggerAsset.Shape.Box;

    public override Vector3 Position
    {
        get => ToSharp(trigger.Position);
        set => trigger.Position = ToNumerics(value);
    }

    public override Vector3 RotationEulerDegrees
    {
        get => RadiansToDegrees(trigger.Angle);
        set => trigger.Angle = DegreesToRadians(value);
    }

    public override Vector3 Scale
    {
        get => trigger.Kind switch
        {
            TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere => new Vector3(trigger.TriggerPosition1.X),
            TriggerAsset.Shape.Cylinder => new Vector3(trigger.TriggerPosition1.X, trigger.TriggerPosition1.Y, trigger.TriggerPosition1.X),
            _ => ToSharp(trigger.Scale)
        };
        set
        {
            switch (trigger.Kind)
            {
                case TriggerAsset.Shape.Sphere:
                case TriggerAsset.Shape.VSphere:
                {
                    float currentRadius = trigger.TriggerPosition1.X;
                    float nextRadius = MathF.Max(0f, ResolveUniformScaleDelta(currentRadius, value));
                    trigger.TriggerPosition1 = new NumVector3(nextRadius, trigger.TriggerPosition1.Y, trigger.TriggerPosition1.Z);
                    trigger.Scale = new NumVector3(nextRadius, nextRadius, nextRadius);
                    break;
                }
                case TriggerAsset.Shape.Cylinder:
                {
                    float currentRadius = trigger.TriggerPosition1.X;
                    float nextRadius = MathF.Max(0f, MathF.Abs(value.X - currentRadius) > 1e-6f ? value.X : value.Z);
                    float nextHeight = MathF.Max(0f, value.Y);
                    trigger.TriggerPosition1 = new NumVector3(nextRadius, nextHeight, trigger.TriggerPosition1.Z);
                    trigger.Scale = new NumVector3(nextRadius, nextHeight, nextRadius);
                    break;
                }
                default:
                    trigger.Scale = ToNumerics(value);
                    break;
            }
        }
    }

    public override (Vector3 Minimum, Vector3 Maximum) BoxBounds =>
        trigger.Kind == TriggerAsset.Shape.Box
            ? (
                Vector3.Min(ToSharp(trigger.TriggerPosition0), ToSharp(trigger.TriggerPosition1)),
                Vector3.Max(ToSharp(trigger.TriggerPosition0), ToSharp(trigger.TriggerPosition1)))
            : (Vector3.Zero, Vector3.Zero);

    public override void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB)
    {
        if (trigger.Kind != TriggerAsset.Shape.Box)
            return;

        float newMin = MathF.Min(boundA, boundB);
        float newMax = MathF.Max(boundA, boundB);
        var min = trigger.TriggerPosition0;
        var max = trigger.TriggerPosition1;
        ApplyAxisBounds(ref min, ref max, axis, newMin, newMax);
        trigger.TriggerPosition0 = min;
        trigger.TriggerPosition1 = max;
    }

    public override void SetTriggerMinimumAxis(GizmoType axis, float value)
    {
        var min = trigger.TriggerPosition0;
        switch (axis)
        {
            case GizmoType.X:
                min.X = value;
                break;
            case GizmoType.Y:
                min.Y = value;
                break;
            case GizmoType.Z:
                min.Z = value;
                break;
        }
        trigger.TriggerPosition0 = min;
    }

    public override void SetTriggerMinimum(Vector3 value) =>
        trigger.TriggerPosition0 = ToNumerics(value);
}
