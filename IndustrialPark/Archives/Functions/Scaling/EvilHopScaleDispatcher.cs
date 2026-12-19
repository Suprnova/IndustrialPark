using System;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

public sealed class EvilHopScaleDispatcher
{
    public static EvilHopScaleDispatcher Default { get; } = new EvilHopScaleDispatcher(
    [
        new EvilHopSpatialScaleHandler(),
        new EvilHopEntityScaleHandler(),
        new EvilHopDynamicScaleHandler(),
        new EvilHopEffectScaleHandler(),
        new EvilHopTableAndPayloadScaleHandler()
    ]);

    private readonly IReadOnlyList<IEvilHopScaleHandler> handlers;

    public EvilHopScaleDispatcher(IReadOnlyList<IEvilHopScaleHandler> handlers)
    {
        this.handlers = handlers ?? throw new ArgumentNullException(nameof(handlers));
    }

    public bool IsScalable(Archive archive, AssetHost host)
    {
        if (host?.EvilHopAsset == null)
            return false;

        for (int i = 0; i < handlers.Count; i++)
        {
            if (handlers[i].CanScale(archive, host))
                return true;
        }

        return false;
    }

    public bool TryApplyScale(AssetHost assetHost, EvilHopScaleContext context)
    {
        if (assetHost?.EvilHopAsset == null)
            return false;

        for (int i = 0; i < handlers.Count; i++)
        {
            if (handlers[i].TryApplyScale(assetHost, context))
                return true;
        }

        return false;
    }
}
