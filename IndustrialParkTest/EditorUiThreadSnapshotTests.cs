using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Endianness = IndustrialPark.Endianness;
using IpAsset = IndustrialPark.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EditorUiThreadSnapshotTests
{
    #region Helpers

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

    private static AssetRWTX CreatePcTextureAsset(string name, byte r, byte g, byte b)
    {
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
                textureName = name,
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
        return new AssetRWTX(name, rwBytes);
    }

    private static AssetWIRE CreateEmptyLegacyWire(uint assetId = 0x89000001u, string name = "SNAP_LEGACY_WIRE")
    {
        var record = new AssetRecord
        {
            AssetID = assetId,
            AssetKind = new AssetKind(AssetType.Wireframe),
            Flags = AssetFlags.SourceFile,
            AssetName = name,
            Data = new byte[20],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            FileSize = 20
        };
        var asset = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);
        Assert.Equal(ErrorReason.NoError, error.reason);
        return Assert.IsType<AssetWIRE>(asset);
    }

    private static AssetCSN CreateSyntheticCutsceneWithDataAndTimeChunk(
        uint topEntryId,
        byte[] topEntryBytes,
        uint timeEntryId,
        byte[] timeEntryBytes)
    {
        // Build a minimal valid v1 AssetCSN binary (little endian, 1 audio track, 1 top-level CutsceneData, 1 TimeChunk with 1 CutsceneData).
        byte[] data = new byte[0x1800];
        using (var ms = new MemoryStream(data))
        using (var bw = new BinaryWriter(ms))
        {
            // Header (12 uints = 0x30 bytes)
            bw.Write(new byte[] { (byte)'C', (byte)'T', (byte)'S', (byte)'N' });
            bw.Write(0x11223344u); // embeddedAssetID
            bw.Write(1u); // numData
            bw.Write(1u); // numTime
            bw.Write(0u); // maxModel
            bw.Write(0u); // maxBufEven
            bw.Write(0u); // maxBufOdd
            // headerSize: AssetCSN subtracts (numData*16 + numTime*4 + visSize*4 + breakCount*8 + 4)
            // For v1 (1 audio track), remaining headerSize must equal 0x50.
            // So headerSize = 0x50 + 16 + 4 + 4 = 0x68.
            bw.Write(0x68u);
            bw.Write(0u); // visCount
            bw.Write(0u); // visSize
            bw.Write(0u); // breakCount
            bw.Write(0u); // pad

            // 1 AudioTrackV1 (0x20 bytes: 4 + 4 + 16 + 4 + 4 = 32 bytes)
            bw.Write(new byte[0x20]);

            // 1 top-level CutsceneData header (16 bytes): DataType=Model(1), AssetID, chunkSize, fileOffset=0x0800
            bw.Write((uint)CutsceneDataType.Model);
            bw.Write(topEntryId);
            bw.Write(topEntryBytes.Length);
            bw.Write(0x0800u);

            // 1 TimeChunk offset (4 bytes) -> 0x1000
            bw.Write(0x1000u);

            // total file size (4 bytes)
            bw.Write((uint)data.Length);

            // Top-level payload at 0x0800
            ms.Position = 0x0800;
            bw.Write(topEntryBytes);

            // TimeChunk at 0x1000
            ms.Position = 0x1000;
            bw.Write(0.0f); // startTime
            bw.Write(1.0f); // endTime
            bw.Write(1u);   // numData
            bw.Write(0u);   // chunkIndex

            // TimeChunk CutsceneData header (16 bytes): DataType=Sound(5), AssetID, chunkSize, fileOffset=0
            bw.Write((uint)CutsceneDataType.Sound);
            bw.Write(timeEntryId);
            bw.Write(timeEntryBytes.Length);
            bw.Write(0u);
            bw.Write(timeEntryBytes);
        }

        var record = new AssetRecord
        {
            AssetID = 0x11223344u,
            AssetKind = new AssetKind(AssetType.Cutscene),
            Flags = AssetFlags.SourceFile,
            AssetName = "TEST_CSN",
            Data = data,
            Game = GameVersion.BFBB,
            Platform = Platform.Xbox,
            FileSize = data.Length
        };

        IpAsset asset = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);
        Assert.Equal(ErrorReason.NoError, error.reason);
        return Assert.IsType<AssetCSN>(asset);
    }

    private static byte[] CreateValidSingleTriangleClumpBytes()
    {
        var binMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = 3,
            binMeshList =
            [
                new BinMesh
                {
                    indexCount = 3,
                    materialIndex = 0,
                    vertexIndices = [0, 1, 2]
                }
            ]
        };

        var vertices = new[]
        {
            new Vertex3(0f, 0f, 0f),
            new Vertex3(10f, 0f, 0f),
            new Vertex3(0f, 10f, 0f)
        };

        var triangles = new[]
        {
            new RenderWareFile.Triangle(0, 0, 1, 2)
        };

        var material = new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                unusedFlags = 0,
                color = new RenderWareFile.Color(255, 255, 255, 255),
                unusedInt2 = 0,
                isTextured = 0,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture: null,
            materialExtension: new Extension_0003());

        var geometry = new Geometry_000F(
            materialList: new MaterialList_0008([material]),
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
                        sphereCenter = new Vertex3(3f, 3f, 0f),
                        radius = 10f,
                        vertices = vertices,
                        normals = []
                    }
                ]
            },
            geometryExtension: new Extension_0003([binMesh]));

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

        bool previous = ReadFileMethods.treatStuffAsByteArray;
        try
        {
            ReadFileMethods.treatStuffAsByteArray = false;
            return ReadFileMethods.ExportRenderWareFile(new RWSection[] { clump }, new RWVersion(3, 5, 0, 0));
        }
        finally
        {
            ReadFileMethods.treatStuffAsByteArray = previous;
        }
    }

    private sealed class DictionaryArchiveContext : IArchiveContext
    {
        public Dictionary<uint, string> Names { get; } = new();

        public bool AssetExists(uint assetID) => Names.ContainsKey(assetID);
        public string GetAssetName(uint assetID) => Names.TryGetValue(assetID, out var name) ? name : $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IpAsset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IpAsset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => Names.ContainsKey(assetID);
    }

    #endregion

    #region 1. Model Texture Export Snapshot

    [Fact]
    public async Task ModelTextureExport_PreCapturedSnapshot_IsolatesFromLiveTextureAndArchiveMutation()
    {
        var ct = TestContext.Current.CancellationToken;
        var archive = CreateHeadlessArchive();
        var liveTexture = CreatePcTextureAsset("hero_diffuse.RW3", r: 210, g: 120, b: 45);
        archive.AddNewAsset(liveTexture, 0);

        // Capture texture snapshot on the "UI thread" before dispatching background export
        TexturePngExportSnapshot snapshot = TextureConverter.CapturePngExportSnapshot([archive], ["hero_diffuse"]);
        Assert.Equal(1, snapshot.Count);
        Assert.Empty(snapshot.Warnings);

        // Mutate live AssetRWTX pixels and remove the texture from the live Archive after snapshot capture
        Array.Fill(liveTexture.Native.textureNativeStruct.mipMaps[0].data, (byte)0x00);
        liveTexture.assetName = "mutated_texture_name";
        archive.RemoveAsset(liveTexture.assetID);

        TexturePngExportSnapshot receivedSnapshot = null;
        string receivedFolder = null;
        byte[] receivedModelBytes = null;

        IReadOnlyList<string> warnings = await ModelExportAndCollisionCoordinator.ExportModelWithTextureSnapshotAsync(
            Path.Combine("exports", "hero.dff"),
            [0x11, 0x22, 0x33],
            AssetType.Model,
            format: null,
            textureExtension: ".png",
            allowBspToObj: true,
            textureSnapshot: snapshot,
            exportTextureSnapshot: (snap, folder, _, _) =>
            {
                receivedSnapshot = snap;
                receivedFolder = folder;
            },
            cancellationToken: ct,
            writeRawBytesAsync: (_, data, _) =>
            {
                receivedModelBytes = data;
                return Task.CompletedTask;
            });

        Assert.Empty(warnings);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, receivedModelBytes);
        Assert.Equal("exports", receivedFolder);
        Assert.Same(snapshot, receivedSnapshot);
        Assert.Equal("hero_diffuse", receivedSnapshot.Entries[0].Name);
        byte[] capturedPixels = receivedSnapshot.Entries[0].Native.textureNativeStruct.mipMaps[0].data;
        Assert.Equal(45, capturedPixels[0]);  // B
        Assert.Equal(120, capturedPixels[1]); // G
        Assert.Equal(210, capturedPixels[2]); // R
        Assert.Equal(255, capturedPixels[3]); // A
    }

    [Fact]
    public async Task ModelTextureExport_PreCapturedSnapshot_HonorsCancellationAndPropagatesErrors()
    {
        var snapshot = new TexturePngExportSnapshot([], ["Warning A"]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        bool textureExportInvoked = false;
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ModelExportAndCollisionCoordinator.ExportModelWithTextureSnapshotAsync(
                Path.Combine("exports", "hero.dff"),
                [0x01],
                AssetType.Model,
                format: null,
                textureExtension: ".png",
                allowBspToObj: true,
                textureSnapshot: snapshot,
                exportTextureSnapshot: (_, _, _, _) => textureExportInvoked = true,
                cancellationToken: cts.Token,
                writeRawBytesAsync: (_, _, _) => Task.CompletedTask));

        Assert.False(textureExportInvoked);

        await Assert.ThrowsAsync<IOException>(() =>
            ModelExportAndCollisionCoordinator.ExportModelWithTextureSnapshotAsync(
                Path.Combine("exports", "hero.dff"),
                [0x01],
                AssetType.Model,
                format: null,
                textureExtension: ".png",
                allowBspToObj: true,
                textureSnapshot: snapshot,
                exportTextureSnapshot: (_, _, _, _) => throw new IOException("Disk full"),
                cancellationToken: TestContext.Current.CancellationToken,
                writeRawBytesAsync: (_, _, _) => Task.CompletedTask));
    }

    #endregion

    #region 2. Cutscene Extraction Snapshot

    [Fact]
    public void CutsceneExtractionSnapshot_IsolatesFromPostCaptureMutationAndResolvesNamesOnUiThread()
    {
        const uint topId = 0xAA000001u;
        const uint timeId = 0xAA000002u;
        byte[] topBytes = [0x01, 0x02, 0x03, 0x04];
        byte[] timeBytes = [0x0A, 0x0B, 0x0C, 0x0D, 0x0E];

        AssetCSN csn = CreateSyntheticCutsceneWithDataAndTimeChunk(topId, topBytes, timeId, timeBytes);

        var previousContext = AssetServices.ArchiveContext;
        var context = new DictionaryArchiveContext();
        context.Names[topId] = "HERO_MODEL";
        context.Names[timeId] = "DIALOGUE_SFX";

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_csn_snapshot_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            AssetServices.ArchiveContext = context;
            CutsceneExtractionSnapshot snapshot = csn.CaptureExtractionSnapshot(Endianness.Little);

            Assert.Equal(2, snapshot.Entries.Count);

            // Mutate live AssetCSN collections, underlying payload bytes, and ArchiveContext AFTER snapshot capture
            Array.Fill(((CutsceneDataGeneric)csn.CutsceneData[0].Data).Data, (byte)0xFF);
            Array.Fill(((CutsceneDataGeneric)csn.TimeChunks[0].CutsceneData[0].Data).Data, (byte)0xEE);
            csn.CutsceneData = Array.Empty<CutsceneData>();
            csn.TimeChunks = Array.Empty<TimeChunk>();
            context.Names[topId] = "MUTATED_MODEL";
            context.Names[timeId] = "MUTATED_SFX";
            AssetServices.ArchiveContext = null;

            AssetCSN.WriteExtractionSnapshot(snapshot, tempDir, TestContext.Current.CancellationToken);

            string expectedTopFile = Path.Combine(tempDir, "[Model] HERO_MODEL_0");
            string expectedTimeFile = Path.Combine(tempDir, "[Sound] DIALOGUE_SFX_0");
            Assert.True(File.Exists(expectedTopFile));
            Assert.True(File.Exists(expectedTimeFile));
            Assert.Equal(topBytes, File.ReadAllBytes(expectedTopFile));
            Assert.Equal(timeBytes, File.ReadAllBytes(expectedTimeFile));

            // Writing the same snapshot again avoids overwriting by incrementing suffix (_1)
            AssetCSN.WriteExtractionSnapshot(snapshot, tempDir, TestContext.Current.CancellationToken);
            Assert.True(File.Exists(Path.Combine(tempDir, "[Model] HERO_MODEL_1")));
            Assert.True(File.Exists(Path.Combine(tempDir, "[Sound] DIALOGUE_SFX_1")));
        }
        finally
        {
            AssetServices.ArchiveContext = previousContext;
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CutsceneExtractionSnapshot_HonorsCancellationAndValidatesArguments()
    {
        var snapshot = new CutsceneExtractionSnapshot([new CutsceneExtractionEntry("[Model] TEST", [1, 2, 3])]);
        string tempDir = Path.Combine(Path.GetTempPath(), "ip_csn_cancel_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.Throws<OperationCanceledException>((Action)(() =>
                AssetCSN.WriteExtractionSnapshot(snapshot, tempDir, cts.Token)));
            Assert.Empty(Directory.GetFiles(tempDir));

            Assert.Throws<ArgumentNullException>((Action)(() =>
                AssetCSN.WriteExtractionSnapshot(null, tempDir, TestContext.Current.CancellationToken)));
            Assert.Throws<ArgumentException>((Action)(() =>
                AssetCSN.WriteExtractionSnapshot(snapshot, "   ", TestContext.Current.CancellationToken)));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    #endregion

    #region 3. Wireframe OBJ Export Snapshot

    [Fact]
    public void WireframeObjCodec_CaptureExportSnapshot_IsolatesLegacyAssetWireFromMutation()
    {
        var legacyWire = CreateEmptyLegacyWire();
        legacyWire.Points =
        [
            new WireVector(1f, 2f, 3f),
            new WireVector(4f, 5f, 6f)
        ];
        legacyWire.Lines = [new Line(0, 1)];
        var legacyHost = AssetHost.FromLegacy(legacyWire, Platform.GameCube);

        WireframeExportSnapshot snapshot = WireframeObjCodec.CaptureExportSnapshot(legacyHost);
        Assert.NotNull(snapshot);

        // Mutate live legacy AssetWIRE in-place and replace arrays after capture
        legacyWire.Points[0] = new WireVector(99f, 99f, 99f);
        legacyWire.Points = Array.Empty<WireVector>();
        legacyWire.Lines = Array.Empty<Line>();

        string tempPath = Path.Combine(Path.GetTempPath(), $"ip_wire_legacy_snap_{Guid.NewGuid():N}.obj");
        try
        {
            WireframeObjCodec.ExportToFile(snapshot, tempPath, TestContext.Current.CancellationToken);
            ParsedWireframeObj parsed = WireframeObjCodec.ParseFromFile(tempPath);

            Assert.Equal([new NumVector3(1f, 2f, 3f), new NumVector3(4f, 5f, 6f)], parsed.Vertices);
            Assert.Equal([new WireframeEdge(0, 1)], parsed.Edges);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void WireframeObjCodec_CaptureExportSnapshot_IsolatesEvilHopWireframeAssetFromMutation()
    {
        var evilWire = new WireframeAsset { Id = new AssetId(0x89000010u), Name = "SNAP_EVIL_WIRE" };
        evilWire.Vertices.Add(new NumVector3(-2f, 3.5f, 7f));
        evilWire.Vertices.Add(new NumVector3(8f, -1.25f, 0f));
        evilWire.Lines.Add(new WireframeAsset.Line(0, 1));
        var evilHost = AssetHost.FromEvilHop(evilWire, GameVersion.BFBB, Platform.GameCube);

        WireframeExportSnapshot snapshot = WireframeObjCodec.CaptureExportSnapshot(evilHost);
        Assert.NotNull(snapshot);

        // Mutate live EvilHop WireframeAsset after capture
        evilWire.Vertices[0] = new NumVector3(100f, 200f, 300f);
        evilWire.Vertices.Clear();
        evilWire.Lines.Clear();

        string tempPath = Path.Combine(Path.GetTempPath(), $"ip_wire_evil_snap_{Guid.NewGuid():N}.obj");
        try
        {
            WireframeObjCodec.ExportToFile(snapshot, tempPath, TestContext.Current.CancellationToken);
            ParsedWireframeObj parsed = WireframeObjCodec.ParseFromFile(tempPath);

            Assert.Equal([new NumVector3(-2f, 3.5f, 7f), new NumVector3(8f, -1.25f, 0f)], parsed.Vertices);
            Assert.Equal([new WireframeEdge(0, 1)], parsed.Edges);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void WireframeObjCodec_ExportSnapshot_HandlesNullUnsupportedCancellationAndErrors()
    {
        var nonWireHost = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(0x89000020u), Name = "TIMR" }, GameVersion.BFBB, Platform.GameCube);
        Assert.Null(WireframeObjCodec.CaptureExportSnapshot(null));
        Assert.Null(WireframeObjCodec.CaptureExportSnapshot(nonWireHost));

        string tempPath = Path.Combine(Path.GetTempPath(), $"ip_wire_cancel_{Guid.NewGuid():N}.obj");
        try
        {
            // Null snapshot is a safe no-op
            WireframeObjCodec.ExportToFile((WireframeExportSnapshot)null, tempPath, TestContext.Current.CancellationToken);
            Assert.False(File.Exists(tempPath));

            var snapshot = new WireframeExportSnapshot([new NumVector3(1f, 2f, 3f)], []);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>((Action)(() =>
                WireframeObjCodec.ExportToFile(snapshot, tempPath, cts.Token)));
            Assert.False(File.Exists(tempPath));

            Assert.Throws<ArgumentException>((Action)(() =>
                WireframeObjCodec.ExportToFile(snapshot, "   ", TestContext.Current.CancellationToken)));
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    #endregion

    #region 4. JSPInfo Generation Snapshot

    [Fact]
    public void JspInfoGeneration_CopiedJspBytes_IsolatesFromLiveAssetJspMutation()
    {
        byte[] validClumpBytes = CreateValidSingleTriangleClumpBytes();
        var jsp = new AssetJSP("LEVEL_JSP_01", AssetType.JSP, validClumpBytes);
        var jspInfo = new AssetJSP_INFO("LEVEL_JSP_INFO", GameVersion.BFBB, Platform.GameCube)
        {
            JSP_AssetIDs = [jsp.assetID]
        };

        bool prepared = AssetEditorActionCoordinator.TryPrepareJspInfoGeneration(
            () => jspInfo,
            () => GameVersion.BFBB,
            () => Platform.GameCube,
            () => [jsp],
            out JspInfoGenerationInput input,
            out Exception error);

        Assert.True(prepared);
        Assert.Null(error);
        Assert.Single(input.JspData);
        Assert.NotSame(validClumpBytes, input.JspData[0]);

        // Corrupt the live AssetJSP.Data array in-place and replace it after snapshot capture
        Array.Fill(validClumpBytes, (byte)0xFF);
        jsp.Data = Array.Empty<byte>();

        JspInfoBuildResult result = JSPService.BuildJSPInfoData(
            input.Game,
            input.Platform,
            input.JspData,
            TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(0x0014FFFF, result.RenderWareVersion);
        Assert.NotNull(result.Section1);
        Assert.NotNull(result.Section2);
        Assert.Single(result.Section2.jspNodeList);
        Assert.NotNull(result.Section3);
        Assert.Null(result.Section4);
    }

    [Fact]
    public void JspInfoGeneration_ByteArrayOverload_HandlesEmptyCancellationAndCorruptData()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Null(JSPService.BuildJSPInfoData(GameVersion.BFBB, Platform.GameCube, (IEnumerable<byte[]>)null, ct));
        Assert.Null(JSPService.BuildJSPInfoData(GameVersion.BFBB, Platform.GameCube, Array.Empty<byte[]>(), ct));

        byte[] validClumpBytes = CreateValidSingleTriangleClumpBytes();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>((Action)(() =>
            JSPService.BuildJSPInfoData(GameVersion.BFBB, Platform.GameCube, [validClumpBytes], cts.Token)));

        Assert.ThrowsAny<Exception>((Action)(() =>
            JSPService.BuildJSPInfoData(GameVersion.BFBB, Platform.GameCube, [new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }], ct)));
    }

    #endregion

    #region 5. Collision & Model Byte Array Defensive Copies

    [Fact]
    public async Task CollisionAndModelByteCopies_IsolateBackgroundExportAndCollisionBuildFromLiveMutation()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] liveModelBytes = [0x01, 0x02, 0x03, 0x04];
        var modelAsset = new AssetMODL("COLL_MODEL", liveModelBytes);

        // Simulate UI-thread defensive copy performed by InternalCollModelEditor and InternalModelEditor
        byte[] exportCopy = modelAsset.Data?.ToArray();
        byte[] buildCopy = modelAsset.Data?.ToArray();

        // Mutate live asset.Data in-place after snapshot capture
        liveModelBytes[0] = 0xAA;
        liveModelBytes[3] = 0xBB;

        byte[] exportedBytes = null;
        await ModelExportAndCollisionCoordinator.ExportModelAsync(
            Path.Combine("out", "coll.dff"),
            exportCopy,
            AssetType.Model,
            format: null,
            textureExtension: ".png",
            allowBspToObj: false,
            cancellationToken: ct,
            writeRawBytesAsync: (_, bytes, _) =>
            {
                exportedBytes = bytes;
                return Task.CompletedTask;
            });

        Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04 }, exportedBytes);

        byte[] builderObservedBytes = null;
        var buildResult = await ModelExportAndCollisionCoordinator.BuildCollisionTreeAsync(
            buildCopy,
            GameVersion.BFBB,
            isNativeData: false,
            cancellationToken: ct,
            builder: (data, _, _, _) =>
            {
                builderObservedBytes = data.ToArray();
                return (data, new RWVersion(3, 5));
            });

        Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04 }, builderObservedBytes);
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04 }, buildResult.Data);

        // Null defensive copy throws ArgumentNullException cleanly
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            ModelExportAndCollisionCoordinator.BuildCollisionTreeAsync(null, GameVersion.BFBB, false, ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            ModelExportAndCollisionCoordinator.ExportModelAsync(
                Path.Combine("out", "coll.dff"),
                null,
                AssetType.Model,
                format: null,
                textureExtension: ".png",
                allowBspToObj: false,
                cancellationToken: ct));
    }

    #endregion
}
