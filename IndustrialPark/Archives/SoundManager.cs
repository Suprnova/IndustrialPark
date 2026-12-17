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

    public void AddToSoundInfo(AssetSound sound)
    {
        ArgumentNullException.ThrowIfNull(sound);

        var tableManager = new TableAssetManager(session, assetRepository, layerRepository);
        AssetHost soundInfoHost = tableManager.GetSNDIHost(create: true);

        if (soundInfoHost.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
        {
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

                soundInfoHost.NotifyAssetChanged(false);
                sound.InvokePropertyChanged(false);
                break;
            case AssetSNDI_GCN_V2 SNDI_G2:
                SNDI_G2.AddEntry(sound.Data, sound.assetID, sound.assetType);
                sound.Data = [];

                soundInfoHost.NotifyAssetChanged(false);
                sound.InvokePropertyChanged(false);
                break;
            case AssetSNDI_XBOX SNDI_X:
                SNDI_X.AddEntry(sound.Data, sound.assetID, sound.assetType, out finalData);
                sound.Data = finalData;

                soundInfoHost.NotifyAssetChanged(false);
                sound.InvokePropertyChanged(false);
                break;
            case AssetSNDI_PS2 SNDI_P:
                var data = sound.Data;
                VagUtility.VagHeaderToLittleEndian(ref data);
                SNDI_P.AddEntry(data, sound.assetID, sound.assetType, out finalData);
                sound.Data = finalData;

                soundInfoHost.NotifyAssetChanged(false);
                sound.InvokePropertyChanged(false);
                break;
            default:
                throw new Exception("Unable to add sound: Sound Info asset not found");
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