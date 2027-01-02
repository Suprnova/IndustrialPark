using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.ArchiveEditors;

[Collection("Asset reference display")]
public class DeferredExportPayloadCloningTests
{
    private static readonly RWVersion Rw3500 = new(3, 5, 0, 0);

    private sealed class ExportableTestRenderAdapter(uint assetId, uint modelAssetId, string exportAssetName, Matrix exportWorld)
        : IAssetRenderAdapter
    {
        public uint AssetID { get; } = assetId;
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

    private sealed class StaticModlAdapter(AssetMODL modl) : IModelResourceAdapter
    {
        public uint AssetID { get; } = modl.assetID;
        public object TargetAsset => modl;
        public string FileNameWithoutExtension => Path.GetFileNameWithoutExtension(modl.assetName);
        public Matrix TransformMatrix => Matrix.Identity;

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => modl;
    }

    private sealed class CountingAssetMODL(string assetName, byte[] data) : AssetMODL(assetName, data)
    {
        public int ParseCount { get; private set; }

        protected override RWSection[] ReadModelSections(bool treatStuffAsByteArray)
        {
            ParseCount++;
            return base.ReadModelSections(treatStuffAsByteArray);
        }
    }

    private sealed class CountingAssetJSP(string assetName, byte[] data) : AssetJSP(assetName, AssetType.JSP, data)
    {
        public int ParseCount { get; private set; }

        protected override RWSection[] ReadModelSections(bool treatStuffAsByteArray)
        {
            ParseCount++;
            return base.ReadModelSections(treatStuffAsByteArray);
        }
    }

    private static Archive CreateHeadlessArchive()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "BENCH",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetRWTX CreateMultiMipTextureAsset(string assetName, int width, int height, byte seed)
    {
        int mipCount = 1 + (int)Math.Log(Math.Max(width, height), 2);
        var mipMaps = new MipMapEntry[mipCount];
        for (int i = 0; i < mipCount; i++)
        {
            int w = Math.Max(1, width >> i);
            int h = Math.Max(1, height >> i);
            int size = w * h * 4;
            var data = new byte[size];
            for (int b = 0; b < data.Length; b++)
                data[b] = (byte)((seed + i * 17 + b * 5) & 0xFF);
            mipMaps[i] = new MipMapEntry(size, data);
        }

        var native = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                filterMode = TextureFilterMode.FILTERLINEARMIPLINEAR,
                addressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
                addressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
                textureName = Path.GetFileNameWithoutExtension(assetName),
                alphaName = "",
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888 | TextureRasterFormat.RASTER_MIPMAP,
                hasAlpha = true,
                width = (short)width,
                height = (short)height,
                bitDepth = 32,
                mipMapCount = (byte)mipCount,
                type = 4,
                compression = 0,
                mipMaps = mipMaps
            },
            textureNativeExtension = new Extension_0003()
        };

        byte[] txdBytes = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(native), Rw3500);
        return new AssetRWTX(assetName, txdBytes);
    }

    private static byte[] CreateSyntheticClumpBytes(int vertexCount, string textureName)
    {
        var vertices = new Vertex3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
            vertices[i] = new Vertex3(i, i * 0.5f, -i * 0.25f);

        int triCount = Math.Max(1, vertexCount / 3);
        var triangles = new RenderWareFile.Triangle[triCount];
        for (int i = 0; i < triCount; i++)
            triangles[i] = new RenderWareFile.Triangle(0, (ushort)((i * 3) % vertexCount), (ushort)((i * 3 + 1) % vertexCount), (ushort)((i * 3 + 2) % vertexCount));

        var material = new Material_0007(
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
                diffuseTextureName = new String_0002(textureName),
                alphaTextureName = new String_0002(""),
                textureExtension = new Extension_0003()
            },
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
                        sphereCenter = new Vertex3(0f, 0f, 0f),
                        radius = 10f,
                        vertices = vertices,
                        normals = []
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        var clump = new Clump_0010(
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

        return RenderWareModelSectionUtility.ExportSections([clump], Rw3500, treatStuffAsByteArray: false);
    }

    [Fact]
    public void AllFiveExportWorkflows_UiThreadReferenceCapture_CapturesCountsWithoutModelParsing()
    {
        const int textureCount = 16;
        const int modelCount = 8;
        const int jspCount = 4;

        using Archive archive = CreateHeadlessArchive();
        var renderer = new AssetRenderer();

        (List<AssetRWTX> textureAssets, List<CountingAssetMODL> countingModls, List<CountingAssetJSP> countingJsps, _, _) =
            PopulateUiCaptureFixture(archive, renderer, textureCount, modelCount, jspCount);
        List<AssetHost> hosts = archive.Hosts.ToList();

        TextureArchiveReferenceSnapshot archiveRefs = TextureConverter.CaptureArchiveTextureReferences([archive]);
        TexturePngReferenceSnapshot pngRefs = TextureConverter.CapturePngReferenceSnapshot(textureAssets);
        TextureTxdReferenceSnapshot txdRefs = TextureConverter.CaptureTxdReferenceSnapshot(textureAssets);
        List<ArchiveRawAssetExportCoordinator.RawAssetExportReferenceItem> rawRefs =
            ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences(hosts);
        SceneExportReferenceSnapshot sceneRefs = renderer.CaptureSceneExportReferenceSnapshot();

        Assert.Equal(textureCount, archiveRefs.Count);
        Assert.Equal(textureCount, pngRefs.Count);
        Assert.Equal(textureCount, txdRefs.Count);
        Assert.Equal(hosts.Count, rawRefs.Count);
        Assert.Equal(jspCount + modelCount, sceneRefs.Items.Count);

        // Zero RenderWare model section parsing occurred on the UI thread
        Assert.All(countingJsps, jsp => Assert.Equal(0, jsp.ParseCount));
        Assert.All(countingModls, modl => Assert.Equal(0, modl.ParseCount));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void AllFiveExportWorkflows_UiThreadReferenceCapture_AvoidsPayloadCloningAllocations()
    {
        const int textureCount = 16;
        const int modelCount = 8;
        const int jspCount = 4;

        using Archive archive = CreateHeadlessArchive();
        var renderer = new AssetRenderer();

        (List<AssetRWTX> textureAssets, List<CountingAssetMODL> countingModls, List<CountingAssetJSP> countingJsps, long totalTexturePayloadBytes, long totalScenePayloadBytes) =
            PopulateUiCaptureFixture(archive, renderer, textureCount, modelCount, jspCount);
        List<AssetHost> hosts = archive.Hosts.ToList();

        // Warmup JIT and metadata caches for reference capture paths
        _ = TextureConverter.CaptureArchiveTextureReferences([archive]);
        _ = TextureConverter.CapturePngReferenceSnapshot(textureAssets);
        _ = TextureConverter.CaptureTxdReferenceSnapshot(textureAssets);
        _ = ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences(hosts);
        _ = renderer.CaptureSceneExportReferenceSnapshot();

        // 1. MainForm scene texture export UI capture
        long before1 = GC.GetAllocatedBytesForCurrentThread();
        TextureArchiveReferenceSnapshot archiveRefs = TextureConverter.CaptureArchiveTextureReferences([archive]);
        long alloc1 = GC.GetAllocatedBytesForCurrentThread() - before1;

        // 2. Archive PNG batch export UI capture
        long before2 = GC.GetAllocatedBytesForCurrentThread();
        TexturePngReferenceSnapshot pngRefs = TextureConverter.CapturePngReferenceSnapshot(textureAssets);
        long alloc2 = GC.GetAllocatedBytesForCurrentThread() - before2;

        // 3. Archive TXD export UI capture
        long before3 = GC.GetAllocatedBytesForCurrentThread();
        TextureTxdReferenceSnapshot txdRefs = TextureConverter.CaptureTxdReferenceSnapshot(textureAssets);
        long alloc3 = GC.GetAllocatedBytesForCurrentThread() - before3;

        // 4. Archive bulk raw export UI capture
        long before4 = GC.GetAllocatedBytesForCurrentThread();
        List<ArchiveRawAssetExportCoordinator.RawAssetExportReferenceItem> rawRefs =
            ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences(hosts);
        long alloc4 = GC.GetAllocatedBytesForCurrentThread() - before4;

        // 5. MainForm scene export UI capture
        long before5 = GC.GetAllocatedBytesForCurrentThread();
        SceneExportReferenceSnapshot sceneRefs = renderer.CaptureSceneExportReferenceSnapshot();
        long alloc5 = GC.GetAllocatedBytesForCurrentThread() - before5;

        Assert.Equal(textureCount, archiveRefs.Count);
        Assert.Equal(textureCount, pngRefs.Count);
        Assert.Equal(textureCount, txdRefs.Count);
        Assert.Equal(hosts.Count, rawRefs.Count);
        Assert.Equal(jspCount + modelCount, sceneRefs.Items.Count);
        Assert.All(countingJsps, jsp => Assert.Equal(0, jsp.ParseCount));
        Assert.All(countingModls, modl => Assert.Equal(0, modl.ParseCount));

        // UI-thread allocations must be orders of magnitude smaller than the payloads (>1 MiB textures, >300 KiB models)
        const long maxUiCaptureBytes = 64 * 1024;
        Assert.True(totalTexturePayloadBytes > 1024 * 1024);
        Assert.True(totalScenePayloadBytes > 256 * 1024);
        Assert.True(alloc1 < maxUiCaptureBytes, $"Scene texture ref capture allocated {alloc1:N0} B.");
        Assert.True(alloc2 < maxUiCaptureBytes, $"PNG ref capture allocated {alloc2:N0} B.");
        Assert.True(alloc3 < maxUiCaptureBytes, $"TXD ref capture allocated {alloc3:N0} B.");
        Assert.True(alloc4 < maxUiCaptureBytes, $"Bulk raw ref capture allocated {alloc4:N0} B.");
        Assert.True(alloc5 < maxUiCaptureBytes, $"Scene ref capture allocated {alloc5:N0} B.");
    }

    private static (List<AssetRWTX> TextureAssets, List<CountingAssetMODL> CountingModls, List<CountingAssetJSP> CountingJsps, long TotalTexturePayloadBytes, long TotalScenePayloadBytes)
        PopulateUiCaptureFixture(Archive archive, AssetRenderer renderer, int textureCount, int modelCount, int jspCount)
    {
        var textureAssets = new List<AssetRWTX>(textureCount);
        var textureNames = new string[textureCount];
        long totalTexturePayloadBytes = 0;

        for (int i = 0; i < textureCount; i++)
        {
            string baseName = $"ui_tex_{i:D3}";
            textureNames[i] = baseName;
            AssetRWTX rwtx = CreateMultiMipTextureAsset(baseName + ".RW3", width: 128, height: 128, seed: (byte)(i + 1));
            totalTexturePayloadBytes += rwtx.Native.textureNativeStruct.mipMaps.Sum(m => (long)m.data.Length);
            textureAssets.Add(rwtx);
            archive.AddNewAsset(rwtx, 0);
        }

        byte[] clumpBytes = CreateSyntheticClumpBytes(vertexCount: 1_500, textureName: textureNames[0]);
        var countingModls = new List<CountingAssetMODL>(modelCount);
        var countingJsps = new List<CountingAssetJSP>(jspCount);
        long totalScenePayloadBytes = 0;

        for (int i = 0; i < jspCount; i++)
        {
            var jsp = new CountingAssetJSP($"ui_jsp_{i:D2}", clumpBytes.ToArray());
            totalScenePayloadBytes += jsp.Data.Length;
            countingJsps.Add(jsp);
            renderer.AddRenderAdapter(new JspRenderAdapter(jsp));
        }

        for (int i = 0; i < modelCount; i++)
        {
            var modl = new CountingAssetMODL($"ui_modl_{i:D2}.dff", clumpBytes.ToArray());
            totalScenePayloadBytes += modl.Data.Length;
            countingModls.Add(modl);
            renderer.AddModelAdapter(new StaticModlAdapter(modl));
            renderer.AddRenderAdapter(new ExportableTestRenderAdapter(
                assetId: 0x70000000u + (uint)i,
                modelAssetId: modl.assetID,
                exportAssetName: $"placed_ui_{i:D2}",
                exportWorld: Matrix.Translation(i, 0f, 0f)));
        }

        return (textureAssets, countingModls, countingJsps, totalTexturePayloadBytes, totalScenePayloadBytes);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Microbenchmark_500AssetArchive_UiThreadCapture_BeforeVsAfter()
    {
        const int rwtxCount = 200;
        const int modlCount = 100;
        const int jspCount = 10;
        const int mixedCount = 190;

        using Archive archive = CreateHeadlessArchive();
        var renderer = new AssetRenderer();

        var rwtxAssets = new List<AssetRWTX>(rwtxCount);
        var textureNames = new string[rwtxCount];
        for (int i = 0; i < rwtxCount; i++)
        {
            string baseName = $"bench_tex_{i:D3}";
            textureNames[i] = baseName;
            AssetRWTX rwtx = CreateMultiMipTextureAsset(baseName + ".RW3", width: 256, height: 256, seed: (byte)i);
            rwtxAssets.Add(rwtx);
            archive.AddNewAsset(rwtx, 0);
        }

        byte[] modlBytes = CreateSyntheticClumpBytes(vertexCount: 1_200, textureName: textureNames[0]);
        byte[] jspBytes = CreateSyntheticClumpBytes(vertexCount: 4_000, textureName: textureNames[1]);

        for (int i = 0; i < jspCount; i++)
        {
            var jsp = new AssetJSP($"bench_jsp_{i:D2}", AssetType.JSP, jspBytes.ToArray());
            archive.AddNewAsset(jsp, 0);
            renderer.AddRenderAdapter(new JspRenderAdapter(jsp));
        }

        for (int i = 0; i < modlCount; i++)
        {
            var modl = new AssetMODL($"bench_modl_{i:D3}.dff", modlBytes.ToArray());
            archive.AddNewAsset(modl, 0);
            renderer.AddModelAdapter(new StaticModlAdapter(modl));
            renderer.AddRenderAdapter(new ExportableTestRenderAdapter(
                assetId: 0x80000000u + (uint)i,
                modelAssetId: modl.assetID,
                exportAssetName: $"bench_inst_{i:D3}",
                exportWorld: Matrix.Translation(i, 0f, 0f)));
        }

        var mixedRecords = new List<AssetRecord>(mixedCount);
        for (int i = 0; i < mixedCount; i++)
        {
            mixedRecords.Add(new AssetRecord(
                $"bench_mrkr_{i:D3}",
                new AssetKind(AssetType.Marker),
                AssetFlags.None,
                new byte[256],
                archive.Game,
                archive.Platform));
        }
        archive.ImportAssetHosts(mixedRecords, 0, overwrite: true);

        List<AssetHost> allHosts = archive.Hosts.ToList();
        Archive[] archivesSnapshot = [archive];
        Assert.Equal(500, allHosts.Count);

        static (double ElapsedMs, long AllocatedBytes, int Gen2Count) Measure(Action action, int warmup, int iterations)
        {
            for (int i = 0; i < warmup; i++)
                action();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            int gen2Before = GC.CollectionCount(2);
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++)
                action();
            sw.Stop();
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();
            int gen2After = GC.CollectionCount(2);

            return (sw.Elapsed.TotalMilliseconds / iterations, (allocAfter - allocBefore) / iterations, gen2After - gen2Before);
        }

        var bSceneTex = Measure(() => _ = TextureConverter.CapturePngExportSnapshot(archivesSnapshot, textureNames), warmup: 2, iterations: 5);
        var aSceneTex = Measure(() => _ = TextureConverter.CaptureArchiveTextureReferences(archivesSnapshot), warmup: 35, iterations: 200);

        var bPng = Measure(() => _ = TextureConverter.CapturePngExportSnapshot(archive.Assets.OfType<AssetRWTX>()), warmup: 2, iterations: 5);
        var aPng = Measure(() => _ = TextureConverter.CapturePngReferenceSnapshot(archive.Assets.OfType<AssetRWTX>()), warmup: 35, iterations: 200);

        var bTxd = Measure(() => _ = TextureConverter.CaptureTxdExportSnapshot(archive.Assets.OfType<AssetRWTX>()), warmup: 2, iterations: 5);
        var aTxd = Measure(() => _ = TextureConverter.CaptureTxdReferenceSnapshot(archive.Assets.OfType<AssetRWTX>()), warmup: 35, iterations: 200);

        var bRaw = Measure(() => _ = allHosts.Select(h => (h.AssetName, h.ToAssetRecord(archive.Game, archive.Platform).Data)).ToList(), warmup: 2, iterations: 5);
        var aRaw = Measure(() => _ = ArchiveRawAssetExportCoordinator.CaptureRawAssetExportReferences(allHosts), warmup: 35, iterations: 200);

        var bScene = Measure(() => _ = renderer.CaptureSceneExportSnapshot(), warmup: 2, iterations: 5);
        var aScene = Measure(() => _ = renderer.CaptureSceneExportReferenceSnapshot(), warmup: 35, iterations: 200);

        Console.WriteLine($"SceneTexture: before={bSceneTex.ElapsedMs:F3} ms / {bSceneTex.AllocatedBytes / (1024.0 * 1024.0):F2} MB (Gen2={bSceneTex.Gen2Count}) | after={aSceneTex.ElapsedMs:F4} ms / {aSceneTex.AllocatedBytes / (1024.0 * 1024.0):F4} MB (Gen2={aSceneTex.Gen2Count})");
        Console.WriteLine($"ArchivePng:   before={bPng.ElapsedMs:F3} ms / {bPng.AllocatedBytes / (1024.0 * 1024.0):F2} MB (Gen2={bPng.Gen2Count}) | after={aPng.ElapsedMs:F4} ms / {aPng.AllocatedBytes / (1024.0 * 1024.0):F4} MB (Gen2={aPng.Gen2Count})");
        Console.WriteLine($"ArchiveTxd:   before={bTxd.ElapsedMs:F3} ms / {bTxd.AllocatedBytes / (1024.0 * 1024.0):F2} MB (Gen2={bTxd.Gen2Count}) | after={aTxd.ElapsedMs:F4} ms / {aTxd.AllocatedBytes / (1024.0 * 1024.0):F4} MB (Gen2={aTxd.Gen2Count})");
        Console.WriteLine($"BulkRaw:      before={bRaw.ElapsedMs:F3} ms / {bRaw.AllocatedBytes / (1024.0 * 1024.0):F2} MB (Gen2={bRaw.Gen2Count}) | after={aRaw.ElapsedMs:F4} ms / {aRaw.AllocatedBytes / (1024.0 * 1024.0):F4} MB (Gen2={aRaw.Gen2Count})");
        Console.WriteLine($"SceneExport:  before={bScene.ElapsedMs:F3} ms / {bScene.AllocatedBytes / (1024.0 * 1024.0):F2} MB (Gen2={bScene.Gen2Count}) | after={aScene.ElapsedMs:F4} ms / {aScene.AllocatedBytes / (1024.0 * 1024.0):F4} MB (Gen2={aScene.Gen2Count})");

        Assert.True(aSceneTex.AllocatedBytes < bSceneTex.AllocatedBytes / 1000);
        Assert.True(aPng.AllocatedBytes < bPng.AllocatedBytes / 1000);
        Assert.True(aTxd.AllocatedBytes < bTxd.AllocatedBytes / 1000);
        Assert.True(aRaw.AllocatedBytes < bRaw.AllocatedBytes / 1000);
        Assert.True(aScene.AllocatedBytes < bScene.AllocatedBytes / 50);
    }
}
