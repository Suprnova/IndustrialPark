using IndustrialPark.Archives;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors.Other;

public static class ReferencedTransformRefreshCoordinator
{
    public static void RefreshReferencedTransformMatrices(
        ReferencedTransformIndex referencedTransformIndex,
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        Action<uint> recalculateTransformation)
    {
        if (referencedTransformIndex == null || recalculateTransformation == null || movedAssetIDs == null || movedAssetIDs.Count == 0)
            return;

        referencedTransformIndex.ForEachDependent(
            movedAssetIDs,
            movedMarkerIDs,
            recalculateTransformation,
            static (host, callback) => callback(host.AssetID));
    }

    public static void RefreshReferencedTransformMatrices(
        ReferencedTransformIndex referencedTransformIndex,
        uint movedAssetID,
        bool isMarker,
        Action<uint> recalculateTransformation)
    {
        if (referencedTransformIndex == null || recalculateTransformation == null)
            return;

        referencedTransformIndex.ForEachDependent(
            movedAssetID,
            isMarker,
            recalculateTransformation,
            static (host, callback) => callback(host.AssetID));
    }

    public static void RefreshReferencedTransformMatrices(
        Archive archive,
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        Action<uint> recalculateTransformation,
        ReferencedTransformIndex referencedTransformIndex = null)
    {
        if (archive == null || recalculateTransformation == null || movedAssetIDs == null || movedAssetIDs.Count == 0)
            return;

        if (referencedTransformIndex != null)
        {
            RefreshReferencedTransformMatrices(referencedTransformIndex, movedAssetIDs, movedMarkerIDs, recalculateTransformation);
            return;
        }

        var dependents = new List<AssetHost>();
        GizmoTransformMath.CollectReferencedTransformHosts(archive.Hosts, movedAssetIDs, movedMarkerIDs, dependents);
        for (int i = 0; i < dependents.Count; i++)
            recalculateTransformation(dependents[i].AssetID);
    }
}
