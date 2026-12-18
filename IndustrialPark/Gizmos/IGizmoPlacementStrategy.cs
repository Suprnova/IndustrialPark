using SharpDX;
using System;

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
