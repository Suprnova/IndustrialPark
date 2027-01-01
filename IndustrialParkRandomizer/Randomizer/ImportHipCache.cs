using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Randomizer
{
    internal sealed class ImportHipCache
    {
        private readonly Dictionary<CacheKey, ArchiveContainer> cache = new Dictionary<CacheKey, ArchiveContainer>();
        private readonly Func<string, GameVersion?, ArchiveContainer> containerLoader;

        public ImportHipCache()
            : this(containerLoader: null)
        {
        }

        internal ImportHipCache(Func<string, GameVersion?, ArchiveContainer> containerLoader)
        {
            this.containerLoader = containerLoader ?? DefaultLoad;
        }

        public ArchiveContainer GetContainerClone(string hipFileName, GameVersion? knownGame)
        {
            if (string.IsNullOrWhiteSpace(hipFileName))
                return containerLoader(hipFileName, knownGame);

            string normalizedPath = Path.GetFullPath(hipFileName);
            var key = new CacheKey(normalizedPath, knownGame);
            if (cache.TryGetValue(key, out ArchiveContainer cachedTemplate))
                return CloneContainer(cachedTemplate);

            ArchiveContainer loaded = containerLoader(hipFileName, knownGame);
            if (loaded == null)
                return null;

            ArchiveContainer template = CloneContainer(loaded);
            cache[key] = template;
            return CloneContainer(template);
        }

        internal static ArchiveContainer CloneContainer(ArchiveContainer template)
        {
            ArgumentNullException.ThrowIfNull(template);

            List<ArchiveLayerEntry> clonedLayers;
            if (template.Layers is { Count: > 0 } sourceLayers)
            {
                clonedLayers = new List<ArchiveLayerEntry>(sourceLayers.Count);
                for (int i = 0; i < sourceLayers.Count; i++)
                {
                    var layer = sourceLayers[i];
                    clonedLayers.Add(layer with
                    {
                        AssetIds = layer.AssetIds != null ? new List<uint>(layer.AssetIds) : []
                    });
                }
            }
            else
            {
                clonedLayers = [];
            }

            List<AssetRecord> clonedAssets = template.Assets != null
                ? new List<AssetRecord>(template.Assets)
                : [];

            return new ArchiveContainer(
                template.Game,
                template.Platform,
                template.Package,
                assets: null,
                layers: clonedLayers,
                hipb: template.Hipb,
                assetTableInf: template.AssetTableInf,
                layerTableInf: template.LayerTableInf,
                diagnostics: template.Diagnostics,
                evilHopArchive: null,
                formatProfile: null)
            {
                Assets = clonedAssets,
                FormatProfile = template.FormatProfile
            };
        }

        private static ArchiveContainer DefaultLoad(string fileName, GameVersion? knownGame) =>
            ArchiveContainerAdapter.Default.Load(fileName, knownGame);

        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            public readonly string NormalizedPath;
            public readonly GameVersion? KnownGame;

            public CacheKey(string normalizedPath, GameVersion? knownGame)
            {
                NormalizedPath = normalizedPath;
                KnownGame = knownGame;
            }

            public bool Equals(CacheKey other) =>
                KnownGame == other.KnownGame &&
                StringComparer.OrdinalIgnoreCase.Equals(NormalizedPath, other.NormalizedPath);

            public override bool Equals(object obj) =>
                obj is CacheKey other && Equals(other);

            public override int GetHashCode() =>
                HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(NormalizedPath), KnownGame);
        }
    }
}
