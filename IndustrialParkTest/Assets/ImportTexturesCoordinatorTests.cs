using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.Assets;

public class ImportTexturesCoordinatorTests
{
    [Fact]
    public void PartitionFilesByNameLength_SeparatesValidAndOversizedNames()
    {
        string exactly31 = new string('a', ImportTexturesCoordinator.MaxTextureNameLength) + ".png";
        string tooLong32 = new string('b', ImportTexturesCoordinator.MaxTextureNameLength + 1) + ".png";

        var result = ImportTexturesCoordinator.PartitionFilesByNameLength(["ok.png", "", null, exactly31, tooLong32]);

        Assert.Equal(["ok.png", exactly31], result.Accepted);
        Assert.Equal([tooLong32], result.Skipped);
    }

    [Fact]
    public void FormatSkippedTexturesWarning_HandlesEmptySingleAndMultiple()
    {
        Assert.Null(ImportTexturesCoordinator.FormatSkippedTexturesWarning(null));
        Assert.Null(ImportTexturesCoordinator.FormatSkippedTexturesWarning([]));

        string single = ImportTexturesCoordinator.FormatSkippedTexturesWarning(["very_long_texture_name_exceeding_31.png"]);
        Assert.Contains("very_long_texture_name_exceeding_31.png", single);
        Assert.Contains("31 characters", single);

        string multiple = ImportTexturesCoordinator.FormatSkippedTexturesWarning(["a.png", "b.png"]);
        Assert.Contains("2 textures", multiple);
    }

    [Fact]
    public void PartitionImportPaths_SeparatesRwTexAndBitmapPathsCaseInsensitively()
    {
        var result = ImportTexturesCoordinator.PartitionImportPaths([
            "tex1.rwtex",
            "tex2.RWTEX",
            "tex3.png",
            "tex4.dds",
            "",
            null
        ]);

        Assert.Equal(["tex1.rwtex", "tex2.RWTEX"], result.RwTexFiles);
        Assert.Equal(["tex3.png", "tex4.dds"], result.BitmapFiles);
    }

    [Theory]
    [InlineData("path/to/wall.png", true, "wall.RW3")]
    [InlineData("path/to/wall.png", false, "wall")]
    [InlineData("floor.rwtex", true, "floor.RW3")]
    public void BuildTextureAssetName_RespectsAppendRw3Flag(string filePath, bool appendRw3, string expected)
    {
        Assert.Equal(expected, ImportTexturesCoordinator.BuildTextureAssetName(filePath, appendRw3));
    }

    [Fact]
    public void ReconcileCompressionFlags_EnforcesMutualExclusion()
    {
        Assert.Equal(new TextureCompressionFlags(true, false),
            ImportTexturesCoordinator.ReconcileCompressionFlags(transFixChecked: true, compressChecked: true, transFixChanged: true));

        Assert.Equal(new TextureCompressionFlags(false, true),
            ImportTexturesCoordinator.ReconcileCompressionFlags(transFixChecked: true, compressChecked: true, transFixChanged: false));

        Assert.Equal(new TextureCompressionFlags(false, false),
            ImportTexturesCoordinator.ReconcileCompressionFlags(transFixChecked: false, compressChecked: false, transFixChanged: true));
    }

    [Fact]
    public void ApplyScoobyTextureFix_ModifiesOnlyScoobyAndPatchesGameCubeByte()
    {
        var gcnData = new byte[0xA0];
        var records = new List<AssetRecord>
        {
            new("tex", AssetType.Texture, 0, gcnData, GameVersion.N100F, Platform.GameCube)
        };

        bool fixCalled = false;
        ImportTexturesCoordinator.ApplyScoobyTextureFix(
            GameVersion.N100F,
            Platform.GameCube,
            records,
            TestContext.Current.CancellationToken,
            data =>
            {
                fixCalled = true;
                data[0] = 0x42;
                return data;
            });

        Assert.True(fixCalled);
        Assert.Equal(0x42, records[0].Data[0]);
        Assert.Equal(0x01, records[0].Data[0x8E]);

        bool bfbbFixCalled = false;
        ImportTexturesCoordinator.ApplyScoobyTextureFix(
            GameVersion.BFBB,
            Platform.GameCube,
            records,
            TestContext.Current.CancellationToken,
            data =>
            {
                bfbbFixCalled = true;
                return data;
            });

        Assert.False(bfbbFixCalled);
    }

    [Fact]
    public async Task ImportTexturesAsync_ImportsRwTexAndBitmapRecordsAndAppliesScoobyFix()
    {
        var ct = TestContext.Current.CancellationToken;
        var bitmapRecord = new AssetRecord("grass.RW3", AssetType.Texture, 0, new byte[0xA0], GameVersion.N100F, Platform.GameCube);

        var results = await ImportTexturesCoordinator.ImportTexturesAsync(
            GameVersion.N100F,
            Platform.GameCube,
            ["sky.rwtex", "grass.png"],
            appendRw3: true,
            flip: false,
            mipmaps: true,
            compress: false,
            transFix: false,
            progress: new Progress<OperationProgress>(_ => { }),
            cancellationToken: ct,
            readRwTexDataAsync: (_, _) => Task.FromResult(new byte[0xA0]),
            createFromBitmapsAsync: (paths, _, _) =>
            {
                Assert.Equal(["grass.png"], paths);
                return Task.FromResult(new List<AssetRecord> { bitmapRecord });
            },
            fixForScooby: data =>
            {
                data[1] = 0x7F;
                return data;
            });

        Assert.Equal(2, results.Count);
        Assert.Equal("sky.RW3", results[0].AssetName);
        Assert.Equal(0x7F, results[0].Data[1]);
        Assert.Equal(0x01, results[0].Data[0x8E]);
        Assert.Equal("grass.RW3", results[1].AssetName);
        Assert.Equal(0x7F, results[1].Data[1]);
        Assert.Equal(0x01, results[1].Data[0x8E]);
    }

    [Fact]
    public async Task ImportTexturesAsync_RespectsCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ImportTexturesCoordinator.ImportTexturesAsync(
                GameVersion.BFBB,
                Platform.GameCube,
                ["sky.rwtex"],
                appendRw3: true,
                flip: false,
                mipmaps: false,
                compress: false,
                transFix: false,
                cancellationToken: cts.Token));
    }

    [Fact]
    public async Task RunTextureImportAsync_PropagatesHostCancellationThroughCoordinatorAndSuppressesErrorPrompt()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        using var coordinator = new AsyncProgressCoordinator();
        string shownError = null;

        Task<(List<AssetRecord> Records, bool overwrite)> importTask = ImportTextures.RunTextureImportAsync(
            coordinator,
            async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return [];
            },
            overwrite: true,
            cancellationToken: cts.Token,
            canShowUi: () => true,
            showError: msg => shownError = msg);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        cts.Cancel();

        var (records, overwrite) = await importTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Null(records);
        Assert.False(overwrite);
        Assert.Null(shownError);
    }

    [Fact]
    public async Task RunTextureImportAsync_GuardsPostAwaitErrorPromptAgainstClosingOrCanceledState()
    {
        using var coordinator = new AsyncProgressCoordinator();

        bool allowUi = true;
        string suppressedError = null;
        var suppressed = await ImportTextures.RunTextureImportAsync(
            coordinator,
            (_, _) =>
            {
                allowUi = false;
                return Task.FromException<List<AssetRecord>>(new InvalidOperationException("bad texture"));
            },
            overwrite: false,
            cancellationToken: TestContext.Current.CancellationToken,
            canShowUi: () => allowUi,
            showError: msg => suppressedError = msg);

        Assert.Null(suppressed.Records);
        Assert.Null(suppressedError);

        string shownError = null;
        var shown = await ImportTextures.RunTextureImportAsync(
            coordinator,
            (_, _) => Task.FromException<List<AssetRecord>>(new InvalidOperationException("bad texture")),
            overwrite: false,
            cancellationToken: TestContext.Current.CancellationToken,
            canShowUi: () => true,
            showError: msg => shownError = msg);

        Assert.Null(shown.Records);
        Assert.Contains("bad texture", shownError);
    }
}
