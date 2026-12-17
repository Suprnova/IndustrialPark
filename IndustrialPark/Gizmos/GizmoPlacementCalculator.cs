using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark.Gizmos;

public sealed class GizmoPlacementCalculator
{
    private readonly IRenderContext renderContext;
    private readonly PositionGizmo[] positionGizmos;
    private readonly BoxTrigPositionGizmo[] triggerPositionGizmos;
    private readonly RotationGizmo[] rotationGizmos;
    private readonly ScaleGizmo[] scaleGizmos;

    private readonly List<Asset> selectedAssets = [];
    private readonly List<IPositionableAsset> selectedClickableAssets = [];
    private readonly List<IRotatableAsset> selectedRotatableAssets = [];
    private readonly List<IScalableAsset> selectedScalableAssets = [];
    private readonly List<AssetCAM> selectedCameras = [];
    private readonly List<AssetVOLU> selectedVolumes = [];

    public IReadOnlyList<Asset> SelectedAssets => selectedAssets;
    public IReadOnlyList<IPositionableAsset> SelectedClickableAssets => selectedClickableAssets;
    public IReadOnlyList<IRotatableAsset> SelectedRotatableAssets => selectedRotatableAssets;
    public IReadOnlyList<IScalableAsset> SelectedScalableAssets => selectedScalableAssets;
    public IReadOnlyList<AssetCAM> SelectedCameras => selectedCameras;
    public IReadOnlyList<AssetVOLU> SelectedVolumes => selectedVolumes;

    public bool IsTriggerGizmo { get; private set; }

    public GizmoPlacementCalculator(IRenderContext renderContext = null)
        : this(
            [
                new PositionGizmo(GizmoType.X, renderContext),
                new PositionGizmo(GizmoType.Y, renderContext),
                new PositionGizmo(GizmoType.Z, renderContext)
            ],
            [
                new BoxTrigPositionGizmo(GizmoType.X, renderContext),
                new BoxTrigPositionGizmo(GizmoType.Y, renderContext),
                new BoxTrigPositionGizmo(GizmoType.Z, renderContext),
                new BoxTrigPositionGizmo(GizmoType.MinX, renderContext),
                new BoxTrigPositionGizmo(GizmoType.MinY, renderContext),
                new BoxTrigPositionGizmo(GizmoType.MinZ, renderContext)
            ],
            [
                new RotationGizmo(GizmoType.Yaw, renderContext),
                new RotationGizmo(GizmoType.Pitch, renderContext),
                new RotationGizmo(GizmoType.Roll, renderContext)
            ],
            [
                new ScaleGizmo(GizmoType.ScaleX, renderContext),
                new ScaleGizmo(GizmoType.ScaleY, renderContext),
                new ScaleGizmo(GizmoType.ScaleZ, renderContext),
                new ScaleGizmo(GizmoType.ScaleAll, renderContext)
            ],
            renderContext)
    {
    }

    public GizmoPlacementCalculator(
        PositionGizmo[] positionGizmos,
        BoxTrigPositionGizmo[] triggerPositionGizmos,
        RotationGizmo[] rotationGizmos,
        ScaleGizmo[] scaleGizmos,
        IRenderContext renderContext = null)
    {
        this.renderContext = renderContext;
        this.positionGizmos = positionGizmos;
        this.triggerPositionGizmos = triggerPositionGizmos;
        this.rotationGizmos = rotationGizmos;
        this.scaleGizmos = scaleGizmos;
    }

    public void RefreshSelectedAssets(IEnumerable<Asset> assets)
    {
        selectedAssets.Clear();
        selectedClickableAssets.Clear();
        selectedRotatableAssets.Clear();
        selectedScalableAssets.Clear();
        selectedCameras.Clear();
        selectedVolumes.Clear();

        if (assets == null)
            return;

        foreach (var asset in assets)
        {
            if (asset == null)
                continue;

            selectedAssets.Add(asset);

            if (asset is IPositionableAsset clickable)
                selectedClickableAssets.Add(clickable);
            if (asset is IRotatableAsset rotatable)
                selectedRotatableAssets.Add(rotatable);
            if (asset is IScalableAsset scalable)
                selectedScalableAssets.Add(scalable);
            if (asset is AssetCAM cam)
                selectedCameras.Add(cam);
            if (asset is AssetVOLU volu)
                selectedVolumes.Add(volu);
        }
    }

    public GizmoBase[] UpdateActiveGizmos(GizmoMode mode, Vector3 cameraPosition, out bool sortByCameraDistance)
    {
        sortByCameraDistance = true;

        switch (mode)
        {
            case GizmoMode.Position:
                return UpdatePositionGizmos(cameraPosition);
            case GizmoMode.Rotation:
                return UpdateRotationGizmos(cameraPosition, out sortByCameraDistance);
            case GizmoMode.Scale:
                return UpdateScaleGizmos(cameraPosition);
            case GizmoMode.PositionLocal:
                return UpdatePositionLocalGizmos(cameraPosition);
            default:
                return null;
        }
    }

    public GizmoBase[] GetSelectableGizmos(GizmoMode mode) => mode switch
    {
        GizmoMode.Position => positionGizmos,
        GizmoMode.Rotation => rotationGizmos,
        GizmoMode.Scale => scaleGizmos,
        GizmoMode.PositionLocal => IsTriggerGizmo ? triggerPositionGizmos : positionGizmos,
        _ => null
    };

    public static GizmoBase GetIntersectedGizmo(GizmoBase[] gizmos, Ray ray)
    {
        if (gizmos == null)
            return null;

        GizmoBase result = null;
        float dist = 10000f;
        for (int i = 0; i < gizmos.Length; i++)
        {
            var gizmo = gizmos[i];
            float? distance = gizmo.IntersectsWith(ray);
            if (distance != null && distance < dist)
            {
                dist = distance.Value;
                result = gizmo;
            }
        }
        return result;
    }

    public static bool CanUsePositionGizmo(IPositionableAsset asset) => asset switch
    {
        AssetDTRK or AssetGRSM or AssetNGMS => false,
        AssetSFX sfx => sfx.PlayIn3D && (!sfx.UseAttach || sfx.GetAttach?.Invoke(sfx.Attach) is not IPositionableAsset),
        _ => true,
    };

    public static bool CanUseScaleGizmo(IScalableAsset asset) => asset switch
    {
        AssetSFX sfx => sfx.PlayIn3D,
        _ => true,
    };

    public static Matrix GetRotationMatrix(float yaw, float pitch, float roll) =>
        Matrix.RotationYawPitchRoll(
            MathUtil.DegreesToRadians(yaw),
            MathUtil.DegreesToRadians(pitch),
            MathUtil.DegreesToRadians(roll));

    private BoundingBox GetAssetBoundingBox(IPositionableAsset asset)
    {
        if (renderContext is SharpRenderer sr && sr.Assets != null && sr.Assets.TryGetBoundingBox(asset.assetID, out BoundingBox box))
            return box;
        if (asset is IClickableAsset clickable)
            return clickable.GetBoundingBox();
        if (asset is IVolumeAsset volume)
            return volume.GetBoundingBox();

        var pos = new Vector3(asset.PositionX, asset.PositionY, asset.PositionZ);
        return new BoundingBox(pos - new Vector3(0.5f), pos + new Vector3(0.5f));
    }

    private GizmoBase[] UpdatePositionGizmos(Vector3 cameraPosition)
    {
        int clickableCount = 0;
        IPositionableAsset firstClickable = null;
        BoundingBox boundingBox = default;

        for (int i = 0; i < selectedClickableAssets.Count; i++)
        {
            var asset = selectedClickableAssets[i];
            if (!CanUsePositionGizmo(asset))
                continue;

            if (clickableCount == 0)
            {
                firstClickable = asset;
                boundingBox = GetAssetBoundingBox(asset);
            }
            else
            {
                boundingBox = BoundingBox.Merge(boundingBox, GetAssetBoundingBox(asset));
            }
            clickableCount++;
        }

        if (clickableCount == 0)
            return null;

        var gizmoPosition = clickableCount > 1
            ? boundingBox.Center
            : new Vector3(firstClickable.PositionX, firstClickable.PositionY, firstClickable.PositionZ);
        float distance = Vector3.Distance(cameraPosition, gizmoPosition);

        for (int i = 0; i < positionGizmos.Length; i++)
            positionGizmos[i].SetPosition(gizmoPosition, distance, Matrix.Identity);

        return positionGizmos;
    }

    private GizmoBase[] UpdateRotationGizmos(Vector3 cameraPosition, out bool sortByCameraDistance)
    {
        sortByCameraDistance = true;
        Vector3 gizmoPosition;
        Matrix gizmoRotation;

        if (selectedCameras.Count != 0)
        {
            var asset = selectedCameras[0];
            gizmoRotation = asset.GetCameraRotationMatrix();
            gizmoPosition = new Vector3(asset.PositionX, asset.PositionY, asset.PositionZ);
        }
        else
        {
            if (selectedRotatableAssets.Count == 0)
                return null;

            var asset = selectedRotatableAssets[0];
            gizmoRotation = GetRotationMatrix(asset.Yaw, asset.Pitch, asset.Roll);
            gizmoPosition = new Vector3(asset.PositionX, asset.PositionY, asset.PositionZ);
        }

        float distance = Vector3.Distance(cameraPosition, gizmoPosition);

        for (int i = 0; i < rotationGizmos.Length; i++)
            rotationGizmos[i].SetPosition(gizmoPosition, distance, gizmoRotation);

        sortByCameraDistance = false;
        return rotationGizmos;
    }

    private GizmoBase[] UpdateScaleGizmos(Vector3 cameraPosition)
    {
        IsTriggerGizmo = false;

        // Resolve a single consistent primary target in selection order so center
        // and rotation always belong to the same entity.
        for (int i = 0; i < selectedAssets.Count; i++)
        {
            var asset = selectedAssets[i];

            if (asset is AssetVOLU { VolumeShape: VolumeBox volumeBox })
            {
                IsTriggerGizmo = true;
                Vector3 gizmoPosition = volumeBox.GetBoundingBox().Center;
                float distance = Vector3.Distance(cameraPosition, gizmoPosition);
                for (int g = 0; g < scaleGizmos.Length; g++)
                    scaleGizmos[g].SetPosition(gizmoPosition, distance, Matrix.Identity);
                return scaleGizmos;
            }

            if (asset is IScalableAsset scalable && CanUseScaleGizmo(scalable))
            {
                Vector3 gizmoPosition;
                Matrix gizmoRotation;

                if (scalable is AssetTRIG { Shape: TriggerShape.Box } trigger)
                {
                    IsTriggerGizmo = true;
                    gizmoPosition = GetAssetBoundingBox(trigger).Center;
                    gizmoRotation = GetRotationMatrix(trigger.Yaw, trigger.Pitch, trigger.Roll);
                }
                else
                {
                    gizmoPosition = scalable is AssetSFX sfx && sfx.UseAttach && sfx.GetAttach?.Invoke(sfx.Attach) is IPositionableAsset attachedAsset
                        ? new Vector3(attachedAsset.PositionX, attachedAsset.PositionY, attachedAsset.PositionZ)
                        : new Vector3(scalable.PositionX, scalable.PositionY, scalable.PositionZ);

                    gizmoRotation = scalable is IRotatableAsset rotatable
                        ? GetRotationMatrix(rotatable.Yaw, rotatable.Pitch, rotatable.Roll)
                        : Matrix.Identity;
                }

                float distance = Vector3.Distance(cameraPosition, gizmoPosition);
                for (int g = 0; g < scaleGizmos.Length; g++)
                    scaleGizmos[g].SetPosition(gizmoPosition, distance, gizmoRotation);
                return scaleGizmos;
            }
        }

        return null;
    }

    private GizmoBase[] UpdatePositionLocalGizmos(Vector3 cameraPosition)
    {
        IPositionableAsset asset = null;
        int clickableCount = 0;
        for (int i = 0; i < selectedClickableAssets.Count; i++)
        {
            var candidate = selectedClickableAssets[i];
            if (!CanUsePositionGizmo(candidate))
                continue;

            asset = candidate;
            clickableCount++;
            if (clickableCount > 1)
                return null;
        }

        if (clickableCount != 1)
            return null;

        Matrix gizmoRotation;
        IsTriggerGizmo = false;
        IVolumeAsset volume = null;

        switch (asset)
        {
            case AssetTRIG { Shape: TriggerShape.Box } trigger:
                IsTriggerGizmo = true;
                gizmoRotation = GetRotationMatrix(trigger.Yaw, trigger.Pitch, trigger.Roll);
                volume = trigger;
                break;
            case AssetVOLU { VolumeShape: VolumeBox box }:
                IsTriggerGizmo = true;
                gizmoRotation = Matrix.Identity;
                volume = box;
                break;
            case AssetCAM cam:
                gizmoRotation = cam.GetCameraRotationMatrix();
                break;
            case IRotatableAsset ra:
                gizmoRotation = GetRotationMatrix(ra.Yaw, ra.Pitch, ra.Roll);
                break;
            default:
                gizmoRotation = Matrix.Identity;
                break;
        }

        if (IsTriggerGizmo)
        {
            Vector3 halfExtents = new Vector3(
                volume.MaximumX - volume.MinimumX,
                volume.MaximumY - volume.MinimumY,
                volume.MaximumZ - volume.MinimumZ) / 2f;
            Vector3 center = volume.GetBoundingBox().Center;
            float distance = Vector3.Distance(cameraPosition, center);

            for (int i = 0; i < triggerPositionGizmos.Length; i++)
                triggerPositionGizmos[i].SetPosition(center, halfExtents, distance, gizmoRotation);
            return triggerPositionGizmos;
        }
        else
        {
            var gizmoPosition = new Vector3(asset.PositionX, asset.PositionY, asset.PositionZ);
            float distance = Vector3.Distance(cameraPosition, gizmoPosition);

            for (int i = 0; i < positionGizmos.Length; i++)
                positionGizmos[i].SetPosition(gizmoPosition, distance, gizmoRotation);
            return positionGizmos;
        }
    }
}
