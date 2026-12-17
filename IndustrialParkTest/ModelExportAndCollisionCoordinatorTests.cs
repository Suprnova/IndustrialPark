using Assimp;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets.Colors;
using RenderWareFile;
using SharpDX;
using System;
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
}
