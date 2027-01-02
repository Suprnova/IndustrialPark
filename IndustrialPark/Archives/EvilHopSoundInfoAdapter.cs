using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using IndustrialPark.Other;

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

    private static readonly IComparer<SoundInfoAsset.SoundHeader> SoundHeaderIdComparer =
        Comparer<SoundInfoAsset.SoundHeader>.Create(static (a, b) => a.SoundAssetId.Value.CompareTo(b.SoundAssetId.Value));

    private static readonly IComparer<SoundInfoAsset.Sound> GcnV2SoundIdComparer =
        Comparer<SoundInfoAsset.Sound>.Create(static (a, b) => a.SoundAssetId.Value.CompareTo(b.SoundAssetId.Value));

    /// <summary>
    /// Orders a PlayStation 2 <paramref name="soundInfo"/>'s entries by their sound's position in the archive's layers,
    /// with entries that have no sound last.
    /// </summary>
    public static void OrderPs2Entries(SoundInfoAsset soundInfo, IReadOnlyDictionary<uint, int> layerPositions)
    {
        ArgumentNullException.ThrowIfNull(soundInfo);

        foreach (var headers in new[] { soundInfo.Effects, soundInfo.Streams })
        {
            var ordered = headers
                .OrderBy(header => layerPositions.GetValueOrDefault(header.SoundAssetId.Value, int.MaxValue))
                .ToList();
            for (int i = 0; i < ordered.Count; i++)
                headers[i] = ordered[i];
        }
    }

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
            SortGcnV2Sounds(soundInfo.Sounds);
        }
    }

    public static void AddEntry(
        SoundInfoAsset soundInfo,
        GameVersion game,
        Platform platform,
        AssetSound sound,
        bool normalizeOrder = true,
        HashSet<uint> knownHeaderIds = null)
    {
        ArgumentNullException.ThrowIfNull(soundInfo);
        ArgumentNullException.ThrowIfNull(sound);

        if (IsGcnV1(game, platform))
        {
            AddGcnV1Entry(soundInfo, sound, knownHeaderIds);
        }
        else if (IsGcnV2(game, platform))
        {
            AddGcnV2Entry(soundInfo, game, sound, normalizeOrder, knownHeaderIds);
        }
        else if (platform == Platform.Xbox)
        {
            AddXboxEntry(soundInfo, sound, knownHeaderIds);
        }
        else if (platform == Platform.PlayStation2)
        {
            AddPs2Entry(soundInfo, game, sound, normalizeOrder, knownHeaderIds);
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

    public static bool RemoveEntries(
        SoundInfoAsset soundInfo,
        GameVersion game,
        Platform platform,
        HashSet<uint> effectIds,
        HashSet<uint> streamIds,
        HashSet<uint> allSoundIds)
    {
        ArgumentNullException.ThrowIfNull(soundInfo);

        if (IsGcnV2(game, platform))
            return allSoundIds is { Count: > 0 } && RemoveGcnV2Entries(soundInfo, allSoundIds);

        bool removed = false;
        if (effectIds is { Count: > 0 })
            removed |= RemoveHeadersByIds(soundInfo.Effects, effectIds);

        if (streamIds is { Count: > 0 })
            removed |= RemoveHeadersByIds(soundInfo.Streams, streamIds);

        if (soundInfo.Sounds.Count > 0 && allSoundIds is { Count: > 0 })
            removed |= RemoveGcnV2Entries(soundInfo, allSoundIds);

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

        return TrySerializeHeader(header, out headerBytes);
    }

    public static bool TryAssembleCompleteSoundData(
        SoundInfoAsset soundInfo,
        GameVersion game,
        Platform platform,
        uint assetId,
        AssetType assetType,
        byte[] previousData,
        out byte[] completeData)
    {
        ArgumentNullException.ThrowIfNull(soundInfo);

        if (IsGcnV2(game, platform) || (soundInfo.Sounds.Count > 0 && soundInfo.Effects.Count == 0 && soundInfo.Streams.Count == 0))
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

                completeData = AssembleGcnV2CompleteSoundData(
                    bank.Version,
                    bank.Mode,
                    bank.Samples[soundEntry.SampleIndex],
                    previousData);
                return true;
            }

            completeData = null;
            return false;
        }

        var primary = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        SoundInfoAsset.SoundHeader header = FindLastHeader(primary, assetId)
            ?? FindLastHeader(soundInfo.Cutscenes, assetId);

        if (header == null)
        {
            completeData = null;
            return false;
        }

        return TryAssembleHeaderCompleteSoundData(header, previousData, out completeData);
    }

    public static void PopulateHeaderIndex(
        SoundInfoAsset soundInfo,
        GameVersion game,
        Platform platform,
        Dictionary<uint, SoundHeaderEntry> effectHeaders,
        Dictionary<uint, SoundHeaderEntry> streamHeaders)
    {
        ArgumentNullException.ThrowIfNull(soundInfo);
        ArgumentNullException.ThrowIfNull(effectHeaders);
        ArgumentNullException.ThrowIfNull(streamHeaders);

        if (IsGcnV2(game, platform) || (soundInfo.Sounds.Count > 0 && soundInfo.Effects.Count == 0 && soundInfo.Streams.Count == 0))
        {
            var seenIds = new HashSet<uint>(soundInfo.Sounds.Count);
            for (int i = 0; i < soundInfo.Sounds.Count; i++)
            {
                var soundEntry = soundInfo.Sounds[i];
                uint id = soundEntry.SoundAssetId.Value;
                if (!seenIds.Add(id))
                    continue;

                if (soundEntry.SoundBankIndex >= soundInfo.SoundBanks.Count)
                    continue;

                var bank = soundInfo.SoundBanks[soundEntry.SoundBankIndex];
                if (soundEntry.SampleIndex >= bank.Samples.Count)
                    continue;

                var entry = SoundHeaderEntry.FromEvilHopGcnV2(
                    bank.Version,
                    bank.Mode,
                    bank.Samples[soundEntry.SampleIndex]);
                effectHeaders[id] = entry;
                streamHeaders[id] = entry;
            }
            return;
        }

        for (int i = 0; i < soundInfo.Cutscenes.Count; i++)
        {
            var header = soundInfo.Cutscenes[i];
            if (!IsSerializableHeader(header))
                continue;

            uint id = header.SoundAssetId.Value;
            var entry = SoundHeaderEntry.FromEvilHopHeader(header);
            effectHeaders[id] = entry;
            streamHeaders[id] = entry;
        }

        for (int i = 0; i < soundInfo.Effects.Count; i++)
        {
            var header = soundInfo.Effects[i];
            if (!IsSerializableHeader(header))
                continue;

            effectHeaders[header.SoundAssetId.Value] = SoundHeaderEntry.FromEvilHopHeader(header);
        }

        for (int i = 0; i < soundInfo.Streams.Count; i++)
        {
            var header = soundInfo.Streams[i];
            if (!IsSerializableHeader(header))
                continue;

            streamHeaders[header.SoundAssetId.Value] = SoundHeaderEntry.FromEvilHopHeader(header);
        }
    }

    internal static bool IsSerializableHeader(SoundInfoAsset.SoundHeader header) =>
        header is SoundInfoAsset.DspHeader or SoundInfoAsset.WaveHeader or SoundInfoAsset.VagHeader;

    internal static bool TrySerializeHeader(SoundInfoAsset.SoundHeader header, out byte[] headerBytes)
    {
        if (!TryGetSerializedHeaderLength(header, out int length))
        {
            headerBytes = null;
            return false;
        }

        headerBytes = new byte[length];
        WriteSerializedHeader(header, headerBytes);
        return true;
    }

    internal static bool TryAssembleHeaderCompleteSoundData(
        SoundInfoAsset.SoundHeader header,
        byte[] previousData,
        out byte[] completeData)
    {
        if (!TryGetSerializedHeaderLength(header, out int headerLength))
        {
            completeData = null;
            return false;
        }

        int dataLength = previousData?.Length ?? 0;
        int totalLength = checked(headerLength + dataLength);
        byte[] result = new byte[totalLength];

        WriteSerializedHeader(header, result.AsSpan(0, headerLength));
        if (dataLength > 0)
            Buffer.BlockCopy(previousData, 0, result, headerLength, dataLength);

        SoundManager.PatchRiffChunkSizeIfNeeded(result);
        completeData = result;
        return true;
    }

    internal static byte[] SerializeGcnV2Header(
        uint bankVersion,
        SoundInfoAsset.BankMode bankMode,
        SoundInfoAsset.Sample sample)
    {
        var singleBank = new SoundInfoAsset.SoundBank
        {
            Version = bankVersion,
            Mode = bankMode,
            Padding = ImmutableArray<byte>.Empty
        };
        singleBank.Samples.Add(sample);

        using var ms = new MemoryStream();
        singleBank.SaveTo(ms);
        return ms.ToArray();
    }

    internal static byte[] AssembleGcnV2CompleteSoundData(
        uint bankVersion,
        SoundInfoAsset.BankMode bankMode,
        SoundInfoAsset.Sample sample,
        byte[] previousData)
    {
        byte[] headerBytes = SerializeGcnV2Header(bankVersion, bankMode, sample);
        if (previousData == null || previousData.Length == 0)
        {
            SoundManager.PatchRiffChunkSizeIfNeeded(headerBytes);
            return headerBytes;
        }

        return SoundManager.AssembleCompleteSoundData(headerBytes, previousData);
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

    private static void AddGcnV1Entry(SoundInfoAsset soundInfo, AssetSound sound, HashSet<uint> knownHeaderIds)
    {
        var target = sound.assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        if (knownHeaderIds == null || knownHeaderIds.Contains(sound.assetID))
            RemoveHeadersById(target, sound.assetID);

        using var reader = EndianIO.CreateReader(sound.Data, Endianness.Big);
        var legacyEntry = new EntrySoundInfo_GCN_V1(reader)
        {
            Sound = sound.assetID
        };

        target.Add(FromLegacyGcnV1Entry(legacyEntry));
        knownHeaderIds?.Add(sound.assetID);
        sound.Data = SliceBytes(sound.Data, 0x60);
    }

    private static void AddGcnV2Entry(
        SoundInfoAsset soundInfo,
        GameVersion game,
        AssetSound sound,
        bool normalizeOrder,
        HashSet<uint> knownHeaderIds)
    {
        if (knownHeaderIds == null || knownHeaderIds.Contains(sound.assetID))
            RemoveGcnV2Entry(soundInfo, sound.assetID);

        using var ms = new MemoryStream(sound.Data ?? [], writable: false);
        var incomingBank = SoundInfoAsset.SoundBank.Load(ms);
        if (incomingBank.Samples.Count == 0)
            throw new Exception("Error reading FSB3 file: sound bank contains no samples.");

        var sample = incomingBank.Samples[0];
        SoundInfoAsset.Sound newSound;

        if (sound.assetType == AssetType.Sound)
        {
            int effectsBankIndex = FindOrCreateGcnV2EffectsBank(soundInfo, incomingBank);
            var effectsBank = soundInfo.SoundBanks[effectsBankIndex];
            effectsBank.Mode &= ~SoundInfoAsset.BankMode.BasicHeaders;
            effectsBank.Padding = ImmutableArray<byte>.Empty;

            byte sampleIndex = checked((byte)effectsBank.Samples.Count);
            effectsBank.Samples.Add(sample);

            newSound = new SoundInfoAsset.Sound
            {
                SoundAssetId = new AssetId(sound.assetID),
                Flags = SoundInfoAsset.Sound.Identity.None,
                SampleIndex = sampleIndex,
                SoundBankIndex = checked((byte)effectsBankIndex),
                SoundInfoIndex = 0
            };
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

            newSound = new SoundInfoAsset.Sound
            {
                SoundAssetId = new AssetId(sound.assetID),
                Flags = SoundInfoAsset.Sound.Identity.Streaming,
                SampleIndex = 0,
                SoundBankIndex = bankIndex,
                SoundInfoIndex = 0
            };
        }

        if (normalizeOrder)
            InsertGcnV2SoundSorted(soundInfo.Sounds, newSound);
        else
            soundInfo.Sounds.Add(newSound);

        knownHeaderIds?.Add(sound.assetID);
        sound.Data = [];
    }

    private static int FindOrCreateGcnV2EffectsBank(SoundInfoAsset soundInfo, SoundInfoAsset.SoundBank incomingBank)
    {
        if (soundInfo.SoundBanks.Count > 0)
        {
            bool bank0HasStreaming = false;
            for (int i = 0; i < soundInfo.Sounds.Count; i++)
            {
                var s = soundInfo.Sounds[i];
                if (s.SoundBankIndex == 0 && (s.Flags & SoundInfoAsset.Sound.Identity.Streaming) != 0)
                {
                    bank0HasStreaming = true;
                    break;
                }
            }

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
        for (int i = 0; i < soundInfo.Sounds.Count; i++)
            soundInfo.Sounds[i].SoundBankIndex = checked((byte)(soundInfo.Sounds[i].SoundBankIndex + 1));

        return 0;
    }

    private static bool RemoveGcnV2Entry(SoundInfoAsset soundInfo, uint assetId)
    {
        bool removed = false;
        var sounds = soundInfo.Sounds;

        for (int i = sounds.Count - 1; i >= 0; i--)
        {
            var soundEntry = sounds[i];
            if (soundEntry.SoundAssetId.Value != assetId)
                continue;

            removed = true;
            byte bankIndex = soundEntry.SoundBankIndex;
            byte sampleIndex = soundEntry.SampleIndex;
            sounds.RemoveAt(i);

            if (bankIndex < soundInfo.SoundBanks.Count)
            {
                var bank = soundInfo.SoundBanks[bankIndex];
                if (sampleIndex < bank.Samples.Count)
                {
                    bank.Samples.RemoveAt(sampleIndex);
                    bank.Padding = ImmutableArray<byte>.Empty;

                    for (int j = 0; j < sounds.Count; j++)
                    {
                        var other = sounds[j];
                        if (other.SoundBankIndex == bankIndex && other.SampleIndex > sampleIndex)
                            other.SampleIndex = (byte)(other.SampleIndex - 1);
                    }
                }

                if (bank.Samples.Count == 0)
                {
                    soundInfo.SoundBanks.RemoveAt(bankIndex);
                    for (int j = 0; j < sounds.Count; j++)
                    {
                        var other = sounds[j];
                        if (other.SoundBankIndex > bankIndex)
                            other.SoundBankIndex = (byte)(other.SoundBankIndex - 1);
                    }
                }
            }
        }

        return removed;
    }

    private static bool RemoveGcnV2Entries(SoundInfoAsset soundInfo, HashSet<uint> idsToRemove)
    {
        var sounds = soundInfo.Sounds;
        int originalSoundCount = sounds.Count;
        if (originalSoundCount == 0 || idsToRemove == null || idsToRemove.Count == 0)
            return false;

        var banks = soundInfo.SoundBanks;
        int originalBankCount = banks.Count;
        bool[] bankTouched = null;
        bool[] bankSamplesChanged = null;
        bool[][] removedSamples = null;

        int writeSoundIndex = 0;
        for (int i = 0; i < originalSoundCount; i++)
        {
            var soundEntry = sounds[i];
            if (!idsToRemove.Contains(soundEntry.SoundAssetId.Value))
            {
                if (writeSoundIndex != i)
                    sounds[writeSoundIndex] = soundEntry;
                writeSoundIndex++;
                continue;
            }

            byte bankIndex = soundEntry.SoundBankIndex;
            if (bankIndex < originalBankCount)
            {
                bankTouched ??= new bool[originalBankCount];
                bankTouched[bankIndex] = true;

                byte sampleIndex = soundEntry.SampleIndex;
                var bankSamples = banks[bankIndex].Samples;
                if (sampleIndex < bankSamples.Count)
                {
                    bankSamplesChanged ??= new bool[originalBankCount];
                    removedSamples ??= new bool[originalBankCount][];
                    var bankRemoved = removedSamples[bankIndex] ??= new bool[bankSamples.Count];
                    bankRemoved[sampleIndex] = true;
                    bankSamplesChanged[bankIndex] = true;
                }
            }
        }

        if (writeSoundIndex == originalSoundCount)
            return false;

        TruncateList(sounds, writeSoundIndex);

        if (bankTouched == null)
            return true;

        byte[][] sampleIndexMap = bankSamplesChanged != null ? new byte[originalBankCount][] : null;
        int[] removedSampleCounts = bankSamplesChanged != null ? new int[originalBankCount] : null;
        int[] bankIndexMap = new int[originalBankCount];
        int writeBankIndex = 0;

        for (int b = 0; b < originalBankCount; b++)
        {
            var bank = banks[b];

            if (bankSamplesChanged != null && bankSamplesChanged[b])
            {
                var samples = bank.Samples;
                int originalSampleCount = samples.Count;
                var removedInBank = removedSamples[b];
                var map = new byte[originalSampleCount];
                int writeSampleIndex = 0;

                for (int s = 0; s < originalSampleCount; s++)
                {
                    map[s] = (byte)writeSampleIndex;
                    if (!removedInBank[s])
                    {
                        if (writeSampleIndex != s)
                            samples[writeSampleIndex] = samples[s];
                        writeSampleIndex++;
                    }
                }

                if (writeSampleIndex < originalSampleCount)
                {
                    TruncateList(samples, writeSampleIndex);
                    bank.Padding = ImmutableArray<byte>.Empty;
                    sampleIndexMap[b] = map;
                    removedSampleCounts[b] = originalSampleCount - writeSampleIndex;
                }
            }

            bankIndexMap[b] = writeBankIndex;
            bool dropBank = bankTouched[b] && bank.Samples.Count == 0;
            if (!dropBank)
            {
                if (writeBankIndex != b)
                    banks[writeBankIndex] = bank;
                writeBankIndex++;
            }
        }

        bool banksCompacted = writeBankIndex < originalBankCount;
        if (banksCompacted)
            TruncateList(banks, writeBankIndex);

        int droppedBankCount = originalBankCount - writeBankIndex;
        if (sampleIndexMap != null || banksCompacted)
        {
            for (int i = 0; i < sounds.Count; i++)
            {
                var soundEntry = sounds[i];
                byte oldBank = soundEntry.SoundBankIndex;
                if (oldBank < originalBankCount)
                {
                    if (sampleIndexMap != null)
                    {
                        var map = sampleIndexMap[oldBank];
                        if (map != null)
                        {
                            soundEntry.SampleIndex = soundEntry.SampleIndex < map.Length
                                ? map[soundEntry.SampleIndex]
                                : (byte)(soundEntry.SampleIndex - removedSampleCounts[oldBank]);
                        }
                    }

                    if (banksCompacted)
                        soundEntry.SoundBankIndex = (byte)bankIndexMap[oldBank];
                }
                else if (banksCompacted)
                {
                    soundEntry.SoundBankIndex = (byte)(oldBank - droppedBankCount);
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

            headerBytes = SerializeGcnV2Header(bank.Version, bank.Mode, bank.Samples[soundEntry.SampleIndex]);
            return true;
        }

        headerBytes = null;
        return false;
    }

    private static void AddXboxEntry(SoundInfoAsset soundInfo, AssetSound sound, HashSet<uint> knownHeaderIds)
    {
        var target = sound.assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        if (knownHeaderIds == null || knownHeaderIds.Contains(sound.assetID))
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
        knownHeaderIds?.Add(sound.assetID);
        sound.Data = SliceBytes(sound.Data, (int)reader.BaseStream.Position);
    }

    private static void AddPs2Entry(
        SoundInfoAsset soundInfo,
        GameVersion game,
        AssetSound sound,
        bool normalizeOrder,
        HashSet<uint> knownHeaderIds)
    {
        var data = sound.Data;
        if (data == null || data.Length < EntrySoundInfo_PS2.StructSize)
            throw new EndOfStreamException($"VAG sound data is truncated ({data?.Length ?? 0} bytes; expected at least {EntrySoundInfo_PS2.StructSize}).");

        VagUtility.VagHeaderToLittleEndian(ref data);

        var target = sound.assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        if (knownHeaderIds == null || knownHeaderIds.Contains(sound.assetID))
            RemoveHeadersById(target, sound.assetID);

        int rawPayloadLen = data.Length - EntrySoundInfo_PS2.StructSize;
        int alignedLen = rawPayloadLen - (rawPayloadLen % 16);

        byte[] payload;
        if (alignedLen == 0)
        {
            payload = [];
        }
        else
        {
            bool has16NullBytes = data.AsSpan(EntrySoundInfo_PS2.StructSize, 16).IndexOfAnyExcept((byte)0) < 0;
            if (has16NullBytes)
            {
                payload = new byte[alignedLen];
                Buffer.BlockCopy(data, EntrySoundInfo_PS2.StructSize, payload, 0, alignedLen);
            }
            else
            {
                payload = new byte[alignedLen + 16];
                Buffer.BlockCopy(data, EntrySoundInfo_PS2.StructSize, payload, 16, alignedLen);
            }
        }

        if (sound.assetType == AssetType.StreamingSound)
            Ps2AdpcmHelper.ClearLoopingFlags(ref payload);

        var vagHeader = ReadPs2VagHeader(data.AsSpan(0, EntrySoundInfo_PS2.StructSize), sound.assetID, (uint)payload.Length);
        if (normalizeOrder)
            InsertSoundHeaderSorted(target, vagHeader);
        else
            target.Add(vagHeader);

        knownHeaderIds?.Add(sound.assetID);
        sound.Data = payload;
    }

    private static SoundInfoAsset.VagHeader ReadPs2VagHeader(
        ReadOnlySpan<byte> headerBytes,
        uint soundAssetId,
        uint dataSize)
    {
        var vag = new SoundInfoAsset.VagHeader
        {
            Magic = BinaryPrimitives.ReadUInt32LittleEndian(headerBytes.Slice(0, 4)),
            Version = BinaryPrimitives.ReadUInt32LittleEndian(headerBytes.Slice(4, 4)),
            SoundAssetId = new AssetId(soundAssetId),
            DataSize = dataSize,
            SampleRate = BinaryPrimitives.ReadUInt32LittleEndian(headerBytes.Slice(16, 4))
        };

        vag.Unknown.Clear();
        for (int i = 20; i < 32; i++)
            vag.Unknown.Add(headerBytes[i]);

        vag.Name.Clear();
        for (int i = 32; i < 48; i++)
            vag.Name.Add(headerBytes[i]);

        return vag;
    }

    private static byte[] SliceBytes(byte[] source, int offset)
    {
        if (source == null || offset >= source.Length)
            return [];

        if (offset < 0)
            offset = 0;

        int length = source.Length - offset;
        byte[] result = new byte[length];
        Buffer.BlockCopy(source, offset, result, 0, length);
        return result;
    }

    private static bool RemoveHeadersById(ICollection<SoundInfoAsset.SoundHeader> headers, uint assetId)
    {
        if (headers is IList<SoundInfoAsset.SoundHeader> list)
        {
            bool removed = false;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].SoundAssetId.Value == assetId)
                {
                    list.RemoveAt(i);
                    removed = true;
                }
            }
            return removed;
        }

        List<SoundInfoAsset.SoundHeader> toRemove = null;
        foreach (var header in headers)
        {
            if (header.SoundAssetId.Value == assetId)
            {
                toRemove ??= [];
                toRemove.Add(header);
            }
        }

        if (toRemove == null)
            return false;

        foreach (var item in toRemove)
            headers.Remove(item);
        return true;
    }

    private static bool RemoveHeadersByIds(ICollection<SoundInfoAsset.SoundHeader> headers, HashSet<uint> idsToRemove)
    {
        if (headers.Count == 0 || idsToRemove == null || idsToRemove.Count == 0)
            return false;

        if (headers is IList<SoundInfoAsset.SoundHeader> list)
        {
            int writeIndex = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var header = list[i];
                if (!idsToRemove.Contains(header.SoundAssetId.Value))
                {
                    if (writeIndex != i)
                        list[writeIndex] = header;
                    writeIndex++;
                }
            }

            if (writeIndex == list.Count)
                return false;

            TruncateList(list, writeIndex);
            return true;
        }

        List<SoundInfoAsset.SoundHeader> toRemove = null;
        foreach (var header in headers)
        {
            if (idsToRemove.Contains(header.SoundAssetId.Value))
            {
                toRemove ??= [];
                toRemove.Add(header);
            }
        }

        if (toRemove == null)
            return false;

        foreach (var item in toRemove)
            headers.Remove(item);
        return true;
    }

    private static void TruncateList<T>(IList<T> list, int newCount)
    {
        if (list is List<T> concreteList)
        {
            concreteList.RemoveRange(newCount, concreteList.Count - newCount);
            return;
        }

        for (int i = list.Count - 1; i >= newCount; i--)
            list.RemoveAt(i);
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

    private static void InsertSoundHeaderSorted(
        IList<SoundInfoAsset.SoundHeader> headers,
        SoundInfoAsset.SoundHeader newHeader)
    {
        int count = headers.Count;
        if (count == 0)
        {
            headers.Add(newHeader);
            return;
        }

        uint newId = newHeader.SoundAssetId.Value;
        if (headers[count - 1].SoundAssetId.Value <= newId)
        {
            if (IsSoundHeadersSorted(headers))
            {
                headers.Add(newHeader);
                return;
            }

            headers.Add(newHeader);
            SortSoundHeaders(headers);
            return;
        }

        if (!IsSoundHeadersSorted(headers))
        {
            headers.Add(newHeader);
            SortSoundHeaders(headers);
            return;
        }

        int lo = 0;
        int hi = count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (headers[mid].SoundAssetId.Value <= newId)
                lo = mid + 1;
            else
                hi = mid;
        }

        headers.Insert(lo, newHeader);
    }

    private static void InsertGcnV2SoundSorted(
        IList<SoundInfoAsset.Sound> sounds,
        SoundInfoAsset.Sound newSound)
    {
        int count = sounds.Count;
        if (count == 0)
        {
            sounds.Add(newSound);
            return;
        }

        uint newId = newSound.SoundAssetId.Value;
        if (sounds[count - 1].SoundAssetId.Value <= newId)
        {
            if (IsGcnV2SoundsSorted(sounds))
            {
                sounds.Add(newSound);
                return;
            }

            sounds.Add(newSound);
            SortGcnV2Sounds(sounds);
            return;
        }

        if (!IsGcnV2SoundsSorted(sounds))
        {
            sounds.Add(newSound);
            SortGcnV2Sounds(sounds);
            return;
        }

        int lo = 0;
        int hi = count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (sounds[mid].SoundAssetId.Value <= newId)
                lo = mid + 1;
            else
                hi = mid;
        }

        sounds.Insert(lo, newSound);
    }

    private static bool IsSoundHeadersSorted(IList<SoundInfoAsset.SoundHeader> headers)
    {
        for (int i = 1; i < headers.Count; i++)
        {
            if (headers[i - 1].SoundAssetId.Value > headers[i].SoundAssetId.Value)
                return false;
        }
        return true;
    }

    private static bool IsGcnV2SoundsSorted(IList<SoundInfoAsset.Sound> sounds)
    {
        for (int i = 1; i < sounds.Count; i++)
        {
            if (sounds[i - 1].SoundAssetId.Value > sounds[i].SoundAssetId.Value)
                return false;
        }
        return true;
    }

    private static void SortSoundHeaders(ICollection<SoundInfoAsset.SoundHeader> headers)
    {
        int count = headers.Count;
        if (count <= 1)
            return;

        if (headers is List<SoundInfoAsset.SoundHeader> list)
        {
            if (!IsSoundHeadersSorted(list))
                list.Sort(SoundHeaderIdComparer);
            return;
        }

        if (headers is IList<SoundInfoAsset.SoundHeader> ilist)
        {
            if (IsSoundHeadersSorted(ilist))
                return;

            var buffer = ArrayPool<SoundInfoAsset.SoundHeader>.Shared.Rent(count);
            try
            {
                for (int i = 0; i < count; i++)
                    buffer[i] = ilist[i];

                Array.Sort(buffer, 0, count, SoundHeaderIdComparer);

                for (int i = 0; i < count; i++)
                    ilist[i] = buffer[i];
            }
            finally
            {
                ArrayPool<SoundInfoAsset.SoundHeader>.Shared.Return(buffer, clearArray: true);
            }
            return;
        }

        var fallback = ArrayPool<SoundInfoAsset.SoundHeader>.Shared.Rent(count);
        try
        {
            headers.CopyTo(fallback, 0);
            Array.Sort(fallback, 0, count, SoundHeaderIdComparer);
            headers.Clear();
            for (int i = 0; i < count; i++)
                headers.Add(fallback[i]);
        }
        finally
        {
            ArrayPool<SoundInfoAsset.SoundHeader>.Shared.Return(fallback, clearArray: true);
        }
    }

    private static void SortGcnV2Sounds(ICollection<SoundInfoAsset.Sound> sounds)
    {
        int count = sounds.Count;
        if (count <= 1)
            return;

        if (sounds is List<SoundInfoAsset.Sound> list)
        {
            if (!IsGcnV2SoundsSorted(list))
                list.Sort(GcnV2SoundIdComparer);
            return;
        }

        if (sounds is IList<SoundInfoAsset.Sound> ilist)
        {
            if (IsGcnV2SoundsSorted(ilist))
                return;

            var buffer = ArrayPool<SoundInfoAsset.Sound>.Shared.Rent(count);
            try
            {
                for (int i = 0; i < count; i++)
                    buffer[i] = ilist[i];

                Array.Sort(buffer, 0, count, GcnV2SoundIdComparer);

                for (int i = 0; i < count; i++)
                    ilist[i] = buffer[i];
            }
            finally
            {
                ArrayPool<SoundInfoAsset.Sound>.Shared.Return(buffer, clearArray: true);
            }
            return;
        }

        var fallback = ArrayPool<SoundInfoAsset.Sound>.Shared.Rent(count);
        try
        {
            sounds.CopyTo(fallback, 0);
            Array.Sort(fallback, 0, count, GcnV2SoundIdComparer);
            sounds.Clear();
            for (int i = 0; i < count; i++)
                sounds.Add(fallback[i]);
        }
        finally
        {
            ArrayPool<SoundInfoAsset.Sound>.Shared.Return(fallback, clearArray: true);
        }
    }

    private static bool TryGetSerializedHeaderLength(SoundInfoAsset.SoundHeader header, out int length)
    {
        switch (header)
        {
            case SoundInfoAsset.DspHeader:
                length = 0x60;
                return true;
            case SoundInfoAsset.VagHeader:
                length = EntrySoundInfo_PS2.StructSize;
                return true;
            case SoundInfoAsset.WaveHeader wave:
                length = GetXboxWaveHeaderLength((XboxFormat)(short)wave.Format);
                return true;
            default:
                length = 0;
                return false;
        }
    }

    private static void WriteSerializedHeader(SoundInfoAsset.SoundHeader header, Span<byte> destination)
    {
        switch (header)
        {
            case SoundInfoAsset.DspHeader dsp:
                WriteDspHeader(dsp, destination);
                break;
            case SoundInfoAsset.VagHeader vag:
                WriteVagHeader(vag, destination);
                break;
            case SoundInfoAsset.WaveHeader wave:
                WriteXboxWaveHeader(
                    (XboxFormat)(short)wave.Format,
                    unchecked((short)wave.ChannelCount),
                    unchecked((int)wave.SampleRate),
                    unchecked((int)wave.AverageBytesPerSecond),
                    unchecked((short)wave.BlockAlign),
                    unchecked((short)wave.BitsPerSample),
                    unchecked((short)wave.ExtraSize),
                    unchecked((short)wave.SamplesPerBlock),
                    unchecked((int)wave.DataSize),
                    destination);
                break;
        }
    }

    internal static int GetXboxWaveHeaderLength(XboxFormat formatTag) =>
        formatTag == XboxFormat.PCM || formatTag == XboxFormat.XboxADPCM || formatTag == XboxFormat.Unknown_IncPC
            ? 48
            : 28;

    internal static void WriteXboxWaveHeader(EntrySoundInfo_XBOX entry, Span<byte> destination) =>
        WriteXboxWaveHeader(
            entry.wFormatTag,
            entry.nChannels,
            entry.nSamplesPerSec,
            entry.nAvgBytesPerSec,
            entry.nBlockAlign,
            entry.wBitsPerSample,
            entry.cbSize,
            entry.NibblesPerBlock,
            entry.dataSize,
            destination);

    private static void WriteXboxWaveHeader(
        XboxFormat formatTag,
        short channels,
        int sampleRate,
        int avgBytesPerSec,
        short blockAlign,
        short bitsPerSample,
        short cbSize,
        short nibblesPerBlock,
        int dataSize,
        Span<byte> destination)
    {
        destination[0] = (byte)'R';
        destination[1] = (byte)'I';
        destination[2] = (byte)'F';
        destination[3] = (byte)'F';
        destination[4] = 0;
        destination[5] = 0;
        destination[6] = 0;
        destination[7] = 0;
        destination[8] = (byte)'W';
        destination[9] = (byte)'A';
        destination[10] = (byte)'V';
        destination[11] = (byte)'E';
        destination[12] = (byte)'f';
        destination[13] = (byte)'m';
        destination[14] = (byte)'t';
        destination[15] = (byte)' ';
        destination[16] = 0x14;
        destination[17] = 0;
        destination[18] = 0;
        destination[19] = 0;

        int offset = 20;
        if (formatTag == XboxFormat.PCM)
        {
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset, 2), (short)formatTag);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 2, 2), channels);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(offset + 4, 4), sampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(offset + 8, 4), avgBytesPerSec);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 12, 2), blockAlign);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 14, 2), bitsPerSample);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 16, 2), cbSize);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 18, 2), nibblesPerBlock);
            offset += 20;
        }
        else if (formatTag == XboxFormat.XboxADPCM || formatTag == XboxFormat.Unknown_IncPC)
        {
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset, 2), 0x0011);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 2, 2), channels);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(offset + 4, 4), sampleRate * 65 / 64);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(offset + 8, 4), avgBytesPerSec);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 12, 2), blockAlign);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 14, 2), bitsPerSample);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 16, 2), cbSize);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(offset + 18, 2), 0x0041);
            offset += 20;
        }

        destination[offset] = (byte)'d';
        destination[offset + 1] = (byte)'a';
        destination[offset + 2] = (byte)'t';
        destination[offset + 3] = (byte)'a';
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(offset + 4, 4), dataSize);
    }

    private static void WriteDspHeader(SoundInfoAsset.DspHeader dsp, Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(0, 4), dsp.SampleCount);
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(4, 4), dsp.NibbleCount);
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(8, 4), dsp.SampleRate);
        BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(12, 2), dsp.IsLooped ? (ushort)1 : (ushort)0);
        BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(14, 2), dsp.Format);
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(16, 4), dsp.LoopStart);
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(20, 4), dsp.LoopEnd);
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(24, 4), dsp.InitialOffset);

        int coefCount = Math.Min(16, dsp.Coefficients.Count);
        for (int i = 0; i < coefCount; i++)
            BinaryPrimitives.WriteInt16BigEndian(destination.Slice(28 + (i * 2), 2), dsp.Coefficients[i]);
        for (int i = coefCount; i < 16; i++)
            BinaryPrimitives.WriteInt16BigEndian(destination.Slice(28 + (i * 2), 2), 0);

        BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(60, 2), dsp.Gain);
        BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(62, 2), dsp.PredictorScale);
        BinaryPrimitives.WriteInt16BigEndian(destination.Slice(64, 2), dsp.History1);
        BinaryPrimitives.WriteInt16BigEndian(destination.Slice(66, 2), dsp.History2);
        BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(68, 2), dsp.LoopPredictorScale);
        BinaryPrimitives.WriteInt16BigEndian(destination.Slice(70, 2), dsp.LoopHistory1);
        BinaryPrimitives.WriteInt16BigEndian(destination.Slice(72, 2), dsp.LoopHistory2);

        int padCount = Math.Min(22, dsp.Unknown.Count);
        for (int i = 0; i < padCount; i++)
            destination[74 + i] = dsp.Unknown[i];
        if (padCount < 22)
            destination.Slice(74 + padCount, 22 - padCount).Clear();
    }

    private static void WriteVagHeader(SoundInfoAsset.VagHeader vag, Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(0, 4), vag.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(4, 4), vag.Version);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(8, 4), vag.SoundAssetId.Value);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(12, 4), vag.DataSize);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(16, 4), vag.SampleRate);

        int unknownCount = Math.Min(12, vag.Unknown.Count);
        for (int i = 0; i < unknownCount; i++)
            destination[20 + i] = vag.Unknown[i];
        if (unknownCount < 12)
            destination.Slice(20 + unknownCount, 12 - unknownCount).Clear();

        int nameCount = Math.Min(16, vag.Name.Count);
        for (int i = 0; i < nameCount; i++)
            destination[32 + i] = vag.Name[i];
        if (nameCount < 16)
            destination.Slice(32 + nameCount, 16 - nameCount).Clear();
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
