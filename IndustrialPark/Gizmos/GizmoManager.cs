using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Gizmos;

public class GizmoManager
{
    private readonly Func<IEnumerable<AssetHost>> getSelectedHosts;
    private readonly Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<AssetHost>> collectDependentHosts;
    private readonly IRenderContext renderContext;
    private readonly Func<IEnumerable<IArchiveSession>> getArchiveSessions;

    private readonly GizmoPlacementCalculator placementCalculator;
    private readonly GizmoDragSession dragSession;
    private readonly GizmoTransformEngine transformEngine;
    private readonly GizmoBatchRenderer batchRenderer;

    private const float MinGridSize = 0.0001f;

    public GizmoMode CurrentGizmoMode
    {
        get;
        set
        {
            FinishGizmoMovement();
            GizmoMode nextMode = value != GizmoMode.Cycle ? value :
                CurrentGizmoMode switch
                {
                    GizmoMode.Position => GizmoMode.Rotation,
                    GizmoMode.Rotation => GizmoMode.Scale,
                    GizmoMode.Scale => GizmoMode.PositionLocal,
                    _ => GizmoMode.Position,
                };

            if (nextMode != field)
            {
                field = nextMode;
                placementCalculator?.ClearActiveGizmos();
            }
        }
    } = GizmoMode.None;

    public bool SkipGizmos { get; set; } = false;
    public bool RotationGizmoLocalAxis { get; set; } = true;
    public bool IsMovingGizmo => dragSession.IsActive;
    public IReadOnlyList<AssetHost> DragDependentHosts => dragSession.DragDependentHosts;
    public IReadOnlyList<Asset> DragDependentAssets => dragSession.DragDependentAssets;

    public Vector3 Grid
    {
        get;
        set
        {
            field = new Vector3(
                SanitizeGridComponent(value.X),
                SanitizeGridComponent(value.Y),
                SanitizeGridComponent(value.Z));
        }
    }

    private static float SanitizeGridComponent(float value) =>
        float.IsFinite(value) ? MathF.Max(MinGridSize, value) : MinGridSize;

    public GizmoManager(
        Func<IEnumerable<AssetHost>> getSelectedHosts,
        Vector3? grid = null,
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<AssetHost>> collectDependentHosts = null,
        IRenderContext renderContext = null,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions = null,
        IAssetTransformAdapterFactory transformAdapterFactory = null)
    {
        this.getSelectedHosts = getSelectedHosts;
        this.collectDependentHosts = collectDependentHosts;
        this.renderContext = renderContext;
        this.getArchiveSessions = getArchiveSessions;

        placementCalculator = new GizmoPlacementCalculator(renderContext, transformAdapterFactory);
        dragSession = new GizmoDragSession();
        transformEngine = new GizmoTransformEngine();
        batchRenderer = new GizmoBatchRenderer();

        RefreshSelectedAssets();
        Grid = grid ?? Vector3.One;
    }

    public GizmoManager(
        Func<IEnumerable<Asset>> getSelectedAssets,
        Vector3? grid = null,
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<Asset>> collectDependentAssets = null,
        IRenderContext renderContext = null,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions = null)
        : this(
            getSelectedHosts: getSelectedAssets == null
                ? null
                : () => getSelectedAssets()?.Where(a => a != null).Select(a => AssetHost.FromLegacy(a, Platform.GameCube, a.alignment)),
            grid: grid,
            collectDependentHosts: collectDependentAssets == null
                ? null
                : (movedIds, markerIds, hostDest) =>
                {
                    var legacyDest = new List<Asset>();
                    collectDependentAssets(movedIds, markerIds, legacyDest);
                    for (int i = 0; i < legacyDest.Count; i++)
                    {
                        var asset = legacyDest[i];
                        if (asset != null)
                            hostDest.Add(AssetHost.FromLegacy(asset, Platform.GameCube, asset.alignment));
                    }
                },
            renderContext: renderContext,
            getArchiveSessions: getArchiveSessions)
    {
    }

    public void RefreshSelectedAssets()
    {
        placementCalculator.RefreshSelectedHosts(getSelectedHosts?.Invoke());
    }

    public void InvalidatePlacementCache()
    {
        placementCalculator.InvalidatePlacementCache();
    }

    public void RenderGizmos(SharpRenderer renderer)
    {
        if (SkipGizmos && !IsMovingGizmo)
        {
            placementCalculator.ClearActiveGizmos();
            return;
        }

        GizmoBase[] activeGizmos = UpdateActiveGizmos(renderer.Camera.Position, out bool sortByCameraDistance);
        if (activeGizmos == null)
            return;

        batchRenderer.RenderGizmoBatch(renderer, activeGizmos, sortByCameraDistance, IsMovingGizmo);
    }

    public GizmoBase[] UpdateActiveGizmos(Vector3 cameraPosition, out bool sortByCameraDistance)
    {
        if (SkipGizmos && !IsMovingGizmo)
        {
            sortByCameraDistance = true;
            placementCalculator.ClearActiveGizmos();
            return null;
        }

        return placementCalculator.UpdateActiveGizmos(CurrentGizmoMode, cameraPosition, out sortByCameraDistance);
    }

    public GizmoBase[] GetSelectableGizmos() =>
        SkipGizmos ? [] : placementCalculator.GetSelectableGizmos(CurrentGizmoMode);

    public void TrySelectGizmo(Ray r)
    {
        if (SkipGizmos)
            return;

        var candidates = placementCalculator.GetSelectableGizmos(CurrentGizmoMode);
        var intersected = GizmoPlacementCalculator.GetIntersectedGizmo(candidates, r);
        if (intersected != null)
            dragSession.Begin(CurrentGizmoMode, intersected, placementCalculator, collectDependentHosts, getArchiveSessions);
    }

    public void FinishGizmoMovement()
    {
        bool movementApplied = dragSession.IsActive && dragSession.HasAppliedMovement;
        try
        {
            dragSession.Finish(renderContext, getArchiveSessions);
        }
        finally
        {
            if (movementApplied)
                placementCalculator.InvalidatePlacementCache();
        }
    }

    public void MouseMoveGizmos(Matrix viewProjection, int deltaX, int deltaY, bool grid)
    {
        bool changed = transformEngine.ApplyMouseMove(
            dragSession,
            viewProjection,
            deltaX,
            deltaY,
            grid,
            Grid,
            RotationGizmoLocalAxis,
            renderContext);

        if (changed)
            placementCalculator.InvalidatePlacementTransform();
    }
}
