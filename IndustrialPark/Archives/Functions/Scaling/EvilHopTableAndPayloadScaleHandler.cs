using EvilHop.Assets;
using IndustrialPark.Assets;

namespace IndustrialPark.Archives;

public sealed class EvilHopTableAndPayloadScaleHandler : IEvilHopScaleHandler
{
    public bool CanScale(Archive archive, AssetHost host)
    {
        if (host.EvilHopAsset is LODTableAsset or FlyAsset)
            return true;

        return archive.Game == GameVersion.BFBB && host.AssetType == AssetType.JSP && host.EvilHopAsset is PayloadAsset;
    }

    public bool TryApplyScale(AssetHost assetHost, EvilHopScaleContext context)
    {
        var evil = assetHost.EvilHopAsset;

        if (evil is LODTableAsset lodt && context.SingleFactor > 1.0)
        {
            for (int i = 0; i < lodt.Entries.Count; i++)
            {
                lodt.Entries[i].NoRenderDistance *= context.SingleFactor;
                lodt.Entries[i].Lod1Distance *= context.SingleFactor;
                lodt.Entries[i].Lod2Distance *= context.SingleFactor;
                lodt.Entries[i].Lod3Distance *= context.SingleFactor;
            }
            return true;
        }

        if (evil is FlyAsset fly)
        {
            for (int i = 0; i < fly.Keys.Count; i++)
                fly.Keys[i].Position *= context.NumFactor;
            return true;
        }

        if (evil is PayloadAsset payload && assetHost.AssetType == AssetType.JSP)
        {
            if (context.ScaledJspPayloads != null && context.ScaledJspPayloads.TryGetValue(assetHost.AssetID, out byte[] preScaledData))
            {
                payload.SetPayloadBytes(preScaledData);
                return true;
            }

            byte[] data = payload.GetPayloadBytes();
            if (data.Length == 0)
                return false;

            if (assetHost.AssetKind.IsJspInfo)
            {
                var record = assetHost.ToAssetRecord();
                var legacyJspInfo = AssetService.ConvertRecordToAsset(record, testBuild: false, out _) as AssetJSP_INFO;
                if (legacyJspInfo == null)
                    return false;
                legacyJspInfo.ApplyScale(context.Factor);
                var scaledRecord = AssetService.BuildAssetRecord(legacyJspInfo, assetHost.Platform);
                payload.SetPayloadBytes(scaledRecord.Data);
                return true;
            }

            var tempJsp = new AssetJSP(assetHost.AssetName, AssetType.JSP, data);
            tempJsp.ApplyScale(context.Factor);
            payload.SetPayloadBytes(tempJsp.Data);
            return true;
        }

        return false;
    }
}
