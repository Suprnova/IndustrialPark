using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

public sealed class GizmoTransformEngine
{
    public const float DefaultMovementScale = 0.1f;
    public const float MaxScaleAllExponent = 20f;

    private readonly float movementScale;

    public GizmoTransformEngine(float movementScale = DefaultMovementScale)
    {
        this.movementScale = movementScale;
    }

    public static float ComputeScaleAllFactor(float totalScaleDistance) =>
        GizmoScaleTransformHelper.ComputeScaleAllFactor(totalScaleDistance);

    public bool ApplyMouseMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        bool rotationLocalAxis,
        IRenderContext renderContext)
    {
        if (session == null || !session.IsActive || session.ActiveGizmo == null)
            return false;

        bool gridSettingsChanged = !session.LastAppliedGrid.HasValue ||
            session.LastAppliedGrid.Value != grid ||
            session.LastAppliedGridSize != gridSize;
        bool rotationSettingsChanged = gridSettingsChanged ||
            !session.LastAppliedRotationLocalAxis.HasValue ||
            session.LastAppliedRotationLocalAxis.Value != rotationLocalAxis;

        bool appliedChange = false;

        switch (session.ActiveMode)
        {
            case GizmoMode.Position:
                if (session.CurrentlyMoving.Count != 0)
                    appliedChange = ApplyPositionMove(session, viewProjection, deltaX, deltaY, grid, gridSize, gridSettingsChanged, renderContext);
                break;

            case GizmoMode.Rotation:
                if (session.ActiveGizmo is RotationGizmo rotGizmo &&
                    (session.CurrentlyRotating.Count != 0 || session.CurrentlyRotatingCameras.Count != 0))
                {
                    if (deltaX == 0 && (!session.HasAccumulatedDelta || !rotationSettingsChanged))
                        return false;

                    if (deltaX != 0)
                    {
                        session.MarkDeltaAccumulated();
                        session.TotalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalDistanceMoved, rotGizmo.Type, deltaX);
                    }

                    float totalAngle = GizmoTransformMath.GetAxisComponent(session.TotalDistanceMoved, rotGizmo.Type);

                    if (session.CurrentlyRotating.Count != 0)
                    {
                        appliedChange |= rotationLocalAxis
                            ? GizmoRotationTransformHelper.ApplyRotationLocalAxisMove(session, rotGizmo, totalAngle, grid, renderContext)
                            : GizmoRotationTransformHelper.ApplyRotationSingleAxisMove(session, rotGizmo, totalAngle, grid, renderContext);
                    }

                    if (session.CurrentlyRotatingCameras.Count != 0)
                        appliedChange |= GizmoRotationTransformHelper.ApplyRotationCameraMove(session, rotGizmo, totalAngle, grid, rotationLocalAxis, renderContext);
                }
                break;

            case GizmoMode.Scale:
                if (session.CurrentlyScaling.Count != 0)
                    appliedChange |= GizmoScaleTransformHelper.ApplyScaleMove(session, viewProjection, deltaX, deltaY, grid, gridSize, gridSettingsChanged, renderContext);
                if (session.CurrentlyMovingBoxes.Count != 0)
                    appliedChange |= GizmoScaleTransformHelper.ApplyScaleBoxesMove(session, viewProjection, deltaX, deltaY, grid, gridSize, gridSettingsChanged, movementScale, renderContext);
                break;

            case GizmoMode.PositionLocal:
                if (session.CurrentlyMoving.Count != 0)
                    appliedChange |= ApplyPositionLocalMove(session, viewProjection, deltaX, deltaY, grid, gridSize, gridSettingsChanged, renderContext);
                if (session.CurrentlyMovingBoxes.Count != 0)
                    appliedChange |= ApplyPositionLocalBoxesMove(session, viewProjection, deltaX, deltaY, grid, gridSize, gridSettingsChanged, renderContext);
                break;
        }

        if (session.HasAccumulatedDelta)
            session.RecordAppliedParameters(grid, gridSize, rotationLocalAxis);

        if (appliedChange)
        {
            session.MarkMovementApplied();
            session.RefreshDependentTransforms(renderContext);
        }

        return appliedChange;
    }

    private bool ApplyPositionMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        bool gridSettingsChanged,
        IRenderContext renderContext)
    {
        if (session.ActiveGizmo is not PositionGizmo gizmo)
            return false;

        float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, gizmo.AxisVector, viewProjection, deltaX, deltaY);
        float scaledMovement = movement * movementScale;

        if (scaledMovement == 0f && (!session.HasAccumulatedDelta || !gridSettingsChanged))
            return false;

        if (scaledMovement != 0f)
        {
            session.MarkDeltaAccumulated();
            session.TotalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalDistanceMoved, gizmo.Type, scaledMovement);
        }

        float totalAxisMovement = GizmoTransformMath.GetAxisComponent(session.TotalDistanceMoved, gizmo.Type);
        bool anyChanged = false;

        for (int i = 0; i < session.CurrentlyMoving.Count; i++)
        {
            var target = session.CurrentlyMoving[i];
            float targetTotalMovement = gizmo.Type == GizmoType.Y && target.IsUiAsset
                ? -totalAxisMovement
                : totalAxisMovement;

            Vector3 originalPosition = session.OriginalPositions[target.Host];
            float currentPos = GetVectorComponent(target.Position, gizmo.Type);

            if (target.HasBoxBounds && session.OriginalBoxBounds.TryGetValue(target.Host, out var originalBounds))
            {
                var (originalMax, originalMin) = originalBounds;
                var (curMin, curMax) = target.BoxBounds;
                float originalPosAxis = GetVectorComponent(originalPosition, gizmo.Type);
                float newPos = EvaluateAxisValue(originalPosAxis, targetTotalMovement, gizmo.Type, grid, gridSize);
                float appliedDelta = newPos - originalPosAxis;
                float newMin = GetVectorComponent(originalMin, gizmo.Type) + appliedDelta;
                float newMax = GetVectorComponent(originalMax, gizmo.Type) + appliedDelta;

                float normMin = MathF.Min(newMin, newMax);
                float normMax = MathF.Max(newMin, newMax);
                if (newPos == currentPos &&
                    normMin == GetVectorComponent(curMin, gizmo.Type) &&
                    normMax == GetVectorComponent(curMax, gizmo.Type))
                {
                    continue;
                }

                SetPositionAxis(target, gizmo.Type, newPos);
                target.SetBoxAxisBounds(gizmo.Type, newMin, newMax);
            }
            else
            {
                float newPosition = EvaluateAxisValue(GetVectorComponent(originalPosition, gizmo.Type), targetTotalMovement, gizmo.Type, grid, gridSize);
                if (newPosition == currentPos)
                    continue;

                SetPositionAxis(target, gizmo.Type, newPosition);

                if (target.SyncTriggerMinimumWithPosition)
                    target.SetTriggerMinimumAxis(gizmo.Type, newPosition);
            }

            anyChanged = true;
            CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

    private bool ApplyPositionLocalBoxesMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        bool gridSettingsChanged,
        IRenderContext renderContext)
    {
        if (session.ActiveGizmo is not BoxTrigPositionGizmo gizmo)
            return false;

        Vector3 movementDirection = Vector3.TransformCoordinate(gizmo.AxisVector, gizmo.Rotation);
        float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, deltaX, deltaY);
        float scaledMovement = movement * movementScale;

        if (scaledMovement == 0f && (!session.HasAccumulatedDelta || !gridSettingsChanged))
            return false;

        if (scaledMovement != 0f)
        {
            session.MarkDeltaAccumulated();
            session.TotalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalDistanceMoved, gizmo.Type, scaledMovement);
        }

        float totalAxisMovement = GizmoTransformMath.GetAxisComponent(session.TotalDistanceMoved, gizmo.Type);
        bool anyChanged = false;

        for (int i = 0; i < session.CurrentlyMovingBoxes.Count; i++)
        {
            var target = session.CurrentlyMovingBoxes[i];
            var (originalMax, originalMin) = session.OriginalBoxBounds[target.Host];

            float originalDragged;
            float stationaryAnchor;
            GizmoType axis;

            switch (gizmo.Type)
            {
                case GizmoType.X:
                    originalDragged = originalMax.X;
                    stationaryAnchor = originalMin.X;
                    axis = GizmoType.X;
                    break;
                case GizmoType.MinX:
                    originalDragged = originalMin.X;
                    stationaryAnchor = originalMax.X;
                    axis = GizmoType.X;
                    break;
                case GizmoType.Y:
                    originalDragged = originalMax.Y;
                    stationaryAnchor = originalMin.Y;
                    axis = GizmoType.Y;
                    break;
                case GizmoType.MinY:
                    originalDragged = originalMin.Y;
                    stationaryAnchor = originalMax.Y;
                    axis = GizmoType.Y;
                    break;
                case GizmoType.Z:
                    originalDragged = originalMax.Z;
                    stationaryAnchor = originalMin.Z;
                    axis = GizmoType.Z;
                    break;
                default:
                    originalDragged = originalMin.Z;
                    stationaryAnchor = originalMax.Z;
                    axis = GizmoType.Z;
                    break;
            }

            float draggedBound = EvaluateAxisValue(originalDragged, totalAxisMovement, gizmo.Type, grid, gridSize);
            var (curMin, curMax) = target.BoxBounds;
            float normMin = MathF.Min(stationaryAnchor, draggedBound);
            float normMax = MathF.Max(stationaryAnchor, draggedBound);
            if (normMin == GetVectorComponent(curMin, axis) &&
                normMax == GetVectorComponent(curMax, axis))
            {
                continue;
            }

            target.SetBoxAxisBounds(axis, stationaryAnchor, draggedBound);
            anyChanged = true;
            CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

    private bool ApplyPositionLocalMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        bool gridSettingsChanged,
        IRenderContext renderContext)
    {
        if (session.ActiveGizmo is not PositionGizmo gizmo)
            return false;

        Vector3 movementDirection = Vector3.Normalize(Vector3.TransformNormal(gizmo.AxisVector, gizmo.Rotation));
        float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, deltaX, deltaY);
        float scaledMovement = movement * movementScale;

        if (scaledMovement == 0f && (!session.HasAccumulatedDelta || !gridSettingsChanged))
            return false;

        if (scaledMovement != 0f)
        {
            session.MarkDeltaAccumulated();
            session.TotalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalDistanceMoved, gizmo.Type, scaledMovement);
        }

        float totalAxisMovement = GizmoTransformMath.GetAxisComponent(session.TotalDistanceMoved, gizmo.Type);
        float offset = grid ? GizmoTransformMath.SnapToGrid(totalAxisMovement, gizmo.Type, gridSize) : totalAxisMovement;
        float previousOffset = session.LastAppliedLocalOffset ?? 0f;
        if (offset == previousOffset)
            return false;

        session.LastAppliedLocalOffset = offset;
        Vector3 baseDisplacement = movementDirection * offset;

        for (int i = 0; i < session.CurrentlyMoving.Count; i++)
        {
            var target = session.CurrentlyMoving[i];
            Vector3 displacement = baseDisplacement;
            if (target.IsUiAsset)
                displacement.Y = -displacement.Y;

            Vector3 originalPosition = session.OriginalPositions[target.Host];
            Vector3 newPosition = originalPosition + displacement;
            target.Position = newPosition;

            if (target.SyncTriggerMinimumWithPosition)
                target.SetTriggerMinimum(newPosition);

            CalculateTransformation(renderContext, target);
        }

        return true;
    }

    internal static void CalculateTransformation(IRenderContext renderContext, IAssetTransformAdapter target)
    {
        if (renderContext == null || target == null)
            return;

        if (target.Host != null)
            renderContext.CalculateTransformation(target.Host);
        else
            renderContext.CalculateTransformation(target.AssetID);
    }

    public static float EvaluateAxisValue(float original, float totalDelta, GizmoType axis, bool grid, Vector3 gridSize)
    {
        float absolute = original + totalDelta;
        return grid ? GizmoTransformMath.SnapToGrid(absolute, axis, gridSize) : absolute;
    }

    private static float GetVectorComponent(Vector3 vector, GizmoType axis) => axis switch
    {
        GizmoType.X or GizmoType.MinX or GizmoType.ScaleX => vector.X,
        GizmoType.Y or GizmoType.MinY or GizmoType.ScaleY => vector.Y,
        _ => vector.Z
    };

    private static void SetPositionAxis(IAssetTransformAdapter target, GizmoType axis, float value)
    {
        Vector3 position = target.Position;
        switch (axis)
        {
            case GizmoType.X:
                position.X = value;
                break;
            case GizmoType.Y:
                position.Y = value;
                break;
            case GizmoType.Z:
                position.Z = value;
                break;
        }
        target.Position = position;
    }

    /// <summary>
    /// Writes normalized (min, max) bounds onto an <see cref="IVolumeAsset"/> without
    /// triggering intermediate min/max swaps inside <c>FixPosition()</c>.
    /// </summary>
    public static void SetNormalizedAxisBounds(IVolumeAsset box, GizmoType axis, float boundA, float boundB) =>
        GizmoScaleTransformHelper.SetNormalizedAxisBounds(box, axis, boundA, boundB);
}
