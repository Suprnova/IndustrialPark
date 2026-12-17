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
