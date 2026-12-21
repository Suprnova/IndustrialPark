using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Gizmos;

public sealed class GizmoDragSession
{
    private readonly GizmoDragSnapshotStore snapshotStore = new();
    private readonly GizmoDragDependentHostTracker dependentHostTracker = new();
    private bool dependentsNeedRefresh;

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

    public IReadOnlyList<IAssetTransformAdapter> CurrentlyMoving => snapshotStore.CurrentlyMoving;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyRotating => snapshotStore.CurrentlyRotating;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyScaling => snapshotStore.CurrentlyScaling;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyMovingBoxes => snapshotStore.CurrentlyMovingBoxes;
    public IReadOnlyList<IAssetTransformAdapter> CurrentlyRotatingCameras => snapshotStore.CurrentlyRotatingCameras;
    public IReadOnlyList<AssetHost> DragDependentHosts => dependentHostTracker.DragDependentHosts;
    public IReadOnlyList<Asset> DragDependentAssets => dependentHostTracker.DragDependentAssets;

    public IReadOnlyDictionary<AssetHost, Vector3> OriginalPositions => snapshotStore.OriginalPositions;
    public IReadOnlyDictionary<AssetHost, Vector3> OriginalRotationEulers => snapshotStore.OriginalRotationEulers;
    public IReadOnlyDictionary<AssetHost, Matrix> OriginalRotationMatrices => snapshotStore.OriginalRotationMatrices;
    public IReadOnlyDictionary<AssetHost, Vector3> OriginalScales => snapshotStore.OriginalScales;
    public IReadOnlyDictionary<AssetHost, (Vector3 Maximum, Vector3 Minimum)> OriginalBoxBounds => snapshotStore.OriginalBoxBounds;
    public IReadOnlyDictionary<AssetHost, (Vector3 Forward, Vector3 Up, Vector3 Left)> OriginalCameraOrientations => snapshotStore.OriginalCameraOrientations;

    public void Begin(
        GizmoMode mode,
        GizmoBase gizmo,
        GizmoPlacementCalculator placement,
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<AssetHost>> collectDependentHosts = null,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions = null)
    {
        if (gizmo == null || placement == null || !IsSupportedDragMode(mode))
            return;

        ResetActiveState();

        snapshotStore.Capture(mode, gizmo, placement.SelectedTargets);

        ActiveMode = mode;
        ActiveGizmo = gizmo;
        gizmo.isSelected = true;
        IsActive = true;

        dependentHostTracker.Capture(snapshotStore, collectDependentHosts, getArchiveSessions);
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
        dependentHostTracker.RefreshTransforms(renderContext);
    }

    public void Finish(
        IRenderContext renderContext,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions)
    {
        if (!IsActive)
            return;

        bool movementApplied = HasAppliedMovement;
        bool refreshDependents = dependentsNeedRefresh;
        var selectedGizmo = ActiveGizmo;
        var mode = ActiveMode;

        ResetLifecycleState();

        if (!movementApplied)
        {
            ClearCaches();
            return;
        }

        var movedHosts = snapshotStore.CollectMovedHosts(mode, selectedGizmo);
        GizmoDragTransactionCommitter.CommitMovedHosts(
            getArchiveSessions,
            movedHosts,
            onCommitted: refreshDependents ? () => RefreshDependentTransforms(renderContext) : null,
            onFinally: ClearCaches);
    }

    private static bool IsSupportedDragMode(GizmoMode mode) =>
        mode is GizmoMode.Position or GizmoMode.Rotation or GizmoMode.Scale or GizmoMode.PositionLocal;

    private void ResetActiveState()
    {
        ResetLifecycleState();
        ClearCaches();
    }

    private void ResetLifecycleState()
    {
        if (ActiveGizmo != null)
            ActiveGizmo.isSelected = false;

        ActiveGizmo = null;
        ActiveMode = GizmoMode.None;
        IsActive = false;
        HasAppliedMovement = false;
        HasAccumulatedDelta = false;
        dependentsNeedRefresh = false;

        TotalDistanceMoved = Vector3.Zero;
        TotalScaleDistanceMoved = Vector3.Zero;
        TotalBoxScaleDistanceMoved = Vector3.Zero;
    }

    private void ClearCaches()
    {
        snapshotStore.Clear();
        dependentHostTracker.Clear();
        LastAppliedGrid = null;
        LastAppliedGridSize = default;
        LastAppliedRotationLocalAxis = null;
        LastAppliedLocalOffset = null;
        LastAppliedCameraAngle = null;
        LastAppliedCameraLocalAxis = null;
        dependentsNeedRefresh = false;
    }
}
