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
using CollTreeVersion = IndustrialPark.Models.CollTreeVersion;
using RwColor = RenderWareFile.Color;

namespace IndustrialParkTest;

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
}
