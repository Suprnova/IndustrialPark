using IndustrialPark.ArchiveEditors;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveRefreshCoordinatorTests
{
    [Fact]
    public void ConsumeRequestedLayerIndex_ReturnsRequestedOnceThenFallsBack()
    {
        var coordinator = new ArchiveRefreshCoordinator(
            _ => { },
            () => true,
            (_, _, _) => { });

        // No requested layer -> returns fallback
        Assert.Null(coordinator.RequestedLayerIndex);
        Assert.Equal(2, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 2));

        // Explicit positive requested layer is consumed once and cleared
        coordinator.RequestedLayerIndex = 5;
        Assert.Equal(5, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 1));
        Assert.Null(coordinator.RequestedLayerIndex);
        Assert.Equal(1, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 1));

        // Explicit 0 and -1 values are preserved rather than treated as unset
        coordinator.RequestedLayerIndex = 0;
        Assert.Equal(0, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 4));
        Assert.Equal(4, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 4));

        coordinator.RequestedLayerIndex = -1;
        Assert.Equal(-1, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 3));
        Assert.Equal(3, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 3));

        // Latest assignment before flush wins
        coordinator.RequestedLayerIndex = 1;
        coordinator.RequestedLayerIndex = 4;
        Assert.Equal(4, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 0));
    }

    [Fact]
    public void ClearPending_ResetsRefreshStateRequestedLayerAndQueuedMutations()
    {
        Action scheduledFlush = null;
        var flushed = new List<(
            ArchiveRefreshKind Kind,
            IReadOnlyList<uint> AddedIds,
            IReadOnlyList<uint> RemovedIds,
            IReadOnlyList<string> AddedNames,
            IReadOnlyList<string> RemovedNames)>();

        var coordinator = new ArchiveRefreshCoordinator(
            action => scheduledFlush = action,
            () => true,
            (kind, addedIds, removedIds, addedNames, removedNames) =>
                flushed.Add((kind, addedIds, removedIds, addedNames, removedNames)));

        coordinator.RequestedLayerIndex = 3;
        coordinator.SkipNextSelectionRefresh = true;
        coordinator.RecordAssetMutation(0x10u, added: true, assetName: "ADDED_ASSET");
        coordinator.RecordAssetMutation(0x20u, added: false, assetName: "REMOVED_ASSET");
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete));
        Assert.True(coordinator.IsRefreshPending);

        coordinator.ClearPending();

        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(ArchiveRefreshKind.None, coordinator.PendingRefresh);
        Assert.Null(coordinator.RequestedLayerIndex);
        Assert.Equal(7, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 7));
        Assert.False(coordinator.ConsumeSkipNextSelectionRefresh());

        // Even if the previously queued callback executes later, cleared state flushes empty
        Assert.NotNull(scheduledFlush);
        scheduledFlush();

        Assert.Single(flushed);
        Assert.Equal(ArchiveRefreshKind.None, flushed[0].Kind);
        Assert.Empty(flushed[0].AddedIds);
        Assert.Empty(flushed[0].RemovedIds);
        Assert.Empty(flushed[0].AddedNames);
        Assert.Empty(flushed[0].RemovedNames);
    }

    [Fact]
    public void RequestRefresh_CoalescesDeferredRequestsAndAllowsReschedulingAfterFlush()
    {
        var scheduledFlushes = new Queue<Action>();
        var flushedKinds = new List<ArchiveRefreshKind>();
        bool canSchedule = false;

        var coordinator = new ArchiveRefreshCoordinator(
            action => scheduledFlushes.Enqueue(action),
            () => canSchedule,
            (kind, _, _) => flushedKinds.Add(kind));

        // None never schedules
        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.None));
        Assert.Empty(scheduledFlushes);

        // When canSchedule is false, flags accumulate without scheduling
        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.LayerList));
        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(ArchiveRefreshKind.LayerList, coordinator.PendingRefresh);
        Assert.Empty(scheduledFlushes);

        // Once scheduling is allowed, the next request schedules one coalesced flush
        canSchedule = true;
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.Menus));
        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.LayerMetadata));
        Assert.True(coordinator.IsRefreshPending);
        Assert.Single(scheduledFlushes);
        Assert.Equal(
            ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus | ArchiveRefreshKind.LayerMetadata,
            coordinator.PendingRefresh);

        scheduledFlushes.Dequeue()();

        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(ArchiveRefreshKind.None, coordinator.PendingRefresh);
        Assert.Single(flushedKinds);
        Assert.Equal(
            ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus | ArchiveRefreshKind.LayerMetadata,
            flushedKinds[0]);

        // After flush completes, a new refresh request schedules a fresh callback
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.AssetMutations));
        Assert.Single(scheduledFlushes);
        scheduledFlushes.Dequeue()();
        Assert.Equal(2, flushedKinds.Count);
        Assert.Equal(ArchiveRefreshKind.AssetMutations, flushedKinds[1]);
    }

    [Fact]
    public void RecordTransformMutation_CoalescesAndDeduplicatesMovedAssetAndMarkerIds()
    {
        Action scheduledFlush = null;
        int scheduleCount = 0;
        var flushed = new List<ArchiveRefreshBatch>();

        var coordinator = new ArchiveRefreshCoordinator(
            action =>
            {
                scheduleCount++;
                scheduledFlush = action;
            },
            () => true,
            batch => flushed.Add(batch));

        coordinator.RecordTransformMutation(0x100u, isMarker: false);
        coordinator.RecordTransformMutation(0x100u, isMarker: false); // duplicate
        coordinator.RecordTransformMutation(0x200u, isMarker: true);
        coordinator.RecordTransformMutation(0x200u, isMarker: true); // duplicate marker
        coordinator.RecordTransformMutation(0x300u, isMarker: false);

        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.ReferencedTransforms));
        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.ReferencedTransforms));
        Assert.Equal(1, scheduleCount);

        scheduledFlush();

        Assert.Single(flushed);
        Assert.True(flushed[0].Kind.HasFlag(ArchiveRefreshKind.ReferencedTransforms));
        Assert.Equal([0x100u, 0x200u, 0x300u], flushed[0].MovedAssetIDs.OrderBy(id => id).ToArray());
        Assert.Equal([0x200u], flushed[0].MovedMarkerIDs.OrderBy(id => id).ToArray());

        // Subsequent flush has empty transform sets
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.Menus));
        scheduledFlush();
        Assert.Equal(2, flushed.Count);
        Assert.Empty(flushed[1].MovedAssetIDs);
        Assert.Empty(flushed[1].MovedMarkerIDs);
    }

    [Fact]
    public void RecordReferenceInvalidation_CoalescesAcrossMutationsAndRefreshKindFlags()
    {
        Action scheduledFlush = null;
        int scheduleCount = 0;
        var flushed = new List<ArchiveRefreshBatch>();

        var coordinator = new ArchiveRefreshCoordinator(
            action =>
            {
                scheduleCount++;
                scheduledFlush = action;
            },
            () => true,
            batch => flushed.Add(batch));

        coordinator.RecordReferenceInvalidation(invalidateAssetReferences: false, invalidateLinkAutocomplete: true);
        coordinator.RecordReferenceInvalidation(invalidateAssetReferences: true, invalidateLinkAutocomplete: true);
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.AssetMutations));
        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.Menus));
        Assert.Equal(1, scheduleCount);

        scheduledFlush();

        Assert.Single(flushed);
        Assert.True(flushed[0].InvalidateAssetReferences);
        Assert.True(flushed[0].InvalidateLinkAutocomplete);

        // Next flush without reference invalidation has both flags false
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.Menus));
        scheduledFlush();
        Assert.Equal(2, flushed.Count);
        Assert.False(flushed[1].InvalidateAssetReferences);
        Assert.False(flushed[1].InvalidateLinkAutocomplete);

        // RequestRefresh flags also set reference invalidation booleans
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.AssetReferences | ArchiveRefreshKind.LinkAutocomplete));
        scheduledFlush();
        Assert.Equal(3, flushed.Count);
        Assert.True(flushed[2].InvalidateAssetReferences);
        Assert.True(flushed[2].InvalidateLinkAutocomplete);
    }

    [Fact]
    public void ClearPending_ResetsQueuedTransformIdsAndReferenceInvalidations()
    {
        Action scheduledFlush = null;
        var flushed = new List<ArchiveRefreshBatch>();

        var coordinator = new ArchiveRefreshCoordinator(
            action => scheduledFlush = action,
            () => true,
            batch => flushed.Add(batch));

        coordinator.RecordTransformMutation(0x111u, isMarker: false);
        coordinator.RecordTransformMutation(0x222u, isMarker: true);
        coordinator.RecordReferenceInvalidation(invalidateAssetReferences: true, invalidateLinkAutocomplete: true);
        Assert.True(coordinator.RequestRefresh(
            ArchiveRefreshKind.AssetMutations
            | ArchiveRefreshKind.ReferencedTransforms
            | ArchiveRefreshKind.AssetReferences
            | ArchiveRefreshKind.LinkAutocomplete));

        coordinator.ClearPending();

        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(ArchiveRefreshKind.None, coordinator.PendingRefresh);

        Assert.NotNull(scheduledFlush);
        scheduledFlush();

        Assert.Single(flushed);
        Assert.Equal(ArchiveRefreshKind.None, flushed[0].Kind);
        Assert.Empty(flushed[0].MovedAssetIDs);
        Assert.Empty(flushed[0].MovedMarkerIDs);
        Assert.False(flushed[0].InvalidateAssetReferences);
        Assert.False(flushed[0].InvalidateLinkAutocomplete);
    }

    [Fact]
    public void RequestSelection_CoalescesDeduplicatesAndConsumesOnce()
    {
        var coordinator = new ArchiveRefreshCoordinator(
            _ => { },
            () => true,
            (_, _, _) => { });

        Assert.Null(coordinator.RequestedSelectionAssetIDs);
        Assert.Null(coordinator.ConsumeRequestedSelectionAssetIDs());

        // Deduplicates IDs while preserving first-seen order
        coordinator.RequestSelection([0x10u, 0x20u, 0x10u, 0x30u]);
        Assert.Equal([0x10u, 0x20u, 0x30u], coordinator.RequestedSelectionAssetIDs);

        // Latest assignment wins before flush
        coordinator.RequestSelection([0x40u, 0x50u]);
        IReadOnlyList<uint> consumed = coordinator.ConsumeRequestedSelectionAssetIDs();
        Assert.Equal([0x40u, 0x50u], consumed);
        Assert.Null(coordinator.RequestedSelectionAssetIDs);
        Assert.Null(coordinator.ConsumeRequestedSelectionAssetIDs());

        // Empty or null clears pending requested selection
        coordinator.RequestSelection([0x99u]);
        coordinator.RequestSelection(Array.Empty<uint>());
        Assert.Null(coordinator.RequestedSelectionAssetIDs);

        coordinator.RequestSelection([0xAAu]);
        coordinator.ClearPending();
        Assert.Null(coordinator.RequestedSelectionAssetIDs);
        Assert.Null(coordinator.ConsumeRequestedSelectionAssetIDs());
    }

    [Fact]
    public void DeferredSelectionAndLayerIndex_CoalesceAcrossSingleScheduledFlush()
    {
        var scheduledFlushes = new Queue<Action>();
        var flushedSnapshots = new List<(ArchiveRefreshKind Kind, int LayerIndex, IReadOnlyList<uint> SelectionIds, bool SkippedSelection)>();

        ArchiveRefreshCoordinator coordinator = null;
        coordinator = new ArchiveRefreshCoordinator(
            action => scheduledFlushes.Enqueue(action),
            () => true,
            batch =>
            {
                int layer = coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 0);
                IReadOnlyList<uint> selection = coordinator.ConsumeRequestedSelectionAssetIDs();
                bool skip = coordinator.ConsumeSkipNextSelectionRefresh();
                flushedSnapshots.Add((batch.Kind, layer, selection, skip));
            });

        // Simulate bulk import queueing layer + asset mutations, then requesting layer + deferred selection
        coordinator.RecordAssetMutation(0x1001u, added: true, assetName: "TEX_A");
        coordinator.RecordAssetMutation(0x1002u, added: true, assetName: "TEX_B");
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.AssetMutations));
        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.Menus));

        coordinator.RequestedLayerIndex = 2;
        coordinator.RequestSelection([0x1001u, 0x1002u]);
        coordinator.SkipNextSelectionRefresh = true;

        Assert.Single(scheduledFlushes);
        scheduledFlushes.Dequeue()();

        Assert.Single(flushedSnapshots);
        Assert.Equal(2, flushedSnapshots[0].LayerIndex);
        Assert.Equal([0x1001u, 0x1002u], flushedSnapshots[0].SelectionIds);
        Assert.True(flushedSnapshots[0].SkippedSelection);

        // Next flush sees cleared layer/selection/skip state
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.Menus));
        scheduledFlushes.Dequeue()();

        Assert.Equal(2, flushedSnapshots.Count);
        Assert.Equal(0, flushedSnapshots[1].LayerIndex);
        Assert.Null(flushedSnapshots[1].SelectionIds);
        Assert.False(flushedSnapshots[1].SkippedSelection);
    }
}
