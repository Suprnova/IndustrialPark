using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

internal abstract class GizmoPlacementStrategyBase : IGizmoPlacementStrategy
{
    protected bool hasActivePlacement;
    protected Vector3 cachedGizmoPosition;
    protected Matrix cachedGizmoRotation;

    public abstract bool IsCacheValid(GizmoSelectionState selection);

    public abstract GizmoPlacementResult ComputePlacement(
        GizmoSelectionState selection,
        Vector3 cameraPosition,
        Func<IAssetTransformAdapter, BoundingBox> getBoundingBox);

    public void UpdateCameraPosition(Vector3 cameraPosition)
    {
        if (!hasActivePlacement)
            return;

        UpdateActiveGizmosForCamera(cameraPosition);
    }

    public void ResetCache()
    {
        ClearActivePlacement();
        ResetStrategyCache();
    }

    protected void SetActivePlacement(Vector3 position, Matrix rotation)
    {
        cachedGizmoPosition = position;
        cachedGizmoRotation = rotation;
        hasActivePlacement = true;
    }

    protected virtual void ClearActivePlacement()
    {
        hasActivePlacement = false;
        cachedGizmoPosition = default;
        cachedGizmoRotation = default;
    }

    protected abstract void UpdateActiveGizmosForCamera(Vector3 cameraPosition);

    protected abstract void ResetStrategyCache();

    protected static void PlaceGizmos<TGizmo, TState>(
        TGizmo[] gizmos,
        Vector3 gizmoPosition,
        Vector3 cameraPosition,
        TState state,
        Action<TGizmo, Vector3, float, TState> setPosition)
        where TGizmo : GizmoBase
    {
        float distance = Vector3.Distance(cameraPosition, gizmoPosition);
        for (int i = 0; i < gizmos.Length; i++)
            setPosition(gizmos[i], gizmoPosition, distance, state);
    }
}
