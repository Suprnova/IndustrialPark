using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace IndustrialPark.Rendering;

/// <summary>
/// Assembles non-native RenderWare atomic sector and clump geometry vertex, index, and subset buffers.
/// </summary>
internal static class RenderWareGeometryMeshAssembler
{
    internal static SharpDX.Direct3D.PrimitiveTopology SelectGeometryTopology(bool hasBinMeshes, bool isTriStrip) =>
        RenderWareBinMeshPlanner.SelectGeometryTopology(hasBinMeshes, isTriStrip);

    internal static List<BinMesh>[] CollectBinMeshesByMaterial(Extension_0003 extension, int materialCount, out bool hasBinMeshes) =>
        RenderWareBinMeshPlanner.CollectBinMeshesByMaterial(extension, materialCount, out hasBinMeshes);

    internal static VertexColoredTexturedNormalized[] BuildAtomicVertices(
        AtomicSectorStruct_0001 atomicSectorStruct,
        List<Vector3> vertexListG) =>
        RenderWareVertexBuilder.BuildAtomicVertices(atomicSectorStruct, vertexListG);

    internal static VertexColoredTexturedNormalized[] BuildGeometryVertices(
        GeometryStruct_0001 geometryStruct,
        Matrix transformMatrix,
        List<Vector3> vertexListG) =>
        RenderWareVertexBuilder.BuildGeometryVertices(geometryStruct, transformMatrix, vertexListG);

    internal static void AddAtomic(
        RenderWareGeometryBuilder builder,
        SharpDevice device,
        AtomicSector_0009 atomicSector,
        List<Material_0007> materialList,
        World_000B world)
    {
        if (atomicSector?.atomicSectorStruct == null)
            return;

        if (atomicSector.atomicSectorStruct.isNativeData)
        {
            builder.AddNativeData(device, atomicSector.atomicSectorExtension, materialList, Matrix.Identity, world);
            return;
        }

        var model = builder.Model;
        int materialCount = materialList?.Count ?? 0;
        int vertexStart = model.vertexListG.Count;
        int triangleStart = model.triangleList.Count;

        List<Triangle>[] trianglesByMaterial = RenderWareTriangleHelpers.GroupTrianglesByMaterial(
            atomicSector.atomicSectorStruct.triangleArray,
            materialCount);
        RenderWareBinMeshPlanner.EstimateGroupedTriangleCapacities(
            trianglesByMaterial,
            materialCount,
            out int estimatedTriangleCount,
            out int estimatedSubsetCount);

        if (device == null)
        {
            int headlessVertexCount = RenderWareVertexBuilder.AppendAtomicVertexPositions(
                atomicSector.atomicSectorStruct,
                model.vertexListG);

            if (estimatedTriangleCount > 0)
                model.triangleList.EnsureCapacity(triangleStart + estimatedTriangleCount);

            for (int i = 0; i < materialCount; i++)
            {
                List<Triangle> materialTriangles = trianglesByMaterial[i];
                if (materialTriangles == null)
                    continue;

                for (int j = 0; j < materialTriangles.Count; j++)
                {
                    Triangle t = materialTriangles[j];
                    if (RenderWareTriangleHelpers.TryToInt32Index(t.vertex1, builder.TriangleListOffset, out int v1) &&
                        RenderWareTriangleHelpers.TryToInt32Index(t.vertex2, builder.TriangleListOffset, out int v2) &&
                        RenderWareTriangleHelpers.TryToInt32Index(t.vertex3, builder.TriangleListOffset, out int v3))
                    {
                        model.triangleList.Add(new PickingTriangle(t.materialIndex, v1, v2, v3));
                    }
                }
            }

            builder.TriangleListOffset += headlessVertexCount;

            RenderWareModelFile.AtomicBounds headlessBounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                vertexStart,
                model.vertexListG.Count - vertexStart,
                triangleStart,
                model.triangleList.Count - triangleStart);
            model.AddToMeshList(null, headlessBounds);
            return;
        }

        VertexColoredTexturedNormalized[] vertices = RenderWareVertexBuilder.BuildAtomicVertices(
            atomicSector.atomicSectorStruct,
            model.vertexListG);
        int vertexCount = vertices.Length;

        List<SharpSubSet> subsetList = new List<SharpSubSet>(estimatedSubsetCount);
        List<int> indexList = new List<int>(estimatedTriangleCount * 3);
        if (estimatedTriangleCount > 0)
            model.triangleList.EnsureCapacity(triangleStart + estimatedTriangleCount);

        int previousIndexCount = 0;
        bool enablePrelight = world?.worldStruct != null && (world.worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0;
        bool enableLights = world?.worldStruct != null && (world.worldStruct.worldFlags & WorldFlags.UseLighting) != 0;

        for (int i = 0; i < materialCount; i++)
        {
            List<Triangle> materialTriangles = trianglesByMaterial[i];
            if (materialTriangles != null)
            {
                for (int j = 0; j < materialTriangles.Count; j++)
                {
                    Triangle t = materialTriangles[j];
                    indexList.Add(t.vertex1);
                    indexList.Add(t.vertex2);
                    indexList.Add(t.vertex3);

                    if (RenderWareTriangleHelpers.TryToInt32Index(t.vertex1, builder.TriangleListOffset, out int v1) &&
                        RenderWareTriangleHelpers.TryToInt32Index(t.vertex2, builder.TriangleListOffset, out int v2) &&
                        RenderWareTriangleHelpers.TryToInt32Index(t.vertex3, builder.TriangleListOffset, out int v3))
                    {
                        model.triangleList.Add(new PickingTriangle(t.materialIndex, v1, v2, v3));
                    }
                }
            }

            if (indexList.Count - previousIndexCount > 0)
            {
                subsetList.Add(RenderWareSubSetFactory.CreateSubSet(
                    previousIndexCount,
                    indexList.Count - previousIndexCount,
                    materialList[i],
                    builder.TextureProvider,
                    modulateMaterialColor: true,
                    requireTextureForColor: true,
                    enablePrelight,
                    enableLights,
                    useMaterialSurfaceMultipliers: false,
                    includeLightmap: false));
            }

            previousIndexCount = indexList.Count;
        }

        builder.TriangleListOffset += vertexCount;

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            model.vertexListG,
            vertexStart,
            model.vertexListG.Count - vertexStart,
            triangleStart,
            model.triangleList.Count - triangleStart);

        ReadOnlySpan<int> indices = CollectionsMarshal.AsSpan(indexList);
        if (subsetList.Count > 0 && vertices != null && vertices.Length > 0 && !indices.IsEmpty)
            model.AddToMeshList(SharpMesh.Create(device, vertices.AsSpan(), indices, subsetList), bounds);
        else
            model.AddToMeshList(null, bounds);
    }

    internal static void AddGeometry(
        RenderWareGeometryBuilder builder,
        SharpDevice device,
        Geometry_000F g,
        Matrix transformMatrix)
    {
        if (g?.geometryStruct == null)
            return;

        Material_0007[] materialArray = g.materialList?.materialList;

        if ((g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYNATIVE) != 0)
        {
            List<Material_0007> nativeMaterials = materialArray != null
                ? new List<Material_0007>(materialArray)
                : new List<Material_0007>();
            builder.AddNativeData(device, g.geometryExtension, nativeMaterials, transformMatrix, g);
            return;
        }

        var model = builder.Model;
        int materialCount = materialArray?.Length ?? 0;
        int vertexStart = model.vertexListG.Count;
        int triangleStart = model.triangleList.Count;

        model.vertexAmount += (uint)g.geometryStruct.numVertices;
        model.triangleAmount += (uint)g.geometryStruct.numTriangles;

        VertexColoredTexturedNormalized[] vertices = null;
        int vertexCount;
        if (device != null)
        {
            vertices = RenderWareVertexBuilder.BuildGeometryVertices(g.geometryStruct, transformMatrix, model.vertexListG);
            vertexCount = vertices.Length;
        }
        else
        {
            vertexCount = RenderWareVertexBuilder.AppendGeometryVertexPositions(g.geometryStruct, transformMatrix, model.vertexListG);
        }

        List<BinMesh>[] binMeshesByMaterial = RenderWareBinMeshPlanner.CollectBinMeshesByMaterial(g.geometryExtension, materialCount, out bool hasBinMeshes);
        bool isTriStrip = (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTRISTRIP) != 0;

        if (device == null)
        {
            if (hasBinMeshes)
            {
                RenderWareBinMeshPlanner.EstimateBinMeshCapacities(
                    binMeshesByMaterial,
                    materialCount,
                    isTriStrip,
                    out _,
                    out int estimatedTriangles,
                    out _);
                if (estimatedTriangles > 0)
                    model.triangleList.EnsureCapacity(triangleStart + estimatedTriangles);

                for (int i = 0; i < materialCount; i++)
                {
                    RenderWareTriangleHelpers.AppendBinMeshIndices(
                        indexList: null,
                        model.triangleList,
                        subsetStartIndex: 0,
                        binMeshesByMaterial[i],
                        isTriStrip,
                        materialIndex: i,
                        triangleListOffset: builder.TriangleListOffset);
                }
            }
            else
            {
                List<Triangle>[] trianglesByMaterial = RenderWareTriangleHelpers.GroupTrianglesByMaterial(g.geometryStruct.triangles, materialCount);
                RenderWareBinMeshPlanner.EstimateGroupedTriangleCapacities(
                    trianglesByMaterial,
                    materialCount,
                    out int estimatedTriangles,
                    out _);
                if (estimatedTriangles > 0)
                    model.triangleList.EnsureCapacity(triangleStart + estimatedTriangles);

                for (int i = 0; i < materialCount; i++)
                {
                    List<Triangle> materialTriangles = trianglesByMaterial[i];
                    if (materialTriangles == null)
                        continue;

                    for (int j = 0; j < materialTriangles.Count; j++)
                    {
                        Triangle t = materialTriangles[j];
                        if (RenderWareTriangleHelpers.TryToInt32Index(t.vertex1, builder.TriangleListOffset, out int v1) &&
                            RenderWareTriangleHelpers.TryToInt32Index(t.vertex2, builder.TriangleListOffset, out int v2) &&
                            RenderWareTriangleHelpers.TryToInt32Index(t.vertex3, builder.TriangleListOffset, out int v3))
                        {
                            model.triangleList.Add(new PickingTriangle(0, v1, v2, v3));
                        }
                    }
                }
            }

            builder.TriangleListOffset += vertexCount;

            RenderWareModelFile.AtomicBounds headlessBounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                vertexStart,
                model.vertexListG.Count - vertexStart,
                triangleStart,
                model.triangleList.Count - triangleStart);
            model.AddToMeshList(null, headlessBounds);
            return;
        }

        bool hasLightmapCoordinates = g.geometryStruct.textCoords2 != null && g.geometryStruct.textCoords2.Length == vertexCount;
        bool modulateMaterialColor = (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0;
        bool enablePrelight = (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0;
        bool enableLights = (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0;

        int previousIndexCount = 0;
        List<Triangle>[] nonBinMeshTriangles = !hasBinMeshes
            ? RenderWareTriangleHelpers.GroupTrianglesByMaterial(g.geometryStruct.triangles, materialCount)
            : null;

        int estimatedIndexCount;
        int estimatedTriangleCount;
        int estimatedSubsetCount;
        if (hasBinMeshes)
        {
            RenderWareBinMeshPlanner.EstimateBinMeshCapacities(
                binMeshesByMaterial,
                materialCount,
                isTriStrip,
                out estimatedIndexCount,
                out estimatedTriangleCount,
                out estimatedSubsetCount);
        }
        else
        {
            RenderWareBinMeshPlanner.EstimateGroupedTriangleCapacities(
                nonBinMeshTriangles,
                materialCount,
                out estimatedTriangleCount,
                out estimatedSubsetCount);
            estimatedIndexCount = estimatedTriangleCount * 3;
        }

        List<SharpSubSet> subsetList = new List<SharpSubSet>(estimatedSubsetCount);
        List<int> indexList = new List<int>(estimatedIndexCount);
        if (estimatedTriangleCount > 0)
            model.triangleList.EnsureCapacity(triangleStart + estimatedTriangleCount);

        for (int i = 0; i < materialCount; i++)
        {
            if (hasBinMeshes)
            {
                RenderWareTriangleHelpers.AppendBinMeshIndices(
                    indexList,
                    model.triangleList,
                    previousIndexCount,
                    binMeshesByMaterial[i],
                    isTriStrip,
                    materialIndex: i,
                    triangleListOffset: builder.TriangleListOffset);
            }
            else
            {
                List<Triangle> materialTriangles = nonBinMeshTriangles[i];
                if (materialTriangles != null)
                {
                    for (int j = 0; j < materialTriangles.Count; j++)
                    {
                        Triangle t = materialTriangles[j];
                        indexList.Add(t.vertex1);
                        indexList.Add(t.vertex2);
                        indexList.Add(t.vertex3);
                    }
                }
            }

            if (indexList.Count - previousIndexCount > 0)
            {
                subsetList.Add(RenderWareSubSetFactory.CreateSubSet(
                    previousIndexCount,
                    indexList.Count - previousIndexCount,
                    materialArray[i],
                    builder.TextureProvider,
                    modulateMaterialColor,
                    requireTextureForColor: false,
                    enablePrelight,
                    enableLights,
                    useMaterialSurfaceMultipliers: true,
                    includeLightmap: true,
                    hasLightmapCoordinates));
            }

            previousIndexCount = indexList.Count;
        }

        ReadOnlySpan<int> indices = CollectionsMarshal.AsSpan(indexList);
        if (!hasBinMeshes)
            RenderWareTriangleHelpers.AppendFilteredTriangleList(model.triangleList, indices, offset: builder.TriangleListOffset);

        builder.TriangleListOffset += vertexCount;

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            model.vertexListG,
            vertexStart,
            model.vertexListG.Count - vertexStart,
            triangleStart,
            model.triangleList.Count - triangleStart);

        if (subsetList.Count > 0 && vertices != null && vertices.Length > 0 && !indices.IsEmpty)
        {
            model.AddToMeshList(SharpMesh.Create(
                device,
                vertices.AsSpan(),
                indices,
                subsetList,
                RenderWareBinMeshPlanner.SelectGeometryTopology(hasBinMeshes, isTriStrip)), bounds);
        }
        else
            model.AddToMeshList(null, bounds);
    }
}
