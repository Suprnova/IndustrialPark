using IndustrialPark.Archives;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark.Gizmos;

internal sealed class GizmoDragSnapshotStore
{
    private readonly List<IAssetTransformAdapter> currentlyMoving = [];
    private readonly List<IAssetTransformAdapter> currentlyRotating = [];
    private readonly List<IAssetTransformAdapter> currentlyScaling = [];
    private readonly List<IAssetTransformAdapter> currentlyMovingBoxes = [];
    private readonly List<IAssetTransformAdapter> currentlyRotatingCameras = [];
    private readonly HashSet<AssetHost> movedHostSet = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<AssetHost, Vector3> originalPositions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssetHost, Vector3> originalRotationEulers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssetHost, Matrix> originalRotationMatrices = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssetHost, Vector3> originalScales = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssetHost, (Vector3 Maximum, Vector3 Minimum)> originalBoxBounds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssetHost, (Vector3 Forward, Vector3 Up, Vector3 Left)> originalCameraOrientations = new(ReferenceEqualityComparer.Instance);

    public IReadOnlyList<IAssetTransformAdapter> CurrentlyMoving => currentlyMoving;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyRotating => currentlyRotating;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyScaling => currentlyScaling;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyMovingBoxes => currentlyMovingBoxes;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyRotatingCameras => currentlyRotatingCameras;

    public IReadOnlyDictionary<AssetHost, Vector3> OriginalPositions => originalPositions;
    public IReadOnlyDictionary<AssetHost, Vector3> OriginalRotationEulers => originalRotationEulers;
    public IReadOnlyDictionary<AssetHost, Matrix> OriginalRotationMatrices => originalRotationMatrices;
    public IReadOnlyDictionary<AssetHost, Vector3> OriginalScales => originalScales;
    public IReadOnlyDictionary<AssetHost, (Vector3 Maximum, Vector3 Minimum)> OriginalBoxBounds => originalBoxBounds;
    public IReadOnlyDictionary<AssetHost, (Vector3 Forward, Vector3 Up, Vector3 Left)> OriginalCameraOrientations => originalCameraOrientations;

    public void Capture(GizmoMode mode, GizmoBase gizmo, IReadOnlyList<IAssetTransformAdapter> selectedTargets)
    {
        switch (mode)
        {
            case GizmoMode.Position:
                SaveOriginalPositions(selectedTargets);
                SaveOriginalBoxBounds(selectedTargets);
                break;
            case GizmoMode.Rotation:
                SaveOriginalRotations(selectedTargets);
                SaveOriginalCameraOrientations(selectedTargets);
                break;
            case GizmoMode.Scale:
                SaveOriginalBoxBounds(selectedTargets);
                SaveOriginalScales(selectedTargets);
                break;
            case GizmoMode.PositionLocal:
                if (gizmo is BoxTrigPositionGizmo)
                    SaveOriginalBoxBounds(selectedTargets);
                else
                    SaveOriginalPositions(selectedTargets);
                break;
        }
    }

    public List<AssetHost> CollectMovedHosts(GizmoMode mode, GizmoBase selectedGizmo)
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

    public void Clear()
    {
        originalPositions.Clear();
        originalRotationEulers.Clear();
        originalRotationMatrices.Clear();
        originalScales.Clear();
        originalBoxBounds.Clear();
        originalCameraOrientations.Clear();
        currentlyMoving.Clear();
        currentlyRotating.Clear();
        currentlyScaling.Clear();
        currentlyMovingBoxes.Clear();
        currentlyRotatingCameras.Clear();
        movedHostSet.Clear();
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
            originalRotationEulers[target.Host] = euler;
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
            originalScales[target.Host] = target.Scale;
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
}
