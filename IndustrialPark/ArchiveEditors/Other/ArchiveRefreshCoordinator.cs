using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed record ArchiveRefreshBatch(
    ArchiveRefreshKind Kind,
    IReadOnlyList<uint> AddedAssetIDs,
    IReadOnlyList<uint> RemovedAssetIDs,
    IReadOnlyList<string> AddedAutocompleteNames,
    IReadOnlyList<string> RemovedAutocompleteNames,
    IReadOnlySet<uint> MovedAssetIDs,
    IReadOnlySet<uint> MovedMarkerIDs,
    bool InvalidateAssetReferences,
    bool InvalidateLinkAutocomplete);

public sealed class ArchiveRefreshCoordinator
{
    private readonly object stateLock = new();
    private readonly Action<Action> scheduleCallback;
    private readonly Func<bool> canSchedule;
    private readonly Action<ArchiveRefreshBatch> onFlush;

    private bool refreshPending;
    private ArchiveRefreshKind pendingRefresh;
    private readonly HashSet<uint> pendingAddedAssetIDs = [];
    private readonly HashSet<uint> pendingRemovedAssetIDs = [];
    private readonly Dictionary<string, int> pendingAutocompleteDeltas = new(StringComparer.Ordinal);
    private readonly HashSet<uint> pendingMovedAssetIDs = [];
    private readonly HashSet<uint> pendingMovedMarkerIDs = [];
    private bool pendingInvalidateAssetReferences;
    private bool pendingInvalidateLinkAutocomplete;
    private int mutationBatchDepth;
    private bool pendingChangesMade;

    public bool IsMutationBatchActive
    {
        get
        {
            lock (stateLock)
                return mutationBatchDepth > 0;
        }
    }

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
    private IReadOnlyList<uint> requestedSelectionAssetIDs;
    public IReadOnlyList<uint> RequestedSelectionAssetIDs => requestedSelectionAssetIDs;

    public ArchiveRefreshCoordinator(
        Action<Action> scheduleCallback,
        Func<bool> canSchedule,
        Action<ArchiveRefreshKind, IReadOnlyList<uint>, IReadOnlyList<uint>> onFlush)
        : this(
            scheduleCallback,
            canSchedule,
            onFlush == null
                ? throw new ArgumentNullException(nameof(onFlush))
                : batch => onFlush(batch.Kind, batch.AddedAssetIDs, batch.RemovedAssetIDs))
    {
    }

    public ArchiveRefreshCoordinator(
        Action<Action> scheduleCallback,
        Func<bool> canSchedule,
        Action<ArchiveRefreshKind, IReadOnlyList<uint>, IReadOnlyList<uint>, IReadOnlyList<string>, IReadOnlyList<string>> onFlush)
        : this(
            scheduleCallback,
            canSchedule,
            onFlush == null
                ? throw new ArgumentNullException(nameof(onFlush))
                : batch => onFlush(
                    batch.Kind,
                    batch.AddedAssetIDs,
                    batch.RemovedAssetIDs,
                    batch.AddedAutocompleteNames,
                    batch.RemovedAutocompleteNames))
    {
    }

    public ArchiveRefreshCoordinator(
        Action<Action> scheduleCallback,
        Func<bool> canSchedule,
        Action<ArchiveRefreshBatch> onFlush)
    {
        this.scheduleCallback = scheduleCallback ?? throw new ArgumentNullException(nameof(scheduleCallback));
        this.canSchedule = canSchedule ?? throw new ArgumentNullException(nameof(canSchedule));
        this.onFlush = onFlush ?? throw new ArgumentNullException(nameof(onFlush));
    }

    public IDisposable BeginMutationBatch(Action onFlushChangesMade, Func<IDisposable> beginSelectionBatch = null)
    {
        IDisposable selectionScope = beginSelectionBatch?.Invoke();
        lock (stateLock)
            mutationBatchDepth++;

        return new MutationBatchScope(this, selectionScope, onFlushChangesMade);
    }

    public bool RecordArchiveMutation(Action notifyChangesMadeImmediate = null)
    {
        lock (stateLock)
        {
            if (mutationBatchDepth > 0)
            {
                pendingChangesMade = true;
                return false;
            }
        }

        notifyChangesMadeImmediate?.Invoke();
        return true;
    }

    private bool EndMutationBatchCore()
    {
        lock (stateLock)
        {
            if (mutationBatchDepth <= 0)
                return false;

            mutationBatchDepth--;
            if (mutationBatchDepth > 0 || !pendingChangesMade)
                return false;

            pendingChangesMade = false;
            return true;
        }
    }

    private sealed class MutationBatchScope : IDisposable
    {
        private readonly ArchiveRefreshCoordinator coordinator;
        private readonly IDisposable selectionScope;
        private readonly Action onFlushChangesMade;
        private bool disposed;

        public MutationBatchScope(
            ArchiveRefreshCoordinator coordinator,
            IDisposable selectionScope,
            Action onFlushChangesMade)
        {
            this.coordinator = coordinator;
            this.selectionScope = selectionScope;
            this.onFlushChangesMade = onFlushChangesMade;
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            bool shouldFlushChanges = coordinator.EndMutationBatchCore();
            try
            {
                selectionScope?.Dispose();
            }
            finally
            {
                if (shouldFlushChanges)
                    onFlushChangesMade?.Invoke();
            }
        }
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

    public void RecordTransformMutation(uint assetID, bool isMarker = false)
    {
        lock (stateLock)
        {
            pendingMovedAssetIDs.Add(assetID);
            if (isMarker)
                pendingMovedMarkerIDs.Add(assetID);
        }
    }

    public void RecordReferenceInvalidation(bool invalidateAssetReferences = true, bool invalidateLinkAutocomplete = true)
    {
        if (!invalidateAssetReferences && !invalidateLinkAutocomplete)
            return;

        lock (stateLock)
        {
            if (invalidateAssetReferences)
                pendingInvalidateAssetReferences = true;
            if (invalidateLinkAutocomplete)
                pendingInvalidateLinkAutocomplete = true;
        }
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
            if (refreshKind.HasFlag(ArchiveRefreshKind.AssetReferences))
                pendingInvalidateAssetReferences = true;
            if (refreshKind.HasFlag(ArchiveRefreshKind.LinkAutocomplete))
                pendingInvalidateLinkAutocomplete = true;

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
            pendingMovedAssetIDs.Clear();
            pendingMovedMarkerIDs.Clear();
            pendingInvalidateAssetReferences = false;
            pendingInvalidateLinkAutocomplete = false;
            pendingChangesMade = false;
        }

        RequestedLayerIndex = null;
        SkipNextSelectionRefresh = false;
        requestedSelectionAssetIDs = null;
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

    public void RequestSelection(IEnumerable<uint> assetIDs)
    {
        if (assetIDs == null)
        {
            requestedSelectionAssetIDs = null;
            return;
        }

        var ids = assetIDs.Distinct().ToArray();
        requestedSelectionAssetIDs = ids.Length > 0 ? ids : null;
    }

    public IReadOnlyList<uint> ConsumeRequestedSelectionAssetIDs()
    {
        IReadOnlyList<uint> ids = requestedSelectionAssetIDs;
        requestedSelectionAssetIDs = null;
        return ids;
    }

    private void FlushPending()
    {
        ArchiveRefreshBatch batch;

        lock (stateLock)
        {
            refreshPending = false;
            ArchiveRefreshKind kind = pendingRefresh;
            List<uint> addedAssetIDs = pendingAddedAssetIDs.ToList();
            List<uint> removedAssetIDs = pendingRemovedAssetIDs.ToList();

            var addedAutocompleteNames = new List<string>();
            var removedAutocompleteNames = new List<string>();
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

            var movedAssetIDs = new HashSet<uint>(pendingMovedAssetIDs);
            var movedMarkerIDs = new HashSet<uint>(pendingMovedMarkerIDs);
            bool invalidateAssetReferences = pendingInvalidateAssetReferences || kind.HasFlag(ArchiveRefreshKind.AssetReferences);
            bool invalidateLinkAutocomplete = pendingInvalidateLinkAutocomplete || kind.HasFlag(ArchiveRefreshKind.LinkAutocomplete);

            pendingRefresh = ArchiveRefreshKind.None;
            pendingAddedAssetIDs.Clear();
            pendingRemovedAssetIDs.Clear();
            pendingAutocompleteDeltas.Clear();
            pendingMovedAssetIDs.Clear();
            pendingMovedMarkerIDs.Clear();
            pendingInvalidateAssetReferences = false;
            pendingInvalidateLinkAutocomplete = false;

            batch = new ArchiveRefreshBatch(
                kind,
                addedAssetIDs,
                removedAssetIDs,
                addedAutocompleteNames,
                removedAutocompleteNames,
                movedAssetIDs,
                movedMarkerIDs,
                invalidateAssetReferences,
                invalidateLinkAutocomplete);
        }

        onFlush(batch);
    }
}
