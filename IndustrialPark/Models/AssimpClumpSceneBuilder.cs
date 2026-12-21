using Assimp;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Buffers;
using System.Collections.Generic;

namespace IndustrialPark.Models;

/// <summary>
/// Converts RenderWare Clump and Geometry sections (including two-pass BinMeshPLG_050E meshes) into Assimp scene meshes.
/// </summary>
internal static class AssimpClumpSceneBuilder
{
    internal static void ClumpToScene(Scene scene, Clump_0010 clump, string textureExtension, SharpDX.Matrix worldTransform)
    {
        Geometry_000F[] geometries = clump?.geometryList?.geometryList;
        if (geometries == null || geometries.Length == 0)
            return;

        Atomic_0014[] atomics = clump.atomicList;
        if (atomics != null && atomics.Length > 0)
        {
            foreach (Atomic_0014 atomic in atomics)
            {
                if (atomic?.atomicStruct == null)
                    continue;

                int geometryIndex = atomic.atomicStruct.geometryIndex;
                if (geometryIndex < 0 || geometryIndex >= geometries.Length)
                    continue;

                SharpDX.Matrix transformMatrix = RenderWareModelFile.CreateMatrix(clump.frameList, atomic.atomicStruct.frameIndex);
                ClumpGeometryToScene(scene, geometries[geometryIndex], textureExtension, transformMatrix, worldTransform);
            }
        }
        else
        {
            for (int i = 0; i < geometries.Length; i++)
                ClumpGeometryToScene(scene, geometries[i], textureExtension, SharpDX.Matrix.Identity, worldTransform);
        }
    }

    internal static void ClumpGeometryToScene(Scene scene, Geometry_000F geometry, string textureExtension, SharpDX.Matrix transformMatrix, SharpDX.Matrix worldTransform)
    {
        if (geometry?.geometryStruct == null)
            return;

        int totalMaterials = scene.Materials.Count;
        SharpDX.Matrix combinedTransform = transformMatrix * worldTransform;
        SharpDX.Matrix normalTransform = AssimpMathAndMaterialHelpers.ComputeNormalTransformMatrix(combinedTransform);

        var geo = geometry.geometryStruct;
        var ext = geometry.geometryExtension;
        var matList = geometry.materialList?.materialList ?? [];

        for (int j = 0; j < matList.Length; j++)
        {
            Material material = AssimpMathAndMaterialHelpers.CreateAssimpMaterial(
                matList[j],
                textureExtension,
                "default",
                out _);

            scene.Materials.Add(material);
        }

        if ((geo.geometryFlags & GeometryFlags.rpGEOMETRYNATIVE) != 0)
        {
            if (ext?.extensionSectionList != null)
            {
                foreach (RWSection rws in ext.extensionSectionList)
                    if (rws is NativeDataPLG_0510 native && native.nativeDataStruct != null)
                        if (native.nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                        {
                            if (native.nativeDataStruct.nativeData != null)
                                AssimpNativeDataExporter.GetNativeTriangleList(scene, native.nativeDataStruct.nativeData, totalMaterials, combinedTransform);
                        }
                        else
                            throw new Exception("Unable to find native data section");
            }
            return;
        }

        if (matList.Length == 0)
            return;

        Vertex3[] vertices = geo.morphTargets != null && geo.morphTargets.Length > 0
            ? geo.morphTargets[0].vertices ?? []
            : [];
        bool hasNormals = (geo.geometryFlags & GeometryFlags.rpGEOMETRYNORMALS) != 0
            && geo.morphTargets != null
            && geo.morphTargets.Length > 0
            && geo.morphTargets[0].normals != null;
        Vertex3[] normals = hasNormals ? geo.morphTargets[0].normals : [];
        bool hasTexCoords1 = (geo.geometryFlags & (GeometryFlags.rpGEOMETRYTEXTURED | GeometryFlags.rpGEOMETRYTEXTURED2)) != 0
            && geo.textCoords != null;
        Vertex2[] texCoords1 = hasTexCoords1 ? geo.textCoords : [];
        bool hasTexCoords2 = (geo.geometryFlags & GeometryFlags.rpGEOMETRYTEXTURED2) != 0
            && geo.textCoords2 != null;
        Vertex2[] texCoords2 = hasTexCoords2 ? geo.textCoords2 : [];
        bool hasVertexColors = (geo.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0
            && geo.vertexColors != null;
        RenderWareFile.Color[] vertexColors = hasVertexColors ? geo.vertexColors : [];

        Mesh[] meshes = new Mesh[matList.Length];
        Dictionary<int, int>[] vertexMaps = new Dictionary<int, int>[matList.Length];

        int RemapVertex(Mesh mesh, Dictionary<int, int> vertexMap, int geoVertexIndex)
        {
            if (vertexMap.TryGetValue(geoVertexIndex, out int mappedIndex))
                return mappedIndex;

            mappedIndex = mesh.VertexCount;
            vertexMap[geoVertexIndex] = mappedIndex;

            Vertex3 v = vertices[geoVertexIndex];
            var vt = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), combinedTransform);
            mesh.Vertices.Add(new System.Numerics.Vector3(vt.X, vt.Y, vt.Z));

            if (hasNormals && geoVertexIndex < normals.Length)
            {
                Vertex3 n = normals[geoVertexIndex];
                var nt = AssimpMathAndMaterialHelpers.TransformNormalWithMatrix(new SharpDX.Vector3(n.X, n.Y, n.Z), normalTransform);
                mesh.Normals.Add(new System.Numerics.Vector3(nt.X, nt.Y, nt.Z));
            }

            if (hasTexCoords1 && geoVertexIndex < texCoords1.Length)
            {
                Vertex2 uv = texCoords1[geoVertexIndex];
                mesh.TextureCoordinateChannels[0].Add(new System.Numerics.Vector3(uv.X, uv.Y, 0f));
            }

            if (hasTexCoords2 && geoVertexIndex < texCoords2.Length)
            {
                Vertex2 uv2 = texCoords2[geoVertexIndex];
                mesh.TextureCoordinateChannels[1].Add(new System.Numerics.Vector3(uv2.X, uv2.Y, 0f));
            }

            if (hasVertexColors && geoVertexIndex < vertexColors.Length)
            {
                RenderWareFile.Color color = vertexColors[geoVertexIndex];
                mesh.VertexColorChannels[0].Add(new System.Numerics.Vector4(
                    color.R / 255f,
                    color.G / 255f,
                    color.B / 255f,
                    color.A / 255f));
            }

            return mappedIndex;
        }

        void AddTriangle(int materialIndex, int v1, int v2, int v3)
        {
            if ((uint)materialIndex >= (uint)matList.Length)
                return;
            if ((uint)v1 >= (uint)vertices.Length || (uint)v2 >= (uint)vertices.Length || (uint)v3 >= (uint)vertices.Length)
                return;

            Mesh mesh = meshes[materialIndex];
            Dictionary<int, int> vertexMap = vertexMaps[materialIndex];
            if (mesh == null)
            {
                Material material = scene.Materials[materialIndex + totalMaterials];
                mesh = new Mesh(PrimitiveType.Triangle)
                {
                    MaterialIndex = materialIndex + totalMaterials,
                    Name = "mesh_" + material.Name.Replace("mat_", "")
                };
                vertexMap = new Dictionary<int, int>();
                meshes[materialIndex] = mesh;
                vertexMaps[materialIndex] = vertexMap;
            }

            int mapped1 = RemapVertex(mesh, vertexMap, v1);
            int mapped2 = RemapVertex(mesh, vertexMap, v2);
            int mapped3 = RemapVertex(mesh, vertexMap, v3);

            mesh.Faces.Add(AssimpSceneExporter.CreateTriangleFace(mapped1, mapped2, mapped3));
        }

        void InitializeMeshesFromCounts(int[] faceCounts, int[] uniqueVertexCounts)
        {
            bool preSizeNormals = hasNormals && normals.Length > 0;
            bool preSizeTexCoords1 = hasTexCoords1 && texCoords1.Length > 0;
            bool preSizeTexCoords2 = hasTexCoords2 && texCoords2.Length > 0;
            bool preSizeVertexColors = hasVertexColors && vertexColors.Length > 0;

            for (int m = 0; m < faceCounts.Length; m++)
            {
                if (faceCounts[m] <= 0)
                    continue;

                int uniqueVertexCount = uniqueVertexCounts[m];
                Material material = scene.Materials[m + totalMaterials];
                Mesh mesh = new Mesh(PrimitiveType.Triangle)
                {
                    MaterialIndex = m + totalMaterials,
                    Name = "mesh_" + material.Name.Replace("mat_", "")
                };
                mesh.Faces.Capacity = faceCounts[m];
                mesh.Vertices.Capacity = uniqueVertexCount;
                if (preSizeNormals)
                    mesh.Normals.Capacity = uniqueVertexCount;
                if (preSizeTexCoords1)
                    mesh.TextureCoordinateChannels[0].Capacity = uniqueVertexCount;
                if (preSizeTexCoords2)
                    mesh.TextureCoordinateChannels[1].Capacity = uniqueVertexCount;
                if (preSizeVertexColors)
                    mesh.VertexColorChannels[0].Capacity = uniqueVertexCount;
                meshes[m] = mesh;
                vertexMaps[m] = new Dictionary<int, int>(uniqueVertexCount);
            }
        }

        if (geo.triangles != null && geo.triangles.Length > 0)
        {
            if (vertices.Length > 0)
            {
                int[] faceCounts = new int[matList.Length];
                int[] uniqueVertexCounts = new int[matList.Length];
                int[] vertexStamp = ArrayPool<int>.Shared.Rent(vertices.Length);
                try
                {
                    Array.Clear(vertexStamp, 0, vertices.Length);
                    int currentMaterial = -1;
                    bool[] interleavedMaterials = null;
                    int interleavedCount = 0;

                    for (int i = 0; i < geo.triangles.Length; i++)
                    {
                        RenderWareFile.Triangle t = geo.triangles[i];
                        int mat = t.materialIndex;
                        if ((uint)mat >= (uint)matList.Length)
                            continue;
                        int v1 = t.vertex1;
                        int v2 = t.vertex2;
                        int v3 = t.vertex3;
                        if ((uint)v1 >= (uint)vertices.Length || (uint)v2 >= (uint)vertices.Length || (uint)v3 >= (uint)vertices.Length)
                            continue;

                        if (mat != currentMaterial)
                        {
                            if (faceCounts[mat] > 0)
                            {
                                interleavedMaterials ??= new bool[matList.Length];
                                if (!interleavedMaterials[mat])
                                {
                                    interleavedMaterials[mat] = true;
                                    interleavedCount++;
                                }
                            }
                            currentMaterial = mat;
                        }

                        faceCounts[mat]++;
                        int stamp = mat + 1;
                        if (vertexStamp[v1] != stamp) { vertexStamp[v1] = stamp; uniqueVertexCounts[mat]++; }
                        if (vertexStamp[v2] != stamp) { vertexStamp[v2] = stamp; uniqueVertexCounts[mat]++; }
                        if (vertexStamp[v3] != stamp) { vertexStamp[v3] = stamp; uniqueVertexCounts[mat]++; }
                    }

                    if (interleavedMaterials != null)
                    {
                        if (interleavedCount <= 64)
                        {
                            int nextStamp = matList.Length + 1;
                            for (int m = 0; m < interleavedMaterials.Length; m++)
                            {
                                if (!interleavedMaterials[m])
                                    continue;

                                int stamp = ++nextStamp;
                                int uniqueCount = 0;
                                for (int i = 0; i < geo.triangles.Length; i++)
                                {
                                    RenderWareFile.Triangle t = geo.triangles[i];
                                    if (t.materialIndex != m)
                                        continue;
                                    int v1 = t.vertex1;
                                    int v2 = t.vertex2;
                                    int v3 = t.vertex3;
                                    if ((uint)v1 >= (uint)vertices.Length || (uint)v2 >= (uint)vertices.Length || (uint)v3 >= (uint)vertices.Length)
                                        continue;

                                    if (vertexStamp[v1] != stamp) { vertexStamp[v1] = stamp; uniqueCount++; }
                                    if (vertexStamp[v2] != stamp) { vertexStamp[v2] = stamp; uniqueCount++; }
                                    if (vertexStamp[v3] != stamp) { vertexStamp[v3] = stamp; uniqueCount++; }
                                }

                                uniqueVertexCounts[m] = uniqueCount;
                            }
                        }
                        else
                        {
                            for (int m = 0; m < interleavedMaterials.Length; m++)
                            {
                                if (interleavedMaterials[m] && uniqueVertexCounts[m] > vertices.Length)
                                    uniqueVertexCounts[m] = vertices.Length;
                            }
                        }
                    }
                }
                finally
                {
                    ArrayPool<int>.Shared.Return(vertexStamp);
                }

                InitializeMeshesFromCounts(faceCounts, uniqueVertexCounts);

                for (int i = 0; i < geo.triangles.Length; i++)
                {
                    RenderWareFile.Triangle t = geo.triangles[i];
                    AddTriangle(t.materialIndex, t.vertex1, t.vertex2, t.vertex3);
                }
            }
        }
        else if (ext?.extensionSectionList != null)
        {
            int[] faceCounts = new int[matList.Length];
            int[] uniqueVertexCounts = new int[matList.Length];
            int[] vertexStamp = vertices.Length > 0 ? ArrayPool<int>.Shared.Rent(vertices.Length) : [];
            bool hasBinMesh;
            try
            {
                if (vertices.Length > 0)
                    Array.Clear(vertexStamp, 0, vertices.Length);

                hasBinMesh = CountBinMeshFaces(
                    ext.extensionSectionList,
                    matList.Length,
                    vertices.Length,
                    faceCounts,
                    uniqueVertexCounts,
                    vertexStamp);
            }
            finally
            {
                if (vertexStamp.Length > 0)
                    ArrayPool<int>.Shared.Return(vertexStamp);
            }

            if (hasBinMesh)
            {
                InitializeMeshesFromCounts(faceCounts, uniqueVertexCounts);
                EmitBinMeshTriangles(ext.extensionSectionList, matList.Length, vertices.Length, AddTriangle);
            }
        }

        for (int j = 0; j < meshes.Length; j++)
        {
            if (meshes[j] != null && meshes[j].FaceCount > 0)
                scene.Meshes.Add(meshes[j]);
        }
    }

    private static bool CountBinMeshFaces(
        RWSection[] sections,
        int materialCount,
        int vertexCount,
        int[] faceCounts,
        int[] uniqueVertexCounts,
        int[] vertexStamp)
    {
        bool hasBinMesh = false;
        int currentMaterial = -1;
        bool[] interleavedMaterials = null;
        int interleavedCount = 0;

        for (int s = 0; s < sections.Length; s++)
        {
            if (sections[s] is not BinMeshPLG_050E binmesh)
                continue;

            hasBinMesh = true;
            BinMeshHeaderFlags primitiveFlags = binmesh.binMeshHeaderFlags & BinMeshHeaderFlags.PrimitiveMask;
            if (primitiveFlags == BinMeshHeaderFlags.TriangleStrip)
            {
                if (binmesh.binMeshList == null)
                    continue;

                for (int b = 0; b < binmesh.binMeshList.Length; b++)
                {
                    BinMesh bin = binmesh.binMeshList[b];
                    int mat = bin.materialIndex;
                    if ((uint)mat >= (uint)materialCount || bin.vertexIndices == null)
                        continue;

                    int[] indices = bin.vertexIndices;
                    int validCount = 0;
                    int uniqueCount = 0;
                    int stamp = mat + 1;

                    if (mat != currentMaterial)
                    {
                        if (faceCounts[mat] > 0)
                        {
                            interleavedMaterials ??= new bool[materialCount];
                            if (!interleavedMaterials[mat])
                            {
                                interleavedMaterials[mat] = true;
                                interleavedCount++;
                            }
                        }
                        currentMaterial = mat;
                    }

                    for (int i = 2; i < indices.Length; i++)
                    {
                        int raw0 = indices[i - 2];
                        int raw1 = indices[i - 1];
                        int raw2 = indices[i];
                        if (RenderWareTriangleHelpers.IsDegenerate(raw0, raw1, raw2))
                            continue;
                        if ((uint)raw0 >= (uint)vertexCount || (uint)raw1 >= (uint)vertexCount || (uint)raw2 >= (uint)vertexCount)
                            continue;

                        validCount++;
                        if (vertexStamp[raw0] != stamp) { vertexStamp[raw0] = stamp; uniqueCount++; }
                        if (vertexStamp[raw1] != stamp) { vertexStamp[raw1] = stamp; uniqueCount++; }
                        if (vertexStamp[raw2] != stamp) { vertexStamp[raw2] = stamp; uniqueCount++; }
                    }

                    faceCounts[mat] += validCount;
                    uniqueVertexCounts[mat] += uniqueCount;
                }
            }
            else if (primitiveFlags == BinMeshHeaderFlags.TriangleList)
            {
                if (binmesh.binMeshList == null)
                    continue;

                for (int b = 0; b < binmesh.binMeshList.Length; b++)
                {
                    BinMesh bin = binmesh.binMeshList[b];
                    int mat = bin.materialIndex;
                    if ((uint)mat >= (uint)materialCount || bin.vertexIndices == null)
                        continue;

                    int[] indices = bin.vertexIndices;
                    int validCount = 0;
                    int uniqueCount = 0;
                    int stamp = mat + 1;

                    if (mat != currentMaterial)
                    {
                        if (faceCounts[mat] > 0)
                        {
                            interleavedMaterials ??= new bool[materialCount];
                            if (!interleavedMaterials[mat])
                            {
                                interleavedMaterials[mat] = true;
                                interleavedCount++;
                            }
                        }
                        currentMaterial = mat;
                    }

                    for (int i = 0; i + 2 < indices.Length; i += 3)
                    {
                        int raw0 = indices[i];
                        int raw1 = indices[i + 1];
                        int raw2 = indices[i + 2];
                        if ((uint)raw0 >= (uint)vertexCount || (uint)raw1 >= (uint)vertexCount || (uint)raw2 >= (uint)vertexCount)
                            continue;

                        validCount++;
                        if (vertexStamp[raw0] != stamp) { vertexStamp[raw0] = stamp; uniqueCount++; }
                        if (vertexStamp[raw1] != stamp) { vertexStamp[raw1] = stamp; uniqueCount++; }
                        if (vertexStamp[raw2] != stamp) { vertexStamp[raw2] = stamp; uniqueCount++; }
                    }

                    faceCounts[mat] += validCount;
                    uniqueVertexCounts[mat] += uniqueCount;
                }
            }
            else
            {
                throw new Exception($"Unsupported BinMeshHeaderFlags");
            }
        }

        if (interleavedMaterials != null && vertexCount > 0)
        {
            if (interleavedCount <= 64)
            {
                int nextStamp = materialCount + 1;
                for (int m = 0; m < interleavedMaterials.Length; m++)
                {
                    if (!interleavedMaterials[m])
                        continue;

                    int stamp = ++nextStamp;
                    int uniqueCount = 0;
                    for (int s = 0; s < sections.Length; s++)
                    {
                        if (sections[s] is not BinMeshPLG_050E binmesh || binmesh.binMeshList == null)
                            continue;

                        BinMeshHeaderFlags primitiveFlags = binmesh.binMeshHeaderFlags & BinMeshHeaderFlags.PrimitiveMask;
                        if (primitiveFlags == BinMeshHeaderFlags.TriangleStrip)
                        {
                            for (int b = 0; b < binmesh.binMeshList.Length; b++)
                            {
                                BinMesh bin = binmesh.binMeshList[b];
                                if (bin.materialIndex != m || bin.vertexIndices == null)
                                    continue;

                                int[] indices = bin.vertexIndices;
                                for (int i = 2; i < indices.Length; i++)
                                {
                                    int raw0 = indices[i - 2];
                                    int raw1 = indices[i - 1];
                                    int raw2 = indices[i];
                                    if (RenderWareTriangleHelpers.IsDegenerate(raw0, raw1, raw2))
                                        continue;
                                    if ((uint)raw0 >= (uint)vertexCount || (uint)raw1 >= (uint)vertexCount || (uint)raw2 >= (uint)vertexCount)
                                        continue;

                                    if (vertexStamp[raw0] != stamp) { vertexStamp[raw0] = stamp; uniqueCount++; }
                                    if (vertexStamp[raw1] != stamp) { vertexStamp[raw1] = stamp; uniqueCount++; }
                                    if (vertexStamp[raw2] != stamp) { vertexStamp[raw2] = stamp; uniqueCount++; }
                                }
                            }
                        }
                        else if (primitiveFlags == BinMeshHeaderFlags.TriangleList)
                        {
                            for (int b = 0; b < binmesh.binMeshList.Length; b++)
                            {
                                BinMesh bin = binmesh.binMeshList[b];
                                if (bin.materialIndex != m || bin.vertexIndices == null)
                                    continue;

                                int[] indices = bin.vertexIndices;
                                for (int i = 0; i + 2 < indices.Length; i += 3)
                                {
                                    int raw0 = indices[i];
                                    int raw1 = indices[i + 1];
                                    int raw2 = indices[i + 2];
                                    if ((uint)raw0 >= (uint)vertexCount || (uint)raw1 >= (uint)vertexCount || (uint)raw2 >= (uint)vertexCount)
                                        continue;

                                    if (vertexStamp[raw0] != stamp) { vertexStamp[raw0] = stamp; uniqueCount++; }
                                    if (vertexStamp[raw1] != stamp) { vertexStamp[raw1] = stamp; uniqueCount++; }
                                    if (vertexStamp[raw2] != stamp) { vertexStamp[raw2] = stamp; uniqueCount++; }
                                }
                            }
                        }
                    }

                    uniqueVertexCounts[m] = uniqueCount;
                }
            }
            else
            {
                for (int m = 0; m < interleavedMaterials.Length; m++)
                {
                    if (interleavedMaterials[m] && uniqueVertexCounts[m] > vertexCount)
                        uniqueVertexCounts[m] = vertexCount;
                }
            }
        }

        return hasBinMesh;
    }

    private static void EmitBinMeshTriangles(
        RWSection[] sections,
        int materialCount,
        int vertexCount,
        Action<int, int, int, int> addTriangle)
    {
        for (int s = 0; s < sections.Length; s++)
        {
            if (sections[s] is not BinMeshPLG_050E binmesh)
                continue;

            BinMeshHeaderFlags primitiveFlags = binmesh.binMeshHeaderFlags & BinMeshHeaderFlags.PrimitiveMask;
            if (primitiveFlags == BinMeshHeaderFlags.TriangleStrip)
            {
                if (binmesh.binMeshList == null)
                    continue;

                for (int b = 0; b < binmesh.binMeshList.Length; b++)
                {
                    BinMesh bin = binmesh.binMeshList[b];
                    if ((uint)bin.materialIndex >= (uint)materialCount || bin.vertexIndices == null)
                        continue;

                    int[] indices = bin.vertexIndices;
                    for (int i = 2; i < indices.Length; i++)
                    {
                        int raw0 = indices[i - 2];
                        int raw1 = indices[i - 1];
                        int raw2 = indices[i];
                        if (RenderWareTriangleHelpers.IsDegenerate(raw0, raw1, raw2))
                            continue;
                        if ((uint)raw0 >= (uint)vertexCount || (uint)raw1 >= (uint)vertexCount || (uint)raw2 >= (uint)vertexCount)
                            continue;

                        if ((i & 1) == 0)
                            addTriangle(bin.materialIndex, raw0, raw1, raw2);
                        else
                            addTriangle(bin.materialIndex, raw1, raw0, raw2);
                    }
                }
            }
            else if (primitiveFlags == BinMeshHeaderFlags.TriangleList)
            {
                if (binmesh.binMeshList == null)
                    continue;

                for (int b = 0; b < binmesh.binMeshList.Length; b++)
                {
                    BinMesh bin = binmesh.binMeshList[b];
                    if ((uint)bin.materialIndex >= (uint)materialCount || bin.vertexIndices == null)
                        continue;

                    int[] indices = bin.vertexIndices;
                    for (int i = 0; i + 2 < indices.Length; i += 3)
                        addTriangle(bin.materialIndex, indices[i], indices[i + 1], indices[i + 2]);
                }
            }
        }
    }
}
