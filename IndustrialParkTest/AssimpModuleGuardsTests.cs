using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class AssimpModuleGuardsTests
{
    private static Material_0007 CreateRwMaterial(
        byte r = 200,
        byte g = 150,
        byte b = 100,
        byte a = 255,
        int isTextured = 0,
        Texture_0006 texture = null) =>
        new(
            new MaterialStruct_0001
            {
                color = new RenderWareFile.Color(r, g, b, a),
                isTextured = isTextured,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture,
            new Extension_0003());

    [Theory]
    [InlineData(TextureWrapMode.Clamp, TextureAddressMode.TEXTUREADDRESSCLAMP)]
    [InlineData(TextureWrapMode.Decal, TextureAddressMode.TEXTUREADDRESSBORDER)]
    [InlineData(TextureWrapMode.Mirror, TextureAddressMode.TEXTUREADDRESSMIRROR)]
    [InlineData(TextureWrapMode.Wrap, TextureAddressMode.TEXTUREADDRESSWRAP)]
    [InlineData((TextureWrapMode)999, TextureAddressMode.TEXTUREADDRESSWRAP)]
    public void AssimpMathAndMaterialHelpers_RWTextureAddressModeFromAssimp_MapsExpectedModes(
        TextureWrapMode input, TextureAddressMode expected)
    {
        Assert.Equal(expected, AssimpMathAndMaterialHelpers.RWTextureAddressModeFromAssimp(input));
        Assert.Equal(expected, Assimp_IO.RWTextureAddressModeFromAssimp(input));
    }

    [Fact]
    public void AssimpMathAndMaterialHelpers_RWTextureFromAssimpMaterial_HandlesNullAndValidFilePaths()
    {
        Texture_0006 withPath = AssimpMathAndMaterialHelpers.RWTextureFromAssimpMaterial(new TextureSlot
        {
            FilePath = "folder/brick_wall.png",
            WrapModeU = TextureWrapMode.Clamp,
            WrapModeV = TextureWrapMode.Mirror
        });

        Assert.Equal("brick_wall", withPath.diffuseTextureName.stringString);
        Assert.Equal(TextureAddressMode.TEXTUREADDRESSCLAMP, withPath.AddressModeU);
        Assert.Equal(TextureAddressMode.TEXTUREADDRESSMIRROR, withPath.AddressModeV);

        Texture_0006 withNullPath = AssimpMathAndMaterialHelpers.RWTextureFromAssimpMaterial(new TextureSlot
        {
            FilePath = null,
            WrapModeU = TextureWrapMode.Wrap,
            WrapModeV = TextureWrapMode.Wrap
        });

        Assert.Equal(string.Empty, withNullPath.diffuseTextureName.stringString);
    }

    [Fact]
    public void AssimpMathAndMaterialHelpers_TryGetDiffuseTextureNameAndCreateMaterial_HandleNullAndMalformedTextures()
    {
        Material_0007 validTextured = CreateRwMaterial(
            isTextured: 1,
            texture: new Texture_0006 { diffuseTextureName = new String_0002("grass") });
        Material_0007 untextured = CreateRwMaterial(isTextured: 0);
        Material_0007 nullTexture = CreateRwMaterial(isTextured: 1, texture: null);
        Material_0007 nullDiffuseStringSection = CreateRwMaterial(
            isTextured: 1,
            texture: new Texture_0006 { diffuseTextureName = null });
        Material_0007 nullStringValue = CreateRwMaterial(
            isTextured: 1,
            texture: new Texture_0006 { diffuseTextureName = new String_0002((string)null) });

        Assert.True(AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(validTextured, out string validName));
        Assert.Equal("grass", validName);

        Assert.False(AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(untextured, out _));
        Assert.False(AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(nullTexture, out _));
        Assert.False(AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(nullDiffuseStringSection, out _));
        Assert.False(AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(nullStringValue, out _));
        Assert.False(AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(null, out _));

        Material createdValid = AssimpMathAndMaterialHelpers.CreateAssimpMaterial(validTextured, ".png", "mat_0", out string texName);
        Assert.Equal("grass", texName);
        Assert.Equal("mat_grass", createdValid.Name);
        Assert.Equal("grass.png", createdValid.TextureDiffuse.FilePath);

        Material createdNullTex = AssimpMathAndMaterialHelpers.CreateAssimpMaterial(nullTexture, ".png", "mat_1", out string missingTexName);
        Assert.Null(missingTexName);
        Assert.Equal("mat_1", createdNullTex.Name);
        Assert.False(createdNullTex.HasTextureDiffuse);

        Material createdFromNullMat = AssimpMathAndMaterialHelpers.CreateAssimpMaterial(null, ".png", "default", out string nullMatTex);
        Assert.Null(nullMatTex);
        Assert.Equal("default", createdFromNullMat.Name);
        Assert.Equal(1f, createdFromNullMat.ColorDiffuse.X);
    }

    [Fact]
    public void BuildDFFFromScene_EmptyScene_ReturnsEmptyClumpWithoutCrashing()
    {
        var emptyScene = new Scene { RootNode = new Node("root") };

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(emptyScene));

        Assert.Empty(clump.geometryList.geometryList);
        Assert.Empty(clump.atomicList);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BuildDFFFromScene_ZeroVertexMesh_ReturnsDefaultBoundingSphereWithoutCrashing(bool multiAtomic, bool binMesh)
    {
        var scene = new Scene { RootNode = new Node("root") };
        scene.Materials.Add(new Material { Name = "mat0" });
        scene.Meshes.Add(new Mesh("emptyMesh", PrimitiveType.Triangle) { MaterialIndex = 0 });
        scene.RootNode.MeshIndices.Add(0);

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                MultiAtomic = multiAtomic,
                BinMesh = binMesh,
                GeoTriangles = true
            }));

        Geometry_000F geo = Assert.Single(clump.geometryList.geometryList);
        Assert.Equal(0, geo.geometryStruct.numVertices);
        Assert.Equal(0, geo.geometryStruct.numTriangles);
        MorphTarget target = Assert.Single(geo.geometryStruct.morphTargets);
        Assert.Equal(new Vertex3(0f, 0f, 0f), target.sphereCenter);
        Assert.Equal(0f, target.radius);
    }

    [Fact]
    public void BuildBSPFromScene_ValidScene_BuildsWorldWithBoundsFlagsAndBinMesh()
    {
        var scene = new Scene { RootNode = new Node("root") };
        scene.Materials.Add(new Material { Name = "mat0" });

        var mesh = new Mesh("floor", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh.Vertices.AddRange([new(-2f, 0f, 1f), new(4f, 3f, 1f), new(-2f, 3f, 5f)]);
        mesh.Normals.AddRange([new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f)]);
        mesh.TextureCoordinateChannels[0].AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f)]);
        mesh.VertexColorChannels[0].AddRange([new(1f, 0f, 0f, 1f), new(0f, 1f, 0f, 1f), new(0f, 0f, 1f, 1f)]);
        mesh.Faces.Add(new Face([0, 1, 2]));
        scene.Meshes.Add(mesh);
        scene.RootNode.MeshIndices.Add(0);

        World_000B world = Assert.IsType<World_000B>(Assimp_IO.BuildBSPFromScene(
            scene,
            new ImportModelSettings
            {
                Normals = true,
                TexCoords = true,
                VertexColors = true,
                IgnoreMeshColors = false,
                TriStrips = false
            }));

        Assert.Equal(3u, world.worldStruct.numVertices);
        Assert.Equal(1u, world.worldStruct.numTriangles);
        Assert.Equal(new Vertex3(-2f, 0f, 1f), world.worldStruct.boxMinimum);
        Assert.Equal(new Vertex3(4f, 3f, 5f), world.worldStruct.boxMaximum);
        Assert.True(world.worldStruct.worldFlags.HasFlag(WorldFlags.HasNormals));
        Assert.True(world.worldStruct.worldFlags.HasFlag(WorldFlags.HasOneSetOfTextCoords));
        Assert.True(world.worldStruct.worldFlags.HasFlag(WorldFlags.HasVertexColors));
        Assert.True(world.worldStruct.worldFlags.HasFlag(WorldFlags.ModulateMaterialColors));

        AtomicSector_0009 sector = Assert.IsType<AtomicSector_0009>(world.firstWorldChunk);
        Assert.Equal(3, sector.atomicSectorStruct.numVertices);
        Assert.Equal(1, sector.atomicSectorStruct.numTriangles);
        Assert.Single(sector.atomicSectorExtension.extensionSectionList.OfType<BinMeshPLG_050E>());
    }

    [Fact]
    public void BuildBSPFromScene_EmptyScene_ThrowsArgumentExceptionInsteadOfInvalidOperationException()
    {
        var emptyScene = new Scene { RootNode = new Node("root") };

        ArgumentException ex = Assert.Throws<ArgumentException>(() => Assimp_IO.BuildBSPFromScene(emptyScene));
        Assert.Contains("no geometry", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildBSPFromScene_ZeroVertexMesh_ReturnsValidEmptyBoundsWorld()
    {
        var scene = new Scene { RootNode = new Node("root") };
        scene.Materials.Add(new Material { Name = "mat0" });
        scene.Meshes.Add(new Mesh("degenerate", PrimitiveType.Triangle) { MaterialIndex = 0 });
        scene.RootNode.MeshIndices.Add(0);

        World_000B world = Assert.IsType<World_000B>(Assimp_IO.BuildBSPFromScene(scene));

        Assert.Equal(0u, world.worldStruct.numVertices);
        Assert.Equal(0u, world.worldStruct.numTriangles);
        Assert.Equal(new Vertex3(0f, 0f, 0f), world.worldStruct.boxMinimum);
        Assert.Equal(new Vertex3(0f, 0f, 0f), world.worldStruct.boxMaximum);
    }

    [Fact]
    public void AssimpBspImporter_BuildWorldFromClump_MissingMorphTargetsThrowsArgumentException()
    {
        Clump_0010 clumpWithoutMorphTargets = new(
            new FrameList_000E([new Frame()], [new Extension_0003()]),
            new GeometryList_001A([
                new Geometry_000F(
                    new MaterialList_0008([]),
                    new GeometryStruct_0001
                    {
                        morphTargets = [],
                        triangles = []
                    },
                    new Extension_0003())
            ]),
            [],
            new Extension_0003());

        ArgumentException ex = Assert.Throws<ArgumentException>(() =>
            AssimpBspImporter.BuildWorldFromClump(clumpWithoutMorphTargets));
        Assert.Contains("morph targets", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildExportScene_WorldWithNullMaterialTexturesAndNullAtomicExtension_ExportsSafely()
    {
        var nativeSectorStruct = new AtomicSectorStruct_0001();
        typeof(AtomicSectorStruct_0001).GetProperty(nameof(AtomicSectorStruct_0001.isNativeData))!.SetValue(nativeSectorStruct, true);

        World_000B nativeWorldWithNullExtension = new()
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008([]),
            firstWorldChunk = new AtomicSector_0009
            {
                atomicSectorStruct = nativeSectorStruct,
                atomicSectorExtension = null
            },
            worldExtension = new Extension_0003()
        };

        World_000B worldWithNullTextures = new()
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008([
                CreateRwMaterial(isTextured: 1, texture: null),
                CreateRwMaterial(isTextured: 1, texture: new Texture_0006 { diffuseTextureName = null }),
                CreateRwMaterial(isTextured: 1, texture: new Texture_0006 { diffuseTextureName = new String_0002((string)null) }),
                CreateRwMaterial(isTextured: 1, texture: new Texture_0006 { diffuseTextureName = new String_0002("valid_tex") })
            ]),
            firstWorldChunk = new AtomicSector_0009
            {
                atomicSectorStruct = new AtomicSectorStruct_0001
                {
                    vertexArray = [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
                    triangleArray =
                    [
                        new RenderWareFile.Triangle(0, 0, 1, 2),
                        new RenderWareFile.Triangle(3, 0, 1, 2)
                    ]
                },
                atomicSectorExtension = new Extension_0003()
            },
            worldExtension = new Extension_0003()
        };

        Scene scene = Assimp_IO.BuildExportScene([nativeWorldWithNullExtension, worldWithNullTextures], ".png", SharpDX.Matrix.Identity);

        Assert.Equal(4, scene.MaterialCount);
        Assert.Equal("mat_0", scene.Materials[0].Name);
        Assert.False(scene.Materials[0].HasTextureDiffuse);
        Assert.Equal("mat_1", scene.Materials[1].Name);
        Assert.False(scene.Materials[1].HasTextureDiffuse);
        Assert.Equal("mat_2", scene.Materials[2].Name);
        Assert.False(scene.Materials[2].HasTextureDiffuse);
        Assert.Equal("mat_valid_tex", scene.Materials[3].Name);
        Assert.Equal("valid_tex.png", scene.Materials[3].TextureDiffuse.FilePath);

        Assert.Equal(2, scene.MeshCount);
        Assert.Equal("mesh_default_0", scene.Meshes[0].Name);
        Assert.Equal("mesh_valid_tex", scene.Meshes[1].Name);
    }

    [Fact]
    public void BuildExportScene_ClumpWithNullMaterialTextures_ExportsSafely()
    {
        Clump_0010 clump = new(
            new FrameList_000E([new Frame()], [new Extension_0003()]),
            new GeometryList_001A([
                new Geometry_000F(
                    new MaterialList_0008([
                        CreateRwMaterial(isTextured: 1, texture: null),
                        CreateRwMaterial(isTextured: 1, texture: new Texture_0006 { diffuseTextureName = null })
                    ]),
                    new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                        numVertices = 3,
                        numTriangles = 2,
                        numMorphTargets = 1,
                        triangles =
                        [
                            new RenderWareFile.Triangle(0, 0, 1, 2),
                            new RenderWareFile.Triangle(1, 0, 1, 2)
                        ],
                        morphTargets =
                        [
                            new MorphTarget
                            {
                                hasVertices = 1,
                                vertices = [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)]
                            }
                        ]
                    },
                    new Extension_0003())
            ]),
            [
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender),
                    atomicExtension = new Extension_0003()
                }
            ],
            new Extension_0003());

        Scene scene = Assimp_IO.BuildExportScene([clump], ".png", SharpDX.Matrix.Identity);

        Assert.Equal(2, scene.MaterialCount);
        Assert.All(scene.Materials, m =>
        {
            Assert.Equal("default", m.Name);
            Assert.False(m.HasTextureDiffuse);
        });
        Assert.Equal(2, scene.MeshCount);
        Assert.All(scene.Meshes, m => Assert.Equal("mesh_default", m.Name));
    }

    [Fact]
    public void AssimpNativeDataExporter_OutOfRangeMaterialAttributeAndVertexIndices_SkipsMalformedEntriesAndKeepsChannelsAligned()
    {
        Scene scene = new();
        scene.Materials.Add(new Material { Name = "mat_valid" });

        NativeDataGC nativeData = new()
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 0f, 1f)],
                    rwGCNVertexAttribute.rwGCNVA_NRM),
                new VertexAttribute<RenderWareFile.Color>(
                    [new RenderWareFile.Color(255, 128, 64, 255)],
                    rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(
                    [new Vertex2(0.5f, 0.25f)],
                    rwGCNVertexAttribute.rwGCNVA_TEX0)
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = -1,
                    strips =
                    [
                        new TriangleStrip { indices = new List<ushort[]> { new ushort[] { 0, 0, 0, 0 }, new ushort[] { 1, 0, 0, 0 }, new ushort[] { 2, 0, 0, 0 } } }
                    ]
                },
                new TriangleDeclaration
                {
                    MaterialIndex = 5,
                    strips =
                    [
                        new TriangleStrip { indices = new List<ushort[]> { new ushort[] { 0, 0, 0, 0 }, new ushort[] { 1, 0, 0, 0 }, new ushort[] { 2, 0, 0, 0 } } }
                    ]
                },
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        new TriangleStrip
                        {
                            indices = new List<ushort[]>
                            {
                                new ushort[] { 0, 0, 0, 0 },        // valid v0
                                new ushort[] { 1, 0, 99, 0 },       // bad CLR0 -> entire vertex must be skipped before appending POS/NRM
                                new ushort[] { 2, 99, 0, 0 },       // bad NRM -> skipped
                                new ushort[] { 99, 0, 0, 0 },       // bad POS -> skipped
                                new ushort[] { 1, 0, 0, 99 },       // bad TEX0 -> skipped
                                new ushort[] { 1, 0, 0, 0, 0 },     // length > attr.Length -> skipped
                                new ushort[] { 1, 0, 0, 0 },        // valid v1
                                new ushort[] { 2, 0, 0, 0 }         // valid v2
                            }
                        }
                    ]
                }
            ]
        };

        AssimpNativeDataExporter.GetNativeTriangleList(scene, nativeData, totalMaterials: 0, transform: SharpDX.Matrix.Identity);

        Mesh mesh = Assert.Single(scene.Meshes);
        Assert.Equal("mesh_valid_1", mesh.Name);
        Assert.Equal(0, mesh.MaterialIndex);
        Assert.Equal(3, mesh.VertexCount);
        Assert.Equal(3, mesh.Normals.Count);
        Assert.Equal(3, mesh.VertexColorChannels[0].Count);
        Assert.Equal(3, mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(1, mesh.FaceCount);
    }
}
