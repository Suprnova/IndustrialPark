using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.Archives;

public class ArchiveIoBoundaryTests
{
    #region IArchiveFileMetadataReader & ArchiveFilesizeStatusHelper

    [Fact]
    public async Task FileSystemArchiveFileMetadataReader_ReturnsLengthForExistingFile()
    {
        string tempFile = Path.GetTempFileName();
        try
        {
            byte[] payload = new byte[2048];
            await File.WriteAllBytesAsync(tempFile, payload, TestContext.Current.CancellationToken);

            long? length = await FileSystemArchiveFileMetadataReader.Instance.TryGetFileSizeAsync(
                tempFile,
                TestContext.Current.CancellationToken);

            Assert.Equal(2048L, length);

            string formatted = await ArchiveFilesizeStatusHelper.FormatFilesizeStatusAsync(
                tempFile,
                FileSystemArchiveFileMetadataReader.Instance,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(ArchiveSizeFormatter.FormatSize(2048L), formatted);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task FileSystemArchiveFileMetadataReader_ReturnsNullAndFallbackForMissingFile()
    {
        string missingPath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.hip");

        long? length = await FileSystemArchiveFileMetadataReader.Instance.TryGetFileSizeAsync(
            missingPath,
            TestContext.Current.CancellationToken);

        Assert.Null(length);

        string formatted = await ArchiveFilesizeStatusHelper.FormatFilesizeStatusAsync(
            missingPath,
            FileSystemArchiveFileMetadataReader.Instance,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ArchiveFilesizeStatusHelper.DefaultUnavailableText, formatted);
    }

    [Fact]
    public async Task FormatFilesizeStatusAsync_ReturnsEmptyForEmptySentinelWithoutCallingReader()
    {
        bool called = false;
        var reader = new DelegateFileMetadataReader((_, _) =>
        {
            called = true;
            return Task.FromResult<long?>(123);
        });

        string result = await ArchiveFilesizeStatusHelper.FormatFilesizeStatusAsync(
            "Empty",
            reader,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, result);
        Assert.False(called);
    }

    [Fact]
    public async Task FormatFilesizeStatusAsync_ReturnsFallbackWhenReaderThrowsIoException()
    {
        var reader = new DelegateFileMetadataReader((_, _) =>
            Task.FromException<long?>(new IOException("disk disconnected")));

        string result = await ArchiveFilesizeStatusHelper.FormatFilesizeStatusAsync(
            "/some/moved/archive.hip",
            reader,
            fallbackText: "N/A",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("N/A", result);
    }

    [Fact]
    public async Task FormatFilesizeStatusAsync_PropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveFilesizeStatusHelper.FormatFilesizeStatusAsync(
                "/some/archive.hip",
                FileSystemArchiveFileMetadataReader.Instance,
                cancellationToken: cts.Token));
    }

    #endregion

    #region IRawAssetFileLoader & RawAssetFileLoaderHelper

    [Fact]
    public async Task FileSystemRawAssetFileLoader_ReadsFilesAsynchronously()
    {
        string tempFile1 = Path.GetTempFileName();
        string tempFile2 = Path.GetTempFileName();
        try
        {
            byte[] bytes1 = [1, 2, 3, 4];
            byte[] bytes2 = [10, 20, 30];
            await File.WriteAllBytesAsync(tempFile1, bytes1, TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(tempFile2, bytes2, TestContext.Current.CancellationToken);

            RawAssetFileLoadResult result = await RawAssetFileLoaderHelper.LoadFilesAsync(
                [tempFile1, tempFile2],
                FileSystemRawAssetFileLoader.Instance,
                TestContext.Current.CancellationToken);

            Assert.Empty(result.Errors);
            Assert.Equal(2, result.LoadedFiles.Count);
            Assert.Equal(tempFile1, result.LoadedFiles[0].FilePath);
            Assert.Equal(bytes1, result.LoadedFiles[0].Data);
            Assert.Equal(tempFile2, result.LoadedFiles[1].FilePath);
            Assert.Equal(bytes2, result.LoadedFiles[1].Data);
        }
        finally
        {
            if (File.Exists(tempFile1))
                File.Delete(tempFile1);
            if (File.Exists(tempFile2))
                File.Delete(tempFile2);
        }
    }

    [Fact]
    public async Task RawAssetFileLoaderHelper_CollectsErrorsWhileLoadingValidSiblingFiles()
    {
        var loader = new DelegateRawAssetFileLoader((path, _) =>
        {
            if (path.EndsWith("bad.raw", StringComparison.Ordinal))
                return Task.FromException<byte[]>(new IOException("access denied"));
            return Task.FromResult(new byte[] { 0xAB, 0xCD });
        });

        RawAssetFileLoadResult result = await RawAssetFileLoaderHelper.LoadFilesAsync(
            ["good1.raw", "bad.raw", "good2.raw"],
            loader,
            TestContext.Current.CancellationToken);

        Assert.Equal(2, result.LoadedFiles.Count);
        Assert.Equal("good1.raw", result.LoadedFiles[0].FilePath);
        Assert.Equal("good2.raw", result.LoadedFiles[1].FilePath);
        Assert.Single(result.Errors);
        Assert.Equal("bad.raw", result.Errors[0].FilePath);
        Assert.IsType<IOException>(result.Errors[0].Error);
    }

    [Fact]
    public async Task RawAssetFileLoaderHelper_PropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        int readCount = 0;

        var loader = new DelegateRawAssetFileLoader((_, ct) =>
        {
            readCount++;
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new byte[] { 1 });
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RawAssetFileLoaderHelper.LoadFilesAsync(
                ["first.raw", "second.raw"],
                loader,
                cts.Token));

        Assert.Equal(1, readCount);
    }

    #endregion

    #region TextureRefreshCoordinator

    [Fact]
    public async Task TextureRefreshCoordinator_PreDecodesOffThreadThenClearsUploadsRecalculatesAndReleasesBuffers()
    {
        var steps = new List<string>();
        PreDecodedTexture decodedTexture = CreateDummyPreDecodedTexture(1, "tex_a");
        PreDecodedTextureBatch createdBatch = null;
        IReadOnlyList<TextureDecodeError> reportedDecodeErrors = null;

        using var ioCoordinator = new ArchiveIoCoordinator();

        ArchiveIoOutcome<PreDecodedTextureBatch> outcome = await TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            Array.Empty<AssetRWTX>(),
            preDecode: (_, _) =>
            {
                steps.Add("preDecode");
                createdBatch = new PreDecodedTextureBatch(
                    [decodedTexture],
                    [new TextureDecodeError(2, "tex_bad", "decode failed")]);
                return createdBatch;
            },
            clearTextures: () => steps.Add("clear"),
            uploadTextures: batch =>
            {
                steps.Add("upload");
                Assert.Same(createdBatch, batch);
                Assert.NotNull(decodedTexture.Mipmaps);
            },
            recalculateMatrices: () => steps.Add("recalculate"),
            onDecodeErrors: errors =>
            {
                steps.Add("decodeErrors");
                reportedDecodeErrors = errors;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.Equal(["preDecode", "clear", "upload", "recalculate", "decodeErrors"], steps);
        Assert.NotNull(reportedDecodeErrors);
        Assert.Single(reportedDecodeErrors);
        Assert.Null(decodedTexture.Mipmaps);
        Assert.Empty(createdBatch.Textures);
    }

    [Fact]
    public async Task TextureRefreshCoordinator_ReleasesBuffersAndSkipsUiWorkWhenUploadThrows()
    {
        PreDecodedTexture decodedTexture = CreateDummyPreDecodedTexture(1, "tex_a");
        var batch = new PreDecodedTextureBatch([decodedTexture], []);
        bool recalculated = false;
        bool decodeErrorsInvoked = false;
        Exception reportedError = null;
        int onErrorCount = 0;
        bool buffersReleasedBeforeOnError = false;

        using var ioCoordinator = new ArchiveIoCoordinator();

        ArchiveIoOutcome<PreDecodedTextureBatch> outcome = await TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            Array.Empty<AssetRWTX>(),
            preDecode: (_, _) => batch,
            clearTextures: () => { },
            uploadTextures: _ => throw new InvalidOperationException("D3D upload failed"),
            recalculateMatrices: () => recalculated = true,
            onDecodeErrors: _ => decodeErrorsInvoked = true,
            onError: ex =>
            {
                onErrorCount++;
                reportedError = ex;
                buffersReleasedBeforeOnError = decodedTexture.Mipmaps == null && batch.Textures.Count == 0;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Executed);
        Assert.False(outcome.Canceled);
        Assert.False(outcome.Succeeded);
        Assert.IsType<InvalidOperationException>(outcome.Error);
        Assert.Same(outcome.Error, reportedError);
        Assert.Equal(1, onErrorCount);
        Assert.True(buffersReleasedBeforeOnError);
        Assert.False(recalculated);
        Assert.False(decodeErrorsInvoked);
        Assert.Null(decodedTexture.Mipmaps);
        Assert.Empty(batch.Textures);
    }

    [Fact]
    public async Task TextureRefreshCoordinator_CatchesRecalculateMatricesErrorReleasesBuffersAndInvokesOnErrorOnce()
    {
        PreDecodedTexture decodedTexture = CreateDummyPreDecodedTexture(1, "tex_a");
        var batch = new PreDecodedTextureBatch(
            [decodedTexture],
            [new TextureDecodeError(2, "tex_bad", "decode failed")]);
        bool decodeErrorsInvoked = false;
        Exception reportedError = null;
        int onErrorCount = 0;

        using var ioCoordinator = new ArchiveIoCoordinator();

        ArchiveIoOutcome<PreDecodedTextureBatch> outcome = await TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            Array.Empty<AssetRWTX>(),
            preDecode: (_, _) => batch,
            clearTextures: () => { },
            uploadTextures: _ => { },
            recalculateMatrices: () => throw new ObjectDisposedException("SharpRenderer"),
            onDecodeErrors: _ => decodeErrorsInvoked = true,
            onError: ex =>
            {
                onErrorCount++;
                reportedError = ex;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Executed);
        Assert.False(outcome.Canceled);
        Assert.False(outcome.Succeeded);
        Assert.IsType<ObjectDisposedException>(outcome.Error);
        Assert.Same(outcome.Error, reportedError);
        Assert.Equal(1, onErrorCount);
        Assert.False(decodeErrorsInvoked);
        Assert.Null(decodedTexture.Mipmaps);
        Assert.Empty(batch.Textures);
    }

    [Fact]
    public async Task TextureRefreshCoordinator_SuppressesOnErrorAndReleasesBuffersWhenCommitThrowsAfterDisposal()
    {
        PreDecodedTexture decodedTexture = CreateDummyPreDecodedTexture(1, "tex_a");
        var batch = new PreDecodedTextureBatch([decodedTexture], []);
        bool disposed = false;
        bool recalculated = false;
        bool onErrorCalled = false;

        using var ioCoordinator = new ArchiveIoCoordinator();

        ArchiveIoOutcome<PreDecodedTextureBatch> outcome = await TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            Array.Empty<AssetRWTX>(),
            preDecode: (_, _) => batch,
            clearTextures: () => { },
            uploadTextures: _ =>
            {
                disposed = true;
                throw new ObjectDisposedException("SharpRenderer");
            },
            recalculateMatrices: () => recalculated = true,
            isDisposed: () => disposed,
            onError: _ => onErrorCalled = true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Executed);
        Assert.False(outcome.Canceled);
        Assert.False(outcome.Succeeded);
        Assert.IsType<ObjectDisposedException>(outcome.Error);
        Assert.False(recalculated);
        Assert.False(onErrorCalled);
        Assert.Null(decodedTexture.Mipmaps);
        Assert.Empty(batch.Textures);
    }

    [Fact]
    public async Task TextureRefreshCoordinator_SkipsUiWorkAndReleasesBuffersWhenDisposed()
    {
        PreDecodedTexture decodedTexture = CreateDummyPreDecodedTexture(1, "tex_a");
        var batch = new PreDecodedTextureBatch([decodedTexture], []);
        bool cleared = false;
        bool uploaded = false;
        bool recalculated = false;

        using var ioCoordinator = new ArchiveIoCoordinator();

        ArchiveIoOutcome<PreDecodedTextureBatch> outcome = await TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            Array.Empty<AssetRWTX>(),
            preDecode: (_, _) => batch,
            clearTextures: () => cleared = true,
            uploadTextures: _ => uploaded = true,
            recalculateMatrices: () => recalculated = true,
            isDisposed: () => true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.False(cleared);
        Assert.False(uploaded);
        Assert.False(recalculated);
        Assert.Null(decodedTexture.Mipmaps);
        Assert.Empty(batch.Textures);
    }

    [Fact]
    public async Task TextureRefreshCoordinator_SkipsUiWorkOnCancelOrPreDecodeError()
    {
        bool cleared = false;
        bool uploaded = false;
        bool recalculated = false;
        Exception reportedError = null;

        using var ioCoordinator = new ArchiveIoCoordinator();

        // Error case
        ArchiveIoOutcome<PreDecodedTextureBatch> errorOutcome = await TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            Array.Empty<AssetRWTX>(),
            preDecode: (_, _) => throw new InvalidDataException("corrupt texture"),
            clearTextures: () => cleared = true,
            uploadTextures: _ => uploaded = true,
            recalculateMatrices: () => recalculated = true,
            onError: ex => reportedError = ex,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(errorOutcome.Succeeded);
        Assert.IsType<InvalidDataException>(reportedError);
        Assert.False(cleared);
        Assert.False(uploaded);
        Assert.False(recalculated);

        // Cancel case
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        ArchiveIoOutcome<PreDecodedTextureBatch> cancelOutcome = await TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            Array.Empty<AssetRWTX>(),
            preDecode: (_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return new PreDecodedTextureBatch([], []);
            },
            clearTextures: () => cleared = true,
            uploadTextures: _ => uploaded = true,
            recalculateMatrices: () => recalculated = true,
            cancellationToken: cts.Token);

        Assert.True(cancelOutcome.Canceled);
        Assert.False(cleared);
        Assert.False(uploaded);
        Assert.False(recalculated);
    }

    [Fact]
    public async Task TextureRefreshCoordinator_BlocksReentrantRefreshWhileRunning()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var ioCoordinator = new ArchiveIoCoordinator();

        Task<ArchiveIoOutcome<PreDecodedTextureBatch>> first = TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            Array.Empty<AssetRWTX>(),
            preDecode: (_, _) =>
            {
                entered.TrySetResult();
                release.Task.GetAwaiter().GetResult();
                return new PreDecodedTextureBatch([], []);
            },
            clearTextures: () => { },
            uploadTextures: _ => { },
            recalculateMatrices: () => { },
            cancellationToken: TestContext.Current.CancellationToken);

        await entered.Task;

        ArchiveIoOutcome<PreDecodedTextureBatch> second = await TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            Array.Empty<AssetRWTX>(),
            preDecode: (_, _) => new PreDecodedTextureBatch([], []),
            clearTextures: () => { },
            uploadTextures: _ => { },
            recalculateMatrices: () => { },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(second.Executed);

        release.TrySetResult();
        ArchiveIoOutcome<PreDecodedTextureBatch> firstOutcome = await first;
        Assert.True(firstOutcome.Succeeded);
    }

    #endregion

    #region IArchiveDisposalCoordinator

    [Fact]
    public void ArchiveDisposalCoordinator_RunsFullLifecycleWithProgressBarOnSuccess()
    {
        var events = new List<string>();
        var fakeProgress = new FakeArchiveDisposalProgress(events);
        Action assetRemovedCallback = null;

        ArchiveDisposalCoordinator.Instance.Dispose(new ArchiveDisposalContext
        {
            ShowProgressBar = true,
            AssetCount = 2,
            CreateProgress = () => fakeProgress,
            SubscribeToAssetRemoved = cb => assetRemovedCallback = cb,
            BeforeDispose = () => events.Add("BeforeDispose"),
            BeginTextureUpdates = () => events.Add("BeginTextureUpdates"),
            DisposeArchive = () =>
            {
                events.Add("DisposeArchive");
                assetRemovedCallback?.Invoke();
                assetRemovedCallback?.Invoke();
            },
            EndTextureUpdates = () => events.Add("EndTextureUpdates"),
            AfterDisposeCleanup = () => events.Add("AfterDisposeCleanup")
        });

        Assert.Equal(2, fakeProgress.InitializedSteps);
        Assert.Equal(2, fakeProgress.StepCount);
        Assert.True(fakeProgress.Shown);
        Assert.True(fakeProgress.Closed);
        Assert.True(fakeProgress.Disposed);
        Assert.Equal(
            [
                "Progress.Initialize(2)",
                "Progress.Show",
                "BeforeDispose",
                "BeginTextureUpdates",
                "DisposeArchive",
                "Progress.PerformStep",
                "Progress.PerformStep",
                "EndTextureUpdates",
                "AfterDisposeCleanup",
                "Progress.Close",
                "Progress.Dispose"
            ],
            events);
    }

    [Fact]
    public void ArchiveDisposalCoordinator_AlwaysClosesDisposesProgressAndEndsTextureUpdatesWhenArchiveDisposeThrows()
    {
        var events = new List<string>();
        var fakeProgress = new FakeArchiveDisposalProgress(events);

        var ex = Assert.Throws<InvalidOperationException>((Action)(() =>
            ArchiveDisposalCoordinator.Instance.Dispose(new ArchiveDisposalContext
            {
                ShowProgressBar = true,
                AssetCount = 5,
                CreateProgress = () => fakeProgress,
                BeforeDispose = () => events.Add("BeforeDispose"),
                BeginTextureUpdates = () => events.Add("BeginTextureUpdates"),
                DisposeArchive = () =>
                {
                    events.Add("DisposeArchive");
                    throw new InvalidOperationException("dispose failed");
                },
                EndTextureUpdates = () => events.Add("EndTextureUpdates"),
                AfterDisposeCleanup = () => events.Add("AfterDisposeCleanup")
            })));

        Assert.Equal("dispose failed", ex.Message);
        Assert.True(fakeProgress.Closed);
        Assert.True(fakeProgress.Disposed);
        Assert.Contains("EndTextureUpdates", events);
        Assert.Contains("AfterDisposeCleanup", events);
        Assert.Contains("Progress.Close", events);
        Assert.Contains("Progress.Dispose", events);
    }

    [Fact]
    public void ArchiveDisposalCoordinator_SkipsEndTextureUpdatesIfBeforeDisposeThrowsButStillCleansUpAndClosesProgress()
    {
        var events = new List<string>();
        var fakeProgress = new FakeArchiveDisposalProgress(events);

        Assert.Throws<InvalidOperationException>((Action)(() =>
            ArchiveDisposalCoordinator.Instance.Dispose(new ArchiveDisposalContext
            {
                ShowProgressBar = true,
                AssetCount = 1,
                CreateProgress = () => fakeProgress,
                BeforeDispose = () => throw new InvalidOperationException("before failed"),
                BeginTextureUpdates = () => events.Add("BeginTextureUpdates"),
                DisposeArchive = () => events.Add("DisposeArchive"),
                EndTextureUpdates = () => events.Add("EndTextureUpdates"),
                AfterDisposeCleanup = () => events.Add("AfterDisposeCleanup")
            })));

        Assert.DoesNotContain("BeginTextureUpdates", events);
        Assert.DoesNotContain("EndTextureUpdates", events);
        Assert.Contains("AfterDisposeCleanup", events);
        Assert.True(fakeProgress.Closed);
        Assert.True(fakeProgress.Disposed);
    }

    [Fact]
    public void ArchiveDisposalCoordinator_DisposesProgressEvenIfCloseThrows()
    {
        var events = new List<string>();
        var fakeProgress = new FakeArchiveDisposalProgress(events, throwOnClose: true);

        Assert.Throws<InvalidOperationException>((Action)(() =>
            ArchiveDisposalCoordinator.Instance.Dispose(new ArchiveDisposalContext
            {
                ShowProgressBar = true,
                AssetCount = 1,
                CreateProgress = () => fakeProgress,
                DisposeArchive = () => events.Add("DisposeArchive"),
                AfterDisposeCleanup = () => events.Add("AfterDisposeCleanup")
            })));

        Assert.True(fakeProgress.Disposed);
        Assert.Contains("AfterDisposeCleanup", events);
        Assert.Contains("Progress.Dispose", events);
    }

    #endregion

    #region PrepareAssetRecordsForImport

    [Fact]
    public void PrepareAssetRecordsForImport_DeduplicatesAssetKindsAndReportsProgress()
    {
        var records = new List<AssetRecord>
        {
            new("asset_a", AssetType.SimpleObject, AssetFlags.None, [1, 2], GameVersion.BFBB, Platform.GameCube),
            new("asset_b", AssetType.SimpleObject, AssetFlags.None, [3, 4], GameVersion.BFBB, Platform.GameCube),
            new("asset_c", AssetType.Texture, AssetFlags.None, [5, 6], GameVersion.BFBB, Platform.GameCube)
        };
        var reported = new List<OperationProgress>();
        var progress = new SyncProgress<OperationProgress>(p => reported.Add(p));

        var prepared = ArchiveEditorLayerAndImportHelper.PrepareAssetRecordsForImport(
            records,
            progress,
            TestContext.Current.CancellationToken);

        Assert.Equal(3, prepared.Records.Count);
        Assert.Equal(2, prepared.AssetKinds.Count);
        Assert.Equal((AssetKind)AssetType.SimpleObject, prepared.AssetKinds[0]);
        Assert.Equal((AssetKind)AssetType.Texture, prepared.AssetKinds[1]);
        Assert.Equal(3, reported.Count);
        Assert.Equal(3, reported[^1].Completed);
        Assert.Equal(3, reported[^1].Total);
    }

    [Fact]
    public void PrepareAssetRecordsForImport_RespectsCancellation()
    {
        var records = new List<AssetRecord>
        {
            new("asset_a", AssetType.SimpleObject, AssetFlags.None, [1], GameVersion.BFBB, Platform.GameCube)
        };
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>((Action)(() =>
            ArchiveEditorLayerAndImportHelper.PrepareAssetRecordsForImport(records, cancellationToken: cts.Token)));
    }

    #endregion

    private static PreDecodedTexture CreateDummyPreDecodedTexture(uint assetId, string name) =>
        new(assetId, name, name, null, 2, 2, [[1, 2, 3, 4]]);

    private sealed class DelegateFileMetadataReader(Func<string, CancellationToken, Task<long?>> callback)
        : IArchiveFileMetadataReader
    {
        public Task<long?> TryGetFileSizeAsync(string filePath, CancellationToken cancellationToken = default) =>
            callback(filePath, cancellationToken);
    }

    private sealed class DelegateRawAssetFileLoader(Func<string, CancellationToken, Task<byte[]>> callback)
        : IRawAssetFileLoader
    {
        public Task<byte[]> ReadAllBytesAsync(string filePath, CancellationToken cancellationToken = default) =>
            callback(filePath, cancellationToken);
    }

    private sealed class FakeArchiveDisposalProgress(List<string> events, bool throwOnClose = false)
        : IArchiveDisposalProgress
    {
        public int InitializedSteps { get; private set; }
        public bool Shown { get; private set; }
        public int StepCount { get; private set; }
        public bool Closed { get; private set; }
        public bool Disposed { get; private set; }

        public void Initialize(int totalSteps)
        {
            InitializedSteps = totalSteps;
            events.Add($"Progress.Initialize({totalSteps})");
        }

        public void Show()
        {
            Shown = true;
            events.Add("Progress.Show");
        }

        public void PerformStep()
        {
            StepCount++;
            events.Add("Progress.PerformStep");
        }

        public void Close()
        {
            Closed = true;
            events.Add("Progress.Close");
            if (throwOnClose)
                throw new InvalidOperationException("close failed");
        }

        public void Dispose()
        {
            Disposed = true;
            events.Add("Progress.Dispose");
        }
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
