using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Gizmos;

internal readonly record struct GizmoPlacementResult(
    GizmoBase[] ActiveGizmos,
    bool SortByCameraDistance,
    bool IsTriggerGizmo);

internal readonly record struct OrientationCacheKey(
    bool IsCamera,
    bool CanRotate,
    Vector3 Primary,
    Vector3 Secondary)
{
    public static OrientationCacheKey Capture(IAssetTransformAdapter target)
    {
        if (target.IsCamera)
        {
            var (forward, up, _) = target.GetCameraOrientation();
            return new OrientationCacheKey(IsCamera: true, CanRotate: false, forward, up);
        }

        if (target.CanRotate)
            return new OrientationCacheKey(IsCamera: false, CanRotate: true, target.RotationEulerDegrees, Vector3.Zero);

        return default;
    }
}

internal interface IGizmoPlacementStrategy
{
    bool IsCacheValid(GizmoSelectionState selection);
    GizmoPlacementResult ComputePlacement(
        GizmoSelectionState selection,
        Vector3 cameraPosition,
        Func<IAssetTransformAdapter, BoundingBox> getBoundingBox);
    void UpdateCameraPosition(Vector3 cameraPosition);
    void ResetCache();
}

internal sealed class PositionGizmoPlacementStrategy(PositionGizmo[] positionGizmos) : IGizmoPlacementStrategy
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
    private bool hasActivePlacement;
    private Vector3 cachedGizmoPosition;

    public bool IsCacheValid(GizmoSelectionState selection)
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

    public GizmoPlacementResult ComputePlacement(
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

            cachedGizmoPosition = gizmoPosition;
            hasActivePlacement = true;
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

        cachedGizmoPosition = center;
        hasActivePlacement = true;
        PlacePositionGizmos(center, cameraPosition);
        return new GizmoPlacementResult(positionGizmos, SortByCameraDistance: true, IsTriggerGizmo: false);
    }

    public void UpdateCameraPosition(Vector3 cameraPosition)
    {
        if (!hasActivePlacement)
            return;

        PlacePositionGizmos(cachedGizmoPosition, cameraPosition);
    }

    public void ResetCache()
    {
        hasEmptyCache = false;
        hasSingleCache = false;
        hasMultiCache = false;
        hasActivePlacement = false;
        cachedGizmoPosition = default;
        singleCache = default;
        multiSnapshots.Clear();
    }

    private void PlacePositionGizmos(Vector3 gizmoPosition, Vector3 cameraPosition)
    {
        float distance = Vector3.Distance(cameraPosition, gizmoPosition);
        for (int i = 0; i < positionGizmos.Length; i++)
            positionGizmos[i].SetPosition(gizmoPosition, distance, Matrix.Identity);
    }
}

internal sealed class RotationGizmoPlacementStrategy(RotationGizmo[] rotationGizmos) : IGizmoPlacementStrategy
{
    private readonly record struct RotationCacheEntry(
        IAssetTransformAdapter Target,
        Vector3 Position,
        OrientationCacheKey Orientation);

    private bool hasCache;
    private RotationCacheEntry cache;
    private bool hasActivePlacement;
    private Matrix cachedGizmoRotation;

    public bool IsCacheValid(GizmoSelectionState selection)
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

    public GizmoPlacementResult ComputePlacement(
        GizmoSelectionState selection,
        Vector3 cameraPosition,
        Func<IAssetTransformAdapter, BoundingBox> getBoundingBox)
    {
        IAssetTransformAdapter target = ResolveTarget(selection);
        if (target == null)
        {
            cache = default;
            hasCache = true;
            hasActivePlacement = false;
            cachedGizmoRotation = default;
            return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);
        }

        Vector3 gizmoPosition = target.Position;
        OrientationCacheKey orientation = OrientationCacheKey.Capture(target);
        Matrix gizmoRotation = target.GetRotationMatrix();

        cache = new RotationCacheEntry(target, gizmoPosition, orientation);
        hasCache = true;
        cachedGizmoRotation = gizmoRotation;
        hasActivePlacement = true;

        PlaceRotationGizmos(gizmoPosition, gizmoRotation, cameraPosition);

        return new GizmoPlacementResult(rotationGizmos, SortByCameraDistance: false, IsTriggerGizmo: false);
    }

    public void UpdateCameraPosition(Vector3 cameraPosition)
    {
        if (!hasActivePlacement)
            return;

        PlaceRotationGizmos(cache.Position, cachedGizmoRotation, cameraPosition);
    }

    public void ResetCache()
    {
        hasCache = false;
        cache = default;
        hasActivePlacement = false;
        cachedGizmoRotation = default;
    }

    private void PlaceRotationGizmos(Vector3 gizmoPosition, Matrix gizmoRotation, Vector3 cameraPosition)
    {
        float distance = Vector3.Distance(cameraPosition, gizmoPosition);
        for (int i = 0; i < rotationGizmos.Length; i++)
            rotationGizmos[i].SetPosition(gizmoPosition, distance, gizmoRotation);
    }

    private static IAssetTransformAdapter ResolveTarget(GizmoSelectionState selection) =>
        selection.SelectedCameraTargets.Count != 0
            ? selection.SelectedCameraTargets[0]
            : (selection.SelectedRotatableTargets.Count != 0 ? selection.SelectedRotatableTargets[0] : null);
}

internal sealed class ScaleGizmoPlacementStrategy(ScaleGizmo[] scaleGizmos) : IGizmoPlacementStrategy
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
    private bool hasActivePlacement;
    private Vector3 cachedGizmoPosition;
    private Matrix cachedGizmoRotation;

    public bool IsCacheValid(GizmoSelectionState selection)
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

    public GizmoPlacementResult ComputePlacement(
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
                cachedGizmoPosition = gizmoPosition;
                cachedGizmoRotation = gizmoRotation;
                hasActivePlacement = true;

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
                cachedGizmoPosition = gizmoPosition;
                cachedGizmoRotation = gizmoRotation;
                hasActivePlacement = true;

                PlaceScaleGizmos(gizmoPosition, gizmoRotation, cameraPosition);

                return new GizmoPlacementResult(scaleGizmos, SortByCameraDistance: true, IsTriggerGizmo: false);
            }
        }

        cache = new ScaleCacheEntry(null, -1, false, default, default, default, default, default);
        hasCache = true;
        hasActivePlacement = false;
        cachedGizmoPosition = default;
        cachedGizmoRotation = default;
        return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);
    }

    public void UpdateCameraPosition(Vector3 cameraPosition)
    {
        if (!hasActivePlacement)
            return;

        PlaceScaleGizmos(cachedGizmoPosition, cachedGizmoRotation, cameraPosition);
    }

    public void ResetCache()
    {
        hasCache = false;
        cache = default;
        hasActivePlacement = false;
        cachedGizmoPosition = default;
        cachedGizmoRotation = default;
    }

    private void PlaceScaleGizmos(Vector3 gizmoPosition, Matrix gizmoRotation, Vector3 cameraPosition)
    {
        float distance = Vector3.Distance(cameraPosition, gizmoPosition);
        for (int g = 0; g < scaleGizmos.Length; g++)
            scaleGizmos[g].SetPosition(gizmoPosition, distance, gizmoRotation);
    }
}

internal sealed class PositionLocalGizmoPlacementStrategy(
    PositionGizmo[] positionGizmos,
    BoxTrigPositionGizmo[] triggerPositionGizmos) : IGizmoPlacementStrategy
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
    private bool hasActivePlacement;
    private Vector3 cachedGizmoCenter;
    private Vector3 cachedHalfExtents;
    private Matrix cachedGizmoRotation;

    public bool IsCacheValid(GizmoSelectionState selection)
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

    public GizmoPlacementResult ComputePlacement(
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
                ClearCachedPlacement();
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
                ClearCachedPlacement();
                return new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);
            }
        }
        else
        {
            cache = default;
            hasCache = true;
            ClearCachedPlacement();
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
            cachedGizmoCenter = center;
            cachedHalfExtents = halfExtents;
            cachedGizmoRotation = gizmoRotation;
            hasActivePlacement = true;

            PlaceTriggerPositionGizmos(center, halfExtents, gizmoRotation, cameraPosition);

            return new GizmoPlacementResult(triggerPositionGizmos, SortByCameraDistance: true, IsTriggerGizmo: true);
        }

        Vector3 gizmoPosition = target.Position;
        cache = new PositionLocalCacheEntry(target, singleKey, WasBox: false, gizmoPosition, default, default, orientation);
        hasCache = true;
        cachedGizmoCenter = gizmoPosition;
        cachedHalfExtents = default;
        cachedGizmoRotation = gizmoRotation;
        hasActivePlacement = true;

        PlaceLocalPositionGizmos(gizmoPosition, gizmoRotation, cameraPosition);

        return new GizmoPlacementResult(positionGizmos, SortByCameraDistance: true, IsTriggerGizmo: false);
    }

    public void UpdateCameraPosition(Vector3 cameraPosition)
    {
        if (!hasActivePlacement)
            return;

        if (cache.WasBox)
            PlaceTriggerPositionGizmos(cachedGizmoCenter, cachedHalfExtents, cachedGizmoRotation, cameraPosition);
        else
            PlaceLocalPositionGizmos(cachedGizmoCenter, cachedGizmoRotation, cameraPosition);
    }

    public void ResetCache()
    {
        hasCache = false;
        cache = default;
        multiMovabilityKeys.Clear();
        ClearCachedPlacement();
    }

    private void ClearCachedPlacement()
    {
        hasActivePlacement = false;
        cachedGizmoCenter = default;
        cachedHalfExtents = default;
        cachedGizmoRotation = default;
    }

    private void PlaceTriggerPositionGizmos(Vector3 center, Vector3 halfExtents, Matrix gizmoRotation, Vector3 cameraPosition)
    {
        float distance = Vector3.Distance(cameraPosition, center);
        for (int i = 0; i < triggerPositionGizmos.Length; i++)
            triggerPositionGizmos[i].SetPosition(center, halfExtents, distance, gizmoRotation);
    }

    private void PlaceLocalPositionGizmos(Vector3 gizmoPosition, Matrix gizmoRotation, Vector3 cameraPosition)
    {
        float posDistance = Vector3.Distance(cameraPosition, gizmoPosition);
        for (int i = 0; i < positionGizmos.Length; i++)
            positionGizmos[i].SetPosition(gizmoPosition, posDistance, gizmoRotation);
    }
}
