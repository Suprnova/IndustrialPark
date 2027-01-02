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

        throw new Exception("Unable to add sound: Sound Info asset not found");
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
                if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi) &&
                    EvilHopSoundInfoAdapter.RemoveEntry(evilSndi, host.Game, host.Platform, assetID, assetType))
                {
                    host.NotifyAssetChanged(false);
                }
            }
        }

        if (jawHosts != null)
        {
            for (int i = 0; i < jawHosts.Count; i++)
            {
                AssetHost host = jawHosts[i];
                if (host.TryGetEvilHopAsset(out JawDataTableAsset evilJaw) &&
                    RemoveEvilHopJawEntry(evilJaw, assetID))
                {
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
                if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi) &&
                    EvilHopSoundInfoAdapter.RemoveEntries(
                        evilSndi,
                        host.Game,
                        host.Platform,
                        effectIds,
                        streamIds,
                        allSndiIds))
                {
                    (modifiedSndiHosts ??= []).Add(host);
                }
            }
        }

        if (jawHosts != null)
        {
            var jawIds = state.PendingRemovedJawIds;
            for (int i = 0; i < jawHosts.Count; i++)
            {
                AssetHost host = jawHosts[i];
                if (host.TryGetEvilHopAsset(out JawDataTableAsset evilJaw) &&
                    RemoveEvilHopJawEntries(evilJaw, jawIds))
                {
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

    public byte[] GetHeaderFromSoundInfo(uint assetID, AssetType assetType)
    {
        foreach (AssetHost host in SoundInfoHosts)
        {
            if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi) &&
                EvilHopSoundInfoAdapter.TryGetHeaderBytes(evilSndi, host.Game, host.Platform, assetID, assetType, out byte[] header))
            {
                return header;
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
                EvilHopSoundInfoAdapter.PopulateHeaderIndex(evilSndi, host.Game, host.Platform, effectHeaders, streamHeaders);
        }

        return new SoundHeaderIndex(effectHeaders, streamHeaders);
    }

    public byte[] GetCompleteSoundData(uint assetID, AssetType assetType, byte[] previousData)
    {
        foreach (AssetHost host in SoundInfoHosts)
        {
            if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi) &&
                EvilHopSoundInfoAdapter.TryAssembleCompleteSoundData(evilSndi, host.Game, host.Platform, assetID, assetType, previousData, out byte[] completeData))
            {
                return completeData;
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
        EvilHopGcnV2 = 2
    }

    private readonly EntryKind kind;
    private readonly object primary;
    private readonly uint bankVersion;
    private readonly SoundInfoAsset.BankMode bankMode;

    private SoundHeaderEntry(
        EntryKind kind,
        object primary,
        uint bankVersion = 0,
        SoundInfoAsset.BankMode bankMode = default)
    {
        this.kind = kind;
        this.primary = primary;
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

    public byte[] SerializeHeader() => kind switch
    {
        EntryKind.EvilHopHeader => EvilHopSoundInfoAdapter.TrySerializeHeader((SoundInfoAsset.SoundHeader)primary, out byte[] bytes)
            ? bytes
            : throw new InvalidOperationException("Unsupported EvilHop sound header type."),
        EntryKind.EvilHopGcnV2 => EvilHopSoundInfoAdapter.SerializeGcnV2Header(bankVersion, bankMode, (SoundInfoAsset.Sample)primary),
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

            default:
                throw new InvalidOperationException("Invalid sound header entry.");
        }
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