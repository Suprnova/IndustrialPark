using Assimp;
using Assimp.Configs;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using IndustrialPark.Models.CollisionTree;

namespace IndustrialPark.Models;

internal static class AssimpCollisionDffImporter
{
    internal static RWSection CreateCollDFFFromAssimp(string fileName)
    {
        PostProcessSteps pps =
            PostProcessSteps.Debone | PostProcessSteps.FindInstances | PostProcessSteps.FindInvalidData |
            PostProcessSteps.JoinIdenticalVertices | PostProcessSteps.OptimizeMeshes |
            PostProcessSteps.PreTransformVertices | PostProcessSteps.RemoveComponent | PostProcessSteps.Triangulate;

        using AssimpContext importer = new AssimpContext();
        importer.SetConfig(new RemoveComponentConfig(ExcludeComponent.Normals | ExcludeComponent.Colors | ExcludeComponent.TexCoords));
        importer.SetConfig(new ColladaUseColladaNamesConfig(true));
        importer.SetConfig(new RootTransformationConfig(Matrix4x4.Identity));
        Scene scene = importer.ImportFile(fileName, pps);

        return BuildCollDFFFromScene(scene);
    }

    internal static RWSection BuildCollDFFFromScene(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);

        if (scene.Meshes.Sum(m => m.VertexCount) > Assimp_IO.TRI_AND_VERTEX_LIMIT || scene.Meshes.Sum(m => m.FaceCount) > Assimp_IO.TRI_AND_VERTEX_LIMIT)
            throw new ArgumentException("Model has too many vertices or triangles. Please import a simpler model.");

        List<Vertex3> vertices = new();
        List<RenderWareFile.Triangle> faces = new();
        foreach (var m in scene.Meshes)
        {
            int vertexCount = vertices.Count;
            int meshVertexCount = m.VertexCount;
            foreach (var v in m.Vertices)
                vertices.Add(new Vertex3(v.X, v.Y, v.Z));

            foreach (var f in m.Faces)
            {
                if (AssimpDffGeometryBuilder.TryResolveTriangleIndices(f, meshVertexCount, vertexCount, out ushort v0, out ushort v1, out ushort v2))
                    faces.Add(new RenderWareFile.Triangle(0, v0, v1, v2));
            }
        }

        SharpDX.BoundingSphere boundingSphere = AssimpMathAndMaterialHelpers.ComputeBoundingSphere(vertices);

        Clump_0010 clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame()], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([
                        new Material_0007(
                            materialStruct: new MaterialStruct_0001()
                            {
                                unusedFlags = 0, color = new RenderWareFile.Color(255, 255, 255, 255),
                                unusedInt2 = 0, isTextured = 0, ambient = 1f, specular = 1f, diffuse = 1f
                            },
                            texture: null, materialExtension: new Extension_0003())
                    ]),
                    geometryStruct: new GeometryStruct_0001()
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                        numTriangles = faces.Count, numVertices = vertices.Count, numMorphTargets = 1,
                        ambient = 1f, specular = 1f, diffuse = 1f,
                        vertexColors = null, textCoords = null, triangles = faces.ToArray(),
                        morphTargets =
                        [
                            new MorphTarget()
                            {
                                hasNormals = 0, hasVertices = 1,
                                sphereCenter = new Vertex3(boundingSphere.Center.X, boundingSphere.Center.Y, boundingSphere.Center.Z),
                                radius = boundingSphere.Radius, vertices = vertices.ToArray(), normals = null
                            }
                        ]
                    },
                    geometryExtension: new Extension_0003())]),
            atomicList: [new Atomic_0014() { atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTest, 0), atomicExtension = new Extension_0003() }],
            clumpExtension: new Extension_0003([new String_0002("COLL")]));

        clump.geometryList.geometryList[0].geometryExtension.Add(new Collis_31().RpCollisionGeometryBuildData(clump.geometryList.geometryList[0]));
        return clump;
    }
}
