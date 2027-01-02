using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;

namespace IndustrialPark.Rendering;

/// <summary>
/// Adapts an <see cref="IArchiveContext"/> (or fallback <see cref="AssetServices.ArchiveContext"/>) to <see cref="IMovePointResolver"/>.
/// </summary>
public sealed class ArchiveContextMovePointResolver : IMovePointResolver
{
    private IArchiveContext archiveContext;

    public ArchiveContextMovePointResolver(IArchiveContext archiveContext = null)
    {
        this.archiveContext = archiveContext;
    }

    public IArchiveContext ArchiveContext
    {
        get => archiveContext;
        set => archiveContext = value;
    }

    public bool TryResolveMovePoint(uint assetId, out ResolvedMovePoint movePoint) =>
        TryResolveMovePoint(archiveContext, assetId, out movePoint);

    public static bool TryResolveMovePoint(IArchiveContext context, uint assetId, out ResolvedMovePoint movePoint)
    {
        movePoint = default;
        if (assetId == 0)
            return false;

        context ??= AssetServices.ArchiveContext;
        if (context == null)
            return false;

        if (context.TryGetHost(assetId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is MovePointAsset evilMvpt)
            {
                bool hasNext = evilMvpt.SiblingIds != null && evilMvpt.SiblingIds.Count > 0;
                uint nextId = hasNext ? evilMvpt.SiblingIds[0].Value : 0u;
                movePoint = new ResolvedMovePoint(
                    new Vector3(evilMvpt.Position.X, evilMvpt.Position.Y, evilMvpt.Position.Z),
                    evilMvpt.Delay,
                    nextId,
                    hasNext);
                return true;
            }
        }

        return false;
    }
}
