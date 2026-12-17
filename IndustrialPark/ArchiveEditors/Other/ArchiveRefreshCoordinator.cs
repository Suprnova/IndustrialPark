using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

public sealed class ArchiveRefreshCoordinator
{
    private readonly Action<Action> scheduleCallback;
    private readonly Func<bool> canSchedule;
    private readonly Action<ArchiveRefreshKind, IReadOnlyList<uint>, IReadOnlyList<uint>> onFlush;

    private bool refreshPending;
    private ArchiveRefreshKind pendingRefresh;
    private readonly HashSet<uint> pendingAddedAssetIDs = [];
    private readonly HashSet<uint> pendingRemovedAssetIDs = [];

    public bool IsRefreshPending => refreshPending;
    public ArchiveRefreshKind PendingRefresh => pendingRefresh;
    public bool SkipNextSelectionRefresh { get; set; }
    public int? RequestedLayerIndex { get; set; }

    public ArchiveRefreshCoordinator(
        Action<Action> scheduleCallback,
        Func<bool> canSchedule,
        Action<ArchiveRefreshKind, IReadOnlyList<uint>, IReadOnlyList<uint>> onFlush)
    {
        this.scheduleCallback = scheduleCallback ?? throw new ArgumentNullException(nameof(scheduleCallback));
        this.canSchedule = canSchedule ?? throw new ArgumentNullException(nameof(canSchedule));
        this.onFlush = onFlush ?? throw new ArgumentNullException(nameof(onFlush));
    }

    public void RecordAssetMutation(uint? assetID, bool? added)
    {
        if (!assetID.HasValue || !added.HasValue)
            return;

        if (added.Value)
            pendingAddedAssetIDs.Add(assetID.Value);
        else
            pendingRemovedAssetIDs.Add(assetID.Value);
    }

    public bool RequestRefresh(ArchiveRefreshKind refreshKind)
    {
        pendingRefresh |= refreshKind;

        if (refreshKind == ArchiveRefreshKind.None || refreshPending || !canSchedule())
            return false;

        refreshPending = true;
        scheduleCallback(FlushPending);
        return true;
    }

    public int ConsumeRequestedLayerIndex(int fallbackLayerIndex)
    {
        int layerIndex = RequestedLayerIndex ?? fallbackLayerIndex;
        RequestedLayerIndex = null;
        return layerIndex;
    }

    public bool ConsumeSkipNextSelectionRefresh()
    {
        bool skip = SkipNextSelectionRefresh;
        SkipNextSelectionRefresh = false;
        return skip;
    }

    private void FlushPending()
    {
        refreshPending = false;
        var kind = pendingRefresh;
        var addedAssetIDs = pendingAddedAssetIDs.ToList();
        var removedAssetIDs = pendingRemovedAssetIDs.ToList();
        pendingRefresh = ArchiveRefreshKind.None;
        pendingAddedAssetIDs.Clear();
        pendingRemovedAssetIDs.Clear();
        onFlush(kind, addedAssetIDs, removedAssetIDs);
    }
}
