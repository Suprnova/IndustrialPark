using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilMarkerAsset = EvilHop.Assets.MarkerAsset;
using EvilSoundFXAsset = EvilHop.Assets.SoundFXAsset;
using EvilTeleportDynamicAsset = EvilHop.Assets.TeleportDynamicAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.AssetEditors;

public class PropertyChangeBatchingTests
{
    [Fact]
    public void DropSelectedAssets_StackedPositionableAssets_FiresPerHostRendererNotificationsInAscendingYOrder()
    {
        var editor = new BatchedEditorHarness("stacked");
        var heights = new[] { 30f, 10f, 50f, 20f, 40f };
        var hosts = new List<AssetHost>();
        var renderedYByAssetId = new Dictionary<uint, float>();
        var rendererOrder = new List<uint>();

        for (int i = 0; i < heights.Length; i++)
        {
            uint id = 0x61000001u + (uint)i;
            var marker = new EvilMarkerAsset
            {
                Id = new EvilAssetId(id),
                Name = $"STACK_MRKR_{i}",
                Position = new NumVector3(0f, heights[i], 0f)
            };
            var host = editor.AddEvilHopHost(marker);
            hosts.Add(host);
            renderedYByAssetId[id] = heights[i];

            // Simulate AssetRenderer.Subscriptions immediately recalculating transforms on AssetPropertyChanged
            host.AssetPropertyChanged += _ =>
            {
                rendererOrder.Add(id);
                renderedYByAssetId[id] = marker.Position.Y;
            };
        }

        editor.SelectedHosts.AddRange(hosts);

        // Stacked raycast: each asset lands 2 units above the highest already-dropped rendered asset below it.
        var raycast = new FakeRaycastProvider((ray, ignoreId) =>
        {
            float floorY = 0f;
            foreach (var (otherId, otherY) in renderedYByAssetId)
            {
                if (otherId != ignoreId && otherY < ray.Position.Y)
                    floorY = Math.Max(floorY, otherY + 2f);
            }
            return new Vector3(ray.Position.X, floorY, ray.Position.Z);
        });

        var undoHost = new RecordingUndoTransactionHost(host => editor.ContainsHost(host) ? editor : null);
        editor.UndoHost = undoHost;

        int invalidateCalls = 0;
        ArchiveEditorManager.DropSelectedAssets(
            [editor],
            e => e.BeginPropertyChangeBatch(),
            e => e.SelectedHosts,
            selected => AssetTransformer.DropAssets(raycast, undoHost, selected),
            () => invalidateCalls++);

        // Sorted by initial Y ascending: 10 (id+1), 20 (id+3), 30 (id+0), 40 (id+4), 50 (id+2)
        uint[] expectedOrder = [0x61000002u, 0x61000004u, 0x61000001u, 0x61000005u, 0x61000003u];
        Assert.Equal(expectedOrder, rendererOrder);

        // Verify stacked landing heights (0, 2, 4, 6, 8) prove renderer updated before each subsequent raycast
        for (int i = 0; i < expectedOrder.Length; i++)
            Assert.Equal(i * 2f, renderedYByAssetId[expectedOrder[i]]);

        Assert.Equal(5, editor.UndoFlushCount);
        Assert.Equal(1, editor.TransformScanCount);
        Assert.Equal(5, editor.TransformScanHostVisits);
        Assert.Equal(1, editor.ListViewBatchUpdateCount);
        Assert.Equal(5, editor.LastListViewUpdatedHostCount);
        Assert.Equal(1, editor.ArchiveStateChangedCount);
        Assert.Equal(1, invalidateCalls);
    }

    [Fact]
    public void DropSelectedAssets_CoalescesTransformScanListViewAndStateNotificationsToOncePerAffectedEditor()
    {
        const int totalHosts = 200;
        const int dropCount = 50;

        var affectedEditor = CreateSyntheticEditor("affected", totalHosts, out var markerHosts, out _, out _);
        var untouchedEditor = CreateSyntheticEditor("untouched", 25, out _, out _, out _);

        affectedEditor.SelectedHosts.AddRange(markerHosts.Take(dropCount));

        var raycast = new FakeRaycastProvider((ray, _) => new Vector3(ray.Position.X, 1.5f, ray.Position.Z));
        var undoHost = new RecordingUndoTransactionHost(host =>
            affectedEditor.ContainsHost(host) ? affectedEditor :
            untouchedEditor.ContainsHost(host) ? untouchedEditor : null);
        affectedEditor.UndoHost = undoHost;
        untouchedEditor.UndoHost = undoHost;

        ArchiveEditorManager.DropSelectedAssets(
            [affectedEditor, untouchedEditor],
            e => e.BeginPropertyChangeBatch(),
            e => e.SelectedHosts,
            selected => AssetTransformer.DropAssets(raycast, undoHost, selected));

        Assert.Equal(dropCount, affectedEditor.UndoFlushCount);
        Assert.Equal(1, affectedEditor.TransformScanCount);
        Assert.Equal(totalHosts, affectedEditor.TransformScanHostVisits);
        Assert.Equal(1, affectedEditor.ListViewBatchUpdateCount);
        Assert.Equal(dropCount, affectedEditor.LastListViewUpdatedHostCount);
        Assert.Equal(1, affectedEditor.ArchiveStateChangedCount);

        // Untouched open editor must perform zero refresh work on batch dispose
        Assert.Equal(0, untouchedEditor.UndoFlushCount);
        Assert.Equal(0, untouchedEditor.TransformScanCount);
        Assert.Equal(0, untouchedEditor.TransformScanHostVisits);
        Assert.Equal(0, untouchedEditor.ListViewBatchUpdateCount);
        Assert.Equal(0, untouchedEditor.ArchiveStateChangedCount);
    }

    [Fact]
    public void DropSelectedAssets_CrossArchiveEvilHopTeleport_FlushesUndoInTransactionsAndCoalescesBothEditors()
    {
        var teleportEditor = new BatchedEditorHarness("teleport_archive");
        var markerEditor = new BatchedEditorHarness("marker_archive");

        const int pairCount = 12;
        var markers = new List<EvilMarkerAsset>(pairCount);
        var markerHosts = new List<AssetHost>(pairCount);
        var teleportHosts = new List<AssetHost>(pairCount);

        for (int i = 0; i < pairCount; i++)
        {
            uint markerId = 0x62000001u + (uint)i;
            uint teleportId = 0x63000001u + (uint)i;
            uint sfxId = 0x64000001u + (uint)i;

            var marker = new EvilMarkerAsset
            {
                Id = new EvilAssetId(markerId),
                Name = $"CROSS_MRKR_{i}",
                Position = new NumVector3(i * 3f, 20f + i, 0f)
            };
            var markerHost = markerEditor.AddEvilHopHost(marker);

            // Dependent positional SFX attached to the marker inside markerEditor
            var sfx = new EvilSoundFXAsset
            {
                Id = new EvilAssetId(sfxId),
                Name = $"CROSS_SFX_{i}",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new EvilAssetId(markerId)
            };
            markerEditor.AddEvilHopHost(sfx);

            var teleport = new EvilTeleportDynamicAsset
            {
                Id = new EvilAssetId(teleportId),
                Name = $"CROSS_TP_{i}",
                MarkerId = new EvilAssetId(markerId)
            };
            var teleportHost = teleportEditor.AddEvilHopHost(teleport);

            EvilHopHostLookups.SetMarkerPositionLookup(teleportHost, id => id == markerId ? marker.Position : null);
            EvilHopHostLookups.SetMarkerPositionWriter(teleportHost, (id, pos) =>
                id == markerId && EvilHopHostLookups.TryWriteMarkerPosition(markerHost, pos));
            EvilHopHostLookups.SetMarkerHostLookup(teleportHost, id => id == markerId ? markerHost : null);

            markers.Add(marker);
            markerHosts.Add(markerHost);
            teleportHosts.Add(teleportHost);
        }

        teleportEditor.SelectedHosts.AddRange(teleportHosts);

        var undoHost = new RecordingUndoTransactionHost(host =>
            teleportEditor.ContainsHost(host) ? teleportEditor :
            markerEditor.ContainsHost(host) ? markerEditor : null);
        teleportEditor.UndoHost = undoHost;
        markerEditor.UndoHost = undoHost;

        var raycast = new FakeRaycastProvider((ray, _) => new Vector3(ray.Position.X, 2.25f, ray.Position.Z));

        ArchiveEditorManager.DropSelectedAssets(
            [teleportEditor, markerEditor],
            e => e.BeginPropertyChangeBatch(),
            e => e.SelectedHosts,
            selected => AssetTransformer.DropAssets(raycast, undoHost, selected));

        // All markers moved to hit Y
        Assert.All(markers, m => Assert.Equal(2.25f, m.Position.Y));

        // Undo flushes must all have occurred inside active transactions for both editors
        Assert.Equal(pairCount, teleportEditor.UndoFlushCount);
        Assert.Equal(pairCount, markerEditor.UndoFlushCount);
        Assert.Equal(0, teleportEditor.UndoFlushesOutsideTransaction);
        Assert.Equal(0, markerEditor.UndoFlushesOutsideTransaction);

        // Both editors coalesce to exactly 1 scan, 1 ListView batch update, and 1 ArchiveStateChanged
        Assert.Equal(1, teleportEditor.TransformScanCount);
        Assert.Equal(pairCount, teleportEditor.TransformScanHostVisits);
        Assert.Equal(1, teleportEditor.ListViewBatchUpdateCount);
        Assert.Equal(pairCount, teleportEditor.LastListViewUpdatedHostCount);
        Assert.Equal(1, teleportEditor.ArchiveStateChangedCount);

        Assert.Equal(1, markerEditor.TransformScanCount);
        Assert.Equal(pairCount * 2, markerEditor.TransformScanHostVisits); // markers + attached SFX
        Assert.Equal(pairCount, markerEditor.LastDependentTransformCount); // all attached SFX discovered in 1 scan
        Assert.Equal(1, markerEditor.ListViewBatchUpdateCount);
        Assert.Equal(pairCount, markerEditor.LastListViewUpdatedHostCount);
        Assert.Equal(1, markerEditor.ArchiveStateChangedCount);
    }

    [Fact]
    public void BeginPropertyChangeBatch_NestedScopesIdempotentDisposeAndExceptionFlush()
    {
        var editor = new BatchedEditorHarness("nested");
        var hostA = editor.AddEvilHopHost(new EvilMarkerAsset
        {
            Id = new EvilAssetId(0x65000001u),
            Name = "NESTED_A",
            Position = new NumVector3(0f, 10f, 0f)
        });
        var hostB = editor.AddEvilHopHost(new EvilMarkerAsset
        {
            Id = new EvilAssetId(0x65000002u),
            Name = "NESTED_B",
            Position = new NumVector3(0f, 20f, 0f)
        });

        var outer = editor.BeginPropertyChangeBatch();
        var inner = editor.BeginPropertyChangeBatch();

        Assert.Equal(2, editor.BatchCoordinator.BatchDepth);
        hostA.NotifyAssetChanged(false);
        Assert.Equal(0, editor.TransformScanCount);
        Assert.Equal(0, editor.ArchiveStateChangedCount);

        // Disposing inner scope must not flush; disposing twice must be idempotent
        inner.Dispose();
        Assert.Equal(1, editor.BatchCoordinator.BatchDepth);
        Assert.Equal(0, editor.TransformScanCount);

        inner.Dispose();
        Assert.Equal(1, editor.BatchCoordinator.BatchDepth);
        Assert.Equal(0, editor.TransformScanCount);

        // Duplicate notification on hostA + new hostB inside outer scope
        hostA.NotifyAssetChanged(false);
        hostB.NotifyAssetChanged(false);
        Assert.Equal(0, editor.TransformScanCount);

        // Outermost dispose flushes once with deduplicated hosts
        outer.Dispose();
        Assert.False(editor.BatchCoordinator.IsBatchActive);
        Assert.Equal(0, editor.BatchCoordinator.BatchDepth);
        Assert.Equal(1, editor.TransformScanCount);
        Assert.Equal(1, editor.ListViewBatchUpdateCount);
        Assert.Equal(2, editor.LastListViewUpdatedHostCount);
        Assert.Equal(1, editor.ArchiveStateChangedCount);

        // Disposing outer again is idempotent
        outer.Dispose();
        Assert.Equal(1, editor.TransformScanCount);
        Assert.Equal(1, editor.ArchiveStateChangedCount);

        // Exception mid-drop still flushes hosts mutated before the error
        editor.ResetCounters();
        var hostC = editor.AddEvilHopHost(new EvilMarkerAsset
        {
            Id = new EvilAssetId(0x65000003u),
            Name = "NESTED_C",
            Position = new NumVector3(0f, 30f, 0f)
        });
        editor.SelectedHosts.AddRange([hostA, hostB, hostC]);

        int raycastCalls = 0;
        var throwingRaycast = new FakeRaycastProvider((ray, _) =>
        {
            raycastCalls++;
            if (raycastCalls == 3)
                throw new InvalidOperationException("Simulated raycast failure");
            return new Vector3(ray.Position.X, 0f, ray.Position.Z);
        });
        var undoHost = new RecordingUndoTransactionHost(h => editor.ContainsHost(h) ? editor : null);
        editor.UndoHost = undoHost;

        int invalidateCalls = 0;
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ArchiveEditorManager.DropSelectedAssets(
                [editor],
                e => e.BeginPropertyChangeBatch(),
                e => e.SelectedHosts,
                selected => AssetTransformer.DropAssets(throwingRaycast, undoHost, selected),
                () => invalidateCalls++));

        Assert.Equal("Simulated raycast failure", ex.Message);
        Assert.Equal(0, invalidateCalls);
        Assert.False(editor.BatchCoordinator.IsBatchActive);
        Assert.Equal(2, editor.UndoFlushCount);
        Assert.Equal(1, editor.TransformScanCount);
        Assert.Equal(1, editor.ListViewBatchUpdateCount);
        Assert.Equal(2, editor.LastListViewUpdatedHostCount);
        Assert.Equal(1, editor.ArchiveStateChangedCount);
    }

    [Fact]
    public void ApplyHeaderEditRecord_ReplaceReferences_CoalescesRefreshesPerTargetArchive()
    {
        var editor = new BatchedEditorHarness("replace_refs");
        const uint oldMarkerId = 0x66000001u;
        const uint newMarkerId = 0x66009999u;
        const int referenceHostCount = 25;

        var markerHost = editor.AddEvilHopHost(new EvilMarkerAsset
        {
            Id = new EvilAssetId(oldMarkerId),
            Name = "OLD_MARKER",
            Position = new NumVector3(1f, 2f, 3f)
        });

        var teleports = new List<EvilTeleportDynamicAsset>(referenceHostCount);
        for (int i = 0; i < referenceHostCount; i++)
        {
            var tp = new EvilTeleportDynamicAsset
            {
                Id = new EvilAssetId(0x66001000u + (uint)i),
                Name = $"REF_TP_{i}",
                MarkerId = new EvilAssetId(oldMarkerId)
            };
            editor.AddEvilHopHost(tp);
            teleports.Add(tp);
        }

        int layerIndex = editor.Archive.GetLayerFromAssetID(oldMarkerId);
        AssetRecord renamedRecord = markerHost.ToAssetRecord(editor.Archive.Game, editor.Archive.Platform) with
        {
            AssetID = newMarkerId,
            AssetName = "NEW_MARKER"
        };

        editor.ResetCounters();

        AssetHost replaced = ArchiveEditor.ApplyHeaderEditRecord(
            editor.Archive,
            oldMarkerId,
            layerIndex,
            renamedRecord,
            updateReferences: true,
            referenceArchives: [editor.Archive],
            beginPropertyChangeBatchForArchive: target => ReferenceEquals(target, editor.Archive)
                ? editor.BeginPropertyChangeBatch()
                : null);

        Assert.Equal(newMarkerId, replaced.AssetID);
        Assert.All(teleports, tp => Assert.Equal(newMarkerId, tp.MarkerId.Value));
        Assert.Equal(referenceHostCount, editor.UndoFlushCount);
        Assert.Equal(1, editor.ListViewBatchUpdateCount);
        Assert.Equal(referenceHostCount, editor.LastListViewUpdatedHostCount);
        Assert.Equal(1, editor.ArchiveStateChangedCount);
    }

    public sealed record DropAssetsBatchBenchmarkReport(
        int TotalHosts,
        int DropCount,
        int UnbatchedScans,
        int BatchedScans,
        long UnbatchedHostVisits,
        long BatchedHostVisits,
        int UnbatchedStateNotifications,
        int BatchedStateNotifications,
        double UnbatchedMedianMs,
        double BatchedMedianMs,
        long UnbatchedMedianAllocatedBytes,
        long BatchedMedianAllocatedBytes);

    public static DropAssetsBatchBenchmarkReport RunDropAssetsBenchmark(
        int totalHosts = 2000,
        int dropCount = 400,
        int warmupRuns = 2,
        int measuredRuns = 5)
    {
        var unbatchedTimes = new List<double>(measuredRuns);
        var unbatchedAllocs = new List<long>(measuredRuns);
        var batchedTimes = new List<double>(measuredRuns);
        var batchedAllocs = new List<long>(measuredRuns);

        int unbatchedScans = 0, batchedScans = 0;
        long unbatchedVisits = 0, batchedVisits = 0;
        int unbatchedNotifications = 0, batchedNotifications = 0;

        for (int run = 0; run < warmupRuns + measuredRuns; run++)
        {
            var unbatchedEditor = CreateSyntheticEditor("bench_unbatched", totalHosts, out var unbatchedMarkers, out _, out _);
            unbatchedEditor.SelectedHosts.AddRange(unbatchedMarkers.Take(dropCount));
            var unbatchedRaycast = new FakeRaycastProvider((ray, _) => new Vector3(ray.Position.X, 0f, ray.Position.Z));
            var unbatchedUndo = new RecordingUndoTransactionHost(h => unbatchedEditor.ContainsHost(h) ? unbatchedEditor : null);
            unbatchedEditor.UndoHost = unbatchedUndo;

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            AssetTransformer.DropAssets(unbatchedRaycast, unbatchedUndo, unbatchedEditor.SelectedHosts);
            sw.Stop();
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();

            if (run >= warmupRuns)
            {
                unbatchedTimes.Add(sw.Elapsed.TotalMilliseconds);
                unbatchedAllocs.Add(allocAfter - allocBefore);
                unbatchedScans = unbatchedEditor.TransformScanCount;
                unbatchedVisits = unbatchedEditor.TransformScanHostVisits;
                unbatchedNotifications = unbatchedEditor.ArchiveStateChangedCount;
            }

            var batchedEditor = CreateSyntheticEditor("bench_batched", totalHosts, out var batchedMarkers, out _, out _);
            batchedEditor.SelectedHosts.AddRange(batchedMarkers.Take(dropCount));
            var batchedRaycast = new FakeRaycastProvider((ray, _) => new Vector3(ray.Position.X, 0f, ray.Position.Z));
            var batchedUndo = new RecordingUndoTransactionHost(h => batchedEditor.ContainsHost(h) ? batchedEditor : null);
            batchedEditor.UndoHost = batchedUndo;

            allocBefore = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            ArchiveEditorManager.DropSelectedAssets(
                [batchedEditor],
                e => e.BeginPropertyChangeBatch(),
                e => e.SelectedHosts,
                selected => AssetTransformer.DropAssets(batchedRaycast, batchedUndo, selected));
            sw.Stop();
            allocAfter = GC.GetAllocatedBytesForCurrentThread();

            if (run >= warmupRuns)
            {
                batchedTimes.Add(sw.Elapsed.TotalMilliseconds);
                batchedAllocs.Add(allocAfter - allocBefore);
                batchedScans = batchedEditor.TransformScanCount;
                batchedVisits = batchedEditor.TransformScanHostVisits;
                batchedNotifications = batchedEditor.ArchiveStateChangedCount;
            }
        }

        unbatchedTimes.Sort();
        unbatchedAllocs.Sort();
        batchedTimes.Sort();
        batchedAllocs.Sort();
        int mid = measuredRuns / 2;

        return new DropAssetsBatchBenchmarkReport(
            TotalHosts: totalHosts,
            DropCount: dropCount,
            UnbatchedScans: unbatchedScans,
            BatchedScans: batchedScans,
            UnbatchedHostVisits: unbatchedVisits,
            BatchedHostVisits: batchedVisits,
            UnbatchedStateNotifications: unbatchedNotifications,
            BatchedStateNotifications: batchedNotifications,
            UnbatchedMedianMs: unbatchedTimes[mid],
            BatchedMedianMs: batchedTimes[mid],
            UnbatchedMedianAllocatedBytes: unbatchedAllocs[mid],
            BatchedMedianAllocatedBytes: batchedAllocs[mid]);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void DropAssetsBatchBenchmark_EnforcesDeterministicBatchingInvariants()
    {
        DropAssetsBatchBenchmarkReport report = RunDropAssetsBenchmark();

        Assert.Equal(400, report.UnbatchedScans);
        Assert.Equal(1, report.BatchedScans);
        Assert.True(report.BatchedHostVisits < report.UnbatchedHostVisits);
        Assert.Equal(1, report.BatchedStateNotifications);
        Assert.True(report.BatchedStateNotifications < report.UnbatchedStateNotifications);
    }

    private static BatchedEditorHarness CreateSyntheticEditor(
        string name,
        int totalHosts,
        out List<AssetHost> markerHosts,
        out List<AssetHost> sfxHosts,
        out List<AssetHost> teleportHosts)
    {
        var editor = new BatchedEditorHarness(name);
        int markerCount = (int)(totalHosts * 0.70);
        int sfxCount = (int)(totalHosts * 0.20);
        int teleportCount = totalHosts - markerCount - sfxCount;

        markerHosts = new List<AssetHost>(markerCount);
        sfxHosts = new List<AssetHost>(sfxCount);
        teleportHosts = new List<AssetHost>(teleportCount);

        for (int i = 0; i < markerCount; i++)
        {
            uint id = 0x70000001u + (uint)i;
            var marker = new EvilMarkerAsset
            {
                Id = new EvilAssetId(id),
                Name = $"{name}_MRKR_{i:D4}",
                Position = new NumVector3(i * 2f, 10f + (i % 50), 0f)
            };
            markerHosts.Add(editor.AddEvilHopHost(marker));
        }

        for (int i = 0; i < sfxCount; i++)
        {
            uint id = 0x71000001u + (uint)i;
            uint attachId = markerHosts[i % markerCount].AssetID;
            var sfx = new EvilSoundFXAsset
            {
                Id = new EvilAssetId(id),
                Name = $"{name}_SFX_{i:D4}",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new EvilAssetId(attachId)
            };
            sfxHosts.Add(editor.AddEvilHopHost(sfx));
        }

        for (int i = 0; i < teleportCount; i++)
        {
            uint id = 0x72000001u + (uint)i;
            uint targetMarkerId = markerHosts[i % markerCount].AssetID;
            var tp = new EvilTeleportDynamicAsset
            {
                Id = new EvilAssetId(id),
                Name = $"{name}_TP_{i:D4}",
                MarkerId = new EvilAssetId(targetMarkerId)
            };
            teleportHosts.Add(editor.AddEvilHopHost(tp));
        }

        return editor;
    }

    private sealed class BatchedEditorHarness
    {
        private readonly int layerIndex;
        private readonly Dictionary<AssetHost, Action> subscriptions = new(ReferenceEqualityComparer.Instance);

        public Archive Archive { get; }
        public AssetPropertyChangeBatchCoordinator BatchCoordinator { get; } = new();
        public List<AssetHost> SelectedHosts { get; } = [];
        public RecordingUndoTransactionHost UndoHost { get; set; }

        public int UndoFlushCount { get; private set; }
        public int UndoFlushesOutsideTransaction { get; private set; }
        public int TransformScanCount { get; private set; }
        public long TransformScanHostVisits { get; private set; }
        public int LastDependentTransformCount { get; private set; }
        public int ListViewBatchUpdateCount { get; private set; }
        public int LastListViewUpdatedHostCount { get; private set; }
        public int ArchiveStateChangedCount { get; private set; }

        public BatchedEditorHarness(string name)
        {
            Archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, name, false, false, false);
            layerIndex = Archive.AddLayer();
        }

        public AssetHost AddEvilHopHost(EvilHop.Assets.Asset asset)
        {
            var host = AssetHost.FromEvilHop(asset, Archive.Game, Archive.Platform);
            Archive.AddNewAssetHost(host, layerIndex);
            ArchiveEditor.TrackHostPropertySubscription(subscriptions, host, OnAssetPropertyChanged);
            return host;
        }

        public bool ContainsHost(AssetHost host) =>
            host != null && Archive.TryGetHost(host.AssetID, out var found) && ReferenceEquals(found, host);

        public IDisposable BeginPropertyChangeBatch() =>
            BatchCoordinator.BeginBatch(FlushCoalescedPropertyChanges);

        public void ResetCounters()
        {
            UndoFlushCount = 0;
            UndoFlushesOutsideTransaction = 0;
            TransformScanCount = 0;
            TransformScanHostVisits = 0;
            LastDependentTransformCount = 0;
            ListViewBatchUpdateCount = 0;
            LastListViewUpdatedHostCount = 0;
            ArchiveStateChangedCount = 0;
        }

        private void OnAssetPropertyChanged(AssetHost host, bool hard)
        {
            if (host == null)
                return;

            UndoFlushCount++;
            if (UndoHost != null && !UndoHost.IsTransactionActive(this))
                UndoFlushesOutsideTransaction++;

            if (BatchCoordinator.TryRecord(host))
                return;

            var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
            if (adapter != null && adapter.IsPositionable)
            {
                var movedAssetIDs = new HashSet<uint> { host.AssetID };
                var movedMarkerIDs = adapter.IsMarker ? new HashSet<uint> { host.AssetID } : new HashSet<uint>();
                RefreshReferencedTransformMatrices(movedAssetIDs, movedMarkerIDs);
            }

            ListViewBatchUpdateCount++;
            LastListViewUpdatedHostCount = 1;
            ArchiveStateChangedCount++;
        }

        private void FlushCoalescedPropertyChanges(
            IReadOnlyCollection<AssetHost> updatedHosts,
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs)
        {
            if (updatedHosts == null || updatedHosts.Count == 0)
                return;

            if (movedAssetIDs != null && movedAssetIDs.Count > 0)
                RefreshReferencedTransformMatrices(movedAssetIDs, movedMarkerIDs);

            ListViewBatchUpdateCount++;
            LastListViewUpdatedHostCount = updatedHosts.Count;
            ArchiveStateChangedCount++;
        }

        private void RefreshReferencedTransformMatrices(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs)
        {
            TransformScanCount++;
            var dependents = new List<AssetHost>();
            var countingHosts = new CountingEnumerable<AssetHost>(Archive.Hosts);
            GizmoTransformMath.CollectReferencedTransformHosts(countingHosts, movedAssetIDs, movedMarkerIDs, dependents);
            TransformScanHostVisits += countingHosts.Visits;
            LastDependentTransformCount = dependents.Count;
        }
    }

    private sealed class CountingEnumerable<T>(IEnumerable<T> source) : IEnumerable<T>
    {
        public long Visits { get; private set; }

        public IEnumerator<T> GetEnumerator()
        {
            foreach (var item in source)
            {
                Visits++;
                yield return item;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class FakeRaycastProvider(Func<Ray, uint, Vector3> handler) : IRaycastProvider
    {
        public Vector3 GetRayIntersectionPosition(Ray ray, uint ignoreAssetID) => handler(ray, ignoreAssetID);
    }

    private sealed class RecordingUndoTransactionHost(Func<AssetHost, object> hostOwnerResolver) : IUndoTransactionHost
    {
        private readonly HashSet<object> activeOwners = [];

        public bool IsTransactionActive(object owner) => owner != null && activeOwners.Contains(owner);

        public object GetTransactionOwner(Asset asset) => null;

        public object GetTransactionOwner(AssetHost host) => hostOwnerResolver(host);

        public void BeginTransaction(object owner)
        {
            if (owner != null)
                activeOwners.Add(owner);
        }

        public void EndTransaction(object owner)
        {
            if (owner != null)
                activeOwners.Remove(owner);
        }

        public void AddActionToTransaction(object owner, IReversibleAction action)
        {
        }
    }
}
