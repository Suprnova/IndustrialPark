using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark;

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
