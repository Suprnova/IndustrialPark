using IndustrialPark.Assets.Colors;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.IO;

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
                Material_0007 material = materialList[i];
                var (dualTexture, jspDualTexture) = GetDualTextureEffects(material);
                var (diffuseColor, diffuseTextureName, _, _) = ResolveMaterialSubsetProperties(
                    material,
                    modulateMaterialColor: true,
                    requireTextureForColor: true);
                subsetList.Add(new SharpSubSet(
                    previousIndexCount,
                    indexList.Count - previousIndexCount,
                    _textureProvider?.GetTextureFromDictionary(material),
                    diffuseColor,
                    diffuseTextureName,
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

        if (device != null && subsetList.Count > 0 && vertexList.Count > 0 && indexList.Count > 0)
            _model.AddToMeshList(SharpMesh.Create(device, vertexList.ToArray(), indexList.ToArray(), subsetList), bounds);
        else
            _model.AddToMeshList(null, bounds);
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

    private void AddGeometry(SharpDevice device, Geometry_000F g, Matrix transformMatrix)
    {
        if (g?.geometryStruct == null)
            return;

        Material_0007[] materialArray = g.materialList?.materialList;

        if ((g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYNATIVE) != 0)
        {
            List<Material_0007> nativeMaterials = materialArray != null
                ? new List<Material_0007>(materialArray)
                : new List<Material_0007>();
            AddNativeData(device, g.geometryExtension, nativeMaterials, transformMatrix, g);
            return;
        }

        int materialCount = materialArray?.Length ?? 0;
        int vertexStart = _model.vertexListG.Count;
        int triangleStart = _model.triangleList.Count;

        _model.vertexAmount += (uint)g.geometryStruct.numVertices;
        _model.triangleAmount += (uint)g.geometryStruct.numTriangles;

        VertexColoredTexturedNormalized[] vertices = null;
        int vertexCount;
        if (device != null)
        {
            vertices = BuildGeometryVertices(g.geometryStruct, transformMatrix, _model.vertexListG);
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
                _model.vertexListG.EnsureCapacity(vertexStart + vertexCount);
                for (int i = 0; i < vertexCount; i++)
                {
                    Vertex3 v = rawVertices[i];
                    _model.vertexListG.Add(Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix));
                }
            }
        }

        bool hasBinMeshes = false;
        List<BinMesh>[] binMeshesByMaterial = null;
        RWSection[] extensionSections = g.geometryExtension?.extensionSectionList;
        if (extensionSections != null)
        {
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
        }

        bool isTriStrip = (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTRISTRIP) != 0;

        if (device == null)
        {
            if (hasBinMeshes)
            {
                for (int i = 0; i < materialCount; i++)
                {
                    RenderWareTriangleHelpers.AppendBinMeshIndices(
                        indexList: null,
                        _model.triangleList,
                        subsetStartIndex: 0,
                        binMeshesByMaterial[i],
                        isTriStrip,
                        materialIndex: i,
                        triangleListOffset: _triangleListOffset);
                }
            }
            else
            {
                List<Triangle>[] trianglesByMaterial = GroupTrianglesByMaterial(g.geometryStruct.triangles, materialCount);
                for (int i = 0; i < materialCount; i++)
                {
                    List<Triangle> materialTriangles = trianglesByMaterial[i];
                    if (materialTriangles == null)
                        continue;

                    for (int j = 0; j < materialTriangles.Count; j++)
                    {
                        Triangle t = materialTriangles[j];
                        if (RenderWareTriangleHelpers.TryToInt32Index(t.vertex1, _triangleListOffset, out int v1) &&
                            RenderWareTriangleHelpers.TryToInt32Index(t.vertex2, _triangleListOffset, out int v2) &&
                            RenderWareTriangleHelpers.TryToInt32Index(t.vertex3, _triangleListOffset, out int v3))
                        {
                            _model.triangleList.Add(new PickingTriangle(0, v1, v2, v3));
                        }
                    }
                }
            }

            _triangleListOffset += vertexCount;

            RenderWareModelFile.AtomicBounds headlessBounds = RenderWareModelFile.ComputeAtomicBounds(
                _model.vertexListG,
                vertexStart,
                _model.vertexListG.Count - vertexStart,
                triangleStart,
                _model.triangleList.Count - triangleStart);
            _model.AddToMeshList(null, headlessBounds);
            return;
        }

        bool hasLightmapCoordinates = g.geometryStruct.textCoords2 != null && g.geometryStruct.textCoords2.Length == vertexCount;
        List<SharpSubSet> subsetList = new List<SharpSubSet>();
        List<int> indexList = new List<int>();
        int previousIndexCount = 0;
        List<Triangle>[] nonBinMeshTriangles = !hasBinMeshes
            ? GroupTrianglesByMaterial(g.geometryStruct.triangles, materialCount)
            : null;

        for (int i = 0; i < materialCount; i++)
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
                Material_0007 material = materialArray[i];
                var (dualTexture, jspDualTexture) = GetDualTextureEffects(material);
                string lightmapName = GetJspLightmapName(material, hasLightmapCoordinates);
                var (diffuseColor, diffuseTextureName, diffuseMult, ambientMult) = ResolveMaterialSubsetProperties(
                    material,
                    modulateMaterialColor: (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0,
                    requireTextureForColor: false);
                subsetList.Add(new SharpSubSet(
                    previousIndexCount,
                    indexList.Count - previousIndexCount,
                    _textureProvider?.GetTextureFromDictionary(material),
                    diffuseColor,
                    diffuseTextureName,
                    diffuseMult,
                    ambientMult,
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
            RenderWareTriangleHelpers.AppendFilteredTriangleList(_model.triangleList, indices, offset: _triangleListOffset);

        _triangleListOffset += vertexCount;

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            _model.vertexListG,
            vertexStart,
            _model.vertexListG.Count - vertexStart,
            triangleStart,
            _model.triangleList.Count - triangleStart);

        if (subsetList.Count > 0 && vertices != null && vertices.Length > 0 && indices.Length > 0)
        {
            _model.AddToMeshList(SharpMesh.Create(
                device,
                vertices,
                indices,
                subsetList,
                SelectGeometryTopology(hasBinMeshes, isTriStrip)), bounds);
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

    internal static SharpDX.Direct3D.PrimitiveTopology SelectGeometryTopology(bool hasBinMeshes, bool isTriStrip) =>
        hasBinMeshes && isTriStrip
            ? SharpDX.Direct3D.PrimitiveTopology.TriangleStrip
            : SharpDX.Direct3D.PrimitiveTopology.TriangleList;

    internal static (Vector4 DiffuseColor, string DiffuseTextureName, float DiffuseMult, float AmbientMult) ResolveMaterialSubsetProperties(
        Material_0007 material,
        bool modulateMaterialColor,
        bool requireTextureForColor = false)
    {
        bool hasMaterialStruct = material?.materialStruct != null;
        bool useMaterialColor = modulateMaterialColor && hasMaterialStruct && (!requireTextureForColor || material.texture != null);
        Vector4 diffuseColor = useMaterialColor
            ? ((AssetColor)material.materialStruct.color).ToVector4()
            : Vector4.One;
        string diffuseTextureName = material?.texture?.DiffuseTextureName ?? DefaultTexture;
        float diffuseMult = hasMaterialStruct ? material.materialStruct.diffuse : 1f;
        float ambientMult = hasMaterialStruct ? material.materialStruct.ambient : 1f;
        return (diffuseColor, diffuseTextureName, diffuseMult, ambientMult);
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
