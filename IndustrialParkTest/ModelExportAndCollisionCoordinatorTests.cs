using Assimp;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Async;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class ModelExportAndCollisionCoordinatorTests
{
    [Fact]
    public void BuildExportDialogFilter_ReturnsDffDefaultWhenNull()
    {
        Assert.Equal("RenderWare DFF|*.dff", ModelExportAndCollisionCoordinator.BuildExportDialogFilter(null));
    }

    [Theory]
    [InlineData(true, Platform.PlayStation2, false)]
    [InlineData(false, Platform.PlayStation2, true)]
    [InlineData(true, Platform.GameCube, true)]
    [InlineData(true, Platform.Xbox, true)]
    public void CanExportModel_BlocksOnlyPs2NativeData(bool isNative, Platform platform, bool expected)
    {
        Assert.Equal(expected, ModelExportAndCollisionCoordinator.CanExportModel(isNative, platform));
    }

    [Fact]
    public void GetCollisionButtonStates_ComputesBuildAndRemoveAvailability()
    {
        Assert.Equal(new CollisionButtonStates(BuildEnabled: true, RemoveEnabled: true),
            ModelExportAndCollisionCoordinator.GetCollisionButtonStates(isNativeData: false, hasCollisionPlg: true));

        Assert.Equal(new CollisionButtonStates(BuildEnabled: false, RemoveEnabled: false),
            ModelExportAndCollisionCoordinator.GetCollisionButtonStates(isNativeData: true, hasCollisionPlg: false));
    }

    [Fact]
    public void FormatCollisionStats_FormatsCountsAndDefaultsNullToZero()
    {
        Assert.Equal(new CollisionStatsDisplay("128", "64"),
            ModelExportAndCollisionCoordinator.FormatCollisionStats(128, 64));

        Assert.Equal(new CollisionStatsDisplay("0", "0"),
            ModelExportAndCollisionCoordinator.FormatCollisionStats(null, null));
    }

    [Fact]
    public async Task ExportModelAsync_WritesRawDffAndExportsTexturesWhenFormatIsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        string writtenPath = null;
        byte[] writtenBytes = null;
        string textureFolder = null;

        await ModelExportAndCollisionCoordinator.ExportModelAsync(
            Path.Combine("exports", "model.dff"),
            [0xAA, 0xBB],
            AssetType.Model,
            format: null,
            textureExtension: ".png",
            allowBspToObj: true,
            exportTexturesAsync: (folder, _, _) =>
            {
                textureFolder = folder;
                return Task.CompletedTask;
            },
            cancellationToken: ct,
            writeRawBytesAsync: (path, data, _) =>
            {
                writtenPath = path;
                writtenBytes = data;
                return Task.CompletedTask;
            });

        Assert.Equal(Path.Combine("exports", "model.dff"), writtenPath);
        Assert.Equal(new byte[] { 0xAA, 0xBB }, writtenBytes);
        Assert.Equal("exports", textureFolder);
    }

    [Fact]
    public async Task BuildCollisionTreeAsync_UsesInjectedBuilderAndHonorsCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        var expectedVersion = new RWVersion(3, 5);
        byte[] expectedData = [1, 2, 3];

        var result = await ModelExportAndCollisionCoordinator.BuildCollisionTreeAsync(
            [9, 8, 7],
            GameVersion.BFBB,
            isNativeData: false,
            cancellationToken: ct,
            builder: (data, game, native, _) =>
            {
                Assert.Equal(GameVersion.BFBB, game);
                Assert.False(native);
                return (expectedData, expectedVersion);
            });

        Assert.Equal(expectedData, result.Data);
        Assert.Equal(expectedVersion, result.RenderWareVersion);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ModelExportAndCollisionCoordinator.BuildCollisionTreeAsync([1], GameVersion.BFBB, false, cts.Token));
    }

    [Fact]
    public async Task ConvertCollisionModelAsync_UsesInjectedConverterAndValidatesPath()
    {
        var ct = TestContext.Current.CancellationToken;
        var version = new RWVersion(3, 5);

        byte[] converted = await ModelExportAndCollisionCoordinator.ConvertCollisionModelAsync(
            "mesh.obj",
            version,
            ct,
            (file, rwVer) =>
            {
                Assert.Equal("mesh.obj", file);
                Assert.Equal(version, rwVer);
                return [4, 5, 6];
            });

        Assert.Equal(new byte[] { 4, 5, 6 }, converted);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ModelExportAndCollisionCoordinator.ConvertCollisionModelAsync("   ", version, ct));
    }

    [Fact]
    public void CreateVertexColorTransform_AppliesOperationAndClampsChannels()
    {
        var transform = ModelExportAndCollisionCoordinator.CreateVertexColorTransform(
            new Vector4(0.5f, 0.5f, 0.5f, 1f),
            Operation.Add);

        var result = transform(new Vector4(0.8f, 0.2f, 0.5f, 0.9f));
        Assert.Equal(1.0f, result.X, 4);
        Assert.Equal(0.7f, result.Y, 4);
        Assert.Equal(1.0f, result.Z, 4);
        Assert.Equal(1.0f, result.W, 4);
    }

    [Fact]
    public void DegreesToRadians_ConvertsAllThreeAxes()
    {
        var radians = ModelExportAndCollisionCoordinator.DegreesToRadians(new Vector3(90f, 180f, 0f));
        Assert.Equal(MathF.PI / 2f, radians.X, 4);
        Assert.Equal(MathF.PI, radians.Y, 4);
        Assert.Equal(0f, radians.Z, 4);
    }

    [Fact]
    public async Task RunGuardedModelImportAsync_CoordinatesBusyState_CatchesErrors_AndRespectsDisposed()
    {
        bool busy = false;
        using var coordinator = new AsyncProgressCoordinator(isExternalBusy: () => busy);
        byte[] applied = null;
        Exception reportedError = null;

        // 1. Success path coordinates busy flag with AsyncProgressCoordinator.IsRunning
        bool imported = await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
            isBusy: () => coordinator.IsRunning,
            setBusy: state => busy = state,
            acquireModelAsync: () =>
            {
                Assert.True(coordinator.IsRunning);
                return Task.FromResult<byte[]>([0x10, 0x20]);
            },
            applyModel: bytes => applied = bytes,
            onError: ex => reportedError = ex);

        Assert.True(imported);
        Assert.Equal(new byte[] { 0x10, 0x20 }, applied);
        Assert.Null(reportedError);
        Assert.False(busy);
        Assert.False(coordinator.IsRunning);

        // 2. Busy rejection skips acquire/apply and does not toggle busy
        busy = true;
        bool acquireCalled = false;
        bool rejected = await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
            isBusy: () => coordinator.IsRunning,
            setBusy: state => busy = state,
            acquireModelAsync: () =>
            {
                acquireCalled = true;
                return Task.FromResult<byte[]>([0x99]);
            },
            applyModel: _ => { });

        Assert.False(rejected);
        Assert.False(acquireCalled);
        Assert.True(busy);
        busy = false;

        // 3. Exception during applyModel is caught, routed to onError, and resets busy
        bool failed = await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
            isBusy: () => coordinator.IsRunning,
            setBusy: state => busy = state,
            acquireModelAsync: () => Task.FromResult<byte[]>([0xAA]),
            applyModel: _ => throw new InvalidOperationException("Corrupt model payload"),
            onError: ex => reportedError = ex);

        Assert.False(failed);
        var invalidOp = Assert.IsType<InvalidOperationException>(reportedError);
        Assert.Equal("Corrupt model payload", invalidOp.Message);
        Assert.False(busy);

        // 4. Disposed form suppresses both applyModel and onError while still clearing busy
        bool disposed = false;
        bool applyCalledAfterDispose = false;
        Exception errorAfterDispose = null;
        bool disposedResult = await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
            isBusy: () => coordinator.IsRunning,
            setBusy: state => busy = state,
            acquireModelAsync: () =>
            {
                disposed = true;
                return Task.FromException<byte[]>(new IOException("Late failure"));
            },
            applyModel: _ => applyCalledAfterDispose = true,
            onError: ex => errorAfterDispose = ex,
            isDisposed: () => disposed);

        Assert.False(disposedResult);
        Assert.False(applyCalledAfterDispose);
        Assert.Null(errorAfterDispose);
        Assert.False(busy);
    }

    [Fact]
    public async Task ExportModelWithTextureSnapshotAsync_CapturesSnapshotInWorkflowAndReturnsWarnings()
    {
        var ct = TestContext.Current.CancellationToken;
        bool captureCalled = false;
        IReadOnlyList<string> capturedNames = null;
        string exportedFolder = null;
        TexturePngExportSnapshot exportedSnapshot = null;

        var expectedSnapshot = new TexturePngExportSnapshot([], ["Missing texture tex_a"]);

        IReadOnlyList<string> warnings = await ModelExportAndCollisionCoordinator.ExportModelWithTextureSnapshotAsync(
            Path.Combine("out", "hero.dff"),
            [0x01, 0x02, 0x03],
            AssetType.Model,
            format: null,
            textureExtension: ".png",
            allowBspToObj: true,
            textureNames: ["tex_a", "tex_b"],
            captureTextureSnapshot: (names, _) =>
            {
                captureCalled = true;
                capturedNames = names;
                return expectedSnapshot;
            },
            exportTextureSnapshot: (snapshot, folder, _, _) =>
            {
                exportedSnapshot = snapshot;
                exportedFolder = folder;
            },
            cancellationToken: ct,
            writeRawBytesAsync: (_, _, _) => Task.CompletedTask);

        Assert.True(captureCalled);
        Assert.Equal(new[] { "tex_a", "tex_b" }, capturedNames);
        Assert.Same(expectedSnapshot, exportedSnapshot);
        Assert.Equal("out", exportedFolder);
        Assert.Equal(new[] { "Missing texture tex_a" }, warnings);

        // Empty texture list skips snapshot capture and returns empty warnings
        bool emptyCaptureCalled = false;
        IReadOnlyList<string> emptyWarnings = await ModelExportAndCollisionCoordinator.ExportModelWithTextureSnapshotAsync(
            Path.Combine("out", "hero.dff"),
            [0x01],
            AssetType.Model,
            format: null,
            textureExtension: ".png",
            allowBspToObj: true,
            textureNames: Array.Empty<string>(),
            captureTextureSnapshot: (_, _) =>
            {
                emptyCaptureCalled = true;
                return expectedSnapshot;
            },
            cancellationToken: ct,
            writeRawBytesAsync: (_, _, _) => Task.CompletedTask);

        Assert.False(emptyCaptureCalled);
        Assert.Empty(emptyWarnings);
    }
}
