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
    }
}
