using SharpDX;
using System;

namespace IndustrialPark.Rendering;

internal static class CameraBasisMath
{
    private const float MinLengthSquared = 1e-12f;

    public static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    public static Vector3 SanitizeFinite(Vector3 v) =>
        new(
            float.IsFinite(v.X) ? v.X : 0f,
            float.IsFinite(v.Y) ? v.Y : 0f,
            float.IsFinite(v.Z) ? v.Z : 0f);

    public static (Vector3 Forward, Vector3 Right, Vector3 Up) BuildOrthonormalBasis(Vector3 rawForward, Vector3 rawUp)
    {
        Vector3 forward = !IsFinite(rawForward) || rawForward.LengthSquared() < MinLengthSquared
            ? Vector3.ForwardRH
            : Vector3.Normalize(rawForward);

        Vector3 up = !IsFinite(rawUp) || rawUp.LengthSquared() < MinLengthSquared
            ? Vector3.Up
            : Vector3.Normalize(rawUp);

        Vector3 right = Vector3.Cross(forward, up);
        if (!IsFinite(right) || right.LengthSquared() < MinLengthSquared)
        {
            Vector3 fallbackUp = MathF.Abs(Vector3.Dot(forward, Vector3.Up)) < 0.999f
                ? Vector3.Up
                : Vector3.UnitZ;
            right = Vector3.Cross(forward, fallbackUp);
        }

        Vector3 normalizedRight = Vector3.Normalize(right);
        Vector3 normalizedUp = Vector3.Normalize(Vector3.Cross(normalizedRight, forward));
        return (forward, normalizedRight, normalizedUp);
    }

    public static (float Yaw, float Pitch, float Roll) ComputeEulerAngles(Vector3 forward, Vector3 up)
    {
        float pitch = MathUtil.RadiansToDegrees((float)Math.Asin(Math.Clamp(forward.Y, -1f, 1f)));
        if (!float.IsFinite(pitch))
            pitch = 0f;

        float yaw = 270f - MathUtil.RadiansToDegrees((float)Math.Atan2(forward.Z, forward.X));
        yaw %= 360f;
        if (!float.IsFinite(yaw))
            yaw = 0f;

        Matrix yawPitch = Matrix.RotationYawPitchRoll(
            MathUtil.DegreesToRadians(yaw),
            MathUtil.DegreesToRadians(pitch),
            0f);
        Vector3 expectedUp = Vector3.TransformCoordinate(Vector3.Up, yawPitch);
        float roll = MathUtil.RadiansToDegrees(
            (float)Math.Atan2(
                Vector3.Dot(forward, Vector3.Cross(up, expectedUp)),
                Vector3.Dot(expectedUp, up)));
        roll %= 360f;
        if (!float.IsFinite(roll))
            roll = 0f;

        return (yaw, pitch, roll);
    }
}
