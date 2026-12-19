using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark;

/// <summary>
/// Decodes PS2 RenderWare native geometry data into GPU meshes, picking triangles, and subsets.
/// </summary>
internal static class RenderWarePs2NativeDecoder
{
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

    internal static void AddPS2NativeData(
        RenderWareGeometryBuilder builder,
        SharpDevice device,
        Extension_0003 extension,
        List<Material_0007> materialStream,
        Matrix transformMatrix,
        NativeDataPS2 nativeps2,
        RWSection geo)
    {
        Material_0007 material = RenderWareTriangleHelpers.GetMaterialAt(materialStream, 0, "PS2 native data");
        var model = builder.Model;
        int vertexStart = model.vertexListG.Count;
        int triangleStart = model.triangleList.Count;

        var (useLights, usePrelight, modulateMaterialColor) = RenderWareSubSetFactory.GetRenderFlags(geo);

        int triangleListOffset = builder.TriangleListOffset;
        List<VertexColoredTexturedNormalized> vertexList = DecodePS2NativeGeometry(
            nativeps2,
            transformMatrix,
            model.vertexListG,
            model.triangleList,
            ref triangleListOffset);
        builder.TriangleListOffset = triangleListOffset;

        List<SharpSubSet> subSetList = new List<SharpSubSet>(1)
        {
            RenderWareSubSetFactory.CreateSubSet(
                startIndex: 0,
                indexCount: vertexList.Count,
                material,
                builder.TextureProvider,
                modulateMaterialColor,
                requireTextureForColor: geo is World_000B,
                enablePrelight: usePrelight,
                enableLights: useLights,
                useMaterialSurfaceMultipliers: true,
                includeLightmap: false)
        };

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            model.vertexListG,
            vertexStart,
            model.vertexListG.Count - vertexStart,
            triangleStart,
            model.triangleList.Count - triangleStart);

        if (device != null && vertexList.Count > 0)
            model.AddToMeshList(SharpMesh.Create(device, vertexList.ToArray(), subSetList), bounds);
        else
            model.AddToMeshList(null, bounds);
    }
}
