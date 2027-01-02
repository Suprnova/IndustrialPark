using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class ArchiveEditorTeardownAndSnapshotTests
{
    private sealed class FakeProgressHost : IAsyncProgressHost
    {
        public bool IsDisposed { get; set; }
        public void SetEnabled(bool enabled) { }
    }

    private static Archive CreateHeadlessArchive()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetRWTX CreatePcTextureAsset(string assetName, byte r, byte g, byte b, byte a = 255)
    {
        var rwVersion = new RWVersion(3, 5, 0, 0);
        byte[] pixels =
        [
            b, g, r, a, b, g, r, a,
            b, g, r, a, b, g, r, a,
        ];

        var native = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                textureName = assetName,
                alphaName = "",
                width = 2,
                height = 2,
                mipMapCount = 1,
                addressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
                addressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
                filterMode = TextureFilterMode.FILTERLINEAR,
                bitDepth = 32,
                platformType = TexturePlatformID.PCD3D8,
                compression = 0,
                hasAlpha = true,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                type = 4,
                mipMaps = [new MipMapEntry(pixels.Length, pixels)],
            },
            textureNativeExtension = new Extension_0003()
        };

        byte[] txdBytes = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(native), rwVersion);
        return new AssetRWTX(assetName, txdBytes);
    }

    [Fact]
    public async Task TeardownCoordinator_IsIdempotentAcrossRepeatedCloseAndDisposeCalls()
    {
        int uiDisposeCount = 0;
        int archiveDisposeCount = 0;
        int coordinatorDisposeCount = 0;
        int cancelCount = 0;
        int drainCount = 0;

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => false,
            cancelOperations: () => cancelCount++,
            cancelAndDrainAsync: _ =>
            {
                drainCount++;
                return Task.CompletedTask;
            },
            disposeUiResources: () => uiDisposeCount++,
            disposeArchiveAndSubscriptions: _ => archiveDisposeCount++,
            disposeCoordinators: () => coordinatorDisposeCount++);

        await teardown.CloseAsync(showProgressBar: true, TestContext.Current.CancellationToken);
        await teardown.CloseAsync(showProgressBar: false, TestContext.Current.CancellationToken);
        teardown.CompleteCloseSynchronously(showProgressBar: true);
        teardown.DisposeSynchronously();
        teardown.DisposeSynchronously();

        Assert.True(teardown.IsClosing);
        Assert.True(teardown.IsTeardownComplete);
        Assert.Equal(1, uiDisposeCount);
        Assert.Equal(1, archiveDisposeCount);
        Assert.Equal(1, coordinatorDisposeCount);
        Assert.Equal(1, drainCount);
        Assert.True(cancelCount >= 1);
    }

    [Fact]
    public async Task TeardownCoordinator_CloseAsync_DrainsCancellableOperationBeforeDisposingArchive()
    {
        using var runner = new AsyncOperationRunner();
        var host = new FakeProgressHost();
        ArchiveEditorTeardownCoordinator teardown = null;
        using var ioCoordinator = new ArchiveIoCoordinator(
            setUiInteractive: _ => { },
            sharedRunner: runner,
            isExternalBusy: () => teardown?.IsClosing ?? false);

        var events = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: runner.CancelAndDrainAsync,
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchiveAndSubscriptions: _ => events.Add("dispose-archive"),
            disposeCoordinators: () => events.Add("dispose-coordinators"));

        Task<ArchiveIoOutcome<bool>> activeOp = ioCoordinator.RunAsync(
            "Long Cancellable Op",
            async (_, ct) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), ct);
                }
                finally
                {
                    await allowFinish.Task;
                    events.Add("worker-finished");
                }
            },
            cancellable: true,
            cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;

        Task closeTask = teardown.CloseAsync(showProgressBar: false, TestContext.Current.CancellationToken);
        Assert.True(teardown.IsClosing);
        Assert.False(closeTask.IsCompleted);

        // New operations must be blocked once closing begins
        ArchiveIoOutcome<bool> rejected = await ioCoordinator.RunAsync(
            "Rejected Op",
            (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(rejected.Executed);

        allowFinish.TrySetResult();
        await closeTask;
        ArchiveIoOutcome<bool> activeOutcome = await activeOp;

        Assert.True(activeOutcome.Canceled);
        Assert.True(teardown.IsTeardownComplete);
        Assert.Equal(["worker-finished", "dispose-ui", "dispose-archive", "dispose-coordinators"], events);
    }

    [Fact]
    public async Task TeardownCoordinator_CloseAsync_DrainsNonCancellableOperationBeforeDisposingArchive()
    {
        using var runner = new AsyncOperationRunner();
        var events = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: runner.CancelAndDrainAsync,
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchiveAndSubscriptions: _ => events.Add("dispose-archive"),
            disposeCoordinators: () => events.Add("dispose-coordinators"));

        Task activeOp = runner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await releaseWorker.Task;
            events.Add("non-cancellable-finished");
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;

        Task closeTask = teardown.CloseAsync(showProgressBar: false, TestContext.Current.CancellationToken);
        Assert.False(closeTask.IsCompleted);
        Assert.Empty(events);

        releaseWorker.TrySetResult();
        await closeTask;
        await activeOp;

        Assert.Equal(["non-cancellable-finished", "dispose-ui", "dispose-archive", "dispose-coordinators"], events);
    }

    private sealed class DedicatedThreadUiDispatcher : IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> queue = new();
        private readonly Thread thread;

        public int ThreadId => thread.ManagedThreadId;

        public DedicatedThreadUiDispatcher()
        {
            thread = new Thread(Pump)
            {
                IsBackground = true,
                Name = "TestUiDispatcher"
            };
            thread.Start();
        }

        public bool TryPost(Action action)
        {
            if (action == null)
                return false;

            try
            {
                queue.Add(action);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private void Pump()
        {
            foreach (Action work in queue.GetConsumingEnumerable())
                work();
        }

        public void Dispose()
        {
            queue.CompleteAdding();
            thread.Join(TimeSpan.FromSeconds(5));
            queue.Dispose();
        }
    }

    [Fact]
    public async Task TeardownCoordinator_DisposeSynchronously_DefersArchiveDisposalUntilWorkerFinishes()
    {
        using var uiDispatcher = new DedicatedThreadUiDispatcher();
        using var runner = new AsyncOperationRunner();
        var events = new List<string>();
        var eventsGate = new object();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var archiveDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinatorsDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        int? uiDisposeThreadId = null;
        int? archiveDisposeThreadId = null;
        bool? archiveDisposedOnThreadPool = null;
        int archiveDisposeCount = 0;
        int coordinatorDisposeCount = 0;
        int skippedCount = 0;

        void RecordEvent(string name)
        {
            lock (eventsGate)
                events.Add(name);
        }

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: runner.CancelAndDrainAsync,
            disposeUiResources: () =>
            {
                uiDisposeThreadId = Environment.CurrentManagedThreadId;
                RecordEvent("dispose-ui");
            },
            disposeArchiveAndSubscriptions: _ =>
            {
                Interlocked.Increment(ref archiveDisposeCount);
                archiveDisposeThreadId = Environment.CurrentManagedThreadId;
                archiveDisposedOnThreadPool = Thread.CurrentThread.IsThreadPoolThread;
                RecordEvent("dispose-archive");
                archiveDisposed.TrySetResult();
            },
            disposeCoordinators: () =>
            {
                Interlocked.Increment(ref coordinatorDisposeCount);
                RecordEvent("dispose-coordinators");
                coordinatorsDisposed.TrySetResult();
            },
            tryPostToUiThread: uiDispatcher.TryPost,
            onDeferredArchiveDisposalSkipped: () => Interlocked.Increment(ref skippedCount));

        Task activeOp = runner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await releaseWorker.Task;
            RecordEvent("worker-finished");
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;

        // DisposeSynchronously runs immediate UI cleanup synchronously and returns without blocking
        int callingThreadId = Environment.CurrentManagedThreadId;
        teardown.DisposeSynchronously();
        Assert.True(teardown.IsClosing);
        Assert.Equal(callingThreadId, uiDisposeThreadId);
        lock (eventsGate)
            Assert.Equal(["dispose-ui"], events);
        Assert.False(teardown.IsTeardownComplete);
        Assert.Equal(0, archiveDisposeCount);

        releaseWorker.TrySetResult();
        await activeOp;
        await Task.WhenAll(archiveDisposed.Task, coordinatorsDisposed.Task)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(teardown.IsTeardownComplete);
        Assert.False(teardown.DeferredArchiveDisposalSkipped);
        Assert.Equal(0, skippedCount);
        Assert.Equal(1, archiveDisposeCount);
        Assert.Equal(1, coordinatorDisposeCount);
        Assert.Equal(uiDispatcher.ThreadId, archiveDisposeThreadId);
        Assert.False(archiveDisposedOnThreadPool);
        lock (eventsGate)
        {
            Assert.Equal("dispose-ui", events[0]);
            Assert.Equal("worker-finished", events[1]);
            Assert.Contains("dispose-archive", events);
            Assert.Contains("dispose-coordinators", events);
        }
    }

    [Fact]
    public async Task TeardownCoordinator_DisposeSynchronously_NeverDisposesArchiveOffUiThread_WhenDispatcherIsNull()
    {
        SynchronizationContext previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            using var runner = new AsyncOperationRunner();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var coordinatorsDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            int uiDisposeCount = 0;
            int archiveDisposeCount = 0;
            int coordinatorDisposeCount = 0;
            int skippedCount = 0;

            var teardown = new ArchiveEditorTeardownCoordinator(
                hasActiveOperation: () => runner.HasActiveOperation,
                cancelOperations: runner.Cancel,
                cancelAndDrainAsync: runner.CancelAndDrainAsync,
                disposeUiResources: () => Interlocked.Increment(ref uiDisposeCount),
                disposeArchiveAndSubscriptions: _ => Interlocked.Increment(ref archiveDisposeCount),
                disposeCoordinators: () =>
                {
                    Interlocked.Increment(ref coordinatorDisposeCount);
                    coordinatorsDisposed.TrySetResult();
                },
                tryPostToUiThread: null,
                onDeferredArchiveDisposalSkipped: () => Interlocked.Increment(ref skippedCount));

            Task activeOp = runner.RunAsync(async (_, _) =>
            {
                started.TrySetResult();
                await releaseWorker.Task;
            }, cancellationToken: TestContext.Current.CancellationToken);

            await started.Task;

            teardown.DisposeSynchronously();
            Assert.Equal(1, uiDisposeCount);

            releaseWorker.TrySetResult();
            await activeOp;
            await coordinatorsDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Equal(0, archiveDisposeCount);
            Assert.Equal(1, coordinatorDisposeCount);
            Assert.Equal(1, skippedCount);
            Assert.True(teardown.DeferredArchiveDisposalSkipped);
            Assert.False(teardown.IsTeardownComplete);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    [Fact]
    public async Task TeardownCoordinator_DisposeSynchronously_NeverDisposesArchiveOffUiThread_WhenDispatcherReturnsFalse()
    {
        using var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinatorsDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        int uiDisposeCount = 0;
        int archiveDisposeCount = 0;
        int coordinatorDisposeCount = 0;
        int postAttempts = 0;
        int skippedCount = 0;

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: runner.CancelAndDrainAsync,
            disposeUiResources: () => Interlocked.Increment(ref uiDisposeCount),
            disposeArchiveAndSubscriptions: _ => Interlocked.Increment(ref archiveDisposeCount),
            disposeCoordinators: () =>
            {
                Interlocked.Increment(ref coordinatorDisposeCount);
                coordinatorsDisposed.TrySetResult();
            },
            tryPostToUiThread: _ =>
            {
                Interlocked.Increment(ref postAttempts);
                return false;
            },
            onDeferredArchiveDisposalSkipped: () => Interlocked.Increment(ref skippedCount));

        Task activeOp = runner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await releaseWorker.Task;
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;

        teardown.DisposeSynchronously();
        Assert.Equal(1, uiDisposeCount);

        releaseWorker.TrySetResult();
        await activeOp;
        await coordinatorsDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(1, postAttempts);
        Assert.Equal(0, archiveDisposeCount);
        Assert.Equal(1, coordinatorDisposeCount);
        Assert.Equal(1, skippedCount);
        Assert.True(teardown.DeferredArchiveDisposalSkipped);
        Assert.False(teardown.IsTeardownComplete);
    }

    [Fact]
    public async Task TeardownCoordinator_DisposeSynchronously_NeverDisposesArchiveOffUiThread_WhenDispatcherThrows()
    {
        using var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinatorsDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        int uiDisposeCount = 0;
        int archiveDisposeCount = 0;
        int coordinatorDisposeCount = 0;
        int postAttempts = 0;
        int skippedCount = 0;

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: runner.CancelAndDrainAsync,
            disposeUiResources: () => Interlocked.Increment(ref uiDisposeCount),
            disposeArchiveAndSubscriptions: _ => Interlocked.Increment(ref archiveDisposeCount),
            disposeCoordinators: () =>
            {
                Interlocked.Increment(ref coordinatorDisposeCount);
                coordinatorsDisposed.TrySetResult();
            },
            tryPostToUiThread: _ =>
            {
                Interlocked.Increment(ref postAttempts);
                throw new InvalidOperationException("UI message loop has terminated.");
            },
            onDeferredArchiveDisposalSkipped: () => Interlocked.Increment(ref skippedCount));

        Task activeOp = runner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await releaseWorker.Task;
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;

        teardown.DisposeSynchronously();
        Assert.Equal(1, uiDisposeCount);

        releaseWorker.TrySetResult();
        await activeOp;
        await coordinatorsDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(1, postAttempts);
        Assert.Equal(0, archiveDisposeCount);
        Assert.Equal(1, coordinatorDisposeCount);
        Assert.Equal(1, skippedCount);
        Assert.True(teardown.DeferredArchiveDisposalSkipped);
        Assert.False(teardown.IsTeardownComplete);
    }

    [Fact]
    public async Task TeardownCoordinator_DisposeSynchronously_RemainsIdempotentAcrossRepeatedCallsDuringDrain()
    {
        using var uiDispatcher = new DedicatedThreadUiDispatcher();
        using var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var archiveDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinatorsDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        int uiDisposeCount = 0;
        int archiveDisposeCount = 0;
        int coordinatorDisposeCount = 0;
        int drainCalls = 0;

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: ct =>
            {
                Interlocked.Increment(ref drainCalls);
                return runner.CancelAndDrainAsync(ct);
            },
            disposeUiResources: () => Interlocked.Increment(ref uiDisposeCount),
            disposeArchiveAndSubscriptions: _ =>
            {
                Interlocked.Increment(ref archiveDisposeCount);
                archiveDisposed.TrySetResult();
            },
            disposeCoordinators: () =>
            {
                Interlocked.Increment(ref coordinatorDisposeCount);
                coordinatorsDisposed.TrySetResult();
            },
            tryPostToUiThread: uiDispatcher.TryPost);

        Task activeOp = runner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await releaseWorker.Task;
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;

        teardown.DisposeSynchronously();
        teardown.DisposeSynchronously();
        Task closeTask = teardown.CloseAsync(showProgressBar: false, TestContext.Current.CancellationToken);

        Assert.Equal(1, uiDisposeCount);

        releaseWorker.TrySetResult();
        await activeOp;
        await closeTask;
        await Task.WhenAll(archiveDisposed.Task, coordinatorsDisposed.Task)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        teardown.DisposeSynchronously();
        teardown.CompleteCloseSynchronously(showProgressBar: false);

        Assert.True(teardown.IsTeardownComplete);
        Assert.Equal(1, uiDisposeCount);
        Assert.Equal(1, archiveDisposeCount);
        Assert.Equal(1, coordinatorDisposeCount);
        Assert.True(drainCalls >= 1);
    }

    [Fact]
    public async Task SaveSnapshot_WritesPreMutationStateOffThread_AndAppliesPostSaveStateOnUiThread()
    {
        var archive = CreateHeadlessArchive();
        var timer = new AssetSIMP("SNAP_FOG", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x11223344u, PositionX = 2.5f };
        timer.SetGame(GameVersion.BFBB);
        archive.AddNewAssetHost(AssetHost.FromLegacy(timer, Platform.GameCube), 0);
        byte[] expectedBytes = (byte[])archive.GetHost(0x11223344u).ToAssetRecord(archive.Game, archive.Platform).Data.Clone();

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_save_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string targetPath = Path.Combine(tempDir, "snapshot_test.hip");
        try
        {
            ArchiveSaveSnapshot snapshot = archive.CaptureSaveSnapshot(targetPath, createBackup: false);

            // Mutate live archive after UI-thread snapshot capture
            timer.PositionX = 99.0f;
            var addedLater = new AssetSIMP("LATER_FOG", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x55667788u, PositionX = 7.0f };
            addedLater.SetGame(GameVersion.BFBB);
            archive.AddNewAssetHost(AssetHost.FromLegacy(addedLater, Platform.GameCube), 0);

            // Write snapshot on a background thread
            await Task.Run(() => Archive.WriteSaveSnapshot(snapshot), TestContext.Current.CancellationToken);

            // Apply post-save state back on UI thread
            archive.ApplySavedSnapshot(snapshot);
            Assert.Equal(targetPath, archive.CurrentFilePath);
            Assert.True(File.Exists(targetPath));

            // Reload saved HIP from disk and verify it reflects pre-mutation snapshot
            ArchiveContainer loadedContainer = ArchiveContainerAdapter.Default.Load(targetPath);
            var reloaded = new Archive(
                loadedContainer,
                targetPath,
                subscriptions: false,
                out _,
                host: HeadlessArchiveHost.Instance);
            try
            {
                Assert.True(reloaded.ContainsAsset(0x11223344u));
                Assert.False(reloaded.ContainsAsset(0x55667788u));
                byte[] reloadedBytes = reloaded.GetHost(0x11223344u).ToAssetRecord(reloaded.Game, reloaded.Platform).Data;
                Assert.Equal(expectedBytes, reloadedBytes);
            }
            finally
            {
                reloaded.Dispose();
            }
        }
        finally
        {
            archive.Dispose();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task RawAssetExportSnapshot_IsolatesExportedBytesFromPostCaptureMutation()
    {
        var archive = CreateHeadlessArchive();
        var generic = new AssetGeneric("RAW_ASSET", AssetType.Texture, [0x10, 0x20, 0x30, 0x40]) { assetID = 0x10101010u };
        archive.AddNewAsset(generic, 0);
        AssetHost host = archive.GetHost(0x10101010u);

        List<ArchiveRawAssetExportCoordinator.RawAssetExportReferenceItem> references =
            ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences([host]);

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_raw_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            List<string> errors = await Task.Run(
                () => ArchiveRawAssetExportCoordinator.ExportRawAssetReferences(
                    references,
                    new ArchiveRawAssetExportCoordinator.RawAssetExportOptions(archive.Game, archive.Platform, tempDir),
                    cancellationToken: TestContext.Current.CancellationToken),
                TestContext.Current.CancellationToken);

            // Mutate live asset after export completes
            generic.Data[0] = 0xFF;
            generic.Data[1] = 0xEE;
            generic.assetName = "MUTATED_RAW";

            Assert.Empty(errors);
            string exportedPath = Path.Combine(tempDir, references[0].FileName);
            Assert.True(File.Exists(exportedPath));
            Assert.Equal(new byte[] { 0x10, 0x20, 0x30, 0x40 }, File.ReadAllBytes(exportedPath));
        }
        finally
        {
            archive.Dispose();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task IniExportSnapshot_IsolatesExportedIniFromPostCaptureMutation()
    {
        var archive = CreateHeadlessArchive();
        var timer = new AssetSIMP("INI_SNAP_FOG", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x22334455u, PositionX = 1.5f };
        timer.SetGame(GameVersion.BFBB);
        archive.AddNewAssetHost(AssetHost.FromLegacy(timer, Platform.GameCube), 0);

        var containerSnapshot = archive.CaptureIniExportSnapshot();

        // Mutate live archive after snapshot capture
        var addedLater = new AssetSIMP("INI_MUTATED_LATER", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x66778899u, PositionX = 9.0f };
        addedLater.SetGame(GameVersion.BFBB);
        archive.AddNewAssetHost(AssetHost.FromLegacy(addedLater, Platform.GameCube), 0);

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_ini_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            await Task.Run(() => Archive.ExportContainerToIni(containerSnapshot, tempDir), TestContext.Current.CancellationToken);

            string settingsIni = Path.Combine(tempDir, "Settings.ini");
            Assert.True(File.Exists(settingsIni));
            string iniText = File.ReadAllText(settingsIni);
            Assert.Contains("INI_SNAP_FOG", iniText, StringComparison.Ordinal);
            Assert.DoesNotContain("INI_MUTATED_LATER", iniText, StringComparison.Ordinal);
        }
        finally
        {
            archive.Dispose();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ReportSnapshot_GeneratesPreMutationReportOffThread()
    {
        var archive = CreateHeadlessArchive();
        var timer = new AssetSIMP("REPORT_FOG", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x33445566u, PositionX = 3.0f };
        timer.SetGame(GameVersion.BFBB);
        archive.AddNewAssetHost(AssetHost.FromLegacy(timer, Platform.GameCube), 0);

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_report_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string fakeHipPath = Path.Combine(tempDir, "report_test.hip");
        try
        {
            archive.Save(fakeHipPath);
            ArchiveReportSnapshot snapshot = ArchiveTransformer.CaptureReportSnapshot(archive, unsavedChanges: false);

            // Mutate live archive after snapshot capture
            var addedLater = new AssetSIMP("REPORT_ADDED_LATER", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x778899AAu, PositionX = 5.0f };
            addedLater.SetGame(GameVersion.BFBB);
            archive.AddNewAssetHost(AssetHost.FromLegacy(addedLater, Platform.GameCube), 0);

            string reportPath = await Task.Run(
                () => ArchiveTransformer.GenerateReportTxt(snapshot, TestContext.Current.CancellationToken),
                TestContext.Current.CancellationToken);

            Assert.True(File.Exists(reportPath));
            string report = File.ReadAllText(reportPath);
            Assert.Contains("REPORT_FOG", report, StringComparison.Ordinal);
            Assert.DoesNotContain("REPORT_ADDED_LATER", report, StringComparison.Ordinal);
        }
        finally
        {
            archive.Dispose();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task VerificationSnapshot_VerifiesPreMutationArchiveOffThread_IncludingUnusedTextureCheck()
    {
        var archive = CreateHeadlessArchive();
        var referencedTex = CreatePcTextureAsset("referenced_tex.RW3", r: 10, g: 20, b: 30);
        var unusedTex = CreatePcTextureAsset("unused_tex.RW3", r: 40, g: 50, b: 60);
        var soundAsset = new AssetSound("snapshot_sound", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, [1, 2, 3, 4]);
        var modelAsset = new AssetMODL("snapshot_model", [0x01, 0x02, 0x03, 0x04]) { assetID = 0x55000001u };
        var evilPlat = new PlatformAsset
        {
            Id = new AssetId(0x55000002u),
            Name = "SNAPSHOT_PLAT"
        };
        ((IHasModel)evilPlat).ModelId = new AssetId(0x44444444u);

        archive.AddNewAsset(referencedTex, 0);
        archive.AddNewAsset(unusedTex, 0);
        archive.AddNewAsset(soundAsset, 0);
        archive.AddNewAsset(modelAsset, 0);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(evilPlat, GameVersion.BFBB, Platform.GameCube), 0);

        ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(
            archive,
            hasReferencesTo: id => id == referencedTex.assetID || id == modelAsset.assetID);

        // Mutate live archive and live assets after snapshot capture
        archive.RemoveAsset(unusedTex.assetID);
        referencedTex.assetName = "mutated_referenced_tex.RW3";
        modelAsset.assetName = "mutated_model";
        modelAsset.Data = [];
        soundAsset.assetName = "mutated_sound";
        soundAsset.Data = [0xAA, 0xBB];
        ((IHasModel)evilPlat).ModelId = new AssetId(0x99999999u);
        var addedLaterTex = CreatePcTextureAsset("added_later_tex.RW3", r: 70, g: 80, b: 90);
        archive.AddNewAsset(addedLaterTex, 0);

        string result = await Task.Run(
            () => ArchiveTransformer.VerifyArchive(snapshot, progress: null, cancellationToken: TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken);

        Assert.Contains("unused_tex.RW3", result, StringComparison.Ordinal);
        Assert.Contains("Texture appears unused", result, StringComparison.Ordinal);
        Assert.Contains("snapshot_model", result, StringComparison.Ordinal);
        Assert.Contains("Library failed to read model asset.", result, StringComparison.Ordinal);
        Assert.Contains("0x44444444", result, StringComparison.Ordinal);
        Assert.DoesNotContain("referenced_tex.RW3", result, StringComparison.Ordinal);
        Assert.DoesNotContain("added_later_tex.RW3", result, StringComparison.Ordinal);
        Assert.DoesNotContain("mutated_model", result, StringComparison.Ordinal);
        Assert.DoesNotContain("mutated_sound", result, StringComparison.Ordinal);
        Assert.DoesNotContain("0x99999999", result, StringComparison.Ordinal);
        archive.Dispose();
    }

    [Fact]
    public async Task ArchiveComparerSnapshot_IsolatesComparisonAndDeltaFromPostCaptureMutations()
    {
        var source = CreateHeadlessArchive();
        var destination = CreateHeadlessArchive();

        var evilSrcOnly = new CameraCurveAsset { Id = new AssetId(0x01000001u), Name = "EVIL_SRC_ONLY" };
        var evilDstOnly = new CameraCurveAsset { Id = new AssetId(0x01000003u), Name = "EVIL_DST_ONLY" };
        var evilModSrc = new CameraCurveAsset { Id = new AssetId(0x01000002u), Name = "EVIL_MOD", TransitionTime = 1.0f };
        var evilModDst = new CameraCurveAsset { Id = new AssetId(0x01000002u), Name = "EVIL_MOD", TransitionTime = 2.0f };
        var legacySameSrc = new AssetSIMP("LEGACY_SAME", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x02000001u, PositionX = 5.0f };
        legacySameSrc.SetGame(GameVersion.BFBB);
        var legacySameDst = new AssetSIMP("LEGACY_SAME", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x02000001u, PositionX = 5.0f };
        legacySameDst.SetGame(GameVersion.BFBB);

        source.AddNewAssetHost(AssetHost.FromEvilHop(evilSrcOnly, GameVersion.BFBB, Platform.GameCube), 0);
        source.AddNewAssetHost(AssetHost.FromEvilHop(evilModSrc, GameVersion.BFBB, Platform.GameCube), 0);
        source.AddNewAssetHost(AssetHost.FromLegacy(legacySameSrc, Platform.GameCube), 0);

        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilDstOnly, GameVersion.BFBB, Platform.GameCube), 0);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilModDst, GameVersion.BFBB, Platform.GameCube), 0);
        destination.AddNewAssetHost(AssetHost.FromLegacy(legacySameDst, Platform.GameCube), 0);

        ArchiveComparisonSnapshot sourceSnapshot = ArchiveComparisonSnapshot.Capture(source);
        ArchiveComparisonSnapshot destSnapshot = ArchiveComparisonSnapshot.Capture(destination);

        // Mutate both live archives after UI-thread snapshot capture
        evilModSrc.TransitionTime = 2.0f; // would make it identical if not detached
        legacySameSrc.PositionX = 99.0f;       // would make it modified if not detached
        var lateDestAsset = new AssetSIMP("LATE_DST", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x09999999u, PositionX = 1.0f };
        lateDestAsset.SetGame(GameVersion.BFBB);
        destination.AddNewAssetHost(AssetHost.FromLegacy(lateDestAsset, Platform.GameCube), 0);

        (ArchiveComparisonResult comparison, Archive delta) = await Task.Run(() =>
        {
            var comparer = new ArchiveComparer(sourceSnapshot, destSnapshot);
            ArchiveComparisonResult cmp = comparer.Compare();
            Archive d = comparer.CreateDeltaArchive();
            return (cmp, d);
        }, TestContext.Current.CancellationToken);

        string report = ArchiveComparerCoordinator.BuildReport(comparison);
        Assert.Contains("Assets present in source but not destination (1)", report);
        Assert.Contains("EVIL_SRC_ONLY", report);
        Assert.Contains("Assets present in destination but not source (1)", report);
        Assert.Contains("EVIL_DST_ONLY", report);
        Assert.Contains("Assets present in both with modified data (1)", report);
        Assert.Contains("EVIL_MOD", report);
        Assert.Contains("Assets present in both with identical data (1)", report);
        Assert.Contains("LEGACY_SAME", report);
        Assert.DoesNotContain("LATE_DST", report);

        // Source-only asset is emitted as an empty tombstone in the delta archive
        Assert.True(delta.ContainsAsset(0x01000001u));
        Assert.Empty(delta.GetHost(0x01000001u).ToAssetRecord(delta.Game, delta.Platform).Data);
        Assert.True(delta.ContainsAsset(0x01000002u));
        Assert.True(delta.ContainsAsset(0x01000003u));
        Assert.False(delta.ContainsAsset(0x02000001u));
        Assert.False(delta.ContainsAsset(0x09999999u));

        delta.Dispose();
        source.Dispose();
        destination.Dispose();
    }

    private sealed class DisposableHandle : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    [Theory]
    [InlineData(false, false, false, true, true, true)]
    [InlineData(false, false, false, false, true, true)]
    [InlineData(false, false, false, false, false, true)]
    [InlineData(false, false, false, true, false, false)]
    [InlineData(true, false, false, false, true, false)]
    [InlineData(false, true, false, false, true, false)]
    [InlineData(false, false, true, false, true, false)]
    [InlineData(true, true, true, true, true, false)]
    public void AsyncGuard_CanContinue_ChecksLifecycleAndArchiveRequirement(
        bool isDisposed,
        bool disposing,
        bool isClosing,
        bool requireArchive,
        bool hasArchive,
        bool expected)
    {
        object archive = hasArchive ? new object() : null;

        bool actual = ArchiveEditorAsyncGuard.CanContinue(
            isDisposed,
            disposing,
            isClosing,
            requireArchive,
            archive);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void AsyncGuard_TryOpenFileWithShell_DisposesReturnedHandleOnSuccess()
    {
        var handle = new DisposableHandle();
        ProcessStartInfo capturedStartInfo = null;

        bool opened = ShellAndClipboardHelper.TryOpenFileWithShell(
            "/tmp/report.txt",
            out string errorMessage,
            info =>
            {
                capturedStartInfo = info;
                return handle;
            });

        Assert.True(opened);
        Assert.Null(errorMessage);
        Assert.NotNull(capturedStartInfo);
        Assert.Equal("/tmp/report.txt", capturedStartInfo.FileName);
        Assert.True(capturedStartInfo.UseShellExecute);
        Assert.Equal(1, handle.DisposeCount);
    }

    [Fact]
    public void AsyncGuard_TryOpenFileWithShell_HandlesNullProcessHandleCleanly()
    {
        bool invoked = false;

        bool opened = ShellAndClipboardHelper.TryOpenFileWithShell(
            "/tmp/report.txt",
            out string errorMessage,
            _ =>
            {
                invoked = true;
                return null;
            });

        Assert.True(opened);
        Assert.True(invoked);
        Assert.Null(errorMessage);
    }

    [Fact]
    public void AsyncGuard_TryOpenFileWithShell_ReturnsFailureMessageWithoutThrowingOnLaunchException()
    {
        bool opened = ShellAndClipboardHelper.TryOpenFileWithShell(
            "/tmp/missing_report.txt",
            out string errorMessage,
            _ => throw new Win32Exception("The system cannot find the file specified."));

        Assert.False(opened);
        Assert.Contains("cannot find the file", errorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AsyncGuard_TryOpenFileWithShell_RejectsBlankPathWithoutLaunching()
    {
        bool invoked = false;

        bool opened = ShellAndClipboardHelper.TryOpenFileWithShell(
            "   ",
            out string errorMessage,
            _ =>
            {
                invoked = true;
                return null;
            });

        Assert.False(opened);
        Assert.False(invoked);
        Assert.False(string.IsNullOrWhiteSpace(errorMessage));
    }

    [Fact]
    public void SnapshotCapture_AndRawExportSnapshot_IsolateBytesFromPostCaptureMutations_OnEvilHopAndLegacyHosts()
    {
        var archive = CreateHeadlessArchive();

        var evilCurve = new CameraCurveAsset { Id = new AssetId(0x30000001u), Name = "EVIL_CURVE", TransitionTime = 1.25f };
        var evilPlatform = new PlatformAsset { Id = new AssetId(0x30000002u), Name = "EVIL_PLAT" };
        var legacyGeneric = new AssetGeneric("LEGACY_GEN", AssetType.Texture, [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08])
        {
            assetID = 0x30000003u
        };
        var legacyWithData = new AssetWithData("LEGACY_DATA", AssetType.Text, GameVersion.BFBB, Platform.GameCube, [0xAA, 0xBB, 0xCC, 0xDD])
        {
            assetID = 0x30000004u
        };
        var legacyScript = new AssetSIMP("LEGACY_FOG", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x30000005u, PositionX = 4.5f };
        legacyScript.SetGame(GameVersion.BFBB);

        archive.AddNewAssetHost(AssetHost.FromEvilHop(evilCurve, GameVersion.BFBB, Platform.GameCube), 0);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(evilPlatform, GameVersion.BFBB, Platform.GameCube), 0);
        archive.AddNewAsset(legacyGeneric, 0);
        archive.AddNewAsset(legacyWithData, 0);
        archive.AddNewAssetHost(AssetHost.FromLegacy(legacyScript, Platform.GameCube), 0);

        Dictionary<uint, byte[]> expectedById = archive.Hosts.ToDictionary(
            h => h.AssetID,
            h => (byte[])h.ToAssetRecord(archive.Game, archive.Platform).Data.Clone());

        ArchiveComparisonSnapshot comparisonSnapshot = ArchiveComparisonSnapshot.Capture(archive);
        List<ArchiveRawAssetExportCoordinator.RawAssetExportReferenceItem> rawRefs =
            ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences(archive.Hosts);
        var exportedRawBytes = new List<byte[]>(rawRefs.Count);
        List<string> rawExportErrors = ArchiveRawAssetExportCoordinator.ExportRawAssetReferences(
            rawRefs,
            new ArchiveRawAssetExportCoordinator.RawAssetExportOptions(
                archive.Game,
                archive.Platform,
                "/tmp/raw_isolate",
                new FakeRawAssetExportWriter((_, bytes) => exportedRawBytes.Add(bytes))),
            cancellationToken: TestContext.Current.CancellationToken);

        // Mutate every live EvilHop and legacy host after capture
        evilCurve.TransitionTime = 99.5f;
        evilCurve.Name = "EVIL_CURVE_MUTATED";
        evilPlatform.Name = "EVIL_PLAT_MUTATED";
        legacyGeneric.Data[0] = 0xFF;
        legacyGeneric.Data[7] = 0xEE;
        legacyGeneric.assetName = "LEGACY_GEN_MUTATED";
        legacyWithData.Data = [0x11, 0x22, 0x33, 0x44];
        legacyWithData.assetName = "LEGACY_DATA_MUTATED";
        legacyScript.PositionX = 42.0f;
        legacyScript.assetName = "LEGACY_SCRP_MUTATED";

        try
        {
            Assert.Equal(expectedById.Count, comparisonSnapshot.Records.Count);
            foreach (AssetRecord record in comparisonSnapshot.Records)
            {
                Assert.Equal(expectedById[record.AssetID], record.Data);
            }

            Assert.Empty(rawExportErrors);
            Assert.Equal(expectedById.Count, exportedRawBytes.Count);
            var hosts = archive.Hosts.ToList();
            for (int i = 0; i < hosts.Count; i++)
            {
                Assert.Equal(expectedById[hosts[i].AssetID], exportedRawBytes[i]);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void CreateDeltaArchive_ReusingPrecomputedComparison_MatchesSnapshotOverloadByteForByte()
    {
        var source = CreateHeadlessArchive();
        var destination = CreateHeadlessArchive();

        // Source-only (should become empty tombstones)
        source.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x40000001u), Name = "EVIL_SRC_ONLY" }, GameVersion.BFBB, Platform.GameCube), 0);
        source.AddNewAsset(new AssetWithData("LEGACY_SRC_ONLY", AssetType.Text, GameVersion.BFBB, Platform.GameCube, [0x01, 0x02, 0x03]) { assetID = 0x40000002u }, 0);

        // Destination-only
        destination.AddNewAssetHost(AssetHost.FromEvilHop(new PlatformAsset { Id = new AssetId(0x40000003u), Name = "EVIL_DST_ONLY" }, GameVersion.BFBB, Platform.GameCube), 0);
        destination.AddNewAsset(new AssetWithData("LEGACY_DST_ONLY", AssetType.Text, GameVersion.BFBB, Platform.GameCube, [0x10, 0x20, 0x30, 0x40]) { assetID = 0x40000004u }, 0);

        // Modified in destination
        source.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x40000005u), Name = "EVIL_MOD", TransitionTime = 1.0f }, GameVersion.BFBB, Platform.GameCube), 0);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x40000005u), Name = "EVIL_MOD", TransitionTime = 3.5f }, GameVersion.BFBB, Platform.GameCube), 0);
        source.AddNewAsset(new AssetWithData("LEGACY_MOD", AssetType.Text, GameVersion.BFBB, Platform.GameCube, [0xAA, 0xBB]) { assetID = 0x40000006u }, 0);
        destination.AddNewAsset(new AssetWithData("LEGACY_MOD", AssetType.Text, GameVersion.BFBB, Platform.GameCube, [0xCC, 0xDD, 0xEE]) { assetID = 0x40000006u }, 0);

        // Identical (must be omitted from delta)
        source.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x40000007u), Name = "EVIL_SAME", TransitionTime = 2.0f }, GameVersion.BFBB, Platform.GameCube), 0);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x40000007u), Name = "EVIL_SAME", TransitionTime = 2.0f }, GameVersion.BFBB, Platform.GameCube), 0);
        source.AddNewAsset(new AssetWithData("LEGACY_SAME", AssetType.Text, GameVersion.BFBB, Platform.GameCube, [0x55, 0x66]) { assetID = 0x40000008u }, 0);
        destination.AddNewAsset(new AssetWithData("LEGACY_SAME", AssetType.Text, GameVersion.BFBB, Platform.GameCube, [0x55, 0x66]) { assetID = 0x40000008u }, 0);

        ArchiveComparisonSnapshot sourceSnapshot = ArchiveComparisonSnapshot.Capture(source);
        ArchiveComparisonSnapshot destSnapshot = ArchiveComparisonSnapshot.Capture(destination);

        Archive baselineDelta = ArchiveComparer.CreateDeltaArchive(sourceSnapshot, destSnapshot);

        ArchiveComparisonResult precomputed = ArchiveComparer.CompareSnapshots(sourceSnapshot, destSnapshot);
        Archive staticReusedDelta = ArchiveComparer.CreateDeltaArchive(destSnapshot, precomputed);

        var comparer = new ArchiveComparer(sourceSnapshot, destSnapshot);
        ArchiveComparisonResult cachedFirst = comparer.Compare();
        ArchiveComparisonResult cachedSecond = comparer.Compare();
        Assert.Same(cachedFirst, cachedSecond);
        Archive cachedDelta = comparer.CreateDeltaArchive();
        Archive instanceReusedDelta = comparer.CreateDeltaArchive(precomputed);

        Assert.Throws<ArgumentNullException>((Action)(() => ArchiveComparer.CreateDeltaArchive(null, precomputed)));
        Assert.Throws<ArgumentNullException>((Action)(() => ArchiveComparer.CreateDeltaArchive(destSnapshot, (ArchiveComparisonResult)null)));
        Assert.Throws<ArgumentNullException>((Action)(() => comparer.CreateDeltaArchive((ArchiveComparisonResult)null)));

        try
        {
            static void AssertDeltaEquivalent(Archive expected, Archive actual)
            {
                Assert.Equal(expected.Game, actual.Game);
                Assert.Equal(expected.Platform, actual.Platform);
                Assert.Equal(expected.FileDate, actual.FileDate);
                Assert.Equal(expected.DateString, actual.DateString);
                Assert.Equal(expected.FormatProfile, actual.FormatProfile);

                var expectedHosts = expected.Hosts.OrderBy(h => h.AssetID).ToList();
                var actualHosts = actual.Hosts.OrderBy(h => h.AssetID).ToList();
                Assert.Equal(expectedHosts.Count, actualHosts.Count);

                for (int i = 0; i < expectedHosts.Count; i++)
                {
                    Assert.Equal(expectedHosts[i].AssetID, actualHosts[i].AssetID);
                    Assert.Equal(expectedHosts[i].AssetType, actualHosts[i].AssetType);
                    Assert.Equal(expectedHosts[i].AssetName, actualHosts[i].AssetName);
                    Assert.Equal(
                        expectedHosts[i].ToAssetRecord(expected.Game, expected.Platform).Data,
                        actualHosts[i].ToAssetRecord(actual.Game, actual.Platform).Data);
                }
            }

            AssertDeltaEquivalent(baselineDelta, staticReusedDelta);
            AssertDeltaEquivalent(baselineDelta, cachedDelta);
            AssertDeltaEquivalent(baselineDelta, instanceReusedDelta);

            // Verify tombstones and omissions explicitly
            Assert.Empty(staticReusedDelta.GetHost(0x40000001u).ToAssetRecord(staticReusedDelta.Game, staticReusedDelta.Platform).Data);
            Assert.Empty(staticReusedDelta.GetHost(0x40000002u).ToAssetRecord(staticReusedDelta.Game, staticReusedDelta.Platform).Data);
            Assert.False(staticReusedDelta.ContainsAsset(0x40000007u));
            Assert.False(staticReusedDelta.ContainsAsset(0x40000008u));
        }
        finally
        {
            baselineDelta.Dispose();
            staticReusedDelta.Dispose();
            cachedDelta.Dispose();
            instanceReusedDelta.Dispose();
            source.Dispose();
            destination.Dispose();
        }
    }

    [Fact]
    public void SnapshotCapture_DeltaCreation_AndRawExport_AvoidRedundantPayloadCloneAllocations()
    {
        const int payloadBytesPerAsset = 64 * 1024; // 64 KiB
        const int identicalCount = 24;
        const int modifiedCount = 16;
        const int srcOnlyCount = 8;
        const int dstOnlyCount = 8;

        static byte[] MakePayload(int size, byte seed)
        {
            byte[] buf = new byte[size];
            for (int i = 0; i < size; i += 64)
                buf[i] = (byte)(seed + (i >> 6));
            return buf;
        }

        var source = CreateHeadlessArchive();
        var destination = CreateHeadlessArchive();

        uint nextId = 0x50000001u;
        for (int i = 0; i < identicalCount; i++)
        {
            uint id = nextId++;
            if ((i & 1) == 0)
            {
                byte[] data = MakePayload(payloadBytesPerAsset, (byte)(i + 1));
                source.AddNewAsset(new AssetWithData($"IDENT_DATA_{i}", AssetType.RawImage, GameVersion.BFBB, Platform.GameCube, (byte[])data.Clone()) { assetID = id }, 0);
                destination.AddNewAsset(new AssetWithData($"IDENT_DATA_{i}", AssetType.RawImage, GameVersion.BFBB, Platform.GameCube, data) { assetID = id }, 0);
            }
            else
            {
                source.AddNewAssetHost(AssetHost.FromEvilHop(new PlatformAsset { Id = new AssetId(id), Name = $"IDENT_PLAT_{i}" }, GameVersion.BFBB, Platform.GameCube), 0);
                destination.AddNewAssetHost(AssetHost.FromEvilHop(new PlatformAsset { Id = new AssetId(id), Name = $"IDENT_PLAT_{i}" }, GameVersion.BFBB, Platform.GameCube), 0);
            }
        }

        for (int i = 0; i < modifiedCount; i++)
        {
            uint id = nextId++;
            if ((i & 1) == 0)
            {
                source.AddNewAsset(new AssetWithData($"MOD_DATA_{i}", AssetType.RawImage, GameVersion.BFBB, Platform.GameCube, MakePayload(payloadBytesPerAsset, (byte)(i + 50))) { assetID = id }, 0);
                destination.AddNewAsset(new AssetWithData($"MOD_DATA_{i}", AssetType.RawImage, GameVersion.BFBB, Platform.GameCube, MakePayload(payloadBytesPerAsset, (byte)(i + 150))) { assetID = id }, 0);
            }
            else
            {
                source.AddNewAssetHost(AssetHost.FromEvilHop(new PlatformAsset { Id = new AssetId(id), Name = $"MOD_PLAT_SRC_{i}" }, GameVersion.BFBB, Platform.GameCube), 0);
                destination.AddNewAssetHost(AssetHost.FromEvilHop(new PlatformAsset { Id = new AssetId(id), Name = $"MOD_PLAT_DST_{i}" }, GameVersion.BFBB, Platform.GameCube), 0);
            }
        }

        for (int i = 0; i < srcOnlyCount; i++)
        {
            uint id = nextId++;
            source.AddNewAsset(new AssetWithData($"SRC_DATA_{i}", AssetType.RawImage, GameVersion.BFBB, Platform.GameCube, MakePayload(payloadBytesPerAsset, (byte)(i + 200))) { assetID = id }, 0);
        }

        for (int i = 0; i < dstOnlyCount; i++)
        {
            uint id = nextId++;
            destination.AddNewAsset(new AssetWithData($"DST_DATA_{i}", AssetType.RawImage, GameVersion.BFBB, Platform.GameCube, MakePayload(payloadBytesPerAsset, (byte)(i + 220))) { assetID = id }, 0);
        }

        try
        {
            // Warm up JIT and static caches before measuring allocations
            ArchiveComparisonSnapshot warmSrc = ArchiveComparisonSnapshot.Capture(source);
            ArchiveComparisonSnapshot warmDst = ArchiveComparisonSnapshot.Capture(destination);
            ArchiveComparisonResult warmCmp = ArchiveComparer.CompareSnapshots(warmSrc, warmDst);
            ArchiveComparer.CreateDeltaArchive(warmDst, warmCmp).Dispose();
            _ = ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences(destination.Hosts);

            long totalDestPayloadBytes = warmDst.Records.Sum(r => (long)(r.Data?.Length ?? 0));
            long deltaPayloadBytes = warmCmp.AssetsOnlyInDestination.Concat(warmCmp.ModifiedAssets)
                .Sum(c => (long)(c.DestinationRecord?.Data?.Length ?? 0));

            // 1. ArchiveComparisonSnapshot.Capture:
            //    AssetService.BuildAssetRecord writes via a growable MemoryStream (~2x payload) + ToArray() (1x payload) = ~3x payload.
            //    A redundant (byte[])record.Data.Clone() would add another +1x payload (~4x payload).
            long beforeCapture = GC.GetAllocatedBytesForCurrentThread();
            ArchiveComparisonSnapshot srcSnap = ArchiveComparisonSnapshot.Capture(source);
            ArchiveComparisonSnapshot dstSnap = ArchiveComparisonSnapshot.Capture(destination);
            long captureAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeCapture;

            long totalBothPayloadBytes = srcSnap.Records.Sum(r => (long)(r.Data?.Length ?? 0)) + totalDestPayloadBytes;
            Assert.True(
                captureAlloc < totalBothPayloadBytes * 3 + totalBothPayloadBytes / 2,
                $"Expected ArchiveComparisonSnapshot.Capture to stay below redundant-clone threshold (allocated {captureAlloc:N0} B for {totalBothPayloadBytes:N0} B of payloads).");

            // 2. ArchiveComparer.CreateDeltaArchive reusing comparison result:
            //    Without redundant record.Data.Clone(), delta creation should stay strictly below 1x deltaPayloadBytes
            //    (AssetWithData wraps EvilHopPayloadAsset without cloning, and EvilHop assets decode directly).
            var comparer = new ArchiveComparer(srcSnap, dstSnap);
            ArchiveComparisonResult cmp = comparer.Compare();
            long beforeDelta = GC.GetAllocatedBytesForCurrentThread();
            Archive delta = comparer.CreateDeltaArchive();
            long deltaAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeDelta;
            delta.Dispose();

            Assert.True(
                deltaAlloc < deltaPayloadBytes,
                $"Expected CreateDeltaArchive (reusing comparison without payload clones) to allocate strictly less than {deltaPayloadBytes:N0} B, but allocated {deltaAlloc:N0} B.");

            // 3. ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences:
            //    Lightweight streaming reference capture avoids eager payload serialization.
            long beforeRaw = GC.GetAllocatedBytesForCurrentThread();
            List<ArchiveRawAssetExportCoordinator.RawAssetExportReferenceItem> rawItems = ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences(
                destination.Hosts);
            long rawAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeRaw;

            Assert.Equal(dstSnap.Records.Count, rawItems.Count);
            Assert.True(
                rawAlloc < totalDestPayloadBytes * 3 + totalDestPayloadBytes / 2,
                $"Expected CaptureRawAssetExportReferences to stay below redundant-clone threshold (allocated {rawAlloc:N0} B for {totalDestPayloadBytes:N0} B of payloads).");
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }
}
