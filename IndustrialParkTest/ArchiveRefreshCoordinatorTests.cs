using IndustrialPark.ArchiveEditors;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest;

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
}
