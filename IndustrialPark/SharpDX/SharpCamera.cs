using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark;

public class SharpCamera
{
    public const float DEFAULT_FOV = 60f;
    public const float DEFAULT_FAR_PLANE = 10000f;
    public const float MIN_FAR_PLANE = 1f;
    public const float MAX_FAR_PLANE = 1000000f;
    public const float DEFAULT_NEAR_PLANE = 0.1f;

    public static float ClampFarPlane(float distance)
    {
        if (!float.IsFinite(distance))
            return DEFAULT_FAR_PLANE;

        return Math.Clamp(distance, MIN_FAR_PLANE, MAX_FAR_PLANE);
    }

    public static float ResolveEffectiveFarPlane(float cameraFarPlane, SceneFogState? activeFog, bool fogHidden)
    {
        float clampedCameraFarPlane = ClampFarPlane(cameraFarPlane);
        if (fogHidden || !activeFog.HasValue || !float.IsFinite(activeFog.Value.EndDistance))
            return clampedCameraFarPlane;

        return MathF.Min(clampedCameraFarPlane, ClampFarPlane(activeFog.Value.EndDistance));
    }

    public const float MAX_PITCH = 89.99f;

    private Vector3 _position = Vector3.Zero;
    private Vector3 _forward = Vector3.ForwardRH;
    private Vector3 _up = Vector3.Up;

    public Vector3 Position
    {
        get => _position;
        private set
        {
            if (_position != value)
            {
                _position = value;
                _viewMatrixDirty = true;
                _viewProjectionDirty = true;
                _frustumDirty = true;
            }
        }
    }

    public Vector3 Forward
    {
        get => _forward;
        private set
        {
            if (_forward != value)
            {
                _forward = value;
                _viewMatrixDirty = true;
                _viewProjectionDirty = true;
                _frustumDirty = true;
            }
        }
    }

    public Vector3 Right { get; private set; } = Vector3.Right;

    public Vector3 Up
    {
        get => _up;
        private set
        {
            if (_up != value)
            {
                _up = value;
                _viewMatrixDirty = true;
                _viewProjectionDirty = true;
                _frustumDirty = true;
            }
        }
    }

    private bool _rotationDirty = false;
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

    internal int ViewMatrixComputeCount { get; private set; }
    internal int ProjectionMatrixComputeCount { get; private set; }
    internal int BiggerFovProjectionMatrixComputeCount { get; private set; }
    internal int OverrideProjectionMatrixComputeCount { get; private set; }
    internal int OverrideBiggerFovProjectionMatrixComputeCount { get; private set; }
    internal int ViewProjectionComputeCount { get; private set; }
    internal int FrustumComputeCount { get; private set; }
    private static readonly float MinFovRadians = MathUtil.DegreesToRadians(1f);
    private static readonly float MaxFovRadians = MathUtil.DegreesToRadians(179f);

    private float _yaw = 0;
    public float Yaw
    {
        get => _yaw;
        set
        {
            if (!float.IsFinite(value) || _yaw == value)
                return;
            _yaw = value;
            _rotationDirty = true;
            Update();
            RaiseCameraChangedEvent();
        }
    }
    private float _pitch = 0;
    public float Pitch
    {
        get => _pitch;
        set
        {
            if (!float.IsFinite(value))
                return;
            float clamped = MathUtil.Clamp(value, -MAX_PITCH, MAX_PITCH);
            if (_pitch == clamped)
                return;
            _pitch = clamped;
            _rotationDirty = true;
            Update();
            RaiseCameraChangedEvent();
        }
    }
    private float _roll = 0;
    public float Roll
    {
        get => _roll;
        set
        {
            if (!float.IsFinite(value) || _roll == value)
                return;
            _roll = value;
            _rotationDirty = true;
            Update();
            RaiseCameraChangedEvent();
        }
    }

    public float Speed
    {
        get;
        set
        {
            if (!float.IsFinite(value))
                return;
            float clamped = Math.Max(0.0001f, value);
            if (field == clamped)
                return;
            field = clamped;
            RaiseCameraChangedEvent();
        }
    } = DEFAULT_SPEED;
    public float SpeedRot
    {
        get;
        set
        {
            if (!float.IsFinite(value))
                return;
            float clamped = Math.Max(0.0001f, value);
            if (field == clamped)
                return;
            field = clamped;
            RaiseCameraChangedEvent();
        }
    } = DEFAULT_SPEED_ROT;

    public const float DEFAULT_SPEED = 30f;
    public const float DEFAULT_SPEED_ROT = 30f;
    public const float DEFAULT_SPEED_INCREMENT = 1f;
    public const float DEFAULT_SPEED_ROT_INCREMENT = 1f;
    public const float DEFAULT_MOUSE_SPEED_MULT = 1f / 6f;

    private float _fieldOfView;
    public float FieldOfView
    {
        get => _fieldOfView;
        set
        {
            if (BitConverter.SingleToInt32Bits(_fieldOfView) == BitConverter.SingleToInt32Bits(value))
                return;
            _fieldOfView = value;
            _projectionMatrixDirty = true;
            _biggerFovProjectionMatrixDirty = true;
            _overrideProjectionMatrixDirty = true;
            _overrideBiggerFovProjectionMatrixDirty = true;
            _viewProjectionDirty = true;
            _frustumDirty = true;
        }
    }

    private float _aspectRatio;
    public float AspectRatio
    {
        get => _aspectRatio;
        set
        {
            if (BitConverter.SingleToInt32Bits(_aspectRatio) == BitConverter.SingleToInt32Bits(value))
                return;
            _aspectRatio = value;
            _projectionMatrixDirty = true;
            _biggerFovProjectionMatrixDirty = true;
            _overrideProjectionMatrixDirty = true;
            _overrideBiggerFovProjectionMatrixDirty = true;
            _viewProjectionDirty = true;
            _frustumDirty = true;
        }
    }

    private float _nearPlane;
    public float NearPlane
    {
        get => _nearPlane;
        set
        {
            if (BitConverter.SingleToInt32Bits(_nearPlane) == BitConverter.SingleToInt32Bits(value))
                return;
            _nearPlane = value;
            _projectionMatrixDirty = true;
            _biggerFovProjectionMatrixDirty = true;
            _overrideProjectionMatrixDirty = true;
            _overrideBiggerFovProjectionMatrixDirty = true;
            _viewProjectionDirty = true;
            _frustumDirty = true;
        }
    }

    private float _farPlane;
    public float FarPlane
    {
        get => _farPlane;
        set
        {
            if (BitConverter.SingleToInt32Bits(_farPlane) == BitConverter.SingleToInt32Bits(value))
                return;
            _farPlane = value;
            _projectionMatrixDirty = true;
            _biggerFovProjectionMatrixDirty = true;
            _viewProjectionDirty = true;
            _frustumDirty = true;
        }
    }

    public event CameraChangedDelegate CameraChangedEvent;
    public delegate void CameraChangedDelegate(SharpCamera camera);
    public void RaiseCameraChangedEvent()
    {
        CameraChangedEvent?.Invoke(this);
    }

    internal void AddPositionForward(float factor)
    {
        Vector3 next = Position + Forward * Speed * factor / 60f;
        if (next == Position)
            return;
        Position = next;
        RaiseCameraChangedEvent();
    }

    internal void AddPositionSideways(float factor)
    {
        Vector3 next = Position - Right * Speed * factor / 60f;
        if (next == Position)
            return;
        Position = next;
        RaiseCameraChangedEvent();
    }

    internal void AddPositionUp(float factor)
    {
        Vector3 next = Position + Up * Speed * factor / 60f;
        if (next == Position)
            return;
        Position = next;
        RaiseCameraChangedEvent();
    }

    internal void AddYaw(float factor)
    {
        float next = _yaw - SpeedRot * factor / 60f;
        if (next == _yaw)
            return;
        _yaw = next;
        _rotationDirty = true;
        RaiseCameraChangedEvent();
    }

    internal void AddPitch(float factor)
    {
        float next = MathUtil.Clamp(_pitch - SpeedRot * factor / 60f, -MAX_PITCH, MAX_PITCH);
        if (next == _pitch)
            return;
        _pitch = next;
        _rotationDirty = true;
        RaiseCameraChangedEvent();
    }

    internal void AddRoll(float factor)
    {
        float next = _roll - SpeedRot * factor / 60f;
        if (next == _roll)
            return;
        _roll = next;
        _rotationDirty = true;
        RaiseCameraChangedEvent();
    }

    internal void ResetRoll()
    {
        if (_roll == 0f)
            return;
        _roll = 0f;
        _rotationDirty = true;
        RaiseCameraChangedEvent();
    }

    internal void IncreaseCameraSpeed(float v)
    {
        Speed += v;
    }

    internal void IncreaseCameraRotationSpeed(float v)
    {
        SpeedRot += v;
    }

    public void Update()
    {
        if (!_rotationDirty)
            return;

        _pitch %= 360;
        _yaw %= 360;
        _roll %= 360;

        Matrix rotation = Matrix.RotationYawPitchRoll(
            MathUtil.DegreesToRadians(Yaw),
            MathUtil.DegreesToRadians(Pitch),
            MathUtil.DegreesToRadians(Roll));

        Forward = Vector3.Normalize(Vector3.TransformCoordinate(Vector3.ForwardRH, rotation));
        Right = Vector3.Normalize(Vector3.TransformCoordinate(Vector3.Right, rotation));
        Up = Vector3.Normalize(Vector3.TransformCoordinate(Vector3.Up, rotation));
        _rotationDirty = false;
    }

    internal void Reset()
    {
        Position = Vector3.Zero;
        Forward = Vector3.ForwardRH;
        Right = Vector3.Right;
        Up = Vector3.Up;
        _yaw = 0;
        _pitch = 0;
        _roll = 0;
        _rotationDirty = false;

        FieldOfView = MathUtil.Pi / 3f;
        NearPlane = DEFAULT_NEAR_PLANE;
        FarPlane = DEFAULT_FAR_PLANE;

        RaiseCameraChangedEvent();
    }

    public void SetPosition(Vector3 Position)
    {
        if (this.Position == Position)
            return;
        this.Position = Position;
        RaiseCameraChangedEvent();
    }

    public Matrix ViewMatrix
    {
        get
        {
            if (_viewMatrixDirty)
            {
                _cachedViewMatrix = Matrix.LookAtRH(_position, _position + _forward, _up);
                _viewMatrixDirty = false;
                ViewMatrixComputeCount++;
            }
            return _cachedViewMatrix;
        }
    }

    private float GetBiggerFovRadians() =>
        float.IsFinite(_fieldOfView) && _fieldOfView > 0f
            ? MathF.Min(1.3f * _fieldOfView, MaxFovRadians)
            : MathUtil.DegreesToRadians(DEFAULT_FOV);

    private Matrix CreatePerspectiveProjection(float fovRadians, float farPlane)
    {
        float safeFov = float.IsFinite(fovRadians) && fovRadians > 0f
            ? Math.Clamp(fovRadians, MinFovRadians, MaxFovRadians)
            : MathUtil.DegreesToRadians(DEFAULT_FOV);
        float safeAspect = float.IsFinite(_aspectRatio) && _aspectRatio > 0f
            ? _aspectRatio
            : 1f;
        float safeNear = float.IsFinite(_nearPlane) && _nearPlane > 0f
            ? _nearPlane
            : DEFAULT_NEAR_PLANE;
        float safeFar = float.IsFinite(farPlane) && farPlane > safeNear
            ? farPlane
            : MathF.Max(DEFAULT_FAR_PLANE, safeNear + 1f);

        return Matrix.PerspectiveFovRH(safeFov, safeAspect, safeNear, safeFar);
    }

    public Matrix GetProjectionMatrix(float farPlane)
    {
        int farPlaneBits = BitConverter.SingleToInt32Bits(farPlane);
        if (farPlaneBits == BitConverter.SingleToInt32Bits(_farPlane))
            return ProjectionMatrix;

        if (_overrideProjectionMatrixDirty || _cachedOverrideProjectionFarPlaneBits != farPlaneBits)
        {
            _cachedOverrideProjectionMatrix = CreatePerspectiveProjection(_fieldOfView, farPlane);
            _cachedOverrideProjectionFarPlaneBits = farPlaneBits;
            _overrideProjectionMatrixDirty = false;
            OverrideProjectionMatrixComputeCount++;
        }

        return _cachedOverrideProjectionMatrix;
    }

    public Matrix GetBiggerFovProjectionMatrix(float farPlane)
    {
        int farPlaneBits = BitConverter.SingleToInt32Bits(farPlane);
        if (farPlaneBits == BitConverter.SingleToInt32Bits(_farPlane))
            return BiggerFovProjectionMatrix;

        if (_overrideBiggerFovProjectionMatrixDirty || _cachedOverrideBiggerFovProjectionFarPlaneBits != farPlaneBits)
        {
            _cachedOverrideBiggerFovProjectionMatrix = CreatePerspectiveProjection(GetBiggerFovRadians(), farPlane);
            _cachedOverrideBiggerFovProjectionFarPlaneBits = farPlaneBits;
            _overrideBiggerFovProjectionMatrixDirty = false;
            OverrideBiggerFovProjectionMatrixComputeCount++;
        }

        return _cachedOverrideBiggerFovProjectionMatrix;
    }

    public Matrix ProjectionMatrix
    {
        get
        {
            if (_projectionMatrixDirty)
            {
                _cachedProjectionMatrix = CreatePerspectiveProjection(_fieldOfView, _farPlane);
                _projectionMatrixDirty = false;
                ProjectionMatrixComputeCount++;
            }
            return _cachedProjectionMatrix;
        }
    }

    public Matrix BiggerFovProjectionMatrix
    {
        get
        {
            if (_biggerFovProjectionMatrixDirty)
            {
                _cachedBiggerFovProjectionMatrix = CreatePerspectiveProjection(GetBiggerFovRadians(), _farPlane);
                _biggerFovProjectionMatrixDirty = false;
                BiggerFovProjectionMatrixComputeCount++;
            }
            return _cachedBiggerFovProjectionMatrix;
        }
    }

    public Matrix GetViewProjectionMatrix(float farPlane)
    {
        int farPlaneBits = BitConverter.SingleToInt32Bits(farPlane);
        if (_viewProjectionDirty || _cachedViewProjectionFarPlaneBits != farPlaneBits)
        {
            _cachedViewProjectionMatrix = ViewMatrix * GetProjectionMatrix(farPlane);
            _cachedViewProjectionFarPlaneBits = farPlaneBits;
            _viewProjectionDirty = false;
            ViewProjectionComputeCount++;
        }

        return _cachedViewProjectionMatrix;
    }

    public BoundingFrustum GetFrustum(float farPlane)
    {
        int farPlaneBits = BitConverter.SingleToInt32Bits(farPlane);
        if (_frustumDirty || _cachedFrustumFarPlaneBits != farPlaneBits)
        {
            _cachedFrustum = new BoundingFrustum(ViewMatrix * GetBiggerFovProjectionMatrix(farPlane));
            _cachedFrustumFarPlaneBits = farPlaneBits;
            _frustumDirty = false;
            FrustumComputeCount++;
        }

        return _cachedFrustum;
    }

    public void GetViewProjectionAndFrustum(float farPlane, out Matrix viewProjection, out BoundingFrustum frustum)
    {
        viewProjection = GetViewProjectionMatrix(farPlane);
        frustum = GetFrustum(farPlane);
    }

    public override string ToString() => string.Format("Position: [{0:0.0000}, {1:0.0000}, {2:0.0000}] Rotation: [{3:0.0000}, {4:0.0000}, {5:0.0000}]",
            Position.X, Position.Y, Position.Z, Yaw, Pitch, Roll);

    private static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    internal static Vector3 SanitizeFinite(Vector3 v) =>
        new(
            float.IsFinite(v.X) ? v.X : 0f,
            float.IsFinite(v.Y) ? v.Y : 0f,
            float.IsFinite(v.Z) ? v.Z : 0f);

    private void SetCameraRotationFromVectors()
    {
        _pitch = MathUtil.RadiansToDegrees((float)Math.Asin(Math.Clamp(Forward.Y, -1f, 1f)));
        if (!float.IsFinite(_pitch))
            _pitch = 0f;

        _yaw = 270f - MathUtil.RadiansToDegrees((float)Math.Atan2(Forward.Z, Forward.X));
        _yaw %= 360f;
        if (!float.IsFinite(_yaw))
            _yaw = 0f;

        Matrix yawPitch = Matrix.RotationYawPitchRoll(
            MathUtil.DegreesToRadians(_yaw),
            MathUtil.DegreesToRadians(_pitch),
            0f);
        Vector3 expectedUp = Vector3.TransformCoordinate(Vector3.Up, yawPitch);
        _roll = MathUtil.RadiansToDegrees(
            (float)Math.Atan2(
                Vector3.Dot(Forward, Vector3.Cross(Up, expectedUp)),
                Vector3.Dot(expectedUp, Up)));
        _roll %= 360f;
        if (!float.IsFinite(_roll))
            _roll = 0f;
    }

    public void SetCameraBasis(Vector3 position, Vector3 rawForward, Vector3 rawUp)
    {
        const float minLengthSquared = 1e-12f;

        Position = SanitizeFinite(position);

        Vector3 forward = !IsFinite(rawForward) || rawForward.LengthSquared() < minLengthSquared
            ? Vector3.ForwardRH
            : Vector3.Normalize(rawForward);

        Vector3 up = !IsFinite(rawUp) || rawUp.LengthSquared() < minLengthSquared
            ? Vector3.Up
            : Vector3.Normalize(rawUp);

        Vector3 right = Vector3.Cross(forward, up);
        if (!IsFinite(right) || right.LengthSquared() < minLengthSquared)
        {
            Vector3 fallbackUp = MathF.Abs(Vector3.Dot(forward, Vector3.Up)) < 0.999f
                ? Vector3.Up
                : Vector3.UnitZ;
            right = Vector3.Cross(forward, fallbackUp);
        }

        Forward = forward;
        Right = Vector3.Normalize(right);
        Up = Vector3.Normalize(Vector3.Cross(Right, Forward));
        SetCameraRotationFromVectors();
        _rotationDirty = false;
        RaiseCameraChangedEvent();
    }

    public void FrameBoundingBox(BoundingBox box)
    {
        Vector3 center = SanitizeFinite(box.Center);
        float radius = 0.5f * box.Size.Length();
        float distance = float.IsFinite(radius) ? 10f + radius : 10f;
        SetPosition(center - distance * Forward);
    }

    public void SetPositionCamera(AssetCAM cam) =>
        ViewportCameraFramer.Default.SetPositionCamera(this, cam);

    public void SetPositionFlyEntry(FlyFrame cam) =>
        ViewportCameraFramer.Default.SetPositionFlyEntry(this, cam);

    public void ShowAssetOnViewport(IClickableAsset asset) =>
        ViewportCameraFramer.Default.ShowAssetOnViewport(this, asset);

    public void ShowAssetOnViewport(IPositionableAsset asset, AssetRenderer assetRenderer = null) =>
        ViewportCameraFramer.Default.ShowAssetOnViewport(this, asset, assetRenderer);

    public void ShowAssetOnViewport(IndustrialPark.Archives.AssetHost host, AssetRenderer assetRenderer = null) =>
        ViewportCameraFramer.Default.ShowAssetOnViewport(this, host, assetRenderer);
}