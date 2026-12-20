using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveImportExportCoordinatorTests
{
    private static Archive CreateArchive(GameVersion game = GameVersion.BFBB, bool autoLayers = true) =>
        new(Platform.GameCube, game, DateTime.UtcNow, "", autoLayers, false);

    private static ArchiveContainer CreateEmptyContainer(Archive archive) =>
        archive.CaptureIniExportSnapshot();

    private static ArchiveImportExportCoordinator CreateCoordinator(
        AsyncProgressOperationHost host,
        Func<Archive> getArchive,
        Func<bool> isDisposed = null,
        Func<bool> isClosing = null,
        Func<IDisposable> beginTransaction = null) =>
        new(
            host,
            isDisposed ?? (() => false),
            () => false,
            isClosing ?? (() => false),
            getArchive,
            beginTransaction ?? (() => new NoopScope()));

    [Fact]
    public async Task ImportHipArchivesAsync_HappyPath_AppliesContainersAndNotifiesUpdate()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            int transactionCount = 0;
            var coordinator = CreateCoordinator(host, () => archive, beginTransaction: () =>
            {
                transactionCount++;
                return new NoopScope();
            });

            var applied = new List<(ArchiveContainer Container, bool Overwrite)>();
            int updateCount = 0;
            string error = null;

            bool result = await coordinator.ImportHipArchivesAsync(
                selectFiles: () => ["level.hip", "level.hop"],
                confirmAssetTypes: kinds => kinds.Contains(new AssetKind(AssetType.Platform)),
                getOverwrite: () => true,
                showInvalidFile: msg => error = msg,
                showError: msg => error = msg,
                onEditorUpdate: () => updateCount++,
                inspectManifest: _ => [new AssetKind(AssetType.Platform)],
                loadContainers: (files, _, _) => files.Select(_ => CreateEmptyContainer(archive)).ToList(),
                applyImportedContainer: (_, container, overwrite) => applied.Add((container, overwrite)));

            Assert.True(result);
            Assert.Null(error);
            Assert.Equal(2, applied.Count);
            Assert.All(applied, item => Assert.True(item.Overwrite));
            Assert.Equal(1, transactionCount);
            Assert.Equal(1, updateCount);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ImportHipArchivesAsync_InvalidExtension_ReportsInvalidFileAndSkipsLoad()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            string invalidMessage = null;
            bool loaded = false;

            bool result = await coordinator.ImportHipArchivesAsync(
                selectFiles: () => ["notes.txt"],
                confirmAssetTypes: _ => true,
                getOverwrite: () => false,
                showInvalidFile: msg => invalidMessage = msg,
                showError: _ => { },
                onEditorUpdate: () => { },
                inspectManifest: _ => [new AssetKind(AssetType.Platform)],
                loadContainers: (_, _, _) => { loaded = true; return []; });

            Assert.False(result);
            Assert.False(loaded);
            Assert.Contains("notes.txt", invalidMessage);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ImportHipArchivesAsync_InspectOrLoadFailure_ReportsError()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            string inspectError = null;
            bool inspectResult = await coordinator.ImportHipArchivesAsync(
                selectFiles: () => ["bad.hip"],
                confirmAssetTypes: _ => true,
                getOverwrite: () => false,
                showInvalidFile: _ => { },
                showError: msg => inspectError = msg,
                onEditorUpdate: () => { },
                inspectManifest: _ => throw new InvalidOperationException("bad header"));

            Assert.False(inspectResult);
            Assert.Contains("bad header", inspectError);

            string loadError = null;
            bool loadResult = await coordinator.ImportHipArchivesAsync(
                selectFiles: () => ["bad.hip"],
                confirmAssetTypes: _ => true,
                getOverwrite: () => false,
                showInvalidFile: _ => { },
                showError: msg => loadError = msg,
                onEditorUpdate: () => { },
                inspectManifest: _ => [new AssetKind(AssetType.Platform)],
                loadContainers: (_, _, _) => throw new InvalidOperationException("corrupt archive"));

            Assert.False(loadResult);
            Assert.Contains("corrupt archive", loadError);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ImportHipArchivesAsync_Cancellation_DoesNotShowErrorOrApply()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            string error = null;
            bool applied = false;

            bool result = await coordinator.ImportHipArchivesAsync(
                selectFiles: () => ["a.hip"],
                confirmAssetTypes: _ => true,
                getOverwrite: () => false,
                showInvalidFile: _ => { },
                showError: msg => error = msg,
                onEditorUpdate: () => { },
                inspectManifest: _ => [new AssetKind(AssetType.Platform)],
                loadContainers: (_, _, _) => throw new OperationCanceledException(),
                applyImportedContainer: (_, _, _) => applied = true);

            Assert.False(result);
            Assert.Null(error);
            Assert.False(applied);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportAssetsIniAsync_HappyPathErrorAndCancel()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            string exportedPath = null;
            bool ok = await coordinator.ExportAssetsIniAsync(
                selectOutputFolder: _ => (true, "/tmp/out"),
                showError: _ => { },
                captureSnapshot: CreateEmptyContainer,
                exportToIni: (_, path) => exportedPath = path);

            Assert.True(ok);
            Assert.Equal("/tmp/out", exportedPath);

            string error = null;
            bool failed = await coordinator.ExportAssetsIniAsync(
                selectOutputFolder: _ => (true, "/tmp/out"),
                showError: msg => error = msg,
                captureSnapshot: _ => throw new InvalidOperationException("snap fail"));

            Assert.False(failed);
            Assert.Contains("snap fail", error);

            bool canceled = await coordinator.ExportAssetsIniAsync(
                selectOutputFolder: _ => (false, null),
                showError: _ => { });

            Assert.False(canceled);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ImportMultipleAssetsAsync_EmptyOrDeclined_ReturnsFalse()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            bool emptyResult = await coordinator.ImportMultipleAssetsAsync(
                promptRecords: _ => (new List<AssetRecord>(), false),
                confirmAssetTypes: _ => true,
                getSelectedLayerIndex: () => 0,
                showError: _ => { },
                onEditorUpdate: _ => { },
                setSelectedHosts: _ => { },
                setSkipNextSelectionRefresh: _ => { });

            Assert.False(emptyResult);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task GenerateReportAsync_NoFileOpen_ShowsNoticeAndReturnsFalse()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            string notice = null;
            bool result = await coordinator.GenerateReportAsync(
                getUnsavedChanges: () => false,
                showNoFileOpen: msg => notice = msg,
                showError: _ => { },
                confirmOpenGeneratedReport: _ => true,
                openReportWithShell: _ => (true, null));

            Assert.False(result);
            Assert.Contains("No file is currently open", notice);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task VerifyArchiveAsync_HappyPathAndErrorReporting()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            int closedCount = 0;
            string shownResult = null;
            string shownError = null;

            bool ok = await coordinator.VerifyArchiveAsync(
                closeExistingResult: () => closedCount++,
                showResult: text => shownResult = text,
                showError: msg => shownError = msg,
                captureSnapshot: a => ArchiveTransformer.CaptureVerificationSnapshot(a),
                verifyArchive: (_, _, _) => "All assets valid");

            Assert.True(ok);
            Assert.Equal(1, closedCount);
            Assert.Equal("All assets valid", shownResult);
            Assert.Null(shownError);

            bool failed = await coordinator.VerifyArchiveAsync(
                closeExistingResult: () => { },
                showResult: _ => { },
                showError: msg => shownError = msg,
                captureSnapshot: a => ArchiveTransformer.CaptureVerificationSnapshot(a),
                verifyArchive: (_, _, _) => throw new InvalidOperationException("verify boom"));

            Assert.False(failed);
            Assert.Contains("verify boom", shownError);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BuildCollisionTreesAsync_InvalidTag_ReturnsFalse()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            bool invalid = await coordinator.BuildCollisionTreesAsync(
                parseVersion: () => (false, default),
                logError: _ => { },
                showError: _ => { },
                showNotSupported: _ => { },
                showSkippedModels: _ => { },
                commitAppliedModels: _ => { });

            Assert.False(invalid);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Theory]
    [InlineData("COLLTREE_31", true, CollTreeVersion.COLLTREE_31)]
    [InlineData("COLLTREE_36", true, CollTreeVersion.COLLTREE_36)]
    [InlineData("invalid", false, default(CollTreeVersion))]
    [InlineData(null, false, default(CollTreeVersion))]
    public void TryParseCollTreeVersionTag_ParsesExpectedValues(object tag, bool expectedSuccess, CollTreeVersion expectedVersion)
    {
        bool parsed = ArchiveImportExportCoordinator.TryParseCollTreeVersionTag(tag, out CollTreeVersion version);
        Assert.Equal(expectedSuccess, parsed);
        if (expectedSuccess)
            Assert.Equal(expectedVersion, version);
    }

    [Fact]
    public async Task ImportModelsAsync_HostCancelAndDrain_CancelsTokenAndSkipsArchiveMutation()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool tokenCanceled = false;
            bool updated = false;
            bool selectedSet = false;
            int initialAssetCount = archive.AssetCount;

            Task<bool> importTask = coordinator.ImportModelsAsync(
                getImportDataAsync: async (_, ct) =>
                {
                    started.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        tokenCanceled = true;
                        throw;
                    }

                    return new ImportModelResult
                    {
                        AssetCollections = [[new AssetRecord("model", new AssetKind(AssetType.Model), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform)]],
                        AssetType = AssetType.Model
                    };
                },
                getSelectedLayerIndex: () => 0,
                removeAssets: _ => { },
                showLayerWarning: _ => { },
                setSelectedHosts: _ => selectedSet = true,
                setSkipNextSelectionRefresh: _ => { },
                onEditorUpdate: _ => updated = true);

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await host.CancelAndDrainAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            bool imported = await importTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(imported);
            Assert.True(tokenCanceled);
            Assert.False(updated);
            Assert.False(selectedSet);
            Assert.Equal(initialAssetCount, archive.AssetCount);
        }
        finally
        {
            archive.Dispose();
        }
    }

    private sealed class NoopScope : IDisposable
    {
        public void Dispose() { }
    }
}
