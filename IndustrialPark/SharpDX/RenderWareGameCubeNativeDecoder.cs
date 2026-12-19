using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

/// <summary>
/// Decodes GameCube RenderWare native geometry data for GPU and headless renderer paths
/// using the shared <see cref="GameCubeNativeDataDecoder"/>.
/// </summary>
internal static class RenderWareGameCubeNativeDecoder
{
    internal static List<VertexColoredTexturedNormalized> DecodeGameCubeNativeVertices(
        NativeDataGC n,
        Matrix transformMatrix,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset,
        out List<(int MaterialIndex, int StartIndex, int VertexCount)> subsets,
        out bool hasLightmapCoords)
    {
        GameCubeAttributeTable table = GameCubeNativeDataDecoder.ExtractAttributes(n);
        GameCubeGroupedStrips grouped = GameCubeNativeDataDecoder.GroupStripsByMaterial(n);
        return DecodeGameCubeNativeVerticesCore(
            in table,
            in grouped,
            transformMatrix,
            vertexListG,
            triangleList,
            ref triangleListOffset,
            out subsets,
            out hasLightmapCoords);
    }

    internal static void AddGameCubeNativeData(
        RenderWareGeometryBuilder builder,
        SharpDevice device,
        Extension_0003 extension,
        List<Material_0007> materialStream,
        Matrix transformMatrix,
        NativeDataGC n,
        RWSection geo)
    {
        var model = builder.Model;
        int vertexStart = model.vertexListG.Count;
        int triangleStart = model.triangleList.Count;

        GameCubeAttributeTable table = GameCubeNativeDataDecoder.ExtractAttributes(n);
        GameCubeGroupedStrips grouped = GameCubeNativeDataDecoder.GroupStripsByMaterial(n);

        if (device == null)
        {
            int headlessOffset = builder.TriangleListOffset;
            DecodeGameCubeHeadlessPositions(
                in table,
                in grouped,
                transformMatrix,
                materialStream,
                model.vertexListG,
                model.triangleList,
                ref headlessOffset);
            builder.TriangleListOffset = headlessOffset;

            RenderWareModelFile.AtomicBounds headlessBounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                vertexStart,
                model.vertexListG.Count - vertexStart,
                triangleStart,
                model.triangleList.Count - triangleStart);
            model.AddToMeshList(null, headlessBounds);
            return;
        }

        var (useLights, usePrelight, modulateMaterialColor) = RenderWareSubSetFactory.GetRenderFlags(geo);

        int triangleListOffset = builder.TriangleListOffset;
        List<VertexColoredTexturedNormalized> vertexList = DecodeGameCubeNativeVerticesCore(
            in table,
            in grouped,
            transformMatrix,
            model.vertexListG,
            model.triangleList,
            ref triangleListOffset,
            out List<(int MaterialIndex, int StartIndex, int VertexCount)> subsets,
            out bool hasLightmapCoords);
        builder.TriangleListOffset = triangleListOffset;

        List<SharpSubSet> subSetList = new List<SharpSubSet>(subsets.Count);
        for (int i = 0; i < subsets.Count; i++)
        {
            var (materialIndex, subsetStartIndex, subsetVertexCount) = subsets[i];
            Material_0007 material = RenderWareTriangleHelpers.GetMaterialAt(materialStream, materialIndex, "GameCube native data");
            subSetList.Add(RenderWareSubSetFactory.CreateSubSet(
                subsetStartIndex,
                subsetVertexCount,
                material,
                builder.TextureProvider,
                modulateMaterialColor,
                requireTextureForColor: geo is World_000B,
                enablePrelight: usePrelight,
                enableLights: useLights,
                useMaterialSurfaceMultipliers: true,
                includeLightmap: true,
                hasLightmapCoordinates: hasLightmapCoords));
        }

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            model.vertexListG,
            vertexStart,
            model.vertexListG.Count - vertexStart,
            triangleStart,
            model.triangleList.Count - triangleStart);

        if (vertexList.Count > 0)
            model.AddToMeshList(SharpMesh.Create(device, vertexList.ToArray(), subSetList), bounds);
        else
            model.AddToMeshList(null, bounds);
    }

    private static Vector3[] TransformPositions(List<Vertex3> rawPositions, Matrix transformMatrix)
    {
        if (rawPositions == null || rawPositions.Count == 0)
            return Array.Empty<Vector3>();

        Vector3[] transformed = new Vector3[rawPositions.Count];
        for (int i = 0; i < transformed.Length; i++)
        {
            Vertex3 v = rawPositions[i];
            transformed[i] = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
        }

        return transformed;
    }

    private static Vector3[] TransformNormals(List<Vertex3> rawNormals, Matrix transformMatrix)
    {
        if (rawNormals == null || rawNormals.Count == 0)
            return Array.Empty<Vector3>();

        Vector3[] transformed = new Vector3[rawNormals.Count];
        for (int i = 0; i < transformed.Length; i++)
        {
            Vertex3 v = rawNormals[i];
            transformed[i] = RenderWareTriangleHelpers.TransformNormal(new Vector3(v.X, v.Y, v.Z), transformMatrix);
        }

        return transformed;
    }

    private static List<VertexColoredTexturedNormalized> DecodeGameCubeNativeVerticesCore(
        in GameCubeAttributeTable table,
        in GameCubeGroupedStrips grouped,
        Matrix transformMatrix,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset,
        out List<(int MaterialIndex, int StartIndex, int VertexCount)> subsets,
        out bool hasLightmapCoords)
    {
        int vertexStart = vertexListG.Count;
        VertexAttribute[] attributes = table.Attributes;
        Vector3[] transformedPositions = TransformPositions(table.Positions, transformMatrix);
        Vector3[] transformedNormals = TransformNormals(table.Normals, transformMatrix);
        List<RenderWareFile.Color> colorList = table.Colors;
        List<Vertex2> textCoordList = table.TexCoords0;
        List<Vertex2> lightmapCoordList = table.TexCoords1;

        List<VertexColoredTexturedNormalized> vertexList = new(grouped.EstimatedVertexCount);
        subsets = new List<(int MaterialIndex, int StartIndex, int VertexCount)>(grouped.MaterialOrder.Count);
        List<VertexColoredTexturedNormalized> stripVertices = new();
        hasLightmapCoords = table.HasLightmapCoords;
        int triangleIndexOffset = triangleListOffset - vertexStart;

        if (grouped.EstimatedVertexCount > 0)
            vertexListG.EnsureCapacity(vertexStart + grouped.EstimatedVertexCount);

        foreach (int materialIndex in grouped.MaterialOrder)
        {
            int subsetStartIndex = vertexList.Count;
            List<TriangleStrip> materialStrips = grouped.StripsByMaterial[materialIndex];

            for (int s = 0; s < materialStrips.Count; s++)
            {
                TriangleStrip tl = materialStrips[s];
                if (tl?.indices == null || tl.indices.Count == 0)
                    continue;

                stripVertices.Clear();
                if (tl.indices.Count > stripVertices.Capacity)
                    stripVertices.Capacity = tl.indices.Count;

                for (int idx = 0; idx < tl.indices.Count; idx++)
                {
                    ushort[] objectList = tl.indices[idx];
                    Vector3 position = Vector3.Zero;
                    SharpDX.Color color = new SharpDX.Color(255, 255, 255, 255);
                    Vector2 textureCoordinate = Vector2.Zero;
                    Vector2 lightmapCoordinate = Vector2.Zero;
                    Vector3 normal = Vector3.Zero;

                    if (objectList != null && attributes != null)
                    {
                        int slotCount = Math.Min(objectList.Length, attributes.Length);
                        for (int j = 0; j < slotCount; j++)
                        {
                            VertexAttribute attribute = attributes[j];
                            if (attribute == null)
                                continue;

                            int entryIndex = objectList[j];
                            switch (attribute.attr)
                            {
                                case rwGCNVertexAttribute.rwGCNVA_POS:
                                    if ((uint)entryIndex < (uint)transformedPositions.Length)
                                        position = transformedPositions[entryIndex];
                                    break;
                                case rwGCNVertexAttribute.rwGCNVA_CLR0:
                                    if (colorList != null && (uint)entryIndex < (uint)colorList.Count)
                                    {
                                        RenderWareFile.Color c = colorList[entryIndex];
                                        color = new SharpDX.Color(c.R, c.G, c.B, c.A);
                                    }
                                    break;
                                case rwGCNVertexAttribute.rwGCNVA_TEX0:
                                    if (textCoordList != null && (uint)entryIndex < (uint)textCoordList.Count)
                                    {
                                        Vertex2 tc = textCoordList[entryIndex];
                                        textureCoordinate = new Vector2(tc.X, tc.Y);
                                    }
                                    break;
                                case rwGCNVertexAttribute.rwGCNVA_TEX1:
                                    if (lightmapCoordList != null && (uint)entryIndex < (uint)lightmapCoordList.Count)
                                    {
                                        Vertex2 lc = lightmapCoordList[entryIndex];
                                        lightmapCoordinate = new Vector2(lc.X, lc.Y);
                                    }
                                    break;
                                case rwGCNVertexAttribute.rwGCNVA_NRM:
                                    if ((uint)entryIndex < (uint)transformedNormals.Length)
                                        normal = transformedNormals[entryIndex];
                                    break;
                            }
                        }
                    }

                    if (!hasLightmapCoords)
                        lightmapCoordinate = textureCoordinate;

                    stripVertices.Add(new VertexColoredTexturedNormalized(position, textureCoordinate, color, normal, lightmapCoordinate));
                }

                RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(vertexList, subsetStartIndex, stripVertices);
            }

            int subsetVertexCount = vertexList.Count - subsetStartIndex;
            if (subsetVertexCount == 0)
                continue;

            for (int v = subsetStartIndex; v < vertexList.Count; v++)
                vertexListG.Add((Vector3)vertexList[v].Position);

            RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
                triangleList,
                vertexListG,
                vertexStart + subsetStartIndex,
                subsetVertexCount,
                triangleIndexOffset,
                materialIndex: materialIndex);

            subsets.Add((materialIndex, subsetStartIndex, subsetVertexCount));
        }

        if (vertexList.Count > 0)
            triangleListOffset += vertexList.Count;

        return vertexList;
    }

    private static void DecodeGameCubeHeadlessPositions(
        in GameCubeAttributeTable table,
        in GameCubeGroupedStrips grouped,
        Matrix transformMatrix,
        List<Material_0007> materialStream,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset)
    {
        int vertexStart = vertexListG.Count;
        VertexAttribute[] attributes = table.Attributes;
        Vector3[] transformedPositions = TransformPositions(table.Positions, transformMatrix);

        if (grouped.EstimatedVertexCount > 0)
            vertexListG.EnsureCapacity(vertexStart + grouped.EstimatedVertexCount);

        List<Vector3> stripPositions = new();
        int triangleIndexOffset = triangleListOffset - vertexStart;
        bool useSinglePosSlot = table.PositionSlotCount == 1;
        int singlePosAttrIndex = table.PositionSlot;

        foreach (int materialIndex in grouped.MaterialOrder)
        {
            int subsetVertexStart = vertexListG.Count;
            List<TriangleStrip> materialStrips = grouped.StripsByMaterial[materialIndex];

            for (int s = 0; s < materialStrips.Count; s++)
            {
                TriangleStrip tl = materialStrips[s];
                if (tl?.indices == null || tl.indices.Count == 0)
                    continue;

                stripPositions.Clear();
                if (tl.indices.Count > stripPositions.Capacity)
                    stripPositions.Capacity = tl.indices.Count;

                for (int idx = 0; idx < tl.indices.Count; idx++)
                {
                    ushort[] objectList = tl.indices[idx];
                    Vector3 position = Vector3.Zero;

                    if (objectList != null && transformedPositions.Length > 0)
                    {
                        if (useSinglePosSlot)
                        {
                            if ((uint)singlePosAttrIndex < (uint)objectList.Length)
                            {
                                int posIndex = objectList[singlePosAttrIndex];
                                if ((uint)posIndex < (uint)transformedPositions.Length)
                                    position = transformedPositions[posIndex];
                            }
                        }
                        else if (attributes != null)
                        {
                            int slotCount = Math.Min(objectList.Length, attributes.Length);
                            for (int j = 0; j < slotCount; j++)
                            {
                                VertexAttribute attribute = attributes[j];
                                if (attribute != null && attribute.attr == rwGCNVertexAttribute.rwGCNVA_POS)
                                {
                                    int posIndex = objectList[j];
                                    if ((uint)posIndex < (uint)transformedPositions.Length)
                                        position = transformedPositions[posIndex];
                                }
                            }
                        }
                    }

                    stripPositions.Add(position);
                }

                RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(vertexListG, subsetVertexStart, stripPositions);
            }

            int subsetVertexCount = vertexListG.Count - subsetVertexStart;
            if (subsetVertexCount == 0)
                continue;

            RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
                triangleList,
                vertexListG,
                subsetVertexStart,
                subsetVertexCount,
                triangleIndexOffset,
                materialIndex: materialIndex);

            RenderWareTriangleHelpers.GetMaterialAt(materialStream, materialIndex, "GameCube native data");
        }

        int totalVertexCount = vertexListG.Count - vertexStart;
        if (totalVertexCount > 0)
            triangleListOffset += totalVertexCount;
    }
}
