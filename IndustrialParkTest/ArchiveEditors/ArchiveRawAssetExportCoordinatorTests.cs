using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveRawAssetExportCoordinatorTests
{
    [Fact]
    public async Task ExportRawAssetsAsync_SingleAndMultiAssetAndWriteError()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        AssetHost h1 = ArchiveMediaTransferTestSupport.AddTestHost(archive, "asset_one");
        AssetHost h2 = ArchiveMediaTransferTestSupport.AddTestHost(archive, "asset_two");
        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();
        var writer = new FakeRawAssetExportWriter();
        var coordinator = new ArchiveRawAssetExportCoordinator(guard, editorHost, writer);

        bool singleOk = await coordinator.ExportRawAssetsAsync(
            selectedHosts: [h1],
            selectSingleSaveFile: (_, _) => (true, "/tmp/one.bin"),
            selectOutputFolder: _ => (false, null));

        Assert.True(singleOk);
        Assert.True(writer.Written.ContainsKey("/tmp/one.bin"));
        Assert.Empty(editorHost.Errors);

        writer.Written.Clear();
        bool multiOk = await coordinator.ExportRawAssetsAsync(
            selectedHosts: [h1, h2],
            selectSingleSaveFile: (_, _) => (false, null),
            selectOutputFolder: _ => (true, "/tmp/raw_out"));

        Assert.True(multiOk);
        Assert.Equal(2, writer.Written.Count);
        Assert.Empty(editorHost.Errors);

        var failingCoordinator = new ArchiveRawAssetExportCoordinator(
            guard,
            editorHost,
            new FakeRawAssetExportWriter((_, _) => throw new IOException("write fail")));

        bool failed = await failingCoordinator.ExportRawAssetsAsync(
            selectedHosts: [h1],
            selectSingleSaveFile: (_, _) => (true, "/tmp/one.bin"),
            selectOutputFolder: _ => (false, null));

        Assert.False(failed);
        Assert.Contains("write fail", editorHost.LastError);
        Assert.Null(editorHost.Errors[^1].Title);
    }

    [Fact]
    public void ExportRawAssetReferences_RecordsPerItemFailuresAndRespectsCancellation()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        AssetHost good = ArchiveMediaTransferTestSupport.AddTestHost(archive, "good");
        AssetHost bad = ArchiveMediaTransferTestSupport.AddTestHost(archive, "bad");
        var items = ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences([good, bad]);

        var writer = new FakeRawAssetExportWriter((path, _) =>
        {
            if (path.EndsWith("bad", StringComparison.Ordinal))
                throw new IOException("denied");
        });

        var options = new ArchiveRawAssetExportCoordinator.RawAssetExportOptions(
            archive.Game,
            archive.Platform,
            "/tmp/out",
            writer);

        var errors = ArchiveRawAssetExportCoordinator.ExportRawAssetReferences(
            items,
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(errors);
        Assert.Contains("bad", errors[0]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>((Action)(() =>
            ArchiveRawAssetExportCoordinator.ExportRawAssetReferences(
                items,
                new ArchiveRawAssetExportCoordinator.RawAssetExportOptions(
                    archive.Game,
                    archive.Platform,
                    "/tmp/out",
                    new FakeRawAssetExportWriter((_, _) => { })),
                cancellationToken: cts.Token)));
    }

    [Fact]
    public async Task ExportRawAssetsAsync_SingleAssetRemovedDuringSaveDialog_ReturnsFalseWithoutExporting()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        AssetHost h1 = ArchiveMediaTransferTestSupport.AddTestHost(archive, "removed_during_save");
        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();
        var writer = new FakeRawAssetExportWriter();
        var coordinator = new ArchiveRawAssetExportCoordinator(guard, editorHost, writer);

        bool ok = await coordinator.ExportRawAssetsAsync(
            selectedHosts: [h1],
            selectSingleSaveFile: (arch, _) =>
            {
                arch.RemoveAsset(h1.AssetID, false);
                return (true, "/tmp/removed.bin");
            },
            selectOutputFolder: _ => (false, null));

        Assert.False(ok);
        Assert.Empty(editorHost.Errors);
        Assert.Empty(editorHost.Warnings);
        Assert.Empty(writer.Written);
    }

    [Fact]
    public async Task ExportRawAssetsAsync_BulkStreaming_AvoidsCollisions_AndRespectsMidExportCancellation()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        AssetHost h1 = ArchiveMediaTransferTestSupport.AddTestHost(archive, "dup_raw");
        AssetHost h2 = ArchiveMediaTransferTestSupport.AddTestHost(archive, "dup_raw");
        AssetHost h3 = ArchiveMediaTransferTestSupport.AddTestHost(archive, "third_raw");
        AssetHost[] selected = [h1, h2, h3];

        var streamWriter = new FakeRawAssetExportWriter();
        var refItems = ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences(selected);
        var streamErrors = ArchiveRawAssetExportCoordinator.ExportRawAssetReferences(
            refItems,
            new ArchiveRawAssetExportCoordinator.RawAssetExportOptions(archive.Game, archive.Platform, "/tmp/raw_parity", streamWriter),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(streamErrors);
        Assert.Equal(3, streamWriter.Written.Count);
        foreach (byte[] bytes in streamWriter.Written.Values)
            Assert.Equal([1, 2, 3, 4], bytes);

        using (var preCanceled = new CancellationTokenSource())
        {
            preCanceled.Cancel();
            int calls = 0;
            Assert.Throws<OperationCanceledException>((Action)(() =>
                ArchiveRawAssetExportCoordinator.ExportRawAssetReferences(
                    refItems,
                    new ArchiveRawAssetExportCoordinator.RawAssetExportOptions(
                        archive.Game,
                        archive.Platform,
                        "/tmp/raw_cancel",
                        new FakeRawAssetExportWriter((_, _) => calls++)),
                    cancellationToken: preCanceled.Token)));
            Assert.Equal(0, calls);
        }

        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();

        int writeCount = 0;
        var coordinator = new ArchiveRawAssetExportCoordinator(
            guard,
            editorHost,
            new FakeRawAssetExportWriter((_, _) =>
            {
                writeCount++;
                host.Cancel();
            }));

        bool result = await coordinator.ExportRawAssetsAsync(
            selectedHosts: selected,
            selectSingleSaveFile: (_, _) => (false, null),
            selectOutputFolder: _ => (true, "/tmp/raw_cancel_mid"));

        Assert.False(result);
        Assert.Empty(editorHost.Errors);
        Assert.Empty(editorHost.Warnings);
        Assert.Equal(1, writeCount);
    }

    [Theory]
    [InlineData("disposed", false)]
    [InlineData("disposed", true)]
    [InlineData("disposing", false)]
    [InlineData("disposing", true)]
    [InlineData("closing", false)]
    [InlineData("closing", true)]
    [InlineData("switched", false)]
    [InlineData("switched", true)]
    public async Task ExportRawAssetsAsync_SingleAsset_PostAwaitTeardownOrArchiveSwitch_ReturnsFalseAndSuppressesError(
        string teardownKind,
        bool writeThrows)
    {
        using var initialArchive = ArchiveMediaTransferTestSupport.CreateArchive();
        using var switchedArchive = ArchiveMediaTransferTestSupport.CreateArchive();
        AssetHost h1 = ArchiveMediaTransferTestSupport.AddTestHost(initialArchive, "single_teardown");

        Archive currentArchive = initialArchive;
        bool disposed = false;
        bool disposing = false;
        bool closing = false;

        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(
            host,
            () => Volatile.Read(ref currentArchive),
            isDisposed: () => Volatile.Read(ref disposed),
            isDisposing: () => Volatile.Read(ref disposing),
            isClosing: () => Volatile.Read(ref closing));
        var editorHost = new FakeArchiveMediaEditorHost();

        var writer = new FakeRawAssetExportWriter((_, _) =>
        {
            switch (teardownKind)
            {
                case "disposed":
                    Volatile.Write(ref disposed, true);
                    break;
                case "disposing":
                    Volatile.Write(ref disposing, true);
                    break;
                case "closing":
                    Volatile.Write(ref closing, true);
                    break;
                case "switched":
                    Volatile.Write(ref currentArchive, switchedArchive);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(teardownKind));
            }

            if (writeThrows)
                throw new IOException("disk write failed after teardown");
        });

        var coordinator = new ArchiveRawAssetExportCoordinator(guard, editorHost, writer);

        bool succeeded = await coordinator.ExportRawAssetsAsync(
            selectedHosts: [h1],
            selectSingleSaveFile: (_, _) => (true, "/tmp/single_teardown.bin"),
            selectOutputFolder: _ => (false, null))
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.False(succeeded);
        Assert.Empty(editorHost.Errors);
        Assert.Empty(editorHost.Warnings);
    }
}
