using IndustrialPark.Archives;
using SharpDX;

namespace IndustrialPark.Gizmos;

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
    public static DefaultAssetTransformAdapterFactory Instance { get; } = new();

    public IAssetTransformAdapter CreateTransformAdapter(AssetHost host)
    {
        if (host == null)
            return null;

        return host.IsEvilHopBacked
            ? EvilHopAssetTransformAdapter.Create(host)
            : LegacyAssetTransformAdapter.Create(host);
    }
}
