using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using static IndustrialPark.Randomizer.RandomizerHelper;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Legacy SNDI randomization fallback helpers for non-EvilHop-typed SoundInfo assets.
    /// Strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    internal static class SoundInfoLegacyFallbackHelper
    {
        public static bool RandomizeSoundInfoLegacyFallback(
            IRandomizerArchiveContext context,
            AssetHost host,
            bool mixTypes,
            bool scoobyBoot,
            bool limited,
            List<AssetHost> modifiedHosts)
        {
            if (host.LegacyAsset is AssetSNDI_GCN_V2 sndi2)
            {
                if (sndi2.Entry_Sounds != null)
                {
                    var sampleHeaders = sndi2.Entry_Sounds.SampleHeader;
                    var soundIds = new uint[sampleHeaders.Length];
                    for (int i = 0; i < sampleHeaders.Length; i++)
                        soundIds[i] = sampleHeaders[i].Sound;

                    var soundIdPool = new IndexedRemovalPool<uint>(soundIds);
                    for (int i = 0; i < sampleHeaders.Length; i++)
                    {
                        int index = context.Random.Next(0, soundIdPool.RemainingCount);
                        sampleHeaders[i].Sound = soundIdPool.TakeAt(index);
                    }
                }

                int streamingCount = 0;
                foreach (var v in sndi2.Entries_StreamingSounds)
                    streamingCount += v.SampleHeader.Length;

                var streamingIds = new uint[streamingCount];
                int streamingCursor = 0;
                foreach (var v in sndi2.Entries_StreamingSounds)
                    foreach (var u in v.SampleHeader)
                        streamingIds[streamingCursor++] = u.Sound;

                var streamingIdPool = new IndexedRemovalPool<uint>(streamingIds);
                foreach (var v in sndi2.Entries_StreamingSounds)
                    foreach (var u in v.SampleHeader)
                    {
                        int index = context.Random.Next(0, streamingIdPool.RemainingCount);
                        u.Sound = streamingIdPool.TakeAt(index);
                    }

                return true;
            }

            if (host.LegacyAsset is AssetSNDI_GCN_V1 sndi1)
            {
                return RandomizeLegacySoundEntries(
                    context,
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
                    context,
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
                    context,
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

        private static bool RandomizeLegacySoundEntries<TEntry>(
            IRandomizerArchiveContext context,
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
                var poolItems = new List<(TEntry Entry, byte[] Data)>();
                var targets = new List<(int Index, uint OriginalId)>();

                for (int i = 0; i < streams.Length; i++)
                {
                    uint soundId = getId(streams[i]);
                    var soundHost = ResolveSoundHost(soundId);
                    if (!soundHost.AssetName.Contains("thera"))
                    {
                        poolItems.Add((streams[i], ReadSoundPayload(soundId)));
                        targets.Add((i, soundId));
                    }
                }

                var pool = new IndexedRemovalPool<(TEntry Entry, byte[] Data)>(poolItems);
                foreach (var (i, originalId) in targets)
                {
                    int index = context.Random.Next(0, pool.RemainingCount);
                    var (pickedEntry, pickedData) = pool.TakeAt(index);

                    setId(pickedEntry, originalId);
                    streams[i] = pickedEntry;
                    WriteSoundPayload(originalId, pickedData);
                }
            }
            else if (mixTypes)
            {
                int effectCount = effects.Length;
                int streamCount = streams.Length;
                var poolItems = new (TEntry Entry, byte[] Data)[effectCount + streamCount];
                var originalEffectIds = new uint[effectCount];
                var originalStreamIds = new uint[streamCount];

                for (int i = 0; i < effectCount; i++)
                {
                    uint id = getId(effects[i]);
                    originalEffectIds[i] = id;
                    poolItems[i] = (effects[i], ReadSoundPayload(id));
                }

                for (int i = 0; i < streamCount; i++)
                {
                    uint id = getId(streams[i]);
                    originalStreamIds[i] = id;
                    TEntry pooledEntry = context.Platform == Platform.PlayStation2 && cloneEntry != null
                        ? cloneEntry(streams[i])
                        : streams[i];
                    poolItems[effectCount + i] = (pooledEntry, ReadSoundPayload(id));
                }

                var pool = new IndexedRemovalPool<(TEntry Entry, byte[] Data)>(poolItems);
                for (int i = 0; i < originalEffectIds.Length; i++)
                {
                    uint originalId = originalEffectIds[i];
                    int index = context.Random.Next(0, pool.RemainingCount);
                    var (pickedEntry, pickedData) = pool.TakeAt(index);

                    setId(pickedEntry, originalId);
                    effects[i] = pickedEntry;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (context.Platform != Platform.PlayStation2)
                {
                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = context.Random.Next(0, pool.RemainingCount);
                        var (pickedEntry, pickedData) = pool.TakeAt(index);

                        setId(pickedEntry, originalId);
                        streams[i] = pickedEntry;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }
            else
            {
                if (limited)
                {
                    string[] limitedNames = GetLimitedSoundRandomizerNamesBfbb(context.LevelName);
                    if (limitedNames.Length > 0 && effects.Length > 0)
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
                        for (int j = 0; j < effects.Length && unmatchedCount > 0; j++)
                        {
                            uint effectId = getId(effects[j]);
                            if (firstIndexByTargetId.TryGetValue(effectId, out int existingIndex) && existingIndex < 0)
                            {
                                firstIndexByTargetId[effectId] = j;
                                unmatchedCount--;
                            }
                        }

                        var effectPoolItems = new List<(TEntry Entry, byte[] Data)>(limitedNames.Length);
                        var effectTargets = new List<(int Index, uint OriginalId)>(limitedNames.Length);
                        for (int i = 0; i < targetIds.Length; i++)
                        {
                            uint targetId = targetIds[i];
                            int idx = firstIndexByTargetId[targetId];
                            if (idx >= 0)
                            {
                                effectPoolItems.Add((effects[idx], ReadSoundPayload(targetId)));
                                effectTargets.Add((idx, targetId));
                            }
                        }

                        var effectPool = new IndexedRemovalPool<(TEntry Entry, byte[] Data)>(effectPoolItems);
                        foreach (var (i, originalId) in effectTargets)
                        {
                            int index = context.Random.Next(0, effectPool.RemainingCount);
                            var (pickedEntry, pickedData) = effectPool.TakeAt(index);

                            setId(pickedEntry, originalId);
                            effects[i] = pickedEntry;
                            WriteSoundPayload(originalId, pickedData);
                        }
                    }
                }
                else
                {
                    int effectCount = effects.Length;
                    var effectPoolItems = new (TEntry Entry, byte[] Data)[effectCount];
                    var originalEffectIds = new uint[effectCount];
                    for (int i = 0; i < effectCount; i++)
                    {
                        uint id = getId(effects[i]);
                        originalEffectIds[i] = id;
                        effectPoolItems[i] = (effects[i], ReadSoundPayload(id));
                    }

                    var effectPool = new IndexedRemovalPool<(TEntry Entry, byte[] Data)>(effectPoolItems);
                    for (int i = 0; i < originalEffectIds.Length; i++)
                    {
                        uint originalId = originalEffectIds[i];
                        int index = context.Random.Next(0, effectPool.RemainingCount);
                        var (pickedEntry, pickedData) = effectPool.TakeAt(index);

                        setId(pickedEntry, originalId);
                        effects[i] = pickedEntry;
                        WriteSoundPayload(originalId, pickedData);
                    }

                    int streamCount = streams.Length;
                    var streamPoolItems = new (TEntry Entry, byte[] Data)[streamCount];
                    var originalStreamIds = new uint[streamCount];
                    for (int i = 0; i < streamCount; i++)
                    {
                        uint id = getId(streams[i]);
                        originalStreamIds[i] = id;
                        streamPoolItems[i] = (streams[i], ReadSoundPayload(id));
                    }

                    var streamPool = new IndexedRemovalPool<(TEntry Entry, byte[] Data)>(streamPoolItems);
                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = context.Random.Next(0, streamPool.RemainingCount);
                        var (pickedEntry, pickedData) = streamPool.TakeAt(index);

                        setId(pickedEntry, originalId);
                        streams[i] = pickedEntry;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }

            return true;
        }
    }
}
