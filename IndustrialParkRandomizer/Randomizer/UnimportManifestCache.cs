using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Randomizer
{
    internal sealed class UnimportManifestCache
    {
        private readonly Dictionary<string, uint[]> cache = new Dictionary<string, uint[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Func<string, IReadOnlyList<AssetManifestEntry>> manifestLoader;

        public UnimportManifestCache()
            : this(manifestLoader: null)
        {
        }

        internal UnimportManifestCache(Func<string, IReadOnlyList<AssetManifestEntry>> manifestLoader)
        {
            this.manifestLoader = manifestLoader ?? Archive.InspectManifest;
        }

        public uint[] GetRemovableAssetIds(string hipFileName)
        {
            if (string.IsNullOrWhiteSpace(hipFileName))
                return ExtractRemovableAssetIds(manifestLoader(hipFileName));

            string normalizedPath = Path.GetFullPath(hipFileName);
            if (cache.TryGetValue(normalizedPath, out uint[] cached))
                return cached;

            uint[] removableAssetIds = ExtractRemovableAssetIds(manifestLoader(hipFileName));
            cache[normalizedPath] = removableAssetIds;
            return removableAssetIds;
        }

        internal static bool IsPreservedAssetType(AssetType assetType)
        {
            return assetType switch
            {
                AssetType.CollisionTable or
                AssetType.JawDataTable or
                AssetType.LODTable or
                AssetType.SimpleShadowTable or
                AssetType.PipeInfoTable or
                AssetType.SoundInfo => true,
                _ => false
            };
        }

        internal static uint[] ExtractRemovableAssetIds(IReadOnlyList<AssetManifestEntry> manifest)
        {
            if (manifest == null || manifest.Count == 0)
                return Array.Empty<uint>();

            var removableIds = new List<uint>(manifest.Count);
            for (int i = 0; i < manifest.Count; i++)
            {
                var entry = manifest[i];
                if (!IsPreservedAssetType(entry.AssetType.AssetType))
                    removableIds.Add(entry.AssetID);
            }

            return removableIds.Count == 0 ? Array.Empty<uint>() : removableIds.ToArray();
        }
    }
}
