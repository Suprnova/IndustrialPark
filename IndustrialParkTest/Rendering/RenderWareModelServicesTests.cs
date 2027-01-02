using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;
using CollTreeVersion = IndustrialPark.Models.CollisionTree.CollTreeVersion;
using RwColor = RenderWareFile.Color;

namespace IndustrialParkTest.Rendering;

[Collection("Asset reference display")]
public class RenderWareModelServicesTests
{
    private static readonly RWVersion Rw3500 = new(3, 5, 0, 0);

    private static Material_0007 CreateMaterial(string textureName = null, bool withEffects = false)
    {
        Texture_0006 tex = textureName == null
            ? null
            : new Texture_0006
            {
                textureStruct = new TextureStruct_0001(),
                diffuseTextureName = new String_0002(textureName),
                alphaTextureName = new String_0002(string.Empty),
                textureExtension = new Extension_0003()
            };

        var extSections = withEffects
            ? new RWSection[] { new MaterialEffectsPLG_0120 { value = MaterialEffectType.BumpMap } }
            : Array.Empty<RWSection>();

        return new Material_0007(
            new MaterialStruct_0001
            {
                color = new RwColor(255, 255, 255, 255),
                isTextured = tex != null ? 1 : 0,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture: tex,
            materialExtension: new Extension_0003(extSections));
    }

    private static Geometry_000F CreateTriangleGeometry(string textureName = "TEX_MAIN")
    {
        var geoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYPRELIT,
            numTriangles = 1,
            numVertices = 3,
            numMorphTargets = 1,
            vertexColors =
            [
                new RwColor(100, 120, 140, 255),
                new RwColor(100, 120, 140, 255),
                new RwColor(100, 120, 140, 255)
            ],
            triangles = [new Triangle { vertex1 = 0, vertex2 = 1, vertex3 = 2, materialIndex = 0 }],
            morphTargets =
            [
                new MorphTarget
                {
                    hasVertices = 1,
                    hasNormals = 0,
                    sphereCenter = new Vertex3(0f, 0f, 0f),
                    radius = 2f,
                    vertices =
                    [
                        new Vertex3(0f, 0f, 0f),
                        new Vertex3(1f, 0f, 0f),
                        new Vertex3(0f, 1f, 0f)
                    ]
                }
            ]
        };

        return new Geometry_000F(
            new MaterialList_0008([CreateMaterial(textureName)]),
            geoStruct,
            new Extension_0003());
    }

    private static byte[] ExportSingleClump(Geometry_000F geometry, AtomicFlags flags = AtomicFlags.Render)
    {
        var clump = new Clump_0010(
            new FrameList_000E([new Frame()], [new Extension_0003()]),
            new GeometryList_001A([geometry]),
            [new Atomic_0014 { atomicStruct = new AtomicStruct_0001(0, 0, flags), atomicExtension = new Extension_0003() }],
            new Extension_0003());

        return RenderWareModelSectionUtility.ExportSections([clump], Rw3500, treatStuffAsByteArray: false);
    }

    [Fact]
    public void RenderWareSectionMetadataService_ExtractsTexturesCollisionAndAtomicFlags()
    {
        byte[] clumpBytes = ExportSingleClump(CreateTriangleGeometry("FLOOR_TEX"), AtomicFlags.Render | AtomicFlags.CollisionTest);
        var (sections, version) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(clumpBytes, TestContext.Current.CancellationToken);

        Assert.Equal(Rw3500, version);
        Assert.Equal(["FLOOR_TEX"], RenderWareSectionMetadataService.ExtractTextureNames(sections));
        Assert.False(RenderWareSectionMetadataService.ExtractHasCollisionPLG(sections));
        Assert.False(RenderWareSectionMetadataService.ExtractIsCollisionModel(sections));
        Assert.Equal([AtomicFlags.Render | AtomicFlags.CollisionTest], RenderWareSectionMetadataService.ExtractAtomicFlags(sections));
        Assert.Equal(2, RenderWareSectionMetadataService.BuildTextureHierarchyHashes(["FLOOR_TEX"]).Length);

        byte[] updated = RenderWareSectionMetadataService.ApplyAtomicFlagsData(
            clumpBytes,
            [AtomicFlags.Render],
            TestContext.Current.CancellationToken).Data;
        var updatedSections = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(updated, TestContext.Current.CancellationToken).Sections;
        Assert.Equal([AtomicFlags.Render], RenderWareSectionMetadataService.ExtractAtomicFlags(updatedSections));
        Assert.Equal([false], RenderWareSectionMetadataService.BuildDontDrawMeshFlags([AtomicFlags.Render], 1));
    }

    [Fact]
    public void RenderWareMaterialService_AppliesMaterialsAndSynchronizesMaterialEffectsExtension()
    {
        byte[] clumpBytes = ExportSingleClump(CreateTriangleGeometry("OLD_TEX"));

        var replacement = CreateMaterial("NEW_TEX", withEffects: true);
        byte[] withEffects = RenderWareMaterialService.ApplyMaterialsData(
            clumpBytes,
            [replacement],
            TestContext.Current.CancellationToken).Data;

        var sectionsWithEffects = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(withEffects, TestContext.Current.CancellationToken).Sections;
        var clumpWithEffects = Assert.IsType<Clump_0010>(sectionsWithEffects[0]);
        Assert.Contains(clumpWithEffects.atomicList[0].atomicExtension.extensionSectionList, s => s is MaterialEffectsPLG_0120);
        Assert.Equal(["NEW_TEX"], RenderWareSectionMetadataService.ExtractTextureNames(sectionsWithEffects));

        // Removing material effects strips the atomic extension PLG.
        var plain = CreateMaterial("PLAIN_TEX", withEffects: false);
        byte[] withoutEffects = RenderWareMaterialService.ApplyMaterialsData(
            withEffects,
            [plain],
            TestContext.Current.CancellationToken).Data;

        var sectionsWithoutEffects = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(withoutEffects, TestContext.Current.CancellationToken).Sections;
        var clumpWithoutEffects = Assert.IsType<Clump_0010>(sectionsWithoutEffects[0]);
        Assert.DoesNotContain(clumpWithoutEffects.atomicList[0].atomicExtension.extensionSectionList ?? [], s => s is MaterialEffectsPLG_0120);
    }

    [Fact]
    public void RenderWareVertexColorService_TransformsStandardAndGcVertexColors()
    {
        byte[] clumpBytes = ExportSingleClump(CreateTriangleGeometry());
        byte[] recolored = RenderWareVertexColorService.ApplyVertexColorsData(
            clumpBytes,
            _ => new Vector4(1f, 0f, 0f, 1f),
            TestContext.Current.CancellationToken).Data;

        var sections = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(recolored, TestContext.Current.CancellationToken).Sections;
        var clump = Assert.IsType<Clump_0010>(sections[0]);
        foreach (var c in clump.geometryList.geometryList[0].geometryStruct.vertexColors)
        {
            Assert.Equal(255, c.R);
            Assert.Equal(0, c.G);
            Assert.Equal(0, c.B);
        }

        // Direct GC NativeData transform
        var gcColors = (VertexAttribute<RwColor>)RuntimeHelpers.GetUninitializedObject(typeof(VertexAttribute<RwColor>));
        gcColors.attr = rwGCNVertexAttribute.rwGCNVA_CLR0;
        gcColors.entries = [new RwColor(10, 20, 30, 255)];
        var gcNative = new NativeDataGC { attr = [gcColors] };
        RenderWareVertexColorService.ApplyVertexColors(gcNative, _ => new Vector4(0f, 1f, 0f, 1f));
        Assert.Equal(0, gcColors.entries[0].R);
        Assert.Equal(255, gcColors.entries[0].G);
    }

    [Fact]
    public void RenderWareCollisionTreeService_BuildsAndRemovesCollisionTreeAndEnforcesGameGuards()
    {
        byte[] clumpBytes = ExportSingleClump(CreateTriangleGeometry());

        Assert.Throws<NotSupportedException>(() =>
            RenderWareCollisionTreeService.BuildCollisionTreeData(
                clumpBytes,
                GameVersion.BFBB,
                isNativeData: false,
                ver: CollTreeVersion.COLLTREE_36,
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Throws<Exception>(() =>
            RenderWareCollisionTreeService.BuildCollisionTreeData(
                clumpBytes,
                GameVersion.BFBB,
                isNativeData: true,
                ver: CollTreeVersion.COLLTREE_31,
                cancellationToken: TestContext.Current.CancellationToken));

        byte[] built = RenderWareCollisionTreeService.BuildCollisionTreeData(
            clumpBytes,
            GameVersion.BFBB,
            isNativeData: false,
            ver: CollTreeVersion.COLLTREE_31,
            cancellationToken: TestContext.Current.CancellationToken).Data;

        var builtSections = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(built, TestContext.Current.CancellationToken).Sections;
        Assert.True(RenderWareSectionMetadataService.ExtractHasCollisionPLG(builtSections));

        byte[] removed = RenderWareCollisionTreeService.RemoveCollisionTreeData(built, TestContext.Current.CancellationToken).Data;
        var removedSections = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(removed, TestContext.Current.CancellationToken).Sections;
        Assert.False(RenderWareSectionMetadataService.ExtractHasCollisionPLG(removedSections));
    }

    [Fact]
    public void RenderWareCollisionTreeService_BuildCollisionTreeData_MalformedGeometry_ThrowsInvalidDataException()
    {
        // Case 1: Geometry with triangles but missing morphTargets
        var missingMorphsGeom = CreateTriangleGeometry();
        missingMorphsGeom.geometryStruct.numMorphTargets = 0;
        missingMorphsGeom.geometryStruct.morphTargets = [];
        byte[] missingMorphsBytes = ExportSingleClump(missingMorphsGeom);

        var missingMorphsEx31 = Assert.Throws<InvalidDataException>(() =>
            RenderWareCollisionTreeService.BuildCollisionTreeData(
                missingMorphsBytes,
                GameVersion.BFBB,
                isNativeData: false,
                ver: CollTreeVersion.COLLTREE_31,
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(missingMorphsEx31.Message));

        var missingMorphsEx36 = Assert.Throws<InvalidDataException>(() =>
            RenderWareCollisionTreeService.BuildCollisionTreeData(
                missingMorphsBytes,
                GameVersion.Incredibles,
                isNativeData: false,
                ver: CollTreeVersion.COLLTREE_36,
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(missingMorphsEx36.Message));

        // Case 2: Geometry with triangles but empty vertices
        var emptyVertsGeom = CreateTriangleGeometry();
        emptyVertsGeom.geometryStruct.numVertices = 0;
        emptyVertsGeom.geometryStruct.vertexColors = [];
        emptyVertsGeom.geometryStruct.morphTargets[0].hasVertices = 0;
        emptyVertsGeom.geometryStruct.morphTargets[0].vertices = [];
        byte[] emptyVertsBytes = ExportSingleClump(emptyVertsGeom);

        var emptyVertsEx = Assert.Throws<InvalidDataException>(() =>
            RenderWareCollisionTreeService.BuildCollisionTreeData(
                emptyVertsBytes,
                GameVersion.Incredibles,
                isNativeData: false,
                ver: CollTreeVersion.COLLTREE_36,
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(emptyVertsEx.Message));

        // Case 3: Geometry with out-of-range triangle vertex index
        var oobIndexGeom = CreateTriangleGeometry();
        oobIndexGeom.geometryStruct.triangles = [new Triangle { vertex1 = 0, vertex2 = 1, vertex3 = 10, materialIndex = 0 }];
        byte[] oobIndexBytes = ExportSingleClump(oobIndexGeom);

        var oobIndexEx = Assert.Throws<InvalidDataException>(() =>
            RenderWareCollisionTreeService.BuildCollisionTreeData(
                oobIndexBytes,
                GameVersion.BFBB,
                isNativeData: false,
                ver: CollTreeVersion.COLLTREE_31,
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(oobIndexEx.Message));
    }

    [Fact]
    public void RenderWareCollisionTreeService_BuildCollisionTree_MalformedAtomicSector_ThrowsInvalidDataException()
    {
        static AtomicSector_0009 MakeAtomic(Vertex3[] vertices, Triangle[] triangles)
        {
            var atomicStruct = (AtomicSectorStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSectorStruct_0001));
            atomicStruct.vertexArray = vertices;
            atomicStruct.triangleArray = triangles;
            return new AtomicSector_0009
            {
                atomicSectorStruct = atomicStruct,
                atomicSectorExtension = new Extension_0003([]),
            };
        }

        var validVerts = new Vertex3[] { new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f) };
        var validTris = new[] { new Triangle(0, 0, 1, 2) };

        // Null vertexArray
        var nullVertsAtomic = MakeAtomic(null, validTris);
        Assert.Throws<InvalidDataException>(() =>
            RenderWareCollisionTreeService.BuildCollisionTree(
                CollTreeVersion.COLLTREE_31,
                nullVertsAtomic,
                TestContext.Current.CancellationToken));

        // Empty vertexArray
        var emptyVertsAtomic = MakeAtomic([], validTris);
        Assert.Throws<InvalidDataException>(() =>
            RenderWareCollisionTreeService.BuildCollisionTree(
                CollTreeVersion.COLLTREE_36,
                emptyVertsAtomic,
                TestContext.Current.CancellationToken));

        // Out-of-range triangle index inside a PlaneSector
        var oobAtomic = MakeAtomic(validVerts, [new Triangle(0, 0, 1, 12)]);
        var plane = (PlaneSector_000A)RuntimeHelpers.GetUninitializedObject(typeof(PlaneSector_000A));
        plane.leftSection = oobAtomic;
        plane.rightSection = null;

        var oobEx = Assert.Throws<InvalidDataException>(() =>
            RenderWareCollisionTreeService.BuildCollisionTree(
                CollTreeVersion.COLLTREE_31,
                plane,
                TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(oobEx.Message));

        // Empty triangleArray with null vertexArray should be skipped cleanly
        var emptyTrisAtomic = MakeAtomic(null, []);
        RenderWareCollisionTreeService.BuildCollisionTree(
            CollTreeVersion.COLLTREE_31,
            emptyTrisAtomic,
            TestContext.Current.CancellationToken);
        Assert.Empty(emptyTrisAtomic.atomicSectorExtension.extensionSectionList);
    }

    [Fact]
    public void RenderWareGeometryTransformService_ScalesAndRotatesClumpVertices()
    {
        byte[] clumpBytes = ExportSingleClump(CreateTriangleGeometry());

        byte[] scaledBytes = RenderWareGeometryTransformService.ApplyScaleData(
            clumpBytes,
            new Vector3(2f, 3f, 4f),
            TestContext.Current.CancellationToken).Data;

        var scaledSections = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(scaledBytes, TestContext.Current.CancellationToken).Sections;
        var scaledVerts = Assert.IsType<Clump_0010>(scaledSections[0]).geometryList.geometryList[0].geometryStruct.morphTargets[0].vertices;
        Assert.Equal(2f, scaledVerts[1].X, precision: 3);
        Assert.Equal(3f, scaledVerts[2].Y, precision: 3);

        byte[] rotatedBytes = RenderWareGeometryTransformService.ApplyRotationData(
            clumpBytes,
            MathF.PI / 2f,
            0f,
            0f,
            TestContext.Current.CancellationToken).Data;

        var rotatedSections = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(rotatedBytes, TestContext.Current.CancellationToken).Sections;
        var rotatedVerts = Assert.IsType<Clump_0010>(rotatedSections[0]).geometryList.geometryList[0].geometryStruct.morphTargets[0].vertices;
        Assert.Equal(3, rotatedVerts.Length);
    }

    private static Func<float, float, float, Vertex3> CreateMatrixDelegate(Matrix matrix) =>
        (x, y, z) =>
        {
            var vector = Vector3.Transform(new Vector3(x, y, z), matrix);
            return new Vertex3(vector.X, vector.Y, vector.Z);
        };

    private static Geometry_000F CreateMorphGeometry(Vertex3[][] morphVertexSets, bool[] hasVerticesFlags = null)
    {
        var morphTargets = new MorphTarget[morphVertexSets.Length];
        for (int i = 0; i < morphVertexSets.Length; i++)
        {
            bool hasVerts = hasVerticesFlags == null ? true : hasVerticesFlags[i];
            Vertex3[] verts = morphVertexSets[i] == null ? null : (Vertex3[])morphVertexSets[i].Clone();
            morphTargets[i] = new MorphTarget
            {
                hasVertices = hasVerts ? 1 : 0,
                hasNormals = 0,
                sphereCenter = new Vertex3(9f, 8f, 7f),
                radius = 42f,
                vertices = verts
            };
        }

        var geoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
            numTriangles = 0,
            numVertices = morphVertexSets.Length > 0 && morphVertexSets[0] != null ? morphVertexSets[0].Length : 0,
            numMorphTargets = morphTargets.Length,
            sphereCenterX = 11f,
            sphereCenterY = 12f,
            sphereCenterZ = 13f,
            sphereRadius = 14f,
            triangles = [],
            morphTargets = morphTargets
        };

        return new Geometry_000F(
            new MaterialList_0008([CreateMaterial()]),
            geoStruct,
            new Extension_0003());
    }

    private static NativeDataPLG_0510 CreateGameCubeNativeData(params Vertex3[][] posAttributeSets)
    {
        var attrs = new VertexAttribute[posAttributeSets.Length];
        for (int i = 0; i < posAttributeSets.Length; i++)
        {
            attrs[i] = new VertexAttribute<Vertex3>(
                (Vertex3[])posAttributeSets[i].Clone(),
                rwGCNVertexAttribute.rwGCNVA_POS);
        }

        var nativeStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        nativeStruct.nativeDataType = NativeDataType.GameCube;
        nativeStruct.nativeData = new NativeDataGC { attr = attrs };

        var plg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        plg.nativeDataStruct = nativeStruct;
        return plg;
    }

    private static Geometry_000F CreateGameCubeNativeGeometry(params Vertex3[][] posAttributeSets)
    {
        var geoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYNATIVE,
            sphereCenterX = 3f,
            sphereCenterY = 4f,
            sphereCenterZ = 5f,
            sphereRadius = 6f
        };

        return new Geometry_000F(
            new MaterialList_0008([CreateMaterial()]),
            geoStruct,
            new Extension_0003([CreateGameCubeNativeData(posAttributeSets)]));
    }

    private static AtomicSector_0009 CreateNonNativeAtomicSector(Vertex3[] vertices)
    {
        return new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                boxMinimum = new Vertex3(-10f, -20f, -30f),
                boxMaximum = new Vertex3(10f, 20f, 30f),
                vertexArray = vertices == null ? null : (Vertex3[])vertices.Clone()
            },
            atomicSectorExtension = new Extension_0003([])
        };
    }

    private static AtomicSector_0009 CreateGameCubeNativeAtomicSector(params Vertex3[][] posAttributeSets)
    {
        var atomicStruct = new AtomicSectorStruct_0001
        {
            boxMinimum = new Vertex3(-10f, -20f, -30f),
            boxMaximum = new Vertex3(10f, 20f, 30f)
        };
        typeof(AtomicSectorStruct_0001).GetProperty(nameof(AtomicSectorStruct_0001.isNativeData))!
            .SetValue(atomicStruct, true);

        return new AtomicSector_0009
        {
            atomicSectorStruct = atomicStruct,
            atomicSectorExtension = new Extension_0003([CreateGameCubeNativeData(posAttributeSets)])
        };
    }

    [Fact]
    public void RenderWareGeometryTransformService_MatrixOverloads_MatchDelegateOverloads()
    {
        Matrix matrix = Matrix.Scaling(new Vector3(1.5f, 2.25f, 0.75f)) * Matrix.RotationYawPitchRoll(0.7f, -0.4f, 0.3f);
        var transformDelegate = CreateMatrixDelegate(matrix);

        Vertex3[] meshA =
        [
            new Vertex3(-3.5f, 1.25f, 4.0f),
            new Vertex3(2.0f, -5.5f, 1.75f),
            new Vertex3(6.25f, 3.0f, -2.5f),
            new Vertex3(-1.0f, -2.0f, -3.0f),
            new Vertex3(0.5f, 7.5f, 8.25f)
        ];
        Vertex3[] meshB =
        [
            new Vertex3(10.0f, -1.5f, 2.25f),
            new Vertex3(-4.25f, 6.0f, -7.5f),
            new Vertex3(0.0f, 0.25f, 3.5f)
        ];

        // 1. Single-morph Geometry_000F
        Geometry_000F singleExpected = CreateMorphGeometry([meshA]);
        Geometry_000F singleActual = CreateMorphGeometry([meshA]);
        RenderWareGeometryTransformService.ApplyTransformation(transformDelegate, singleExpected);
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, singleActual);
        AssertGeometryEquivalent(singleExpected, singleActual);

        // 2. Multi-morph Geometry_000F (including an empty morph target)
        Geometry_000F multiExpected = CreateMorphGeometry([meshA, [], meshB], [true, false, true]);
        Geometry_000F multiActual = CreateMorphGeometry([meshA, [], meshB], [true, false, true]);
        RenderWareGeometryTransformService.ApplyTransformation(transformDelegate, multiExpected);
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, multiActual);
        AssertGeometryEquivalent(multiExpected, multiActual);

        // 3. GameCube native Geometry_000F
        Geometry_000F gcGeoExpected = CreateGameCubeNativeGeometry(meshA, meshB);
        Geometry_000F gcGeoActual = CreateGameCubeNativeGeometry(meshA, meshB);
        RenderWareGeometryTransformService.ApplyTransformation(transformDelegate, gcGeoExpected);
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, gcGeoActual);
        Assert.Equal(gcGeoExpected.geometryStruct.sphereCenterX, gcGeoActual.geometryStruct.sphereCenterX);
        Assert.Equal(gcGeoExpected.geometryStruct.sphereCenterY, gcGeoActual.geometryStruct.sphereCenterY);
        Assert.Equal(gcGeoExpected.geometryStruct.sphereCenterZ, gcGeoActual.geometryStruct.sphereCenterZ);
        Assert.Equal(gcGeoExpected.geometryStruct.sphereRadius, gcGeoActual.geometryStruct.sphereRadius);
        var expectedGcGeoAttrs = ((NativeDataPLG_0510)gcGeoExpected.geometryExtension.extensionSectionList[0]).nativeDataStruct.nativeData.attr;
        var actualGcGeoAttrs = ((NativeDataPLG_0510)gcGeoActual.geometryExtension.extensionSectionList[0]).nativeDataStruct.nativeData.attr;
        for (int i = 0; i < expectedGcGeoAttrs.Length; i++)
            Assert.Equal(((VertexAttribute<Vertex3>)expectedGcGeoAttrs[i]).entries, ((VertexAttribute<Vertex3>)actualGcGeoAttrs[i]).entries);

        // 4. Non-native AtomicSector_0009 and PlaneSector_000A
        AtomicSector_0009 atomicExpected = CreateNonNativeAtomicSector(meshA);
        AtomicSector_0009 atomicActual = CreateNonNativeAtomicSector(meshA);
        AtomicSector_0009 rightExpected = CreateNonNativeAtomicSector(meshB);
        AtomicSector_0009 rightActual = CreateNonNativeAtomicSector(meshB);
        var planeExpected = (PlaneSector_000A)RuntimeHelpers.GetUninitializedObject(typeof(PlaneSector_000A));
        planeExpected.leftSection = atomicExpected;
        planeExpected.rightSection = rightExpected;
        var planeActual = (PlaneSector_000A)RuntimeHelpers.GetUninitializedObject(typeof(PlaneSector_000A));
        planeActual.leftSection = atomicActual;
        planeActual.rightSection = rightActual;

        RenderWareGeometryTransformService.ApplyTransformation(transformDelegate, planeExpected);
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, planeActual);
        Assert.Equal(atomicExpected.atomicSectorStruct.vertexArray, atomicActual.atomicSectorStruct.vertexArray);
        Assert.Equal(atomicExpected.atomicSectorStruct.boxMinimum, atomicActual.atomicSectorStruct.boxMinimum);
        Assert.Equal(atomicExpected.atomicSectorStruct.boxMaximum, atomicActual.atomicSectorStruct.boxMaximum);
        Assert.Equal(rightExpected.atomicSectorStruct.vertexArray, rightActual.atomicSectorStruct.vertexArray);
        Assert.Equal(rightExpected.atomicSectorStruct.boxMinimum, rightActual.atomicSectorStruct.boxMinimum);
        Assert.Equal(rightExpected.atomicSectorStruct.boxMaximum, rightActual.atomicSectorStruct.boxMaximum);

        // 5. GameCube native AtomicSector_0009
        AtomicSector_0009 gcAtomicExpected = CreateGameCubeNativeAtomicSector(meshA, meshB);
        AtomicSector_0009 gcAtomicActual = CreateGameCubeNativeAtomicSector(meshA, meshB);
        RenderWareGeometryTransformService.ApplyTransformation(transformDelegate, gcAtomicExpected);
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, gcAtomicActual);
        Assert.Equal(gcAtomicExpected.atomicSectorStruct.boxMinimum, gcAtomicActual.atomicSectorStruct.boxMinimum);
        Assert.Equal(gcAtomicExpected.atomicSectorStruct.boxMaximum, gcAtomicActual.atomicSectorStruct.boxMaximum);
        var expectedGcAtomicAttrs = ((NativeDataPLG_0510)gcAtomicExpected.atomicSectorExtension.extensionSectionList[0]).nativeDataStruct.nativeData.attr;
        var actualGcAtomicAttrs = ((NativeDataPLG_0510)gcAtomicActual.atomicSectorExtension.extensionSectionList[0]).nativeDataStruct.nativeData.attr;
        for (int i = 0; i < expectedGcAtomicAttrs.Length; i++)
            Assert.Equal(((VertexAttribute<Vertex3>)expectedGcAtomicAttrs[i]).entries, ((VertexAttribute<Vertex3>)actualGcAtomicAttrs[i]).entries);
    }

    [Fact]
    public void RenderWareGeometryTransformService_MatrixOverloads_PreserveBoundsOnEmptyNullAndPs2EdgeCases()
    {
        Matrix matrix = Matrix.Scaling(new Vector3(2f, 3f, 4f));

        // Empty morph target resets morph sphere to zero while preserving geometryStruct sphere bounds
        Geometry_000F emptyMorphGeo = CreateMorphGeometry([[]], [true]);
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, emptyMorphGeo);
        Assert.Equal(new Vertex3(0f, 0f, 0f), emptyMorphGeo.geometryStruct.morphTargets[0].sphereCenter);
        Assert.Equal(0f, emptyMorphGeo.geometryStruct.morphTargets[0].radius);
        Assert.Equal(11f, emptyMorphGeo.geometryStruct.sphereCenterX);
        Assert.Equal(12f, emptyMorphGeo.geometryStruct.sphereCenterY);
        Assert.Equal(13f, emptyMorphGeo.geometryStruct.sphereCenterZ);
        Assert.Equal(14f, emptyMorphGeo.geometryStruct.sphereRadius);

        // PS2 native geometry preserves existing sphere bounds
        var ps2Struct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        ps2Struct.nativeDataType = NativeDataType.PS2;
        var ps2Plg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        ps2Plg.nativeDataStruct = ps2Struct;

        var ps2Geo = new Geometry_000F(
            new MaterialList_0008([CreateMaterial()]),
            new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYNATIVE,
                sphereCenterX = 3f,
                sphereCenterY = 4f,
                sphereCenterZ = 5f,
                sphereRadius = 12.5f
            },
            new Extension_0003([ps2Plg]));
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, ps2Geo);
        Assert.Equal(3f, ps2Geo.geometryStruct.sphereCenterX);
        Assert.Equal(4f, ps2Geo.geometryStruct.sphereCenterY);
        Assert.Equal(5f, ps2Geo.geometryStruct.sphereCenterZ);
        Assert.Equal(12.5f, ps2Geo.geometryStruct.sphereRadius);

        // Null extension native geometry preserves existing sphere bounds
        var nullExtGeo = new Geometry_000F(
            null,
            new GeometryStruct_0001 { geometryFlags = GeometryFlags.rpGEOMETRYNATIVE, sphereRadius = 7.5f },
            null);
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, nullExtGeo);
        Assert.Equal(7.5f, nullExtGeo.geometryStruct.sphereRadius);

        // Empty non-native AtomicSector_0009 preserves existing box bounds
        AtomicSector_0009 emptyAtomic = CreateNonNativeAtomicSector([]);
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, emptyAtomic);
        Assert.Equal(new Vertex3(-10f, -20f, -30f), emptyAtomic.atomicSectorStruct.boxMinimum);
        Assert.Equal(new Vertex3(10f, 20f, 30f), emptyAtomic.atomicSectorStruct.boxMaximum);

        // PS2 native AtomicSector_0009 preserves existing box bounds
        var ps2AtomicStruct = new AtomicSectorStruct_0001
        {
            boxMinimum = new Vertex3(-1f, -2f, -3f),
            boxMaximum = new Vertex3(4f, 5f, 6f)
        };
        typeof(AtomicSectorStruct_0001).GetProperty(nameof(AtomicSectorStruct_0001.isNativeData))!
            .SetValue(ps2AtomicStruct, true);
        var ps2Atomic = new AtomicSector_0009
        {
            atomicSectorStruct = ps2AtomicStruct,
            atomicSectorExtension = new Extension_0003([ps2Plg])
        };
        RenderWareGeometryTransformService.ApplyTransformation(in matrix, ps2Atomic);
        Assert.Equal(new Vertex3(-1f, -2f, -3f), ps2Atomic.atomicSectorStruct.boxMinimum);
        Assert.Equal(new Vertex3(4f, 5f, 6f), ps2Atomic.atomicSectorStruct.boxMaximum);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void RenderWareGeometryTransformService_MatrixOverloads_AllocateZeroBytesInSteadyState()
    {
        Matrix matrix = Matrix.RotationYawPitchRoll(0.1f, 0.2f, 0.3f);

        Vertex3[] vertices = new Vertex3[256];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vertex3(i * 0.25f, -i * 0.5f, (i % 17) - 8f);

        Geometry_000F singleMorphGeo = CreateMorphGeometry([vertices]);
        AllocationAssert.ZeroBytes(() => RenderWareGeometryTransformService.ApplyTransformation(in matrix, singleMorphGeo));

        Geometry_000F multiMorphGeo = CreateMorphGeometry([vertices, vertices]);
        AllocationAssert.ZeroBytes(() => RenderWareGeometryTransformService.ApplyTransformation(in matrix, multiMorphGeo));

        Geometry_000F gcNativeGeo = CreateGameCubeNativeGeometry(vertices);
        AllocationAssert.ZeroBytes(() => RenderWareGeometryTransformService.ApplyTransformation(in matrix, gcNativeGeo));

        AtomicSector_0009 nonNativeAtomic = CreateNonNativeAtomicSector(vertices);
        AllocationAssert.ZeroBytes(() => RenderWareGeometryTransformService.ApplyTransformation(in matrix, nonNativeAtomic));

        AtomicSector_0009 gcNativeAtomic = CreateGameCubeNativeAtomicSector(vertices);
        AllocationAssert.ZeroBytes(() => RenderWareGeometryTransformService.ApplyTransformation(in matrix, gcNativeAtomic));
    }

    private static void AssertGeometryEquivalent(Geometry_000F expected, Geometry_000F actual)
    {
        Assert.Equal(expected.geometryStruct.sphereCenterX, actual.geometryStruct.sphereCenterX);
        Assert.Equal(expected.geometryStruct.sphereCenterY, actual.geometryStruct.sphereCenterY);
        Assert.Equal(expected.geometryStruct.sphereCenterZ, actual.geometryStruct.sphereCenterZ);
        Assert.Equal(expected.geometryStruct.sphereRadius, actual.geometryStruct.sphereRadius);
        Assert.Equal(expected.geometryStruct.morphTargets.Length, actual.geometryStruct.morphTargets.Length);

        for (int i = 0; i < expected.geometryStruct.morphTargets.Length; i++)
        {
            Assert.Equal(expected.geometryStruct.morphTargets[i].sphereCenter, actual.geometryStruct.morphTargets[i].sphereCenter);
            Assert.Equal(expected.geometryStruct.morphTargets[i].radius, actual.geometryStruct.morphTargets[i].radius);
            Assert.Equal(expected.geometryStruct.morphTargets[i].vertices, actual.geometryStruct.morphTargets[i].vertices);
        }
    }
}
