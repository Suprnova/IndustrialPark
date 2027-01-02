using IndustrialPark.Archives;
using SharpDX;
using System;
using IndustrialPark.Rendering;

namespace IndustrialPark.Gizmos;

internal static class CameraOrientationMath
{
    private const float VectorLengthSquaredEpsilon = 1e-12f;

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool TryNormalize(Vector3 value, out Vector3 normalized)
    {
        if (!IsFinite(value))
        {
            normalized = default;
            return false;
        }

        float lengthSquared = value.LengthSquared();
        if (!float.IsFinite(lengthSquared) || lengthSquared <= VectorLengthSquaredEpsilon)
        {
            normalized = default;
            return false;
        }

        normalized = value / MathF.Sqrt(lengthSquared);
        return IsFinite(normalized);
    }

    internal static bool TryCreateBasis(
        Vector3 forward,
        Vector3 up,
        out Vector3 normalizedForward,
        out Vector3 normalizedUp,
        out Vector3 normalizedLeft)
    {
        if (!TryNormalize(forward, out normalizedForward) ||
            !TryNormalize(up, out normalizedUp))
        {
            normalizedForward = default;
            normalizedUp = default;
            normalizedLeft = default;
            return false;
        }

        Vector3 cross = Vector3.Cross(normalizedUp, normalizedForward);
        if (!TryNormalize(cross, out normalizedLeft))
        {
            normalizedForward = default;
            normalizedUp = default;
            normalizedLeft = default;
            return false;
        }

        return true;
    }

    internal static Matrix GetRotationMatrix(Vector3 forward, Vector3 up)
    {
        if (!TryCreateBasis(forward, up, out var normalizedForward, out var normalizedUp, out var normalizedLeft))
            return Matrix.Identity;

        return new Matrix(
            normalizedLeft.X, normalizedLeft.Y, normalizedLeft.Z, 0f,
            normalizedUp.X, normalizedUp.Y, normalizedUp.Z, 0f,
            normalizedForward.X, normalizedForward.Y, normalizedForward.Z, 0f,
            0f, 0f, 0f, 1f);
    }

    internal static bool TryApplyRotation(
        Vector3 forward,
        Vector3 up,
        Vector3 axis,
        float angleDegrees,
        out Vector3 newForward,
        out Vector3 newUp,
        out Vector3 newLeft)
    {
        if (!float.IsFinite(angleDegrees) ||
            !IsFinite(forward) ||
            !IsFinite(up) ||
            !TryNormalize(axis, out var normalizedAxis))
        {
            newForward = default;
            newUp = default;
            newLeft = default;
            return false;
        }

        float angleRadians = MathUtil.DegreesToRadians(angleDegrees);
        if (!float.IsFinite(angleRadians))
        {
            newForward = default;
            newUp = default;
            newLeft = default;
            return false;
        }

        Matrix rotation = Matrix.RotationAxis(normalizedAxis, angleRadians);
        Vector3 rotatedForward = Vector3.TransformNormal(forward, rotation);
        Vector3 rotatedUp = Vector3.TransformNormal(up, rotation);

        return TryCreateBasis(rotatedForward, rotatedUp, out newForward, out newUp, out newLeft);
    }
}

public readonly record struct TransformMovabilityCacheKey(
    bool CanMove,
    bool UsesAttachmentKey,
    bool Positional,
    bool PlayFromEntity,
    uint AttachId,
    uint LinkedMarkerId = 0);

public interface IAssetTransformAdapter
{
    AssetHost Host { get; }
    uint AssetID { get; }

    bool IsPositionable { get; }
    bool CanMove { get; }
    bool CanRotate { get; }
    bool CanScale { get; }
    bool HasBoxBounds { get; }
    bool IsCamera { get; }
    bool IsUiAsset { get; }
    bool IsMarker { get; }
    bool SyncTriggerMinimumWithPosition { get; }

    uint LinkedMarkerAssetId => 0;
    bool TryGetLinkedMarkerHost(out AssetHost markerHost)
    {
        markerHost = null;
        return false;
    }

    TransformMovabilityCacheKey GetMovabilityCacheKey() => new(CanMove, false, false, false, 0);
    void RefreshAttachmentState() { }

    Vector3 Position { get; set; }
    Vector3 GetScaleGizmoPosition();

    Vector3 RotationEulerDegrees { get; set; }
    Matrix GetRotationMatrix();

    (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation();
    void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees);

    Vector3 Scale { get; set; }

    (Vector3 Minimum, Vector3 Maximum) BoxBounds { get; }
    void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB);
    void SetTriggerMinimumAxis(GizmoType axis, float value);
    void SetTriggerMinimum(Vector3 value);

    BoundingBox GetFallbackBoundingBox();
}

public interface IAssetTransformAdapterFactory
{
    IAssetTransformAdapter CreateTransformAdapter(AssetHost host);
}

public sealed class DefaultAssetTransformAdapterFactory : IAssetTransformAdapterFactory
{
    private readonly SceneStateService sceneState;

    public static DefaultAssetTransformAdapterFactory Instance { get; } = new();

    public DefaultAssetTransformAdapterFactory(SceneStateService sceneState = null)
    {
        this.sceneState = sceneState;
    }

    public IAssetTransformAdapter CreateTransformAdapter(AssetHost host)
    {
        if (host == null)
            return null;

        return host.IsEvilHopBacked
            ? EvilHopAssetTransformAdapter.Create(host, sceneState)
            : LegacyAssetTransformAdapter.Create(host);
    }
}
