using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors;

/// <summary>
/// Editor-layer reverse-reference index mapping referenced asset IDs to dependent
/// <see cref="SoundFXAsset"/> / <see cref="AssetSFX"/> hosts and referenced marker IDs to
/// dependent <see cref="TeleportDynamicAsset"/> / <see cref="DynaGObjectTeleport"/> hosts.
/// </summary>
public sealed class ReferencedTransformIndex
{
    private enum ReferenceKind : byte
    {
        Asset = 1,
        Marker = 2,
    }

    private readonly record struct IndexedEntry(ReferenceKind Kind, uint TargetId);

    private readonly Dictionary<uint, List<AssetHost>> assetDependentsByTargetId = new();
    private readonly Dictionary<uint, List<AssetHost>> markerDependentsByTargetId = new();
    private readonly Dictionary<AssetHost, IndexedEntry> entriesByHost = new(ReferenceEqualityComparer.Instance);

    public int IndexedHostCount => entriesByHost.Count;
    public int IndexedAssetBucketCount => assetDependentsByTargetId.Count;
    public int IndexedMarkerBucketCount => markerDependentsByTargetId.Count;

    internal int LastLookupBucketProbes { get; private set; }
    internal int LastLookupInspectedHostCount { get; private set; }

    public void Clear()
    {
        assetDependentsByTargetId.Clear();
        markerDependentsByTargetId.Clear();
        entriesByHost.Clear();
        LastLookupBucketProbes = 0;
        LastLookupInspectedHostCount = 0;
    }

    public void Reset(IEnumerable<AssetHost> hosts)
    {
        Clear();
        if (hosts == null)
            return;

        foreach (var host in hosts)
            TrackHost(host);
    }

    public void TrackHost(AssetHost host) => UpdateHost(host);

    public void UpdateHost(AssetHost host)
    {
        if (host == null)
            return;

        bool hasReference = TryExtractReference(host, out ReferenceKind kind, out uint targetId);
        if (entriesByHost.TryGetValue(host, out IndexedEntry existing))
        {
            if (hasReference && existing.Kind == kind && existing.TargetId == targetId)
                return;

            RemoveFromBucket(existing, host);
            if (!hasReference)
            {
                entriesByHost.Remove(host);
                return;
            }
        }
        else if (!hasReference)
        {
            return;
        }

        AddToBucket(kind, targetId, host);
        entriesByHost[host] = new IndexedEntry(kind, targetId);
    }

    public bool UntrackHost(AssetHost host)
    {
        if (host == null || !entriesByHost.Remove(host, out IndexedEntry existing))
            return false;

        RemoveFromBucket(existing, host);
        return true;
    }

    public void CollectReferencedTransformHosts(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<AssetHost> destination)
    {
        LastLookupBucketProbes = 0;
        LastLookupInspectedHostCount = 0;

        if (destination == null || movedAssetIDs == null || movedAssetIDs.Count == 0)
            return;

        bool hasMovedMarkers = movedMarkerIDs != null && movedMarkerIDs.Count > 0;
        if (assetDependentsByTargetId.Count == 0 && (!hasMovedMarkers || markerDependentsByTargetId.Count == 0))
            return;

        bool destinationDeduplicates = destination is ISet<AssetHost> or IDeduplicatingAssetHostCollection;
        bool needsPreExistingDeduplication = !destinationDeduplicates && destination.Count > 0;
        HashSet<AssetHost> seen = null;

        int bucketProbes = 0;
        int inspectedHosts = 0;

        void AddBucket(List<AssetHost> bucket)
        {
            for (int i = 0; i < bucket.Count; i++)
            {
                inspectedHosts++;
                AssetHost host = bucket[i];
                if (!needsPreExistingDeduplication)
                {
                    destination.Add(host);
                    continue;
                }

                seen ??= new HashSet<AssetHost>(destination, ReferenceEqualityComparer.Instance);
                if (seen.Add(host))
                    destination.Add(host);
            }
        }

        if (assetDependentsByTargetId.Count > 0)
        {
            if (movedAssetIDs is HashSet<uint> assetIdSet)
            {
                foreach (uint assetId in assetIdSet)
                {
                    bucketProbes++;
                    if (assetDependentsByTargetId.TryGetValue(assetId, out List<AssetHost> bucket))
                        AddBucket(bucket);
                }
            }
            else
            {
                foreach (uint assetId in movedAssetIDs)
                {
                    bucketProbes++;
                    if (assetDependentsByTargetId.TryGetValue(assetId, out List<AssetHost> bucket))
                        AddBucket(bucket);
                }
            }
        }

        if (hasMovedMarkers && markerDependentsByTargetId.Count > 0)
        {
            if (movedMarkerIDs is HashSet<uint> markerIdSet)
            {
                foreach (uint markerId in markerIdSet)
                {
                    bucketProbes++;
                    if (markerDependentsByTargetId.TryGetValue(markerId, out List<AssetHost> bucket))
                        AddBucket(bucket);
                }
            }
            else
            {
                foreach (uint markerId in movedMarkerIDs)
                {
                    bucketProbes++;
                    if (markerDependentsByTargetId.TryGetValue(markerId, out List<AssetHost> bucket))
                        AddBucket(bucket);
                }
            }
        }

        LastLookupBucketProbes = bucketProbes;
        LastLookupInspectedHostCount = inspectedHosts;
    }

    public void ForEachDependent<TState>(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        TState state,
        Action<AssetHost, TState> action)
    {
        LastLookupBucketProbes = 0;
        LastLookupInspectedHostCount = 0;

        if (action == null || movedAssetIDs == null || movedAssetIDs.Count == 0)
            return;

        bool hasMovedMarkers = movedMarkerIDs != null && movedMarkerIDs.Count > 0;
        if (assetDependentsByTargetId.Count == 0 && (!hasMovedMarkers || markerDependentsByTargetId.Count == 0))
            return;

        int bucketProbes = 0;
        int inspectedHosts = 0;

        if (assetDependentsByTargetId.Count > 0)
        {
            if (movedAssetIDs is HashSet<uint> assetIdSet)
            {
                foreach (uint assetId in assetIdSet)
                {
                    bucketProbes++;
                    if (assetDependentsByTargetId.TryGetValue(assetId, out List<AssetHost> bucket))
                    {
                        for (int i = 0; i < bucket.Count; i++)
                        {
                            inspectedHosts++;
                            action(bucket[i], state);
                        }
                    }
                }
            }
            else
            {
                foreach (uint assetId in movedAssetIDs)
                {
                    bucketProbes++;
                    if (assetDependentsByTargetId.TryGetValue(assetId, out List<AssetHost> bucket))
                    {
                        for (int i = 0; i < bucket.Count; i++)
                        {
                            inspectedHosts++;
                            action(bucket[i], state);
                        }
                    }
                }
            }
        }

        if (hasMovedMarkers && markerDependentsByTargetId.Count > 0)
        {
            if (movedMarkerIDs is HashSet<uint> markerIdSet)
            {
                foreach (uint markerId in markerIdSet)
                {
                    bucketProbes++;
                    if (markerDependentsByTargetId.TryGetValue(markerId, out List<AssetHost> bucket))
                    {
                        for (int i = 0; i < bucket.Count; i++)
                        {
                            inspectedHosts++;
                            action(bucket[i], state);
                        }
                    }
                }
            }
            else
            {
                foreach (uint markerId in movedMarkerIDs)
                {
                    bucketProbes++;
                    if (markerDependentsByTargetId.TryGetValue(markerId, out List<AssetHost> bucket))
                    {
                        for (int i = 0; i < bucket.Count; i++)
                        {
                            inspectedHosts++;
                            action(bucket[i], state);
                        }
                    }
                }
            }
        }

        LastLookupBucketProbes = bucketProbes;
        LastLookupInspectedHostCount = inspectedHosts;
    }

    public void ForEachDependent<TState>(
        uint movedAssetID,
        bool isMarker,
        TState state,
        Action<AssetHost, TState> action)
    {
        LastLookupBucketProbes = 0;
        LastLookupInspectedHostCount = 0;

        if (action == null)
            return;

        int bucketProbes = 0;
        int inspectedHosts = 0;

        if (assetDependentsByTargetId.Count > 0)
        {
            bucketProbes++;
            if (assetDependentsByTargetId.TryGetValue(movedAssetID, out List<AssetHost> bucket))
            {
                for (int i = 0; i < bucket.Count; i++)
                {
                    inspectedHosts++;
                    action(bucket[i], state);
                }
            }
        }

        if (isMarker && markerDependentsByTargetId.Count > 0)
        {
            bucketProbes++;
            if (markerDependentsByTargetId.TryGetValue(movedAssetID, out List<AssetHost> bucket))
            {
                for (int i = 0; i < bucket.Count; i++)
                {
                    inspectedHosts++;
                    action(bucket[i], state);
                }
            }
        }

        LastLookupBucketProbes = bucketProbes;
        LastLookupInspectedHostCount = inspectedHosts;
    }

    private void AddToBucket(ReferenceKind kind, uint targetId, AssetHost host)
    {
        Dictionary<uint, List<AssetHost>> map = kind == ReferenceKind.Asset
            ? assetDependentsByTargetId
            : markerDependentsByTargetId;

        if (!map.TryGetValue(targetId, out List<AssetHost> bucket))
        {
            bucket = new List<AssetHost>(1);
            map[targetId] = bucket;
        }

        bucket.Add(host);
    }

    private void RemoveFromBucket(IndexedEntry entry, AssetHost host)
    {
        Dictionary<uint, List<AssetHost>> map = entry.Kind == ReferenceKind.Asset
            ? assetDependentsByTargetId
            : markerDependentsByTargetId;

        if (!map.TryGetValue(entry.TargetId, out List<AssetHost> bucket))
            return;

        for (int i = 0; i < bucket.Count; i++)
        {
            if (ReferenceEquals(bucket[i], host))
            {
                bucket.RemoveAt(i);
                break;
            }
        }

        if (bucket.Count == 0)
            map.Remove(entry.TargetId);
    }

    private static bool TryExtractReference(AssetHost host, out ReferenceKind kind, out uint targetId)
    {
        if (host.IsEvilHopBacked)
        {
            if (host.EvilHopAsset is SoundFXAsset evilSfx)
            {
                if (evilSfx.Positional && evilSfx.PlayFromEntity)
                {
                    kind = ReferenceKind.Asset;
                    targetId = evilSfx.AttachId.Value;
                    return true;
                }
            }
            else if (host.EvilHopAsset is TeleportDynamicAsset evilTeleport)
            {
                kind = ReferenceKind.Marker;
                targetId = evilTeleport.MarkerId.Value;
                return true;
            }
        }
        else if (host.LegacyAsset is AssetSFX sfx)
        {
            if (sfx.UseAttach)
            {
                kind = ReferenceKind.Asset;
                targetId = sfx.Attach;
                return true;
            }
        }
        else if (host.LegacyAsset is DynaGObjectTeleport teleport)
        {
            kind = ReferenceKind.Marker;
            targetId = teleport.Marker;
            return true;
        }

        kind = default;
        targetId = 0;
        return false;
    }
}
