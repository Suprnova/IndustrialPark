using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

public sealed class ArchiveRefreshCoordinator
{
    private readonly object stateLock = new();
    private readonly Action<Action> scheduleCallback;
    private readonly Func<bool> canSchedule;
    private readonly Action<ArchiveRefreshKind, IReadOnlyList<uint>, IReadOnlyList<uint>, IReadOnlyList<string>, IReadOnlyList<string>> onFlush;

    private bool refreshPending;
    private ArchiveRefreshKind pendingRefresh;
    private readonly HashSet<uint> pendingAddedAssetIDs = [];
    private readonly HashSet<uint> pendingRemovedAssetIDs = [];
    private readonly Dictionary<string, int> pendingAutocompleteDeltas = new(StringComparer.Ordinal);

    public bool IsRefreshPending
    {
        get
        {
            lock (stateLock)
                return refreshPending;
        }
    }

    public ArchiveRefreshKind PendingRefresh
    {
        get
        {
            lock (stateLock)
                return pendingRefresh;
        }
    }

    public bool SkipNextSelectionRefresh { get; set; }
    public int? RequestedLayerIndex { get; set; }

    public ArchiveRefreshCoordinator(
        Action<Action> scheduleCallback,
        Func<bool> canSchedule,
        Action<ArchiveRefreshKind, IReadOnlyList<uint>, IReadOnlyList<uint>> onFlush)
        : this(
            scheduleCallback,
            canSchedule,
            onFlush == null
                ? throw new ArgumentNullException(nameof(onFlush))
                : (kind, addedIds, removedIds, _, _) => onFlush(kind, addedIds, removedIds))
    {
    }

    public ArchiveRefreshCoordinator(
        Action<Action> scheduleCallback,
        Func<bool> canSchedule,
        Action<ArchiveRefreshKind, IReadOnlyList<uint>, IReadOnlyList<uint>, IReadOnlyList<string>, IReadOnlyList<string>> onFlush)
    {
        this.scheduleCallback = scheduleCallback ?? throw new ArgumentNullException(nameof(scheduleCallback));
        this.canSchedule = canSchedule ?? throw new ArgumentNullException(nameof(canSchedule));
        this.onFlush = onFlush ?? throw new ArgumentNullException(nameof(onFlush));
    }

    public void RecordAssetMutation(uint? assetID, bool? added, string assetName = null)
    {
        if (assetID.HasValue && added.HasValue)
        {
            lock (stateLock)
            {
                if (added.Value)
                    pendingAddedAssetIDs.Add(assetID.Value);
                else
                    pendingRemovedAssetIDs.Add(assetID.Value);
            }
        }

        if (added.HasValue && !string.IsNullOrEmpty(assetName))
            RecordAutocompleteMutation(assetName, added.Value);
    }

    public void RecordAutocompleteMutation(string assetName, bool added)
    {
        if (string.IsNullOrEmpty(assetName))
            return;

        lock (stateLock)
        {
            pendingAutocompleteDeltas.TryGetValue(assetName, out int delta);
            delta += added ? 1 : -1;
            if (delta == 0)
                pendingAutocompleteDeltas.Remove(assetName);
            else
                pendingAutocompleteDeltas[assetName] = delta;
        }
    }

    public bool RequestRefresh(ArchiveRefreshKind refreshKind)
    {
        bool shouldSchedule;
        lock (stateLock)
        {
            pendingRefresh |= refreshKind;

            if (refreshKind == ArchiveRefreshKind.None || refreshPending || !canSchedule())
                return false;

            refreshPending = true;
            shouldSchedule = true;
        }

        if (shouldSchedule)
            scheduleCallback(FlushPending);

        return shouldSchedule;
    }

    public void ClearPending()
    {
        lock (stateLock)
        {
            refreshPending = false;
            pendingRefresh = ArchiveRefreshKind.None;
            pendingAddedAssetIDs.Clear();
            pendingRemovedAssetIDs.Clear();
            pendingAutocompleteDeltas.Clear();
        }

        RequestedLayerIndex = null;
        SkipNextSelectionRefresh = false;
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
        ArchiveRefreshKind kind;
        List<uint> addedAssetIDs;
        List<uint> removedAssetIDs;
        List<string> addedAutocompleteNames;
        List<string> removedAutocompleteNames;

        lock (stateLock)
        {
            refreshPending = false;
            kind = pendingRefresh;
            addedAssetIDs = pendingAddedAssetIDs.ToList();
            removedAssetIDs = pendingRemovedAssetIDs.ToList();

            addedAutocompleteNames = [];
            removedAutocompleteNames = [];
            foreach (var (name, delta) in pendingAutocompleteDeltas)
            {
                if (delta > 0)
                {
                    for (int i = 0; i < delta; i++)
                        addedAutocompleteNames.Add(name);
                }
                else if (delta < 0)
                {
                    for (int i = 0; i < -delta; i++)
                        removedAutocompleteNames.Add(name);
                }
            }

            pendingRefresh = ArchiveRefreshKind.None;
            pendingAddedAssetIDs.Clear();
            pendingRemovedAssetIDs.Clear();
            pendingAutocompleteDeltas.Clear();
        }

        onFlush(kind, addedAssetIDs, removedAssetIDs, addedAutocompleteNames, removedAutocompleteNames);
    }
}
