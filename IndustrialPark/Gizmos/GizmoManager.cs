using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;

namespace IndustrialPark.Gizmos;

public class GizmoManager
{
    private readonly PositionGizmo[] positionGizmos;
    private readonly BoxTrigPositionGizmo[] triggerPositionGizmos;
    private readonly RotationGizmo[] rotationGizmos;
    private readonly ScaleGizmo[] scaleGizmos;

    public GizmoMode CurrentGizmoMode
    {
        get;
        set
        {
            FinishGizmoMovement();
            field = value != GizmoMode.Cycle ? value :
                CurrentGizmoMode switch
                {
                    GizmoMode.Position => GizmoMode.Rotation,
                    GizmoMode.Rotation => GizmoMode.Scale,
                    GizmoMode.Scale => GizmoMode.PositionLocal,
                    _ => GizmoMode.Position,
                };
        }
    } = GizmoMode.None;

    public bool SkipGizmos { get; set; } = false;
    public bool RotationGizmoLocalAxis { get; set; } = true;
    public bool IsMovingGizmo { get; private set; } = false;

    private readonly Func<IEnumerable<Asset>> getSelectedAssets;
    private readonly Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<IRenderableAsset>> collectDependentAssets;
    private readonly IRenderContext renderContext;
    private readonly Func<IEnumerable<IArchiveSession>> getArchiveSessions;
    private readonly List<Asset> selectedAssets = [];
    private readonly List<IPositionableAsset> selectedClickableAssets = [];
    private readonly List<IRotatableAsset> selectedRotatableAssets = [];
    private readonly List<IScalableAsset> selectedScalableAssets = [];
    private readonly List<AssetCAM> selectedCameras = [];
    private readonly List<AssetVOLU> selectedVolumes = [];
    private readonly GizmoBase[] gizmoDrawBuffer = new GizmoBase[6];

    private readonly List<IPositionableAsset> currentlyMoving = [];
    private readonly List<IRotatableAsset> currentlyRotating = [];
    private readonly List<IScalableAsset> currentlyScaling = [];
    private readonly List<Asset> currentlyMovingBoxes = [];
    private readonly List<AssetCAM> currentlyRotatingCameras = [];
    private readonly List<IRenderableAsset> dragDependentAssets = [];
    private readonly HashSet<uint> dragMovedAssetIDs = [];
    private readonly HashSet<uint> dragMovedMarkerIDs = [];

    private readonly Dictionary<uint, Vector3> originalPositions = new Dictionary<uint, Vector3>();
    private readonly Dictionary<uint, (Vector3 Maximum, Vector3 Minimum)> originalPositionsBoxes = new Dictionary<uint, (Vector3, Vector3)>();
    private readonly Dictionary<uint, (Vector3 Forward, Vector3 Up, Vector3 Left)> originalRotationsCameras = new();

    private GizmoBase activeGizmo;
    private bool TriggerGizmo = false;

    private Vector3 totalDistanceMoved = Vector3.Zero;
    private Vector3 totalScaleDistanceMoved = Vector3.Zero;
    private Vector3 totalBoxScaleDistanceMoved = Vector3.Zero;
    private readonly float movementScale = 0.1f;

    public IReadOnlyList<IRenderableAsset> DragDependentAssets => dragDependentAssets;
    public Vector3 Grid
    {
        get;
        set
        {
            field = value;
            field.X = Math.Max(0.0001f, field.X);
            field.Y = Math.Max(0.0001f, field.Y);
            field.Z = Math.Max(0.0001f, field.Z);
        }
    }

    public GizmoManager(
        Func<IEnumerable<Asset>> getSelectedAssets,
        Vector3? grid = null,
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<IRenderableAsset>> collectDependentAssets = null,
        IRenderContext renderContext = null,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions = null)
    {
        this.getSelectedAssets = getSelectedAssets;
        this.collectDependentAssets = collectDependentAssets;
        this.renderContext = renderContext;
        this.getArchiveSessions = getArchiveSessions;

        positionGizmos = [
            new PositionGizmo(GizmoType.X, renderContext),
            new PositionGizmo(GizmoType.Y, renderContext),
            new PositionGizmo(GizmoType.Z, renderContext)
        ];
        triggerPositionGizmos = [
            new BoxTrigPositionGizmo(GizmoType.X, renderContext),
            new BoxTrigPositionGizmo(GizmoType.Y, renderContext),
            new BoxTrigPositionGizmo(GizmoType.Z, renderContext),
            new BoxTrigPositionGizmo(GizmoType.MinX, renderContext),
            new BoxTrigPositionGizmo(GizmoType.MinY, renderContext),
            new BoxTrigPositionGizmo(GizmoType.MinZ, renderContext)
        ];
        rotationGizmos = [
            new RotationGizmo(GizmoType.Yaw, renderContext),
            new RotationGizmo(GizmoType.Pitch, renderContext),
            new RotationGizmo(GizmoType.Roll, renderContext)
        ];
        scaleGizmos = [
            new ScaleGizmo(GizmoType.ScaleX, renderContext),
            new ScaleGizmo(GizmoType.ScaleY, renderContext),
            new ScaleGizmo(GizmoType.ScaleZ, renderContext),
            new ScaleGizmo(GizmoType.ScaleAll, renderContext)
        ];

        RefreshSelectedAssets();
        Grid = grid ?? Vector3.One;
    }

    public void RefreshSelectedAssets()
    {
        selectedAssets.Clear();
        selectedClickableAssets.Clear();
        selectedRotatableAssets.Clear();
        selectedScalableAssets.Clear();
        selectedCameras.Clear();
        selectedVolumes.Clear();

        foreach (var asset in getSelectedAssets())
        {
            selectedAssets.Add(asset);

            if (asset is IPositionableAsset positionable)
                selectedClickableAssets.Add(positionable);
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

    public void RenderGizmos(SharpRenderer renderer)
    {
        // calculate which gizmos should show up and where and render them

        if (SkipGizmos && !IsMovingGizmo)
            return;

        GizmoBase[] activeGizmos = UpdateActiveGizmos(renderer.Camera.Position, out bool sortByCameraDistance);
        if (activeGizmos == null)
            return;

        RenderGizmoBatch(renderer, activeGizmos, sortByCameraDistance);
    }

    public GizmoBase[] UpdateActiveGizmos(Vector3 cameraPosition, out bool sortByCameraDistance)
    {
        sortByCameraDistance = true;

        switch (CurrentGizmoMode)
        {
            case GizmoMode.Position:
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
            case GizmoMode.Rotation:
                {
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
            case GizmoMode.Scale:
                {
                    TriggerGizmo = false;
                    BoundingBox bbox = default;
                    IScalableAsset primaryAsset = null;
                    for (int i = 0; i < selectedScalableAssets.Count; i++)
                    {
                        if (CanUseScaleGizmo(selectedScalableAssets[i]))
                        {
                            primaryAsset = selectedScalableAssets[i];
                            break;
                        }
                    }
                    Matrix gizmoRotation = default;

                    VolumeBox firstBoxVolume = null;
                    for (int i = 0; i < selectedVolumes.Count; i++)
                    {
                        if (selectedVolumes[i].VolumeShape is VolumeBox volumeBox)
                        {
                            firstBoxVolume = volumeBox;
                            break;
                        }
                    }

                    if (firstBoxVolume != null)
                    {
                        TriggerGizmo = true;
                        bbox = firstBoxVolume.GetBoundingBox();
                        gizmoRotation = Matrix.Identity;
                    }
                    if (primaryAsset != null)
                    {
                        if (primaryAsset is AssetTRIG { Shape: TriggerShape.Box } trigger)
                        {
                            TriggerGizmo = true;
                            bbox = GetAssetBoundingBox(trigger);
                            gizmoRotation = GetRotationMatrix(trigger.Yaw, trigger.Pitch, trigger.Roll);
                        }
                        else if (primaryAsset is IRotatableAsset rotatable)
                        {
                            gizmoRotation = GetRotationMatrix(rotatable.Yaw, rotatable.Pitch, rotatable.Roll);
                        }
                        else
                        {
                            gizmoRotation = Matrix.Identity;
                        }
                    }
                    if (primaryAsset != null || firstBoxVolume != null)
                    {
                        var gizmoPosition = TriggerGizmo ? bbox.Center :
                            primaryAsset is AssetSFX sfx && sfx.UseAttach && sfx.GetAttach?.Invoke(sfx.Attach) is IPositionableAsset attachedAsset
                                ? new Vector3(attachedAsset.PositionX, attachedAsset.PositionY, attachedAsset.PositionZ)
                                : new Vector3(primaryAsset.PositionX, primaryAsset.PositionY, primaryAsset.PositionZ);
                        float distance = Vector3.Distance(cameraPosition, gizmoPosition);
                        for (int i = 0; i < scaleGizmos.Length; i++)
                            scaleGizmos[i].SetPosition(gizmoPosition, distance, gizmoRotation);
                        return scaleGizmos;
                    }
                    return null;
                }
            case GizmoMode.PositionLocal:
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

                    Matrix gizmoRotation = default;
                    TriggerGizmo = false;
                    IVolumeAsset volume = null;

                    switch (asset)
                    {
                        case AssetTRIG { Shape: TriggerShape.Box } trigger:
                            TriggerGizmo = true;
                            gizmoRotation = GetRotationMatrix(trigger.Yaw, trigger.Pitch, trigger.Roll);
                            volume = trigger;
                            break;
                        case AssetVOLU { VolumeShape: VolumeBox box }:
                            TriggerGizmo = true;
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

                    if (TriggerGizmo)
                    {
                        Vector3 halfExtents = new Vector3(volume.MaximumX - volume.MinimumX, volume.MaximumY - volume.MinimumY, volume.MaximumZ - volume.MinimumZ) / 2f;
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
            default:
                return null;
        }
    }

    private void RenderGizmoBatch(SharpRenderer renderer, GizmoBase[] gizmos, bool sortByCameraDistance)
    {
        int count = gizmos.Length;
        if (count == 0)
            return;

        if (sortByCameraDistance)
        {
            Vector3 cameraPos = renderer.Camera.Position;
            Span<float> distances = stackalloc float[count];
            for (int i = 0; i < count; i++)
            {
                gizmoDrawBuffer[i] = gizmos[i];
                distances[i] = gizmos[i].GetDistance(cameraPos);
            }

            // Stable insertion sort descending (back-to-front)
            for (int i = 1; i < count; i++)
            {
                GizmoBase currentGizmo = gizmoDrawBuffer[i];
                float currentDist = distances[i];
                int j = i - 1;
                while (j >= 0 && distances[j] < currentDist)
                {
                    gizmoDrawBuffer[j + 1] = gizmoDrawBuffer[j];
                    distances[j + 1] = distances[j];
                    j--;
                }
                gizmoDrawBuffer[j + 1] = currentGizmo;
                distances[j + 1] = currentDist;
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
                gizmoDrawBuffer[i] = gizmos[count - 1 - i];
        }

        renderer.device.SetFillModeSolid();
        renderer.device.SetCullModeNone();
        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.ApplyRasterState();
        renderer.device.SetDepthStateNone();
        renderer.device.UpdateAllStates();
        renderer.device.SetVertexShaderConstantBuffer(renderer.basicBuffer.Buffer);
        renderer.basicShader.Apply();

        bool anyLines = false;
        for (int i = 0; i < count; i++)
        {
            var gizmo = gizmoDrawBuffer[i];
            gizmo.DrawMesh(renderer, IsMovingGizmo);
            if (gizmo.HasLine)
                anyLines = true;
        }

        if (anyLines)
        {
            var inputAssembler = renderer.device.DeviceContext.InputAssembler;
            inputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.LineList;
            inputAssembler.SetVertexBuffers(0, new SharpDX.Direct3D11.VertexBufferBinding(GizmoBase.VertexBuffer, 12, 0));

            for (int i = 0; i < count; i++)
            {
                var gizmo = gizmoDrawBuffer[i];
                if (gizmo.HasLine)
                    gizmo.DrawAxisLine(renderer, IsMovingGizmo);
            }
        }

        renderer.device.SetDefaultDepthState();
        renderer.device.UpdateAllStates();
    }

    private static Matrix GetRotationMatrix(float Yaw, float Pitch, float Roll) =>
        Matrix.RotationYawPitchRoll(MathUtil.DegreesToRadians(Yaw), MathUtil.DegreesToRadians(Pitch), MathUtil.DegreesToRadians(Roll));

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

    private void CreateTransformMatrix(object asset)
    {
        if (asset is IRenderableAsset renderable)
            renderContext?.CalculateTransformation(renderable);
        else if (asset is Asset a)
            renderContext?.CalculateTransformation(a);
    }

    private void CaptureDragDependentAssets()
    {
        dragDependentAssets.Clear();
        dragMovedAssetIDs.Clear();
        dragMovedMarkerIDs.Clear();

        void TrackAsset(Asset asset)
        {
            if (asset is IPositionableAsset)
            {
                dragMovedAssetIDs.Add(asset.assetID);
                if (asset is AssetMRKR)
                    dragMovedMarkerIDs.Add(asset.assetID);
            }
        }

        for (int i = 0; i < currentlyMoving.Count; i++)
            TrackAsset((Asset)currentlyMoving[i]);
        for (int i = 0; i < currentlyRotating.Count; i++)
            TrackAsset((Asset)currentlyRotating[i]);
        for (int i = 0; i < currentlyScaling.Count; i++)
            TrackAsset((Asset)currentlyScaling[i]);
        for (int i = 0; i < currentlyMovingBoxes.Count; i++)
            TrackAsset(currentlyMovingBoxes[i]);
        for (int i = 0; i < currentlyRotatingCameras.Count; i++)
            TrackAsset(currentlyRotatingCameras[i]);

        if (dragMovedAssetIDs.Count == 0)
            return;

        if (collectDependentAssets != null)
        {
            collectDependentAssets(dragMovedAssetIDs, dragMovedMarkerIDs, dragDependentAssets);
            return;
        }

        var sessions = getArchiveSessions?.Invoke();
        if (sessions == null)
            return;

        foreach (var session in sessions)
            session?.CollectReferencedTransformAssets(dragMovedAssetIDs, dragMovedMarkerIDs, dragDependentAssets);
    }

    private void RefreshDragDependentTransforms()
    {
        if (renderContext == null || dragDependentAssets.Count == 0)
            return;

        for (int i = 0; i < dragDependentAssets.Count; i++)
            renderContext.CalculateTransformation(dragDependentAssets[i]);
    }

    private static bool CanUsePositionGizmo(IPositionableAsset asset) => asset switch
    {
        AssetDTRK or AssetGRSM or AssetNGMS => false,
        AssetSFX sfx => sfx.PlayIn3D && (!sfx.UseAttach || sfx.GetAttach?.Invoke(sfx.Attach) is not IPositionableAsset),
        _ => true,
    };

    private static bool CanUseScaleGizmo(IScalableAsset asset) => asset switch
    {
        AssetSFX sfx => sfx.PlayIn3D,
        _ => true,
    };

    public void TrySelectGizmo(Ray r)
    {
        // check which gizmo was selected by the ray, if any
        // set currently gizmoing assets and boxes
        // save original positions for future undo and grid

        switch (CurrentGizmoMode)
        {
            case GizmoMode.Position:
                if (GetIntersectedGizmo(positionGizmos, r) is PositionGizmo posGizmo)
                {
                    SaveOriginalPositions();
                    SaveOriginalPositionsBoxes();
                    BeginDragSession(posGizmo);
                }
                break;
            case GizmoMode.Rotation:
                if (GetIntersectedGizmo(rotationGizmos, r) is RotationGizmo rotGizmo)
                {
                    SaveOriginalRotations();
                    SaveOriginalRotationsCameras();
                    BeginDragSession(rotGizmo);
                }
                break;
            case GizmoMode.Scale:
                if (GetIntersectedGizmo(scaleGizmos, r) is ScaleGizmo sclGizmo)
                {
                    SaveOriginalPositionsBoxes();
                    SaveOriginalScales();
                    BeginDragSession(sclGizmo);
                }
                break;
            case GizmoMode.PositionLocal:
                if (TriggerGizmo)
                {
                    if (GetIntersectedGizmo(triggerPositionGizmos, r) is BoxTrigPositionGizmo boxGizmo)
                    {
                        SaveOriginalPositionsBoxes();
                        BeginDragSession(boxGizmo);
                    }
                }
                else if (GetIntersectedGizmo(positionGizmos, r) is PositionGizmo locPosGizmo)
                {
                    SaveOriginalPositions();
                    BeginDragSession(locPosGizmo);
                }
                break;
        }
    }

    private void BeginDragSession(GizmoBase gizmo)
    {
        totalDistanceMoved = Vector3.Zero;
        totalScaleDistanceMoved = Vector3.Zero;
        totalBoxScaleDistanceMoved = Vector3.Zero;
        activeGizmo = gizmo;
        gizmo.isSelected = true;
        IsMovingGizmo = true;
        CaptureDragDependentAssets();
    }

    private static GizmoBase GetIntersectedGizmo(GizmoBase[] gizmos, Ray r)
    {
        GizmoBase result = null;
        float dist = 10000f;
        foreach (var gizmo in gizmos)
        {
            float? distance = gizmo.IntersectsWith(r);
            if (distance != null && distance < dist)
            {
                dist = (float)distance;
                result = gizmo;
            }
        }
        return result;
    }

    private void SaveOriginalPositions()
    {
        currentlyMoving.Clear();
        for (int i = 0; i < selectedClickableAssets.Count; i++)
        {
            var asset = selectedClickableAssets[i];
            if (!CanUsePositionGizmo(asset))
                continue;
            currentlyMoving.Add(asset);
            originalPositions[((Asset)asset).assetID] = new Vector3(asset.PositionX, asset.PositionY, asset.PositionZ);
        }
    }

    private void SaveOriginalRotations()
    {
        currentlyRotating.Clear();
        for (int i = 0; i < selectedRotatableAssets.Count; i++)
        {
            var asset = selectedRotatableAssets[i];
            currentlyRotating.Add(asset);
            originalPositions[((Asset)asset).assetID] = new Vector3(asset.Yaw, asset.Pitch, asset.Roll);
        }
    }

    private void SaveOriginalScales()
    {
        currentlyScaling.Clear();
        for (int i = 0; i < selectedScalableAssets.Count; i++)
        {
            var asset = selectedScalableAssets[i];
            if (!CanUseScaleGizmo(asset) || currentlyMovingBoxes.Contains((Asset)asset))
                continue;
            currentlyScaling.Add(asset);
            originalPositions[((Asset)asset).assetID] = new Vector3(asset.ScaleX, asset.ScaleY, asset.ScaleZ);
        }
    }

    private void SaveOriginalPositionsBoxes()
    {
        currentlyMovingBoxes.Clear();
        for (int i = 0; i < selectedAssets.Count; i++)
        {
            var asset = selectedAssets[i];
            if (asset is AssetTRIG { Shape: TriggerShape.Box } trig)
            {
                currentlyMovingBoxes.Add(asset);
                originalPositionsBoxes[asset.assetID] = (new Vector3(trig.MaximumX, trig.MaximumY, trig.MaximumZ), new Vector3(trig.MinimumX, trig.MinimumY, trig.MinimumZ));
            }
            else if (asset is AssetVOLU { VolumeShape: VolumeBox box })
            {
                currentlyMovingBoxes.Add(asset);
                originalPositionsBoxes[asset.assetID] = (new Vector3(box.MaximumX, box.MaximumY, box.MaximumZ), new Vector3(box.MinimumX, box.MinimumY, box.MinimumZ));
            }
        }
    }

    private void SaveOriginalRotationsCameras()
    {
        currentlyRotatingCameras.Clear();
        for (int i = 0; i < selectedCameras.Count; i++)
        {
            var cam = selectedCameras[i];
            currentlyRotatingCameras.Add(cam);
            originalRotationsCameras[cam.assetID] = cam.GetCameraOrientation();
        }
    }

    public void FinishGizmoMovement()
    {
        if (!IsMovingGizmo)
            return;

        IsMovingGizmo = false;

        // deselect active gizmo, batch commit asset property changes, clear caches

        totalDistanceMoved = Vector3.Zero;
        totalScaleDistanceMoved = Vector3.Zero;
        totalBoxScaleDistanceMoved = Vector3.Zero;

        var selectedGizmo = activeGizmo;
        activeGizmo = null;
        if (selectedGizmo != null)
            selectedGizmo.isSelected = false;

        var movedAssets = new List<Asset>();
        if (selectedGizmo != null)
        {
            switch (CurrentGizmoMode)
            {
                case GizmoMode.Position:
                    for (int i = 0; i < currentlyMoving.Count; i++)
                        movedAssets.Add((Asset)currentlyMoving[i]);
                    break;
                case GizmoMode.PositionLocal:
                    if (selectedGizmo is BoxTrigPositionGizmo)
                    {
                        for (int i = 0; i < currentlyMovingBoxes.Count; i++)
                            movedAssets.Add(currentlyMovingBoxes[i]);
                    }
                    else
                    {
                        for (int i = 0; i < currentlyMoving.Count; i++)
                            movedAssets.Add((Asset)currentlyMoving[i]);
                    }
                    break;
                case GizmoMode.Rotation:
                    for (int i = 0; i < currentlyRotating.Count; i++)
                        movedAssets.Add((Asset)currentlyRotating[i]);
                    for (int i = 0; i < currentlyRotatingCameras.Count; i++)
                        movedAssets.Add(currentlyRotatingCameras[i]);
                    break;
                case GizmoMode.Scale:
                    for (int i = 0; i < currentlyScaling.Count; i++)
                        movedAssets.Add((Asset)currentlyScaling[i]);
                    for (int i = 0; i < currentlyMovingBoxes.Count; i++)
                        movedAssets.Add(currentlyMovingBoxes[i]);
                    break;
            }
        }

        var sessions = getArchiveSessions?.Invoke();
        List<IArchiveSession> affectedArchives = sessions != null
            ? sessions.Where(s => s != null && s.HasSelectedAssets).ToList()
            : [];

        int beganCount = 0;
        try
        {
            for (int i = 0; i < affectedArchives.Count; i++)
            {
                affectedArchives[i].BeginTransaction();
                beganCount++;
            }

            if (movedAssets.Count > 0)
            {
                for (int i = 0; i < affectedArchives.Count; i++)
                    affectedArchives[i].CommitAssetPropertyChanges(movedAssets, false);

                RefreshDragDependentTransforms();
            }
        }
        finally
        {
            originalPositions.Clear();
            currentlyMoving.Clear();
            currentlyRotating.Clear();
            currentlyScaling.Clear();
            originalPositionsBoxes.Clear();
            currentlyMovingBoxes.Clear();
            originalRotationsCameras.Clear();
            currentlyRotatingCameras.Clear();
            dragDependentAssets.Clear();
            dragMovedAssetIDs.Clear();
            dragMovedMarkerIDs.Clear();

            for (int i = 0; i < beganCount; i++)
                affectedArchives[i].EndTransaction();
        }
    }

    public void MouseMoveGizmos(Matrix viewProjection, int deltaX, int deltaY, bool grid)
    {
        if (!IsMovingGizmo || activeGizmo == null)
            return;

        switch (CurrentGizmoMode)
        {
            case GizmoMode.Position:
                if (currentlyMoving.Count != 0)
                    GizmoPositionMove(viewProjection, deltaX, deltaY, grid);
                break;
            case GizmoMode.Rotation:
                if (activeGizmo is RotationGizmo rotGizmo &&
                    (currentlyRotating.Count != 0 || currentlyRotatingCameras.Count != 0))
                {
                    totalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(totalDistanceMoved, rotGizmo.Type, deltaX);
                    float totalAngle = GizmoTransformMath.GetAxisComponent(totalDistanceMoved, rotGizmo.Type);

                    if (currentlyRotating.Count != 0)
                    {
                        if (RotationGizmoLocalAxis)
                            GizmoRotationLocalAxisMove(rotGizmo, totalAngle, grid);
                        else
                            GizmoRotationSingleAxisMove(rotGizmo, deltaX, totalAngle, grid);
                    }
                    if (currentlyRotatingCameras.Count != 0)
                        GizmoRotationCameraMove(rotGizmo, totalAngle, grid, RotationGizmoLocalAxis);
                }
                break;
            case GizmoMode.Scale:
                if (currentlyScaling.Count != 0)
                    GizmoScaleMove(viewProjection, deltaX, deltaY, grid);
                if (currentlyMovingBoxes.Count != 0)
                    GizmoScaleBoxesMove(viewProjection, deltaX, deltaY, grid);
                break;
            case GizmoMode.PositionLocal:
                if (currentlyMoving.Count != 0)
                    GizmoPositionLocalMove(viewProjection, deltaX, deltaY, grid);
                if (currentlyMovingBoxes.Count != 0)
                    GizmoPositionLocalBoxesMove(viewProjection, deltaX, deltaY, grid);
                break;
        }

        RefreshDragDependentTransforms();
    }

    private void GizmoPositionMove(Matrix viewProjection, int distanceX, int distanceY, bool grid)
    {
        if (activeGizmo is not PositionGizmo gizmo)
            return;

        float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, gizmo.AxisVector, viewProjection, distanceX, distanceY);
        float scaledMovement = movement * movementScale;

        totalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(totalDistanceMoved, gizmo.Type, scaledMovement);
        float totalAxisMovement = GizmoTransformMath.GetAxisComponent(totalDistanceMoved, gizmo.Type);

        foreach (var asset in currentlyMoving)
        {
            float assetMovement = scaledMovement;
            float assetTotalMovement = totalAxisMovement;
            if (gizmo.Type == GizmoType.Y && asset is AssetUI)
            {
                assetMovement *= -1;
                assetTotalMovement *= -1;
            }

            uint assetID = ((Asset)asset).assetID;

            if (asset is AssetTRIG trig && trig.Shape == TriggerShape.Box)
            {
                var originalPosition = originalPositions[assetID];
                var (Maximum, Minimum) = originalPositionsBoxes[assetID];
                switch (gizmo.Type)
                {
                    case GizmoType.X:
                        if (grid)
                        {
                            trig.PositionX = SnapToGrid(originalPosition.X + totalAxisMovement, gizmo.Type);
                            trig.MinimumX = SnapToGrid(Minimum.X + totalAxisMovement, gizmo.Type);
                            trig.MaximumX = SnapToGrid(Maximum.X + totalAxisMovement, gizmo.Type);
                        }
                        else
                        {
                            trig.PositionX += assetMovement;
                            trig.MinimumX += assetMovement;
                            trig.MaximumX += assetMovement;
                        }
                        break;
                    case GizmoType.Y:
                        if (grid)
                        {
                            trig.PositionY = SnapToGrid(originalPosition.Y + totalAxisMovement, gizmo.Type);
                            trig.MinimumY = SnapToGrid(Minimum.Y + totalAxisMovement, gizmo.Type);
                            trig.MaximumY = SnapToGrid(Maximum.Y + totalAxisMovement, gizmo.Type);
                        }
                        else
                        {
                            trig.PositionY += assetMovement;
                            trig.MinimumY += assetMovement;
                            trig.MaximumY += assetMovement;
                        }
                        break;
                    case GizmoType.Z:
                        if (grid)
                        {
                            trig.PositionZ = SnapToGrid(originalPosition.Z + totalAxisMovement, gizmo.Type);
                            trig.MinimumZ = SnapToGrid(Minimum.Z + totalAxisMovement, gizmo.Type);
                            trig.MaximumZ = SnapToGrid(Maximum.Z + totalAxisMovement, gizmo.Type);
                        }
                        else
                        {
                            trig.PositionZ += assetMovement;
                            trig.MinimumZ += assetMovement;
                            trig.MaximumZ += assetMovement;
                        }
                        break;
                }
            }
            else if (asset is AssetVOLU volu && volu.VolumeShape is VolumeBox vbox)
            {
                var originalPosition = originalPositions[assetID];
                var (Maximum, Minimum) = originalPositionsBoxes[assetID];
                switch (gizmo.Type)
                {
                    case GizmoType.X:
                        if (grid)
                        {
                            vbox.CenterX = SnapToGrid(originalPosition.X + totalAxisMovement, gizmo.Type);
                            vbox.MinimumX = SnapToGrid(Minimum.X + totalAxisMovement, gizmo.Type);
                            vbox.MaximumX = SnapToGrid(Maximum.X + totalAxisMovement, gizmo.Type);
                        }
                        else
                        {
                            vbox.CenterX += assetMovement;
                            vbox.MinimumX += assetMovement;
                            vbox.MaximumX += assetMovement;
                        }
                        break;
                    case GizmoType.Y:
                        if (grid)
                        {
                            vbox.CenterY = SnapToGrid(originalPosition.Y + totalAxisMovement, gizmo.Type);
                            vbox.MinimumY = SnapToGrid(Minimum.Y + totalAxisMovement, gizmo.Type);
                            vbox.MaximumY = SnapToGrid(Maximum.Y + totalAxisMovement, gizmo.Type);
                        }
                        else
                        {
                            vbox.CenterY += assetMovement;
                            vbox.MinimumY += assetMovement;
                            vbox.MaximumY += assetMovement;
                        }
                        break;
                    case GizmoType.Z:
                        if (grid)
                        {
                            vbox.CenterZ = SnapToGrid(originalPosition.Z + totalAxisMovement, gizmo.Type);
                            vbox.MinimumZ = SnapToGrid(Minimum.Z + totalAxisMovement, gizmo.Type);
                            vbox.MaximumZ = SnapToGrid(Maximum.Z + totalAxisMovement, gizmo.Type);
                        }
                        else
                        {
                            vbox.CenterZ += assetMovement;
                            vbox.MinimumZ += assetMovement;
                            vbox.MaximumZ += assetMovement;
                        }
                        break;
                }
            }
            else
            {
                var originalPosition = originalPositions[assetID];
                float originalAxisPosition = gizmo.Type switch
                {
                    GizmoType.X => originalPosition.X,
                    GizmoType.Y => originalPosition.Y,
                    _ => originalPosition.Z
                };
                float newPosition = grid
                    ? SnapToGrid(originalAxisPosition + assetTotalMovement, gizmo.Type)
                    : GetCurrentPosition(asset, gizmo.Type) + assetMovement;

                SetPosition(asset, gizmo.Type, newPosition);

                if (asset is AssetTRIG roundTrig)
                    SetTriggerMinimum(roundTrig, gizmo.Type, newPosition);
            }

            CreateTransformMatrix(asset);
        }
    }

    private static float GetCurrentPosition(IPositionableAsset asset, GizmoType axis)
    {
        return axis switch
        {
            GizmoType.X => asset.PositionX,
            GizmoType.Y => asset.PositionY,
            _ => asset.PositionZ
        };
    }

    private static void SetPosition(IPositionableAsset asset, GizmoType axis, float value)
    {
        switch (axis)
        {
            case GizmoType.X:
                asset.PositionX = value;
                break;
            case GizmoType.Y:
                asset.PositionY = value;
                break;
            case GizmoType.Z:
                asset.PositionZ = value;
                break;
        }
    }

    private static void SetTriggerMinimum(AssetTRIG trigger, GizmoType axis, float value)
    {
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

    private void GizmoPositionLocalBoxesMove(Matrix viewProjection, int distanceX, int distanceY, bool grid)
    {
        if (activeGizmo is not BoxTrigPositionGizmo gizmo)
            return;

        Vector3 movementDirection = Vector3.TransformCoordinate(gizmo.AxisVector, gizmo.Rotation);
        float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, distanceX, distanceY);
        float scaledMovement = movement * movementScale;

        totalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(totalDistanceMoved, gizmo.Type, scaledMovement);
        float totalAxisMovement = GizmoTransformMath.GetAxisComponent(totalDistanceMoved, gizmo.Type);

        foreach (var asset in currentlyMovingBoxes)
        {
            IVolumeAsset box = asset is AssetTRIG trigger ? trigger : (IVolumeAsset)((AssetVOLU)asset).VolumeShape;
            uint assetID = asset.assetID;

            float currentBound = gizmo.Type switch
            {
                GizmoType.X => box.MaximumX,
                GizmoType.MinX => box.MinimumX,
                GizmoType.Y => box.MaximumY,
                GizmoType.MinY => box.MinimumY,
                GizmoType.Z => box.MaximumZ,
                _ => box.MinimumZ
            };
            float newBound;

            if (grid)
            {
                var (Maximum, Minimum) = originalPositionsBoxes[assetID];
                float originalBound = gizmo.Type switch
                {
                    GizmoType.X => Maximum.X,
                    GizmoType.MinX => Minimum.X,
                    GizmoType.Y => Maximum.Y,
                    GizmoType.MinY => Minimum.Y,
                    GizmoType.Z => Maximum.Z,
                    _ => Minimum.Z
                };
                newBound = SnapToGrid(originalBound + totalAxisMovement, gizmo.Type);
            }
            else
            {
                newBound = currentBound + scaledMovement;
            }

            switch (gizmo.Type)
            {
                case GizmoType.X:
                    box.MaximumX = newBound;
                    break;
                case GizmoType.MinX:
                    box.MinimumX = newBound;
                    break;
                case GizmoType.Y:
                    box.MaximumY = newBound;
                    break;
                case GizmoType.MinY:
                    box.MinimumY = newBound;
                    break;
                case GizmoType.Z:
                    box.MaximumZ = newBound;
                    break;
                case GizmoType.MinZ:
                    box.MinimumZ = newBound;
                    break;
            }

            CreateTransformMatrix(asset);
        }
    }

    private void GizmoRotationLocalAxisMove(RotationGizmo gizmo, float angle, bool grid)
    {
        Vector3 localAxis = gizmo.Type switch
        {
            GizmoType.Yaw => Vector3.UnitY,
            GizmoType.Pitch => Vector3.UnitX,
            _ => Vector3.UnitZ
        };

        Matrix deltaRotation = Matrix.RotationAxis(localAxis, MathUtil.DegreesToRadians(angle));

        foreach (var ra in currentlyRotating)
        {
            Vector3 original = originalPositions[((Asset)ra).assetID];
            Matrix originalRotation = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(original.X),
                MathUtil.DegreesToRadians(original.Y),
                MathUtil.DegreesToRadians(original.Z));
            Matrix result = deltaRotation * originalRotation;

            float pitch = (float)Math.Asin(Math.Clamp(-result.M32, -1f, 1f));
            float cosPitch = (float)Math.Cos(pitch);
            float yaw, roll;
            if (Math.Abs(cosPitch) > 0.0001f)
            {
                yaw = (float)Math.Atan2(result.M31, result.M33);
                roll = (float)Math.Atan2(result.M12, result.M22);
            }
            else
            {
                yaw = (float)Math.Atan2(-result.M13, result.M11);
                roll = 0f;
            }

            if (grid)
            {
                ra.Yaw = SnapToIncrement(MathUtil.RadiansToDegrees(yaw));
                ra.Pitch = SnapToIncrement(MathUtil.RadiansToDegrees(pitch));
                ra.Roll = SnapToIncrement(MathUtil.RadiansToDegrees(roll));
            }
            else
            {
                ra.Yaw = MathUtil.RadiansToDegrees(yaw);
                ra.Pitch = MathUtil.RadiansToDegrees(pitch);
                ra.Roll = MathUtil.RadiansToDegrees(roll);
            }

            CreateTransformMatrix(ra);
        }
    }

    private void GizmoRotationSingleAxisMove(RotationGizmo gizmo, int distanceX, float totalAxisMovement, bool grid)
    {
        foreach (var ra in currentlyRotating)
        {
            switch (gizmo.Type)
            {
                case GizmoType.Yaw:
                    if (grid)
                        ra.Yaw = SnapToIncrement(originalPositions[((Asset)ra).assetID].X + totalAxisMovement);
                    else
                        ra.Yaw += distanceX;
                    break;
                case GizmoType.Pitch:
                    if (grid)
                        ra.Pitch = SnapToIncrement(originalPositions[((Asset)ra).assetID].Y + totalAxisMovement);
                    else
                        ra.Pitch += distanceX;
                    break;
                case GizmoType.Roll:
                    if (grid)
                        ra.Roll = SnapToIncrement(originalPositions[((Asset)ra).assetID].Z + totalAxisMovement);
                    else
                        ra.Roll += distanceX;
                    break;
            }

            CreateTransformMatrix(ra);
        }
    }

    private void GizmoScaleMove(Matrix viewProjection, int distanceX, int distanceY, bool grid)
    {
        if (activeGizmo is not ScaleGizmo gizmo)
            return;

        float movement;
        if (gizmo.Type != GizmoType.ScaleAll)
        {
            Vector3 movementDirection = Vector3.TransformCoordinate(gizmo.AxisVector, gizmo.Rotation);
            movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, distanceX, distanceY) / 40f;
        }
        else
        {
            movement = distanceX / 40f;
        }

        totalScaleDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(totalScaleDistanceMoved, gizmo.Type, movement);

        foreach (var asset in currentlyScaling)
        {
            Vector3 originalScale = originalPositions[((Asset)asset).assetID];
            switch (gizmo.Type)
            {
                case GizmoType.ScaleX:
                    asset.ScaleX = grid
                        ? SnapToGrid(originalScale.X + totalScaleDistanceMoved.X, GizmoType.ScaleX)
                        : originalScale.X + totalScaleDistanceMoved.X;
                    break;
                case GizmoType.ScaleY:
                    asset.ScaleY = grid
                        ? SnapToGrid(originalScale.Y + totalScaleDistanceMoved.Y, GizmoType.ScaleY)
                        : originalScale.Y + totalScaleDistanceMoved.Y;
                    break;
                case GizmoType.ScaleZ:
                    asset.ScaleZ = grid
                        ? SnapToGrid(originalScale.Z + totalScaleDistanceMoved.Z, GizmoType.ScaleZ)
                        : originalScale.Z + totalScaleDistanceMoved.Z;
                    break;
                case GizmoType.ScaleAll:
                    float factor = MathF.Exp(totalScaleDistanceMoved.X / 10f);
                    float scaleX = originalScale.X * factor;
                    float scaleY = originalScale.Y * factor;
                    float scaleZ = originalScale.Z * factor;
                    if (grid)
                    {
                        asset.ScaleX = SnapToGrid(scaleX, GizmoType.ScaleX);
                        asset.ScaleY = SnapToGrid(scaleY, GizmoType.ScaleY);
                        asset.ScaleZ = SnapToGrid(scaleZ, GizmoType.ScaleZ);
                    }
                    else
                    {
                        asset.ScaleX = scaleX;
                        asset.ScaleY = scaleY;
                        asset.ScaleZ = scaleZ;
                    }
                    break;
            }

            CreateTransformMatrix(asset);
        }
    }

    private void GizmoScaleBoxesMove(Matrix viewProjection, int distanceX, int distanceY, bool grid)
    {
        if (activeGizmo is not ScaleGizmo gizmo)
            return;

        float movement;
        if (gizmo.Type != GizmoType.ScaleAll)
        {
            Vector3 movementDirection = Vector3.TransformCoordinate(gizmo.AxisVector, gizmo.Rotation);
            movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, distanceX, distanceY);
        }
        else
        {
            movement = distanceX;
        }
        float scaledMovement = movement * movementScale;

        totalBoxScaleDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(totalBoxScaleDistanceMoved, gizmo.Type, scaledMovement);

        foreach (var asset in currentlyMovingBoxes)
        {
            var box = asset is AssetTRIG trig ? trig : (IVolumeAsset)((AssetVOLU)asset).VolumeShape;
            uint assetID = asset.assetID;

            if (gizmo.Type == GizmoType.ScaleAll)
            {
                var (Maximum, Minimum) = originalPositionsBoxes[assetID];
                float factor = MathF.Exp(totalBoxScaleDistanceMoved.X / 10f);
                float centerX = (Maximum.X + Minimum.X) / 2f;
                float centerY = (Maximum.Y + Minimum.Y) / 2f;
                float centerZ = (Maximum.Z + Minimum.Z) / 2f;
                float halfX = (Maximum.X - Minimum.X) / 2f * factor;
                float halfY = (Maximum.Y - Minimum.Y) / 2f * factor;
                float halfZ = (Maximum.Z - Minimum.Z) / 2f * factor;
                float maximumX = centerX + halfX;
                float minimumX = centerX - halfX;
                float maximumY = centerY + halfY;
                float minimumY = centerY - halfY;
                float maximumZ = centerZ + halfZ;
                float minimumZ = centerZ - halfZ;
                if (grid)
                {
                    box.MaximumX = SnapToGrid(maximumX, GizmoType.X);
                    box.MinimumX = SnapToGrid(minimumX, GizmoType.X);
                    box.MaximumY = SnapToGrid(maximumY, GizmoType.Y);
                    box.MinimumY = SnapToGrid(minimumY, GizmoType.Y);
                    box.MaximumZ = SnapToGrid(maximumZ, GizmoType.Z);
                    box.MinimumZ = SnapToGrid(minimumZ, GizmoType.Z);
                }
                else
                {
                    box.MaximumX = maximumX;
                    box.MinimumX = minimumX;
                    box.MaximumY = maximumY;
                    box.MinimumY = minimumY;
                    box.MaximumZ = maximumZ;
                    box.MinimumZ = minimumZ;
                }
            }
            else if (grid)
            {
                var (Maximum, Minimum) = originalPositionsBoxes[assetID];
                switch (gizmo.Type)
                {
                    case GizmoType.ScaleX:
                        box.MaximumX = SnapToGrid(Maximum.X + totalBoxScaleDistanceMoved.X, GizmoType.X);
                        box.MinimumX = SnapToGrid(Minimum.X - totalBoxScaleDistanceMoved.X, GizmoType.X);
                        break;
                    case GizmoType.ScaleY:
                        box.MaximumY = SnapToGrid(Maximum.Y + totalBoxScaleDistanceMoved.Y, GizmoType.Y);
                        box.MinimumY = SnapToGrid(Minimum.Y - totalBoxScaleDistanceMoved.Y, GizmoType.Y);
                        break;
                    case GizmoType.ScaleZ:
                        box.MaximumZ = SnapToGrid(Maximum.Z + totalBoxScaleDistanceMoved.Z, GizmoType.Z);
                        box.MinimumZ = SnapToGrid(Minimum.Z - totalBoxScaleDistanceMoved.Z, GizmoType.Z);
                        break;
                }
            }
            else
            {
                switch (gizmo.Type)
                {
                    case GizmoType.ScaleX:
                        box.MaximumX += scaledMovement;
                        box.MinimumX -= scaledMovement;
                        break;
                    case GizmoType.ScaleY:
                        box.MaximumY += scaledMovement;
                        box.MinimumY -= scaledMovement;
                        break;
                    case GizmoType.ScaleZ:
                        box.MaximumZ += scaledMovement;
                        box.MinimumZ -= scaledMovement;
                        break;
                }
            }

            CreateTransformMatrix(asset);
        }
    }

    private void GizmoPositionLocalMove(Matrix viewProjection, int distanceX, int distanceY, bool grid)
    {
        if (activeGizmo is not PositionGizmo gizmo)
            return;

        Vector3 movementDirection = Vector3.Normalize(Vector3.TransformNormal(gizmo.AxisVector, gizmo.Rotation));
        float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, distanceX, distanceY);
        float scaledMovement = movement * movementScale;

        totalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(totalDistanceMoved, gizmo.Type, scaledMovement);
        float totalAxisMovement = GizmoTransformMath.GetAxisComponent(totalDistanceMoved, gizmo.Type);
        float offset = grid ? SnapToGrid(totalAxisMovement, gizmo.Type) : totalAxisMovement;
        Vector3 displacement = movementDirection * offset;

        foreach (var asset in currentlyMoving)
        {
            Vector3 originalPosition = originalPositions[((Asset)asset).assetID];
            Vector3 newPosition = originalPosition + displacement;
            asset.PositionX = newPosition.X;
            asset.PositionY = newPosition.Y;
            asset.PositionZ = newPosition.Z;

            if (asset is AssetTRIG trig && trig.Shape != TriggerShape.Box)
            {
                trig.MinimumX = trig.PositionX;
                trig.MinimumY = trig.PositionY;
                trig.MinimumZ = trig.PositionZ;
            }

            CreateTransformMatrix(asset);
        }
    }

    private void GizmoRotationCameraMove(RotationGizmo gizmo, float totalAngle, bool grid, bool localAxis)
    {
        float angle = grid ? SnapToIncrement(totalAngle) : totalAngle;

        foreach (var cam in currentlyRotatingCameras)
        {
            (Vector3 Forward, Vector3 Up, Vector3 Left) = originalRotationsCameras[cam.assetID];

            Vector3 rotationAxis;

            if (localAxis)
            {
                rotationAxis = gizmo.Type switch
                {
                    GizmoType.Yaw => Up,
                    GizmoType.Pitch => Left,
                    _ => Forward
                };
            }
            else
            {
                rotationAxis = gizmo.AxisVector;
            }

            cam.ApplyRotation(Forward, Up, rotationAxis, angle);

            CreateTransformMatrix(cam);
        }
    }

    private static float SnapToIncrement(float value, float increment = 15.0f) =>
        GizmoTransformMath.SnapToIncrement(value, increment);

    private float SnapToGrid(float value, GizmoType gizmo) =>
        GizmoTransformMath.SnapToGrid(value, gizmo, Grid);
}