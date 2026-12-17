using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

internal static class GizmoScaleTransformHelper
{
    public static float ComputeScaleAllFactor(float totalScaleDistance)
    {
        if (float.IsNaN(totalScaleDistance))
            return 1f;

        float exponent = Math.Clamp(totalScaleDistance / 10f, -GizmoTransformEngine.MaxScaleAllExponent, GizmoTransformEngine.MaxScaleAllExponent);
        return MathF.Exp(exponent);
    }

    internal static bool ApplyScaleMove(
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
                    nextScale.X = GizmoTransformEngine.EvaluateAxisValue(originalScale.X, session.TotalScaleDistanceMoved.X, GizmoType.ScaleX, grid, gridSize);
                    break;
                case GizmoType.ScaleY:
                    nextScale.Y = GizmoTransformEngine.EvaluateAxisValue(originalScale.Y, session.TotalScaleDistanceMoved.Y, GizmoType.ScaleY, grid, gridSize);
                    break;
                case GizmoType.ScaleZ:
                    nextScale.Z = GizmoTransformEngine.EvaluateAxisValue(originalScale.Z, session.TotalScaleDistanceMoved.Z, GizmoType.ScaleZ, grid, gridSize);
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
            GizmoTransformEngine.CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

    internal static bool ApplyScaleBoxesMove(
        GizmoDragSession session,
        Matrix viewProjection,
        int deltaX,
        int deltaY,
        bool grid,
        Vector3 gridSize,
        bool gridSettingsChanged,
        float movementScale,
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
                            float newMax = GizmoTransformEngine.EvaluateAxisValue(originalMax.X, session.TotalBoxScaleDistanceMoved.X, GizmoType.X, grid, gridSize);
                            float newMin = GizmoTransformEngine.EvaluateAxisValue(originalMin.X, -session.TotalBoxScaleDistanceMoved.X, GizmoType.X, grid, gridSize);
                            if (MathF.Min(newMin, newMax) == curMin.X && MathF.Max(newMin, newMax) == curMax.X)
                                continue;
                            target.SetBoxAxisBounds(GizmoType.X, newMin, newMax);
                            break;
                        }
                    case GizmoType.ScaleY:
                        {
                            float newMax = GizmoTransformEngine.EvaluateAxisValue(originalMax.Y, session.TotalBoxScaleDistanceMoved.Y, GizmoType.Y, grid, gridSize);
                            float newMin = GizmoTransformEngine.EvaluateAxisValue(originalMin.Y, -session.TotalBoxScaleDistanceMoved.Y, GizmoType.Y, grid, gridSize);
                            if (MathF.Min(newMin, newMax) == curMin.Y && MathF.Max(newMin, newMax) == curMax.Y)
                                continue;
                            target.SetBoxAxisBounds(GizmoType.Y, newMin, newMax);
                            break;
                        }
                    case GizmoType.ScaleZ:
                        {
                            float newMax = GizmoTransformEngine.EvaluateAxisValue(originalMax.Z, session.TotalBoxScaleDistanceMoved.Z, GizmoType.Z, grid, gridSize);
                            float newMin = GizmoTransformEngine.EvaluateAxisValue(originalMin.Z, -session.TotalBoxScaleDistanceMoved.Z, GizmoType.Z, grid, gridSize);
                            if (MathF.Min(newMin, newMax) == curMin.Z && MathF.Max(newMin, newMax) == curMax.Z)
                                continue;
                            target.SetBoxAxisBounds(GizmoType.Z, newMin, newMax);
                            break;
                        }
                }
            }

            anyChanged = true;
            GizmoTransformEngine.CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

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
