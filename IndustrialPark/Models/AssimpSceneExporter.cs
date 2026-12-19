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
                AssimpWorldSceneBuilder.WorldToScene(scene, w, textureExtension, worldTransform);
            else if (rw is Clump_0010 c)
                AssimpClumpSceneBuilder.ClumpToScene(scene, c, textureExtension, worldTransform);

        scene.RootNode = new Node("root");

        for (int i = 0; i < scene.MeshCount; i++)
        {
            Node child = new Node(scene.Meshes[i].Name);
            child.MeshIndices.Add(i);
            scene.RootNode.Children.Add(child);
        }

        return scene;
    }

    internal static void ClumpToScene(Scene scene, Clump_0010 clump, string textureExtension, SharpDX.Matrix worldTransform) =>
        AssimpClumpSceneBuilder.ClumpToScene(scene, clump, textureExtension, worldTransform);
}
