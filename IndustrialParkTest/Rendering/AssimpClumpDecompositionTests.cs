using Assimp;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Numerics;
using Xunit;

namespace IndustrialParkTest.Rendering;

public class AssimpClumpDecompositionTests
{
    private struct RecordingBinMeshVisitor : IBinMeshTriangleVisitor
    {
        public List<(int Material, int V1, int V2, int V3)> Triangles;

        public RecordingBinMeshVisitor()
        {
            Triangles = [];
        }

        public void VisitTriangle(int materialIndex, int v1, int v2, int v3) =>
            Triangles.Add((materialIndex, v1, v2, v3));
    }

    private static Material_0007 CreateMaterial(string name) =>
        new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                color = new RenderWareFile.Color(255, 255, 255, 255),
                isTextured = 1,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture: new Texture_0006
            {
                textureStruct = new TextureStruct_0001(),
                diffuseTextureName = new String_0002(name),
                alphaTextureName = new String_0002(""),
                textureExtension = new Extension_0003()
            },
            materialExtension: new Extension_0003());

    private static Clump_0010 CreateClump(
        Material_0007[] materials,
        GeometryStruct_0001 geometryStruct,
        RWSection[] geometryExtensions = null) =>
        new Clump_0010(
            frameList: new FrameList_000E(
                [new Frame { rotationMatrix = RenderWareFile.Sections.Matrix3x3.Identity, position = new Vertex3(0f, 0f, 0f), parentFrame = -1 }],
                [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008(materials),
                    geometryStruct: geometryStruct,
                    geometryExtension: new Extension_0003(geometryExtensions ?? []))
            ]),
            atomicList:
            [
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender),
                    atomicExtension = new Extension_0003()
                }
            ],
            clumpExtension: new Extension_0003());

    [Fact]
    public void BuildExportScene_ClumpWithTruncatedAttributesOutOfRangeFirst_BackfillsAndPadsAcrossAllThreePaths()
    {
        // 5 vertices:
        //   v0: in range for all 4 channels
        //   v1: in range for UV0 and colors; out of range for normals (len 1) and UV1 (len 1)
        //   v2: in range for colors (len 3); out of range for normals (1), UV0 (2), UV1 (1)
        //   v3: out of range for all 4 channels (visited FIRST to trigger leading backfill)
        //   v4: out of range for all 4 channels (visited LAST to trigger trailing padding)
        Vertex3[] vertices =
        [
            new Vertex3(0f, 0f, 0f),
            new Vertex3(1f, 0f, 0f),
            new Vertex3(0f, 1f, 0f),
            new Vertex3(2f, 0f, 0f),
            new Vertex3(2f, 1f, 0f)
        ];
        Vertex3[] normals = [new Vertex3(0f, 0f, 1f)];
        Vertex2[] uv0 = [new Vertex2(0.1f, 0.2f), new Vertex2(0.3f, 0.4f)];
        Vertex2[] uv1 = [new Vertex2(0.6f, 0.7f)];
        RenderWareFile.Color[] colors =
        [
            new RenderWareFile.Color(255, 0, 0, 255),
            new RenderWareFile.Color(0, 255, 0, 255),
            new RenderWareFile.Color(0, 0, 255, 128)
        ];

        GeometryFlags flags = GeometryFlags.rpGEOMETRYPOSITIONS
            | GeometryFlags.rpGEOMETRYNORMALS
            | GeometryFlags.rpGEOMETRYTEXTURED
            | GeometryFlags.rpGEOMETRYTEXTURED2
            | GeometryFlags.rpGEOMETRYPRELIT;

        // Two triangles visiting vertices in order: [3, 0, 1] then [1, 2, 4]
        // Wait: for strip [3, 0, 1, 2, 2, 4] ->
        //   i=2 (even): (3, 0, 1)
        //   i=3 (odd):  (0, 1, 2) -> flipped to (1, 0, 2)
        //   Let's use two triangles with identical vertex visit order across all three paths:
        //   Tri 0: (3, 0, 1)
        //   Tri 1: (1, 0, 2) -> strip [3, 0, 1, 2] emits (3,0,1) at i=2 and (1,0,2) at i=3
        //   Tri 2: (1, 2, 4) -> strip [3, 0, 1, 2, 4] emits (1,2,4) at i=4 (even)!
        //   Unique vertex remapping order: 3 -> 0, 0 -> 1, 1 -> 2, 2 -> 3, 4 -> 4
        Clump_0010 geoClump = CreateClump(
            [CreateMaterial("trunc")],
            new GeometryStruct_0001
            {
                geometryFlags = flags,
                numTriangles = 3,
                numVertices = vertices.Length,
                numMorphTargets = 1,
                triangles =
                [
                    new RenderWareFile.Triangle(0, 3, 0, 1),
                    new RenderWareFile.Triangle(0, 1, 0, 2),
                    new RenderWareFile.Triangle(0, 1, 2, 4)
                ],
                textCoords = uv0,
                textCoords2 = uv1,
                vertexColors = colors,
                morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }]
            });

        var listPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = 9,
            binMeshList = [new BinMesh { materialIndex = 0, indexCount = 9, vertexIndices = [3, 0, 1, 1, 0, 2, 1, 2, 4] }]
        };
        Clump_0010 listClump = CreateClump(
            [CreateMaterial("trunc")],
            new GeometryStruct_0001
            {
                geometryFlags = flags,
                numTriangles = 0,
                numVertices = vertices.Length,
                numMorphTargets = 1,
                triangles = [],
                textCoords = uv0,
                textCoords2 = uv1,
                vertexColors = colors,
                morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }]
            },
            [listPlg]);

        var stripPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleStrip,
            numMeshes = 1,
            totalIndexCount = 5,
            binMeshList = [new BinMesh { materialIndex = 0, indexCount = 5, vertexIndices = [3, 0, 1, 2, 4] }]
        };
        Clump_0010 stripClump = CreateClump(
            [CreateMaterial("trunc")],
            new GeometryStruct_0001
            {
                geometryFlags = flags,
                numTriangles = 0,
                numVertices = vertices.Length,
                numMorphTargets = 1,
                triangles = [],
                textCoords = uv0,
                textCoords2 = uv1,
                vertexColors = colors,
                morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }]
            },
            [stripPlg]);

        Vector3 zeroVec = new(0f, 0f, 0f);
        Vector4 whiteColor = new(1f, 1f, 1f, 1f);

        foreach (Clump_0010 clump in new[] { geoClump, listClump, stripClump })
        {
            Scene scene = Assimp_IO.BuildExportScene([clump], ".png", SharpDX.Matrix.Identity);
            Mesh mesh = Assert.Single(scene.Meshes);

            Assert.Equal(5, mesh.VertexCount);
            Assert.Equal(3, mesh.FaceCount);
            Assert.Equal(mesh.FaceCount, mesh.Faces.Capacity);
            Assert.Equal(mesh.VertexCount, mesh.Vertices.Capacity);
            Assert.Equal(mesh.VertexCount, mesh.Normals.Count);
            Assert.Equal(mesh.VertexCount, mesh.Normals.Capacity);
            Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[0].Count);
            Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[0].Capacity);
            Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[1].Count);
            Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[1].Capacity);
            Assert.Equal(mesh.VertexCount, mesh.VertexColorChannels[0].Count);
            Assert.Equal(mesh.VertexCount, mesh.VertexColorChannels[0].Capacity);

            // Remapped indices: 0->v3, 1->v0, 2->v1, 3->v2, 4->v4
            Assert.Equal(new Vector3(2f, 0f, 0f), mesh.Vertices[0]);
            Assert.Equal(new Vector3(0f, 0f, 0f), mesh.Vertices[1]);
            Assert.Equal(new Vector3(1f, 0f, 0f), mesh.Vertices[2]);
            Assert.Equal(new Vector3(0f, 1f, 0f), mesh.Vertices[3]);
            Assert.Equal(new Vector3(2f, 1f, 0f), mesh.Vertices[4]);

            // Normals: only v0 (mapped index 1) has normal (0,0,1); others padded to (0,0,0)
            Assert.Equal(zeroVec, mesh.Normals[0]);
            Assert.Equal(new Vector3(0f, 0f, 1f), mesh.Normals[1]);
            Assert.Equal(zeroVec, mesh.Normals[2]);
            Assert.Equal(zeroVec, mesh.Normals[3]);
            Assert.Equal(zeroVec, mesh.Normals[4]);

            // UV0: v0 (idx 1) and v1 (idx 2) populated; v3 (idx 0), v2 (idx 3), v4 (idx 4) padded to (0,0,0)
            Assert.Equal(zeroVec, mesh.TextureCoordinateChannels[0][0]);
            Assert.Equal(new Vector3(0.1f, 0.2f, 0f), mesh.TextureCoordinateChannels[0][1]);
            Assert.Equal(new Vector3(0.3f, 0.4f, 0f), mesh.TextureCoordinateChannels[0][2]);
            Assert.Equal(zeroVec, mesh.TextureCoordinateChannels[0][3]);
            Assert.Equal(zeroVec, mesh.TextureCoordinateChannels[0][4]);

            // UV1: only v0 (idx 1) populated; others padded to (0,0,0)
            Assert.Equal(zeroVec, mesh.TextureCoordinateChannels[1][0]);
            Assert.Equal(new Vector3(0.6f, 0.7f, 0f), mesh.TextureCoordinateChannels[1][1]);
            Assert.Equal(zeroVec, mesh.TextureCoordinateChannels[1][2]);
            Assert.Equal(zeroVec, mesh.TextureCoordinateChannels[1][3]);
            Assert.Equal(zeroVec, mesh.TextureCoordinateChannels[1][4]);

            // Colors: v0 (idx 1), v1 (idx 2), v2 (idx 3) populated; v3 (idx 0) and v4 (idx 4) padded to (1,1,1,1)
            Assert.Equal(whiteColor, mesh.VertexColorChannels[0][0]);
            Assert.Equal(new Vector4(1f, 0f, 0f, 1f), mesh.VertexColorChannels[0][1]);
            Assert.Equal(new Vector4(0f, 1f, 0f, 1f), mesh.VertexColorChannels[0][2]);
            Assert.Equal(new Vector4(0f, 0f, 1f, 128f / 255f), mesh.VertexColorChannels[0][3]);
            Assert.Equal(whiteColor, mesh.VertexColorChannels[0][4]);
        }
    }

    [Fact]
    public void BuildExportScene_ClumpWithTruncatedAttributes_IsolatesUnusedChannelsPerMaterial()
    {
        // 9 vertices across 3 materials:
        //   mat 0 uses v0, v1, v2 -> all 4 channels in range
        //   mat 1 uses v3, v4, v5 -> only UV0 (length 6) is in range; normals/UV1/colors (length 3) out of range
        //   mat 2 uses v6, v7, v8 -> no channels in range
        Vertex3[] vertices = new Vertex3[9];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vertex3(i, 0f, 0f);

        Vertex3[] normals = [new Vertex3(0f, 1f, 0f), new Vertex3(0f, 1f, 0f), new Vertex3(0f, 1f, 0f)];
        Vertex2[] uv0 =
        [
            new Vertex2(0f, 0f), new Vertex2(0.1f, 0f), new Vertex2(0.2f, 0f),
            new Vertex2(0.3f, 0f), new Vertex2(0.4f, 0f), new Vertex2(0.5f, 0f)
        ];
        Vertex2[] uv1 = [new Vertex2(1f, 0f), new Vertex2(1f, 0.5f), new Vertex2(1f, 1f)];
        RenderWareFile.Color[] colors =
        [
            new RenderWareFile.Color(10, 20, 30, 255),
            new RenderWareFile.Color(40, 50, 60, 255),
            new RenderWareFile.Color(70, 80, 90, 255)
        ];

        GeometryFlags flags = GeometryFlags.rpGEOMETRYPOSITIONS
            | GeometryFlags.rpGEOMETRYNORMALS
            | GeometryFlags.rpGEOMETRYTEXTURED
            | GeometryFlags.rpGEOMETRYTEXTURED2
            | GeometryFlags.rpGEOMETRYPRELIT;

        Clump_0010 geoClump = CreateClump(
            [CreateMaterial("m0"), CreateMaterial("m1"), CreateMaterial("m2")],
            new GeometryStruct_0001
            {
                geometryFlags = flags,
                numTriangles = 3,
                numVertices = vertices.Length,
                numMorphTargets = 1,
                triangles =
                [
                    new RenderWareFile.Triangle(0, 0, 1, 2),
                    new RenderWareFile.Triangle(1, 3, 4, 5),
                    new RenderWareFile.Triangle(2, 6, 7, 8)
                ],
                textCoords = uv0,
                textCoords2 = uv1,
                vertexColors = colors,
                morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }]
            });

        var binPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 3,
            totalIndexCount = 9,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = 3, vertexIndices = [0, 1, 2] },
                new BinMesh { materialIndex = 1, indexCount = 3, vertexIndices = [3, 4, 5] },
                new BinMesh { materialIndex = 2, indexCount = 3, vertexIndices = [6, 7, 8] }
            ]
        };
        Clump_0010 binClump = CreateClump(
            [CreateMaterial("m0"), CreateMaterial("m1"), CreateMaterial("m2")],
            new GeometryStruct_0001
            {
                geometryFlags = flags,
                numTriangles = 0,
                numVertices = vertices.Length,
                numMorphTargets = 1,
                triangles = [],
                textCoords = uv0,
                textCoords2 = uv1,
                vertexColors = colors,
                morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }]
            },
            [binPlg]);

        foreach (Clump_0010 clump in new[] { geoClump, binClump })
        {
            Scene scene = Assimp_IO.BuildExportScene([clump], ".png", SharpDX.Matrix.Identity);
            Assert.Equal(3, scene.MeshCount);

            Mesh m0 = scene.Meshes[0];
            Assert.Equal(3, m0.Normals.Count);
            Assert.Equal(3, m0.Normals.Capacity);
            Assert.Equal(3, m0.TextureCoordinateChannels[0].Count);
            Assert.Equal(3, m0.TextureCoordinateChannels[0].Capacity);
            Assert.Equal(3, m0.TextureCoordinateChannels[1].Count);
            Assert.Equal(3, m0.TextureCoordinateChannels[1].Capacity);
            Assert.Equal(3, m0.VertexColorChannels[0].Count);
            Assert.Equal(3, m0.VertexColorChannels[0].Capacity);

            Mesh m1 = scene.Meshes[1];
            Assert.Empty(m1.Normals);
            Assert.Equal(0, m1.Normals.Capacity);
            Assert.Equal(3, m1.TextureCoordinateChannels[0].Count);
            Assert.Equal(3, m1.TextureCoordinateChannels[0].Capacity);
            Assert.Empty(m1.TextureCoordinateChannels[1]);
            Assert.Equal(0, m1.TextureCoordinateChannels[1].Capacity);
            Assert.Empty(m1.VertexColorChannels[0]);
            Assert.Equal(0, m1.VertexColorChannels[0].Capacity);

            Mesh m2 = scene.Meshes[2];
            Assert.Empty(m2.Normals);
            Assert.Equal(0, m2.Normals.Capacity);
            Assert.Empty(m2.TextureCoordinateChannels[0]);
            Assert.Equal(0, m2.TextureCoordinateChannels[0].Capacity);
            Assert.Empty(m2.TextureCoordinateChannels[1]);
            Assert.Equal(0, m2.TextureCoordinateChannels[1].Capacity);
            Assert.Empty(m2.VertexColorChannels[0]);
            Assert.Equal(0, m2.VertexColorChannels[0].Capacity);
        }
    }

    [Fact]
    public void RenderWareBinMeshDecoder_HandlesStripWindingDegeneratesListBoundsAndMaterialFilter()
    {
        var stripPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleStrip,
            binMeshList =
            [
                // i=2 even: (0,1,2)
                // i=3 odd:  (1,2,3) -> (2,1,3)
                // i=4 even: (2,3,3) -> degenerate
                // i=5 odd:  (3,3,4) -> degenerate
                // i=6 even: (3,4,99) -> out of bounds
                new BinMesh { materialIndex = 0, vertexIndices = [0, 1, 2, 3, 3, 4, 99] },
                new BinMesh { materialIndex = 1, vertexIndices = [1, 2, 4] },
                new BinMesh { materialIndex = 5, vertexIndices = [0, 1, 2] }, // out-of-range material
                new BinMesh { materialIndex = 0, vertexIndices = null }
            ]
        };

        var listPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            binMeshList =
            [
                // (0,1,2) valid, (1,99,2) OOB, trailing [3,4] incomplete
                new BinMesh { materialIndex = 1, vertexIndices = [0, 1, 2, 1, 99, 2, 3, 4] }
            ]
        };

        RWSection[] sections = [new Extension_0003(), stripPlg, listPlg];

        var allVisitor = new RecordingBinMeshVisitor();
        bool hasBinMesh = RenderWareBinMeshDecoder.DecodeSections(sections, materialCount: 2, vertexCount: 5, ref allVisitor);
        Assert.True(hasBinMesh);
        Assert.Equal(
            [(0, 0, 1, 2), (0, 2, 1, 3), (1, 1, 2, 4), (1, 0, 1, 2)],
            allVisitor.Triangles);

        var mat1Visitor = new RecordingBinMeshVisitor();
        bool hasFiltered = RenderWareBinMeshDecoder.DecodeSectionsForMaterial(sections, materialFilter: 1, vertexCount: 5, ref mat1Visitor);
        Assert.True(hasFiltered);
        Assert.Equal(
            [(1, 1, 2, 4), (1, 0, 1, 2)],
            mat1Visitor.Triangles);

        var emptyVisitor = new RecordingBinMeshVisitor();
        Assert.False(RenderWareBinMeshDecoder.DecodeSections(null, 2, 5, ref emptyVisitor));
        Assert.False(RenderWareBinMeshDecoder.DecodeSections([new Extension_0003()], 2, 5, ref emptyVisitor));
        Assert.Empty(emptyVisitor.Triangles);
    }

    [Fact]
    public void RenderWareBinMeshDecoder_UnsupportedHeaderFlags_ThrowsExpectedMessageEvenWithZeroVertices()
    {
        var badPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = (BinMeshHeaderFlags)2,
            binMeshList = null
        };

        var visitor = new RecordingBinMeshVisitor();
        Exception ex = Assert.Throws<Exception>(() =>
            RenderWareBinMeshDecoder.DecodeSections([badPlg], materialCount: 1, vertexCount: 0, ref visitor));
        Assert.Equal("Unsupported BinMeshHeaderFlags", ex.Message);
    }

    [Fact]
    public void AssimpMaterialMeshCounter_ContiguousAndInterleavedExactRecount_ComputesExactCountsAndAttributeFlags()
    {
        // Vertices 0..5; mat 0 uses {0,1,2,3} interleaved; mat 1 uses {3,4,5} contiguous.
        RenderWareFile.Triangle[] triangles =
        [
            new RenderWareFile.Triangle(0, 0, 1, 2),
            new RenderWareFile.Triangle(1, 3, 4, 5),
            new RenderWareFile.Triangle(0, 1, 2, 3), // interleaved mat 0 shares v1, v2
            new RenderWareFile.Triangle(99, 0, 1, 2), // OOB material
            new RenderWareFile.Triangle(0, 0, 1, 99)  // OOB vertex
        ];

        var attrLengths = new AttributeChannelLengths(normalsLength: 3, texCoords0Length: 6, texCoords1Length: 0, vertexColorsLength: 2);
        MaterialMeshCounts triCounts = AssimpMaterialMeshCounter.CountTriangles(triangles, materialCount: 2, vertexCount: 6, attrLengths);

        Assert.True(triCounts.HasGeometry);
        Assert.Equal([2, 1], triCounts.FaceCounts);
        Assert.Equal([4, 3], triCounts.UniqueVertexCounts);
        Assert.Equal(MaterialAttributeFlags.Normals | MaterialAttributeFlags.TexCoords0 | MaterialAttributeFlags.VertexColors, triCounts.AttributeFlags[0]);
        Assert.Equal(MaterialAttributeFlags.TexCoords0, triCounts.AttributeFlags[1]);

        var binPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, vertexIndices = [0, 1, 2] },
                new BinMesh { materialIndex = 1, vertexIndices = [3, 4, 5] },
                new BinMesh { materialIndex = 0, vertexIndices = [1, 2, 3] }
            ]
        };

        MaterialMeshCounts binCounts = AssimpMaterialMeshCounter.CountBinMeshSections([binPlg], materialCount: 2, vertexCount: 6, attrLengths);
        Assert.True(binCounts.HasGeometry);
        Assert.Equal(triCounts.FaceCounts, binCounts.FaceCounts);
        Assert.Equal(triCounts.UniqueVertexCounts, binCounts.UniqueVertexCounts);
        Assert.Equal(triCounts.AttributeFlags, binCounts.AttributeFlags);
    }

    [Fact]
    public void AssimpMaterialMeshCounter_MoreThan64InterleavedMaterials_CapsUniqueCountsAtVertexCount()
    {
        const int materialCount = AssimpMaterialMeshCounter.ExactInterleavedRecountThreshold + 6; // 70 > 64
        const int vertexCount = 4;

        // 3 interleaved passes over 70 materials, each emitting 1 triangle on the same 3 vertices (0, 1, 2).
        // Without exact recount, first-pass unique count per material would be 9 (> vertexCount = 4), so cap must clamp to 4.
        var triangles = new RenderWareFile.Triangle[materialCount * 3];
        var bins = new BinMesh[materialCount * 3];
        int idx = 0;
        for (int pass = 0; pass < 3; pass++)
        {
            for (int m = 0; m < materialCount; m++)
            {
                triangles[idx] = new RenderWareFile.Triangle((ushort)m, 0, 1, 2);
                bins[idx] = new BinMesh { materialIndex = m, vertexIndices = [0, 1, 2] };
                idx++;
            }
        }

        MaterialMeshCounts triCounts = AssimpMaterialMeshCounter.CountTriangles(triangles, materialCount, vertexCount);
        MaterialMeshCounts binCounts = AssimpMaterialMeshCounter.CountBinMeshSections(
            [new BinMeshPLG_050E { binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList, binMeshList = bins }],
            materialCount,
            vertexCount);

        for (int m = 0; m < materialCount; m++)
        {
            Assert.Equal(3, triCounts.FaceCounts[m]);
            Assert.Equal(vertexCount, triCounts.UniqueVertexCounts[m]);
            Assert.Equal(3, binCounts.FaceCounts[m]);
            Assert.Equal(vertexCount, binCounts.UniqueVertexCounts[m]);
        }
    }
}
