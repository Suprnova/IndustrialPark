using IndustrialPark;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class RenderWareMeshSpanAssemblyTests
{
    private static readonly PropertyInfo SectionIdentifierProperty =
        typeof(RWSection).GetProperty(nameof(RWSection.sectionIdentifier))!;

    private static SharpDevice CreateStubDevice() =>
        (SharpDevice)RuntimeHelpers.GetUninitializedObject(typeof(SharpDevice));

    private static Material_0007 CreateMaterial() =>
        new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>()));

    [Fact]
    public void SharpMeshCreate_SpanOverloads_NullDeviceOrEmptySpans_ThrowExpectedExceptions()
    {
        SharpDevice stubDevice = CreateStubDevice();
        Vector3[] validVertices = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];
        int[] validIndices = [0, 1, 2];
        var subsets = new List<SharpSubSet>();

        // Indexed with subsets (ReadOnlySpan)
        var nullEx = Assert.Throws<ArgumentNullException>(() =>
            SharpMesh.Create(null, validVertices.AsSpan(), validIndices.AsSpan(), subsets, PrimitiveTopology.TriangleList));
        Assert.Equal("device", nullEx.ParamName);

        var argEx = Assert.Throws<ArgumentException>(() =>
            SharpMesh.Create(stubDevice, ReadOnlySpan<Vector3>.Empty, validIndices.AsSpan(), subsets, PrimitiveTopology.TriangleList));
        Assert.Equal("vertices", argEx.ParamName);

        argEx = Assert.Throws<ArgumentException>(() =>
            SharpMesh.Create(stubDevice, validVertices.AsSpan(), ReadOnlySpan<int>.Empty, subsets, PrimitiveTopology.TriangleList));
        Assert.Equal("indices", argEx.ParamName);

        // Unindexed with subsets (ReadOnlySpan)
        nullEx = Assert.Throws<ArgumentNullException>(() =>
            SharpMesh.Create(null, validVertices.AsSpan(), subsets, PrimitiveTopology.TriangleStrip));
        Assert.Equal("device", nullEx.ParamName);

        argEx = Assert.Throws<ArgumentException>(() =>
            SharpMesh.Create(stubDevice, ReadOnlySpan<Vector3>.Empty, subsets, PrimitiveTopology.TriangleStrip));
        Assert.Equal("vertices", argEx.ParamName);

        // Indexed without subsets (ReadOnlySpan)
        nullEx = Assert.Throws<ArgumentNullException>(() =>
            SharpMesh.Create(null, validVertices.AsSpan(), validIndices.AsSpan(), PrimitiveTopology.TriangleList));
        Assert.Equal("device", nullEx.ParamName);

        argEx = Assert.Throws<ArgumentException>(() =>
            SharpMesh.Create(stubDevice, ReadOnlySpan<Vector3>.Empty, validIndices.AsSpan(), PrimitiveTopology.TriangleList));
        Assert.Equal("vertices", argEx.ParamName);

        argEx = Assert.Throws<ArgumentException>(() =>
            SharpMesh.Create(stubDevice, validVertices.AsSpan(), ReadOnlySpan<int>.Empty, PrimitiveTopology.TriangleList));
        Assert.Equal("indices", argEx.ParamName);
    }

    [Fact]
    public void RenderWareTriangleHelpers_SpanOverloadsAndCapacityHints_MatchArrayOverloads()
    {
        int[] listIndices = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];
        int[] stripIndices = [0, 1, 2, 2, 3, 4, 5, 6];

        var listFromArray = new List<PickingTriangle>();
        var listFromSpan = new List<PickingTriangle>();
        RenderWareTriangleHelpers.AppendFilteredTriangleList(listFromArray, listIndices, materialIndex: 2, offset: 10);
        RenderWareTriangleHelpers.AppendFilteredTriangleList(listFromSpan, listIndices.AsSpan(), materialIndex: 2, offset: 10);

        Assert.Equal(listFromArray, listFromSpan);
        Assert.True(listFromSpan.Capacity >= listIndices.Length / 3);

        var stripFromArray = new List<PickingTriangle>();
        var stripFromSpan = new List<PickingTriangle>();
        RenderWareTriangleHelpers.AppendFilteredTriangleStrip(stripFromArray, stripIndices, materialIndex: 3, offset: 20);
        RenderWareTriangleHelpers.AppendFilteredTriangleStrip(stripFromSpan, stripIndices.AsSpan(), materialIndex: 3, offset: 20);

        Assert.Equal(stripFromArray, stripFromSpan);
        Assert.True(stripFromSpan.Capacity >= stripIndices.Length - 2);

        // Passing CollectionsMarshal.AsSpan(List<int>) directly produces identical triangles into a pre-sized target.
        var sourceList = new List<int>(listIndices);
        var presizedTarget = new List<PickingTriangle>(listIndices.Length / 3);
        RenderWareTriangleHelpers.AppendFilteredTriangleList(
            presizedTarget,
            CollectionsMarshal.AsSpan(sourceList),
            materialIndex: 2,
            offset: 10);
        Assert.Equal(listFromArray, presizedTarget);

        // AppendNonDegenerateStripTriangles pre-sizes target list to avoid repeated growth.
        var positions = new List<Vector3>(100);
        for (int i = 0; i < 100; i++)
            positions.Add(new Vector3(i, i % 3, i % 5));
        var nonDegenerateTargets = new List<PickingTriangle>();
        RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
            nonDegenerateTargets, positions, startIndex: 0, vertexCount: 100, indexOffset: 0, materialIndex: 1);
        Assert.Equal(98, nonDegenerateTargets.Count);
        Assert.True(nonDegenerateTargets.Capacity >= 98);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void RenderWareTriangleHelpers_SpanOverload_AllocatesZeroBytesIntoPresizedTarget()
    {
        int[] listIndices = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];
        var sourceList = new List<int>(listIndices);
        var presizedTarget = new List<PickingTriangle>(listIndices.Length / 3);
        AllocationAssert.ZeroBytes(
            () => RenderWareTriangleHelpers.AppendFilteredTriangleList(
                presizedTarget,
                CollectionsMarshal.AsSpan(sourceList),
                materialIndex: 2,
                offset: 10),
            beforeEach: () => presizedTarget.Clear());
        Assert.Equal(listIndices.Length / 3, presizedTarget.Count);
    }

    [Fact]
    public void AddGeometry_NonNativeBinMeshStrips_PreservesExactEquivalenceAndPresizesTriangleList()
    {
        const int numMaterials = 4;
        const int stripsPerMaterial = 50;
        const int stripLen = 150;
        const int vertexCount = 1000;

        var rawVertices = new Vertex3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
            rawVertices[i] = new Vertex3(i * 0.1f, (i % 37) * 0.2f, (i % 19) * 0.3f);

        var binMeshes = new BinMesh[numMaterials * stripsPerMaterial];
        int bmIdx = 0;
        for (int m = 0; m < numMaterials; m++)
        {
            for (int s = 0; s < stripsPerMaterial; s++)
            {
                int[] idx = new int[stripLen];
                for (int k = 0; k < stripLen; k++)
                    idx[k] = (m * 200 + s * 3 + k) % vertexCount;
                binMeshes[bmIdx++] = new BinMesh { materialIndex = m, indexCount = stripLen, vertexIndices = idx };
            }
        }

        var binMeshPlg = new BinMeshPLG_050E { numMeshes = binMeshes.Length, binMeshList = binMeshes };
        SectionIdentifierProperty.SetValue(binMeshPlg, Section.BinMeshPLG);

        var materials = new Material_0007[numMaterials];
        for (int m = 0; m < numMaterials; m++)
            materials[m] = CreateMaterial();
        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList = materials;

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.numVertices = vertexCount;
        geoStruct.numTriangles = numMaterials * stripsPerMaterial * (stripLen - 2);
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYTRISTRIP;
        geoStruct.morphTargets = [new MorphTarget { hasVertices = 1, vertices = rawVertices }];

        var geo = new Geometry_000F(matList, geoStruct, new Extension_0003([binMeshPlg]));
        var geoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geoList.geometryList = [geo];
        var clump = new Clump_0010(null, geoList, Array.Empty<Atomic_0014>(), new Extension_0003(Array.Empty<RWSection>()));

        var expectedTriangles = new List<PickingTriangle>(numMaterials * stripsPerMaterial * (stripLen - 2));
        for (int m = 0; m < numMaterials; m++)
        {
            for (int s = 0; s < stripsPerMaterial; s++)
            {
                BinMesh bm = binMeshes[m * stripsPerMaterial + s];
                expectedTriangles.AddRange(RenderWareTriangleHelpers.FilterTriangleStrip(bm.vertexIndices, materialIndex: m, offset: 0));
            }
        }

        using var model = new RenderWareModelFile(device: null, [clump]);
        Assert.Equal(vertexCount, model.vertexListG.Count);
        Assert.Equal(29_600, model.triangleList.Count);
        Assert.Equal(expectedTriangles, model.triangleList);
        Assert.Equal(29_600, model.triangleList.Capacity);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void AddGeometry_NonNativeBinMeshStrips_MeetsAllocationInvariant()
    {
        const int numMaterials = 4;
        const int stripsPerMaterial = 50;
        const int stripLen = 150;
        const int vertexCount = 1000;

        var rawVertices = new Vertex3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
            rawVertices[i] = new Vertex3(i * 0.1f, (i % 37) * 0.2f, (i % 19) * 0.3f);

        var binMeshes = new BinMesh[numMaterials * stripsPerMaterial];
        int bmIdx = 0;
        for (int m = 0; m < numMaterials; m++)
        {
            for (int s = 0; s < stripsPerMaterial; s++)
            {
                int[] idx = new int[stripLen];
                for (int k = 0; k < stripLen; k++)
                    idx[k] = (m * 200 + s * 3 + k) % vertexCount;
                binMeshes[bmIdx++] = new BinMesh { materialIndex = m, indexCount = stripLen, vertexIndices = idx };
            }
        }

        var binMeshPlg = new BinMeshPLG_050E { numMeshes = binMeshes.Length, binMeshList = binMeshes };
        SectionIdentifierProperty.SetValue(binMeshPlg, Section.BinMeshPLG);

        var materials = new Material_0007[numMaterials];
        for (int m = 0; m < numMaterials; m++)
            materials[m] = CreateMaterial();
        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList = materials;

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.numVertices = vertexCount;
        geoStruct.numTriangles = numMaterials * stripsPerMaterial * (stripLen - 2);
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYTRISTRIP;
        geoStruct.morphTargets = [new MorphTarget { hasVertices = 1, vertices = rawVertices }];

        var geo = new Geometry_000F(matList, geoStruct, new Extension_0003([binMeshPlg]));
        var geoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geoList.geometryList = [geo];
        var clump = new Clump_0010(null, geoList, Array.Empty<Atomic_0014>(), new Extension_0003(Array.Empty<RWSection>()));

        using (var warm = new RenderWareModelFile(device: null, [clump]))
            Assert.Equal(29_600, warm.triangleList.Count);

        long before = GC.GetAllocatedBytesForCurrentThread();
        using (var model = new RenderWareModelFile(device: null, [clump]))
            Assert.Equal(29_600, model.triangleList.Count);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 1, 650_000);
    }

    [Fact]
    public void AddGeometry_NonNativeTriangleList_PreservesExactEquivalenceAndPresizesTriangleList()
    {
        const int vertexCount = 300;
        const int triangleCount = 400;

        var rawVertices = new Vertex3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
            rawVertices[i] = new Vertex3(i * 0.5f, (i % 13) * 0.25f, (i % 7) * 0.75f);

        var triangles = new Triangle[triangleCount];
        for (int i = 0; i < triangleCount; i++)
        {
            ushort mat = (ushort)(i % 3);
            ushort v1 = (ushort)((i * 3) % vertexCount);
            ushort v2 = (ushort)((i * 3 + 1) % vertexCount);
            ushort v3 = (ushort)((i * 3 + 2) % vertexCount);
            triangles[i] = new Triangle(mat, v1, v2, v3);
        }

        var materials = new[] { CreateMaterial(), CreateMaterial(), CreateMaterial() };
        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList = materials;

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.numVertices = vertexCount;
        geoStruct.numTriangles = triangleCount;
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS;
        geoStruct.morphTargets = [new MorphTarget { hasVertices = 1, vertices = rawVertices }];
        geoStruct.triangles = triangles;

        var geo = new Geometry_000F(matList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));
        var geoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geoList.geometryList = [geo];
        var clump = new Clump_0010(null, geoList, Array.Empty<Atomic_0014>(), new Extension_0003(Array.Empty<RWSection>()));

        using var model = new RenderWareModelFile(device: null, [clump]);

        Assert.Equal(vertexCount, model.vertexListG.Count);
        Assert.Equal(triangleCount, model.triangleList.Count);
        Assert.Equal(triangleCount, model.triangleList.Capacity);

        // Verify triangles are grouped by material (0, 1, 2) with materialIndex 0 on PickingTriangle (matching legacy behavior).
        int idx = 0;
        for (int m = 0; m < 3; m++)
        {
            for (int i = 0; i < triangleCount; i++)
            {
                if (triangles[i].materialIndex != m)
                    continue;
                Assert.Equal(new PickingTriangle(0, triangles[i].vertex1, triangles[i].vertex2, triangles[i].vertex3), model.triangleList[idx++]);
            }
        }
        Assert.Equal(triangleCount, idx);
    }

    [Fact]
    public void GameCubeNativeDecoder_PooledBuffers_RejectOutOfRangeIndicesEvenWithPoisonedPool()
    {
        // Poison ArrayPool<Vector3>.Shared with non-zero sentinels across the smallest bucket size (16).
        Vector3[] poisonA = ArrayPool<Vector3>.Shared.Rent(16);
        Vector3[] poisonB = ArrayPool<Vector3>.Shared.Rent(16);
        Array.Fill(poisonA, new Vector3(999f, -888f, 777f));
        Array.Fill(poisonB, new Vector3(-666f, 555f, -444f));
        ArrayPool<Vector3>.Shared.Return(poisonA, clearArray: false);
        ArrayPool<Vector3>.Shared.Return(poisonB, clearArray: false);

        // Geometry has only 3 valid positions and 3 valid normals, while strip references index 5 (in-bounds for pooled length 16, out-of-bounds for logical count 3).
        var gc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f), new Vertex3(0f, 0f, 1f)],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(
                    [new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f), new Vertex3(0f, 0f, 1f)],
                    rwGCNVertexAttribute.rwGCNVA_NRM),
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 4,
                            indices =
                            [
                                [0, 0],
                                [5, 5], // out-of-range for logical count 3, must NOT read poisoned pooled element at [5]
                                [1, 1],
                                [2, 2],
                            ]
                        }
                    ]
                }
            ]
        };

        var gpuPositions = new List<Vector3>();
        var gpuTriangles = new List<PickingTriangle>();
        int offset = 0;
        List<VertexColoredTexturedNormalized> gpuVerts = RenderWareNativeDataDecoder.DecodeGameCubeNativeVertices(
            gc, Matrix.Identity, gpuPositions, gpuTriangles, ref offset, out var subsets, out _);

        Assert.Equal(4, gpuVerts.Count);
        Assert.Equal(Vector3.Zero, (Vector3)gpuVerts[1].Position);
        Assert.Equal(Vector3.Zero, gpuVerts[1].Normal);
        Assert.Single(subsets);

        // Headless decode must also ignore poisoned pooled elements and match GPU positions/triangles identically.
        var materials = new List<Material_0007> { CreateMaterial() };
        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList = materials.ToArray();
        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE;
        var geo = new Geometry_000F(matList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));

        using var headlessModel = new RenderWareModelFile(device: null, Array.Empty<RWSection>());
        headlessModel.AddGameCubeNativeData(null, geo.geometryExtension, materials, Matrix.Identity, gc, geo);

        Assert.Equal(gpuPositions, headlessModel.vertexListG);
        Assert.Equal(gpuTriangles, headlessModel.triangleList);
        Assert.Equal(Vector3.Zero, headlessModel.vertexListG[1]);
    }

    private static (NativeDataGC GcNative, List<Material_0007> Materials, Geometry_000F Geo, Matrix Transform) CreateLargeGameCubeNativeFixture()
    {
        const int numMaterials = 4;
        const int gcUnique = 10_000;
        const int stripsPerMat = 50;
        const int stripLen = 125;

        var gcPos = new Vertex3[gcUnique];
        var gcNrm = new Vertex3[gcUnique];
        var gcClr = new RenderWareFile.Color[gcUnique];
        var gcUv = new Vertex2[gcUnique];
        for (int i = 0; i < gcUnique; i++)
        {
            gcPos[i] = new Vertex3(i * 0.1f, (i % 97) * 0.2f, (i % 53) * 0.3f);
            gcNrm[i] = new Vertex3(0f, 1f, 0f);
            gcClr[i] = new RenderWareFile.Color(255, 200, 150, 255);
            gcUv[i] = new Vertex2(0.25f, 0.75f);
        }

        var displayList = new TriangleDeclaration[numMaterials];
        for (int m = 0; m < numMaterials; m++)
        {
            var strips = new List<TriangleStrip>(stripsPerMat);
            for (int s = 0; s < stripsPerMat; s++)
            {
                var indices = new List<ushort[]>(stripLen);
                for (int k = 0; k < stripLen; k++)
                {
                    ushort vi = (ushort)((m * 2500 + s * 37 + k) % gcUnique);
                    indices.Add([vi, vi, vi, vi]);
                }
                strips.Add(new TriangleStrip
                {
                    primitive = GXPrimitive.GX_TRIANGLESTRIP,
                    numIndices = stripLen,
                    indices = indices
                });
            }
            displayList[m] = new TriangleDeclaration { MaterialIndex = m, strips = strips };
        }

        var gcNative = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(gcPos, rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(gcNrm, rwGCNVertexAttribute.rwGCNVA_NRM),
                new VertexAttribute<RenderWareFile.Color>(gcClr, rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(gcUv, rwGCNVertexAttribute.rwGCNVA_TEX0),
            ],
            displayList = displayList
        };

        var materials = new List<Material_0007>(numMaterials);
        for (int m = 0; m < numMaterials; m++)
            materials.Add(CreateMaterial());
        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList = materials.ToArray();
        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE;
        var geo = new Geometry_000F(matList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));

        Matrix transform = Matrix.RotationY(0.5f) * Matrix.Translation(1f, 2f, 3f);
        return (gcNative, materials, geo, transform);
    }

    [Fact]
    public void GameCubeNativeDecoder_GpuAndHeadlessDecode_MatchExactly()
    {
        var (gcNative, materials, geo, transform) = CreateLargeGameCubeNativeFixture();

        var gpuPos = new List<Vector3>();
        var gpuTris = new List<PickingTriangle>();
        int offset = 0;
        var gpuVerts = RenderWareNativeDataDecoder.DecodeGameCubeNativeVertices(
            gcNative, transform, gpuPos, gpuTris, ref offset, out var subsets, out bool lightmap);

        using var headless = new RenderWareModelFile(device: null, Array.Empty<RWSection>());
        headless.AddGameCubeNativeData(null, geo.geometryExtension, materials, transform, gcNative, geo);

        Assert.Equal(25_588, gpuVerts.Count);
        Assert.Equal(24_600, gpuTris.Count);
        Assert.Equal(4, subsets.Count);
        Assert.False(lightmap);
        Assert.Equal(gpuPos, headless.vertexListG);
        Assert.Equal(gpuTris, headless.triangleList);
        Assert.Equal(25_600, gpuTris.Capacity);
        Assert.Equal(25_600, headless.triangleList.Capacity);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void GameCubeNativeDecoder_GpuAndHeadlessDecode_MeetAllocationInvariants()
    {
        var (gcNative, materials, geo, transform) = CreateLargeGameCubeNativeFixture();

        // Warmup both paths so ArrayPool buckets and JIT are settled.
        var warmGpuPos = new List<Vector3>();
        var warmGpuTris = new List<PickingTriangle>();
        int warmOffset = 0;
        _ = RenderWareNativeDataDecoder.DecodeGameCubeNativeVertices(
            gcNative, transform, warmGpuPos, warmGpuTris, ref warmOffset, out _, out _);

        using (var warmHeadless = new RenderWareModelFile(device: null, Array.Empty<RWSection>()))
            warmHeadless.AddGameCubeNativeData(null, geo.geometryExtension, materials, transform, gcNative, geo);

        // Steady-state GPU decode allocation invariant (~1.95 MB vs ~2.83 MB before pooling & pre-sizing).
        long gpuBefore = GC.GetAllocatedBytesForCurrentThread();
        var gpuPos = new List<Vector3>();
        var gpuTris = new List<PickingTriangle>();
        int gpuOffset = 0;
        var gpuVerts = RenderWareNativeDataDecoder.DecodeGameCubeNativeVertices(
            gcNative, transform, gpuPos, gpuTris, ref gpuOffset, out _, out _);
        long gpuAllocated = GC.GetAllocatedBytesForCurrentThread() - gpuBefore;

        Assert.Equal(25_588, gpuVerts.Count);
        Assert.InRange(gpuAllocated, 1, 2_250_000);

        // Steady-state headless decode allocation invariant (~722 KB vs ~1,482 KB before pooling & pre-sizing).
        long headlessBefore = GC.GetAllocatedBytesForCurrentThread();
        using (var headless = new RenderWareModelFile(device: null, Array.Empty<RWSection>()))
        {
            headless.AddGameCubeNativeData(null, geo.geometryExtension, materials, transform, gcNative, geo);
            Assert.Equal(24_600, headless.triangleList.Count);
        }
        long headlessAllocated = GC.GetAllocatedBytesForCurrentThread() - headlessBefore;

        Assert.InRange(headlessAllocated, 1, 900_000);
    }
}
