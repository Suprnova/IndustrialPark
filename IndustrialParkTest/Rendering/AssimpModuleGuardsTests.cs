using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest.Rendering;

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
    public void AssimpBspImporter_NormalizeBspSettings_ForcesCollTreeFalse()
    {
        ImportModelSettings normalizedFromTrue = AssimpBspImporter.NormalizeBspSettings(new ImportModelSettings
        {
            TriStrips = true,
            FlipUVs = true,
            IgnoreMeshColors = false,
            VertexColors = true,
            TexCoords = false,
            Normals = false,
            GeoTriangles = false,
            MultiAtomic = true,
            NativeData = true,
            BinMesh = false,
            CollTree = true
        });

        Assert.False(normalizedFromTrue.CollTree);
        Assert.True(normalizedFromTrue.GeoTriangles);
        Assert.False(normalizedFromTrue.MultiAtomic);
        Assert.False(normalizedFromTrue.NativeData);
        Assert.True(normalizedFromTrue.BinMesh);
        Assert.True(normalizedFromTrue.TriStrips);
        Assert.True(normalizedFromTrue.FlipUVs);
        Assert.False(normalizedFromTrue.IgnoreMeshColors);
        Assert.True(normalizedFromTrue.VertexColors);
        Assert.False(normalizedFromTrue.TexCoords);
        Assert.False(normalizedFromTrue.Normals);

        ImportModelSettings normalizedFromNull = AssimpBspImporter.NormalizeBspSettings(null);

        Assert.False(normalizedFromNull.CollTree);
        Assert.True(normalizedFromNull.GeoTriangles);
        Assert.False(normalizedFromNull.MultiAtomic);
        Assert.False(normalizedFromNull.NativeData);
        Assert.True(normalizedFromNull.BinMesh);
        Assert.True(normalizedFromNull.IgnoreMeshColors);
        Assert.True(normalizedFromNull.TexCoords);
        Assert.True(normalizedFromNull.Normals);
    }

    [Fact]
    public void BuildBSPFromScene_CollTreeTrueAndFalse_ProduceByteIdenticalWorldWithoutCollSector()
    {
        var scene = new Scene { RootNode = new Node("root") };
        scene.Materials.Add(new Material { Name = "mat0" });

        var mesh = new Mesh("terrain", PrimitiveType.Triangle) { MaterialIndex = 0 };
        const int gridQuads = 4;
        const int vertsPerSide = gridQuads + 1;
        for (int z = 0; z < vertsPerSide; z++)
        {
            for (int x = 0; x < vertsPerSide; x++)
            {
                mesh.Vertices.Add(new Vector3(x * 2f, (x + z) * 0.25f, z * 2f));
                mesh.Normals.Add(new Vector3(0f, 1f, 0f));
                mesh.TextureCoordinateChannels[0].Add(new Vector3((float)x / gridQuads, (float)z / gridQuads, 0f));
            }
        }

        for (int z = 0; z < gridQuads; z++)
        {
            for (int x = 0; x < gridQuads; x++)
            {
                int i0 = z * vertsPerSide + x;
                int i1 = i0 + 1;
                int i2 = i0 + vertsPerSide;
                int i3 = i2 + 1;
                mesh.Faces.Add(new Face([i0, i2, i1]));
                mesh.Faces.Add(new Face([i1, i2, i3]));
            }
        }

        scene.Meshes.Add(mesh);
        scene.RootNode.MeshIndices.Add(0);

        static bool NoStrips(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            outputIndices = null;
            return false;
        }

        World_000B worldWithCollTreeTrue = Assert.IsType<World_000B>(Assimp_IO.BuildBSPFromScene(
            scene,
            new ImportModelSettings
            {
                IgnoreMeshColors = true,
                TexCoords = true,
                Normals = true,
                TriStrips = false,
                CollTree = true
            },
            NoStrips));

        World_000B worldWithCollTreeFalse = Assert.IsType<World_000B>(Assimp_IO.BuildBSPFromScene(
            scene,
            new ImportModelSettings
            {
                IgnoreMeshColors = true,
                TexCoords = true,
                Normals = true,
                TriStrips = false,
                CollTree = false
            },
            NoStrips));

        AtomicSector_0009 sectorTrue = Assert.IsType<AtomicSector_0009>(worldWithCollTreeTrue.firstWorldChunk);
        AtomicSector_0009 sectorFalse = Assert.IsType<AtomicSector_0009>(worldWithCollTreeFalse.firstWorldChunk);

        Assert.Equal(0, sectorTrue.atomicSectorStruct.collSectorPresent);
        Assert.Equal(0, sectorFalse.atomicSectorStruct.collSectorPresent);
        Assert.DoesNotContain(sectorTrue.atomicSectorExtension.extensionSectionList, s => s is CollisionPLG_011D_Pre36001);
        Assert.DoesNotContain(sectorFalse.atomicSectorExtension.extensionSectionList, s => s is CollisionPLG_011D_Pre36001);

        var rwVersion = new RWVersion(3, 5, 0, 0);
        byte[] bytesTrue = RenderWareModelSectionUtility.ExportSections(
            [worldWithCollTreeTrue], rwVersion, treatStuffAsByteArray: false);
        byte[] bytesFalse = RenderWareModelSectionUtility.ExportSections(
            [worldWithCollTreeFalse], rwVersion, treatStuffAsByteArray: false);

        Assert.Equal(bytesFalse, bytesTrue);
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

    private static PlaneSector_000A CreatePlaneSector(RWSection left, RWSection right)
    {
        var plane = (PlaneSector_000A)RuntimeHelpers.GetUninitializedObject(typeof(PlaneSector_000A));
        plane.leftSection = left;
        plane.rightSection = right;
        return plane;
    }

    private static AtomicSector_0009 CreateAtomicSector(
        Vertex3[] vertices,
        RenderWareFile.Triangle[] triangles,
        Vertex2[] uvs = null,
        RenderWareFile.Color[] colors = null) =>
        new()
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                vertexArray = vertices,
                triangleArray = triangles,
                uvArray = uvs,
                colorArray = colors
            },
            atomicSectorExtension = new Extension_0003()
        };

    private static World_000B CreateWorld(Material_0007[] materials, RWSection firstWorldChunk) =>
        new()
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008(materials),
            firstWorldChunk = firstWorldChunk,
            worldExtension = new Extension_0003()
        };

    [Fact]
    public void BuildExportScene_MultiSectorWorldWithOmittedThenPresentUvAndColorChannels_BackfillsDefaultsAndKeepsAlignment()
    {
        AtomicSector_0009 sectorWithoutAttributes = CreateAtomicSector(
            vertices: [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
            triangles: [new RenderWareFile.Triangle(0, 0, 1, 2)]);

        AtomicSector_0009 sectorWithAttributes = CreateAtomicSector(
            vertices: [new Vertex3(10f, 0f, 0f), new Vertex3(11f, 0f, 0f), new Vertex3(10f, 1f, 0f)],
            triangles: [new RenderWareFile.Triangle(0, 0, 1, 2)],
            uvs: [new Vertex2(0.1f, 0.2f), new Vertex2(0.3f, 0.4f), new Vertex2(0.5f, 0.6f)],
            colors:
            [
                new RenderWareFile.Color(255, 0, 0, 255),
                new RenderWareFile.Color(0, 255, 0, 255),
                new RenderWareFile.Color(0, 0, 255, 128)
            ]);

        World_000B world = CreateWorld(
            [CreateRwMaterial()],
            CreatePlaneSector(sectorWithoutAttributes, sectorWithAttributes));

        Scene scene = Assimp_IO.BuildExportScene([world], ".png", SharpDX.Matrix.Identity);

        Mesh mesh = Assert.Single(scene.Meshes);
        Assert.Equal(6, mesh.VertexCount);
        Assert.Equal(2, mesh.FaceCount);
        Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(mesh.VertexCount, mesh.VertexColorChannels[0].Count);

        Vector3 defaultUv = new(0f, 0f, 0f);
        Vector4 defaultColor = new(1f, 1f, 1f, 1f);

        Assert.Equal(new Vector3(0f, 0f, 0f), mesh.Vertices[0]);
        Assert.Equal(new Vector3(1f, 0f, 0f), mesh.Vertices[1]);
        Assert.Equal(new Vector3(0f, 1f, 0f), mesh.Vertices[2]);
        Assert.Equal(new Vector3(10f, 0f, 0f), mesh.Vertices[3]);
        Assert.Equal(new Vector3(11f, 0f, 0f), mesh.Vertices[4]);
        Assert.Equal(new Vector3(10f, 1f, 0f), mesh.Vertices[5]);

        Assert.Equal(defaultUv, mesh.TextureCoordinateChannels[0][0]);
        Assert.Equal(defaultUv, mesh.TextureCoordinateChannels[0][1]);
        Assert.Equal(defaultUv, mesh.TextureCoordinateChannels[0][2]);
        Assert.Equal(new Vector3(0.1f, 0.2f, 0f), mesh.TextureCoordinateChannels[0][3]);
        Assert.Equal(new Vector3(0.3f, 0.4f, 0f), mesh.TextureCoordinateChannels[0][4]);
        Assert.Equal(new Vector3(0.5f, 0.6f, 0f), mesh.TextureCoordinateChannels[0][5]);

        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][0]);
        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][1]);
        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][2]);
        Assert.Equal(new Vector4(1f, 0f, 0f, 1f), mesh.VertexColorChannels[0][3]);
        Assert.Equal(new Vector4(0f, 1f, 0f, 1f), mesh.VertexColorChannels[0][4]);
        Assert.Equal(new Vector4(0f, 0f, 1f, 128f / 255f), mesh.VertexColorChannels[0][5]);
    }

    [Fact]
    public void BuildExportScene_MultiSectorWorldWithPresentThenOmittedUvAndColorChannels_PadsTrailingDefaults()
    {
        AtomicSector_0009 sectorWithAttributes = CreateAtomicSector(
            vertices: [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
            triangles: [new RenderWareFile.Triangle(0, 0, 1, 2)],
            uvs: [new Vertex2(0.25f, 0.5f), new Vertex2(0.75f, 0.5f), new Vertex2(0.5f, 1f)],
            colors:
            [
                new RenderWareFile.Color(51, 102, 153, 255),
                new RenderWareFile.Color(204, 153, 102, 255),
                new RenderWareFile.Color(255, 255, 255, 0)
            ]);

        AtomicSector_0009 sectorWithoutAttributes = CreateAtomicSector(
            vertices: [new Vertex3(5f, 0f, 0f), new Vertex3(6f, 0f, 0f), new Vertex3(5f, 1f, 0f)],
            triangles: [new RenderWareFile.Triangle(0, 0, 1, 2)]);

        World_000B world = CreateWorld(
            [CreateRwMaterial()],
            CreatePlaneSector(sectorWithAttributes, sectorWithoutAttributes));

        Scene scene = Assimp_IO.BuildExportScene([world], ".png", SharpDX.Matrix.Identity);

        Mesh mesh = Assert.Single(scene.Meshes);
        Assert.Equal(6, mesh.VertexCount);
        Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(mesh.VertexCount, mesh.VertexColorChannels[0].Count);

        Vector3 defaultUv = new(0f, 0f, 0f);
        Vector4 defaultColor = new(1f, 1f, 1f, 1f);

        Assert.Equal(new Vector3(0.25f, 0.5f, 0f), mesh.TextureCoordinateChannels[0][0]);
        Assert.Equal(new Vector3(0.75f, 0.5f, 0f), mesh.TextureCoordinateChannels[0][1]);
        Assert.Equal(new Vector3(0.5f, 1f, 0f), mesh.TextureCoordinateChannels[0][2]);
        Assert.Equal(defaultUv, mesh.TextureCoordinateChannels[0][3]);
        Assert.Equal(defaultUv, mesh.TextureCoordinateChannels[0][4]);
        Assert.Equal(defaultUv, mesh.TextureCoordinateChannels[0][5]);

        Assert.Equal(new Vector4(51f / 255f, 102f / 255f, 153f / 255f, 1f), mesh.VertexColorChannels[0][0]);
        Assert.Equal(new Vector4(204f / 255f, 153f / 255f, 102f / 255f, 1f), mesh.VertexColorChannels[0][1]);
        Assert.Equal(new Vector4(1f, 1f, 1f, 0f), mesh.VertexColorChannels[0][2]);
        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][3]);
        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][4]);
        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][5]);
    }

    [Fact]
    public void BuildExportScene_MultiSectorWorldWithTruncatedUvAndColorArrays_AlignsAttributesToOwningVertices()
    {
        // Triangle visits vertex 2 (out of range for both UV and color) before vertex 0 (in range for both)
        // and vertex 1 (out of range for UV, in range for color).
        AtomicSector_0009 leftSector = CreateAtomicSector(
            vertices: [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(2f, 0f, 0f)],
            triangles: [new RenderWareFile.Triangle(0, 2, 0, 1)],
            uvs: [new Vertex2(0.25f, 0.75f)],
            colors:
            [
                new RenderWareFile.Color(64, 128, 192, 255),
                new RenderWareFile.Color(255, 255, 0, 128)
            ]);

        AtomicSector_0009 rightSector = CreateAtomicSector(
            vertices: [new Vertex3(3f, 0f, 0f), new Vertex3(4f, 0f, 0f), new Vertex3(5f, 0f, 0f)],
            triangles: [new RenderWareFile.Triangle(0, 0, 1, 2)],
            uvs: [new Vertex2(0.5f, 0.5f), new Vertex2(1f, 0f)],
            colors: []);

        World_000B world = CreateWorld(
            [CreateRwMaterial()],
            CreatePlaneSector(leftSector, rightSector));

        Scene scene = Assimp_IO.BuildExportScene([world], ".png", SharpDX.Matrix.Identity);

        Mesh mesh = Assert.Single(scene.Meshes);
        Assert.Equal(6, mesh.VertexCount);
        Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(mesh.VertexCount, mesh.VertexColorChannels[0].Count);

        Vector3 defaultUv = new(0f, 0f, 0f);
        Vector4 defaultColor = new(1f, 1f, 1f, 1f);

        Assert.Equal(new Vector3(2f, 0f, 0f), mesh.Vertices[0]);
        Assert.Equal(new Vector3(0f, 0f, 0f), mesh.Vertices[1]);
        Assert.Equal(new Vector3(1f, 0f, 0f), mesh.Vertices[2]);
        Assert.Equal(new Vector3(3f, 0f, 0f), mesh.Vertices[3]);
        Assert.Equal(new Vector3(4f, 0f, 0f), mesh.Vertices[4]);
        Assert.Equal(new Vector3(5f, 0f, 0f), mesh.Vertices[5]);

        Assert.Equal(defaultUv, mesh.TextureCoordinateChannels[0][0]);
        Assert.Equal(new Vector3(0.25f, 0.75f, 0f), mesh.TextureCoordinateChannels[0][1]);
        Assert.Equal(defaultUv, mesh.TextureCoordinateChannels[0][2]);
        Assert.Equal(new Vector3(0.5f, 0.5f, 0f), mesh.TextureCoordinateChannels[0][3]);
        Assert.Equal(new Vector3(1f, 0f, 0f), mesh.TextureCoordinateChannels[0][4]);
        Assert.Equal(defaultUv, mesh.TextureCoordinateChannels[0][5]);

        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][0]);
        Assert.Equal(new Vector4(64f / 255f, 128f / 255f, 192f / 255f, 1f), mesh.VertexColorChannels[0][1]);
        Assert.Equal(new Vector4(1f, 1f, 0f, 128f / 255f), mesh.VertexColorChannels[0][2]);
        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][3]);
        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][4]);
        Assert.Equal(defaultColor, mesh.VertexColorChannels[0][5]);
    }

    [Fact]
    public void BuildExportScene_MultiSectorWorld_KeepsUnusedUvAndColorChannelsIndependentAndEmpty()
    {
        // Material 0: UVs in sector A, omitted in sector B, no colors anywhere.
        // Material 1: omitted in sector A, colors in sector C, no UVs anywhere.
        // Material 2: neither UVs nor colors in any sector.
        AtomicSector_0009 sectorA = CreateAtomicSector(
            vertices: [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
            triangles: [new RenderWareFile.Triangle(0, 0, 1, 2)],
            uvs: [new Vertex2(0.1f, 0.2f), new Vertex2(0.3f, 0.4f), new Vertex2(0.5f, 0.6f)],
            colors: null);

        AtomicSector_0009 sectorB = CreateAtomicSector(
            vertices: [new Vertex3(2f, 0f, 0f), new Vertex3(3f, 0f, 0f), new Vertex3(2f, 1f, 0f)],
            triangles:
            [
                new RenderWareFile.Triangle(0, 0, 1, 2),
                new RenderWareFile.Triangle(1, 0, 1, 2),
                new RenderWareFile.Triangle(2, 0, 1, 2)
            ],
            uvs: null,
            colors: null);

        AtomicSector_0009 sectorC = CreateAtomicSector(
            vertices: [new Vertex3(4f, 0f, 0f), new Vertex3(5f, 0f, 0f), new Vertex3(4f, 1f, 0f)],
            triangles: [new RenderWareFile.Triangle(1, 0, 1, 2)],
            uvs: null,
            colors:
            [
                new RenderWareFile.Color(10, 20, 30, 255),
                new RenderWareFile.Color(40, 50, 60, 255),
                new RenderWareFile.Color(70, 80, 90, 255)
            ]);

        World_000B world = CreateWorld(
            [CreateRwMaterial(), CreateRwMaterial(), CreateRwMaterial()],
            CreatePlaneSector(sectorA, CreatePlaneSector(sectorB, sectorC)));

        Scene scene = Assimp_IO.BuildExportScene([world], ".png", SharpDX.Matrix.Identity);

        Assert.Equal(3, scene.MeshCount);

        Mesh uvOnlyMesh = scene.Meshes[0];
        Assert.Equal(6, uvOnlyMesh.VertexCount);
        Assert.Equal(6, uvOnlyMesh.TextureCoordinateChannels[0].Count);
        Assert.Empty(uvOnlyMesh.VertexColorChannels[0]);
        Assert.Equal(new Vector3(0.1f, 0.2f, 0f), uvOnlyMesh.TextureCoordinateChannels[0][0]);
        Assert.Equal(new Vector3(0f, 0f, 0f), uvOnlyMesh.TextureCoordinateChannels[0][3]);

        Mesh colorOnlyMesh = scene.Meshes[1];
        Assert.Equal(6, colorOnlyMesh.VertexCount);
        Assert.Empty(colorOnlyMesh.TextureCoordinateChannels[0]);
        Assert.Equal(6, colorOnlyMesh.VertexColorChannels[0].Count);
        Assert.Equal(new Vector4(1f, 1f, 1f, 1f), colorOnlyMesh.VertexColorChannels[0][0]);
        Assert.Equal(new Vector4(10f / 255f, 20f / 255f, 30f / 255f, 1f), colorOnlyMesh.VertexColorChannels[0][3]);

        Mesh neitherChannelMesh = scene.Meshes[2];
        Assert.Equal(3, neitherChannelMesh.VertexCount);
        Assert.Empty(neitherChannelMesh.TextureCoordinateChannels[0]);
        Assert.Empty(neitherChannelMesh.VertexColorChannels[0]);
    }
}
