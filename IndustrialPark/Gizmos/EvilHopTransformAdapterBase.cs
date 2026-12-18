using IndustrialPark.Archives;
using SharpDX;
using System;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Gizmos;

internal abstract class EvilHopTransformAdapterBase : IAssetTransformAdapter
{
    private readonly AssetHost host;

    protected EvilHopTransformAdapterBase(AssetHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
    }

    public AssetHost Host => host;
    public uint AssetID => host.AssetID;

    public bool IsPositionable => true;

    public virtual bool CanMove => true;
    public virtual bool CanRotate => false;
    public virtual bool CanScale => false;
    public virtual bool HasBoxBounds => false;
    public virtual bool IsCamera => false;
    public virtual bool IsUiAsset => false;
    public virtual bool IsMarker => false;
    public virtual bool SyncTriggerMinimumWithPosition => false;

    public virtual uint LinkedMarkerAssetId => 0;

    public virtual bool TryGetLinkedMarkerHost(out AssetHost markerHost)
    {
        markerHost = null;
        return false;
    }

    public virtual TransformMovabilityCacheKey GetMovabilityCacheKey() =>
        new(CanMove, false, false, false, 0);

    public virtual void RefreshAttachmentState() { }

    public virtual Vector3 Position
    {
        get => Vector3.Zero;
        set { }
    }

    public virtual Vector3 GetScaleGizmoPosition() => Position;

    public virtual Vector3 RotationEulerDegrees
    {
        get => Vector3.Zero;
        set { }
    }

    public virtual Matrix GetRotationMatrix()
    {
        if (CanRotate)
        {
            var euler = RotationEulerDegrees;
            return GizmoPlacementCalculator.GetRotationMatrix(euler.X, euler.Y, euler.Z);
        }

        return Matrix.Identity;
    }

    public virtual (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation() =>
        (Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX);

    public virtual void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees) { }

    public virtual Vector3 Scale
    {
        get => Vector3.One;
        set { }
    }

    public virtual (Vector3 Minimum, Vector3 Maximum) BoxBounds => (Vector3.Zero, Vector3.Zero);

    public virtual void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB) { }

    public virtual void SetTriggerMinimumAxis(GizmoType axis, float value) { }

    public virtual void SetTriggerMinimum(Vector3 value) { }

    public virtual BoundingBox GetFallbackBoundingBox()
    {
        if (HasBoxBounds)
        {
            var (min, max) = BoxBounds;
            return new BoundingBox(min, max);
        }

        var pos = Position;
        return new BoundingBox(pos - new Vector3(0.5f), pos + new Vector3(0.5f));
    }

    protected static float ResolveUniformScaleDelta(float current, Vector3 target)
    {
        if (MathF.Abs(target.X - current) > 1e-6f)
            return target.X;
        if (MathF.Abs(target.Y - current) > 1e-6f)
            return target.Y;
        return target.Z;
    }

    protected static void ApplyAxisBounds(ref NumVector3 min, ref NumVector3 max, GizmoType axis, float newMin, float newMax)
    {
        switch (axis)
        {
            case GizmoType.X:
            case GizmoType.MinX:
            case GizmoType.ScaleX:
                min.X = newMin;
                max.X = newMax;
                break;
            case GizmoType.Y:
            case GizmoType.MinY:
            case GizmoType.ScaleY:
                min.Y = newMin;
                max.Y = newMax;
                break;
            case GizmoType.Z:
            case GizmoType.MinZ:
            case GizmoType.ScaleZ:
                min.Z = newMin;
                max.Z = newMax;
                break;
        }
    }

    protected static Vector3 ToSharp(NumVector3 v) => new(v.X, v.Y, v.Z);
    protected static NumVector3 ToNumerics(Vector3 v) => new(v.X, v.Y, v.Z);

    protected static Vector3 RadiansToDegrees(NumVector3 radians) => new(
        MathUtil.RadiansToDegrees(radians.X),
        MathUtil.RadiansToDegrees(radians.Y),
        MathUtil.RadiansToDegrees(radians.Z));

    protected static NumVector3 DegreesToRadians(Vector3 degrees) => new(
        MathUtil.DegreesToRadians(degrees.X),
        MathUtil.DegreesToRadians(degrees.Y),
        MathUtil.DegreesToRadians(degrees.Z));
}
