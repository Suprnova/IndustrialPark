using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;
using CollTreeVersion = IndustrialPark.Models.CollTreeVersion;
using RwColor = RenderWareFile.Color;

namespace IndustrialParkTest;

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

        ReadFileMethods.treatStuffAsByteArray = false;
        return ReadFileMethods.ExportRenderWareFile([clump], Rw3500);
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
