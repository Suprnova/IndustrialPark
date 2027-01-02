using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;
using IndustrialPark.Models.CollisionTree;
using RwColor = RenderWareFile.Color;
using RwTriangle = RenderWareFile.Triangle;

namespace IndustrialParkTest.Rendering;

[Collection("Asset reference display")]
public class RenderWareRawBufferModeTests
{
    private static readonly RWVersion Rw3500 = new(3, 5, 0, 0);

    private sealed class InspectingAssetMODL : AssetMODL
    {
        public List<bool> ReadModes { get; } = new();
        public RWSection[] LastReadSections { get; private set; }

        public InspectingAssetMODL(string assetName, byte[] data) : base(assetName, data) { }

        protected override RWSection[] ReadModelSections(bool treatStuffAsByteArray)
        {
            ReadModes.Add(treatStuffAsByteArray);
            RWSection[] sections = base.ReadModelSections(treatStuffAsByteArray);
            LastReadSections = sections;
            return sections;
        }
    }

    private static GenericSection CreateGenericSection(RenderWareFile.Section section, byte[] payload)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            bw.Write(payload.Length);
            bw.Write((int)Rw3500);
            bw.Write(payload);
        }

        ms.Position = 0;
        using var br = new BinaryReader(ms);
        return new GenericSection(br, section);
    }

    private static Material_0007 CreateMaterial(
        string textureName,
        byte r = 255,
        byte g = 255,
        byte b = 255,
        bool withEffects = false)
    {
        RWSection[] extSections = withEffects
            ? [new MaterialEffectsPLG_0120 { value = MaterialEffectType.BumpMap }]
            : Array.Empty<RWSection>();

        return new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                color = new RwColor(r, g, b, 255),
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
                alphaTextureName = new String_0002(string.Empty),
                textureExtension = new Extension_0003()
            },
            materialExtension: new Extension_0003(extSections));
    }

    private static byte[] CreateDenseClumpBytes(
        int geometryCount = 2,
        int vertsPerGeometry = 128,
        int trisPerGeometry = 200,
        bool includeCollisionPlg = true,
        bool isCollisionModel = true,
        bool withInitialMaterialEffects = false)
    {
        var geometries = new Geometry_000F[geometryCount];
        var atomics = new Atomic_0014[geometryCount];
        var frames = new Frame[geometryCount];
        var frameExtensions = new Extension_0003[geometryCount];

        for (int g = 0; g < geometryCount; g++)
        {
            var materials = new[]
            {
                CreateMaterial($"clump_tex_{g}_a", r: 200, g: 180, b: 160, withEffects: withInitialMaterialEffects),
                CreateMaterial($"clump_tex_{g}_b", r: 100, g: 120, b: 140, withEffects: false)
            };

            var vertices = new Vertex3[vertsPerGeometry];
            var normals = new Vertex3[vertsPerGeometry];
            var colors = new RwColor[vertsPerGeometry];
            var uvs = new Vertex2[vertsPerGeometry];
            for (int i = 0; i < vertsPerGeometry; i++)
            {
                vertices[i] = new Vertex3(i * 0.25f + g, (i % 16) * 0.5f, (i / 16) * 0.75f);
                normals[i] = new Vertex3(0f, 1f, 0f);
                colors[i] = new RwColor((byte)(i & 255), (byte)((i * 3) & 255), (byte)((i * 7) & 255), 255);
                uvs[i] = new Vertex2((i % 32) / 32f, (i / 32) / 32f);
            }

            var triangles = new RwTriangle[trisPerGeometry];
            for (int i = 0; i < trisPerGeometry; i++)
            {
                ushort v0 = (ushort)(i % vertsPerGeometry);
                ushort v1 = (ushort)((i + 1) % vertsPerGeometry);
                ushort v2 = (ushort)((i + 2) % vertsPerGeometry);
                triangles[i] = new RwTriangle((ushort)(i % materials.Length), v0, v1, v2);
            }

            var geometry = new Geometry_000F(
                materialList: new MaterialList_0008(materials),
                geometryStruct: new GeometryStruct_0001
                {
                    geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS
                        | GeometryFlags.rpGEOMETRYPRELIT
                        | GeometryFlags.rpGEOMETRYTEXTURED
                        | GeometryFlags.rpGEOMETRYNORMALS,
                    numTriangles = triangles.Length,
                    numVertices = vertices.Length,
                    numMorphTargets = 1,
                    ambient = 1f,
                    specular = 1f,
                    diffuse = 1f,
                    vertexColors = colors,
                    textCoords = uvs,
                    textCoords2 = Array.Empty<Vertex2>(),
                    triangles = triangles,
                    morphTargets =
                    [
                        new MorphTarget
                        {
                            hasNormals = 1,
                            hasVertices = 1,
                            sphereCenter = new Vertex3(0f, 0f, 0f),
                            radius = 50f,
                            vertices = vertices,
                            normals = normals
                        }
                    ]
                },
                geometryExtension: new Extension_0003());

            if (includeCollisionPlg)
                geometry.geometryExtension.Add(new Collis_31().RpCollisionGeometryBuildData(geometry));

            geometries[g] = geometry;
            atomics[g] = new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(g, g, g % 2 == 0 ? AtomicFlags.CollisionTestAndRender : AtomicFlags.Render),
                atomicExtension = withInitialMaterialEffects
                    ? new Extension_0003([new MaterialEffectsPLG_0120 { value = MaterialEffectType.BumpMap, isAtomicExtension = true }])
                    : new Extension_0003()
            };
            frames[g] = new Frame();
            frameExtensions[g] = new Extension_0003();
        }

        var clumpExtensions = new List<RWSection>();
        if (isCollisionModel)
            clumpExtensions.Add(CreateGenericSection(RenderWareFile.Section.String, Encoding.ASCII.GetBytes("COLL\0\0\0\0")));

        var clump = new Clump_0010(
            frameList: new FrameList_000E(frames, frameExtensions),
            geometryList: new GeometryList_001A(geometries),
            atomicList: atomics,
            clumpExtension: new Extension_0003(clumpExtensions.ToArray()));

        return RenderWareModelSectionUtility.ExportSections([clump], Rw3500, treatStuffAsByteArray: false);
    }

    private static byte[] CreateWorldBytes(params string[] textureNames)
    {
        var materials = textureNames.Select((name, idx) =>
            CreateMaterial(name, r: (byte)(50 + idx * 20), g: 128, b: 200)).ToArray();

        var sector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                numTriangles = 1,
                numVertices = 3,
                boxMinimum = new Vertex3(0f, 0f, 0f),
                boxMaximum = new Vertex3(1f, 1f, 1f),
                vertexArray = [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
                colorArray = [new RwColor(255, 255, 255, 255), new RwColor(255, 255, 255, 255), new RwColor(255, 255, 255, 255)],
                uvArray = [new Vertex2(0f, 0f), new Vertex2(1f, 0f), new Vertex2(0f, 1f)],
                triangleArray = [new RwTriangle { materialIndex = 0, vertex1 = 0, vertex2 = 1, vertex3 = 2 }]
            },
            atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>())
        };

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001
            {
                rootIsWorldSector = 1,
                inverseOrigin = new Vertex3(0f, 0f, 0f),
                numTriangles = 1,
                numVertices = 3,
                numPlaneSectors = 0,
                numAtomicSectors = 1,
                colSectorSize = 0,
                worldFlags = WorldFlags.HasVertexPositions,
                boxMaximum = new Vertex3(1f, 1f, 1f),
                boxMinimum = new Vertex3(0f, 0f, 0f)
            },
            materialList = new MaterialList_0008(materials),
            firstWorldChunk = sector,
            worldExtension = new Extension_0003(Array.Empty<RWSection>())
        };

        return RenderWareModelSectionUtility.ExportSections([world], Rw3500, treatStuffAsByteArray: false);
    }

    [Fact]
    public void MetadataAndMaterials_ClumpAndWorld_MatchFullGeometryDecoding()
    {
        var ct = TestContext.Current.CancellationToken;

        byte[] clumpBytes = CreateDenseClumpBytes(
            geometryCount: 2,
            vertsPerGeometry: 64,
            trisPerGeometry: 80,
            includeCollisionPlg: true,
            isCollisionModel: true);

        var (fullClumpSections, _) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(clumpBytes, treatStuffAsByteArray: false, ct);
        var modl = new AssetMODL("clump_parity.dff", clumpBytes);

        Assert.Equal(
            RenderWareSectionMetadataService.ExtractTextureNames(fullClumpSections),
            RenderWareModelSectionUtility.ExtractTextureNames(clumpBytes, ct));
        Assert.Equal(RenderWareSectionMetadataService.ExtractTextureNames(fullClumpSections), modl.Textures);
        Assert.Equal(RenderWareSectionMetadataService.ExtractHasCollisionPLG(fullClumpSections), modl.HasCollisionPLG);
        Assert.Equal(RenderWareSectionMetadataService.ExtractIsCollisionModel(fullClumpSections), modl.IsCollisionModel);
        Assert.Equal(RenderWareSectionMetadataService.ExtractAtomicFlags(fullClumpSections), modl.AtomicFlags);
        Assert.Equal(
            RenderWareSectionMetadataService.BuildTextureHierarchyHashes(RenderWareSectionMetadataService.ExtractTextureNames(fullClumpSections)),
            modl.GetHierarchy());

        Material_0007[] fullClumpMaterials = RenderWareMaterialService.ExtractMaterials(fullClumpSections);
        Material_0007[] rawClumpMaterials = modl.Materials;
        Assert.Equal(fullClumpMaterials.Length, rawClumpMaterials.Length);
        for (int i = 0; i < fullClumpMaterials.Length; i++)
        {
            Assert.Equal(fullClumpMaterials[i].materialStruct.color, rawClumpMaterials[i].materialStruct.color);
            Assert.Equal(fullClumpMaterials[i].texture.diffuseTextureName.stringString, rawClumpMaterials[i].texture.diffuseTextureName.stringString);
        }

        // World_000B payload parity
        byte[] worldBytes = CreateWorldBytes("world_tex_1", "world_tex_2", "world_tex_1");
        var (fullWorldSections, _) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(worldBytes, treatStuffAsByteArray: false, ct);
        var worldModl = new AssetMODL("world_parity.bsp", worldBytes);

        Assert.Equal(
            RenderWareSectionMetadataService.ExtractTextureNames(fullWorldSections),
            RenderWareModelSectionUtility.ExtractTextureNames(worldBytes, ct));
        Assert.Equal(RenderWareSectionMetadataService.ExtractTextureNames(fullWorldSections), worldModl.Textures);
        Assert.Equal(RenderWareSectionMetadataService.ExtractHasCollisionPLG(fullWorldSections), worldModl.HasCollisionPLG);
        Assert.Equal(RenderWareSectionMetadataService.ExtractIsCollisionModel(fullWorldSections), worldModl.IsCollisionModel);
        Assert.Equal(RenderWareSectionMetadataService.ExtractAtomicFlags(fullWorldSections), worldModl.AtomicFlags);
        Assert.Equal(
            RenderWareSectionMetadataService.BuildTextureHierarchyHashes(RenderWareSectionMetadataService.ExtractTextureNames(fullWorldSections)),
            worldModl.GetHierarchy());

        Material_0007[] fullWorldMaterials = RenderWareMaterialService.ExtractMaterials(fullWorldSections);
        Material_0007[] rawWorldMaterials = worldModl.Materials;
        Assert.Equal(fullWorldMaterials.Length, rawWorldMaterials.Length);
        for (int i = 0; i < fullWorldMaterials.Length; i++)
        {
            Assert.Equal(fullWorldMaterials[i].materialStruct.color, rawWorldMaterials[i].materialStruct.color);
            Assert.Equal(fullWorldMaterials[i].texture.diffuseTextureName.stringString, rawWorldMaterials[i].texture.diffuseTextureName.stringString);
        }
    }

    [Fact]
    public void NonGeometryEdits_DenseClumpWithMaterialEffectsAndCollisionPLG_AreByteForByteIdenticalToFullGeometryMode()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] clumpBytes = CreateDenseClumpBytes(
            geometryCount: 3,
            vertsPerGeometry: 256,
            trisPerGeometry: 400,
            includeCollisionPlg: true,
            isCollisionModel: true,
            withInitialMaterialEffects: false);

        // 1. ApplyMaterialsData adding MaterialEffectsPLG_0120 on half the geometries
        Material_0007[] updatedMaterialsWithEffects =
        [
            CreateMaterial("edited_0_a", r: 10, g: 20, b: 30, withEffects: true),
            CreateMaterial("edited_0_b", r: 40, g: 50, b: 60, withEffects: false),
            CreateMaterial("edited_1_a", r: 70, g: 80, b: 90, withEffects: false),
            CreateMaterial("edited_1_b", r: 100, g: 110, b: 120, withEffects: false),
            CreateMaterial("edited_2_a", r: 130, g: 140, b: 150, withEffects: true),
            CreateMaterial("edited_2_b", r: 160, g: 170, b: 180, withEffects: false)
        ];

        byte[] rawMaterialsOut = RenderWareMaterialService.ApplyMaterialsData(clumpBytes, updatedMaterialsWithEffects, ct).Data;

        // Reference full-geometry round-trip
        var (fullMatSections, fullMatVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(clumpBytes, treatStuffAsByteArray: false, ct);
        int k = 0;
        var fullMatClump = Assert.IsType<Clump_0010>(fullMatSections[0]);
        for (int i = 0; i < fullMatClump.geometryList.geometryList.Length; i++)
            RenderWareMaterialService.ApplyMaterials(
                fullMatClump.geometryList.geometryList[i].materialList,
                fullMatClump.atomicList[i].atomicExtension,
                updatedMaterialsWithEffects,
                ref k);
        byte[] expectedMaterialsOut = RenderWareModelSectionUtility.ExportSections(fullMatSections, fullMatVersion, treatStuffAsByteArray: false);

        Assert.Equal(expectedMaterialsOut, rawMaterialsOut);

        // 1b. ApplyMaterialsData removing MaterialEffectsPLG_0120
        Material_0007[] strippedMaterials = updatedMaterialsWithEffects
            .Select((m, idx) => CreateMaterial($"plain_{idx}", r: 220, g: 220, b: 220, withEffects: false))
            .ToArray();
        byte[] rawStrippedOut = RenderWareMaterialService.ApplyMaterialsData(rawMaterialsOut, strippedMaterials, ct).Data;

        var (fullStripSections, fullStripVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(rawMaterialsOut, treatStuffAsByteArray: false, ct);
        k = 0;
        var fullStripClump = Assert.IsType<Clump_0010>(fullStripSections[0]);
        for (int i = 0; i < fullStripClump.geometryList.geometryList.Length; i++)
            RenderWareMaterialService.ApplyMaterials(
                fullStripClump.geometryList.geometryList[i].materialList,
                fullStripClump.atomicList[i].atomicExtension,
                strippedMaterials,
                ref k);
        byte[] expectedStrippedOut = RenderWareModelSectionUtility.ExportSections(fullStripSections, fullStripVersion, treatStuffAsByteArray: false);

        Assert.Equal(expectedStrippedOut, rawStrippedOut);

        // 2. ApplyAtomicFlagsData
        AtomicFlags[] newFlags = [AtomicFlags.None, AtomicFlags.CollisionTest, AtomicFlags.Render];
        byte[] rawFlagsOut = RenderWareSectionMetadataService.ApplyAtomicFlagsData(rawMaterialsOut, newFlags, ct).Data;

        var (fullFlagSections, fullFlagVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(rawMaterialsOut, treatStuffAsByteArray: false, ct);
        RenderWareSectionMetadataService.ApplyAtomicFlagsToSections(fullFlagSections, newFlags, ct);
        byte[] expectedFlagsOut = RenderWareModelSectionUtility.ExportSections(fullFlagSections, fullFlagVersion, treatStuffAsByteArray: false);

        Assert.Equal(expectedFlagsOut, rawFlagsOut);

        // 3. RemoveCollisionTreeData
        byte[] rawRemovedCollOut = RenderWareCollisionTreeService.RemoveCollisionTreeData(rawMaterialsOut, ct).Data;

        var (fullCollSections, fullCollVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(rawMaterialsOut, treatStuffAsByteArray: false, ct);
        var fullCollClump = Assert.IsType<Clump_0010>(fullCollSections[0]);
        foreach (Geometry_000F geom in fullCollClump.geometryList.geometryList)
            geom.geometryExtension.RemoveAll(ex => ex != null && ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);
        byte[] expectedRemovedCollOut = RenderWareModelSectionUtility.ExportSections(fullCollSections, fullCollVersion, treatStuffAsByteArray: false);

        Assert.Equal(expectedRemovedCollOut, rawRemovedCollOut);
    }

    [Fact]
    public void RawBufferInvariant_MetadataAndMaterialsSkipGeometryDecoding_WhileModelAsRWSectionsAndGetClumpDecodeFullGeometry()
    {
        byte[] clumpBytes = CreateDenseClumpBytes(geometryCount: 1, vertsPerGeometry: 32, trisPerGeometry: 24);
        var model = new InspectingAssetMODL("invariant.dff", clumpBytes);

        // Metadata read uses raw-buffer mode and leaves geometry arrays undecoded
        string[] textures = model.Textures;
        Assert.Equal(2, textures.Length);
        Assert.Equal([true], model.ReadModes);

        var metadataClump = Assert.IsType<Clump_0010>(model.LastReadSections[0]);
        GeometryStruct_0001 metadataGeoStruct = metadataClump.geometryList.geometryList[0].geometryStruct;
        Assert.NotNull(metadataGeoStruct.sectionData);
        Assert.NotEmpty(metadataGeoStruct.sectionData);
        Assert.Null(metadataGeoStruct.vertexColors);
        Assert.Null(metadataGeoStruct.triangles);
        Assert.Null(metadataGeoStruct.morphTargets);

        // Materials getter also uses raw-buffer mode
        Material_0007[] materials = model.Materials;
        Assert.Equal(2, materials.Length);
        Assert.Equal([true, true], model.ReadModes);
        var materialsClump = Assert.IsType<Clump_0010>(model.LastReadSections[0]);
        Assert.NotNull(materialsClump.geometryList.geometryList[0].geometryStruct.sectionData);
        Assert.Null(materialsClump.geometryList.geometryList[0].geometryStruct.vertexColors);

        // ModelAsRWSections continues to decode full geometry
        RWSection[] fullSections = model.ModelAsRWSections;
        Assert.Equal([true, true, false], model.ReadModes);
        var fullClump = Assert.IsType<Clump_0010>(fullSections[0]);
        GeometryStruct_0001 fullGeoStruct = fullClump.geometryList.geometryList[0].geometryStruct;
        Assert.Null(fullGeoStruct.sectionData);
        Assert.NotNull(fullGeoStruct.vertexColors);
        Assert.Equal(32, fullGeoStruct.vertexColors.Length);
        Assert.NotNull(fullGeoStruct.triangles);
        Assert.Equal(24, fullGeoStruct.triangles.Length);
        Assert.NotNull(fullGeoStruct.morphTargets);

        // GetClump continues to decode full geometry
        Clump_0010 clump = model.GetClump();
        GeometryStruct_0001 getClumpGeoStruct = clump.geometryList.geometryList[0].geometryStruct;
        Assert.Null(getClumpGeoStruct.sectionData);
        Assert.NotNull(getClumpGeoStruct.vertexColors);
        Assert.Equal(32, getClumpGeoStruct.vertexColors.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TreatStuffAsByteArrayFlag_IsRestoredAfterSuccessfulAndMalformedCalls(bool initialFlag)
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] validClump = CreateDenseClumpBytes(geometryCount: 1, vertsPerGeometry: 16, trisPerGeometry: 12);
        byte[] malformedBytes = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03];
        Material_0007[] materials = [CreateMaterial("t1"), CreateMaterial("t2")];

        bool originalFlag = ReadFileMethods.treatStuffAsByteArray;
        try
        {
            ReadFileMethods.treatStuffAsByteArray = initialFlag;

            // Successful paths
            _ = RenderWareModelSectionUtility.ExtractTextureNames(validClump, ct);
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            _ = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(validClump, treatStuffAsByteArray: true, ct);
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            _ = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(validClump, treatStuffAsByteArray: false, ct);
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            _ = RenderWareMaterialService.ApplyMaterialsData(validClump, materials, ct);
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            _ = RenderWareSectionMetadataService.ApplyAtomicFlagsData(validClump, [AtomicFlags.Render], ct);
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            _ = RenderWareCollisionTreeService.RemoveCollisionTreeData(validClump, ct);
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            var validModel = new AssetMODL("valid.dff", validClump);
            _ = validModel.Textures;
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);
            _ = validModel.Materials;
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            // Malformed paths
            Assert.Empty(RenderWareModelSectionUtility.ExtractTextureNames(malformedBytes, ct));
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            Assert.Throws<InvalidDataException>(() =>
                RenderWareSectionMetadataService.ReadValidatedRenderWareSections(malformedBytes, treatStuffAsByteArray: true, ct));
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            Assert.Throws<InvalidDataException>(() =>
                RenderWareMaterialService.ApplyMaterialsData(malformedBytes, materials, ct));
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            Assert.Throws<InvalidDataException>(() =>
                RenderWareSectionMetadataService.ApplyAtomicFlagsData(malformedBytes, [AtomicFlags.Render], ct));
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            Assert.Throws<InvalidDataException>(() =>
                RenderWareCollisionTreeService.RemoveCollisionTreeData(malformedBytes, ct));
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);

            var malformedModel = new AssetMODL("bad.dff", malformedBytes);
            Assert.Empty(malformedModel.Textures);
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);
            Assert.Empty(malformedModel.Materials);
            Assert.Equal(initialFlag, ReadFileMethods.treatStuffAsByteArray);
        }
        finally
        {
            ReadFileMethods.treatStuffAsByteArray = originalFlag;
        }
    }
}
