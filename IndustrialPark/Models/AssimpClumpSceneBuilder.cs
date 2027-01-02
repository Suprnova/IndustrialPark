using Assimp;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using IndustrialPark.Rendering;

namespace IndustrialPark.Models;

/// <summary>
/// Coordinates converting RenderWare Clump and Geometry sections into Assimp scene meshes.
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
        Vertex3[] normals = (geo.geometryFlags & GeometryFlags.rpGEOMETRYNORMALS) != 0
            && geo.morphTargets != null
            && geo.morphTargets.Length > 0
            && geo.morphTargets[0].normals != null
            ? geo.morphTargets[0].normals
            : [];
        Vertex2[] texCoords0 = (geo.geometryFlags & (GeometryFlags.rpGEOMETRYTEXTURED | GeometryFlags.rpGEOMETRYTEXTURED2)) != 0
            && geo.textCoords != null
            ? geo.textCoords
            : [];
        Vertex2[] texCoords1 = (geo.geometryFlags & GeometryFlags.rpGEOMETRYTEXTURED2) != 0
            && geo.textCoords2 != null
            ? geo.textCoords2
            : [];
        RenderWareFile.Color[] vertexColors = (geo.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0
            && geo.vertexColors != null
            ? geo.vertexColors
            : [];

        var attributeLengths = new AttributeChannelLengths(
            normals.Length,
            texCoords0.Length,
            texCoords1.Length,
            vertexColors.Length);

        var builder = new AssimpClumpMeshBuilder(
            scene,
            totalMaterials,
            matList.Length,
            combinedTransform,
            normalTransform,
            vertices,
            normals,
            texCoords0,
            texCoords1,
            vertexColors);

        if (geo.triangles != null && geo.triangles.Length > 0)
        {
            if (vertices.Length > 0)
            {
                MaterialMeshCounts counts = AssimpMaterialMeshCounter.CountTriangles(
                    geo.triangles,
                    matList.Length,
                    vertices.Length,
                    attributeLengths);

                builder.InitializeMeshesFromCounts(in counts);

                for (int i = 0; i < geo.triangles.Length; i++)
                {
                    RenderWareFile.Triangle t = geo.triangles[i];
                    builder.AddTriangle(t.materialIndex, t.vertex1, t.vertex2, t.vertex3);
                }
            }
        }
        else if (ext?.extensionSectionList != null)
        {
            MaterialMeshCounts counts = AssimpMaterialMeshCounter.CountBinMeshSections(
                ext.extensionSectionList,
                matList.Length,
                vertices.Length,
                attributeLengths);

            if (counts.HasGeometry)
            {
                builder.InitializeMeshesFromCounts(in counts);
                RenderWareBinMeshDecoder.DecodeSections(ext.extensionSectionList, matList.Length, vertices.Length, ref builder);
            }
        }

        builder.AddMeshesToScene();
    }
}
