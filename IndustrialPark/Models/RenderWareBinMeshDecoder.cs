using RenderWareFile;
using RenderWareFile.Sections;
using System;
using IndustrialPark.Rendering;

namespace IndustrialPark.Models;

/// <summary>
/// Zero-allocation callback interface for decoded <see cref="BinMeshPLG_050E"/> triangles.
/// </summary>
internal interface IBinMeshTriangleVisitor
{
    void VisitTriangle(int materialIndex, int v1, int v2, int v3);
}

/// <summary>
/// Shared zero-allocation decoder for RenderWare <see cref="BinMeshPLG_050E"/> triangle strips and lists.
/// </summary>
internal static class RenderWareBinMeshDecoder
{
    internal static bool DecodeSections<TVisitor>(
        RWSection[] sections,
        int materialCount,
        int vertexCount,
        ref TVisitor visitor)
        where TVisitor : IBinMeshTriangleVisitor, allows ref struct
    {
        if (sections == null || sections.Length == 0)
            return false;

        bool hasBinMesh = false;
        for (int s = 0; s < sections.Length; s++)
        {
            if (sections[s] is not BinMeshPLG_050E binmesh)
                continue;

            hasBinMesh = true;
            DecodeBinMesh(binmesh, materialCount, vertexCount, ref visitor);
        }

        return hasBinMesh;
    }

    internal static bool DecodeSectionsForMaterial<TVisitor>(
        RWSection[] sections,
        int materialFilter,
        int vertexCount,
        ref TVisitor visitor)
        where TVisitor : IBinMeshTriangleVisitor, allows ref struct
    {
        if (sections == null || sections.Length == 0)
            return false;

        bool hasBinMesh = false;
        for (int s = 0; s < sections.Length; s++)
        {
            if (sections[s] is not BinMeshPLG_050E binmesh)
                continue;

            hasBinMesh = true;
            DecodeBinMeshForMaterial(binmesh, materialFilter, vertexCount, ref visitor);
        }

        return hasBinMesh;
    }

    internal static void DecodeBinMesh<TVisitor>(
        BinMeshPLG_050E binmesh,
        int materialCount,
        int vertexCount,
        ref TVisitor visitor)
        where TVisitor : IBinMeshTriangleVisitor, allows ref struct
    {
        if (binmesh == null)
            return;

        BinMeshHeaderFlags primitiveFlags = ValidatePrimitiveFlags(binmesh);
        if (binmesh.binMeshList == null || materialCount <= 0 || vertexCount <= 0)
            return;

        for (int b = 0; b < binmesh.binMeshList.Length; b++)
        {
            BinMesh bin = binmesh.binMeshList[b];
            int mat = bin.materialIndex;
            if ((uint)mat >= (uint)materialCount || bin.vertexIndices == null)
                continue;

            DecodeIndices(primitiveFlags, mat, bin.vertexIndices, vertexCount, ref visitor);
        }
    }

    internal static void DecodeBinMeshForMaterial<TVisitor>(
        BinMeshPLG_050E binmesh,
        int materialFilter,
        int vertexCount,
        ref TVisitor visitor)
        where TVisitor : IBinMeshTriangleVisitor, allows ref struct
    {
        if (binmesh == null)
            return;

        BinMeshHeaderFlags primitiveFlags = ValidatePrimitiveFlags(binmesh);
        if (binmesh.binMeshList == null || materialFilter < 0 || vertexCount <= 0)
            return;

        for (int b = 0; b < binmesh.binMeshList.Length; b++)
        {
            BinMesh bin = binmesh.binMeshList[b];
            if (bin.materialIndex != materialFilter || bin.vertexIndices == null)
                continue;

            DecodeIndices(primitiveFlags, materialFilter, bin.vertexIndices, vertexCount, ref visitor);
        }
    }

    private static BinMeshHeaderFlags ValidatePrimitiveFlags(BinMeshPLG_050E binmesh)
    {
        BinMeshHeaderFlags primitiveFlags = binmesh.binMeshHeaderFlags & BinMeshHeaderFlags.PrimitiveMask;
        if (primitiveFlags != BinMeshHeaderFlags.TriangleStrip && primitiveFlags != BinMeshHeaderFlags.TriangleList)
            throw new Exception("Unsupported BinMeshHeaderFlags");

        return primitiveFlags;
    }

    private static void DecodeIndices<TVisitor>(
        BinMeshHeaderFlags primitiveFlags,
        int materialIndex,
        int[] indices,
        int vertexCount,
        ref TVisitor visitor)
        where TVisitor : IBinMeshTriangleVisitor, allows ref struct
    {
        if (primitiveFlags == BinMeshHeaderFlags.TriangleStrip)
        {
            for (int i = 2; i < indices.Length; i++)
            {
                int raw0 = indices[i - 2];
                int raw1 = indices[i - 1];
                int raw2 = indices[i];
                if (RenderWareTriangleHelpers.IsDegenerate(raw0, raw1, raw2))
                    continue;
                if ((uint)raw0 >= (uint)vertexCount || (uint)raw1 >= (uint)vertexCount || (uint)raw2 >= (uint)vertexCount)
                    continue;

                if ((i & 1) == 0)
                    visitor.VisitTriangle(materialIndex, raw0, raw1, raw2);
                else
                    visitor.VisitTriangle(materialIndex, raw1, raw0, raw2);
            }
        }
        else
        {
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                int raw0 = indices[i];
                int raw1 = indices[i + 1];
                int raw2 = indices[i + 2];
                if ((uint)raw0 >= (uint)vertexCount || (uint)raw1 >= (uint)vertexCount || (uint)raw2 >= (uint)vertexCount)
                    continue;

                visitor.VisitTriangle(materialIndex, raw0, raw1, raw2);
            }
        }
    }
}
