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
        internal string EditorFilesFolderInternal => editorFilesFolder;
        internal Random RandomInternal => random;
        internal UnimportManifestCache UnimportManifestCacheInternal => unimportManifestCache;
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
                hosts.Add(EnsurePreferredHost(host));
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
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetType != assetType)
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

            return result;
        }

        internal List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate)
        {
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (!predicate(existing))
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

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
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetKind != kind)
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

            return result;
        }

        internal List<AssetHost> GetHostsByTypesInternal(params AssetType[] assetTypes)
        {
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (Array.IndexOf(assetTypes, existing.AssetType) < 0)
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

            return result;
        }

        internal List<(AssetHost Host, T Asset)> GetEvilHopHostsByTypeInternal<T>(AssetType assetType) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetType != assetType)
                    continue;

                var host = EnsurePreferredHost(existing);
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out T typed))
                    result.Add((host, typed));
            }

            return result;
        }

        internal List<(AssetHost Host, T Asset)> GetEvilHopHostsByKindInternal<T>(AssetKind kind) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetKind != kind)
                    continue;

                var host = EnsurePreferredHost(existing);
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out T typed))
                    result.Add((host, typed));
            }

            return result;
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

        private AssetHost EnsurePreferredHost(AssetHost host)
        {
            if (host.IsEvilHopBacked || host.LegacyAsset == null)
                return host;

            if (!EvilHopStoragePolicy.ShouldPromoteToEvilHop(host, Game))
                return host;

            var preferred = CreateAssetHost(host.LegacyAsset);
            return preferred.IsEvilHopBacked ? preferred : host;
        }

        private AssetHost CreateAssetHost(IndustrialPark.Assets.Asset legacy)
        {
            legacy.SetGame(Game);
            var record = AssetService.BuildAssetRecord(legacy, Platform);
            return AssetHost.FromRecord(record, preferEvilHop: true, legacyFallback: _ => legacy, formatProfile: FormatProfile);
        }
    }
}
