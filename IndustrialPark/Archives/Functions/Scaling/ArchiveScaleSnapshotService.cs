using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Archives;

public sealed class ArchiveScaleSnapshotService
{
    public static ArchiveScaleSnapshotService Default { get; } = new ArchiveScaleSnapshotService(
        EvilHopScaleDispatcher.Default,
        LegacyAssetScaleAdapter.Default);

    private readonly EvilHopScaleDispatcher evilHopDispatcher;
    private readonly LegacyAssetScaleAdapter legacyAdapter;

    public ArchiveScaleSnapshotService(
        EvilHopScaleDispatcher evilHopDispatcher,
        LegacyAssetScaleAdapter legacyAdapter)
    {
        this.evilHopDispatcher = evilHopDispatcher ?? throw new ArgumentNullException(nameof(evilHopDispatcher));
        this.legacyAdapter = legacyAdapter ?? throw new ArgumentNullException(nameof(legacyAdapter));
    }

    public IEnumerable<AssetType> ScalableAssetTypesOnArchive(Archive archive) =>
        archive.Hosts
            .Where(host => IsScalableHost(archive, host))
            .Select(host => host.AssetType)
            .Distinct();

    public bool IsScalableHost(Archive archive, AssetHost host) =>
        host.IsEvilHopBacked
            ? evilHopDispatcher.IsScalable(archive, host)
            : legacyAdapter.IsScalable(archive, host.LegacyAsset);

    public ArchiveModelTransformer.ApplyScaleSnapshot CaptureApplyScaleSnapshot(
        Archive archive,
        Vector3 factor,
        IEnumerable<AssetType> assetTypes = null,
        bool bakeEntityUnproportionalScales = true,
        bool bakeNpcsVilScales = false,
        IArchiveHost host = null) =>
        ArchiveScaleSnapshotCapturer.Capture(
            archive,
            factor,
            assetTypes,
            bakeEntityUnproportionalScales,
            bakeNpcsVilScales,
            host);

    public static ArchiveModelTransformer.PreparedApplyScale PrepareApplyScale(ArchiveModelTransformer.ApplyScaleSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var preparedBakes = new List<ArchiveModelTransformer.PreparedBakedModel>(snapshot.BakeWorkItems.Count);
        foreach (ArchiveModelTransformer.BakeModelWorkItem item in snapshot.BakeWorkItems)
        {
            AssetHost newHost = ArchiveModelBakeService.BuildDetachedBakedModelHost(item, snapshot.Factor);
            if (newHost != null)
                preparedBakes.Add(new ArchiveModelTransformer.PreparedBakedModel(item.OwnerArchive, item.LayerIndex, item.NewAssetId, newHost));
        }

        var scaledJspPayloads = new Dictionary<uint, byte[]>(snapshot.JspWorkItems.Count);
        foreach (ArchiveModelTransformer.JspScaleWorkItem item in snapshot.JspWorkItems)
        {
            if (item.IsJspInfo)
            {
                if (AssetService.ConvertRecordToAsset(item.DetachedRecord, testBuild: false, out _) is AssetJSP_INFO legacyJspInfo)
                {
                    legacyJspInfo.ApplyScale(snapshot.Factor);
                    AssetRecord scaledRecord = AssetService.BuildAssetRecord(legacyJspInfo, item.Platform);
                    scaledJspPayloads[item.AssetId] = scaledRecord.Data;
                }
            }
            else if (item.RawData is { Length: > 0 })
            {
                var tempJsp = new AssetJSP(item.AssetName, AssetType.JSP, item.RawData);
                tempJsp.ApplyScale(snapshot.Factor);
                scaledJspPayloads[item.AssetId] = tempJsp.Data;
            }
        }

        return new ArchiveModelTransformer.PreparedApplyScale(
            snapshot.Factor,
            snapshot.BakeEntityUnproportionalScales,
            snapshot.BakeNpcsVilScales,
            snapshot.CandidateHosts,
            preparedBakes,
            snapshot.BakedModelIdByHostId,
            scaledJspPayloads,
            snapshot.Messages);
    }

    public List<AssetHost> ApplyPreparedScale(
        Archive archive,
        ArchiveModelTransformer.PreparedApplyScale prepared,
        bool notifyPerHost = false)
    {
        ArgumentNullException.ThrowIfNull(prepared);

        if (archive == null || prepared.CandidateHosts.Count == 0)
            return new List<AssetHost>();

        foreach (ArchiveModelTransformer.PreparedBakedModel baked in prepared.BakedModels)
        {
            if (!baked.OwnerArchive.ContainsAsset(baked.NewAssetId))
                baked.OwnerArchive.AddNewAssetHost(baked.NewHost, baked.LayerIndex);
        }

        Vector3 factor = prepared.Factor;
        float singleFactor = (factor.X + factor.Y + factor.Z) / 3;
        var numFactor = new NumVector3(factor.X, factor.Y, factor.Z);

        uint ResolveBakedModelId(uint hostId, uint fallbackModelId) =>
            prepared.BakedModelIdByHostId.TryGetValue(hostId, out uint bakedId) ? bakedId : fallbackModelId;

        var scaleContext = new EvilHopScaleContext(
            factor,
            numFactor,
            singleFactor,
            prepared.BakeEntityUnproportionalScales,
            prepared.BakeNpcsVilScales,
            Host: null,
            ResolveBakedModelId: ResolveBakedModelId,
            ScaledJspPayloads: prepared.ScaledJspPayloads);

        var mutatedHosts = new List<AssetHost>(prepared.CandidateHosts.Count);
        foreach (AssetHost assetHost in prepared.CandidateHosts)
        {
            if (!archive.ContainsAsset(assetHost.AssetID))
                continue;

            bool mutated = assetHost.IsEvilHopBacked
                ? evilHopDispatcher.TryApplyScale(assetHost, scaleContext)
                : legacyAdapter.ApplyScale(
                    assetHost.LegacyAsset,
                    factor,
                    singleFactor,
                    prepared.BakeEntityUnproportionalScales,
                    prepared.BakeNpcsVilScales,
                    host: null,
                    resolveBakedModelId: ResolveBakedModelId,
                    scaledJspPayloads: prepared.ScaledJspPayloads);

            if (mutated)
            {
                mutatedHosts.Add(assetHost);
                if (notifyPerHost)
                    assetHost.NotifyAssetChanged(false);
            }
        }

        return mutatedHosts;
    }

    public List<AssetHost> ApplyScale(
        Archive archive,
        Vector3 factor,
        IEnumerable<AssetType> assetTypes = null,
        bool bakeEntityUnproportionalScales = true,
        bool bakeNpcsVilScales = false,
        IArchiveHost host = null,
        bool notifyPerHost = true)
    {
        host ??= archive?.Host ?? ArchiveHostDefaults.Current;

        if (archive == null)
            return new List<AssetHost>();

        if (factor.X == 1f && factor.Y == 1f && factor.Z == 1f)
        {
            host.Prompts.ShowMessage("Scale not applied as the scale vector is (1, 1, 1).");
            return new List<AssetHost>();
        }

        float singleFactor = (factor.X + factor.Y + factor.Z) / 3;
        var numFactor = new NumVector3(factor.X, factor.Y, factor.Z);

        HashSet<AssetType> assetTypeFilter = assetTypes != null
            ? new HashSet<AssetType>(assetTypes)
            : null;

        if (assetTypeFilter != null && assetTypeFilter.Count == 0)
            return new List<AssetHost>();

        var hosts = assetTypeFilter == null
            ? archive.Hosts.ToArray()
            : archive.Hosts.Where(h => assetTypeFilter.Contains(h.AssetType)).ToArray();

        var scaleContext = new EvilHopScaleContext(
            factor,
            numFactor,
            singleFactor,
            bakeEntityUnproportionalScales,
            bakeNpcsVilScales,
            host);

        var mutatedHosts = new List<AssetHost>(hosts.Length);
        foreach (AssetHost assetHost in hosts)
        {
            bool mutated = assetHost.IsEvilHopBacked
                ? evilHopDispatcher.TryApplyScale(assetHost, scaleContext)
                : legacyAdapter.ApplyScale(
                    assetHost.LegacyAsset,
                    factor,
                    singleFactor,
                    bakeEntityUnproportionalScales,
                    bakeNpcsVilScales,
                    host);

            if (mutated)
            {
                mutatedHosts.Add(assetHost);
                if (notifyPerHost)
                    assetHost.NotifyAssetChanged(false);
            }
        }

        return mutatedHosts;
    }
}
