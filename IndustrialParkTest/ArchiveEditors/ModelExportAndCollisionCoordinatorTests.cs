using Assimp;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.ArchiveEditors;

[Collection("Asset reference display")]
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

    [Theory]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    public void GetCollisionButtonStates_ComputesBuildAndRemoveAvailability(
        bool isNativeData,
        bool hasCollisionPlg,
        bool expectedBuildEnabled,
        bool expectedRemoveEnabled)
    {
        Assert.Equal(
            new CollisionButtonStates(BuildEnabled: expectedBuildEnabled, RemoveEnabled: expectedRemoveEnabled),
            ModelExportAndCollisionCoordinator.GetCollisionButtonStates(isNativeData, hasCollisionPlg));
    }

    [Fact]
    public void GetCollisionButtonStates_MatchesSyntheticCollisionPlgModels()
    {
        var withoutPlg = new AssetMODL("coll_without_plg", CreateSyntheticClumpBytes(includeCollisionPlg: false));
        Assert.False(withoutPlg.IsNativeData);
        Assert.False(withoutPlg.HasCollisionPLG);
        Assert.Equal(
            new CollisionButtonStates(BuildEnabled: true, RemoveEnabled: false),
            ModelExportAndCollisionCoordinator.GetCollisionButtonStates(withoutPlg.IsNativeData, withoutPlg.HasCollisionPLG));

        var withPlg = new AssetMODL("coll_with_plg", CreateSyntheticClumpBytes(includeCollisionPlg: true));
        Assert.False(withPlg.IsNativeData);
        Assert.True(withPlg.HasCollisionPLG);
        Assert.Equal(
            new CollisionButtonStates(BuildEnabled: true, RemoveEnabled: true),
            ModelExportAndCollisionCoordinator.GetCollisionButtonStates(withPlg.IsNativeData, withPlg.HasCollisionPLG));
    }

    [Theory]
    [InlineData(128L, 64L, "128", "64")]
    [InlineData(0L, 0L, "0", "0")]
    [InlineData(42L, null, "42", "0")]
    [InlineData(null, 17L, "0", "17")]
    [InlineData(null, null, "0", "0")]
    public void FormatCollisionStats_FormatsCountsAndDefaultsNullToZero(
        long? vertexAmount,
        long? triangleAmount,
        string expectedVertexText,
        string expectedTriangleText)
    {
        Assert.Equal(
            new CollisionStatsDisplay(expectedVertexText, expectedTriangleText),
            ModelExportAndCollisionCoordinator.FormatCollisionStats(vertexAmount, triangleAmount));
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
    public async Task ExportModelWithTextureSnapshotAsync_ExportsPreCapturedSnapshotAndReturnsWarnings()
    {
        var ct = TestContext.Current.CancellationToken;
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
            textureSnapshot: expectedSnapshot,
            exportTextureSnapshot: (snapshot, folder, _, _) =>
            {
                exportedSnapshot = snapshot;
                exportedFolder = folder;
            },
            cancellationToken: ct,
            writeRawBytesAsync: (_, _, _) => Task.CompletedTask);

        Assert.Same(expectedSnapshot, exportedSnapshot);
        Assert.Equal("out", exportedFolder);
        Assert.Equal(new[] { "Missing texture tex_a" }, warnings);

        // Null texture snapshot skips texture export and returns empty warnings
        bool exportCalledForNull = false;
        IReadOnlyList<string> emptyWarnings = await ModelExportAndCollisionCoordinator.ExportModelWithTextureSnapshotAsync(
            Path.Combine("out", "hero.dff"),
            [0x01],
            AssetType.Model,
            format: null,
            textureExtension: ".png",
            allowBspToObj: true,
            textureSnapshot: null,
            exportTextureSnapshot: (_, _, _, _) => exportCalledForNull = true,
            cancellationToken: ct,
            writeRawBytesAsync: (_, _, _) => Task.CompletedTask);

        Assert.False(exportCalledForNull);
        Assert.Empty(emptyWarnings);
    }

    private static byte[] CreateSyntheticClumpBytes(
        bool includeCollisionPlg = false,
        string diffuseTextureName = null,
        RWVersion? version = null)
    {
        var rwVersion = version ?? new RWVersion(3, 5, 0, 0);
        var vertices = new[]
        {
            new Vertex3(1f, 0f, 0f),
            new Vertex3(0f, 2f, 0f),
            new Vertex3(0f, 0f, 3f),
        };
        var triangles = new[]
        {
            new RenderWareFile.Triangle(0, 0, 1, 2)
        };
        var vertexColors = new[]
        {
            new RenderWareFile.Color(100, 50, 25, 255),
            new RenderWareFile.Color(100, 50, 25, 255),
            new RenderWareFile.Color(100, 50, 25, 255),
        };

        Texture_0006 texture = null;
        int isTextured = 0;
        if (!string.IsNullOrEmpty(diffuseTextureName))
        {
            isTextured = 1;
            texture = new Texture_0006
            {
                textureStruct = new TextureStruct_0001
                {
                    FilterMode = TextureFilterMode.FILTERLINEAR,
                    AddressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
                    AddressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
                },
                diffuseTextureName = new String_0002(diffuseTextureName),
                alphaTextureName = new String_0002(string.Empty),
                textureExtension = new Extension_0003(),
            };
        }

        var material = new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                unusedFlags = 0,
                color = new RenderWareFile.Color(255, 255, 255, 255),
                unusedInt2 = 0,
                isTextured = isTextured,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture: texture,
            materialExtension: new Extension_0003());

        var extensions = new List<RWSection>
        {
            new BinMeshPLG_050E
            {
                binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
                numMeshes = 1,
                totalIndexCount = 3,
                binMeshList = [new BinMesh { indexCount = 3, materialIndex = 0, vertexIndices = [0, 1, 2] }]
            }
        };

        var geometry = new Geometry_000F(
            materialList: new MaterialList_0008([material]),
            geometryStruct: new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYPRELIT,
                numTriangles = triangles.Length,
                numVertices = vertices.Length,
                numMorphTargets = 1,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f,
                vertexColors = vertexColors,
                textCoords = [],
                textCoords2 = [],
                triangles = triangles,
                morphTargets =
                [
                    new MorphTarget
                    {
                        hasNormals = 0,
                        hasVertices = 1,
                        sphereCenter = new Vertex3(0f, 0f, 0f),
                        radius = 3f,
                        vertices = vertices,
                        normals = []
                    }
                ]
            },
            geometryExtension: new Extension_0003(extensions.ToArray()));

        var atomic = new Atomic_0014
        {
            atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender),
            atomicExtension = new Extension_0003()
        };

        var clump = new Clump_0010(
            new FrameList_000E([new Frame()], [new Extension_0003()]),
            new GeometryList_001A([geometry]),
            [atomic],
            new Extension_0003());

        byte[] clumpBytes = RenderWareModelSectionUtility.ExportSections([clump], rwVersion, treatStuffAsByteArray: false);

        if (includeCollisionPlg)
            clumpBytes = AssetRenderWareModel.BuildCollisionTreeData(clumpBytes, GameVersion.BFBB, isNativeData: false).Data;

        return clumpBytes;
    }

    private static Archive CreateHeadlessArchiveWithTexture(string textureName, byte r, byte g, byte b)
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

        var rwVersion = new RWVersion(3, 5, 0, 0);
        byte[] pixels =
        [
            b, g, r, 255, b, g, r, 255,
            b, g, r, 255, b, g, r, 255
        ];

        var native = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                textureName = textureName,
                alphaName = string.Empty,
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
                mipMaps = [new MipMapEntry(pixels.Length, pixels)]
            },
            textureNativeExtension = new Extension_0003()
        };

        byte[] rwBytes = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(native), rwVersion);
        archive.AddNewAsset(new AssetRWTX(textureName, rwBytes), 0);
        return archive;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x10, 0x00 })]
    [InlineData(new byte[] { 0x10, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 })]
    public void PureRenderWareTransforms_RejectEmptyAndCorruptPayloads(byte[] payload)
    {
        var ct = TestContext.Current.CancellationToken;
        var colorTransform = ModelExportAndCollisionCoordinator.CreateVertexColorTransform(Vector4.One, Operation.Replace);
        var material = new Material_0007(
            new MaterialStruct_0001(),
            texture: null,
            materialExtension: new Extension_0003());

        Assert.Throws<InvalidDataException>(() => AssetRenderWareModel.ReadValidatedRenderWareSections(payload, ct));
        Assert.Throws<InvalidDataException>(() => AssetRenderWareModel.ApplyVertexColorsData(payload, colorTransform, ct));
        Assert.Throws<InvalidDataException>(() => AssetRenderWareModel.ApplyScaleData(payload, new Vector3(2f), ct));
        Assert.Throws<InvalidDataException>(() => AssetRenderWareModel.ApplyRotationData(payload, 0.5f, 0f, 0f, ct));
        Assert.Throws<InvalidDataException>(() => AssetRenderWareModel.RemoveCollisionTreeData(payload, ct));
        Assert.Throws<InvalidDataException>(() => AssetRenderWareModel.ApplyAtomicFlagsData(payload, [AtomicFlags.Render], ct));
        Assert.Throws<InvalidDataException>(() => AssetRenderWareModel.ApplyMaterialsData(payload, [material], ct));
        Assert.Throws<InvalidDataException>(() => AssetRenderWareModel.BuildCollisionTreeData(payload, GameVersion.BFBB, false, cancellationToken: ct));
    }

    [Fact]
    public async Task PureRenderWareTransforms_HonorCancellationToken()
    {
        byte[] validData = CreateSyntheticClumpBytes(includeCollisionPlg: true);
        var colorTransform = ModelExportAndCollisionCoordinator.CreateVertexColorTransform(Vector4.One, Operation.Replace);
        var material = new Material_0007(
            new MaterialStruct_0001(),
            texture: null,
            materialExtension: new Extension_0003());

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => AssetRenderWareModel.ReadValidatedRenderWareSections(validData, cts.Token));
        Assert.Throws<OperationCanceledException>(() => AssetRenderWareModel.ExtractTextureNames(validData, cts.Token));
        Assert.Throws<OperationCanceledException>(() => AssetRenderWareModel.ApplyVertexColorsData(validData, colorTransform, cts.Token));
        Assert.Throws<OperationCanceledException>(() => AssetRenderWareModel.ApplyScaleData(validData, new Vector3(2f), cts.Token));
        Assert.Throws<OperationCanceledException>(() => AssetRenderWareModel.ApplyRotationData(validData, 0.5f, 0f, 0f, cts.Token));
        Assert.Throws<OperationCanceledException>(() => AssetRenderWareModel.RemoveCollisionTreeData(validData, cts.Token));
        Assert.Throws<OperationCanceledException>(() => AssetRenderWareModel.ApplyAtomicFlagsData(validData, [AtomicFlags.Render], cts.Token));
        Assert.Throws<OperationCanceledException>(() => AssetRenderWareModel.ApplyMaterialsData(validData, [material], cts.Token));

        await Assert.ThrowsAsync<OperationCanceledException>(() => ModelExportAndCollisionCoordinator.ApplyVertexColorsAsync(validData, colorTransform, cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ModelExportAndCollisionCoordinator.ApplyScaleAsync(validData, new Vector3(2f), cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ModelExportAndCollisionCoordinator.ApplyRotationAsync(validData, 0.5f, 0f, 0f, cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ModelExportAndCollisionCoordinator.RemoveCollisionTreeAsync(validData, cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ModelExportAndCollisionCoordinator.ApplyAtomicFlagsAsync(validData, [AtomicFlags.Render], cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ModelExportAndCollisionCoordinator.ApplyMaterialsAsync(validData, [material], cts.Token));
    }

    [Fact]
    public void PureRenderWareTransforms_RoundTripAllModelMutations()
    {
        var ct = TestContext.Current.CancellationToken;
        var expectedVersion = new RWVersion(3, 5, 0, 0);
        byte[] original = CreateSyntheticClumpBytes(includeCollisionPlg: true, diffuseTextureName: "hero_diffuse", version: expectedVersion);

        // 1. ExtractTextureNames
        Assert.Equal(new[] { "hero_diffuse" }, AssetRenderWareModel.ExtractTextureNames(original, ct));
        Assert.Empty(AssetRenderWareModel.ExtractTextureNames(Array.Empty<byte>(), ct));
        Assert.Empty(AssetRenderWareModel.ExtractTextureNames([0x01, 0x02], ct));

        // 2. ApplyVertexColorsData
        var colorTransform = ModelExportAndCollisionCoordinator.CreateVertexColorTransform(new Vector4(1f, 0f, 0.5f, 1f), Operation.Replace);
        var (coloredBytes, coloredVer) = AssetRenderWareModel.ApplyVertexColorsData(original, colorTransform, ct);
        Assert.Equal(expectedVersion, coloredVer);
        var coloredClump = Assert.IsType<Clump_0010>(AssetRenderWareModel.ReadValidatedRenderWareSections(coloredBytes, ct).Sections[0]);
        var firstColor = coloredClump.geometryList.geometryList[0].geometryStruct.vertexColors[0];
        Assert.Equal(255, firstColor.R);
        Assert.Equal(0, firstColor.G);
        Assert.InRange(firstColor.B, 127, 128);
        Assert.Equal(255, firstColor.A);

        // 3. ApplyScaleData
        var (scaledBytes, scaledVer) = AssetRenderWareModel.ApplyScaleData(original, new Vector3(2f, 3f, 4f), ct);
        Assert.Equal(expectedVersion, scaledVer);
        var scaledClump = Assert.IsType<Clump_0010>(AssetRenderWareModel.ReadValidatedRenderWareSections(scaledBytes, ct).Sections[0]);
        var scaledVerts = scaledClump.geometryList.geometryList[0].geometryStruct.morphTargets[0].vertices;
        Assert.Equal(2f, scaledVerts[0].X, 3);
        Assert.Equal(6f, scaledVerts[1].Y, 3);
        Assert.Equal(12f, scaledVerts[2].Z, 3);
        Assert.True(scaledClump.geometryList.geometryList[0].geometryStruct.morphTargets[0].radius > 3f);

        // 4. ApplyRotationData (90 deg yaw around Y: (1, 0, 0) -> (0, 0, -1))
        var (rotatedBytes, rotatedVer) = AssetRenderWareModel.ApplyRotationData(original, MathF.PI / 2f, 0f, 0f, ct);
        Assert.Equal(expectedVersion, rotatedVer);
        var rotatedClump = Assert.IsType<Clump_0010>(AssetRenderWareModel.ReadValidatedRenderWareSections(rotatedBytes, ct).Sections[0]);
        var rotatedVert0 = rotatedClump.geometryList.geometryList[0].geometryStruct.morphTargets[0].vertices[0];
        Assert.InRange(MathF.Abs(rotatedVert0.X), 0f, 0.001f);
        Assert.InRange(MathF.Abs(rotatedVert0.Z) - 1f, -0.001f, 0.001f);

        // 5. RemoveCollisionTreeData
        var (noCollBytes, noCollVer) = AssetRenderWareModel.RemoveCollisionTreeData(original, ct);
        Assert.Equal(expectedVersion, noCollVer);
        var noCollClump = Assert.IsType<Clump_0010>(AssetRenderWareModel.ReadValidatedRenderWareSections(noCollBytes, ct).Sections[0]);
        var geoExtensions = noCollClump.geometryList.geometryList[0].geometryExtension.extensionSectionList;
        Assert.DoesNotContain(geoExtensions, ex => ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);
        Assert.Contains(geoExtensions, ex => ex.sectionIdentifier == RenderWareFile.Section.BinMeshPLG);

        // 6. ApplyAtomicFlagsData
        var (flagsBytes, flagsVer) = AssetRenderWareModel.ApplyAtomicFlagsData(original, [AtomicFlags.None], ct);
        Assert.Equal(expectedVersion, flagsVer);
        var flagsClump = Assert.IsType<Clump_0010>(AssetRenderWareModel.ReadValidatedRenderWareSections(flagsBytes, ct).Sections[0]);
        Assert.Equal(AtomicFlags.None, flagsClump.atomicList[0].atomicStruct.flags);

        // 7. ApplyMaterialsData (add MaterialEffectsPLG_0120, verify atomic extension gains it)
        var updatedMat = new Material_0007(
            new MaterialStruct_0001
            {
                color = new RenderWareFile.Color(10, 20, 30, 255),
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture: null,
            materialExtension: new Extension_0003([new MaterialEffectsPLG_0120 { value = MaterialEffectType.BumpMap }]));
        var (matBytes, matVer) = AssetRenderWareModel.ApplyMaterialsData(original, [updatedMat], ct);
        Assert.Equal(expectedVersion, matVer);
        var matClump = Assert.IsType<Clump_0010>(AssetRenderWareModel.ReadValidatedRenderWareSections(matBytes, ct).Sections[0]);
        var appliedMat = matClump.geometryList.geometryList[0].materialList.materialList[0];
        Assert.Equal(10, appliedMat.materialStruct.color.R);
        Assert.Equal(20, appliedMat.materialStruct.color.G);
        Assert.Equal(30, appliedMat.materialStruct.color.B);
        Assert.Contains(matClump.atomicList[0].atomicExtension.extensionSectionList, ex => ex is MaterialEffectsPLG_0120);
    }

    [Fact]
    public async Task ExportModelWithArchiveTexturesAsync_ResolvesAndClonesTexturesOffUiThread()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] modelBytes = CreateSyntheticClumpBytes(diffuseTextureName: "hero_diffuse");
        var archive = CreateHeadlessArchiveWithTexture("hero_diffuse.RW3", r: 210, g: 120, b: 45);

        // Lightweight UI-thread capture only collects references without cloning or parsing model textures
        TextureArchiveReferenceSnapshot archiveRefs = TextureConverter.CaptureArchiveTextureReferences([archive]);
        Assert.Equal(1, archiveRefs.Count);

        // Removing texture from live archive after reference capture does not break background export
        archive.RemoveAsset(new AssetID("hero_diffuse.RW3"));

        TexturePngExportSnapshot exportedSnapshot = null;
        string exportedFolder = null;

        IReadOnlyList<string> warnings = await ModelExportAndCollisionCoordinator.ExportModelWithArchiveTexturesAsync(
            Path.Combine("exports", "hero.dff"),
            modelBytes,
            AssetType.Model,
            format: null,
            textureExtension: ".png",
            allowBspToObj: true,
            archiveTextures: archiveRefs,
            exportTextureSnapshot: (snap, folder, _, _) =>
            {
                exportedSnapshot = snap;
                exportedFolder = folder;
            },
            cancellationToken: ct,
            writeRawBytesAsync: (_, _, _) => Task.CompletedTask);

        Assert.Empty(warnings);
        Assert.Equal("exports", exportedFolder);
        Assert.NotNull(exportedSnapshot);
        Assert.Equal(1, exportedSnapshot.Count);
        Assert.Equal("hero_diffuse", exportedSnapshot.Entries[0].Name);
        byte[] clonedPixels = exportedSnapshot.Entries[0].Native.textureNativeStruct.mipMaps[0].data;
        Assert.Equal(45, clonedPixels[0]);  // B
        Assert.Equal(120, clonedPixels[1]); // G
        Assert.Equal(210, clonedPixels[2]); // R
        Assert.Equal(255, clonedPixels[3]); // A

        // Cancellation before capture throws OperationCanceledException
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            TextureConverter.CapturePngExportSnapshot(archiveRefs, ["hero_diffuse"], cts.Token));
    }
}
