using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using static IndustrialPark.Randomizer.RandomizerHelper;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles texture shuffling, SoundInfo/SNDI randomization, RenderWare level model
    /// invisibility, material/vertex color shuffling, and monster token extraction.
    /// Uses <see cref="RenderWareModelSectionUtility"/> exclusively for RenderWare section I/O.
    /// Strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class MediaAndModelRandomizerPass
    {
        private readonly IRandomizerArchiveContext context;

        public MediaAndModelRandomizerPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool RandomizeTextures(bool hud)
        {
            var hosts = context.GetHostsWhere(
                host => host.AssetType == AssetType.Texture &&
                        (!hud || host.AssetName.ToLowerInvariant().Contains("rw3")));

            var validHosts = new List<AssetHost>(hosts.Count);
            var datas = new List<byte[]>(hosts.Count);
            foreach (var host in hosts)
            {
                if (!context.TryGetPayloadData(host, out var data))
                    continue;
                validHosts.Add(host);
                datas.Add(data);
            }

            if (validHosts.Count < 2)
                return false;

            foreach (var host in validHosts)
            {
                int index = context.Random.Next(0, datas.Count);
                context.SetPayloadData(host, datas[index]);
                datas.RemoveAt(index);
            }

            context.CommitAssetHosts(validHosts);
            return true;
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

            var nonStreamingIds = nonStreaming.Select(s => s.SoundAssetId).ToList();
            foreach (var sound in nonStreaming)
            {
                int index = context.Random.Next(0, nonStreamingIds.Count);
                sound.SoundAssetId = nonStreamingIds[index];
                nonStreamingIds.RemoveAt(index);
            }

            var streamingIds = streaming.Select(s => s.SoundAssetId).ToList();
            foreach (var sound in streaming)
            {
                int index = context.Random.Next(0, streamingIds.Count);
                sound.SoundAssetId = streamingIds[index];
                streamingIds.RemoveAt(index);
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
                var pool = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>();
                var targets = new List<(int Index, uint OriginalId)>();

                for (int i = 0; i < sndi.Streams.Count; i++)
                {
                    uint soundId = sndi.Streams[i].SoundAssetId.Value;
                    var soundHost = ResolveSoundHost(soundId);
                    if (!soundHost.AssetName.Contains("thera"))
                    {
                        pool.Add((sndi.Streams[i], ReadSoundPayload(soundId)));
                        targets.Add((i, soundId));
                    }
                }

                foreach (var (i, originalId) in targets)
                {
                    int index = context.Random.Next(0, pool.Count);
                    var (pickedHeader, pickedData) = pool[index];
                    pool.RemoveAt(index);

                    pickedHeader.SoundAssetId = new AssetId(originalId);
                    sndi.Streams[i] = pickedHeader;
                    WriteSoundPayload(originalId, pickedData);
                }
            }
            else if (mixTypes)
            {
                var pool = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(
                    sndi.Effects.Count + sndi.Streams.Count);
                var originalEffectIds = new uint[sndi.Effects.Count];
                var originalStreamIds = new uint[sndi.Streams.Count];

                for (int i = 0; i < sndi.Effects.Count; i++)
                {
                    uint id = sndi.Effects[i].SoundAssetId.Value;
                    originalEffectIds[i] = id;
                    pool.Add((sndi.Effects[i], ReadSoundPayload(id)));
                }

                for (int i = 0; i < sndi.Streams.Count; i++)
                {
                    uint id = sndi.Streams[i].SoundAssetId.Value;
                    originalStreamIds[i] = id;
                    var pooledHeader = context.Platform == Platform.PlayStation2
                        ? CloneSoundHeader(sndi.Streams[i])
                        : sndi.Streams[i];
                    pool.Add((pooledHeader, ReadSoundPayload(id)));
                }

                for (int i = 0; i < originalEffectIds.Length; i++)
                {
                    uint originalId = originalEffectIds[i];
                    int index = context.Random.Next(0, pool.Count);
                    var (pickedHeader, pickedData) = pool[index];
                    pool.RemoveAt(index);

                    pickedHeader.SoundAssetId = new AssetId(originalId);
                    sndi.Effects[i] = pickedHeader;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (context.Platform != Platform.PlayStation2)
                {
                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = context.Random.Next(0, pool.Count);
                        var (pickedHeader, pickedData) = pool[index];
                        pool.RemoveAt(index);

                        pickedHeader.SoundAssetId = new AssetId(originalId);
                        sndi.Streams[i] = pickedHeader;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }
            else
            {
                var effectPool = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>();
                var effectTargets = new List<(int Index, uint OriginalId)>();

                if (limited)
                {
                    foreach (string soundName in GetLimitedSoundRandomizerNamesBfbb(context.LevelName))
                    {
                        uint targetId = new AssetID(soundName);
                        int idx = -1;
                        for (int j = 0; j < sndi.Effects.Count; j++)
                        {
                            if (sndi.Effects[j].SoundAssetId.Value == targetId)
                            {
                                idx = j;
                                break;
                            }
                        }
                        if (idx >= 0)
                        {
                            effectPool.Add((sndi.Effects[idx], ReadSoundPayload(targetId)));
                            effectTargets.Add((idx, targetId));
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < sndi.Effects.Count; i++)
                    {
                        uint id = sndi.Effects[i].SoundAssetId.Value;
                        effectPool.Add((sndi.Effects[i], ReadSoundPayload(id)));
                        effectTargets.Add((i, id));
                    }
                }

                foreach (var (i, originalId) in effectTargets)
                {
                    int index = context.Random.Next(0, effectPool.Count);
                    var (pickedHeader, pickedData) = effectPool[index];
                    effectPool.RemoveAt(index);

                    pickedHeader.SoundAssetId = new AssetId(originalId);
                    sndi.Effects[i] = pickedHeader;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (!limited)
                {
                    var streamPool = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(sndi.Streams.Count);
                    var originalStreamIds = new uint[sndi.Streams.Count];
                    for (int i = 0; i < sndi.Streams.Count; i++)
                    {
                        uint id = sndi.Streams[i].SoundAssetId.Value;
                        originalStreamIds[i] = id;
                        streamPool.Add((sndi.Streams[i], ReadSoundPayload(id)));
                    }

                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = context.Random.Next(0, streamPool.Count);
                        var (pickedHeader, pickedData) = streamPool[index];
                        streamPool.RemoveAt(index);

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

        internal bool RandomizeSoundInfoLegacyFallback(
            AssetHost host,
            bool mixTypes,
            bool scoobyBoot,
            bool limited,
            List<AssetHost> modifiedHosts)
        {
            if (host.LegacyAsset is AssetSNDI_GCN_V2 sndi2)
            {
                var assetIds = new List<uint>();
                if (sndi2.Entry_Sounds != null)
                {
                    foreach (var u in sndi2.Entry_Sounds.SampleHeader)
                        assetIds.Add(u.Sound);

                    foreach (var u in sndi2.Entry_Sounds.SampleHeader)
                    {
                        int index = context.Random.Next(0, assetIds.Count);
                        u.Sound = assetIds[index];
                        assetIds.RemoveAt(index);
                    }
                }

                assetIds.Clear();
                foreach (var v in sndi2.Entries_StreamingSounds)
                    foreach (var u in v.SampleHeader)
                        assetIds.Add(u.Sound);

                foreach (var v in sndi2.Entries_StreamingSounds)
                    foreach (var u in v.SampleHeader)
                    {
                        int index = context.Random.Next(0, assetIds.Count);
                        u.Sound = assetIds[index];
                        assetIds.RemoveAt(index);
                    }

                return true;
            }

            if (host.LegacyAsset is AssetSNDI_GCN_V1 sndi1)
            {
                return RandomizeLegacySoundEntries(
                    sndi1.Entries_SND ?? [],
                    sndi1.Entries_SNDS ?? [],
                    e => (uint)e.Sound,
                    (e, id) => e.Sound = id,
                    mixTypes,
                    scoobyBoot,
                    limited,
                    modifiedHosts);
            }

            if (host.LegacyAsset is AssetSNDI_PS2 sndiPs2)
            {
                return RandomizeLegacySoundEntries(
                    sndiPs2.Entries_SND ?? [],
                    sndiPs2.Entries_SNDS ?? [],
                    e => (uint)e.SoundAssetID,
                    (e, id) => e.SoundAssetID = id,
                    mixTypes,
                    scoobyBoot,
                    limited,
                    modifiedHosts,
                    cloneEntry: e => e.Clone());
            }

            if (host.LegacyAsset is AssetSNDI_XBOX sndiXbox)
            {
                return RandomizeLegacySoundEntries(
                    sndiXbox.Entries_SND ?? [],
                    sndiXbox.Entries_SNDS ?? [],
                    e => (uint)e.Sound,
                    (e, id) => e.Sound = id,
                    mixTypes,
                    scoobyBoot,
                    limited,
                    modifiedHosts);
            }

            return false;
        }

        private bool RandomizeLegacySoundEntries<TEntry>(
            TEntry[] effects,
            TEntry[] streams,
            Func<TEntry, uint> getId,
            Action<TEntry, uint> setId,
            bool mixTypes,
            bool scoobyBoot,
            bool limited,
            List<AssetHost> modifiedHosts,
            Func<TEntry, TEntry> cloneEntry = null)
        {
            var soundHostsById = new Dictionary<uint, AssetHost>();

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
                if (!modifiedHosts.Contains(soundHost))
                    modifiedHosts.Add(soundHost);
            }

            if (scoobyBoot)
            {
                var pool = new List<(TEntry Entry, byte[] Data)>();
                var targets = new List<(int Index, uint OriginalId)>();

                for (int i = 0; i < streams.Length; i++)
                {
                    uint soundId = getId(streams[i]);
                    var soundHost = ResolveSoundHost(soundId);
                    if (!soundHost.AssetName.Contains("thera"))
                    {
                        pool.Add((streams[i], ReadSoundPayload(soundId)));
                        targets.Add((i, soundId));
                    }
                }

                foreach (var (i, originalId) in targets)
                {
                    int index = context.Random.Next(0, pool.Count);
                    var (pickedEntry, pickedData) = pool[index];
                    pool.RemoveAt(index);

                    setId(pickedEntry, originalId);
                    streams[i] = pickedEntry;
                    WriteSoundPayload(originalId, pickedData);
                }
            }
            else if (mixTypes)
            {
                var pool = new List<(TEntry Entry, byte[] Data)>(effects.Length + streams.Length);
                var originalEffectIds = new uint[effects.Length];
                var originalStreamIds = new uint[streams.Length];

                for (int i = 0; i < effects.Length; i++)
                {
                    uint id = getId(effects[i]);
                    originalEffectIds[i] = id;
                    pool.Add((effects[i], ReadSoundPayload(id)));
                }

                for (int i = 0; i < streams.Length; i++)
                {
                    uint id = getId(streams[i]);
                    originalStreamIds[i] = id;
                    TEntry pooledEntry = context.Platform == Platform.PlayStation2 && cloneEntry != null
                        ? cloneEntry(streams[i])
                        : streams[i];
                    pool.Add((pooledEntry, ReadSoundPayload(id)));
                }

                for (int i = 0; i < originalEffectIds.Length; i++)
                {
                    uint originalId = originalEffectIds[i];
                    int index = context.Random.Next(0, pool.Count);
                    var (pickedEntry, pickedData) = pool[index];
                    pool.RemoveAt(index);

                    setId(pickedEntry, originalId);
                    effects[i] = pickedEntry;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (context.Platform != Platform.PlayStation2)
                {
                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = context.Random.Next(0, pool.Count);
                        var (pickedEntry, pickedData) = pool[index];
                        pool.RemoveAt(index);

                        setId(pickedEntry, originalId);
                        streams[i] = pickedEntry;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }
            else
            {
                var effectPool = new List<(TEntry Entry, byte[] Data)>();
                var effectTargets = new List<(int Index, uint OriginalId)>();

                if (limited)
                {
                    foreach (string soundName in GetLimitedSoundRandomizerNamesBfbb(context.LevelName))
                    {
                        uint targetId = new AssetID(soundName);
                        int idx = -1;
                        for (int j = 0; j < effects.Length; j++)
                        {
                            if (getId(effects[j]) == targetId)
                            {
                                idx = j;
                                break;
                            }
                        }
                        if (idx >= 0)
                        {
                            effectPool.Add((effects[idx], ReadSoundPayload(targetId)));
                            effectTargets.Add((idx, targetId));
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < effects.Length; i++)
                    {
                        uint id = getId(effects[i]);
                        effectPool.Add((effects[i], ReadSoundPayload(id)));
                        effectTargets.Add((i, id));
                    }
                }

                foreach (var (i, originalId) in effectTargets)
                {
                    int index = context.Random.Next(0, effectPool.Count);
                    var (pickedEntry, pickedData) = effectPool[index];
                    effectPool.RemoveAt(index);

                    setId(pickedEntry, originalId);
                    effects[i] = pickedEntry;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (!limited)
                {
                    var streamPool = new List<(TEntry Entry, byte[] Data)>(streams.Length);
                    var originalStreamIds = new uint[streams.Length];
                    for (int i = 0; i < streams.Length; i++)
                    {
                        uint id = getId(streams[i]);
                        originalStreamIds[i] = id;
                        streamPool.Add((streams[i], ReadSoundPayload(id)));
                    }

                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = context.Random.Next(0, streamPool.Count);
                        var (pickedEntry, pickedData) = streamPool[index];
                        streamPool.RemoveAt(index);

                        setId(pickedEntry, originalId);
                        streams[i] = pickedEntry;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }

            return true;
        }

        public bool MakeLevelInvisible()
        {
            var hosts = context.GetHostsWhere(host => host.AssetType == AssetType.JSP && !host.AssetKind.IsJspInfo);
            var modifiedHosts = new List<AssetHost>();

            foreach (var host in hosts)
            {
                try
                {
                    if (!context.TryGetPayloadData(host, out var data))
                        continue;

                    RWSection[] sections = RenderWareModelSectionUtility.ReadSections(data, out int renderWareVersion, treatStuffAsByteArray: true);
                    if (sections.Length == 0)
                        continue;

                    foreach (var rws in sections)
                        if (rws is Clump_0010 clump)
                            foreach (var atomic in clump.atomicList)
                                atomic.atomicStruct.flags = AtomicFlags.None;

                    context.SetPayloadData(host, RenderWareModelSectionUtility.ExportSections(sections, renderWareVersion, treatStuffAsByteArray: true));
                    modifiedHosts.Add(host);
                }
                catch { }
            }

            context.CommitAssetHosts(modifiedHosts);
            return hosts.Count != 0;
        }

        public bool ShuffleLevelModelColors(bool brightColors, bool strongColors, bool vertexColors) =>
            vertexColors
                ? ShuffleLevelModelVertexColors(brightColors, strongColors)
                : ShuffleLevelModelMaterialColors(brightColors, strongColors);

        public bool ShuffleLevelModelMaterialColors(bool brightColors, bool strongColors)
        {
            var hosts = context.GetHostsWhere(host => host.AssetType == AssetType.JSP && !host.AssetKind.IsJspInfo);
            bool colored = false;
            var modifiedHosts = new List<AssetHost>();
            Func<Vector3> nextColorVector = () => GetRandomColorVector(context.Random, brightColors, strongColors);

            foreach (var host in hosts)
            {
                try
                {
                    if (!context.TryGetPayloadData(host, out var data))
                        continue;

                    if (!TryApplyMaterialColorsToRwModel(data, nextColorVector, out var updated))
                        continue;

                    context.SetPayloadData(host, updated);
                    modifiedHosts.Add(host);
                    colored = true;
                }
                catch { }
            }

            context.CommitAssetHosts(modifiedHosts);
            return colored;
        }

        public static bool TryApplyMaterialColorsToRwModel(
            byte[] data,
            Func<Vector3> nextColorVector,
            out byte[] updatedData)
            => RenderWareModelSectionUtility.TryApplyMaterialColors(data, nextColorVector, out updatedData);

        public static bool TryApplyMaterialColorsToRwModel(
            byte[] data,
            Func<Vector3> nextColorVector,
            Func<byte[], (RWSection[] Sections, int RenderWareVersion)> parseModel,
            out byte[] updatedData)
            => RenderWareModelSectionUtility.TryApplyMaterialColors(data, nextColorVector, parseModel, out updatedData);

        public bool ShuffleLevelModelVertexColors(bool brightColors, bool strongColors)
        {
            var hosts = context.GetHostsWhere(host => host.AssetType == AssetType.JSP && !host.AssetKind.IsJspInfo);
            bool colored = false;
            var modifiedHosts = new List<AssetHost>();

            foreach (var host in hosts)
            {
                try
                {
                    if (!context.TryGetPayloadData(host, out var data))
                        continue;

                    var (updated, _) = RenderWareModelSectionUtility.ApplyVertexColors(data, oldColor =>
                    {
                        var c = GetRandomColorVector(context.Random, brightColors, strongColors);
                        return new Vector4(c.X, c.Y, c.Z, oldColor.W);
                    });

                    context.SetPayloadData(host, updated);
                    modifiedHosts.Add(host);
                    colored = true;
                }
                catch { }
            }

            context.CommitAssetHosts(modifiedHosts);
            return colored;
        }

        public void GetMonsterTokens(Dictionary<uint, List<AssetHost>> tokens)
        {
            if (tokens == null || context.LevelName == "h003")
                return;

            var modelHosts = context.GetHostsWhere(h => h.AssetType == AssetType.Model && h.AssetName.Contains("token"));
            foreach (var modelHost in modelHosts)
            {
                if (!tokens.TryGetValue(modelHost.AssetID, out var list))
                {
                    list = new List<AssetHost>();
                    tokens[modelHost.AssetID] = list;
                }

                list.Add(modelHost);

                var textureNames = context.TryGetPayloadData(modelHost, out var data)
                    ? RenderWareModelSectionUtility.ExtractTextureNames(data)
                    : Array.Empty<string>();

                if (textureNames.Length > 0)
                {
                    var textureHosts = context.GetHostsWhere(
                        h => h.AssetType == AssetType.Texture &&
                             textureNames.Any(t => h.AssetName.Contains(t)));
                    list.AddRange(textureHosts);
                }
            }
        }
    }
}
