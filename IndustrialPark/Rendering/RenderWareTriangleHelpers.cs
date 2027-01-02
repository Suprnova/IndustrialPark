using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.Rendering;

/// <summary>
/// Pure static triangle, strip, material, and dual-texture helper functions shared across RenderWare geometry builders and decoders.
/// </summary>
public static class RenderWareTriangleHelpers
{
    internal static Material_0007 GetMaterialAt(List<Material_0007> materialStream, int materialIndex, string context)
    {
        if (materialStream == null || materialStream.Count == 0)
            throw new InvalidDataException($"RenderWare {context} has no materials (material stream is null or empty).");
        if (materialIndex < 0 || materialIndex >= materialStream.Count)
            throw new InvalidDataException($"RenderWare {context} references out-of-range material index {materialIndex} (material count: {materialStream.Count}).");
        return materialStream[materialIndex];
    }

    public static Vector3 TransformNormal(Vector3 normal, Matrix transformMatrix)
    {
        if (normal == Vector3.Zero)
            return Vector3.Zero;

        Vector3 transformed = Vector3.TransformNormal(normal, transformMatrix);
        float lengthSquared = transformed.LengthSquared();
        if (!float.IsFinite(lengthSquared) || lengthSquared <= 0f)
            return Vector3.Zero;

        transformed /= MathF.Sqrt(lengthSquared);
        return float.IsFinite(transformed.X) && float.IsFinite(transformed.Y) && float.IsFinite(transformed.Z)
            ? transformed
            : Vector3.Zero;
    }

    public static void AppendTriangleStrip<T>(List<T> target, int subsetStartIndex, IReadOnlyList<T> strip)
    {
        if (target == null || strip == null || strip.Count == 0)
            return;

        if (target.Count > subsetStartIndex)
        {
            int localCount = target.Count - subsetStartIndex;
            T last = target[^1];
            target.Add(last);
            if ((localCount & 1) != 0)
                target.Add(last);
            target.Add(strip[0]);
        }

        for (int i = 0; i < strip.Count; i++)
            target.Add(strip[i]);
    }

    internal static void AppendGameCubeTriangleStrip<TVertex>(List<TVertex> target, int subsetStartIndex, IReadOnlyList<TVertex> strip) =>
        AppendTriangleStrip(target, subsetStartIndex, strip);

    internal static void AppendBinMeshIndices(
        List<int> indexList,
        List<PickingTriangle> triangleList,
        int subsetStartIndex,
        IReadOnlyList<BinMesh> materialBinMeshes,
        bool isTriStrip,
        int materialIndex = 0,
        int triangleListOffset = 0)
    {
        if (materialBinMeshes == null || materialBinMeshes.Count == 0)
            return;

        int runningLocalIndices = indexList != null ? Math.Max(0, indexList.Count - subsetStartIndex) : 0;
        int additionalIndices = 0;
        int additionalTriangles = 0;
        for (int j = 0; j < materialBinMeshes.Count; j++)
        {
            int[] stripIndices = materialBinMeshes[j].vertexIndices;
            if (stripIndices == null || stripIndices.Length == 0)
                continue;

            if (isTriStrip)
            {
                if (indexList != null)
                {
                    int bridge = runningLocalIndices > 0 ? ((runningLocalIndices & 1) != 0 ? 3 : 2) : 0;
                    additionalIndices += bridge + stripIndices.Length;
                    runningLocalIndices += bridge + stripIndices.Length;
                }
                if (triangleList != null && stripIndices.Length >= 3)
                    additionalTriangles += stripIndices.Length - 2;
            }
            else
            {
                if (indexList != null)
                    additionalIndices += stripIndices.Length;
                if (triangleList != null)
                    additionalTriangles += stripIndices.Length / 3;
            }
        }

        if (indexList != null && additionalIndices > 0)
            indexList.EnsureCapacity(indexList.Count + additionalIndices);
        if (triangleList != null && additionalTriangles > 0)
            triangleList.EnsureCapacity(triangleList.Count + additionalTriangles);

        for (int j = 0; j < materialBinMeshes.Count; j++)
        {
            int[] stripIndices = materialBinMeshes[j].vertexIndices;
            if (stripIndices == null || stripIndices.Length == 0)
                continue;

            if (isTriStrip)
            {
                if (indexList != null)
                    AppendTriangleStrip(indexList, subsetStartIndex, stripIndices);
                AppendFilteredTriangleStrip(triangleList, stripIndices.AsSpan(), materialIndex: materialIndex, offset: triangleListOffset);
            }
            else
            {
                indexList?.AddRange(stripIndices);
                AppendFilteredTriangleList(triangleList, stripIndices.AsSpan(), materialIndex: materialIndex, offset: triangleListOffset);
            }
        }
    }

    internal static bool TryToInt32Index(int index, int offset, out int result)
    {
        long adjusted = (long)index + offset;
        if (adjusted < 0 || adjusted > int.MaxValue)
        {
            result = 0;
            return false;
        }

        result = (int)adjusted;
        return true;
    }

    internal static void AppendNonDegenerateStripTriangles(
        List<PickingTriangle> target,
        IReadOnlyList<Vector3> positions,
        int startIndex,
        int vertexCount,
        int indexOffset = 0,
        int materialIndex = 0)
    {
        if (target == null || positions == null || startIndex < 0 || vertexCount < 3)
            return;

        int maxLocalCount = positions.Count - startIndex;
        int limit = vertexCount < maxLocalCount ? vertexCount : maxLocalCount;
        if (limit < 3)
            return;

        target.EnsureCapacity(target.Count + (limit - 2));

        for (int localIndex = 2; localIndex < limit; localIndex++)
        {
            int i0 = startIndex + localIndex - 2;
            int i1 = startIndex + localIndex - 1;
            int i2 = startIndex + localIndex;

            Vector3 p0 = positions[i0];
            Vector3 p1 = positions[i1];
            Vector3 p2 = positions[i2];

            if (p0 == p1 || p1 == p2 || p0 == p2)
                continue;

            if (!TryToInt32Index(i0, indexOffset, out int v0) ||
                !TryToInt32Index(i1, indexOffset, out int v1) ||
                !TryToInt32Index(i2, indexOffset, out int v2))
                continue;

            if ((localIndex & 1) == 0)
                target.Add(new PickingTriangle(materialIndex, v0, v1, v2));
            else
                target.Add(new PickingTriangle(materialIndex, v1, v0, v2));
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

    internal static void AppendFilteredTriangleList(List<PickingTriangle> target, int[] indices, int materialIndex = 0, int offset = 0)
    {
        if (target == null || indices == null)
            return;

        AppendFilteredTriangleList(target, indices.AsSpan(), materialIndex, offset);
    }

    internal static void AppendFilteredTriangleList(List<PickingTriangle> target, ReadOnlySpan<int> indices, int materialIndex = 0, int offset = 0)
    {
        if (target == null || indices.Length < 3)
            return;

        target.EnsureCapacity(target.Count + (indices.Length / 3));

        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            if (!TryToInt32Index(indices[i], offset, out int v1) ||
                !TryToInt32Index(indices[i + 1], offset, out int v2) ||
                !TryToInt32Index(indices[i + 2], offset, out int v3))
                continue;

            target.Add(new PickingTriangle(materialIndex, v1, v2, v3));
        }
    }

    internal static void AppendFilteredTriangleStrip(List<PickingTriangle> target, int[] indices, int materialIndex = 0, int offset = 0)
    {
        if (target == null || indices == null)
            return;

        AppendFilteredTriangleStrip(target, indices.AsSpan(), materialIndex, offset);
    }

    internal static void AppendFilteredTriangleStrip(List<PickingTriangle> target, ReadOnlySpan<int> indices, int materialIndex = 0, int offset = 0)
    {
        if (target == null || indices.Length < 3)
            return;

        target.EnsureCapacity(target.Count + (indices.Length - 2));

        for (int i = 2; i < indices.Length; i++)
        {
            int raw0 = indices[i - 2];
            int raw1 = indices[i - 1];
            int raw2 = indices[i];
            if (IsDegenerate(raw0, raw1, raw2))
                continue;

            if (!TryToInt32Index(raw0, offset, out int v0) ||
                !TryToInt32Index(raw1, offset, out int v1) ||
                !TryToInt32Index(raw2, offset, out int v2))
                continue;

            if (i % 2 == 0)
                target.Add(new PickingTriangle(materialIndex, v0, v1, v2));
            else
                target.Add(new PickingTriangle(materialIndex, v1, v0, v2));
        }
    }

    public static List<PickingTriangle> FilterTriangleList(int[] indices, int materialIndex = 0, int offset = 0)
    {
        List<PickingTriangle> triangles = new();
        AppendFilteredTriangleList(triangles, indices, materialIndex, offset);
        return triangles;
    }

    public static List<PickingTriangle> FilterTriangleStrip(int[] indices, int materialIndex = 0, int offset = 0)
    {
        List<PickingTriangle> triangles = new();
        AppendFilteredTriangleStrip(triangles, indices, materialIndex, offset);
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
