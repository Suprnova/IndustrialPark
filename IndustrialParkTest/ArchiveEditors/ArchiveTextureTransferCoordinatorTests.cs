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

public class ArchiveTextureTransferCoordinatorTests
{
    [Fact]
    public async Task ImportTexturesAsync_CancelledOrNullRecords_ReturnsFalse()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();
        var coordinator = new ArchiveTextureTransferCoordinator(guard, editorHost);

        bool imported = await coordinator.ImportTexturesAsync(
            getAssetsAsync: _ => Task.FromResult(((List<AssetRecord>)null, false)));

        Assert.False(imported);
        Assert.False(editorHost.NewLayerCreatedNoticeShown);
    }

    [Fact]
    public async Task ImportTexturesAsync_HostCancelAndDrain_CancelsTokenAndSkipsArchiveMutation()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();
        var coordinator = new ArchiveTextureTransferCoordinator(guard, editorHost);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceledWait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool tokenCanceled = false;
        int initialAssetCount = archive.AssetCount;

        Task<bool> importTask = coordinator.ImportTexturesAsync(
            getAssetsAsync: async (_, ct) =>
            {
                using var registration = ct.Register(() => canceledWait.TrySetCanceled(ct));
                started.TrySetResult();
                try
                {
                    await canceledWait.Task;
                }
                catch (OperationCanceledException)
                {
                    tokenCanceled = true;
                    throw;
                }

                return ([new AssetRecord("tex.RW3", new AssetKind(AssetType.Texture), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform)], true);
            });

        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await host.CancelAndDrainAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        bool imported = await importTask.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.False(imported);
        Assert.True(tokenCanceled);
        Assert.Empty(editorHost.EditorUpdates);
        Assert.False(editorHost.NewLayerCreatedNoticeShown);
        Assert.Equal(initialAssetCount, archive.AssetCount);
    }

    [Fact]
    public async Task ExportAllTexturesAsync_ReferencePath_HappyPathWarningsErrorAndCancel()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();

        var warningCoordinator = new ArchiveTextureTransferCoordinator(
            guard,
            editorHost,
            new FakeTextureTransferBackend
            {
                ExportTexturesAsPngFunc = (_, _, _, _) => ["Unable to export texture broken: corrupt"]
            });

        bool ok = await warningCoordinator.ExportAllTexturesAsync(
            selectOutputFolder: _ => (true, "/tmp/tex_ref"));

        Assert.True(ok);
        Assert.Null(editorHost.LastError);
        Assert.Equal(["Unable to export texture broken: corrupt"], editorHost.LastWarnings);
        Assert.Equal("Export Warnings", editorHost.LastWarningsTitle);

        editorHost.ClearNotifications();
        var failingCoordinator = new ArchiveTextureTransferCoordinator(
            guard,
            editorHost,
            new FakeTextureTransferBackend
            {
                ExportTexturesAsPngFunc = (_, _, _, _) => throw new InvalidOperationException("png write failed")
            });

        bool failed = await failingCoordinator.ExportAllTexturesAsync(
            selectOutputFolder: _ => (true, "/tmp/tex_fail"));

        Assert.False(failed);
        Assert.Contains("png write failed", editorHost.LastError);
        Assert.Null(editorHost.LastWarnings);

        editorHost.ClearNotifications();
        var cancelingCoordinator = new ArchiveTextureTransferCoordinator(
            guard,
            editorHost,
            new FakeTextureTransferBackend
            {
                ExportTexturesAsPngFunc = (_, _, _, ct) =>
                {
                    host.Cancel();
                    ct.ThrowIfCancellationRequested();
                    return ["should not show"];
                }
            });

        bool canceled = await cancelingCoordinator.ExportAllTexturesAsync(
            selectOutputFolder: _ => (true, "/tmp/tex_ref_cancel"));

        Assert.False(canceled);
        Assert.Null(editorHost.LastError);
        Assert.Null(editorHost.LastWarnings);

        bool promptCanceled = await warningCoordinator.ExportAllTexturesAsync(
            selectOutputFolder: _ => (false, null));
        Assert.False(promptCanceled);
    }

    [Fact]
    public async Task ImportTxdAsync_HappyPathErrorAndCancel()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();

        var okCoordinator = new ArchiveTextureTransferCoordinator(
            guard,
            editorHost,
            new FakeTextureTransferBackend { ImportTxdFunc = (_, _) => [] });

        bool ok = await okCoordinator.ImportTxdAsync(
            selectTxdFile: _ => (true, "textures.txd"));

        Assert.True(ok);
        Assert.Empty(editorHost.EditorUpdates);
        Assert.Null(editorHost.LastError);

        var failingCoordinator = new ArchiveTextureTransferCoordinator(
            guard,
            editorHost,
            new FakeTextureTransferBackend
            {
                ImportTxdFunc = (_, _) => throw new InvalidOperationException("bad txd")
            });

        bool failed = await failingCoordinator.ImportTxdAsync(
            selectTxdFile: _ => (true, "broken.txd"));

        Assert.False(failed);
        Assert.Contains("bad txd", editorHost.LastError);

        bool canceled = await okCoordinator.ImportTxdAsync(
            selectTxdFile: _ => (false, null));

        Assert.False(canceled);
    }

    [Fact]
    public async Task ExportTxdAsync_ReferencePath_HappyPathErrorAndCancelSuppressesWarnings()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();

        var warningCoordinator = new ArchiveTextureTransferCoordinator(
            guard,
            editorHost,
            new FakeTextureTransferBackend
            {
                ExportTxdAction = (_, _, prompt, _) => prompt.ShowMessage("Unable to add broken to TXD archive: corrupt")
            });

        bool ok = await warningCoordinator.ExportTxdAsync(
            selectOutputFile: _ => (true, "/tmp/ref_out.txd"));

        Assert.True(ok);
        Assert.Null(editorHost.LastError);
        Assert.Equal(["Unable to add broken to TXD archive: corrupt"], editorHost.LastWarnings);
        Assert.Equal("Export TXD Warnings", editorHost.LastWarningsTitle);

        editorHost.ClearNotifications();
        var failingCoordinator = new ArchiveTextureTransferCoordinator(
            guard,
            editorHost,
            new FakeTextureTransferBackend
            {
                ExportTxdAction = (_, _, _, _) => throw new IOException("disk full")
            });

        bool failed = await failingCoordinator.ExportTxdAsync(
            selectOutputFile: _ => (true, "/tmp/out.txd"));

        Assert.False(failed);
        Assert.Contains("disk full", editorHost.LastError);

        editorHost.ClearNotifications();
        var cancelingCoordinator = new ArchiveTextureTransferCoordinator(
            guard,
            editorHost,
            new FakeTextureTransferBackend
            {
                ExportTxdAction = (_, _, prompt, ct) =>
                {
                    prompt.ShowMessage("warning before cancel");
                    host.Cancel();
                    ct.ThrowIfCancellationRequested();
                }
            });

        bool canceled = await cancelingCoordinator.ExportTxdAsync(
            selectOutputFile: _ => (true, "/tmp/ref_cancel.txd"));

        Assert.False(canceled);
        Assert.Null(editorHost.LastError);
        Assert.Null(editorHost.LastWarnings);
    }
}
