using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using Asset = IndustrialPark.Assets.Asset;
using EvilAsset = EvilHop.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Gizmos;

public interface IAssetTransformAdapter
{
    AssetHost Host { get; }
    uint AssetID { get; }

    bool IsPositionable { get; }
    bool CanMove { get; }
    bool CanRotate { get; }
    bool CanScale { get; }
    bool HasBoxBounds { get; }
    bool IsCamera { get; }
    bool IsUiAsset { get; }
    bool IsMarker { get; }
    bool SyncTriggerMinimumWithPosition { get; }

    Vector3 Position { get; set; }
    Vector3 GetScaleGizmoPosition();

    Vector3 RotationEulerDegrees { get; set; }
    Matrix GetRotationMatrix();

    (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation();
    void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees);

    Vector3 Scale { get; set; }

    (Vector3 Minimum, Vector3 Maximum) BoxBounds { get; }
    void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB);
    void SetTriggerMinimumAxis(GizmoType axis, float value);
    void SetTriggerMinimum(Vector3 value);

    BoundingBox GetFallbackBoundingBox();
}

public interface IAssetTransformAdapterFactory
{
    IAssetTransformAdapter CreateTransformAdapter(AssetHost host);
}

public sealed class DefaultAssetTransformAdapterFactory : IAssetTransformAdapterFactory
{
    public static DefaultAssetTransformAdapterFactory Instance { get; } = new();

    public IAssetTransformAdapter CreateTransformAdapter(AssetHost host)
    {
        if (host == null)
            return null;

        return host.IsEvilHopBacked
            ? EvilHopAssetTransformAdapter.Create(host)
            : LegacyAssetTransformAdapter.Create(host);
    }
}

public sealed class LegacyAssetTransformAdapter : IAssetTransformAdapter
{
    private readonly AssetHost host;
    private readonly Asset asset;

    private LegacyAssetTransformAdapter(AssetHost host, Asset asset)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.asset = asset ?? throw new ArgumentNullException(nameof(asset));
    }

    public static LegacyAssetTransformAdapter Create(AssetHost host)
    {
        if (host?.LegacyAsset == null)
            return null;

        Asset asset = host.LegacyAsset;
        if (asset is not IPositionableAsset &&
            asset is not IRotatableAsset &&
            asset is not IScalableAsset &&
            asset is not AssetCAM &&
            asset is not AssetVOLU)
        {
            return null;
        }

        return new LegacyAssetTransformAdapter(host, asset);
    }

    public AssetHost Host => host;
    public uint AssetID => host.AssetID;

    public bool IsPositionable => asset is IPositionableAsset;

    public bool CanMove => asset switch
    {
        AssetDTRK or AssetGRSM or AssetNGMS => false,
        AssetSFX sfx => sfx.PlayIn3D && (!sfx.UseAttach || sfx.GetAttach?.Invoke(sfx.Attach) is not IPositionableAsset),
        IPositionableAsset => true,
        _ => false
    };

    public bool CanRotate => asset is IRotatableAsset;

    public bool CanScale => asset switch
    {
        AssetSFX sfx => sfx.PlayIn3D,
        IScalableAsset => true,
        _ => false
    };

    public bool HasBoxBounds => asset is AssetTRIG { Shape: TriggerShape.Box } or AssetVOLU { VolumeShape: VolumeBox };

    public bool IsCamera => asset is AssetCAM;

    public bool IsUiAsset => asset is AssetUI;

    public bool IsMarker => asset is AssetMRKR;

    public bool SyncTriggerMinimumWithPosition => asset is AssetTRIG { Shape: not TriggerShape.Box };

    public Vector3 Position
    {
        get => asset is IPositionableAsset p
            ? new Vector3(p.PositionX, p.PositionY, p.PositionZ)
            : Vector3.Zero;
        set
        {
            if (asset is AssetVOLU { VolumeShape: VolumeBox vbox })
            {
                vbox.CenterX = value.X;
                vbox.CenterY = value.Y;
                vbox.CenterZ = value.Z;
            }
            else if (asset is IPositionableAsset p)
            {
                p.PositionX = value.X;
                p.PositionY = value.Y;
                p.PositionZ = value.Z;
            }
        }
    }

    public Vector3 GetScaleGizmoPosition()
    {
        if (asset is AssetVOLU { VolumeShape: VolumeBox volumeBox })
            return volumeBox.GetBoundingBox().Center;

        if (asset is AssetSFX sfx && sfx.UseAttach && sfx.GetAttach?.Invoke(sfx.Attach) is IPositionableAsset attached)
            return new Vector3(attached.PositionX, attached.PositionY, attached.PositionZ);

        return Position;
    }

    public Vector3 RotationEulerDegrees
    {
        get => asset is IRotatableAsset r
            ? new Vector3(r.Yaw, r.Pitch, r.Roll)
            : Vector3.Zero;
        set
        {
            if (asset is IRotatableAsset r)
            {
                r.Yaw = value.X;
                r.Pitch = value.Y;
                r.Roll = value.Z;
            }
        }
    }

    public Matrix GetRotationMatrix()
    {
        if (asset is AssetCAM cam)
            return cam.GetCameraRotationMatrix();
        if (asset is IRotatableAsset r)
            return GizmoPlacementCalculator.GetRotationMatrix(r.Yaw, r.Pitch, r.Roll);
        return Matrix.Identity;
    }

    public (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation() =>
        asset is AssetCAM cam
            ? cam.GetCameraOrientation()
            : (Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX);

    public void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees)
    {
        if (asset is AssetCAM cam)
            cam.ApplyRotation(forward, up, axis, angleDegrees);
    }

    public Vector3 Scale
    {
        get => asset is IScalableAsset s
            ? new Vector3(s.ScaleX, s.ScaleY, s.ScaleZ)
            : Vector3.One;
        set
        {
            if (asset is IScalableAsset s)
            {
                s.ScaleX = value.X;
                s.ScaleY = value.Y;
                s.ScaleZ = value.Z;
            }
        }
    }

    public (Vector3 Minimum, Vector3 Maximum) BoxBounds
    {
        get
        {
            if (asset is AssetTRIG { Shape: TriggerShape.Box } trig)
                return (
                    new Vector3(trig.MinimumX, trig.MinimumY, trig.MinimumZ),
                    new Vector3(trig.MaximumX, trig.MaximumY, trig.MaximumZ));

            if (asset is AssetVOLU { VolumeShape: VolumeBox box })
                return (
                    new Vector3(box.MinimumX, box.MinimumY, box.MinimumZ),
                    new Vector3(box.MaximumX, box.MaximumY, box.MaximumZ));

            return (Vector3.Zero, Vector3.Zero);
        }
    }

    public void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB)
    {
        IVolumeAsset box = asset switch
        {
            AssetTRIG { Shape: TriggerShape.Box } trig => trig,
            AssetVOLU { VolumeShape: VolumeBox vbox } => vbox,
            _ => null
        };

        if (box != null)
            GizmoTransformEngine.SetNormalizedAxisBounds(box, axis, boundA, boundB);
    }

    public void SetTriggerMinimumAxis(GizmoType axis, float value)
    {
        if (asset is not AssetTRIG trigger)
            return;

        switch (axis)
        {
            case GizmoType.X:
                trigger.MinimumX = value;
                break;
            case GizmoType.Y:
                trigger.MinimumY = value;
                break;
            case GizmoType.Z:
                trigger.MinimumZ = value;
                break;
        }
    }

    public void SetTriggerMinimum(Vector3 value)
    {
        if (asset is not AssetTRIG trigger)
            return;

        trigger.MinimumX = value.X;
        trigger.MinimumY = value.Y;
        trigger.MinimumZ = value.Z;
    }

    public BoundingBox GetFallbackBoundingBox()
    {
        if (asset is IClickableAsset clickable)
            return clickable.GetBoundingBox();
        if (asset is IVolumeAsset volume)
            return volume.GetBoundingBox();
        if (asset is AssetVOLU { VolumeShape: VolumeBox volumeBox })
            return volumeBox.GetBoundingBox();

        var pos = Position;
        return new BoundingBox(pos - new Vector3(0.5f), pos + new Vector3(0.5f));
    }
}

public sealed class EvilHopAssetTransformAdapter : IAssetTransformAdapter
{
    private readonly AssetHost host;
    private readonly EvilAsset asset;

    private EvilHopAssetTransformAdapter(AssetHost host, EvilAsset asset)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.asset = asset ?? throw new ArgumentNullException(nameof(asset));
    }

    public static EvilHopAssetTransformAdapter Create(AssetHost host)
    {
        if (host == null || !host.IsEvilHopBacked || host.EvilHopAsset == null)
            return null;

        return host.EvilHopAsset switch
        {
            EvilHop.Assets.EntityAsset or
            CameraAsset or
            VolumeAsset or
            SoundFXAsset or
            MovePointAsset or
            MarkerAsset or
            LightAsset or
            SoundEffectAsset or
            ZipLineAsset or
            DuplicatorAsset or
            EnemySBDynamicAsset or
            PointerDynamicAsset or
            RingDynamicAsset or
            DashTrackAsset or
            GrassMeshAsset or
            NavigationMeshAsset => new EvilHopAssetTransformAdapter(host, host.EvilHopAsset),
            _ => null
        };
    }

    public AssetHost Host => host;
    public uint AssetID => host.AssetID;

    public bool IsPositionable => true;

    public bool CanMove => asset switch
    {
        DashTrackAsset or GrassMeshAsset or NavigationMeshAsset => false,
        SoundFXAsset sfx => sfx.Positional && (!sfx.PlayFromEntity || !EvilHopHostLookups.TryGetAttachPosition(host, sfx.AttachId.Value, out _)),
        VolumeAsset volu => volu.Shape is VolumeAsset.Bound.Box or VolumeAsset.Bound.Sphere or VolumeAsset.Bound.Cylinder,
        _ => true
    };

    public bool CanRotate => asset is
        EvilHop.Assets.EntityAsset or
        DuplicatorAsset or
        EnemySBDynamicAsset or
        PointerDynamicAsset or
        RingDynamicAsset;

    public bool CanScale => asset switch
    {
        SoundFXAsset sfx => sfx.Positional,
        EvilHop.Assets.EntityAsset or
        MovePointAsset or
        DuplicatorAsset or
        EnemySBDynamicAsset or
        RingDynamicAsset => true,
        _ => false
    };

    public bool HasBoxBounds => asset is
        TriggerAsset { Kind: TriggerAsset.Shape.Box } or
        VolumeAsset { Shape: VolumeAsset.Bound.Box };

    public bool IsCamera => asset is CameraAsset;

    public bool IsUiAsset => asset is UIAsset or UIFontAsset;

    public bool IsMarker => asset is MarkerAsset;

    public bool SyncTriggerMinimumWithPosition => asset is TriggerAsset { Kind: not TriggerAsset.Shape.Box };

    public Vector3 Position
    {
        get => asset switch
        {
            EvilHop.Assets.EntityAsset e => ToSharp(e.Position),
            CameraAsset c => ToSharp(c.Position),
            VolumeAsset { Shape: VolumeAsset.Bound.Box box } => (ToSharp(box.Lower) + ToSharp(box.Upper)) * 0.5f,
            VolumeAsset { Shape: VolumeAsset.Bound.Sphere sphere } => ToSharp(sphere.Center),
            VolumeAsset { Shape: VolumeAsset.Bound.Cylinder cylinder } => ToSharp(cylinder.Center),
            SoundFXAsset sfx => ToSharp(sfx.Position),
            MovePointAsset mvpt => ToSharp(mvpt.Position),
            MarkerAsset mrkr => ToSharp(mrkr.Position),
            LightAsset lite => ToSharp(lite.Position),
            SoundEffectAsset sdfx => ToSharp(sdfx.Position),
            ZipLineAsset zlin => ToSharp(zlin.Position),
            DuplicatorAsset dupc => ToSharp(dupc.Template.Position),
            EnemySBDynamicAsset enemy => ToSharp(enemy.Position),
            PointerDynamicAsset pointer => ToSharp(pointer.Position),
            RingDynamicAsset ring => ToSharp(ring.Physical.Location),
            _ => Vector3.Zero
        };
        set
        {
            var num = ToNumerics(value);
            switch (asset)
            {
                case EvilHop.Assets.EntityAsset e:
                    e.Position = num;
                    break;
                case CameraAsset c:
                    c.Position = num;
                    break;
                case VolumeAsset volu:
                    switch (volu.Shape)
                    {
                        case VolumeAsset.Bound.Sphere sphere:
                            sphere.Center = num;
                            break;
                        case VolumeAsset.Bound.Cylinder cylinder:
                            cylinder.Center = num;
                            break;
                        // Box bounds are updated directly via SetBoxAxisBounds
                    }
                    break;
                case SoundFXAsset sfx:
                    sfx.Position = num;
                    break;
                case MovePointAsset mvpt:
                    mvpt.Position = num;
                    break;
                case MarkerAsset mrkr:
                    mrkr.Position = num;
                    break;
                case LightAsset lite:
                    lite.Position = num;
                    break;
                case SoundEffectAsset sdfx:
                    sdfx.Position = num;
                    break;
                case ZipLineAsset zlin:
                    zlin.Position = num;
                    break;
                case DuplicatorAsset dupc:
                    dupc.Template.Position = num;
                    break;
                case EnemySBDynamicAsset enemy:
                    enemy.Position = num;
                    break;
                case PointerDynamicAsset pointer:
                    pointer.Position = num;
                    break;
                case RingDynamicAsset ring:
                    ring.Physical.Location = num;
                    break;
            }
        }
    }

    public Vector3 GetScaleGizmoPosition()
    {
        if (asset is VolumeAsset { Shape: VolumeAsset.Bound.Box box })
        {
            var min = Vector3.Min(ToSharp(box.Lower), ToSharp(box.Upper));
            var max = Vector3.Max(ToSharp(box.Lower), ToSharp(box.Upper));
            return (min + max) * 0.5f;
        }

        if (asset is SoundFXAsset sfx &&
            sfx.PlayFromEntity &&
            EvilHopHostLookups.TryGetAttachPosition(host, sfx.AttachId.Value, out var attachedPos))
        {
            return ToSharp(attachedPos);
        }

        return Position;
    }

    public Vector3 RotationEulerDegrees
    {
        get => asset switch
        {
            EvilHop.Assets.EntityAsset e => new Vector3(
                MathUtil.RadiansToDegrees(e.Angle.X),
                MathUtil.RadiansToDegrees(e.Angle.Y),
                MathUtil.RadiansToDegrees(e.Angle.Z)),
            DuplicatorAsset dupc => new Vector3(
                MathUtil.RadiansToDegrees(dupc.Template.Angle.X),
                MathUtil.RadiansToDegrees(dupc.Template.Angle.Y),
                MathUtil.RadiansToDegrees(dupc.Template.Angle.Z)),
            EnemySBDynamicAsset enemy => new Vector3(
                MathUtil.RadiansToDegrees(enemy.Angle.X),
                MathUtil.RadiansToDegrees(enemy.Angle.Y),
                MathUtil.RadiansToDegrees(enemy.Angle.Z)),
            PointerDynamicAsset pointer => new Vector3(pointer.Yaw, pointer.Pitch, pointer.Roll),
            RingDynamicAsset ring => ToSharp(ring.Physical.Direction),
            _ => Vector3.Zero
        };
        set
        {
            switch (asset)
            {
                case EvilHop.Assets.EntityAsset e:
                    e.Angle = new NumVector3(
                        MathUtil.DegreesToRadians(value.X),
                        MathUtil.DegreesToRadians(value.Y),
                        MathUtil.DegreesToRadians(value.Z));
                    break;
                case DuplicatorAsset dupc:
                    dupc.Template.Angle = new NumVector3(
                        MathUtil.DegreesToRadians(value.X),
                        MathUtil.DegreesToRadians(value.Y),
                        MathUtil.DegreesToRadians(value.Z));
                    break;
                case EnemySBDynamicAsset enemy:
                    enemy.Angle = new NumVector3(
                        MathUtil.DegreesToRadians(value.X),
                        MathUtil.DegreesToRadians(value.Y),
                        MathUtil.DegreesToRadians(value.Z));
                    break;
                case PointerDynamicAsset pointer:
                    pointer.Yaw = value.X;
                    pointer.Pitch = value.Y;
                    pointer.Roll = value.Z;
                    break;
                case RingDynamicAsset ring:
                    ring.Physical.Direction = ToNumerics(value);
                    break;
            }
        }
    }

    public Matrix GetRotationMatrix()
    {
        if (asset is CameraAsset cam)
        {
            Vector3 forward = Vector3.Normalize(ToSharp(cam.Forward));
            Vector3 up = Vector3.Normalize(ToSharp(cam.Up));
            Vector3 left = Vector3.Normalize(Vector3.Cross(up, forward));

            return new Matrix(
                left.X, left.Y, left.Z, 0f,
                up.X, up.Y, up.Z, 0f,
                forward.X, forward.Y, forward.Z, 0f,
                0f, 0f, 0f, 1f);
        }

        if (CanRotate)
        {
            var euler = RotationEulerDegrees;
            return GizmoPlacementCalculator.GetRotationMatrix(euler.X, euler.Y, euler.Z);
        }

        return Matrix.Identity;
    }

    public (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation() =>
        asset is CameraAsset cam
            ? (ToSharp(cam.Forward), ToSharp(cam.Up), ToSharp(cam.Left))
            : (Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX);

    public void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees)
    {
        if (asset is not CameraAsset cam)
            return;

        Matrix rotation = Matrix.RotationAxis(Vector3.Normalize(axis), MathUtil.DegreesToRadians(angleDegrees));
        Vector3 newForward = Vector3.Normalize(Vector3.TransformNormal(forward, rotation));
        Vector3 newUp = Vector3.Normalize(Vector3.TransformNormal(up, rotation));
        Vector3 newLeft = Vector3.Normalize(Vector3.Cross(newUp, newForward));

        cam.Forward = ToNumerics(newForward);
        cam.Up = ToNumerics(newUp);
        cam.Left = ToNumerics(newLeft);
    }

    public Vector3 Scale
    {
        get
        {
            switch (asset)
            {
                case TriggerAsset trig when trig.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere:
                    return new Vector3(trig.TriggerPosition1.X);
                case TriggerAsset trig when trig.Kind == TriggerAsset.Shape.Cylinder:
                    return new Vector3(trig.TriggerPosition1.X, trig.TriggerPosition1.Y, trig.TriggerPosition1.X);
                case EvilHop.Assets.EntityAsset e:
                    return ToSharp(e.Scale);
                case SoundFXAsset sfx:
                    return new Vector3(sfx.InnerRadius);
                case MovePointAsset mvpt:
                    return new Vector3(mvpt.ArenaRadius > 0f && !AssetMVPT.DrawAllAsPoints ? mvpt.ArenaRadius : 1f);
                case DuplicatorAsset dupc:
                    return ToSharp(dupc.Template.Scale);
                case EnemySBDynamicAsset enemy:
                    return ToSharp(enemy.Scale);
                case RingDynamicAsset ring:
                    return ToSharp(ring.Physical.Scale);
                default:
                    return Vector3.One;
            }
        }
        set
        {
            switch (asset)
            {
                case TriggerAsset trig when trig.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere:
                {
                    float currentRadius = trig.TriggerPosition1.X;
                    float nextRadius = ResolveUniformScaleDelta(currentRadius, value);
                    trig.TriggerPosition1 = new NumVector3(nextRadius, trig.TriggerPosition1.Y, trig.TriggerPosition1.Z);
                    trig.Scale = ToNumerics(value);
                    break;
                }
                case TriggerAsset trig when trig.Kind == TriggerAsset.Shape.Cylinder:
                {
                    float currentRadius = trig.TriggerPosition1.X;
                    float nextRadius = MathF.Abs(value.X - currentRadius) > 1e-6f ? value.X : value.Z;
                    trig.TriggerPosition1 = new NumVector3(nextRadius, value.Y, trig.TriggerPosition1.Z);
                    trig.Scale = ToNumerics(value);
                    break;
                }
                case EvilHop.Assets.EntityAsset e:
                    e.Scale = ToNumerics(value);
                    break;
                case SoundFXAsset sfx:
                {
                    float nextInner = ResolveUniformScaleDelta(sfx.InnerRadius, value);
                    sfx.OuterRadius += nextInner - sfx.InnerRadius;
                    sfx.InnerRadius = nextInner;
                    break;
                }
                case MovePointAsset mvpt:
                {
                    if (mvpt.ArenaRadius > 0f && !AssetMVPT.DrawAllAsPoints)
                        mvpt.ArenaRadius = ResolveUniformScaleDelta(mvpt.ArenaRadius, value);
                    break;
                }
                case DuplicatorAsset dupc:
                    dupc.Template.Scale = ToNumerics(value);
                    break;
                case EnemySBDynamicAsset enemy:
                    enemy.Scale = ToNumerics(value);
                    break;
                case RingDynamicAsset ring:
                    ring.Physical.Scale = ToNumerics(value);
                    break;
            }
        }
    }

    public (Vector3 Minimum, Vector3 Maximum) BoxBounds => asset switch
    {
        TriggerAsset { Kind: TriggerAsset.Shape.Box } trig => (
            Vector3.Min(ToSharp(trig.TriggerPosition0), ToSharp(trig.TriggerPosition1)),
            Vector3.Max(ToSharp(trig.TriggerPosition0), ToSharp(trig.TriggerPosition1))),
        VolumeAsset { Shape: VolumeAsset.Bound.Box box } => (
            Vector3.Min(ToSharp(box.Lower), ToSharp(box.Upper)),
            Vector3.Max(ToSharp(box.Lower), ToSharp(box.Upper))),
        _ => (Vector3.Zero, Vector3.Zero)
    };

    public void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB)
    {
        float newMin = MathF.Min(boundA, boundB);
        float newMax = MathF.Max(boundA, boundB);

        if (asset is TriggerAsset { Kind: TriggerAsset.Shape.Box } trig)
        {
            var min = trig.TriggerPosition0;
            var max = trig.TriggerPosition1;
            ApplyAxisBounds(ref min, ref max, axis, newMin, newMax);
            trig.TriggerPosition0 = min;
            trig.TriggerPosition1 = max;
        }
        else if (asset is VolumeAsset { Shape: VolumeAsset.Bound.Box box })
        {
            var min = box.Lower;
            var max = box.Upper;
            ApplyAxisBounds(ref min, ref max, axis, newMin, newMax);
            box.Lower = min;
            box.Upper = max;
        }
    }

    public void SetTriggerMinimumAxis(GizmoType axis, float value)
    {
        if (asset is not TriggerAsset trig)
            return;

        var min = trig.TriggerPosition0;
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
        trig.TriggerPosition0 = min;
    }

    public void SetTriggerMinimum(Vector3 value)
    {
        if (asset is TriggerAsset trig)
            trig.TriggerPosition0 = ToNumerics(value);
    }

    public BoundingBox GetFallbackBoundingBox()
    {
        if (HasBoxBounds)
        {
            var (min, max) = BoxBounds;
            return new BoundingBox(min, max);
        }

        if (asset is VolumeAsset { Shape: VolumeAsset.Bound.Sphere sphere })
            return BoundingBox.FromSphere(new BoundingSphere(ToSharp(sphere.Center), sphere.Radius));

        var pos = Position;
        return new BoundingBox(pos - new Vector3(0.5f), pos + new Vector3(0.5f));
    }

    private static float ResolveUniformScaleDelta(float current, Vector3 target)
    {
        if (MathF.Abs(target.X - current) > 1e-6f)
            return target.X;
        if (MathF.Abs(target.Y - current) > 1e-6f)
            return target.Y;
        return target.Z;
    }

    private static void ApplyAxisBounds(ref NumVector3 min, ref NumVector3 max, GizmoType axis, float newMin, float newMax)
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

    private static Vector3 ToSharp(NumVector3 v) => new(v.X, v.Y, v.Z);
    private static NumVector3 ToNumerics(Vector3 v) => new(v.X, v.Y, v.Z);
}
