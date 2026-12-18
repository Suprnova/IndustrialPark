using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors;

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
    public static bool TryParseSearchAssetId(string query, Func<string, uint> parseAssetId, out uint assetId)
    {
        assetId = 0;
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
            foreach (AssetHost h in hosts)
            {
                if ((h.AssetName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (getTypeDisplayName(h.AssetType)?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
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
