using SharpDX;
using System;
using IndustrialPark.Rendering;

namespace IndustrialPark.Gizmos;

internal static class GizmoRotationTransformHelper
{
    private const float RotationChangeEpsilon = 1e-4f;

    internal static Vector3 ExtractEulerDegrees(Matrix rotation)
    {
        float pitch = (float)Math.Asin(Math.Clamp(-rotation.M32, -1f, 1f));
        float cosPitch = (float)Math.Cos(pitch);
        float yaw, roll;
        if (Math.Abs(cosPitch) > 0.0001f)
        {
            yaw = (float)Math.Atan2(rotation.M31, rotation.M33);
            roll = (float)Math.Atan2(rotation.M12, rotation.M22);
        }
        else
        {
            yaw = (float)Math.Atan2(-rotation.M13, rotation.M11);
            roll = 0f;
        }

        return new Vector3(
            MathUtil.RadiansToDegrees(yaw),
            MathUtil.RadiansToDegrees(pitch),
            MathUtil.RadiansToDegrees(roll));
    }

    internal static bool ApplyRotationLocalAxisMove(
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

            Vector3 eulerDeg = ExtractEulerDegrees(result);

            var nextEuler = new Vector3(
                grid ? GizmoTransformMath.SnapToIncrement(eulerDeg.X) : eulerDeg.X,
                grid ? GizmoTransformMath.SnapToIncrement(eulerDeg.Y) : eulerDeg.Y,
                grid ? GizmoTransformMath.SnapToIncrement(eulerDeg.Z) : eulerDeg.Z);

            Vector3 currentEuler = target.RotationEulerDegrees;
            if (MathF.Abs(nextEuler.X - currentEuler.X) <= RotationChangeEpsilon &&
                MathF.Abs(nextEuler.Y - currentEuler.Y) <= RotationChangeEpsilon &&
                MathF.Abs(nextEuler.Z - currentEuler.Z) <= RotationChangeEpsilon)
            {
                continue;
            }

            target.RotationEulerDegrees = nextEuler;
            anyChanged = true;
            GizmoTransformEngine.CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

    internal static bool ApplyRotationSingleAxisMove(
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
            Vector3 original = session.OriginalRotationEulers[target.Host];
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
            GizmoTransformEngine.CalculateTransformation(renderContext, target);
        }

        return anyChanged;
    }

    internal static bool ApplyRotationCameraMove(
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
            GizmoTransformEngine.CalculateTransformation(renderContext, cam);
        }

        return true;
    }
}
