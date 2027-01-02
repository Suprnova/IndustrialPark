using SharpDX;

namespace IndustrialPark.Rendering;

public readonly struct ResolvedMovePoint
{
    public Vector3 Position { get; }
    public float Delay { get; }
    public uint FirstNextMovePointId { get; }
    public bool HasNextMovePoint { get; }

    public ResolvedMovePoint(Vector3 position, float delay, uint firstNextMovePointId, bool hasNextMovePoint)
    {
        Position = position;
        Delay = delay;
        FirstNextMovePointId = firstNextMovePointId;
        HasNextMovePoint = hasNextMovePoint;
    }
}

/// <summary>
/// Boundary for resolving MovePoint waypoints without coupling motion evaluation to archive globals.
/// </summary>
public interface IMovePointResolver
{
    bool TryResolveMovePoint(uint assetId, out ResolvedMovePoint movePoint);
}
