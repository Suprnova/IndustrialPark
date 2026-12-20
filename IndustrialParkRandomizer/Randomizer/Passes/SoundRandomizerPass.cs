using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using static IndustrialPark.Randomizer.RandomizerHelper;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles SoundInfo/SNDI randomization for GCN V2, typed SoundInfo headers,
    /// and legacy SNDI fallback via <see cref="SoundInfoLegacyFallbackHelper"/>.
    /// Strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class SoundRandomizerPass
    {
        private readonly IRandomizerArchiveContext context;

        public SoundRandomizerPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool RandomizeSounds(bool mixTypes, bool scoobyBoot = false, bool limited = false)
        {
            var sndiHosts = context.GetHostsByType(AssetType.SoundInfo);
            if (sndiHosts.Count == 0)
                return false;

            bool result = false;
            var modifiedHosts = new List<AssetHost>();

            foreach (var host in sndiHosts)
            {
                if (host.SupportState == SupportState.Typed && host.TryGetEvilHopAsset(out SoundInfoAsset sndi))
                {
                    if (sndi.SoundBanks.Count > 0 || sndi.Sounds.Count > 0)
                    {
                        result |= RandomizeSoundInfoGcnV2(sndi);
                        modifiedHosts.Add(host);
                    }
                    else
                    {
                        result |= RandomizeSoundInfoHeaders(sndi, mixTypes, scoobyBoot, limited, modifiedHosts);
                        modifiedHosts.Add(host);
                    }
                }
                else
                {
                    if (RandomizeSoundInfoLegacyFallback(host, mixTypes, scoobyBoot, limited, modifiedHosts))
                    {
                        result = true;
                        modifiedHosts.Add(host);
                    }
                }
            }

            context.CommitAssetHosts(modifiedHosts);
            return result;
        }

        internal bool RandomizeSoundInfoLegacyFallback(
            AssetHost host,
            bool mixTypes,
            bool scoobyBoot,
            bool limited,
            List<AssetHost> modifiedHosts) =>
            SoundInfoLegacyFallbackHelper.RandomizeSoundInfoLegacyFallback(
                context,
                host,
                mixTypes,
                scoobyBoot,
                limited,
                modifiedHosts);

        private bool RandomizeSoundInfoGcnV2(SoundInfoAsset sndi)
        {
            var nonStreaming = new List<SoundInfoAsset.Sound>();
            var streaming = new List<SoundInfoAsset.Sound>();
            foreach (var sound in sndi.Sounds)
            {
                if ((sound.Flags & SoundInfoAsset.Sound.Identity.Streaming) != 0)
                    streaming.Add(sound);
                else
                    nonStreaming.Add(sound);
            }

            var nonStreamingIds = new AssetId[nonStreaming.Count];
            for (int i = 0; i < nonStreaming.Count; i++)
                nonStreamingIds[i] = nonStreaming[i].SoundAssetId;

            var nonStreamingPool = new IndexedRemovalPool<AssetId>(nonStreamingIds);
            foreach (var sound in nonStreaming)
            {
                int index = context.Random.Next(0, nonStreamingPool.RemainingCount);
                sound.SoundAssetId = nonStreamingPool.TakeAt(index);
            }

            var streamingIds = new AssetId[streaming.Count];
            for (int i = 0; i < streaming.Count; i++)
                streamingIds[i] = streaming[i].SoundAssetId;

            var streamingPool = new IndexedRemovalPool<AssetId>(streamingIds);
            foreach (var sound in streaming)
            {
                int index = context.Random.Next(0, streamingPool.RemainingCount);
                sound.SoundAssetId = streamingPool.TakeAt(index);
            }

            return true;
        }

        private bool RandomizeSoundInfoHeaders(
            SoundInfoAsset sndi,
            bool mixTypes,
            bool scoobyBoot,
            bool limited,
            List<AssetHost> modifiedHosts)
        {
            var soundHostsById = new Dictionary<uint, AssetHost>();
            var modifiedHostSet = new HashSet<AssetHost>(modifiedHosts);

            AssetHost ResolveSoundHost(uint soundAssetId)
            {
                if (!soundHostsById.TryGetValue(soundAssetId, out var soundHost))
                {
                    soundHost = context.GetAssetHost(soundAssetId);
                    soundHostsById[soundAssetId] = soundHost;
                }
                return soundHost;
            }

            byte[] ReadSoundPayload(uint soundAssetId)
            {
                var soundHost = ResolveSoundHost(soundAssetId);
                return context.TryGetPayloadData(soundHost, out var data) ? data : [];
            }

            void WriteSoundPayload(uint soundAssetId, byte[] data)
            {
                var soundHost = ResolveSoundHost(soundAssetId);
                context.SetPayloadData(soundHost, data);
                if (modifiedHostSet.Add(soundHost))
                    modifiedHosts.Add(soundHost);
            }

            if (scoobyBoot)
            {
                var poolItems = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>();
                var targets = new List<(int Index, uint OriginalId)>();

                for (int i = 0; i < sndi.Streams.Count; i++)
                {
                    uint soundId = sndi.Streams[i].SoundAssetId.Value;
                    var soundHost = ResolveSoundHost(soundId);
                    if (!soundHost.AssetName.Contains("thera"))
                    {
                        poolItems.Add((sndi.Streams[i], ReadSoundPayload(soundId)));
                        targets.Add((i, soundId));
                    }
                }

                var pool = new IndexedRemovalPool<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(poolItems);
                foreach (var (i, originalId) in targets)
                {
                    int index = context.Random.Next(0, pool.RemainingCount);
                    var (pickedHeader, pickedData) = pool.TakeAt(index);

                    pickedHeader.SoundAssetId = new AssetId(originalId);
                    sndi.Streams[i] = pickedHeader;
                    WriteSoundPayload(originalId, pickedData);
                }
            }
            else if (mixTypes)
            {
                int effectCount = sndi.Effects.Count;
                int streamCount = sndi.Streams.Count;
                var poolItems = new (SoundInfoAsset.SoundHeader Header, byte[] Data)[effectCount + streamCount];
                var originalEffectIds = new uint[effectCount];
                var originalStreamIds = new uint[streamCount];

                for (int i = 0; i < effectCount; i++)
                {
                    uint id = sndi.Effects[i].SoundAssetId.Value;
                    originalEffectIds[i] = id;
                    poolItems[i] = (sndi.Effects[i], ReadSoundPayload(id));
                }

                for (int i = 0; i < streamCount; i++)
                {
                    uint id = sndi.Streams[i].SoundAssetId.Value;
                    originalStreamIds[i] = id;
                    var pooledHeader = context.Platform == Platform.PlayStation2
                        ? CloneSoundHeader(sndi.Streams[i])
                        : sndi.Streams[i];
                    poolItems[effectCount + i] = (pooledHeader, ReadSoundPayload(id));
                }

                var pool = new IndexedRemovalPool<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(poolItems);
                for (int i = 0; i < originalEffectIds.Length; i++)
                {
                    uint originalId = originalEffectIds[i];
                    int index = context.Random.Next(0, pool.RemainingCount);
                    var (pickedHeader, pickedData) = pool.TakeAt(index);

                    pickedHeader.SoundAssetId = new AssetId(originalId);
                    sndi.Effects[i] = pickedHeader;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (context.Platform != Platform.PlayStation2)
                {
                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = context.Random.Next(0, pool.RemainingCount);
                        var (pickedHeader, pickedData) = pool.TakeAt(index);

                        pickedHeader.SoundAssetId = new AssetId(originalId);
                        sndi.Streams[i] = pickedHeader;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }
            else
            {
                if (limited)
                {
                    string[] limitedNames = GetLimitedSoundRandomizerNamesBfbb(context.LevelName);
                    if (limitedNames.Length > 0 && sndi.Effects.Count > 0)
                    {
                        var targetIds = new uint[limitedNames.Length];
                        var firstIndexByTargetId = new Dictionary<uint, int>(limitedNames.Length);
                        for (int i = 0; i < limitedNames.Length; i++)
                        {
                            uint targetId = new AssetID(limitedNames[i]);
                            targetIds[i] = targetId;
                            firstIndexByTargetId.TryAdd(targetId, -1);
                        }

                        int unmatchedCount = firstIndexByTargetId.Count;
                        for (int j = 0; j < sndi.Effects.Count && unmatchedCount > 0; j++)
                        {
                            uint effectId = sndi.Effects[j].SoundAssetId.Value;
                            if (firstIndexByTargetId.TryGetValue(effectId, out int existingIndex) && existingIndex < 0)
                            {
                                firstIndexByTargetId[effectId] = j;
                                unmatchedCount--;
                            }
                        }

                        var effectPoolItems = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(limitedNames.Length);
                        var effectTargets = new List<(int Index, uint OriginalId)>(limitedNames.Length);
                        for (int i = 0; i < targetIds.Length; i++)
                        {
                            uint targetId = targetIds[i];
                            int idx = firstIndexByTargetId[targetId];
                            if (idx >= 0)
                            {
                                effectPoolItems.Add((sndi.Effects[idx], ReadSoundPayload(targetId)));
                                effectTargets.Add((idx, targetId));
                            }
                        }

                        var effectPool = new IndexedRemovalPool<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(effectPoolItems);
                        foreach (var (i, originalId) in effectTargets)
                        {
                            int index = context.Random.Next(0, effectPool.RemainingCount);
                            var (pickedHeader, pickedData) = effectPool.TakeAt(index);

                            pickedHeader.SoundAssetId = new AssetId(originalId);
                            sndi.Effects[i] = pickedHeader;
                            WriteSoundPayload(originalId, pickedData);
                        }
                    }
                }
                else
                {
                    int effectCount = sndi.Effects.Count;
                    var effectPoolItems = new (SoundInfoAsset.SoundHeader Header, byte[] Data)[effectCount];
                    var originalEffectIds = new uint[effectCount];
                    for (int i = 0; i < effectCount; i++)
                    {
                        uint id = sndi.Effects[i].SoundAssetId.Value;
                        originalEffectIds[i] = id;
                        effectPoolItems[i] = (sndi.Effects[i], ReadSoundPayload(id));
                    }

                    var effectPool = new IndexedRemovalPool<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(effectPoolItems);
                    for (int i = 0; i < originalEffectIds.Length; i++)
                    {
                        uint originalId = originalEffectIds[i];
                        int index = context.Random.Next(0, effectPool.RemainingCount);
                        var (pickedHeader, pickedData) = effectPool.TakeAt(index);

                        pickedHeader.SoundAssetId = new AssetId(originalId);
                        sndi.Effects[i] = pickedHeader;
                        WriteSoundPayload(originalId, pickedData);
                    }

                    int streamCount = sndi.Streams.Count;
                    var streamPoolItems = new (SoundInfoAsset.SoundHeader Header, byte[] Data)[streamCount];
                    var originalStreamIds = new uint[streamCount];
                    for (int i = 0; i < streamCount; i++)
                    {
                        uint id = sndi.Streams[i].SoundAssetId.Value;
                        originalStreamIds[i] = id;
                        streamPoolItems[i] = (sndi.Streams[i], ReadSoundPayload(id));
                    }

                    var streamPool = new IndexedRemovalPool<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(streamPoolItems);
                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = context.Random.Next(0, streamPool.RemainingCount);
                        var (pickedHeader, pickedData) = streamPool.TakeAt(index);

                        pickedHeader.SoundAssetId = new AssetId(originalId);
                        sndi.Streams[i] = pickedHeader;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }

            return true;
        }

        private static SoundInfoAsset.SoundHeader CloneSoundHeader(SoundInfoAsset.SoundHeader header)
        {
            ArgumentNullException.ThrowIfNull(header);

            switch (header)
            {
                case SoundInfoAsset.VagHeader vag:
                {
                    var clone = new SoundInfoAsset.VagHeader
                    {
                        Magic = vag.Magic,
                        Version = vag.Version,
                        SoundAssetId = vag.SoundAssetId,
                        DataSize = vag.DataSize,
                        SampleRate = vag.SampleRate
                    };

                    clone.Unknown.Clear();
                    if (vag.Unknown != null)
                    {
                        foreach (byte b in vag.Unknown)
                            clone.Unknown.Add(b);
                    }

                    clone.Name.Clear();
                    if (vag.Name != null)
                    {
                        foreach (byte b in vag.Name)
                            clone.Name.Add(b);
                    }

                    return clone;
                }
                case SoundInfoAsset.DspHeader dsp:
                {
                    var clone = new SoundInfoAsset.DspHeader
                    {
                        SoundAssetId = dsp.SoundAssetId,
                        SampleCount = dsp.SampleCount,
                        NibbleCount = dsp.NibbleCount,
                        SampleRate = dsp.SampleRate,
                        IsLooped = dsp.IsLooped,
                        Format = dsp.Format,
                        LoopStart = dsp.LoopStart,
                        LoopEnd = dsp.LoopEnd,
                        InitialOffset = dsp.InitialOffset,
                        Gain = dsp.Gain,
                        PredictorScale = dsp.PredictorScale,
                        History1 = dsp.History1,
                        History2 = dsp.History2,
                        LoopPredictorScale = dsp.LoopPredictorScale,
                        LoopHistory1 = dsp.LoopHistory1,
                        LoopHistory2 = dsp.LoopHistory2
                    };

                    clone.Coefficients.Clear();
                    if (dsp.Coefficients != null)
                    {
                        foreach (short c in dsp.Coefficients)
                            clone.Coefficients.Add(c);
                    }

                    clone.Unknown.Clear();
                    if (dsp.Unknown != null)
                    {
                        foreach (byte b in dsp.Unknown)
                            clone.Unknown.Add(b);
                    }

                    return clone;
                }
                case SoundInfoAsset.WaveHeader wave:
                {
                    return new SoundInfoAsset.WaveHeader
                    {
                        SoundAssetId = wave.SoundAssetId,
                        Format = wave.Format,
                        ChannelCount = wave.ChannelCount,
                        SampleRate = wave.SampleRate,
                        AverageBytesPerSecond = wave.AverageBytesPerSecond,
                        BlockAlign = wave.BlockAlign,
                        BitsPerSample = wave.BitsPerSample,
                        ExtraSize = wave.ExtraSize,
                        SamplesPerBlock = wave.SamplesPerBlock,
                        DataSize = wave.DataSize,
                        Playback = wave.Playback
                    };
                }
                default:
                    throw new NotSupportedException($"Unsupported SoundHeader type: {header.GetType().FullName}");
            }
        }
    }
}
