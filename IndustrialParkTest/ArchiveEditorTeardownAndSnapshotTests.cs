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

    [Fact]
    public async Task TeardownCoordinator_DisposeSynchronously_DefersArchiveDisposalUntilWorkerFinishes()
    {
        using var runner = new AsyncOperationRunner();
        var events = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var archiveDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: runner.CancelAndDrainAsync,
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchiveAndSubscriptions: _ => events.Add("dispose-archive"),
            disposeCoordinators: () =>
            {
                events.Add("dispose-coordinators");
                archiveDisposed.TrySetResult();
            });

        Task activeOp = runner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await releaseWorker.Task;
            events.Add("worker-finished");
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;

        // DisposeSynchronously returns immediately without blocking the caller
        teardown.DisposeSynchronously();
        Assert.True(teardown.IsClosing);
        Assert.Equal(["dispose-ui"], events);
        Assert.False(teardown.IsTeardownComplete);

        releaseWorker.TrySetResult();
        await activeOp;
        await archiveDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(teardown.IsTeardownComplete);
        Assert.Equal(["dispose-ui", "worker-finished", "dispose-archive", "dispose-coordinators"], events);
    }

    [Fact]
    public async Task SaveSnapshot_WritesPreMutationStateOffThread_AndAppliesPostSaveStateOnUiThread()
    {
        var archive = CreateHeadlessArchive();
        var timer = new AssetTIMR("SNAP_TIMER") { assetID = 0x11223344u, Time = 2.5f };
        timer.SetGame(GameVersion.BFBB);
        archive.AddNewAsset(timer, 0);
        byte[] expectedBytes = (byte[])archive.GetHost(0x11223344u).ToAssetRecord(archive.Game, archive.Platform).Data.Clone();

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_save_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string targetPath = Path.Combine(tempDir, "snapshot_test.hip");
        try
        {
            ArchiveSaveSnapshot snapshot = archive.CaptureSaveSnapshot(targetPath, createBackup: false);

            // Mutate live archive after UI-thread snapshot capture
            timer.Time = 99.0f;
            var addedLater = new AssetTIMR("LATER_TIMER") { assetID = 0x55667788u, Time = 7.0f };
            addedLater.SetGame(GameVersion.BFBB);
            archive.AddNewAsset(addedLater, 0);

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

        List<ArchiveEditor.RawAssetExportItem> snapshot = ArchiveEditor.CaptureRawAssetExportSnapshot([host], archive.Game, archive.Platform);

        // Mutate live asset after snapshot capture
        generic.Data[0] = 0xFF;
        generic.Data[1] = 0xEE;
        generic.assetName = "MUTATED_RAW";

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_raw_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            List<string> errors = await Task.Run(
                () => ArchiveEditor.ExportRawAssetSnapshot(snapshot, tempDir, cancellationToken: TestContext.Current.CancellationToken),
                TestContext.Current.CancellationToken);

            Assert.Empty(errors);
            string exportedPath = Path.Combine(tempDir, snapshot[0].FileName);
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
        var timer = new AssetTIMR("INI_SNAP_TIMER") { assetID = 0x22334455u, Time = 1.5f };
        timer.SetGame(GameVersion.BFBB);
        archive.AddNewAsset(timer, 0);

        var containerSnapshot = archive.CaptureIniExportSnapshot();

        // Mutate live archive after snapshot capture
        var addedLater = new AssetTIMR("INI_MUTATED_LATER") { assetID = 0x66778899u, Time = 9.0f };
        addedLater.SetGame(GameVersion.BFBB);
        archive.AddNewAsset(addedLater, 0);

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_ini_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            await Task.Run(() => Archive.ExportContainerToIni(containerSnapshot, tempDir), TestContext.Current.CancellationToken);

            string settingsIni = Path.Combine(tempDir, "Settings.ini");
            Assert.True(File.Exists(settingsIni));
            string iniText = File.ReadAllText(settingsIni);
            Assert.Contains("INI_SNAP_TIMER", iniText, StringComparison.Ordinal);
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
        var timer = new AssetTIMR("REPORT_TIMER") { assetID = 0x33445566u, Time = 3.0f };
        timer.SetGame(GameVersion.BFBB);
        archive.AddNewAsset(timer, 0);

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_report_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string fakeHipPath = Path.Combine(tempDir, "report_test.hip");
        try
        {
            archive.Save(fakeHipPath);
            ArchiveReportSnapshot snapshot = ArchiveTransformer.CaptureReportSnapshot(archive, unsavedChanges: false);

            // Mutate live archive after snapshot capture
            var addedLater = new AssetTIMR("REPORT_ADDED_LATER") { assetID = 0x778899AAu, Time = 5.0f };
            addedLater.SetGame(GameVersion.BFBB);
            archive.AddNewAsset(addedLater, 0);

            string reportPath = await Task.Run(
                () => ArchiveTransformer.GenerateReportTxt(snapshot, TestContext.Current.CancellationToken),
                TestContext.Current.CancellationToken);

            Assert.True(File.Exists(reportPath));
            string report = File.ReadAllText(reportPath);
            Assert.Contains("REPORT_TIMER", report, StringComparison.Ordinal);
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
        var legacySameSrc = new AssetTIMR("LEGACY_SAME") { assetID = 0x02000001u, Time = 5.0f };
        legacySameSrc.SetGame(GameVersion.BFBB);
        var legacySameDst = new AssetTIMR("LEGACY_SAME") { assetID = 0x02000001u, Time = 5.0f };
        legacySameDst.SetGame(GameVersion.BFBB);

        source.AddNewAssetHost(AssetHost.FromEvilHop(evilSrcOnly, GameVersion.BFBB, Platform.GameCube), 0);
        source.AddNewAssetHost(AssetHost.FromEvilHop(evilModSrc, GameVersion.BFBB, Platform.GameCube), 0);
        source.AddNewAsset(legacySameSrc, 0);

        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilDstOnly, GameVersion.BFBB, Platform.GameCube), 0);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilModDst, GameVersion.BFBB, Platform.GameCube), 0);
        destination.AddNewAsset(legacySameDst, 0);

        ArchiveComparisonSnapshot sourceSnapshot = ArchiveComparisonSnapshot.Capture(source);
        ArchiveComparisonSnapshot destSnapshot = ArchiveComparisonSnapshot.Capture(destination);

        // Mutate both live archives after UI-thread snapshot capture
        evilModSrc.TransitionTime = 2.0f; // would make it identical if not detached
        legacySameSrc.Time = 99.0f;       // would make it modified if not detached
        var lateDestAsset = new AssetTIMR("LATE_DST") { assetID = 0x09999999u, Time = 1.0f };
        lateDestAsset.SetGame(GameVersion.BFBB);
        destination.AddNewAsset(lateDestAsset, 0);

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

        bool opened = ArchiveEditorAsyncGuard.TryOpenFileWithShell(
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

        bool opened = ArchiveEditorAsyncGuard.TryOpenFileWithShell(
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
        bool opened = ArchiveEditorAsyncGuard.TryOpenFileWithShell(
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

        bool opened = ArchiveEditorAsyncGuard.TryOpenFileWithShell(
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
}
