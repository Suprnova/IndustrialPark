using IndustrialPark;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class RenderWareMeshAssemblerHardeningTests
{
    private static readonly PropertyInfo SectionIdentifierProperty =
        typeof(RWSection).GetProperty(nameof(RWSection.sectionIdentifier))!;

    private static SharpDevice CreateStubDevice() =>
        (SharpDevice)RuntimeHelpers.GetUninitializedObject(typeof(SharpDevice));

    private static Material_0007 CreateMaterial() =>
        new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>()));

    [Fact]
    public void BuildGeometryVertices_NullOrMalformedInputs_ReturnsEmptyWithoutThrowing()
    {
        var vertexListG = new List<Vector3>();

        Assert.Empty(RenderWareVertexBuilder.BuildGeometryVertices(null, Matrix.Identity, vertexListG));
        Assert.Empty(RenderWareGeometryMeshAssembler.BuildGeometryVertices(null, Matrix.Identity, null));

        var nullMorphTargets = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        nullMorphTargets.morphTargets = null;
        Assert.Empty(RenderWareVertexBuilder.BuildGeometryVertices(nullMorphTargets, Matrix.Identity, vertexListG));

        var emptyMorphTargets = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        emptyMorphTargets.morphTargets = Array.Empty<MorphTarget>();
        Assert.Empty(RenderWareVertexBuilder.BuildGeometryVertices(emptyMorphTargets, Matrix.Identity, vertexListG));

        var defaultMorphTarget = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        defaultMorphTarget.morphTargets = [default];
        Assert.Empty(RenderWareVertexBuilder.BuildGeometryVertices(defaultMorphTarget, Matrix.Identity, vertexListG));

        var nullVerticesMorphTarget = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        nullVerticesMorphTarget.morphTargets = [new MorphTarget { hasVertices = 1, vertices = null }];
        Assert.Empty(RenderWareVertexBuilder.BuildGeometryVertices(nullVerticesMorphTarget, Matrix.Identity, vertexListG));

        Assert.Empty(vertexListG);
    }

    [Fact]
    public void BuildGeometryVertices_NullVertexListG_SucceedsAndBuildsExpectedVertices()
    {
        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS | GeometryFlags.rpGEOMETRYPRELIT | GeometryFlags.rpGEOMETRYTEXTURED;
        geoStruct.morphTargets =
        [
            new MorphTarget
            {
                hasVertices = 1,
                vertices = [new Vertex3(1f, 2f, 3f), new Vertex3(4f, 5f, 6f)],
                hasNormals = 1,
                normals = [new Vertex3(0f, 1f, 0f)]
            }
        ];
        geoStruct.vertexColors = [new RenderWareFile.Color(12, 34, 56, 200)];
        geoStruct.textCoords = [new Vertex2(0.25f, 0.75f)];

        Matrix transform = Matrix.Translation(10f, -2f, 5f);
        VertexColoredTexturedNormalized[] vertices = RenderWareGeometryMeshAssembler.BuildGeometryVertices(
            geoStruct,
            transform,
            vertexListG: null);

        Assert.Equal(2, vertices.Length);
        Assert.Equal(new Vector4(11f, 0f, 8f, 1f), vertices[0].Position);
        Assert.Equal(new Vector3(0f, 1f, 0f), vertices[0].Normal);
        Assert.Equal(new SharpDX.Color(12, 34, 56, 200), vertices[0].Color);
        Assert.Equal(new Vector2(0.25f, 0.75f), vertices[0].TextureCoordinate);
        Assert.Equal(new Vector2(0.25f, 0.75f), vertices[0].TextureCoordinate2);

        Assert.Equal(new Vector4(14f, 3f, 11f, 1f), vertices[1].Position);
        Assert.Equal(Vector3.Zero, vertices[1].Normal);
        Assert.Equal(SharpDX.Color.White, vertices[1].Color);
        Assert.Equal(Vector2.Zero, vertices[1].TextureCoordinate);
        Assert.Equal(Vector2.Zero, vertices[1].TextureCoordinate2);
    }

    [Fact]
    public void AppendVertexPositions_HandlesNullVertexListGAndMalformedStructs()
    {
        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.morphTargets =
        [
            new MorphTarget
            {
                hasVertices = 1,
                vertices = [new Vertex3(1f, 2f, 3f), new Vertex3(4f, 5f, 6f)]
            }
        ];

        Assert.Equal(2, RenderWareVertexBuilder.AppendGeometryVertexPositions(geoStruct, Matrix.Translation(1f, 0f, 0f), null));
        Assert.Equal(0, RenderWareVertexBuilder.AppendGeometryVertexPositions(null, Matrix.Identity, null));

        var geoPositions = new List<Vector3>();
        Assert.Equal(2, RenderWareVertexBuilder.AppendGeometryVertexPositions(geoStruct, Matrix.Translation(1f, 0f, 0f), geoPositions));
        Assert.Equal([new Vector3(2f, 2f, 3f), new Vector3(5f, 5f, 6f)], geoPositions);

        var atomicStruct = (AtomicSectorStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSectorStruct_0001));
        atomicStruct.vertexArray = [new Vertex3(7f, 8f, 9f)];
        Assert.Equal(1, RenderWareVertexBuilder.AppendAtomicVertexPositions(atomicStruct, null));
        Assert.Equal(0, RenderWareVertexBuilder.AppendAtomicVertexPositions(null, null));

        var atomicPositions = new List<Vector3>();
        Assert.Equal(1, RenderWareVertexBuilder.AppendAtomicVertexPositions(atomicStruct, atomicPositions));
        Assert.Equal([new Vector3(7f, 8f, 9f)], atomicPositions);
    }

    [Fact]
    public void AddGeometry_HeadlessWithMalformedMorphTargets_RecordsNullMeshAndEmptyBounds()
    {
        MorphTarget[][] malformedCases =
        [
            null,
            Array.Empty<MorphTarget>(),
            [default],
            [new MorphTarget { hasVertices = 1, vertices = null }],
        ];

        foreach (MorphTarget[] morphTargets in malformedCases)
        {
            var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
            geoStruct.numVertices = 0;
            geoStruct.numTriangles = 0;
            geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS;
            geoStruct.morphTargets = morphTargets;

            var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
            matList.materialList = [CreateMaterial()];

            var geo = new Geometry_000F(matList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));
            var geoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
            geoList.geometryList = [geo];
            var clump = new Clump_0010(null, geoList, Array.Empty<Atomic_0014>(), new Extension_0003(Array.Empty<RWSection>()));

            using var model = new RenderWareModelFile(device: null, [clump]);
            Assert.Single(model.meshList);
            Assert.Null(model.meshList[0]);
            Assert.Single(model.atomicBounds);
            Assert.False(model.atomicBounds[0].HasGeometry);
            Assert.Empty(model.vertexListG);
            Assert.Empty(model.triangleList);
        }
    }

    [Fact]
    public void AddAtomic_NullMaterialList_SucceedsInBothHeadlessAndGpuPaths()
    {
        var atomicStruct = (AtomicSectorStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSectorStruct_0001));
        atomicStruct.vertexArray =
        [
            new Vertex3(1f, 2f, 3f),
            new Vertex3(4f, 5f, 6f),
            new Vertex3(7f, 8f, 9f),
        ];
        atomicStruct.triangleArray = [new Triangle(0, 0, 1, 2)];

        var atomicSector = (AtomicSector_0009)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSector_0009));
        atomicSector.atomicSectorStruct = atomicStruct;

        var world = new World_000B { worldStruct = new WorldStruct_0001() };

        // Headless path with null materialList
        using (var headlessModel = new RenderWareModelFile(device: null, Array.Empty<RWSection>()))
        {
            var builder = new RenderWareGeometryBuilder(headlessModel, textureProvider: null);
            RenderWareGeometryMeshAssembler.AddAtomic(builder, device: null, atomicSector, materialList: null, world);

            Assert.Single(headlessModel.meshList);
            Assert.Null(headlessModel.meshList[0]);
            Assert.Equal(3, headlessModel.vertexListG.Count);
            Assert.Empty(headlessModel.triangleList);
            Assert.Equal(3, builder.TriangleListOffset);
            Assert.Single(headlessModel.atomicBounds);
            Assert.True(headlessModel.atomicBounds[0].HasGeometry);
        }

        // GPU path with stubDevice and null materialList (no subsets -> skips SharpMesh.Create)
        using (var gpuModel = new RenderWareModelFile(device: null, Array.Empty<RWSection>()))
        {
            var builder = new RenderWareGeometryBuilder(gpuModel, textureProvider: null);
            RenderWareGeometryMeshAssembler.AddAtomic(builder, CreateStubDevice(), atomicSector, materialList: null, world);

            Assert.Single(gpuModel.meshList);
            Assert.Null(gpuModel.meshList[0]);
            Assert.Equal(3, gpuModel.vertexListG.Count);
            Assert.Empty(gpuModel.triangleList);
            Assert.Equal(3, builder.TriangleListOffset);
            Assert.Single(gpuModel.atomicBounds);
            Assert.True(gpuModel.atomicBounds[0].HasGeometry);
        }
    }

    private static (World_000B World, Triangle[] Triangles, int VertexCount, int TriangleCount) CreateHeadlessAtomicWorldFixture()
    {
        const int vertexCount = 300;
        const int triangleCount = 450;

        var rawVertices = new Vertex3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
            rawVertices[i] = new Vertex3(i * 0.25f, (i % 17) * 0.5f, (i % 11) * 0.75f);

        var triangles = new Triangle[triangleCount];
        for (int i = 0; i < triangleCount; i++)
        {
            ushort mat = (ushort)(i % 3);
            ushort v1 = (ushort)((i * 3) % vertexCount);
            ushort v2 = (ushort)((i * 3 + 1) % vertexCount);
            ushort v3 = (ushort)((i * 3 + 2) % vertexCount);
            triangles[i] = new Triangle(mat, v1, v2, v3);
        }

        var atomicStruct = (AtomicSectorStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSectorStruct_0001));
        atomicStruct.vertexArray = rawVertices;
        atomicStruct.triangleArray = triangles;

        var atomicSector = (AtomicSector_0009)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSector_0009));
        atomicSector.atomicSectorStruct = atomicStruct;

        var materials = new Material_0007[] { CreateMaterial(), CreateMaterial(), CreateMaterial() };
        var worldMaterialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        worldMaterialList.materialList = materials;

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001 { numVertices = vertexCount, numTriangles = triangleCount },
            materialList = worldMaterialList,
            firstWorldChunk = atomicSector
        };

        return (world, triangles, vertexCount, triangleCount);
    }

    [Fact]
    public void AddAtomic_HeadlessCapacityAndTriangleParity_PresizesTriangleListAndMatchesMaterialGrouping()
    {
        var (world, triangles, vertexCount, triangleCount) = CreateHeadlessAtomicWorldFixture();

        using var model = new RenderWareModelFile(device: null, [world]);
        Assert.Equal(vertexCount, model.vertexListG.Count);
        Assert.Equal(triangleCount, model.triangleList.Count);
        Assert.Equal(triangleCount, model.triangleList.Capacity);

        int idx = 0;
        for (int m = 0; m < 3; m++)
        {
            for (int i = 0; i < triangleCount; i++)
            {
                if (triangles[i].materialIndex != m)
                    continue;
                Assert.Equal(
                    new PickingTriangle(triangles[i].materialIndex, triangles[i].vertex1, triangles[i].vertex2, triangles[i].vertex3),
                    model.triangleList[idx++]);
            }
        }
        Assert.Equal(triangleCount, idx);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void AddAtomic_Headless_AvoidsGpuVertexSubsetAndIndexListAllocations()
    {
        var (world, _, _, triangleCount) = CreateHeadlessAtomicWorldFixture();

        using (var warm = new RenderWareModelFile(device: null, [world]))
            Assert.Equal(triangleCount, warm.triangleList.Count);

        long before = GC.GetAllocatedBytesForCurrentThread();
        using (var model = new RenderWareModelFile(device: null, [world]))
            Assert.Equal(triangleCount, model.triangleList.Count);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 1, 80_000);
    }

    [Fact]
    public void RenderWareBinMeshPlanner_TopologyGroupingAndCapacities_WorkDirectly()
    {
        Assert.Equal(PrimitiveTopology.TriangleStrip, RenderWareBinMeshPlanner.SelectGeometryTopology(true, true));
        Assert.Equal(PrimitiveTopology.TriangleList, RenderWareBinMeshPlanner.SelectGeometryTopology(true, false));
        Assert.Equal(PrimitiveTopology.TriangleList, RenderWareBinMeshPlanner.SelectGeometryTopology(false, true));
        Assert.Equal(PrimitiveTopology.TriangleList, RenderWareBinMeshPlanner.SelectGeometryTopology(false, false));

        var binMeshPlg = new BinMeshPLG_050E
        {
            numMeshes = 3,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = 4, vertexIndices = [0, 1, 2, 3] },
                new BinMesh { materialIndex = 0, indexCount = 3, vertexIndices = [3, 4, 5] },
                new BinMesh { materialIndex = 2, indexCount = 3, vertexIndices = [1, 2, 3] },
            ]
        };
        SectionIdentifierProperty.SetValue(binMeshPlg, Section.BinMeshPLG);

        List<BinMesh>[] grouped = RenderWareBinMeshPlanner.CollectBinMeshesByMaterial(
            new Extension_0003([binMeshPlg]),
            materialCount: 3,
            out bool hasBinMeshes);

        Assert.True(hasBinMeshes);
        Assert.Equal(2, grouped[0].Count);
        Assert.Null(grouped[1]);
        Assert.Single(grouped[2]);

        RenderWareBinMeshPlanner.EstimateBinMeshCapacities(
            grouped,
            materialCount: 3,
            isTriStrip: true,
            out int stripIndices,
            out int stripTriangles,
            out int stripMaterials);

        // Material 0: 4 + 2 (even bridge) + 3 = 9 indices, (4-2)+(3-2) = 3 tris. Material 2: 3 indices, 1 tri.
        Assert.Equal(12, stripIndices);
        Assert.Equal(4, stripTriangles);
        Assert.Equal(2, stripMaterials);

        RenderWareBinMeshPlanner.EstimateBinMeshCapacities(
            grouped,
            materialCount: 3,
            isTriStrip: false,
            out int listIndices,
            out int listTriangles,
            out int listMaterials);

        Assert.Equal(10, listIndices);
        Assert.Equal(3, listTriangles);
        Assert.Equal(2, listMaterials);

        List<Triangle>[] groupedTris =
        [
            [new Triangle(0, 0, 1, 2), new Triangle(0, 1, 2, 3)],
            null,
            [new Triangle(2, 0, 2, 3)],
        ];
        RenderWareBinMeshPlanner.EstimateGroupedTriangleCapacities(
            groupedTris,
            materialCount: 3,
            out int totalTris,
            out int nonEmptyMats);

        Assert.Equal(3, totalTris);
        Assert.Equal(2, nonEmptyMats);

        RenderWareBinMeshPlanner.EstimateGroupedTriangleCapacities(null, 3, out totalTris, out nonEmptyMats);
        Assert.Equal(0, totalTris);
        Assert.Equal(0, nonEmptyMats);
    }

    private sealed class RecordingTextureProvider : ITextureProvider
    {
        public List<Material_0007> RequestedMaterials { get; } = [];

        public ShaderResourceView GetTextureFromDictionary(Material_0007 material)
        {
            RequestedMaterials.Add(material);
            return null;
        }

        public ShaderResourceView GetTextureFromDictionary(string name) => null;
        public ShaderResourceView GetTextureFromDictionary(uint assetID) => null;
        public bool TryGetTexture(string name, out ShaderResourceView texture) { texture = null; return false; }
        public bool TryGetTexture(uint assetID, out ShaderResourceView texture) { texture = null; return false; }
        public bool IsSelected(string texture) => false;
        public void DisposeTextures() { }
        public void ClearTextures() { }
    }

    private static Material_0007 CreateTexturedMaterial(string diffuseTextureName)
    {
        var texture = new Texture_0006
        {
            textureStruct = new TextureStruct_0001(),
            diffuseTextureName = new String_0002(diffuseTextureName),
            alphaTextureName = new String_0002(string.Empty),
            textureExtension = new Extension_0003(Array.Empty<RWSection>())
        };
        return new Material_0007(new MaterialStruct_0001(), texture, new Extension_0003(Array.Empty<RWSection>()));
    }

    private static World_000B CreateWorld(
        Material_0007[] materials,
        Triangle[] triangles,
        Vertex3[] vertices = null,
        WorldStruct_0001 worldStruct = null,
        bool includeMaterialListSection = true)
    {
        var atomicStruct = (AtomicSectorStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSectorStruct_0001));
        atomicStruct.vertexArray = vertices ?? Array.Empty<Vertex3>();
        atomicStruct.triangleArray = triangles ?? Array.Empty<Triangle>();

        var atomicSector = (AtomicSector_0009)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSector_0009));
        atomicSector.atomicSectorStruct = atomicStruct;

        MaterialList_0008 worldMaterialList = null;
        if (includeMaterialListSection)
        {
            worldMaterialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
            worldMaterialList.materialList = materials;
        }

        return new World_000B
        {
            worldStruct = worldStruct,
            materialList = worldMaterialList,
            firstWorldChunk = atomicSector
        };
    }

    private static Clump_0010 CreateClump(
        Material_0007[] materials,
        Triangle[] triangles,
        int numVertices,
        int numTriangles,
        Vertex3[] vertices = null)
    {
        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.numVertices = numVertices;
        geoStruct.numTriangles = numTriangles;
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS;
        geoStruct.morphTargets =
        [
            new MorphTarget
            {
                hasVertices = 1,
                vertices = vertices ?? Array.Empty<Vertex3>()
            }
        ];
        geoStruct.triangles = triangles ?? Array.Empty<Triangle>();

        var geoMaterialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        geoMaterialList.materialList = materials;

        var geometry = new Geometry_000F(geoMaterialList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));
        var geoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geoList.geometryList = [geometry];
        return new Clump_0010(null, geoList, Array.Empty<Atomic_0014>(), new Extension_0003(Array.Empty<RWSection>()));
    }

    [Fact]
    public void Build_MultipleWorlds_ScopesMaterialsPerWorldAndIsolatesOutOfRangeIndices()
    {
        Material_0007 world1Mat0 = CreateTexturedMaterial("world1_mat0");
        Material_0007 world1Mat1 = CreateTexturedMaterial("world1_mat1");
        Material_0007 world2Mat0 = CreateTexturedMaterial("world2_mat0");

        World_000B world1 = CreateWorld(
            [world1Mat0, world1Mat1],
            [new Triangle(0, 0, 1, 2), new Triangle(1, 0, 1, 2)],
            vertices: Array.Empty<Vertex3>(),
            worldStruct: new WorldStruct_0001 { numVertices = 6, numTriangles = 2 });

        // World 2 has only 1 material (index 0); index 1 is out of range for World 2 and must not bind World 1's material 1.
        World_000B world2 = CreateWorld(
            [world2Mat0],
            [new Triangle(0, 0, 1, 2), new Triangle(1, 0, 1, 2)],
            vertices: Array.Empty<Vertex3>(),
            worldStruct: new WorldStruct_0001 { numVertices = 4, numTriangles = 2 });

        var textureProvider = new RecordingTextureProvider();
        using (var gpuModel = new RenderWareModelFile(CreateStubDevice(), [world1, world2], textureProvider))
        {
            Assert.Equal(3, textureProvider.RequestedMaterials.Count);
            Assert.Same(world1Mat0, textureProvider.RequestedMaterials[0]);
            Assert.Same(world1Mat1, textureProvider.RequestedMaterials[1]);
            Assert.Same(world2Mat0, textureProvider.RequestedMaterials[2]);
            Assert.Equal("world1_mat0", textureProvider.RequestedMaterials[0].texture.DiffuseTextureName);
            Assert.Equal("world1_mat1", textureProvider.RequestedMaterials[1].texture.DiffuseTextureName);
            Assert.Equal("world2_mat0", textureProvider.RequestedMaterials[2].texture.DiffuseTextureName);

            // Out-of-range triangle (materialIndex 1) in world2 must be ignored.
            Assert.Equal(3, gpuModel.triangleList.Count);
            Assert.Equal(2, gpuModel.meshList.Count);
        }

        // Verify headless path also isolates out-of-range material indices in World 2.
        World_000B headlessWorld1 = CreateWorld(
            [world1Mat0, world1Mat1],
            [new Triangle(0, 0, 1, 2), new Triangle(1, 0, 1, 2)],
            vertices: [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
            worldStruct: new WorldStruct_0001 { numVertices = 3, numTriangles = 2 });

        World_000B headlessWorld2 = CreateWorld(
            [world2Mat0],
            [new Triangle(0, 0, 1, 2), new Triangle(1, 0, 1, 2)],
            vertices: [new Vertex3(2f, 0f, 0f), new Vertex3(3f, 0f, 0f), new Vertex3(2f, 1f, 0f)],
            worldStruct: new WorldStruct_0001 { numVertices = 3, numTriangles = 2 });

        using (var headlessModel = new RenderWareModelFile(device: null, [headlessWorld1, headlessWorld2]))
        {
            Assert.Equal(6, headlessModel.vertexListG.Count);
            Assert.Equal(3, headlessModel.triangleList.Count);
            Assert.Equal(new PickingTriangle(0, 0, 1, 2), headlessModel.triangleList[0]);
            Assert.Equal(new PickingTriangle(1, 0, 1, 2), headlessModel.triangleList[1]);
            Assert.Equal(new PickingTriangle(0, 3, 4, 5), headlessModel.triangleList[2]);
        }
    }

    [Fact]
    public void Build_WorldWithNullMaterialListAfterPopulatedWorld_DoesNotReusePreviousMaterials()
    {
        Material_0007 world1Mat0 = CreateTexturedMaterial("populated_world_tex");

        World_000B populatedWorld = CreateWorld(
            [world1Mat0],
            [new Triangle(0, 0, 1, 2)],
            vertices: Array.Empty<Vertex3>(),
            worldStruct: new WorldStruct_0001 { numVertices = 3, numTriangles = 1 });

        World_000B nullMaterialListWorld = CreateWorld(
            materials: null,
            [new Triangle(0, 0, 1, 2)],
            vertices: Array.Empty<Vertex3>(),
            worldStruct: new WorldStruct_0001 { numVertices = 3, numTriangles = 1 },
            includeMaterialListSection: false);

        World_000B nullInnerArrayWorld = CreateWorld(
            materials: null,
            [new Triangle(0, 0, 1, 2)],
            vertices: Array.Empty<Vertex3>(),
            worldStruct: new WorldStruct_0001 { numVertices = 3, numTriangles = 1 },
            includeMaterialListSection: true);

        var textureProvider = new RecordingTextureProvider();
        using (var gpuModel = new RenderWareModelFile(
            CreateStubDevice(),
            [populatedWorld, nullMaterialListWorld, nullInnerArrayWorld],
            textureProvider))
        {
            Assert.Single(textureProvider.RequestedMaterials);
            Assert.Same(world1Mat0, textureProvider.RequestedMaterials[0]);
            Assert.Single(gpuModel.triangleList);
            Assert.Equal(3, gpuModel.meshList.Count);
        }

        // Verify headless path also emits 0 triangles for the null-material worlds.
        World_000B headlessPopulated = CreateWorld(
            [world1Mat0],
            [new Triangle(0, 0, 1, 2)],
            vertices: [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
            worldStruct: new WorldStruct_0001 { numVertices = 3, numTriangles = 1 });

        World_000B headlessNullMat = CreateWorld(
            materials: null,
            [new Triangle(0, 0, 1, 2)],
            vertices: [new Vertex3(2f, 0f, 0f), new Vertex3(3f, 0f, 0f), new Vertex3(2f, 1f, 0f)],
            worldStruct: new WorldStruct_0001 { numVertices = 3, numTriangles = 1 },
            includeMaterialListSection: false);

        using (var headlessModel = new RenderWareModelFile(device: null, [headlessPopulated, headlessNullMat]))
        {
            Assert.Equal(6, headlessModel.vertexListG.Count);
            Assert.Single(headlessModel.triangleList);
            Assert.Equal(new PickingTriangle(0, 0, 1, 2), headlessModel.triangleList[0]);
            Assert.Equal(2, headlessModel.meshList.Count);
        }
    }

    [Fact]
    public void Build_MultipleWorlds_AccumulatesVertexAndTriangleCountsAndPreservesTotalsOnNullWorldStruct()
    {
        World_000B world1 = CreateWorld(
            [CreateTexturedMaterial("w1")],
            Array.Empty<Triangle>(),
            worldStruct: new WorldStruct_0001 { numVertices = 12, numTriangles = 7 });

        World_000B nullStructMiddle = CreateWorld(
            [CreateTexturedMaterial("w2")],
            Array.Empty<Triangle>(),
            worldStruct: null);

        World_000B world3 = CreateWorld(
            [CreateTexturedMaterial("w3")],
            Array.Empty<Triangle>(),
            worldStruct: new WorldStruct_0001 { numVertices = 25, numTriangles = 18 });

        World_000B nullStructEnd = CreateWorld(
            [CreateTexturedMaterial("w4")],
            Array.Empty<Triangle>(),
            worldStruct: null);

        using var model = new RenderWareModelFile(
            device: null,
            [world1, nullStructMiddle, world3, nullStructEnd]);

        Assert.Equal(37u, model.vertexAmount);
        Assert.Equal(25u, model.triangleAmount);
    }

    [Fact]
    public void Build_MixedClumpAndWorldSections_AccumulatesCountsAndScopesMaterials()
    {
        Material_0007 world1Mat = CreateTexturedMaterial("mixed_world1");
        Material_0007 clumpMat = CreateTexturedMaterial("mixed_clump");
        Material_0007 world2Mat = CreateTexturedMaterial("mixed_world2");

        World_000B world1 = CreateWorld(
            [world1Mat],
            [new Triangle(0, 0, 1, 2)],
            vertices: Array.Empty<Vertex3>(),
            worldStruct: new WorldStruct_0001 { numVertices = 10, numTriangles = 4 });

        Clump_0010 clump = CreateClump(
            [clumpMat],
            [new Triangle(0, 0, 1, 2)],
            numVertices: 6,
            numTriangles: 2,
            vertices: Array.Empty<Vertex3>());

        // World 2 has 1 material; triangle with materialIndex 1 is out of range and must not bind world1Mat.
        World_000B world2 = CreateWorld(
            [world2Mat],
            [new Triangle(0, 0, 1, 2), new Triangle(1, 0, 1, 2)],
            vertices: Array.Empty<Vertex3>(),
            worldStruct: new WorldStruct_0001 { numVertices = 9, numTriangles = 5 });

        var textureProvider = new RecordingTextureProvider();
        using var model = new RenderWareModelFile(
            CreateStubDevice(),
            [world1, clump, world2],
            textureProvider);

        Assert.Equal(25u, model.vertexAmount);
        Assert.Equal(11u, model.triangleAmount);

        Assert.Equal(3, textureProvider.RequestedMaterials.Count);
        Assert.Same(world1Mat, textureProvider.RequestedMaterials[0]);
        Assert.Same(clumpMat, textureProvider.RequestedMaterials[1]);
        Assert.Same(world2Mat, textureProvider.RequestedMaterials[2]);
        Assert.Equal(3, model.meshList.Count);
    }
}
