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

namespace IndustrialParkTest.Rendering;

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

        Assert.Equal(3, scene.MaterialCount);
        Assert.Equal(2, scene.MeshCount);
        Assert.All(scene.Meshes, m => Assert.True(m.FaceCount > 0));

        // Material 0: only its 3 vertices from sector1
        Mesh mat0Mesh = scene.Meshes[0];
        Assert.Equal(0, mat0Mesh.MaterialIndex);
        Assert.Equal(3, mat0Mesh.VertexCount);
        Assert.Equal(3, mat0Mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(3, mat0Mesh.VertexColorChannels[0].Count);
        Assert.Single(mat0Mesh.Faces);
        Assert.Equal([0, 1, 2], mat0Mesh.Faces[0].Indices);
        AssertVector3Near(new SharpDX.Vector3(1f, 0f, 0f), mat0Mesh.Vertices[1]);

        // Material 1 (unused): emits no mesh
        // Material 2: 4 compacted vertices from sector1 + 3 vertices from sector2 = 7
        Mesh mat2Mesh = scene.Meshes[1];
        Assert.Equal(2, mat2Mesh.MaterialIndex);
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

    private static Frame CreateTranslationFrame(float x, float y, float z, int parentFrame = -1) =>
        new Frame
        {
            rotationMatrix = RenderWareFile.Sections.Matrix3x3.Identity,
            position = new Vertex3(x, y, z),
            parentFrame = parentFrame
        };

    [Fact]
    public void BuildExportScene_MultiMaterialClump_RemapsOnlyReferencedVerticesAndOmitsEmptyMaterials()
    {
        var clump = new Clump_0010(
            frameList: new FrameList_000E([CreateTranslationFrame(5f, 0f, 0f)], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([
                        CreateMaterial("tex_a"),
                        CreateMaterial("tex_unused"),
                        CreateMaterial("tex_c")
                    ]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS
                            | GeometryFlags.rpGEOMETRYNORMALS
                            | GeometryFlags.rpGEOMETRYTEXTURED
                            | GeometryFlags.rpGEOMETRYTEXTURED2
                            | GeometryFlags.rpGEOMETRYPRELIT,
                        numTriangles = 3,
                        numVertices = 8,
                        numMorphTargets = 1,
                        ambient = 1f,
                        specular = 1f,
                        diffuse = 1f,
                        triangles =
                        [
                            new RenderWareFile.Triangle(0, 0, 1, 2), // mat 0: verts 0, 1, 2
                            new RenderWareFile.Triangle(2, 2, 3, 4), // mat 2: verts 2, 3, 4 (shares vert 2 with mat 0)
                            new RenderWareFile.Triangle(2, 3, 5, 4)  // mat 2: verts 3, 5, 4 (shares verts 3 & 4 within mat 2)
                        ],
                        textCoords =
                        [
                            new Vertex2(0.0f, 0.1f), new Vertex2(0.2f, 0.3f), new Vertex2(0.4f, 0.5f),
                            new Vertex2(0.6f, 0.7f), new Vertex2(0.8f, 0.9f), new Vertex2(0.15f, 0.25f),
                            new Vertex2(0.99f, 0.99f), new Vertex2(0.88f, 0.88f)
                        ],
                        textCoords2 =
                        [
                            new Vertex2(1.0f, 1.1f), new Vertex2(1.2f, 1.3f), new Vertex2(1.4f, 1.5f),
                            new Vertex2(1.6f, 1.7f), new Vertex2(1.8f, 1.9f), new Vertex2(1.15f, 1.25f),
                            new Vertex2(1.99f, 1.99f), new Vertex2(1.88f, 1.88f)
                        ],
                        vertexColors =
                        [
                            new RenderWareFile.Color(255, 0, 0, 255),
                            new RenderWareFile.Color(0, 255, 0, 255),
                            new RenderWareFile.Color(0, 0, 255, 255),
                            new RenderWareFile.Color(10, 20, 30, 255),
                            new RenderWareFile.Color(40, 50, 60, 255),
                            new RenderWareFile.Color(70, 80, 90, 255),
                            new RenderWareFile.Color(1, 2, 3, 4),
                            new RenderWareFile.Color(5, 6, 7, 8)
                        ],
                        morphTargets =
                        [
                            new MorphTarget
                            {
                                hasVertices = 1,
                                hasNormals = 1,
                                vertices =
                                [
                                    new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f),
                                    new Vertex3(2f, 0f, 0f), new Vertex3(2f, 1f, 0f), new Vertex3(3f, 0f, 0f),
                                    new Vertex3(99f, 99f, 99f), new Vertex3(88f, 88f, 88f) // unreferenced
                                ],
                                normals =
                                [
                                    new Vertex3(0f, 0f, 1f), new Vertex3(0f, 0f, 1f), new Vertex3(0f, 1f, 0f),
                                    new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f), new Vertex3(0f, 0f, -1f),
                                    new Vertex3(1f, 0f, 0f), new Vertex3(1f, 0f, 0f)
                                ]
                            }
                        ]
                    },
                    geometryExtension: new Extension_0003())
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

        SharpDX.Matrix worldTransform = SharpDX.Matrix.Translation(0f, 10f, 0f);
        Scene scene = Assimp_IO.BuildExportScene([clump], ".png", worldTransform);

        // All 3 materials preserved in order, but empty material 1 emits no mesh
        Assert.Equal(3, scene.MaterialCount);
        Assert.Equal(2, scene.MeshCount);

        // Combined vertex count = distinct referenced (material, vertex) pairs: 3 + 4 = 7 (not 3 * 8 = 24)
        Assert.Equal(7, scene.Meshes.Sum(m => m.VertexCount));

        Mesh mat0Mesh = scene.Meshes[0];
        Assert.Equal(0, mat0Mesh.MaterialIndex);
        Assert.Equal("mesh_tex_a", mat0Mesh.Name);
        Assert.Equal(3, mat0Mesh.VertexCount);
        Assert.Equal(3, mat0Mesh.Normals.Count);
        Assert.Equal(3, mat0Mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(3, mat0Mesh.TextureCoordinateChannels[1].Count);
        Assert.Equal(3, mat0Mesh.VertexColorChannels[0].Count);
        Assert.Single(mat0Mesh.Faces);
        Assert.Equal([0, 1, 2], mat0Mesh.Faces[0].Indices);
        AssertVector3Near(new SharpDX.Vector3(5f, 10f, 0f), mat0Mesh.Vertices[0]);
        AssertVector3Near(new SharpDX.Vector3(6f, 10f, 0f), mat0Mesh.Vertices[1]);
        AssertVector3Near(new SharpDX.Vector3(5f, 11f, 0f), mat0Mesh.Vertices[2]);
        AssertVector3Near(new SharpDX.Vector3(0.4f, 0.5f, 0f), mat0Mesh.TextureCoordinateChannels[0][2]);
        AssertVector3Near(new SharpDX.Vector3(1.4f, 1.5f, 0f), mat0Mesh.TextureCoordinateChannels[1][2]);

        Mesh mat2Mesh = scene.Meshes[1];
        Assert.Equal(2, mat2Mesh.MaterialIndex);
        Assert.Equal("mesh_tex_c", mat2Mesh.Name);
        Assert.Equal(4, mat2Mesh.VertexCount);
        Assert.Equal(4, mat2Mesh.Normals.Count);
        Assert.Equal(4, mat2Mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(4, mat2Mesh.TextureCoordinateChannels[1].Count);
        Assert.Equal(4, mat2Mesh.VertexColorChannels[0].Count);
        Assert.Equal(2, mat2Mesh.Faces.Count);
        // Face 0: geo verts (2, 3, 4) -> remapped (0, 1, 2); Face 1: geo verts (3, 5, 4) -> remapped (1, 3, 2)
        Assert.Equal([0, 1, 2], mat2Mesh.Faces[0].Indices);
        Assert.Equal([1, 3, 2], mat2Mesh.Faces[1].Indices);
        AssertVector3Near(new SharpDX.Vector3(5f, 11f, 0f), mat2Mesh.Vertices[0]);
        AssertVector3Near(new SharpDX.Vector3(7f, 10f, 0f), mat2Mesh.Vertices[1]);
        AssertVector3Near(new SharpDX.Vector3(7f, 11f, 0f), mat2Mesh.Vertices[2]);
        AssertVector3Near(new SharpDX.Vector3(8f, 10f, 0f), mat2Mesh.Vertices[3]);
        AssertVector3Near(new SharpDX.Vector3(0f, 0f, -1f), mat2Mesh.Normals[3]);
        AssertVector3Near(new SharpDX.Vector3(0.15f, 0.25f, 0f), mat2Mesh.TextureCoordinateChannels[0][3]);
        AssertVector3Near(new SharpDX.Vector3(1.15f, 1.25f, 0f), mat2Mesh.TextureCoordinateChannels[1][3]);
        Assert.InRange(mat2Mesh.VertexColorChannels[0][3].X, 70f / 255f - 1e-4f, 70f / 255f + 1e-4f);
    }

    [Theory]
    [InlineData(BinMeshHeaderFlags.TriangleStrip)]
    [InlineData(BinMeshHeaderFlags.TriangleList)]
    public void BuildExportScene_ClumpBinMeshStripsAndLists_RemapsVerticesAndOmitsEmptyMaterials(BinMeshHeaderFlags flags)
    {
        int[] mat0Indices = flags == BinMeshHeaderFlags.TriangleStrip
            ? [0, 1, 2, 3]       // 2 triangles from 4 strip vertices
            : [0, 1, 2, 2, 1, 3]; // 2 triangles from 6 list indices
        int[] mat2Indices = [4, 5, 6]; // 1 triangle

        var binMeshPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = flags,
            numMeshes = 3,
            totalIndexCount = mat0Indices.Length + mat2Indices.Length,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = mat0Indices.Length, vertexIndices = mat0Indices },
                new BinMesh { materialIndex = 1, indexCount = 0, vertexIndices = [] },
                new BinMesh { materialIndex = 2, indexCount = mat2Indices.Length, vertexIndices = mat2Indices }
            ]
        };

        var clump = new Clump_0010(
            frameList: new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([
                        CreateMaterial("bin_mat0"),
                        CreateMaterial("bin_empty"),
                        CreateMaterial("bin_mat2")
                    ]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                        numTriangles = 0,
                        numVertices = 8,
                        numMorphTargets = 1,
                        ambient = 1f,
                        specular = 1f,
                        diffuse = 1f,
                        triangles = [],
                        morphTargets =
                        [
                            new MorphTarget
                            {
                                hasVertices = 1,
                                hasNormals = 0,
                                vertices =
                                [
                                    new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f), new Vertex3(1f, 1f, 0f),
                                    new Vertex3(10f, 0f, 0f), new Vertex3(11f, 0f, 0f), new Vertex3(10f, 1f, 0f),
                                    new Vertex3(50f, 50f, 50f) // unreferenced
                                ]
                            }
                        ]
                    },
                    geometryExtension: new Extension_0003([binMeshPlg]))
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

        Scene scene = Assimp_IO.BuildExportScene([clump], ".png", SharpDX.Matrix.Identity);

        Assert.Equal(3, scene.MaterialCount);
        Assert.Equal(2, scene.MeshCount);

        Mesh mat0Mesh = scene.Meshes[0];
        Assert.Equal(0, mat0Mesh.MaterialIndex);
        Assert.Equal("mesh_bin_mat0", mat0Mesh.Name);
        Assert.Equal(4, mat0Mesh.VertexCount);
        Assert.Equal(2, mat0Mesh.FaceCount);

        Mesh mat2Mesh = scene.Meshes[1];
        Assert.Equal(2, mat2Mesh.MaterialIndex);
        Assert.Equal("mesh_bin_mat2", mat2Mesh.Name);
        Assert.Equal(3, mat2Mesh.VertexCount);
        Assert.Single(mat2Mesh.Faces);
        AssertVector3Near(new SharpDX.Vector3(10f, 0f, 0f), mat2Mesh.Vertices[0]);
    }

    [Fact]
    public void BuildExportScene_ClumpUnsupportedBinMeshHeaderFlags_Throws()
    {
        var binMeshPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleFan,
            numMeshes = 1,
            totalIndexCount = 3,
            binMeshList = [new BinMesh { materialIndex = 0, indexCount = 3, vertexIndices = [0, 1, 2] }]
        };

        var clump = new Clump_0010(
            frameList: new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([CreateMaterial("fan_mat")]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                        numTriangles = 0,
                        numVertices = 3,
                        numMorphTargets = 1,
                        triangles = [],
                        morphTargets =
                        [
                            new MorphTarget
                            {
                                hasVertices = 1,
                                hasNormals = 0,
                                vertices = [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)]
                            }
                        ]
                    },
                    geometryExtension: new Extension_0003([binMeshPlg]))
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

        Exception ex = Assert.Throws<Exception>(() => Assimp_IO.BuildExportScene([clump], ".png", SharpDX.Matrix.Identity));
        Assert.Contains("Unsupported BinMeshHeaderFlags", ex.Message);
    }

    [Fact]
    public void BuildExportScene_ClumpNonOneToOneAtomics_ResolvesGeometryIndexAndFrameTransforms()
    {
        Geometry_000F geo0 = new Geometry_000F(
            materialList: new MaterialList_0008([CreateMaterial("geo0_mat")]),
            geometryStruct: new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                numTriangles = 1,
                numVertices = 3,
                numMorphTargets = 1,
                triangles = [new RenderWareFile.Triangle(0, 0, 1, 2)],
                morphTargets =
                [
                    new MorphTarget
                    {
                        hasVertices = 1,
                        hasNormals = 0,
                        vertices = [new Vertex3(1f, 0f, 0f), new Vertex3(2f, 0f, 0f), new Vertex3(1f, 1f, 0f)]
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        Geometry_000F geo1 = new Geometry_000F(
            materialList: new MaterialList_0008([CreateMaterial("geo1_mat")]),
            geometryStruct: new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                numTriangles = 1,
                numVertices = 3,
                numMorphTargets = 1,
                triangles = [new RenderWareFile.Triangle(0, 0, 1, 2)],
                morphTargets =
                [
                    new MorphTarget
                    {
                        hasVertices = 1,
                        hasNormals = 0,
                        vertices = [new Vertex3(0f, 2f, 0f), new Vertex3(1f, 2f, 0f), new Vertex3(0f, 3f, 0f)]
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        var clump = new Clump_0010(
            frameList: new FrameList_000E(
                [
                    CreateTranslationFrame(10f, 0f, 0f),
                    CreateTranslationFrame(0f, 20f, 0f),
                    CreateTranslationFrame(0f, 0f, 30f)
                ],
                [new Extension_0003(), new Extension_0003(), new Extension_0003()]),
            geometryList: new GeometryList_001A([geo0, geo1]),
            atomicList:
            [
                // Out-of-order: atomic 0 -> geo 1 with frame 0 (+10 X)
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(frameIndex: 0, geometryIndex: 1, AtomicFlags.CollisionTestAndRender),
                    atomicExtension = new Extension_0003()
                },
                // Out-of-order: atomic 1 -> geo 0 with frame 1 (+20 Y)
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(frameIndex: 1, geometryIndex: 0, AtomicFlags.CollisionTestAndRender),
                    atomicExtension = new Extension_0003()
                },
                // Shared geometry: atomic 2 -> geo 0 with frame 2 (+30 Z)
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(frameIndex: 2, geometryIndex: 0, AtomicFlags.CollisionTestAndRender),
                    atomicExtension = new Extension_0003()
                },
                // Out-of-bounds geometryIndex must be skipped safely
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(frameIndex: 0, geometryIndex: 99, AtomicFlags.CollisionTestAndRender),
                    atomicExtension = new Extension_0003()
                }
            ],
            clumpExtension: new Extension_0003());

        Scene scene = Assimp_IO.BuildExportScene([clump], ".png", SharpDX.Matrix.Identity);

        Assert.Equal(3, scene.MaterialCount);
        Assert.Equal(3, scene.MeshCount);

        // Atomic 0 -> geo 1 at frame 0 (+10, 0, 0)
        Assert.Equal(0, scene.Meshes[0].MaterialIndex);
        Assert.Equal("mesh_geo1_mat", scene.Meshes[0].Name);
        AssertVector3Near(new SharpDX.Vector3(10f, 2f, 0f), scene.Meshes[0].Vertices[0]);

        // Atomic 1 -> geo 0 at frame 1 (0, +20, 0)
        Assert.Equal(1, scene.Meshes[1].MaterialIndex);
        Assert.Equal("mesh_geo0_mat", scene.Meshes[1].Name);
        AssertVector3Near(new SharpDX.Vector3(1f, 20f, 0f), scene.Meshes[1].Vertices[0]);

        // Atomic 2 -> shared geo 0 at frame 2 (0, 0, +30)
        Assert.Equal(2, scene.Meshes[2].MaterialIndex);
        Assert.Equal("mesh_geo0_mat", scene.Meshes[2].Name);
        AssertVector3Near(new SharpDX.Vector3(1f, 0f, 30f), scene.Meshes[2].Vertices[0]);
    }

    [Fact]
    public void BuildExportScene_ClumpWithEmptyAtomicList_FallsBackSafelyWithIdentityFrameTransform()
    {
        var clump = new Clump_0010(
            frameList: new FrameList_000E([CreateTranslationFrame(100f, 0f, 0f)], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([CreateMaterial("fallback_mat")]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                        numTriangles = 1,
                        numVertices = 3,
                        numMorphTargets = 1,
                        triangles = [new RenderWareFile.Triangle(0, 0, 1, 2)],
                        morphTargets =
                        [
                            new MorphTarget
                            {
                                hasVertices = 1,
                                hasNormals = 0,
                                vertices = [new Vertex3(1f, 2f, 3f), new Vertex3(2f, 2f, 3f), new Vertex3(1f, 3f, 3f)]
                            }
                        ]
                    },
                    geometryExtension: new Extension_0003())
            ]),
            atomicList: [],
            clumpExtension: new Extension_0003());

        Scene scene = Assimp_IO.BuildExportScene([clump], ".png", SharpDX.Matrix.Translation(0f, 5f, 0f));

        Assert.Single(scene.Materials);
        Assert.Single(scene.Meshes);
        Assert.Equal(0, scene.Meshes[0].MaterialIndex);
        Assert.Equal("mesh_fallback_mat", scene.Meshes[0].Name);
        AssertVector3Near(new SharpDX.Vector3(1f, 7f, 3f), scene.Meshes[0].Vertices[0]);
    }

    private static System.Numerics.Matrix4x4 ToNumericsMatrix(SharpDX.Matrix m) =>
        new System.Numerics.Matrix4x4(
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildDFFFromScene_NestedParentChildTransforms_UsesRowVectorMultiplicationOrder(bool multiAtomic)
    {
        SharpDX.Matrix parentTransform =
            SharpDX.Matrix.Scaling(2f, 1f, 0.5f) *
            SharpDX.Matrix.RotationY(MathF.PI / 2f) *
            SharpDX.Matrix.Translation(10f, 20f, 30f);

        SharpDX.Matrix childTransform =
            SharpDX.Matrix.Scaling(1f, 3f, 1f) *
            SharpDX.Matrix.RotationZ(MathF.PI / 2f) *
            SharpDX.Matrix.Translation(1f, -2f, 4f);

        SharpDX.Matrix expectedTransform = childTransform * parentTransform;
        SharpDX.Matrix reversedTransform = parentTransform * childTransform;
        Assert.NotEqual(expectedTransform, reversedTransform);

        var scene = new Scene { RootNode = new Node("root") };
        scene.Materials.Add(new Material { Name = "mat0" });

        var parentNode = new Node("parent") { Transform = ToNumericsMatrix(parentTransform) };
        var childNode = new Node("child") { Transform = ToNumericsMatrix(childTransform) };
        childNode.MeshIndices.Add(0);
        parentNode.Children.Add(childNode);
        scene.RootNode.Children.Add(parentNode);

        SharpDX.Vector3[] localVertices =
        [
            new(1f, 2f, 3f),
            new(4f, 2f, 3f),
            new(1f, 5f, 3f)
        ];
        SharpDX.Vector3 localNormal = SharpDX.Vector3.Normalize(new SharpDX.Vector3(1f, 2f, 3f));

        var mesh = new Mesh("m0", PrimitiveType.Triangle) { MaterialIndex = 0 };
        foreach (var v in localVertices)
        {
            mesh.Vertices.Add(new(v.X, v.Y, v.Z));
            mesh.Normals.Add(new(localNormal.X, localNormal.Y, localNormal.Z));
        }
        mesh.Faces.Add(new Face([0, 1, 2]));
        scene.Meshes.Add(mesh);

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(scene, new ImportModelSettings
        {
            MultiAtomic = multiAtomic,
            Normals = true,
            TexCoords = false,
            GeoTriangles = true,
            BinMesh = false
        }));

        GeometryStruct_0001 geo = Assert.Single(clump.geometryList.geometryList).geometryStruct;
        Vertex3[] importedVertices = geo.morphTargets[0].vertices;
        Vertex3[] importedNormals = geo.morphTargets[0].normals;
        Assert.Equal(3, importedVertices.Length);
        Assert.Equal(3, importedNormals.Length);

        SharpDX.Vector3 expectedNormal = Assimp_IO.TransformNormal(localNormal, expectedTransform);
        for (int i = 0; i < 3; i++)
        {
            SharpDX.Vector3 expectedPos = (SharpDX.Vector3)SharpDX.Vector3.Transform(localVertices[i], expectedTransform);
            AssertVertex3Near(expectedPos, importedVertices[i]);
            AssertVertex3Near(expectedNormal, importedNormals[i]);

            float normalLength = new SharpDX.Vector3(importedNormals[i].X, importedNormals[i].Y, importedNormals[i].Z).Length();
            Assert.InRange(normalLength, 0.9999f, 1.0001f);
        }
    }

    [Fact]
    public void BuildDFFFromScene_InstancedMeshUnderMultiAtomic_EmitsDistinctAtomicsAndGeometries()
    {
        var scene = new Scene { RootNode = new Node("root") };
        scene.Materials.Add(new Material { Name = "mat0" });

        SharpDX.Matrix transformA = SharpDX.Matrix.Translation(10f, 0f, 0f);
        SharpDX.Matrix transformB = SharpDX.Matrix.RotationZ(MathF.PI / 2f) * SharpDX.Matrix.Translation(0f, 20f, 5f);

        var nodeA = new Node("instanceA") { Transform = ToNumericsMatrix(transformA) };
        nodeA.MeshIndices.Add(0);
        var nodeB = new Node("instanceB") { Transform = ToNumericsMatrix(transformB) };
        nodeB.MeshIndices.Add(0);

        scene.RootNode.Children.Add(nodeA);
        scene.RootNode.Children.Add(nodeB);

        var sharedMesh = new Mesh("shared", PrimitiveType.Triangle) { MaterialIndex = 0 };
        sharedMesh.Vertices.AddRange([new(1f, 0f, 0f), new(2f, 0f, 0f), new(1f, 1f, 0f)]);
        sharedMesh.Normals.AddRange([new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f)]);
        sharedMesh.Faces.Add(new Face([0, 1, 2]));
        scene.Meshes.Add(sharedMesh);

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(scene, new ImportModelSettings
        {
            MultiAtomic = true,
            Normals = true,
            TexCoords = false,
            GeoTriangles = true,
            BinMesh = false
        }));

        Assert.Equal(2, clump.atomicList.Length);
        Assert.Equal(2, clump.geometryList.geometryList.Length);

        Vertex3[] vertsA = clump.geometryList.geometryList[0].geometryStruct.morphTargets[0].vertices;
        Vertex3[] vertsB = clump.geometryList.geometryList[1].geometryStruct.morphTargets[0].vertices;

        AssertVertex3Near((SharpDX.Vector3)SharpDX.Vector3.Transform(new SharpDX.Vector3(1f, 0f, 0f), transformA), vertsA[0]);
        AssertVertex3Near((SharpDX.Vector3)SharpDX.Vector3.Transform(new SharpDX.Vector3(1f, 0f, 0f), transformB), vertsB[0]);
    }

    [Fact]
    public void BuildDFFFromScene_InstancedMeshLimitCheck_ValidatesTotalInSingleAtomicAndPerInstanceInMultiAtomic()
    {
        var scene = new Scene { RootNode = new Node("root") };
        scene.Materials.Add(new Material { Name = "mat0" });

        var nodeA = new Node("instA");
        nodeA.MeshIndices.Add(0);
        var nodeB = new Node("instB");
        nodeB.MeshIndices.Add(0);
        scene.RootNode.Children.Add(nodeA);
        scene.RootNode.Children.Add(nodeB);

        // 40,000 vertices per instance: within 65,535 individually, exceeds 65,535 when instanced twice in single-atomic mode.
        var mesh = new Mesh("bigShared", PrimitiveType.Triangle) { MaterialIndex = 0 };
        for (int i = 0; i < 40000; i++)
            mesh.Vertices.Add(new(i, 0f, 0f));
        mesh.Faces.Add(new Face([0, 1, 2]));
        scene.Meshes.Add(mesh);

        Assert.Throws<ArgumentException>(() => Assimp_IO.BuildDFFFromScene(scene, new ImportModelSettings
        {
            MultiAtomic = false,
            Normals = false,
            TexCoords = false,
            GeoTriangles = true,
            BinMesh = false
        }));

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(scene, new ImportModelSettings
        {
            MultiAtomic = true,
            Normals = false,
            TexCoords = false,
            GeoTriangles = true,
            BinMesh = false
        }));

        Assert.Equal(2, clump.atomicList.Length);
        Assert.Equal(2, clump.geometryList.geometryList.Length);
    }

    [Fact]
    public void BuildDFFFromScene_MixedNormalsAndUV2InSingleAtomic_PadsMissingChannelsToVertexCount()
    {
        var scene = new Scene { RootNode = new Node("root") };
        scene.Materials.Add(new Material { Name = "mat0" });
        scene.Materials.Add(new Material { Name = "mat1" });

        // Mesh 0: no normals, no UV1, no UV2
        var mesh0 = new Mesh("plain", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh0.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f)]);
        mesh0.Faces.Add(new Face([0, 1, 2]));

        // Mesh 1: has normals and UV2, but no UV1
        var mesh1 = new Mesh("withNormalsAndUV2", PrimitiveType.Triangle) { MaterialIndex = 1 };
        mesh1.Vertices.AddRange([new(2f, 0f, 0f), new(3f, 0f, 0f), new(2f, 1f, 0f)]);
        mesh1.Normals.AddRange([new(0f, 1f, 0f), new(0f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh1.TextureCoordinateChannels[1].AddRange([new(0.25f, 0.5f, 0f), new(0.75f, 0.5f, 0f), new(0.25f, 1f, 0f)]);
        mesh1.Faces.Add(new Face([0, 1, 2]));

        scene.Meshes.Add(mesh0);
        scene.Meshes.Add(mesh1);

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(scene, new ImportModelSettings
        {
            MultiAtomic = false,
            Normals = true,
            TexCoords = false,
            GeoTriangles = true,
            BinMesh = false
        }));

        GeometryStruct_0001 geo = Assert.Single(clump.geometryList.geometryList).geometryStruct;
        Assert.Equal(6, geo.numVertices);
        Assert.True((geo.geometryFlags & GeometryFlags.rpGEOMETRYNORMALS) != 0);
        Assert.True((geo.geometryFlags & GeometryFlags.rpGEOMETRYTEXTURED2) != 0);

        Assert.Equal(geo.numVertices, geo.morphTargets[0].normals.Length);
        Assert.Equal(geo.numVertices, geo.textCoords.Length);
        Assert.Equal(geo.numVertices, geo.textCoords2.Length);

        // Mesh 0 padded normals -> (0, 0, 1) and padded UV2 -> (0, 0)
        for (int i = 0; i < 3; i++)
        {
            AssertVertex3Near(new SharpDX.Vector3(0f, 0f, 1f), geo.morphTargets[0].normals[i]);
            Assert.Equal(0f, geo.textCoords2[i].X);
            Assert.Equal(0f, geo.textCoords2[i].Y);
        }

        // Mesh 1 preserves its normals and UV2
        for (int i = 3; i < 6; i++)
            AssertVertex3Near(new SharpDX.Vector3(0f, 1f, 0f), geo.morphTargets[0].normals[i]);
        Assert.Equal(0.25f, geo.textCoords2[3].X);
        Assert.Equal(0.5f, geo.textCoords2[3].Y);
    }

    [Fact]
    public void BuildExportScene_GameCubeNativeWorldBsp_EmitsOnlyNonEmptyMeshesAppliesWorldTransformAndOffsetsMaterials()
    {
        var precedingClump = new Clump_0010(
            frameList: new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([CreateMaterial("preceding_mat")]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                        numTriangles = 1,
                        numVertices = 3,
                        numMorphTargets = 1,
                        triangles = [new RenderWareFile.Triangle(0, 0, 1, 2)],
                        morphTargets =
                        [
                            new MorphTarget
                            {
                                hasVertices = 1,
                                hasNormals = 0,
                                vertices = [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)]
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

        var inputNormal = SharpDX.Vector3.Normalize(new SharpDX.Vector3(1f, 2f, 0f));
        var nativeData = new NativeDataGC
        {
            token = 1,
            serialNumber = 1,
            flags = 0,
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(1f, 0f, 0f), new Vertex3(2f, 0f, 0f), new Vertex3(1f, 1f, 0f)],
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
                    strips = []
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
                            indices = [[0, 0], [1, 0], [2, 0]]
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

        var nativeSectorStruct = new AtomicSectorStruct_0001();
        typeof(AtomicSectorStruct_0001).GetProperty(nameof(AtomicSectorStruct_0001.isNativeData))!.SetValue(nativeSectorStruct, true);

        var nativeSector = new AtomicSector_0009
        {
            atomicSectorStruct = nativeSectorStruct,
            atomicSectorExtension = new Extension_0003([nativeDataPlg])
        };

        var nativeWorld = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008([
                CreateMaterial("gc_world_unused"),
                CreateMaterial("gc_world_used")
            ]),
            firstWorldChunk = nativeSector,
            worldExtension = new Extension_0003()
        };

        SharpDX.Matrix worldTransform =
            SharpDX.Matrix.Scaling(2f, 1f, 1f) *
            SharpDX.Matrix.RotationZ(MathF.PI / 2f) *
            SharpDX.Matrix.Translation(5f, 10f, 15f);

        Scene scene = Assimp_IO.BuildExportScene([precedingClump, nativeWorld], ".png", worldTransform);

        Assert.Equal(3, scene.MaterialCount);
        Assert.Equal(2, scene.MeshCount);
        Assert.All(scene.Meshes, m => Assert.True(m.FaceCount > 0));

        Mesh nativeWorldMesh = scene.Meshes[1];
        Assert.Equal(2, nativeWorldMesh.MaterialIndex);
        Assert.Single(nativeWorldMesh.Faces);

        SharpDX.Vector3 expectedPos0 = (SharpDX.Vector3)SharpDX.Vector3.Transform(new SharpDX.Vector3(1f, 0f, 0f), worldTransform);
        SharpDX.Vector3 expectedNormal = Assimp_IO.TransformNormal(inputNormal, worldTransform);
        AssertVector3Near(expectedPos0, nativeWorldMesh.Vertices[0]);
        AssertVector3Near(expectedNormal, nativeWorldMesh.Normals[0]);
    }

    [Fact]
    public void BuildExportScene_NonNativeWorldBsp_AppliesWorldTransformOffsetsMaterialsAndOmitsUnusedMaterials()
    {
        var precedingClump = new Clump_0010(
            frameList: new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([CreateMaterial("preceding_mat")]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                        numTriangles = 1,
                        numVertices = 3,
                        numMorphTargets = 1,
                        triangles = [new RenderWareFile.Triangle(0, 0, 1, 2)],
                        morphTargets =
                        [
                            new MorphTarget
                            {
                                hasVertices = 1,
                                hasNormals = 0,
                                vertices = [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)]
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

        var sector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                numVertices = 6,
                numTriangles = 2,
                vertexArray =
                [
                    new Vertex3(1f, 2f, 3f), new Vertex3(2f, 2f, 3f), new Vertex3(1f, 3f, 3f),
                    new Vertex3(10f, 0f, 0f), new Vertex3(11f, 0f, 0f), new Vertex3(10f, 1f, 0f)
                ],
                triangleArray =
                [
                    new RenderWareFile.Triangle(0, 0, 1, 2),
                    new RenderWareFile.Triangle(2, 3, 4, 5)
                ]
            },
            atomicSectorExtension = new Extension_0003()
        };

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008([
                CreateMaterial("world_mat0"),
                CreateMaterial("world_unused"),
                CreateMaterial("world_mat2")
            ]),
            firstWorldChunk = sector,
            worldExtension = new Extension_0003()
        };

        SharpDX.Matrix worldTransform =
            SharpDX.Matrix.Scaling(2f, 3f, 1f) *
            SharpDX.Matrix.Translation(100f, -50f, 25f);

        Scene scene = Assimp_IO.BuildExportScene([precedingClump, world], ".png", worldTransform);

        Assert.Equal(4, scene.MaterialCount);
        Assert.Equal(3, scene.MeshCount);
        Assert.All(scene.Meshes, m => Assert.True(m.FaceCount > 0));

        Mesh worldMat0Mesh = scene.Meshes[1];
        Assert.Equal(1, worldMat0Mesh.MaterialIndex);
        Assert.Equal("mesh_world_mat0", worldMat0Mesh.Name);
        AssertVector3Near((SharpDX.Vector3)SharpDX.Vector3.Transform(new SharpDX.Vector3(1f, 2f, 3f), worldTransform), worldMat0Mesh.Vertices[0]);

        Mesh worldMat2Mesh = scene.Meshes[2];
        Assert.Equal(3, worldMat2Mesh.MaterialIndex);
        Assert.Equal("mesh_world_mat2", worldMat2Mesh.Name);
        AssertVector3Near((SharpDX.Vector3)SharpDX.Vector3.Transform(new SharpDX.Vector3(10f, 0f, 0f), worldTransform), worldMat2Mesh.Vertices[0]);
    }

    private static Scene CreateTwoMeshImportScene()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };

        scene.Materials.Add(new Material
        {
            Name = "mat0",
            ColorDiffuse = new System.Numerics.Vector4(0.25f, 0.5f, 0.75f, 1f),
            ColorAmbient = new System.Numerics.Vector4(0.1f, 0.2f, 0.3f, 0.4f),
            ColorSpecular = new System.Numerics.Vector4(0.5f, 0.6f, 0.7f, 0.8f)
        });
        scene.Materials.Add(new Material
        {
            Name = "mat1",
            ColorDiffuse = new System.Numerics.Vector4(0.8f, 0.4f, 0.2f, 0.9f),
            ColorAmbient = new System.Numerics.Vector4(0.2f, 0.2f, 0.2f, 0.5f),
            ColorSpecular = new System.Numerics.Vector4(0.3f, 0.3f, 0.3f, 0.6f)
        });

        var mesh0 = new Mesh("quad0", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh0.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh0.Normals.AddRange([new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f)]);
        mesh0.TextureCoordinateChannels[0].AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh0.TextureCoordinateChannels[1].AddRange([new(0.1f, 0.2f, 0f), new(0.3f, 0.4f, 0f), new(0.5f, 0.6f, 0f), new(0.7f, 0.8f, 0f)]);
        mesh0.VertexColorChannels[0].AddRange([
            new(1f, 0f, 0f, 1f),
            new(0f, 1f, 0f, 1f),
            new(0f, 0f, 1f, 1f),
            new(1f, 1f, 0f, 1f)
        ]);
        mesh0.Faces.Add(new Face([0, 1, 2]));
        mesh0.Faces.Add(new Face([0, 2, 3]));

        var mesh1 = new Mesh("tri1", PrimitiveType.Triangle) { MaterialIndex = 1 };
        mesh1.Vertices.AddRange([new(2f, 0f, 0f), new(3f, 0f, 0f), new(2f, 1f, 0f)]);
        mesh1.Normals.AddRange([new(0f, 1f, 0f), new(0f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh1.TextureCoordinateChannels[0].AddRange([new(0.2f, 0.3f, 0f), new(0.4f, 0.5f, 0f), new(0.6f, 0.7f, 0f)]);
        mesh1.Faces.Add(new Face([0, 1, 2]));

        scene.Meshes.Add(mesh0);
        scene.Meshes.Add(mesh1);
        scene.RootNode.MeshIndices.Add(0);
        scene.RootNode.MeshIndices.Add(1);
        return scene;
    }

    [Fact]
    public void BuildDFFFromScene_NullSettings_SkipsStripifierAndEmitsExactFaceOrderTriangles()
    {
        Scene scene = CreateTwoMeshImportScene();
        int stripifierCalls = 0;

        bool StripifierSpy(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            stripifierCalls++;
            outputIndices = [];
            return false;
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(
            Assimp_IO.BuildDFFFromScene(scene, settings: null, tryGenerateStrips: StripifierSpy));

        Assert.Equal(0, stripifierCalls);
        Geometry_000F geo = Assert.Single(clump.geometryList.geometryList);
        Assert.Empty(geo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>());
        Assert.False(geo.geometryStruct.GeometryTristrip);
        Assert.False(geo.geometryStruct.GeometryModulateMaterialColor);
        Assert.Equal(7, geo.geometryStruct.numVertices);
        Assert.Equal(3, geo.geometryStruct.numTriangles);

        RenderWareFile.Triangle[] expectedTriangles =
        [
            new RenderWareFile.Triangle(0, 0, 1, 2),
            new RenderWareFile.Triangle(0, 0, 2, 3),
            new RenderWareFile.Triangle(1, 4, 5, 6)
        ];
        Assert.Equal(expectedTriangles, geo.geometryStruct.triangles);
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, false)]
    public void BuildDFFFromScene_BinMeshDisabled_SkipsStripifierAndPreservesFlagSemantics(
        bool geoTriangles, bool triStrips, bool multiAtomic, bool ignoreMeshColors)
    {
        Scene scene = CreateTwoMeshImportScene();
        int stripifierCalls = 0;

        bool StripifierSpy(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            stripifierCalls++;
            outputIndices = [];
            return false;
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                BinMesh = false,
                GeoTriangles = geoTriangles,
                TriStrips = triStrips,
                MultiAtomic = multiAtomic,
                IgnoreMeshColors = ignoreMeshColors,
                CollTree = true,
                Normals = true,
                TexCoords = true,
                VertexColors = true
            },
            StripifierSpy));

        Assert.Equal(0, stripifierCalls);
        Assert.Equal(multiAtomic ? 2 : 1, clump.geometryList.geometryList.Length);

        bool expectedGeometryTristrip = !geoTriangles && triStrips;
        foreach (Geometry_000F geo in clump.geometryList.geometryList)
        {
            Assert.Empty(geo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>());
            Assert.Equal(expectedGeometryTristrip, geo.geometryStruct.GeometryTristrip);
            Assert.Equal(!ignoreMeshColors, geo.geometryStruct.GeometryModulateMaterialColor);

            if (geoTriangles)
                Assert.Single(geo.geometryExtension.extensionSectionList.OfType<CollisionPLG_011D_Pre36001>());
            else
                Assert.Empty(geo.geometryExtension.extensionSectionList.OfType<CollisionPLG_011D_Pre36001>());

            MaterialStruct_0001 mat0 = geo.materialList.materialList[0].materialStruct;
            if (ignoreMeshColors)
            {
                Assert.Equal(new RenderWareFile.Color(255, 255, 255, 255), mat0.color);
                Assert.Equal(1f, mat0.diffuse);
                Assert.Equal(1f, mat0.ambient);
                Assert.Equal(1f, mat0.specular);
            }
            else
            {
                Assert.NotEqual(new RenderWareFile.Color(255, 255, 255, 255), mat0.color);
            }
        }

        if (!geoTriangles)
        {
            Assert.All(clump.geometryList.geometryList, geo => Assert.Empty(geo.geometryStruct.triangles));
        }
        else if (!multiAtomic)
        {
            GeometryStruct_0001 geo = clump.geometryList.geometryList[0].geometryStruct;
            Assert.Equal(
                [
                    new RenderWareFile.Triangle(0, 0, 1, 2),
                    new RenderWareFile.Triangle(0, 0, 2, 3),
                    new RenderWareFile.Triangle(1, 4, 5, 6)
                ],
                geo.triangles);
        }
        else
        {
            Assert.Equal(
                [
                    new RenderWareFile.Triangle(0, 0, 1, 2),
                    new RenderWareFile.Triangle(0, 0, 2, 3)
                ],
                clump.geometryList.geometryList[0].geometryStruct.triangles);
            Assert.Equal(
                [new RenderWareFile.Triangle(0, 0, 1, 2)],
                clump.geometryList.geometryList[1].geometryStruct.triangles);
        }
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    public void BuildDFFFromScene_BinMeshEnabled_BuildsBinMeshAndGuardsTriangleGeneration(
        bool geoTriangles, bool triStrips, bool multiAtomic, bool ignoreMeshColors)
    {
        Scene scene = CreateTwoMeshImportScene();
        int stripifierCalls = 0;

        bool StripifierWrapper(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            stripifierCalls++;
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

        var settings = new ImportModelSettings
        {
            BinMesh = true,
            GeoTriangles = geoTriangles,
            TriStrips = triStrips,
            MultiAtomic = multiAtomic,
            IgnoreMeshColors = ignoreMeshColors,
            CollTree = true,
            Normals = true,
            TexCoords = true,
            VertexColors = true
        };

        Clump_0010 clumpWithSpy = Assert.IsType<Clump_0010>(
            Assimp_IO.BuildDFFFromScene(scene, settings, StripifierWrapper));
        Clump_0010 clumpDirect = Assert.IsType<Clump_0010>(
            Assimp_IO.BuildDFFFromScene(scene, settings, tryGenerateStrips: null));

        Assert.Equal(2, stripifierCalls);
        Assert.Equal(multiAtomic ? 2 : 1, clumpWithSpy.geometryList.geometryList.Length);
        Assert.Equal(clumpWithSpy.geometryList.geometryList.Length, clumpDirect.geometryList.geometryList.Length);

        for (int g = 0; g < clumpWithSpy.geometryList.geometryList.Length; g++)
        {
            Geometry_000F spyGeo = clumpWithSpy.geometryList.geometryList[g];
            Geometry_000F directGeo = clumpDirect.geometryList.geometryList[g];

            Assert.Equal(triStrips, directGeo.geometryStruct.GeometryTristrip);
            Assert.Equal(!ignoreMeshColors, directGeo.geometryStruct.GeometryModulateMaterialColor);

            BinMeshPLG_050E spyBin = spyGeo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().Single();
            BinMeshPLG_050E directBin = directGeo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().Single();
            Assert.Equal(triStrips ? BinMeshHeaderFlags.TriangleStrip : BinMeshHeaderFlags.TriangleList, directBin.binMeshHeaderFlags);
            Assert.Equal(spyBin.numMeshes, directBin.numMeshes);
            Assert.Equal(spyBin.totalIndexCount, directBin.totalIndexCount);
            for (int b = 0; b < spyBin.binMeshList.Length; b++)
                Assert.Equal(spyBin.binMeshList[b].vertexIndices, directBin.binMeshList[b].vertexIndices);

            Assert.Equal(spyGeo.geometryStruct.triangles, directGeo.geometryStruct.triangles);
            if (geoTriangles)
            {
                Assert.NotEmpty(directGeo.geometryStruct.triangles);
                Assert.Single(directGeo.geometryExtension.extensionSectionList.OfType<CollisionPLG_011D_Pre36001>());
            }
            else
            {
                Assert.Empty(directGeo.geometryStruct.triangles);
                Assert.Empty(directGeo.geometryExtension.extensionSectionList.OfType<CollisionPLG_011D_Pre36001>());
            }
        }
    }

    [Fact]
    public void BuildDFFFromScene_BinMeshDisabled_SkipsNonTriangleFacesAndOutOfRangeIndices()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });

        var meshValidMat = new Mesh("mixed", PrimitiveType.Triangle) { MaterialIndex = 0 };
        meshValidMat.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        meshValidMat.Faces.Add(new Face([0, 1, 2]));                         // valid triangle 0
        meshValidMat.Faces.Add(new Face([0, 1]));                            // line (IndexCount != 3) -> skipped
        meshValidMat.Faces.Add(new Face([0, 1, 2, 3]));                      // quad (IndexCount != 3) -> skipped
        meshValidMat.Faces.Add(new Face([-1, 1, 2]));                        // negative index -> skipped
        meshValidMat.Faces.Add(new Face([0, ushort.MaxValue + 1, 2]));       // > ushort.MaxValue -> skipped
        meshValidMat.Faces.Add(new Face([0, 2, 3]));                         // valid triangle 1

        var meshOutOfRangeMat = new Mesh("badMat", PrimitiveType.Triangle) { MaterialIndex = -1 };
        meshOutOfRangeMat.Vertices.AddRange([new(2f, 0f, 0f), new(3f, 0f, 0f), new(2f, 1f, 0f)]);
        meshOutOfRangeMat.Faces.Add(new Face([0, 1, 2]));                    // negative materialIndex -> skipped

        scene.Meshes.Add(meshValidMat);
        scene.Meshes.Add(meshOutOfRangeMat);
        scene.RootNode.MeshIndices.Add(0);
        scene.RootNode.MeshIndices.Add(1);

        int stripifierCalls = 0;
        bool StripifierSpy(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            stripifierCalls++;
            outputIndices = [];
            return false;
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                BinMesh = false,
                GeoTriangles = true,
                TriStrips = true,
                MultiAtomic = false,
                Normals = false,
                TexCoords = false
            },
            StripifierSpy));

        Assert.Equal(0, stripifierCalls);
        GeometryStruct_0001 geo = Assert.Single(clump.geometryList.geometryList).geometryStruct;
        Assert.False(geo.GeometryTristrip);
        Assert.Equal(
            [
                new RenderWareFile.Triangle(0, 0, 1, 2),
                new RenderWareFile.Triangle(0, 0, 2, 3)
            ],
            geo.triangles);
    }

    [Fact]
    public void BuildDFFFromScene_BinMeshDisabled_MultiMeshSingleAtomic_SkipsNegativeAndOutOfRangeIndicesWithoutWrapping()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });
        scene.Materials.Add(new Material { Name = "mat1" });
        scene.Materials.Add(new Material { Name = "mat2" });

        // Mesh 0 contributes 4 vertices (indices 0..3), so totalVertices == 4 when Mesh 1 is processed.
        var mesh0 = new Mesh("mesh0", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh0.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh0.Faces.Add(new Face([0, 1, 2]));
        mesh0.Faces.Add(new Face([0, 2, 3]));

        // Mesh 1 contributes 3 vertices (offset 4..6). Invalid faces must not wrap into Mesh 0 or reach into Mesh 2.
        var mesh1 = new Mesh("mesh1", PrimitiveType.Triangle) { MaterialIndex = 1 };
        mesh1.Vertices.AddRange([new(2f, 0f, 0f), new(3f, 0f, 0f), new(2f, 1f, 0f)]);
        mesh1.Faces.Add(new Face([-1, 1, 2]));                         // wraps to vertex 3 in mesh0 -> skipped
        mesh1.Faces.Add(new Face([-4, 1, 2]));                         // -totalVertices wraps to vertex 0 -> skipped
        mesh1.Faces.Add(new Face([0, 3, 2]));                          // == mesh1.VertexCount (reaches mesh2) -> skipped
        mesh1.Faces.Add(new Face([0, 4, 2]));                          // > mesh1.VertexCount (reaches mesh2) -> skipped
        mesh1.Faces.Add(new Face([0, 1, 2]));                          // valid -> (4, 5, 6)

        // Mesh 2 contributes 3 vertices (offset 7..9).
        var mesh2 = new Mesh("mesh2", PrimitiveType.Triangle) { MaterialIndex = 2 };
        mesh2.Vertices.AddRange([new(4f, 0f, 0f), new(5f, 0f, 0f), new(4f, 1f, 0f)]);
        mesh2.Faces.Add(new Face([0, 1, 2]));                          // valid -> (7, 8, 9)

        scene.Meshes.Add(mesh0);
        scene.Meshes.Add(mesh1);
        scene.Meshes.Add(mesh2);
        scene.RootNode.MeshIndices.Add(0);
        scene.RootNode.MeshIndices.Add(1);
        scene.RootNode.MeshIndices.Add(2);

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                BinMesh = false,
                GeoTriangles = true,
                TriStrips = false,
                MultiAtomic = false,
                Normals = false,
                TexCoords = false
            }));

        GeometryStruct_0001 geo = Assert.Single(clump.geometryList.geometryList).geometryStruct;
        Assert.Equal(10, geo.numVertices);
        Assert.Equal(4, geo.numTriangles);
        Assert.Equal(
            [
                new RenderWareFile.Triangle(0, 0, 1, 2),
                new RenderWareFile.Triangle(0, 0, 2, 3),
                new RenderWareFile.Triangle(1, 4, 5, 6),
                new RenderWareFile.Triangle(2, 7, 8, 9)
            ],
            geo.triangles);
    }

    [Fact]
    public void BuildDFFFromScene_BinMeshEnabled_MultiMeshSingleAtomic_SkipsNegativeAndOutOfRangeIndicesWithoutWrapping()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });
        scene.Materials.Add(new Material { Name = "mat1" });
        scene.Materials.Add(new Material { Name = "mat2" });

        var mesh0 = new Mesh("mesh0", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh0.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh0.Faces.Add(new Face([0, 1, 2]));
        mesh0.Faces.Add(new Face([0, 2, 3]));

        var mesh1 = new Mesh("mesh1", PrimitiveType.Triangle) { MaterialIndex = 1 };
        mesh1.Vertices.AddRange([new(2f, 0f, 0f), new(3f, 0f, 0f), new(2f, 1f, 0f)]);
        mesh1.Faces.Add(new Face([-1, 1, 2]));
        mesh1.Faces.Add(new Face([-4, 1, 2]));
        mesh1.Faces.Add(new Face([0, 3, 2]));
        mesh1.Faces.Add(new Face([0, 4, 2]));
        mesh1.Faces.Add(new Face([0, 1, 2]));

        var mesh2 = new Mesh("mesh2", PrimitiveType.Triangle) { MaterialIndex = 2 };
        mesh2.Vertices.AddRange([new(4f, 0f, 0f), new(5f, 0f, 0f), new(4f, 1f, 0f)]);
        mesh2.Faces.Add(new Face([0, 1, 2]));

        scene.Meshes.Add(mesh0);
        scene.Meshes.Add(mesh1);
        scene.Meshes.Add(mesh2);
        scene.RootNode.MeshIndices.Add(0);
        scene.RootNode.MeshIndices.Add(1);
        scene.RootNode.MeshIndices.Add(2);

        bool StripifierFallback(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            outputIndices = [];
            return false;
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                BinMesh = true,
                GeoTriangles = true,
                TriStrips = false,
                MultiAtomic = false,
                Normals = false,
                TexCoords = false
            },
            StripifierFallback));

        Geometry_000F geo = Assert.Single(clump.geometryList.geometryList);
        BinMeshPLG_050E binPlg = geo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().Single();
        Assert.Equal(3, binPlg.binMeshList.Length);
        Assert.Equal([0, 1, 2, 0, 2, 3], binPlg.binMeshList[0].vertexIndices);
        Assert.Equal([4, 5, 6], binPlg.binMeshList[1].vertexIndices);
        Assert.Equal([7, 8, 9], binPlg.binMeshList[2].vertexIndices);

        Assert.Equal(
            [
                new RenderWareFile.Triangle(0, 0, 1, 2),
                new RenderWareFile.Triangle(0, 0, 2, 3),
                new RenderWareFile.Triangle(1, 4, 5, 6),
                new RenderWareFile.Triangle(2, 7, 8, 9)
            ],
            geo.geometryStruct.triangles);
    }

    [Fact]
    public void AssimpDffGeometryBuilder_TryResolveTriangleIndices_ValidatesRawAndOffsetBounds()
    {
        Assert.False(AssimpDffGeometryBuilder.TryResolveTriangleIndices(null, 3, 0, out _, out _, out _));
        Assert.False(AssimpDffGeometryBuilder.TryResolveTriangleIndices(new Face([0, 1]), 3, 0, out _, out _, out _));
        Assert.False(AssimpDffGeometryBuilder.TryResolveTriangleIndices(new Face([0, 1, 2, 3]), 4, 0, out _, out _, out _));
        Assert.False(AssimpDffGeometryBuilder.TryResolveTriangleIndices(new Face([-1, 1, 2]), 3, 10, out _, out _, out _));
        Assert.False(AssimpDffGeometryBuilder.TryResolveTriangleIndices(new Face([0, 3, 2]), 3, 10, out _, out _, out _));
        Assert.False(AssimpDffGeometryBuilder.TryResolveTriangleIndices(new Face([0, 1, 2]), 3, -1, out _, out _, out _));

        // Offset reaching ushort.MaxValue is valid; ushort.MaxValue + 1 is rejected.
        Assert.True(AssimpDffGeometryBuilder.TryResolveTriangleIndices(
            new Face([0, 1, 2]), 3, ushort.MaxValue - 2, out ushort v0, out ushort v1, out ushort v2));
        Assert.Equal((ushort)(ushort.MaxValue - 2), v0);
        Assert.Equal((ushort)(ushort.MaxValue - 1), v1);
        Assert.Equal(ushort.MaxValue, v2);

        Assert.False(AssimpDffGeometryBuilder.TryResolveTriangleIndices(
            new Face([0, 1, 2]), 3, ushort.MaxValue - 1, out _, out _, out _));
    }

    [Fact]
    public void BuildCollDFFFromScene_SkipsNegativeAndOutOfRangeFaceIndicesWithoutWrapping()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };

        var mesh0 = new Mesh("coll0", PrimitiveType.Triangle);
        mesh0.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh0.Faces.Add(new Face([0, 1, 2]));                         // valid triangle 0
        mesh0.Faces.Add(new Face([-1, 1, 2]));                        // negative index -> skipped
        mesh0.Faces.Add(new Face([0, 4, 2]));                         // == m.VertexCount -> skipped
        mesh0.Faces.Add(new Face([0, ushort.MaxValue + 1, 2]));       // > ushort.MaxValue -> skipped
        mesh0.Faces.Add(new Face([0, 2, 3]));                         // valid triangle 1

        var mesh1 = new Mesh("coll1", PrimitiveType.Triangle);
        mesh1.Vertices.AddRange([new(2f, 0f, 0f), new(3f, 0f, 0f), new(2f, 1f, 0f)]);
        mesh1.Faces.Add(new Face([0, 3, 2]));                         // == m.VertexCount -> skipped
        mesh1.Faces.Add(new Face([0, 1, 2]));                         // valid triangle offset by 4 -> (4, 5, 6)

        scene.Meshes.Add(mesh0);
        scene.Meshes.Add(mesh1);

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildCollDFFFromScene(scene));
        GeometryStruct_0001 geo = Assert.Single(clump.geometryList.geometryList).geometryStruct;

        Assert.Equal(7, geo.numVertices);
        Assert.Equal(3, geo.numTriangles);
        Assert.Equal(
            [
                new RenderWareFile.Triangle(0, 0, 1, 2),
                new RenderWareFile.Triangle(0, 0, 2, 3),
                new RenderWareFile.Triangle(0, 4, 5, 6)
            ],
            geo.triangles);
    }

    [Fact]
    public void BuildDFFFromScene_BinMeshEnabled_SkipsNegativeAndOutOfRangeFaceIndicesWithoutWrapping()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });

        var mesh = new Mesh("mixedBinMesh", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh.Faces.Add(new Face([0, 1, 2]));                         // valid triangle 0
        mesh.Faces.Add(new Face([-1, 1, 2]));                        // negative index -> skipped
        mesh.Faces.Add(new Face([0, 4, 2]));                         // == m.VertexCount -> skipped
        mesh.Faces.Add(new Face([0, ushort.MaxValue + 1, 2]));       // > ushort.MaxValue -> skipped
        mesh.Faces.Add(new Face([0, 2, 3]));                         // valid triangle 1

        scene.Meshes.Add(mesh);
        scene.RootNode.MeshIndices.Add(0);

        ushort[] observedInputIndices = null;
        bool StripifierSpy(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            observedInputIndices = indices.ToArray();
            outputIndices = [];
            return false; // fallback to listIndices
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                BinMesh = true,
                GeoTriangles = true,
                TriStrips = false,
                MultiAtomic = false,
                Normals = false,
                TexCoords = false
            },
            StripifierSpy));

        Assert.Equal([0, 1, 2, 0, 2, 3], observedInputIndices);

        Geometry_000F geo = Assert.Single(clump.geometryList.geometryList);
        BinMeshPLG_050E binPlg = geo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().Single();
        BinMesh binMesh = Assert.Single(binPlg.binMeshList);

        Assert.Equal([0, 1, 2, 0, 2, 3], binMesh.vertexIndices);
        Assert.Equal(
            [
                new RenderWareFile.Triangle(0, 0, 1, 2),
                new RenderWareFile.Triangle(0, 0, 2, 3)
            ],
            geo.geometryStruct.triangles);
    }

    [Fact]
    public void BuildDFFFromScene_BinMeshEnabled_AllInvalidFaces_SkipsEmptyBinMeshAndStripifier()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });

        var mesh = new Mesh("allInvalid", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f)]);
        mesh.Faces.Add(new Face([-1, 0, 1]));
        mesh.Faces.Add(new Face([0, 3, 2]));
        mesh.Faces.Add(new Face([0, ushort.MaxValue + 1, 2]));

        scene.Meshes.Add(mesh);
        scene.RootNode.MeshIndices.Add(0);

        int stripifierCalls = 0;
        bool StripifierSpy(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            stripifierCalls++;
            outputIndices = [];
            return false;
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                BinMesh = true,
                GeoTriangles = true,
                TriStrips = true,
                MultiAtomic = false,
                Normals = false,
                TexCoords = false
            },
            StripifierSpy));

        Assert.Equal(0, stripifierCalls);
        Geometry_000F geo = Assert.Single(clump.geometryList.geometryList);
        Assert.Empty(geo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>());
        Assert.Empty(geo.geometryStruct.triangles);
    }

    [Fact]
    public void BuildDFFFromScene_SingleGeometryStripifierFallback_RebuildsTrianglesFromAllListBinMeshes()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });
        scene.Materials.Add(new Material { Name = "mat1" });

        // Mesh 0: 2 triangles as list ([0, 1, 2], [0, 2, 3])
        var mesh0 = new Mesh("stripFirst", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh0.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh0.Faces.Add(new Face([0, 1, 2]));
        mesh0.Faces.Add(new Face([0, 2, 3]));

        // Mesh 1: 1 triangle ([4, 5, 6] after offset) that triggers strip-to-list fallback
        var mesh1 = new Mesh("fallbackSecond", PrimitiveType.Triangle) { MaterialIndex = 1 };
        mesh1.Vertices.AddRange([new(2f, 0f, 0f), new(3f, 0f, 0f), new(2f, 1f, 0f)]);
        mesh1.Faces.Add(new Face([0, 1, 2]));

        scene.Meshes.Add(mesh0);
        scene.Meshes.Add(mesh1);
        scene.RootNode.MeshIndices.Add(0);
        scene.RootNode.MeshIndices.Add(1);

        int callIndex = 0;
        bool StripifierCallback(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            if (callIndex++ == 0)
            {
                // Return a strip whose FilterTriangleStrip output ([0,1,2], [2,1,3]) differs from
                // the raw triangle list ([0,1,2], [0,2,3]) so stale strip triangles are immediately caught.
                outputIndices = [0, 1, 2, 3];
                return true;
            }

            outputIndices = [];
            return false;
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                MultiAtomic = false,
                TriStrips = true,
                BinMesh = true,
                GeoTriangles = true,
                Normals = false,
                TexCoords = false
            },
            StripifierCallback));

        Geometry_000F geo = Assert.Single(clump.geometryList.geometryList);
        BinMeshPLG_050E binPlg = geo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().Single();

        Assert.False(geo.geometryStruct.GeometryTristrip);
        Assert.Equal(BinMeshHeaderFlags.TriangleList, binPlg.binMeshHeaderFlags);
        Assert.Equal(2, binPlg.binMeshList.Length);
        Assert.Equal([0, 1, 2, 0, 2, 3], binPlg.binMeshList[0].vertexIndices);
        Assert.Equal([4, 5, 6], binPlg.binMeshList[1].vertexIndices);

        // Triangles must be rebuilt from every list BinMesh (no stale strip-filtered [2, 1, 3] triangle).
        Assert.Equal(
            [
                new RenderWareFile.Triangle(0, 0, 1, 2),
                new RenderWareFile.Triangle(0, 0, 2, 3),
                new RenderWareFile.Triangle(1, 4, 5, 6)
            ],
            geo.geometryStruct.triangles);
    }

    [Fact]
    public void BuildDFFFromScene_SingleGeometryStripifierFallback_GeoTrianglesFalse_KeepsTrianglesEmpty()
    {
        var scene = new Scene
        {
            RootNode = new Node("root")
        };
        scene.Materials.Add(new Material { Name = "mat0" });
        scene.Materials.Add(new Material { Name = "mat1" });

        var mesh0 = new Mesh("stripFirst", PrimitiveType.Triangle) { MaterialIndex = 0 };
        mesh0.Vertices.AddRange([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)]);
        mesh0.Faces.Add(new Face([0, 1, 2]));
        mesh0.Faces.Add(new Face([0, 2, 3]));

        var mesh1 = new Mesh("fallbackSecond", PrimitiveType.Triangle) { MaterialIndex = 1 };
        mesh1.Vertices.AddRange([new(2f, 0f, 0f), new(3f, 0f, 0f), new(2f, 1f, 0f)]);
        mesh1.Faces.Add(new Face([0, 1, 2]));

        scene.Meshes.Add(mesh0);
        scene.Meshes.Add(mesh1);
        scene.RootNode.MeshIndices.Add(0);
        scene.RootNode.MeshIndices.Add(1);

        int callIndex = 0;
        bool StripifierCallback(ushort[] indices, bool listsOnly, out int[] outputIndices)
        {
            if (callIndex++ == 0)
            {
                outputIndices = [0, 1, 2, 3];
                return true;
            }

            outputIndices = [];
            return false;
        }

        Clump_0010 clump = Assert.IsType<Clump_0010>(Assimp_IO.BuildDFFFromScene(
            scene,
            new ImportModelSettings
            {
                MultiAtomic = false,
                TriStrips = true,
                BinMesh = true,
                GeoTriangles = false,
                Normals = false,
                TexCoords = false
            },
            StripifierCallback));

        Geometry_000F geo = Assert.Single(clump.geometryList.geometryList);
        BinMeshPLG_050E binPlg = geo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().Single();

        Assert.False(geo.geometryStruct.GeometryTristrip);
        Assert.Equal(BinMeshHeaderFlags.TriangleList, binPlg.binMeshHeaderFlags);
        Assert.Equal(2, binPlg.binMeshList.Length);
        Assert.Equal([0, 1, 2, 0, 2, 3], binPlg.binMeshList[0].vertexIndices);
        Assert.Equal([4, 5, 6], binPlg.binMeshList[1].vertexIndices);
        Assert.Empty(geo.geometryStruct.triangles);
        Assert.Equal(0, geo.geometryStruct.numTriangles);
    }

    [Fact]
    public void CreateDFFFromAssimp_FlipUVsOption_PreservesExpectedUVOrientation()
    {
        string tempObjPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ip_flipuv_{Guid.NewGuid():N}.obj");
        try
        {
            System.IO.File.WriteAllText(tempObjPath, """
                v 0 0 0
                v 1 0 0
                v 0 1 0
                vt 0.25 0.2
                vt 0.75 0.2
                vt 0.25 0.8
                f 1/1 2/2 3/3
                """);

            Clump_0010 defaultFlip = Assert.IsType<Clump_0010>(Assimp_IO.CreateDFFFromAssimp(
                tempObjPath,
                new ImportModelSettings { FlipUVs = false, TexCoords = true, Normals = false, BinMesh = false }));

            Clump_0010 skipFlip = Assert.IsType<Clump_0010>(Assimp_IO.CreateDFFFromAssimp(
                tempObjPath,
                new ImportModelSettings { FlipUVs = true, TexCoords = true, Normals = false, BinMesh = false }));

            Vertex2[] defaultUVs = defaultFlip.geometryList.geometryList[0].geometryStruct.textCoords;
            Vertex2[] skipFlipUVs = skipFlip.geometryList.geometryList[0].geometryStruct.textCoords;

            Assert.Equal(3, defaultUVs.Length);
            Assert.Equal(3, skipFlipUVs.Length);
            for (int i = 0; i < 3; i++)
            {
                Assert.InRange(defaultUVs[i].X, skipFlipUVs[i].X - 1e-4f, skipFlipUVs[i].X + 1e-4f);
                Assert.InRange(defaultUVs[i].Y, (1f - skipFlipUVs[i].Y) - 1e-4f, (1f - skipFlipUVs[i].Y) + 1e-4f);
            }
        }
        finally
        {
            if (System.IO.File.Exists(tempObjPath))
                System.IO.File.Delete(tempObjPath);
        }
    }

    [Fact]
    public void BuildExportScene_GameCubeNativeClump_MultipleAttributeChunksInvalidEntriesAndStripWinding_ExportsExpectedScene()
    {
        var nrm0 = SharpDX.Vector3.Normalize(new SharpDX.Vector3(0f, 1f, 0f));
        var nrm1 = SharpDX.Vector3.Normalize(new SharpDX.Vector3(1f, 1f, 0f));

        var nativeData = new NativeDataGC
        {
            token = 1,
            serialNumber = 1,
            flags = 0,
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(
                    [new Vertex3(nrm0.X, nrm0.Y, nrm0.Z)],
                    rwGCNVertexAttribute.rwGCNVA_NRM),
                new VertexAttribute<RenderWareFile.Color>(
                    [new RenderWareFile.Color(255, 0, 0, 255), new RenderWareFile.Color(0, 255, 0, 128)],
                    rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(
                    [new Vertex2(0.1f, 0.2f), new Vertex2(0.3f, 0.4f)],
                    rwGCNVertexAttribute.rwGCNVA_TEX0),
                // Second chunks of the same attribute types to verify concatenation without dropping entries
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 1f, 0f), new Vertex3(1f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(
                    [new Vertex3(nrm1.X, nrm1.Y, nrm1.Z)],
                    rwGCNVertexAttribute.rwGCNVA_NRM),
                new VertexAttribute<RenderWareFile.Color>(
                    [new RenderWareFile.Color(0, 0, 255, 255), new RenderWareFile.Color(64, 128, 192, 255)],
                    rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(
                    [new Vertex2(0.5f, 0.6f), new Vertex2(0.7f, 0.8f)],
                    rwGCNVertexAttribute.rwGCNVA_TEX0)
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
                            numIndices = 7,
                            indices =
                            [
                                [0, 0, 0, 0], // valid v0 (from chunk 0)
                                [1, 0, 1, 1], // valid v1 (from chunk 0)
                                null,         // invalid: null entry -> skipped
                                [99, 0, 0, 0], // invalid: out-of-range position -> skipped
                                [0, 0, 99, 0], // invalid: out-of-range color -> skipped
                                [2, 1, 2, 2], // valid v2 (from chunk 1)
                                [3, 1, 3, 3]  // valid v3 (from chunk 1) -> triggers odd-parity winding flip
                            ]
                        }
                    ]
                },
                new TriangleDeclaration
                {
                    MaterialIndex = 5, // out-of-range material -> skipped
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[0, 0, 0, 0], [1, 0, 1, 1], [2, 1, 2, 2]]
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
            frameList: new FrameList_000E([CreateTranslationFrame(2f, 3f, 4f)], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([CreateMaterial("gc_multi")]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYNATIVE | GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS,
                        numTriangles = 0,
                        numVertices = 4,
                        numMorphTargets = 1,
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

        SharpDX.Matrix worldTransform = SharpDX.Matrix.Scaling(2f, 1f, 1f) * SharpDX.Matrix.RotationZ(MathF.PI / 2f);
        Scene scene = Assimp_IO.BuildExportScene([clump], ".png", worldTransform);

        Mesh mesh = Assert.Single(scene.Meshes);
        Assert.Equal(0, mesh.MaterialIndex);
        Assert.Equal(4, mesh.VertexCount);
        Assert.Equal(4, mesh.Normals.Count);
        Assert.Equal(4, mesh.VertexColorChannels[0].Count);
        Assert.Equal(4, mesh.TextureCoordinateChannels[0].Count);
        Assert.Equal(2, mesh.FaceCount);

        // Even parity face 0: (0, 1, 2); odd parity face 1: (1, 3, 2)
        Assert.Equal([0, 1, 2], mesh.Faces[0].Indices);
        Assert.Equal([1, 3, 2], mesh.Faces[1].Indices);

        SharpDX.Matrix combined = SharpDX.Matrix.Translation(2f, 3f, 4f) * worldTransform;
        AssertVector3Near((SharpDX.Vector3)SharpDX.Vector3.Transform(new SharpDX.Vector3(1f, 1f, 0f), combined), mesh.Vertices[3]);
        AssertVector3Near(Assimp_IO.TransformNormal(nrm1, combined), mesh.Normals[3]);
        AssertVector3Near(new SharpDX.Vector3(0.7f, 0.8f, 0f), mesh.TextureCoordinateChannels[0][3]);
        Assert.InRange(mesh.VertexColorChannels[0][1].W, (128f / 255f) - 1e-4f, (128f / 255f) + 1e-4f);
        Assert.InRange(mesh.VertexColorChannels[0][3].Z, (192f / 255f) - 1e-4f, (192f / 255f) + 1e-4f);
    }

    [Fact]
    public void BuildExportScene_BinMeshStripAndListClumps_FiltersDegeneratesChecksBoundsAndPreservesWinding()
    {
        Vertex3[] verts =
        [
            new Vertex3(0f, 0f, 0f),
            new Vertex3(1f, 0f, 0f),
            new Vertex3(0f, 1f, 0f),
            new Vertex3(1f, 1f, 0f),
            new Vertex3(2f, 0f, 0f)
        ];
        Vertex3[] norms =
        [
            new Vertex3(0f, 0f, 1f),
            new Vertex3(0f, 0f, 1f),
            new Vertex3(0f, 0f, 1f),
            new Vertex3(0f, 0f, 1f),
            new Vertex3(0f, 0f, 1f)
        ];
        Vertex2[] uvs =
        [
            new Vertex2(0f, 0f),
            new Vertex2(1f, 0f),
            new Vertex2(0f, 1f),
            new Vertex2(1f, 1f),
            new Vertex2(0.5f, 0.5f)
        ];

        // Strip: [0, 1, 2, 3, 3, 4, 99]
        // i=2 (even): (0,1,2) -> valid
        // i=3 (odd):  (1,2,3) -> valid, flipped to (2,1,3)
        // i=4 (even): (2,3,3) -> degenerate -> skipped
        // i=5 (odd):  (3,3,4) -> degenerate -> skipped
        // i=6 (even): (3,4,99) -> out-of-range -> skipped
        var stripPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleStrip,
            numMeshes = 2,
            totalIndexCount = 10,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = 7, vertexIndices = [0, 1, 2, 3, 3, 4, 99] },
                new BinMesh { materialIndex = 5, indexCount = 3, vertexIndices = [0, 1, 2] } // invalid material -> skipped
            ]
        };

        var stripClump = new Clump_0010(
            frameList: new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([CreateMaterial("strip_mat")]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS | GeometryFlags.rpGEOMETRYTEXTURED,
                        numTriangles = 0,
                        numVertices = verts.Length,
                        numMorphTargets = 1,
                        triangles = [],
                        textCoords = uvs,
                        morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = verts, normals = norms }]
                    },
                    geometryExtension: new Extension_0003([stripPlg]))
            ]),
            atomicList: [new Atomic_0014 { atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender), atomicExtension = new Extension_0003() }],
            clumpExtension: new Extension_0003());

        Scene stripScene = Assimp_IO.BuildExportScene([stripClump], ".png", SharpDX.Matrix.Identity);
        Mesh stripMesh = Assert.Single(stripScene.Meshes);
        Assert.Equal(4, stripMesh.VertexCount);
        Assert.Equal(2, stripMesh.FaceCount);
        Assert.Equal([0, 1, 2], stripMesh.Faces[0].Indices);
        Assert.Equal([2, 1, 3], stripMesh.Faces[1].Indices);

        // TriangleList: [0, 1, 2,  1, 99, 3,  2, 3, 4,  0] (second tri out-of-range, trailing 0 incomplete)
        var listPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = 10,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = 10, vertexIndices = [0, 1, 2, 1, 99, 3, 2, 3, 4, 0] }
            ]
        };

        var listClump = new Clump_0010(
            frameList: new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([CreateMaterial("list_mat")]),
                    geometryStruct: new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS | GeometryFlags.rpGEOMETRYTEXTURED,
                        numTriangles = 0,
                        numVertices = verts.Length,
                        numMorphTargets = 1,
                        triangles = [],
                        textCoords = uvs,
                        morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = verts, normals = norms }]
                    },
                    geometryExtension: new Extension_0003([listPlg]))
            ]),
            atomicList: [new Atomic_0014 { atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender), atomicExtension = new Extension_0003() }],
            clumpExtension: new Extension_0003());

        Scene listScene = Assimp_IO.BuildExportScene([listClump], ".png", SharpDX.Matrix.Identity);
        Mesh listMesh = Assert.Single(listScene.Meshes);
        Assert.Equal(5, listMesh.VertexCount);
        Assert.Equal(2, listMesh.FaceCount);
        Assert.Equal([0, 1, 2], listMesh.Faces[0].Indices);
        Assert.Equal([2, 3, 4], listMesh.Faces[1].Indices);
    }

    [Fact]
    public void BuildExportScene_WorldBspAtomicSectors_SkipsOutOfRangeIndicesAndMergesSharedMaterials()
    {
        var sector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                numVertices = 4,
                numTriangles = 4,
                vertexArray =
                [
                    new Vertex3(0f, 0f, 0f),
                    new Vertex3(2f, 0f, 0f),
                    new Vertex3(0f, 2f, 0f),
                    new Vertex3(2f, 2f, 0f)
                ],
                uvArray =
                [
                    new Vertex2(0f, 0f),
                    new Vertex2(1f, 0f),
                    new Vertex2(0f, 1f),
                    new Vertex2(1f, 1f)
                ],
                colorArray =
                [
                    new RenderWareFile.Color(255, 0, 0, 255),
                    new RenderWareFile.Color(0, 255, 0, 255),
                    new RenderWareFile.Color(0, 0, 255, 255),
                    new RenderWareFile.Color(255, 255, 255, 255)
                ],
                triangleArray =
                [
                    new RenderWareFile.Triangle(0, 0, 1, 2),
                    new RenderWareFile.Triangle(99, 0, 1, 2), // out-of-range material -> skipped
                    new RenderWareFile.Triangle(0, 1, 99, 3), // out-of-range vertex -> skipped
                    new RenderWareFile.Triangle(0, 1, 3, 2)
                ]
            },
            atomicSectorExtension = new Extension_0003()
        };

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008([CreateMaterial("bsp_m0"), CreateMaterial("bsp_unused")]),
            firstWorldChunk = sector,
            worldExtension = new Extension_0003()
        };

        Scene scene = Assimp_IO.BuildExportScene([world], ".png", SharpDX.Matrix.Translation(1f, 2f, 3f));
        Mesh mesh = Assert.Single(scene.Meshes);
        Assert.Equal(0, mesh.MaterialIndex);
        Assert.Equal(4, mesh.VertexCount);
        Assert.Equal(2, mesh.FaceCount);
        Assert.Equal([0, 1, 2], mesh.Faces[0].Indices);
        Assert.Equal([1, 3, 2], mesh.Faces[1].Indices);
        AssertVector3Near(new SharpDX.Vector3(3f, 4f, 3f), mesh.Vertices[3]);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void BuildExportScene_SyntheticWorkloads_StaysWithinAllocationBudget()
    {
        SharpDX.Matrix transform = SharpDX.Matrix.Scaling(2f, 1f, 1.5f) * SharpDX.Matrix.RotationY(0.5f) * SharpDX.Matrix.Translation(10f, -5f, 3f);

        RWSection[] gcWorkload = CreateSyntheticGameCubeWorkload();
        RWSection[] binMeshWorkload = CreateSyntheticBinMeshWorkload();
        RWSection[] worldBspWorkload = CreateSyntheticWorldBspWorkload();

        // Warmup to exclude one-time JIT and static initialization allocations
        _ = Assimp_IO.BuildExportScene(gcWorkload, ".png", transform);
        _ = Assimp_IO.BuildExportScene(binMeshWorkload, ".png", transform);
        _ = Assimp_IO.BuildExportScene(worldBspWorkload, ".png", transform);

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        Scene gcScene = Assimp_IO.BuildExportScene(gcWorkload, ".png", transform);
        long gcAllocated = GC.GetAllocatedBytesForCurrentThread() - gcBefore;

        long binBefore = GC.GetAllocatedBytesForCurrentThread();
        Scene binScene = Assimp_IO.BuildExportScene(binMeshWorkload, ".png", transform);
        long binAllocated = GC.GetAllocatedBytesForCurrentThread() - binBefore;

        long bspBefore = GC.GetAllocatedBytesForCurrentThread();
        Scene bspScene = Assimp_IO.BuildExportScene(worldBspWorkload, ".png", transform);
        long bspAllocated = GC.GetAllocatedBytesForCurrentThread() - bspBefore;

        Assert.Equal(8, gcScene.MeshCount);
        Assert.Equal(19840, gcScene.Meshes.Sum(m => m.FaceCount));
        Assert.True(gcAllocated < 5_000_000L, $"GameCube export allocated {gcAllocated:N0} B (expected < 5,000,000 B; baseline ~7.27 MB).");

        Assert.Equal(8, binScene.MeshCount);
        Assert.Equal(23600, binScene.Meshes.Sum(m => m.FaceCount));
        Assert.True(binAllocated < 6_000_000L, $"BinMesh export allocated {binAllocated:N0} B (expected < 6,000,000 B; baseline ~7.12 MB).");

        Assert.Equal(12, bspScene.MeshCount);
        Assert.Equal(30000, bspScene.Meshes.Sum(m => m.FaceCount));
        Assert.True(bspAllocated < 7_000_000L, $"World BSP export allocated {bspAllocated:N0} B (expected < 7,000,000 B; baseline ~7.78 MB).");
    }

    private static RWSection[] CreateSyntheticGameCubeWorkload(int vertexCount = 5000, int materialCount = 8, int stripCount = 80, int stripLen = 250)
    {
        var positions = new Vertex3[vertexCount];
        var normals = new Vertex3[vertexCount];
        var colors = new RenderWareFile.Color[vertexCount];
        var uvs = new Vertex2[vertexCount];

        for (int i = 0; i < vertexCount; i++)
        {
            positions[i] = new Vertex3((i % 100) * 0.5f, (i / 100) * 0.5f, (i % 17) * 0.25f);
            normals[i] = new Vertex3(0.3f + (i % 5) * 0.1f, 0.7f, 0.2f);
            colors[i] = new RenderWareFile.Color((byte)(i & 255), (byte)((i * 3) & 255), (byte)((i * 7) & 255), 255);
            uvs[i] = new Vertex2((i % 64) / 64f, (i / 64 % 64) / 64f);
        }

        var displayList = new TriangleDeclaration[materialCount];
        int stripsPerMat = stripCount / materialCount;
        for (int m = 0; m < materialCount; m++)
        {
            var strips = new List<TriangleStrip>(stripsPerMat);
            for (int s = 0; s < stripsPerMat; s++)
            {
                var indices = new List<ushort[]>(stripLen);
                int baseIdx = ((m * stripsPerMat + s) * 61) % vertexCount;
                for (int k = 0; k < stripLen; k++)
                {
                    ushort idx = (ushort)((baseIdx + k) % vertexCount);
                    indices.Add([idx, idx, idx, idx]);
                }
                strips.Add(new TriangleStrip
                {
                    primitive = GXPrimitive.GX_TRIANGLESTRIP,
                    numIndices = (short)stripLen,
                    indices = indices
                });
            }
            displayList[m] = new TriangleDeclaration { MaterialIndex = m, strips = strips };
        }

        var nativeData = new NativeDataGC
        {
            token = 1,
            serialNumber = 1,
            flags = 0,
            attr =
            [
                new VertexAttribute<Vertex3>(positions, rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(normals, rwGCNVertexAttribute.rwGCNVA_NRM),
                new VertexAttribute<RenderWareFile.Color>(colors, rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(uvs, rwGCNVertexAttribute.rwGCNVA_TEX0)
            ],
            displayList = displayList
        };

        var nativeDataStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        nativeDataStruct.nativeDataType = NativeDataType.GameCube;
        nativeDataStruct.nativeData = nativeData;
        var nativeDataPlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        nativeDataPlg.nativeDataStruct = nativeDataStruct;

        var mats = Enumerable.Range(0, materialCount).Select(i => CreateMaterial($"gc_mat_{i}")).ToArray();
        var clump = new Clump_0010(
            new FrameList_000E([CreateTranslationFrame(1f, 2f, 3f)], [new Extension_0003()]),
            new GeometryList_001A([
                new Geometry_000F(
                    new MaterialList_0008(mats),
                    new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYNATIVE | GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS,
                        numTriangles = 0,
                        numVertices = vertexCount,
                        numMorphTargets = 1,
                        triangles = [],
                        morphTargets = [new MorphTarget { hasVertices = 0, hasNormals = 0 }]
                    },
                    new Extension_0003([nativeDataPlg]))
            ]),
            [new Atomic_0014 { atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender), atomicExtension = new Extension_0003() }],
            new Extension_0003());
        return [clump];
    }

    private static RWSection[] CreateSyntheticBinMeshWorkload(int vertexCount = 12000, int materialCount = 8)
    {
        var vertices = new Vertex3[vertexCount];
        var normals = new Vertex3[vertexCount];
        var uvs = new Vertex2[vertexCount];
        var colors = new RenderWareFile.Color[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            vertices[i] = new Vertex3((i % 120) * 0.5f, (i / 120) * 0.5f, (i % 13) * 0.2f);
            normals[i] = new Vertex3(0f, 1f, 0.25f);
            uvs[i] = new Vertex2((i % 64) / 64f, (i / 64 % 64) / 64f);
            colors[i] = new RenderWareFile.Color((byte)(i & 255), 128, 200, 255);
        }

        int vertsPerMat = vertexCount / materialCount;
        var binMeshes = new BinMesh[materialCount];
        int totalIdx = 0;
        for (int m = 0; m < materialCount; m++)
        {
            int start = m * vertsPerMat;
            var list = new List<int>(vertsPerMat * 2);
            for (int pass = 0; pass < 2; pass++)
            {
                for (int k = 0; k < vertsPerMat; k++)
                {
                    list.Add(start + k);
                    if (k > 0 && k % 60 == 0)
                        list.Add(start + k);
                }
            }
            binMeshes[m] = new BinMesh { materialIndex = m, indexCount = list.Count, vertexIndices = list.ToArray() };
            totalIdx += list.Count;
        }

        var binPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleStrip,
            numMeshes = materialCount,
            totalIndexCount = totalIdx,
            binMeshList = binMeshes
        };

        var mats = Enumerable.Range(0, materialCount).Select(i => CreateMaterial($"bin_mat_{i}")).ToArray();
        var clump = new Clump_0010(
            new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            new GeometryList_001A([
                new Geometry_000F(
                    new MaterialList_0008(mats),
                    new GeometryStruct_0001
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS | GeometryFlags.rpGEOMETRYTEXTURED | GeometryFlags.rpGEOMETRYPRELIT,
                        numTriangles = 0,
                        numVertices = vertexCount,
                        numMorphTargets = 1,
                        triangles = [],
                        textCoords = uvs,
                        vertexColors = colors,
                        morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }]
                    },
                    new Extension_0003([binPlg]))
            ]),
            [new Atomic_0014 { atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender), atomicExtension = new Extension_0003() }],
            new Extension_0003());
        return [clump];
    }

    private static RWSection[] CreateSyntheticWorldBspWorkload(int vertexCount = 15000, int materialCount = 12)
    {
        var vertices = new Vertex3[vertexCount];
        var uvs = new Vertex2[vertexCount];
        var colors = new RenderWareFile.Color[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            vertices[i] = new Vertex3((i % 150) * 1.0f, (i / 150) * 1.0f, (i % 11) * 0.3f);
            uvs[i] = new Vertex2((i % 32) / 32f, (i / 32 % 32) / 32f);
            colors[i] = new RenderWareFile.Color(255, (byte)(i & 255), 128, 255);
        }

        int vertsPerMat = vertexCount / materialCount;
        int trisPerMat = vertsPerMat * 2;
        var triangles = new RenderWareFile.Triangle[materialCount * trisPerMat];
        int triIdx = 0;
        for (int m = 0; m < materialCount; m++)
        {
            int start = m * vertsPerMat;
            for (int t = 0; t < trisPerMat; t++)
            {
                ushort v1 = (ushort)(start + (t % (vertsPerMat - 2)));
                ushort v2 = (ushort)(start + ((t + 1) % (vertsPerMat - 2)));
                ushort v3 = (ushort)(start + ((t + 2) % (vertsPerMat - 2)));
                triangles[triIdx++] = new RenderWareFile.Triangle((ushort)m, v1, v2, v3);
            }
        }

        var sector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                numVertices = vertexCount,
                numTriangles = triangles.Length,
                vertexArray = vertices,
                uvArray = uvs,
                colorArray = colors,
                triangleArray = triangles
            },
            atomicSectorExtension = new Extension_0003()
        };

        var mats = Enumerable.Range(0, materialCount).Select(i => CreateMaterial($"bsp_mat_{i}")).ToArray();
        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008(mats),
            firstWorldChunk = sector,
            worldExtension = new Extension_0003()
        };
        return [world];
    }

    private sealed class ReadOnlyVertexList(Vertex3[] items) : IReadOnlyList<Vertex3>
    {
        public Vertex3 this[int index] => items[index];
        public int Count => items.Length;
        public IEnumerator<Vertex3> GetEnumerator() => ((IEnumerable<Vertex3>)items).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    [Fact]
    public void ComputeBoundingBoxAndSphere_EmptySingleAndMultiVertex_MatchSharpDxFromPoints()
    {
        Vertex3[] emptyArray = [];
        List<Vertex3> emptyList = [];
        IReadOnlyList<Vertex3> emptyReadOnly = new ReadOnlyVertexList(emptyArray);

        Assert.Equal(default(SharpDX.BoundingBox), AssimpMathAndMaterialHelpers.ComputeBoundingBox((Vertex3[])null));
        Assert.Equal(default(SharpDX.BoundingBox), AssimpMathAndMaterialHelpers.ComputeBoundingBox((IReadOnlyList<Vertex3>)null));
        Assert.Equal(default(SharpDX.BoundingBox), AssimpMathAndMaterialHelpers.ComputeBoundingBox(emptyArray));
        Assert.Equal(default(SharpDX.BoundingBox), AssimpMathAndMaterialHelpers.ComputeBoundingBox(emptyList));
        Assert.Equal(default(SharpDX.BoundingBox), AssimpMathAndMaterialHelpers.ComputeBoundingBox(emptyReadOnly));

        Assert.Equal(default(SharpDX.BoundingSphere), AssimpMathAndMaterialHelpers.ComputeBoundingSphere((Vertex3[])null));
        Assert.Equal(default(SharpDX.BoundingSphere), AssimpMathAndMaterialHelpers.ComputeBoundingSphere((IReadOnlyList<Vertex3>)null));
        Assert.Equal(default(SharpDX.BoundingSphere), AssimpMathAndMaterialHelpers.ComputeBoundingSphere(emptyArray));
        Assert.Equal(default(SharpDX.BoundingSphere), AssimpMathAndMaterialHelpers.ComputeBoundingSphere(emptyList));
        Assert.Equal(default(SharpDX.BoundingSphere), AssimpMathAndMaterialHelpers.ComputeBoundingSphere(emptyReadOnly));

        Vertex3[] singleArray = [new Vertex3(1.5f, -2.25f, 3.75f)];
        SharpDX.Vector3[] singleVectors = [new SharpDX.Vector3(1.5f, -2.25f, 3.75f)];
        SharpDX.BoundingBox expectedSingleBox = SharpDX.BoundingBox.FromPoints(singleVectors);
        SharpDX.BoundingSphere expectedSingleSphere = SharpDX.BoundingSphere.FromPoints(singleVectors);

        Assert.Equal(expectedSingleBox, AssimpMathAndMaterialHelpers.ComputeBoundingBox(singleArray));
        Assert.Equal(expectedSingleBox, AssimpMathAndMaterialHelpers.ComputeBoundingBox(new List<Vertex3>(singleArray)));
        Assert.Equal(expectedSingleBox, AssimpMathAndMaterialHelpers.ComputeBoundingBox(new ReadOnlyVertexList(singleArray)));

        Assert.Equal(expectedSingleSphere, AssimpMathAndMaterialHelpers.ComputeBoundingSphere(singleArray));
        Assert.Equal(expectedSingleSphere, AssimpMathAndMaterialHelpers.ComputeBoundingSphere(new List<Vertex3>(singleArray)));
        Assert.Equal(expectedSingleSphere, AssimpMathAndMaterialHelpers.ComputeBoundingSphere(new ReadOnlyVertexList(singleArray)));

        var multiArray = new Vertex3[128];
        var multiVectors = new SharpDX.Vector3[128];
        for (int i = 0; i < multiArray.Length; i++)
        {
            float x = ((i * 37) % 101 - 50) * 0.375f;
            float y = ((i * 53) % 89 - 44) * 0.625f;
            float z = ((i * 71) % 97 - 48) * 0.25f;
            multiArray[i] = new Vertex3(x, y, z);
            multiVectors[i] = new SharpDX.Vector3(x, y, z);
        }

        SharpDX.BoundingBox expectedMultiBox = SharpDX.BoundingBox.FromPoints(multiVectors);
        SharpDX.BoundingSphere expectedMultiSphere = SharpDX.BoundingSphere.FromPoints(multiVectors);

        Assert.Equal(expectedMultiBox, AssimpMathAndMaterialHelpers.ComputeBoundingBox(multiArray));
        Assert.Equal(expectedMultiBox, AssimpMathAndMaterialHelpers.ComputeBoundingBox(new List<Vertex3>(multiArray)));
        Assert.Equal(expectedMultiBox, AssimpMathAndMaterialHelpers.ComputeBoundingBox(new ReadOnlyVertexList(multiArray)));

        Assert.Equal(expectedMultiSphere, AssimpMathAndMaterialHelpers.ComputeBoundingSphere(multiArray));
        Assert.Equal(expectedMultiSphere, AssimpMathAndMaterialHelpers.ComputeBoundingSphere(new List<Vertex3>(multiArray)));
        Assert.Equal(expectedMultiSphere, AssimpMathAndMaterialHelpers.ComputeBoundingSphere(new ReadOnlyVertexList(multiArray)));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ComputeBoundingBoxAndSphere_AfterWarmup_AllocateZeroBytes()
    {
        var array = new Vertex3[10_000];
        for (int i = 0; i < array.Length; i++)
            array[i] = new Vertex3((i % 100) * 0.5f, (i / 100) * 0.5f, (i % 19) * 0.25f);

        var list = new List<Vertex3>(array);
        IReadOnlyList<Vertex3> readOnlyList = new ReadOnlyVertexList(array);

        // Warmup JIT and type initializers
        _ = AssimpMathAndMaterialHelpers.ComputeBoundingBox(array);
        _ = AssimpMathAndMaterialHelpers.ComputeBoundingBox(list);
        _ = AssimpMathAndMaterialHelpers.ComputeBoundingBox(readOnlyList);
        _ = AssimpMathAndMaterialHelpers.ComputeBoundingSphere(array);
        _ = AssimpMathAndMaterialHelpers.ComputeBoundingSphere(list);
        _ = AssimpMathAndMaterialHelpers.ComputeBoundingSphere(readOnlyList);

        long MeasureAlloc(Action action)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        SharpDX.BoundingBox boxSink = default;
        SharpDX.BoundingSphere sphereSink = default;

        Assert.Equal(0L, MeasureAlloc(() => boxSink = AssimpMathAndMaterialHelpers.ComputeBoundingBox(array)));
        Assert.Equal(0L, MeasureAlloc(() => boxSink = AssimpMathAndMaterialHelpers.ComputeBoundingBox(list)));
        Assert.Equal(0L, MeasureAlloc(() => boxSink = AssimpMathAndMaterialHelpers.ComputeBoundingBox(readOnlyList)));
        Assert.Equal(0L, MeasureAlloc(() => sphereSink = AssimpMathAndMaterialHelpers.ComputeBoundingSphere(array)));
        Assert.Equal(0L, MeasureAlloc(() => sphereSink = AssimpMathAndMaterialHelpers.ComputeBoundingSphere(list)));
        Assert.Equal(0L, MeasureAlloc(() => sphereSink = AssimpMathAndMaterialHelpers.ComputeBoundingSphere(readOnlyList)));

        Assert.True(boxSink.Maximum.X > boxSink.Minimum.X);
        Assert.True(sphereSink.Radius > 0f);
    }

    [Fact]
    public void WorldToScene_InterleavedMaterialsAndPartialChannels_PreservesGeometryAndPreSizesExactly()
    {
        // Vertices 0..5; material 0 and material 2 are interleaved and share vertices 1 and 2.
        // UVs only cover indices 0..3 (so vertices 4 and 5 trigger padding on mat 2).
        var sector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                numVertices = 6,
                numTriangles = 4,
                vertexArray =
                [
                    new Vertex3(0f, 0f, 0f),
                    new Vertex3(1f, 0f, 0f),
                    new Vertex3(0f, 1f, 0f),
                    new Vertex3(2f, 0f, 0f),
                    new Vertex3(2f, 1f, 0f),
                    new Vertex3(3f, 0f, 0f)
                ],
                uvArray =
                [
                    new Vertex2(0.1f, 0.2f),
                    new Vertex2(0.3f, 0.4f),
                    new Vertex2(0.5f, 0.6f),
                    new Vertex2(0.7f, 0.8f)
                ],
                colorArray =
                [
                    new RenderWareFile.Color(10, 20, 30, 255),
                    new RenderWareFile.Color(40, 50, 60, 255),
                    new RenderWareFile.Color(70, 80, 90, 255),
                    new RenderWareFile.Color(100, 110, 120, 255),
                    new RenderWareFile.Color(130, 140, 150, 255),
                    new RenderWareFile.Color(160, 170, 180, 255)
                ],
                triangleArray =
                [
                    new RenderWareFile.Triangle(0, 0, 1, 2), // mat 0: verts 0, 1, 2
                    new RenderWareFile.Triangle(2, 4, 1, 2), // mat 2: verts 4 (no UV), 1 (UV -> pads vert 4), 2
                    new RenderWareFile.Triangle(0, 1, 3, 2), // mat 0 revisited (interleaved): adds vert 3 -> total 4 unique
                    new RenderWareFile.Triangle(2, 2, 5, 4)  // mat 2 revisited (interleaved): adds vert 5 (no UV -> pads) -> total 4 unique
                ]
            },
            atomicSectorExtension = new Extension_0003()
        };

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = new MaterialList_0008([
                CreateMaterial("w_mat0"),
                CreateMaterial("w_unused"),
                CreateMaterial("w_mat2")
            ]),
            firstWorldChunk = sector,
            worldExtension = new Extension_0003()
        };

        Scene scene = Assimp_IO.BuildExportScene([world], ".png", SharpDX.Matrix.Identity);

        Assert.Equal(2, scene.MeshCount);

        Mesh m0 = scene.Meshes[0];
        Assert.Equal(0, m0.MaterialIndex);
        Assert.Equal(4, m0.VertexCount);
        Assert.Equal(2, m0.FaceCount);
        Assert.Equal(m0.VertexCount, m0.Vertices.Capacity);
        Assert.Equal(m0.FaceCount, m0.Faces.Capacity);
        Assert.Equal(m0.VertexCount, m0.TextureCoordinateChannels[0].Capacity);
        Assert.Equal(m0.VertexCount, m0.VertexColorChannels[0].Capacity);
        Assert.Equal([0, 1, 2], m0.Faces[0].Indices);
        Assert.Equal([1, 3, 2], m0.Faces[1].Indices);

        Mesh m2 = scene.Meshes[1];
        Assert.Equal(2, m2.MaterialIndex);
        Assert.Equal(4, m2.VertexCount);
        Assert.Equal(2, m2.FaceCount);
        Assert.Equal(m2.VertexCount, m2.Vertices.Capacity);
        Assert.Equal(m2.FaceCount, m2.Faces.Capacity);
        Assert.Equal(m2.VertexCount, m2.TextureCoordinateChannels[0].Count);
        Assert.Equal(m2.VertexCount, m2.TextureCoordinateChannels[0].Capacity);
        Assert.Equal(m2.VertexCount, m2.VertexColorChannels[0].Capacity);
        Assert.Equal([0, 1, 2], m2.Faces[0].Indices);
        Assert.Equal([2, 3, 0], m2.Faces[1].Indices);
        // Vertex 0 of m2 came from sector vertex 4 (out of uvArray bounds -> padded to 0,0,0)
        AssertVector3Near(new SharpDX.Vector3(0f, 0f, 0f), m2.TextureCoordinateChannels[0][0]);
        // Vertex 1 of m2 came from sector vertex 1 (in uvArray bounds)
        AssertVector3Near(new SharpDX.Vector3(0.3f, 0.4f, 0f), m2.TextureCoordinateChannels[0][1]);
        // Vertex 3 of m2 came from sector vertex 5 (out of uvArray bounds -> padded to 0,0,0)
        AssertVector3Near(new SharpDX.Vector3(0f, 0f, 0f), m2.TextureCoordinateChannels[0][3]);
    }

    [Fact]
    public void ClumpToScene_GeoTrianglesAndBinMeshListAndStrip_PreSizeChannelsExactlyAndMatchGeometry()
    {
        Vertex3[] vertices =
        [
            new Vertex3(0f, 0f, 0f),
            new Vertex3(1f, 0f, 0f),
            new Vertex3(0f, 1f, 0f),
            new Vertex3(1f, 1f, 0f),
            new Vertex3(2f, 0f, 0f),
            new Vertex3(2f, 1f, 0f)
        ];
        Vertex3[] normals =
        [
            new Vertex3(0f, 0f, 1f),
            new Vertex3(0f, 0f, 1f),
            new Vertex3(0f, 0f, 1f),
            new Vertex3(0f, 0f, 1f),
            new Vertex3(0f, 1f, 0f),
            new Vertex3(0f, 1f, 0f)
        ];
        Vertex2[] uv0 =
        [
            new Vertex2(0f, 0f), new Vertex2(1f, 0f), new Vertex2(0f, 1f),
            new Vertex2(1f, 1f), new Vertex2(0.5f, 0f), new Vertex2(0.5f, 1f)
        ];
        Vertex2[] uv1 =
        [
            new Vertex2(0.2f, 0.1f), new Vertex2(0.4f, 0.1f), new Vertex2(0.2f, 0.3f),
            new Vertex2(0.4f, 0.3f), new Vertex2(0.6f, 0.1f), new Vertex2(0.6f, 0.3f)
        ];
        RenderWareFile.Color[] colors =
        [
            new RenderWareFile.Color(255, 0, 0, 255),
            new RenderWareFile.Color(0, 255, 0, 255),
            new RenderWareFile.Color(0, 0, 255, 255),
            new RenderWareFile.Color(255, 255, 0, 255),
            new RenderWareFile.Color(0, 255, 255, 255),
            new RenderWareFile.Color(255, 0, 255, 255)
        ];

        Material_0007[] MakeMaterials() => [CreateMaterial("c_mat0"), CreateMaterial("c_mat1")];

        GeometryFlags allFlags = GeometryFlags.rpGEOMETRYPOSITIONS
            | GeometryFlags.rpGEOMETRYNORMALS
            | GeometryFlags.rpGEOMETRYTEXTURED
            | GeometryFlags.rpGEOMETRYTEXTURED2
            | GeometryFlags.rpGEOMETRYPRELIT;

        // 1. geo.triangles path (interleaved materials: mat 0 -> mat 1 -> mat 0)
        // mat 0: (0,1,2) and (2,1,3) -> 4 unique vertices
        // mat 1: (1,4,3) and (3,4,5) -> 4 unique vertices
        Clump_0010 geoClump = new Clump_0010(
            new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            new GeometryList_001A([
                new Geometry_000F(
                    new MaterialList_0008(MakeMaterials()),
                    new GeometryStruct_0001
                    {
                        geometryFlags = allFlags,
                        numTriangles = 4,
                        numVertices = vertices.Length,
                        numMorphTargets = 1,
                        triangles =
                        [
                            new RenderWareFile.Triangle(0, 0, 1, 2),
                            new RenderWareFile.Triangle(1, 1, 4, 3),
                            new RenderWareFile.Triangle(0, 2, 1, 3),
                            new RenderWareFile.Triangle(1, 3, 4, 5)
                        ],
                        textCoords = uv0,
                        textCoords2 = uv1,
                        vertexColors = colors,
                        morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }]
                    },
                    new Extension_0003())
            ]),
            [new Atomic_0014 { atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender), atomicExtension = new Extension_0003() }],
            new Extension_0003());

        // 2. BinMeshPLG_050E TriangleList path (interleaved bins)
        var binListPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 3,
            totalIndexCount = 12,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = 3, vertexIndices = [0, 1, 2] },
                new BinMesh { materialIndex = 1, indexCount = 6, vertexIndices = [1, 4, 3, 3, 4, 5] },
                new BinMesh { materialIndex = 0, indexCount = 3, vertexIndices = [2, 1, 3] }
            ]
        };
        Clump_0010 binListClump = new Clump_0010(
            new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            new GeometryList_001A([
                new Geometry_000F(
                    new MaterialList_0008(MakeMaterials()),
                    new GeometryStruct_0001
                    {
                        geometryFlags = allFlags,
                        numTriangles = 0,
                        numVertices = vertices.Length,
                        numMorphTargets = 1,
                        triangles = [],
                        textCoords = uv0,
                        textCoords2 = uv1,
                        vertexColors = colors,
                        morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }]
                    },
                    new Extension_0003([binListPlg]))
            ]),
            [new Atomic_0014 { atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender), atomicExtension = new Extension_0003() }],
            new Extension_0003());

        // 3. BinMeshPLG_050E TriangleStrip path (includes degenerate stitch + alternating winding)
        // Strip [0, 1, 2, 3]: i=2 (even) -> (0,1,2); i=3 (odd) -> (2,1,3)
        // Strip [1, 4, 3, 3, 5]: i=2 -> (1,4,3); i=3 -> (4,3,3) deg; i=4 -> (3,3,5) deg; let's use [1, 4, 3, 5] -> i=2 (1,4,3), i=3 (3,4,5)
        var binStripPlg = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleStrip,
            numMeshes = 2,
            totalIndexCount = 9,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = 5, vertexIndices = [0, 1, 2, 3, 3] }, // trailing degenerate
                new BinMesh { materialIndex = 1, indexCount = 4, vertexIndices = [1, 4, 3, 5] }
            ]
        };
        Clump_0010 binStripClump = new Clump_0010(
            new FrameList_000E([CreateTranslationFrame(0f, 0f, 0f)], [new Extension_0003()]),
            new GeometryList_001A([
                new Geometry_000F(
                    new MaterialList_0008(MakeMaterials()),
                    new GeometryStruct_0001
                    {
                        geometryFlags = allFlags,
                        numTriangles = 0,
                        numVertices = vertices.Length,
                        numMorphTargets = 1,
                        triangles = [],
                        textCoords = uv0,
                        textCoords2 = uv1,
                        vertexColors = colors,
                        morphTargets = [new MorphTarget { hasVertices = 1, hasNormals = 1, vertices = vertices, normals = normals }]
                    },
                    new Extension_0003([binStripPlg]))
            ]),
            [new Atomic_0014 { atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTestAndRender), atomicExtension = new Extension_0003() }],
            new Extension_0003());

        Scene geoScene = Assimp_IO.BuildExportScene([geoClump], ".png", SharpDX.Matrix.Identity);
        Scene binListScene = Assimp_IO.BuildExportScene([binListClump], ".png", SharpDX.Matrix.Identity);
        Scene binStripScene = Assimp_IO.BuildExportScene([binStripClump], ".png", SharpDX.Matrix.Identity);

        foreach (Scene s in new[] { geoScene, binListScene, binStripScene })
        {
            Assert.Equal(2, s.MeshCount);
            foreach (Mesh mesh in s.Meshes)
            {
                Assert.Equal(4, mesh.VertexCount);
                Assert.Equal(2, mesh.FaceCount);
                Assert.Equal(mesh.FaceCount, mesh.Faces.Capacity);
                Assert.Equal(mesh.VertexCount, mesh.Vertices.Capacity);
                Assert.Equal(mesh.VertexCount, mesh.Normals.Capacity);
                Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[0].Capacity);
                Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[1].Capacity);
                Assert.Equal(mesh.VertexCount, mesh.VertexColorChannels[0].Capacity);
            }
        }

        // Exact geometry equivalence across all three paths
        for (int m = 0; m < 2; m++)
        {
            Mesh expected = geoScene.Meshes[m];
            foreach (Mesh actual in new[] { binListScene.Meshes[m], binStripScene.Meshes[m] })
            {
                Assert.Equal(expected.MaterialIndex, actual.MaterialIndex);
                Assert.Equal(expected.Vertices, actual.Vertices);
                Assert.Equal(expected.Normals, actual.Normals);
                Assert.Equal(expected.TextureCoordinateChannels[0], actual.TextureCoordinateChannels[0]);
                Assert.Equal(expected.TextureCoordinateChannels[1], actual.TextureCoordinateChannels[1]);
                Assert.Equal(expected.VertexColorChannels[0], actual.VertexColorChannels[0]);
                Assert.Equal(expected.Faces.Count, actual.Faces.Count);
                for (int f = 0; f < expected.Faces.Count; f++)
                    Assert.Equal(expected.Faces[f].Indices, actual.Faces[f].Indices);
            }
        }
    }

    [Fact]
    public void SceneBuilders_LargeMultiMaterialWorkload_PreSizeAllActiveChannels()
    {
        RWSection[] worldWorkload = CreateSyntheticWorldBspWorkload(vertexCount: 15_000, materialCount: 12);
        RWSection[] binWorkload = CreateSyntheticBinMeshWorkload(vertexCount: 12_000, materialCount: 8);

        Scene worldScene = Assimp_IO.BuildExportScene(worldWorkload, ".png", SharpDX.Matrix.Identity);
        Assert.Equal(12, worldScene.MeshCount);
        foreach (Mesh mesh in worldScene.Meshes)
        {
            Assert.Equal(mesh.FaceCount, mesh.Faces.Capacity);
            Assert.Equal(mesh.VertexCount, mesh.Vertices.Capacity);
            Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[0].Capacity);
            Assert.Equal(mesh.VertexCount, mesh.VertexColorChannels[0].Capacity);
        }

        Scene binScene = Assimp_IO.BuildExportScene(binWorkload, ".png", SharpDX.Matrix.Identity);
        Assert.Equal(8, binScene.MeshCount);
        foreach (Mesh mesh in binScene.Meshes)
        {
            Assert.Equal(mesh.FaceCount, mesh.Faces.Capacity);
            Assert.Equal(mesh.VertexCount, mesh.Vertices.Capacity);
            Assert.Equal(mesh.VertexCount, mesh.Normals.Capacity);
            Assert.Equal(mesh.VertexCount, mesh.TextureCoordinateChannels[0].Capacity);
            Assert.Equal(mesh.VertexCount, mesh.VertexColorChannels[0].Capacity);
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void SceneBuilders_LargeMultiMaterialWorkload_PreSizeAllActiveChannelsWithoutResizeChurn()
    {
        RWSection[] worldWorkload = CreateSyntheticWorldBspWorkload(vertexCount: 15_000, materialCount: 12);
        RWSection[] binWorkload = CreateSyntheticBinMeshWorkload(vertexCount: 12_000, materialCount: 8);

        // Warmup ArrayPool and JIT
        _ = Assimp_IO.BuildExportScene(worldWorkload, ".png", SharpDX.Matrix.Identity);
        _ = Assimp_IO.BuildExportScene(binWorkload, ".png", SharpDX.Matrix.Identity);

        long beforeWorld = GC.GetAllocatedBytesForCurrentThread();
        Scene worldScene = Assimp_IO.BuildExportScene(worldWorkload, ".png", SharpDX.Matrix.Identity);
        long worldAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeWorld;
        Assert.Equal(12, worldScene.MeshCount);

        long beforeBin = GC.GetAllocatedBytesForCurrentThread();
        Scene binScene = Assimp_IO.BuildExportScene(binWorkload, ".png", SharpDX.Matrix.Identity);
        long binAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeBin;
        Assert.Equal(8, binScene.MeshCount);

        // Deterministic allocation ceilings (well below unsized resize-churn baselines)
        Assert.InRange(worldAlloc, 1L, 6_000_000L);
        Assert.InRange(binAlloc, 1L, 5_500_000L);
    }
}
