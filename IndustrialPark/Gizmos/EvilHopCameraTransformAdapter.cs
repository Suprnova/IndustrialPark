using EvilHop.Assets;
using IndustrialPark.Archives;
using SharpDX;
using System;

namespace IndustrialPark.Gizmos;

internal sealed class EvilHopCameraTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly CameraAsset camera;

    public EvilHopCameraTransformAdapter(AssetHost host, CameraAsset camera)
        : base(host)
    {
        this.camera = camera ?? throw new ArgumentNullException(nameof(camera));
    }

    public override bool IsCamera => true;

    public override Vector3 Position
    {
        get => ToSharp(camera.Position);
        set => camera.Position = ToNumerics(value);
    }

    public override Matrix GetRotationMatrix() =>
        CameraOrientationMath.GetRotationMatrix(ToSharp(camera.Forward), ToSharp(camera.Up));

    public override (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation() =>
        (ToSharp(camera.Forward), ToSharp(camera.Up), ToSharp(camera.Left));

    public override void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees)
    {
        if (!CameraOrientationMath.TryApplyRotation(forward, up, axis, angleDegrees, out var newForward, out var newUp, out var newLeft))
            return;

        camera.Forward = ToNumerics(newForward);
        camera.Up = ToNumerics(newUp);
        camera.Left = ToNumerics(newLeft);
    }
}
