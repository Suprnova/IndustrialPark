using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.Archives;

public class ArchiveWorkspaceMutationCoordinatorTests(ITestOutputHelper output)
{
    private static Archive CreateArchive(Platform platform = Platform.GameCube) =>
        new(platform, GameVersion.BFBB, DateTime.UtcNow, "", true, false);

    private static AssetHost AddTestHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var record = new AssetRecord(name, new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
        return archive.ImportAssetHosts([record], layer, overwrite: true)[0];
    }

    private sealed class FakeEditor(Archive archive = null, bool isBusy = false)
    {
        public Archive Archive { get; } = archive;
        public bool IsBusy { get; set; } = isBusy;
        public List<AssetHost> Selected { get; } = [];
        public List<IReadOnlyList<uint>> DeletedBatches { get; } = [];
        public int TransactionCount { get; set; }
        public int PasteCount { get; set; }
        public int ClearSelectionCount { get; set; }
        public List<AssetHost> EditedHeaders { get; } = [];
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    [Fact]
    public void BuildClipboardForHosts_SkipsNullAndUnresolvedHosts()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(archive, "CLIP_1");
            AssetHost unresolved = AssetHost.FromEvilHop(
                new EvilHop.Assets.MarkerAsset { Name = "CLIP_ORPHAN" },
                GameVersion.BFBB,
                Platform.GameCube);

            List<AssetClipboard> clipboard = ArchiveWorkspaceMutationCoordinator.BuildClipboardForHosts(
                [null, h1, unresolved],
                host => ReferenceEquals(host, h1) ? archive : null,
                a => a.Platform,
                a => a.GetSoundData);

            AssetClipboard entry = Assert.Single(clipboard);
            Assert.Equal(h1.AssetID, entry.AHDR.assetID);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void TryWriteClipboardPayload_AndPasteToTargetEditor_HandleSuccessAndBusyTarget()
    {
        var record = new AssetRecord("CLIP_WRITE", new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
        var clip = new AssetClipboard(record, null, null, GameVersion.BFBB);

        string payload = null;
        Assert.True(ArchiveWorkspaceMutationCoordinator.TryWriteClipboardPayload([clip], out string err, text => payload = text));
        Assert.Null(err);
        Assert.Contains("CLIP_WRITE", payload);

        var busy = new FakeEditor(isBusy: true);
        bool warned = false;
        Assert.False(ArchiveWorkspaceMutationCoordinator.PasteToTargetEditor(() => busy, e => e.PasteCount++, () => warned = true, e => e.IsBusy));
        Assert.False(warned);
        Assert.Equal(0, busy.PasteCount);

        var idle = new FakeEditor();
        Assert.True(ArchiveWorkspaceMutationCoordinator.PasteToTargetEditor(() => idle, e => e.PasteCount++, () => warned = true, e => e.IsBusy));
        Assert.Equal(1, idle.PasteCount);
    }

    [Fact]
    public void OpenHeaderEditor_SelectsFirstIdleEditorWithSelectedHost()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(archive, "HDR_1");
            AssetHost h2 = AddTestHost(archive, "HDR_2");
            var busy = new FakeEditor(archive, isBusy: true);
            busy.Selected.Add(h1);
            var idle = new FakeEditor(archive, isBusy: false);
            idle.Selected.Add(h2);

            bool opened = ArchiveWorkspaceMutationCoordinator.OpenHeaderEditor(
                [busy, idle],
                e => e.Selected.Count > 0,
                e => e.Selected,
                (e, host) => e.EditedHeaders.Add(host),
                e => e.IsBusy);

            Assert.True(opened);
            Assert.Empty(busy.EditedHeaders);
            Assert.Same(h2, Assert.Single(idle.EditedHeaders));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void DeleteHosts_DeduplicatesIdsPerArchiveAndSkipsBusyEditors()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "DEL_1");
            AssetHost h2 = AddTestHost(a1, "DEL_2");
            AssetHost h3 = AddTestHost(a2, "DEL_3");
            var e1 = new FakeEditor(a1, isBusy: false);
            var e2 = new FakeEditor(a2, isBusy: true);

            ArchiveWorkspaceMutationCoordinator.DeleteHosts(
                [null, h1, h3, h2, h1],
                host => ReferenceEquals(host, h3) ? e2 : e1,
                e => { e.TransactionCount++; return new ActionDisposable(() => { }); },
                (e, ids) => e.DeletedBatches.Add(ids),
                e => e.IsBusy);

            Assert.Equal(1, e1.TransactionCount);
            Assert.Equal(0, e2.TransactionCount);
            Assert.Equal([h1.AssetID, h2.AssetID], Assert.Single(e1.DeletedBatches));
            Assert.Empty(e2.DeletedBatches);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void DropSelectedAssets_DisposesInReverseOrderAndAggregatesMultipleDisposeFailures()
    {
        var e1 = new FakeEditor();
        var e2 = new FakeEditor();
        var disposeOrder = new List<string>();

        ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(
            [e1, e2],
            e => new ActionDisposable(() => disposeOrder.Add(ReferenceEquals(e, e1) ? "e1" : "e2")),
            e => e.Selected,
            _ => { });

        Assert.Equal(["e2", "e1"], disposeOrder);

        var agg = Assert.Throws<AggregateException>((Action)(() =>
            ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(
                [e1, e2],
                e => new ActionDisposable(() => throw new InvalidOperationException(ReferenceEquals(e, e1) ? "err1" : "err2")),
                e => e.Selected,
                _ => { })));

        Assert.Equal(2, agg.InnerExceptions.Count);
    }

    [Fact]
    public void PlaceTemplatesAt_ValidatesInputsAndClearsOnlyNonTargetIdleEditors()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        var a3 = CreateArchive();
        try
        {
            AssetHost placedHost = AddTestHost(a1, "PLACED_MRKR");
            var target = new FakeEditor(a1);
            var otherIdle = new FakeEditor(a2);
            var otherBusy = new FakeEditor(a3, isBusy: true);

            Assert.False(ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
                [target], AssetTemplate.Null, [Vector3.Zero], () => target, () => { },
                (_, _, _) => [placedHost], e => e.Archive != null, e => e.ClearSelectionCount++));

            Assert.False(ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
                [target], AssetTemplate.Marker, [], () => target, () => { },
                (_, _, _) => [placedHost], e => e.Archive != null, e => e.ClearSelectionCount++));

            bool placed = ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
                [target, otherIdle, otherBusy],
                AssetTemplate.Marker,
                [new Vector3(1, 2, 3)],
                () => target,
                () => { },
                (_, _, _) => [placedHost],
                e => e.Archive != null,
                e => e.ClearSelectionCount++,
                e => e.IsBusy);

            Assert.True(placed);
            Assert.Equal(0, target.ClearSelectionCount);
            Assert.Equal(1, otherIdle.ClearSelectionCount);
            Assert.Equal(0, otherBusy.ClearSelectionCount);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
            a3.Dispose();
        }
    }

    [Fact]
    public void BuildClipboardForHosts_BatchesPerArchiveAndPreservesInterleavedOrder()
    {
        var a1 = CreateArchive(Platform.GameCube);
        var a2 = CreateArchive(Platform.PlayStation2);
        try
        {
            AssetHost a1_1 = AddTestHost(a1, "INT_A1_1");
            AssetHost a1_2 = AddTestHost(a1, "INT_A1_2");
            AssetHost a1_3 = AddTestHost(a1, "INT_A1_3");
            AssetHost a2_1 = AddTestHost(a2, "INT_A2_1");
            AssetHost a2_2 = AddTestHost(a2, "INT_A2_2");
            AssetHost orphan = AssetHost.FromEvilHop(
                new EvilHop.Assets.MarkerAsset { Name = "INT_ORPHAN" },
                GameVersion.BFBB,
                Platform.GameCube);

            var ownerMap = new Dictionary<AssetHost, Archive>(ReferenceEqualityComparer.Instance)
            {
                [a1_1] = a1,
                [a1_2] = a1,
                [a1_3] = a1,
                [a2_1] = a2,
                [a2_2] = a2,
            };

            int platformCalls = 0;
            int soundProviderCalls = 0;

            List<AssetClipboard> clipboard = ArchiveWorkspaceMutationCoordinator.BuildClipboardForHosts(
                [a1_1, a2_1, null, a1_2, orphan, a2_2, a1_3, a1_1],
                host => ownerMap.GetValueOrDefault(host),
                a => { platformCalls++; return a.Platform; },
                a => { soundProviderCalls++; return a.GetSoundData; });

            Assert.Equal(
                [a1_1.AssetID, a2_1.AssetID, a1_2.AssetID, a2_2.AssetID, a1_3.AssetID, a1_1.AssetID],
                clipboard.Select(c => c.AHDR.assetID).ToArray());
            Assert.Equal(2, platformCalls);
            Assert.Equal(2, soundProviderCalls);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void BuildClipboardForSelectedEditors_PreservesMultiArchiveParityAndRespectsGuards()
    {
        var a1 = CreateArchive(Platform.GameCube);
        var a2 = CreateArchive(Platform.PlayStation2);
        var a3 = CreateArchive(Platform.Xbox);
        var busyArchive = CreateArchive(Platform.GameCube);
        var emptyArchive = CreateArchive(Platform.GameCube);
        try
        {
            AssetHost h1 = AddTestHost(a1, "SEL_A1_1");
            AssetHost h2 = AddTestHost(a1, "SEL_A1_2");
            AssetHost h3 = AddTestHost(a2, "SEL_A2_1");
            AssetHost h4 = AddTestHost(a3, "SEL_A3_1");
            AssetHost h5 = AddTestHost(a3, "SEL_A3_2");
            AssetHost busyHost = AddTestHost(busyArchive, "SEL_BUSY");

            var e1 = new FakeEditor(a1);
            e1.Selected.AddRange([h1, null, h2]);

            var eBusy = new FakeEditor(busyArchive, isBusy: true);
            eBusy.Selected.Add(busyHost);

            var eNoArchive = new FakeEditor(archive: null);
            eNoArchive.Selected.Add(h1);

            var eEmpty = new FakeEditor(emptyArchive);

            var e2 = new FakeEditor(a2);
            e2.Selected.Add(h3);

            var e3 = new FakeEditor(a3);
            e3.Selected.AddRange([h4, h5]);

            int platformCalls = 0;
            int soundProviderCalls = 0;
            int fallbackLookups = 0;

            List<AssetClipboard> clipboard = ArchiveEditorManager.BuildClipboardForSelectedEditors(
                [null, e1, eBusy, eNoArchive, eEmpty, e2, e3],
                e => e.Archive,
                e => e.Selected,
                a => { platformCalls++; return a.Platform; },
                a => { soundProviderCalls++; return a.GetSoundData; },
                e => e.IsBusy,
                expandHierarchy: null,
                resolveFallbackArchive: _ => { fallbackLookups++; return null; });

            Assert.Equal(
                [h1.AssetID, h2.AssetID, h3.AssetID, h4.AssetID, h5.AssetID],
                clipboard.Select(c => c.AHDR.assetID).ToArray());
            Assert.Equal(
                [h1.AssetName, h2.AssetName, h3.AssetName, h4.AssetName, h5.AssetName],
                clipboard.Select(c => c.AHDR.assetName).ToArray());
            Assert.Equal(3, platformCalls);
            Assert.Equal(3, soundProviderCalls);
            Assert.Equal(0, fallbackLookups);

            Assert.Empty(ArchiveWorkspaceMutationCoordinator.BuildClipboardForSelectedEditors<FakeEditor, Archive>(
                null,
                e => e.Archive,
                e => e.Selected,
                a => a.Platform,
                a => a.GetSoundData));
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
            a3.Dispose();
            busyArchive.Dispose();
            emptyArchive.Dispose();
        }
    }

    [Fact]
    public void BuildClipboardForSelectedEditors_HandlesSharedArchiveAcrossNonAdjacentEditors()
    {
        var a1 = CreateArchive(Platform.GameCube);
        var a2 = CreateArchive(Platform.PlayStation2);
        try
        {
            AssetHost h1 = AddTestHost(a1, "SHR_A1_1");
            AssetHost h2 = AddTestHost(a1, "SHR_A1_2");
            AssetHost h3 = AddTestHost(a2, "SHR_A2_1");
            AssetHost h4 = AddTestHost(a1, "SHR_A1_3");

            var e1 = new FakeEditor(a1);
            e1.Selected.AddRange([h1, h2]);

            var e2 = new FakeEditor(a2);
            e2.Selected.Add(h3);

            var e3 = new FakeEditor(a1);
            e3.Selected.Add(h4);

            int platformCalls = 0;
            int soundProviderCalls = 0;

            List<AssetClipboard> clipboard = ArchiveWorkspaceMutationCoordinator.BuildClipboardForSelectedEditors(
                [e1, e2, e3],
                e => e.Archive,
                e => e.Selected,
                a => { platformCalls++; return a.Platform; },
                a => { soundProviderCalls++; return a.GetSoundData; });

            Assert.Equal(
                [h1.AssetID, h2.AssetID, h3.AssetID, h4.AssetID],
                clipboard.Select(c => c.AHDR.assetID).ToArray());
            Assert.Equal(2, platformCalls);
            Assert.Equal(2, soundProviderCalls);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void BuildClipboardForSelectedEditors_ExpandHierarchyPreIndexesSelectedOwnersAndUsesFallbackForDiscoveredHosts()
    {
        var a1 = CreateArchive(Platform.GameCube);
        var a2 = CreateArchive(Platform.PlayStation2);
        try
        {
            AssetHost h1 = AddTestHost(a1, "HIER_A1_ROOT");
            AssetHost h1Child = AddTestHost(a1, "HIER_A1_CHILD");
            AssetHost h2 = AddTestHost(a2, "HIER_A2_ROOT");
            AssetHost h2Child = AddTestHost(a2, "HIER_A2_CHILD");
            AssetHost orphan = AssetHost.FromEvilHop(
                new EvilHop.Assets.MarkerAsset { Name = "HIER_ORPHAN" },
                GameVersion.BFBB,
                Platform.GameCube);

            var e1 = new FakeEditor(a1);
            e1.Selected.Add(h1);
            var e2 = new FakeEditor(a2);
            e2.Selected.Add(h2);

            var fallbackHosts = new List<AssetHost>();
            int platformCalls = 0;
            int soundProviderCalls = 0;

            List<AssetClipboard> clipboard = ArchiveWorkspaceMutationCoordinator.BuildClipboardForSelectedEditors(
                [e1, e2],
                e => e.Archive,
                e => e.Selected,
                a => { platformCalls++; return a.Platform; },
                a => { soundProviderCalls++; return a.GetSoundData; },
                e => e.IsBusy,
                expandHierarchy: selected => [.. selected, h1Child, h2Child, orphan],
                resolveFallbackArchive: host =>
                {
                    fallbackHosts.Add(host);
                    if (ReferenceEquals(host, h1Child)) return a1;
                    if (ReferenceEquals(host, h2Child)) return a2;
                    return null;
                });

            Assert.Equal(
                [h1.AssetID, h2.AssetID, h1Child.AssetID, h2Child.AssetID],
                clipboard.Select(c => c.AHDR.assetID).ToArray());
            Assert.Equal(2, platformCalls);
            Assert.Equal(2, soundProviderCalls);
            Assert.Equal(3, fallbackHosts.Count);
            Assert.DoesNotContain(h1, fallbackHosts);
            Assert.DoesNotContain(h2, fallbackHosts);

            bool expandCalledWhenEmpty = false;
            var emptyEditor = new FakeEditor(a1);
            List<AssetClipboard> emptyClipboard = ArchiveWorkspaceMutationCoordinator.BuildClipboardForSelectedEditors(
                [emptyEditor],
                e => e.Archive,
                e => e.Selected,
                a => a.Platform,
                a => a.GetSoundData,
                e => e.IsBusy,
                expandHierarchy: selected => { expandCalledWhenEmpty = true; return selected; },
                resolveFallbackArchive: _ => a1);

            Assert.Empty(emptyClipboard);
            Assert.False(expandCalledWhenEmpty);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void BuildClipboardForSelectedEditors_BulkCopyEliminatesPerHostScans()
    {
        const int archiveCount = 6;
        const int totalHosts = 60;
        var archives = new List<Archive>(archiveCount);
        var editors = new List<FakeEditor>(archiveCount);

        try
        {
            for (int a = 0; a < archiveCount; a++)
            {
                var archive = CreateArchive(a % 2 == 0 ? Platform.GameCube : Platform.PlayStation2);
                archives.Add(archive);
                editors.Add(new FakeEditor(archive));
            }

            for (int i = 0; i < totalHosts; i++)
            {
                int archiveIndex = i % archiveCount;
                AssetHost host = AddTestHost(archives[archiveIndex], $"BULK_COPY_{i:D4}");
                editors[archiveIndex].Selected.Add(host);
            }

            List<AssetClipboard> legacyResult = RunLegacyPerHostCopy(editors, out int legacyScans, out int legacyPlatforms, out int legacySounds);
            List<AssetClipboard> batchedResult = RunBatchedCopy(editors, out int batchedFallbacks, out int batchedPlatforms, out int batchedSounds);

            Assert.Equal(totalHosts, legacyResult.Count);
            Assert.Equal(legacyResult.Count, batchedResult.Count);
            for (int i = 0; i < legacyResult.Count; i++)
            {
                Assert.Equal(legacyResult[i].AHDR.assetID, batchedResult[i].AHDR.assetID);
                Assert.Equal(legacyResult[i].AHDR.assetName, batchedResult[i].AHDR.assetName);
                Assert.Equal(legacyResult[i].AHDR.game, batchedResult[i].AHDR.game);
                Assert.Equal(legacyResult[i].AHDR.platform, batchedResult[i].AHDR.platform);
            }

            Assert.Equal(totalHosts, legacyScans);
            Assert.Equal(totalHosts, legacyPlatforms);
            Assert.Equal(totalHosts, legacySounds);
            Assert.Equal(0, batchedFallbacks);
            Assert.Equal(archiveCount, batchedPlatforms);
            Assert.Equal(archiveCount, batchedSounds);
        }
        finally
        {
            foreach (var archive in archives)
                archive.Dispose();
        }
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void BuildClipboardForSelectedEditors_BulkCopyEliminatesPerHostScansAndReducesAllocations()
    {
        const int archiveCount = 6;
        const int totalHosts = 2000;
        var archives = new List<Archive>(archiveCount);
        var editors = new List<FakeEditor>(archiveCount);

        try
        {
            for (int a = 0; a < archiveCount; a++)
            {
                var archive = CreateArchive(a % 2 == 0 ? Platform.GameCube : Platform.PlayStation2);
                archives.Add(archive);
                editors.Add(new FakeEditor(archive));
            }

            for (int i = 0; i < totalHosts; i++)
            {
                int archiveIndex = i % archiveCount;
                AssetHost host = AddTestHost(archives[archiveIndex], $"BULK_COPY_{i:D4}");
                editors[archiveIndex].Selected.Add(host);
            }

            // Warmup for tiered JIT stability
            for (int w = 0; w < 35; w++)
            {
                _ = RunLegacyPerHostCopy(editors, out _, out _, out _);
                _ = RunBatchedCopy(editors, out _, out _, out _);
            }

            const int measuredIterations = 10;
            long legacyBytesBefore = GC.GetAllocatedBytesForCurrentThread();
            var legacySw = Stopwatch.StartNew();
            for (int iter = 0; iter < measuredIterations; iter++)
                _ = RunLegacyPerHostCopy(editors, out _, out _, out _);
            legacySw.Stop();
            long legacyBytes = GC.GetAllocatedBytesForCurrentThread() - legacyBytesBefore;

            long batchedBytesBefore = GC.GetAllocatedBytesForCurrentThread();
            var batchedSw = Stopwatch.StartNew();
            for (int iter = 0; iter < measuredIterations; iter++)
                _ = RunBatchedCopy(editors, out _, out _, out _);
            batchedSw.Stop();
            long batchedBytes = GC.GetAllocatedBytesForCurrentThread() - batchedBytesBefore;

            double elapsedSavingsPct = legacySw.Elapsed.TotalMilliseconds > 0
                ? (1.0 - batchedSw.Elapsed.TotalMilliseconds / legacySw.Elapsed.TotalMilliseconds) * 100.0
                : 0.0;
            double allocSavingsPct = legacyBytes > 0
                ? (1.0 - (double)batchedBytes / legacyBytes) * 100.0
                : 0.0;

            output.WriteLine(
                $"Bulk copy (2000 hosts / 6 archives x {measuredIterations}): " +
                $"legacy={legacySw.Elapsed.TotalMilliseconds:F2}ms ({legacyBytes:N0} B), " +
                $"batched={batchedSw.Elapsed.TotalMilliseconds:F2}ms ({batchedBytes:N0} B), " +
                $"time savings={elapsedSavingsPct:F1}%, alloc savings={allocSavingsPct:F1}%");

            Assert.True(
                batchedBytes < legacyBytes,
                $"Expected batched bulk copy allocations ({batchedBytes:N0} B) to be lower than legacy per-host copy ({legacyBytes:N0} B).");
        }
        finally
        {
            foreach (var archive in archives)
                archive.Dispose();
        }
    }

    private static List<AssetClipboard> RunLegacyPerHostCopy(
        List<FakeEditor> editors,
        out int scanCount,
        out int platformCalls,
        out int soundCalls)
    {
        int scans = 0;
        int platforms = 0;
        int sounds = 0;

        var flattened = editors
            .Where(e => !e.IsBusy)
            .SelectMany(e => e.Selected)
            .ToList();

        var result = new List<AssetClipboard>();
        foreach (var host in flattened)
        {
            if (host == null)
                continue;

            scans++;
            var owner = ArchiveWorkspaceCoordinator.FindEditorContainingHost(
                editors,
                host,
                (e, h) => e.Archive != null && e.Archive.TryGetHost(h.AssetID, out var found) && ReferenceEquals(found, h),
                (e, id) => e.Archive != null && e.Archive.ContainsAsset(id));

            var archive = owner?.Archive;
            if (archive == null)
                continue;

            platforms++;
            sounds++;
            result.AddRange(AssetService.AssetHostsToClipboard([host], archive.Platform, archive.GetSoundData));
        }

        scanCount = scans;
        platformCalls = platforms;
        soundCalls = sounds;
        return result;
    }

    private static List<AssetClipboard> RunBatchedCopy(
        List<FakeEditor> editors,
        out int fallbackCalls,
        out int platformCalls,
        out int soundCalls)
    {
        int fallbacks = 0;
        int platforms = 0;
        int sounds = 0;

        var result = ArchiveWorkspaceMutationCoordinator.BuildClipboardForSelectedEditors(
            editors,
            e => e.Archive,
            e => e.Selected,
            a => { platforms++; return a.Platform; },
            a => { sounds++; return a.GetSoundData; },
            e => e.IsBusy,
            expandHierarchy: null,
            resolveFallbackArchive: _ => { fallbacks++; return null; });

        fallbackCalls = fallbacks;
        platformCalls = platforms;
        soundCalls = sounds;
        return result;
    }
}
