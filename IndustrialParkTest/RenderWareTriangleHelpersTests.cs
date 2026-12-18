using IndustrialPark;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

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
}
