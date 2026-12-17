using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

public sealed class GizmoTransformEngine
{
    public const float DefaultMovementScale = 0.1f;
    public const float MaxScaleAllExponent = 20f;
    private const float RotationChangeEpsilon = 1e-4f;

    private readonly float movementScale;

    public GizmoTransformEngine(float movementScale = DefaultMovementScale)
    {
        this.movementScale = movementScale;
    }

    public static float ComputeScaleAllFactor(float totalScaleDistance)
    {
        if (float.IsNaN(totalScaleDistance))
            return 1f;

        float exponent = Math.Clamp(totalScaleDistance / 10f, -MaxScaleAllExponent, MaxScaleAllExponent);
        return MathF.Exp(exponent);
    }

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
                            ? ApplyRotationLocalAxisMove(session, rotGizmo, totalAngle, grid, renderContext)
                            : ApplyRotationSingleAxisMove(session, rotGizmo, totalAngle, grid, renderContext);
                    }

                    if (session.CurrentlyRotatingCameras.Count != 0)
                        appliedChange |= ApplyRotationCameraMove(session, rotGizmo, totalAngle, grid, rotationLocalAxis, renderContext);
                }
                break;

            case GizmoMode.Scale:
                if (session.CurrentlyScaling.Count != 0)
                    appliedChange |= ApplyScaleMove(session, viewProjection, deltaX, deltaY, grid, gridSize, gridSettingsChanged, renderContext);
                if (session.CurrentlyMovingBoxes.Count != 0)
                    appliedChange |= ApplyScaleBoxesMove(session, viewProjection, deltaX, deltaY, grid, gridSize, gridSettingsChanged, renderContext);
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

            if (target.HasBoxBounds)
            {
                var (originalMax, originalMin) = session.OriginalBoxBounds[target.Host];
                var (curMin, curMax) = target.BoxBounds;
                float newPos = EvaluateAxisValue(GetVectorComponent(originalPosition, gizmo.Type), targetTotalMovement, gizmo.Type, grid, gridSize);
                float newMin = EvaluateAxisValue(GetVectorComponent(originalMin, gizmo.Type), targetTotalMovement, gizmo.Type, grid, gridSize);
                float newMax = EvaluateAxisValue(GetVectorComponent(originalMax, gizmo.Type), targetTotalMovement, gizmo.Type, grid, gridSize);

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
        Vector3 displacement = movementDirection * offset;

        for (int i = 0; i < session.CurrentlyMoving.Count; i++)
        {
            var target = session.CurrentlyMoving[i];
            Vector3 originalPosition = session.OriginalPositions[target.Host];
            Vector3 newPosition = originalPosition + displacement;
            target.Position = newPosition;

            if (target.SyncTriggerMinimumWithPosition)
                target.SetTriggerMinimum(newPosition);

            CalculateTransformation(renderContext, target);
        }

        return true;
    }

    private static bool ApplyRotationLocalAxisMove(
        GizmoDragSession session,
        RotationGizmo gizmo,
        float angle,
        bool grid,
        IRenderContext renderContext)
    {
        Vector3 localAxis = gizmo.Type switch
        {
            GizmoType.Yaw => Vector3.UnitY,
            GizmoType.Pitch => Vector3.UnitX,
            _ => Vector3.UnitZ
        };

        Matrix deltaRotation = Matrix.RotationAxis(localAxis, MathUtil.DegreesToRadians(angle));
        bool anyChanged = false;

        for (int i = 0; i < session.CurrentlyRotating.Count; i++)
        {
            var target = session.CurrentlyRotating[i];
            Matrix originalRotation = session.OriginalRotationMatrices[target.Host];
            Matrix result = deltaRotation * originalRotation;

            float pitch = (float)Math.Asin(Math.Clamp(-result.M32, -1f, 1f));
            float cosPitch = (float)Math.Cos(pitch);
            float yaw, roll;
            if (Math.Abs(cosPitch) > 0.0001f)
            {
                yaw = (float)Math.Atan2(result.M31, result.M33);
                roll = (float)Math.Atan2(result.M12, result.M22);
            }
            else
            {
                yaw = (float)Math.Atan2(-result.M13, result.M11);
                roll = 0f;
            }

            float yawDeg = MathUtil.RadiansToDegrees(yaw);
            float pitchDeg = MathUtil.RadiansToDegrees(pitch);
            float rollDeg = MathUtil.RadiansToDegrees(roll);

            var nextEuler = new Vector3(
                grid ? GizmoTransformMath.SnapToIncrement(yawDeg) : yawDeg,
                grid ? GizmoTransformMath.SnapToIncrement(pitchDeg) : pitchDeg,
                grid ? GizmoTransformMath.SnapToIncrement(rollDeg) : rollDeg);

            Vector3 currentEuler = target.RotationEulerDegrees;
            if (MathF.Abs(nextEuler.X - currentEuler.X) <= RotationChangeEpsilon &&
                MathF.Abs(nextEuler.Y - currentEuler.Y) <= RotationChangeEpsilon &&
                MathF.Abs(nextEuler.Z - currentEuler.Z) <= RotationChangeEpsilon)
            {
                continue;
            }

            target.RotationEulerDegrees = nextEuler;
            anyChanged = true;
            CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

    private static bool ApplyRotationSingleAxisMove(
        GizmoDragSession session,
        RotationGizmo gizmo,
        float totalAxisMovement,
        bool grid,
        IRenderContext renderContext)
    {
        bool anyChanged = false;

        for (int i = 0; i < session.CurrentlyRotating.Count; i++)
        {
            var target = session.CurrentlyRotating[i];
            Vector3 original = session.OriginalPositions[target.Host];
            Vector3 current = target.RotationEulerDegrees;
            Vector3 next = current;

            switch (gizmo.Type)
            {
                case GizmoType.Yaw:
                    {
                        float value = original.X + totalAxisMovement;
                        next.X = grid ? GizmoTransformMath.SnapToIncrement(value) : value;
                        break;
                    }
                case GizmoType.Pitch:
                    {
                        float value = original.Y + totalAxisMovement;
                        next.Y = grid ? GizmoTransformMath.SnapToIncrement(value) : value;
                        break;
                    }
                case GizmoType.Roll:
                    {
                        float value = original.Z + totalAxisMovement;
                        next.Z = grid ? GizmoTransformMath.SnapToIncrement(value) : value;
                        break;
                    }
            }

            if (MathF.Abs(next.X - current.X) <= RotationChangeEpsilon &&
                MathF.Abs(next.Y - current.Y) <= RotationChangeEpsilon &&
                MathF.Abs(next.Z - current.Z) <= RotationChangeEpsilon)
            {
                continue;
            }

            target.RotationEulerDegrees = next;
            anyChanged = true;
            CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

    private static bool ApplyRotationCameraMove(
        GizmoDragSession session,
        RotationGizmo gizmo,
        float totalAngle,
        bool grid,
        bool localAxis,
        IRenderContext renderContext)
    {
        float angle = grid ? GizmoTransformMath.SnapToIncrement(totalAngle) : totalAngle;
        float previousAngle = session.LastAppliedCameraAngle ?? 0f;
        if (angle == previousAngle &&
            (!session.LastAppliedCameraLocalAxis.HasValue || session.LastAppliedCameraLocalAxis.Value == localAxis))
        {
            return false;
        }

        session.LastAppliedCameraAngle = angle;
        session.LastAppliedCameraLocalAxis = localAxis;

        for (int i = 0; i < session.CurrentlyRotatingCameras.Count; i++)
        {
            var cam = session.CurrentlyRotatingCameras[i];
            (Vector3 forward, Vector3 up, Vector3 left) = session.OriginalCameraOrientations[cam.Host];

            Vector3 rotationAxis = localAxis
                ? gizmo.Type switch
                {
                    GizmoType.Yaw => up,
                    GizmoType.Pitch => left,
                    _ => forward
                }
                : gizmo.AxisVector;

            cam.ApplyCameraRotation(forward, up, rotationAxis, angle);
            CalculateTransformation(renderContext, cam);
        }

        return true;
    }

    private static bool ApplyScaleMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        bool gridSettingsChanged,
        IRenderContext renderContext)
    {
        if (session.ActiveGizmo is not ScaleGizmo gizmo)
            return false;

        float movement;
        if (gizmo.Type != GizmoType.ScaleAll)
        {
            Vector3 movementDirection = Vector3.TransformCoordinate(gizmo.AxisVector, gizmo.Rotation);
            movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, deltaX, deltaY) / 40f;
        }
        else
        {
            movement = deltaX / 40f;
        }

        if (movement == 0f && (!session.HasAccumulatedDelta || !gridSettingsChanged))
            return false;

        if (movement != 0f)
        {
            session.MarkDeltaAccumulated();
            session.TotalScaleDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalScaleDistanceMoved, gizmo.Type, movement);
        }

        float scaleAllFactor = gizmo.Type == GizmoType.ScaleAll
            ? ComputeScaleAllFactor(session.TotalScaleDistanceMoved.X)
            : 1f;
        bool anyChanged = false;

        for (int i = 0; i < session.CurrentlyScaling.Count; i++)
        {
            var target = session.CurrentlyScaling[i];
            Vector3 originalScale = session.OriginalPositions[target.Host];
            Vector3 currentScale = target.Scale;
            Vector3 nextScale = currentScale;

            switch (gizmo.Type)
            {
                case GizmoType.ScaleX:
                    nextScale.X = EvaluateAxisValue(originalScale.X, session.TotalScaleDistanceMoved.X, GizmoType.ScaleX, grid, gridSize);
                    break;
                case GizmoType.ScaleY:
                    nextScale.Y = EvaluateAxisValue(originalScale.Y, session.TotalScaleDistanceMoved.Y, GizmoType.ScaleY, grid, gridSize);
                    break;
                case GizmoType.ScaleZ:
                    nextScale.Z = EvaluateAxisValue(originalScale.Z, session.TotalScaleDistanceMoved.Z, GizmoType.ScaleZ, grid, gridSize);
                    break;
                case GizmoType.ScaleAll:
                    float scaleX = originalScale.X * scaleAllFactor;
                    float scaleY = originalScale.Y * scaleAllFactor;
                    float scaleZ = originalScale.Z * scaleAllFactor;
                    nextScale.X = grid ? GizmoTransformMath.SnapToGrid(scaleX, GizmoType.ScaleX, gridSize) : scaleX;
                    nextScale.Y = grid ? GizmoTransformMath.SnapToGrid(scaleY, GizmoType.ScaleY, gridSize) : scaleY;
                    nextScale.Z = grid ? GizmoTransformMath.SnapToGrid(scaleZ, GizmoType.ScaleZ, gridSize) : scaleZ;
                    break;
            }

            if (nextScale == currentScale)
                continue;

            target.Scale = nextScale;
            anyChanged = true;
            CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

    private bool ApplyScaleBoxesMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        bool gridSettingsChanged,
        IRenderContext renderContext)
    {
        if (session.ActiveGizmo is not ScaleGizmo gizmo)
            return false;

        float scaledMovement;
        if (gizmo.Type != GizmoType.ScaleAll)
        {
            Vector3 movementDirection = Vector3.TransformCoordinate(gizmo.AxisVector, gizmo.Rotation);
            float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, deltaX, deltaY);
            scaledMovement = movement * movementScale;
        }
        else
        {
            scaledMovement = deltaX / 40f;
        }

        if (scaledMovement == 0f && (!session.HasAccumulatedDelta || !gridSettingsChanged))
            return false;

        if (scaledMovement != 0f)
        {
            session.MarkDeltaAccumulated();
            session.TotalBoxScaleDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalBoxScaleDistanceMoved, gizmo.Type, scaledMovement);
        }

        float scaleAllFactor = gizmo.Type == GizmoType.ScaleAll
            ? ComputeScaleAllFactor(session.TotalBoxScaleDistanceMoved.X)
            : 1f;
        bool anyChanged = false;

        for (int i = 0; i < session.CurrentlyMovingBoxes.Count; i++)
        {
            var target = session.CurrentlyMovingBoxes[i];
            var (originalMax, originalMin) = session.OriginalBoxBounds[target.Host];
            var (curMin, curMax) = target.BoxBounds;

            if (gizmo.Type == GizmoType.ScaleAll)
            {
                float centerX = (originalMax.X + originalMin.X) / 2f;
                float centerY = (originalMax.Y + originalMin.Y) / 2f;
                float centerZ = (originalMax.Z + originalMin.Z) / 2f;
                float halfX = (originalMax.X - originalMin.X) / 2f * scaleAllFactor;
                float halfY = (originalMax.Y - originalMin.Y) / 2f * scaleAllFactor;
                float halfZ = (originalMax.Z - originalMin.Z) / 2f * scaleAllFactor;

                float maxX = grid ? GizmoTransformMath.SnapToGrid(centerX + halfX, GizmoType.X, gridSize) : centerX + halfX;
                float minX = grid ? GizmoTransformMath.SnapToGrid(centerX - halfX, GizmoType.X, gridSize) : centerX - halfX;
                float maxY = grid ? GizmoTransformMath.SnapToGrid(centerY + halfY, GizmoType.Y, gridSize) : centerY + halfY;
                float minY = grid ? GizmoTransformMath.SnapToGrid(centerY - halfY, GizmoType.Y, gridSize) : centerY - halfY;
                float maxZ = grid ? GizmoTransformMath.SnapToGrid(centerZ + halfZ, GizmoType.Z, gridSize) : centerZ + halfZ;
                float minZ = grid ? GizmoTransformMath.SnapToGrid(centerZ - halfZ, GizmoType.Z, gridSize) : centerZ - halfZ;

                if (MathF.Min(minX, maxX) == curMin.X && MathF.Max(minX, maxX) == curMax.X &&
                    MathF.Min(minY, maxY) == curMin.Y && MathF.Max(minY, maxY) == curMax.Y &&
                    MathF.Min(minZ, maxZ) == curMin.Z && MathF.Max(minZ, maxZ) == curMax.Z)
                {
                    continue;
                }

                target.SetBoxAxisBounds(GizmoType.X, minX, maxX);
                target.SetBoxAxisBounds(GizmoType.Y, minY, maxY);
                target.SetBoxAxisBounds(GizmoType.Z, minZ, maxZ);
            }
            else
            {
                switch (gizmo.Type)
                {
                    case GizmoType.ScaleX:
                        {
                            float newMax = EvaluateAxisValue(originalMax.X, session.TotalBoxScaleDistanceMoved.X, GizmoType.X, grid, gridSize);
                            float newMin = EvaluateAxisValue(originalMin.X, -session.TotalBoxScaleDistanceMoved.X, GizmoType.X, grid, gridSize);
                            if (MathF.Min(newMin, newMax) == curMin.X && MathF.Max(newMin, newMax) == curMax.X)
                                continue;
                            target.SetBoxAxisBounds(GizmoType.X, newMin, newMax);
                            break;
                        }
                    case GizmoType.ScaleY:
                        {
                            float newMax = EvaluateAxisValue(originalMax.Y, session.TotalBoxScaleDistanceMoved.Y, GizmoType.Y, grid, gridSize);
                            float newMin = EvaluateAxisValue(originalMin.Y, -session.TotalBoxScaleDistanceMoved.Y, GizmoType.Y, grid, gridSize);
                            if (MathF.Min(newMin, newMax) == curMin.Y && MathF.Max(newMin, newMax) == curMax.Y)
                                continue;
                            target.SetBoxAxisBounds(GizmoType.Y, newMin, newMax);
                            break;
                        }
                    case GizmoType.ScaleZ:
                        {
                            float newMax = EvaluateAxisValue(originalMax.Z, session.TotalBoxScaleDistanceMoved.Z, GizmoType.Z, grid, gridSize);
                            float newMin = EvaluateAxisValue(originalMin.Z, -session.TotalBoxScaleDistanceMoved.Z, GizmoType.Z, grid, gridSize);
                            if (MathF.Min(newMin, newMax) == curMin.Z && MathF.Max(newMin, newMax) == curMax.Z)
                                continue;
                            target.SetBoxAxisBounds(GizmoType.Z, newMin, newMax);
                            break;
                        }
                }
            }

            anyChanged = true;
            CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

    private static void CalculateTransformation(IRenderContext renderContext, IAssetTransformAdapter target)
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
    public static void SetNormalizedAxisBounds(IVolumeAsset box, GizmoType axis, float boundA, float boundB)
    {
        float newMin = MathF.Min(boundA, boundB);
        float newMax = MathF.Max(boundA, boundB);

        switch (axis)
        {
            case GizmoType.X:
            case GizmoType.MinX:
            case GizmoType.ScaleX:
                if (newMin > box.MaximumX)
                {
                    box.MaximumX = newMax;
                    box.MinimumX = newMin;
                }
                else
                {
                    box.MinimumX = newMin;
                    box.MaximumX = newMax;
                }
                break;

            case GizmoType.Y:
            case GizmoType.MinY:
            case GizmoType.ScaleY:
                if (newMin > box.MaximumY)
                {
                    box.MaximumY = newMax;
                    box.MinimumY = newMin;
                }
                else
                {
                    box.MinimumY = newMin;
                    box.MaximumY = newMax;
                }
                break;

            case GizmoType.Z:
            case GizmoType.MinZ:
            case GizmoType.ScaleZ:
                if (newMin > box.MaximumZ)
                {
                    box.MaximumZ = newMax;
                    box.MinimumZ = newMin;
                }
                else
                {
                    box.MinimumZ = newMin;
                    box.MaximumZ = newMax;
                }
                break;
        }
    }
}
