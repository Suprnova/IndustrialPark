using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Gizmos;

public sealed class GizmoDragSession
{
    private readonly List<IAssetTransformAdapter> currentlyMoving = [];
    private readonly List<IAssetTransformAdapter> currentlyRotating = [];
    private readonly List<IAssetTransformAdapter> currentlyScaling = [];
    private readonly List<IAssetTransformAdapter> currentlyMovingBoxes = [];
    private readonly List<IAssetTransformAdapter> currentlyRotatingCameras = [];
    private readonly List<AssetHost> dragDependentHosts = [];
    private readonly HashSet<AssetHost> dragDependentHostSet = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<AssetHost> movedHostSet = new(ReferenceEqualityComparer.Instance);
    private readonly UniqueAssetHostCollection dragDependentHostCollector;
    private readonly HashSet<uint> dragMovedAssetIDs = [];
    private readonly HashSet<uint> dragMovedMarkerIDs = [];

    private readonly Dictionary<AssetHost, Vector3> originalPositions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssetHost, Matrix> originalRotationMatrices = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssetHost, (Vector3 Maximum, Vector3 Minimum)> originalBoxBounds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssetHost, (Vector3 Forward, Vector3 Up, Vector3 Left)> originalCameraOrientations = new(ReferenceEqualityComparer.Instance);
    private bool dependentsNeedRefresh;

    public GizmoDragSession()
    {
        dragDependentHostCollector = new UniqueAssetHostCollection(dragDependentHosts, dragDependentHostSet);
    }

    public bool IsActive { get; private set; }
    public bool HasAppliedMovement { get; private set; }
    public bool HasAccumulatedDelta { get; private set; }
    public GizmoBase ActiveGizmo { get; private set; }
    public GizmoMode ActiveMode { get; private set; } = GizmoMode.None;

    public Vector3 TotalDistanceMoved { get; set; } = Vector3.Zero;
    public Vector3 TotalScaleDistanceMoved { get; set; } = Vector3.Zero;
    public Vector3 TotalBoxScaleDistanceMoved { get; set; } = Vector3.Zero;

    internal bool? LastAppliedGrid { get; private set; }
    internal Vector3 LastAppliedGridSize { get; private set; }
    internal bool? LastAppliedRotationLocalAxis { get; private set; }
    internal float? LastAppliedLocalOffset { get; set; }
    internal float? LastAppliedCameraAngle { get; set; }
    internal bool? LastAppliedCameraLocalAxis { get; set; }

    public IReadOnlyList<IAssetTransformAdapter> CurrentlyMoving => currentlyMoving;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyRotating => currentlyRotating;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyScaling => currentlyScaling;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyMovingBoxes => currentlyMovingBoxes;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyRotatingCameras => currentlyRotatingCameras;
    public IReadOnlyList<AssetHost> DragDependentHosts => dragDependentHosts;
    public IReadOnlyList<Asset> DragDependentAssets => dragDependentHosts
        .Select(h => h.LegacyAsset)
        .Where(a => a != null)
        .ToList();

    public IReadOnlyDictionary<AssetHost, Vector3> OriginalPositions => originalPositions;
    public IReadOnlyDictionary<AssetHost, Matrix> OriginalRotationMatrices => originalRotationMatrices;
    public IReadOnlyDictionary<AssetHost, (Vector3 Maximum, Vector3 Minimum)> OriginalBoxBounds => originalBoxBounds;
    public IReadOnlyDictionary<AssetHost, (Vector3 Forward, Vector3 Up, Vector3 Left)> OriginalCameraOrientations => originalCameraOrientations;

    public void Begin(
        GizmoMode mode,
        GizmoBase gizmo,
        GizmoPlacementCalculator placement,
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<AssetHost>> collectDependentHosts = null,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions = null)
    {
        if (gizmo == null || placement == null)
            return;

        ClearCaches();

        switch (mode)
        {
            case GizmoMode.Position:
                SaveOriginalPositions(placement.SelectedTargets);
                SaveOriginalBoxBounds(placement.SelectedTargets);
                break;
            case GizmoMode.Rotation:
                SaveOriginalRotations(placement.SelectedTargets);
                SaveOriginalCameraOrientations(placement.SelectedTargets);
                break;
            case GizmoMode.Scale:
                SaveOriginalBoxBounds(placement.SelectedTargets);
                SaveOriginalScales(placement.SelectedTargets);
                break;
            case GizmoMode.PositionLocal:
                if (gizmo is BoxTrigPositionGizmo)
                    SaveOriginalBoxBounds(placement.SelectedTargets);
                else
                    SaveOriginalPositions(placement.SelectedTargets);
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
        HasAccumulatedDelta = false;
        dependentsNeedRefresh = false;

        CaptureDragDependentHosts(collectDependentHosts, getArchiveSessions);
    }

    internal void MarkDeltaAccumulated()
    {
        if (IsActive)
            HasAccumulatedDelta = true;
    }

    internal void RecordAppliedParameters(bool grid, Vector3 gridSize, bool rotationLocalAxis)
    {
        LastAppliedGrid = grid;
        LastAppliedGridSize = gridSize;
        LastAppliedRotationLocalAxis = rotationLocalAxis;
    }

    public void MarkMovementApplied()
    {
        if (IsActive)
        {
            HasAppliedMovement = true;
            HasAccumulatedDelta = true;
            dependentsNeedRefresh = true;
        }
    }

    public void RefreshDependentTransforms(IRenderContext renderContext)
    {
        dependentsNeedRefresh = false;
        if (renderContext == null || dragDependentHosts.Count == 0)
            return;

        for (int i = 0; i < dragDependentHosts.Count; i++)
            renderContext.CalculateTransformation(dragDependentHosts[i]);
    }

    public void Finish(
        IRenderContext renderContext,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions)
    {
        if (!IsActive)
            return;

        IsActive = false;

        bool movementApplied = HasAppliedMovement;
        bool refreshDependents = dependentsNeedRefresh;
        HasAppliedMovement = false;
        HasAccumulatedDelta = false;
        dependentsNeedRefresh = false;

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

        var movedHosts = CollectMovedHosts(mode, selectedGizmo);
        List<IArchiveSession> affectedArchives = CollectAffectedArchives(getArchiveSessions?.Invoke(), movedHosts);

        int beganCount = 0;
        try
        {
            for (int i = 0; i < affectedArchives.Count; i++)
            {
                affectedArchives[i].BeginTransaction();
                beganCount++;
            }

            if (movedHosts.Count > 0)
            {
                for (int i = 0; i < affectedArchives.Count; i++)
                    affectedArchives[i].CommitAssetPropertyChanges(movedHosts, false);

                if (refreshDependents)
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

    private static List<IArchiveSession> CollectAffectedArchives(
        IEnumerable<IArchiveSession> sessions,
        IReadOnlyList<AssetHost> movedHosts)
    {
        if (sessions == null)
            return [];

        var affectedArchives = new List<IArchiveSession>();
        var visitedSessions = new HashSet<IArchiveSession>(ReferenceEqualityComparer.Instance);
        bool hasMovedHosts = movedHosts != null && movedHosts.Count > 0;

        foreach (var session in sessions)
        {
            if (session == null || !visitedSessions.Add(session))
                continue;

            if (session.HasSelectedAssets || (hasMovedHosts && ContainsAnyMovedHost(session, movedHosts)))
                affectedArchives.Add(session);
        }

        return affectedArchives;
    }

    private static bool ContainsAnyMovedHost(IArchiveSession session, IReadOnlyList<AssetHost> movedHosts)
    {
        for (int i = 0; i < movedHosts.Count; i++)
        {
            var host = movedHosts[i];
            if (host != null && session.ContainsAsset(host.AssetID))
                return true;
        }

        return false;
    }

    private List<AssetHost> CollectMovedHosts(GizmoMode mode, GizmoBase selectedGizmo)
    {
        movedHostSet.Clear();
        if (selectedGizmo == null)
            return [];

        int initialCapacity = mode switch
        {
            GizmoMode.Position => currentlyMoving.Count,
            GizmoMode.PositionLocal => selectedGizmo is BoxTrigPositionGizmo
                ? currentlyMovingBoxes.Count
                : currentlyMoving.Count,
            GizmoMode.Rotation => currentlyRotating.Count + currentlyRotatingCameras.Count,
            GizmoMode.Scale => currentlyScaling.Count + currentlyMovingBoxes.Count,
            _ => 0
        };

        var movedHosts = new List<AssetHost>(initialCapacity);

        void AddMovedTarget(IAssetTransformAdapter target, bool includeLinkedMarker = false)
        {
            AssetHost host = target?.Host;
            if (host == null)
                return;

            if (movedHostSet.Add(host))
                movedHosts.Add(host);

            if (includeLinkedMarker &&
                target.TryGetLinkedMarkerHost(out AssetHost markerHost) &&
                markerHost != null &&
                movedHostSet.Add(markerHost))
            {
                movedHosts.Add(markerHost);
            }
        }

        switch (mode)
        {
            case GizmoMode.Position:
                for (int i = 0; i < currentlyMoving.Count; i++)
                    AddMovedTarget(currentlyMoving[i], includeLinkedMarker: true);
                break;
            case GizmoMode.PositionLocal:
                if (selectedGizmo is BoxTrigPositionGizmo)
                {
                    for (int i = 0; i < currentlyMovingBoxes.Count; i++)
                        AddMovedTarget(currentlyMovingBoxes[i]);
                }
                else
                {
                    for (int i = 0; i < currentlyMoving.Count; i++)
                        AddMovedTarget(currentlyMoving[i], includeLinkedMarker: true);
                }
                break;
            case GizmoMode.Rotation:
                for (int i = 0; i < currentlyRotating.Count; i++)
                    AddMovedTarget(currentlyRotating[i]);
                for (int i = 0; i < currentlyRotatingCameras.Count; i++)
                    AddMovedTarget(currentlyRotatingCameras[i]);
                break;
            case GizmoMode.Scale:
                for (int i = 0; i < currentlyScaling.Count; i++)
                    AddMovedTarget(currentlyScaling[i]);
                for (int i = 0; i < currentlyMovingBoxes.Count; i++)
                    AddMovedTarget(currentlyMovingBoxes[i]);
                break;
        }

        return movedHosts;
    }

    private void SaveOriginalPositions(IReadOnlyList<IAssetTransformAdapter> movableTargets)
    {
        currentlyMoving.Clear();
        for (int i = 0; i < movableTargets.Count; i++)
        {
            var target = movableTargets[i];
            if (!target.CanMove || target.Host == null)
                continue;
            currentlyMoving.Add(target);
            originalPositions[target.Host] = target.Position;
        }
    }

    private void SaveOriginalRotations(IReadOnlyList<IAssetTransformAdapter> targets)
    {
        currentlyRotating.Clear();
        for (int i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (!target.CanRotate || target.Host == null)
                continue;
            currentlyRotating.Add(target);
            Vector3 euler = target.RotationEulerDegrees;
            originalPositions[target.Host] = euler;
            originalRotationMatrices[target.Host] = GizmoPlacementCalculator.GetRotationMatrix(euler.X, euler.Y, euler.Z);
        }
    }

    private void SaveOriginalScales(IReadOnlyList<IAssetTransformAdapter> scalableTargets)
    {
        currentlyScaling.Clear();
        for (int i = 0; i < scalableTargets.Count; i++)
        {
            var target = scalableTargets[i];
            if (!target.CanScale || target.HasBoxBounds || target.Host == null)
                continue;
            currentlyScaling.Add(target);
            originalPositions[target.Host] = target.Scale;
        }
    }

    private void SaveOriginalBoxBounds(IReadOnlyList<IAssetTransformAdapter> boxTargets)
    {
        currentlyMovingBoxes.Clear();
        for (int i = 0; i < boxTargets.Count; i++)
        {
            var target = boxTargets[i];
            if (!target.HasBoxBounds || target.Host == null)
                continue;

            currentlyMovingBoxes.Add(target);
            var (min, max) = target.BoxBounds;
            originalBoxBounds[target.Host] = (max, min);
        }
    }

    private void SaveOriginalCameraOrientations(IReadOnlyList<IAssetTransformAdapter> targets)
    {
        currentlyRotatingCameras.Clear();
        for (int i = 0; i < targets.Count; i++)
        {
            var cam = targets[i];
            if (!cam.IsCamera || cam.Host == null)
                continue;
            currentlyRotatingCameras.Add(cam);
            originalCameraOrientations[cam.Host] = cam.GetCameraOrientation();
        }
    }

    private void CaptureDragDependentHosts(
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<AssetHost>> collectDependentHosts,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions)
    {
        dragDependentHosts.Clear();
        dragDependentHostSet.Clear();
        dragMovedAssetIDs.Clear();
        dragMovedMarkerIDs.Clear();

        void TrackTarget(IAssetTransformAdapter target)
        {
            if (target.IsPositionable)
            {
                dragMovedAssetIDs.Add(target.AssetID);
                if (target.IsMarker)
                    dragMovedMarkerIDs.Add(target.AssetID);
            }

            uint linkedMarkerId = target.LinkedMarkerAssetId;
            if (linkedMarkerId != 0)
            {
                dragMovedMarkerIDs.Add(linkedMarkerId);
                dragMovedAssetIDs.Add(linkedMarkerId);
                if (target.TryGetLinkedMarkerHost(out AssetHost markerHost) &&
                    markerHost != null &&
                    dragDependentHostSet.Add(markerHost))
                {
                    dragDependentHosts.Add(markerHost);
                }
            }
        }

        for (int i = 0; i < currentlyMoving.Count; i++)
            TrackTarget(currentlyMoving[i]);
        for (int i = 0; i < currentlyRotating.Count; i++)
            TrackTarget(currentlyRotating[i]);
        for (int i = 0; i < currentlyScaling.Count; i++)
            TrackTarget(currentlyScaling[i]);
        for (int i = 0; i < currentlyMovingBoxes.Count; i++)
            TrackTarget(currentlyMovingBoxes[i]);
        for (int i = 0; i < currentlyRotatingCameras.Count; i++)
            TrackTarget(currentlyRotatingCameras[i]);

        if (dragMovedAssetIDs.Count == 0)
            return;

        if (collectDependentHosts != null)
        {
            collectDependentHosts(dragMovedAssetIDs, dragMovedMarkerIDs, dragDependentHostCollector);
            return;
        }

        var sessions = getArchiveSessions?.Invoke();
        if (sessions == null)
            return;

        foreach (var session in sessions)
            session?.CollectReferencedTransformHosts(dragMovedAssetIDs, dragMovedMarkerIDs, dragDependentHostCollector);
    }

    private void ClearCaches()
    {
        originalPositions.Clear();
        originalRotationMatrices.Clear();
        currentlyMoving.Clear();
        currentlyRotating.Clear();
        currentlyScaling.Clear();
        originalBoxBounds.Clear();
        currentlyMovingBoxes.Clear();
        originalCameraOrientations.Clear();
        currentlyRotatingCameras.Clear();
        dragDependentHosts.Clear();
        dragDependentHostSet.Clear();
        movedHostSet.Clear();
        dragMovedAssetIDs.Clear();
        dragMovedMarkerIDs.Clear();
        LastAppliedGrid = null;
        LastAppliedGridSize = default;
        LastAppliedRotationLocalAxis = null;
        LastAppliedLocalOffset = null;
        LastAppliedCameraAngle = null;
        LastAppliedCameraLocalAxis = null;
        dependentsNeedRefresh = false;
    }

    private sealed class UniqueAssetHostCollection(List<AssetHost> list, HashSet<AssetHost> set) : IDeduplicatingAssetHostCollection
    {
        public int Count => list.Count;
        public bool IsReadOnly => false;

        public void Add(AssetHost item)
        {
            if (item != null && set.Add(item))
                list.Add(item);
        }

        public void Clear()
        {
            list.Clear();
            set.Clear();
        }

        public bool Contains(AssetHost item) => item != null && set.Contains(item);

        public void CopyTo(AssetHost[] array, int arrayIndex) => list.CopyTo(array, arrayIndex);

        public bool Remove(AssetHost item)
        {
            if (item == null || !set.Remove(item))
                return false;

            return list.Remove(item);
        }

        public IEnumerator<AssetHost> GetEnumerator() => list.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();
    }
}
