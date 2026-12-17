using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

public sealed class GizmoTransformEngine
{
    public const float DefaultMovementScale = 0.1f;

    private readonly float movementScale;

    public GizmoTransformEngine(float movementScale = DefaultMovementScale)
    {
        this.movementScale = movementScale;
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

        bool appliedNonZeroDelta = false;

        switch (session.ActiveMode)
        {
            case GizmoMode.Position:
                if (session.CurrentlyMoving.Count != 0)
                    appliedNonZeroDelta = ApplyPositionMove(session, viewProjection, deltaX, deltaY, grid, gridSize, renderContext);
                break;

            case GizmoMode.Rotation:
                if (session.ActiveGizmo is RotationGizmo rotGizmo &&
                    (session.CurrentlyRotating.Count != 0 || session.CurrentlyRotatingCameras.Count != 0))
                {
                    if (deltaX == 0 && !session.HasAppliedMovement)
                        return false;

                    appliedNonZeroDelta = deltaX != 0;
                    session.TotalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalDistanceMoved, rotGizmo.Type, deltaX);
                    float totalAngle = GizmoTransformMath.GetAxisComponent(session.TotalDistanceMoved, rotGizmo.Type);

                    if (session.CurrentlyRotating.Count != 0)
                    {
                        if (rotationLocalAxis)
                            ApplyRotationLocalAxisMove(session, rotGizmo, totalAngle, grid, renderContext);
                        else
                            ApplyRotationSingleAxisMove(session, rotGizmo, totalAngle, grid, renderContext);
                    }

                    if (session.CurrentlyRotatingCameras.Count != 0)
                        ApplyRotationCameraMove(session, rotGizmo, totalAngle, grid, rotationLocalAxis, renderContext);
                }
                break;

            case GizmoMode.Scale:
                if (session.CurrentlyScaling.Count != 0)
                    appliedNonZeroDelta |= ApplyScaleMove(session, viewProjection, deltaX, deltaY, grid, gridSize, renderContext);
                if (session.CurrentlyMovingBoxes.Count != 0)
                    appliedNonZeroDelta |= ApplyScaleBoxesMove(session, viewProjection, deltaX, deltaY, grid, gridSize, renderContext);
                break;

            case GizmoMode.PositionLocal:
                if (session.CurrentlyMoving.Count != 0)
                    appliedNonZeroDelta |= ApplyPositionLocalMove(session, viewProjection, deltaX, deltaY, grid, gridSize, renderContext);
                if (session.CurrentlyMovingBoxes.Count != 0)
                    appliedNonZeroDelta |= ApplyPositionLocalBoxesMove(session, viewProjection, deltaX, deltaY, grid, gridSize, renderContext);
                break;
        }

        if (appliedNonZeroDelta)
            session.MarkMovementApplied();

        if (appliedNonZeroDelta || session.HasAppliedMovement)
            session.RefreshDependentTransforms(renderContext);

        return appliedNonZeroDelta;
    }

    private bool ApplyPositionMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        IRenderContext renderContext)
    {
        if (session.ActiveGizmo is not PositionGizmo gizmo)
            return false;

        float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, gizmo.AxisVector, viewProjection, deltaX, deltaY);
        float scaledMovement = movement * movementScale;

        if (scaledMovement == 0f && !session.HasAppliedMovement)
            return false;

        session.TotalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalDistanceMoved, gizmo.Type, scaledMovement);
        float totalAxisMovement = GizmoTransformMath.GetAxisComponent(session.TotalDistanceMoved, gizmo.Type);

        for (int i = 0; i < session.CurrentlyMoving.Count; i++)
        {
            var asset = session.CurrentlyMoving[i];
            float assetTotalMovement = gizmo.Type == GizmoType.Y && asset is AssetUI
                ? -totalAxisMovement
                : totalAxisMovement;

            uint assetID = ((Asset)asset).assetID;
            Vector3 originalPosition = session.OriginalPositions[assetID];

            if (asset is AssetTRIG { Shape: TriggerShape.Box } trig)
            {
                var (originalMax, originalMin) = session.OriginalBoxBounds[assetID];
                float newPos = EvaluateAxisValue(GetVectorComponent(originalPosition, gizmo.Type), assetTotalMovement, gizmo.Type, grid, gridSize);
                float newMin = EvaluateAxisValue(GetVectorComponent(originalMin, gizmo.Type), assetTotalMovement, gizmo.Type, grid, gridSize);
                float newMax = EvaluateAxisValue(GetVectorComponent(originalMax, gizmo.Type), assetTotalMovement, gizmo.Type, grid, gridSize);

                SetPosition(trig, gizmo.Type, newPos);
                SetNormalizedAxisBounds(trig, gizmo.Type, newMin, newMax);
            }
            else if (asset is AssetVOLU { VolumeShape: VolumeBox vbox })
            {
                var (originalMax, originalMin) = session.OriginalBoxBounds[assetID];
                float newCenter = EvaluateAxisValue(GetVectorComponent(originalPosition, gizmo.Type), assetTotalMovement, gizmo.Type, grid, gridSize);
                float newMin = EvaluateAxisValue(GetVectorComponent(originalMin, gizmo.Type), assetTotalMovement, gizmo.Type, grid, gridSize);
                float newMax = EvaluateAxisValue(GetVectorComponent(originalMax, gizmo.Type), assetTotalMovement, gizmo.Type, grid, gridSize);

                SetVolumeBoxCenter(vbox, gizmo.Type, newCenter);
                SetNormalizedAxisBounds(vbox, gizmo.Type, newMin, newMax);
            }
            else
            {
                float newPosition = EvaluateAxisValue(GetVectorComponent(originalPosition, gizmo.Type), assetTotalMovement, gizmo.Type, grid, gridSize);
                SetPosition(asset, gizmo.Type, newPosition);

                if (asset is AssetTRIG roundTrig)
                    SetTriggerMinimum(roundTrig, gizmo.Type, newPosition);
            }

            CalculateTransformation(renderContext, asset);
        }

        return scaledMovement != 0f;
    }

    private bool ApplyPositionLocalBoxesMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        IRenderContext renderContext)
    {
        if (session.ActiveGizmo is not BoxTrigPositionGizmo gizmo)
            return false;

        Vector3 movementDirection = Vector3.TransformCoordinate(gizmo.AxisVector, gizmo.Rotation);
        float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, deltaX, deltaY);
        float scaledMovement = movement * movementScale;

        if (scaledMovement == 0f && !session.HasAppliedMovement)
            return false;

        session.TotalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalDistanceMoved, gizmo.Type, scaledMovement);
        float totalAxisMovement = GizmoTransformMath.GetAxisComponent(session.TotalDistanceMoved, gizmo.Type);

        for (int i = 0; i < session.CurrentlyMovingBoxes.Count; i++)
        {
            var asset = session.CurrentlyMovingBoxes[i];
            IVolumeAsset box = asset is AssetTRIG trigger ? trigger : (IVolumeAsset)((AssetVOLU)asset).VolumeShape;
            var (originalMax, originalMin) = session.OriginalBoxBounds[asset.assetID];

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
            SetNormalizedAxisBounds(box, axis, stationaryAnchor, draggedBound);

            CalculateTransformation(renderContext, asset);
        }

        return scaledMovement != 0f;
    }

    private bool ApplyPositionLocalMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        IRenderContext renderContext)
    {
        if (session.ActiveGizmo is not PositionGizmo gizmo)
            return false;

        Vector3 movementDirection = Vector3.Normalize(Vector3.TransformNormal(gizmo.AxisVector, gizmo.Rotation));
        float movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, deltaX, deltaY);
        float scaledMovement = movement * movementScale;

        if (scaledMovement == 0f && !session.HasAppliedMovement)
            return false;

        session.TotalDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalDistanceMoved, gizmo.Type, scaledMovement);
        float totalAxisMovement = GizmoTransformMath.GetAxisComponent(session.TotalDistanceMoved, gizmo.Type);
        float offset = grid ? GizmoTransformMath.SnapToGrid(totalAxisMovement, gizmo.Type, gridSize) : totalAxisMovement;
        Vector3 displacement = movementDirection * offset;

        for (int i = 0; i < session.CurrentlyMoving.Count; i++)
        {
            var asset = session.CurrentlyMoving[i];
            Vector3 originalPosition = session.OriginalPositions[((Asset)asset).assetID];
            Vector3 newPosition = originalPosition + displacement;
            asset.PositionX = newPosition.X;
            asset.PositionY = newPosition.Y;
            asset.PositionZ = newPosition.Z;

            if (asset is AssetTRIG trig && trig.Shape != TriggerShape.Box)
            {
                trig.MinimumX = trig.PositionX;
                trig.MinimumY = trig.PositionY;
                trig.MinimumZ = trig.PositionZ;
            }

            CalculateTransformation(renderContext, asset);
        }

        return scaledMovement != 0f;
    }

    private static void ApplyRotationLocalAxisMove(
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

        for (int i = 0; i < session.CurrentlyRotating.Count; i++)
        {
            var ra = session.CurrentlyRotating[i];
            Vector3 original = session.OriginalPositions[((Asset)ra).assetID];
            Matrix originalRotation = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(original.X),
                MathUtil.DegreesToRadians(original.Y),
                MathUtil.DegreesToRadians(original.Z));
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

            ra.Yaw = grid ? GizmoTransformMath.SnapToIncrement(yawDeg) : yawDeg;
            ra.Pitch = grid ? GizmoTransformMath.SnapToIncrement(pitchDeg) : pitchDeg;
            ra.Roll = grid ? GizmoTransformMath.SnapToIncrement(rollDeg) : rollDeg;

            CalculateTransformation(renderContext, ra);
        }
    }

    private static void ApplyRotationSingleAxisMove(
        GizmoDragSession session,
        RotationGizmo gizmo,
        float totalAxisMovement,
        bool grid,
        IRenderContext renderContext)
    {
        for (int i = 0; i < session.CurrentlyRotating.Count; i++)
        {
            var ra = session.CurrentlyRotating[i];
            Vector3 original = session.OriginalPositions[((Asset)ra).assetID];

            switch (gizmo.Type)
            {
                case GizmoType.Yaw:
                    {
                        float value = original.X + totalAxisMovement;
                        ra.Yaw = grid ? GizmoTransformMath.SnapToIncrement(value) : value;
                        break;
                    }
                case GizmoType.Pitch:
                    {
                        float value = original.Y + totalAxisMovement;
                        ra.Pitch = grid ? GizmoTransformMath.SnapToIncrement(value) : value;
                        break;
                    }
                case GizmoType.Roll:
                    {
                        float value = original.Z + totalAxisMovement;
                        ra.Roll = grid ? GizmoTransformMath.SnapToIncrement(value) : value;
                        break;
                    }
            }

            CalculateTransformation(renderContext, ra);
        }
    }

    private static void ApplyRotationCameraMove(
        GizmoDragSession session,
        RotationGizmo gizmo,
        float totalAngle,
        bool grid,
        bool localAxis,
        IRenderContext renderContext)
    {
        float angle = grid ? GizmoTransformMath.SnapToIncrement(totalAngle) : totalAngle;

        for (int i = 0; i < session.CurrentlyRotatingCameras.Count; i++)
        {
            var cam = session.CurrentlyRotatingCameras[i];
            (Vector3 forward, Vector3 up, Vector3 left) = session.OriginalCameraOrientations[cam.assetID];

            Vector3 rotationAxis = localAxis
                ? gizmo.Type switch
                {
                    GizmoType.Yaw => up,
                    GizmoType.Pitch => left,
                    _ => forward
                }
                : gizmo.AxisVector;

            cam.ApplyRotation(forward, up, rotationAxis, angle);
            CalculateTransformation(renderContext, cam);
        }
    }

    private static bool ApplyScaleMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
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

        if (movement == 0f && !session.HasAppliedMovement)
            return false;

        session.TotalScaleDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalScaleDistanceMoved, gizmo.Type, movement);

        for (int i = 0; i < session.CurrentlyScaling.Count; i++)
        {
            var asset = session.CurrentlyScaling[i];
            Vector3 originalScale = session.OriginalPositions[((Asset)asset).assetID];

            switch (gizmo.Type)
            {
                case GizmoType.ScaleX:
                    asset.ScaleX = EvaluateAxisValue(originalScale.X, session.TotalScaleDistanceMoved.X, GizmoType.ScaleX, grid, gridSize);
                    break;
                case GizmoType.ScaleY:
                    asset.ScaleY = EvaluateAxisValue(originalScale.Y, session.TotalScaleDistanceMoved.Y, GizmoType.ScaleY, grid, gridSize);
                    break;
                case GizmoType.ScaleZ:
                    asset.ScaleZ = EvaluateAxisValue(originalScale.Z, session.TotalScaleDistanceMoved.Z, GizmoType.ScaleZ, grid, gridSize);
                    break;
                case GizmoType.ScaleAll:
                    float factor = MathF.Exp(session.TotalScaleDistanceMoved.X / 10f);
                    float scaleX = originalScale.X * factor;
                    float scaleY = originalScale.Y * factor;
                    float scaleZ = originalScale.Z * factor;
                    asset.ScaleX = grid ? GizmoTransformMath.SnapToGrid(scaleX, GizmoType.ScaleX, gridSize) : scaleX;
                    asset.ScaleY = grid ? GizmoTransformMath.SnapToGrid(scaleY, GizmoType.ScaleY, gridSize) : scaleY;
                    asset.ScaleZ = grid ? GizmoTransformMath.SnapToGrid(scaleZ, GizmoType.ScaleZ, gridSize) : scaleZ;
                    break;
            }

            CalculateTransformation(renderContext, asset);
        }

        return movement != 0f;
    }

    private bool ApplyScaleBoxesMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        IRenderContext renderContext)
    {
        if (session.ActiveGizmo is not ScaleGizmo gizmo)
            return false;

        float movement;
        if (gizmo.Type != GizmoType.ScaleAll)
        {
            Vector3 movementDirection = Vector3.TransformCoordinate(gizmo.AxisVector, gizmo.Rotation);
            movement = GizmoTransformMath.ProjectScreenDeltaOntoAxis(gizmo.Position, movementDirection, viewProjection, deltaX, deltaY);
        }
        else
        {
            movement = deltaX;
        }
        float scaledMovement = movement * movementScale;

        if (scaledMovement == 0f && !session.HasAppliedMovement)
            return false;

        session.TotalBoxScaleDistanceMoved = GizmoTransformMath.AccumulateAxisDistance(session.TotalBoxScaleDistanceMoved, gizmo.Type, scaledMovement);

        for (int i = 0; i < session.CurrentlyMovingBoxes.Count; i++)
        {
            var asset = session.CurrentlyMovingBoxes[i];
            var box = asset is AssetTRIG trig ? trig : (IVolumeAsset)((AssetVOLU)asset).VolumeShape;
            var (originalMax, originalMin) = session.OriginalBoxBounds[asset.assetID];

            if (gizmo.Type == GizmoType.ScaleAll)
            {
                float factor = MathF.Exp(session.TotalBoxScaleDistanceMoved.X / 10f);
                float centerX = (originalMax.X + originalMin.X) / 2f;
                float centerY = (originalMax.Y + originalMin.Y) / 2f;
                float centerZ = (originalMax.Z + originalMin.Z) / 2f;
                float halfX = (originalMax.X - originalMin.X) / 2f * factor;
                float halfY = (originalMax.Y - originalMin.Y) / 2f * factor;
                float halfZ = (originalMax.Z - originalMin.Z) / 2f * factor;

                float maxX = grid ? GizmoTransformMath.SnapToGrid(centerX + halfX, GizmoType.X, gridSize) : centerX + halfX;
                float minX = grid ? GizmoTransformMath.SnapToGrid(centerX - halfX, GizmoType.X, gridSize) : centerX - halfX;
                float maxY = grid ? GizmoTransformMath.SnapToGrid(centerY + halfY, GizmoType.Y, gridSize) : centerY + halfY;
                float minY = grid ? GizmoTransformMath.SnapToGrid(centerY - halfY, GizmoType.Y, gridSize) : centerY - halfY;
                float maxZ = grid ? GizmoTransformMath.SnapToGrid(centerZ + halfZ, GizmoType.Z, gridSize) : centerZ + halfZ;
                float minZ = grid ? GizmoTransformMath.SnapToGrid(centerZ - halfZ, GizmoType.Z, gridSize) : centerZ - halfZ;

                SetNormalizedAxisBounds(box, GizmoType.X, minX, maxX);
                SetNormalizedAxisBounds(box, GizmoType.Y, minY, maxY);
                SetNormalizedAxisBounds(box, GizmoType.Z, minZ, maxZ);
            }
            else
            {
                switch (gizmo.Type)
                {
                    case GizmoType.ScaleX:
                        {
                            float newMax = EvaluateAxisValue(originalMax.X, session.TotalBoxScaleDistanceMoved.X, GizmoType.X, grid, gridSize);
                            float newMin = EvaluateAxisValue(originalMin.X, -session.TotalBoxScaleDistanceMoved.X, GizmoType.X, grid, gridSize);
                            SetNormalizedAxisBounds(box, GizmoType.X, newMin, newMax);
                            break;
                        }
                    case GizmoType.ScaleY:
                        {
                            float newMax = EvaluateAxisValue(originalMax.Y, session.TotalBoxScaleDistanceMoved.Y, GizmoType.Y, grid, gridSize);
                            float newMin = EvaluateAxisValue(originalMin.Y, -session.TotalBoxScaleDistanceMoved.Y, GizmoType.Y, grid, gridSize);
                            SetNormalizedAxisBounds(box, GizmoType.Y, newMin, newMax);
                            break;
                        }
                    case GizmoType.ScaleZ:
                        {
                            float newMax = EvaluateAxisValue(originalMax.Z, session.TotalBoxScaleDistanceMoved.Z, GizmoType.Z, grid, gridSize);
                            float newMin = EvaluateAxisValue(originalMin.Z, -session.TotalBoxScaleDistanceMoved.Z, GizmoType.Z, grid, gridSize);
                            SetNormalizedAxisBounds(box, GizmoType.Z, newMin, newMax);
                            break;
                        }
                }
            }

            CalculateTransformation(renderContext, asset);
        }

        return scaledMovement != 0f;
    }

    private static void CalculateTransformation(IRenderContext renderContext, object asset)
    {
        if (renderContext == null)
            return;

        if (asset is IRenderableAsset renderable)
            renderContext.CalculateTransformation(renderable);
        else if (asset is Asset a)
            renderContext.CalculateTransformation(a);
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

    private static void SetPosition(IPositionableAsset asset, GizmoType axis, float value)
    {
        switch (axis)
        {
            case GizmoType.X:
                asset.PositionX = value;
                break;
            case GizmoType.Y:
                asset.PositionY = value;
                break;
            case GizmoType.Z:
                asset.PositionZ = value;
                break;
        }
    }

    private static void SetVolumeBoxCenter(VolumeBox vbox, GizmoType axis, float value)
    {
        switch (axis)
        {
            case GizmoType.X:
                vbox.CenterX = value;
                break;
            case GizmoType.Y:
                vbox.CenterY = value;
                break;
            case GizmoType.Z:
                vbox.CenterZ = value;
                break;
        }
    }

    private static void SetTriggerMinimum(AssetTRIG trigger, GizmoType axis, float value)
    {
        switch (axis)
        {
            case GizmoType.X:
                trigger.MinimumX = value;
                break;
            case GizmoType.Y:
                trigger.MinimumY = value;
                break;
            case GizmoType.Z:
                trigger.MinimumZ = value;
                break;
        }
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
