using Assimp;
using RenderWareFile;
using RenderWareFile.Sections;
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

        List<Vertex3> vertexListInit = new();
        List<Vertex3> normalListInit = new();
        List<RenderWareFile.Color> colorListInit = new();
        List<Vertex2> textCoordListInit = new();

        foreach (VertexAttribute d in n.attr)
        {
            if (d == null)
                continue;

            if (d.attr == rwGCNVertexAttribute.rwGCNVA_POS && d is VertexAttribute<Vertex3> posAttr && posAttr.entries != null)
            {
                foreach (var v in posAttr.entries)
                    vertexListInit.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_NRM && d is VertexAttribute<Vertex3> nrmAttr && nrmAttr.entries != null)
            {
                foreach (var v in nrmAttr.entries)
                    normalListInit.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_CLR0 && d is VertexAttribute<RenderWareFile.Color> clrAttr && clrAttr.entries != null)
            {
                foreach (var c in clrAttr.entries)
                    colorListInit.Add(c);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_TEX0 && d is VertexAttribute<Vertex2> texAttr && texAttr.entries != null)
            {
                foreach (var v in texAttr.entries)
                    textCoordListInit.Add(v);
            }
        }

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

            foreach (TriangleStrip tl in td.strips)
            {
                if (tl?.indices == null)
                    continue;

                int totalVertexIndices = mesh.VertexCount;
                int vcount = 0;

                foreach (ushort[] objectList in tl.indices)
                {
                    if (!IsValidNativeVertexEntry(objectList, n.attr, vertexListInit.Count, normalListInit.Count, colorListInit.Count, textCoordListInit.Count))
                        continue;

                    for (int j = 0; j < objectList.Length; j++)
                    {
                        VertexAttribute attribute = n.attr[j];
                        if (attribute == null)
                            continue;

                        if (attribute.attr == rwGCNVertexAttribute.rwGCNVA_POS)
                        {
                            var v = vertexListInit[objectList[j]];
                            var vt = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), effectiveTransform);
                            mesh.Vertices.Add(new System.Numerics.Vector3(vt.X, vt.Y, vt.Z));
                            vcount++;
                        }
                        else if (attribute.attr == rwGCNVertexAttribute.rwGCNVA_NRM)
                        {
                            var v = normalListInit[objectList[j]];
                            var nt = AssimpMathAndMaterialHelpers.TransformNormalWithMatrix(new SharpDX.Vector3(v.X, v.Y, v.Z), normalTransform);
                            mesh.Normals.Add(new System.Numerics.Vector3(nt.X, nt.Y, nt.Z));
                        }
                        else if (attribute.attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
                        {
                            var c = colorListInit[objectList[j]];
                            mesh.VertexColorChannels[0].Add(new System.Numerics.Vector4(
                                c.R / 255f,
                                c.G / 255f,
                                c.B / 255f,
                                c.A / 255f));
                        }
                        else if (attribute.attr == rwGCNVertexAttribute.rwGCNVA_TEX0)
                        {
                            var v = textCoordListInit[objectList[j]];
                            mesh.TextureCoordinateChannels[0].Add(new System.Numerics.Vector3(v.X, v.Y, 0f));
                        }
                    }
                }

                bool control = true;
                for (int i = 2; i < vcount; i++)
                {
                    if (control)
                    {
                        mesh.Faces.Add(new Face(new int[] {
                            i - 2 + totalVertexIndices,
                            i - 1 + totalVertexIndices,
                            i + totalVertexIndices
                        }));

                        control = false;
                    }
                    else
                    {
                        mesh.Faces.Add(new Face(new int[] {
                            i - 2 + totalVertexIndices,
                            i + totalVertexIndices,
                            i - 1 + totalVertexIndices
                        }));

                        control = true;
                    }
                }
            }

            if (mesh.FaceCount > 0)
                scene.Meshes.Add(mesh);
        }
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
