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
    internal const string DefaultTexture = "default";

    private readonly RenderWareModelFile _model;
    private readonly ITextureProvider _textureProvider;
    private readonly RenderWareNativeDataDecoder _nativeDataDecoder;
    private int _triangleListOffset;

    internal RenderWareModelFile Model => _model;
    internal ITextureProvider TextureProvider => _textureProvider;
    internal int TriangleListOffset
    {
        get => _triangleListOffset;
        set => _triangleListOffset = value;
    }

    internal RenderWareGeometryBuilder(RenderWareModelFile model, ITextureProvider textureProvider)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _textureProvider = textureProvider;
        _nativeDataDecoder = new RenderWareNativeDataDecoder(this);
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

                    if (RenderWareTriangleHelpers.TryToInt32Index(t.vertex1, _triangleListOffset, out int v1) &&
                        RenderWareTriangleHelpers.TryToInt32Index(t.vertex2, _triangleListOffset, out int v2) &&
                        RenderWareTriangleHelpers.TryToInt32Index(t.vertex3, _triangleListOffset, out int v3))
                    {
                        _model.triangleList.Add(new PickingTriangle(t.materialIndex, v1, v2, v3));
                    }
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

        if (device != null && subsetList.Count > 0)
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
            {
                Vertex3 normal = g.geometryStruct.morphTargets[0].normals[i];
                normalList.Add(RenderWareTriangleHelpers.TransformNormal(new Vector3(normal.X, normal.Y, normal.Z), transformMatrix));
            }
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
        bool isTriStrip = (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTRISTRIP) != 0;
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
                RenderWareTriangleHelpers.AppendBinMeshIndices(
                    indexList,
                    _model.triangleList,
                    previousIndexCount,
                    binMeshesByMaterial[i],
                    isTriStrip,
                    materialIndex: i,
                    triangleListOffset: _triangleListOffset);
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
        if (!hasBinMeshes)
            _model.triangleList.AddRange(FilterTriangleList(indices, offset: _triangleListOffset));

        _triangleListOffset += vertexList1.Count;

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            _model.vertexListG,
            vertexStart,
            _model.vertexListG.Count - vertexStart,
            triangleStart,
            _model.triangleList.Count - triangleStart);

        if (device != null && subsetList.Count > 0)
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

    private void AddNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, RWSection geo) =>
        _nativeDataDecoder.AddNativeData(device, extension, materialStream, transformMatrix, geo);

    public void AddPS2NativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataPS2 nativeps2, RWSection geo) =>
        _nativeDataDecoder.AddPS2NativeData(device, extension, materialStream, transformMatrix, nativeps2, geo);

    public void AddGameCubeNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataGC n, RWSection geo) =>
        _nativeDataDecoder.AddGameCubeNativeData(device, extension, materialStream, transformMatrix, n, geo);

    internal ShaderResourceView TryResolveSecondaryTexture(MaterialEffectDualTextures dual)
    {
        string textureName = dual?.Texture?.DiffuseTextureName;
        if (string.IsNullOrEmpty(textureName))
            return null;

        return _textureProvider != null && _textureProvider.TryGetTexture(textureName, out ShaderResourceView texture)
            ? texture
            : null;
    }

    internal static Material_0007 GetMaterialAt(List<Material_0007> materialStream, int materialIndex, string context) =>
        RenderWareTriangleHelpers.GetMaterialAt(materialStream, materialIndex, context);

    internal static void AppendGameCubeTriangleStrip<TVertex>(List<TVertex> target, int subsetStartIndex, IReadOnlyList<TVertex> strip) =>
        RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(target, subsetStartIndex, strip);

    internal static void AppendNonDegenerateStripTriangles(
        List<PickingTriangle> target,
        IReadOnlyList<Vector3> positions,
        int startIndex,
        int vertexCount,
        int indexOffset = 0,
        int materialIndex = 0) =>
        RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(target, positions, startIndex, vertexCount, indexOffset, materialIndex);

    internal static string GetJspLightmapName(Material_0007 material, bool hasLightmapCoordinates) =>
        RenderWareTriangleHelpers.GetJspLightmapName(material, hasLightmapCoordinates);

    internal static (MaterialEffectDualTextures Model, MaterialEffectDualTextures Jsp) GetDualTextureEffects(Material_0007 material) =>
        RenderWareTriangleHelpers.GetDualTextureEffects(material);

    public static Vector4 ApplyMaterialTint(Vector4 diffuseColor, Vector4 tintColor) =>
        RenderWareTriangleHelpers.ApplyMaterialTint(diffuseColor, tintColor);

    public static bool IsDegenerate(int i1, int i2, int i3) =>
        RenderWareTriangleHelpers.IsDegenerate(i1, i2, i3);

    public static List<PickingTriangle> FilterTriangleList(int[] indices, int materialIndex = 0, int offset = 0) =>
        RenderWareTriangleHelpers.FilterTriangleList(indices, materialIndex, offset);

    public static List<PickingTriangle> FilterTriangleStrip(int[] indices, int materialIndex = 0, int offset = 0) =>
        RenderWareTriangleHelpers.FilterTriangleStrip(indices, materialIndex, offset);

    internal static List<Triangle>[] GroupTrianglesByMaterial(Triangle[] triangles, int materialCount) =>
        RenderWareTriangleHelpers.GroupTrianglesByMaterial(triangles, materialCount);

    internal static List<BinMesh>[] GroupBinMeshesByMaterial(BinMesh[] binmeshes, int materialCount) =>
        RenderWareTriangleHelpers.GroupBinMeshesByMaterial(binmeshes, materialCount);

    public static int[] GetIndicesFromTriangles(List<Triangle> triangles) =>
        RenderWareTriangleHelpers.GetIndicesFromTriangles(triangles);
}
