using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveMediaTransferCoordinatorTests
{
    private static Archive CreateArchive(bool autoLayers = true) =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers, false);

    private static AssetHost AddTestHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var record = new AssetRecord(name, new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
        return archive.ImportAssetHosts([record], layer, overwrite: true)[0];
    }

    private static ArchiveMediaTransferCoordinator CreateCoordinator(
        AsyncProgressOperationHost host,
        Func<Archive> getArchive,
        Func<bool> isDisposed = null,
        Func<IDisposable> beginTransaction = null) =>
        new(
            host,
            isDisposed ?? (() => false),
            () => false,
            () => false,
            getArchive,
            beginTransaction ?? (() => new NoopScope()));

    [Fact]
    public async Task ImportTexturesAsync_CancelledOrNullRecords_ReturnsFalse()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            bool noticeShown = false;
            bool imported = await coordinator.ImportTexturesAsync(
                getAssetsAsync: _ => Task.FromResult(((List<AssetRecord>)null, false)),
                getSelectedLayerIndex: () => 0,
                populateLayerComboBox: () => { },
                getLayerComboItemCount: () => 0,
                updateLayerLabel: (_, _) => { },
                setRequestedAndSelectedLayerIndex: _ => { },
                onEditorUpdate: _ => { },
                setSelectedHosts: _ => { },
                setSkipNextSelectionRefresh: _ => { },
                showNewLayerCreatedNotice: () => noticeShown = true);

            Assert.False(imported);
            Assert.False(noticeShown);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportAllTexturesAsync_HappyPathWarningsErrorAndCancel()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            IReadOnlyList<string> warnings = null;
            string error = null;
            bool ok = await coordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ => (true, "/tmp/tex"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                captureSnapshot: _ => new TexturePngExportSnapshot([], ["skipped texA"]),
                exportPngs: (_, _, _, _) => { });

            Assert.True(ok);
            Assert.Null(error);
            Assert.Equal(["skipped texA"], warnings);

            bool failed = await coordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ => (true, "/tmp/tex"),
                showError: msg => error = msg,
                showWarnings: _ => { },
                captureSnapshot: _ => new TexturePngExportSnapshot([], []),
                exportPngs: (_, _, _, _) => throw new InvalidOperationException("png write failed"));

            Assert.False(failed);
            Assert.Contains("png write failed", error);

            bool canceled = await coordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ => (false, null),
                showError: _ => { },
                showWarnings: _ => { });

            Assert.False(canceled);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ImportTxdAsync_HappyPathErrorAndCancel()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            string error = null;
            bool updated = false;

            bool ok = await coordinator.ImportTxdAsync(
                selectTxdFile: _ => (true, "textures.txd"),
                getSelectedLayerIndex: () => 0,
                setRequestedLayerIndex: _ => { },
                requestSelection: _ => { },
                onEditorUpdate: _ => updated = true,
                showError: msg => error = msg,
                importTxd: (_, _) => []);

            Assert.True(ok);
            Assert.False(updated);
            Assert.Null(error);

            bool failed = await coordinator.ImportTxdAsync(
                selectTxdFile: _ => (true, "broken.txd"),
                getSelectedLayerIndex: () => 0,
                setRequestedLayerIndex: _ => { },
                requestSelection: _ => { },
                onEditorUpdate: _ => { },
                showError: msg => error = msg,
                importTxd: (_, _) => throw new InvalidOperationException("bad txd"));

            Assert.False(failed);
            Assert.Contains("bad txd", error);

            bool canceled = await coordinator.ImportTxdAsync(
                selectTxdFile: _ => (false, null),
                getSelectedLayerIndex: () => 0,
                setRequestedLayerIndex: _ => { },
                requestSelection: _ => { },
                onEditorUpdate: _ => { },
                showError: _ => { });

            Assert.False(canceled);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportTxdAsync_HappyPathAndError()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            IReadOnlyList<string> warnings = null;
            string error = null;
            bool ok = await coordinator.ExportTxdAsync(
                selectOutputFile: _ => (true, "/tmp/out.txd"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                captureSnapshot: _ => new TextureTxdExportSnapshot([], 0, []),
                exportTxd: (_, _, prompt) => prompt.ShowMessage("missing rwtx"));

            Assert.True(ok);
            Assert.Null(error);
            Assert.Equal(["missing rwtx"], warnings);

            bool failed = await coordinator.ExportTxdAsync(
                selectOutputFile: _ => (true, "/tmp/out.txd"),
                showError: msg => error = msg,
                showWarnings: _ => { },
                captureSnapshot: _ => new TextureTxdExportSnapshot([], 0, []),
                exportTxd: (_, _, _) => throw new IOException("disk full"));

            Assert.False(failed);
            Assert.Contains("disk full", error);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ImportSoundsAsync_ToolCheckRejectedAndErrorHandling()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            bool createCalled = false;
            bool rejected = await coordinator.ImportSoundsAsync(
                raw: false,
                assetType: AssetType.Sound,
                selectSoundFiles: _ => (true, ["a.wav"]),
                confirmTools: (_, _) => false,
                getOverwrite: () => false,
                getLayerComboItemCount: () => 0,
                populateLayerComboBox: () => { },
                setRequestedAndSelectedLayerIndex: _ => { },
                onEditorUpdate: _ => { },
                setSelectedHosts: _ => { },
                setSkipNextSelectionRefresh: _ => { },
                showError: _ => { },
                createSoundsAsync: (_, _, _, _, _, _, _) =>
                {
                    createCalled = true;
                    return Task.FromResult(new List<AssetSound>());
                });

            Assert.False(rejected);
            Assert.False(createCalled);

            string error = null;
            bool failed = await coordinator.ImportSoundsAsync(
                raw: false,
                assetType: AssetType.Sound,
                selectSoundFiles: _ => (true, ["a.wav"]),
                confirmTools: (_, _) => true,
                getOverwrite: () => false,
                getLayerComboItemCount: () => 0,
                populateLayerComboBox: () => { },
                setRequestedAndSelectedLayerIndex: _ => { },
                onEditorUpdate: _ => { },
                setSelectedHosts: _ => { },
                setSkipNextSelectionRefresh: _ => { },
                showError: msg => error = msg,
                createSoundsAsync: (_, _, _, _, _, _, _) => Task.FromException<List<AssetSound>>(new InvalidOperationException("ffmpeg missing")));

            Assert.False(failed);
            Assert.Contains("ffmpeg missing", error);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportAllSoundsWavAndRawAsync_CancelledOrEmpty_ReturnsExpected()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            bool wavRejected = await coordinator.ExportAllSoundsWavAsync(
                selectOutputFolder: _ => (true, "/tmp/wav"),
                confirmVgmstream: (_, _) => false,
                showError: _ => { },
                showWarnings: _ => { });
            Assert.False(wavRejected);

            bool wavEmpty = await coordinator.ExportAllSoundsWavAsync(
                selectOutputFolder: _ => (true, "/tmp/wav"),
                confirmVgmstream: (_, _) => true,
                showError: _ => { },
                showWarnings: _ => { });
            Assert.True(wavEmpty);

            bool rawEmpty = await coordinator.ExportAllSoundsRawAsync(
                selectOutputFolder: _ => (true, "/tmp/raw"),
                showError: _ => { },
                showWarnings: _ => { });
            Assert.True(rawEmpty);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportRawAssetsAsync_SingleAndMultiAssetAndWriteError()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(archive, "asset_one");
            AssetHost h2 = AddTestHost(archive, "asset_two");
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            var written = new Dictionary<string, byte[]>();

            bool singleOk = await coordinator.ExportRawAssetsAsync(
                selectedHosts: [h1],
                selectSingleSaveFile: (_, _) => (true, "/tmp/one.bin"),
                selectOutputFolder: _ => (false, null),
                showError: _ => { },
                showWarnings: _ => { },
                writeBytes: (path, data) => written[path] = data);

            Assert.True(singleOk);
            Assert.True(written.ContainsKey("/tmp/one.bin"));

            written.Clear();
            bool multiOk = await coordinator.ExportRawAssetsAsync(
                selectedHosts: [h1, h2],
                selectSingleSaveFile: (_, _) => (false, null),
                selectOutputFolder: _ => (true, "/tmp/raw_out"),
                showError: _ => { },
                showWarnings: _ => { },
                writeBytes: (path, data) => written[path] = data);

            Assert.True(multiOk);
            Assert.Equal(2, written.Count);

            string writeError = null;
            bool failed = await coordinator.ExportRawAssetsAsync(
                selectedHosts: [h1],
                selectSingleSaveFile: (_, _) => (true, "/tmp/one.bin"),
                selectOutputFolder: _ => (false, null),
                showError: msg => writeError = msg,
                showWarnings: _ => { },
                writeBytes: (_, _) => throw new IOException("write fail"));

            Assert.False(failed);
            Assert.Contains("write fail", writeError);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ExportRawAssetSnapshot_RecordsPerItemFailuresAndRespectsCancellation()
    {
        var items = new[]
        {
            new ArchiveEditor.RawAssetExportItem("good", [1]),
            new ArchiveEditor.RawAssetExportItem("bad", [2])
        };

        var errors = ArchiveMediaTransferCoordinator.ExportRawAssetSnapshot(
            items,
            "/tmp/out",
            cancellationToken: TestContext.Current.CancellationToken,
            writeBytes: (path, _) =>
            {
                if (path.EndsWith("bad", StringComparison.Ordinal))
                    throw new IOException("denied");
            });

        Assert.Single(errors);
        Assert.Contains("bad", errors[0]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>((Action)(() =>
            ArchiveMediaTransferCoordinator.ExportRawAssetSnapshot(items, "/tmp/out", cancellationToken: cts.Token, writeBytes: (_, _) => { })));
    }

    private sealed class NoopScope : IDisposable
    {
        public void Dispose() { }
    }
}
