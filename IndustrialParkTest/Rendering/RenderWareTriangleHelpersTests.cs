using IndustrialPark;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class RenderWareTriangleHelpersTests
{
    [Fact]
    public void ApplyMaterialTint_MultipliesRgbAndUsesTintAlpha()
    {
        var result = RenderWareTriangleHelpers.ApplyMaterialTint(
            new Vector4(0.5f, 0.25f, 1.0f, 0.2f),
            new Vector4(0.8f, 0.5f, 0.4f, 0.75f));

        Assert.Equal(0.4f, result.X, 4);
        Assert.Equal(0.125f, result.Y, 4);
        Assert.Equal(0.4f, result.Z, 4);
        Assert.Equal(0.75f, result.W, 4);
    }

    [Fact]
    public void IsDegenerate_DetectsDuplicateIndices()
    {
        Assert.True(RenderWareTriangleHelpers.IsDegenerate(1, 1, 2));
        Assert.True(RenderWareTriangleHelpers.IsDegenerate(1, 2, 2));
        Assert.True(RenderWareTriangleHelpers.IsDegenerate(1, 2, 1));
        Assert.False(RenderWareTriangleHelpers.IsDegenerate(1, 2, 3));
    }

    [Fact]
    public void FilterTriangleList_AppliesMaterialIndexAndOffset()
    {
        var triangles = RenderWareTriangleHelpers.FilterTriangleList(new[] { 0, 1, 2, 3, 4, 5 }, materialIndex: 2, offset: 10);

        Assert.Equal(2, triangles.Count);
        Assert.Equal(2, triangles[0].MaterialIndex);
        Assert.Equal(10, triangles[0].Vertex1);
        Assert.Equal(11, triangles[0].Vertex2);
        Assert.Equal(12, triangles[0].Vertex3);
        Assert.Equal(13, triangles[1].Vertex1);
        Assert.Equal(14, triangles[1].Vertex2);
        Assert.Equal(15, triangles[1].Vertex3);
    }

    [Fact]
    public void FilterTriangleStrip_SkipsDegeneratesAndAlternatesWinding()
    {
        var triangles = RenderWareTriangleHelpers.FilterTriangleStrip(new[] { 0, 1, 2, 2, 3, 4 }, materialIndex: 1, offset: 5);

        Assert.Equal(2, triangles.Count);
        // i = 2 (even): (0, 1, 2) + 5
        Assert.Equal(5, triangles[0].Vertex1);
        Assert.Equal(6, triangles[0].Vertex2);
        Assert.Equal(7, triangles[0].Vertex3);
        // i = 5 (odd): (3, 2, 4) + 5
        Assert.Equal(8, triangles[1].Vertex1);
        Assert.Equal(7, triangles[1].Vertex2);
        Assert.Equal(9, triangles[1].Vertex3);
    }

    [Fact]
    public void AppendGameCubeTriangleStrip_StitchesStripsWithParityPreservation()
    {
        var target = new List<int>();
        RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(target, 0, new[] { 1, 2, 3 });
        Assert.Equal(new[] { 1, 2, 3 }, target);

        // localCount = 3 (odd) -> repeats last twice, then adds first of next strip
        RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(target, 0, new[] { 4, 5, 6 });
        Assert.Equal(new[] { 1, 2, 3, 3, 3, 4, 4, 5, 6 }, target);

        // localCount = 9 (odd); reset subsetStartIndex to 1 so localCount = 8 (even) -> repeats last once, then adds first
        RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(target, 1, new[] { 7, 8 });
        Assert.Equal(new[] { 1, 2, 3, 3, 3, 4, 4, 5, 6, 6, 7, 7, 8 }, target);
    }

    [Fact]
    public void AppendNonDegenerateStripTriangles_SkipsDuplicatePositionsAndAlternatesWinding()
    {
        var positions = new List<Vector3>
        {
            new Vector3(0, 0, 0),
            new Vector3(1, 0, 0),
            new Vector3(0, 1, 0),
            new Vector3(0, 1, 0), // duplicate of index 2
            new Vector3(1, 1, 0),
        };
        var triangles = new List<PickingTriangle>();

        RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(triangles, positions, startIndex: 0, vertexCount: 5, indexOffset: 10, materialIndex: 3);

        Assert.Single(triangles);
        Assert.Equal(3, triangles[0].MaterialIndex);
        Assert.Equal(10, triangles[0].Vertex1);
        Assert.Equal(11, triangles[0].Vertex2);
        Assert.Equal(12, triangles[0].Vertex3);
    }

    [Fact]
    public void GroupTrianglesByMaterial_GroupsValidAndSkipsOutOfRange()
    {
        var tris = new[]
        {
            new Triangle(0, 0, 1, 2),
            new Triangle(2, 3, 4, 5),
            new Triangle(0, 6, 7, 8),
            new Triangle(5, 9, 10, 11),
        };

        var grouped = RenderWareTriangleHelpers.GroupTrianglesByMaterial(tris, materialCount: 3);

        Assert.Equal(3, grouped.Length);
        Assert.Equal(2, grouped[0].Count);
        Assert.Null(grouped[1]);
        Assert.Single(grouped[2]);
        Assert.Empty(RenderWareTriangleHelpers.GroupTrianglesByMaterial(tris, materialCount: 0));
    }

    [Fact]
    public void GroupBinMeshesByMaterial_GroupsValidAndSkipsOutOfRange()
    {
        var meshes = new[]
        {
            new BinMesh { materialIndex = 1, vertexIndices = new[] { 0, 1, 2 } },
            new BinMesh { materialIndex = 9, vertexIndices = new[] { 3, 4, 5 } },
            new BinMesh { materialIndex = 1, vertexIndices = new[] { 6, 7, 8 } },
        };

        var grouped = RenderWareTriangleHelpers.GroupBinMeshesByMaterial(meshes, materialCount: 2);

        Assert.Equal(2, grouped.Length);
        Assert.Null(grouped[0]);
        Assert.Equal(2, grouped[1].Count);
        Assert.Empty(RenderWareTriangleHelpers.GroupBinMeshesByMaterial(meshes, materialCount: 0));
    }

    [Fact]
    public void GetIndicesFromTriangles_FlattensVerticesAndHandlesEmpty()
    {
        Assert.Empty(RenderWareTriangleHelpers.GetIndicesFromTriangles(null));
        Assert.Empty(RenderWareTriangleHelpers.GetIndicesFromTriangles(new List<Triangle>()));

        var tris = new List<Triangle>
        {
            new Triangle(0, 1, 2, 3),
            new Triangle(0, 4, 5, 6),
        };

        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, RenderWareTriangleHelpers.GetIndicesFromTriangles(tris));
    }

    [Fact]
    public void GetMaterialAt_ReturnsMaterialOrThrowsInvalidDataException()
    {
        var mat0 = new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(System.Array.Empty<RWSection>()));
        var list = new List<Material_0007> { mat0 };

        Assert.Same(mat0, RenderWareTriangleHelpers.GetMaterialAt(list, 0, "test"));
        Assert.Throws<InvalidDataException>(() => RenderWareTriangleHelpers.GetMaterialAt(null, 0, "test"));
        Assert.Throws<InvalidDataException>(() => RenderWareTriangleHelpers.GetMaterialAt(new List<Material_0007>(), 0, "test"));
        Assert.Throws<InvalidDataException>(() => RenderWareTriangleHelpers.GetMaterialAt(list, -1, "test"));
        Assert.Throws<InvalidDataException>(() => RenderWareTriangleHelpers.GetMaterialAt(list, 1, "test"));
    }

    [Fact]
    public void TransformNormal_IdentityRotationAndZeroNormals()
    {
        // Identity preserves unit normal and normalizes non-unit normal
        Vector3 identityUnit = RenderWareTriangleHelpers.TransformNormal(new Vector3(0f, 1f, 0f), Matrix.Identity);
        Assert.Equal(0f, identityUnit.X, 4);
        Assert.Equal(1f, identityUnit.Y, 4);
        Assert.Equal(0f, identityUnit.Z, 4);

        Vector3 identityScaled = RenderWareTriangleHelpers.TransformNormal(new Vector3(0f, 3f, 0f), Matrix.Identity);
        Assert.Equal(0f, identityScaled.X, 4);
        Assert.Equal(1f, identityScaled.Y, 4);
        Assert.Equal(0f, identityScaled.Z, 4);

        // 90-degree rotation around Y with translation rotates (1, 0, 0) -> (0, 0, -1) and ignores translation
        Matrix rotY90WithTranslation = Matrix.RotationY(MathUtil.PiOverTwo) * Matrix.Translation(10f, -20f, 30f);
        Vector3 rotatedY = RenderWareTriangleHelpers.TransformNormal(new Vector3(1f, 0f, 0f), rotY90WithTranslation);
        Assert.Equal(0f, rotatedY.X, 4);
        Assert.Equal(0f, rotatedY.Y, 4);
        Assert.Equal(-1f, rotatedY.Z, 4);

        // 90-degree rotation around Z with uniform scale rotates (1, 0, 0) -> (0, 1, 0) and normalizes
        Matrix rotZ90Scaled = Matrix.Scaling(2f) * Matrix.RotationZ(MathUtil.PiOverTwo);
        Vector3 rotatedZ = RenderWareTriangleHelpers.TransformNormal(new Vector3(1f, 0f, 0f), rotZ90Scaled);
        Assert.Equal(0f, rotatedZ.X, 4);
        Assert.Equal(1f, rotatedZ.Y, 4);
        Assert.Equal(0f, rotatedZ.Z, 4);

        // Zero normal stays zero under rotation/translation
        Assert.Equal(Vector3.Zero, RenderWareTriangleHelpers.TransformNormal(Vector3.Zero, rotY90WithTranslation));

        // Zero-scale matrix or non-finite normal returns Vector3.Zero instead of NaN
        Assert.Equal(Vector3.Zero, RenderWareTriangleHelpers.TransformNormal(new Vector3(1f, 0f, 0f), Matrix.Scaling(0f)));
        Assert.Equal(Vector3.Zero, RenderWareTriangleHelpers.TransformNormal(new Vector3(float.NaN, 1f, 0f), Matrix.Identity));
    }

    [Fact]
    public void DecodePS2NativeGeometry_TransformsNormalsInLinearAndVec4Loops()
    {
        Matrix rotZ90 = Matrix.RotationZ(MathUtil.PiOverTwo) * Matrix.Translation(5f, 6f, 7f);

        // Linear path (vec4vertices.Count == 0)
        var linearNative = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));
        linearNative.Batches =
        [
            new Batch
            {
                Clusters =
                [
                    new Cluster<Vertex3>(
                        new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V3_32 } },
                        [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)]),
                    new Cluster<Vertex3>(
                        new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V3_8 } },
                        [new Vertex3(1f, 0f, 0f), new Vertex3(0f, 0f, 0f), new Vertex3(0f, 1f, 0f)]),
                ]
            }
        ];

        var vertexListG = new List<Vector3>();
        var triangleList = new List<PickingTriangle>();
        int offset = 0;
        var linearVerts = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(linearNative, rotZ90, vertexListG, triangleList, ref offset);

        Assert.Equal(3, linearVerts.Count);
        Assert.Equal(0f, linearVerts[0].Normal.X, 4);
        Assert.Equal(1f, linearVerts[0].Normal.Y, 4);
        Assert.Equal(0f, linearVerts[0].Normal.Z, 4);
        Assert.Equal(Vector3.Zero, linearVerts[1].Normal);
        Assert.Equal(-1f, linearVerts[2].Normal.X, 4);
        Assert.Equal(0f, linearVerts[2].Normal.Y, 4);
        Assert.Equal(0f, linearVerts[2].Normal.Z, 4);

        // Vec4 path (vec4vertices.Count > 0)
        var vec4Native = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));
        vec4Native.Batches =
        [
            new Batch
            {
                Clusters =
                [
                    new Cluster<Vertex4>(
                        new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 } },
                        [new Vertex4(0f, 0f, 0f, 0), new Vertex4(1f, 0f, 0f, 0), new Vertex4(0f, 1f, 0f, 0)]),
                    new Cluster<Vertex3>(
                        new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V3_8 } },
                        [new Vertex3(1f, 0f, 0f), new Vertex3(0f, 0f, 0f), new Vertex3(0f, 1f, 0f)]),
                ]
            }
        ];

        var vec4Verts = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(vec4Native, rotZ90, vertexListG, triangleList, ref offset);

        Assert.Equal(3, vec4Verts.Count);
        Assert.Equal(0f, vec4Verts[0].Normal.X, 4);
        Assert.Equal(1f, vec4Verts[0].Normal.Y, 4);
        Assert.Equal(0f, vec4Verts[0].Normal.Z, 4);
        Assert.Equal(Vector3.Zero, vec4Verts[1].Normal);
        Assert.Equal(-1f, vec4Verts[2].Normal.X, 4);
        Assert.Equal(0f, vec4Verts[2].Normal.Y, 4);
        Assert.Equal(0f, vec4Verts[2].Normal.Z, 4);
    }

    [Fact]
    public void AppendBinMeshIndices_StitchesMultiStripSubsetsAndFiltersPickingPerStrip()
    {
        // Material 0: two strips [0, 1, 2] (odd length 3) and [3, 4, 5]
        // Material 1: two strips [6, 7, 8, 9] (even length 4) and [10, 11, 12]
        var mat0Meshes = new List<BinMesh>
        {
            new BinMesh { materialIndex = 0, vertexIndices = [0, 1, 2] },
            new BinMesh { materialIndex = 0, vertexIndices = [3, 4, 5] },
        };
        var mat1Meshes = new List<BinMesh>
        {
            new BinMesh { materialIndex = 1, vertexIndices = [6, 7, 8, 9] },
            new BinMesh { materialIndex = 1, vertexIndices = [10, 11, 12] },
        };

        var indexList = new List<int>();
        var triangleList = new List<PickingTriangle>();

        int mat0Start = indexList.Count;
        RenderWareTriangleHelpers.AppendBinMeshIndices(
            indexList, triangleList, mat0Start, mat0Meshes, isTriStrip: true, materialIndex: 0, triangleListOffset: 100);
        int mat0Count = indexList.Count - mat0Start;

        int mat1Start = indexList.Count;
        RenderWareTriangleHelpers.AppendBinMeshIndices(
            indexList, triangleList, mat1Start, mat1Meshes, isTriStrip: true, materialIndex: 1, triangleListOffset: 100);
        int mat1Count = indexList.Count - mat1Start;

        // Material 0 subset: [0, 1, 2] + odd bridge [2, 2, 3] + [3, 4, 5]
        Assert.Equal([0, 1, 2, 2, 2, 3, 3, 4, 5], indexList.GetRange(mat0Start, mat0Count));
        // Material 1 subset: starts fresh without bridging from Material 0: [6, 7, 8, 9] + even bridge [9, 10] + [10, 11, 12]
        Assert.Equal([6, 7, 8, 9, 9, 10, 10, 11, 12], indexList.GetRange(mat1Start, mat1Count));

        // Picking triangles: exactly 5 real triangles (1 + 1 from mat 0, 2 + 1 from mat 1), zero cross-boundary phantoms
        Assert.Equal(5, triangleList.Count);
        Assert.Equal(new PickingTriangle(0, 100, 101, 102), triangleList[0]);
        Assert.Equal(new PickingTriangle(0, 103, 104, 105), triangleList[1]);
        Assert.Equal(new PickingTriangle(1, 106, 107, 108), triangleList[2]);
        Assert.Equal(new PickingTriangle(1, 108, 107, 109), triangleList[3]);
        Assert.Equal(new PickingTriangle(1, 110, 111, 112), triangleList[4]);
    }

    [Fact]
    public void AppendNonDegenerateStripTriangles_Retains32BitIndicesAndSkipsOutOfRangeInt32Indices()
    {
        var positions = new List<Vector3>
        {
            new Vector3(0, 0, 0),
            new Vector3(1, 0, 0),
            new Vector3(0, 1, 0),
            new Vector3(1, 1, 0),
        };

        // Negative offset makes index 0 -> -1 (skip first triangle), while second triangle uses (1, 2, 3) -> (0, 1, 2)
        var negativeTriangles = new List<PickingTriangle>();
        RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
            negativeTriangles, positions, startIndex: 0, vertexCount: 4, indexOffset: -1, materialIndex: 2);
        Assert.Single(negativeTriangles);
        Assert.Equal(new PickingTriangle(2, 1, 0, 2), negativeTriangles[0]);

        // Offset past 65,535 retains both triangles without dropping
        var highOffsetTriangles = new List<PickingTriangle>();
        RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
            highOffsetTriangles, positions, startIndex: 0, vertexCount: 4, indexOffset: ushort.MaxValue - 2, materialIndex: 4);
        Assert.Equal(2, highOffsetTriangles.Count);
        Assert.Equal(new PickingTriangle(4, 65533, 65534, 65535), highOffsetTriangles[0]);
        Assert.Equal(new PickingTriangle(4, 65535, 65534, 65536), highOffsetTriangles[1]);

        // Overflow offset past int.MaxValue skips second triangle while keeping first
        var overflowTriangles = new List<PickingTriangle>();
        RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
            overflowTriangles, positions, startIndex: 0, vertexCount: 4, indexOffset: int.MaxValue - 2, materialIndex: 4);
        Assert.Single(overflowTriangles);
        Assert.Equal(new PickingTriangle(4, int.MaxValue - 2, int.MaxValue - 1, int.MaxValue), overflowTriangles[0]);
    }

    [Fact]
    public void RenderWareModelFile_PartialBuildFailure_DisposesPartialMeshesAndUnregistersFromMeshRegistry()
    {
        var meshRegistry = new HashSet<SharpMesh>();
        var partialMesh1 = new SharpMesh();
        var partialMesh2 = new SharpMesh();
        RenderWareModelFile failedModel = null;

        var ex = Assert.Throws<InvalidDataException>(() =>
        {
            _ = new RenderWareModelFile(
                device: null,
                rwSectionArray: Array.Empty<RWSection>(),
                textureProvider: null,
                meshRegistry: meshRegistry,
                onBuild: model =>
                {
                    failedModel = model;
                    model.AddToMeshList(partialMesh1);
                    model.AddToMeshList(partialMesh2);
                    Assert.Equal(2, meshRegistry.Count);
                    throw new InvalidDataException("Simulated partial build failure");
                });
        });

        Assert.Equal("Simulated partial build failure", ex.Message);
        Assert.Empty(meshRegistry);
        Assert.NotNull(failedModel);
        Assert.Empty(failedModel.meshList);
        Assert.Empty(failedModel.atomicBounds);
    }

    [Fact]
    public void RenderWareModelFile_PublicConstructorFailure_RethrowsAndLeavesMeshRegistryEmpty()
    {
        var meshRegistry = new HashSet<SharpMesh>();
        var materialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        materialList.materialList = Array.Empty<Material_0007>();
        var planeSector = (PlaneSector_000A)RuntimeHelpers.GetUninitializedObject(typeof(PlaneSector_000A));
        planeSector.leftSection = null;
        planeSector.rightSection = null;

        var malformedWorld = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = materialList,
            firstWorldChunk = planeSector
        };

        Assert.Throws<InvalidDataException>(() =>
            new RenderWareModelFile(null, [malformedWorld], meshRegistry: meshRegistry));
        Assert.Empty(meshRegistry);
    }

    [Fact]
    public void AddNativeData_EmptyBinMesh_PreservesNullSlotAndAtomicBoundsAlignment()
    {
        var material = new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>()));
        var materialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        materialList.materialList = [material];

        var emptyBinMesh = new BinMeshPLG_050E
        {
            numMeshes = 0,
            binMeshList = Array.Empty<BinMesh>()
        };
        var emptyGeoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        emptyGeoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE;
        var emptyGeometry = new Geometry_000F(materialList, emptyGeoStruct, new Extension_0003([emptyBinMesh]));

        var nativeDataGc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS)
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
                            numIndices = 3,
                            indices = [[0], [1], [2]]
                        }
                    ]
                }
            ]
        };
        var nativeStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        nativeStruct.nativeDataType = NativeDataType.GameCube;
        nativeStruct.nativeData = nativeDataGc;
        var nativePlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        nativePlg.nativeDataStruct = nativeStruct;
        var nonEmptyBinMesh = new BinMeshPLG_050E
        {
            numMeshes = 1,
            binMeshList = [new BinMesh { materialIndex = 0, indexCount = 3 }]
        };
        var nonEmptyGeoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        nonEmptyGeoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE;
        var nonEmptyGeometry = new Geometry_000F(materialList, nonEmptyGeoStruct, new Extension_0003([nonEmptyBinMesh, nativePlg]));

        var trailingEmptyGeometry = new Geometry_000F(materialList, emptyGeoStruct, new Extension_0003([emptyBinMesh]));

        var geometryList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geometryList.geometryList = [emptyGeometry, nonEmptyGeometry, trailingEmptyGeometry];

        static Atomic_0014 CreateAtomic(int frameIndex, int geometryIndex)
        {
            var atomicStruct = (AtomicStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicStruct_0001));
            atomicStruct.frameIndex = frameIndex;
            atomicStruct.geometryIndex = geometryIndex;
            var atomic = (Atomic_0014)RuntimeHelpers.GetUninitializedObject(typeof(Atomic_0014));
            atomic.atomicStruct = atomicStruct;
            return atomic;
        }

        var clump = new Clump_0010(
            frameList: null,
            geometryList: geometryList,
            atomicList: [CreateAtomic(0, 0), CreateAtomic(0, 1), CreateAtomic(0, 2)],
            clumpExtension: new Extension_0003(Array.Empty<RWSection>()));

        using var model = new RenderWareModelFile(device: null, [clump]);

        Assert.True(model.isNativeData);
        Assert.Equal(3, model.meshList.Count);
        Assert.Equal(3, model.atomicBounds.Count);

        Assert.Null(model.meshList[0]);
        Assert.False(model.atomicBounds[0].HasGeometry);
        Assert.Equal(0, model.atomicBounds[0].TriangleStart);
        Assert.Equal(0, model.atomicBounds[0].TriangleCount);

        Assert.Null(model.meshList[1]);
        Assert.True(model.atomicBounds[1].HasGeometry);
        Assert.Equal(0, model.atomicBounds[1].TriangleStart);
        Assert.Equal(1, model.atomicBounds[1].TriangleCount);

        Assert.Null(model.meshList[2]);
        Assert.False(model.atomicBounds[2].HasGeometry);
        Assert.Equal(1, model.atomicBounds[2].TriangleStart);
        Assert.Equal(0, model.atomicBounds[2].TriangleCount);

        Assert.Equal(3, model.vertexListG.Count);
        Assert.Single(model.triangleList);
    }

    [Fact]
    public void AddGameCubeNativeData_MultipleMaterialIndices_PreservesPickingTriangleMaterialIndices()
    {
        var materials = new List<Material_0007>
        {
            new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
            new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
            new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
            new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
        };

        var nativeDataGc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [
                        new Vertex3(0f, 0f, 0f),
                        new Vertex3(1f, 0f, 0f),
                        new Vertex3(0f, 1f, 0f),
                        new Vertex3(1f, 1f, 0f),
                        new Vertex3(2f, 0f, 0f),
                        new Vertex3(2f, 1f, 0f),
                        new Vertex3(3f, 0f, 0f),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_POS)
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 2,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[0], [1], [2]]
                        }
                    ]
                },
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 4,
                            indices = [[1], [2], [3], [4]]
                        }
                    ]
                },
                new TriangleDeclaration
                {
                    MaterialIndex = 3,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[4], [5], [6]]
                        }
                    ]
                }
            ]
        };

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE;
        var materialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        materialList.materialList = materials.ToArray();
        var geometry = new Geometry_000F(materialList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));

        using var model = new RenderWareModelFile(device: null, Array.Empty<RWSection>());
        model.AddGameCubeNativeData(
            device: null,
            extension: geometry.geometryExtension,
            MaterialStream: materials,
            transformMatrix: Matrix.Identity,
            n: nativeDataGc,
            geo: geometry);

        Assert.Single(model.meshList);
        Assert.Single(model.atomicBounds);
        Assert.True(model.atomicBounds[0].HasGeometry);
        Assert.Equal(4, model.atomicBounds[0].TriangleCount);

        Assert.Equal(4, model.triangleList.Count);
        Assert.Equal(2, model.triangleList[0].MaterialIndex);
        Assert.Equal(0, model.triangleList[1].MaterialIndex);
        Assert.Equal(0, model.triangleList[2].MaterialIndex);
        Assert.Equal(3, model.triangleList[3].MaterialIndex);
    }

    private static void SetSectionIdentifier(RWSection section, Section identifier) =>
        typeof(RWSection).GetProperty(nameof(RWSection.sectionIdentifier))!.SetValue(section, identifier);

    [Fact]
    public void AddGameCubeNativeData_MultiStripReuseWithNonIdentityTransform_PreservesGeometryNormalsColorsAndBounds()
    {
        Matrix transform = Matrix.Scaling(2f)
            * Matrix.RotationZ(MathUtil.PiOverTwo)
            * Matrix.Translation(10f, -5f, 3f);

        var materials = new List<Material_0007>
        {
            new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
            new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
        };

        // Include duplicate POS/NRM sections to verify duplicate attribute concatenation fallback.
        var nativeDataGc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(
                    [new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_NRM),
                new VertexAttribute<RenderWareFile.Color>(
                    [new RenderWareFile.Color(10, 20, 30, 255), new RenderWareFile.Color(40, 50, 60, 200), new RenderWareFile.Color(70, 80, 90, 150)],
                    rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(
                    [new Vertex2(0.1f, 0.2f), new Vertex2(0.3f, 0.4f), new Vertex2(0.5f, 0.6f)],
                    rwGCNVertexAttribute.rwGCNVA_TEX0),
                new VertexAttribute<Vertex2>(
                    [new Vertex2(0.7f, 0.8f), new Vertex2(0.9f, 1.0f), new Vertex2(0.25f, 0.75f)],
                    rwGCNVertexAttribute.rwGCNVA_TEX1),
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 1f, 0f), new Vertex3(1f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 0f, 1f), new Vertex3(0f, 0f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_NRM),
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 1,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[0, 0, 0, 0, 0], [1, 1, 1, 1, 1], [2, 2, 2, 2, 2]]
                        },
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [3, 3, 0, 0, 0]]
                        }
                    ]
                },
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 4,
                            indices = [[0, 0, 0, 0, 0], [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [3, 3, 2, 2, 2]]
                        }
                    ]
                }
            ]
        };

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE | GeometryFlags.rpGEOMETRYPRELIT | GeometryFlags.rpGEOMETRYLIGHTS;
        var materialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        materialList.materialList = materials.ToArray();
        var geometry = new Geometry_000F(materialList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));

        using var model = new RenderWareModelFile(device: null, Array.Empty<RWSection>());
        model.AddGameCubeNativeData(null, geometry.geometryExtension, materials, transform, nativeDataGc, geometry);

        // Material 1 has 2 strips of length 3 -> odd bridge adds 3 vertices: 3 + 3 + 3 = 9 vertices.
        // Material 0 has 1 strip of length 4 -> 4 vertices. Total = 13 vertices.
        Assert.Single(model.meshList);
        Assert.Null(model.meshList[0]);
        Assert.Equal(13, model.vertexListG.Count);
        Assert.Equal(4, model.triangleList.Count);

        Vector3 expectedP0 = Vector3.TransformCoordinate(new Vector3(0f, 0f, 0f), transform);
        Vector3 expectedP1 = Vector3.TransformCoordinate(new Vector3(1f, 0f, 0f), transform);
        Vector3 expectedP2 = Vector3.TransformCoordinate(new Vector3(0f, 1f, 0f), transform);
        Vector3 expectedP3 = Vector3.TransformCoordinate(new Vector3(1f, 1f, 0f), transform);

        Assert.Equal(expectedP0, model.vertexListG[0]);
        Assert.Equal(expectedP1, model.vertexListG[1]);
        Assert.Equal(expectedP2, model.vertexListG[2]);
        Assert.Equal(expectedP3, model.vertexListG[8]);

        Assert.Equal(new PickingTriangle(1, 0, 1, 2), model.triangleList[0]);
        Assert.Equal(new PickingTriangle(1, 6, 7, 8), model.triangleList[1]);
        Assert.Equal(new PickingTriangle(0, 9, 10, 11), model.triangleList[2]);
        Assert.Equal(new PickingTriangle(0, 11, 10, 12), model.triangleList[3]);

        Assert.Single(model.atomicBounds);
        Assert.True(model.atomicBounds[0].HasGeometry);
        Assert.Equal(0, model.atomicBounds[0].TriangleStart);
        Assert.Equal(4, model.atomicBounds[0].TriangleCount);
        BoundingBox expectedBox = BoundingBox.FromPoints([expectedP0, expectedP1, expectedP2, expectedP3]);
        Assert.Equal(expectedBox.Minimum, model.atomicBounds[0].BoundingBox.Minimum);
        Assert.Equal(expectedBox.Maximum, model.atomicBounds[0].BoundingBox.Maximum);

        // Verify full GPU vertex decode helper matches positions/triangles and produces exact normals, colors, and UVs.
        var gpuPositions = new List<Vector3>();
        var gpuTriangles = new List<PickingTriangle>();
        int offset = 0;
        var gpuVertices = RenderWareNativeDataDecoder.DecodeGameCubeNativeVertices(
            nativeDataGc,
            transform,
            gpuPositions,
            gpuTriangles,
            ref offset,
            out var subsets,
            out bool hasLightmapCoords);

        Assert.True(hasLightmapCoords);
        Assert.Equal(13, offset);
        Assert.Equal(model.vertexListG, gpuPositions);
        Assert.Equal(model.triangleList, gpuTriangles);
        Assert.Equal(2, subsets.Count);
        Assert.Equal((1, 0, 9), subsets[0]);
        Assert.Equal((0, 9, 4), subsets[1]);

        Vector3 expectedN0 = RenderWareTriangleHelpers.TransformNormal(new Vector3(1f, 0f, 0f), transform);
        Vector3 expectedN1 = RenderWareTriangleHelpers.TransformNormal(new Vector3(0f, 1f, 0f), transform);
        Vector3 expectedN2 = RenderWareTriangleHelpers.TransformNormal(new Vector3(0f, 0f, 1f), transform);

        Assert.Equal(expectedN0.X, gpuVertices[0].Normal.X, 4);
        Assert.Equal(expectedN0.Y, gpuVertices[0].Normal.Y, 4);
        Assert.Equal(expectedN0.Z, gpuVertices[0].Normal.Z, 4);
        Assert.Equal(expectedN1.X, gpuVertices[1].Normal.X, 4);
        Assert.Equal(expectedN1.Y, gpuVertices[1].Normal.Y, 4);
        Assert.Equal(expectedN1.Z, gpuVertices[1].Normal.Z, 4);
        Assert.Equal(expectedN2.X, gpuVertices[2].Normal.X, 4);
        Assert.Equal(expectedN2.Y, gpuVertices[2].Normal.Y, 4);
        Assert.Equal(expectedN2.Z, gpuVertices[2].Normal.Z, 4);
        Assert.Equal(Vector3.Zero, gpuVertices[8].Normal);

        Assert.Equal(new SharpDX.Color(10, 20, 30, 255), gpuVertices[0].Color);
        Assert.Equal(new SharpDX.Color(40, 50, 60, 200), gpuVertices[1].Color);
        Assert.Equal(new Vector2(0.1f, 0.2f), gpuVertices[0].TextureCoordinate);
        Assert.Equal(new Vector2(0.7f, 0.8f), gpuVertices[0].TextureCoordinate2);
    }

    [Fact]
    public void AddGameCubeNativeData_DeviceNull_StillValidatesMaterialBounds()
    {
        var materials = new List<Material_0007>
        {
            new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
        };

        var nativeDataGc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS)
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 5,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[0], [1], [2]]
                        }
                    ]
                }
            ]
        };

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE;
        var materialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        materialList.materialList = materials.ToArray();
        var geometry = new Geometry_000F(materialList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));

        using var model = new RenderWareModelFile(device: null, Array.Empty<RWSection>());
        Assert.Throws<InvalidDataException>(() =>
            model.AddGameCubeNativeData(null, geometry.geometryExtension, materials, Matrix.Identity, nativeDataGc, geometry));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void AddGameCubeNativeData_HeadlessDecode_AvoidsGpuVertexAndAttributeCopyAllocations()
    {
        const int uniqueVertices = 4_000;
        const int reuse = 3;
        const int stripLen = 64;
        int stripCount = (uniqueVertices * reuse) / stripLen;

        var positions = new Vertex3[uniqueVertices];
        var normals = new Vertex3[uniqueVertices];
        var colors = new RenderWareFile.Color[uniqueVertices];
        var uvs = new Vertex2[uniqueVertices];
        for (int i = 0; i < uniqueVertices; i++)
        {
            positions[i] = new Vertex3(i * 0.1f, (i % 97) * 0.2f, (i % 41) * 0.3f);
            normals[i] = new Vertex3(0f, 1f, 0f);
            colors[i] = new RenderWareFile.Color(255, 255, 255, 255);
            uvs[i] = new Vertex2(0.5f, 0.5f);
        }

        var strips = new List<TriangleStrip>(stripCount);
        int cursor = 0;
        for (int s = 0; s < stripCount; s++)
        {
            var indices = new List<ushort[]>(stripLen);
            for (int k = 0; k < stripLen; k++)
            {
                ushort idx = (ushort)(cursor++ % uniqueVertices);
                indices.Add([idx, idx, idx, idx]);
            }
            strips.Add(new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, numIndices = stripLen, indices = indices });
        }

        var gc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(positions, rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(normals, rwGCNVertexAttribute.rwGCNVA_NRM),
                new VertexAttribute<RenderWareFile.Color>(colors, rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(uvs, rwGCNVertexAttribute.rwGCNVA_TEX0),
            ],
            displayList = [new TriangleDeclaration { MaterialIndex = 0, strips = strips }]
        };

        var materials = new List<Material_0007>
        {
            new(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
        };
        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE;
        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList = materials.ToArray();
        var geo = new Geometry_000F(matList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));

        // Warm up JIT/statics.
        using (var warm = new RenderWareModelFile(device: null, Array.Empty<RWSection>()))
            warm.AddGameCubeNativeData(null, geo.geometryExtension, materials, Matrix.RotationY(0.5f), gc, geo);

        long before = GC.GetAllocatedBytesForCurrentThread();
        using (var model = new RenderWareModelFile(device: null, Array.Empty<RWSection>()))
            model.AddGameCubeNativeData(null, geo.geometryExtension, materials, Matrix.RotationY(0.5f), gc, geo);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Without the 5 attribute list copies and GPU VertexColoredTexturedNormalized buffers (~2.4 MB previously),
        // headless decode only allocates transformedPositions, vertexListG, and triangleList (~550 KB).
        Assert.InRange(allocated, 1, 1_000_000);
    }

    [Fact]
    public void AddGeometry_DeviceNullWithPartialAttributesAndBinMeshes_PreservesFallbacksAndBounds()
    {
        Matrix transform = Matrix.RotationY(MathUtil.PiOverTwo) * Matrix.Translation(4f, 5f, 6f);

        var vertices = new[]
        {
            new Vertex3(0f, 0f, 0f),
            new Vertex3(1f, 0f, 0f),
            new Vertex3(0f, 1f, 0f),
            new Vertex3(1f, 1f, 0f),
        };
        var partialNormals = new[] { new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f) };
        var partialColors = new[] { new RenderWareFile.Color(12, 34, 56, 255), new RenderWareFile.Color(78, 90, 123, 128) };
        var partialUv1 = new[] { new Vertex2(0.1f, 0.2f), new Vertex2(0.3f, 0.4f), new Vertex2(0.5f, 0.6f) };
        var partialUv2 = new[] { new Vertex2(0.9f, 0.8f) };

        var morphTarget = new MorphTarget
        {
            hasVertices = 1,
            hasNormals = 1,
            vertices = vertices,
            normals = partialNormals,
        };

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.numVertices = vertices.Length;
        geoStruct.numTriangles = 2;
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYTRISTRIP
            | GeometryFlags.rpGEOMETRYPRELIT
            | GeometryFlags.rpGEOMETRYTEXTURED2
            | GeometryFlags.rpGEOMETRYLIGHTS;
        geoStruct.morphTargets = [morphTarget];
        geoStruct.vertexColors = partialColors;
        geoStruct.textCoords = partialUv1;
        geoStruct.textCoords2 = partialUv2;

        // Verify single-pass GPU vertex builder fallbacks directly.
        var gpuPositions = new List<Vector3>();
        var builtVertices = RenderWareGeometryBuilder.BuildGeometryVertices(geoStruct, transform, gpuPositions);

        Assert.Equal(4, builtVertices.Length);
        Assert.Equal(4, gpuPositions.Count);
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 expectedPos = Vector3.TransformCoordinate(new Vector3(vertices[i].X, vertices[i].Y, vertices[i].Z), transform);
            Assert.Equal(expectedPos, gpuPositions[i]);
            Assert.Equal(expectedPos, (Vector3)builtVertices[i].Position);
        }

        Vector3 expectedN0 = RenderWareTriangleHelpers.TransformNormal(new Vector3(1f, 0f, 0f), transform);
        Vector3 expectedN1 = RenderWareTriangleHelpers.TransformNormal(new Vector3(0f, 1f, 0f), transform);
        Assert.Equal(expectedN0.X, builtVertices[0].Normal.X, 4);
        Assert.Equal(expectedN0.Y, builtVertices[0].Normal.Y, 4);
        Assert.Equal(expectedN0.Z, builtVertices[0].Normal.Z, 4);
        Assert.Equal(expectedN1.X, builtVertices[1].Normal.X, 4);
        Assert.Equal(expectedN1.Y, builtVertices[1].Normal.Y, 4);
        Assert.Equal(expectedN1.Z, builtVertices[1].Normal.Z, 4);
        Assert.Equal(Vector3.Zero, builtVertices[2].Normal);
        Assert.Equal(Vector3.Zero, builtVertices[3].Normal);

        Assert.Equal(new SharpDX.Color(12, 34, 56, 255), builtVertices[0].Color);
        Assert.Equal(new SharpDX.Color(78, 90, 123, 128), builtVertices[1].Color);
        Assert.Equal(SharpDX.Color.White, builtVertices[2].Color);
        Assert.Equal(SharpDX.Color.White, builtVertices[3].Color);

        Assert.Equal(new Vector2(0.1f, 0.2f), builtVertices[0].TextureCoordinate);
        Assert.Equal(new Vector2(0.9f, 0.8f), builtVertices[0].TextureCoordinate2);
        Assert.Equal(new Vector2(0.3f, 0.4f), builtVertices[1].TextureCoordinate);
        Assert.Equal(new Vector2(0.3f, 0.4f), builtVertices[1].TextureCoordinate2); // UV2 falls back to UV1
        Assert.Equal(new Vector2(0.5f, 0.6f), builtVertices[2].TextureCoordinate);
        Assert.Equal(new Vector2(0.5f, 0.6f), builtVertices[2].TextureCoordinate2); // UV2 falls back to UV1
        Assert.Equal(Vector2.Zero, builtVertices[3].TextureCoordinate);
        Assert.Equal(Vector2.Zero, builtVertices[3].TextureCoordinate2);

        // Now verify full AddGeometry(device: null) with BinMeshPLG_050E and FrameList transform.
        var binMeshPlg = new BinMeshPLG_050E
        {
            numMeshes = 2,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = 3, vertexIndices = [0, 1, 2] },
                new BinMesh { materialIndex = 1, indexCount = 4, vertexIndices = [1, 2, 2, 3] }, // contains degenerate (1,2,2) and (2,2,3) -> 0 tris
                new BinMesh { materialIndex = 1, indexCount = 3, vertexIndices = [1, 3, 2] },
            ]
        };
        SetSectionIdentifier(binMeshPlg, Section.BinMeshPLG);

        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList =
        [
            new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
            new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>())),
        ];
        var geo = new Geometry_000F(matList, geoStruct, new Extension_0003([binMeshPlg]));
        var geoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geoList.geometryList = [geo];

        var frameList = new FrameList_000E(
            [
                new Frame
                {
                    rotationMatrix = new RenderWareFile.Sections.Matrix3x3
                    {
                        M11 = transform.M11, M12 = transform.M12, M13 = transform.M13,
                        M21 = transform.M21, M22 = transform.M22, M23 = transform.M23,
                        M31 = transform.M31, M32 = transform.M32, M33 = transform.M33,
                    },
                    position = new Vertex3(4f, 5f, 6f),
                }
            ],
            [new Extension_0003(Array.Empty<RWSection>())]);

        var atomicStruct = (AtomicStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicStruct_0001));
        atomicStruct.frameIndex = 0;
        atomicStruct.geometryIndex = 0;
        var atomic = (Atomic_0014)RuntimeHelpers.GetUninitializedObject(typeof(Atomic_0014));
        atomic.atomicStruct = atomicStruct;

        var clump = new Clump_0010(frameList, geoList, [atomic], new Extension_0003(Array.Empty<RWSection>()));

        using var model = new RenderWareModelFile(device: null, [clump]);

        Assert.Single(model.meshList);
        Assert.Null(model.meshList[0]);
        Assert.Equal(gpuPositions, model.vertexListG);
        Assert.Equal(2, model.triangleList.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), model.triangleList[0]);
        Assert.Equal(new PickingTriangle(1, 1, 3, 2), model.triangleList[1]);

        Assert.Single(model.atomicBounds);
        Assert.True(model.atomicBounds[0].HasGeometry);
        Assert.Equal(0, model.atomicBounds[0].TriangleStart);
        Assert.Equal(2, model.atomicBounds[0].TriangleCount);
        BoundingBox expectedBox = BoundingBox.FromPoints(gpuPositions.ToArray());
        Assert.Equal(expectedBox.Minimum, model.atomicBounds[0].BoundingBox.Minimum);
        Assert.Equal(expectedBox.Maximum, model.atomicBounds[0].BoundingBox.Maximum);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void AddGeometry_HeadlessBinMesh_AvoidsTemporaryAttributeAndIndexAllocations()
    {
        const int vertexCount = 4_000;
        const int binMeshCount = 64;
        var vertices = new Vertex3[vertexCount];
        var normals = new Vertex3[vertexCount];
        var colors = new RenderWareFile.Color[vertexCount];
        var uvs = new Vertex2[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            vertices[i] = new Vertex3(i * 0.1f, i * 0.2f, i * 0.3f);
            normals[i] = new Vertex3(0f, 1f, 0f);
            colors[i] = new RenderWareFile.Color(255, 255, 255, 255);
            uvs[i] = new Vertex2(0.5f, 0.5f);
        }

        var binMeshes = new BinMesh[binMeshCount];
        for (int b = 0; b < binMeshCount; b++)
        {
            int[] idx = new int[64];
            for (int k = 0; k < 64; k++)
                idx[k] = (b * 64 + k) % vertexCount;
            binMeshes[b] = new BinMesh { materialIndex = 0, indexCount = 64, vertexIndices = idx };
        }

        var binMeshPlg = new BinMeshPLG_050E { numMeshes = binMeshCount, binMeshList = binMeshes };
        SetSectionIdentifier(binMeshPlg, Section.BinMeshPLG);

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.numVertices = vertexCount;
        geoStruct.numTriangles = binMeshCount * 62;
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYTRISTRIP | GeometryFlags.rpGEOMETRYPRELIT | GeometryFlags.rpGEOMETRYTEXTURED2;
        geoStruct.morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }];
        geoStruct.vertexColors = colors;
        geoStruct.textCoords = uvs;
        geoStruct.textCoords2 = uvs;

        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList = [new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(Array.Empty<RWSection>()))];
        var geo = new Geometry_000F(matList, geoStruct, new Extension_0003([binMeshPlg]));
        var geoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geoList.geometryList = [geo];
        var clump = new Clump_0010(null, geoList, Array.Empty<Atomic_0014>(), new Extension_0003(Array.Empty<RWSection>()));

        using (var warm = new RenderWareModelFile(device: null, [clump]))
            Assert.Equal(vertexCount, warm.vertexListG.Count);

        long before = GC.GetAllocatedBytesForCurrentThread();
        using (var model = new RenderWareModelFile(device: null, [clump]))
            Assert.Equal(vertexCount, model.vertexListG.Count);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Headless AddGeometry skips all 5 attribute lists, LINQ/ToArray, indexList, and per-BinMesh triangle lists (~180 KB vs ~650+ KB previously).
        Assert.InRange(allocated, 1, 350_000);
    }

    [Fact]
    public void AppendBinMeshIndices_MatchesFilterHelpers()
    {
        var stripMeshes = new List<BinMesh>
        {
            new() { materialIndex = 2, vertexIndices = [0, 1, 2, 2, 3, 4, 5] },
            new() { materialIndex = 2, vertexIndices = [6, 7, 8, 9] },
        };
        var listMeshes = new List<BinMesh>
        {
            new() { materialIndex = 3, vertexIndices = [0, 1, 2, 3, 4, 5, 6] },
            new() { materialIndex = 3, vertexIndices = [7, 8, 9] },
        };

        var expectedStripTris = new List<PickingTriangle>();
        foreach (var bm in stripMeshes)
            expectedStripTris.AddRange(RenderWareTriangleHelpers.FilterTriangleStrip(bm.vertexIndices, materialIndex: 2, offset: 10));

        var expectedListTris = new List<PickingTriangle>();
        foreach (var bm in listMeshes)
            expectedListTris.AddRange(RenderWareTriangleHelpers.FilterTriangleList(bm.vertexIndices, materialIndex: 3, offset: 20));

        // Verify parity with non-null indexList and null indexList for both strip and list topologies.
        var stripIndices = new List<int>();
        var actualStripTris = new List<PickingTriangle>();
        var actualStripTrisNullIdx = new List<PickingTriangle>();
        RenderWareTriangleHelpers.AppendBinMeshIndices(stripIndices, actualStripTris, 0, stripMeshes, isTriStrip: true, materialIndex: 2, triangleListOffset: 10);
        RenderWareTriangleHelpers.AppendBinMeshIndices(null, actualStripTrisNullIdx, 0, stripMeshes, isTriStrip: true, materialIndex: 2, triangleListOffset: 10);

        Assert.Equal(expectedStripTris, actualStripTris);
        Assert.Equal(expectedStripTris, actualStripTrisNullIdx);
        Assert.NotEmpty(stripIndices);

        var listIndices = new List<int>();
        var actualListTris = new List<PickingTriangle>();
        var actualListTrisNullIdx = new List<PickingTriangle>();
        RenderWareTriangleHelpers.AppendBinMeshIndices(listIndices, actualListTris, 0, listMeshes, isTriStrip: false, materialIndex: 3, triangleListOffset: 20);
        RenderWareTriangleHelpers.AppendBinMeshIndices(null, actualListTrisNullIdx, 0, listMeshes, isTriStrip: false, materialIndex: 3, triangleListOffset: 20);

        Assert.Equal(expectedListTris, actualListTris);
        Assert.Equal(expectedListTris, actualListTrisNullIdx);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8, 9], listIndices);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void AppendBinMeshIndices_AllocatesZeroBytesIntoPresizedTargets()
    {
        var manyStrips = new List<BinMesh>(200);
        for (int s = 0; s < 200; s++)
        {
            int[] idx = new int[64];
            for (int k = 0; k < 64; k++)
                idx[k] = s * 64 + k;
            manyStrips.Add(new BinMesh { materialIndex = 0, vertexIndices = idx });
        }

        const int initialIndexCapacity = 200 * 67;
        const int initialTriangleCapacity = 200 * 62;
        var presizedIndices = new List<int>(initialIndexCapacity);
        var presizedTriangles = new List<PickingTriangle>(initialTriangleCapacity);

        AllocationAssert.ZeroBytes(
            () => RenderWareTriangleHelpers.AppendBinMeshIndices(
                presizedIndices, presizedTriangles, 0, manyStrips, isTriStrip: true, materialIndex: 0, triangleListOffset: 0),
            beforeEach: () =>
            {
                presizedIndices.Clear();
                presizedTriangles.Clear();
            });

        AllocationAssert.ZeroBytes(
            () => RenderWareTriangleHelpers.AppendBinMeshIndices(
                null, presizedTriangles, 0, manyStrips, isTriStrip: true, materialIndex: 0, triangleListOffset: 0),
            beforeEach: () => presizedTriangles.Clear());

        Assert.Equal(initialIndexCapacity, presizedIndices.Capacity);
        Assert.Equal(initialTriangleCapacity, presizedTriangles.Capacity);
        Assert.Equal(200 * 62, presizedTriangles.Count);
    }
}
