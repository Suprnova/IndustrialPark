using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Gizmos;

internal sealed class PositionLocalGizmoPlacementStrategy(
    PositionGizmo[] positionGizmos,
    BoxTrigPositionGizmo[] triggerPositionGizmos) : GizmoPlacementStrategyBase
{
    private readonly record struct PositionLocalCacheEntry(
        IAssetTransformAdapter Target,
        TransformMovabilityCacheKey SingleMovabilityKey,
        bool WasBox,
        Vector3 Position,
        Vector3 BoxMin,
        Vector3 BoxMax,
        OrientationCacheKey Orientation);

    private readonly List<TransformMovabilityCacheKey> multiMovabilityKeys = [];
    private bool hasCache;
    private PositionLocalCacheEntry cache;
    private Vector3 cachedHalfExtents;

    public override bool IsCacheValid(GizmoSelectionState selection)
    {
        if (!hasCache)
            return false;

        var targets = selection.SelectedTargets;
        int count = targets.Count;

        if (count == 0)
            return cache.Target == null && multiMovabilityKeys.Count == 0;

        if (count == 1)
        {
            if (multiMovabilityKeys.Count != 0)
                return false;

            var target = targets[0];
            if (target.GetMovabilityCacheKey() != cache.SingleMovabilityKey)
                return false;

            if (cache.Target == null)
                return true;

            if (!ReferenceEquals(target, cache.Target))
                return false;
        }
        else
        {
            if (multiMovabilityKeys.Count != count)
                return false;

            for (int i = 0; i < count; i++)
            {
                if (targets[i].GetMovabilityCacheKey() != multiMovabilityKeys[i])
                    return false;
            }

            if (cache.Target == null)
                return true;
        }

        bool hasBoxBounds = cache.Target.HasBoxBounds;
        if (hasBoxBounds != cache.WasBox)
            return false;

        if (OrientationCacheKey.Capture(cache.Target) != cache.Orientation)
            return false;

        if (hasBoxBounds)
        {
            var (min, max) = cache.Target.BoxBounds;
            return min == cache.BoxMin &&
                   max == cache.BoxMax &&
                   cache.Target.Position == cache.Position;
        }

        return cache.Target.Position == cache.Position;
    }

    public override GizmoPlacementResult ComputePlacement(
        GizmoSelectionState selection,
        Vector3 cameraPosition,
        Func<IAssetTransformAdapter, BoundingBox> getBoundingBox)
    {
        multiMovabilityKeys.Clear();

        var targets = selection.SelectedTargets;
        int count = targets.Count;

        IAssetTransformAdapter target = null;
        TransformMovabilityCacheKey singleKey = default;

        if (count == 1)
        {
            var candidate = targets[0];
            singleKey = candidate.GetMovabilityCacheKey();
            if (!candidate.CanMove)
            {
                cache = new PositionLocalCacheEntry(null, singleKey, false, default, default, default, default);
                hasCache = true;
                ClearActivePlacement();
                return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);
            }

            target = candidate;
        }
        else if (count > 1)
        {
            int movableCount = 0;
            for (int i = 0; i < count; i++)
            {
                var candidate = targets[i];
                multiMovabilityKeys.Add(candidate.GetMovabilityCacheKey());
                if (!candidate.CanMove)
                    continue;

                target = candidate;
                movableCount++;
            }

            if (movableCount != 1)
            {
                cache = default;
                hasCache = true;
                ClearActivePlacement();
                return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);
            }
        }
        else
        {
            cache = default;
            hasCache = true;
            ClearActivePlacement();
            return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);
        }

        bool isTrigger = target.HasBoxBounds;
        OrientationCacheKey orientation = OrientationCacheKey.Capture(target);
        Matrix gizmoRotation = target.GetRotationMatrix();

        if (isTrigger)
        {
            var (min, max) = target.BoxBounds;
            cache = new PositionLocalCacheEntry(target, singleKey, WasBox: true, target.Position, min, max, orientation);
            hasCache = true;

            Vector3 halfExtents = (max - min) / 2f;
            Vector3 center = getBoundingBox(target).Center;
            cachedHalfExtents = halfExtents;
            SetActivePlacement(center, gizmoRotation);

            PlaceTriggerPositionGizmos(center, halfExtents, gizmoRotation, cameraPosition);

            return new GizmoPlacementResult(triggerPositionGizmos, SortByCameraDistance: true, IsTriggerGizmo: true);
        }

        Vector3 gizmoPosition = target.Position;
        cache = new PositionLocalCacheEntry(target, singleKey, WasBox: false, gizmoPosition, default, default, orientation);
        hasCache = true;
        cachedHalfExtents = default;
        SetActivePlacement(gizmoPosition, gizmoRotation);

        PlaceLocalPositionGizmos(gizmoPosition, gizmoRotation, cameraPosition);

        return new GizmoPlacementResult(positionGizmos, SortByCameraDistance: true, IsTriggerGizmo: false);
    }

    protected override void UpdateActiveGizmosForCamera(Vector3 cameraPosition)
    {
        if (cache.WasBox)
            PlaceTriggerPositionGizmos(cachedGizmoPosition, cachedHalfExtents, cachedGizmoRotation, cameraPosition);
        else
            PlaceLocalPositionGizmos(cachedGizmoPosition, cachedGizmoRotation, cameraPosition);
    }

    protected override void ResetStrategyCache()
    {
        hasCache = false;
        cache = default;
        multiMovabilityKeys.Clear();
    }

    protected override void ClearActivePlacement()
    {
        base.ClearActivePlacement();
        cachedHalfExtents = default;
    }

    private void PlaceTriggerPositionGizmos(Vector3 center, Vector3 halfExtents, Matrix gizmoRotation, Vector3 cameraPosition) =>
        PlaceGizmos(
            triggerPositionGizmos,
            center,
            cameraPosition,
            (halfExtents, gizmoRotation),
            static (gizmo, pos, distance, state) => gizmo.SetPosition(pos, state.halfExtents, distance, state.gizmoRotation));

    private void PlaceLocalPositionGizmos(Vector3 gizmoPosition, Matrix gizmoRotation, Vector3 cameraPosition) =>
        PlaceGizmos(
            positionGizmos,
            gizmoPosition,
            cameraPosition,
            gizmoRotation,
            static (gizmo, pos, distance, rotation) => gizmo.SetPosition(pos, distance, rotation));
}
