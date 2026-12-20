using Assimp;
using Assimp.Configs;
using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace IndustrialPark.Models;

internal static class AssimpDffImporter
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
                if (f.IndexCount != 3)
                    continue;
                int i0 = f.Indices[0];
                int i1 = f.Indices[1];
                int i2 = f.Indices[2];
                if ((uint)i0 >= (uint)meshVertexCount || (uint)i1 >= (uint)meshVertexCount || (uint)i2 >= (uint)meshVertexCount)
                    continue;
                int v0 = i0 + vertexCount;
                int v1 = i1 + vertexCount;
                int v2 = i2 + vertexCount;
                if ((uint)v0 > ushort.MaxValue || (uint)v1 > ushort.MaxValue || (uint)v2 > ushort.MaxValue)
                    continue;
                faces.Add(new RenderWareFile.Triangle(0, (ushort)v0, (ushort)v1, (ushort)v2));
            }
        }

        SharpDX.BoundingSphere boundingSphere = vertices.Count > 0
            ? SharpDX.BoundingSphere.FromPoints(vertices.Select(v => new SharpDX.Vector3(v.X, v.Y, v.Z)).ToArray())
            : default;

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

    internal static RWSection CreateDFFFromAssimp(string fileName, ImportModelSettings settings = null)
    {
        bool flipUVs = settings?.FlipUVs ?? false;
        bool vertexcolors = settings?.VertexColors ?? false;
        bool texcoords = settings?.TexCoords ?? true;
        bool normals = settings?.Normals ?? true;
        bool multiAtomic = settings?.MultiAtomic ?? false;

        PostProcessSteps pps =
            PostProcessSteps.Debone | PostProcessSteps.FindInstances | PostProcessSteps.FindInvalidData |
            (normals ? PostProcessSteps.GenerateNormals : 0) | PostProcessSteps.JoinIdenticalVertices |
            PostProcessSteps.FindDegenerates | PostProcessSteps.ValidateDataStructure |
            PostProcessSteps.ImproveCacheLocality | PostProcessSteps.OptimizeMeshes |
            PostProcessSteps.RemoveComponent | PostProcessSteps.RemoveRedundantMaterials |
            PostProcessSteps.SortByPrimitiveType | (multiAtomic ? 0 : PostProcessSteps.PreTransformVertices) |
            PostProcessSteps.Triangulate | (multiAtomic ? PostProcessSteps.SplitLargeMeshes : 0) |
            (flipUVs ? 0 : PostProcessSteps.FlipUVs);

        using AssimpContext importer = new AssimpContext();
        importer.SetConfig(new RemoveComponentConfig((normals ? 0 : ExcludeComponent.Normals) | (texcoords ? 0 : ExcludeComponent.TexCoords) | (vertexcolors ? 0 : ExcludeComponent.Colors)));
        importer.SetConfig(new ColladaUseColladaNamesConfig(true));
        importer.SetConfig(new RootTransformationConfig(Matrix4x4.Identity));
        importer.SetConfig(new MeshVertexLimitConfig(300));
        importer.SetConfig(new SortByPrimitiveTypeConfig(PrimitiveType.Point | PrimitiveType.Line | PrimitiveType.Polygon));
        Scene scene = importer.ImportFile(fileName, pps);

        return BuildDFFFromScene(scene, settings);
    }

    internal static RWSection BuildDFFFromScene(Scene scene, ImportModelSettings settings = null, Assimp_IO.TryGenerateStripsDelegate tryGenerateStrips = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

        bool tristrip = settings?.TriStrips ?? false;
        bool ignoreMeshColors = settings?.IgnoreMeshColors ?? true;
        bool vertexcolors = settings?.VertexColors ?? false;
        bool texcoords = settings?.TexCoords ?? true;
        bool geoTriangles = settings?.GeoTriangles ?? true;
        bool multiAtomic = settings?.MultiAtomic ?? false;
        bool collTree = settings?.CollTree ?? false;
        bool binMesh = settings?.BinMesh ?? false;

        List<(int MeshIndex, SharpDX.Matrix Transform)> meshInstances = CollectMeshInstances(scene);

        long totalSceneVertices = 0;
        long totalSceneFaces = 0;
        int maxMeshVertices = 0;
        int maxMeshFaces = 0;
        bool anyHasNormals = false;
        bool anyHasTexCoords1 = false;
        bool anyHasTexCoords2 = false;
        bool anyHasVertexColors = false;

        for (int i = 0; i < meshInstances.Count; i++)
        {
            var mesh = scene.Meshes[meshInstances[i].MeshIndex];
            int meshVertexCount = mesh.VertexCount;
            int meshFaceCount = mesh.FaceCount;

            if (multiAtomic && (meshVertexCount > Assimp_IO.TRI_AND_VERTEX_LIMIT || meshFaceCount > Assimp_IO.TRI_AND_VERTEX_LIMIT))
                throw new ArgumentException($"Model has too many vertices or triangles. The vertex and triangle count limit for this format is {Assimp_IO.TRI_AND_VERTEX_LIMIT}");

            totalSceneVertices += meshVertexCount;
            totalSceneFaces += meshFaceCount;
            if (meshVertexCount > maxMeshVertices) maxMeshVertices = meshVertexCount;
            if (meshFaceCount > maxMeshFaces) maxMeshFaces = meshFaceCount;

            anyHasNormals |= mesh.HasNormals;
            anyHasTexCoords1 |= mesh.HasTextureCoords(0);
            anyHasTexCoords2 |= mesh.HasTextureCoords(1);
            anyHasVertexColors |= mesh.HasVertexColors(0);
        }

        if (!multiAtomic && (totalSceneVertices > Assimp_IO.TRI_AND_VERTEX_LIMIT || totalSceneFaces > Assimp_IO.TRI_AND_VERTEX_LIMIT))
            throw new ArgumentException($"Model has too many vertices or triangles. The vertex and triangle count limit for this format is {Assimp_IO.TRI_AND_VERTEX_LIMIT}");

        if (geoTriangles && !binMesh) // Force trilist when bin mesh is disabled
            tristrip = false;

        bool requestedTristrip = tristrip;
        List<Material_0007> materials = AssimpMathAndMaterialHelpers.BuildRenderWareMaterials(scene, ignoreMeshColors, out bool atomicNeedsMaterialEffects);
        List<Geometry_000F> geometries = new();

        int initialVertexCapacity = multiAtomic ? maxMeshVertices : (int)totalSceneVertices;
        int initialFaceCapacity = multiAtomic ? maxMeshFaces : (int)totalSceneFaces;

        List<Vertex3> vertices = new();
        List<Vertex3> normals = new();
        List<Vertex2> textCoords = new();
        List<Vertex2> textCoords2 = new();
        List<RenderWareFile.Color> vertexColors = new();
        List<int> indices = new();
        List<RenderWareFile.Triangle> triangles = new();
        List<BinMesh> binMeshes = new();
        List<(int MaterialIndex, int[] Indices)> geometryListMeshes = new();

        vertices.EnsureCapacity(initialVertexCapacity);
        if (anyHasNormals) normals.EnsureCapacity(initialVertexCapacity);
        if (texcoords || anyHasTexCoords1 || anyHasTexCoords2) textCoords.EnsureCapacity(initialVertexCapacity);
        if (anyHasTexCoords2) textCoords2.EnsureCapacity(initialVertexCapacity);
        if (vertexcolors || anyHasVertexColors) vertexColors.EnsureCapacity(initialVertexCapacity);
        if (binMesh) indices.EnsureCapacity(maxMeshFaces * 3);
        if (geoTriangles) triangles.EnsureCapacity(initialFaceCapacity);

        bool singleAtomicHasAnyNormals = !multiAtomic && anyHasNormals;
        bool singleAtomicHasAnyTexCoords1 = !multiAtomic && anyHasTexCoords1;
        bool singleAtomicHasAnyTexCoords2 = !multiAtomic && anyHasTexCoords2;
        bool singleAtomicHasAnyVertexColors = !multiAtomic && anyHasVertexColors;

        bool geometryTristrip = requestedTristrip;
        for (int instanceIndex = 0; instanceIndex < meshInstances.Count; instanceIndex++)
        {
            var (meshIndex, transform) = meshInstances[instanceIndex];
            var m = scene.Meshes[meshIndex];

            int totalVertices = vertices.Count;
            int materialIndex = multiAtomic ? 0 : m.MaterialIndex;

            bool geometryHasNormals = multiAtomic ? m.HasNormals : singleAtomicHasAnyNormals;
            bool geometryHasTexCoords2 = multiAtomic ? m.HasTextureCoords(1) : singleAtomicHasAnyTexCoords2;
            bool geometryHasTexCoords1 = texcoords || geometryHasTexCoords2 || (multiAtomic ? m.HasTextureCoords(0) : singleAtomicHasAnyTexCoords1);
            bool geometryHasVertexColors = vertexcolors || (multiAtomic ? m.HasVertexColors(0) : singleAtomicHasAnyVertexColors);

            var normalMatrix = AssimpMathAndMaterialHelpers.ComputeNormalTransformMatrix(transform);

            var meshVertices = m.Vertices;
            for (int i = 0; i < meshVertices.Count; i++)
            {
                var v = meshVertices[i];
                var tv = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), transform);
                vertices.Add(new Vertex3(tv.X, tv.Y, tv.Z));
            }

            if (m.HasNormals)
            {
                var meshNormals = m.Normals;
                for (int i = 0; i < meshNormals.Count; i++)
                {
                    var n = meshNormals[i];
                    var nt = AssimpMathAndMaterialHelpers.TransformNormalWithMatrix(new SharpDX.Vector3(n.X, n.Y, n.Z), normalMatrix);
                    normals.Add(new Vertex3(nt.X, nt.Y, nt.Z));
                }
            }
            else if (geometryHasNormals)
                for (int i = 0; i < m.VertexCount; i++) normals.Add(new Vertex3(0f, 0f, 1f));

            if (m.HasTextureCoords(0))
            {
                var uv0 = m.TextureCoordinateChannels[0];
                for (int i = 0; i < uv0.Count; i++) textCoords.Add(new Vertex2(uv0[i].X, uv0[i].Y));
            }
            else if (geometryHasTexCoords1)
                for (int i = 0; i < m.VertexCount; i++) textCoords.Add(new Vertex2(1f, 1f));

            if (m.HasTextureCoords(1))
            {
                var uv1 = m.TextureCoordinateChannels[1];
                for (int i = 0; i < uv1.Count; i++) textCoords2.Add(new Vertex2(uv1[i].X, uv1[i].Y));
            }
            else if (geometryHasTexCoords2)
                for (int i = 0; i < m.VertexCount; i++) textCoords2.Add(new Vertex2(0f, 0f));

            if (m.HasVertexColors(0))
            {
                var colors0 = m.VertexColorChannels[0];
                for (int i = 0; i < colors0.Count; i++)
                    vertexColors.Add(new RenderWareFile.Color(colors0[i].X, colors0[i].Y, colors0[i].Z, colors0[i].W));
            }
            else if (geometryHasVertexColors)
                for (int i = 0; i < m.VertexCount; i++) vertexColors.Add(new RenderWareFile.Color(1f, 1f, 1f, 1f));

            if (binMesh)
            {
                AppendBinMeshAndTriangles(m, totalVertices, materialIndex, geoTriangles, tryGenerateStrips,
                    ref geometryTristrip, indices, geometryListMeshes, binMeshes, triangles);
            }
            else if (geoTriangles && (uint)materialIndex <= ushort.MaxValue)
            {
                ushort rwMaterialIndex = (ushort)materialIndex;
                var faces = m.Faces;
                for (int i = 0; i < faces.Count; i++)
                {
                    var t = faces[i];
                    if (t.IndexCount != 3) continue;
                    var faceIndices = t.Indices;
                    int v1 = faceIndices[0] + totalVertices;
                    int v2 = faceIndices[1] + totalVertices;
                    int v3 = faceIndices[2] + totalVertices;
                    if ((uint)v1 > ushort.MaxValue || (uint)v2 > ushort.MaxValue || (uint)v3 > ushort.MaxValue)
                        continue;
                    triangles.Add(new RenderWareFile.Triangle(rwMaterialIndex, (ushort)v1, (ushort)v2, (ushort)v3));
                }
            }

            if (!multiAtomic && instanceIndex < (meshInstances.Count - 1))
                continue;

            Material_0007[] geometryMaterials = multiAtomic
                ? ((uint)m.MaterialIndex < (uint)materials.Count ? [materials[m.MaterialIndex]] : [])
                : materials.ToArray();

            var geometry = ToGeometry(geometryMaterials,
                vertices.ToArray(), normals.ToArray(), textCoords.ToArray(), textCoords2.ToArray(), vertexColors.ToArray(),
                triangles.ToArray(), binMeshes.ToArray(), geometryTristrip, ignoreMeshColors, collTree);

            if (geoTriangles && collTree)
                geometry.geometryExtension.Add(new Collis_31().RpCollisionGeometryBuildData(geometry));
            geometries.Add(geometry);

            triangles.Clear();
            vertices.Clear();
            textCoords.Clear();
            textCoords2.Clear();
            vertexColors.Clear();
            normals.Clear();
            binMeshes.Clear();
            geometryListMeshes.Clear();
            geometryTristrip = requestedTristrip;
        }

        return ToClump(geometries, atomicNeedsMaterialEffects);
    }

    private static List<(int MeshIndex, SharpDX.Matrix Transform)> CollectMeshInstances(Scene scene)
    {
        List<(int MeshIndex, SharpDX.Matrix Transform)> meshInstances = new();
        void CollectMeshTransforms(Node node, SharpDX.Matrix parentTransform)
        {
            var nodeTransform = new SharpDX.Matrix(
                node.Transform.M11, node.Transform.M12, node.Transform.M13, node.Transform.M14,
                node.Transform.M21, node.Transform.M22, node.Transform.M23, node.Transform.M24,
                node.Transform.M31, node.Transform.M32, node.Transform.M33, node.Transform.M34,
                node.Transform.M41, node.Transform.M42, node.Transform.M43, node.Transform.M44);
            var globalTransform = nodeTransform * parentTransform;

            foreach (int meshIdx in node.MeshIndices)
                if (meshIdx >= 0 && meshIdx < scene.MeshCount)
                    meshInstances.Add((meshIdx, globalTransform));

            foreach (var child in node.Children)
                CollectMeshTransforms(child, globalTransform);
        }

        if (scene.RootNode != null)
            CollectMeshTransforms(scene.RootNode, SharpDX.Matrix.Identity);

        if (meshInstances.Count == 0)
            for (int i = 0; i < scene.MeshCount; i++)
                meshInstances.Add((i, SharpDX.Matrix.Identity));

        return meshInstances;
    }

    private static void AppendBinMeshAndTriangles(
        Mesh m, int totalVertices, int materialIndex, bool geoTriangles,
        Assimp_IO.TryGenerateStripsDelegate tryGenerateStrips, ref bool geometryTristrip,
        List<int> indices, List<(int MaterialIndex, int[] Indices)> geometryListMeshes,
        List<BinMesh> binMeshes, List<RenderWareFile.Triangle> triangles)
    {
        var faces = m.Faces;
        int meshVertexCount = m.VertexCount;
        for (int i = 0; i < faces.Count; i++)
        {
            var t = faces[i];
            if (t.IndexCount != 3) continue;
            var faceIndices = t.Indices;
            int raw0 = faceIndices[0];
            int raw1 = faceIndices[1];
            int raw2 = faceIndices[2];
            if ((uint)raw0 >= (uint)meshVertexCount || (uint)raw1 >= (uint)meshVertexCount || (uint)raw2 >= (uint)meshVertexCount)
                continue;
            int v0 = raw0 + totalVertices;
            int v1 = raw1 + totalVertices;
            int v2 = raw2 + totalVertices;
            if ((uint)v0 > ushort.MaxValue || (uint)v1 > ushort.MaxValue || (uint)v2 > ushort.MaxValue)
                continue;
            indices.Add(v0);
            indices.Add(v1);
            indices.Add(v2);
        }

        if (indices.Count == 0)
            return;

        int[] listIndices = indices.ToArray();
        geometryListMeshes.Add((materialIndex, listIndices));

        ushort[] inputIndices = new ushort[indices.Count];
        for (int i = 0; i < indices.Count; i++)
            inputIndices[i] = (ushort)indices[i];

        bool stripified;
        int[] stripifiedIndices;
        if (tryGenerateStrips != null)
        {
            stripified = tryGenerateStrips(inputIndices, !geometryTristrip, out stripifiedIndices);
        }
        else
        {
            var stripifier = new NvTriStripDotNet.NvStripifier()
            {
                StitchStrips = true, CacheSize = 16, ListsOnly = !geometryTristrip, UseRestart = false
            };

            if (stripifier.GenerateStrips(inputIndices, out NvTriStripDotNet.PrimitiveGroup[] primitives, true))
            {
                stripified = true;
                int totalStripIndices = 0;
                for (int p = 0; p < primitives.Length; p++) totalStripIndices += primitives[p].Indices.Length;

                stripifiedIndices = new int[totalStripIndices];
                int writePos = 0;
                for (int p = 0; p < primitives.Length; p++)
                {
                    var groupIndices = primitives[p].Indices;
                    for (int j = 0; j < groupIndices.Length; j++) stripifiedIndices[writePos++] = groupIndices[j];
                }
            }
            else
            {
                stripified = false;
                stripifiedIndices = [];
            }
        }

        bool rebuiltBinMeshes = false;
        if (stripified)
        {
            binMeshes.Add(new BinMesh() { materialIndex = materialIndex, indexCount = stripifiedIndices.Length, vertexIndices = stripifiedIndices });
        }
        else if (geometryTristrip)
        {
            geometryTristrip = false;
            rebuiltBinMeshes = true;
            binMeshes.Clear();
            foreach (var listMesh in geometryListMeshes)
                binMeshes.Add(new BinMesh() { materialIndex = listMesh.MaterialIndex, indexCount = listMesh.Indices.Length, vertexIndices = listMesh.Indices });
        }
        else
        {
            binMeshes.Add(new BinMesh() { materialIndex = materialIndex, indexCount = listIndices.Length, vertexIndices = listIndices });
        }

        if (geoTriangles)
        {
            if (rebuiltBinMeshes)
            {
                triangles.Clear();
                foreach (BinMesh rebuiltMesh in binMeshes)
                {
                    var filteredTriangles = RenderWareModelFile.FilterTriangleList(rebuiltMesh.vertexIndices, rebuiltMesh.materialIndex);
                    foreach (PickingTriangle tri in filteredTriangles)
                        if (tri.TryToRenderWareTriangle(out RenderWareFile.Triangle rwTri))
                            triangles.Add(rwTri);
                }
            }
            else
            {
                var filteredTriangles = geometryTristrip
                    ? RenderWareModelFile.FilterTriangleStrip(binMeshes[^1].vertexIndices, materialIndex)
                    : RenderWareModelFile.FilterTriangleList(binMeshes[^1].vertexIndices, materialIndex);
                foreach (PickingTriangle tri in filteredTriangles)
                    if (tri.TryToRenderWareTriangle(out RenderWareFile.Triangle rwTri))
                        triangles.Add(rwTri);
            }
        }

        indices.Clear();
    }

    private static Geometry_000F ToGeometry(Material_0007[] materials,
        Vertex3[] vertices, Vertex3[] normals, Vertex2[] textCoords, Vertex2[] textCoords2, RenderWareFile.Color[] vertexColors,
        RenderWareFile.Triangle[] triangles, BinMesh[] binMeshes, bool isTristrip, bool ignoreMeshColor, bool collTree)
    {
        SharpDX.BoundingSphere boundingSphere = vertices.Length > 0
            ? SharpDX.BoundingSphere.FromPoints(vertices.Select(v => new SharpDX.Vector3(v.X, v.Y, v.Z)).ToArray())
            : default;

        return new Geometry_000F(
            materialList: new MaterialList_0008(materials),
            geometryStruct: new GeometryStruct_0001()
            {
                geometryFlags =
                    GeometryFlags.rpGEOMETRYLIGHTS |
                    (textCoords2.Any() ? GeometryFlags.rpGEOMETRYTEXTURED2 : (textCoords.Any() ? GeometryFlags.rpGEOMETRYTEXTURED : 0)) |
                    (vertexColors.Any() ? GeometryFlags.rpGEOMETRYPRELIT : 0) |
                    GeometryFlags.rpGEOMETRYPOSITIONS |
                    (isTristrip ? GeometryFlags.rpGEOMETRYTRISTRIP : 0) |
                    (normals.Any() ? GeometryFlags.rpGEOMETRYNORMALS : 0) |
                    (ignoreMeshColor ? 0 : GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR),
                numTriangles = triangles.Length, numVertices = vertices.Length, numMorphTargets = 1,
                ambient = 1f, specular = 1f, diffuse = 1f,
                vertexColors = vertexColors, textCoords = textCoords, textCoords2 = textCoords2, triangles = triangles,
                morphTargets =
                [
                    new MorphTarget()
                    {
                        hasNormals = Convert.ToInt32(normals.Any()), hasVertices = 1,
                        sphereCenter = new Vertex3(boundingSphere.Center.X, boundingSphere.Center.Y, boundingSphere.Center.Z),
                        radius = boundingSphere.Radius, vertices = vertices, normals = normals
                    }
                ]
            },
            geometryExtension: new Extension_0003(binMeshes.Any() ?
            [
                new BinMeshPLG_050E()
                {
                    binMeshHeaderFlags = isTristrip ? BinMeshHeaderFlags.TriangleStrip : BinMeshHeaderFlags.TriangleList,
                    numMeshes = binMeshes.Length,
                    totalIndexCount = binMeshes.Sum(b => b.indexCount),
                    binMeshList = binMeshes
                }
            ] : []));
    }

    private static RWSection ToClump(List<Geometry_000F> geometries, bool atomicNeedsMaterialEffects) =>
        new Clump_0010(
            frameList: new FrameList_000E([new Frame()], [.. Enumerable.Range(0, 1).Select(_ => new Extension_0003())]),
            geometryList: new GeometryList_001A(geometries.ToArray()),
            atomicList: [.. Enumerable.Range(0, geometries.Count).Select(i => new Atomic_0014()
            {
                atomicStruct = new AtomicStruct_0001(0, i, AtomicFlags.CollisionTestAndRender),
                atomicExtension = new Extension_0003(atomicNeedsMaterialEffects
                    ? new MaterialEffectsPLG_0120[] { new MaterialEffectsPLG_0120() { isAtomicExtension = true, value = (MaterialEffectType)1 } }
                    : Array.Empty<MaterialEffectsPLG_0120>())
            })],
            clumpExtension: new Extension_0003());
}
