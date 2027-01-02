using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class UiBatchingOptimizationTests
{
    private static List<Asset> CreateTestAssets(int count)
    {
        var assets = new List<Asset>(count);
        for (int i = 0; i < count; i++)
            assets.Add(new AssetSIMP($"trig_batch_{i}", new Vector3(i, 0f, 0f), AssetTemplate.Simple_Object));
        return assets;
    }

    [Fact]
    public void AssetSelectionManager_SetSelected_FiresSelectionChangedOncePerBatch()
    {
        var manager = new AssetSelectionManager();
        var assets = CreateTestAssets(200);
        var hosts = assets.Select(a => AssetHost.FromLegacy(a, Platform.GameCube, a.alignment)).ToList();
        int notifications = 0;
        manager.SelectionChanged += () => notifications++;

        manager.SetSelected(hosts);

        Assert.Equal(1, notifications);
        Assert.Equal(200, manager.SelectedAssetCount);
        Assert.All(assets, a => Assert.True(a.isSelected));

        // Selecting the exact same set again should be a no-op
        manager.SetSelected(hosts);
        Assert.Equal(1, notifications);
        Assert.Equal(200, manager.SelectedAssetCount);

        // Replacing selection with a different subset should fire once
        var subset = hosts.Take(50).ToList();
        manager.SetSelected(subset);
        Assert.Equal(2, notifications);
        Assert.Equal(50, manager.SelectedAssetCount);
        Assert.All(assets.Take(50), a => Assert.True(a.isSelected));
        Assert.All(assets.Skip(50), a => Assert.False(a.isSelected));
    }

    [Fact]
    public void AssetSelectionManager_UnselectAndUnselectAll_FireOncePerBatch()
    {
        var manager = new AssetSelectionManager();
        var assets = CreateTestAssets(100);
        var hosts = assets.Select(a => AssetHost.FromLegacy(a, Platform.GameCube, a.alignment)).ToList();
        manager.SetSelected(hosts);

        int notifications = 0;
        manager.SelectionChanged += () => notifications++;

        manager.Unselect(hosts.Take(40));
        Assert.Equal(1, notifications);
        Assert.Equal(60, manager.SelectedAssetCount);

        // Unselecting already-unselected assets should not fire
        manager.Unselect(hosts.Take(40));
        Assert.Equal(1, notifications);

        manager.UnselectAll();
        Assert.Equal(2, notifications);
        Assert.Equal(0, manager.SelectedAssetCount);
        Assert.All(assets, a => Assert.False(a.isSelected));

        // UnselectAll on empty selection should not fire
        manager.UnselectAll();
        Assert.Equal(2, notifications);
    }

    [Fact]
    public void ArchiveEditor_GetAssetTypeDisplayName_MatchesEnumToStringForAllValues()
    {
        foreach (AssetType assetType in Enum.GetValues<AssetType>())
            Assert.Equal(assetType.ToString(), ArchiveEditor.GetAssetTypeDisplayName(assetType));
    }

    [Fact]
    public void LinkEditor_AutocompleteCache_ReusesInstancesUntilAssetReferencesChanged()
    {
        var previousManager = Program.ArchiveManager;
        bool previousLegacy = HexUIntTypeConverter.Legacy;
        try
        {
            LinkEditor.DetachAutocompleteCache();
            HexUIntTypeConverter.Legacy = false;
            var manager = new ArchiveEditorManager();
            Program.ArchiveManager = manager;

            var first = LinkEditor.GetAutocompleteSources();
            var second = LinkEditor.GetAutocompleteSources();

            Assert.Same(first.Objects, second.Objects);
            Assert.Same(first.All, second.All);

            manager.NotifyAssetReferencesChanged();

            var third = LinkEditor.GetAutocompleteSources();
            Assert.NotSame(first.Objects, third.Objects);
            Assert.NotSame(first.All, third.All);
        }
        finally
        {
            LinkEditor.DetachAutocompleteCache();
            Program.ArchiveManager = previousManager;
            HexUIntTypeConverter.Legacy = previousLegacy;
        }
    }

    [Fact]
    public void LinkEditor_AutocompleteCache_InvalidatesOnNotifyArchiveStateChangedMenus()
    {
        RunOnSta(() =>
        {
            var previousManager = Program.ArchiveManager;
            bool previousLegacy = HexUIntTypeConverter.Legacy;
            try
            {
                LinkEditor.DetachAutocompleteCache();
                HexUIntTypeConverter.Legacy = false;
                var manager = new ArchiveEditorManager();
                Program.ArchiveManager = manager;

                using var archiveEditor = new ArchiveEditor(null, null)
                {
                    archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "test", false, false, false),
                };
                _ = archiveEditor.Handle;
                var asset = new AssetSIMP("trig_old_name", Vector3.Zero, AssetTemplate.Simple_Object);
                archiveEditor.archive.AddNewAsset(asset, archiveEditor.archive.AddLayer());
                var host = archiveEditor.archive.GetHost(asset.assetID);
                manager.ArchiveEditors.Add(archiveEditor);

                var beforeRename = LinkEditor.GetAutocompleteSources();
                Assert.Contains("trig_old_name", beforeRename.Objects.Cast<string>());
                Assert.Contains("trig_old_name", beforeRename.All.Cast<string>());

                host.AssetName = "trig_new_name";
                archiveEditor.NotifyArchiveStateChanged(ArchiveRefreshKind.Menus);

                // Invalidation is coalesced into the deferred RefreshArchiveView flush
                var beforeFlush = LinkEditor.GetAutocompleteSources();
                Assert.Same(beforeRename.Objects, beforeFlush.Objects);
                Assert.Same(beforeRename.All, beforeFlush.All);

                System.Windows.Forms.Application.DoEvents();

                var afterRename = LinkEditor.GetAutocompleteSources();
                Assert.NotSame(beforeRename.Objects, afterRename.Objects);
                Assert.NotSame(beforeRename.All, afterRename.All);
                Assert.DoesNotContain("trig_old_name", afterRename.Objects.Cast<string>());
                Assert.Contains("trig_new_name", afterRename.Objects.Cast<string>());
                Assert.Contains("trig_new_name", afterRename.All.Cast<string>());
            }
            finally
            {
                LinkEditor.DetachAutocompleteCache();
                Program.ArchiveManager = previousManager;
                HexUIntTypeConverter.Legacy = previousLegacy;
            }
        });
    }

    [Fact]
    public void LinkEditorAutocompleteCache_IsSubscribedTo_TracksActiveArchiveManager()
    {
        var previousManager = Program.ArchiveManager;
        bool previousLegacy = HexUIntTypeConverter.Legacy;
        try
        {
            LinkEditor.DetachAutocompleteCache();
            HexUIntTypeConverter.Legacy = false;
            var managerA = new ArchiveEditorManager();
            var managerB = new ArchiveEditorManager();
            Program.ArchiveManager = managerA;

            Assert.False(LinkEditorAutocompleteCache.IsSubscribedTo(null));
            Assert.False(LinkEditorAutocompleteCache.IsSubscribedTo(managerA));

            _ = LinkEditor.GetAutocompleteSources();

            Assert.True(LinkEditorAutocompleteCache.IsSubscribedTo(managerA));
            Assert.False(LinkEditorAutocompleteCache.IsSubscribedTo(managerB));

            LinkEditor.DetachAutocompleteCache();
            Assert.False(LinkEditorAutocompleteCache.IsSubscribedTo(managerA));
        }
        finally
        {
            LinkEditor.DetachAutocompleteCache();
            Program.ArchiveManager = previousManager;
            HexUIntTypeConverter.Legacy = previousLegacy;
        }
    }

    private static void SetTargeted(ArchiveEditor editor, bool targeted)
    {
        var checkBoxField = typeof(ArchiveEditor).GetField("checkBoxTemplateFocus", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(checkBoxField);
        var checkBox = (System.Windows.Forms.CheckBox)checkBoxField.GetValue(editor);
        Assert.NotNull(checkBox);
        checkBox.Checked = targeted;
    }

    private static void EnableActiveSort(ArchiveEditor editor, int column = 0)
    {
        var controllerField = typeof(ArchiveEditor).GetField("assetListController", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(controllerField);
        var controller = (AssetListController)controllerField.GetValue(editor);
        Assert.NotNull(controller);
        controller.ToggleSortColumn(column);
    }

    private sealed class FakeBatchEditor
    {
        public bool HasArchive { get; init; } = true;
        public int PlaceBatchCallCount { get; private set; }
        public int ClearSelectionCallCount { get; private set; }
        public IReadOnlyList<Vector3> LastPositions { get; private set; }
        public List<AssetHost> ResultToReturn { get; init; }

        public List<AssetHost> PlaceBatch(AssetTemplate template, IReadOnlyList<Vector3> positions)
        {
            PlaceBatchCallCount++;
            LastPositions = positions;
            return ResultToReturn;
        }

        public void ClearSelection() => ClearSelectionCallCount++;
    }

    [Fact]
    public void ArchiveEditorManager_PlaceTemplatesAt_DelegatesFullBatchAndClearsNonTargetEditorsOnly()
    {
        var placedHost = Archive.CreateAssetHostForStorage(
            new AssetSIMP("BATCH_PLACED_01", Vector3.Zero, AssetTemplate.Simple_Object),
            GameVersion.BFBB,
            Platform.GameCube);

        var target = new FakeBatchEditor { ResultToReturn = [placedHost] };
        var otherLoaded = new FakeBatchEditor { HasArchive = true };
        var otherEmpty = new FakeBatchEditor { HasArchive = false };

        var positions = Enumerable.Range(0, 100).Select(i => new Vector3(i, 0f, 0f)).ToList();
        int warningCalls = 0;

        bool ok = ArchiveEditorManager.PlaceTemplatesAt(
            [target, otherLoaded, otherEmpty],
            AssetTemplate.User_Template,
            positions,
            () => target,
            () => warningCalls++,
            (ed, tmpl, pos) => ed.PlaceBatch(tmpl, pos),
            ed => ed.HasArchive,
            ed => ed.ClearSelection());

        Assert.True(ok);
        Assert.Equal(0, warningCalls);
        Assert.Equal(1, target.PlaceBatchCallCount);
        Assert.Equal(100, target.LastPositions.Count);
        Assert.Equal(0, target.ClearSelectionCallCount);
        Assert.Equal(1, otherLoaded.ClearSelectionCallCount);
        Assert.Equal(0, otherEmpty.ClearSelectionCallCount);
    }

    [Fact]
    public void ArchiveEditorManager_PlaceTemplatesAt_100PositionsWith1000ExistingRows_BatchesTransactionSortSelectionAndUndo()
    {
        RunOnSta(() =>
        {
            const int existingRowCount = 1000;
            const int placementCount = 100;

            var previousManager = Program.ArchiveManager;
            var previousUndoBuffer = Program.UndoBuffer;
            bool previousAlwaysListAllAssets = ArchiveEditor.AlwaysListAllAssets;
            var manager = new ArchiveEditorManager();
            Program.ArchiveManager = manager;
            Program.UndoBuffer = new UndoBuffer();
            ArchiveEditor.AlwaysListAllAssets = true;

            var trigTemplate = new AssetSIMP("USER_TEMPLATE_TRIG", Vector3.Zero, AssetTemplate.Simple_Object);
            trigTemplate.SetGame(GameVersion.BFBB);
            string userTemplateJson = JsonConvert.SerializeObject(
                AssetService.AssetHostsToClipboard(
                    [AssetHost.FromLegacy(trigTemplate, Platform.GameCube)],
                    Platform.GameCube,
                    (_, d) => d),
                Formatting.None);
            int readFileCalls = 0;

            using var targetEditor = new ArchiveEditor(null, null)
            {
                archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "batch_target", false, false, false),
            };
            using var otherEditor = new ArchiveEditor(null, null)
            {
                archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "batch_other", false, false, false),
            };

            try
            {
                _ = targetEditor.Handle;
                _ = otherEditor.Handle;

                int targetLayer = targetEditor.archive.AddLayer();
                var existingHosts = new List<AssetHost>(existingRowCount);
                for (int i = 0; i < existingRowCount; i++)
                {
                    var asset = new AssetSIMP($"existing_trig_{i:D4}", new Vector3(i, 0f, 0f), AssetTemplate.Simple_Object);
                    existingHosts.Add(Archive.CreateAssetHostForStorage(asset, GameVersion.BFBB, Platform.GameCube));
                }
                targetEditor.archive.AddMultipleAssetHosts(existingHosts, targetLayer, overwrite: false);
                targetEditor.PopulateLayerComboBox();
                targetEditor.SelectedLayerIndex = targetLayer;
                targetEditor.PopulateAssetListAndComboBox();
                EnableActiveSort(targetEditor, column: 0);

                int otherLayer = otherEditor.archive.AddLayer();
                var otherAsset = new AssetSIMP("other_editor_trig", Vector3.Zero, AssetTemplate.Simple_Object);
                otherEditor.archive.AddNewAsset(otherAsset, otherLayer);
                otherEditor.PopulateLayerComboBox();
                otherEditor.SelectedLayerIndex = otherLayer;
                otherEditor.PopulateAssetListAndComboBox();
                otherEditor.SetSelectedHosts([otherEditor.archive.GetHost(otherAsset.assetID)]);
                Assert.True(otherEditor.HasSelectedAssets);

                int transactionBeginCount = 0;
                targetEditor.TransactionBegin += () =>
                {
                    transactionBeginCount++;
                    Program.UndoBuffer.BeginTransaction(targetEditor);
                };
                targetEditor.TransactionEnd += () => Program.UndoBuffer.EndTransaction(targetEditor);
                targetEditor.archive.Subscriber.SetupUndoBuffer(targetEditor, WinFormsArchiveHost.Instance.Undo);

                targetEditor.ClipboardAndTemplateCoordinatorOverride = new AssetClipboardAndTemplateCoordinator(
                    getClipboardText: () => string.Empty,
                    setClipboardText: _ => { },
                    readFileText: _ =>
                    {
                        readFileCalls++;
                        return userTemplateJson;
                    },
                    getUserTemplatesFolder: () => "templates",
                    getCurrentUserTemplate: () => "bench_template.json");

                manager.ArchiveEditors.Add(targetEditor);
                manager.ArchiveEditors.Add(otherEditor);
                SetTargeted(targetEditor, true);

                targetEditor.ResetUiBatchCounters();
                otherEditor.ResetUiBatchCounters();

                var positions = Enumerable.Range(0, placementCount)
                    .Select(i => new Vector3(i * 4f, 2f, i * -3f))
                    .ToList();

                bool placed = manager.PlaceTemplatesAt(AssetTemplate.User_Template, positions);

                Assert.True(placed);
                Assert.Equal(1, readFileCalls);
                Assert.Equal(1, transactionBeginCount);
                Assert.Equal(1, targetEditor.AddHostRowsCallCount);
                Assert.Equal(1, targetEditor.AssetListSortCallCount);
                Assert.Equal(1, targetEditor.SetSelectedHostsCallCount);
                Assert.Equal(1, otherEditor.SetSelectedHostsCallCount);

                Assert.Equal(existingRowCount + placementCount, targetEditor.archive.AssetCount);
                Assert.Equal(placementCount, targetEditor.SelectedHosts.Count());
                Assert.Equal(placementCount, targetEditor.SelectedHosts.Select(h => h.AssetID).Distinct().Count());
                Assert.False(otherEditor.HasSelectedAssets);

                // A single Undo must revert all 100 placed hosts atomically.
                Program.UndoBuffer.Undo();
                Assert.Equal(existingRowCount, targetEditor.archive.AssetCount);
            }
            finally
            {
                Program.UndoBuffer.RemoveActionsOfArchive(targetEditor);
                Program.UndoBuffer.RemoveActionsOfArchive(otherEditor);
                targetEditor.DisposeArchive();
                otherEditor.DisposeArchive();
                ArchiveEditor.AlwaysListAllAssets = previousAlwaysListAllAssets;
                Program.UndoBuffer = previousUndoBuffer;
                Program.ArchiveManager = previousManager;
            }
        });
    }

    [Fact]
    public void ArchiveEditorManager_PlaceTemplatesAt_DeclinedAssetTypesOrParseFailure_DoesNotMutateOrRecordUndo()
    {
        RunOnSta(() =>
        {
            var previousManager = Program.ArchiveManager;
            var previousUndoBuffer = Program.UndoBuffer;
            var manager = new ArchiveEditorManager();
            Program.ArchiveManager = manager;
            Program.UndoBuffer = new UndoBuffer();

            var trigTemplate = new AssetSIMP("DECLINE_TRIG", Vector3.Zero, AssetTemplate.Simple_Object);
            trigTemplate.SetGame(GameVersion.BFBB);
            string validTemplateJson = JsonConvert.SerializeObject(
                AssetService.AssetHostsToClipboard(
                    [AssetHost.FromLegacy(trigTemplate, Platform.GameCube)],
                    Platform.GameCube,
                    (_, d) => d),
                Formatting.None);

            using var editor = new ArchiveEditor(null, null)
            {
                archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "decline_test", false, false, false),
            };

            try
            {
                _ = editor.Handle;
                int layer = editor.archive.AddLayer();
                editor.PopulateLayerComboBox();
                editor.SelectedLayerIndex = layer;
                editor.PopulateAssetListAndComboBox();

                int transactionBeginCount = 0;
                editor.TransactionBegin += () =>
                {
                    transactionBeginCount++;
                    Program.UndoBuffer.BeginTransaction(editor);
                };
                editor.TransactionEnd += () => Program.UndoBuffer.EndTransaction(editor);
                editor.archive.Subscriber.SetupUndoBuffer(editor, WinFormsArchiveHost.Instance.Undo);

                manager.ArchiveEditors.Add(editor);
                SetTargeted(editor, true);

                var positions = Enumerable.Range(0, 10).Select(i => new Vector3(i, 0f, 0f)).ToList();

                // 1. Declining ConfirmAssetTypes must not mutate archive or open an undo transaction.
                int confirmCalls = 0;
                editor.ConfirmAssetTypesOverride = _ =>
                {
                    confirmCalls++;
                    return false;
                };
                editor.ClipboardAndTemplateCoordinatorOverride = new AssetClipboardAndTemplateCoordinator(
                    getClipboardText: () => string.Empty,
                    setClipboardText: _ => { },
                    readFileText: _ => validTemplateJson,
                    getUserTemplatesFolder: () => "templates",
                    getCurrentUserTemplate: () => "valid.json");

                Assert.False(manager.PlaceTemplatesAt(AssetTemplate.User_Template, positions));
                Assert.Equal(1, confirmCalls);
                Assert.Equal(0, editor.archive.AssetCount);
                Assert.Equal(0, transactionBeginCount);

                // 2. Malformed template JSON must show error once, not mutate archive, and not open an undo transaction.
                int errorDialogs = 0;
                editor.ConfirmAssetTypesOverride = _ => true;
                editor.ShowPlacementErrorOverride = (_, _) => errorDialogs++;
                editor.ClipboardAndTemplateCoordinatorOverride = new AssetClipboardAndTemplateCoordinator(
                    getClipboardText: () => string.Empty,
                    setClipboardText: _ => { },
                    readFileText: _ => "{ broken json",
                    getUserTemplatesFolder: () => "templates",
                    getCurrentUserTemplate: () => "broken.json");

                Assert.False(manager.PlaceTemplatesAt(AssetTemplate.User_Template, positions));
                Assert.Equal(1, errorDialogs);
                Assert.Equal(0, editor.archive.AssetCount);
                Assert.Equal(0, transactionBeginCount);
            }
            finally
            {
                Program.UndoBuffer.RemoveActionsOfArchive(editor);
                editor.DisposeArchive();
                Program.UndoBuffer = previousUndoBuffer;
                Program.ArchiveManager = previousManager;
            }
        });
    }

    public sealed record TemplatePlacementBatchBenchmarkReport(
        int ExistingRowCount,
        int PlacementCount,
        int UnbatchedFileReads,
        int BatchedFileReads,
        int UnbatchedSortPasses,
        int BatchedSortPasses,
        double UnbatchedParseMs,
        double BatchedParseMs,
        long UnbatchedParseAllocatedBytes,
        long BatchedParseAllocatedBytes,
        double UnbatchedSortMs,
        double BatchedSortMs,
        long UnbatchedSortAllocatedBytes,
        long BatchedSortAllocatedBytes);

    public static TemplatePlacementBatchBenchmarkReport RunMultiPositionTemplatePlacementBenchmark(
        int existingRowCount = 1000,
        int placementCount = 100)
    {
        var templateAsset = new AssetSIMP("BENCH_TEMPLATE_TRIG", Vector3.Zero, AssetTemplate.Simple_Object);
        templateAsset.SetGame(GameVersion.BFBB);
        string templateJson = JsonConvert.SerializeObject(
            AssetService.AssetHostsToClipboard(
                [AssetHost.FromLegacy(templateAsset, Platform.GameCube)],
                Platform.GameCube,
                (_, d) => d),
            Formatting.None);

        var positions = new List<Vector3>(placementCount);
        for (int i = 0; i < placementCount; i++)
            positions.Add(new Vector3(i * 2f, 0f, i * -1f));

        // 1. Unbatched vs batched template preparation (M file reads & parses vs 1)
        int unbatchedReads = 0;
        var unbatchedCoord = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => string.Empty,
            setClipboardText: _ => { },
            readFileText: _ =>
            {
                unbatchedReads++;
                return templateJson;
            },
            getUserTemplatesFolder: () => "templates",
            getCurrentUserTemplate: () => "bench.json");

        var unbatchedIds = new HashSet<uint>();
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < placementCount; i++)
        {
            var single = unbatchedCoord.PrepareTemplatePlacementHosts(
                AssetTemplate.User_Template,
                positions[i],
                autoLayers: true,
                selectedLayerIndex: -1,
                GameVersion.BFBB,
                Platform.GameCube,
                unbatchedIds.Contains);
            foreach (var host in single.Hosts)
                unbatchedIds.Add(host.AssetID);
        }
        sw.Stop();
        long unbatchedParseAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        double unbatchedParseMs = sw.Elapsed.TotalMilliseconds;

        int batchedReads = 0;
        var batchedCoord = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => string.Empty,
            setClipboardText: _ => { },
            readFileText: _ =>
            {
                batchedReads++;
                return templateJson;
            },
            getUserTemplatesFolder: () => "templates",
            getCurrentUserTemplate: () => "bench.json");

        allocBefore = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        var batched = batchedCoord.PrepareTemplatePlacementHostsBatch(
            AssetTemplate.User_Template,
            positions,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);
        sw.Stop();
        long batchedParseAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        double batchedParseMs = sw.Elapsed.TotalMilliseconds;

        // 2. Unbatched vs batched list sorting (M full sorts of N+k rows vs 1 sort of N+M rows)
        var baseRows = new List<AssetRowSortKey>(existingRowCount);
        for (int i = 0; i < existingRowCount; i++)
            baseRows.Add(new AssetRowSortKey((uint)(0x10000000 + i), $"EXISTING_ASSET_{existingRowCount - i:D4}"));

        var newRows = new List<AssetRowSortKey>(batched.Hosts.Count);
        for (int i = 0; i < batched.Hosts.Count; i++)
            newRows.Add(new AssetRowSortKey(batched.Hosts[i].AssetID, batched.Hosts[i].AssetName));

        Comparison<AssetRowSortKey> comparison = static (left, right) =>
            AssetListSortHelper.CompareRows(left, right, column: 0, reverseSorting: false);

        int unbatchedSortPasses = 0;
        var unbatchedList = new List<AssetRowSortKey>(baseRows);
        allocBefore = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        for (int i = 0; i < newRows.Count; i++)
        {
            unbatchedList.Add(newRows[i]);
            unbatchedList.Sort(comparison);
            unbatchedSortPasses++;
        }
        sw.Stop();
        long unbatchedSortAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        double unbatchedSortMs = sw.Elapsed.TotalMilliseconds;

        int batchedSortPasses = 0;
        var batchedList = new List<AssetRowSortKey>(baseRows);
        allocBefore = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        batchedList.AddRange(newRows);
        batchedList.Sort(comparison);
        batchedSortPasses++;
        sw.Stop();
        long batchedSortAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        double batchedSortMs = sw.Elapsed.TotalMilliseconds;

        return new TemplatePlacementBatchBenchmarkReport(
            ExistingRowCount: existingRowCount,
            PlacementCount: placementCount,
            UnbatchedFileReads: unbatchedReads,
            BatchedFileReads: batchedReads,
            UnbatchedSortPasses: unbatchedSortPasses,
            BatchedSortPasses: batchedSortPasses,
            UnbatchedParseMs: unbatchedParseMs,
            BatchedParseMs: batchedParseMs,
            UnbatchedParseAllocatedBytes: unbatchedParseAlloc,
            BatchedParseAllocatedBytes: batchedParseAlloc,
            UnbatchedSortMs: unbatchedSortMs,
            BatchedSortMs: batchedSortMs,
            UnbatchedSortAllocatedBytes: unbatchedSortAlloc,
            BatchedSortAllocatedBytes: batchedSortAlloc);
    }

    [Fact]
    public void TemplatePlacementBatchBenchmark_EnforcesDeterministicCallCountInvariants()
    {
        TemplatePlacementBatchBenchmarkReport report = RunMultiPositionTemplatePlacementBenchmark(
            existingRowCount: 1000,
            placementCount: 100);

        Assert.Equal(100, report.UnbatchedFileReads);
        Assert.Equal(1, report.BatchedFileReads);
        Assert.Equal(100, report.UnbatchedSortPasses);
        Assert.Equal(1, report.BatchedSortPasses);
        Assert.True(report.BatchedParseAllocatedBytes < report.UnbatchedParseAllocatedBytes);
    }

    private static void RunOnSta(Action action)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "UI batching optimization test did not complete.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
