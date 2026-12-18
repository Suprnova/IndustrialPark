using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

public class AssimpIOTests
{
    private static void AssertVector3Near(SharpDX.Vector3 expected, System.Numerics.Vector3 actual, float tolerance = 1e-4f)
    {
        Assert.InRange(actual.X, expected.X - tolerance, expected.X + tolerance);
        Assert.InRange(actual.Y, expected.Y - tolerance, expected.Y + tolerance);
        Assert.InRange(actual.Z, expected.Z - tolerance, expected.Z + tolerance);
    }

    private static void AssertVector3Near(SharpDX.Vector3 expected, SharpDX.Vector3 actual, float tolerance = 1e-4f)
    {
        Assert.InRange(actual.X, expected.X - tolerance, expected.X + tolerance);
        Assert.InRange(actual.Y, expected.Y - tolerance, expected.Y + tolerance);
        Assert.InRange(actual.Z, expected.Z - tolerance, expected.Z + tolerance);
    }

    private static void AssertVertex3Near(SharpDX.Vector3 expected, Vertex3 actual, float tolerance = 1e-4f)
    {
        Assert.InRange(actual.X, expected.X - tolerance, expected.X + tolerance);
        Assert.InRange(actual.Y, expected.Y - tolerance, expected.Y + tolerance);
        Assert.InRange(actual.Z, expected.Z - tolerance, expected.Z + tolerance);
    }

    private static Material_0007 CreateMaterial(string textureName, byte r = 255, byte g = 255, byte b = 255, byte a = 255)
    {
        bool textured = !string.IsNullOrEmpty(textureName);
        return new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                unusedFlags = 0,
                color = new RenderWareFile.Color(r, g, b, a),
                unusedInt2 = 0,
                isTextured = textured ? 1 : 0,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture: textured
                ? new Texture_0006
                {
                    textureStruct = new TextureStruct_0001
                    {
                        FilterMode = TextureFilterMode.FILTERLINEAR,
                        AddressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
                        AddressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
                        UseMipLevels = 0
                    },
                    diffuseTextureName = new String_0002(textureName),
                    alphaTextureName = new String_0002(""),
                    textureExtension = new Extension_0003()
                }
                : null,
            materialExtension: new Extension_0003());
    }

    [Fact]
    public void BuildCollDFFFromScene_MultiMeshAndNestedNodes_DoesNotCrashOrDoubleTransform()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };

        // Single child with a large translation and a nested grandchild, while scene has 3 meshes.
        // Previously, CreateCollDFFFromAssimp indexed RootNode.Children[meshIndex] after PreTransformVertices,
        // double-transforming mesh 0 and throwing on mesh 1/2.
        var child = new Node("child")
        {
            Transform = System.Numerics.Matrix4x4.CreateTranslation(100f, 200f, 300f)
        };
        var grandChild = new Node("grandchild")
        {
            Transform = System.Numerics.Matrix4x4.CreateScale(5f, 5f, 5f)
        };
        child.MeshIndices.Add(0);
        grandChild.MeshIndices.Add(1);
        grandChild.MeshIndices.Add(2);
        child.Children.Add(grandChild);
        scene.RootNode.Children.Add(child);

        var mesh0 = new Mesh("m0", PrimitiveType.Triangle);
        mesh0.Vertices.AddRange([new(1f, 2f, 3f), new(4f, 2f, 3f), new(1f, 5f, 3f)]);
        mesh0.Faces.Add(new Face([0, 1, 2]));

        var mesh1 = new Mesh("m1", PrimitiveType.Triangle);
        mesh1.Vertices.AddRange([new(10f, 0f, 0f), new(11f, 0f, 0f), new(10f, 1f, 0f)]);
        mesh1.Faces.Add(new Face([0, 1, 2]));

        var mesh2 = new Mesh("m2", PrimitiveType.Triangle);
        mesh2.Vertices.AddRange([new(0f, 0f, 20f), new(1f, 0f, 20f), new(0f, 1f, 20f)]);
        mesh2.Faces.Add(new Face([0, 1, 2]));

        scene.Meshes.Add(mesh0);
        scene.Meshes.Add(mesh1);
        scene.Meshes.Add(mesh2);

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildCollDFFFromScene(scene));
        GeometryStruct_0001 geo = clump.geometryList.geometryList[0].geometryStruct;

        Assert.Equal(9, geo.numVertices);
        Assert.Equal(3, geo.numTriangles);

        // Vertices must match the already-pretransformed mesh vertices without re-applying node transforms
        AssertVertex3Near(new SharpDX.Vector3(1f, 2f, 3f), geo.morphTargets[0].vertices[0]);
        AssertVertex3Near(new SharpDX.Vector3(10f, 0f, 0f), geo.morphTargets[0].vertices[3]);
        AssertVertex3Near(new SharpDX.Vector3(0f, 0f, 20f), geo.morphTargets[0].vertices[6]);

        // Triangle indices must be properly offset per mesh
        Assert.Equal((ushort)0, geo.triangles[0].vertex1);
        Assert.Equal((ushort)1, geo.triangles[0].vertex2);
        Assert.Equal((ushort)2, geo.triangles[0].vertex3);

        Assert.Equal((ushort)3, geo.triangles[1].vertex1);
        Assert.Equal((ushort)4, geo.triangles[1].vertex2);
        Assert.Equal((ushort)5, geo.triangles[1].vertex3);

        Assert.Equal((ushort)6, geo.triangles[2].vertex1);
        Assert.Equal((ushort)7, geo.triangles[2].vertex2);
        Assert.Equal((ushort)8, geo.triangles[2].vertex3);
    }

    [Fact]
    public void TransformNormal_RotationAndNonUniformScale_NormalizesAndPreservesOrthogonality()
    {
        // 90-degree rotation around Z maps (1, 0, 0) -> (0, 1, 0)
        SharpDX.Matrix rotZ = SharpDX.Matrix.RotationZ(MathF.PI / 2f);
        SharpDX.Vector3 rotated = Assimp_IO.TransformNormal(new SharpDX.Vector3(1f, 0f, 0f), rotZ);
        AssertVector3Near(new SharpDX.Vector3(0f, 1f, 0f), rotated);
        Assert.InRange(rotated.Length(), 0.9999f, 1.0001f);

        // Non-uniform scale (2, 1, 1) + rotation + translation
        SharpDX.Matrix nonUniform = SharpDX.Matrix.Scaling(2f, 1f, 1f) * rotZ * SharpDX.Matrix.Translation(50f, -20f, 10f);
        SharpDX.Vector3 tangent = SharpDX.Vector3.Normalize(new SharpDX.Vector3(1f, -1f, 0f));
        SharpDX.Vector3 normal = SharpDX.Vector3.Normalize(new SharpDX.Vector3(1f, 1f, 0f));

        SharpDX.Vector3 transformedTangent = SharpDX.Vector3.TransformNormal(tangent, nonUniform);
        SharpDX.Vector3 transformedNormal = Assimp_IO.TransformNormal(normal, nonUniform);

        Assert.InRange(transformedNormal.Length(), 0.9999f, 1.0001f);
        // Transformed normal must remain orthogonal to transformed surface tangent
        float dot = SharpDX.Vector3.Dot(transformedTangent, transformedNormal);
        Assert.InRange(MathF.Abs(dot), 0f, 1e-4f);
    }

    [Fact]
    public void TransformNormal_SingularMatrixAndZeroNormal_FallsBackSafelyWithoutNaN()
    {
        SharpDX.Vector3 input = new SharpDX.Vector3(0f, 3f, 4f);

        SharpDX.Vector3 flattened = Assimp_IO.TransformNormal(input, SharpDX.Matrix.Scaling(1f, 0f, 1f));
        Assert.True(float.IsFinite(flattened.X) && float.IsFinite(flattened.Y) && float.IsFinite(flattened.Z));
        AssertVector3Near(new SharpDX.Vector3(0f, 0.6f, 0.8f), flattened);

        SharpDX.Vector3 zeroMatrixResult = Assimp_IO.TransformNormal(input, SharpDX.Matrix.Zero);
        Assert.True(float.IsFinite(zeroMatrixResult.X) && float.IsFinite(zeroMatrixResult.Y) && float.IsFinite(zeroMatrixResult.Z));
        AssertVector3Near(new SharpDX.Vector3(0f, 0.6f, 0.8f), zeroMatrixResult);

        SharpDX.Vector3 zeroNormalResult = Assimp_IO.TransformNormal(SharpDX.Vector3.Zero, SharpDX.Matrix.Scaling(2f, 3f, 4f));
        AssertVector3Near(SharpDX.Vector3.Zero, zeroNormalResult);
    }

    [Fact]
    public void BuildDFFFromScene_TransformsAndNormalizesNormalsUnderRotationAndNonUniformScale()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });

        // Node transform: scale(2, 1, 1) then rotateZ(90 deg)
        SharpDX.Matrix expectedTransform = SharpDX.Matrix.Scaling(2f, 1f, 1f) * SharpDX.Matrix.RotationZ(MathF.PI / 2f);
        var child = new Node("scaledRotated")
        {
            Transform = new System.Numerics.Matrix4x4(
                expectedTransform.M11, expectedTransform.M12, expectedTransform.M13, expectedTransform.M14,
                expectedTransform.M21, expectedTransform.M22, expectedTransform.M23, expectedTransform.M24,
                expectedTransform.M31, expectedTransform.M32, expectedTransform.M33, expectedTransform.M34,
                expectedTransform.M41, expectedTransform.M42, expectedTransform.M43, expectedTransform.M44)
        };
        child.MeshIndices.Add(0);
        scene.RootNode.Children.Add(child);

        var inputNormal = SharpDX.Vector3.Normalize(new SharpDX.Vector3(1f, 1f, 0f));
        var mesh = new Mesh("m0", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f)]);
        mesh.Normals.AddRange([
            new(inputNormal.X, inputNormal.Y, inputNormal.Z),
            new(inputNormal.X, inputNormal.Y, inputNormal.Z),
            new(inputNormal.X, inputNormal.Y, inputNormal.Z)
        ]);
        mesh.Faces.Add(new Face([0, 1, 2]));
        scene.Meshes.Add(mesh);

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(scene, new ImportModelSettings
        {
            Normals = true,
            TexCoords = false,
            GeoTriangles = true,
            BinMesh = false
        }));

        Vertex3[] importedNormals = clump.geometryList.geometryList[0].geometryStruct.morphTargets[0].normals;
        Assert.Equal(3, importedNormals.Length);

        SharpDX.Vector3 expectedNormal = Assimp_IO.TransformNormal(inputNormal, expectedTransform);
        foreach (Vertex3 n in importedNormals)
            AssertVertex3Near(expectedNormal, n);
    }

    [Fact]
    public void BuildExportScene_Clump_TransformsAndNormalizesNormalsUnderRotationAndNonUniformScale()
    {
        var inputNormal = SharpDX.Vector3.Normalize(new SharpDX.Vector3(1f, 1f, 0f));
        var frame = new Frame
        {
            rotationMatrix = RenderWareFile.Sections.Matrix3x3.Identity,
            position = new Vertex3(5f, 0f, 0f),
            parentFrame = -1
        };

        var clump = new Clump_0010(
            frameList: new FrameList_000E([frame], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([CreateMaterial("tex0")]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS,
                        numTriangles = 1,
                        numVertices = 3,
                        numMorphTargets = 1,
                        ambient = 1f,
                        specular = 1f,
                        diffuse = 1f,
                        triangles = [new RenderWareFile.Triangle(0, 0, 1, 2)],
                        morphTargets =
                        [
                            new MorphTarget
                            {
                                hasVertices = 1,
                                hasNormals = 1,
                                vertices = [new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f)],
                                normals =
                                [
                                    new(inputNormal.X, inputNormal.Y, inputNormal.Z),
                                    new(inputNormal.X, inputNormal.Y, inputNormal.Z),
                                    new(inputNormal.X, inputNormal.Y, inputNormal.Z)
                                ]
                            }
                        ]
                    },
                    geometryExtension: new Extension_0003())
            ]),
            atomicList: [new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender),
                atomicExtension = new Extension_0003()
            }],
            clumpExtension: new Extension_0003());

        SharpDX.Matrix worldTransform = SharpDX.Matrix.Scaling(3f, 1f, 1f) * SharpDX.Matrix.RotationY(MathF.PI / 2f);
        Scene scene = Assimp_IO.BuildExportScene([clump], ".png", worldTransform);

        Assert.Single(scene.Meshes);
        Assert.Equal(3, scene.Meshes[0].Normals.Count);

        SharpDX.Matrix combined = SharpDX.Matrix.Translation(5f, 0f, 0f) * worldTransform;
        SharpDX.Vector3 expectedNormal = Assimp_IO.TransformNormal(inputNormal, combined);
        foreach (System.Numerics.Vector3 n in scene.Meshes[0].Normals)
            AssertVector3Near(expectedNormal, n);
    }

    [Fact]
    public void BuildExportScene_MultiMaterialGameCubeNativeClump_EmitsEachDisplayListOnceAndAppliesTransforms()
    {
        // Frame rotates +90 degrees around Z and translates by (10, 0, 0)
        SharpDX.Matrix frameRot = SharpDX.Matrix.RotationZ(MathF.PI / 2f);
        var frame = new Frame
        {
            rotationMatrix = new RenderWareFile.Sections.Matrix3x3
            {
                M11 = frameRot.M11, M12 = frameRot.M12, M13 = frameRot.M13,
                M21 = frameRot.M21, M22 = frameRot.M22, M23 = frameRot.M23,
                M31 = frameRot.M31, M32 = frameRot.M32, M33 = frameRot.M33
            },
            position = new Vertex3(10f, 0f, 0f),
            parentFrame = -1
        };

        var inputNormal = SharpDX.Vector3.Normalize(new SharpDX.Vector3(1f, 2f, 0f));
        var nativeData = new NativeDataGC
        {
            token = 1,
            serialNumber = 1,
            flags = 0,
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [
                        new Vertex3(1f, 0f, 0f), new Vertex3(2f, 0f, 0f), new Vertex3(1f, 1f, 0f),
                        new Vertex3(0f, 0f, 1f), new Vertex3(0f, 0f, 2f), new Vertex3(0f, 1f, 1f)
                    ],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(
                    [new Vertex3(inputNormal.X, inputNormal.Y, inputNormal.Z)],
                    rwGCNVertexAttribute.rwGCNVA_NRM)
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
                            indices = [[0, 0], [1, 0], [2, 0]]
                        }
                    ]
                },
                new TriangleDeclaration
                {
                    MaterialIndex = 1,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[3, 0], [4, 0], [5, 0]]
                        }
                    ]
                }
            ]
        };

        var nativeDataStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        nativeDataStruct.nativeDataType = NativeDataType.GameCube;
        nativeDataStruct.nativeData = nativeData;

        var nativeDataPlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        nativeDataPlg.nativeDataStruct = nativeDataStruct;

        var clump = new Clump_0010(
            frameList: new FrameList_000E([frame], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([CreateMaterial("gc_mat0"), CreateMaterial("gc_mat1")]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYNATIVE | GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS,
                        numTriangles = 2,
                        numVertices = 6,
                        numMorphTargets = 1,
                        ambient = 1f,
                        specular = 1f,
                        diffuse = 1f,
                        triangles = [],
                        morphTargets = [new MorphTarget { hasVertices = 0, hasNormals = 0 }]
                    },
                    geometryExtension: new Extension_0003([nativeDataPlg]))
            ]),
            atomicList: [new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender),
                atomicExtension = new Extension_0003()
            }],
            clumpExtension: new Extension_0003());

        SharpDX.Matrix worldTransform = SharpDX.Matrix.Scaling(2f, 1f, 1f) * SharpDX.Matrix.Translation(0f, 5f, 0f);
        Scene scene = Assimp_IO.BuildExportScene([clump], ".png", worldTransform);

        // Must register both materials and emit each display list exactly once (2 meshes, not 4)
        Assert.Equal(2, scene.MaterialCount);
        Assert.Equal(2, scene.MeshCount);
        Assert.Equal(0, scene.Meshes[0].MaterialIndex);
        Assert.Equal(1, scene.Meshes[1].MaterialIndex);
        Assert.Single(scene.Meshes[0].Faces);
        Assert.Single(scene.Meshes[1].Faces);

        SharpDX.Matrix frameMatrix = frameRot * SharpDX.Matrix.Translation(10f, 0f, 0f);
        SharpDX.Matrix combined = frameMatrix * worldTransform;
        SharpDX.Vector3 expectedPos0 = (SharpDX.Vector3)SharpDX.Vector3.Transform(new SharpDX.Vector3(1f, 0f, 0f), combined);
        SharpDX.Vector3 expectedPos3 = (SharpDX.Vector3)SharpDX.Vector3.Transform(new SharpDX.Vector3(0f, 0f, 1f), combined);
        SharpDX.Vector3 expectedNormal = Assimp_IO.TransformNormal(inputNormal, combined);

        AssertVector3Near(expectedPos0, scene.Meshes[0].Vertices[0]);
        AssertVector3Near(expectedPos3, scene.Meshes[1].Vertices[0]);
        AssertVector3Near(expectedNormal, scene.Meshes[0].Normals[0]);
        AssertVector3Near(expectedNormal, scene.Meshes[1].Normals[0]);
    }

    [Fact]
    public void BuildExportScene_MultiMaterialWorldBsp_CompactsVerticesPerMaterialAndSkipsUnusedMaterials()
    {
        var sector1 = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                numVertices = 7,
                numTriangles = 3,
                vertexArray =
                [
                    new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f), // used by mat 0
                    new Vertex3(10f, 0f, 0f), new Vertex3(11f, 0f, 0f), new Vertex3(10f, 1f, 0f), new Vertex3(11f, 1f, 0f) // used by mat 2
                ],
                uvArray =
                [
                    new Vertex2(0f, 0f), new Vertex2(1f, 0f), new Vertex2(0f, 1f),
                    new Vertex2(0.1f, 0.2f), new Vertex2(0.3f, 0.4f), new Vertex2(0.5f, 0.6f), new Vertex2(0.7f, 0.8f)
                ],
                colorArray =
                [
                    new RenderWareFile.Color(255, 0, 0, 255),
                    new RenderWareFile.Color(0, 255, 0, 255),
                    new RenderWareFile.Color(0, 0, 255, 255),
                    new RenderWareFile.Color(10, 20, 30, 255),
                    new RenderWareFile.Color(40, 50, 60, 255),
                    new RenderWareFile.Color(70, 80, 90, 255),
                    new RenderWareFile.Color(100, 110, 120, 255)
                ],
                triangleArray =
                [
                    new RenderWareFile.Triangle(0, 0, 1, 2),
                    new RenderWareFile.Triangle(2, 3, 4, 5),
                    new RenderWareFile.Triangle(2, 4, 6, 5)
                ]
            },
            atomicSectorExtension = new Extension_0003()
        };

        var sector2 = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                numVertices = 3,
                numTriangles = 1,
                vertexArray = [new Vertex3(20f, 0f, 0f), new Vertex3(21f, 0f, 0f), new Vertex3(20f, 1f, 0f)],
                uvArray = [new Vertex2(0.2f, 0.2f), new Vertex2(0.4f, 0.2f), new Vertex2(0.2f, 0.4f)],
                colorArray =
                [
                    new RenderWareFile.Color(200, 200, 200, 255),
                    new RenderWareFile.Color(210, 210, 210, 255),
                    new RenderWareFile.Color(220, 220, 220, 255)
                ],
                triangleArray = [new RenderWareFile.Triangle(2, 0, 1, 2)]
            },
            atomicSectorExtension = new Extension_0003()
        };

        var planeSector = (PlaneSector_000A)RuntimeHelpers.GetUninitializedObject(typeof(PlaneSector_000A));
        typeof(RWSection).GetProperty(nameof(RWSection.sectionIdentifier))!.SetValue(planeSector, Section.PlaneSector);
        planeSector.leftSection = sector1;
        planeSector.rightSection = sector2;

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008([
                CreateMaterial("bsp_mat0"),
                CreateMaterial("bsp_unused"),
                CreateMaterial("bsp_mat2")
            ]),
            firstWorldChunk = planeSector,
            worldExtension = new Extension_0003()
        };

        Scene scene = Assimp_IO.BuildExportScene([world], ".png", SharpDX.Matrix.Identity);

        Assert.Equal(3, scene.MeshCount);

        // Material 0: only its 3 vertices from sector1
        Mesh mat0Mesh = scene.Meshes[0];
        Assert.Equal(3, mat0Mesh.VertexCount);
        Assert.Equal(3, mat0Mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(3, mat0Mesh.VertexColorChannels[0].Count);
        Assert.Single(mat0Mesh.Faces);
        Assert.Equal([0, 1, 2], mat0Mesh.Faces[0].Indices);
        AssertVector3Near(new SharpDX.Vector3(1f, 0f, 0f), mat0Mesh.Vertices[1]);

        // Material 1 (unused): zero vertices, UVs, colors, and faces
        Mesh unusedMesh = scene.Meshes[1];
        Assert.Empty(unusedMesh.Vertices);
        Assert.Empty(unusedMesh.TextureCoordinateChannels[0]);
        Assert.Empty(unusedMesh.VertexColorChannels[0]);
        Assert.Empty(unusedMesh.Faces);

        // Material 2: 4 compacted vertices from sector1 + 3 vertices from sector2 = 7
        Mesh mat2Mesh = scene.Meshes[2];
        Assert.Equal(7, mat2Mesh.VertexCount);
        Assert.Equal(7, mat2Mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(7, mat2Mesh.VertexColorChannels[0].Count);
        Assert.Equal(3, mat2Mesh.Faces.Count);

        // Face 0 uses sector1 vertices 3,4,5 -> remapped to 0,1,2
        Assert.Equal([0, 1, 2], mat2Mesh.Faces[0].Indices);
        // Face 1 uses sector1 vertices 4,6,5 -> remapped to 1,3,2 (vertex 4 & 5 shared!)
        Assert.Equal([1, 3, 2], mat2Mesh.Faces[1].Indices);
        // Face 2 uses sector2 vertices 0,1,2 -> remapped to 4,5,6
        Assert.Equal([4, 5, 6], mat2Mesh.Faces[2].Indices);

        AssertVector3Near(new SharpDX.Vector3(10f, 0f, 0f), mat2Mesh.Vertices[0]);
        AssertVector3Near(new SharpDX.Vector3(11f, 1f, 0f), mat2Mesh.Vertices[3]);
        AssertVector3Near(new SharpDX.Vector3(20f, 0f, 0f), mat2Mesh.Vertices[4]);
    }

    [Fact]
    public void BuildDFFFromScene_MultiAtomicStripifierFallback_DoesNotDisableTriStripsForSubsequentGeometries()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });

        // Mesh 0: stripifier will report failure, triggering fallback for geometry 0 only.
        var failingMesh = new Mesh("failing", PrimitiveType.Triangle) { MaterialIndex = 0 };
        failingMesh.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f)]);
        failingMesh.Normals.AddRange([new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f)]);
        failingMesh.Faces.Add(new Face([0, 1, 2]));

        // Mesh 1: valid quad (2 triangles sharing an edge) stripifies cleanly.
        var validMesh = new Mesh("valid", PrimitiveType.Triangle) { MaterialIndex = 0 };
        validMesh.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        validMesh.Normals.AddRange([new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f)]);
        validMesh.Faces.Add(new Face([0, 1, 2]));
        validMesh.Faces.Add(new Face([0, 2, 3]));

        scene.Meshes.Add(failingMesh);
        scene.Meshes.Add(validMesh);

        int callIndex = 0;
        var observedListsOnly = new List<bool>();
        bool StripifierCallback(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            observedListsOnly.Add(listsOnly);
            if (callIndex++ == 0)
            {
                outputIndices = [];
                return false;
            }

            var stripifier = new NvTriStripDotNet.NvStripifier
            {
                StitchStrips = true,
                CacheSize = 16,
                ListsOnly = listsOnly,
                UseRestart = false
            };
            bool ok = stripifier.GenerateStrips(indices, out NvTriStripDotNet.PrimitiveGroup[] primitives, true);
            outputIndices = ok ? primitives.SelectMany(p => p.Indices.Select(i => (int)i)).ToArray() : [];
            return ok;
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                MultiAtomic = true,
                TriStrips = true,
                BinMesh = true,
                GeoTriangles = true,
                Normals = true,
                TexCoords = false
            },
            StripifierCallback));

        Assert.Equal([false, false], observedListsOnly);
        Assert.Equal(2, clump.geometryList.geometryList.Length);

        Geometry_000F geo0 = clump.geometryList.geometryList[0];
        BinMeshPLG_050E bin0 = geo0.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().Single();
        Assert.False(geo0.geometryStruct.GeometryTristrip);
        Assert.Equal(BinMeshHeaderFlags.TriangleList, bin0.binMeshHeaderFlags);
        Assert.Equal([0, 1, 2], bin0.binMeshList[0].vertexIndices);

        Geometry_000F geo1 = clump.geometryList.geometryList[1];
        BinMeshPLG_050E bin1 = geo1.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().Single();
        Assert.True(geo1.geometryStruct.GeometryTristrip);
        Assert.Equal(BinMeshHeaderFlags.TriangleStrip, bin1.binMeshHeaderFlags);
    }

    [Fact]
    public void BuildDFFFromScene_SingleGeometryStripifierFallback_KeepsBinMeshTopologyConsistent()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });
        scene.Materials.Add(new Material { Name = "mat1" });

        // Mesh 0: valid quad (2 triangles -> 6 list indices, 4 strip indices)
        var validMesh = new Mesh("valid", PrimitiveType.Triangle) { MaterialIndex = 0 };
        validMesh.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        validMesh.Normals.AddRange([new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f)]);
        validMesh.Faces.Add(new Face([0, 1, 2]));
        validMesh.Faces.Add(new Face([0, 2, 3]));

        // Mesh 1: stripifier failure inside the same geometry forces all BinMeshes in that geometry to TriangleList.
        var failingMesh = new Mesh("failing", PrimitiveType.Triangle) { MaterialIndex = 1 };
        failingMesh.Vertices.AddRange([new(2f, 0f, 0f), new(3f, 0f, 0f), new(2f, 1f, 0f)]);
        failingMesh.Normals.AddRange([new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f)]);
        failingMesh.Faces.Add(new Face([0, 1, 2]));

        scene.Meshes.Add(validMesh);
        scene.Meshes.Add(failingMesh);

        int callIndex = 0;
        bool StripifierCallback(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            if (callIndex++ == 1)
            {
                outputIndices = [];
                return false;
            }

            var stripifier = new NvTriStripDotNet.NvStripifier
            {
                StitchStrips = true,
                CacheSize = 16,
                ListsOnly = listsOnly,
                UseRestart = false
            };
            bool ok = stripifier.GenerateStrips(indices, out NvTriStripDotNet.PrimitiveGroup[] primitives, true);
            outputIndices = ok ? primitives.SelectMany(p => p.Indices.Select(i => (int)i)).ToArray() : [];
            return ok;
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                MultiAtomic = false,
                TriStrips = true,
                BinMesh = true,
                GeoTriangles = true,
                Normals = true,
                TexCoords = false
            },
            StripifierCallback));

        Geometry_000F geo = Assert.Single(clump.geometryList.geometryList);
        BinMeshPLG_050E binMesh = geo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().Single();

        Assert.False(geo.geometryStruct.GeometryTristrip);
        Assert.Equal(BinMeshHeaderFlags.TriangleList, binMesh.binMeshHeaderFlags);
        Assert.Equal(2, binMesh.binMeshList.Length);
        // Mesh 0 must have been rewritten from triangle strip indices back to triangle list indices (6 indices for 2 triangles)
        Assert.Equal(6, binMesh.binMeshList[0].indexCount);
        Assert.Equal([0, 1, 2, 0, 2, 3], binMesh.binMeshList[0].vertexIndices);
        // Mesh 1 uses its triangle list indices offset by mesh 0's 4 vertices
        Assert.Equal(3, binMesh.binMeshList[1].indexCount);
        Assert.Equal([4, 5, 6], binMesh.binMeshList[1].vertexIndices);
    }
}
