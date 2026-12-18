using IndustrialPark.Assets.Colors;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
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

    public void AddGameCubeNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataGC n, RWSection geo)
    {
        var model = _builder.Model;
        int vertexStart = model.vertexListG.Count;
        int triangleStart = model.triangleList.Count;

        List<Vertex3> vertexList1 = new List<Vertex3>();
        List<Vertex3> normalList = new List<Vertex3>();
        List<RenderWareFile.Color> colorList = new List<RenderWareFile.Color>();
        List<Vertex2> textCoordList = new List<Vertex2>();
        List<Vertex2> lightmapCoordList = new List<Vertex2>();

        bool useLights = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.UseLighting) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0;
        bool usePrelight = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0;
        bool modulateMaterialColor = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.ModulateMaterialColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0;

        foreach (VertexAttribute d in n.attr)
        {
            if (d.attr == rwGCNVertexAttribute.rwGCNVA_POS)
            {
                var dec = (VertexAttribute<Vertex3>)d;
                foreach (var v in dec.entries)
                    vertexList1.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_NRM)
            {
                var dec = (VertexAttribute<Vertex3>)d;
                foreach (var v in dec.entries)
                    normalList.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
            {
                var dec = (VertexAttribute<RenderWareFile.Color>)d;
                foreach (var c in dec.entries)
                    colorList.Add(c);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_TEX0)
            {
                var dec = (VertexAttribute<Vertex2>)d;
                foreach (var v in dec.entries)
                    textCoordList.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_TEX1)
            {
                var dec = (VertexAttribute<Vertex2>)d;
                foreach (var v in dec.entries)
                    lightmapCoordList.Add(v);
            }
        }

        List<VertexColoredTexturedNormalized> vertexList = new();
        List<SharpSubSet> subSetList = new List<SharpSubSet>();

        var stripsByMaterial = new Dictionary<int, List<TriangleStrip>>();
        var materialOrder = new List<int>();
        foreach (TriangleDeclaration td in n.displayList)
        {
            if (td.strips == null || td.strips.Count == 0)
                continue;

            if (!stripsByMaterial.TryGetValue(td.MaterialIndex, out List<TriangleStrip> materialStrips))
            {
                materialStrips = new List<TriangleStrip>();
                stripsByMaterial[td.MaterialIndex] = materialStrips;
                materialOrder.Add(td.MaterialIndex);
            }
            materialStrips.AddRange(td.strips);
        }

        List<VertexColoredTexturedNormalized> stripVertices = new();
        bool hasLightmapCoords = lightmapCoordList.Count > 0;
        int triangleIndexOffset = _builder.TriangleListOffset - vertexStart;

        foreach (int materialIndex in materialOrder)
        {
            int subsetStartIndex = vertexList.Count;
            List<TriangleStrip> materialStrips = stripsByMaterial[materialIndex];

            for (int s = 0; s < materialStrips.Count; s++)
            {
                TriangleStrip tl = materialStrips[s];
                stripVertices.Clear();

                foreach (ushort[] objectList in tl.indices)
                {
                    Vector3 position = new Vector3();
                    SharpDX.Color color = new SharpDX.Color(255, 255, 255, 255);
                    Vector2 textureCoordinate = new Vector2();
                    Vector2 lightmapCoordinate = new Vector2();
                    Vector3 normal = new Vector3();

                    for (int j = 0; j < objectList.Length; j++)
                    {
                        switch (n.attr[j].attr)
                        {
                            case rwGCNVertexAttribute.rwGCNVA_POS:
                                position = Vector3.TransformCoordinate(
                                    new Vector3(
                                        vertexList1[objectList[j]].X,
                                        vertexList1[objectList[j]].Y,
                                        vertexList1[objectList[j]].Z),
                                    transformMatrix);
                                break;
                            case rwGCNVertexAttribute.rwGCNVA_CLR0:
                                color = new SharpDX.Color(colorList[objectList[j]].R, colorList[objectList[j]].G, colorList[objectList[j]].B, colorList[objectList[j]].A);
                                break;
                            case rwGCNVertexAttribute.rwGCNVA_TEX0:
                                textureCoordinate.X = textCoordList[objectList[j]].X;
                                textureCoordinate.Y = textCoordList[objectList[j]].Y;
                                break;
                            case rwGCNVertexAttribute.rwGCNVA_TEX1:
                                lightmapCoordinate.X = lightmapCoordList[objectList[j]].X;
                                lightmapCoordinate.Y = lightmapCoordList[objectList[j]].Y;
                                break;
                            case rwGCNVertexAttribute.rwGCNVA_NRM:
                                normal = RenderWareTriangleHelpers.TransformNormal(
                                    new Vector3(
                                        normalList[objectList[j]].X,
                                        normalList[objectList[j]].Y,
                                        normalList[objectList[j]].Z),
                                    transformMatrix);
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
                model.vertexListG.Add((Vector3)vertexList[v].Position);

            RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
                model.triangleList,
                model.vertexListG,
                vertexStart + subsetStartIndex,
                subsetVertexCount,
                triangleIndexOffset,
                materialIndex: materialIndex);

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

        if (vertexList.Count > 0)
        {
            _builder.TriangleListOffset += vertexList.Count;

            RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                vertexStart,
                model.vertexListG.Count - vertexStart,
                triangleStart,
                model.triangleList.Count - triangleStart);
            if (device != null)
            {
                VertexColoredTexturedNormalized[] vertices = vertexList.ToArray();
                model.AddToMeshList(SharpMesh.Create(device, vertices, subSetList), bounds);
            }
            else
            {
                model.AddToMeshList(null, bounds);
            }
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
}
