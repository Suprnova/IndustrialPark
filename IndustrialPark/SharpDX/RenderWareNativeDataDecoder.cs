using IndustrialPark.Assets.Colors;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark;

/// <summary>
/// Decodes GameCube and PS2 RenderWare native geometry data into GPU meshes and subsets.
/// </summary>
internal sealed class RenderWareNativeDataDecoder
{
    private readonly RenderWareGeometryBuilder _builder;

    public RenderWareNativeDataDecoder(RenderWareGeometryBuilder builder)
    {
        _builder = builder;
    }

    public void AddNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, RWSection geo)
    {
        _builder.Model.isNativeData = true;
        NativeDataGC n = null;
        NativeDataPS2 nativeps2 = null;

        foreach (RWSection rw in extension.extensionSectionList)
        {
            if (rw is BinMeshPLG_050E binmesh)
            {
                if (binmesh.numMeshes == 0)
                {
                    var model = _builder.Model;
                    RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
                        model.vertexListG,
                        model.vertexListG.Count,
                        0,
                        model.triangleList.Count,
                        0);
                    model.AddToMeshList(null, bounds);
                    return;
                }
            }
            if (rw is NativeDataPLG_0510 native)
            {
                if (native.nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                    n = native.nativeDataStruct.nativeData;
                else if (native.nativeDataStruct.nativeDataType == NativeDataType.PS2)
                    nativeps2 = native.nativeDataStruct.nativeDataPs2;
                break;
            }
        }

        if (n != null)
            AddGameCubeNativeData(device, extension, materialStream, transformMatrix, n, geo);
        else if (nativeps2 != null)
            AddPS2NativeData(device, extension, materialStream, transformMatrix, nativeps2, geo);
        else
            throw new InvalidDataException("RenderWare native data section did not contain supported GameCube or PS2 native geometry data.");
    }

    internal static List<VertexColoredTexturedNormalized> DecodePS2NativeGeometry(
        NativeDataPS2 nativeps2,
        Matrix transformMatrix,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset)
    {
        int vertexStart = vertexListG.Count;

        List<Vertex3> vertexList1 = nativeps2.GetLinearVerticesList();
        List<Vertex3> normalList = nativeps2.GetLinearNormalsList();
        List<RenderWareFile.Color> colorList = nativeps2.GetLinearColorList();
        List<Vertex2> textCoordList = nativeps2.GetLinearTexCoordsList();
        List<Vertex4> vec4vertices = nativeps2.GetLinearVerticesFlagList();

        List<VertexColoredTexturedNormalized> vertexList = new List<VertexColoredTexturedNormalized>();

        if (vec4vertices.Count == 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                Vector3 position = Vector3.TransformCoordinate(new Vector3(vertexList1[i].X, vertexList1[i].Y, vertexList1[i].Z), transformMatrix);
                SharpDX.Color color = i < colorList.Count
                    ? new SharpDX.Color(colorList[i].R, colorList[i].G, colorList[i].B, colorList[i].A)
                    : new SharpDX.Color(255, 255, 255, 255);
                Vector2 texcoord = i < textCoordList.Count
                    ? new Vector2(textCoordList[i].X, textCoordList[i].Y)
                    : Vector2.Zero;
                Vector3 normal = i < normalList.Count
                    ? RenderWareTriangleHelpers.TransformNormal(new Vector3(normalList[i].X, normalList[i].Y, normalList[i].Z), transformMatrix)
                    : Vector3.Zero;

                vertexList.Add(new VertexColoredTexturedNormalized(position, texcoord, color, normal, texcoord));
            }
        }
        else
        {
            for (int i = 0; i < vec4vertices.Count; i++)
            {
                Vector3 position = Vector3.TransformCoordinate(new Vector3(vec4vertices[i].X, vec4vertices[i].Y, vec4vertices[i].Z), transformMatrix);
                SharpDX.Color color = i < colorList.Count
                    ? new SharpDX.Color(colorList[i].R * 2, colorList[i].G * 2, colorList[i].B * 2, colorList[i].A * 2)
                    : new SharpDX.Color(255, 255, 255, 255);
                Vector2 texcoord = i < textCoordList.Count
                    ? new Vector2(textCoordList[i].X, textCoordList[i].Y)
                    : Vector2.Zero;
                Vector3 normal = i < normalList.Count
                    ? RenderWareTriangleHelpers.TransformNormal(new Vector3(normalList[i].X, normalList[i].Y, normalList[i].Z), transformMatrix)
                    : Vector3.Zero;

                if ((vec4vertices[i].W & 0xffff) == 0x8000 && vertexList.Count != 0)
                {
                    VertexColoredTexturedNormalized last = vertexList[^1];
                    vertexList.Add(last);
                    vertexList.Add(last);
                }

                vertexList.Add(new VertexColoredTexturedNormalized(position, texcoord, color, normal, texcoord));
            }
        }

        for (int v = 0; v < vertexList.Count; v++)
            vertexListG.Add((Vector3)vertexList[v].Position);

        if (vertexList.Count > 0)
        {
            int triangleIndexOffset = triangleListOffset - vertexStart;
            RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
                triangleList,
                vertexListG,
                vertexStart,
                vertexList.Count,
                triangleIndexOffset);

            triangleListOffset += vertexList.Count;
        }

        return vertexList;
    }

    public void AddPS2NativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataPS2 nativeps2, RWSection geo)
    {
        Material_0007 material = RenderWareTriangleHelpers.GetMaterialAt(materialStream, 0, "PS2 native data");
        var model = _builder.Model;
        int vertexStart = model.vertexListG.Count;
        int triangleStart = model.triangleList.Count;

        bool useLights = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.UseLighting) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0;
        bool usePrelight = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0;
        bool modulateMaterialColor = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.ModulateMaterialColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0;

        int triangleListOffset = _builder.TriangleListOffset;
        List<VertexColoredTexturedNormalized> vertexList = DecodePS2NativeGeometry(
            nativeps2,
            transformMatrix,
            model.vertexListG,
            model.triangleList,
            ref triangleListOffset);
        _builder.TriangleListOffset = triangleListOffset;

        int previousAmount = 0;
        List<SharpSubSet> subSetList = new List<SharpSubSet>();

        var (dualTexture, jspDualTexture) = RenderWareTriangleHelpers.GetDualTextureEffects(material);
        subSetList.Add(new SharpSubSet(
            previousAmount,
            vertexList.Count - previousAmount,
            _builder.TextureProvider?.GetTextureFromDictionary(material),
            modulateMaterialColor && material != null && (geo is not World_000B || material.texture != null) ? ((AssetColor)material.materialStruct.color).ToVector4() : Vector4.One,
            material?.texture?.DiffuseTextureName ?? RenderWareGeometryBuilder.DefaultTexture,
            material?.materialStruct.diffuse ?? 1f,
            material?.materialStruct.ambient ?? 1f,
            usePrelight,
            useLights)
        {
            DualTextureEffect = dualTexture,
            JspDualTextureEffect = jspDualTexture,
            DualTextureMap = _builder.TryResolveSecondaryTexture(dualTexture),
            JspDualTextureMap = _builder.TryResolveSecondaryTexture(jspDualTexture)
        });

        if (device != null && vertexList.Count > 0)
        {
            RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                vertexStart,
                model.vertexListG.Count - vertexStart,
                triangleStart,
                model.triangleList.Count - triangleStart);
            model.AddToMeshList(SharpMesh.Create(device, vertexList.ToArray(), subSetList), bounds);
        }
        else
        {
            RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                vertexStart,
                model.vertexListG.Count - vertexStart,
                triangleStart,
                model.triangleList.Count - triangleStart);
            model.AddToMeshList(null, bounds);
        }
    }

    private static List<T> CombineAttributeEntries<T>(List<T> existing, List<T> incoming, ref bool copied)
    {
        if (incoming == null || incoming.Count == 0)
            return existing;

        if (existing == null)
            return incoming;

        if (!copied)
        {
            var combined = new List<T>(existing.Count + incoming.Count);
            combined.AddRange(existing);
            existing = combined;
            copied = true;
        }

        existing.AddRange(incoming);
        return existing;
    }

    private static (Dictionary<int, List<TriangleStrip>> StripsByMaterial, List<int> MaterialOrder, int EstimatedVertexCount) GroupGameCubeStrips(NativeDataGC n)
    {
        var stripsByMaterial = new Dictionary<int, List<TriangleStrip>>();
        var materialOrder = new List<int>();
        int estimatedVertexCount = 0;

        foreach (TriangleDeclaration td in n.displayList)
        {
            if (td.strips == null || td.strips.Count == 0)
                continue;

            if (!stripsByMaterial.TryGetValue(td.MaterialIndex, out List<TriangleStrip> materialStrips))
            {
                materialStrips = new List<TriangleStrip>(td.strips.Count);
                stripsByMaterial[td.MaterialIndex] = materialStrips;
                materialOrder.Add(td.MaterialIndex);
            }

            for (int s = 0; s < td.strips.Count; s++)
            {
                TriangleStrip strip = td.strips[s];
                materialStrips.Add(strip);
                if (strip.indices != null)
                    estimatedVertexCount += strip.indices.Count + 3;
            }
        }

        return (stripsByMaterial, materialOrder, estimatedVertexCount);
    }

    internal static List<VertexColoredTexturedNormalized> DecodeGameCubeNativeVertices(
        NativeDataGC n,
        Matrix transformMatrix,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset,
        out List<(int MaterialIndex, int StartIndex, int VertexCount)> subsets,
        out bool hasLightmapCoords)
    {
        int vertexStart = vertexListG.Count;

        List<Vertex3> rawPositions = null;
        List<Vertex3> rawNormals = null;
        List<RenderWareFile.Color> colorList = null;
        List<Vertex2> textCoordList = null;
        List<Vertex2> lightmapCoordList = null;

        bool copiedPositions = false;
        bool copiedNormals = false;
        bool copiedColors = false;
        bool copiedTexCoords = false;
        bool copiedLightmapCoords = false;

        foreach (VertexAttribute d in n.attr)
        {
            switch (d.attr)
            {
                case rwGCNVertexAttribute.rwGCNVA_POS:
                    rawPositions = CombineAttributeEntries(rawPositions, ((VertexAttribute<Vertex3>)d).entries, ref copiedPositions);
                    break;
                case rwGCNVertexAttribute.rwGCNVA_NRM:
                    rawNormals = CombineAttributeEntries(rawNormals, ((VertexAttribute<Vertex3>)d).entries, ref copiedNormals);
                    break;
                case rwGCNVertexAttribute.rwGCNVA_CLR0:
                    colorList = CombineAttributeEntries(colorList, ((VertexAttribute<RenderWareFile.Color>)d).entries, ref copiedColors);
                    break;
                case rwGCNVertexAttribute.rwGCNVA_TEX0:
                    textCoordList = CombineAttributeEntries(textCoordList, ((VertexAttribute<Vertex2>)d).entries, ref copiedTexCoords);
                    break;
                case rwGCNVertexAttribute.rwGCNVA_TEX1:
                    lightmapCoordList = CombineAttributeEntries(lightmapCoordList, ((VertexAttribute<Vertex2>)d).entries, ref copiedLightmapCoords);
                    break;
            }
        }

        Vector3[] transformedPositions = rawPositions != null && rawPositions.Count > 0
            ? new Vector3[rawPositions.Count]
            : Array.Empty<Vector3>();
        for (int i = 0; i < transformedPositions.Length; i++)
        {
            Vertex3 v = rawPositions[i];
            transformedPositions[i] = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
        }

        Vector3[] transformedNormals = rawNormals != null && rawNormals.Count > 0
            ? new Vector3[rawNormals.Count]
            : Array.Empty<Vector3>();
        for (int i = 0; i < transformedNormals.Length; i++)
        {
            Vertex3 v = rawNormals[i];
            transformedNormals[i] = RenderWareTriangleHelpers.TransformNormal(new Vector3(v.X, v.Y, v.Z), transformMatrix);
        }

        var (stripsByMaterial, materialOrder, estimatedVertexCount) = GroupGameCubeStrips(n);

        List<VertexColoredTexturedNormalized> vertexList = new(estimatedVertexCount);
        subsets = new List<(int MaterialIndex, int StartIndex, int VertexCount)>(materialOrder.Count);
        List<VertexColoredTexturedNormalized> stripVertices = new();
        hasLightmapCoords = lightmapCoordList != null && lightmapCoordList.Count > 0;
        int triangleIndexOffset = triangleListOffset - vertexStart;

        if (estimatedVertexCount > 0)
            vertexListG.EnsureCapacity(vertexStart + estimatedVertexCount);

        VertexAttribute[] attributes = n.attr;

        foreach (int materialIndex in materialOrder)
        {
            int subsetStartIndex = vertexList.Count;
            List<TriangleStrip> materialStrips = stripsByMaterial[materialIndex];

            for (int s = 0; s < materialStrips.Count; s++)
            {
                TriangleStrip tl = materialStrips[s];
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

                    for (int j = 0; j < objectList.Length; j++)
                    {
                        switch (attributes[j].attr)
                        {
                            case rwGCNVertexAttribute.rwGCNVA_POS:
                                position = transformedPositions[objectList[j]];
                                break;
                            case rwGCNVertexAttribute.rwGCNVA_CLR0:
                            {
                                RenderWareFile.Color c = colorList[objectList[j]];
                                color = new SharpDX.Color(c.R, c.G, c.B, c.A);
                                break;
                            }
                            case rwGCNVertexAttribute.rwGCNVA_TEX0:
                            {
                                Vertex2 tc = textCoordList[objectList[j]];
                                textureCoordinate = new Vector2(tc.X, tc.Y);
                                break;
                            }
                            case rwGCNVertexAttribute.rwGCNVA_TEX1:
                            {
                                Vertex2 lc = lightmapCoordList[objectList[j]];
                                lightmapCoordinate = new Vector2(lc.X, lc.Y);
                                break;
                            }
                            case rwGCNVertexAttribute.rwGCNVA_NRM:
                                normal = transformedNormals[objectList[j]];
                                break;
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

    public void AddGameCubeNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataGC n, RWSection geo)
    {
        var model = _builder.Model;
        int vertexStart = model.vertexListG.Count;
        int triangleStart = model.triangleList.Count;

        if (device == null)
        {
            List<Vertex3> rawPositions = null;
            bool copiedPositions = false;
            int singlePosAttrIndex = -1;
            int posAttrCount = 0;

            VertexAttribute[] attributes = n.attr;
            for (int a = 0; a < attributes.Length; a++)
            {
                if (attributes[a].attr == rwGCNVertexAttribute.rwGCNVA_POS)
                {
                    rawPositions = CombineAttributeEntries(rawPositions, ((VertexAttribute<Vertex3>)attributes[a]).entries, ref copiedPositions);
                    singlePosAttrIndex = a;
                    posAttrCount++;
                }
            }

            Vector3[] transformedPositions = rawPositions != null && rawPositions.Count > 0
                ? new Vector3[rawPositions.Count]
                : Array.Empty<Vector3>();
            for (int i = 0; i < transformedPositions.Length; i++)
            {
                Vertex3 v = rawPositions[i];
                transformedPositions[i] = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
            }

            var (stripsByMaterial, materialOrder, estimatedVertexCount) = GroupGameCubeStrips(n);
            if (estimatedVertexCount > 0)
                model.vertexListG.EnsureCapacity(vertexStart + estimatedVertexCount);

            List<Vector3> stripPositions = new();
            int triangleIndexOffset = _builder.TriangleListOffset - vertexStart;
            bool useSinglePosSlot = posAttrCount == 1;

            foreach (int materialIndex in materialOrder)
            {
                int subsetVertexStart = model.vertexListG.Count;
                List<TriangleStrip> materialStrips = stripsByMaterial[materialIndex];

                for (int s = 0; s < materialStrips.Count; s++)
                {
                    TriangleStrip tl = materialStrips[s];
                    stripPositions.Clear();
                    if (tl.indices.Count > stripPositions.Capacity)
                        stripPositions.Capacity = tl.indices.Count;

                    for (int idx = 0; idx < tl.indices.Count; idx++)
                    {
                        ushort[] objectList = tl.indices[idx];
                        Vector3 position = Vector3.Zero;

                        if (useSinglePosSlot)
                        {
                            if ((uint)singlePosAttrIndex < (uint)objectList.Length)
                                position = transformedPositions[objectList[singlePosAttrIndex]];
                        }
                        else
                        {
                            for (int j = 0; j < objectList.Length; j++)
                            {
                                if (attributes[j].attr == rwGCNVertexAttribute.rwGCNVA_POS)
                                    position = transformedPositions[objectList[j]];
                            }
                        }

                        stripPositions.Add(position);
                    }

                    RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(model.vertexListG, subsetVertexStart, stripPositions);
                }

                int subsetVertexCount = model.vertexListG.Count - subsetVertexStart;
                if (subsetVertexCount == 0)
                    continue;

                RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
                    model.triangleList,
                    model.vertexListG,
                    subsetVertexStart,
                    subsetVertexCount,
                    triangleIndexOffset,
                    materialIndex: materialIndex);

                RenderWareTriangleHelpers.GetMaterialAt(materialStream, materialIndex, "GameCube native data");
            }

            int totalVertexCount = model.vertexListG.Count - vertexStart;
            if (totalVertexCount > 0)
                _builder.TriangleListOffset += totalVertexCount;

            RenderWareModelFile.AtomicBounds headlessBounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                vertexStart,
                totalVertexCount,
                triangleStart,
                model.triangleList.Count - triangleStart);
            model.AddToMeshList(null, headlessBounds);
            return;
        }

        bool useLights = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.UseLighting) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0;
        bool usePrelight = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0;
        bool modulateMaterialColor = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.ModulateMaterialColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0;

        int triangleListOffset = _builder.TriangleListOffset;
        List<VertexColoredTexturedNormalized> vertexList = DecodeGameCubeNativeVertices(
            n,
            transformMatrix,
            model.vertexListG,
            model.triangleList,
            ref triangleListOffset,
            out List<(int MaterialIndex, int StartIndex, int VertexCount)> subsets,
            out bool hasLightmapCoords);
        _builder.TriangleListOffset = triangleListOffset;

        List<SharpSubSet> subSetList = new List<SharpSubSet>(subsets.Count);
        for (int i = 0; i < subsets.Count; i++)
        {
            var (materialIndex, subsetStartIndex, subsetVertexCount) = subsets[i];
            Material_0007 material = RenderWareTriangleHelpers.GetMaterialAt(materialStream, materialIndex, "GameCube native data");
            var (dualTexture, jspDualTexture) = RenderWareTriangleHelpers.GetDualTextureEffects(material);
            string lightmapName = RenderWareTriangleHelpers.GetJspLightmapName(material, hasLightmapCoords);
            subSetList.Add(new SharpSubSet(
                subsetStartIndex,
                subsetVertexCount,
                _builder.TextureProvider?.GetTextureFromDictionary(material),
                material != null && (geo is not World_000B || material.texture != null) && modulateMaterialColor ? ((AssetColor)material.materialStruct.color).ToVector4() : Vector4.One,
                material?.texture?.DiffuseTextureName ?? RenderWareGeometryBuilder.DefaultTexture,
                material?.materialStruct.diffuse ?? 1f,
                material?.materialStruct.ambient ?? 1f,
                usePrelight,
                useLights)
            {
                LightmapName = lightmapName,
                Lightmap = lightmapName != null ? _builder.TextureProvider?.GetTextureFromDictionary(lightmapName) : null,
                DualTextureEffect = dualTexture,
                JspDualTextureEffect = jspDualTexture,
                DualTextureMap = _builder.TryResolveSecondaryTexture(dualTexture),
                JspDualTextureMap = _builder.TryResolveSecondaryTexture(jspDualTexture)
            });
        }

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            model.vertexListG,
            vertexStart,
            model.vertexListG.Count - vertexStart,
            triangleStart,
            model.triangleList.Count - triangleStart);

        if (vertexList.Count > 0)
        {
            VertexColoredTexturedNormalized[] vertices = vertexList.ToArray();
            model.AddToMeshList(SharpMesh.Create(device, vertices, subSetList), bounds);
        }
        else
        {
            model.AddToMeshList(null, bounds);
        }
    }
}
