using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Rendering;

/// <summary>
/// Builds GPU meshes, vertex/triangle lists, and subsets from RenderWare World/Clump binary sections,
/// and provides pure triangle/material helper functions.
/// </summary>
public sealed class RenderWareGeometryBuilder
{
    internal const string DefaultTexture = RenderWareSubSetFactory.DefaultTexture;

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

        foreach (RWSection rwSection in rwSectionArray)
        {
            if (rwSection is World_000B w)
            {
                if (w.worldStruct != null)
                {
                    _model.vertexAmount += w.worldStruct.numVertices;
                    _model.triangleAmount += w.worldStruct.numTriangles;
                }

                Material_0007[] worldMaterials = w.materialList?.materialList;
                List<Material_0007> materialList = new(worldMaterials?.Length ?? 0);

                if (worldMaterials != null)
                {
                    foreach (var material in worldMaterials)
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

    private void AddAtomic(SharpDevice device, AtomicSector_0009 atomicSector, List<Material_0007> materialList, World_000B world) =>
        RenderWareGeometryMeshAssembler.AddAtomic(this, device, atomicSector, materialList, world);

    internal static VertexColoredTexturedNormalized[] BuildGeometryVertices(
        GeometryStruct_0001 geometryStruct,
        Matrix transformMatrix,
        List<Vector3> vertexListG) =>
        RenderWareGeometryMeshAssembler.BuildGeometryVertices(geometryStruct, transformMatrix, vertexListG);

    private void AddGeometry(SharpDevice device, Geometry_000F g, Matrix transformMatrix) =>
        RenderWareGeometryMeshAssembler.AddGeometry(this, device, g, transformMatrix);

    internal void AddNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, RWSection geo) =>
        _nativeDataDecoder.AddNativeData(device, extension, materialStream, transformMatrix, geo);

    public void AddPS2NativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataPS2 nativeps2, RWSection geo) =>
        _nativeDataDecoder.AddPS2NativeData(device, extension, materialStream, transformMatrix, nativeps2, geo);

    public void AddGameCubeNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataGC n, RWSection geo) =>
        _nativeDataDecoder.AddGameCubeNativeData(device, extension, materialStream, transformMatrix, n, geo);

    internal ShaderResourceView TryResolveSecondaryTexture(MaterialEffectDualTextures dual) =>
        RenderWareSubSetFactory.TryResolveSecondaryTexture(_textureProvider, dual);

    internal static SharpDX.Direct3D.PrimitiveTopology SelectGeometryTopology(bool hasBinMeshes, bool isTriStrip) =>
        RenderWareGeometryMeshAssembler.SelectGeometryTopology(hasBinMeshes, isTriStrip);

    internal static (Vector4 DiffuseColor, string DiffuseTextureName, float DiffuseMult, float AmbientMult) ResolveMaterialSubsetProperties(
        Material_0007 material,
        bool modulateMaterialColor,
        bool requireTextureForColor = false) =>
        RenderWareSubSetFactory.ResolveMaterialSubsetProperties(material, modulateMaterialColor, requireTextureForColor);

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
