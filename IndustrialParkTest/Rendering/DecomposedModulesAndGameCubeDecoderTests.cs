using Assimp;
using IndustrialPark;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Models.CollisionTree;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class DecomposedModulesAndGameCubeDecoderTests
{
    private static readonly PropertyInfo SectionIdentifierProperty =
        typeof(RWSection).GetProperty(nameof(RWSection.sectionIdentifier))!;

    private sealed class StubTextureProvider : ITextureProvider
    {
        public readonly List<string> RequestedTextures = [];

        public ShaderResourceView GetTextureFromDictionary(string textureName)
        {
            RequestedTextures.Add(textureName);
            return null;
        }

        public ShaderResourceView GetTextureFromDictionary(Material_0007 material) => null;
        public ShaderResourceView GetTextureFromDictionary(uint textureAssetID) => null;
        public bool TryGetTexture(string textureName, out ShaderResourceView texture) { texture = null; return false; }
        public bool TryGetTexture(uint textureAssetID, out ShaderResourceView texture) { texture = null; return false; }
        public bool IsSelected(string textureName) => false;
        public void DisposeTextures() { }
        public void ClearTextures() { }
    }

    private static Material_0007 CreateMaterial(
        byte r = 200,
        byte g = 150,
        byte b = 100,
        byte a = 255,
        string diffuseTextureName = null,
        float diffuse = 0.8f,
        float ambient = 0.4f)
    {
        Texture_0006 texture = null;
        if (diffuseTextureName != null)
        {
            texture = new Texture_0006
            {
                textureStruct = new TextureStruct_0001(),
                diffuseTextureName = new String_0002(diffuseTextureName),
                alphaTextureName = new String_0002(string.Empty),
                textureExtension = new Extension_0003(Array.Empty<RWSection>())
            };
        }

        return new Material_0007(
            new MaterialStruct_0001
            {
                color = new RenderWareFile.Color(r, g, b, a),
                isTextured = diffuseTextureName != null ? 1 : 0,
                diffuse = diffuse,
                ambient = ambient,
                specular = 1f
            },
            texture,
            new Extension_0003(Array.Empty<RWSection>()));
    }

    #region GameCubeNativeDataDecoder Tests

    [Fact]
    public void GameCubeNativeDataDecoder_TryExtractNativeData_RespectsRequireTypedNativeDataFlag()
    {
        var gc = new NativeDataGC();
        var untypedStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        untypedStruct.nativeDataType = NativeDataType.PS2;
        untypedStruct.nativeData = gc;

        var untypedPlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        untypedPlg.nativeDataStruct = untypedStruct;

        var ext = new Extension_0003([untypedPlg]);

        Assert.False(GameCubeNativeDataDecoder.TryExtractNativeData(ext, out _, out _, out _, requireTypedNativeData: true));
        Assert.True(GameCubeNativeDataDecoder.TryExtractNativeData(ext, out NativeDataGC extracted, out _, out bool hasEmptyBinMesh, requireTypedNativeData: false));
        Assert.Same(gc, extracted);
        Assert.False(hasEmptyBinMesh);

        // Null extension / empty extension / empty BinMesh
        Assert.False(GameCubeNativeDataDecoder.TryExtractNativeData(null, out _, out _, out _, requireTypedNativeData: false));
        Assert.False(GameCubeNativeDataDecoder.TryExtractNativeData(new Extension_0003(Array.Empty<RWSection>()), out _, out _, out _, requireTypedNativeData: true));
        var emptyBinMeshExt = new Extension_0003([new BinMeshPLG_050E { numMeshes = 0, binMeshList = [] }]);
        Assert.False(GameCubeNativeDataDecoder.TryExtractNativeData(emptyBinMeshExt, out _, out _, out bool emptyFlag, requireTypedNativeData: true));
        Assert.True(emptyFlag);
    }

    [Fact]
    public void GameCubeNativeDataDecoder_ExtractAttributes_SingleChunkZeroCopyAndMultiChunkMerge()
    {
        var posAttr = new VertexAttribute<Vertex3>([new(1f, 2f, 3f)], rwGCNVertexAttribute.rwGCNVA_POS);
        var tex0Attr = new VertexAttribute<Vertex2>([new(0.25f, 0.75f)], rwGCNVertexAttribute.rwGCNVA_TEX0);
        var singleTable = GameCubeNativeDataDecoder.ExtractAttributes([posAttr, tex0Attr]);

        Assert.Same(posAttr.entries, singleTable.Positions);
        Assert.Same(tex0Attr.entries, singleTable.TexCoords0);
        Assert.Equal(0, singleTable.PositionSlot);
        Assert.Equal(1, singleTable.TexCoord0Slot);
        Assert.Equal(-1, singleTable.NormalSlot);
        Assert.Equal(-1, singleTable.ColorSlot);
        Assert.Equal(-1, singleTable.TexCoord1Slot);
        Assert.False(singleTable.HasDuplicateSlots);
        Assert.False(singleTable.HasDuplicateNonLightmapSlots);
        Assert.False(singleTable.HasLightmapCoords);

        // Multi-chunk merge must not mutate original lists and must flag duplicates
        var posChunk1 = new VertexAttribute<Vertex3>([new(1f, 0f, 0f)], rwGCNVertexAttribute.rwGCNVA_POS);
        var posChunk2 = new VertexAttribute<Vertex3>([new(0f, 1f, 0f)], rwGCNVertexAttribute.rwGCNVA_POS);
        var tex1 = new VertexAttribute<Vertex2>([new(0.5f, 0.5f)], rwGCNVertexAttribute.rwGCNVA_TEX1);
        var multiTable = GameCubeNativeDataDecoder.ExtractAttributes(
        [
            null,
            posChunk1,
            new VertexAttribute<Vertex2>([new(9f, 9f)], rwGCNVertexAttribute.rwGCNVA_POS), // wrong generic type
            posChunk2,
            tex1,
        ]);

        Assert.Equal(2, multiTable.Positions.Count);
        Assert.Single(posChunk1.entries); // original list preserved
        Assert.True(multiTable.HasDuplicateSlots);
        Assert.True(multiTable.HasDuplicateNonLightmapSlots);
        Assert.Equal(3, multiTable.PositionSlotCount); // 2 valid Vertex3 chunks + 1 wrong-generic-type POS slot
        Assert.True(multiTable.HasLightmapCoords);
        Assert.Equal(4, multiTable.TexCoord1Slot);
    }

    [Fact]
    public void GameCubeNativeDataDecoder_GroupStripsByMaterial_PreservesOrderAndMergesRepeatedMaterials()
    {
        var stripA = new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, indices = [[0], [1], [2]] };
        var stripB = new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, indices = [[0], [1], [2], [3]] };
        var stripC = new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, indices = [[0], [1], [2]] };

        var gc = new NativeDataGC
        {
            displayList =
            [
                null,
                new TriangleDeclaration { MaterialIndex = 2, strips = [null, new TriangleStrip { indices = null }, stripA] },
                new TriangleDeclaration { MaterialIndex = 0, strips = [stripB] },
                new TriangleDeclaration { MaterialIndex = 2, strips = [stripC] },
            ]
        };

        GameCubeGroupedStrips grouped = GameCubeNativeDataDecoder.GroupStripsByMaterial(gc);

        Assert.Equal([2, 0], grouped.MaterialOrder);
        Assert.Equal(2, grouped.StripsByMaterial[2].Count);
        Assert.Single(grouped.StripsByMaterial[0]);
        Assert.Equal(19, grouped.EstimatedVertexCount); // (3+3) + (4+3) + (3+3) including 3 stitch vertices per strip
    }

    [Fact]
    public void GameCubeNativeDataDecoder_IsValidVertexEntry_And_DecodeStripAttributesStrict_ValidateBounds()
    {
        var table = GameCubeNativeDataDecoder.ExtractAttributes(
        [
            new VertexAttribute<Vertex3>([new(1f, 2f, 3f), new(4f, 5f, 6f)], rwGCNVertexAttribute.rwGCNVA_POS),
            new VertexAttribute<Vertex3>([new(0f, 1f, 0f)], rwGCNVertexAttribute.rwGCNVA_NRM),
            new VertexAttribute<RenderWareFile.Color>([new(10, 20, 30, 255)], rwGCNVertexAttribute.rwGCNVA_CLR0),
            new VertexAttribute<Vertex2>([new(0.25f, 0.5f)], rwGCNVertexAttribute.rwGCNVA_TEX0),
        ]);

        Assert.True(GameCubeNativeDataDecoder.IsValidVertexEntry([0, 0, 0, 0], table.Attributes, 2, 1, 1, 1));
        Assert.False(GameCubeNativeDataDecoder.IsValidVertexEntry(null, table.Attributes, 2, 1, 1, 1));
        Assert.False(GameCubeNativeDataDecoder.IsValidVertexEntry([0, 0, 0, 0, 0], table.Attributes, 2, 1, 1, 1)); // longer than attributes
        Assert.False(GameCubeNativeDataDecoder.IsValidVertexEntry([5, 0, 0, 0], table.Attributes, 2, 1, 1, 1)); // out of range pos
        Assert.False(GameCubeNativeDataDecoder.IsValidVertexEntry([0, 0, 2, 0], table.Attributes, 2, 1, 1, 1)); // out of range color

        var validStrip = new TriangleStrip
        {
            primitive = GXPrimitive.GX_TRIANGLESTRIP,
            indices = [[0, 0, 0, 0], [1, 0, 0, 0]]
        };

        var verts = new List<Vertex3>();
        var norms = new List<Vertex3>();
        var cols = new List<RenderWareFile.Color>();
        var uvs = new List<Vertex2>();

        GameCubeNativeDataDecoder.DecodeStripAttributesStrict(validStrip, in table, verts, norms, cols, uvs);

        Assert.Equal(2, verts.Count);
        Assert.Equal(new Vertex3(1f, 2f, 3f), verts[0]);
        Assert.Equal(new Vertex3(4f, 5f, 6f), verts[1]);
        Assert.Equal(2, norms.Count);
        Assert.Equal(2, cols.Count);
        Assert.Equal(2, uvs.Count);

        var outOfRangeStrip = new TriangleStrip
        {
            primitive = GXPrimitive.GX_TRIANGLESTRIP,
            indices = [[99, 0, 0, 0]]
        };
        Assert.Throws<InvalidDataException>(() =>
            GameCubeNativeDataDecoder.DecodeStripAttributesStrict(outOfRangeStrip, in table, verts, norms, cols, uvs));
    }

    #endregion

    #region ObjTextFormatter Tests

    [Fact]
    public void ObjTextFormatter_FormatsLinesAndMatchesFallbackWithTinyBuffer()
    {
        using var normalWriter = new StringWriter();
        using var fallbackWriter = new StringWriter();

        Span<char> normalBuf = stackalloc char[128];
        Span<char> tinyBuf = stackalloc char[4];

        var v = new Vertex3(1.5f, -2.25f, 3.75f);
        var uv = new Vertex2(0.25f, 0.75f);
        var color = new RenderWareFile.Color(128, 64, 32, 255);

        ObjTextFormatter.WriteVector3Line(normalWriter, "v ", v, normalBuf);
        ObjTextFormatter.WriteVector3Line(fallbackWriter, "v ", v, tinyBuf);

        ObjTextFormatter.WriteVector3Line(normalWriter, "vn ", v, normalBuf);
        ObjTextFormatter.WriteVector3Line(fallbackWriter, "vn ", v, tinyBuf);

        ObjTextFormatter.WriteUvLine(normalWriter, uv.X, -uv.Y, normalBuf);
        ObjTextFormatter.WriteUvLine(fallbackWriter, uv.X, -uv.Y, tinyBuf);

        ObjTextFormatter.WriteColorLine(normalWriter, color, normalBuf);
        ObjTextFormatter.WriteColorLine(fallbackWriter, color, tinyBuf);

        ObjTextFormatter.WriteFaceLine(normalWriter, 1, 2, 3, normalBuf);
        ObjTextFormatter.WriteFaceLine(fallbackWriter, 1, 2, 3, tinyBuf);

        Assert.Equal(normalWriter.ToString(), fallbackWriter.ToString());
        Assert.False(ObjTextFormatter.TryFormatVector3Line(tinyBuf, "v ", v, out _));
        Assert.False(ObjTextFormatter.TryFormatUvLine(tinyBuf, 0.5f, 0.5f, out _));
        Assert.False(ObjTextFormatter.TryFormatColorLine(tinyBuf, color, out _));
        Assert.False(ObjTextFormatter.TryFormatFaceLine(tinyBuf, 1, 2, 3, out _));

        string[] lines = normalWriter.ToString().Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("v 1.5 -2.25 3.75", lines[0]);
        Assert.Equal("vn 1.5 -2.25 3.75", lines[1]);
        Assert.Equal("vt 0.25 -0.75", lines[2]);
        Assert.StartsWith("vc ", lines[3]);
        Assert.Equal("f 1/1/1 2/2/2 3/3/3", lines[4]);
    }

    [Fact]
    public void ObjTextFormatter_WriteMaterialLib_HandlesTexturedAndUntexturedMaterials()
    {
        var materialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        materialList.materialList =
        [
            CreateMaterial(255, 128, 0, 255, diffuseTextureName: "grass"),
            CreateMaterial(0, 255, 0, 255, diffuseTextureName: null)
        ];

        using var mtlWriter = new StringWriter();
        ObjTextFormatter.WriteMaterialLib(materialList, mtlWriter);
        string mtl = mtlWriter.ToString();

        Assert.Contains("newmtl grass_m", mtl);
        Assert.Contains("map_Kd grass.png", mtl);
        Assert.Contains("newmtl default_m", mtl);
    }

    #endregion

    #region CollisionPlaneEvaluator and CollisionPolygonClipper Tests

    [Fact]
    public void CollisionPlaneEvaluator_ScoringHelpers_ProduceExpectedValues()
    {
        Assert.Throws<Exception>(() => CollisionPlaneEvaluator.AverageTreeDepth(0));
        Assert.Equal(0f, CollisionPlaneEvaluator.AverageTreeDepth(1));
        Assert.Equal(1f, CollisionPlaneEvaluator.AverageTreeDepth(2), precision: 5);
        Assert.Equal(2f, CollisionPlaneEvaluator.AverageTreeDepth(4), precision: 5);
        Assert.Equal(3f, CollisionPlaneEvaluator.AverageTreeDepth(8), precision: 5);

        Assert.Equal(1f, CollisionPlaneEvaluator.FuzzyExtentScore(10f, 10f), precision: 5);
        Assert.Equal(2f, CollisionPlaneEvaluator.FuzzyExtentScore(0f, 10f), precision: 5);
        Assert.True(CollisionPlaneEvaluator.FuzzyExtentScore(1f, 10f) > CollisionPlaneEvaluator.FuzzyExtentScore(5f, 10f));
    }

    [Fact]
    public void CollisionPolygonClipper_SetClipCodes_GetClipStats_SortPolygons_And_VisitStampWraparound()
    {
        var vertices = new Vector3[]
        {
            new(-10f, 0f, 0f), new(-8f, 0f, 0f), new(-10f, 2f, 0f),
            new(10f, 0f, 0f), new(12f, 0f, 0f), new(10f, 2f, 0f),
        };
        var polygons = new RenderWareFile.Triangle[]
        {
            new(0, 3, 4, 5), // right
            new(0, 0, 1, 2), // left
        };

        var data = new Collis_Shared.BuildData(vertices, polygons);

        // Force visitStampCounter near int.MaxValue to test wraparound reset (clears 6 + visits 6 = 12)
        data.visitStampCounter.value = int.MaxValue;
        CollisionPolygonClipper.SetSortVertices(data, out long vertexVisits);
        Assert.Equal(12, vertexVisits);
        Assert.Equal(6, data.numSortVerts);
        Assert.Equal(1, data.visitStampCounter.value);

        // Subsequent non-wraparound call visits only the 6 polygon vertices
        CollisionPolygonClipper.SetSortVertices(data, out long secondVisits);
        Assert.Equal(6, secondVisits);
        Assert.Equal(6, data.numSortVerts);
        Assert.Equal(2, data.visitStampCounter.value);

        CollisionPolygonClipper.SetClipCodes(data, plane: 0, value: 0f);
        CollisionPolygonClipper.GetClipStats(data, plane: 0, value: 0f, out Collis_Shared.ClipStats stats);

        Assert.Equal(1, stats.nLeft);
        Assert.Equal(1, stats.nRight);
        Assert.Equal(0f, stats.leftValue);
        Assert.Equal(0f, stats.rightValue);

        CollisionPolygonClipper.SortPolygons(data);
        // After sorting, the left polygon (origIndex 1) comes first
        Assert.Equal(1, data.polygons[0].origIndex);
        Assert.Equal(0, data.polygons[1].origIndex);

        int chosenPlane = -1;
        float chosenValue = 0f;
        bool found = CollisionPlaneEvaluator.FindDividingPlane(
            data,
            maxClosestCheck: 16,
            rangeEps: 0.001f,
            ref chosenPlane,
            ref chosenValue);

        Assert.True(found);
        Assert.Equal(0, chosenPlane);
        Assert.InRange(chosenValue, -10f, 12f);
    }

    #endregion

    #region RenderWareSubSetFactory and RenderWareGeometryMeshAssembler Tests

    [Fact]
    public void RenderWareSubSetFactory_ResolvesFlagsPropertiesAndCreatesSubset()
    {
        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYLIGHTS | GeometryFlags.rpGEOMETRYPRELIT | GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR;
        var geo = new Geometry_000F(new MaterialList_0008([]), geoStruct, new Extension_0003(Array.Empty<RWSection>()));

        var (useLights, usePrelight, modulate) = RenderWareSubSetFactory.GetRenderFlags(geo);
        Assert.True(useLights);
        Assert.True(usePrelight);
        Assert.True(modulate);

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001
            {
                worldFlags = WorldFlags.UseLighting | WorldFlags.ModulateMaterialColors
            }
        };
        var (wLights, wPrelight, wModulate) = RenderWareSubSetFactory.GetRenderFlags(world);
        Assert.True(wLights);
        Assert.False(wPrelight);
        Assert.True(wModulate);

        Material_0007 mat = CreateMaterial(255, 128, 64, 255, diffuseTextureName: "brick", diffuse: 0.75f, ambient: 0.25f);
        var props = RenderWareSubSetFactory.ResolveMaterialSubsetProperties(mat, modulateMaterialColor: true);
        Assert.Equal("brick", props.DiffuseTextureName);
        Assert.Equal(0.75f, props.DiffuseMult);
        Assert.Equal(0.25f, props.AmbientMult);

        var provider = new StubTextureProvider();
        SharpSubSet geometrySubset = RenderWareSubSetFactory.CreateSubSet(
            startIndex: 3,
            indexCount: 6,
            material: mat,
            textureProvider: provider,
            modulateMaterialColor: true,
            requireTextureForColor: false,
            enablePrelight: false,
            enableLights: true,
            useMaterialSurfaceMultipliers: true,
            includeLightmap: true,
            hasLightmapCoordinates: false);

        Assert.Equal(6, geometrySubset.IndexCount);
        Assert.Equal(3, geometrySubset.StartIndex);
        Assert.Equal("brick", geometrySubset.DiffuseMapName);
        Assert.Null(geometrySubset.LightmapName);
        Assert.Equal(0.75f, geometrySubset.DiffuseMult);
        Assert.Equal(0.25f, geometrySubset.AmbientMult);

        SharpSubSet atomicSubset = RenderWareSubSetFactory.CreateSubSet(
            startIndex: 0,
            indexCount: 3,
            material: mat,
            textureProvider: provider,
            modulateMaterialColor: false,
            requireTextureForColor: false,
            enablePrelight: false,
            enableLights: false,
            useMaterialSurfaceMultipliers: false,
            includeLightmap: false,
            hasLightmapCoordinates: false);

        Assert.Equal(1f, atomicSubset.DiffuseMult);
        Assert.Equal(1f, atomicSubset.AmbientMult);
        Assert.Null(atomicSubset.LightmapName);
        Assert.Null(RenderWareSubSetFactory.TryResolveSecondaryTexture(provider, null));
    }

    [Fact]
    public void RenderWareGeometryMeshAssembler_TopologyBinMeshesAndVertexBuilding()
    {
        Assert.Equal(PrimitiveTopology.TriangleStrip, RenderWareGeometryMeshAssembler.SelectGeometryTopology(true, true));
        Assert.Equal(PrimitiveTopology.TriangleList, RenderWareGeometryMeshAssembler.SelectGeometryTopology(true, false));
        Assert.Equal(PrimitiveTopology.TriangleList, RenderWareGeometryMeshAssembler.SelectGeometryTopology(false, true));
        Assert.Equal(PrimitiveTopology.TriangleList, RenderWareGeometryMeshAssembler.SelectGeometryTopology(false, false));

        var binMesh = new BinMeshPLG_050E
        {
            numMeshes = 3,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = 3, vertexIndices = [0, 1, 2] },
                new BinMesh { materialIndex = 1, indexCount = 3, vertexIndices = [1, 2, 3] },
                new BinMesh { materialIndex = 99, indexCount = 3, vertexIndices = [0, 1, 2] }, // out of range -> skipped
            ]
        };
        SectionIdentifierProperty.SetValue(binMesh, Section.BinMeshPLG);

        List<BinMesh>[] grouped = RenderWareGeometryMeshAssembler.CollectBinMeshesByMaterial(
            new Extension_0003([binMesh]), materialCount: 2, out bool hasBinMeshes);

        Assert.True(hasBinMeshes);
        Assert.Single(grouped[0]);
        Assert.Single(grouped[1]);

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS | GeometryFlags.rpGEOMETRYPRELIT | GeometryFlags.rpGEOMETRYTEXTURED;
        geoStruct.morphTargets =
        [
            new MorphTarget
            {
                hasVertices = 1,
                vertices = [new Vertex3(1f, 2f, 3f)],
                hasNormals = 1,
                normals = [new Vertex3(0f, 1f, 0f)]
            }
        ];
        geoStruct.vertexColors = [new RenderWareFile.Color(10, 20, 30, 255)];
        geoStruct.textCoords = [new Vertex2(0.5f, 0.75f)];

        var vertexList = new List<Vector3>();
        VertexColoredTexturedNormalized[] verts = RenderWareGeometryMeshAssembler.BuildGeometryVertices(
            geoStruct,
            Matrix.Translation(10f, 0f, 0f),
            vertexList);

        Assert.Single(verts);
        Assert.Single(vertexList);
        Assert.Equal(new Vector3(11f, 2f, 3f), (Vector3)verts[0].Position);
        Assert.Equal(new Vector3(11f, 2f, 3f), vertexList[0]);
        Assert.Equal(new Vector3(0f, 1f, 0f), verts[0].Normal);
        Assert.Equal(new Vector2(0.5f, 0.75f), verts[0].TextureCoordinate);
        Assert.Equal(new SharpDX.Color(10, 20, 30, 255), verts[0].Color);
    }

    #endregion

    #region AssimpWorldSceneBuilder and AssimpClumpSceneBuilder Tests

    [Fact]
    public void AssimpWorldSceneBuilder_WorldToScene_TraversesPlaneAndAtomicSectors()
    {
        var leftSector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                vertexArray = [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
                uvArray = [new Vertex2(0f, 0f), new Vertex2(1f, 0f), new Vertex2(0f, 1f)],
                colorArray = [new RenderWareFile.Color(255, 0, 0, 255), new RenderWareFile.Color(0, 255, 0, 255), new RenderWareFile.Color(0, 0, 255, 255)],
                triangleArray = [new RenderWareFile.Triangle(0, 0, 1, 2)]
            },
            atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>())
        };
        SectionIdentifierProperty.SetValue(leftSector, Section.AtomicSector);

        var rightSector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                vertexArray = [new Vertex3(2f, 0f, 0f), new Vertex3(3f, 0f, 0f), new Vertex3(2f, 1f, 0f)],
                triangleArray = [new RenderWareFile.Triangle(1, 0, 1, 2)]
            },
            atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>())
        };
        SectionIdentifierProperty.SetValue(rightSector, Section.AtomicSector);

        var plane = (PlaneSector_000A)RuntimeHelpers.GetUninitializedObject(typeof(PlaneSector_000A));
        SectionIdentifierProperty.SetValue(plane, Section.PlaneSector);
        plane.leftSection = leftSector;
        plane.rightSection = rightSector;

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008([CreateMaterial(diffuseTextureName: "grass"), CreateMaterial(diffuseTextureName: null)]),
            firstWorldChunk = plane,
            worldExtension = new Extension_0003(Array.Empty<RWSection>())
        };

        var scene = new Scene { RootNode = new Node("Root") };
        AssimpWorldSceneBuilder.WorldToScene(scene, world, ".png", Matrix.Identity);

        Assert.Equal(2, scene.Materials.Count);
        Assert.Equal(2, scene.Meshes.Count);
        Assert.Equal("mesh_grass", scene.Meshes[0].Name);
        Assert.Equal("mesh_default_1", scene.Meshes[1].Name);
        Assert.Equal(0, scene.Meshes[0].MaterialIndex);
        Assert.Equal(1, scene.Meshes[1].MaterialIndex);
        Assert.Single(scene.Meshes[0].Faces);
        Assert.Single(scene.Meshes[1].Faces);
    }

    [Fact]
    public void AssimpClumpSceneBuilder_ClumpGeometryToScene_HandlesTriangleStripAndUnsupportedFlags()
    {
        var stripBinMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleStrip,
            numMeshes = 1,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = 0,
                    indexCount = 5,
                    // Includes a degenerate triangle (1,1,2) and valid alternating-winding strip
                    vertexIndices = [0, 1, 2, 3, 99] // 99 is out of range and must be skipped
                }
            ]
        };

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYTEXTURED;
        geoStruct.morphTargets =
        [
            new MorphTarget
            {
                hasVertices = 1,
                vertices =
                [
                    new Vertex3(0f, 0f, 0f),
                    new Vertex3(1f, 0f, 0f),
                    new Vertex3(0f, 1f, 0f),
                    new Vertex3(1f, 1f, 0f)
                ]
            }
        ];
        geoStruct.textCoords = [new Vertex2(0f, 0f), new Vertex2(1f, 0f), new Vertex2(0f, 1f), new Vertex2(1f, 1f)];
        geoStruct.triangles = Array.Empty<RenderWareFile.Triangle>();

        var geo = new Geometry_000F(
            new MaterialList_0008([CreateMaterial(diffuseTextureName: "wood")]),
            geoStruct,
            new Extension_0003([stripBinMesh]));

        var scene = new Scene { RootNode = new Node("Root") };
        AssimpClumpSceneBuilder.ClumpGeometryToScene(scene, geo, ".png", Matrix.Identity, Matrix.Identity);

        Mesh mesh = Assert.Single(scene.Meshes);
        Assert.Equal(4, mesh.VertexCount);
        Assert.Equal(2, mesh.FaceCount); // (0,1,2) and flipped (2,1,3); index 99 skipped
        Assert.Equal([0, 1, 2], mesh.Faces[0].Indices);
        Assert.Equal([2, 1, 3], mesh.Faces[1].Indices);

        // Unsupported BinMeshHeaderFlags must throw
        var badBinMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = (BinMeshHeaderFlags)999,
            numMeshes = 1,
            binMeshList = [new BinMesh { materialIndex = 0, indexCount = 3, vertexIndices = [0, 1, 2] }]
        };
        var badGeo = new Geometry_000F(
            new MaterialList_0008([CreateMaterial()]),
            geoStruct,
            new Extension_0003([badBinMesh]));

        Assert.Throws<Exception>(() =>
            AssimpClumpSceneBuilder.ClumpGeometryToScene(new Scene { RootNode = new Node("Root") }, badGeo, ".png", Matrix.Identity, Matrix.Identity));
    }

    #endregion
}
