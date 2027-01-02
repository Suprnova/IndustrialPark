using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

/// <summary>
/// Extracts vertex positions and full GPU vertex buffers from non-native RenderWare atomic sectors and clump geometries.
/// </summary>
internal static class RenderWareVertexBuilder
{
    internal static bool TryGetGeometryRawVertices(
        GeometryStruct_0001 geometryStruct,
        out MorphTarget morphTarget,
        out Vertex3[] rawVertices)
    {
        morphTarget = default;
        rawVertices = null;
        if (geometryStruct?.morphTargets == null || geometryStruct.morphTargets.Length == 0)
            return false;

        MorphTarget primary = geometryStruct.morphTargets[0];
        if (primary.hasVertices == 0 || primary.vertices == null || primary.vertices.Length == 0)
            return false;

        morphTarget = primary;
        rawVertices = primary.vertices;
        return true;
    }

    internal static VertexColoredTexturedNormalized[] BuildAtomicVertices(
        AtomicSectorStruct_0001 atomicSectorStruct,
        List<Vector3> vertexListG)
    {
        Vertex3[] vertexArray = atomicSectorStruct?.vertexArray;
        int vertexCount = vertexArray?.Length ?? 0;
        if (vertexCount == 0)
            return Array.Empty<VertexColoredTexturedNormalized>();

        RenderWareFile.Color[] colorArray = atomicSectorStruct.colorArray;
        Vertex2[] uvArray = atomicSectorStruct.uvArray;

        vertexListG?.EnsureCapacity(vertexListG.Count + vertexCount);
        VertexColoredTexturedNormalized[] vertices = new VertexColoredTexturedNormalized[vertexCount];

        for (int i = 0; i < vertexCount; i++)
        {
            Vertex3 v = vertexArray[i];
            Vector3 pos = new Vector3(v.X, v.Y, v.Z);
            vertexListG?.Add(pos);

            SharpDX.Color color = colorArray != null && i < colorArray.Length
                ? new SharpDX.Color(colorArray[i].R, colorArray[i].G, colorArray[i].B, colorArray[i].A)
                : SharpDX.Color.White;

            Vector2 uv = uvArray != null && i < uvArray.Length
                ? new Vector2(uvArray[i].X, uvArray[i].Y)
                : Vector2.Zero;

            vertices[i] = new VertexColoredTexturedNormalized(pos, uv, color, Vector3.Zero, uv);
        }

        return vertices;
    }

    internal static int AppendAtomicVertexPositions(
        AtomicSectorStruct_0001 atomicSectorStruct,
        List<Vector3> vertexListG)
    {
        Vertex3[] vertexArray = atomicSectorStruct?.vertexArray;
        int vertexCount = vertexArray?.Length ?? 0;
        if (vertexCount == 0)
            return 0;

        if (vertexListG != null)
        {
            vertexListG.EnsureCapacity(vertexListG.Count + vertexCount);
            for (int i = 0; i < vertexCount; i++)
            {
                Vertex3 v = vertexArray[i];
                vertexListG.Add(new Vector3(v.X, v.Y, v.Z));
            }
        }

        return vertexCount;
    }

    internal static VertexColoredTexturedNormalized[] BuildGeometryVertices(
        GeometryStruct_0001 geometryStruct,
        Matrix transformMatrix,
        List<Vector3> vertexListG)
    {
        if (!TryGetGeometryRawVertices(geometryStruct, out MorphTarget morphTarget, out Vertex3[] rawVertices))
            return Array.Empty<VertexColoredTexturedNormalized>();

        int vertexCount = rawVertices.Length;

        Vertex3[] normals = morphTarget.hasNormals != 0
            ? morphTarget.normals
            : null;

        RenderWareFile.Color[] vertexColors = (geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0
            ? geometryStruct.vertexColors
            : null;

        Vertex2[] textCoords = (geometryStruct.geometryFlags & (GeometryFlags.rpGEOMETRYTEXTURED | GeometryFlags.rpGEOMETRYTEXTURED2)) != 0
            ? geometryStruct.textCoords
            : null;

        Vertex2[] textCoords2 = (geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTEXTURED2) != 0
            ? geometryStruct.textCoords2
            : null;

        vertexListG?.EnsureCapacity(vertexListG.Count + vertexCount);
        VertexColoredTexturedNormalized[] vertices = new VertexColoredTexturedNormalized[vertexCount];

        for (int i = 0; i < vertexCount; i++)
        {
            Vertex3 v = rawVertices[i];
            Vector3 pos = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
            vertexListG?.Add(pos);

            Vector3 normal = normals != null && i < normals.Length
                ? RenderWareTriangleHelpers.TransformNormal(new Vector3(normals[i].X, normals[i].Y, normals[i].Z), transformMatrix)
                : Vector3.Zero;

            SharpDX.Color color = vertexColors != null && i < vertexColors.Length
                ? new SharpDX.Color(vertexColors[i].R, vertexColors[i].G, vertexColors[i].B, vertexColors[i].A)
                : SharpDX.Color.White;

            Vector2 uv1 = textCoords != null && i < textCoords.Length
                ? new Vector2(textCoords[i].X, textCoords[i].Y)
                : Vector2.Zero;

            Vector2 uv2 = textCoords2 != null && i < textCoords2.Length
                ? new Vector2(textCoords2[i].X, textCoords2[i].Y)
                : uv1;

            vertices[i] = new VertexColoredTexturedNormalized(pos, uv1, color, normal, uv2);
        }

        return vertices;
    }

    internal static int AppendGeometryVertexPositions(
        GeometryStruct_0001 geometryStruct,
        Matrix transformMatrix,
        List<Vector3> vertexListG)
    {
        if (!TryGetGeometryRawVertices(geometryStruct, out _, out Vertex3[] rawVertices))
            return 0;

        int vertexCount = rawVertices.Length;
        if (vertexListG != null)
        {
            vertexListG.EnsureCapacity(vertexListG.Count + vertexCount);
            for (int i = 0; i < vertexCount; i++)
            {
                Vertex3 v = rawVertices[i];
                vertexListG.Add(Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix));
            }
        }

        return vertexCount;
    }
}
