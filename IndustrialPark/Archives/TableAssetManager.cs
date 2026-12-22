using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using Asset = IndustrialPark.Assets.Asset;
using EvilAsset = EvilHop.Assets.Asset;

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

    public AssetHost GetPIPTHost(bool create = false) => GetHostOfType(AssetType.PipeInfoTable, AssetTemplate.Pipe_Info_Table, create);

    public AssetHost GetCOLLHost(bool create = false) => GetHostOfType(AssetType.CollisionTable, AssetTemplate.Collision_Table, create);

    public AssetHost GetLODTHost(bool create = false) => GetHostOfType(AssetType.LODTable, AssetTemplate.Level_Of_Detail_Table, create);

    public AssetHost GetSHDWHost(bool create = false) => GetHostOfType(AssetType.SimpleShadowTable, AssetTemplate.Shadow_Table, create);

    public AssetHost GetJAWHost(bool create = false) => GetHostOfType(AssetType.JawDataTable, AssetTemplate.Jaw_Data_Table, create);

    public AssetHost GetSNDIHost(bool create = false) => GetHostOfType(AssetType.SoundInfo, AssetTemplate.Sound_Info, create);

    public AssetHost GetTableHost(AssetType assetType, bool create = false) => assetType switch
    {
        AssetType.PipeInfoTable => GetPIPTHost(create),
        AssetType.CollisionTable => GetCOLLHost(create),
        AssetType.LODTable => GetLODTHost(create),
        AssetType.SimpleShadowTable => GetSHDWHost(create),
        AssetType.JawDataTable => GetJAWHost(create),
        AssetType.SoundInfo => GetSNDIHost(create),
        _ => throw new ArgumentOutOfRangeException(nameof(assetType), assetType, "Unsupported table asset type.")
    };

    public AssetPIPT GetPIPT(bool create = false) => GetPIPTHost(create)?.LegacyAsset as AssetPIPT;

    public AssetCOLL GetCOLL(bool create = false) => GetCOLLHost(create)?.LegacyAsset as AssetCOLL;

    public AssetLODT GetLODT(bool create = false) => GetLODTHost(create)?.LegacyAsset as AssetLODT;

    public AssetSHDW GetSHDW(bool create = false) => GetSHDWHost(create)?.LegacyAsset as AssetSHDW;

    public AssetJAW GetJAW(bool create = false) => GetJAWHost(create)?.LegacyAsset as AssetJAW;

    public Asset GetSNDI(bool create = false) => GetSNDIHost(create)?.LegacyAsset;

    private AssetHost GetHostOfType(AssetType assetType, AssetTemplate assetTemplate, bool create)
    {
        var existingHost = assetRepository.Hosts.FirstOrDefault(host => host.AssetType == assetType);
        if (existingHost != null)
            return existingHost;

        if (!create)
            return null;

        var layerType = assetTemplate == AssetTemplate.Sound_Info ? LayerType.SoundTable : LayerType.Default;
        int layerIndex = layerRepository.GetOrCreateLayerOfType(layerType);

        AssetHost createdHost = AssetFactory.GenerateTemplateHosts(
            session.Game,
            session.Platform,
            assetRepository.Contains,
            assetTemplate,
            formatProfile: session.FormatProfile)[0];
        assetRepository.AddHost(createdHost);
        layerRepository.AddAsset(layerIndex, createdHost.AssetID);
        return createdHost;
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

    public sealed record TableMergeDuplicateRecord(
        uint AssetId,
        AssetRecord Record,
        FormatProfile FormatProfile);

    public sealed record TableMergeGroupSnapshot(
        AssetType AssetType,
        uint TargetAssetId,
        bool TargetIsEvilHop,
        AssetRecord TargetRecord,
        FormatProfile TargetFormatProfile,
        IReadOnlyList<TableMergeDuplicateRecord> Duplicates);

    public sealed record TableMergeSnapshot(
        GameVersion Game,
        Platform Platform,
        FormatProfile FormatProfile,
        IReadOnlyList<TableMergeGroupSnapshot> Groups);

    public sealed record PreparedTableMergeGroup(
        AssetType AssetType,
        uint TargetAssetId,
        IReadOnlyList<uint> DuplicateAssetIds,
        IReadOnlyList<uint> MergedDuplicateAssetIds,
        EvilAsset MergedEvilHopAsset,
        Asset MergedLegacyAsset,
        bool MergedAny);

    public sealed record PreparedTableMerge(
        IReadOnlyList<PreparedTableMergeGroup> Groups);

    public TableMergeSnapshot CaptureMergeTableAssetsSnapshot()
    {
        var groups = new List<TableMergeGroupSnapshot>();
        foreach (AssetType assetType in mergeableTableTypes)
        {
            var typedHosts = assetRepository.Hosts
                .Where(host => host.AssetType == assetType && IsTypedTableHost(host))
                .ToList();
            if (typedHosts.Count < 2)
                continue;

            var targetHost = typedHosts[0];
            var duplicates = new List<TableMergeDuplicateRecord>(typedHosts.Count - 1);
            for (int i = 1; i < typedHosts.Count; i++)
            {
                var dup = typedHosts[i];
                duplicates.Add(new TableMergeDuplicateRecord(
                    dup.AssetID,
                    dup.ToAssetRecord(session.Game, session.Platform),
                    dup.FormatProfile ?? session.FormatProfile));
            }

            groups.Add(new TableMergeGroupSnapshot(
                assetType,
                targetHost.AssetID,
                IsTypedEvilHopTable(targetHost.EvilHopAsset),
                targetHost.ToAssetRecord(session.Game, session.Platform),
                targetHost.FormatProfile ?? session.FormatProfile,
                duplicates));
        }

        return new TableMergeSnapshot(session.Game, session.Platform, session.FormatProfile, groups);
    }

    public static PreparedTableMerge PrepareMergeTableAssets(TableMergeSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var preparedGroups = new List<PreparedTableMergeGroup>(snapshot.Groups.Count);
        foreach (var group in snapshot.Groups)
        {
            var duplicateIds = group.Duplicates.Select(d => d.AssetId).ToArray();
            var mergedDuplicateIds = new List<uint>(group.Duplicates.Count);
            if (group.TargetIsEvilHop)
            {
                EvilAsset detachedTarget = AssetHost.FromRecord(
                    group.TargetRecord,
                    preferEvilHop: true,
                    formatProfile: group.TargetFormatProfile ?? snapshot.FormatProfile).EvilHopAsset;

                if (IsTypedEvilHopTable(detachedTarget))
                {
                    foreach (var dup in group.Duplicates)
                    {
                        EvilAsset detachedIncoming = AssetHost.FromRecord(
                            dup.Record,
                            preferEvilHop: true,
                            formatProfile: dup.FormatProfile ?? snapshot.FormatProfile).EvilHopAsset;

                        if (IsTypedEvilHopTable(detachedIncoming)
                            && MergeEvilHopTable(detachedTarget, detachedIncoming, snapshot.Game, snapshot.Platform))
                        {
                            mergedDuplicateIds.Add(dup.AssetId);
                        }
                    }
                }

                preparedGroups.Add(new PreparedTableMergeGroup(
                    group.AssetType,
                    group.TargetAssetId,
                    duplicateIds,
                    mergedDuplicateIds,
                    detachedTarget,
                    MergedLegacyAsset: null,
                    mergedDuplicateIds.Count > 0));
            }
            else
            {
                Asset detachedTarget = AssetService.ConvertRecordToAsset(group.TargetRecord, false, out _);
                if (IsTypedLegacyTable(detachedTarget))
                {
                    foreach (var dup in group.Duplicates)
                    {
                        Asset detachedIncoming = AssetService.ConvertRecordToAsset(dup.Record, false, out _);
                        if (IsTypedLegacyTable(detachedIncoming)
                            && MergeLegacyTable(detachedTarget, detachedIncoming))
                        {
                            mergedDuplicateIds.Add(dup.AssetId);
                        }
                    }
                }

                preparedGroups.Add(new PreparedTableMergeGroup(
                    group.AssetType,
                    group.TargetAssetId,
                    duplicateIds,
                    mergedDuplicateIds,
                    MergedEvilHopAsset: null,
                    detachedTarget,
                    mergedDuplicateIds.Count > 0));
            }
        }

        return new PreparedTableMerge(preparedGroups);
    }

    public void ApplyPreparedMergeTableAssets(PreparedTableMerge prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);

        foreach (var group in prepared.Groups)
        {
            if (!group.MergedAny || group.MergedDuplicateAssetIds == null || group.MergedDuplicateAssetIds.Count == 0)
                continue;

            if (!assetRepository.TryGetHost(group.TargetAssetId, out AssetHost targetHost))
                continue;

            bool applied = false;
            if (targetHost.EvilHopAsset != null && group.MergedEvilHopAsset != null)
            {
                applied = CopyEvilHopTableContents(targetHost.EvilHopAsset, group.MergedEvilHopAsset);
            }
            else if (targetHost.LegacyAsset != null && group.MergedLegacyAsset != null)
            {
                applied = MergeLegacyTable(targetHost.LegacyAsset, group.MergedLegacyAsset);
            }

            if (!applied)
                continue;

            targetHost.NotifyAssetChanged(false);

            foreach (uint duplicateId in group.MergedDuplicateAssetIds)
            {
                assetRepository.Remove(duplicateId);
                layerRepository.RemoveAsset(duplicateId);
            }
        }
    }

    private static bool CopyEvilHopTableContents(EvilAsset target, EvilAsset merged)
    {
        switch (target, merged)
        {
            case (CollisionTableAsset t, CollisionTableAsset s):
                ReplaceList(t.Entries, s.Entries);
                return true;
            case (JawDataTableAsset t, JawDataTableAsset s):
                ReplaceList(t.Entries, s.Entries);
                return true;
            case (LODTableAsset t, LODTableAsset s):
                ReplaceList(t.Entries, s.Entries);
                return true;
            case (PipeInfoTableAsset t, PipeInfoTableAsset s):
                ReplaceList(t.Entries, s.Entries);
                return true;
            case (SimpleShadowTableAsset t, SimpleShadowTableAsset s):
                ReplaceList(t.Entries, s.Entries);
                return true;
            case (SoundInfoAsset t, SoundInfoAsset s):
                ReplaceList(t.Effects, s.Effects);
                ReplaceList(t.Streams, s.Streams);
                ReplaceList(t.Cutscenes, s.Cutscenes);
                ReplaceList(t.SoundBanks, s.SoundBanks);
                ReplaceList(t.Sounds, s.Sounds);
                return true;
            default:
                return false;
        }
    }

    private static void ReplaceList<T>(ICollection<T> destination, IEnumerable<T> source)
    {
        destination.Clear();
        if (destination is List<T> list)
        {
            list.AddRange(source);
            return;
        }

        foreach (T item in source)
            destination.Add(item);
    }

    public void MergeTableAssets()
    {
        foreach (AssetType assetType in mergeableTableTypes)
        {
            var typedHosts = assetRepository.Hosts
                .Where(host => host.AssetType == assetType && IsTypedTableHost(host))
                .ToList();
            if (typedHosts.Count < 2)
                continue;

            var targetHost = typedHosts[0];
            for (int i = 1; i < typedHosts.Count; i++)
            {
                if (MergeHostIntoTarget(targetHost, typedHosts[i]))
                {
                    assetRepository.Remove(typedHosts[i].AssetID);
                    layerRepository.RemoveAsset(typedHosts[i].AssetID);
                }
            }
        }
    }

    private static bool IsTypedTableHost(AssetHost host) =>
        host != null && (IsTypedEvilHopTable(host.EvilHopAsset) || IsTypedLegacyTable(host.LegacyAsset));

    private static bool IsTypedEvilHopTable(EvilAsset asset) =>
        asset is CollisionTableAsset
            or JawDataTableAsset
            or LODTableAsset
            or PipeInfoTableAsset
            or SimpleShadowTableAsset
            or SoundInfoAsset;

    private static bool IsTypedLegacyTable(Asset asset) =>
        asset is AssetCOLL
            or AssetJAW
            or AssetLODT
            or AssetPIPT
            or AssetSHDW
            or AssetSNDI_GCN_V1
            or AssetSNDI_GCN_V2
            or AssetSNDI_XBOX
            or AssetSNDI_PS2;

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
                ?? AssetHost.FromRecord(
                    incomingHost.ToAssetRecord(session.Game, session.Platform),
                    preferEvilHop: true,
                    formatProfile: incomingHost.FormatProfile ?? session.FormatProfile).EvilHopAsset;

            if (incomingEvilHop != null && MergeEvilHopTable(targetHost.EvilHopAsset, incomingEvilHop, session.Game, session.Platform))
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

    private static bool MergeEvilHopTable(
        EvilHop.Assets.Asset target,
        EvilHop.Assets.Asset incoming,
        GameVersion game,
        Platform platform)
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
                MergeEvilHopSoundInfo(t, s, game, platform);
                return true;
            default:
                return false;
        }
    }

    internal static void MergeEntriesByKey<TEntry, TKey>(
        ICollection<TEntry> targetEntries,
        IEnumerable<TEntry> incomingEntries,
        Func<TEntry, TKey> keySelector)
    {
        var incomingList = ReferenceEquals(targetEntries, incomingEntries)
            ? incomingEntries.ToList()
            : incomingEntries as IReadOnlyCollection<TEntry> ?? incomingEntries.ToList();
        if (incomingList.Count == 0)
            return;

        var incomingKeys = new HashSet<TKey>(incomingList.Count);
        foreach (var entry in incomingList)
            incomingKeys.Add(keySelector(entry));

        if (targetEntries is List<TEntry> targetList)
        {
            targetList.RemoveAll(e => incomingKeys.Contains(keySelector(e)));
            targetList.AddRange(incomingList);
            return;
        }

        var retained = new List<TEntry>(targetEntries.Count);
        foreach (var entry in targetEntries)
        {
            if (!incomingKeys.Contains(keySelector(entry)))
                retained.Add(entry);
        }

        targetEntries.Clear();
        foreach (var entry in retained)
            targetEntries.Add(entry);
        foreach (var entry in incomingList)
            targetEntries.Add(entry);
    }

    private static void MergeEvilHopSoundInfo(
        SoundInfoAsset target,
        SoundInfoAsset incoming,
        GameVersion game,
        Platform platform)
    {
        MergeSoundHeaders(target.Effects, incoming.Effects);
        MergeSoundHeaders(target.Streams, incoming.Streams);
        MergeSoundHeaders(target.Cutscenes, incoming.Cutscenes);

        int bankOffset = target.SoundBanks.Count;
        foreach (var bank in incoming.SoundBanks)
            target.SoundBanks.Add(bank);

        if (incoming.Sounds.Count > 0)
        {
            var incomingSoundIds = new HashSet<uint>(incoming.Sounds.Count);
            foreach (var sound in incoming.Sounds)
                incomingSoundIds.Add(sound.SoundAssetId.Value);

            ICollection<SoundInfoAsset.Sound> targetSounds = target.Sounds;
            if (targetSounds is List<SoundInfoAsset.Sound> targetSoundsList)
            {
                targetSoundsList.RemoveAll(s => incomingSoundIds.Contains(s.SoundAssetId.Value));
                targetSoundsList.EnsureCapacity(targetSoundsList.Count + incoming.Sounds.Count);
            }
            else
            {
                var retainedSounds = new List<SoundInfoAsset.Sound>(targetSounds.Count);
                foreach (var existing in targetSounds)
                {
                    if (!incomingSoundIds.Contains(existing.SoundAssetId.Value))
                        retainedSounds.Add(existing);
                }

                targetSounds.Clear();
                foreach (var retained in retainedSounds)
                    targetSounds.Add(retained);
            }

            bool hasIncomingBanks = incoming.SoundBanks.Count > 0;
            foreach (var sound in incoming.Sounds)
            {
                byte bankIndex = hasIncomingBanks
                    ? checked((byte)(sound.SoundBankIndex + bankOffset))
                    : sound.SoundBankIndex;
                target.Sounds.Add(new SoundInfoAsset.Sound
                {
                    SoundAssetId = sound.SoundAssetId,
                    Flags = sound.Flags,
                    SampleIndex = sound.SampleIndex,
                    SoundBankIndex = bankIndex,
                    SoundInfoIndex = sound.SoundInfoIndex
                });
            }
        }

        EvilHopSoundInfoAdapter.NormalizeEntryOrder(target, game, platform);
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