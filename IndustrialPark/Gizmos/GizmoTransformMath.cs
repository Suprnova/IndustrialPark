using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

public static class GizmoTransformMath
{
    public static float ProjectScreenDeltaOntoAxis(
        Vector3 origin,
        Vector3 worldAxis,
        Matrix viewProjection,
        int deltaX,
        int deltaY)
    {
        Vector3 direction1 = Vector3.TransformCoordinate(origin, viewProjection);
        Vector3 direction2 = Vector3.TransformCoordinate(origin + worldAxis, viewProjection);
        Vector3 direction = direction2 - direction1;
        direction.Z = 0f;
        direction.Normalize();
        return deltaX * direction.X - deltaY * direction.Y;
    }

    public static Vector3 AccumulateAxisDistance(Vector3 totalDistanceMoved, GizmoType gizmoType, float delta)
    {
        switch (gizmoType)
        {
            case GizmoType.X:
            case GizmoType.MinX:
            case GizmoType.ScaleX:
            case GizmoType.Yaw:
                totalDistanceMoved.X += delta;
                break;
            case GizmoType.Y:
            case GizmoType.MinY:
            case GizmoType.ScaleY:
            case GizmoType.Pitch:
                totalDistanceMoved.Y += delta;
                break;
            case GizmoType.Z:
            case GizmoType.MinZ:
            case GizmoType.ScaleZ:
            case GizmoType.Roll:
                totalDistanceMoved.Z += delta;
                break;
            case GizmoType.ScaleAll:
                totalDistanceMoved += delta;
                break;
        }

        return totalDistanceMoved;
    }

    public static float GetAxisComponent(Vector3 totalDistanceMoved, GizmoType gizmoType) => gizmoType switch
    {
        GizmoType.X or GizmoType.MinX or GizmoType.ScaleX or GizmoType.Yaw or GizmoType.ScaleAll => totalDistanceMoved.X,
        GizmoType.Y or GizmoType.MinY or GizmoType.ScaleY or GizmoType.Pitch => totalDistanceMoved.Y,
        _ => totalDistanceMoved.Z
    };

    /// <summary>
    /// Rounds a value to the nearest specified increment.
    /// Useful for snapping an arbitrary rotation value.
    /// </summary>
    public static float SnapToIncrement(float value, float increment = 15.0f) =>
        (float)Math.Round(value / increment) * increment;

    public static float SnapToGrid(float value, GizmoType gizmo, Vector3 grid) => gizmo switch
    {
        GizmoType.X or GizmoType.MinX or GizmoType.ScaleX => RoundToNearest(value, grid.X),
        GizmoType.Y or GizmoType.MinY or GizmoType.ScaleY => RoundToNearest(value, grid.Y),
        GizmoType.Z or GizmoType.MinZ or GizmoType.ScaleZ => RoundToNearest(value, grid.Z),
        _ => 0f
    };

    public static float RoundToNearest(float n, float x) =>
        (float)Math.Round(n / x) * x;
}
