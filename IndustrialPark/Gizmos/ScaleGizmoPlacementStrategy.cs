using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

internal sealed class ScaleGizmoPlacementStrategy(ScaleGizmo[] scaleGizmos) : GizmoPlacementStrategyBase
{
    private readonly record struct ScaleCacheEntry(
        IAssetTransformAdapter Target,
        int TargetIndex,
        bool WasBox,
        Vector3 Position,
        Vector3 ScaleValue,
        Vector3 BoxMin,
        Vector3 BoxMax,
        OrientationCacheKey Orientation);

    private bool hasCache;
    private ScaleCacheEntry cache;

    public override bool IsCacheValid(GizmoSelectionState selection)
    {
        if (!hasCache)
            return false;

        var targets = selection.SelectedTargets;
        int prefixEnd = cache.Target == null ? targets.Count : cache.TargetIndex;
        if (prefixEnd < 0 || prefixEnd > targets.Count)
            return false;

        for (int i = 0; i < prefixEnd; i++)
        {
            var target = targets[i];
            if (target.HasBoxBounds || target.CanScale)
                return false;
        }

        if (cache.Target == null)
            return true;

        if (cache.TargetIndex >= targets.Count ||
            !ReferenceEquals(targets[cache.TargetIndex], cache.Target))
        {
            return false;
        }

        if (cache.Target.HasBoxBounds != cache.WasBox)
            return false;

        if (!cache.WasBox && !cache.Target.CanScale)
            return false;

        if (cache.WasBox)
        {
            var (min, max) = cache.Target.BoxBounds;
            if (min != cache.BoxMin ||
                max != cache.BoxMax ||
                cache.Target.Position != cache.Position)
            {
                return false;
            }

            return OrientationCacheKey.Capture(cache.Target) == cache.Orientation;
        }

        if (cache.Target.GetScaleGizmoPosition() != cache.Position ||
            cache.Target.Scale != cache.ScaleValue)
        {
            return false;
        }

        OrientationCacheKey currentOrientation = cache.Target.CanRotate
            ? OrientationCacheKey.Capture(cache.Target)
            : default;
        return currentOrientation == cache.Orientation;
    }

    public override GizmoPlacementResult ComputePlacement(
        GizmoSelectionState selection,
        Vector3 cameraPosition,
        Func<IAssetTransformAdapter, BoundingBox> getBoundingBox)
    {
        var targets = selection.SelectedTargets;

        // Resolve a single consistent primary target in selection order so center
        // and rotation always belong to the same entity.
        for (int i = 0; i < targets.Count; i++)
        {
            var target = targets[i];

            if (target.HasBoxBounds)
            {
                var (min, max) = target.BoxBounds;
                Vector3 gizmoPosition = getBoundingBox(target).Center;
                OrientationCacheKey orientation = OrientationCacheKey.Capture(target);
                Matrix gizmoRotation = target.GetRotationMatrix();

                cache = new ScaleCacheEntry(
                    target,
                    i,
                    WasBox: true,
                    target.Position,
                    Vector3.Zero,
                    min,
                    max,
                    orientation);
                hasCache = true;
                SetActivePlacement(gizmoPosition, gizmoRotation);

                PlaceScaleGizmos(gizmoPosition, gizmoRotation, cameraPosition);

                return new GizmoPlacementResult(scaleGizmos, SortByCameraDistance: true, IsTriggerGizmo: true);
            }

            if (target.CanScale)
            {
                Vector3 gizmoPosition = target.GetScaleGizmoPosition();
                OrientationCacheKey orientation = target.CanRotate
                    ? OrientationCacheKey.Capture(target)
                    : default;
                Matrix gizmoRotation = target.CanRotate
                    ? target.GetRotationMatrix()
                    : Matrix.Identity;

                cache = new ScaleCacheEntry(
                    target,
                    i,
                    WasBox: false,
                    gizmoPosition,
                    target.Scale,
                    Vector3.Zero,
                    Vector3.Zero,
                    orientation);
                hasCache = true;
                SetActivePlacement(gizmoPosition, gizmoRotation);

                PlaceScaleGizmos(gizmoPosition, gizmoRotation, cameraPosition);

                return new GizmoPlacementResult(scaleGizmos, SortByCameraDistance: true, IsTriggerGizmo: false);
            }
        }

        cache = new ScaleCacheEntry(null, -1, false, default, default, default, default, default);
        hasCache = true;
        ClearActivePlacement();
        return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);
    }

    protected override void UpdateActiveGizmosForCamera(Vector3 cameraPosition) =>
        PlaceScaleGizmos(cachedGizmoPosition, cachedGizmoRotation, cameraPosition);

    protected override void ResetStrategyCache()
    {
        hasCache = false;
        cache = default;
    }

    private void PlaceScaleGizmos(Vector3 gizmoPosition, Matrix gizmoRotation, Vector3 cameraPosition) =>
        PlaceGizmos(
            scaleGizmos,
            gizmoPosition,
            cameraPosition,
            gizmoRotation,
            static (gizmo, pos, distance, rotation) => gizmo.SetPosition(pos, distance, rotation));
}
