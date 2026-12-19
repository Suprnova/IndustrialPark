using EvilHop.Assets;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public static class ArchiveScaleSnapshotCapturer
{
    public static ArchiveModelTransformer.ApplyScaleSnapshot Capture(
        Archive archive,
        Vector3 factor,
        IEnumerable<AssetType> assetTypes = null,
        bool bakeEntityUnproportionalScales = true,
        bool bakeNpcsVilScales = false,
        IArchiveHost host = null)
    {
        host ??= archive?.Host ?? ArchiveHostDefaults.Current;
        var messages = new List<string>();

        if (archive == null)
            return EmptySnapshot(factor, bakeEntityUnproportionalScales, bakeNpcsVilScales, messages);

        if (factor.X == 1f && factor.Y == 1f && factor.Z == 1f)
        {
            messages.Add("Scale not applied as the scale vector is (1, 1, 1).");
            return EmptySnapshot(factor, bakeEntityUnproportionalScales, bakeNpcsVilScales, messages);
        }

        HashSet<AssetType> assetTypeFilter = assetTypes != null
            ? new HashSet<AssetType>(assetTypes)
            : null;

        if (assetTypeFilter != null && assetTypeFilter.Count == 0)
            return EmptySnapshot(factor, bakeEntityUnproportionalScales, bakeNpcsVilScales, messages);

        AssetHost[] candidateHosts = assetTypeFilter == null
            ? archive.Hosts.ToArray()
            : archive.Hosts.Where(h => assetTypeFilter.Contains(h.AssetType)).ToArray();

        bool isUnproportional = factor.X != factor.Y || factor.X != factor.Z || factor.Y != factor.Z;
        var bakeWorkItems = new List<ArchiveModelTransformer.BakeModelWorkItem>();
        var bakedModelIdByHostId = new Dictionary<uint, uint>();
        var queuedBakes = new HashSet<(Archive OwnerArchive, uint NewAssetId)>();
        var jspWorkItems = new List<ArchiveModelTransformer.JspScaleWorkItem>();
        IReadOnlyList<Archive> openArchives = null;

        foreach (AssetHost assetHost in candidateHosts)
        {
            if (ArchiveModelBakeService.TryGetModelIdRequiringBake(assetHost, isUnproportional, bakeEntityUnproportionalScales, bakeNpcsVilScales, out uint modelAssetId))
            {
                openArchives ??= host.Workspace?.OpenArchives?.Where(a => a != null).ToArray() ?? Array.Empty<Archive>();
                CaptureModelBakeWorkItem(assetHost, modelAssetId, factor, openArchives, bakeWorkItems, bakedModelIdByHostId, queuedBakes, messages);
            }

            CaptureJspWorkItem(assetHost, jspWorkItems);
        }

        return new ArchiveModelTransformer.ApplyScaleSnapshot(
            factor,
            bakeEntityUnproportionalScales,
            bakeNpcsVilScales,
            candidateHosts,
            bakeWorkItems,
            bakedModelIdByHostId,
            jspWorkItems,
            messages);
    }

    private static ArchiveModelTransformer.ApplyScaleSnapshot EmptySnapshot(
        Vector3 factor,
        bool bakeEntityUnproportionalScales,
        bool bakeNpcsVilScales,
        List<string> messages) =>
        new(
            factor,
            bakeEntityUnproportionalScales,
            bakeNpcsVilScales,
            Array.Empty<AssetHost>(),
            Array.Empty<ArchiveModelTransformer.BakeModelWorkItem>(),
            new Dictionary<uint, uint>(),
            Array.Empty<ArchiveModelTransformer.JspScaleWorkItem>(),
            messages);

    private static void CaptureModelBakeWorkItem(
        AssetHost assetHost,
        uint modelAssetId,
        Vector3 factor,
        IReadOnlyList<Archive> openArchives,
        List<ArchiveModelTransformer.BakeModelWorkItem> bakeWorkItems,
        Dictionary<uint, uint> bakedModelIdByHostId,
        HashSet<(Archive OwnerArchive, uint NewAssetId)> queuedBakes,
        List<string> messages)
    {
        (Archive ownerArchive, AssetHost modelHost) match = (null, null);
        int count = 0;

        foreach (Archive openArchive in openArchives)
        {
            if (openArchive.TryGetHost(modelAssetId, out AssetHost candidate) && ArchiveModelBakeService.IsBakeableModelHost(candidate))
            {
                match = (openArchive, candidate);
                count++;
                if (count > 1)
                {
                    messages.Add($"Unable to bake scale for asset {assetHost.AssetName}: model 0x{modelAssetId:X8} found in more than one open archive.");
                    break;
                }
            }
        }

        if (count == 0)
        {
            messages.Add($"Unable to bake scale for asset {assetHost.AssetName}: model 0x{modelAssetId:X8} not found in open archives.");
        }
        else if (count == 1)
        {
            Archive ownerArchive = match.ownerArchive;
            AssetHost modelHost = match.modelHost;
            bool sourceIsEvilHop = modelHost.IsEvilHopBacked || modelHost.LegacyAsset == null;
            AssetRecord sourceRecord = sourceIsEvilHop
                ? modelHost.ToAssetRecord()
                : AssetService.BuildAssetRecord(modelHost.LegacyAsset, ownerArchive.Platform);

            string newAssetName = sourceRecord.AssetName + $"_{factor.X:.0###########}_{factor.Y:.0###########}_{factor.Z:.0###########}";
            uint newAssetId = AssetRecord.BKDRHash(newAssetName);
            bakedModelIdByHostId[assetHost.AssetID] = newAssetId;

            if (!ownerArchive.ContainsAsset(newAssetId) && queuedBakes.Add((ownerArchive, newAssetId)))
            {
                byte[] clonedData = sourceRecord.Data != null ? (byte[])sourceRecord.Data.Clone() : Array.Empty<byte>();
                AssetRecord detachedRecord = sourceRecord with
                {
                    AssetName = newAssetName,
                    AssetID = newAssetId,
                    Data = clonedData,
                    FileSize = clonedData.Length
                };

                bakeWorkItems.Add(new ArchiveModelTransformer.BakeModelWorkItem(
                    ownerArchive,
                    modelHost.AssetID,
                    ownerArchive.GetLayerFromAssetID(modelHost.AssetID),
                    sourceIsEvilHop,
                    modelHost.AssetType,
                    modelHost.FormatProfile,
                    ownerArchive.Game,
                    ownerArchive.Platform,
                    ownerArchive.FormatProfile,
                    newAssetName,
                    newAssetId,
                    detachedRecord));
            }
        }
    }

    private static void CaptureJspWorkItem(AssetHost assetHost, List<ArchiveModelTransformer.JspScaleWorkItem> jspWorkItems)
    {
        if (assetHost.IsEvilHopBacked && assetHost.EvilHopAsset is PayloadAsset payload && assetHost.AssetType == AssetType.JSP)
        {
            byte[] data = payload.GetPayloadBytes();
            if (data.Length > 0)
            {
                if (assetHost.AssetKind.IsJspInfo)
                {
                    AssetRecord record = assetHost.ToAssetRecord();
                    byte[] clonedData = record.Data != null ? (byte[])record.Data.Clone() : Array.Empty<byte>();
                    jspWorkItems.Add(new ArchiveModelTransformer.JspScaleWorkItem(
                        assetHost.AssetID,
                        assetHost.AssetName,
                        assetHost.Platform,
                        IsJspInfo: true,
                        RawData: null,
                        DetachedRecord: record with { Data = clonedData, FileSize = clonedData.Length }));
                }
                else
                {
                    jspWorkItems.Add(new ArchiveModelTransformer.JspScaleWorkItem(
                        assetHost.AssetID,
                        assetHost.AssetName,
                        assetHost.Platform,
                        IsJspInfo: false,
                        RawData: (byte[])data.Clone(),
                        DetachedRecord: null));
                }
            }
        }
        else if (!assetHost.IsEvilHopBacked && assetHost.LegacyAsset is AssetJSP legacyJsp && legacyJsp.Data is { Length: > 0 })
        {
            jspWorkItems.Add(new ArchiveModelTransformer.JspScaleWorkItem(
                assetHost.AssetID,
                assetHost.AssetName,
                assetHost.Platform,
                IsJspInfo: false,
                RawData: (byte[])legacyJsp.Data.Clone(),
                DetachedRecord: null));
        }
    }
}
