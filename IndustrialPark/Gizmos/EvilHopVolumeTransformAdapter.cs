using EvilHop.Assets;
using IndustrialPark.Archives;
using SharpDX;
using System;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Gizmos;

internal sealed class EvilHopVolumeTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly VolumeAsset volume;

    public EvilHopVolumeTransformAdapter(AssetHost host, VolumeAsset volume)
        : base(host)
    {
        this.volume = volume ?? throw new ArgumentNullException(nameof(volume));
    }

    public override bool CanMove =>
        volume.Shape is VolumeAsset.Bound.Box or VolumeAsset.Bound.Sphere or VolumeAsset.Bound.Cylinder;

    public override bool HasBoxBounds => volume.Shape is VolumeAsset.Bound.Box;

    public override Vector3 Position
    {
        get => volume.Shape switch
        {
            VolumeAsset.Bound.Box box => (ToSharp(box.Lower) + ToSharp(box.Upper)) * 0.5f,
            VolumeAsset.Bound.Sphere sphere => ToSharp(sphere.Center),
            VolumeAsset.Bound.Cylinder cylinder => ToSharp(cylinder.Center),
            _ => Vector3.Zero
        };
        set
        {
            var num = ToNumerics(value);
            switch (volume.Shape)
            {
                case VolumeAsset.Bound.Box box:
                {
                    NumVector3 midpoint = (box.Lower + box.Upper) * 0.5f;
                    NumVector3 delta = num - midpoint;
                    box.Lower += delta;
                    box.Upper += delta;
                    box.Center = (box.Lower + box.Upper) * 0.5f;
                    break;
                }
                case VolumeAsset.Bound.Sphere sphere:
                    sphere.Center = num;
                    break;
                case VolumeAsset.Bound.Cylinder cylinder:
                    cylinder.Center = num;
                    break;
            }
        }
    }

    public override Vector3 GetScaleGizmoPosition()
    {
        if (volume.Shape is VolumeAsset.Bound.Box box)
        {
            var min = Vector3.Min(ToSharp(box.Lower), ToSharp(box.Upper));
            var max = Vector3.Max(ToSharp(box.Lower), ToSharp(box.Upper));
            return (min + max) * 0.5f;
        }

        return Position;
    }

    public override (Vector3 Minimum, Vector3 Maximum) BoxBounds =>
        volume.Shape is VolumeAsset.Bound.Box box
            ? (
                Vector3.Min(ToSharp(box.Lower), ToSharp(box.Upper)),
                Vector3.Max(ToSharp(box.Lower), ToSharp(box.Upper)))
            : (Vector3.Zero, Vector3.Zero);

    public override void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB)
    {
        if (volume.Shape is not VolumeAsset.Bound.Box box)
            return;

        float newMin = MathF.Min(boundA, boundB);
        float newMax = MathF.Max(boundA, boundB);
        var min = box.Lower;
        var max = box.Upper;
        ApplyAxisBounds(ref min, ref max, axis, newMin, newMax);
        box.Lower = min;
        box.Upper = max;
        box.Center = (box.Lower + box.Upper) * 0.5f;
    }

    public override BoundingBox GetFallbackBoundingBox()
    {
        if (HasBoxBounds)
        {
            var (min, max) = BoxBounds;
            return new BoundingBox(min, max);
        }

        if (volume.Shape is VolumeAsset.Bound.Sphere sphere)
            return BoundingBox.FromSphere(new BoundingSphere(ToSharp(sphere.Center), sphere.Radius));

        if (volume.Shape is VolumeAsset.Bound.Cylinder cylinder)
        {
            var center = ToSharp(cylinder.Center);
            var extents = new Vector3(
                MathF.Abs(cylinder.Radius),
                MathF.Abs(cylinder.Height),
                MathF.Abs(cylinder.Radius));
            return new BoundingBox(center - extents, center + extents);
        }

        return base.GetFallbackBoundingBox();
    }
}
