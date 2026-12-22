using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public class AssetRepository
{
    private readonly Dictionary<uint, Asset> assetDictionary;
    private readonly Dictionary<uint, AssetHost> hostDictionary;
    private readonly Platform defaultPlatform;

    public AssetRepository(Platform defaultPlatform = Platform.GameCube)
    {
        this.defaultPlatform = defaultPlatform;
        assetDictionary = new Dictionary<uint, Asset>();
        hostDictionary = new Dictionary<uint, AssetHost>();
    }

    public event Action<Asset> AssetAdded;

    public delegate void AssetRemovedHandler(Asset asset, bool isDisposingArchive);
    public event AssetRemovedHandler AssetRemoved;

    public event Action<AssetHost> HostAdded;

    public delegate void HostRemovedHandler(AssetHost host, bool isDisposingArchive);
    public event HostRemovedHandler HostRemoved;

    public IEnumerable<Asset> Assets => assetDictionary.Values;

    public IEnumerable<AssetHost> Hosts => hostDictionary.Values;

    public IEnumerable<AssetType> AssetTypes => hostDictionary.Values.Select(h => h.AssetType).ToHashSet();

    public bool Contains(uint assetID) => hostDictionary.ContainsKey(assetID) || assetDictionary.ContainsKey(assetID);

    public bool Contains(Asset asset) => assetDictionary.ContainsValue(asset);

    public Asset Get(uint assetID)
    {
        if (assetDictionary.TryGetValue(assetID, out var asset))
            return asset;
        throw new KeyNotFoundException($"Asset [{assetID:X8}] not present in dictionary.");
    }

    public T Get<T>(uint assetID) where T : Asset => (T)Get(assetID);

    public bool TryGet<T>(uint key, out T asset) where T : Asset
    {
        if (assetDictionary.TryGetValue(key, out var a) && a is T t)
        {
            asset = t;
            return true;
        }
        asset = null;
        return false;
    }

    public AssetHost GetHost(uint assetID)
    {
        if (hostDictionary.TryGetValue(assetID, out var host))
            return host;
        throw new KeyNotFoundException($"Asset [{assetID:X8}] not present in dictionary.");
    }

    public bool TryGetHost(uint assetID, out AssetHost host) => hostDictionary.TryGetValue(assetID, out host);

    public void AddHost(AssetHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (hostDictionary.TryGetValue(host.AssetID, out var existingHost) && ReferenceEquals(existingHost, host))
        {
            if (host.LegacyAsset != null)
                assetDictionary[host.AssetID] = host.LegacyAsset;
            else if (assetDictionary.Remove(host.AssetID, out var staleLegacy))
                AssetRemoved?.Invoke(staleLegacy, false);
            return;
        }

        Remove(host.AssetID);

        hostDictionary[host.AssetID] = host;
        if (host.LegacyAsset != null)
        {
            assetDictionary[host.AssetID] = host.LegacyAsset;
            AssetAdded?.Invoke(host.LegacyAsset);
        }
        HostAdded?.Invoke(host);
    }

    public void AddHost(params IEnumerable<AssetHost> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);

        var hostList = hosts as IList<AssetHost> ?? hosts.ToList();
        foreach (var host in hostList)
            AddHost(host);
    }

    public void Add(params IEnumerable<Asset> assets)
    {
        var assetList = assets as IList<Asset> ?? assets.ToList();
        Remove(assetList.Select(a => a.assetID));

        foreach (var asset in assetList)
        {
            var host = AssetHost.FromLegacy(asset, defaultPlatform, asset.alignment);
            assetDictionary[asset.assetID] = asset;
            hostDictionary[asset.assetID] = host;
            AssetAdded?.Invoke(asset);
            HostAdded?.Invoke(host);
        }
    }

    public void Remove(params IEnumerable<uint> assetIDs)
    {
        foreach (uint u in assetIDs)
        {
            bool removedHost = hostDictionary.Remove(u, out AssetHost host);
            bool removedAsset = assetDictionary.Remove(u, out Asset asset);
            if (removedAsset)
                AssetRemoved?.Invoke(asset, false);
            if (removedHost)
                HostRemoved?.Invoke(host, false);
        }
    }
    
    public bool ContainsType(AssetType assetType) => hostDictionary.Values.Any(h => h.AssetType.Equals(assetType));

    public bool ContainsKind(AssetKind assetKind) => hostDictionary.Values.Any(h => h.AssetKind == assetKind);

    public List<Asset> FindWhoTargets(uint assetID) => Assets.Where(asset => asset.HasReference(assetID)).ToList();

    public List<AssetHost> FindWhoTargetsHosts(uint assetID) => Hosts.Where(host => host.HasReference(assetID)).ToList();

    public bool HasWhoTargets(uint assetID) => Hosts.Any(host => host.HasReference(assetID));

    internal void ReplayExisting()
    {
        foreach (var host in hostDictionary.Values.ToList())
        {
            if (host.LegacyAsset != null)
                AssetAdded?.Invoke(host.LegacyAsset);
            HostAdded?.Invoke(host);
        }
    }

    public void Dispose()
    {
        if (AssetRemoved != null)
            foreach (var asset in Assets)
                AssetRemoved?.Invoke(asset, true);
        if (HostRemoved != null)
            foreach (var host in Hosts)
                HostRemoved?.Invoke(host, true);
    }
}
