using RenderWareFile;
using RenderWareFile.Sections;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

/// <summary>
/// Plans primitive topology, per-material BinMesh grouping, and buffer capacity estimates for RenderWare mesh assembly.
/// </summary>
internal static class RenderWareBinMeshPlanner
{
    internal static SharpDX.Direct3D.PrimitiveTopology SelectGeometryTopology(bool hasBinMeshes, bool isTriStrip) =>
        hasBinMeshes && isTriStrip
            ? SharpDX.Direct3D.PrimitiveTopology.TriangleStrip
            : SharpDX.Direct3D.PrimitiveTopology.TriangleList;

    internal static List<BinMesh>[] CollectBinMeshesByMaterial(Extension_0003 extension, int materialCount, out bool hasBinMeshes)
    {
        hasBinMeshes = false;
        List<BinMesh>[] binMeshesByMaterial = null;
        RWSection[] extensionSections = extension?.extensionSectionList;
        if (extensionSections == null)
            return null;

        for (int s = 0; s < extensionSections.Length; s++)
        {
            if (extensionSections[s] is BinMeshPLG_050E binMeshPlg &&
                binMeshPlg.sectionIdentifier == Section.BinMeshPLG &&
                binMeshPlg.binMeshList != null &&
                binMeshPlg.binMeshList.Length > 0)
            {
                if (!hasBinMeshes)
                {
                    hasBinMeshes = true;
                    if (materialCount > 0)
                        binMeshesByMaterial = new List<BinMesh>[materialCount];
                }

                if (binMeshesByMaterial != null)
                {
                    BinMesh[] meshes = binMeshPlg.binMeshList;
                    for (int m = 0; m < meshes.Length; m++)
                    {
                        BinMesh binMesh = meshes[m];
                        int materialIndex = binMesh.materialIndex;
                        if (materialIndex < 0 || materialIndex >= materialCount)
                            continue;

                        binMeshesByMaterial[materialIndex] ??= new List<BinMesh>();
                        binMeshesByMaterial[materialIndex].Add(binMesh);
                    }
                }
            }
        }

        return binMeshesByMaterial;
    }

    internal static void EstimateBinMeshCapacities(
        List<BinMesh>[] binMeshesByMaterial,
        int materialCount,
        bool isTriStrip,
        out int estimatedIndexCount,
        out int estimatedTriangleCount,
        out int nonEmptyMaterialCount)
    {
        estimatedIndexCount = 0;
        estimatedTriangleCount = 0;
        nonEmptyMaterialCount = 0;
        if (binMeshesByMaterial == null)
            return;

        for (int i = 0; i < materialCount; i++)
        {
            List<BinMesh> meshes = binMeshesByMaterial[i];
            if (meshes == null || meshes.Count == 0)
                continue;

            int materialLocalIndices = 0;
            for (int j = 0; j < meshes.Count; j++)
            {
                int[] stripIndices = meshes[j].vertexIndices;
                if (stripIndices == null || stripIndices.Length == 0)
                    continue;

                if (isTriStrip)
                {
                    int bridge = materialLocalIndices > 0 ? ((materialLocalIndices & 1) != 0 ? 3 : 2) : 0;
                    materialLocalIndices += bridge + stripIndices.Length;
                    if (stripIndices.Length >= 3)
                        estimatedTriangleCount += stripIndices.Length - 2;
                }
                else
                {
                    materialLocalIndices += stripIndices.Length;
                    estimatedTriangleCount += stripIndices.Length / 3;
                }
            }

            if (materialLocalIndices > 0)
            {
                nonEmptyMaterialCount++;
                estimatedIndexCount += materialLocalIndices;
            }
        }
    }

    internal static void EstimateGroupedTriangleCapacities(
        List<Triangle>[] trianglesByMaterial,
        int materialCount,
        out int totalTriangles,
        out int nonEmptyMaterialCount)
    {
        totalTriangles = 0;
        nonEmptyMaterialCount = 0;
        if (trianglesByMaterial == null)
            return;

        for (int i = 0; i < materialCount; i++)
        {
            List<Triangle> materialTriangles = trianglesByMaterial[i];
            if (materialTriangles != null && materialTriangles.Count > 0)
            {
                totalTriangles += materialTriangles.Count;
                nonEmptyMaterialCount++;
            }
        }
    }
}
