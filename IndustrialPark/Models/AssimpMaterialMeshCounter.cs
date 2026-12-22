using RenderWareFile;
using System;
using System.Buffers;

namespace IndustrialPark.Models;

[Flags]
internal enum MaterialAttributeFlags : byte
{
    None = 0,
    Normals = 1 << 0,
    TexCoords0 = 1 << 1,
    TexCoords1 = 1 << 2,
    VertexColors = 1 << 3
}

internal readonly struct AttributeChannelLengths(int normalsLength, int texCoords0Length, int texCoords1Length, int vertexColorsLength)
{
    internal readonly int NormalsLength = normalsLength;
    internal readonly int TexCoords0Length = texCoords0Length;
    internal readonly int TexCoords1Length = texCoords1Length;
    internal readonly int VertexColorsLength = vertexColorsLength;

    internal MaterialAttributeFlags EnabledMask =>
        (NormalsLength > 0 ? MaterialAttributeFlags.Normals : MaterialAttributeFlags.None) |
        (TexCoords0Length > 0 ? MaterialAttributeFlags.TexCoords0 : MaterialAttributeFlags.None) |
        (TexCoords1Length > 0 ? MaterialAttributeFlags.TexCoords1 : MaterialAttributeFlags.None) |
        (VertexColorsLength > 0 ? MaterialAttributeFlags.VertexColors : MaterialAttributeFlags.None);
}

internal readonly struct MaterialMeshCounts(int[] faceCounts, int[] uniqueVertexCounts, MaterialAttributeFlags[] attributeFlags, bool hasGeometry)
{
    internal readonly int[] FaceCounts = faceCounts;
    internal readonly int[] UniqueVertexCounts = uniqueVertexCounts;
    internal readonly MaterialAttributeFlags[] AttributeFlags = attributeFlags;
    internal readonly bool HasGeometry = hasGeometry;
}

/// <summary>
/// Shared two-pass material face, unique-vertex, and active-attribute counter using <see cref="ArrayPool{T}"/> vertex stamps.
/// </summary>
internal static class AssimpMaterialMeshCounter
{
    internal const int ExactInterleavedRecountThreshold = 64;

    internal static MaterialMeshCounts CountTriangles(
        RenderWareFile.Triangle[] triangles,
        int materialCount,
        int vertexCount,
        AttributeChannelLengths attributeLengths = default)
    {
        if (triangles == null || triangles.Length == 0 || materialCount <= 0 || vertexCount <= 0)
            return new MaterialMeshCounts([], [], null, hasGeometry: false);

        int[] faceCounts = new int[materialCount];
        int[] uniqueVertexCounts = new int[materialCount];
        MaterialAttributeFlags enabledMask = attributeLengths.EnabledMask;
        MaterialAttributeFlags[] attributeFlags = enabledMask != MaterialAttributeFlags.None ? new MaterialAttributeFlags[materialCount] : null;
        int[] vertexStamp = ArrayPool<int>.Shared.Rent(vertexCount);

        try
        {
            Array.Clear(vertexStamp, 0, vertexCount);
            var visitor = new InitialCountVisitor(materialCount, faceCounts, uniqueVertexCounts, vertexStamp, attributeFlags, attributeLengths, enabledMask);

            for (int i = 0; i < triangles.Length; i++)
            {
                RenderWareFile.Triangle t = triangles[i];
                if ((uint)t.materialIndex >= (uint)materialCount ||
                    (uint)t.vertex1 >= (uint)vertexCount || (uint)t.vertex2 >= (uint)vertexCount || (uint)t.vertex3 >= (uint)vertexCount)
                    continue;

                visitor.VisitTriangle(t.materialIndex, t.vertex1, t.vertex2, t.vertex3);
            }

            if (visitor.InterleavedMaterials != null)
            {
                if (visitor.InterleavedCount <= ExactInterleavedRecountThreshold)
                {
                    int nextStamp = materialCount + 1;
                    for (int m = 0; m < visitor.InterleavedMaterials.Length; m++)
                    {
                        if (!visitor.InterleavedMaterials[m])
                            continue;

                        var recount = new RecountVisitor(vertexStamp, ++nextStamp);
                        for (int i = 0; i < triangles.Length; i++)
                        {
                            RenderWareFile.Triangle t = triangles[i];
                            if (t.materialIndex != m ||
                                (uint)t.vertex1 >= (uint)vertexCount || (uint)t.vertex2 >= (uint)vertexCount || (uint)t.vertex3 >= (uint)vertexCount)
                                continue;

                            recount.VisitTriangle(m, t.vertex1, t.vertex2, t.vertex3);
                        }

                        uniqueVertexCounts[m] = recount.UniqueCount;
                    }
                }
                else
                {
                    CapInterleavedCounts(visitor.InterleavedMaterials, uniqueVertexCounts, vertexCount);
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(vertexStamp);
        }

        return new MaterialMeshCounts(faceCounts, uniqueVertexCounts, attributeFlags, hasGeometry: true);
    }

    internal static MaterialMeshCounts CountBinMeshSections(
        RWSection[] sections,
        int materialCount,
        int vertexCount,
        AttributeChannelLengths attributeLengths = default)
    {
        if (sections == null || sections.Length == 0 || materialCount <= 0)
            return new MaterialMeshCounts([], [], null, hasGeometry: false);

        int[] faceCounts = new int[materialCount];
        int[] uniqueVertexCounts = new int[materialCount];
        MaterialAttributeFlags enabledMask = attributeLengths.EnabledMask;
        MaterialAttributeFlags[] attributeFlags = enabledMask != MaterialAttributeFlags.None ? new MaterialAttributeFlags[materialCount] : null;
        int[] vertexStamp = vertexCount > 0 ? ArrayPool<int>.Shared.Rent(vertexCount) : [];
        bool hasBinMesh;

        try
        {
            if (vertexCount > 0)
                Array.Clear(vertexStamp, 0, vertexCount);

            var visitor = new InitialCountVisitor(materialCount, faceCounts, uniqueVertexCounts, vertexStamp, attributeFlags, attributeLengths, enabledMask);
            hasBinMesh = RenderWareBinMeshDecoder.DecodeSections(sections, materialCount, vertexCount, ref visitor);

            if (hasBinMesh && visitor.InterleavedMaterials != null && vertexCount > 0)
            {
                if (visitor.InterleavedCount <= ExactInterleavedRecountThreshold)
                {
                    int nextStamp = materialCount + 1;
                    for (int m = 0; m < visitor.InterleavedMaterials.Length; m++)
                    {
                        if (!visitor.InterleavedMaterials[m])
                            continue;

                        var recount = new RecountVisitor(vertexStamp, ++nextStamp);
                        RenderWareBinMeshDecoder.DecodeSectionsForMaterial(sections, m, vertexCount, ref recount);
                        uniqueVertexCounts[m] = recount.UniqueCount;
                    }
                }
                else
                {
                    CapInterleavedCounts(visitor.InterleavedMaterials, uniqueVertexCounts, vertexCount);
                }
            }
        }
        finally
        {
            if (vertexStamp.Length > 0)
                ArrayPool<int>.Shared.Return(vertexStamp);
        }

        return new MaterialMeshCounts(faceCounts, uniqueVertexCounts, attributeFlags, hasBinMesh);
    }

    private static void CapInterleavedCounts(bool[] interleavedMaterials, int[] uniqueVertexCounts, int vertexCount)
    {
        for (int m = 0; m < interleavedMaterials.Length; m++)
        {
            if (interleavedMaterials[m] && uniqueVertexCounts[m] > vertexCount)
                uniqueVertexCounts[m] = vertexCount;
        }
    }

    private ref struct InitialCountVisitor(
        int materialCount,
        int[] faceCounts,
        int[] uniqueVertexCounts,
        int[] vertexStamp,
        MaterialAttributeFlags[] attributeFlags,
        AttributeChannelLengths attributeLengths,
        MaterialAttributeFlags enabledMask) : IBinMeshTriangleVisitor
    {
        private int _currentMaterial = -1;
        internal bool[] InterleavedMaterials;
        internal int InterleavedCount;

        public void VisitTriangle(int mat, int v1, int v2, int v3)
        {
            if (mat != _currentMaterial)
            {
                if (faceCounts[mat] > 0)
                {
                    InterleavedMaterials ??= new bool[materialCount];
                    if (!InterleavedMaterials[mat])
                    {
                        InterleavedMaterials[mat] = true;
                        InterleavedCount++;
                    }
                }
                _currentMaterial = mat;
            }

            faceCounts[mat]++;
            int stamp = mat + 1;
            if (vertexStamp[v1] != stamp) { vertexStamp[v1] = stamp; uniqueVertexCounts[mat]++; }
            if (vertexStamp[v2] != stamp) { vertexStamp[v2] = stamp; uniqueVertexCounts[mat]++; }
            if (vertexStamp[v3] != stamp) { vertexStamp[v3] = stamp; uniqueVertexCounts[mat]++; }

            if (attributeFlags != null && attributeFlags[mat] != enabledMask)
            {
                MaterialAttributeFlags flags = attributeFlags[mat];
                if ((flags & MaterialAttributeFlags.Normals) == 0 && (v1 < attributeLengths.NormalsLength || v2 < attributeLengths.NormalsLength || v3 < attributeLengths.NormalsLength))
                    flags |= MaterialAttributeFlags.Normals;
                if ((flags & MaterialAttributeFlags.TexCoords0) == 0 && (v1 < attributeLengths.TexCoords0Length || v2 < attributeLengths.TexCoords0Length || v3 < attributeLengths.TexCoords0Length))
                    flags |= MaterialAttributeFlags.TexCoords0;
                if ((flags & MaterialAttributeFlags.TexCoords1) == 0 && (v1 < attributeLengths.TexCoords1Length || v2 < attributeLengths.TexCoords1Length || v3 < attributeLengths.TexCoords1Length))
                    flags |= MaterialAttributeFlags.TexCoords1;
                if ((flags & MaterialAttributeFlags.VertexColors) == 0 && (v1 < attributeLengths.VertexColorsLength || v2 < attributeLengths.VertexColorsLength || v3 < attributeLengths.VertexColorsLength))
                    flags |= MaterialAttributeFlags.VertexColors;
                attributeFlags[mat] = flags;
            }
        }
    }

    private ref struct RecountVisitor(int[] vertexStamp, int stamp) : IBinMeshTriangleVisitor
    {
        internal int UniqueCount;

        public void VisitTriangle(int materialIndex, int v1, int v2, int v3)
        {
            if (vertexStamp[v1] != stamp) { vertexStamp[v1] = stamp; UniqueCount++; }
            if (vertexStamp[v2] != stamp) { vertexStamp[v2] = stamp; UniqueCount++; }
            if (vertexStamp[v3] != stamp) { vertexStamp[v3] = stamp; UniqueCount++; }
        }
    }
}
