using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace IndustrialPark;

/// <summary>
/// Assembles non-native RenderWare atomic sector and clump geometry vertex, index, and subset buffers.
/// </summary>
internal static class RenderWareGeometryMeshAssembler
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
        int vertexStart = model.vertexListG.Count;
        int triangleStart = model.triangleList.Count;

        VertexColoredTexturedNormalized[] vertices = null;
        int vertexCount;
        if (device != null)
        {
            vertices = BuildAtomicVertices(atomicSector.atomicSectorStruct, model.vertexListG);
            vertexCount = vertices.Length;
        }
        else
        {
            Vertex3[] vertexArray = atomicSector.atomicSectorStruct.vertexArray;
            vertexCount = vertexArray?.Length ?? 0;
            if (vertexCount > 0)
            {
                model.vertexListG.EnsureCapacity(vertexStart + vertexCount);
                for (int i = 0; i < vertexCount; i++)
                {
                    Vertex3 v = vertexArray[i];
                    model.vertexListG.Add(new Vector3(v.X, v.Y, v.Z));
                }
            }
        }

        List<SharpSubSet> subsetList = new List<SharpSubSet>();
        List<int> indexList = new List<int>();
        int previousIndexCount = 0;
        List<Triangle>[] trianglesByMaterial = RenderWareTriangleHelpers.GroupTrianglesByMaterial(
            atomicSector.atomicSectorStruct.triangleArray,
            materialList.Count);
        bool enablePrelight = world?.worldStruct != null && (world.worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0;
        bool enableLights = world?.worldStruct != null && (world.worldStruct.worldFlags & WorldFlags.UseLighting) != 0;

        for (int i = 0; i < materialList.Count; i++)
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

        if (device != null && subsetList.Count > 0 && vertices != null && vertices.Length > 0 && indexList.Count > 0)
            model.AddToMeshList(SharpMesh.Create(device, vertices, indexList.ToArray(), subsetList), bounds);
        else
            model.AddToMeshList(null, bounds);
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

    internal static VertexColoredTexturedNormalized[] BuildGeometryVertices(
        GeometryStruct_0001 geometryStruct,
        Matrix transformMatrix,
        List<Vector3> vertexListG)
    {
        Vertex3[] rawVertices = geometryStruct.morphTargets != null &&
            geometryStruct.morphTargets.Length > 0 &&
            geometryStruct.morphTargets[0].hasVertices != 0
            ? geometryStruct.morphTargets[0].vertices
            : null;
        int vertexCount = rawVertices?.Length ?? 0;
        if (vertexCount == 0)
            return Array.Empty<VertexColoredTexturedNormalized>();

        Vertex3[] normals = geometryStruct.morphTargets[0].hasNormals != 0
            ? geometryStruct.morphTargets[0].normals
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

        vertexListG.EnsureCapacity(vertexListG.Count + vertexCount);
        VertexColoredTexturedNormalized[] vertices = new VertexColoredTexturedNormalized[vertexCount];

        for (int i = 0; i < vertexCount; i++)
        {
            Vertex3 v = rawVertices[i];
            Vector3 pos = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
            vertexListG.Add(pos);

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
            vertices = BuildGeometryVertices(g.geometryStruct, transformMatrix, model.vertexListG);
            vertexCount = vertices.Length;
        }
        else
        {
            Vertex3[] rawVertices = g.geometryStruct.morphTargets != null &&
                g.geometryStruct.morphTargets.Length > 0 &&
                g.geometryStruct.morphTargets[0].hasVertices != 0
                ? g.geometryStruct.morphTargets[0].vertices
                : null;
            vertexCount = rawVertices?.Length ?? 0;
            if (vertexCount > 0)
            {
                model.vertexListG.EnsureCapacity(vertexStart + vertexCount);
                for (int i = 0; i < vertexCount; i++)
                {
                    Vertex3 v = rawVertices[i];
                    model.vertexListG.Add(Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix));
                }
            }
        }

        List<BinMesh>[] binMeshesByMaterial = CollectBinMeshesByMaterial(g.geometryExtension, materialCount, out bool hasBinMeshes);
        bool isTriStrip = (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTRISTRIP) != 0;

        if (device == null)
        {
            if (hasBinMeshes)
            {
                EstimateBinMeshCapacities(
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
                EstimateGroupedTriangleCapacities(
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
            EstimateBinMeshCapacities(
                binMeshesByMaterial,
                materialCount,
                isTriStrip,
                out estimatedIndexCount,
                out estimatedTriangleCount,
                out estimatedSubsetCount);
        }
        else
        {
            EstimateGroupedTriangleCapacities(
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
                SelectGeometryTopology(hasBinMeshes, isTriStrip)), bounds);
        }
        else
            model.AddToMeshList(null, bounds);
    }

    private static void EstimateBinMeshCapacities(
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

    private static void EstimateGroupedTriangleCapacities(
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
