using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using EvilAsset = EvilHop.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Gizmos;

public sealed class EvilHopAssetTransformAdapter : IAssetTransformAdapter
{
    private const float MinMovePointArenaRadius = 0.001f;

    private readonly AssetHost host;
    private readonly EvilAsset asset;
    private bool hasCachedAttachmentResolution;
    private uint cachedAttachId;
    private bool cachedHasResolvedAttachment;
    private NumVector3 cachedAttachPosition;
    private bool hasCachedMarkerResolution;
    private uint cachedMarkerId;
    private AssetHost cachedMarkerHost;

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
            TeleportDynamicAsset or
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
        SoundFXAsset sfx => sfx.Positional && (!sfx.PlayFromEntity || !TryGetCachedAttachPosition(sfx, out _)),
        VolumeAsset volu => volu.Shape is VolumeAsset.Bound.Box or VolumeAsset.Bound.Sphere or VolumeAsset.Bound.Cylinder,
        DuplicatorAsset dupc => dupc.Template != null,
        TeleportDynamicAsset teleport => teleport.MarkerId.Value != 0 && TryGetCachedMarkerHost(teleport, out _),
        _ => true
    };

    public uint LinkedMarkerAssetId =>
        asset is TeleportDynamicAsset teleport ? teleport.MarkerId.Value : 0;

    public bool TryGetLinkedMarkerHost(out AssetHost markerHost)
    {
        if (asset is TeleportDynamicAsset teleport)
            return TryGetCachedMarkerHost(teleport, out markerHost);

        markerHost = null;
        return false;
    }

    public TransformMovabilityCacheKey GetMovabilityCacheKey()
    {
        if (asset is SoundFXAsset sfx)
        {
            return new TransformMovabilityCacheKey(
                CanMove: false,
                UsesAttachmentKey: true,
                Positional: sfx.Positional,
                PlayFromEntity: sfx.PlayFromEntity,
                AttachId: sfx.AttachId.Value);
        }

        if (asset is TeleportDynamicAsset teleport)
        {
            return new TransformMovabilityCacheKey(
                CanMove: false,
                UsesAttachmentKey: false,
                Positional: false,
                PlayFromEntity: false,
                AttachId: 0,
                LinkedMarkerId: teleport.MarkerId.Value);
        }

        return new TransformMovabilityCacheKey(CanMove, false, false, false, 0);
    }

    public void RefreshAttachmentState()
    {
        hasCachedAttachmentResolution = false;
        cachedAttachId = 0;
        cachedHasResolvedAttachment = false;
        cachedAttachPosition = default;
        hasCachedMarkerResolution = false;
        cachedMarkerId = 0;
        cachedMarkerHost = null;
    }

    private bool TryGetCachedAttachPosition(SoundFXAsset sfx, out NumVector3 attachedPosition)
    {
        uint attachId = sfx.AttachId.Value;
        if (!hasCachedAttachmentResolution || cachedAttachId != attachId)
        {
            cachedAttachId = attachId;
            cachedHasResolvedAttachment = EvilHopHostLookups.TryGetAttachPosition(host, attachId, out cachedAttachPosition);
            hasCachedAttachmentResolution = true;
        }

        attachedPosition = cachedAttachPosition;
        return cachedHasResolvedAttachment;
    }

    private bool TryGetCachedMarkerHost(TeleportDynamicAsset teleport, out AssetHost markerHost)
    {
        uint markerId = teleport.MarkerId.Value;
        if (markerId == 0)
        {
            hasCachedMarkerResolution = true;
            cachedMarkerId = 0;
            cachedMarkerHost = null;
            markerHost = null;
            return false;
        }

        if (!hasCachedMarkerResolution || cachedMarkerId != markerId)
        {
            cachedMarkerId = markerId;
            cachedMarkerHost = EvilHopHostLookups.TryGetMarkerHost(host, markerId, out AssetHost resolved)
                ? resolved
                : null;
            hasCachedMarkerResolution = true;
        }

        markerHost = cachedMarkerHost;
        return markerHost != null;
    }

    public bool CanRotate => asset switch
    {
        DuplicatorAsset dupc => dupc.Template != null,
        EvilHop.Assets.EntityAsset or
        EnemySBDynamicAsset or
        PointerDynamicAsset or
        RingDynamicAsset => true,
        _ => false
    };

    public bool CanScale => asset switch
    {
        SoundFXAsset sfx => sfx.Positional,
        MovePointAsset mvpt => mvpt.ArenaRadius > 0f && !AssetMVPT.DrawAllAsPoints,
        DuplicatorAsset dupc => dupc.Template != null,
        EvilHop.Assets.EntityAsset or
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
            DuplicatorAsset dupc => dupc.Template != null ? ToSharp(dupc.Template.Position) : Vector3.Zero,
            EnemySBDynamicAsset enemy => ToSharp(enemy.Position),
            PointerDynamicAsset pointer => ToSharp(pointer.Position),
            RingDynamicAsset ring => ToSharp(ring.Physical.Location),
            TeleportDynamicAsset teleport => EvilHopHostLookups.TryGetMarkerPosition(host, teleport.MarkerId.Value, out var markerPos)
                ? ToSharp(markerPos)
                : Vector3.Zero,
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
                        case VolumeAsset.Bound.Box box:
                        {
                            NumVector3 midpoint = (box.Lower + box.Upper) * 0.5f;
                            NumVector3 delta = num - midpoint;
                            box.Lower += delta;
                            box.Upper += delta;
                            break;
                        }
                        case VolumeAsset.Bound.Sphere sphere:
                            sphere.Center = num;
                            break;
                        case VolumeAsset.Bound.Cylinder cylinder:
                            cylinder.Center = num;
                            break;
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
                    if (dupc.Template != null)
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
                case TeleportDynamicAsset teleport:
                    EvilHopHostLookups.TrySetMarkerPosition(host, teleport.MarkerId.Value, num);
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
            TryGetCachedAttachPosition(sfx, out var attachedPos))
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
            DuplicatorAsset dupc => dupc.Template != null
                ? new Vector3(
                    MathUtil.RadiansToDegrees(dupc.Template.Angle.X),
                    MathUtil.RadiansToDegrees(dupc.Template.Angle.Y),
                    MathUtil.RadiansToDegrees(dupc.Template.Angle.Z))
                : Vector3.Zero,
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
                    if (dupc.Template != null)
                    {
                        dupc.Template.Angle = new NumVector3(
                            MathUtil.DegreesToRadians(value.X),
                            MathUtil.DegreesToRadians(value.Y),
                            MathUtil.DegreesToRadians(value.Z));
                    }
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
            return CameraOrientationMath.GetRotationMatrix(ToSharp(cam.Forward), ToSharp(cam.Up));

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

        if (!CameraOrientationMath.TryApplyRotation(forward, up, axis, angleDegrees, out var newForward, out var newUp, out var newLeft))
            return;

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
                    return dupc.Template != null ? ToSharp(dupc.Template.Scale) : Vector3.One;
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
                    float nextRadius = MathF.Max(0f, ResolveUniformScaleDelta(currentRadius, value));
                    trig.TriggerPosition1 = new NumVector3(nextRadius, trig.TriggerPosition1.Y, trig.TriggerPosition1.Z);
                    trig.Scale = new NumVector3(nextRadius, nextRadius, nextRadius);
                    break;
                }
                case TriggerAsset trig when trig.Kind == TriggerAsset.Shape.Cylinder:
                {
                    float currentRadius = trig.TriggerPosition1.X;
                    float nextRadius = MathF.Max(0f, MathF.Abs(value.X - currentRadius) > 1e-6f ? value.X : value.Z);
                    float nextHeight = MathF.Max(0f, value.Y);
                    trig.TriggerPosition1 = new NumVector3(nextRadius, nextHeight, trig.TriggerPosition1.Z);
                    trig.Scale = new NumVector3(nextRadius, nextHeight, nextRadius);
                    break;
                }
                case EvilHop.Assets.EntityAsset e:
                    e.Scale = ToNumerics(value);
                    break;
                case SoundFXAsset sfx:
                {
                    float nextInner = MathF.Max(0f, ResolveUniformScaleDelta(sfx.InnerRadius, value));
                    float appliedDelta = nextInner - sfx.InnerRadius;
                    sfx.OuterRadius = MathF.Max(0f, sfx.OuterRadius + appliedDelta);
                    sfx.InnerRadius = nextInner;
                    break;
                }
                case MovePointAsset mvpt:
                {
                    if (mvpt.ArenaRadius > 0f && !AssetMVPT.DrawAllAsPoints)
                        mvpt.ArenaRadius = MathF.Max(MinMovePointArenaRadius, ResolveUniformScaleDelta(mvpt.ArenaRadius, value));
                    break;
                }
                case DuplicatorAsset dupc:
                    if (dupc.Template != null)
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
