using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;

namespace IndustrialPark.Archives;

/// <summary>
/// Host-native operations and legacy entry conversions for EvilHop <see cref="SoundInfoAsset"/>
/// across PlayStation 2 (VAG), Xbox (WAVE/PCM/ADPCM), GameCube V1 (DSP), and GameCube V2 (FSB3).
/// </summary>
internal static class EvilHopSoundInfoAdapter
{
    public static bool IsGcnV2(GameVersion game, Platform platform) =>
        platform == Platform.GameCube && game >= GameVersion.Incredibles;

    public static bool IsGcnV1(GameVersion game, Platform platform) =>
        platform == Platform.GameCube && game < GameVersion.Incredibles;

    public static void NormalizeEntryOrder(SoundInfoAsset soundInfo, GameVersion game, Platform platform)
    {
        ArgumentNullException.ThrowIfNull(soundInfo);

        if (platform == Platform.PlayStation2)
        {
            SortSoundHeaders(soundInfo.Effects);
            SortSoundHeaders(soundInfo.Streams);
        }
        else if (IsGcnV2(game, platform))
        {
            if (soundInfo.Sounds.Count <= 1)
                return;

            var sorted = soundInfo.Sounds.OrderBy(s => s.SoundAssetId.Value).ToList();
            soundInfo.Sounds.Clear();
            foreach (var s in sorted)
                soundInfo.Sounds.Add(s);
        }
    }

    public static void AddEntry(
        SoundInfoAsset soundInfo,
        GameVersion game,
        Platform platform,
        AssetSound sound)
    {
        ArgumentNullException.ThrowIfNull(soundInfo);
        ArgumentNullException.ThrowIfNull(sound);

        if (IsGcnV1(game, platform))
        {
            AddGcnV1Entry(soundInfo, sound);
        }
        else if (IsGcnV2(game, platform))
        {
            AddGcnV2Entry(soundInfo, game, sound);
        }
        else if (platform == Platform.Xbox)
        {
            AddXboxEntry(soundInfo, sound);
        }
        else if (platform == Platform.PlayStation2)
        {
            AddPs2Entry(soundInfo, game, sound);
        }
        else
        {
            throw new Exception($"Unable to add sound: unsupported SoundInfo platform '{platform}'.");
        }
    }

    public static bool RemoveEntry(
        SoundInfoAsset soundInfo,
        GameVersion game,
        Platform platform,
        uint assetId,
        AssetType assetType)
    {
        ArgumentNullException.ThrowIfNull(soundInfo);

        if (IsGcnV2(game, platform))
            return RemoveGcnV2Entry(soundInfo, assetId);

        var target = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        bool removed = RemoveHeadersById(target, assetId);

        if (!removed && soundInfo.Sounds.Count > 0)
            removed = RemoveGcnV2Entry(soundInfo, assetId);

        return removed;
    }

    public static bool TryGetHeaderBytes(
        SoundInfoAsset soundInfo,
        GameVersion game,
        Platform platform,
        uint assetId,
        AssetType assetType,
        out byte[] headerBytes)
    {
        ArgumentNullException.ThrowIfNull(soundInfo);

        if (IsGcnV2(game, platform) || (soundInfo.Sounds.Count > 0 && soundInfo.Effects.Count == 0 && soundInfo.Streams.Count == 0))
            return TryGetGcnV2HeaderBytes(soundInfo, assetId, out headerBytes);

        var primary = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        SoundInfoAsset.SoundHeader header = FindLastHeader(primary, assetId)
            ?? FindLastHeader(soundInfo.Cutscenes, assetId);

        if (header == null)
        {
            headerBytes = null;
            return false;
        }

        headerBytes = header switch
        {
            SoundInfoAsset.DspHeader dsp => SerializeDspHeader(dsp),
            SoundInfoAsset.WaveHeader wave => SerializeXboxWaveHeader(wave),
            SoundInfoAsset.VagHeader vag => SerializeVagHeader(vag),
            _ => null
        };

        return headerBytes != null;
    }

    public static EntrySoundInfo_PS2 GetPs2Entry(SoundInfoAsset soundInfo, uint assetId, AssetType assetType)
    {
        var list = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        if (FindLastHeader(list, assetId) is not SoundInfoAsset.VagHeader vag)
            throw new Exception($"Error: Sound Info asset does not contain {assetType} sound header for asset [{assetId:X8}]");

        return ToLegacyPs2Entry(vag);
    }

    public static void SetPs2Entry(SoundInfoAsset soundInfo, EntrySoundInfo_PS2 entry, AssetType assetType)
    {
        var list = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].SoundAssetId.Value == entry.SoundAssetID)
            {
                list[i] = FromLegacyPs2Entry(entry);
                return;
            }
        }
    }

    public static EntrySoundInfo_XBOX GetXboxEntry(SoundInfoAsset soundInfo, uint assetId, AssetType assetType)
    {
        var list = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        var header = FindLastHeader(list, assetId) ?? FindLastHeader(soundInfo.Cutscenes, assetId);
        if (header is not SoundInfoAsset.WaveHeader wave)
            throw new Exception($"Error: Sound Info asset does not contain {assetType} sound header for asset [{assetId:X8}]");

        return ToLegacyXboxEntry(wave);
    }

    public static void SetXboxEntry(SoundInfoAsset soundInfo, EntrySoundInfo_XBOX entry, AssetType assetType)
    {
        var list = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].SoundAssetId.Value == entry.Sound)
            {
                list[i] = FromLegacyXboxEntry(entry);
                return;
            }
        }

        for (int i = 0; i < soundInfo.Cutscenes.Count; i++)
        {
            if (soundInfo.Cutscenes[i].SoundAssetId.Value == entry.Sound)
            {
                soundInfo.Cutscenes[i] = FromLegacyXboxEntry(entry);
                return;
            }
        }
    }

    public static EntrySoundInfo_GCN_V1 GetGcnV1Entry(SoundInfoAsset soundInfo, uint assetId, AssetType assetType)
    {
        var list = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        var header = FindLastHeader(list, assetId) ?? FindLastHeader(soundInfo.Cutscenes, assetId);
        if (header is not SoundInfoAsset.DspHeader dsp)
            throw new Exception($"Error: Sound Info asset does not contain {assetType} sound header for asset [{assetId:X8}]");

        return ToLegacyGcnV1Entry(dsp);
    }

    public static void SetGcnV1Entry(SoundInfoAsset soundInfo, EntrySoundInfo_GCN_V1 entry, AssetType assetType)
    {
        var list = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].SoundAssetId.Value == entry.Sound)
            {
                list[i] = FromLegacyGcnV1Entry(entry);
                return;
            }
        }

        for (int i = 0; i < soundInfo.Cutscenes.Count; i++)
        {
            if (soundInfo.Cutscenes[i].SoundAssetId.Value == entry.Sound)
            {
                soundInfo.Cutscenes[i] = FromLegacyGcnV1Entry(entry);
                return;
            }
        }
    }

    public static FSB3_SampleHeader GetGcnV2Entry(SoundInfoAsset soundInfo, uint assetId)
    {
        SoundInfoAsset.Sound soundEntry = null;
        foreach (var candidate in soundInfo.Sounds)
        {
            if (candidate.SoundAssetId.Value == assetId)
                soundEntry = candidate;
        }

        if (soundEntry == null
            || soundEntry.SoundBankIndex >= soundInfo.SoundBanks.Count
            || soundEntry.SampleIndex >= soundInfo.SoundBanks[soundEntry.SoundBankIndex].Samples.Count)
        {
            throw new Exception($"Error: Sound Info asset does not contain sound header for asset [{assetId:X8}]");
        }

        var sample = soundInfo.SoundBanks[soundEntry.SoundBankIndex].Samples[soundEntry.SampleIndex];
        return ToLegacyFsb3SampleHeader(soundEntry, sample);
    }

    public static void SetGcnV2Entry(SoundInfoAsset soundInfo, FSB3_SampleHeader entry)
    {
        for (int i = 0; i < soundInfo.Sounds.Count; i++)
        {
            var soundEntry = soundInfo.Sounds[i];
            if (soundEntry.SoundAssetId.Value != entry.Sound)
                continue;

            if (soundEntry.SoundBankIndex >= soundInfo.SoundBanks.Count)
                return;

            var bank = soundInfo.SoundBanks[soundEntry.SoundBankIndex];
            if (soundEntry.SampleIndex >= bank.Samples.Count)
                return;

            soundEntry.Flags = (SoundInfoAsset.Sound.Identity)entry.uFlags;
            soundEntry.SoundInfoIndex = entry.uSoundInfoIndex;

            var sample = bank.Samples[soundEntry.SampleIndex];
            ApplyLegacyFsb3SampleHeader(sample, entry);
            bank.Padding = ImmutableArray<byte>.Empty;
            return;
        }
    }

    private static void AddGcnV1Entry(SoundInfoAsset soundInfo, AssetSound sound)
    {
        var target = sound.assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        RemoveHeadersById(target, sound.assetID);

        using var reader = EndianIO.CreateReader(sound.Data, Endianness.Big);
        var legacyEntry = new EntrySoundInfo_GCN_V1(reader)
        {
            Sound = sound.assetID
        };

        target.Add(FromLegacyGcnV1Entry(legacyEntry));
        sound.Data = sound.Data.Skip(0x60).ToArray();
    }

    private static void AddGcnV2Entry(SoundInfoAsset soundInfo, GameVersion game, AssetSound sound)
    {
        RemoveGcnV2Entry(soundInfo, sound.assetID);

        using var ms = new MemoryStream(sound.Data ?? [], writable: false);
        var incomingBank = SoundInfoAsset.SoundBank.Load(ms);
        if (incomingBank.Samples.Count == 0)
            throw new Exception("Error reading FSB3 file: sound bank contains no samples.");

        var sample = incomingBank.Samples[0];

        if (sound.assetType == AssetType.Sound)
        {
            int effectsBankIndex = FindOrCreateGcnV2EffectsBank(soundInfo, incomingBank);
            var effectsBank = soundInfo.SoundBanks[effectsBankIndex];
            effectsBank.Mode &= ~SoundInfoAsset.BankMode.BasicHeaders;
            effectsBank.Padding = ImmutableArray<byte>.Empty;

            byte sampleIndex = checked((byte)effectsBank.Samples.Count);
            effectsBank.Samples.Add(sample);

            soundInfo.Sounds.Add(new SoundInfoAsset.Sound
            {
                SoundAssetId = new AssetId(sound.assetID),
                Flags = SoundInfoAsset.Sound.Identity.None,
                SampleIndex = sampleIndex,
                SoundBankIndex = checked((byte)effectsBankIndex),
                SoundInfoIndex = 0
            });
        }
        else
        {
            var streamBank = new SoundInfoAsset.SoundBank
            {
                Version = incomingBank.Version,
                Mode = incomingBank.Mode,
                Padding = ImmutableArray<byte>.Empty
            };
            streamBank.Samples.Add(sample);

            byte bankIndex = checked((byte)soundInfo.SoundBanks.Count);
            soundInfo.SoundBanks.Add(streamBank);

            soundInfo.Sounds.Add(new SoundInfoAsset.Sound
            {
                SoundAssetId = new AssetId(sound.assetID),
                Flags = SoundInfoAsset.Sound.Identity.Streaming,
                SampleIndex = 0,
                SoundBankIndex = bankIndex,
                SoundInfoIndex = 0
            });
        }

        NormalizeEntryOrder(soundInfo, game, Platform.GameCube);
        sound.Data = [];
    }

    private static int FindOrCreateGcnV2EffectsBank(SoundInfoAsset soundInfo, SoundInfoAsset.SoundBank incomingBank)
    {
        if (soundInfo.SoundBanks.Count > 0)
        {
            bool bank0HasStreaming = soundInfo.Sounds.Any(s =>
                s.SoundBankIndex == 0 && (s.Flags & SoundInfoAsset.Sound.Identity.Streaming) != 0);
            if (!bank0HasStreaming)
                return 0;
        }

        var effectsBank = new SoundInfoAsset.SoundBank
        {
            Version = incomingBank.Version != 0 ? incomingBank.Version : 196609u,
            Mode = incomingBank.Mode & ~SoundInfoAsset.BankMode.BasicHeaders,
            Padding = ImmutableArray<byte>.Empty
        };

        soundInfo.SoundBanks.Insert(0, effectsBank);
        foreach (var existingSound in soundInfo.Sounds)
            existingSound.SoundBankIndex = checked((byte)(existingSound.SoundBankIndex + 1));

        return 0;
    }

    private static bool RemoveGcnV2Entry(SoundInfoAsset soundInfo, uint assetId)
    {
        var matching = soundInfo.Sounds.Where(s => s.SoundAssetId.Value == assetId).ToList();
        if (matching.Count == 0)
            return false;

        foreach (var soundEntry in matching)
        {
            byte bankIndex = soundEntry.SoundBankIndex;
            byte sampleIndex = soundEntry.SampleIndex;
            soundInfo.Sounds.Remove(soundEntry);

            if (bankIndex < soundInfo.SoundBanks.Count)
            {
                var bank = soundInfo.SoundBanks[bankIndex];
                if (sampleIndex < bank.Samples.Count)
                {
                    bank.Samples.RemoveAt(sampleIndex);
                    bank.Padding = ImmutableArray<byte>.Empty;

                    foreach (var other in soundInfo.Sounds)
                    {
                        if (other.SoundBankIndex == bankIndex && other.SampleIndex > sampleIndex)
                            other.SampleIndex = (byte)(other.SampleIndex - 1);
                    }
                }

                if (bank.Samples.Count == 0)
                {
                    soundInfo.SoundBanks.RemoveAt(bankIndex);
                    foreach (var other in soundInfo.Sounds)
                    {
                        if (other.SoundBankIndex > bankIndex)
                            other.SoundBankIndex = (byte)(other.SoundBankIndex - 1);
                    }
                }
            }
        }

        return true;
    }

    private static bool TryGetGcnV2HeaderBytes(SoundInfoAsset soundInfo, uint assetId, out byte[] headerBytes)
    {
        foreach (var soundEntry in soundInfo.Sounds)
        {
            if (soundEntry.SoundAssetId.Value != assetId)
                continue;

            if (soundEntry.SoundBankIndex >= soundInfo.SoundBanks.Count)
                break;

            var bank = soundInfo.SoundBanks[soundEntry.SoundBankIndex];
            if (soundEntry.SampleIndex >= bank.Samples.Count)
                break;

            var singleBank = new SoundInfoAsset.SoundBank
            {
                Version = bank.Version,
                Mode = bank.Mode,
                Padding = ImmutableArray<byte>.Empty
            };
            singleBank.Samples.Add(bank.Samples[soundEntry.SampleIndex]);

            using var ms = new MemoryStream();
            singleBank.SaveTo(ms);
            headerBytes = ms.ToArray();
            return true;
        }

        headerBytes = null;
        return false;
    }

    private static void AddXboxEntry(SoundInfoAsset soundInfo, AssetSound sound)
    {
        var target = sound.assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        RemoveHeadersById(target, sound.assetID);

        using var reader = EndianIO.CreateReader(sound.Data, Endianness.Little);
        reader.BaseStream.Position = 0x10;

        int fmtLength = reader.ReadInt32();

        var header = new SoundInfoAsset.WaveHeader
        {
            SoundAssetId = new AssetId(sound.assetID),
            Format = (SoundInfoAsset.WaveHeader.WaveFormat)reader.ReadUInt16(),
            ChannelCount = reader.ReadUInt16(),
            SampleRate = reader.ReadUInt32(),
            AverageBytesPerSecond = reader.ReadUInt32(),
            BlockAlign = reader.ReadUInt16(),
            BitsPerSample = reader.ReadUInt16(),
            Playback = SoundInfoAsset.WaveHeader.PlaybackMode.Once
        };

        if (fmtLength == 0x10)
        {
            header.ExtraSize = 0;
            header.SamplesPerBlock = 0;
        }
        else if (fmtLength == 0x14)
        {
            header.ExtraSize = reader.ReadUInt16();
            header.SamplesPerBlock = reader.ReadUInt16();
        }
        else
        {
            reader.BaseStream.Position = 0x10 + fmtLength;
        }

        reader.BaseStream.Position += 4;
        header.DataSize = reader.ReadUInt32();

        target.Add(header);
        sound.Data = sound.Data.Skip((int)reader.BaseStream.Position).ToArray();
    }

    private static void AddPs2Entry(SoundInfoAsset soundInfo, GameVersion game, AssetSound sound)
    {
        var target = sound.assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        RemoveHeadersById(target, sound.assetID);

        var data = sound.Data;
        VagUtility.VagHeaderToLittleEndian(ref data);

        byte[] headerBytes = data.Take(EntrySoundInfo_PS2.StructSize).ToArray();
        byte[] payload = data.Skip(EntrySoundInfo_PS2.StructSize).ToArray();

        Array.Resize(ref payload, payload.Length - (payload.Length % 16));

        bool has16NullBytes = payload.Take(16).All(b => b == 0);
        if (!has16NullBytes)
        {
            byte[] paddedData = new byte[payload.Length + 16];
            Buffer.BlockCopy(payload, 0, paddedData, 16, payload.Length);
            payload = paddedData;
        }

        if (sound.assetType == AssetType.StreamingSound)
            EntrySoundInfo_PS2.ClearLoopingFlags(ref payload);

        var legacyEntry = new EntrySoundInfo_PS2(headerBytes)
        {
            SoundAssetID = sound.assetID,
            DataSize = (uint)payload.Length
        };

        target.Add(FromLegacyPs2Entry(legacyEntry));
        NormalizeEntryOrder(soundInfo, game, Platform.PlayStation2);
        sound.Data = payload;
    }

    private static bool RemoveHeadersById(ICollection<SoundInfoAsset.SoundHeader> headers, uint assetId)
    {
        var toRemove = headers.Where(h => h.SoundAssetId.Value == assetId).ToList();
        foreach (var item in toRemove)
            headers.Remove(item);
        return toRemove.Count > 0;
    }

    private static SoundInfoAsset.SoundHeader FindLastHeader(
        IEnumerable<SoundInfoAsset.SoundHeader> headers,
        uint assetId)
    {
        SoundInfoAsset.SoundHeader found = null;
        foreach (var header in headers)
        {
            if (header.SoundAssetId.Value == assetId)
                found = header;
        }
        return found;
    }

    private static void SortSoundHeaders(ICollection<SoundInfoAsset.SoundHeader> headers)
    {
        if (headers.Count <= 1)
            return;

        var sorted = headers.OrderBy(h => h.SoundAssetId.Value).ToList();
        headers.Clear();
        foreach (var header in sorted)
            headers.Add(header);
    }

    private static byte[] SerializeDspHeader(SoundInfoAsset.DspHeader dsp) =>
        ToLegacyGcnV1Entry(dsp).SoundHeader;

    private static byte[] SerializeVagHeader(SoundInfoAsset.VagHeader vag) =>
        ToLegacyPs2Entry(vag).SoundHeader;

    private static byte[] SerializeXboxWaveHeader(SoundInfoAsset.WaveHeader wave)
    {
        var entry = ToLegacyXboxEntry(wave);
        var bytes = new List<byte>
        {
            (byte)'R', (byte)'I', (byte)'F', (byte)'F',
            0, 0, 0, 0,
            (byte)'W', (byte)'A', (byte)'V', (byte)'E',
            (byte)'f', (byte)'m', (byte)'t', (byte)' ',
            0x14, 0, 0, 0
        };

        if (entry.wFormatTag == XboxFormat.PCM)
        {
            bytes.AddRange(BitConverter.GetBytes((short)entry.wFormatTag));
            bytes.AddRange(BitConverter.GetBytes(entry.nChannels));
            bytes.AddRange(BitConverter.GetBytes(entry.nSamplesPerSec));
            bytes.AddRange(BitConverter.GetBytes(entry.nAvgBytesPerSec));
            bytes.AddRange(BitConverter.GetBytes(entry.nBlockAlign));
            bytes.AddRange(BitConverter.GetBytes(entry.wBitsPerSample));
            bytes.AddRange(BitConverter.GetBytes(entry.cbSize));
            bytes.AddRange(BitConverter.GetBytes(entry.NibblesPerBlock));
        }
        else if (entry.wFormatTag == XboxFormat.XboxADPCM || entry.wFormatTag == XboxFormat.Unknown_IncPC)
        {
            bytes.AddRange(BitConverter.GetBytes((short)0x0011));
            bytes.AddRange(BitConverter.GetBytes(entry.nChannels));
            bytes.AddRange(BitConverter.GetBytes(entry.nSamplesPerSec * 65 / 64));
            bytes.AddRange(BitConverter.GetBytes(entry.nAvgBytesPerSec));
            bytes.AddRange(BitConverter.GetBytes(entry.nBlockAlign));
            bytes.AddRange(BitConverter.GetBytes(entry.wBitsPerSample));
            bytes.AddRange(BitConverter.GetBytes(entry.cbSize));
            bytes.AddRange(BitConverter.GetBytes((short)0x0041));
        }

        bytes.Add((byte)'d');
        bytes.Add((byte)'a');
        bytes.Add((byte)'t');
        bytes.Add((byte)'a');
        bytes.AddRange(BitConverter.GetBytes(entry.dataSize));

        return bytes.ToArray();
    }

    private static EntrySoundInfo_GCN_V1 ToLegacyGcnV1Entry(SoundInfoAsset.DspHeader dsp)
    {
        var coefs = new short[16];
        for (int i = 0; i < Math.Min(16, dsp.Coefficients.Count); i++)
            coefs[i] = dsp.Coefficients[i];

        var pad = new byte[22];
        for (int i = 0; i < Math.Min(22, dsp.Unknown.Count); i++)
            pad[i] = dsp.Unknown[i];

        return new EntrySoundInfo_GCN_V1
        {
            num_samples = dsp.SampleCount,
            num_adpcm_nibbles = dsp.NibbleCount,
            sample_rate = dsp.SampleRate,
            Loop = dsp.IsLooped,
            format = dsp.Format,
            loop_start_offset = dsp.LoopStart,
            loop_end_offset = dsp.LoopEnd,
            initial_offset_value = dsp.InitialOffset,
            coefs = coefs,
            gain_factor = dsp.Gain,
            pred_scale = dsp.PredictorScale,
            yn1 = unchecked((ushort)dsp.History1),
            yn2 = unchecked((ushort)dsp.History2),
            loop_pred_scale = dsp.LoopPredictorScale,
            loop_yn1 = unchecked((ushort)dsp.LoopHistory1),
            loop_yn2 = unchecked((ushort)dsp.LoopHistory2),
            pad = pad,
            Sound = dsp.SoundAssetId.Value
        };
    }

    private static SoundInfoAsset.DspHeader FromLegacyGcnV1Entry(EntrySoundInfo_GCN_V1 entry)
    {
        var dsp = new SoundInfoAsset.DspHeader
        {
            SoundAssetId = new AssetId(entry.Sound),
            SampleCount = entry.num_samples,
            NibbleCount = entry.num_adpcm_nibbles,
            SampleRate = entry.sample_rate,
            IsLooped = entry.Loop,
            Format = entry.format,
            LoopStart = entry.loop_start_offset,
            LoopEnd = entry.loop_end_offset,
            InitialOffset = entry.initial_offset_value,
            Gain = entry.gain_factor,
            PredictorScale = entry.pred_scale,
            History1 = unchecked((short)entry.yn1),
            History2 = unchecked((short)entry.yn2),
            LoopPredictorScale = entry.loop_pred_scale,
            LoopHistory1 = unchecked((short)entry.loop_yn1),
            LoopHistory2 = unchecked((short)entry.loop_yn2)
        };

        dsp.Coefficients.Clear();
        for (int i = 0; i < 16; i++)
            dsp.Coefficients.Add(entry.coefs != null && i < entry.coefs.Length ? entry.coefs[i] : (short)0);

        dsp.Unknown.Clear();
        for (int i = 0; i < 22; i++)
            dsp.Unknown.Add(entry.pad != null && i < entry.pad.Length ? entry.pad[i] : (byte)0);

        return dsp;
    }

    private static EntrySoundInfo_XBOX ToLegacyXboxEntry(SoundInfoAsset.WaveHeader wave)
    {
        var entry = new EntrySoundInfo_XBOX
        {
            wFormatTag = (XboxFormat)(short)wave.Format,
            nChannels = unchecked((short)wave.ChannelCount),
            nSamplesPerSec = unchecked((int)wave.SampleRate),
            nAvgBytesPerSec = unchecked((int)wave.AverageBytesPerSecond),
            nBlockAlign = unchecked((short)wave.BlockAlign),
            wBitsPerSample = unchecked((short)wave.BitsPerSample),
            cbSize = unchecked((short)wave.ExtraSize),
            NibblesPerBlock = unchecked((short)wave.SamplesPerBlock),
            dataSize = unchecked((int)wave.DataSize),
            Sound = wave.SoundAssetId.Value
        };
        entry.Flags.FlagValueInt = (uint)wave.Playback;
        return entry;
    }

    private static SoundInfoAsset.WaveHeader FromLegacyXboxEntry(EntrySoundInfo_XBOX entry) =>
        new()
        {
            SoundAssetId = new AssetId(entry.Sound),
            Format = (SoundInfoAsset.WaveHeader.WaveFormat)(ushort)entry.wFormatTag,
            ChannelCount = unchecked((ushort)entry.nChannels),
            SampleRate = unchecked((uint)entry.nSamplesPerSec),
            AverageBytesPerSecond = unchecked((uint)entry.nAvgBytesPerSec),
            BlockAlign = unchecked((ushort)entry.nBlockAlign),
            BitsPerSample = unchecked((ushort)entry.wBitsPerSample),
            ExtraSize = unchecked((ushort)entry.cbSize),
            SamplesPerBlock = unchecked((ushort)entry.NibblesPerBlock),
            DataSize = unchecked((uint)entry.dataSize),
            Playback = (SoundInfoAsset.WaveHeader.PlaybackMode)entry.Flags.FlagValueInt
        };

    private static EntrySoundInfo_PS2 ToLegacyPs2Entry(SoundInfoAsset.VagHeader vag)
    {
        var magicBytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(magicBytes, vag.Magic);

        byte[] unknownBytes = new byte[12];
        for (int i = 0; i < Math.Min(12, vag.Unknown.Count); i++)
            unknownBytes[i] = vag.Unknown[i];

        byte[] nameBytes = new byte[16];
        for (int i = 0; i < Math.Min(16, vag.Name.Count); i++)
            nameBytes[i] = vag.Name[i];

        return new EntrySoundInfo_PS2
        {
            magic = magicBytes,
            Version = vag.Version,
            SoundAssetID = vag.SoundAssetId.Value,
            DataSize = vag.DataSize,
            SampleRate = vag.SampleRate,
            StreamInterleaveSize = BinaryPrimitives.ReadUInt32LittleEndian(unknownBytes.AsSpan(0, 4)),
            StreamInterleaveCount = BinaryPrimitives.ReadUInt32LittleEndian(unknownBytes.AsSpan(4, 4)),
            reserved2 = BinaryPrimitives.ReadUInt32LittleEndian(unknownBytes.AsSpan(8, 4)),
            TrackName = Encoding.Latin1.GetString(nameBytes).TrimEnd('\0')
        };
    }

    private static SoundInfoAsset.VagHeader FromLegacyPs2Entry(EntrySoundInfo_PS2 entry)
    {
        uint magic = entry.magic is { Length: >= 4 }
            ? BinaryPrimitives.ReadUInt32LittleEndian(entry.magic)
            : 0x70474156u; // "VAGp"

        var vag = new SoundInfoAsset.VagHeader
        {
            Magic = magic,
            Version = entry.Version,
            SoundAssetId = new AssetId(entry.SoundAssetID),
            DataSize = entry.DataSize,
            SampleRate = entry.SampleRate
        };

        byte[] unknownBytes = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(unknownBytes.AsSpan(0, 4), entry.StreamInterleaveSize);
        BinaryPrimitives.WriteUInt32LittleEndian(unknownBytes.AsSpan(4, 4), entry.StreamInterleaveCount);
        BinaryPrimitives.WriteUInt32LittleEndian(unknownBytes.AsSpan(8, 4), entry.reserved2);

        vag.Unknown.Clear();
        foreach (byte b in unknownBytes)
            vag.Unknown.Add(b);

        byte[] nameBytes = Encoding.Latin1.GetBytes((entry.TrackName ?? "").PadRight(16, '\0'));
        vag.Name.Clear();
        for (int i = 0; i < 16; i++)
            vag.Name.Add(i < nameBytes.Length ? nameBytes[i] : (byte)0);

        return vag;
    }

    private static FSB3_SampleHeader ToLegacyFsb3SampleHeader(
        SoundInfoAsset.Sound soundEntry,
        SoundInfoAsset.Sample sample)
    {
        var data = sample.Data.IsDefault ? [] : sample.Data.ToArray();
        var header = new FSB3_SampleHeader
        {
            SampleName = sample.Name ?? "",
            LengthSamples = unchecked((int)sample.SampleCount),
            LengthCompressedBytes = data.Length,
            LoopStart = sample.LoopStart,
            LoopEnd = sample.LoopEnd,
            Frequency = unchecked((int)sample.SampleRate),
            Volume = sample.Volume,
            Pan = sample.Pan,
            Priority = sample.Priority,
            NumChannels = sample.ChannelCount,
            MinDistance = sample.MinDistance,
            MaxDistance = sample.MaxDistance,
            VariableFrequency = sample.SampleRateVariation,
            VariableVolume = sample.VolumeVariation,
            VariablePan = sample.PanVariation,
            Data = data
        };
        header.SampleHeaderMode.FlagValueInt = (uint)sample.Mode;
        header.SetEntryData(
            soundEntry.SoundAssetId.Value,
            (byte)soundEntry.Flags,
            soundEntry.SampleIndex,
            soundEntry.SoundBankIndex,
            soundEntry.SoundInfoIndex);

        if (sample.DspChannels.Count > 0)
        {
            header.GCADPCM = new FMOD_GcADPCMInfo[sample.DspChannels.Count];
            for (int i = 0; i < sample.DspChannels.Count; i++)
            {
                var ch = sample.DspChannels[i];
                var coef = new short[16];
                for (int c = 0; c < Math.Min(16, ch.Coefficients.Count); c++)
                    coef[c] = ch.Coefficients[c];

                header.GCADPCM[i] = new FMOD_GcADPCMInfo
                {
                    Coef = coef,
                    Gain = ch.Gain,
                    PredScale = ch.PredictorScale,
                    Yn1 = unchecked((ushort)ch.History1),
                    Yn2 = unchecked((ushort)ch.History2),
                    LoopPredScale = ch.LoopPredictorScale,
                    LoopYn1 = ch.LoopHistory1,
                    LoopYn2 = ch.LoopHistory2
                };
            }
        }
        else
        {
            header.GCADPCM = [];
        }

        return header;
    }

    private static void ApplyLegacyFsb3SampleHeader(SoundInfoAsset.Sample sample, FSB3_SampleHeader entry)
    {
        sample.Name = entry.SampleName ?? "";
        sample.SampleCount = unchecked((uint)entry.LengthSamples);
        sample.LoopStart = entry.LoopStart;
        sample.LoopEnd = entry.LoopEnd;
        sample.Mode = (SoundInfoAsset.SampleMode)entry.SampleHeaderMode.FlagValueInt;
        sample.SampleRate = unchecked((uint)entry.Frequency);
        sample.Volume = entry.Volume;
        sample.Pan = entry.Pan;
        sample.Priority = entry.Priority;
        sample.ChannelCount = entry.NumChannels;
        sample.MinDistance = entry.MinDistance;
        sample.MaxDistance = entry.MaxDistance;
        sample.SampleRateVariation = entry.VariableFrequency;
        sample.VolumeVariation = entry.VariableVolume;
        sample.PanVariation = entry.VariablePan;

        if (entry.Data != null)
            sample.Data = ImmutableArray.Create(entry.Data);

        sample.DspChannels.Clear();
        if (entry.GCADPCM != null)
        {
            foreach (var adpcm in entry.GCADPCM)
            {
                var ch = new SoundInfoAsset.DspChannel
                {
                    Gain = adpcm.Gain,
                    PredictorScale = adpcm.PredScale,
                    History1 = unchecked((short)adpcm.Yn1),
                    History2 = unchecked((short)adpcm.Yn2),
                    LoopPredictorScale = adpcm.LoopPredScale,
                    LoopHistory1 = adpcm.LoopYn1,
                    LoopHistory2 = adpcm.LoopYn2
                };
                ch.Coefficients.Clear();
                for (int c = 0; c < 16; c++)
                    ch.Coefficients.Add(adpcm.Coef != null && c < adpcm.Coef.Length ? adpcm.Coef[c] : (short)0);
                sample.DspChannels.Add(ch);
            }
        }
    }
}
