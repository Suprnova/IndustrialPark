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
        if (rwSectionArray == null)
            return;

        List<Material_0007> materialList = new();

        foreach (RWSection rwSection in rwSectionArray)
        {
            if (rwSection is World_000B w)
            {
                if (w.worldStruct != null)
                {
                    _model.vertexAmount = w.worldStruct.numVertices;
                    _model.triangleAmount = w.worldStruct.numTriangles;
                }

                if (w.materialList?.materialList != null)
                {
                    foreach (var material in w.materialList.materialList)
                        materialList.Add(material != null && (material.texture != null || GetDualTextureEffects(material).Model != null) ? material : null);
                }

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
                Geometry_000F[] geometries = c.geometryList?.geometryList;
                if (geometries == null || geometries.Length == 0)
                    continue;

                Atomic_0014[] atomics = c.atomicList;
                if (atomics != null && atomics.Length > 0)
                {
                    foreach (Atomic_0014 atomic in atomics)
                    {
                        if (atomic?.atomicStruct == null)
                            continue;

                        int geometryIndex = atomic.atomicStruct.geometryIndex;
                        if (geometryIndex < 0 || geometryIndex >= geometries.Length)
                            continue;

                        Geometry_000F geometry = geometries[geometryIndex];
                        if (geometry == null)
                            continue;

                        AddGeometry(device, geometry, RenderWareModelFile.CreateMatrix(c.frameList, atomic.atomicStruct.frameIndex));
                    }
                }
                else
                {
                    for (int g = 0; g < geometries.Length; g++)
                    {
                        Geometry_000F geometry = geometries[g];
                        if (geometry == null)
                            continue;

                        AddGeometry(device, geometry, Matrix.Identity);
                    }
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
        if (atomicSector?.atomicSectorStruct == null)
            return;

        if (atomicSector.atomicSectorStruct.isNativeData)
        {
            AddNativeData(device, atomicSector.atomicSectorExtension, materialList, Matrix.Identity, world);
            return;
        }

        int vertexStart = _model.vertexListG.Count;
        int triangleStart = _model.triangleList.Count;

        Vertex3[] vertexArray = atomicSector.atomicSectorStruct.vertexArray;
        int vertexCount = vertexArray?.Length ?? 0;
        List<VertexColoredTextured> vertexList = new List<VertexColoredTextured>(vertexCount);

        if (vertexArray != null)
        {
            foreach (Vertex3 v in vertexArray)
            {
                vertexList.Add(new VertexColoredTextured(new Vector3(v.X, v.Y, v.Z), Vector2.Zero, SharpDX.Color.White));
                _model.vertexListG.Add(new Vector3(v.X, v.Y, v.Z));
            }
        }

        RenderWareFile.Color[] colorArray = atomicSector.atomicSectorStruct.colorArray;
        if (colorArray != null)
        {
            int colorCount = Math.Min(vertexList.Count, colorArray.Length);
            for (int i = 0; i < colorCount; i++)
            {
                RenderWareFile.Color c = colorArray[i];

                VertexColoredTextured v = vertexList[i];
                v.Color = new SharpDX.Color(c.R, c.G, c.B, c.A);
                vertexList[i] = v;
            }
        }

        Vertex2[] uvArray = atomicSector.atomicSectorStruct.uvArray;
        if (uvArray != null)
        {
            int uvCount = Math.Min(vertexList.Count, uvArray.Length);
            for (int i = 0; i < uvCount; i++)
            {
                Vertex2 tc = uvArray[i];

                VertexColoredTextured v = vertexList[i];
                v.TextureCoordinate = new Vector2(tc.X, tc.Y);
                vertexList[i] = v;
            }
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
                    EnablePrelight: world?.worldStruct != null && (world.worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0,
                    EnableLights: world?.worldStruct != null && (world.worldStruct.worldFlags & WorldFlags.UseLighting) != 0)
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
        if (g?.geometryStruct == null)
            return;

        List<Material_0007> materialList = g.materialList?.materialList?.ToList() ?? new List<Material_0007>();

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
        Vertex2[] textCoords2 = hasTextCoords2 ? g.geometryStruct.textCoords2 : null;

        List<Vector3> vertexList1 = new List<Vector3>(parsedVertexCount);
        List<Vector3> normalList = new List<Vector3>(parsedVertexCount);
        List<Vector2> textCoordList = new List<Vector2>(parsedVertexCount);
        List<Vector2> textCoordList2 = textCoords2 != null ? new List<Vector2>(parsedVertexCount) : new List<Vector2>(0);
        List<SharpDX.Color> colorList = new List<SharpDX.Color>(parsedVertexCount);

        if (g.geometryStruct.morphTargets != null && g.geometryStruct.morphTargets.Length > 0)
        {
            MorphTarget m = g.geometryStruct.morphTargets[0];
            if (m.hasVertices != 0 && m.vertices != null)
                foreach (Vertex3 v in m.vertices)
                {
                    Vector3 pos = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
                    vertexList1.Add(pos);
                    _model.vertexListG.Add(pos);
                }
        }

        Vertex3[] normals = g.geometryStruct.morphTargets != null &&
            g.geometryStruct.morphTargets.Length > 0 &&
            g.geometryStruct.morphTargets[0].hasNormals != 0
            ? g.geometryStruct.morphTargets[0].normals
            : null;
        if (normals != null)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                if (i < normals.Length)
                {
                    Vertex3 normal = normals[i];
                    normalList.Add(RenderWareTriangleHelpers.TransformNormal(new Vector3(normal.X, normal.Y, normal.Z), transformMatrix));
                }
                else
                {
                    normalList.Add(Vector3.Zero);
                }
            }
        }
        else
        {
            for (int i = 0; i < vertexList1.Count; i++)
                normalList.Add(Vector3.Zero);
        }

        RenderWareFile.Color[] vertexColors = (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0
            ? g.geometryStruct.vertexColors
            : null;
        if (vertexColors != null)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                if (i < vertexColors.Length)
                {
                    RenderWareFile.Color c = vertexColors[i];
                    colorList.Add(new SharpDX.Color(c.R, c.G, c.B, c.A));
                }
                else
                {
                    colorList.Add(SharpDX.Color.White);
                }
            }
        }
        else
        {
            for (int i = 0; i < vertexList1.Count; i++)
                colorList.Add(SharpDX.Color.White);
        }

        Vertex2[] textCoords = (g.geometryStruct.geometryFlags & (GeometryFlags.rpGEOMETRYTEXTURED | GeometryFlags.rpGEOMETRYTEXTURED2)) != 0
            ? g.geometryStruct.textCoords
            : null;
        if (textCoords != null)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                if (i < textCoords.Length)
                {
                    Vertex2 tc = textCoords[i];
                    textCoordList.Add(new Vector2(tc.X, tc.Y));
                }
                else
                {
                    textCoordList.Add(Vector2.Zero);
                }
            }
        }
        else
        {
            for (int i = 0; i < vertexList1.Count; i++)
                textCoordList.Add(Vector2.Zero);
        }

        if (textCoords2 != null)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                if (i < textCoords2.Length)
                {
                    Vertex2 tc = textCoords2[i];
                    textCoordList2.Add(new Vector2(tc.X, tc.Y));
                }
                else
                {
                    textCoordList2.Add(textCoordList[i]);
                }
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

        BinMesh[] binmeshes = g.geometryExtension?.extensionSectionList?
            .Where(b => b != null && b.sectionIdentifier == Section.BinMeshPLG)
            .OfType<BinMeshPLG_050E>()
            .Where(b => b.binMeshList != null)
            .SelectMany(b => b.binMeshList)
            .ToArray() ?? Array.Empty<BinMesh>();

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
