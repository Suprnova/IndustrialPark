using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialPark.Gizmos;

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
            asset is not IScalableAsset)
        {
            return null;
        }

        return new LegacyAssetTransformAdapter(host, asset);
    }

    public AssetHost Host => host;
    public uint AssetID => host.AssetID;

    public bool IsPositionable => asset is IPositionableAsset;

    public bool CanMove => asset is IPositionableAsset;

    public bool CanRotate => asset is IRotatableAsset;

    public bool CanScale => asset is IScalableAsset;

    public bool HasBoxBounds => false;

    public bool IsCamera => false;

    public bool IsUiAsset => false;

    public bool IsMarker => false;

    public bool SyncTriggerMinimumWithPosition => false;

    public Vector3 Position
    {
        get => asset is IPositionableAsset p
            ? new Vector3(p.PositionX, p.PositionY, p.PositionZ)
            : Vector3.Zero;
        set
        {
            if (asset is IPositionableAsset p)
            {
                p.PositionX = value.X;
                p.PositionY = value.Y;
                p.PositionZ = value.Z;
            }
        }
    }

    public Vector3 GetScaleGizmoPosition() => Position;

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

    public Matrix GetRotationMatrix() =>
        asset is IRotatableAsset r
            ? GizmoPlacementCalculator.GetRotationMatrix(r.Yaw, r.Pitch, r.Roll)
            : Matrix.Identity;

    public (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation() =>
        (Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX);

    public void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees)
    {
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

    public (Vector3 Minimum, Vector3 Maximum) BoxBounds => (Vector3.Zero, Vector3.Zero);

    public void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB)
    {
    }

    public void SetTriggerMinimumAxis(GizmoType axis, float value)
    {
    }

    public void SetTriggerMinimum(Vector3 value)
    {
    }

    public BoundingBox GetFallbackBoundingBox()
    {
        if (asset is IClickableAsset clickable)
            return clickable.GetBoundingBox();
        if (asset is IVolumeAsset volume)
            return volume.GetBoundingBox();

        var pos = Position;
        return new BoundingBox(pos - new Vector3(0.5f), pos + new Vector3(0.5f));
    }
}
