using Assimp;
using RenderWareFile;
using System.Collections.Generic;

namespace IndustrialPark.Models;

/// <summary>
/// Builds per-material Assimp meshes for a RenderWare clump geometry with exact channel pre-sizing
/// and lazy attribute channel backfill/padding to keep all active channels aligned with <see cref="Mesh.VertexCount"/>.
/// </summary>
internal struct AssimpClumpMeshBuilder : IBinMeshTriangleVisitor
{
    private readonly Scene _scene;
    private readonly int _materialOffset;
    private readonly SharpDX.Matrix _combinedTransform;
    private readonly SharpDX.Matrix _normalTransform;
    private readonly Vertex3[] _vertices;
    private readonly Vertex3[] _normals;
    private readonly Vertex2[] _texCoords0;
    private readonly Vertex2[] _texCoords1;
    private readonly RenderWareFile.Color[] _vertexColors;
    private readonly Mesh[] _meshes;
    private readonly Dictionary<int, int>[] _vertexMaps;

    internal AssimpClumpMeshBuilder(
        Scene scene,
        int materialOffset,
        int materialCount,
        SharpDX.Matrix combinedTransform,
        SharpDX.Matrix normalTransform,
        Vertex3[] vertices,
        Vertex3[] normals,
        Vertex2[] texCoords0,
        Vertex2[] texCoords1,
        RenderWareFile.Color[] vertexColors)
    {
        _scene = scene;
        _materialOffset = materialOffset;
        _combinedTransform = combinedTransform;
        _normalTransform = normalTransform;
        _vertices = vertices;
        _normals = normals;
        _texCoords0 = texCoords0;
        _texCoords1 = texCoords1;
        _vertexColors = vertexColors;
        _meshes = new Mesh[materialCount];
        _vertexMaps = new Dictionary<int, int>[materialCount];
    }

    internal void InitializeMeshesFromCounts(in MaterialMeshCounts counts)
    {
        int[] faceCounts = counts.FaceCounts;
        int[] uniqueVertexCounts = counts.UniqueVertexCounts;
        MaterialAttributeFlags[] attributeFlags = counts.AttributeFlags;

        for (int m = 0; m < faceCounts.Length; m++)
        {
            if (faceCounts[m] <= 0)
                continue;

            int uniqueVertexCount = uniqueVertexCounts[m];
            MaterialAttributeFlags flags = attributeFlags != null ? attributeFlags[m] : MaterialAttributeFlags.None;
            Material material = _scene.Materials[m + _materialOffset];
            Mesh mesh = new Mesh(PrimitiveType.Triangle)
            {
                MaterialIndex = m + _materialOffset,
                Name = "mesh_" + material.Name.Replace("mat_", "")
            };
            mesh.Faces.Capacity = faceCounts[m];
            mesh.Vertices.Capacity = uniqueVertexCount;
            if ((flags & MaterialAttributeFlags.Normals) != 0)
                mesh.Normals.Capacity = uniqueVertexCount;
            if ((flags & MaterialAttributeFlags.TexCoords0) != 0)
                mesh.TextureCoordinateChannels[0].Capacity = uniqueVertexCount;
            if ((flags & MaterialAttributeFlags.TexCoords1) != 0)
                mesh.TextureCoordinateChannels[1].Capacity = uniqueVertexCount;
            if ((flags & MaterialAttributeFlags.VertexColors) != 0)
                mesh.VertexColorChannels[0].Capacity = uniqueVertexCount;

            _meshes[m] = mesh;
            _vertexMaps[m] = new Dictionary<int, int>(uniqueVertexCount);
        }
    }

    public void VisitTriangle(int materialIndex, int v1, int v2, int v3) =>
        AddTriangle(materialIndex, v1, v2, v3);

    internal void AddTriangle(int materialIndex, int v1, int v2, int v3)
    {
        if ((uint)materialIndex >= (uint)_meshes.Length)
            return;
        if ((uint)v1 >= (uint)_vertices.Length || (uint)v2 >= (uint)_vertices.Length || (uint)v3 >= (uint)_vertices.Length)
            return;

        Mesh mesh = _meshes[materialIndex];
        Dictionary<int, int> vertexMap = _vertexMaps[materialIndex];
        if (mesh == null)
        {
            Material material = _scene.Materials[materialIndex + _materialOffset];
            mesh = new Mesh(PrimitiveType.Triangle)
            {
                MaterialIndex = materialIndex + _materialOffset,
                Name = "mesh_" + material.Name.Replace("mat_", "")
            };
            vertexMap = new Dictionary<int, int>();
            _meshes[materialIndex] = mesh;
            _vertexMaps[materialIndex] = vertexMap;
        }

        int mapped1 = RemapVertex(mesh, vertexMap, v1);
        int mapped2 = RemapVertex(mesh, vertexMap, v2);
        int mapped3 = RemapVertex(mesh, vertexMap, v3);

        mesh.Faces.Add(AssimpSceneExporter.CreateTriangleFace(mapped1, mapped2, mapped3));
    }

    internal void AddMeshesToScene()
    {
        for (int j = 0; j < _meshes.Length; j++)
        {
            if (_meshes[j] != null && _meshes[j].FaceCount > 0)
                _scene.Meshes.Add(_meshes[j]);
        }
    }

    private int RemapVertex(Mesh mesh, Dictionary<int, int> vertexMap, int geoVertexIndex)
    {
        if (vertexMap.TryGetValue(geoVertexIndex, out int mappedIndex))
            return mappedIndex;

        mappedIndex = mesh.VertexCount;
        vertexMap[geoVertexIndex] = mappedIndex;

        Vertex3 v = _vertices[geoVertexIndex];
        var vt = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), _combinedTransform);
        mesh.Vertices.Add(new System.Numerics.Vector3(vt.X, vt.Y, vt.Z));

        List<System.Numerics.Vector3> normalChannel = mesh.Normals;
        if (geoVertexIndex < _normals.Length)
        {
            while (normalChannel.Count < mappedIndex)
                normalChannel.Add(default);

            Vertex3 n = _normals[geoVertexIndex];
            var nt = AssimpMathAndMaterialHelpers.TransformNormalWithMatrix(new SharpDX.Vector3(n.X, n.Y, n.Z), _normalTransform);
            normalChannel.Add(new System.Numerics.Vector3(nt.X, nt.Y, nt.Z));
        }
        else if (normalChannel.Count > 0)
        {
            normalChannel.Add(default);
        }

        List<System.Numerics.Vector3> uv0Channel = mesh.TextureCoordinateChannels[0];
        if (geoVertexIndex < _texCoords0.Length)
        {
            while (uv0Channel.Count < mappedIndex)
                uv0Channel.Add(default);

            Vertex2 uv = _texCoords0[geoVertexIndex];
            uv0Channel.Add(new System.Numerics.Vector3(uv.X, uv.Y, 0f));
        }
        else if (uv0Channel.Count > 0)
        {
            uv0Channel.Add(default);
        }

        List<System.Numerics.Vector3> uv1Channel = mesh.TextureCoordinateChannels[1];
        if (geoVertexIndex < _texCoords1.Length)
        {
            while (uv1Channel.Count < mappedIndex)
                uv1Channel.Add(default);

            Vertex2 uv2 = _texCoords1[geoVertexIndex];
            uv1Channel.Add(new System.Numerics.Vector3(uv2.X, uv2.Y, 0f));
        }
        else if (uv1Channel.Count > 0)
        {
            uv1Channel.Add(default);
        }

        List<System.Numerics.Vector4> colorChannel = mesh.VertexColorChannels[0];
        if (geoVertexIndex < _vertexColors.Length)
        {
            while (colorChannel.Count < mappedIndex)
                colorChannel.Add(new System.Numerics.Vector4(1f, 1f, 1f, 1f));

            RenderWareFile.Color color = _vertexColors[geoVertexIndex];
            colorChannel.Add(new System.Numerics.Vector4(
                color.R / 255f,
                color.G / 255f,
                color.B / 255f,
                color.A / 255f));
        }
        else if (colorChannel.Count > 0)
        {
            colorChannel.Add(new System.Numerics.Vector4(1f, 1f, 1f, 1f));
        }

        return mappedIndex;
    }
}
