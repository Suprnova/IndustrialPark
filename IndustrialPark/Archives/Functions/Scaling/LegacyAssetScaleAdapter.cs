using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

public sealed class LegacyAssetScaleAdapter
{
    public static LegacyAssetScaleAdapter Default { get; } = new LegacyAssetScaleAdapter();

    public bool IsScalable(Archive archive, Asset asset)
    {
        if (asset == null)
            return false;

        return asset is IPositionableAsset ||
            (archive.Game == GameVersion.BFBB && asset is AssetJSP) ||
            (archive.Game == GameVersion.BFBB && asset is AssetJSP_INFO);
    }

    public bool ApplyScale(
        Asset a,
        Vector3 factor,
        float singleFactor,
        bool bakeEntityUnproportionalScales,
        bool bakeNpcsVilScales,
        IArchiveHost host,
        Func<uint, uint, uint> resolveBakedModelId = null,
        IReadOnlyDictionary<uint, byte[]> scaledJspPayloads = null)
    {
        if (a == null)
            return false;

        if (a is DynaEnemy enemysb)
        {
            enemysb.PositionX *= factor.X;
            enemysb.PositionY *= factor.Y;
            enemysb.PositionZ *= factor.Z;
        }
        else if (a is IPositionableAsset ica)
        {
            ica.PositionX *= factor.X;
            ica.PositionY *= factor.Y;
            ica.PositionZ *= factor.Z;
        }
        else if (a is AssetJSP jsp)
        {
            if (scaledJspPayloads != null && scaledJspPayloads.TryGetValue(jsp.assetID, out byte[] preScaledData))
                jsp.Data = preScaledData;
            else
                jsp.ApplyScale(factor);
        }
        else if (a is AssetJSP_INFO jspinfo)
        {
            jspinfo.ApplyScale(factor);
        }
        else
        {
            return false;
        }

        return true;
    }
}
