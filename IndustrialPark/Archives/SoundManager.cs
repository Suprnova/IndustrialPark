using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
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

        if (state.HasAddedSounds && IsSoundInfoHostLive(state.SoundInfoHost))
        {
            if (state.EvilHopSoundInfo != null)
                EvilHopSoundInfoAdapter.NormalizeEntryOrder(state.EvilHopSoundInfo, session.Game, session.Platform);

            state.SoundInfoHost.NotifyAssetChanged(false);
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

        var soundInfoHosts = SoundInfoHosts.Where(host => host.HasReference(assetID)).ToList();
        foreach (AssetHost host in soundInfoHosts)
        {
            if (host.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
            {
                EvilHopSoundInfoAdapter.RemoveEntry(evilSndi, host.Game, host.Platform, assetID, assetType);
                host.NotifyAssetChanged(false);
                continue;
            }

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

        var jawHosts = JawDataHosts.Where(host => host.HasReference(assetID)).ToList();
        foreach (AssetHost host in jawHosts)
        {
            if (host.TryGetEvilHopAsset(out JawDataTableAsset evilJaw))
            {
                var toRemove = evilJaw.Entries.Where(e => e.SoundId.Value == assetID).ToList();
                foreach (var entry in toRemove)
                    evilJaw.Entries.Remove(entry);

                if (toRemove.Count > 0)
                    host.NotifyAssetChanged(false);
            }
            else if (host.TryGetLegacyAsset(out AssetJAW legacyJaw))
            {
                legacyJaw.RemoveEntry(assetID);
                host.NotifyAssetChanged(false);
            }
        }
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

    public byte[] GetCompleteSoundData(uint assetID, AssetType assetType, byte[] previousData)
    {
        List<byte> file = [.. GetHeaderFromSoundInfo(assetID, assetType), .. (previousData ?? [])];

        if (file.Count >= 8 && new string([(char)file[0], (char)file[1], (char)file[2], (char)file[3]]) == "RIFF")
        {
            byte[] chunkSizeArr = BitConverter.GetBytes(file.Count - 8);

            file[4] = chunkSizeArr[0];
            file[5] = chunkSizeArr[1];
            file[6] = chunkSizeArr[2];
            file[7] = chunkSizeArr[3];
        }

        return file.ToArray();
    }
}