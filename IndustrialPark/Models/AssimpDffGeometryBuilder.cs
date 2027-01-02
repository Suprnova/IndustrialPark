using Assimp;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Linq;
using IndustrialPark.Rendering;

namespace IndustrialPark.Models;

internal static class AssimpDffGeometryBuilder
{
    internal static bool TryResolveTriangleIndices(
        Face face,
        int meshVertexCount,
        int vertexOffset,
        out ushort v0,
        out ushort v1,
        out ushort v2)
    {
        if (face == null || face.IndexCount != 3 || meshVertexCount <= 0 || vertexOffset < 0)
        {
            v0 = v1 = v2 = 0;
            return false;
        }

        var faceIndices = face.Indices;
        int raw0 = faceIndices[0];
        int raw1 = faceIndices[1];
        int raw2 = faceIndices[2];
        if ((uint)raw0 >= (uint)meshVertexCount ||
            (uint)raw1 >= (uint)meshVertexCount ||
            (uint)raw2 >= (uint)meshVertexCount)
        {
            v0 = v1 = v2 = 0;
            return false;
        }

        long offset0 = (long)raw0 + vertexOffset;
        long offset1 = (long)raw1 + vertexOffset;
        long offset2 = (long)raw2 + vertexOffset;
        if ((ulong)offset0 > ushort.MaxValue ||
            (ulong)offset1 > ushort.MaxValue ||
            (ulong)offset2 > ushort.MaxValue)
        {
            v0 = v1 = v2 = 0;
            return false;
        }

        v0 = (ushort)offset0;
        v1 = (ushort)offset1;
        v2 = (ushort)offset2;
        return true;
    }

    internal static void AppendGeometryTriangles(
        Mesh m,
        int totalVertices,
        int materialIndex,
        List<RenderWareFile.Triangle> triangles)
    {
        if ((uint)materialIndex > ushort.MaxValue)
            return;

        ushort rwMaterialIndex = (ushort)materialIndex;
        var faces = m.Faces;
        int meshVertexCount = m.VertexCount;
        for (int i = 0; i < faces.Count; i++)
        {
            if (TryResolveTriangleIndices(faces[i], meshVertexCount, totalVertices, out ushort v0, out ushort v1, out ushort v2))
                triangles.Add(new RenderWareFile.Triangle(rwMaterialIndex, v0, v1, v2));
        }
    }

    internal static void AppendBinMeshAndTriangles(
        Mesh m, int totalVertices, int materialIndex, bool geoTriangles,
        Assimp_IO.TryGenerateStripsDelegate tryGenerateStrips, ref bool geometryTristrip,
        List<int> indices, List<(int MaterialIndex, int[] Indices)> geometryListMeshes,
        List<BinMesh> binMeshes, List<RenderWareFile.Triangle> triangles)
    {
        var faces = m.Faces;
        int meshVertexCount = m.VertexCount;
        for (int i = 0; i < faces.Count; i++)
        {
            if (TryResolveTriangleIndices(faces[i], meshVertexCount, totalVertices, out ushort v0, out ushort v1, out ushort v2))
            {
                indices.Add(v0);
                indices.Add(v1);
                indices.Add(v2);
            }
        }

        if (indices.Count == 0)
            return;

        int[] listIndices = indices.ToArray();
        geometryListMeshes.Add((materialIndex, listIndices));

        ushort[] inputIndices = new ushort[indices.Count];
        for (int i = 0; i < indices.Count; i++)
            inputIndices[i] = (ushort)indices[i];

        bool stripified;
        int[] stripifiedIndices;
        if (tryGenerateStrips != null)
        {
            stripified = tryGenerateStrips(inputIndices, !geometryTristrip, out stripifiedIndices);
        }
        else
        {
            var stripifier = new NvTriStripDotNet.NvStripifier()
            {
                StitchStrips = true, CacheSize = 16, ListsOnly = !geometryTristrip, UseRestart = false
            };

            if (stripifier.GenerateStrips(inputIndices, out NvTriStripDotNet.PrimitiveGroup[] primitives, true))
            {
                stripified = true;
                int totalStripIndices = 0;
                for (int p = 0; p < primitives.Length; p++) totalStripIndices += primitives[p].Indices.Length;

                stripifiedIndices = new int[totalStripIndices];
                int writePos = 0;
                for (int p = 0; p < primitives.Length; p++)
                {
                    var groupIndices = primitives[p].Indices;
                    for (int j = 0; j < groupIndices.Length; j++) stripifiedIndices[writePos++] = groupIndices[j];
                }
            }
            else
            {
                stripified = false;
                stripifiedIndices = [];
            }
        }

        bool rebuiltBinMeshes = false;
        if (stripified)
        {
            binMeshes.Add(new BinMesh() { materialIndex = materialIndex, indexCount = stripifiedIndices.Length, vertexIndices = stripifiedIndices });
        }
        else if (geometryTristrip)
        {
            geometryTristrip = false;
            rebuiltBinMeshes = true;
            binMeshes.Clear();
            foreach (var listMesh in geometryListMeshes)
                binMeshes.Add(new BinMesh() { materialIndex = listMesh.MaterialIndex, indexCount = listMesh.Indices.Length, vertexIndices = listMesh.Indices });
        }
        else
        {
            binMeshes.Add(new BinMesh() { materialIndex = materialIndex, indexCount = listIndices.Length, vertexIndices = listIndices });
        }

        if (geoTriangles)
        {
            if (rebuiltBinMeshes)
            {
                triangles.Clear();
                foreach (BinMesh rebuiltMesh in binMeshes)
                {
                    var filteredTriangles = RenderWareModelFile.FilterTriangleList(rebuiltMesh.vertexIndices, rebuiltMesh.materialIndex);
                    foreach (PickingTriangle tri in filteredTriangles)
                        if (tri.TryToRenderWareTriangle(out RenderWareFile.Triangle rwTri))
                            triangles.Add(rwTri);
                }
            }
            else
            {
                var filteredTriangles = geometryTristrip
                    ? RenderWareModelFile.FilterTriangleStrip(binMeshes[^1].vertexIndices, materialIndex)
                    : RenderWareModelFile.FilterTriangleList(binMeshes[^1].vertexIndices, materialIndex);
                foreach (PickingTriangle tri in filteredTriangles)
                    if (tri.TryToRenderWareTriangle(out RenderWareFile.Triangle rwTri))
                        triangles.Add(rwTri);
            }
        }

        indices.Clear();
    }

    internal static Geometry_000F ToGeometry(Material_0007[] materials,
        Vertex3[] vertices, Vertex3[] normals, Vertex2[] textCoords, Vertex2[] textCoords2, RenderWareFile.Color[] vertexColors,
        RenderWareFile.Triangle[] triangles, BinMesh[] binMeshes, bool isTristrip, bool ignoreMeshColor)
    {
        SharpDX.BoundingSphere boundingSphere = AssimpMathAndMaterialHelpers.ComputeBoundingSphere(vertices);

        return new Geometry_000F(
            materialList: new MaterialList_0008(materials),
            geometryStruct: new GeometryStruct_0001()
            {
                geometryFlags =
                    GeometryFlags.rpGEOMETRYLIGHTS |
                    (textCoords2.Any() ? GeometryFlags.rpGEOMETRYTEXTURED2 : (textCoords.Any() ? GeometryFlags.rpGEOMETRYTEXTURED : 0)) |
                    (vertexColors.Any() ? GeometryFlags.rpGEOMETRYPRELIT : 0) |
                    GeometryFlags.rpGEOMETRYPOSITIONS |
                    (isTristrip ? GeometryFlags.rpGEOMETRYTRISTRIP : 0) |
                    (normals.Any() ? GeometryFlags.rpGEOMETRYNORMALS : 0) |
                    (ignoreMeshColor ? 0 : GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR),
                numTriangles = triangles.Length, numVertices = vertices.Length, numMorphTargets = 1,
                ambient = 1f, specular = 1f, diffuse = 1f,
                vertexColors = vertexColors, textCoords = textCoords, textCoords2 = textCoords2, triangles = triangles,
                morphTargets =
                [
                    new MorphTarget()
                    {
                        hasNormals = Convert.ToInt32(normals.Any()), hasVertices = 1,
                        sphereCenter = new Vertex3(boundingSphere.Center.X, boundingSphere.Center.Y, boundingSphere.Center.Z),
                        radius = boundingSphere.Radius, vertices = vertices, normals = normals
                    }
                ]
            },
            geometryExtension: new Extension_0003(binMeshes.Any() ?
            [
                new BinMeshPLG_050E()
                {
                    binMeshHeaderFlags = isTristrip ? BinMeshHeaderFlags.TriangleStrip : BinMeshHeaderFlags.TriangleList,
                    numMeshes = binMeshes.Length,
                    totalIndexCount = binMeshes.Sum(b => b.indexCount),
                    binMeshList = binMeshes
                }
            ] : []));
    }

    internal static RWSection ToClump(List<Geometry_000F> geometries, bool atomicNeedsMaterialEffects) =>
        new Clump_0010(
            frameList: new FrameList_000E([new Frame()], [.. Enumerable.Range(0, 1).Select(_ => new Extension_0003())]),
            geometryList: new GeometryList_001A(geometries.ToArray()),
            atomicList: [.. Enumerable.Range(0, geometries.Count).Select(i => new Atomic_0014()
            {
                atomicStruct = new AtomicStruct_0001(0, i, AtomicFlags.CollisionTestAndRender),
                atomicExtension = new Extension_0003(atomicNeedsMaterialEffects
                    ? new MaterialEffectsPLG_0120[] { new MaterialEffectsPLG_0120() { isAtomicExtension = true, value = (MaterialEffectType)1 } }
                    : Array.Empty<MaterialEffectsPLG_0120>())
            })],
            clumpExtension: new Extension_0003());
}
