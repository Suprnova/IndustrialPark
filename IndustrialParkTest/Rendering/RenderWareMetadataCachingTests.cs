using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;
using IndustrialPark.Models.CollisionTree;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

[Collection("Asset reference display")]
public class RenderWareMetadataCachingTests
{
    private readonly ITestOutputHelper _output;

    public RenderWareMetadataCachingTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed class CountingAssetMODL : AssetMODL
    {
        public int ParseCount { get; private set; }

        public CountingAssetMODL(string assetName, byte[] data) : base(assetName, data) { }

        protected override RWSection[] ReadModelSections(bool treatStuffAsByteArray)
        {
            ParseCount++;
            return base.ReadModelSections(treatStuffAsByteArray);
        }
    }

    private sealed class CountingAssetJSP : AssetJSP
    {
        public int ParseCount { get; private set; }

        public CountingAssetJSP(string assetName, byte[] data) : base(assetName, AssetType.JSP, data) { }

        protected override RWSection[] ReadModelSections(bool treatStuffAsByteArray)
        {
            ParseCount++;
            return base.ReadModelSections(treatStuffAsByteArray);
        }
    }

    private sealed class StubVerificationService : IAssetVerificationService
    {
        private readonly HashSet<uint> _existingAssets;
        private readonly HashSet<uint> _referencedAssets;

        public StubVerificationService(IEnumerable<uint> existingAssets, IEnumerable<uint> referencedAssets)
        {
            _existingAssets = new HashSet<uint>(existingAssets);
            _referencedAssets = new HashSet<uint>(referencedAssets);
        }

        public bool AssetExists(uint assetID) => _existingAssets.Contains(assetID);

        public bool HasReferencesTo(uint assetID) => _referencedAssets.Contains(assetID);

        public void VerifyAsset(GenericAssetDataContainer asset, List<string> result) { }

        public void VerifyAsset(object asset, List<string> result) { }

        public void VerifyAssetReference(uint assetID, string propName, bool validReferenceRequired, List<string> result) { }
    }

    private sealed class ChildRefContainer : GenericAssetDataContainer
    {
        public AssetID ChildId { get; set; }
        public int NonRefReads { get; private set; }
        public string IgnoredChildProp
        {
            get
            {
                NonRefReads++;
                return "ignored";
            }
        }

        public override void Serialize(EndianWriter writer) { }
    }

    private sealed class ReflectionGuardContainer : GenericAssetDataContainer
    {
        public int NonRefReads { get; private set; }
        public int IndexerReads { get; private set; }

        public AssetID DirectRef { get; set; }
        public AssetID[] ArrayRefs { get; set; } = Array.Empty<AssetID>();
        public List<AssetID> ListRefs { get; set; } = new();
        public ChildRefContainer NestedContainer { get; set; }
        public ChildRefContainer[] NestedArray { get; set; } = Array.Empty<ChildRefContainer>();

        public string NonRefString
        {
            get
            {
                NonRefReads++;
                return "value";
            }
        }

        public byte[] NonRefBytes
        {
            get
            {
                NonRefReads++;
                return Array.Empty<byte>();
            }
        }

        public int NonRefInt
        {
            get
            {
                NonRefReads++;
                return 42;
            }
        }

        public string[] NonRefStringArray
        {
            get
            {
                NonRefReads++;
                return Array.Empty<string>();
            }
        }

        public AssetID this[int index]
        {
            get
            {
                IndexerReads++;
                return DirectRef;
            }
        }

        public override void Serialize(EndianWriter writer) { }
    }

    private sealed class ExportableTestRenderAdapter : IAssetRenderAdapter
    {
        private readonly uint _modelAssetId;
        private readonly string _exportAssetName;
        private readonly Matrix _exportWorld;

        public ExportableTestRenderAdapter(uint assetId, uint modelAssetId, string exportAssetName, Matrix exportWorld)
        {
            AssetID = assetId;
            _modelAssetId = modelAssetId;
            _exportAssetName = exportAssetName;
            _exportWorld = exportWorld;
        }

        public uint AssetID { get; }
        public object TargetAsset => this;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public Matrix World => _exportWorld;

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
            modelId = _modelAssetId;
            assetName = _exportAssetName;
            world = _exportWorld;
            return true;
        }
    }

    private sealed class StaticModlAdapter : IModelResourceAdapter
    {
        private readonly AssetMODL _modl;

        public StaticModlAdapter(AssetMODL modl)
        {
            _modl = modl;
            AssetID = modl.assetID;
        }

        public uint AssetID { get; }
        public object TargetAsset => _modl;
        public string FileNameWithoutExtension => Path.GetFileNameWithoutExtension(_modl.assetName);
        public Matrix TransformMatrix => Matrix.Identity;

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => _modl;
    }

    private static GenericSection CreateGenericSection(RenderWareFile.Section section, byte[] payload)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            bw.Write(payload.Length);
            bw.Write((int)new RWVersion(3, 5, 0, 0));
            bw.Write(payload);
        }
        ms.Position = 0;
        using var br = new BinaryReader(ms);
        return new GenericSection(br, section);
    }

    private static byte[] CreateSyntheticClumpBytes(
        int vertexCount,
        int triangleCount,
        string[] textureNames,
        bool includeCollisionPlg = false,
        bool isCollisionModel = false,
        AtomicFlags[] atomicFlags = null)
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

        var vertices = new Vertex3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
            vertices[i] = new Vertex3(i * 0.1f, (i % 64) * 0.2f, (i / 64) * 0.3f);

        int materialCount = Math.Max(1, materials.Length);
        var triangles = new RenderWareFile.Triangle[triangleCount];
        for (int i = 0; i < triangleCount; i++)
        {
            ushort v0 = (ushort)(i % vertexCount);
            ushort v1 = (ushort)((i + 1) % vertexCount);
            ushort v2 = (ushort)((i + 2) % vertexCount);
            triangles[i] = new RenderWareFile.Triangle((ushort)(i % materialCount), v0, v1, v2);
        }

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
                        sphereCenter = new Vertex3(0f, 0f, 0f),
                        radius = 10f,
                        vertices = vertices,
                        normals = []
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        if (includeCollisionPlg)
            geometry.geometryExtension.Add(new Collis_31().RpCollisionGeometryBuildData(geometry));

        AtomicFlags[] flags = atomicFlags ?? [AtomicFlags.CollisionTestAndRender];
        var atomics = flags
            .Select(f => new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, 0, f),
                atomicExtension = new Extension_0003()
            })
            .ToArray();

        var clumpExtensions = new List<RWSection>();
        if (isCollisionModel)
            clumpExtensions.Add(CreateGenericSection(RenderWareFile.Section.String, Encoding.ASCII.GetBytes("COLL\0\0\0\0")));

        var clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame()], [new Extension_0003()]),
            geometryList: new GeometryList_001A([geometry]),
            atomicList: atomics,
            clumpExtension: new Extension_0003(clumpExtensions.ToArray()));

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    [Fact]
    public void AssetRenderWareModel_MetadataReads_ParseOnce_ReturnDefensiveCopies_AndInvalidateOnDataChange()
    {
        byte[] data1 = CreateSyntheticClumpBytes(
            vertexCount: 16,
            triangleCount: 12,
            textureNames: ["tex_b", "tex_a", "tex_b", "tex_c"],
            includeCollisionPlg: true,
            isCollisionModel: true,
            atomicFlags: [AtomicFlags.Render, AtomicFlags.None]);

        var model = new CountingAssetMODL("cached_meta.dff", data1);

        string[] textures1 = model.Textures;
        string[] textures2 = model.Textures;
        Assert.Equal(["tex_b", "tex_a", "tex_c"], textures1);
        Assert.Equal(textures1, textures2);
        Assert.NotSame(textures1, textures2);

        // Mutating returned array must not corrupt cache
        textures1[0] = "corrupted";
        Assert.Equal("tex_b", model.Textures[0]);

        Assert.True(model.HasCollisionPLG);
        Assert.True(model.IsCollisionModel);
        Assert.Equal([AtomicFlags.Render, AtomicFlags.None], model.AtomicFlags);

        uint texARw3 = BKDRHash.Calculate("tex_a.RW3");
        uint texCRaw = BKDRHash.Calculate("tex_c");
        Assert.True(model.HasReference(texARw3));
        Assert.True(model.HasReference(texCRaw));
        Assert.False(model.HasReference(0xDEADBEEFu));

        List<uint> hierarchy = model.GetHierarchy();
        Assert.Equal(
            [
                BKDRHash.Calculate("tex_b.RW3"),
                BKDRHash.Calculate("tex_a.RW3"),
                BKDRHash.Calculate("tex_c.RW3"),
                BKDRHash.Calculate("tex_b"),
                BKDRHash.Calculate("tex_a"),
                BKDRHash.Calculate("tex_c")
            ],
            hierarchy);

        var verifyResults = new List<string>();
        var verificationService = new StubVerificationService(
            existingAssets: [new AssetID("tex_b.RW3"), new AssetID("tex_a")],
            referencedAssets: [model.assetID]);
        model.Verify(verificationService, verifyResults);
        Assert.Single(verifyResults);
        Assert.Contains("tex_c", verifyResults[0], StringComparison.Ordinal);

        // All metadata queries above must have parsed the payload exactly once
        Assert.Equal(1, model.ParseCount);

        // Replacing Data invalidates the cache and triggers one fresh parse
        byte[] data2 = CreateSyntheticClumpBytes(
            vertexCount: 8,
            triangleCount: 4,
            textureNames: ["tex_new"],
            includeCollisionPlg: false,
            isCollisionModel: false,
            atomicFlags: [AtomicFlags.CollisionTest]);

        model.Data = data2;
        Assert.Equal(["tex_new"], model.Textures);
        Assert.False(model.HasCollisionPLG);
        Assert.False(model.IsCollisionModel);
        Assert.Equal([AtomicFlags.CollisionTest], model.AtomicFlags);
        Assert.True(model.HasReference(BKDRHash.Calculate("tex_new.RW3")));
        Assert.False(model.HasReference(texARw3));
        Assert.Equal(2, model.ParseCount);
    }

    [Fact]
    public void AssetRenderWareModel_SetupAtomicFlagsForRender_SeedsFullMetadataCache()
    {
        byte[] data = CreateSyntheticClumpBytes(
            vertexCount: 12,
            triangleCount: 6,
            textureNames: ["seeded_tex_1", "seeded_tex_2"],
            includeCollisionPlg: true,
            isCollisionModel: false,
            atomicFlags: [AtomicFlags.Render, AtomicFlags.None]);

        var model = new CountingAssetMODL("seeded_model.dff", data);
        RWSection[] sections = model.ModelAsRWSections;
        Assert.Equal(1, model.ParseCount);

        model.SetupAtomicFlagsForRender(sections, model.Data, meshCount: 2);

        Assert.Equal(["seeded_tex_1", "seeded_tex_2"], model.Textures);
        Assert.True(model.HasCollisionPLG);
        Assert.False(model.IsCollisionModel);
        Assert.True(model.HasReference(BKDRHash.Calculate("seeded_tex_2.RW3")));
        Assert.False(model.HasReference(0xDEADBEEFu));
        Assert.Equal(4, model.GetHierarchy().Count);
        Assert.Equal([AtomicFlags.Render, AtomicFlags.None], model.AtomicFlags);
        Assert.Equal(1, model.ParseCount);
    }

    [Fact]
    public void AssetRenderWareModel_NullAndMalformedPayloads_DoNotThrowOrReparse()
    {
        var nullModel = new CountingAssetMODL("null_model.dff", null);
        Assert.Empty(nullModel.Textures);
        Assert.False(nullModel.HasCollisionPLG);
        Assert.False(nullModel.IsCollisionModel);
        Assert.False(nullModel.HasReference(0x12345678u));
        Assert.Empty(nullModel.GetHierarchy());
        Assert.Empty(nullModel.AtomicFlags);

        var nullVerify = new List<string>();
        nullModel.Verify(new StubVerificationService([], [nullModel.assetID]), nullVerify);
        Assert.Contains("Library failed to read model asset.", nullVerify);
        Assert.Equal(0, nullModel.ParseCount);

        var malformedModel = new CountingAssetMODL("bad_model.dff", [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02]);
        Assert.Empty(malformedModel.Textures);
        Assert.False(malformedModel.HasCollisionPLG);
        Assert.False(malformedModel.IsCollisionModel);
        Assert.False(malformedModel.HasReference(0x12345678u));
        Assert.Empty(malformedModel.GetHierarchy());
        Assert.Empty(malformedModel.AtomicFlags);

        var badVerify = new List<string>();
        malformedModel.Verify(new StubVerificationService([], [malformedModel.assetID]), badVerify);
        Assert.Contains("Library failed to read model asset.", badVerify);
        Assert.Equal(1, malformedModel.ParseCount);
    }

    [Fact]
    public void GenericAssetDataContainer_HasReferenceAndGetHierarchy_SkipNonReferencePropertiesAndIndexers()
    {
        var child1 = new ChildRefContainer { ChildId = 0x10000001u };
        var child2 = new ChildRefContainer { ChildId = 0x10000002u };
        var container = new ReflectionGuardContainer
        {
            DirectRef = 0x20000001u,
            ArrayRefs = [0x20000002u],
            ListRefs = [0x20000003u],
            NestedContainer = child1,
            NestedArray = [child2, null]
        };

        // Miss must not invoke any non-reference property getters or indexers
        Assert.False(container.HasReference(0xDEADBEEFu));
        Assert.Equal(0, container.NonRefReads);
        Assert.Equal(0, container.IndexerReads);
        Assert.Equal(0, child1.NonRefReads);
        Assert.Equal(0, child2.NonRefReads);

        // Hits across all supported reference shapes still succeed
        Assert.True(container.HasReference(0x20000001u));
        Assert.True(container.HasReference(0x20000002u));
        Assert.True(container.HasReference(0x20000003u));
        Assert.True(container.HasReference(0x10000001u));
        Assert.True(container.HasReference(0x10000002u));
        Assert.Equal(0, container.NonRefReads);
        Assert.Equal(0, container.IndexerReads);

        // GetHierarchy must collect all references without reading non-reference properties
        List<uint> hierarchy = container.GetHierarchy();
        Assert.Contains(0x20000001u, hierarchy);
        Assert.Contains(0x20000002u, hierarchy);
        Assert.Contains(0x20000003u, hierarchy);
        Assert.Contains(0x10000001u, hierarchy);
        Assert.Contains(0x10000002u, hierarchy);
        Assert.Equal(0, container.NonRefReads);
        Assert.Equal(0, container.IndexerReads);
        Assert.Equal(0, child1.NonRefReads);
        Assert.Equal(0, child2.NonRefReads);
    }

    [Fact]
    public void SceneExportService_CaptureSceneExportSnapshot_ParsesEachJspAndUniqueModlOnce()
    {
        var assetRenderer = new AssetRenderer();

        byte[] jspBytes = CreateSyntheticClumpBytes(12, 6, ["jsp_tex_1", "jsp_tex_2"]);
        var jsp = new CountingAssetJSP("export_jsp", jspBytes);
        assetRenderer.AddRenderAdapter(new JspRenderAdapter(jsp));

        byte[] modlBytes = CreateSyntheticClumpBytes(12, 6, ["modl_tex_1", "modl_tex_2"]);
        var modl = new CountingAssetMODL("export_modl.dff", modlBytes);
        assetRenderer.AddModelAdapter(new StaticModlAdapter(modl));

        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x5001, modl.assetID, "inst_1", Matrix.Translation(1f, 0f, 0f)));
        assetRenderer.AddRenderAdapter(new ExportableTestRenderAdapter(0x5002, modl.assetID, "inst_2", Matrix.Translation(2f, 0f, 0f)));

        SceneExportSnapshot snapshot = assetRenderer.CaptureSceneExportSnapshot();

        Assert.Equal(3, snapshot.Items.Count);
        Assert.Equal(1, jsp.ParseCount);
        Assert.Equal(1, modl.ParseCount);
        Assert.Equal(["jsp_tex_1", "jsp_tex_2"], snapshot.Items[0].TextureNames);
        Assert.Equal(["modl_tex_1", "modl_tex_2"], snapshot.Items[1].TextureNames);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Microbenchmark_SyntheticLargeModl_100Calls_Textures_HasReference_GetHierarchy()
    {
        string[] textureNames = Enumerable.Range(0, 16).Select(i => $"bench_tex_{i:D2}").ToArray();
        byte[] data = CreateSyntheticClumpBytes(
            vertexCount: 5_000,
            triangleCount: 8_000,
            textureNames: textureNames);

        var model = new CountingAssetMODL("bench_5k_8k_16mat.dff", data);

        // Warmup JIT
        _ = model.Textures;
        _ = model.HasReference(0xDEADBEEFu);
        _ = model.GetHierarchy();

        // Fresh instance to measure cold + 99 subsequent reads (100 total) per API
        var texModel = new CountingAssetMODL("bench_tex.dff", data);
        long allocBeforeTex = GC.GetAllocatedBytesForCurrentThread();
        var swTex = Stopwatch.StartNew();
        for (int i = 0; i < 100; i++)
        {
            string[] t = texModel.Textures;
            Assert.Equal(16, t.Length);
        }
        swTex.Stop();
        long allocTex = GC.GetAllocatedBytesForCurrentThread() - allocBeforeTex;

        var refModel = new CountingAssetMODL("bench_ref.dff", data);
        long allocBeforeRef = GC.GetAllocatedBytesForCurrentThread();
        var swRef = Stopwatch.StartNew();
        for (int i = 0; i < 100; i++)
        {
            Assert.False(refModel.HasReference(0xDEADBEEFu));
        }
        swRef.Stop();
        long allocRef = GC.GetAllocatedBytesForCurrentThread() - allocBeforeRef;

        var hierModel = new CountingAssetMODL("bench_hier.dff", data);
        long allocBeforeHier = GC.GetAllocatedBytesForCurrentThread();
        var swHier = Stopwatch.StartNew();
        for (int i = 0; i < 100; i++)
        {
            List<uint> h = hierModel.GetHierarchy();
            Assert.Equal(32, h.Count);
        }
        swHier.Stop();
        long allocHier = GC.GetAllocatedBytesForCurrentThread() - allocBeforeHier;

        _output.WriteLine(
            $"Textures x100: {swTex.Elapsed.TotalMilliseconds:F2} ms, {allocTex:N0} B, parses={texModel.ParseCount}");
        _output.WriteLine(
            $"HasReference(miss) x100: {swRef.Elapsed.TotalMilliseconds:F2} ms, {allocRef:N0} B, parses={refModel.ParseCount}");
        _output.WriteLine(
            $"GetHierarchy x100: {swHier.Elapsed.TotalMilliseconds:F2} ms, {allocHier:N0} B, parses={hierModel.ParseCount}");

        Assert.Equal(1, texModel.ParseCount);
        Assert.Equal(1, refModel.ParseCount);
        Assert.Equal(1, hierModel.ParseCount);
    }
}
