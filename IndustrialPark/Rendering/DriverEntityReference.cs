using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal interface IDriverEntityRenderAdapter
{
    uint AssetID { get; }
    int TransformGeneration { get; }
    bool HasDriver => true;
    bool IsTransformCacheValid(SharpRenderer renderer) => IsTransformCacheValid(renderer, null);
    bool IsTransformCacheValid(SharpRenderer renderer, HashSet<uint> visited) => true;
    Matrix PlatLocalRotation();
    Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited);
}

public readonly struct DriverEntityReference
{
    public uint AssetID { get; }
    public Vector3 Position { get; }
    public AssetHost EvilHopHost { get; }
    public EvilHop.Assets.EntityAsset EvilHopEntity { get; }

    public DriverEntityReference(
        uint assetID,
        Vector3 position,
        AssetHost evilHopHost = null,
        EvilHop.Assets.EntityAsset evilHopEntity = null)
    {
        AssetID = assetID;
        Position = position;
        EvilHopHost = evilHopHost;
        EvilHopEntity = evilHopEntity;
    }

    internal IDriverEntityRenderAdapter CreateFallbackAdapter(AssetRenderer assetRenderer, IArchiveContext archiveContext)
    {
        if (EvilHopHost != null && EvilHopEntity != null)
        {
            var adapter = EvilHopEntityRenderAdapter.Create(EvilHopHost, EvilHopEntity, assetRenderer, archiveContext);
            adapter.CalculateTransformation(null);
            return adapter;
        }
        return null;
    }
}
