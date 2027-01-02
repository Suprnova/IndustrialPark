using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed record AssetHostSearchResult(
    bool IsEmptyQuery,
    bool HasInvalidAssetId,
    uint ParsedAssetId,
    IReadOnlyList<AssetHost> Hosts);

public sealed record AssetHostMutationDiff(
    IReadOnlySet<uint> RemovedIds,
    IReadOnlyList<AssetHost> HostsToAdd);

public static class AssetHostSearchAndDiffHelper
{
    private const int StackTypeCacheSize = 256;
    private const int StackTypeCacheMask = StackTypeCacheSize - 1;
    private const int StackTypeCacheMaxProbes = 16;

    public static bool TryParseSearchAssetId(string query, Func<string, uint> parseAssetId, out uint assetId)
    {
        assetId = 0;
        if (parseAssetId == null)
        {
            if (query == null)
                return false;

            if (query.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return uint.TryParse(query.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out assetId);
        }

        try
        {
            assetId = parseAssetId != null
                ? parseAssetId(query)
                : HexUIntTypeConverter.AssetIDFromString(query);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool MatchesSearchQuery(
        AssetHost host,
        string query,
        uint parsedAssetId,
        Func<AssetType, string> getTypeDisplayName)
    {
        if (host == null || string.IsNullOrEmpty(query))
            return false;

        if (host.AssetName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
            return true;

        if (getTypeDisplayName != null && (getTypeDisplayName(host.AssetType)?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            return true;

        return parsedAssetId != 0 && host.AssetID == parsedAssetId;
    }

    public static AssetHostSearchResult FilterHosts(
        string query,
        IEnumerable<AssetHost> hosts,
        Func<uint, bool> containsAsset,
        Func<uint, AssetHost> getHost,
        Func<AssetType, string> getTypeDisplayName,
        Func<string, uint> parseAssetId = null)
    {
        if (string.IsNullOrEmpty(query))
            return new AssetHostSearchResult(IsEmptyQuery: true, HasInvalidAssetId: false, ParsedAssetId: 0, Hosts: []);

        bool hasInvalidAssetId = !TryParseSearchAssetId(query, parseAssetId, out uint assetID);

        var matched = new List<AssetHost>();
        bool foundAssetID = false;

        if (hosts != null)
        {
            Span<uint> typeCacheKeys = getTypeDisplayName != null ? stackalloc uint[StackTypeCacheSize] : default;
            Span<byte> typeCacheStates = getTypeDisplayName != null ? stackalloc byte[StackTypeCacheSize] : default;
            var typeMatchCache = new AssetTypeMatchCache(typeCacheKeys, typeCacheStates);

            foreach (AssetHost h in hosts)
            {
                if ((h.AssetName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (getTypeDisplayName != null && typeMatchCache.Matches(h.AssetType, query, getTypeDisplayName)))
                {
                    matched.Add(h);
                    if (assetID != 0 && h.AssetID == assetID)
                        foundAssetID = true;
                }
            }
        }

        if (assetID != 0 && !foundAssetID && containsAsset != null && containsAsset(assetID))
        {
            AssetHost byId = getHost?.Invoke(assetID);
            if (byId != null)
                matched.Add(byId);
        }

        return new AssetHostSearchResult(
            IsEmptyQuery: false,
            HasInvalidAssetId: hasInvalidAssetId,
            ParsedAssetId: assetID,
            Hosts: matched);
    }

    private ref struct AssetTypeMatchCache
    {
        private readonly Span<uint> keys;
        private readonly Span<byte> states;
        private Dictionary<AssetType, bool> overflow;

        public AssetTypeMatchCache(Span<uint> keys, Span<byte> states)
        {
            this.keys = keys;
            this.states = states;
            overflow = null;
        }

        public bool Matches(AssetType assetType, string query, Func<AssetType, string> getTypeDisplayName)
        {
            uint raw = (uint)assetType;
            int slot = (int)((raw * 2654435761u) >> 24);

            for (int probe = 0; probe < StackTypeCacheMaxProbes; probe++)
            {
                byte state = states[slot];
                if (state == 0)
                {
                    bool matched = getTypeDisplayName(assetType)?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false;
                    keys[slot] = raw;
                    states[slot] = matched ? (byte)2 : (byte)1;
                    return matched;
                }

                if (keys[slot] == raw)
                    return state == 2;

                slot = (slot + 1) & StackTypeCacheMask;
            }

            overflow ??= new Dictionary<AssetType, bool>();
            if (overflow.TryGetValue(assetType, out bool cached))
                return cached;

            bool computed = getTypeDisplayName(assetType)?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false;
            overflow[assetType] = computed;
            return computed;
        }
    }

    public static AssetHostMutationDiff ComputeHostMutationDiff(
        IEnumerable<uint> addedAssetIds,
        IEnumerable<uint> removedAssetIds,
        IReadOnlySet<uint> currentlyListedIds,
        Func<uint, bool> containsAsset,
        Func<uint, AssetHost> getHost,
        AssetKind? selectedType,
        bool autoLayers,
        int selectedLayerIndex,
        Func<uint, int> getLayerFromAssetId,
        bool isSearchActive = false,
        string searchQuery = null,
        Func<AssetType, string> getTypeDisplayName = null,
        Func<string, uint> parseAssetId = null)
    {
        var removedSet = new HashSet<uint>();
        if (removedAssetIds != null)
        {
            foreach (uint id in removedAssetIds)
            {
                if (currentlyListedIds == null || currentlyListedIds.Contains(id))
                    removedSet.Add(id);
            }
        }

        var hostsToAdd = new List<AssetHost>();
        if (addedAssetIds != null && containsAsset != null && getHost != null)
        {
            bool useSearchFilter = isSearchActive && !string.IsNullOrEmpty(searchQuery);
            uint parsedSearchAssetId = 0;
            if (useSearchFilter)
                TryParseSearchAssetId(searchQuery, parseAssetId, out parsedSearchAssetId);

            var seenAdded = new HashSet<uint>();
            foreach (uint id in addedAssetIds)
            {
                if (!seenAdded.Add(id))
                    continue;

                if (currentlyListedIds != null && currentlyListedIds.Contains(id) && !removedSet.Contains(id))
                    continue;

                if (!containsAsset(id))
                    continue;

                AssetHost host = getHost(id);
                bool shouldInclude = useSearchFilter
                    ? MatchesSearchQuery(host, searchQuery, parsedSearchAssetId, getTypeDisplayName)
                    : AssetListSelectionAndFilterPlanner.IsAssetVisible(host, selectedType, autoLayers, selectedLayerIndex, getLayerFromAssetId);
                if (shouldInclude)
                    hostsToAdd.Add(host);
            }
        }

        return new AssetHostMutationDiff(removedSet, hostsToAdd);
    }
}
