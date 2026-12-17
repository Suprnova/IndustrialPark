using IndustrialPark.Assets.Colors;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark;

/// <summary>
/// Builds GPU meshes, vertex/triangle lists, and subsets from RenderWare World/Clump binary sections,
/// and provides pure triangle/material helper functions.
/// </summary>
public sealed class RenderWareGeometryBuilder
{
    private const string DefaultTexture = "default";

    private readonly RenderWareModelFile _model;
    private readonly ITextureProvider _textureProvider;
    private int _triangleListOffset;

    internal RenderWareGeometryBuilder(RenderWareModelFile model, ITextureProvider textureProvider)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _textureProvider = textureProvider;
    }

    public void Build(SharpDevice device, RWSection[] rwSectionArray)
    {
        List<Material_0007> materialList = new();

        foreach (RWSection rwSection in rwSectionArray)
        {
            if (rwSection is World_000B w)
            {
                _model.vertexAmount = w.worldStruct.numVertices;
                _model.triangleAmount = w.worldStruct.numTriangles;

                foreach (var material in w.materialList.materialList)
                    materialList.Add(material.texture != null || GetDualTextureEffects(material).Model != null ? material : null);
                if (w.firstWorldChunk is AtomicSector_0009 a)
                {
                    AddAtomic(device, a, materialList, w);
                }
                else if (w.firstWorldChunk is PlaneSector_000A p)
                {
                    AddPlane(device, p, materialList, w);
                }
            }
            else if (rwSection is Clump_0010 c)
            {
                for (int g = 0; g < c.geometryList.geometryList.Length; g++)
                {
                    AddGeometry(device, c.geometryList.geometryList[g], RenderWareModelFile.CreateMatrix(c.frameList, c.atomicList[g].atomicStruct.frameIndex));
                }
            }
        }
    }

    private void AddPlane(SharpDevice device, PlaneSector_000A planeSection, List<Material_0007> materialList, World_000B w)
    {
        if (planeSection.leftSection is AtomicSector_0009 al)
        {
            AddAtomic(device, al, materialList, w);
        }
        else if (planeSection.leftSection is PlaneSector_000A pl)
        {
            AddPlane(device, pl, materialList, w);
        }
        else
            throw new InvalidDataException($"Unsupported RenderWare plane sector left child section: {planeSection.leftSection?.GetType().Name ?? "null"}.");

        if (planeSection.rightSection is AtomicSector_0009 ar)
        {
            AddAtomic(device, ar, materialList, w);
        }
        else if (planeSection.rightSection is PlaneSector_000A pr)
        {
            AddPlane(device, pr, materialList, w);
        }
        else
            throw new InvalidDataException($"Unsupported RenderWare plane sector right child section: {planeSection.rightSection?.GetType().Name ?? "null"}.");
    }

    private void AddAtomic(SharpDevice device, AtomicSector_0009 atomicSector, List<Material_0007> materialList, World_000B world)
    {
        if (atomicSector.atomicSectorStruct.isNativeData)
        {
            AddNativeData(device, atomicSector.atomicSectorExtension, materialList, Matrix.Identity, world);
            return;
        }

        int vertexStart = _model.vertexListG.Count;
        int triangleStart = _model.triangleList.Count;

        int vertexCount = atomicSector.atomicSectorStruct.vertexArray.Length;
        List<VertexColoredTextured> vertexList = new List<VertexColoredTextured>(vertexCount);

        foreach (Vertex3 v in atomicSector.atomicSectorStruct.vertexArray)
        {
            vertexList.Add(new VertexColoredTextured(new Vector3(v.X, v.Y, v.Z), new Vector2(), new SharpDX.Color()));
            _model.vertexListG.Add(new Vector3(v.X, v.Y, v.Z));
        }

        for (int i = 0; i < vertexList.Count; i++)
        {
            RenderWareFile.Color c = atomicSector.atomicSectorStruct.colorArray[i];

            VertexColoredTextured v = vertexList[i];
            v.Color = new SharpDX.Color(c.R, c.G, c.B, c.A);
            vertexList[i] = v;
        }

        for (int i = 0; i < vertexList.Count; i++)
        {
            Vertex2 tc = atomicSector.atomicSectorStruct.uvArray[i];

            VertexColoredTextured v = vertexList[i];
            v.TextureCoordinate = new Vector2(tc.X, tc.Y);
            vertexList[i] = v;
        }

        List<SharpSubSet> subsetList = new List<SharpSubSet>();
        List<int> indexList = new List<int>();
        int previousIndexCount = 0;
        List<Triangle>[] trianglesByMaterial = GroupTrianglesByMaterial(atomicSector.atomicSectorStruct.triangleArray, materialList.Count);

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

                    _model.triangleList.Add(new Triangle(
                        t.materialIndex,
                        (ushort)(t.vertex1 + _triangleListOffset),
                        (ushort)(t.vertex2 + _triangleListOffset),
                        (ushort)(t.vertex3 + _triangleListOffset)));
                }
            }

            if (indexList.Count - previousIndexCount > 0)
            {
                var (dualTexture, jspDualTexture) = GetDualTextureEffects(materialList[i]);
                subsetList.Add(new SharpSubSet(
                    previousIndexCount,
                    indexList.Count - previousIndexCount,
                    _textureProvider?.GetTextureFromDictionary(materialList[i]),
                    materialList[i]?.texture != null ? ((AssetColor)materialList[i].materialStruct.color).ToVector4() : Vector4.One,
                    materialList[i]?.texture?.DiffuseTextureName ?? DefaultTexture,
                    EnablePrelight: (world.worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0,
                    EnableLights: (world.worldStruct.worldFlags & WorldFlags.UseLighting) != 0)
                {
                    DualTextureEffect = dualTexture,
                    JspDualTextureEffect = jspDualTexture,
                    DualTextureMap = TryResolveSecondaryTexture(dualTexture),
                    JspDualTextureMap = TryResolveSecondaryTexture(jspDualTexture)
                });
            }

            previousIndexCount = indexList.Count;
        }

        _triangleListOffset += vertexCount;

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            _model.vertexListG,
            vertexStart,
            _model.vertexListG.Count - vertexStart,
            triangleStart,
            _model.triangleList.Count - triangleStart);

        if (subsetList.Count > 0)
            _model.AddToMeshList(SharpMesh.Create(device, vertexList.ToArray(), indexList.ToArray(), subsetList), bounds);
        else
            _model.AddToMeshList(null, bounds);
    }

    private void AddGeometry(SharpDevice device, Geometry_000F g, Matrix transformMatrix)
    {
        List<Material_0007> materialList = g.materialList.materialList.ToList();

        if ((g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYNATIVE) != 0)
        {
            AddNativeData(device, g.geometryExtension, materialList, transformMatrix, g);
            return;
        }

        int vertexStart = _model.vertexListG.Count;
        int triangleStart = _model.triangleList.Count;

        _model.vertexAmount += (uint)g.geometryStruct.numVertices;
        _model.triangleAmount += (uint)g.geometryStruct.numTriangles;

        int parsedVertexCount = 0;
        if (g.geometryStruct.morphTargets != null &&
            g.geometryStruct.morphTargets.Length > 0 &&
            g.geometryStruct.morphTargets[0].hasVertices != 0 &&
            g.geometryStruct.morphTargets[0].vertices != null)
        {
            parsedVertexCount = g.geometryStruct.morphTargets[0].vertices.Length;
        }
        else if (g.geometryStruct.numVertices > 0)
        {
            parsedVertexCount = g.geometryStruct.numVertices;
        }

        bool hasTextCoords2 = (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTEXTURED2) != 0;

        List<Vector3> vertexList1 = new List<Vector3>(parsedVertexCount);
        List<Vector3> normalList = new List<Vector3>(parsedVertexCount);
        List<Vector2> textCoordList = new List<Vector2>(parsedVertexCount);
        List<Vector2> textCoordList2 = hasTextCoords2 ? new List<Vector2>(parsedVertexCount) : new List<Vector2>(0);
        List<SharpDX.Color> colorList = new List<SharpDX.Color>(parsedVertexCount);

        if (g.geometryStruct.morphTargets != null && g.geometryStruct.morphTargets.Length > 0)
        {
            MorphTarget m = g.geometryStruct.morphTargets[0];
            if (m.hasVertices != 0)
                foreach (Vertex3 v in m.vertices)
                {
                    Vector3 pos = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
                    vertexList1.Add(pos);
                    _model.vertexListG.Add(pos);
                }
        }

        if (g.geometryStruct.morphTargets != null && g.geometryStruct.morphTargets.Length > 0 && g.geometryStruct.morphTargets[0].hasNormals != 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
                normalList.Add(new Vector3(g.geometryStruct.morphTargets[0].normals[i].X, g.geometryStruct.morphTargets[0].normals[i].Y, g.geometryStruct.morphTargets[0].normals[i].Z));
        }
        else
            for (int i = 0; i < vertexList1.Count; i++)
                normalList.Add(new Vector3(0f, 0f, 0f));

        if ((g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                RenderWareFile.Color c = g.geometryStruct.vertexColors[i];
                colorList.Add(new SharpDX.Color(c.R, c.G, c.B, c.A));
            }
        }
        else
        {
            for (int i = 0; i < vertexList1.Count; i++)
                colorList.Add(new SharpDX.Color(1f, 1f, 1f, 1f));
        }

        if ((g.geometryStruct.geometryFlags & (GeometryFlags.rpGEOMETRYTEXTURED | GeometryFlags.rpGEOMETRYTEXTURED2)) != 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                Vertex2 tc = g.geometryStruct.textCoords[i];
                textCoordList.Add(new Vector2(tc.X, tc.Y));
            }
        }
        else
        {
            for (int i = 0; i < vertexList1.Count; i++)
                textCoordList.Add(new Vector2());
        }

        if (hasTextCoords2)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                Vertex2 tc = g.geometryStruct.textCoords2[i];
                textCoordList2.Add(new Vector2(tc.X, tc.Y));
            }
        }
        else
        {
            textCoordList2 = textCoordList;
        }

        bool hasLightmapCoordinates = g.geometryStruct.textCoords2 != null && g.geometryStruct.textCoords2.Length == vertexList1.Count;
        List<SharpSubSet> subsetList = new List<SharpSubSet>();
        List<int> indexList = new List<int>();
        int previousIndexCount = 0;

        BinMesh[] binmeshes = g.geometryExtension.extensionSectionList.Where(b => b.sectionIdentifier == Section.BinMeshPLG)
            .OfType<BinMeshPLG_050E>()
            .SelectMany(b => b.binMeshList)
            .ToArray();

        bool hasBinMeshes = binmeshes.Length > 0;
        List<BinMesh>[] binMeshesByMaterial = hasBinMeshes
            ? GroupBinMeshesByMaterial(binmeshes, materialList.Count)
            : null;
        List<Triangle>[] trianglesByMaterial = !hasBinMeshes
            ? GroupTrianglesByMaterial(g.geometryStruct.triangles, materialList.Count)
            : null;

        for (int i = 0; i < materialList.Count; i++)
        {
            if (hasBinMeshes)
            {
                List<BinMesh> materialBinMeshes = binMeshesByMaterial[i];
                if (materialBinMeshes != null)
                {
                    for (int j = 0; j < materialBinMeshes.Count; j++)
                    {
                        if (materialBinMeshes[j].vertexIndices != null)
                            indexList.AddRange(materialBinMeshes[j].vertexIndices);
                    }
                }
            }
            else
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
                    }
                }
            }

            if (indexList.Count - previousIndexCount > 0)
            {
                var (dualTexture, jspDualTexture) = GetDualTextureEffects(materialList[i]);
                string lightmapName = GetJspLightmapName(materialList[i], hasLightmapCoordinates);
                subsetList.Add(new SharpSubSet(
                    previousIndexCount,
                    indexList.Count - previousIndexCount,
                    _textureProvider?.GetTextureFromDictionary(materialList[i]),
                    materialList[i] != null && (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0 ? ((AssetColor)materialList[i]?.materialStruct.color).ToVector4() : Vector4.One,
                    materialList[i]?.texture?.DiffuseTextureName ?? DefaultTexture,
                    materialList[i]?.materialStruct.diffuse ?? 1f,
                    materialList[i]?.materialStruct.ambient ?? 1f,
                    (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0,
                    (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0)
                {
                    LightmapName = lightmapName,
                    Lightmap = lightmapName != null ? _textureProvider?.GetTextureFromDictionary(lightmapName) : null,
                    DualTextureEffect = dualTexture,
                    JspDualTextureEffect = jspDualTexture,
                    DualTextureMap = TryResolveSecondaryTexture(dualTexture),
                    JspDualTextureMap = TryResolveSecondaryTexture(jspDualTexture)
                });
            }

            previousIndexCount = indexList.Count;
        }

        int[] indices = indexList.ToArray();
        if ((g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTRISTRIP) != 0 && hasBinMeshes)
            _model.triangleList.AddRange(FilterTriangleStrip(indices, offset: _triangleListOffset));
        else
            _model.triangleList.AddRange(FilterTriangleList(indices, offset: _triangleListOffset));

        _triangleListOffset += vertexList1.Count;

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            _model.vertexListG,
            vertexStart,
            _model.vertexListG.Count - vertexStart,
            triangleStart,
            _model.triangleList.Count - triangleStart);

        if (subsetList.Count > 0)
        {
            VertexColoredTexturedNormalized[] vertices = new VertexColoredTexturedNormalized[vertexList1.Count];
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = new VertexColoredTexturedNormalized(vertexList1[i], textCoordList[i], colorList[i], normalList[i], textCoordList2[i]);
            _model.AddToMeshList(SharpMesh.Create(
                device,
                vertices,
                indices,
                subsetList,
                (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTRISTRIP) != 0 ? SharpDX.Direct3D.PrimitiveTopology.TriangleStrip : SharpDX.Direct3D.PrimitiveTopology.TriangleList), bounds);
        }
        else
            _model.AddToMeshList(null, bounds);
    }

    private void AddNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, RWSection geo)
    {
        _model.isNativeData = true;
        NativeDataGC n = null;
        NativeDataPS2 nativeps2 = null;

        foreach (RWSection rw in extension.extensionSectionList)
        {
            if (rw is BinMeshPLG_050E binmesh)
            {
                if (binmesh.numMeshes == 0)
                    return;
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

    internal static Material_0007 GetMaterialAt(List<Material_0007> materialStream, int materialIndex, string context)
    {
        if (materialStream == null || materialStream.Count == 0)
            throw new InvalidDataException($"RenderWare {context} has no materials (material stream is null or empty).");
        if (materialIndex < 0 || materialIndex >= materialStream.Count)
            throw new InvalidDataException($"RenderWare {context} references out-of-range material index {materialIndex} (material count: {materialStream.Count}).");
        return materialStream[materialIndex];
    }

    public void AddPS2NativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataPS2 nativeps2, RWSection geo)
    {
        Material_0007 material = GetMaterialAt(materialStream, 0, "PS2 native data");
        int vertexStart = _model.vertexListG.Count;
        int triangleStart = _model.triangleList.Count;

        List<Vertex3> vertexList1 = nativeps2.GetLinearVerticesList();
        List<Vertex3> normalList = nativeps2.GetLinearNormalsList();
        List<RenderWareFile.Color> colorList = nativeps2.GetLinearColorList();
        List<Vertex2> textCoordList = nativeps2.GetLinearTexCoordsList();
        List<Vertex4> vec4vertices = nativeps2.GetLinearVerticesFlagList();

        bool useLights = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.UseLighting) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0;
        bool usePrelight = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0;
        bool modulateMaterialColor = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.ModulateMaterialColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0;

        List<VertexColoredTexturedNormalized> vertexList = new List<VertexColoredTexturedNormalized>();
        int previousAmount = 0;
        List<SharpSubSet> subSetList = new List<SharpSubSet>();

        if (vec4vertices.Count == 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                Vector3 position = Vector3.TransformCoordinate(new Vector3(vertexList1[i].X, vertexList1[i].Y, vertexList1[i].Z), transformMatrix);
                SharpDX.Color color = new SharpDX.Color(colorList[i].R, colorList[i].G, colorList[i].B, colorList[i].A);
                Vector2 texcoord = new Vector2(textCoordList[i].X, textCoordList[i].Y);
                Vector3 normal = i < normalList.Count ? new Vector3(normalList[i].X, normalList[i].Y, normalList[i].Z) : Vector3.Zero;

                vertexList.Add(new VertexColoredTexturedNormalized(position, texcoord, color, normal, texcoord));
                _model.vertexListG.Add(position);
            }
        }
        else
        {
            for (int i = 0; i < vec4vertices.Count; i++)
            {
                Vector3 position = Vector3.TransformCoordinate(new Vector3(vec4vertices[i].X, vec4vertices[i].Y, vec4vertices[i].Z), transformMatrix);
                SharpDX.Color color = (colorList.Count != 0) ? new SharpDX.Color(colorList[i].R * 2, colorList[i].G * 2, colorList[i].B * 2, colorList[i].A * 2) : new SharpDX.Color(255, 255, 255, 255);
                Vector2 texcoord = new Vector2(textCoordList[i].X, textCoordList[i].Y);
                Vector3 normal = i < normalList.Count ? new Vector3(normalList[i].X, normalList[i].Y, normalList[i].Z) : Vector3.Zero;

                if ((vec4vertices[i].W & 0xffff) == 0x8000 && vertexList.Count != 0)
                {
                    vertexList.Add(vertexList.Last());
                    vertexList.Add(vertexList.Last());
                }

                vertexList.Add(new VertexColoredTexturedNormalized(position, texcoord, color, normal, texcoord));
                _model.vertexListG.Add(position);
            }
        }

        var (dualTexture, jspDualTexture) = GetDualTextureEffects(material);
        subSetList.Add(new SharpSubSet(
            previousAmount,
            vertexList.Count - previousAmount,
            _textureProvider?.GetTextureFromDictionary(material),
            modulateMaterialColor && material != null && (geo is not World_000B || material.texture != null) ? ((AssetColor)material.materialStruct.color).ToVector4() : Vector4.One,
            material?.texture?.DiffuseTextureName ?? DefaultTexture,
            material?.materialStruct.diffuse ?? 1f,
            material?.materialStruct.ambient ?? 1f,
            usePrelight,
            useLights)
        {
            DualTextureEffect = dualTexture,
            JspDualTextureEffect = jspDualTexture,
            DualTextureMap = TryResolveSecondaryTexture(dualTexture),
            JspDualTextureMap = TryResolveSecondaryTexture(jspDualTexture)
        });
        previousAmount = vertexList.Count;

        if (vertexList.Count > 0)
        {
            for (int i = 2; i < vertexList.Count; i++)
                _model.triangleList.Add(new Triangle(0, (ushort)(i + _triangleListOffset - 2), (ushort)(i + _triangleListOffset - 1), (ushort)(i + _triangleListOffset)));

            _triangleListOffset += vertexList.Count;

            RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
                _model.vertexListG,
                vertexStart,
                _model.vertexListG.Count - vertexStart,
                triangleStart,
                _model.triangleList.Count - triangleStart);
            _model.AddToMeshList(SharpMesh.Create(device, vertexList.ToArray(), subSetList), bounds);
        }
        else
        {
            RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
                _model.vertexListG,
                vertexStart,
                _model.vertexListG.Count - vertexStart,
                triangleStart,
                _model.triangleList.Count - triangleStart);
            _model.AddToMeshList(null, bounds);
        }
    }

    public void AddGameCubeNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataGC n, RWSection geo)
    {
        int vertexStart = _model.vertexListG.Count;
        int triangleStart = _model.triangleList.Count;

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
        int triangleIndexOffset = _triangleListOffset - vertexStart;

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
                                normal = new Vector3(
                                    normalList[objectList[j]].X,
                                    normalList[objectList[j]].Y,
                                    normalList[objectList[j]].Z);
                                break;
                        }
                    }

                    if (!hasLightmapCoords)
                        lightmapCoordinate = textureCoordinate;

                    stripVertices.Add(new VertexColoredTexturedNormalized(position, textureCoordinate, color, normal, lightmapCoordinate));
                }

                AppendGameCubeTriangleStrip(vertexList, subsetStartIndex, stripVertices);
            }

            int subsetVertexCount = vertexList.Count - subsetStartIndex;
            if (subsetVertexCount == 0)
                continue;

            for (int v = subsetStartIndex; v < vertexList.Count; v++)
                _model.vertexListG.Add((Vector3)vertexList[v].Position);

            AppendNonDegenerateStripTriangles(
                _model.triangleList,
                _model.vertexListG,
                vertexStart + subsetStartIndex,
                subsetVertexCount,
                triangleIndexOffset);

            Material_0007 material = GetMaterialAt(materialStream, materialIndex, "GameCube native data");
            var (dualTexture, jspDualTexture) = GetDualTextureEffects(material);
            string lightmapName = GetJspLightmapName(material, hasLightmapCoords);
            subSetList.Add(new SharpSubSet(
                subsetStartIndex,
                subsetVertexCount,
                _textureProvider?.GetTextureFromDictionary(material),
                material != null && (geo is not World_000B || material.texture != null) && modulateMaterialColor ? ((AssetColor)material.materialStruct.color).ToVector4() : Vector4.One,
                material?.texture?.DiffuseTextureName ?? DefaultTexture,
                material?.materialStruct.diffuse ?? 1f,
                material?.materialStruct.ambient ?? 1f,
                usePrelight,
                useLights)
            {
                LightmapName = lightmapName,
                Lightmap = lightmapName != null ? _textureProvider?.GetTextureFromDictionary(lightmapName) : null,
                DualTextureEffect = dualTexture,
                JspDualTextureEffect = jspDualTexture,
                DualTextureMap = TryResolveSecondaryTexture(dualTexture),
                JspDualTextureMap = TryResolveSecondaryTexture(jspDualTexture)
            });
        }

        if (vertexList.Count > 0)
        {
            _triangleListOffset += vertexList.Count;

            RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
                _model.vertexListG,
                vertexStart,
                _model.vertexListG.Count - vertexStart,
                triangleStart,
                _model.triangleList.Count - triangleStart);
            VertexColoredTexturedNormalized[] vertices = vertexList.ToArray();
            _model.AddToMeshList(SharpMesh.Create(device, vertices, subSetList), bounds);
        }
        else
        {
            RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
                _model.vertexListG,
                vertexStart,
                _model.vertexListG.Count - vertexStart,
                triangleStart,
                _model.triangleList.Count - triangleStart);
            _model.AddToMeshList(null, bounds);
        }
    }

    private ShaderResourceView TryResolveSecondaryTexture(MaterialEffectDualTextures dual)
    {
        string textureName = dual?.Texture?.DiffuseTextureName;
        if (string.IsNullOrEmpty(textureName))
            return null;

        return _textureProvider != null && _textureProvider.TryGetTexture(textureName, out ShaderResourceView texture)
            ? texture
            : null;
    }

    internal static void AppendGameCubeTriangleStrip<TVertex>(List<TVertex> target, int subsetStartIndex, IReadOnlyList<TVertex> strip)
    {
        if (strip == null || strip.Count == 0)
            return;

        if (target.Count > subsetStartIndex)
        {
            int localCount = target.Count - subsetStartIndex;
            TVertex last = target[^1];
            target.Add(last);
            if ((localCount & 1) != 0)
                target.Add(last);
            target.Add(strip[0]);
        }

        for (int i = 0; i < strip.Count; i++)
            target.Add(strip[i]);
    }

    internal static void AppendNonDegenerateStripTriangles(
        List<Triangle> target,
        IReadOnlyList<Vector3> positions,
        int startIndex,
        int vertexCount,
        int indexOffset = 0,
        ushort materialIndex = 0)
    {
        for (int localIndex = 2; localIndex < vertexCount; localIndex++)
        {
            int i0 = startIndex + localIndex - 2;
            int i1 = startIndex + localIndex - 1;
            int i2 = startIndex + localIndex;

            Vector3 p0 = positions[i0];
            Vector3 p1 = positions[i1];
            Vector3 p2 = positions[i2];

            if (p0 == p1 || p1 == p2 || p0 == p2)
                continue;

            if ((localIndex & 1) == 0)
                target.Add(new Triangle(materialIndex, (ushort)(i0 + indexOffset), (ushort)(i1 + indexOffset), (ushort)(i2 + indexOffset)));
            else
                target.Add(new Triangle(materialIndex, (ushort)(i1 + indexOffset), (ushort)(i0 + indexOffset), (ushort)(i2 + indexOffset)));
        }
    }

    internal static string GetJspLightmapName(Material_0007 material, bool hasLightmapCoordinates)
    {
        if (!hasLightmapCoordinates || material?.materialExtension?.extensionSectionList == null)
            return null;

        foreach (var effect in material.materialExtension.extensionSectionList.OfType<MaterialEffectsPLG_0120>())
        {
            if (effect.value != MaterialEffectType.DualTextures)
                continue;
            var dual = effect.materialEffect1 as MaterialEffectDualTextures ?? effect.materialEffect2 as MaterialEffectDualTextures;
            string name = dual?.Texture?.DiffuseTextureName;
            if (!string.IsNullOrEmpty(name))
                return name;
        }
        return null;
    }

    internal static (MaterialEffectDualTextures Model, MaterialEffectDualTextures Jsp) GetDualTextureEffects(Material_0007 material)
    {
        if (material?.materialExtension?.extensionSectionList == null)
            return (null, null);

        MaterialEffectDualTextures model = null;
        MaterialEffectDualTextures jsp = null;
        foreach (var effect in material.materialExtension.extensionSectionList.OfType<MaterialEffectsPLG_0120>())
        {
            if (effect.value != MaterialEffectType.DualTextures && effect.value != MaterialEffectType.DualTexturesUvTransformation)
                continue;
            if (model != null && effect.value == MaterialEffectType.DualTextures)
                continue;
            var dual = effect.materialEffect1 as MaterialEffectDualTextures ?? effect.materialEffect2 as MaterialEffectDualTextures;
            if (dual == null || string.IsNullOrEmpty(dual.Texture?.DiffuseTextureName))
                continue;
            if ((int)dual.SourceBlendMode < 1 || (int)dual.SourceBlendMode > 11 ||
                (int)dual.DestBlendMode < 1 || (int)dual.DestBlendMode > 10)
            {
                System.Diagnostics.Trace.TraceWarning($"Unsupported dual-texture blend modes: {dual.SourceBlendMode}, {dual.DestBlendMode}.");
                continue;
            }
            model ??= dual;
            if (effect.value == MaterialEffectType.DualTexturesUvTransformation)
                jsp = dual;
            if (model != null && jsp != null)
                break;
        }
        return (model, jsp);
    }

    public static Vector4 ApplyMaterialTint(Vector4 diffuseColor, Vector4 tintColor) =>
        new Vector4(
            diffuseColor.X * tintColor.X,
            diffuseColor.Y * tintColor.Y,
            diffuseColor.Z * tintColor.Z,
            tintColor.W);

    public static bool IsDegenerate(int i1, int i2, int i3) =>
        i1 == i2 || i2 == i3 || i1 == i3;

    public static List<Triangle> FilterTriangleList(int[] indices, int materialIndex = 0, int offset = 0)
    {
        List<Triangle> triangles = new();

        for (int i = 0; i < indices.Length; i += 3)
        {
            int i1 = indices[i] + offset;
            int i2 = indices[i + 1] + offset;
            int i3 = indices[i + 2] + offset;

            triangles.Add(new Triangle((ushort)materialIndex, (ushort)i1, (ushort)i2, (ushort)i3));
        }

        return triangles;
    }

    public static List<Triangle> FilterTriangleStrip(int[] indices, int materialIndex = 0, int offset = 0)
    {
        List<Triangle> triangles = new();

        for (int i = 2; i < indices.Length; i++)
        {
            if (IsDegenerate(indices[i - 2], indices[i - 1], indices[i]))
                continue;

            if (i % 2 == 0)
                triangles.Add(new Triangle((ushort)materialIndex, (ushort)(indices[i - 2] + offset), (ushort)(indices[i - 1] + offset), (ushort)(indices[i] + offset)));
            else
                triangles.Add(new Triangle((ushort)materialIndex, (ushort)(indices[i - 1] + offset), (ushort)(indices[i - 2] + offset), (ushort)(indices[i] + offset)));
        }

        return triangles;
    }

    internal static List<Triangle>[] GroupTrianglesByMaterial(Triangle[] triangles, int materialCount)
    {
        if (materialCount <= 0)
            return Array.Empty<List<Triangle>>();

        List<Triangle>[] trianglesByMaterial = new List<Triangle>[materialCount];
        if (triangles == null)
            return trianglesByMaterial;

        for (int i = 0; i < triangles.Length; i++)
        {
            Triangle t = triangles[i];
            int materialIndex = t.materialIndex;
            if (materialIndex < 0 || materialIndex >= materialCount)
                continue;

            trianglesByMaterial[materialIndex] ??= new List<Triangle>();
            trianglesByMaterial[materialIndex].Add(t);
        }

        return trianglesByMaterial;
    }

    internal static List<BinMesh>[] GroupBinMeshesByMaterial(BinMesh[] binmeshes, int materialCount)
    {
        if (materialCount <= 0)
            return Array.Empty<List<BinMesh>>();

        List<BinMesh>[] binMeshesByMaterial = new List<BinMesh>[materialCount];
        if (binmeshes == null)
            return binMeshesByMaterial;

        for (int i = 0; i < binmeshes.Length; i++)
        {
            BinMesh binMesh = binmeshes[i];
            int materialIndex = binMesh.materialIndex;
            if (materialIndex < 0 || materialIndex >= materialCount)
                continue;

            binMeshesByMaterial[materialIndex] ??= new List<BinMesh>();
            binMeshesByMaterial[materialIndex].Add(binMesh);
        }

        return binMeshesByMaterial;
    }

    public static int[] GetIndicesFromTriangles(List<Triangle> triangles)
    {
        if (triangles == null || triangles.Count == 0)
            return Array.Empty<int>();

        int[] indices = new int[triangles.Count * 3];
        for (int i = 0; i < triangles.Count; i++)
        {
            Triangle tri = triangles[i];
            int baseIndex = i * 3;
            indices[baseIndex] = tri.vertex1;
            indices[baseIndex + 1] = tri.vertex2;
            indices[baseIndex + 2] = tri.vertex3;
        }

        return indices;
    }
}
