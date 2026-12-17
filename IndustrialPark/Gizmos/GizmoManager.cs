using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Gizmos;

public class GizmoManager
{
    private readonly Func<IEnumerable<Asset>> getSelectedAssets;
    private readonly Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<IRenderableAsset>> collectDependentAssets;
    private readonly IRenderContext renderContext;
    private readonly Func<IEnumerable<IArchiveSession>> getArchiveSessions;

    private readonly GizmoPlacementCalculator placementCalculator;
    private readonly GizmoDragSession dragSession;
    private readonly GizmoTransformEngine transformEngine;
    private readonly GizmoBatchRenderer batchRenderer;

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
    public bool IsMovingGizmo => dragSession.IsActive;
    public IReadOnlyList<IRenderableAsset> DragDependentAssets => dragSession.DragDependentAssets;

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

        placementCalculator = new GizmoPlacementCalculator(renderContext);
        dragSession = new GizmoDragSession();
        transformEngine = new GizmoTransformEngine();
        batchRenderer = new GizmoBatchRenderer();

        RefreshSelectedAssets();
        Grid = grid ?? Vector3.One;
    }

    public void RefreshSelectedAssets()
    {
        placementCalculator.RefreshSelectedAssets(getSelectedAssets?.Invoke());
    }

    public void RenderGizmos(SharpRenderer renderer)
    {
        if (SkipGizmos && !IsMovingGizmo)
            return;

        GizmoBase[] activeGizmos = UpdateActiveGizmos(renderer.Camera.Position, out bool sortByCameraDistance);
        if (activeGizmos == null)
            return;

        batchRenderer.RenderGizmoBatch(renderer, activeGizmos, sortByCameraDistance, IsMovingGizmo);
    }

    public GizmoBase[] UpdateActiveGizmos(Vector3 cameraPosition, out bool sortByCameraDistance) =>
        placementCalculator.UpdateActiveGizmos(CurrentGizmoMode, cameraPosition, out sortByCameraDistance);

    public void TrySelectGizmo(Ray r)
    {
        var candidates = placementCalculator.GetSelectableGizmos(CurrentGizmoMode);
        var intersected = GizmoPlacementCalculator.GetIntersectedGizmo(candidates, r);
        if (intersected != null)
            dragSession.Begin(CurrentGizmoMode, intersected, placementCalculator, collectDependentAssets, getArchiveSessions);
    }

    public void FinishGizmoMovement()
    {
        dragSession.Finish(renderContext, getArchiveSessions);
    }

    public void MouseMoveGizmos(Matrix viewProjection, int deltaX, int deltaY, bool grid)
    {
        transformEngine.ApplyMouseMove(
            dragSession,
            viewProjection,
            deltaX,
            deltaY,
            grid,
            Grid,
            RotationGizmoLocalAxis,
            renderContext);
    }
}
