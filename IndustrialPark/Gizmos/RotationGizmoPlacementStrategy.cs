using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

internal sealed class RotationGizmoPlacementStrategy(RotationGizmo[] rotationGizmos) : GizmoPlacementStrategyBase
{
    private readonly record struct RotationCacheEntry(
        IAssetTransformAdapter Target,
        Vector3 Position,
        OrientationCacheKey Orientation);

    private bool hasCache;
    private RotationCacheEntry cache;

    public override bool IsCacheValid(GizmoSelectionState selection)
    {
        if (!hasCache)
            return false;

        IAssetTransformAdapter currentTarget = ResolveTarget(selection);
        if (!ReferenceEquals(currentTarget, cache.Target))
            return false;

        if (currentTarget == null)
            return true;

        return currentTarget.Position == cache.Position &&
               OrientationCacheKey.Capture(currentTarget) == cache.Orientation;
    }

    public override GizmoPlacementResult ComputePlacement(
        GizmoSelectionState selection,
        Vector3 cameraPosition,
        Func<IAssetTransformAdapter, BoundingBox> getBoundingBox)
    {
        IAssetTransformAdapter target = ResolveTarget(selection);
        if (target == null)
        {
            cache = default;
            hasCache = true;
            ClearActivePlacement();
            return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);
        }

        Vector3 gizmoPosition = target.Position;
        OrientationCacheKey orientation = OrientationCacheKey.Capture(target);
        Matrix gizmoRotation = target.GetRotationMatrix();

        cache = new RotationCacheEntry(target, gizmoPosition, orientation);
        hasCache = true;
        SetActivePlacement(gizmoPosition, gizmoRotation);

        PlaceRotationGizmos(gizmoPosition, gizmoRotation, cameraPosition);

        return new GizmoPlacementResult(rotationGizmos, SortByCameraDistance: false, IsTriggerGizmo: false);
    }

    protected override void UpdateActiveGizmosForCamera(Vector3 cameraPosition) =>
        PlaceRotationGizmos(cachedGizmoPosition, cachedGizmoRotation, cameraPosition);

    protected override void ResetStrategyCache()
    {
        hasCache = false;
        cache = default;
    }

    private void PlaceRotationGizmos(Vector3 gizmoPosition, Matrix gizmoRotation, Vector3 cameraPosition) =>
        PlaceGizmos(
            rotationGizmos,
            gizmoPosition,
            cameraPosition,
            gizmoRotation,
            static (gizmo, pos, distance, rotation) => gizmo.SetPosition(pos, distance, rotation));

    private static IAssetTransformAdapter ResolveTarget(GizmoSelectionState selection) =>
        selection.SelectedCameraTargets.Count != 0
            ? selection.SelectedCameraTargets[0]
            : (selection.SelectedRotatableTargets.Count != 0 ? selection.SelectedRotatableTargets[0] : null);
}
