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
                _projectionCache.InvalidateView();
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
                _projectionCache.InvalidateView();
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
                _projectionCache.InvalidateView();
            }
        }
    }

    private bool _rotationDirty = false;
    private readonly CameraProjectionCache _projectionCache = new();

    internal int ViewMatrixComputeCount => _projectionCache.ViewMatrixComputeCount;
    internal int ProjectionMatrixComputeCount => _projectionCache.ProjectionMatrixComputeCount;
    internal int BiggerFovProjectionMatrixComputeCount => _projectionCache.BiggerFovProjectionMatrixComputeCount;
    internal int OverrideProjectionMatrixComputeCount => _projectionCache.OverrideProjectionMatrixComputeCount;
    internal int OverrideBiggerFovProjectionMatrixComputeCount => _projectionCache.OverrideBiggerFovProjectionMatrixComputeCount;
    internal int ViewProjectionComputeCount => _projectionCache.ViewProjectionComputeCount;
    internal int FrustumComputeCount => _projectionCache.FrustumComputeCount;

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
            _projectionCache.InvalidateProjection(includeOverrides: true);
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
            _projectionCache.InvalidateProjection(includeOverrides: true);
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
            _projectionCache.InvalidateProjection(includeOverrides: true);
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
            _projectionCache.InvalidateProjection(includeOverrides: false);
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

    public Matrix ViewMatrix =>
        _projectionCache.GetViewMatrix(_position, _forward, _up);

    public Matrix GetProjectionMatrix(float farPlane) =>
        _projectionCache.GetProjectionMatrix(_fieldOfView, _aspectRatio, _nearPlane, _farPlane, farPlane);

    public Matrix GetBiggerFovProjectionMatrix(float farPlane) =>
        _projectionCache.GetBiggerFovProjectionMatrix(_fieldOfView, _aspectRatio, _nearPlane, _farPlane, farPlane);

    public Matrix ProjectionMatrix =>
        _projectionCache.GetProjectionMatrix(_fieldOfView, _aspectRatio, _nearPlane, _farPlane);

    public Matrix BiggerFovProjectionMatrix =>
        _projectionCache.GetBiggerFovProjectionMatrix(_fieldOfView, _aspectRatio, _nearPlane, _farPlane);

    public Matrix GetViewProjectionMatrix(float farPlane) =>
        _projectionCache.GetViewProjectionMatrix(_position, _forward, _up, _fieldOfView, _aspectRatio, _nearPlane, _farPlane, farPlane);

    public BoundingFrustum GetFrustum(float farPlane) =>
        _projectionCache.GetFrustum(_position, _forward, _up, _fieldOfView, _aspectRatio, _nearPlane, _farPlane, farPlane);

    public void GetViewProjectionAndFrustum(float farPlane, out Matrix viewProjection, out BoundingFrustum frustum)
    {
        viewProjection = GetViewProjectionMatrix(farPlane);
        frustum = GetFrustum(farPlane);
    }

    public override string ToString() => string.Format("Position: [{0:0.0000}, {1:0.0000}, {2:0.0000}] Rotation: [{3:0.0000}, {4:0.0000}, {5:0.0000}]",
            Position.X, Position.Y, Position.Z, Yaw, Pitch, Roll);

    internal static Vector3 SanitizeFinite(Vector3 v) =>
        CameraBasisMath.SanitizeFinite(v);

    public void SetCameraBasis(Vector3 position, Vector3 rawForward, Vector3 rawUp)
    {
        Position = CameraBasisMath.SanitizeFinite(position);

        var (forward, right, up) = CameraBasisMath.BuildOrthonormalBasis(rawForward, rawUp);
        Forward = forward;
        Right = right;
        Up = up;

        (_yaw, _pitch, _roll) = CameraBasisMath.ComputeEulerAngles(Forward, Up);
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