using Assimp;
using Assimp.Configs;
using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Numerics;
using IndustrialPark.Models.CollisionTree;

namespace IndustrialPark.Models;

internal static class AssimpDffImporter
{
    private readonly record struct SceneMeshStats(
        long TotalSceneVertices,
        long TotalSceneFaces,
        int MaxMeshVertices,
        int MaxMeshFaces,
        bool AnyHasNormals,
        bool AnyHasTexCoords1,
        bool AnyHasTexCoords2,
        bool AnyHasVertexColors);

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
        SceneMeshStats stats = ScanSceneMeshes(scene, meshInstances, multiAtomic);

        if (geoTriangles && !binMesh) // Force trilist when bin mesh is disabled
            tristrip = false;

        bool requestedTristrip = tristrip;
        List<Material_0007> materials = AssimpMathAndMaterialHelpers.BuildRenderWareMaterials(scene, ignoreMeshColors, out bool atomicNeedsMaterialEffects);
        List<Geometry_000F> geometries = new();

        int initialVertexCapacity = multiAtomic ? stats.MaxMeshVertices : (int)stats.TotalSceneVertices;
        int initialFaceCapacity = multiAtomic ? stats.MaxMeshFaces : (int)stats.TotalSceneFaces;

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
        if (stats.AnyHasNormals) normals.EnsureCapacity(initialVertexCapacity);
        if (texcoords || stats.AnyHasTexCoords1 || stats.AnyHasTexCoords2) textCoords.EnsureCapacity(initialVertexCapacity);
        if (stats.AnyHasTexCoords2) textCoords2.EnsureCapacity(initialVertexCapacity);
        if (vertexcolors || stats.AnyHasVertexColors) vertexColors.EnsureCapacity(initialVertexCapacity);
        if (binMesh) indices.EnsureCapacity(stats.MaxMeshFaces * 3);
        if (geoTriangles) triangles.EnsureCapacity(initialFaceCapacity);

        bool singleAtomicHasAnyNormals = !multiAtomic && stats.AnyHasNormals;
        bool singleAtomicHasAnyTexCoords1 = !multiAtomic && stats.AnyHasTexCoords1;
        bool singleAtomicHasAnyTexCoords2 = !multiAtomic && stats.AnyHasTexCoords2;
        bool singleAtomicHasAnyVertexColors = !multiAtomic && stats.AnyHasVertexColors;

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

            AppendMeshAttributes(m, transform,
                geometryHasNormals, geometryHasTexCoords1, geometryHasTexCoords2, geometryHasVertexColors,
                vertices, normals, textCoords, textCoords2, vertexColors);

            if (binMesh)
            {
                AssimpDffGeometryBuilder.AppendBinMeshAndTriangles(m, totalVertices, materialIndex, geoTriangles, tryGenerateStrips,
                    ref geometryTristrip, indices, geometryListMeshes, binMeshes, triangles);
            }
            else if (geoTriangles)
            {
                AssimpDffGeometryBuilder.AppendGeometryTriangles(m, totalVertices, materialIndex, triangles);
            }

            if (!multiAtomic && instanceIndex < (meshInstances.Count - 1))
                continue;

            Material_0007[] geometryMaterials = multiAtomic
                ? ((uint)m.MaterialIndex < (uint)materials.Count ? [materials[m.MaterialIndex]] : [])
                : materials.ToArray();

            var geometry = AssimpDffGeometryBuilder.ToGeometry(geometryMaterials,
                vertices.ToArray(), normals.ToArray(), textCoords.ToArray(), textCoords2.ToArray(), vertexColors.ToArray(),
                triangles.ToArray(), binMeshes.ToArray(), geometryTristrip, ignoreMeshColors);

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

        return AssimpDffGeometryBuilder.ToClump(geometries, atomicNeedsMaterialEffects);
    }

    private static SceneMeshStats ScanSceneMeshes(
        Scene scene,
        List<(int MeshIndex, SharpDX.Matrix Transform)> meshInstances,
        bool multiAtomic)
    {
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

        return new SceneMeshStats(
            totalSceneVertices,
            totalSceneFaces,
            maxMeshVertices,
            maxMeshFaces,
            anyHasNormals,
            anyHasTexCoords1,
            anyHasTexCoords2,
            anyHasVertexColors);
    }

    private static void AppendMeshAttributes(
        Mesh m,
        SharpDX.Matrix transform,
        bool geometryHasNormals,
        bool geometryHasTexCoords1,
        bool geometryHasTexCoords2,
        bool geometryHasVertexColors,
        List<Vertex3> vertices,
        List<Vertex3> normals,
        List<Vertex2> textCoords,
        List<Vertex2> textCoords2,
        List<RenderWareFile.Color> vertexColors)
    {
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
}
