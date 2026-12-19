using SharpDX;
using System;
using System.Collections.Generic;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Archives;

public sealed record EvilHopScaleContext(
    Vector3 Factor,
    NumVector3 NumFactor,
    float SingleFactor,
    bool BakeEntityUnproportionalScales,
    bool BakeNpcsVilScales,
    IArchiveHost Host,
    Func<uint, uint, uint> ResolveBakedModelId = null,
    IReadOnlyDictionary<uint, byte[]> ScaledJspPayloads = null);

public interface IEvilHopScaleHandler
{
    bool CanScale(Archive archive, AssetHost host);

    bool TryApplyScale(AssetHost assetHost, EvilHopScaleContext context);
}
