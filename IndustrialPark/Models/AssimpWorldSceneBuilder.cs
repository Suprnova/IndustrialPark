using Assimp;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Buffers;
using System.Collections.Generic;

namespace IndustrialPark.Models;

/// <summary>
/// Converts RenderWare World, PlaneSector, and AtomicSector hierarchies into Assimp scene meshes and materials.
/// </summary>
internal static class AssimpWorldSceneBuilder
{
    internal static void WorldToScene(Scene scene, World_000B world, string textureExtension, SharpDX.Matrix worldTransform)
    {
        int materialOffset = scene.Materials.Count;
        var matList = world.materialList?.materialList ?? [];
        Mesh[] meshes = new Mesh[matList.Length];
        string[] meshNames = new string[matList.Length];

        for (int i = 0; i < matList.Length; i++)
        {
            Material matdest = AssimpMathAndMaterialHelpers.CreateAssimpMaterial(
                matList[i],
                textureExtension,
                "mat_" + i.ToString(),
                out string textureName);

            scene.Materials.Add(matdest);

            meshNames[i] = "mesh_" + (textureName != null ? textureName : ("default_" + i.ToString()));
        }

        if (world.firstWorldChunk is AtomicSector_0009 atomicChunk)
            AtomicToScene(scene, atomicChunk, meshes, meshNames, materialOffset, worldTransform);
        else if (world.firstWorldChunk is PlaneSector_000A planeChunk)
            PlaneToScene(scene, planeChunk, meshes, meshNames, materialOffset, worldTransform);

        for (int i = 0; i < meshes.Length; i++)
        {
            if (meshes[i] != null && meshes[i].FaceCount > 0)
                scene.Meshes.Add(meshes[i]);
        }
    }

    private static void PlaneToScene(Scene scene, PlaneSector_000A planeSection, Mesh[] meshes, string[] meshNames, int materialOffset, SharpDX.Matrix worldTransform)
    {
        if (planeSection.leftSection is AtomicSector_0009 a1)
            AtomicToScene(scene, a1, meshes, meshNames, materialOffset, worldTransform);
        else if (planeSection.leftSection is PlaneSector_000A p1)
            PlaneToScene(scene, p1, meshes, meshNames, materialOffset, worldTransform);

        if (planeSection.rightSection is AtomicSector_0009 a2)
            AtomicToScene(scene, a2, meshes, meshNames, materialOffset, worldTransform);
        else if (planeSection.rightSection is PlaneSector_000A p2)
            PlaneToScene(scene, p2, meshes, meshNames, materialOffset, worldTransform);
    }

    private static void AtomicToScene(Scene scene, AtomicSector_0009 atomic, Mesh[] meshes, string[] meshNames, int materialOffset, SharpDX.Matrix worldTransform)
    {
        if (atomic?.atomicSectorStruct == null)
            return;

        if (atomic.atomicSectorStruct.isNativeData)
        {
            RWSection[] extensionSections = atomic.atomicSectorExtension?.extensionSectionList;
            if (extensionSections == null)
                return;

            NativeDataGC n = null;
            foreach (RWSection rws in extensionSections)
                if (rws is NativeDataPLG_0510 native)
                    n = native.nativeDataStruct?.nativeData;

            if (n == null)
                return;

            AssimpNativeDataExporter.GetNativeTriangleList(scene, n, materialOffset, worldTransform);
            return;
        }

        var sector = atomic.atomicSectorStruct;
        if (sector.triangleArray == null || sector.triangleArray.Length == 0 || meshes.Length == 0)
            return;

        Vertex3[] sectorVertices = sector.vertexArray ?? [];
        if (sectorVertices.Length == 0)
            return;

        Vertex2[] sectorUvs = sector.uvArray ?? [];
        RenderWareFile.Color[] sectorColors = sector.colorArray ?? [];
        bool sectorHasUvs = sectorUvs.Length > 0;
        bool sectorHasColors = sectorColors.Length > 0;

        int[] faceCounts = new int[meshes.Length];
        int[] uniqueVertexCounts = new int[meshes.Length];
        bool[] materialHasUvs = sectorHasUvs ? new bool[meshes.Length] : null;
        bool[] materialHasColors = sectorHasColors ? new bool[meshes.Length] : null;

        int[] vertexStamp = ArrayPool<int>.Shared.Rent(sectorVertices.Length);
        try
        {
            Array.Clear(vertexStamp, 0, sectorVertices.Length);
            int currentMaterial = -1;
            bool[] interleavedMaterials = null;
            int interleavedCount = 0;

            for (int i = 0; i < sector.triangleArray.Length; i++)
            {
                RenderWareFile.Triangle t = sector.triangleArray[i];
                int mat = t.materialIndex;
                if ((uint)mat >= (uint)meshes.Length)
                    continue;
                int v1 = t.vertex1;
                int v2 = t.vertex2;
                int v3 = t.vertex3;
                if ((uint)v1 >= (uint)sectorVertices.Length || (uint)v2 >= (uint)sectorVertices.Length || (uint)v3 >= (uint)sectorVertices.Length)
                    continue;

                if (mat != currentMaterial)
                {
                    if (faceCounts[mat] > 0)
                    {
                        interleavedMaterials ??= new bool[meshes.Length];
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

                if (materialHasUvs != null && !materialHasUvs[mat] && (v1 < sectorUvs.Length || v2 < sectorUvs.Length || v3 < sectorUvs.Length))
                    materialHasUvs[mat] = true;
                if (materialHasColors != null && !materialHasColors[mat] && (v1 < sectorColors.Length || v2 < sectorColors.Length || v3 < sectorColors.Length))
                    materialHasColors[mat] = true;
            }

            if (interleavedMaterials != null)
            {
                if (interleavedCount <= 64)
                {
                    int nextStamp = meshes.Length + 1;
                    for (int m = 0; m < interleavedMaterials.Length; m++)
                    {
                        if (!interleavedMaterials[m])
                            continue;

                        int stamp = ++nextStamp;
                        int uniqueCount = 0;
                        for (int i = 0; i < sector.triangleArray.Length; i++)
                        {
                            RenderWareFile.Triangle t = sector.triangleArray[i];
                            if (t.materialIndex != m)
                                continue;
                            int v1 = t.vertex1;
                            int v2 = t.vertex2;
                            int v3 = t.vertex3;
                            if ((uint)v1 >= (uint)sectorVertices.Length || (uint)v2 >= (uint)sectorVertices.Length || (uint)v3 >= (uint)sectorVertices.Length)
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
                        if (interleavedMaterials[m] && uniqueVertexCounts[m] > sectorVertices.Length)
                            uniqueVertexCounts[m] = sectorVertices.Length;
                    }
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(vertexStamp);
        }

        Dictionary<int, int>[] vertexMaps = new Dictionary<int, int>[meshes.Length];
        for (int i = 0; i < faceCounts.Length; i++)
        {
            if (faceCounts[i] <= 0)
                continue;

            int uniqueVertexCount = uniqueVertexCounts[i];
            bool hasUvsForMaterial = materialHasUvs != null && materialHasUvs[i];
            bool hasColorsForMaterial = materialHasColors != null && materialHasColors[i];

            Mesh mesh = meshes[i];
            if (mesh == null)
            {
                mesh = new Mesh(PrimitiveType.Triangle)
                {
                    MaterialIndex = materialOffset + i,
                    Name = meshNames[i]
                };
                mesh.Faces.Capacity = faceCounts[i];
                mesh.Vertices.Capacity = uniqueVertexCount;
                if (hasUvsForMaterial)
                    mesh.TextureCoordinateChannels[0].Capacity = uniqueVertexCount;
                if (hasColorsForMaterial)
                    mesh.VertexColorChannels[0].Capacity = uniqueVertexCount;
                meshes[i] = mesh;
            }
            else
            {
                int targetVertexCount = mesh.Vertices.Count + uniqueVertexCount;
                mesh.Faces.EnsureCapacity(mesh.Faces.Count + faceCounts[i]);
                mesh.Vertices.EnsureCapacity(targetVertexCount);
                if (hasUvsForMaterial || mesh.TextureCoordinateChannels[0].Count > 0)
                    mesh.TextureCoordinateChannels[0].EnsureCapacity(targetVertexCount);
                if (hasColorsForMaterial || mesh.VertexColorChannels[0].Count > 0)
                    mesh.VertexColorChannels[0].EnsureCapacity(targetVertexCount);
            }

            vertexMaps[i] = new Dictionary<int, int>(uniqueVertexCount);
        }

        int RemapVertex(Mesh mesh, Dictionary<int, int> vertexMap, int sectorVertexIndex)
        {
            if (vertexMap.TryGetValue(sectorVertexIndex, out int mappedIndex))
                return mappedIndex;

            mappedIndex = mesh.VertexCount;
            vertexMap[sectorVertexIndex] = mappedIndex;

            Vertex3 v = sectorVertices[sectorVertexIndex];
            var vt = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), worldTransform);
            mesh.Vertices.Add(new System.Numerics.Vector3(vt.X, vt.Y, vt.Z));

            var uvChannel = mesh.TextureCoordinateChannels[0];
            if (sectorVertexIndex < sectorUvs.Length)
            {
                while (uvChannel.Count < mappedIndex)
                    uvChannel.Add(new System.Numerics.Vector3(0f, 0f, 0f));

                Vertex2 uv = sectorUvs[sectorVertexIndex];
                uvChannel.Add(new System.Numerics.Vector3(uv.X, uv.Y, 0f));
            }
            else if (uvChannel.Count > 0)
            {
                uvChannel.Add(new System.Numerics.Vector3(0f, 0f, 0f));
            }

            var colorChannel = mesh.VertexColorChannels[0];
            if (sectorVertexIndex < sectorColors.Length)
            {
                while (colorChannel.Count < mappedIndex)
                    colorChannel.Add(new System.Numerics.Vector4(1f, 1f, 1f, 1f));

                RenderWareFile.Color c = sectorColors[sectorVertexIndex];
                colorChannel.Add(new System.Numerics.Vector4(
                    c.R / 255f,
                    c.G / 255f,
                    c.B / 255f,
                    c.A / 255f));
            }
            else if (colorChannel.Count > 0)
            {
                colorChannel.Add(new System.Numerics.Vector4(1f, 1f, 1f, 1f));
            }

            return mappedIndex;
        }

        for (int i = 0; i < sector.triangleArray.Length; i++)
        {
            RenderWareFile.Triangle t = sector.triangleArray[i];
            if ((uint)t.materialIndex >= (uint)meshes.Length)
                continue;
            if ((uint)t.vertex1 >= (uint)sectorVertices.Length || (uint)t.vertex2 >= (uint)sectorVertices.Length || (uint)t.vertex3 >= (uint)sectorVertices.Length)
                continue;

            Mesh mesh = meshes[t.materialIndex];
            Dictionary<int, int> vertexMap = vertexMaps[t.materialIndex];

            int v1 = RemapVertex(mesh, vertexMap, t.vertex1);
            int v2 = RemapVertex(mesh, vertexMap, t.vertex2);
            int v3 = RemapVertex(mesh, vertexMap, t.vertex3);

            mesh.Faces.Add(AssimpSceneExporter.CreateTriangleFace(v1, v2, v3));
        }
    }
}
