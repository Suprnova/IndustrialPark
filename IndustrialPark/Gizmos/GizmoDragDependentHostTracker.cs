using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Gizmos;

internal sealed class GizmoDragDependentHostTracker
{
    private readonly List<AssetHost> dragDependentHosts = [];
    private readonly HashSet<AssetHost> dragDependentHostSet = new(ReferenceEqualityComparer.Instance);
    private readonly UniqueAssetHostCollection dragDependentHostCollector;
    private readonly HashSet<uint> dragMovedAssetIDs = [];
    private readonly HashSet<uint> dragMovedMarkerIDs = [];

    public GizmoDragDependentHostTracker()
    {
        dragDependentHostCollector = new UniqueAssetHostCollection(dragDependentHosts, dragDependentHostSet);
    }

    public IReadOnlyList<AssetHost> DragDependentHosts => dragDependentHosts;

    public IReadOnlyList<Asset> DragDependentAssets => dragDependentHosts
        .Select(h => h.LegacyAsset)
        .Where(a => a != null)
        .ToList();

    public void Capture(
        GizmoDragSnapshotStore snapshots,
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>, ICollection<AssetHost>> collectDependentHosts,
        Func<IEnumerable<IArchiveSession>> getArchiveSessions)
    {
        Clear();

        void TrackTarget(IAssetTransformAdapter target)
        {
            if (target.IsPositionable)
            {
                dragMovedAssetIDs.Add(target.AssetID);
                if (target.IsMarker)
                    dragMovedMarkerIDs.Add(target.AssetID);
            }

            uint linkedMarkerId = target.LinkedMarkerAssetId;
            if (linkedMarkerId != 0)
            {
                dragMovedMarkerIDs.Add(linkedMarkerId);
                dragMovedAssetIDs.Add(linkedMarkerId);
                if (target.TryGetLinkedMarkerHost(out AssetHost markerHost) &&
                    markerHost != null &&
                    dragDependentHostSet.Add(markerHost))
                {
                    dragDependentHosts.Add(markerHost);
                }
            }
        }

        var moving = snapshots.CurrentlyMoving;
        for (int i = 0; i < moving.Count; i++)
            TrackTarget(moving[i]);

        var rotating = snapshots.CurrentlyRotating;
        for (int i = 0; i < rotating.Count; i++)
            TrackTarget(rotating[i]);

        var scaling = snapshots.CurrentlyScaling;
        for (int i = 0; i < scaling.Count; i++)
            TrackTarget(scaling[i]);

        var boxes = snapshots.CurrentlyMovingBoxes;
        for (int i = 0; i < boxes.Count; i++)
            TrackTarget(boxes[i]);

        var cameras = snapshots.CurrentlyRotatingCameras;
        for (int i = 0; i < cameras.Count; i++)
            TrackTarget(cameras[i]);

        if (dragMovedAssetIDs.Count == 0)
            return;

        if (collectDependentHosts != null)
        {
            collectDependentHosts(dragMovedAssetIDs, dragMovedMarkerIDs, dragDependentHostCollector);
            return;
        }

        var sessions = getArchiveSessions?.Invoke();
        if (sessions == null)
            return;

        foreach (var session in sessions)
            session?.CollectReferencedTransformHosts(dragMovedAssetIDs, dragMovedMarkerIDs, dragDependentHostCollector);
    }

    public void RefreshTransforms(IRenderContext renderContext)
    {
        if (renderContext == null || dragDependentHosts.Count == 0)
            return;

        for (int i = 0; i < dragDependentHosts.Count; i++)
            renderContext.CalculateTransformation(dragDependentHosts[i]);
    }

    public void Clear()
    {
        dragDependentHosts.Clear();
        dragDependentHostSet.Clear();
        dragMovedAssetIDs.Clear();
        dragMovedMarkerIDs.Clear();
    }

    private sealed class UniqueAssetHostCollection(List<AssetHost> list, HashSet<AssetHost> set) : IDeduplicatingAssetHostCollection
    {
        public int Count => list.Count;
        public bool IsReadOnly => false;

        public void Add(AssetHost item)
        {
            if (item != null && set.Add(item))
                list.Add(item);
        }

        public void Clear()
        {
            list.Clear();
            set.Clear();
        }

        public bool Contains(AssetHost item) => item != null && set.Contains(item);

        public void CopyTo(AssetHost[] array, int arrayIndex) => list.CopyTo(array, arrayIndex);

        public bool Remove(AssetHost item)
        {
            if (item == null || !set.Remove(item))
                return false;

            return list.Remove(item);
        }

        public IEnumerator<AssetHost> GetEnumerator() => list.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();
    }
}
