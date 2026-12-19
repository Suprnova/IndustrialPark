using Assimp;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Models;

internal static class AssimpSceneExporter
{
    internal static Face CreateTriangleFace(int v1, int v2, int v3)
    {
        Face face = new Face();
        List<int> indices = face.Indices;
        indices.Capacity = 3;
        indices.Add(v1);
        indices.Add(v2);
        indices.Add(v3);
        return face;
    }

    internal static void ExportAssimp(
        string fileName,
        RWSection[] bspFile,
        bool flipUVs,
        ExportFormatDescription format,
        string textureExtension,
        SharpDX.Matrix worldTransform)
    {
        using var context = new AssimpContext();
        ExportAssimp(context, fileName, bspFile, flipUVs, format, textureExtension, worldTransform);
    }

    internal static void ExportAssimp(
        AssimpContext context,
        string fileName,
        RWSection[] bspFile,
        bool flipUVs,
        ExportFormatDescription format,
        string textureExtension,
        SharpDX.Matrix worldTransform)
    {
        ArgumentNullException.ThrowIfNull(context);

        Scene scene = BuildExportScene(bspFile, textureExtension, worldTransform);

        context.ExportFile(scene, fileName, format.FormatId,
            PostProcessSteps.Debone |
            PostProcessSteps.FindInstances |
            //PostProcessSteps.GenerateNormals |
            PostProcessSteps.JoinIdenticalVertices |
            PostProcessSteps.OptimizeGraph |
            PostProcessSteps.OptimizeMeshes |
            PostProcessSteps.PreTransformVertices |
            PostProcessSteps.RemoveRedundantMaterials |
            PostProcessSteps.Triangulate |
            PostProcessSteps.ValidateDataStructure |
            (flipUVs ? PostProcessSteps.FlipUVs : 0));
    }

    internal static Scene BuildExportScene(RWSection[] bspFile, string textureExtension, SharpDX.Matrix worldTransform)
    {
        ArgumentNullException.ThrowIfNull(bspFile);

        Scene scene = new Scene();

        foreach (RWSection rw in bspFile)
            if (rw is World_000B w)
                WorldToScene(scene, w, textureExtension, worldTransform);
            else if (rw is Clump_0010 c)
                ClumpToScene(scene, c, textureExtension, worldTransform);

        scene.RootNode = new Node("root");

        for (int i = 0; i < scene.MeshCount; i++)
        {
            Node child = new Node(scene.Meshes[i].Name);
            child.MeshIndices.Add(i);
            scene.RootNode.Children.Add(child);
        }

        return scene;
    }

    private static void WorldToScene(Scene scene, World_000B world, string textureExtension, SharpDX.Matrix worldTransform)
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
        Vertex2[] sectorUvs = sector.uvArray ?? [];
        RenderWareFile.Color[] sectorColors = sector.colorArray ?? [];

        int[] faceCounts = new int[meshes.Length];
        for (int i = 0; i < sector.triangleArray.Length; i++)
        {
            RenderWareFile.Triangle t = sector.triangleArray[i];
            if ((uint)t.materialIndex >= (uint)meshes.Length)
                continue;
            if ((uint)t.vertex1 >= (uint)sectorVertices.Length || (uint)t.vertex2 >= (uint)sectorVertices.Length || (uint)t.vertex3 >= (uint)sectorVertices.Length)
                continue;

            faceCounts[t.materialIndex]++;
        }

        Dictionary<int, int>[] vertexMaps = new Dictionary<int, int>[meshes.Length];
        for (int i = 0; i < faceCounts.Length; i++)
        {
            if (faceCounts[i] <= 0)
                continue;

            Mesh mesh = meshes[i];
            if (mesh == null)
            {
                mesh = new Mesh(PrimitiveType.Triangle)
                {
                    MaterialIndex = materialOffset + i,
                    Name = meshNames[i]
                };
                mesh.Faces.Capacity = faceCounts[i];
                meshes[i] = mesh;
            }
            else
            {
                mesh.Faces.EnsureCapacity(mesh.Faces.Count + faceCounts[i]);
            }

            vertexMaps[i] = new Dictionary<int, int>();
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

            if (sectorVertexIndex < sectorUvs.Length)
            {
                Vertex2 uv = sectorUvs[sectorVertexIndex];
                mesh.TextureCoordinateChannels[0].Add(new System.Numerics.Vector3(uv.X, uv.Y, 0f));
            }

            if (sectorVertexIndex < sectorColors.Length)
            {
                RenderWareFile.Color c = sectorColors[sectorVertexIndex];
                mesh.VertexColorChannels[0].Add(new System.Numerics.Vector4(
                    c.R / 255f,
                    c.G / 255f,
                    c.B / 255f,
                    c.A / 255f));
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

            mesh.Faces.Add(CreateTriangleFace(v1, v2, v3));
        }
    }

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

    private static void ClumpGeometryToScene(Scene scene, Geometry_000F geometry, string textureExtension, SharpDX.Matrix transformMatrix, SharpDX.Matrix worldTransform)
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

            mesh.Faces.Add(CreateTriangleFace(mapped1, mapped2, mapped3));
        }

        void InitializeMeshesFromFaceCounts(int[] faceCounts)
        {
            for (int m = 0; m < faceCounts.Length; m++)
            {
                if (faceCounts[m] <= 0)
                    continue;

                Material material = scene.Materials[m + totalMaterials];
                Mesh mesh = new Mesh(PrimitiveType.Triangle)
                {
                    MaterialIndex = m + totalMaterials,
                    Name = "mesh_" + material.Name.Replace("mat_", "")
                };
                mesh.Faces.Capacity = faceCounts[m];
                meshes[m] = mesh;
                vertexMaps[m] = new Dictionary<int, int>();
            }
        }

        if (geo.triangles != null && geo.triangles.Length > 0)
        {
            int[] faceCounts = new int[matList.Length];
            for (int i = 0; i < geo.triangles.Length; i++)
            {
                RenderWareFile.Triangle t = geo.triangles[i];
                if ((uint)t.materialIndex >= (uint)matList.Length)
                    continue;
                if ((uint)t.vertex1 >= (uint)vertices.Length || (uint)t.vertex2 >= (uint)vertices.Length || (uint)t.vertex3 >= (uint)vertices.Length)
                    continue;

                faceCounts[t.materialIndex]++;
            }

            InitializeMeshesFromFaceCounts(faceCounts);

            for (int i = 0; i < geo.triangles.Length; i++)
            {
                RenderWareFile.Triangle t = geo.triangles[i];
                AddTriangle(t.materialIndex, t.vertex1, t.vertex2, t.vertex3);
            }
        }
        else if (ext?.extensionSectionList != null)
        {
            int[] faceCounts = new int[matList.Length];
            bool hasBinMesh = false;

            for (int s = 0; s < ext.extensionSectionList.Length; s++)
            {
                if (ext.extensionSectionList[s] is not BinMeshPLG_050E binmesh)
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
                        if ((uint)bin.materialIndex >= (uint)matList.Length || bin.vertexIndices == null)
                            continue;

                        int[] indices = bin.vertexIndices;
                        int validCount = 0;
                        for (int i = 2; i < indices.Length; i++)
                        {
                            int raw0 = indices[i - 2];
                            int raw1 = indices[i - 1];
                            int raw2 = indices[i];
                            if (RenderWareTriangleHelpers.IsDegenerate(raw0, raw1, raw2))
                                continue;
                            if ((uint)raw0 >= (uint)vertices.Length || (uint)raw1 >= (uint)vertices.Length || (uint)raw2 >= (uint)vertices.Length)
                                continue;

                            validCount++;
                        }

                        faceCounts[bin.materialIndex] += validCount;
                    }
                }
                else if (primitiveFlags == BinMeshHeaderFlags.TriangleList)
                {
                    if (binmesh.binMeshList == null)
                        continue;

                    for (int b = 0; b < binmesh.binMeshList.Length; b++)
                    {
                        BinMesh bin = binmesh.binMeshList[b];
                        if ((uint)bin.materialIndex >= (uint)matList.Length || bin.vertexIndices == null)
                            continue;

                        int[] indices = bin.vertexIndices;
                        int validCount = 0;
                        for (int i = 0; i + 2 < indices.Length; i += 3)
                        {
                            int raw0 = indices[i];
                            int raw1 = indices[i + 1];
                            int raw2 = indices[i + 2];
                            if ((uint)raw0 >= (uint)vertices.Length || (uint)raw1 >= (uint)vertices.Length || (uint)raw2 >= (uint)vertices.Length)
                                continue;

                            validCount++;
                        }

                        faceCounts[bin.materialIndex] += validCount;
                    }
                }
                else
                {
                    throw new Exception($"Unsupported BinMeshHeaderFlags");
                }
            }

            if (hasBinMesh)
            {
                InitializeMeshesFromFaceCounts(faceCounts);

                for (int s = 0; s < ext.extensionSectionList.Length; s++)
                {
                    if (ext.extensionSectionList[s] is not BinMeshPLG_050E binmesh)
                        continue;

                    BinMeshHeaderFlags primitiveFlags = binmesh.binMeshHeaderFlags & BinMeshHeaderFlags.PrimitiveMask;
                    if (primitiveFlags == BinMeshHeaderFlags.TriangleStrip)
                    {
                        if (binmesh.binMeshList == null)
                            continue;

                        for (int b = 0; b < binmesh.binMeshList.Length; b++)
                        {
                            BinMesh bin = binmesh.binMeshList[b];
                            if ((uint)bin.materialIndex >= (uint)matList.Length || bin.vertexIndices == null)
                                continue;

                            int[] indices = bin.vertexIndices;
                            for (int i = 2; i < indices.Length; i++)
                            {
                                int raw0 = indices[i - 2];
                                int raw1 = indices[i - 1];
                                int raw2 = indices[i];
                                if (RenderWareTriangleHelpers.IsDegenerate(raw0, raw1, raw2))
                                    continue;
                                if ((uint)raw0 >= (uint)vertices.Length || (uint)raw1 >= (uint)vertices.Length || (uint)raw2 >= (uint)vertices.Length)
                                    continue;

                                if ((i & 1) == 0)
                                    AddTriangle(bin.materialIndex, raw0, raw1, raw2);
                                else
                                    AddTriangle(bin.materialIndex, raw1, raw0, raw2);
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
                            if ((uint)bin.materialIndex >= (uint)matList.Length || bin.vertexIndices == null)
                                continue;

                            int[] indices = bin.vertexIndices;
                            for (int i = 0; i + 2 < indices.Length; i += 3)
                                AddTriangle(bin.materialIndex, indices[i], indices[i + 1], indices[i + 2]);
                        }
                    }
                }
            }
        }

        for (int j = 0; j < meshes.Length; j++)
        {
            if (meshes[j] != null && meshes[j].FaceCount > 0)
                scene.Meshes.Add(meshes[j]);
        }
    }
}
