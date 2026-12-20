using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Async;
using RenderWareFile;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class ImportModelAndCollectionCoordinatorTests
{
    [Fact]
    public void GetAvailableAssetTypes_MatchesGameSupportMatrix()
    {
        Assert.Equal([AssetType.Model, AssetType.BSP], ImportModelCoordinator.GetAvailableAssetTypes(GameVersion.N100F));
        Assert.Equal([AssetType.Model, AssetType.JSP, AssetType.BSP], ImportModelCoordinator.GetAvailableAssetTypes(GameVersion.BFBB));
        Assert.Equal([AssetType.Model, AssetType.JSP], ImportModelCoordinator.GetAvailableAssetTypes(GameVersion.Incredibles));
    }

    [Fact]
    public void ComputeOptionMatrix_ComputesModelJspAndReplaceConstraints()
    {
        var modelGcn = ImportModelCoordinator.ComputeOptionMatrix(
            AssetType.Model, Platform.GameCube, isReplacing: false,
            currentOverwriteChecked: false, currentNormalsChecked: false, currentVertexColorsChecked: false, currentGenSimpsChecked: true);

        Assert.True(modelGcn.CreatePIPT.Enabled);
        Assert.False(modelGcn.CreatePIPT.Checked);
        Assert.True(modelGcn.Normals.Enabled);
        Assert.True(modelGcn.Normals.Checked);
        Assert.True(modelGcn.SimpGroupEnabled);
        Assert.True(modelGcn.SolidSimps.Enabled);
        Assert.True(modelGcn.SolidSimps.Checked);

        var jspReplace = ImportModelCoordinator.ComputeOptionMatrix(
            AssetType.JSP, Platform.PlayStation2, isReplacing: true,
            currentOverwriteChecked: false, currentNormalsChecked: true, currentVertexColorsChecked: false, currentGenSimpsChecked: true);

        Assert.False(jspReplace.Overwrite.Enabled);
        Assert.True(jspReplace.Overwrite.Checked);
        Assert.False(jspReplace.Normals.Enabled);
        Assert.False(jspReplace.Normals.Checked);
        Assert.False(jspReplace.SplitClump.Enabled);
        Assert.False(jspReplace.SimpGroupEnabled);
        Assert.False(jspReplace.CollTree.Enabled);
    }

    [Fact]
    public void ResolveRestoredOptions_OnlyAppliesSavedValueWhenOptionIsEnabled()
    {
        var saved = new Dictionary<string, bool>
        {
            ["optEnabled"] = true,
            ["optDisabled"] = true
        };
        var constraints = new Dictionary<string, (bool Enabled, bool DefaultChecked)>
        {
            ["optEnabled"] = (true, false),
            ["optDisabled"] = (false, false),
            ["optMissing"] = (true, true)
        };

        var resolved = ImportModelCoordinator.ResolveRestoredOptions(saved, constraints);
        Assert.True(resolved["optEnabled"]);
        Assert.False(resolved["optDisabled"]);
        Assert.True(resolved["optMissing"]);
    }

    [Fact]
    public void ApplyDroppedFiles_ReplacesOrAppendsDependingOnMode()
    {
        var list = new List<string> { "existing.obj" };
        ImportModelCoordinator.ApplyDroppedFiles(list, ["a.obj", "b.obj"], isReplacing: false);
        Assert.Equal(["existing.obj", "a.obj", "b.obj"], list);

        ImportModelCoordinator.ApplyDroppedFiles(list, ["replacement.obj", "ignored.obj"], isReplacing: true);
        Assert.Equal(["replacement.obj"], list);
    }

    [Fact]
    public void GetModelRenderWareVersion_Returns31ForScoobyAnd35Otherwise()
    {
        Assert.Equal(new RWVersion(3, 1), ImportModelCoordinator.GetModelRenderWareVersion(GameVersion.N100F));
        Assert.Equal(new RWVersion(3, 5), ImportModelCoordinator.GetModelRenderWareVersion(GameVersion.BFBB));
    }

    [Fact]
    public void CollectionEditorCoordinator_FiltersAddsAndFormatsTitles()
    {
        Assert.Equal("String Collection Editor", CollectionEditorCoordinator.GetFormTitle(typeof(string)).Replace("System.", ""));

        var all = new List<object> { "Alpha", "Beta", "Gamma" };
        var filtered = CollectionEditorCoordinator.FilterItems(all, "a");
        Assert.Equal(["Alpha", "Beta", "Gamma"], filtered);

        var filteredBeta = CollectionEditorCoordinator.FilterItems(all, "bet");
        Assert.Equal(["Beta"], filteredBeta);

        var addedIndices = CollectionEditorCoordinator.AddItemsWithFilter(all, filteredBeta, ["Betamax", "Delta"], "bet");
        Assert.Equal([1], addedIndices);
        Assert.Equal(["Beta", "Betamax"], filteredBeta);
        Assert.Equal(5, all.Count);
    }

    [Fact]
    public void CollectionEditorCoordinator_ReordersVisibleAndBackingListsInSync()
    {
        var all = new List<object> { "A1", "B1", "A2", "A3" };
        var visible = new List<object> { "A1", "A2", "A3" };

        var moveUp = CollectionEditorCoordinator.ReorderItems(all, visible, [1, 2], moveUp: true);
        Assert.True(moveUp.Changed);
        Assert.Equal([0, 1], moveUp.NewSelectedIndices);
        Assert.Equal(["A2", "A3", "A1"], visible);
        Assert.Equal(["A2", "B1", "A3", "A1"], all);
    }

    [Fact]
    public async Task RunBatchModelImportAsync_PropagatesCancellationAndSuppressesErrorsWhenClosing()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        using var coordinator = new AsyncProgressCoordinator();
        string shownError = null;

        Task<ImportModelResult> canceledTask = ImportModel.RunBatchModelImportAsync(
            coordinator,
            async (_, ct, errors) =>
            {
                errors.Add("partial failure");
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return [];
            },
            fileCount: 1,
            assetType: AssetType.Model,
            overwrite: true,
            generateSimps: false,
            ledgeGrabSimps: false,
            piptVColors: false,
            visibleSimps: false,
            solidSimps: false,
            cancellationToken: cts.Token,
            canShowUi: () => true,
            showError: msg => shownError = msg);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        cts.Cancel();

        ImportModelResult canceledResult = await canceledTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Null(canceledResult);
        Assert.Null(shownError);

        bool allowUi = true;
        string suppressedError = null;
        ImportModelResult closingResult = await ImportModel.RunBatchModelImportAsync(
            coordinator,
            (_, _, errors) =>
            {
                errors.Add("corrupt mesh");
                allowUi = false;
                return Task.FromResult(new List<List<AssetRecord>>());
            },
            fileCount: 1,
            assetType: AssetType.Model,
            overwrite: false,
            generateSimps: false,
            ledgeGrabSimps: false,
            piptVColors: false,
            visibleSimps: false,
            solidSimps: false,
            cancellationToken: TestContext.Current.CancellationToken,
            canShowUi: () => allowUi,
            showError: msg => suppressedError = msg);

        Assert.NotNull(closingResult);
        Assert.Null(suppressedError);

        string visibleError = null;
        ImportModelResult activeResult = await ImportModel.RunBatchModelImportAsync(
            coordinator,
            (_, _, errors) =>
            {
                errors.Add("corrupt mesh");
                return Task.FromResult(new List<List<AssetRecord>>());
            },
            fileCount: 1,
            assetType: AssetType.Model,
            overwrite: false,
            generateSimps: false,
            ledgeGrabSimps: false,
            piptVColors: false,
            visibleSimps: false,
            solidSimps: false,
            cancellationToken: TestContext.Current.CancellationToken,
            canShowUi: () => true,
            showError: msg => visibleError = msg);

        Assert.NotNull(activeResult);
        Assert.Contains("corrupt mesh", visibleError);
    }

    [Fact]
    public async Task RunSingleModelImportAsync_PropagatesCancellationAndSuppressesErrorsWhenClosing()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        using var coordinator = new AsyncProgressCoordinator();
        string shownError = null;

        Task<byte[]> canceledTask = ImportModel.RunSingleModelImportAsync(
            coordinator,
            "mesh.obj",
            async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return [1, 2, 3];
            },
            cancellationToken: cts.Token,
            canShowUi: () => true,
            showError: msg => shownError = msg);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        cts.Cancel();

        Assert.Null(await canceledTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Null(shownError);

        bool allowUi = true;
        string suppressedError = null;
        byte[] suppressedResult = await ImportModel.RunSingleModelImportAsync(
            coordinator,
            "broken.obj",
            (_, _) =>
            {
                allowUi = false;
                return Task.FromException<byte[]>(new InvalidOperationException("bad model"));
            },
            cancellationToken: TestContext.Current.CancellationToken,
            canShowUi: () => allowUi,
            showError: msg => suppressedError = msg);

        Assert.Null(suppressedResult);
        Assert.Null(suppressedError);

        string visibleError = null;
        byte[] activeResult = await ImportModel.RunSingleModelImportAsync(
            coordinator,
            "broken.obj",
            (_, _) => Task.FromException<byte[]>(new InvalidOperationException("bad model")),
            cancellationToken: TestContext.Current.CancellationToken,
            canShowUi: () => true,
            showError: msg => visibleError = msg);

        Assert.Null(activeResult);
        Assert.Contains("bad model", visibleError);
    }
}
