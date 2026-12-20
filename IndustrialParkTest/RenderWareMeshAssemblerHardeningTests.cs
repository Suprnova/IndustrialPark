using IndustrialPark;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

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

    [Fact]
    public void AddAtomic_HeadlessCapacityAndTriangleParity_PresizesTriangleListAndMatchesMaterialGrouping()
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

        using (var warm = new RenderWareModelFile(device: null, [world]))
        {
            Assert.Equal(vertexCount, warm.vertexListG.Count);
            Assert.Equal(triangleCount, warm.triangleList.Count);
            Assert.Equal(triangleCount, warm.triangleList.Capacity);

            int idx = 0;
            for (int m = 0; m < 3; m++)
            {
                for (int i = 0; i < triangleCount; i++)
                {
                    if (triangles[i].materialIndex != m)
                        continue;
                    Assert.Equal(
                        new PickingTriangle(triangles[i].materialIndex, triangles[i].vertex1, triangles[i].vertex2, triangles[i].vertex3),
                        warm.triangleList[idx++]);
                }
            }
            Assert.Equal(triangleCount, idx);
        }

        // Headless AddAtomic should avoid GPU vertex, subset, and index list allocations.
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
}
