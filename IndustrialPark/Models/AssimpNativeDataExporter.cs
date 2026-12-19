using Assimp;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Models;

internal static class AssimpNativeDataExporter
{
    internal static void GetNativeTriangleList(
        Scene scene,
        NativeDataGC n,
        int totalMaterials = 0,
        SharpDX.Matrix? transform = null)
    {
        if (scene == null || n?.attr == null || n.displayList == null)
            return;

        SharpDX.Matrix effectiveTransform = transform ?? SharpDX.Matrix.Identity;
        SharpDX.Matrix normalTransform = AssimpMathAndMaterialHelpers.ComputeNormalTransformMatrix(effectiveTransform);

        List<Vertex3> rawPositions = null;
        List<Vertex3> rawNormals = null;
        List<RenderWareFile.Color> rawColors = null;
        List<Vertex2> rawTexCoords = null;

        bool copiedPositions = false;
        bool copiedNormals = false;
        bool copiedColors = false;
        bool copiedTexCoords = false;

        int posSlot = -1;
        int nrmSlot = -1;
        int clrSlot = -1;
        int texSlot = -1;
        bool hasDuplicateSlots = false;

        VertexAttribute[] attributes = n.attr;
        for (int j = 0; j < attributes.Length; j++)
        {
            VertexAttribute d = attributes[j];
            if (d == null)
                continue;

            switch (d.attr)
            {
                case rwGCNVertexAttribute.rwGCNVA_POS:
                    if (posSlot < 0)
                        posSlot = j;
                    else
                        hasDuplicateSlots = true;
                    if (d is VertexAttribute<Vertex3> posAttr && posAttr.entries != null)
                        rawPositions = CombineAttributeEntries(rawPositions, posAttr.entries, ref copiedPositions);
                    break;
                case rwGCNVertexAttribute.rwGCNVA_NRM:
                    if (nrmSlot < 0)
                        nrmSlot = j;
                    else
                        hasDuplicateSlots = true;
                    if (d is VertexAttribute<Vertex3> nrmAttr && nrmAttr.entries != null)
                        rawNormals = CombineAttributeEntries(rawNormals, nrmAttr.entries, ref copiedNormals);
                    break;
                case rwGCNVertexAttribute.rwGCNVA_CLR0:
                    if (clrSlot < 0)
                        clrSlot = j;
                    else
                        hasDuplicateSlots = true;
                    if (d is VertexAttribute<RenderWareFile.Color> clrAttr && clrAttr.entries != null)
                        rawColors = CombineAttributeEntries(rawColors, clrAttr.entries, ref copiedColors);
                    break;
                case rwGCNVertexAttribute.rwGCNVA_TEX0:
                    if (texSlot < 0)
                        texSlot = j;
                    else
                        hasDuplicateSlots = true;
                    if (d is VertexAttribute<Vertex2> texAttr && texAttr.entries != null)
                        rawTexCoords = CombineAttributeEntries(rawTexCoords, texAttr.entries, ref copiedTexCoords);
                    break;
            }
        }

        System.Numerics.Vector3[] transformedPositions = rawPositions != null && rawPositions.Count > 0
            ? new System.Numerics.Vector3[rawPositions.Count]
            : Array.Empty<System.Numerics.Vector3>();
        for (int i = 0; i < transformedPositions.Length; i++)
        {
            Vertex3 v = rawPositions[i];
            var vt = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), effectiveTransform);
            transformedPositions[i] = new System.Numerics.Vector3(vt.X, vt.Y, vt.Z);
        }

        System.Numerics.Vector3[] transformedNormals = rawNormals != null && rawNormals.Count > 0
            ? new System.Numerics.Vector3[rawNormals.Count]
            : Array.Empty<System.Numerics.Vector3>();
        for (int i = 0; i < transformedNormals.Length; i++)
        {
            Vertex3 v = rawNormals[i];
            var nt = AssimpMathAndMaterialHelpers.TransformNormalWithMatrix(new SharpDX.Vector3(v.X, v.Y, v.Z), normalTransform);
            transformedNormals[i] = new System.Numerics.Vector3(nt.X, nt.Y, nt.Z);
        }

        System.Numerics.Vector4[] transformedColors = rawColors != null && rawColors.Count > 0
            ? new System.Numerics.Vector4[rawColors.Count]
            : Array.Empty<System.Numerics.Vector4>();
        for (int i = 0; i < transformedColors.Length; i++)
        {
            RenderWareFile.Color c = rawColors[i];
            transformedColors[i] = new System.Numerics.Vector4(
                c.R / 255f,
                c.G / 255f,
                c.B / 255f,
                c.A / 255f);
        }

        System.Numerics.Vector3[] transformedTexCoords = rawTexCoords != null && rawTexCoords.Count > 0
            ? new System.Numerics.Vector3[rawTexCoords.Count]
            : Array.Empty<System.Numerics.Vector3>();
        for (int i = 0; i < transformedTexCoords.Length; i++)
        {
            Vertex2 v = rawTexCoords[i];
            transformedTexCoords[i] = new System.Numerics.Vector3(v.X, v.Y, 0f);
        }

        int maxRequiredSlot = Math.Max(Math.Max(posSlot, nrmSlot), Math.Max(clrSlot, texSlot));

        foreach (TriangleDeclaration td in n.displayList)
        {
            if (td?.strips == null)
                continue;

            int materialIndex = td.MaterialIndex + totalMaterials;
            if ((uint)materialIndex >= (uint)scene.Materials.Count)
                continue;

            string materialName = scene.Materials[materialIndex]?.Name ?? "default";
            Mesh mesh = new Mesh(PrimitiveType.Triangle)
            {
                MaterialIndex = materialIndex,
                Name = materialName.Replace("mat_", "mesh_") + "_" + (scene.MeshCount + 1).ToString()
            };

            int estimatedVertices = 0;
            int estimatedFaces = 0;
            for (int s = 0; s < td.strips.Count; s++)
            {
                TriangleStrip tl = td.strips[s];
                if (tl?.indices == null)
                    continue;

                int count = tl.indices.Count;
                estimatedVertices += count;
                if (count > 2)
                    estimatedFaces += count - 2;
            }

            List<System.Numerics.Vector3> meshVertices = mesh.Vertices;
            List<System.Numerics.Vector3> meshNormals = mesh.Normals;
            List<System.Numerics.Vector4> meshColors = clrSlot >= 0 ? mesh.VertexColorChannels[0] : null;
            List<System.Numerics.Vector3> meshTexCoords = texSlot >= 0 ? mesh.TextureCoordinateChannels[0] : null;
            List<Face> meshFaces = mesh.Faces;

            if (estimatedVertices > 0)
            {
                if (posSlot >= 0)
                    meshVertices.Capacity = estimatedVertices;
                if (nrmSlot >= 0)
                    meshNormals.Capacity = estimatedVertices;
                if (meshColors != null)
                    meshColors.Capacity = estimatedVertices;
                if (meshTexCoords != null)
                    meshTexCoords.Capacity = estimatedVertices;
            }

            if (estimatedFaces > 0)
                meshFaces.Capacity = estimatedFaces;

            for (int s = 0; s < td.strips.Count; s++)
            {
                TriangleStrip tl = td.strips[s];
                if (tl?.indices == null)
                    continue;

                int totalVertexIndices = meshVertices.Count;
                int vcount = 0;
                List<ushort[]> stripIndices = tl.indices;

                for (int idx = 0; idx < stripIndices.Count; idx++)
                {
                    ushort[] objectList = stripIndices[idx];
                    if (objectList == null || objectList.Length > attributes.Length)
                        continue;

                    if (!hasDuplicateSlots && objectList.Length > maxRequiredSlot)
                    {
                        if ((posSlot >= 0 && (uint)objectList[posSlot] >= (uint)transformedPositions.Length) ||
                            (nrmSlot >= 0 && (uint)objectList[nrmSlot] >= (uint)transformedNormals.Length) ||
                            (clrSlot >= 0 && (uint)objectList[clrSlot] >= (uint)transformedColors.Length) ||
                            (texSlot >= 0 && (uint)objectList[texSlot] >= (uint)transformedTexCoords.Length))
                            continue;

                        if (posSlot >= 0)
                        {
                            meshVertices.Add(transformedPositions[objectList[posSlot]]);
                            vcount++;
                        }
                        if (nrmSlot >= 0)
                            meshNormals.Add(transformedNormals[objectList[nrmSlot]]);
                        if (clrSlot >= 0)
                            meshColors.Add(transformedColors[objectList[clrSlot]]);
                        if (texSlot >= 0)
                            meshTexCoords.Add(transformedTexCoords[objectList[texSlot]]);
                    }
                    else
                    {
                        if (!IsValidNativeVertexEntry(
                            objectList,
                            attributes,
                            transformedPositions.Length,
                            transformedNormals.Length,
                            transformedColors.Length,
                            transformedTexCoords.Length))
                            continue;

                        for (int j = 0; j < objectList.Length; j++)
                        {
                            VertexAttribute attribute = attributes[j];
                            if (attribute == null)
                                continue;

                            switch (attribute.attr)
                            {
                                case rwGCNVertexAttribute.rwGCNVA_POS:
                                    meshVertices.Add(transformedPositions[objectList[j]]);
                                    vcount++;
                                    break;
                                case rwGCNVertexAttribute.rwGCNVA_NRM:
                                    meshNormals.Add(transformedNormals[objectList[j]]);
                                    break;
                                case rwGCNVertexAttribute.rwGCNVA_CLR0:
                                    meshColors.Add(transformedColors[objectList[j]]);
                                    break;
                                case rwGCNVertexAttribute.rwGCNVA_TEX0:
                                    meshTexCoords.Add(transformedTexCoords[objectList[j]]);
                                    break;
                            }
                        }
                    }
                }

                bool control = true;
                for (int i = 2; i < vcount; i++)
                {
                    int i0 = i - 2 + totalVertexIndices;
                    int i1 = i - 1 + totalVertexIndices;
                    int i2 = i + totalVertexIndices;

                    if (control)
                    {
                        meshFaces.Add(AssimpSceneExporter.CreateTriangleFace(i0, i1, i2));
                        control = false;
                    }
                    else
                    {
                        meshFaces.Add(AssimpSceneExporter.CreateTriangleFace(i0, i2, i1));
                        control = true;
                    }
                }
            }

            if (mesh.FaceCount > 0)
                scene.Meshes.Add(mesh);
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

    private static bool IsValidNativeVertexEntry(
        ushort[] objectList,
        VertexAttribute[] attributes,
        int positionCount,
        int normalCount,
        int colorCount,
        int texCoordCount)
    {
        if (objectList == null || objectList.Length > attributes.Length)
            return false;

        for (int j = 0; j < objectList.Length; j++)
        {
            VertexAttribute attribute = attributes[j];
            if (attribute == null)
                continue;

            int attrIndex = objectList[j];
            switch (attribute.attr)
            {
                case rwGCNVertexAttribute.rwGCNVA_POS:
                    if ((uint)attrIndex >= (uint)positionCount)
                        return false;
                    break;
                case rwGCNVertexAttribute.rwGCNVA_NRM:
                    if ((uint)attrIndex >= (uint)normalCount)
                        return false;
                    break;
                case rwGCNVertexAttribute.rwGCNVA_CLR0:
                    if ((uint)attrIndex >= (uint)colorCount)
                        return false;
                    break;
                case rwGCNVertexAttribute.rwGCNVA_TEX0:
                    if ((uint)attrIndex >= (uint)texCoordCount)
                        return false;
                    break;
            }
        }

        return true;
    }
}
