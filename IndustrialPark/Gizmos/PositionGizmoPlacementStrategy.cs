using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Gizmos;

internal sealed class PositionGizmoPlacementStrategy(PositionGizmo[] positionGizmos) : GizmoPlacementStrategyBase
{
    private readonly record struct SingleTargetCache(
        IAssetTransformAdapter Target,
        TransformMovabilityCacheKey MovabilityKey,
        bool CanMove,
        Vector3 Position);

    private readonly record struct MultiTargetSnapshot(
        IAssetTransformAdapter Target,
        TransformMovabilityCacheKey MovabilityKey,
        bool CanMove,
        Vector3 Position,
        Vector3 RotationEulerDegrees,
        Vector3 Scale,
        bool HasBoxBounds,
        Vector3 BoxMin,
        Vector3 BoxMax);

    private readonly List<MultiTargetSnapshot> multiSnapshots = [];
    private SingleTargetCache singleCache;
    private bool hasEmptyCache;
    private bool hasSingleCache;
    private bool hasMultiCache;

    public override bool IsCacheValid(GizmoSelectionState selection)
    {
        var targets = selection.SelectedTargets;
        int count = targets.Count;

        if (count == 0)
            return hasEmptyCache;

        if (count == 1)
        {
            if (!hasSingleCache)
                return false;

            var target = targets[0];
            if (!ReferenceEquals(target, singleCache.Target))
                return false;

            if (target.GetMovabilityCacheKey() != singleCache.MovabilityKey)
                return false;

            return !singleCache.CanMove || target.Position == singleCache.Position;
        }

        if (!hasMultiCache || multiSnapshots.Count != count)
            return false;

        for (int i = 0; i < count; i++)
        {
            var target = targets[i];
            var cached = multiSnapshots[i];

            if (!ReferenceEquals(target, cached.Target) ||
                target.GetMovabilityCacheKey() != cached.MovabilityKey)
            {
                return false;
            }

            if (!cached.CanMove)
                continue;

            bool hasBoxBounds = target.HasBoxBounds;
            if (hasBoxBounds != cached.HasBoxBounds ||
                target.Position != cached.Position)
            {
                return false;
            }

            if (target.CanRotate && target.RotationEulerDegrees != cached.RotationEulerDegrees)
                return false;

            if (target.CanScale && target.Scale != cached.Scale)
                return false;

            if (hasBoxBounds)
            {
                var (boxMin, boxMax) = target.BoxBounds;
                if (boxMin != cached.BoxMin || boxMax != cached.BoxMax)
                    return false;
            }
        }

        return true;
    }

    public override GizmoPlacementResult ComputePlacement(
        GizmoSelectionState selection,
        Vector3 cameraPosition,
        Func<IAssetTransformAdapter, BoundingBox> getBoundingBox)
    {
        ResetCache();

        var targets = selection.SelectedTargets;
        int count = targets.Count;

        if (count == 0)
        {
            hasEmptyCache = true;
            return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);
        }

        if (count == 1)
        {
            var target = targets[0];
            var movabilityKey = target.GetMovabilityCacheKey();
            bool canMove = target.CanMove;
            Vector3 gizmoPosition = canMove ? target.Position : Vector3.Zero;

            singleCache = new SingleTargetCache(target, movabilityKey, canMove, gizmoPosition);
            hasSingleCache = true;

            if (!canMove)
                return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);

            SetActivePlacement(gizmoPosition, Matrix.Identity);
            PlacePositionGizmos(gizmoPosition, cameraPosition);
            return new GizmoPlacementResult(positionGizmos, SortByCameraDistance: true, IsTriggerGizmo: false);
        }

        int movableCount = 0;
        IAssetTransformAdapter firstMovable = null;
        BoundingBox boundingBox = default;

        for (int i = 0; i < count; i++)
        {
            var target = targets[i];
            var movabilityKey = target.GetMovabilityCacheKey();
            bool canMove = target.CanMove;

            if (!canMove)
            {
                multiSnapshots.Add(new MultiTargetSnapshot(
                    target,
                    movabilityKey,
                    CanMove: false,
                    Vector3.Zero,
                    Vector3.Zero,
                    Vector3.One,
                    HasBoxBounds: false,
                    Vector3.Zero,
                    Vector3.Zero));
                continue;
            }

            Vector3 position = target.Position;
            bool hasBoxBounds = target.HasBoxBounds;
            var (boxMin, boxMax) = hasBoxBounds ? target.BoxBounds : (Vector3.Zero, Vector3.Zero);
            multiSnapshots.Add(new MultiTargetSnapshot(
                target,
                movabilityKey,
                CanMove: true,
                position,
                target.CanRotate ? target.RotationEulerDegrees : Vector3.Zero,
                target.CanScale ? target.Scale : Vector3.One,
                hasBoxBounds,
                boxMin,
                boxMax));

            if (movableCount == 0)
            {
                firstMovable = target;
                boundingBox = getBoundingBox(target);
            }
            else
            {
                boundingBox = BoundingBox.Merge(boundingBox, getBoundingBox(target));
            }
            movableCount++;
        }

        hasMultiCache = true;

        if (movableCount == 0)
            return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);

        Vector3 center = movableCount > 1
            ? boundingBox.Center
            : firstMovable.Position;

        SetActivePlacement(center, Matrix.Identity);
        PlacePositionGizmos(center, cameraPosition);
        return new GizmoPlacementResult(positionGizmos, SortByCameraDistance: true, IsTriggerGizmo: false);
    }

    protected override void UpdateActiveGizmosForCamera(Vector3 cameraPosition) =>
        PlacePositionGizmos(cachedGizmoPosition, cameraPosition);

    protected override void ResetStrategyCache()
    {
        hasEmptyCache = false;
        hasSingleCache = false;
        hasMultiCache = false;
        singleCache = default;
        multiSnapshots.Clear();
    }

    private void PlacePositionGizmos(Vector3 gizmoPosition, Vector3 cameraPosition) =>
        PlaceGizmos(
            positionGizmos,
            gizmoPosition,
            cameraPosition,
            Matrix.Identity,
            static (gizmo, pos, distance, rotation) => gizmo.SetPosition(pos, distance, rotation));
}
