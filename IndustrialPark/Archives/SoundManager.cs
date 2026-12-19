using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public class SoundManager
{
    private readonly ArchiveSession session;
    private readonly AssetRepository assetRepository;
    private readonly LayerRepository layerRepository;
    private SoundInfoBatchState activeBatch;

    public SoundManager(
        ArchiveSession session,
        AssetRepository assetRepository,
        LayerRepository layerRepository)
    {
        this.session = session;
        this.assetRepository = assetRepository;
        this.layerRepository = layerRepository;
    }

    private IEnumerable<AssetHost> SoundInfoHosts => assetRepository.Hosts.Where(host => host.AssetType == AssetType.SoundInfo);

    private IEnumerable<AssetHost> JawDataHosts => assetRepository.Hosts.Where(host => host.AssetType == AssetType.JawDataTable);

    public IDisposable BeginSoundInfoBatch()
    {
        activeBatch ??= new SoundInfoBatchState();
        activeBatch.Depth++;
        return new SoundInfoBatchScope(this, activeBatch);
    }

    private void EndSoundInfoBatch(SoundInfoBatchState state)
    {
        if (state.Depth <= 0)
            return;

        state.Depth--;
        if (state.Depth > 0)
            return;

        if (ReferenceEquals(activeBatch, state))
            activeBatch = null;

        List<AssetHost> modifiedSndiHosts = null;
        if (state.HasPendingRemovals)
            modifiedSndiHosts = FlushPendingRemovals(state);

        AssetHost notifiedAddedHost = null;
        if (state.HasAddedSounds && IsSoundInfoHostLive(state.SoundInfoHost))
        {
            if (state.EvilHopSoundInfo != null)
                EvilHopSoundInfoAdapter.NormalizeEntryOrder(state.EvilHopSoundInfo, session.Game, session.Platform);

            state.SoundInfoHost.NotifyAssetChanged(false);
            notifiedAddedHost = state.SoundInfoHost;
        }

        if (modifiedSndiHosts != null)
        {
            for (int i = 0; i < modifiedSndiHosts.Count; i++)
            {
                var host = modifiedSndiHosts[i];
                if (!ReferenceEquals(host, notifiedAddedHost))
                    host.NotifyAssetChanged(false);
            }
        }
    }

    private bool IsSoundInfoHostLive(AssetHost host) =>
        host != null &&
        assetRepository.TryGetHost(host.AssetID, out AssetHost liveHost) &&
        ReferenceEquals(liveHost, host);

    private AssetHost ResolveSoundInfoHostForAdd()
    {
        if (activeBatch != null)
        {
            if (!IsSoundInfoHostLive(activeBatch.SoundInfoHost))
            {
                var tableManager = new TableAssetManager(session, assetRepository, layerRepository);
                activeBatch.SetHost(tableManager.GetSNDIHost(create: true));
            }
            return activeBatch.SoundInfoHost;
        }

        var manager = new TableAssetManager(session, assetRepository, layerRepository);
        return manager.GetSNDIHost(create: true);
    }

    public void AddToSoundInfo(AssetSound sound)
    {
        ArgumentNullException.ThrowIfNull(sound);

        AssetHost soundInfoHost = ResolveSoundInfoHostForAdd();

        if (soundInfoHost.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
        {
            if (activeBatch != null)
            {
                var knownIds = activeBatch.GetOrCreateKnownHeaderIds(evilSndi);
                EvilHopSoundInfoAdapter.AddEntry(
                    evilSndi,
                    session.Game,
                    session.Platform,
                    sound,
                    normalizeOrder: false,
                    knownHeaderIds: knownIds);
                activeBatch.ClearPendingSndiRemoval(sound.assetID, sound.assetType);
                activeBatch.MarkSoundAdded(evilSndi);
                sound.InvokePropertyChanged(false);
                return;
            }

            EvilHopSoundInfoAdapter.AddEntry(evilSndi, session.Game, session.Platform, sound);
            soundInfoHost.NotifyAssetChanged(false);
            sound.InvokePropertyChanged(false);
            return;
        }

        byte[] finalData;

        switch (soundInfoHost.LegacyAsset)
        {
            case AssetSNDI_GCN_V1 SNDI_G1:
                SNDI_G1.AddEntry(sound.Data, sound.assetID, sound.assetType, out finalData);
                sound.Data = finalData;
                break;
            case AssetSNDI_GCN_V2 SNDI_G2:
                SNDI_G2.AddEntry(sound.Data, sound.assetID, sound.assetType);
                sound.Data = [];
                break;
            case AssetSNDI_XBOX SNDI_X:
                SNDI_X.AddEntry(sound.Data, sound.assetID, sound.assetType, out finalData);
                sound.Data = finalData;
                break;
            case AssetSNDI_PS2 SNDI_P:
                var data = sound.Data;
                VagUtility.VagHeaderToLittleEndian(ref data);
                SNDI_P.AddEntry(data, sound.assetID, sound.assetType, out finalData);
                sound.Data = finalData;
                break;
            default:
                throw new Exception("Unable to add sound: Sound Info asset not found");
        }

        if (activeBatch != null)
        {
            activeBatch.ClearPendingSndiRemoval(sound.assetID, sound.assetType);
            activeBatch.MarkSoundAdded(evilSndi: null);
        }
        else
        {
            soundInfoHost.NotifyAssetChanged(false);
        }

        sound.InvokePropertyChanged(false);
    }

    private sealed class SoundInfoBatchState
    {
        public int Depth;
        public AssetHost SoundInfoHost;
        public SoundInfoAsset EvilHopSoundInfo;
        public bool HasAddedSounds;
        private HashSet<uint> knownHeaderIds;
        private SoundInfoAsset knownHeaderIdsSource;
        private HashSet<uint> pendingRemovedEffectIds;
        private HashSet<uint> pendingRemovedStreamIds;
        private HashSet<uint> pendingRemovedAllSndiIds;
        private HashSet<uint> pendingRemovedJawIds;

        public HashSet<uint> PendingRemovedEffectIds => pendingRemovedEffectIds;
        public HashSet<uint> PendingRemovedStreamIds => pendingRemovedStreamIds;
        public HashSet<uint> PendingRemovedAllSndiIds => pendingRemovedAllSndiIds;
        public HashSet<uint> PendingRemovedJawIds => pendingRemovedJawIds;

        public bool HasPendingSndiRemovals =>
            (pendingRemovedEffectIds?.Count ?? 0) > 0 ||
            (pendingRemovedStreamIds?.Count ?? 0) > 0 ||
            (pendingRemovedAllSndiIds?.Count ?? 0) > 0;

        public bool HasPendingJawRemovals => (pendingRemovedJawIds?.Count ?? 0) > 0;

        public bool HasPendingRemovals => HasPendingSndiRemovals || HasPendingJawRemovals;

        public void SetHost(AssetHost host)
        {
            if (!ReferenceEquals(SoundInfoHost, host))
            {
                SoundInfoHost = host;
                EvilHopSoundInfo = null;
                HasAddedSounds = false;
                knownHeaderIds = null;
                knownHeaderIdsSource = null;
            }
        }

        public void MarkSoundAdded(SoundInfoAsset evilSndi)
        {
            HasAddedSounds = true;
            EvilHopSoundInfo = evilSndi;
        }

        public void QueueRemoval(uint assetId, AssetType assetType)
        {
            (pendingRemovedJawIds ??= []).Add(assetId);
            (pendingRemovedAllSndiIds ??= []).Add(assetId);

            if (assetType == AssetType.Sound)
                (pendingRemovedEffectIds ??= []).Add(assetId);
            else if (assetType == AssetType.StreamingSound)
                (pendingRemovedStreamIds ??= []).Add(assetId);
        }

        public void ClearPendingSndiRemoval(uint assetId, AssetType assetType)
        {
            pendingRemovedAllSndiIds?.Remove(assetId);

            if (assetType == AssetType.Sound)
                pendingRemovedEffectIds?.Remove(assetId);
            else if (assetType == AssetType.StreamingSound)
                pendingRemovedStreamIds?.Remove(assetId);
        }

        public HashSet<uint> GetOrCreateKnownHeaderIds(SoundInfoAsset soundInfo)
        {
            if (knownHeaderIds != null && ReferenceEquals(knownHeaderIdsSource, soundInfo))
                return knownHeaderIds;

            int capacity = soundInfo.Effects.Count + soundInfo.Streams.Count + soundInfo.Sounds.Count;
            var set = new HashSet<uint>(capacity);

            for (int i = 0; i < soundInfo.Effects.Count; i++)
                set.Add(soundInfo.Effects[i].SoundAssetId.Value);

            for (int i = 0; i < soundInfo.Streams.Count; i++)
                set.Add(soundInfo.Streams[i].SoundAssetId.Value);

            for (int i = 0; i < soundInfo.Sounds.Count; i++)
                set.Add(soundInfo.Sounds[i].SoundAssetId.Value);

            knownHeaderIds = set;
            knownHeaderIdsSource = soundInfo;
            return set;
        }
    }

    private sealed class SoundInfoBatchScope(SoundManager manager, SoundInfoBatchState state) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            manager.EndSoundInfoBatch(state);
        }
    }

    public void RemoveFromSoundInfo(uint assetID, AssetType assetType)
    {
        if (assetType != AssetType.Sound && assetType != AssetType.StreamingSound)
            return;

        if (activeBatch != null)
        {
            activeBatch.QueueRemoval(assetID, assetType);
            return;
        }

        List<AssetHost> soundInfoHosts = null;
        List<AssetHost> jawHosts = null;

        foreach (AssetHost host in assetRepository.Hosts)
        {
            if (host.AssetType == AssetType.SoundInfo)
                (soundInfoHosts ??= []).Add(host);
            else if (host.AssetType == AssetType.JawDataTable)
                (jawHosts ??= []).Add(host);
        }

        if (soundInfoHosts != null)
        {
            for (int i = 0; i < soundInfoHosts.Count; i++)
            {
                AssetHost host = soundInfoHosts[i];
                if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
                {
                    if (EvilHopSoundInfoAdapter.RemoveEntry(evilSndi, host.Game, host.Platform, assetID, assetType))
                        host.NotifyAssetChanged(false);
                    continue;
                }

                if (!host.HasReference(assetID))
                    continue;

                switch (host.LegacyAsset)
                {
                    case AssetSNDI_GCN_V1 SNDI_G1:
                        SNDI_G1.RemoveEntry(assetID, assetType);
                        host.NotifyAssetChanged(false);
                        break;
                    case AssetSNDI_GCN_V2 SNDI_G2:
                        SNDI_G2.RemoveEntry(assetID);
                        host.NotifyAssetChanged(false);
                        break;
                    case AssetSNDI_XBOX SNDI_X:
                        SNDI_X.RemoveEntry(assetID, assetType);
                        host.NotifyAssetChanged(false);
                        break;
                    case AssetSNDI_PS2 SNDI_P:
                        SNDI_P.RemoveEntry(assetID, assetType);
                        host.NotifyAssetChanged(false);
                        break;
                }
            }
        }

        if (jawHosts != null)
        {
            for (int i = 0; i < jawHosts.Count; i++)
            {
                AssetHost host = jawHosts[i];
                if (host.TryGetEvilHopAsset(out JawDataTableAsset evilJaw))
                {
                    if (RemoveEvilHopJawEntry(evilJaw, assetID))
                        host.NotifyAssetChanged(false);
                }
                else if (host.TryGetLegacyAsset(out AssetJAW legacyJaw) && host.HasReference(assetID))
                {
                    legacyJaw.RemoveEntry(assetID);
                    host.NotifyAssetChanged(false);
                }
            }
        }
    }

    private List<AssetHost> FlushPendingRemovals(SoundInfoBatchState state)
    {
        bool needSndi = state.HasPendingSndiRemovals;
        bool needJaw = state.HasPendingJawRemovals;

        List<AssetHost> soundInfoHosts = null;
        List<AssetHost> jawHosts = null;

        foreach (AssetHost host in assetRepository.Hosts)
        {
            if (needSndi && host.AssetType == AssetType.SoundInfo)
                (soundInfoHosts ??= []).Add(host);
            else if (needJaw && host.AssetType == AssetType.JawDataTable)
                (jawHosts ??= []).Add(host);
        }

        List<AssetHost> modifiedSndiHosts = null;

        if (soundInfoHosts != null)
        {
            var effectIds = state.PendingRemovedEffectIds;
            var streamIds = state.PendingRemovedStreamIds;
            var allSndiIds = state.PendingRemovedAllSndiIds;

            for (int i = 0; i < soundInfoHosts.Count; i++)
            {
                AssetHost host = soundInfoHosts[i];
                bool modified;

                if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
                {
                    modified = EvilHopSoundInfoAdapter.RemoveEntries(
                        evilSndi,
                        host.Game,
                        host.Platform,
                        effectIds,
                        streamIds,
                        allSndiIds);
                }
                else
                {
                    modified = RemoveLegacySoundInfoEntries(host.LegacyAsset, effectIds, streamIds, allSndiIds);
                }

                if (modified)
                    (modifiedSndiHosts ??= []).Add(host);
            }
        }

        if (jawHosts != null)
        {
            var jawIds = state.PendingRemovedJawIds;
            for (int i = 0; i < jawHosts.Count; i++)
            {
                AssetHost host = jawHosts[i];
                if (host.TryGetEvilHopAsset(out JawDataTableAsset evilJaw))
                {
                    if (RemoveEvilHopJawEntries(evilJaw, jawIds))
                        host.NotifyAssetChanged(false);
                }
                else if (host.TryGetLegacyAsset(out AssetJAW legacyJaw))
                {
                    if (RemoveLegacyJawEntries(legacyJaw, jawIds))
                        host.NotifyAssetChanged(false);
                }
            }
        }

        return modifiedSndiHosts;
    }

    private static bool RemoveEvilHopJawEntry(JawDataTableAsset evilJaw, uint assetId)
    {
        var entries = evilJaw.Entries;
        int count = entries.Count;
        if (count == 0)
            return false;

        int writeIndex = 0;
        for (int i = 0; i < count; i++)
        {
            var entry = entries[i];
            if (entry.SoundId.Value != assetId)
            {
                if (writeIndex != i)
                    entries[writeIndex] = entry;
                writeIndex++;
            }
        }

        if (writeIndex == count)
            return false;

        TruncateJawEntries(entries, writeIndex);
        return true;
    }

    private static bool RemoveEvilHopJawEntries(JawDataTableAsset evilJaw, HashSet<uint> idsToRemove)
    {
        var entries = evilJaw.Entries;
        int count = entries.Count;
        if (count == 0 || idsToRemove == null || idsToRemove.Count == 0)
            return false;

        int writeIndex = 0;
        for (int i = 0; i < count; i++)
        {
            var entry = entries[i];
            if (!idsToRemove.Contains(entry.SoundId.Value))
            {
                if (writeIndex != i)
                    entries[writeIndex] = entry;
                writeIndex++;
            }
        }

        if (writeIndex == count)
            return false;

        TruncateJawEntries(entries, writeIndex);
        return true;
    }

    private static void TruncateJawEntries(IList<JawDataTableAsset.Entry> entries, int newCount)
    {
        if (entries is List<JawDataTableAsset.Entry> list)
        {
            list.RemoveRange(newCount, list.Count - newCount);
            return;
        }

        for (int i = entries.Count - 1; i >= newCount; i--)
            entries.RemoveAt(i);
    }

    private static bool RemoveLegacyJawEntries(AssetJAW legacyJaw, HashSet<uint> idsToRemove)
    {
        if (idsToRemove == null || idsToRemove.Count == 0)
            return false;

        var entries = legacyJaw.Entries;
        if (entries == null || entries.Length == 0)
            return false;

        if (!TryFilterArray(entries, idsToRemove, static e => (uint)e.Sound, out var filtered))
            return false;

        legacyJaw.Entries = filtered;
        return true;
    }

    private static bool RemoveLegacySoundInfoEntries(
        IndustrialPark.Assets.Asset legacyAsset,
        HashSet<uint> effectIds,
        HashSet<uint> streamIds,
        HashSet<uint> allSndiIds)
    {
        bool modified = false;

        switch (legacyAsset)
        {
            case AssetSNDI_GCN_V1 sndiG1:
                if (effectIds is { Count: > 0 } && TryFilterArray(sndiG1.Entries_SND, effectIds, static e => (uint)e.Sound, out var g1Effects))
                {
                    sndiG1.Entries_SND = g1Effects;
                    modified = true;
                }
                if (streamIds is { Count: > 0 } && TryFilterArray(sndiG1.Entries_SNDS, streamIds, static e => (uint)e.Sound, out var g1Streams))
                {
                    sndiG1.Entries_SNDS = g1Streams;
                    modified = true;
                }
                break;

            case AssetSNDI_GCN_V2 sndiG2:
                if (allSndiIds is { Count: > 0 })
                {
                    if (sndiG2.Entry_Sounds != null &&
                        TryFilterArray(sndiG2.Entry_Sounds.SampleHeader, allSndiIds, static e => (uint)e.Sound, out var g2Samples))
                    {
                        sndiG2.Entry_Sounds.SampleHeader = g2Samples;
                        modified = true;
                    }
                    if (sndiG2.Entries_StreamingSounds != null &&
                        TryFilterArray(
                            sndiG2.Entries_StreamingSounds,
                            allSndiIds,
                            static e => e?.SampleHeader is { Length: > 0 } ? (uint)e.SampleHeader[0].Sound : 0u,
                            out var g2Streams,
                            static e => e?.SampleHeader is { Length: > 0 }))
                    {
                        sndiG2.Entries_StreamingSounds = g2Streams;
                        modified = true;
                    }
                }
                break;

            case AssetSNDI_XBOX sndiX:
                if (effectIds is { Count: > 0 } && TryFilterArray(sndiX.Entries_SND, effectIds, static e => (uint)e.Sound, out var xEffects))
                {
                    sndiX.Entries_SND = xEffects;
                    modified = true;
                }
                if (streamIds is { Count: > 0 } && TryFilterArray(sndiX.Entries_SNDS, streamIds, static e => (uint)e.Sound, out var xStreams))
                {
                    sndiX.Entries_SNDS = xStreams;
                    modified = true;
                }
                break;

            case AssetSNDI_PS2 sndiP:
                if (effectIds is { Count: > 0 } && TryFilterArray(sndiP.Entries_SND, effectIds, static e => (uint)e.SoundAssetID, out var pEffects))
                {
                    sndiP.Entries_SND = pEffects;
                    modified = true;
                }
                if (streamIds is { Count: > 0 } && TryFilterArray(sndiP.Entries_SNDS, streamIds, static e => (uint)e.SoundAssetID, out var pStreams))
                {
                    sndiP.Entries_SNDS = pStreams;
                    modified = true;
                }
                break;
        }

        return modified;
    }

    private static bool TryFilterArray<T>(
        T[] source,
        HashSet<uint> idsToRemove,
        Func<T, uint> idSelector,
        out T[] filtered,
        Func<T, bool> canMatch = null)
    {
        if (source == null || source.Length == 0 || idsToRemove == null || idsToRemove.Count == 0)
        {
            filtered = source;
            return false;
        }

        int keepCount = 0;
        for (int i = 0; i < source.Length; i++)
        {
            T item = source[i];
            bool remove = item != null && (canMatch == null || canMatch(item)) && idsToRemove.Contains(idSelector(item));
            if (!remove)
                keepCount++;
        }

        if (keepCount == source.Length)
        {
            filtered = source;
            return false;
        }

        if (keepCount == 0)
        {
            filtered = [];
            return true;
        }

        var result = new T[keepCount];
        int writeIndex = 0;
        for (int i = 0; i < source.Length; i++)
        {
            T item = source[i];
            bool remove = item != null && (canMatch == null || canMatch(item)) && idsToRemove.Contains(idSelector(item));
            if (!remove)
                result[writeIndex++] = item;
        }

        filtered = result;
        return true;
    }

    public byte[] GetHeaderFromSoundInfo(uint assetID, AssetType assetType)
    {
        foreach (AssetHost host in SoundInfoHosts)
        {
            if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
            {
                if (EvilHopSoundInfoAdapter.TryGetHeaderBytes(evilSndi, host.Game, host.Platform, assetID, assetType, out byte[] header))
                    return header;
                continue;
            }

            if (host.LegacyAsset == null || !host.LegacyAsset.HasReference(assetID))
                continue;

            switch (host.LegacyAsset)
            {
                case AssetSNDI_GCN_V1 SNDI_G1:
                    return SNDI_G1.GetHeader(assetID, assetType);
                case AssetSNDI_GCN_V2 SNDI_G2:
                    return SNDI_G2.GetHeader(assetID);
                case AssetSNDI_XBOX SNDI_X:
                    return SNDI_X.GetHeader(assetID, assetType);
                case AssetSNDI_PS2 SNDI_P:
                    return SNDI_P.GetHeader(assetID, assetType);
            }
        }

        throw new Exception("Error: could not find SNDI asset which contains this sound in this archive.");
    }

    internal SoundHeaderIndex CreateHeaderIndex()
    {
        var soundInfoHosts = new List<AssetHost>();
        foreach (AssetHost host in assetRepository.Hosts)
        {
            if (host.AssetType == AssetType.SoundInfo)
                soundInfoHosts.Add(host);
        }

        if (soundInfoHosts.Count == 0)
            return SoundHeaderIndex.Empty;

        var effectHeaders = new Dictionary<uint, SoundHeaderEntry>();
        var streamHeaders = new Dictionary<uint, SoundHeaderEntry>();

        // Populate in reverse host order so first-host-wins semantics are preserved
        // while each host still applies its own internal precedence rules.
        for (int h = soundInfoHosts.Count - 1; h >= 0; h--)
        {
            AssetHost host = soundInfoHosts[h];
            if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
            {
                EvilHopSoundInfoAdapter.PopulateHeaderIndex(evilSndi, host.Game, host.Platform, effectHeaders, streamHeaders);
                continue;
            }

            switch (host.LegacyAsset)
            {
                case AssetSNDI_GCN_V1 sndiG1:
                    PopulateLegacyGcnV1Index(sndiG1, effectHeaders, streamHeaders);
                    break;
                case AssetSNDI_GCN_V2 sndiG2:
                    PopulateLegacyGcnV2Index(sndiG2, effectHeaders, streamHeaders);
                    break;
                case AssetSNDI_XBOX sndiXbox:
                    PopulateLegacyXboxIndex(sndiXbox, effectHeaders, streamHeaders);
                    break;
                case AssetSNDI_PS2 sndiPs2:
                    PopulateLegacyPs2Index(sndiPs2, effectHeaders, streamHeaders);
                    break;
            }
        }

        return new SoundHeaderIndex(effectHeaders, streamHeaders);
    }

    private static void PopulateLegacyGcnV1Index(
        AssetSNDI_GCN_V1 sndi,
        Dictionary<uint, SoundHeaderEntry> effectHeaders,
        Dictionary<uint, SoundHeaderEntry> streamHeaders)
    {
        // Legacy AssetSNDI_GCN_V1.GetHeader uses first-match wins within each array,
        // with primary (Entries_SND / Entries_SNDS) overriding Entries_Sound_CIN.
        if (sndi.Entries_Sound_CIN != null)
        {
            for (int i = sndi.Entries_Sound_CIN.Length - 1; i >= 0; i--)
            {
                var entry = sndi.Entries_Sound_CIN[i];
                if (entry == null)
                    continue;

                var headerEntry = SoundHeaderEntry.FromLegacyGcnV1(entry);
                effectHeaders[entry.Sound] = headerEntry;
                streamHeaders[entry.Sound] = headerEntry;
            }
        }

        if (sndi.Entries_SND != null)
        {
            for (int i = sndi.Entries_SND.Length - 1; i >= 0; i--)
            {
                var entry = sndi.Entries_SND[i];
                if (entry != null)
                    effectHeaders[entry.Sound] = SoundHeaderEntry.FromLegacyGcnV1(entry);
            }
        }

        if (sndi.Entries_SNDS != null)
        {
            for (int i = sndi.Entries_SNDS.Length - 1; i >= 0; i--)
            {
                var entry = sndi.Entries_SNDS[i];
                if (entry != null)
                    streamHeaders[entry.Sound] = SoundHeaderEntry.FromLegacyGcnV1(entry);
            }
        }
    }

    private static void PopulateLegacyGcnV2Index(
        AssetSNDI_GCN_V2 sndi,
        Dictionary<uint, SoundHeaderEntry> effectHeaders,
        Dictionary<uint, SoundHeaderEntry> streamHeaders)
    {
        // Legacy AssetSNDI_GCN_V2.GetHeader uses first-match wins across GetAllEntries().
        List<FSB3_File> allEntries = sndi.GetAllEntries();
        for (int b = allEntries.Count - 1; b >= 0; b--)
        {
            var fsb = allEntries[b];
            if (fsb?.SampleHeader == null)
                continue;

            for (int i = fsb.SampleHeader.Length - 1; i >= 0; i--)
            {
                var sample = fsb.SampleHeader[i];
                if (sample == null)
                    continue;

                var headerEntry = SoundHeaderEntry.FromLegacyGcnV2(fsb.Header, sample);
                effectHeaders[sample.Sound] = headerEntry;
                streamHeaders[sample.Sound] = headerEntry;
            }
        }
    }

    private static void PopulateLegacyXboxIndex(
        AssetSNDI_XBOX sndi,
        Dictionary<uint, SoundHeaderEntry> effectHeaders,
        Dictionary<uint, SoundHeaderEntry> streamHeaders)
    {
        // Legacy AssetSNDI_XBOX.GetHeader uses last-match wins within each array,
        // with primary (Entries_SND / Entries_SNDS) overriding Entries_Sound_CIN.
        if (sndi.Entries_Sound_CIN != null)
        {
            for (int i = 0; i < sndi.Entries_Sound_CIN.Length; i++)
            {
                var entry = sndi.Entries_Sound_CIN[i];
                if (entry == null)
                    continue;

                var headerEntry = SoundHeaderEntry.FromLegacyXbox(entry);
                effectHeaders[entry.Sound] = headerEntry;
                streamHeaders[entry.Sound] = headerEntry;
            }
        }

        if (sndi.Entries_SND != null)
        {
            for (int i = 0; i < sndi.Entries_SND.Length; i++)
            {
                var entry = sndi.Entries_SND[i];
                if (entry != null)
                    effectHeaders[entry.Sound] = SoundHeaderEntry.FromLegacyXbox(entry);
            }
        }

        if (sndi.Entries_SNDS != null)
        {
            for (int i = 0; i < sndi.Entries_SNDS.Length; i++)
            {
                var entry = sndi.Entries_SNDS[i];
                if (entry != null)
                    streamHeaders[entry.Sound] = SoundHeaderEntry.FromLegacyXbox(entry);
            }
        }
    }

    private static void PopulateLegacyPs2Index(
        AssetSNDI_PS2 sndi,
        Dictionary<uint, SoundHeaderEntry> effectHeaders,
        Dictionary<uint, SoundHeaderEntry> streamHeaders)
    {
        // Legacy AssetSNDI_PS2.GetHeader uses first-match wins within Entries_SND / Entries_SNDS.
        if (sndi.Entries_SND != null)
        {
            for (int i = sndi.Entries_SND.Length - 1; i >= 0; i--)
            {
                var entry = sndi.Entries_SND[i];
                if (entry != null)
                    effectHeaders[entry.SoundAssetID] = SoundHeaderEntry.FromLegacyPs2(entry);
            }
        }

        if (sndi.Entries_SNDS != null)
        {
            for (int i = sndi.Entries_SNDS.Length - 1; i >= 0; i--)
            {
                var entry = sndi.Entries_SNDS[i];
                if (entry != null)
                    streamHeaders[entry.SoundAssetID] = SoundHeaderEntry.FromLegacyPs2(entry);
            }
        }
    }

    public byte[] GetCompleteSoundData(uint assetID, AssetType assetType, byte[] previousData)
    {
        foreach (AssetHost host in SoundInfoHosts)
        {
            if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
            {
                if (EvilHopSoundInfoAdapter.TryAssembleCompleteSoundData(evilSndi, host.Game, host.Platform, assetID, assetType, previousData, out byte[] completeData))
                    return completeData;
                continue;
            }

            if (host.LegacyAsset == null || !host.LegacyAsset.HasReference(assetID))
                continue;

            switch (host.LegacyAsset)
            {
                case AssetSNDI_GCN_V1 SNDI_G1:
                    return AssembleCompleteSoundData(SNDI_G1.GetHeader(assetID, assetType), previousData);
                case AssetSNDI_GCN_V2 SNDI_G2:
                    return AssembleCompleteSoundData(SNDI_G2.GetHeader(assetID), previousData);
                case AssetSNDI_XBOX SNDI_X:
                    return AssembleCompleteSoundData(SNDI_X.GetHeader(assetID, assetType), previousData);
                case AssetSNDI_PS2 SNDI_P:
                    return AssembleCompleteSoundData(SNDI_P.GetHeader(assetID, assetType), previousData);
            }
        }

        throw new Exception("Error: could not find SNDI asset which contains this sound in this archive.");
    }

    internal static byte[] AssembleCompleteSoundData(byte[] header, byte[] previousData)
    {
        int headerLength = header?.Length ?? 0;
        int dataLength = previousData?.Length ?? 0;
        int totalLength = checked(headerLength + dataLength);
        byte[] result = new byte[totalLength];

        if (headerLength > 0)
            Buffer.BlockCopy(header, 0, result, 0, headerLength);

        if (dataLength > 0)
            Buffer.BlockCopy(previousData, 0, result, headerLength, dataLength);

        PatchRiffChunkSizeIfNeeded(result);
        return result;
    }

    internal static void PatchRiffChunkSizeIfNeeded(byte[] data)
    {
        if (data.Length >= 8 &&
            data[0] == (byte)'R' &&
            data[1] == (byte)'I' &&
            data[2] == (byte)'F' &&
            data[3] == (byte)'F')
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4, 4), data.Length - 8);
        }
    }
}

internal readonly struct SoundHeaderEntry
{
    private enum EntryKind : byte
    {
        EvilHopHeader = 1,
        EvilHopGcnV2 = 2,
        LegacyGcnV1 = 3,
        LegacyGcnV2 = 4,
        LegacyXbox = 5,
        LegacyPs2 = 6
    }

    private readonly EntryKind kind;
    private readonly object primary;
    private readonly object secondary;
    private readonly uint bankVersion;
    private readonly SoundInfoAsset.BankMode bankMode;

    private SoundHeaderEntry(
        EntryKind kind,
        object primary,
        object secondary = null,
        uint bankVersion = 0,
        SoundInfoAsset.BankMode bankMode = default)
    {
        this.kind = kind;
        this.primary = primary;
        this.secondary = secondary;
        this.bankVersion = bankVersion;
        this.bankMode = bankMode;
    }

    public static SoundHeaderEntry FromEvilHopHeader(SoundInfoAsset.SoundHeader header) =>
        new(EntryKind.EvilHopHeader, header);

    public static SoundHeaderEntry FromEvilHopGcnV2(
        uint bankVersion,
        SoundInfoAsset.BankMode bankMode,
        SoundInfoAsset.Sample sample) =>
        new(EntryKind.EvilHopGcnV2, sample, bankVersion: bankVersion, bankMode: bankMode);

    public static SoundHeaderEntry FromLegacyGcnV1(EntrySoundInfo_GCN_V1 entry) =>
        new(EntryKind.LegacyGcnV1, entry);

    public static SoundHeaderEntry FromLegacyGcnV2(FSB3_Header header, FSB3_SampleHeader sample) =>
        new(EntryKind.LegacyGcnV2, header, sample);

    public static SoundHeaderEntry FromLegacyXbox(EntrySoundInfo_XBOX entry) =>
        new(EntryKind.LegacyXbox, entry);

    public static SoundHeaderEntry FromLegacyPs2(EntrySoundInfo_PS2 entry) =>
        new(EntryKind.LegacyPs2, entry);

    public byte[] SerializeHeader() => kind switch
    {
        EntryKind.EvilHopHeader => EvilHopSoundInfoAdapter.TrySerializeHeader((SoundInfoAsset.SoundHeader)primary, out byte[] bytes)
            ? bytes
            : throw new InvalidOperationException("Unsupported EvilHop sound header type."),
        EntryKind.EvilHopGcnV2 => EvilHopSoundInfoAdapter.SerializeGcnV2Header(bankVersion, bankMode, (SoundInfoAsset.Sample)primary),
        EntryKind.LegacyGcnV1 => ((EntrySoundInfo_GCN_V1)primary).SoundHeader,
        EntryKind.LegacyGcnV2 => new GcnV2SoundWrapper((FSB3_Header)primary, (FSB3_SampleHeader)secondary).Serialize(),
        EntryKind.LegacyXbox => SerializeLegacyXboxHeader((EntrySoundInfo_XBOX)primary),
        EntryKind.LegacyPs2 => ((EntrySoundInfo_PS2)primary).SoundHeader,
        _ => throw new InvalidOperationException("Invalid sound header entry.")
    };

    public byte[] AssembleCompleteSoundData(byte[] previousData)
    {
        switch (kind)
        {
            case EntryKind.EvilHopHeader:
                if (EvilHopSoundInfoAdapter.TryAssembleHeaderCompleteSoundData((SoundInfoAsset.SoundHeader)primary, previousData, out byte[] completeData))
                    return completeData;
                throw new InvalidOperationException("Unsupported EvilHop sound header type.");

            case EntryKind.EvilHopGcnV2:
                return EvilHopSoundInfoAdapter.AssembleGcnV2CompleteSoundData(
                    bankVersion,
                    bankMode,
                    (SoundInfoAsset.Sample)primary,
                    previousData);

            case EntryKind.LegacyXbox:
            {
                var entry = (EntrySoundInfo_XBOX)primary;
                int headerLength = EvilHopSoundInfoAdapter.GetXboxWaveHeaderLength(entry.wFormatTag);
                int dataLength = previousData?.Length ?? 0;
                int totalLength = checked(headerLength + dataLength);
                byte[] result = new byte[totalLength];
                EvilHopSoundInfoAdapter.WriteXboxWaveHeader(entry, result.AsSpan(0, headerLength));
                if (dataLength > 0)
                    Buffer.BlockCopy(previousData, 0, result, headerLength, dataLength);
                SoundManager.PatchRiffChunkSizeIfNeeded(result);
                return result;
            }

            case EntryKind.LegacyGcnV2:
            {
                byte[] headerBytes = new GcnV2SoundWrapper((FSB3_Header)primary, (FSB3_SampleHeader)secondary).Serialize();
                if (previousData == null || previousData.Length == 0)
                {
                    SoundManager.PatchRiffChunkSizeIfNeeded(headerBytes);
                    return headerBytes;
                }
                return SoundManager.AssembleCompleteSoundData(headerBytes, previousData);
            }

            case EntryKind.LegacyGcnV1:
                return SoundManager.AssembleCompleteSoundData(((EntrySoundInfo_GCN_V1)primary).SoundHeader, previousData);

            case EntryKind.LegacyPs2:
                return SoundManager.AssembleCompleteSoundData(((EntrySoundInfo_PS2)primary).SoundHeader, previousData);

            default:
                throw new InvalidOperationException("Invalid sound header entry.");
        }
    }

    private static byte[] SerializeLegacyXboxHeader(EntrySoundInfo_XBOX entry)
    {
        byte[] buffer = new byte[EvilHopSoundInfoAdapter.GetXboxWaveHeaderLength(entry.wFormatTag)];
        EvilHopSoundInfoAdapter.WriteXboxWaveHeader(entry, buffer);
        return buffer;
    }
}

internal sealed class SoundHeaderIndex
{
    public static SoundHeaderIndex Empty { get; } = new(new Dictionary<uint, SoundHeaderEntry>(0), new Dictionary<uint, SoundHeaderEntry>(0));

    private readonly Dictionary<uint, SoundHeaderEntry> effectHeaders;
    private readonly Dictionary<uint, SoundHeaderEntry> streamHeaders;

    internal SoundHeaderIndex(
        Dictionary<uint, SoundHeaderEntry> effectHeaders,
        Dictionary<uint, SoundHeaderEntry> streamHeaders)
    {
        this.effectHeaders = effectHeaders;
        this.streamHeaders = streamHeaders;
    }

    public int EffectCount => effectHeaders.Count;

    public int StreamCount => streamHeaders.Count;

    public bool TryGetHeaderBytes(uint assetID, AssetType assetType, out byte[] headerBytes)
    {
        var map = assetType == AssetType.Sound ? effectHeaders : streamHeaders;
        if (map.TryGetValue(assetID, out SoundHeaderEntry entry))
        {
            headerBytes = entry.SerializeHeader();
            return true;
        }

        headerBytes = null;
        return false;
    }

    public byte[] GetHeader(uint assetID, AssetType assetType)
    {
        if (TryGetHeaderBytes(assetID, assetType, out byte[] headerBytes))
            return headerBytes;

        throw new Exception("Error: could not find SNDI asset which contains this sound in this archive.");
    }

    public byte[] GetCompleteSoundData(uint assetID, AssetType assetType, byte[] previousData)
    {
        var map = assetType == AssetType.Sound ? effectHeaders : streamHeaders;
        if (map.TryGetValue(assetID, out SoundHeaderEntry entry))
            return entry.AssembleCompleteSoundData(previousData);

        throw new Exception("Error: could not find SNDI asset which contains this sound in this archive.");
    }
}