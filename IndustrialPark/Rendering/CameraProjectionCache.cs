using SharpDX;
using System;

namespace IndustrialPark.Rendering;

internal sealed class CameraProjectionCache
{
    private static readonly float MinFovRadians = MathUtil.DegreesToRadians(1f);
    private static readonly float MaxFovRadians = MathUtil.DegreesToRadians(179f);

    private Matrix _cachedViewMatrix;
    private bool _viewMatrixDirty = true;
    private Matrix _cachedProjectionMatrix;
    private bool _projectionMatrixDirty = true;
    private Matrix _cachedBiggerFovProjectionMatrix;
    private bool _biggerFovProjectionMatrixDirty = true;
    private Matrix _cachedOverrideProjectionMatrix;
    private int _cachedOverrideProjectionFarPlaneBits;
    private bool _overrideProjectionMatrixDirty = true;
    private Matrix _cachedOverrideBiggerFovProjectionMatrix;
    private int _cachedOverrideBiggerFovProjectionFarPlaneBits;
    private bool _overrideBiggerFovProjectionMatrixDirty = true;
    private Matrix _cachedViewProjectionMatrix;
    private int _cachedViewProjectionFarPlaneBits;
    private bool _viewProjectionDirty = true;
    private BoundingFrustum _cachedFrustum;
    private int _cachedFrustumFarPlaneBits;
    private bool _frustumDirty = true;

    public int ViewMatrixComputeCount { get; private set; }
    public int ProjectionMatrixComputeCount { get; private set; }
    public int BiggerFovProjectionMatrixComputeCount { get; private set; }
    public int OverrideProjectionMatrixComputeCount { get; private set; }
    public int OverrideBiggerFovProjectionMatrixComputeCount { get; private set; }
    public int ViewProjectionComputeCount { get; private set; }
    public int FrustumComputeCount { get; private set; }

    public void InvalidateView()
    {
        _viewMatrixDirty = true;
        _viewProjectionDirty = true;
        _frustumDirty = true;
    }

    public void InvalidateProjection(bool includeOverrides)
    {
        _projectionMatrixDirty = true;
        _biggerFovProjectionMatrixDirty = true;
        if (includeOverrides)
        {
            _overrideProjectionMatrixDirty = true;
            _overrideBiggerFovProjectionMatrixDirty = true;
        }
        _viewProjectionDirty = true;
        _frustumDirty = true;
    }

    public Matrix GetViewMatrix(Vector3 position, Vector3 forward, Vector3 up)
    {
        if (_viewMatrixDirty)
        {
            _cachedViewMatrix = Matrix.LookAtRH(position, position + forward, up);
            _viewMatrixDirty = false;
            ViewMatrixComputeCount++;
        }

        return _cachedViewMatrix;
    }

    public Matrix GetProjectionMatrix(float fieldOfView, float aspectRatio, float nearPlane, float farPlane)
    {
        if (_projectionMatrixDirty)
        {
            _cachedProjectionMatrix = CreatePerspectiveProjection(fieldOfView, aspectRatio, nearPlane, farPlane);
            _projectionMatrixDirty = false;
            ProjectionMatrixComputeCount++;
        }

        return _cachedProjectionMatrix;
    }

    public Matrix GetBiggerFovProjectionMatrix(float fieldOfView, float aspectRatio, float nearPlane, float farPlane)
    {
        if (_biggerFovProjectionMatrixDirty)
        {
            _cachedBiggerFovProjectionMatrix = CreatePerspectiveProjection(GetBiggerFovRadians(fieldOfView), aspectRatio, nearPlane, farPlane);
            _biggerFovProjectionMatrixDirty = false;
            BiggerFovProjectionMatrixComputeCount++;
        }

        return _cachedBiggerFovProjectionMatrix;
    }

    public Matrix GetProjectionMatrix(
        float fieldOfView,
        float aspectRatio,
        float nearPlane,
        float defaultFarPlane,
        float farPlane)
    {
        int farPlaneBits = BitConverter.SingleToInt32Bits(farPlane);
        if (farPlaneBits == BitConverter.SingleToInt32Bits(defaultFarPlane))
            return GetProjectionMatrix(fieldOfView, aspectRatio, nearPlane, defaultFarPlane);

        if (_overrideProjectionMatrixDirty || _cachedOverrideProjectionFarPlaneBits != farPlaneBits)
        {
            _cachedOverrideProjectionMatrix = CreatePerspectiveProjection(fieldOfView, aspectRatio, nearPlane, farPlane);
            _cachedOverrideProjectionFarPlaneBits = farPlaneBits;
            _overrideProjectionMatrixDirty = false;
            OverrideProjectionMatrixComputeCount++;
        }

        return _cachedOverrideProjectionMatrix;
    }

    public Matrix GetBiggerFovProjectionMatrix(
        float fieldOfView,
        float aspectRatio,
        float nearPlane,
        float defaultFarPlane,
        float farPlane)
    {
        int farPlaneBits = BitConverter.SingleToInt32Bits(farPlane);
        if (farPlaneBits == BitConverter.SingleToInt32Bits(defaultFarPlane))
            return GetBiggerFovProjectionMatrix(fieldOfView, aspectRatio, nearPlane, defaultFarPlane);

        if (_overrideBiggerFovProjectionMatrixDirty || _cachedOverrideBiggerFovProjectionFarPlaneBits != farPlaneBits)
        {
            _cachedOverrideBiggerFovProjectionMatrix = CreatePerspectiveProjection(GetBiggerFovRadians(fieldOfView), aspectRatio, nearPlane, farPlane);
            _cachedOverrideBiggerFovProjectionFarPlaneBits = farPlaneBits;
            _overrideBiggerFovProjectionMatrixDirty = false;
            OverrideBiggerFovProjectionMatrixComputeCount++;
        }

        return _cachedOverrideBiggerFovProjectionMatrix;
    }

    public Matrix GetViewProjectionMatrix(
        Vector3 position,
        Vector3 forward,
        Vector3 up,
        float fieldOfView,
        float aspectRatio,
        float nearPlane,
        float defaultFarPlane,
        float farPlane)
    {
        int farPlaneBits = BitConverter.SingleToInt32Bits(farPlane);
        if (_viewProjectionDirty || _cachedViewProjectionFarPlaneBits != farPlaneBits)
        {
            _cachedViewProjectionMatrix =
                GetViewMatrix(position, forward, up) *
                GetProjectionMatrix(fieldOfView, aspectRatio, nearPlane, defaultFarPlane, farPlane);
            _cachedViewProjectionFarPlaneBits = farPlaneBits;
            _viewProjectionDirty = false;
            ViewProjectionComputeCount++;
        }

        return _cachedViewProjectionMatrix;
    }

    public BoundingFrustum GetFrustum(
        Vector3 position,
        Vector3 forward,
        Vector3 up,
        float fieldOfView,
        float aspectRatio,
        float nearPlane,
        float defaultFarPlane,
        float farPlane)
    {
        int farPlaneBits = BitConverter.SingleToInt32Bits(farPlane);
        if (_frustumDirty || _cachedFrustumFarPlaneBits != farPlaneBits)
        {
            _cachedFrustum = new BoundingFrustum(
                GetViewMatrix(position, forward, up) *
                GetBiggerFovProjectionMatrix(fieldOfView, aspectRatio, nearPlane, defaultFarPlane, farPlane));
            _cachedFrustumFarPlaneBits = farPlaneBits;
            _frustumDirty = false;
            FrustumComputeCount++;
        }

        return _cachedFrustum;
    }

    private static float GetBiggerFovRadians(float fieldOfView) =>
        float.IsFinite(fieldOfView) && fieldOfView > 0f
            ? MathF.Min(1.3f * fieldOfView, MaxFovRadians)
            : MathUtil.DegreesToRadians(SharpCamera.DEFAULT_FOV);

    private static Matrix CreatePerspectiveProjection(float fovRadians, float aspectRatio, float nearPlane, float farPlane)
    {
        float safeFov = float.IsFinite(fovRadians) && fovRadians > 0f
            ? Math.Clamp(fovRadians, MinFovRadians, MaxFovRadians)
            : MathUtil.DegreesToRadians(SharpCamera.DEFAULT_FOV);
        float safeAspect = float.IsFinite(aspectRatio) && aspectRatio > 0f
            ? aspectRatio
            : 1f;
        float safeNear = float.IsFinite(nearPlane) && nearPlane > 0f
            ? nearPlane
            : SharpCamera.DEFAULT_NEAR_PLANE;
        float safeFar = float.IsFinite(farPlane) && farPlane > safeNear
            ? farPlane
            : MathF.Max(SharpCamera.DEFAULT_FAR_PLANE, safeNear + 1f);

        return Matrix.PerspectiveFovRH(safeFov, safeAspect, safeNear, safeFar);
    }
}
