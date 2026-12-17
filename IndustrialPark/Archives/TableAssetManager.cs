using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialPark.Archives;

public class TableAssetManager
{
    private static readonly AssetType[] mergeableTableTypes =
    [
        AssetType.CollisionTable,
        AssetType.LODTable,
        AssetType.PipeInfoTable,
        AssetType.SimpleShadowTable,
        AssetType.JawDataTable,
        AssetType.SoundInfo
    ];

    private readonly ArchiveSession session;
    private readonly AssetRepository assetRepository;
    private readonly LayerRepository layerRepository;

    public TableAssetManager(
        ArchiveSession session,
        AssetRepository assetRepository,
        LayerRepository layerRepository)
    {
        this.session = session;
        this.assetRepository = assetRepository;
        this.layerRepository = layerRepository;
    }

    public AssetPIPT GetPIPT(bool create = false) => (AssetPIPT)GetAssetOfType(AssetType.PipeInfoTable, AssetTemplate.Pipe_Info_Table, create);

    public AssetCOLL GetCOLL(bool create = false) => (AssetCOLL)GetAssetOfType(AssetType.CollisionTable, AssetTemplate.Collision_Table, create);

    public AssetLODT GetLODT(bool create = false) => (AssetLODT)GetAssetOfType(AssetType.LODTable, AssetTemplate.Level_Of_Detail_Table, create);

    public AssetSHDW GetSHDW(bool create = false) => (AssetSHDW)GetAssetOfType(AssetType.SimpleShadowTable, AssetTemplate.Shadow_Table, create);

    public AssetJAW GetJAW(bool create = false) => (AssetJAW)GetAssetOfType(AssetType.JawDataTable, AssetTemplate.Jaw_Data_Table, create);

    public Asset GetSNDI(bool create = false) => GetAssetOfType(AssetType.SoundInfo, AssetTemplate.Sound_Info, create);

    private Asset GetAssetOfType(AssetType assetType, AssetTemplate assetTemplate, bool create)
    {
        if (!assetRepository.ContainsType(assetType))
        {
            if (!create)
                return null;

            var layerType = assetTemplate == AssetTemplate.Sound_Info ? LayerType.SoundTable : LayerType.Default;
            int layerIndex = layerRepository.GetOrCreateLayerOfType(layerType);

            var asset = AssetFactory.GenerateTemplate(session.Game, session.Platform, assetRepository.Contains, assetTemplate)[0];

            assetRepository.Add(asset);
            layerRepository.AddAsset(layerIndex, asset.assetID);
        }
        return assetRepository.Hosts
            .FirstOrDefault(host => host.AssetType == assetType && host.LegacyAsset != null)
            ?.LegacyAsset;
    }

    public void MergeTableAsset<T, U>(T asset) where T : ITableAsset<T, U>
    {
        var legacyAsset = asset as Asset;
        var targetHost = assetRepository.Hosts.First(host =>
            host.LegacyAsset is ITableAsset<T, U>
            || (legacyAsset != null && host.AssetType == legacyAsset.assetType));

        if (targetHost.LegacyAsset is ITableAsset<T, U> current)
        {
            current.Merge(asset);
            targetHost.NotifyAssetChanged(false);
            return;
        }

        if (legacyAsset != null)
            MergeHostIntoTarget(targetHost, AssetHost.FromLegacy(legacyAsset, session.Platform, legacyAsset.alignment));
    }

    public void MergeSoundInfo<T>(T asset) where T : ISoundInfoAsset<T>
    {
        var targetHost = assetRepository.Hosts.First(host => host.AssetType == AssetType.SoundInfo);
        if (targetHost.LegacyAsset is ISoundInfoAsset<T> sndi)
        {
            sndi.Merge(asset);
            targetHost.NotifyAssetChanged(false);
            return;
        }

        if (asset is Asset legacyAsset)
            MergeHostIntoTarget(targetHost, AssetHost.FromLegacy(legacyAsset, session.Platform, legacyAsset.alignment));
    }

    public bool TryMergeHost(AssetHost incomingHost)
    {
        ArgumentNullException.ThrowIfNull(incomingHost);

        if (!IsMergeableTableType(incomingHost.AssetType))
            return false;

        var targetHost = assetRepository.Hosts.FirstOrDefault(host => host.AssetType == incomingHost.AssetType);
        if (targetHost == null)
            return false;

        return MergeHostIntoTarget(targetHost, incomingHost);
    }

    public void MergeTableAssets()
    {
        foreach (AssetType assetType in mergeableTableTypes)
        {
            var hosts = assetRepository.Hosts.Where(host => host.AssetType == assetType).ToList();
            if (hosts.Count < 2)
                continue;

            var targetHost = hosts[0];
            for (int i = 1; i < hosts.Count; i++)
            {
                assetRepository.Remove(hosts[i].AssetID);
                layerRepository.RemoveAsset(hosts[i].AssetID);
            }

            for (int i = 1; i < hosts.Count; i++)
                MergeHostIntoTarget(targetHost, hosts[i]);
        }
    }

    private static bool IsMergeableTableType(AssetType assetType) =>
        assetType is AssetType.CollisionTable
            or AssetType.LODTable
            or AssetType.PipeInfoTable
            or AssetType.SimpleShadowTable
            or AssetType.JawDataTable
            or AssetType.SoundInfo;

    private bool MergeHostIntoTarget(AssetHost targetHost, AssetHost incomingHost)
    {
        if (targetHost.EvilHopAsset != null)
        {
            var incomingEvilHop = incomingHost.EvilHopAsset
                ?? AssetHost.FromRecord(incomingHost.ToAssetRecord(session.Game, session.Platform), preferEvilHop: true).EvilHopAsset;

            if (incomingEvilHop != null && MergeEvilHopTable(targetHost.EvilHopAsset, incomingEvilHop))
            {
                targetHost.NotifyAssetChanged(false);
                return true;
            }
            return false;
        }

        if (targetHost.LegacyAsset != null)
        {
            var incomingLegacy = incomingHost.LegacyAsset
                ?? AssetService.ConvertRecordToAsset(incomingHost.ToAssetRecord(session.Game, session.Platform), false, out _);

            if (incomingLegacy != null && MergeLegacyTable(targetHost.LegacyAsset, incomingLegacy))
            {
                targetHost.NotifyAssetChanged(false);
                return true;
            }
            return false;
        }

        return false;
    }

    private static bool MergeLegacyTable(Asset target, Asset incoming)
    {
        switch (target, incoming)
        {
            case (AssetCOLL t, AssetCOLL s):
                t.Merge(s);
                return true;
            case (AssetJAW t, AssetJAW s):
                t.Merge(s);
                return true;
            case (AssetLODT t, AssetLODT s):
                t.Merge(s);
                return true;
            case (AssetPIPT t, AssetPIPT s):
                t.Merge(s);
                return true;
            case (AssetSHDW t, AssetSHDW s):
                t.Merge(s);
                return true;
            case (AssetSNDI_GCN_V1 t, AssetSNDI_GCN_V1 s):
                t.Merge(s);
                return true;
            case (AssetSNDI_GCN_V2 t, AssetSNDI_GCN_V2 s):
                t.Merge(s);
                return true;
            case (AssetSNDI_XBOX t, AssetSNDI_XBOX s):
                t.Merge(s);
                return true;
            case (AssetSNDI_PS2 t, AssetSNDI_PS2 s):
                t.Merge(s);
                return true;
            default:
                return false;
        }
    }

    private static bool MergeEvilHopTable(EvilHop.Assets.Asset target, EvilHop.Assets.Asset incoming)
    {
        switch (target, incoming)
        {
            case (CollisionTableAsset t, CollisionTableAsset s):
                MergeEntriesByKey(t.Entries, s.Entries, static e => e.ModelId);
                return true;
            case (JawDataTableAsset t, JawDataTableAsset s):
                MergeEntriesByKey(t.Entries, s.Entries, static e => e.SoundId);
                return true;
            case (LODTableAsset t, LODTableAsset s):
                MergeEntriesByKey(t.Entries, s.Entries, static e => e.BaseModelId);
                return true;
            case (PipeInfoTableAsset t, PipeInfoTableAsset s):
                MergeEntriesByKey(t.Entries, s.Entries, static e => (e.ModelId, e.SubObjectBits));
                return true;
            case (SimpleShadowTableAsset t, SimpleShadowTableAsset s):
                MergeEntriesByKey(t.Entries, s.Entries, static e => e.ModelId);
                return true;
            case (SoundInfoAsset t, SoundInfoAsset s):
                MergeEvilHopSoundInfo(t, s);
                return true;
            default:
                return false;
        }
    }

    private static void MergeEntriesByKey<TEntry, TKey>(
        ICollection<TEntry> targetEntries,
        IEnumerable<TEntry> incomingEntries,
        Func<TEntry, TKey> keySelector)
    {
        var incomingList = incomingEntries.ToList();
        if (incomingList.Count == 0)
            return;

        var incomingKeys = new HashSet<TKey>(incomingList.Select(keySelector));
        var existingToRemove = targetEntries.Where(e => incomingKeys.Contains(keySelector(e))).ToList();
        foreach (var entry in existingToRemove)
            targetEntries.Remove(entry);

        foreach (var entry in incomingList)
            targetEntries.Add(entry);
    }

    private static void MergeEvilHopSoundInfo(SoundInfoAsset target, SoundInfoAsset incoming)
    {
        MergeSoundHeaders(target.Effects, incoming.Effects);
        MergeSoundHeaders(target.Streams, incoming.Streams);
        MergeSoundHeaders(target.Cutscenes, incoming.Cutscenes);

        int bankOffset = target.SoundBanks.Count;
        foreach (var bank in incoming.SoundBanks)
            target.SoundBanks.Add(bank);

        if (incoming.Sounds.Count > 0)
        {
            var incomingSoundIds = new HashSet<uint>(incoming.Sounds.Select(s => s.SoundAssetId.Value));
            var existingSoundsToRemove = target.Sounds.Where(s => incomingSoundIds.Contains(s.SoundAssetId.Value)).ToList();
            foreach (var existing in existingSoundsToRemove)
                target.Sounds.Remove(existing);

            foreach (var sound in incoming.Sounds)
            {
                if (incoming.SoundBanks.Count > 0)
                {
                    sound.SoundBankIndex = checked((byte)(sound.SoundBankIndex + bankOffset));
                }
                target.Sounds.Add(sound);
            }
        }
    }

    private static void MergeSoundHeaders(
        ICollection<SoundInfoAsset.SoundHeader> targetHeaders,
        IEnumerable<SoundInfoAsset.SoundHeader> incomingHeaders)
    {
        var existingIds = new HashSet<uint>(targetHeaders.Select(h => h.SoundAssetId.Value));
        foreach (var header in incomingHeaders)
        {
            if (existingIds.Add(header.SoundAssetId.Value))
                targetHeaders.Add(header);
        }
    }
}