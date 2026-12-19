using EvilHop.Assets;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialPark.Archives;

public sealed class EvilHopEntityScaleHandler : IEvilHopScaleHandler
{
    public bool CanScale(Archive archive, AssetHost host) =>
        host.EvilHopAsset is EvilEntityAsset;

    public bool TryApplyScale(AssetHost assetHost, EvilHopScaleContext context)
    {
        if (assetHost.EvilHopAsset is not EvilEntityAsset placeable)
            return false;

        placeable.Position *= context.NumFactor;

        if (placeable is PlayerAsset or UIAsset or UIFontAsset)
            return true;

        var factor = context.Factor;
        if (placeable is NPCAsset or VillainAsset)
        {
            if (context.BakeNpcsVilScales)
            {
                uint modelId = placeable.Physical.ModelId.Value;
                uint bakedId = context.ResolveBakedModelId != null
                    ? context.ResolveBakedModelId(assetHost.AssetID, modelId)
                    : ArchiveModelBakeService.ApplyBakeScale(assetHost.AssetName, modelId, factor, context.Host);
                placeable.Physical.ModelId = new AssetId(bakedId);
            }
        }
        else if (factor.X != factor.Y || factor.X != factor.Z || factor.Y != factor.Z)
        {
            if (context.BakeEntityUnproportionalScales)
            {
                uint modelId = placeable.Physical.ModelId.Value;
                uint bakedId = context.ResolveBakedModelId != null
                    ? context.ResolveBakedModelId(assetHost.AssetID, modelId)
                    : ArchiveModelBakeService.ApplyBakeScale(assetHost.AssetName, modelId, factor, context.Host);
                placeable.Physical.ModelId = new AssetId(bakedId);
            }
        }
        else
        {
            placeable.Scale *= context.NumFactor;
        }

        return true;
    }
}
