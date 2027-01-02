using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.ArchiveEditors;

[Collection("Asset reference display")]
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
        Assert.True(modelGcn.CollTree.Enabled);
        Assert.True(modelGcn.CollTree.Checked);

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
        Assert.False(jspReplace.CollTree.Checked);

        var bspGcn = ImportModelCoordinator.ComputeOptionMatrix(
            AssetType.BSP, Platform.GameCube, isReplacing: false,
            currentOverwriteChecked: false, currentNormalsChecked: true, currentVertexColorsChecked: false, currentGenSimpsChecked: false);

        Assert.False(bspGcn.CollTree.Enabled);
        Assert.False(bspGcn.CollTree.Checked);
        Assert.False(bspGcn.GeoTriangles.Enabled);
        Assert.False(bspGcn.GeoTriangles.Checked);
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

    [Fact]
    public void ComputeOptionMatrix_PreservesOptionalFlipUVsTexCoordsAndTriStripsStates()
    {
        var defaultMatrix = ImportModelCoordinator.ComputeOptionMatrix(
            AssetType.Model, Platform.GameCube, isReplacing: false,
            currentOverwriteChecked: false, currentNormalsChecked: false, currentVertexColorsChecked: false, currentGenSimpsChecked: false);

        Assert.True(defaultMatrix.FlipUVs.Enabled);
        Assert.False(defaultMatrix.FlipUVs.Checked);
        Assert.True(defaultMatrix.TexCoords.Enabled);
        Assert.False(defaultMatrix.TexCoords.Checked);
        Assert.True(defaultMatrix.TriStrips.Enabled);
        Assert.False(defaultMatrix.TriStrips.Checked);

        foreach (AssetType type in new[] { AssetType.Model, AssetType.JSP, AssetType.BSP })
        {
            var preserved = ImportModelCoordinator.ComputeOptionMatrix(
                type, Platform.GameCube, isReplacing: false,
                currentOverwriteChecked: false, currentNormalsChecked: false, currentVertexColorsChecked: false, currentGenSimpsChecked: false,
                currentFlipUVsChecked: true, currentTexCoordsChecked: true, currentTriStripsChecked: true);

            Assert.True(preserved.FlipUVs.Enabled);
            Assert.True(preserved.FlipUVs.Checked);
            Assert.True(preserved.TexCoords.Enabled);
            Assert.True(preserved.TexCoords.Checked);
            Assert.True(preserved.TriStrips.Enabled);
            Assert.True(preserved.TriStrips.Checked);
        }
    }

    [Fact]
    public async Task RunBatchModelImportAsync_ReportsUnhandledExceptionAndSuppressesWhenUiUnavailable()
    {
        using var coordinator = new AsyncProgressCoordinator();

        string visibleError = null;
        ImportModelResult failedResult = await ImportModel.RunBatchModelImportAsync(
            coordinator,
            (_, _, _) => Task.FromException<List<List<AssetRecord>>>(new InvalidOperationException("batch failure")),
            fileCount: 2,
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

        Assert.Null(failedResult);
        Assert.NotNull(visibleError);
        Assert.Contains("batch failure", visibleError);

        bool allowUi = true;
        string suppressedError = null;
        ImportModelResult suppressedResult = await ImportModel.RunBatchModelImportAsync(
            coordinator,
            (_, _, _) =>
            {
                allowUi = false;
                return Task.FromException<List<List<AssetRecord>>>(new InvalidOperationException("suppressed failure"));
            },
            fileCount: 2,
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

        Assert.Null(suppressedResult);
        Assert.Null(suppressedError);
    }

    [Fact]
    public void SplitClump_RejectsMalformedAndOutOfBoundsInputsAndSplitsValidClump()
    {
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump(null));
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump([]));
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump([1, 2, 3, 4]));

        byte[] nonClumpBytes = RenderWareModelSectionUtility.ExportSections(
            [new String_0002("not a clump")],
            new RWVersion(3, 5, 0, 0),
            treatStuffAsByteArray: false);
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump(nonClumpBytes));

        byte[] tooFewGeometries = ExportTestClump(frameCount: 3, geometryCount: 2, [(0, 0), (1, 1), (2, 0)]);
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump(tooFewGeometries));

        byte[] tooFewAtomics = ExportTestClump(frameCount: 3, geometryCount: 3, [(0, 0), (1, 1)]);
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump(tooFewAtomics));

        byte[] badFrameIndexHigh = ExportTestClump(frameCount: 3, geometryCount: 3, [(0, 0), (1, 1), (99, 2)]);
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump(badFrameIndexHigh));

        byte[] badFrameIndexNeg = ExportTestClump(frameCount: 3, geometryCount: 3, [(0, 0), (-1, 1), (2, 2)]);
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump(badFrameIndexNeg));

        byte[] badGeoIndexHigh = ExportTestClump(frameCount: 3, geometryCount: 3, [(0, 0), (1, 1), (2, 99)]);
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump(badGeoIndexHigh));

        byte[] badGeoIndexNeg = ExportTestClump(frameCount: 3, geometryCount: 3, [(0, 0), (1, -1), (2, 2)]);
        Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump(badGeoIndexNeg));

        byte[] validClump = ExportTestClump(frameCount: 3, geometryCount: 3, [(0, 0), (1, 1), (2, 2)]);
        RWSection[] split = ImportModelCoordinator.SplitClump(validClump);
        Assert.Equal(3, split.Length);
        foreach (RWSection section in split)
        {
            var clump = Assert.IsType<Clump_0010>(section);
            Assert.Single(clump.frameList.frameListStruct.frames);
            Assert.Single(clump.geometryList.geometryList);
            Assert.Single(clump.atomicList);
            Assert.Equal(0, clump.atomicList[0].atomicStruct.frameIndex);
            Assert.Equal(0, clump.atomicList[0].atomicStruct.geometryIndex);
        }
    }

    [Fact]
    public async Task SplitClumpAndBuildModelData_RestoresTreatStuffAsByteArray()
    {
        bool original = ReadFileMethods.treatStuffAsByteArray;
        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_import_model_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            byte[] validClump = ExportTestClump(frameCount: 3, geometryCount: 3, [(0, 0), (1, 1), (2, 2)]);
            string dffPath = Path.Combine(tempDir, "clump.dff");
            await File.WriteAllBytesAsync(dffPath, validClump, TestContext.Current.CancellationToken);

            ReadFileMethods.treatStuffAsByteArray = true;
            RWSection[] split = ImportModelCoordinator.SplitClump(validClump);
            Assert.Equal(3, split.Length);
            Assert.True(ReadFileMethods.treatStuffAsByteArray);

            Assert.Throws<InvalidDataException>(() => ImportModelCoordinator.SplitClump([1, 2, 3]));
            Assert.True(ReadFileMethods.treatStuffAsByteArray);

            byte[] singleData = await ImportModelCoordinator.BuildSingleModelDataAsync(
                GameVersion.BFBB,
                AssetType.Model,
                dffPath,
                new ImportModelSettings(),
                TestContext.Current.CancellationToken);
            Assert.Equal(validClump, singleData);
            Assert.True(ReadFileMethods.treatStuffAsByteArray);

            var errors = new List<string>();
            List<List<AssetRecord>> batchCollections = await ImportModelCoordinator.BuildBatchModelCollectionsAsync(
                GameVersion.BFBB,
                Platform.GameCube,
                AssetType.JSP,
                [dffPath],
                new ImportModelSettings(),
                splitClump: true,
                errors,
                ct: TestContext.Current.CancellationToken);
            Assert.Empty(errors);
            Assert.Single(batchCollections);
            Assert.Equal(3, batchCollections[0].Count);
            Assert.True(ReadFileMethods.treatStuffAsByteArray);
        }
        finally
        {
            ReadFileMethods.treatStuffAsByteArray = original;
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static byte[] ExportTestClump(int frameCount, int geometryCount, (int FrameIndex, int GeometryIndex)[] atomicPairs)
    {
        var frames = new Frame[frameCount];
        var frameExts = new Extension_0003[frameCount];
        for (int i = 0; i < frameCount; i++)
        {
            frames[i] = new Frame();
            frameExts[i] = new Extension_0003();
        }

        var geometries = new Geometry_000F[geometryCount];
        for (int i = 0; i < geometryCount; i++)
        {
            var material = new Material_0007(
                new MaterialStruct_0001
                {
                    color = new RenderWareFile.Color(255, 255, 255, 255),
                    ambient = 1f,
                    specular = 1f,
                    diffuse = 1f
                },
                texture: null,
                materialExtension: new Extension_0003(Array.Empty<RWSection>()));

            var geoStruct = new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                numTriangles = 0,
                numVertices = 0,
                numMorphTargets = 1,
                triangles = Array.Empty<Triangle>(),
                morphTargets =
                [
                    new MorphTarget
                    {
                        sphereCenter = new Vertex3(0f, 0f, 0f),
                        radius = 1f,
                        hasVertices = 1,
                        hasNormals = 0,
                        vertices = Array.Empty<Vertex3>()
                    }
                ]
            };

            geometries[i] = new Geometry_000F(
                new MaterialList_0008([material]),
                geoStruct,
                new Extension_0003(Array.Empty<RWSection>()));
        }

        var atomics = new Atomic_0014[atomicPairs.Length];
        for (int i = 0; i < atomicPairs.Length; i++)
        {
            atomics[i] = new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(atomicPairs[i].FrameIndex, atomicPairs[i].GeometryIndex, AtomicFlags.Render),
                atomicExtension = new Extension_0003()
            };
        }

        var clump = new Clump_0010(
            new FrameList_000E(frames, frameExts),
            new GeometryList_001A(geometries),
            atomics,
            new Extension_0003());

        return RenderWareModelSectionUtility.ExportSections(
            [clump],
            new RWVersion(3, 5, 0, 0),
            treatStuffAsByteArray: false);
    }
}
