using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Slim archive context interface exposed to extracted randomizer pass services.
    /// Strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public interface IRandomizerArchiveContext
    {
        GameVersion Game { get; }
        Platform Platform { get; }
        string LevelName { get; }
        string CurrentFilePath { get; }
        string EditorFilesFolder { get; }
        Random Random { get; }

        bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds);

        bool ContainsAsset(uint assetId);
        bool ContainsAssetWithType(AssetType assetType);
        bool ContainsAssetWithType(AssetKind kind);

        AssetHost GetAssetHost(uint assetId);
        IReadOnlyList<AssetHost> GetAssetHosts();
        IEnumerable<AssetHost> RawHosts { get; }
        IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId);
        bool TryGetHost(uint assetId, out AssetHost host);
        bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset;

        List<AssetHost> GetHostsByType(AssetType assetType);
        List<AssetHost> GetHostsByKind(AssetKind kind);
        List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes);
        List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate);
        List<AssetHost> GetHostsByTypeWhere(AssetType assetType, Func<AssetHost, bool> predicate)
        {
            ArgumentNullException.ThrowIfNull(predicate);
            return GetHostsWhere(host => host.AssetType == assetType && predicate(host));
        }

        List<AssetHost> GetHostsByTypesWhere(AssetType[] assetTypes, Func<AssetHost, bool> predicate)
        {
            ArgumentNullException.ThrowIfNull(predicate);
            if (assetTypes == null || assetTypes.Length == 0)
                return new List<AssetHost>();

            return GetHostsWhere(host => Array.IndexOf(assetTypes, host.AssetType) >= 0 && predicate(host));
        }
        List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset;
        List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset;

        void CommitAssetHost(AssetHost host);
        void CommitAssetHosts(IEnumerable<AssetHost> hosts);
        void RemoveAsset(uint assetId);
        void RemoveIfContains(uint assetId);
        AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1);
        int GetLayerFromAssetID(uint assetId);

        AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default);
        AssetHost DuplicateHost(AssetHost host);

        bool TryGetPayloadData(AssetHost host, out byte[] data);
        bool SetPayloadData(AssetHost host, byte[] data);

        IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true);
    }

    public static class RandomizerArchiveContextExtensions
    {
        public static bool TryMutateHost<TEvil>(
            this IRandomizerArchiveContext context,
            AssetHost host,
            Func<TEvil, bool> mutateEvil)
            where TEvil : EvilAsset
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TEvil evilAsset) && mutateEvil(evilAsset))
            {
                context.CommitAssetHost(host);
                return true;
            }

            return false;
        }

        public static bool MutateHost<TEvil>(
            this IRandomizerArchiveContext context,
            AssetHost host,
            Action<TEvil> mutateEvil)
            where TEvil : EvilAsset =>
            context.TryMutateHost<TEvil>(host, evil => { mutateEvil(evil); return true; });

        public static bool MutateHostById<TEvil>(
            this IRandomizerArchiveContext context,
            uint assetId,
            Action<TEvil> mutateEvil)
            where TEvil : EvilAsset
        {
            if (!context.TryGetHost(assetId, out var host))
                return false;

            return context.MutateHost(host, mutateEvil);
        }

        public static bool MutateHosts<TEvil>(
            this IRandomizerArchiveContext context,
            IEnumerable<AssetHost> hosts,
            Func<AssetHost, TEvil, bool> mutateEvil)
            where TEvil : EvilAsset
        {
            var committed = new List<AssetHost>();
            foreach (var host in hosts)
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TEvil evilAsset) && mutateEvil(host, evilAsset))
                    committed.Add(host);
            }

            context.CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        public static bool TryMutateHost<TEvil, TLegacy>(
            this IRandomizerArchiveContext context,
            AssetHost host,
            Func<TEvil, bool> mutateEvil,
            Func<TLegacy, bool> mutateLegacy = null)
            where TEvil : EvilAsset
            where TLegacy : IndustrialPark.Assets.Asset
        {
            bool mutated = false;
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TEvil evilAsset))
            {
                mutated = mutateEvil(evilAsset);
            }
            else if (mutateLegacy != null && host.TryGetLegacyAsset(out TLegacy legacyAsset))
            {
                mutated = mutateLegacy(legacyAsset);
            }

            if (mutated)
                context.CommitAssetHost(host);

            return mutated;
        }

        public static bool MutateHost<TEvil, TLegacy>(
            this IRandomizerArchiveContext context,
            AssetHost host,
            Action<TEvil> mutateEvil,
            Action<TLegacy> mutateLegacy = null)
            where TEvil : EvilAsset
            where TLegacy : IndustrialPark.Assets.Asset =>
            context.TryMutateHost<TEvil, TLegacy>(
                host,
                evil => { mutateEvil(evil); return true; },
                mutateLegacy != null ? legacy => { mutateLegacy(legacy); return true; } : null);

        public static bool MutateHosts<TEvil, TLegacy>(
            this IRandomizerArchiveContext context,
            IEnumerable<AssetHost> hosts,
            Func<AssetHost, TEvil, bool> mutateEvil,
            Func<AssetHost, TLegacy, bool> mutateLegacy = null)
            where TEvil : EvilAsset
            where TLegacy : IndustrialPark.Assets.Asset
        {
            var committed = new List<AssetHost>();
            foreach (var host in hosts)
            {
                bool mutated = false;
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TEvil evilAsset))
                {
                    mutated = mutateEvil(host, evilAsset);
                }
                else if (mutateLegacy != null && host.TryGetLegacyAsset(out TLegacy legacyAsset))
                {
                    mutated = mutateLegacy(host, legacyAsset);
                }

                if (mutated)
                    committed.Add(host);
            }

            context.CommitAssetHosts(committed);
            return committed.Count > 0;
        }
    }

    internal sealed class RandomizableArchiveContextAdapter : IRandomizerArchiveContext
    {
        private readonly RandomizableArchive archive;

        public RandomizableArchiveContextAdapter(RandomizableArchive archive)
        {
            this.archive = archive ?? throw new ArgumentNullException(nameof(archive));
        }

        public GameVersion Game => archive.Game;
        public Platform Platform => archive.Platform;
        public string LevelName => archive.LevelName;
        public string CurrentFilePath => archive.CurrentFilePath;
        public string EditorFilesFolder => archive.EditorFilesFolderInternal;
        public Random Random => archive.RandomInternal;

        public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds)
        {
            if (archive.UnimportManifestCacheInternal != null)
            {
                assetIds = archive.UnimportManifestCacheInternal.GetRemovableAssetIds(hipFileName);
                return true;
            }

            assetIds = null;
            return false;
        }

        public bool ContainsAsset(uint assetId) => archive.ContainsAsset(assetId);
        public bool ContainsAssetWithType(AssetType assetType) => archive.ContainsAssetWithType(assetType);
        public bool ContainsAssetWithType(AssetKind kind) => archive.ContainsAssetWithType(kind);

        public AssetHost GetAssetHost(uint assetId) => archive.GetAssetHost(assetId);
        public IReadOnlyList<AssetHost> GetAssetHosts() => archive.GetAssetHosts();
        public IEnumerable<AssetHost> RawHosts => archive.RawHostsInternal;
        public IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId) => archive.FindWhoTargetsHosts(assetId);
        public bool TryGetHost(uint assetId, out AssetHost host) => archive.TryGetHostInternal(assetId, out host);
        public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset =>
            archive.TryGetEvilHopHost(assetId, out host, out evilAsset);

        public List<AssetHost> GetHostsByType(AssetType assetType) => archive.GetHostsByType(assetType);
        public List<AssetHost> GetHostsByKind(AssetKind kind) => archive.GetHostsByKindInternal(kind);
        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) => archive.GetHostsByTypesInternal(assetTypes);
        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate) => archive.GetHostsWhere(predicate);
        public List<AssetHost> GetHostsByTypeWhere(AssetType assetType, Func<AssetHost, bool> predicate) =>
            archive.GetHostsByTypeWhereInternal(assetType, predicate);
        public List<AssetHost> GetHostsByTypesWhere(AssetType[] assetTypes, Func<AssetHost, bool> predicate) =>
            archive.GetHostsByTypesWhereInternal(assetTypes, predicate);
        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset =>
            archive.GetEvilHopHostsByTypeInternal<T>(assetType);
        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset =>
            archive.GetEvilHopHostsByKindInternal<T>(kind);

        public void CommitAssetHost(AssetHost host) => archive.CommitAssetHost(host);
        public void CommitAssetHosts(IEnumerable<AssetHost> hosts) => archive.CommitAssetHostsInternal(hosts);
        public void RemoveAsset(uint assetId) => archive.RemoveAsset(assetId);
        public void RemoveIfContains(uint assetId)
        {
            if (archive.ContainsAsset(assetId))
                archive.RemoveAsset(assetId);
        }

        public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1) => archive.AddNewAssetHostInternal(host, layerIndex);
        public int GetLayerFromAssetID(uint assetId) => archive.GetLayerFromAssetID(assetId);

        public AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default) =>
            archive.PlaceTemplateHost(template, assetName, position);

        public AssetHost DuplicateHost(AssetHost host) => archive.DuplicateHostInternal(host);

        public bool TryGetPayloadData(AssetHost host, out byte[] data) => host.TryGetPayloadBytes(out data);
        public bool SetPayloadData(AssetHost host, byte[] data) => host.TrySetPayloadBytes(data);

        public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true)
        {
            var cache = archive.ImportHipCacheInternal;
            if (cache != null && !string.IsNullOrWhiteSpace(hipFileName))
            {
                var extension = Path.GetExtension(hipFileName);
                if (string.Equals(extension, ".hip", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".hop", StringComparison.OrdinalIgnoreCase))
                {
                    var clonedContainer = cache.GetContainerClone(hipFileName, archive.Game);
                    return archive.Transformer.ImportHip(clonedContainer, overwrite);
                }
            }

            return archive.Transformer.ImportHip(hipFileName, overwrite, knownGame: archive.Game);
        }
    }
}
