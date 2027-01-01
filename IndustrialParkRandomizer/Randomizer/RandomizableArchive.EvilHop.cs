using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// EvilHop / <see cref="AssetHost"/> host access and adapter hooks for <see cref="RandomizableArchive"/>.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public partial class RandomizableArchive
    {
        private sealed class HostIndex
        {
            public readonly Dictionary<AssetType, List<(int Ordinal, AssetHost Host)>> ByType;
            public readonly Dictionary<AssetKind, List<(int Ordinal, AssetHost Host)>> ByKind;

            public HostIndex(
                Dictionary<AssetType, List<(int Ordinal, AssetHost Host)>> byType,
                Dictionary<AssetKind, List<(int Ordinal, AssetHost Host)>> byKind)
            {
                ByType = byType;
                ByKind = byKind;
            }
        }

        private HostIndex hostIndex;

        internal string EditorFilesFolderInternal => editorFilesFolder;
        internal Random RandomInternal => random;
        internal UnimportManifestCache UnimportManifestCacheInternal => unimportManifestCache;
        internal ImportHipCache ImportHipCacheInternal => importHipCache;
        internal IEnumerable<AssetHost> RawHostsInternal => assetRepository.Hosts;

        public AssetHost GetAssetHost(uint assetId)
        {
            var host = assetRepository.GetHost(assetId);
            return EnsurePreferredHost(host);
        }

        public IReadOnlyList<AssetHost> GetAssetHosts()
        {
            var hosts = new List<AssetHost>();
            foreach (var host in assetRepository.Hosts)
                hosts.Add(host);

            for (int i = 0; i < hosts.Count; i++)
                hosts[i] = EnsurePreferredHost(hosts[i]);

            return hosts;
        }

        public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset
        {
            if (assetRepository.TryGetHost(assetId, out var existing))
            {
                var candidate = EnsurePreferredHost(existing);
                if (candidate.IsEvilHopBacked && candidate.TryGetEvilHopAsset(out evilAsset))
                {
                    host = candidate;
                    return true;
                }
            }

            host = null;
            evilAsset = null;
            return false;
        }

        public void CommitAssetHost(AssetHost host)
        {
            ArgumentNullException.ThrowIfNull(host);

            if (host.IsEvilHopBacked)
            {
                assetRepository.AddHost(host);
                host.NotifyAssetChanged();
                return;
            }

            host.NotifyAssetChanged();
        }

        internal List<AssetHost> GetHostsByType(AssetType assetType)
        {
            if (!GetOrBuildHostIndex().ByType.TryGetValue(assetType, out var bucket))
                return new List<AssetHost>();

            return MaterializeHosts(bucket);
        }

        internal List<AssetHost> GetHostsByTypeWhereInternal(AssetType assetType, Func<AssetHost, bool> predicate)
        {
            ArgumentNullException.ThrowIfNull(predicate);

            if (!GetOrBuildHostIndex().ByType.TryGetValue(assetType, out var bucket))
                return new List<AssetHost>();

            return MaterializeHostsWhere(bucket, predicate);
        }

        internal List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate)
        {
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (predicate(existing))
                    result.Add(existing);
            }

            for (int i = 0; i < result.Count; i++)
                result[i] = EnsurePreferredHost(result[i]);

            return result;
        }

        internal AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default)
        {
            string baseName = string.IsNullOrEmpty(assetName)
                ? template.ToString().ToUpperInvariant()
                : assetName;
            string resolvedName = AssetService.GetUniqueAssetName(
                baseName,
                BKDRHash.Calculate(baseName),
                forceNumber: true,
                ignoreNumber: false,
                ContainsAsset);

            var (evilAsset, assetType) = RandomizerEvilHopHelpers.CreateRandomizerTemplateAsset(template, resolvedName, position, Game);
            AssetFlags flags = AssetService.AssetFlagsFromAssetType(assetType, Game, Platform);
            evilAsset.Physical.Flags = flags;

            var host = AssetHost.FromEvilHop(evilAsset, Game, Platform, flags: flags, formatProfile: FormatProfile);
            return AddNewAssetHost(host, -1);
        }

        internal bool TryGetHostInternal(uint assetId, out AssetHost host)
        {
            if (assetRepository.TryGetHost(assetId, out var existing))
            {
                host = EnsurePreferredHost(existing);
                return true;
            }

            host = null;
            return false;
        }

        internal List<AssetHost> GetHostsByKindInternal(AssetKind kind)
        {
            if (!GetOrBuildHostIndex().ByKind.TryGetValue(kind, out var bucket))
                return new List<AssetHost>();

            return MaterializeHosts(bucket);
        }

        internal List<AssetHost> GetHostsByTypesInternal(params AssetType[] assetTypes)
        {
            if (assetTypes == null || assetTypes.Length == 0)
                return new List<AssetHost>();

            var byType = GetOrBuildHostIndex().ByType;

            if (assetTypes.Length == 1)
            {
                if (!byType.TryGetValue(assetTypes[0], out var singleBucket))
                    return new List<AssetHost>();

                return MaterializeHosts(singleBucket);
            }

            List<(int Ordinal, AssetHost Host)> firstBucket = null;
            List<(int Ordinal, AssetHost Host)> secondBucket = null;
            List<List<(int Ordinal, AssetHost Host)>> matchedBuckets = null;
            int totalCount = 0;

            for (int i = 0; i < assetTypes.Length; i++)
            {
                var assetType = assetTypes[i];
                if (i > 0 && Array.IndexOf(assetTypes, assetType, 0, i) >= 0)
                    continue;

                if (!byType.TryGetValue(assetType, out var bucket))
                    continue;

                totalCount += bucket.Count;
                if (matchedBuckets != null)
                {
                    matchedBuckets.Add(bucket);
                }
                else if (firstBucket == null)
                {
                    firstBucket = bucket;
                }
                else if (secondBucket == null)
                {
                    secondBucket = bucket;
                }
                else
                {
                    matchedBuckets = new List<List<(int Ordinal, AssetHost Host)>>(assetTypes.Length)
                    {
                        firstBucket,
                        secondBucket,
                        bucket
                    };
                }
            }

            if (totalCount == 0)
                return new List<AssetHost>();

            if (matchedBuckets == null)
            {
                if (secondBucket == null)
                    return MaterializeHosts(firstBucket);

                return MergeTwoBuckets(firstBucket, secondBucket, totalCount);
            }

            return MergeBuckets(matchedBuckets, totalCount);
        }

        internal List<AssetHost> GetHostsByTypesWhereInternal(AssetType[] assetTypes, Func<AssetHost, bool> predicate)
        {
            ArgumentNullException.ThrowIfNull(predicate);

            if (assetTypes == null || assetTypes.Length == 0)
                return new List<AssetHost>();

            var byType = GetOrBuildHostIndex().ByType;

            if (assetTypes.Length == 1)
            {
                if (!byType.TryGetValue(assetTypes[0], out var singleBucket))
                    return new List<AssetHost>();

                return MaterializeHostsWhere(singleBucket, predicate);
            }

            List<(int Ordinal, AssetHost Host)> firstBucket = null;
            List<(int Ordinal, AssetHost Host)> secondBucket = null;
            List<List<(int Ordinal, AssetHost Host)>> matchedBuckets = null;
            int totalCount = 0;

            for (int i = 0; i < assetTypes.Length; i++)
            {
                var assetType = assetTypes[i];
                if (i > 0 && Array.IndexOf(assetTypes, assetType, 0, i) >= 0)
                    continue;

                if (!byType.TryGetValue(assetType, out var bucket))
                    continue;

                totalCount += bucket.Count;
                if (matchedBuckets != null)
                {
                    matchedBuckets.Add(bucket);
                }
                else if (firstBucket == null)
                {
                    firstBucket = bucket;
                }
                else if (secondBucket == null)
                {
                    secondBucket = bucket;
                }
                else
                {
                    matchedBuckets = new List<List<(int Ordinal, AssetHost Host)>>(assetTypes.Length)
                    {
                        firstBucket,
                        secondBucket,
                        bucket
                    };
                }
            }

            if (totalCount == 0)
                return new List<AssetHost>();

            if (matchedBuckets == null)
            {
                if (secondBucket == null)
                    return MaterializeHostsWhere(firstBucket, predicate);

                return MergeTwoBucketsWhere(firstBucket, secondBucket, predicate);
            }

            return MergeBucketsWhere(matchedBuckets, totalCount, predicate);
        }

        internal List<(AssetHost Host, T Asset)> GetEvilHopHostsByTypeInternal<T>(AssetType assetType) where T : EvilAsset
        {
            if (!GetOrBuildHostIndex().ByType.TryGetValue(assetType, out var bucket))
                return new List<(AssetHost, T)>();

            return MaterializeEvilHopHosts<T>(bucket);
        }

        internal List<(AssetHost Host, T Asset)> GetEvilHopHostsByKindInternal<T>(AssetKind kind) where T : EvilAsset
        {
            if (!GetOrBuildHostIndex().ByKind.TryGetValue(kind, out var bucket))
                return new List<(AssetHost, T)>();

            return MaterializeEvilHopHosts<T>(bucket);
        }

        internal void CommitAssetHostsInternal(IEnumerable<AssetHost> hosts)
        {
            foreach (var host in hosts)
                CommitAssetHost(host);
        }

        internal AssetHost AddNewAssetHostInternal(AssetHost host, int layerIndex = -1) =>
            AddNewAssetHost(host, layerIndex);

        internal AssetHost DuplicateHostInternal(AssetHost host)
        {
            var (clonedHost, layerIndex) = AssetService
                .DuplicateAssetHosts([host], GetLayerFromAssetID, ContainsAsset, true)
                .FirstOrDefault();
            AddNewAssetHost(clonedHost, layerIndex);
            return GetAssetHost(clonedHost.AssetID);
        }

        private void OnRepositoryHostAdded(AssetHost _)
        {
            InvalidateHostIndex();
        }

        private void OnRepositoryHostRemoved(AssetHost _, bool isDisposingArchive)
        {
            if (!isDisposingArchive)
                InvalidateHostIndex();
        }

        private void InvalidateHostIndex()
        {
            hostIndex = null;
        }

        private HostIndex GetOrBuildHostIndex()
        {
            var index = hostIndex;
            if (index != null)
                return index;

            var byType = new Dictionary<AssetType, List<(int Ordinal, AssetHost Host)>>();
            var byKind = new Dictionary<AssetKind, List<(int Ordinal, AssetHost Host)>>();

            int ordinal = 0;
            foreach (var host in assetRepository.Hosts)
            {
                var assetType = host.AssetType;
                var assetKind = host.AssetKind;

                if (!byType.TryGetValue(assetType, out var typeBucket))
                {
                    typeBucket = new List<(int Ordinal, AssetHost Host)>();
                    byType[assetType] = typeBucket;

                    if (assetType != AssetType.Dynamic && assetType != AssetType.JSP
                        && assetKind.DynamicKind == null && !assetKind.IsJspInfo)
                    {
                        byKind[assetKind] = typeBucket;
                    }
                }
                typeBucket.Add((ordinal, host));

                if (assetType == AssetType.Dynamic || assetType == AssetType.JSP
                    || assetKind.DynamicKind != null || assetKind.IsJspInfo)
                {
                    if (!byKind.TryGetValue(assetKind, out var kindBucket))
                    {
                        kindBucket = new List<(int Ordinal, AssetHost Host)>();
                        byKind[assetKind] = kindBucket;
                    }
                    kindBucket.Add((ordinal, host));
                }

                ordinal++;
            }

            index = new HostIndex(byType, byKind);
            hostIndex = index;
            return index;
        }

        private List<AssetHost> MaterializeHosts(List<(int Ordinal, AssetHost Host)> bucket)
        {
            var result = new List<AssetHost>(bucket.Count);
            for (int i = 0; i < bucket.Count; i++)
                result.Add(EnsurePreferredHost(bucket[i].Host));
            return result;
        }

        private List<AssetHost> MaterializeHostsWhere(
            List<(int Ordinal, AssetHost Host)> bucket,
            Func<AssetHost, bool> predicate)
        {
            var result = new List<AssetHost>();
            for (int i = 0; i < bucket.Count; i++)
            {
                var host = bucket[i].Host;
                if (predicate(host))
                    result.Add(EnsurePreferredHost(host));
            }
            return result;
        }

        private List<(AssetHost Host, T Asset)> MaterializeEvilHopHosts<T>(List<(int Ordinal, AssetHost Host)> bucket) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>(bucket.Count);
            for (int i = 0; i < bucket.Count; i++)
            {
                var host = EnsurePreferredHost(bucket[i].Host);
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out T typed))
                    result.Add((host, typed));
            }
            return result;
        }

        private List<AssetHost> MergeTwoBuckets(
            List<(int Ordinal, AssetHost Host)> first,
            List<(int Ordinal, AssetHost Host)> second,
            int totalCount)
        {
            var result = new List<AssetHost>(totalCount);
            int i = 0;
            int j = 0;
            int countA = first.Count;
            int countB = second.Count;

            while (i < countA && j < countB)
            {
                var entryA = first[i];
                var entryB = second[j];
                if (entryA.Ordinal < entryB.Ordinal)
                {
                    result.Add(EnsurePreferredHost(entryA.Host));
                    i++;
                }
                else
                {
                    result.Add(EnsurePreferredHost(entryB.Host));
                    j++;
                }
            }

            while (i < countA)
            {
                result.Add(EnsurePreferredHost(first[i].Host));
                i++;
            }

            while (j < countB)
            {
                result.Add(EnsurePreferredHost(second[j].Host));
                j++;
            }

            return result;
        }

        private List<AssetHost> MergeBuckets(
            List<List<(int Ordinal, AssetHost Host)>> buckets,
            int totalCount)
        {
            var result = new List<AssetHost>(totalCount);
            int bucketCount = buckets.Count;
            Span<int> cursors = bucketCount <= 16
                ? stackalloc int[bucketCount]
                : new int[bucketCount];

            for (int produced = 0; produced < totalCount; produced++)
            {
                int bestBucket = -1;
                int bestOrdinal = int.MaxValue;
                AssetHost bestHost = null;

                for (int b = 0; b < bucketCount; b++)
                {
                    var bucket = buckets[b];
                    int cursor = cursors[b];
                    if (cursor < bucket.Count)
                    {
                        var entry = bucket[cursor];
                        if (entry.Ordinal < bestOrdinal)
                        {
                            bestOrdinal = entry.Ordinal;
                            bestBucket = b;
                            bestHost = entry.Host;
                        }
                    }
                }

                cursors[bestBucket]++;
                result.Add(EnsurePreferredHost(bestHost));
            }

            return result;
        }

        private List<AssetHost> MergeTwoBucketsWhere(
            List<(int Ordinal, AssetHost Host)> first,
            List<(int Ordinal, AssetHost Host)> second,
            Func<AssetHost, bool> predicate)
        {
            var result = new List<AssetHost>();
            int i = 0;
            int j = 0;
            int countA = first.Count;
            int countB = second.Count;

            while (i < countA && j < countB)
            {
                var entryA = first[i];
                var entryB = second[j];
                if (entryA.Ordinal < entryB.Ordinal)
                {
                    if (predicate(entryA.Host))
                        result.Add(EnsurePreferredHost(entryA.Host));
                    i++;
                }
                else
                {
                    if (predicate(entryB.Host))
                        result.Add(EnsurePreferredHost(entryB.Host));
                    j++;
                }
            }

            while (i < countA)
            {
                var host = first[i].Host;
                if (predicate(host))
                    result.Add(EnsurePreferredHost(host));
                i++;
            }

            while (j < countB)
            {
                var host = second[j].Host;
                if (predicate(host))
                    result.Add(EnsurePreferredHost(host));
                j++;
            }

            return result;
        }

        private List<AssetHost> MergeBucketsWhere(
            List<List<(int Ordinal, AssetHost Host)>> buckets,
            int totalCount,
            Func<AssetHost, bool> predicate)
        {
            var result = new List<AssetHost>();
            int bucketCount = buckets.Count;
            Span<int> cursors = bucketCount <= 16
                ? stackalloc int[bucketCount]
                : new int[bucketCount];

            for (int produced = 0; produced < totalCount; produced++)
            {
                int bestBucket = -1;
                int bestOrdinal = int.MaxValue;
                AssetHost bestHost = null;

                for (int b = 0; b < bucketCount; b++)
                {
                    var bucket = buckets[b];
                    int cursor = cursors[b];
                    if (cursor < bucket.Count)
                    {
                        var entry = bucket[cursor];
                        if (entry.Ordinal < bestOrdinal)
                        {
                            bestOrdinal = entry.Ordinal;
                            bestBucket = b;
                            bestHost = entry.Host;
                        }
                    }
                }

                cursors[bestBucket]++;
                if (predicate(bestHost))
                    result.Add(EnsurePreferredHost(bestHost));
            }

            return result;
        }

        private AssetHost EnsurePreferredHost(AssetHost host)
        {
            if (host.IsEvilHopBacked || host.LegacyAsset == null)
                return host;

            if (!EvilHopStoragePolicy.ShouldPromoteToEvilHop(host, Game))
                return host;

            var preferred = CreateAssetHost(host.LegacyAsset);
            if (!preferred.IsEvilHopBacked)
                return host;

            assetRepository.AddHost(preferred);
            return preferred;
        }

        private AssetHost CreateAssetHost(IndustrialPark.Assets.Asset legacy)
        {
            legacy.SetGame(Game);
            var record = AssetService.BuildAssetRecord(legacy, Platform);
            return AssetHost.FromRecord(record, preferEvilHop: true, legacyFallback: _ => legacy, formatProfile: FormatProfile);
        }
    }
}
