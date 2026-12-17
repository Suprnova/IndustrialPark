using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Gizmos;

public sealed class GizmoDragSession
{
    private readonly List<IPositionableAsset> currentlyMoving = [];
    private readonly List<IRotatableAsset> currentlyRotating = [];
    private readonly List<IScalableAsset> currentlyScaling = [];
    private readonly List<Asset> currentlyMovingBoxes = [];
    private readonly List<AssetCAM> currentlyRotatingCameras = [];
    private readonly List<IRenderableAsset> dragDependentAssets = [];
    private readonly HashSet<uint> dragMovedAssetIDs = [];
    private readonly HashSet<uint> dragMovedMarkerIDs = [];

    private readonly Dictionary<uint, Vector3> originalPositions = [];
    private readonly Dictionary<uint, (Vector3 Maximum, Vector3 Minimum)> originalBoxBounds = [];
    private readonly Dictionary<uint, (Vector3 Forward, Vector3 Up, Vector3 Left)> originalCameraOrientations = [];

    public bool IsActive { get; private set; }
    public bool HasAppliedMovement { get; private set; }
    public GizmoBase ActiveGizmo { get; private set; }
    public GizmoMode ActiveMode { get; private set; } = GizmoMode.None;

    public Vector3 TotalDistanceMoved { get; set; } = Vector3.Zero;
    public Vector3 TotalScaleDistanceMoved { get; set; } = Vector3.Zero;
    public Vector3 TotalBoxScaleDistanceMoved { get; set; } = Vector3.Zero;

    public IReadOnlyList<IPositionableAsset> CurrentlyMoving => currentlyMoving;
    public IReadOnlyList<IRotatableAsset> CurrentlyRotating => currentlyRotating;
    public IReadOnlyList<IScalableAsset> CurrentlyScaling => currentlyScaling;
    public IReadOnlyList<Asset> CurrentlyMovingBoxes => currentlyMovingBoxes;
    public IReadOnlyList<AssetCAM> CurrentlyRotatingCameras => currentlyRotatingCameras;
    public IReadOnlyList<IRenderableAsset> DragDependentAssets => dragDependentAssets;

    public IReadOnlyDictionary<uint, Vector3> OriginalPositions => originalPositions;
    public IReadOnlyDictionary<uint, (Vector3 Maximum, Vector3 Minimum)> OriginalBoxBounds => originalBoxBounds;
    public IReadOnlyDictionary<uint, (Vector3 Forward, Vector3 Up, Vector3 Left)> OriginalCameraOrientations => originalCameraOrientations;

    public void Begin(
        GizmoMode mode,
        GizmoBase gizmo,
        GizmoPlacementCalculator placement,
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<IRenderableAsset>> collectDependentAssets = null,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions = null)
    {
        if (gizmo == null || placement == null)
            return;

        ClearCaches();

        switch (mode)
        {
            case GizmoMode.Position:
                SaveOriginalPositions(placement.SelectedClickableAssets);
                SaveOriginalBoxBounds(placement.SelectedAssets);
                break;
            case GizmoMode.Rotation:
                SaveOriginalRotations(placement.SelectedRotatableAssets);
                SaveOriginalCameraOrientations(placement.SelectedCameras);
                break;
            case GizmoMode.Scale:
                SaveOriginalBoxBounds(placement.SelectedAssets);
                SaveOriginalScales(placement.SelectedScalableAssets);
                break;
            case GizmoMode.PositionLocal:
                if (gizmo is BoxTrigPositionGizmo)
                    SaveOriginalBoxBounds(placement.SelectedAssets);
                else
                    SaveOriginalPositions(placement.SelectedClickableAssets);
                break;
            default:
                return;
        }

        TotalDistanceMoved = Vector3.Zero;
        TotalScaleDistanceMoved = Vector3.Zero;
        TotalBoxScaleDistanceMoved = Vector3.Zero;
        ActiveMode = mode;
        ActiveGizmo = gizmo;
        gizmo.isSelected = true;
        IsActive = true;
        HasAppliedMovement = false;

        CaptureDragDependentAssets(collectDependentAssets, getArchiveSessions);
    }

    public void MarkMovementApplied()
    {
        if (IsActive)
            HasAppliedMovement = true;
    }

    public void RefreshDependentTransforms(IRenderContext renderContext)
    {
        if (renderContext == null || dragDependentAssets.Count == 0)
            return;

        for (int i = 0; i < dragDependentAssets.Count; i++)
            renderContext.CalculateTransformation(dragDependentAssets[i]);
    }

    public void Finish(
        IRenderContext renderContext,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions)
    {
        if (!IsActive)
            return;

        IsActive = false;

        bool movementApplied = HasAppliedMovement;
        HasAppliedMovement = false;

        TotalDistanceMoved = Vector3.Zero;
        TotalScaleDistanceMoved = Vector3.Zero;
        TotalBoxScaleDistanceMoved = Vector3.Zero;

        var selectedGizmo = ActiveGizmo;
        var mode = ActiveMode;
        ActiveGizmo = null;
        ActiveMode = GizmoMode.None;
        if (selectedGizmo != null)
            selectedGizmo.isSelected = false;

        if (!movementApplied)
        {
            ClearCaches();
            return;
        }

        var movedAssets = CollectMovedAssets(mode, selectedGizmo);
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

                RefreshDependentTransforms(renderContext);
            }
        }
        finally
        {
            ClearCaches();

            for (int i = 0; i < beganCount; i++)
                affectedArchives[i].EndTransaction();
        }
    }

    private List<Asset> CollectMovedAssets(GizmoMode mode, GizmoBase selectedGizmo)
    {
        var movedAssets = new List<Asset>();
        if (selectedGizmo == null)
            return movedAssets;

        switch (mode)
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

        return movedAssets;
    }

    private void SaveOriginalPositions(IReadOnlyList<IPositionableAsset> clickableAssets)
    {
        currentlyMoving.Clear();
        for (int i = 0; i < clickableAssets.Count; i++)
        {
            var asset = clickableAssets[i];
            if (!GizmoPlacementCalculator.CanUsePositionGizmo(asset))
                continue;
            currentlyMoving.Add(asset);
            originalPositions[((Asset)asset).assetID] = new Vector3(asset.PositionX, asset.PositionY, asset.PositionZ);
        }
    }

    private void SaveOriginalRotations(IReadOnlyList<IRotatableAsset> rotatableAssets)
    {
        currentlyRotating.Clear();
        for (int i = 0; i < rotatableAssets.Count; i++)
        {
            var asset = rotatableAssets[i];
            currentlyRotating.Add(asset);
            originalPositions[((Asset)asset).assetID] = new Vector3(asset.Yaw, asset.Pitch, asset.Roll);
        }
    }

    private void SaveOriginalScales(IReadOnlyList<IScalableAsset> scalableAssets)
    {
        currentlyScaling.Clear();
        for (int i = 0; i < scalableAssets.Count; i++)
        {
            var asset = scalableAssets[i];
            if (!GizmoPlacementCalculator.CanUseScaleGizmo(asset) || currentlyMovingBoxes.Contains((Asset)asset))
                continue;
            currentlyScaling.Add(asset);
            originalPositions[((Asset)asset).assetID] = new Vector3(asset.ScaleX, asset.ScaleY, asset.ScaleZ);
        }
    }

    private void SaveOriginalBoxBounds(IReadOnlyList<Asset> assets)
    {
        currentlyMovingBoxes.Clear();
        for (int i = 0; i < assets.Count; i++)
        {
            var asset = assets[i];
            if (asset is AssetTRIG { Shape: TriggerShape.Box } trig)
            {
                currentlyMovingBoxes.Add(asset);
                originalBoxBounds[asset.assetID] = (
                    new Vector3(trig.MaximumX, trig.MaximumY, trig.MaximumZ),
                    new Vector3(trig.MinimumX, trig.MinimumY, trig.MinimumZ));
            }
            else if (asset is AssetVOLU { VolumeShape: VolumeBox box })
            {
                currentlyMovingBoxes.Add(asset);
                originalBoxBounds[asset.assetID] = (
                    new Vector3(box.MaximumX, box.MaximumY, box.MaximumZ),
                    new Vector3(box.MinimumX, box.MinimumY, box.MinimumZ));
            }
        }
    }

    private void SaveOriginalCameraOrientations(IReadOnlyList<AssetCAM> cameras)
    {
        currentlyRotatingCameras.Clear();
        for (int i = 0; i < cameras.Count; i++)
        {
            var cam = cameras[i];
            currentlyRotatingCameras.Add(cam);
            originalCameraOrientations[cam.assetID] = cam.GetCameraOrientation();
        }
    }

    private void CaptureDragDependentAssets(
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<IRenderableAsset>> collectDependentAssets,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions)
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

    private void ClearCaches()
    {
        originalPositions.Clear();
        currentlyMoving.Clear();
        currentlyRotating.Clear();
        currentlyScaling.Clear();
        originalBoxBounds.Clear();
        currentlyMovingBoxes.Clear();
        originalCameraOrientations.Clear();
        currentlyRotatingCameras.Clear();
        dragDependentAssets.Clear();
        dragMovedAssetIDs.Clear();
        dragMovedMarkerIDs.Clear();
    }
}
