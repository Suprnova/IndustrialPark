using Assimp;
using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;

namespace IndustrialPark.Models;

public static class Assimp_IO
{
    public static Vertex3 ToVertex3(this System.Numerics.Vector3 v) => new Vertex3(v.X, v.Y, v.Z);
    public static Vertex2 ToVertex2(this System.Numerics.Vector3 v) => new Vertex2(v.X, v.Y);

    public const int TRI_AND_VERTEX_LIMIT = 65535;

    public static string GetImportFilter() =>
        AssimpMathAndMaterialHelpers.GetImportFilter();

    // use wrap as default
    public static TextureAddressMode RWTextureAddressModeFromAssimp(TextureWrapMode mode) =>
        AssimpMathAndMaterialHelpers.RWTextureAddressModeFromAssimp(mode);

    /// <summary>
    /// Creates a bare minimum model used for collision only
    /// </summary>
    /// <param name="fileName"></param>
    /// <returns></returns>
    /// <exception cref="System.ArgumentException"></exception>
    public static RWSection CreateCollDFFFromAssimp(string fileName) =>
        AssimpCollisionDffImporter.CreateCollDFFFromAssimp(fileName);

    internal static RWSection BuildCollDFFFromScene(Scene scene) =>
        AssimpCollisionDffImporter.BuildCollDFFFromScene(scene);

    internal static SharpDX.Matrix ComputeNormalTransformMatrix(SharpDX.Matrix transform) =>
        AssimpMathAndMaterialHelpers.ComputeNormalTransformMatrix(transform);

    internal static SharpDX.Vector3 TransformNormal(SharpDX.Vector3 normal, SharpDX.Matrix transform) =>
        AssimpMathAndMaterialHelpers.TransformNormal(normal, transform);

    /// <summary>
    /// Create a renderware model
    /// </summary>
    /// <param name="fileName">Filepath to model</param>
    /// <param name="settings">Import settings</param>
    /// <returns>A renderware model file</returns>
    /// <exception cref="System.ArgumentException"></exception>
    public static RWSection CreateDFFFromAssimp(string fileName, ImportModelSettings settings = null) =>
        AssimpDffImporter.CreateDFFFromAssimp(fileName, settings);

    internal delegate bool TryGenerateStripsDelegate(ushort[] indices, bool listsOnly, out int[] outputIndices);

    internal static RWSection BuildDFFFromScene(Scene scene, ImportModelSettings settings = null, TryGenerateStripsDelegate tryGenerateStrips = null) =>
        AssimpDffImporter.BuildDFFFromScene(scene, settings, tryGenerateStrips);

    /// <summary>
    /// Creates a RenderWare BSP world containing one atomic sector from an imported model.
    /// </summary>
    /// <param name="fileName">Filepath to model</param>
    /// <param name="settings">Import settings. Multi-atomic, native-data, and collision tree options are ignored for BSPs.</param>
    /// <returns>A RenderWare BSP world</returns>
    public static RWSection CreateBSPFromAssimp(string fileName, ImportModelSettings settings = null) =>
        AssimpBspImporter.CreateBSPFromAssimp(fileName, settings);

    internal static RWSection BuildBSPFromScene(Scene scene, ImportModelSettings settings = null, TryGenerateStripsDelegate tryGenerateStrips = null) =>
        AssimpBspImporter.BuildBSPFromScene(scene, settings, tryGenerateStrips);

    public static void ExportAssimp(string fileName, RWSection[] bspFile, bool flipUVs, ExportFormatDescription format, string textureExtension, SharpDX.Matrix worldTransform) =>
        AssimpSceneExporter.ExportAssimp(fileName, bspFile, flipUVs, format, textureExtension, worldTransform);

    public static void ExportAssimp(AssimpContext context, string fileName, RWSection[] bspFile, bool flipUVs, ExportFormatDescription format, string textureExtension, SharpDX.Matrix worldTransform) =>
        AssimpSceneExporter.ExportAssimp(context, fileName, bspFile, flipUVs, format, textureExtension, worldTransform);

    internal static Scene BuildExportScene(RWSection[] bspFile, string textureExtension, SharpDX.Matrix worldTransform) =>
        AssimpSceneExporter.BuildExportScene(bspFile, textureExtension, worldTransform);

    internal static void ClumpToScene(Scene scene, Clump_0010 clump, string textureExtension, SharpDX.Matrix worldTransform) =>
        AssimpSceneExporter.ClumpToScene(scene, clump, textureExtension, worldTransform);
}
