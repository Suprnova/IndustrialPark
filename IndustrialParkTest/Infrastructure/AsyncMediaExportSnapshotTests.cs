using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Infrastructure;

[Collection("Asset reference display")]
public class AsyncMediaExportSnapshotTests
{
    private sealed class FakeProgressHost : IAsyncProgressHost
    {
        public bool IsDisposed { get; set; }
        public void SetEnabled(bool enabled) { }
    }

    private sealed class ExportableTestRenderAdapter : IAssetRenderAdapter
    {
        private readonly uint modelAssetId;
        private readonly string exportAssetName;
        private readonly Matrix exportWorld;

        public ExportableTestRenderAdapter(uint assetId, uint modelAssetId, string exportAssetName, Matrix exportWorld)
        {
            AssetID = assetId;
            this.modelAssetId = modelAssetId;
            this.exportAssetName = exportAssetName;
            this.exportWorld = exportWorld;
        }

        public uint AssetID { get; }
        public object TargetAsset => this;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public Matrix World => exportWorld;

        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }

        public bool TryGetExportableModel(AssetRenderer renderer, out uint modelId, out string assetName, out Matrix world)
        {
            modelId = modelAssetId;
            assetName = exportAssetName;
            world = exportWorld;
            return true;
        }
    }

    private sealed class StaticModlAdapter : IModelResourceAdapter
    {
        private readonly AssetMODL modl;

        public StaticModlAdapter(AssetMODL modl)
        {
            this.modl = modl;
            AssetID = modl.assetID;
        }

        public uint AssetID { get; }
        public object TargetAsset => modl;
        public string FileNameWithoutExtension => Path.GetFileNameWithoutExtension(modl.assetName);
        public Matrix TransformMatrix => Matrix.Identity;

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => modl;
    }

    private static AssetRWTX CreatePcTextureAsset(string assetName, byte r, byte g, byte b, byte a = 255)
    {
        var rwVersion = new RWVersion(3, 5, 0, 0);
        // Format32bppArgb in PC D3D8 RASTER_C8888 is stored as BGRA per pixel
        byte[] pixels =
        [
            b, g, r, a, b, g, r, a,
            b, g, r, a, b, g, r, a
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

    private static AssetRWTX CreateCorruptTextureAsset(string assetName)
    {
        var corrupt = (AssetRWTX)RuntimeHelpers.GetUninitializedObject(typeof(AssetRWTX));
        corrupt.assetName = assetName;
        corrupt.assetType = AssetType.Texture;
        corrupt.assetID = new AssetID(assetName);
        return corrupt;
    }

    private static byte[] CreateMinimalClumpBytes()
    {
        var clump = new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(Array.Empty<Geometry_000F>()),
            Array.Empty<Atomic_0014>(),
            new Extension_0003(Array.Empty<RWSection>()));

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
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

    [Fact]
    public void CapturePngExportSnapshot_Assets_IsolatesFromPostCaptureMutation()
    {
        var texture = CreatePcTextureAsset("brick_wall", r: 40, g: 120, b: 200);
        TexturePngExportSnapshot snapshot = TextureConverter.CapturePngExportSnapshot([texture]);

        Assert.Equal(1, snapshot.Count);
        Assert.Empty(snapshot.Warnings);

        // Mutate the live AssetRWTX after snapshot capture
        texture.assetName = "mutated_name";
        Array.Fill(texture.Native.textureNativeStruct.mipMaps[0].data, (byte)0x00);

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_png_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            TextureConverter.ExportTexturesAsPng(snapshot, tempDir, progress: null, TestContext.Current.CancellationToken);

            string expectedPath = Path.Combine(tempDir, "brick_wall.png");
            Assert.True(File.Exists(expectedPath));
            Assert.False(File.Exists(Path.Combine(tempDir, "mutated_name.png")));

            using var exported = new Bitmap(expectedPath);
            System.Drawing.Color pixel = exported.GetPixel(0, 0);
            Assert.Equal(40, pixel.R);
            Assert.Equal(120, pixel.G);
            Assert.Equal(200, pixel.B);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CapturePngExportSnapshot_Archives_SkipsMissing_WarnsOnCorrupt_AndIsolatesMutation()
    {
        var archive = CreateHeadlessArchive();
        var validTexture = CreatePcTextureAsset("valid_tex.RW3", r: 220, g: 50, b: 90);
        var corruptTexture = CreateCorruptTextureAsset("corrupt_tex.RW3");

        archive.AddNewAsset(validTexture, 0);
        archive.AddNewAsset(corruptTexture, 0);

        TexturePngExportSnapshot snapshot = TextureConverter.CapturePngExportSnapshot(
            [archive],
            ["valid_tex", "missing_tex", "corrupt_tex"]);

        Assert.Equal(1, snapshot.Count);
        Assert.Single(snapshot.Warnings);
        Assert.Contains("corrupt_tex", snapshot.Warnings[0], StringComparison.Ordinal);

        // Mutate the live texture in the archive after capture
        Array.Fill(validTexture.Native.textureNativeStruct.mipMaps[0].data, (byte)0x11);

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_archive_png_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            TextureConverter.ExportTexturesAsPng(snapshot, tempDir, progress: null, TestContext.Current.CancellationToken);

            string exportedPath = Path.Combine(tempDir, "valid_tex.png");
            Assert.True(File.Exists(exportedPath));

            using var exported = new Bitmap(exportedPath);
            System.Drawing.Color pixel = exported.GetPixel(0, 0);
            Assert.Equal(220, pixel.R);
            Assert.Equal(50, pixel.G);
            Assert.Equal(90, pixel.B);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }

        // Empty and null inputs produce empty snapshots without warnings
        var emptySnapshot = TextureConverter.CapturePngExportSnapshot(Array.Empty<AssetRWTX>());
        Assert.Equal(0, emptySnapshot.Count);
        Assert.Empty(emptySnapshot.Warnings);
    }

    [Fact]
    public void CaptureTxdExportSnapshot_IsolatesFromPostCaptureMutation_AndPreservesCorruptWarnings()
    {
        var validTexture = CreatePcTextureAsset("hero_skin.RW3", r: 15, g: 240, b: 75);
        var corruptTexture = CreateCorruptTextureAsset("broken_tex.RW3");

        TextureTxdExportSnapshot snapshot = TextureConverter.CaptureTxdExportSnapshot([validTexture, corruptTexture]);

        Assert.Equal(1, snapshot.Count);
        Assert.Single(snapshot.Warnings);
        Assert.Contains("broken_tex.RW3", snapshot.Warnings[0], StringComparison.Ordinal);

        // Mutate live AssetRWTX after capture
        validTexture.assetName = "overwritten.RW3";
        Array.Fill(validTexture.Native.textureNativeStruct.mipMaps[0].data, (byte)0x00);

        string tempFile = Path.Combine(Path.GetTempPath(), "ip_txd_snapshot_" + Guid.NewGuid().ToString("N") + ".txd");
        var promptCollector = new CollectingPromptService();
        try
        {
            TextureConverter.ExportTXD(snapshot, tempFile, promptCollector);

            Assert.Single(promptCollector.Messages);
            Assert.Contains("broken_tex.RW3", promptCollector.Messages[0], StringComparison.Ordinal);

            RWSection[] sections = ReadFileMethods.ReadRenderWareFile(tempFile);
            var dictionary = Assert.IsType<TextureDictionary_0016>(Assert.Single(sections));
            var exportedNative = Assert.Single(dictionary.textureNativeList);
            Assert.Equal("hero_skin.RW3", exportedNative.textureNativeStruct.textureName);
            Assert.Equal((byte)75, exportedNative.textureNativeStruct.mipMaps[0].data[0]);
            Assert.Equal((byte)240, exportedNative.textureNativeStruct.mipMaps[0].data[1]);
            Assert.Equal((byte)15, exportedNative.textureNativeStruct.mipMaps[0].data[2]);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public void TextureEditorCoordinator_CaptureTextureExportPayload_IsolatesTxdAndRwtexFromMutation()
    {
        var texture = CreatePcTextureAsset("panel_ui.RW3", r: 99, g: 150, b: 210);
        byte[] expectedTxd = texture.Serialize(Endianness.Little);
        byte[] expectedRwtex = texture.Native.GetBytes(texture.Native.renderWareVersion);

        byte[] capturedTxd = TextureEditorCoordinator.CaptureTextureExportPayload(texture, ".txd", Endianness.Little);
        byte[] capturedRwtex = TextureEditorCoordinator.CaptureTextureExportPayload(texture, ".rwtex", Endianness.Little);

        // Mutate live texture after UI-thread capture
        Array.Fill(texture.Native.textureNativeStruct.mipMaps[0].data, (byte)0x00);

        Assert.Equal(expectedTxd, capturedTxd);
        Assert.Equal(expectedRwtex, capturedRwtex);
        Assert.NotEqual(texture.Serialize(Endianness.Little), capturedTxd);
    }

    [Fact]
    public async Task TextureEditorCoordinator_RunTextureExportAsync_DisposesBitmapCopyOnEarlyExit()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "ip_bitmap_dispose_" + Guid.NewGuid().ToString("N") + ".png");

        // Case 1: Host is already disposed before RunAsync starts
        var disposedHost = new FakeProgressHost { IsDisposed = true };
        using (var coordinator = new AsyncProgressCoordinator(disposedHost))
        {
            var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
            AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
                coordinator,
                "disposed_tex",
                tempFile,
                serializedPayload: null,
                bitmapCopy: bitmapCopy,
                imageFormat: ImageFormat.Png,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(result.Executed);
            Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
            Assert.False(File.Exists(tempFile));
        }

        // Case 2: Coordinator rejects work because external busy guard is active
        var activeHost = new FakeProgressHost { IsDisposed = false };
        using (var busyCoordinator = new AsyncProgressCoordinator(activeHost, isExternalBusy: () => true))
        {
            var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
            AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
                busyCoordinator,
                "busy_tex",
                tempFile,
                serializedPayload: null,
                bitmapCopy: bitmapCopy,
                imageFormat: ImageFormat.Png,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(result.Executed);
            Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
            Assert.False(File.Exists(tempFile));
        }

        // Case 3: Normal completion writes file and disposes bitmapCopy
        try
        {
            using var coordinator = new AsyncProgressCoordinator(activeHost);
            var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
            AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
                coordinator,
                "ok_tex",
                tempFile,
                serializedPayload: null,
                bitmapCopy: bitmapCopy,
                imageFormat: ImageFormat.Png,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.Succeeded);
            Assert.True(File.Exists(tempFile));
            Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task SceneExport_CaptureAndExport_IsolatesMutation_PreservesWarnings_AndPreservesTreatStuffAsByteArray()
    {
        var assetRenderer = new AssetRenderer();

        byte[] jspBytes = CreateMinimalClumpBytes();
        var validJsp = new AssetJSP("level_jsp", AssetType.JSP, jspBytes.ToArray());
        assetRenderer.AddRenderAdapter(new JspRenderAdapter(validJsp));

        var corruptJsp = new AssetJSP("corrupt_jsp", AssetType.JSP, null);
        assetRenderer.AddRenderAdapter(new JspRenderAdapter(corruptJsp));

        byte[] modlBytes = CreateMinimalClumpBytes();
        var modl = new AssetMODL("prop_model", modlBytes.ToArray());
        assetRenderer.AddModelAdapter(new StaticModlAdapter(modl));

        Matrix expectedWorld = Matrix.Translation(10f, 20f, 30f);
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(
            assetId: 0x1001,
            modelAssetId: modl.assetID,
            exportAssetName: "placed_prop",
            exportWorld: expectedWorld));

        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(
            assetId: 0x1002,
            modelAssetId: 0xDEAD9999,
            exportAssetName: "missing_model_prop",
            exportWorld: Matrix.Identity));

        bool originalFlag = ReadFileMethods.treatStuffAsByteArray;
        try
        {
            // UI-thread capture must preserve treatStuffAsByteArray even when reading model sections
            ReadFileMethods.treatStuffAsByteArray = true;
            SceneExportSnapshot snapshot = assetRenderer.CaptureSceneExportSnapshot();
            Assert.True(ReadFileMethods.treatStuffAsByteArray);

            Assert.Equal(2, snapshot.Items.Count);
            Assert.Single(snapshot.FailedAssets);
            Assert.Single(snapshot.SkippedAssets);
            Assert.Equal("missing_model_prop", snapshot.SkippedAssets[0]);

            // Mutate live JSP and MODL buffers and names after capture
            Array.Fill(validJsp.Data, (byte)0x00);
            validJsp.assetName = "mutated_jsp";
            Array.Fill(modl.Data, (byte)0x00);
            modl.assetName = "mutated_modl";

            // Background export must not mutate treatStuffAsByteArray and must use snapshotted bytes/transforms
            var exportedItems = new List<(string FilePath, int SectionCount, Matrix World)>();
            ReadFileMethods.treatStuffAsByteArray = true;

            SceneExportResult result = await Task.Run(() =>
                SceneExportService.ExportScene(
                    snapshot,
                    Path.GetTempPath(),
                    format: null,
                    textureExtension: ".png",
                    progress: null,
                    cancellationToken: TestContext.Current.CancellationToken,
                    exportModel: (path, sections, world) => exportedItems.Add((path, sections.Length, world))),
                TestContext.Current.CancellationToken);

            Assert.True(ReadFileMethods.treatStuffAsByteArray);
            Assert.Equal(2, exportedItems.Count);
            Assert.Contains(exportedItems, item =>
                Path.GetFileName(item.FilePath) == "level_jsp" &&
                item.SectionCount == 1 &&
                item.World == Matrix.Identity);
            Assert.Contains(exportedItems, item =>
                Path.GetFileName(item.FilePath) == "placed_prop" &&
                item.SectionCount == 1 &&
                item.World == expectedWorld);

            Assert.Single(result.SkippedAssets);
            Assert.Equal("missing_model_prop", result.SkippedAssets[0]);
            Assert.Single(result.FailedAssets);
            Assert.Contains(result.Warnings, w => w.Contains("corrupt_jsp", StringComparison.Ordinal));
            Assert.Contains(result.Warnings, w =>
                w.Contains("missing models", StringComparison.Ordinal) &&
                w.Contains("missing_model_prop", StringComparison.Ordinal));
        }
        finally
        {
            ReadFileMethods.treatStuffAsByteArray = originalFlag;
        }
    }

    private static Clump_0010 CreateTexturedClump(params string[] textureNames)
    {
        var materials = textureNames.Select(name => new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                color = new RenderWareFile.Color(255, 255, 255, 255),
                isTextured = 1,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture: new Texture_0006
            {
                textureStruct = new TextureStruct_0001
                {
                    FilterMode = TextureFilterMode.FILTERLINEAR,
                    AddressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
                    AddressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
                    UseMipLevels = 1
                },
                diffuseTextureName = new String_0002(name),
                alphaTextureName = new String_0002(""),
                textureExtension = new Extension_0003()
            },
            materialExtension: new Extension_0003())).ToArray();

        var vertices = new[]
        {
            new Vertex3(1f, 2f, 3f),
            new Vertex3(4f, 5f, 6f),
            new Vertex3(7f, 8f, 9f)
        };

        var triangles = Enumerable.Range(0, materials.Length)
            .Select(i => new RenderWareFile.Triangle((ushort)i, 0, 1, 2))
            .ToArray();

        var geometry = new Geometry_000F(
            materialList: new MaterialList_0008(materials),
            geometryStruct: new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                numTriangles = triangles.Length,
                numVertices = vertices.Length,
                numMorphTargets = 1,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f,
                vertexColors = [],
                textCoords = [],
                textCoords2 = [],
                triangles = triangles,
                morphTargets =
                [
                    new MorphTarget
                    {
                        hasNormals = 0,
                        hasVertices = 1,
                        sphereCenter = new Vertex3(4f, 5f, 6f),
                        radius = 6f,
                        vertices = vertices,
                        normals = []
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        return new Clump_0010(
            frameList: new FrameList_000E([new Frame()], [new Extension_0003()]),
            geometryList: new GeometryList_001A([geometry]),
            atomicList:
            [
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender),
                    atomicExtension = new Extension_0003()
                }
            ],
            clumpExtension: new Extension_0003());
    }

    private static byte[] ExportClumpBytes(Clump_0010 clump) =>
        RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);

    [Fact]
    public void SceneExport_RepeatedPlacements_SharePayload_IsolateLiveMutation_AndParseOnceWithDistinctTransforms()
    {
        var assetRenderer = new AssetRenderer();

        byte[] modlBytes = ExportClumpBytes(CreateTexturedClump("shared_tex", "prop_detail"));
        var modl = new AssetMODL("repeated_prop", modlBytes.ToArray());
        assetRenderer.AddModelAdapter(new StaticModlAdapter(modl));

        Matrix world1 = Matrix.Translation(1f, 2f, 3f);
        Matrix world2 = Matrix.Translation(10f, 20f, 30f);
        Matrix world3 = Matrix.Translation(-5f, 0f, 7f);

        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x2001, modl.assetID, "prop_instance_1", world1));
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x2002, modl.assetID, "prop_instance_2", world2));
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x2003, modl.assetID, "prop_instance_3", world3));

        SceneExportSnapshot snapshot = assetRenderer.CaptureSceneExportSnapshot();

        Assert.Equal(3, snapshot.Items.Count);
        Assert.Same(snapshot.Items[0].Payload, snapshot.Items[1].Payload);
        Assert.Same(snapshot.Items[0].Payload, snapshot.Items[2].Payload);
        Assert.Same(snapshot.Items[0].Data, snapshot.Items[1].Data);
        Assert.Same(snapshot.Items[0].TextureNames, snapshot.Items[1].TextureNames);
        Assert.NotSame(modl.Data, snapshot.Items[0].Data);

        // Mutate live AssetMODL after capture; snapshot must remain isolated
        Array.Fill(modl.Data, (byte)0x00);
        modl.assetName = "mutated_after_capture";

        int parseCount = 0;
        var exported = new List<(string FileName, RWSection[] Sections, Matrix World)>();

        SceneExportResult result = SceneExportService.ExportScene(
            snapshot,
            Path.GetTempPath(),
            format: null,
            textureExtension: ".png",
            progress: null,
            cancellationToken: TestContext.Current.CancellationToken,
            exportModel: (path, sections, world) => exported.Add((Path.GetFileName(path), sections, world)),
            readRenderWareFile: data =>
            {
                parseCount++;
                return ReadFileMethods.ReadRenderWareFile(data);
            });

        Assert.Equal(1, parseCount);
        Assert.Equal(3, exported.Count);
        Assert.Same(exported[0].Sections, exported[1].Sections);
        Assert.Same(exported[0].Sections, exported[2].Sections);
        Assert.Single(exported[0].Sections);
        Assert.IsType<Clump_0010>(exported[0].Sections[0]);

        Assert.Contains(exported, e => e.FileName == "prop_instance_1" && e.World == world1);
        Assert.Contains(exported, e => e.FileName == "prop_instance_2" && e.World == world2);
        Assert.Contains(exported, e => e.FileName == "prop_instance_3" && e.World == world3);

        Assert.Equal(["shared_tex", "prop_detail"], result.TextureNames);
        Assert.Empty(result.FailedAssets);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void SceneExport_DeduplicatesTextureNames_PreservingFirstSeenOrder()
    {
        var assetRenderer = new AssetRenderer();

        var modlA = new AssetMODL("model_a", ExportClumpBytes(CreateTexturedClump("tex_alpha", "tex_shared")));
        var modlB = new AssetMODL("model_b", ExportClumpBytes(CreateTexturedClump("tex_shared", "tex_beta", "tex_alpha", "tex_gamma")));
        assetRenderer.AddModelAdapter(new StaticModlAdapter(modlA));
        assetRenderer.AddModelAdapter(new StaticModlAdapter(modlB));

        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x3001, modlA.assetID, "a_1", Matrix.Translation(1f, 0f, 0f)));
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x3002, modlA.assetID, "a_2", Matrix.Translation(2f, 0f, 0f)));
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x3003, modlB.assetID, "b_1", Matrix.Translation(3f, 0f, 0f)));
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x3004, modlB.assetID, "b_2", Matrix.Translation(4f, 0f, 0f)));

        SceneExportSnapshot snapshot = assetRenderer.CaptureSceneExportSnapshot();

        int parseCount = 0;
        SceneExportResult result = SceneExportService.ExportScene(
            snapshot,
            Path.GetTempPath(),
            format: null,
            textureExtension: ".png",
            progress: null,
            cancellationToken: TestContext.Current.CancellationToken,
            exportModel: (_, _, _) => { },
            readRenderWareFile: data =>
            {
                parseCount++;
                return ReadFileMethods.ReadRenderWareFile(data);
            });

        Assert.Equal(2, parseCount);
        Assert.Equal(["tex_alpha", "tex_shared", "tex_beta", "tex_gamma"], result.TextureNames);
    }

    [Fact]
    public void AssimpIO_BuildExportScene_ConstructsChildNodesDirectly_WithQuotesAndBackslashes_AndReusesSectionsReadOnly()
    {
        const string texWithQuotes = "brick_\"quoted\"\\wall";
        const string texWithBackslash = "metal\\panel_\"02\"";

        RWSection[] sections = [CreateTexturedClump(texWithQuotes, texWithBackslash)];

        Assimp.Scene scene1 = Assimp_IO.BuildExportScene(sections, ".png", Matrix.Translation(10f, 0f, 0f));
        Assimp.Scene scene2 = Assimp_IO.BuildExportScene(sections, ".png", Matrix.Translation(0f, 20f, 0f));

        Assert.NotNull(scene1.RootNode);
        Assert.Equal("root", scene1.RootNode.Name);
        Assert.Equal(2, scene1.RootNode.ChildCount);

        Assert.Equal("mesh_" + texWithQuotes, scene1.RootNode.Children[0].Name);
        Assert.Equal([0], scene1.RootNode.Children[0].MeshIndices);

        Assert.Equal("mesh_" + texWithBackslash, scene1.RootNode.Children[1].Name);
        Assert.Equal([1], scene1.RootNode.Children[1].MeshIndices);

        // Verify worldTransform was applied independently without mutating sections
        Assert.Equal(new System.Numerics.Vector3(11f, 2f, 3f), scene1.Meshes[0].Vertices[0]);
        Assert.Equal(new System.Numerics.Vector3(1f, 22f, 3f), scene2.Meshes[0].Vertices[0]);

        Assert.Throws<ArgumentNullException>(() =>
            Assimp_IO.ExportAssimp(null, "out.dae", sections, true, null, ".png", Matrix.Identity));
    }

    [Fact]
    public void TextureReferenceSnapshots_MatchEagerSnapshots_BytesAndWarnings_AndRespectCancellation()
    {
        var archive = CreateHeadlessArchive();
        var validA = CreatePcTextureAsset("alpha_tex.RW3", r: 10, g: 80, b: 190);
        var validB = CreatePcTextureAsset("beta_tex", r: 210, g: 45, b: 30);
        var corrupt = CreateCorruptTextureAsset("corrupt_tex.RW3");
        archive.AddNewAsset(validA, 0);
        archive.AddNewAsset(validB, 0);
        archive.AddNewAsset(corrupt, 0);

        AssetRWTX[] assets = [validA, corrupt, validB];

        // 1. Archive PNG batch reference snapshot vs eager snapshot
        TexturePngExportSnapshot eagerPng = TextureConverter.CapturePngExportSnapshot(assets);
        TexturePngReferenceSnapshot pngRefs = TextureConverter.CapturePngReferenceSnapshot(assets);
        TexturePngExportSnapshot deferredPng = TextureConverter.CapturePngExportSnapshot(pngRefs, TestContext.Current.CancellationToken);

        Assert.Equal(eagerPng.Count, deferredPng.Count);
        Assert.Equal(eagerPng.Warnings, deferredPng.Warnings);
        for (int i = 0; i < eagerPng.Count; i++)
        {
            Assert.Equal(eagerPng.Entries[i].Name, deferredPng.Entries[i].Name);
            Assert.Equal(
                eagerPng.Entries[i].Native.GetBytes(eagerPng.Entries[i].Native.renderWareVersion),
                deferredPng.Entries[i].Native.GetBytes(deferredPng.Entries[i].Native.renderWareVersion));
        }

        // 2. Scene texture archive reference snapshot vs eager archive snapshot (including corrupt texture warning parity)
        string[] requestedNames = ["alpha_tex", "missing_tex", "corrupt_tex", "beta_tex"];
        TexturePngExportSnapshot eagerArchivePng = TextureConverter.CapturePngExportSnapshot([archive], requestedNames);
        TextureArchiveReferenceSnapshot archiveRefs = TextureConverter.CaptureArchiveTextureReferences([archive]);
        TexturePngExportSnapshot deferredArchivePng = TextureConverter.CapturePngExportSnapshot(
            archiveRefs,
            requestedNames,
            TestContext.Current.CancellationToken);

        Assert.Equal(eagerArchivePng.Count, deferredArchivePng.Count);
        Assert.Equal(eagerArchivePng.Warnings, deferredArchivePng.Warnings);
        for (int i = 0; i < eagerArchivePng.Count; i++)
        {
            Assert.Equal(eagerArchivePng.Entries[i].Name, deferredArchivePng.Entries[i].Name);
            Assert.Equal(
                eagerArchivePng.Entries[i].Native.GetBytes(eagerArchivePng.Entries[i].Native.renderWareVersion),
                deferredArchivePng.Entries[i].Native.GetBytes(deferredArchivePng.Entries[i].Native.renderWareVersion));
        }

        // 3. TXD reference snapshot vs eager TXD export (byte-identical .txd and identical warnings)
        string eagerTxdPath = Path.Combine(Path.GetTempPath(), "ip_txd_eager_" + Guid.NewGuid().ToString("N") + ".txd");
        string deferredTxdPath = Path.Combine(Path.GetTempPath(), "ip_txd_deferred_" + Guid.NewGuid().ToString("N") + ".txd");
        string canceledTxdPath = Path.Combine(Path.GetTempPath(), "ip_txd_canceled_" + Guid.NewGuid().ToString("N") + ".txd");
        try
        {
            var eagerPrompt = new CollectingPromptService();
            var deferredPrompt = new CollectingPromptService();
            var canceledPrompt = new CollectingPromptService();

            TextureConverter.ExportTXD(TextureConverter.CaptureTxdExportSnapshot(assets), eagerTxdPath, eagerPrompt);
            TextureTxdReferenceSnapshot txdRefs = TextureConverter.CaptureTxdReferenceSnapshot(assets);
            TextureConverter.ExportTXD(txdRefs, deferredTxdPath, deferredPrompt, TestContext.Current.CancellationToken);

            Assert.Equal(eagerPrompt.Messages, deferredPrompt.Messages);
            Assert.Equal(File.ReadAllBytes(eagerTxdPath), File.ReadAllBytes(deferredTxdPath));

            // 4. Pre-canceled tokens throw OperationCanceledException cleanly without partial files or warnings
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.Throws<OperationCanceledException>(() =>
                TextureConverter.CapturePngExportSnapshot(pngRefs, cts.Token));
            Assert.Throws<OperationCanceledException>(() =>
                TextureConverter.CapturePngExportSnapshot(archiveRefs, requestedNames, cts.Token));
            Assert.Throws<OperationCanceledException>(() =>
                TextureConverter.CaptureTxdExportSnapshot(txdRefs, cts.Token));
            Assert.Throws<OperationCanceledException>((Action)(() =>
                TextureConverter.ExportTXD(txdRefs, canceledTxdPath, canceledPrompt, cts.Token)));

            Assert.False(File.Exists(canceledTxdPath));
            Assert.Empty(canceledPrompt.Messages);
        }
        finally
        {
            if (File.Exists(eagerTxdPath))
                File.Delete(eagerTxdPath);
            if (File.Exists(deferredTxdPath))
                File.Delete(deferredTxdPath);
            if (File.Exists(canceledTxdPath))
                File.Delete(canceledTxdPath);
        }
    }

    [Fact]
    public async Task SceneExport_ReferenceSnapshot_MatchesEagerExport_PreservesTreatStuffAsByteArray_AndRespectsCancellation()
    {
        var assetRenderer = new AssetRenderer();

        var validJsp = new AssetJSP("level_jsp", AssetType.JSP, ExportClumpBytes(CreateTexturedClump("jsp_tex", "shared_tex")));
        assetRenderer.AddRenderAdapter(new JspRenderAdapter(validJsp));

        var corruptJsp = new AssetJSP("corrupt_jsp", AssetType.JSP, null);
        assetRenderer.AddRenderAdapter(new JspRenderAdapter(corruptJsp));

        var modl = new AssetMODL("prop_model", ExportClumpBytes(CreateTexturedClump("shared_tex", "modl_tex")));
        assetRenderer.AddModelAdapter(new StaticModlAdapter(modl));

        Matrix world1 = Matrix.Translation(1f, 2f, 3f);
        Matrix world2 = Matrix.Translation(10f, 20f, 30f);
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x6001, modl.assetID, "prop_1", world1));
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x6002, modl.assetID, "prop_2", world2));
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x6003, 0xDEAD9999, "missing_prop", Matrix.Identity));

        bool originalFlag = ReadFileMethods.treatStuffAsByteArray;
        try
        {
            ReadFileMethods.treatStuffAsByteArray = true;

            SceneExportSnapshot eagerSnapshot = assetRenderer.CaptureSceneExportSnapshot();
            SceneExportReferenceSnapshot refSnapshot = assetRenderer.CaptureSceneExportReferenceSnapshot();
            Assert.True(ReadFileMethods.treatStuffAsByteArray);

            // Deduplicated MODL reference across placements
            Assert.Equal(4, refSnapshot.Items.Count);
            Assert.Same(refSnapshot.Items[2].ModelAsset, refSnapshot.Items[3].ModelAsset);

            var eagerExported = new List<(string FileName, int SectionCount, Matrix World)>();
            var deferredExported = new List<(string FileName, int SectionCount, Matrix World)>();
            int deferredParseCount = 0;

            SceneExportResult eagerResult = SceneExportService.ExportScene(
                eagerSnapshot,
                Path.GetTempPath(),
                format: null,
                textureExtension: ".png",
                progress: null,
                cancellationToken: TestContext.Current.CancellationToken,
                exportModel: (path, sections, world) => eagerExported.Add((Path.GetFileName(path), sections.Length, world)));

            SceneExportResult deferredResult = await Task.Run(() =>
                SceneExportService.ExportScene(
                    refSnapshot,
                    Path.GetTempPath(),
                    format: null,
                    textureExtension: ".png",
                    progress: null,
                    cancellationToken: TestContext.Current.CancellationToken,
                    exportModel: (path, sections, world) => deferredExported.Add((Path.GetFileName(path), sections.Length, world)),
                    readRenderWareFile: data =>
                    {
                        deferredParseCount++;
                        return RenderWareModelSectionUtility.ReadSections(data, out RWVersion _, treatStuffAsByteArray: false);
                    }),
                TestContext.Current.CancellationToken);

            Assert.True(ReadFileMethods.treatStuffAsByteArray);
            Assert.Equal(2, deferredParseCount); // 1 JSP + 1 unique MODL
            Assert.Equal(eagerExported, deferredExported);
            Assert.Equal(eagerResult.TextureNames, deferredResult.TextureNames);
            Assert.Equal(eagerResult.FailedAssets, deferredResult.FailedAssets);
            Assert.Equal(eagerResult.SkippedAssets, deferredResult.SkippedAssets);
            Assert.Equal(eagerResult.Warnings, deferredResult.Warnings);

            // Pre-canceled token throws cleanly without parsing or exporting
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
                SceneExportService.CaptureSceneExportSnapshot(refSnapshot, cts.Token));
            Assert.Throws<OperationCanceledException>(() =>
                SceneExportService.ExportScene(
                    refSnapshot,
                    Path.GetTempPath(),
                    format: null,
                    textureExtension: ".png",
                    progress: null,
                    cancellationToken: cts.Token,
                    exportModel: (_, _, _) => throw new InvalidOperationException("Should not export when canceled.")));
            Assert.True(ReadFileMethods.treatStuffAsByteArray);
        }
        finally
        {
            ReadFileMethods.treatStuffAsByteArray = originalFlag;
        }
    }
}
