using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Async;
using IndustrialPark.Models;
using RenderWareFile;
using SharpDX;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using static IndustrialPark.Models.Assimp_IO;
using static IndustrialPark.Models.BSP_IO;

namespace IndustrialPark.ArchiveEditors
{
    public readonly record struct CollisionStatsDisplay(string VertexCountText, string TriangleCountText);

    public readonly record struct CollisionButtonStates(bool BuildEnabled, bool RemoveEnabled);

    public static class ModelExportAndCollisionCoordinator
    {
        public static string BuildExportDialogFilter(ExportFormatDescription format) =>
            format == null
                ? "RenderWare DFF|*.dff"
                : $"{format.Description}|*.{format.FileExtension}";

        public static bool CanExportModel(bool isNativeData, Platform platform) =>
            !(isNativeData && platform == Platform.PlayStation2);

        public static CollisionButtonStates GetCollisionButtonStates(bool isNativeData, bool hasCollisionPlg) =>
            new(!isNativeData, hasCollisionPlg);

        public static CollisionStatsDisplay FormatCollisionStats(long? vertexAmount, long? triangleAmount) =>
            new((vertexAmount ?? 0).ToString(), (triangleAmount ?? 0).ToString());

        public static async Task ExportModelAsync(
            string fileName,
            byte[] assetData,
            AssetType assetType,
            ExportFormatDescription format,
            string textureExtension,
            bool allowBspToObj,
            Func<string, IProgress<OperationProgress>, CancellationToken, Task> exportTexturesAsync = null,
            IProgress<OperationProgress> progress = null,
            CancellationToken cancellationToken = default,
            Func<string, byte[], CancellationToken, Task> writeRawBytesAsync = null,
            Action<string, byte[]> exportBspObj = null,
            Action<string, byte[], ExportFormatDescription, string> exportAssimp = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
            ArgumentNullException.ThrowIfNull(assetData);

            cancellationToken.ThrowIfCancellationRequested();

            if (format == null)
            {
                if (writeRawBytesAsync != null)
                    await writeRawBytesAsync(fileName, assetData, cancellationToken).ConfigureAwait(false);
                else
                    await File.WriteAllBytesAsync(fileName, assetData, cancellationToken).ConfigureAwait(false);
            }
            else if (allowBspToObj &&
                     string.Equals(format.FileExtension, "obj", StringComparison.OrdinalIgnoreCase) &&
                     assetType == AssetType.BSP)
            {
                if (exportBspObj != null)
                    exportBspObj(fileName, assetData);
                else
                    ConvertBSPtoOBJ(fileName, ReadFileMethods.ReadRenderWareFile(assetData), true);
            }
            else
            {
                string outputPath = Path.ChangeExtension(fileName, format.FileExtension);
                if (exportAssimp != null)
                    exportAssimp(outputPath, assetData, format, textureExtension);
                else
                    ExportAssimp(outputPath, ReadFileMethods.ReadRenderWareFile(assetData), true, format, textureExtension, Matrix.Identity);
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (exportTexturesAsync != null)
            {
                progress?.Report(OperationProgress.Indeterminate("Exporting textures..."));
                string folderName = Path.GetDirectoryName(fileName);
                await exportTexturesAsync(folderName, progress, cancellationToken).ConfigureAwait(false);
            }
        }

        public static Task<(byte[] Data, RWVersion RenderWareVersion)> BuildCollisionTreeAsync(
            byte[] originalData,
            GameVersion game,
            bool isNativeData,
            CancellationToken cancellationToken = default,
            Func<byte[], GameVersion, bool, CancellationToken, (byte[] Data, RWVersion RenderWareVersion)> builder = null)
        {
            ArgumentNullException.ThrowIfNull(originalData);
            cancellationToken.ThrowIfCancellationRequested();

            var result = builder != null
                ? builder(originalData, game, isNativeData, cancellationToken)
                : AssetRenderWareModel.BuildCollisionTreeData(originalData, game, isNativeData, cancellationToken: cancellationToken);

            return Task.FromResult(result);
        }

        public static Task<byte[]> ConvertCollisionModelAsync(
            string fileName,
            RWVersion renderWareVersion,
            CancellationToken cancellationToken = default,
            Func<string, RWVersion, byte[]> converter = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
            cancellationToken.ThrowIfCancellationRequested();

            if (converter != null)
                return Task.FromResult(converter(fileName, renderWareVersion));

            RWSection rwModel = CreateCollDFFFromAssimp(fileName);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(ReadFileMethods.ExportRenderWareFile(rwModel, renderWareVersion));
        }

        public static Func<Vector4, Vector4> CreateVertexColorTransform(Vector4 targetColor, Operation operation) =>
            oldColor => new Vector4(
                operation.PerformAndClamp(oldColor.X, targetColor.X),
                operation.PerformAndClamp(oldColor.Y, targetColor.Y),
                operation.PerformAndClamp(oldColor.Z, targetColor.Z),
                operation.PerformAndClamp(oldColor.W, targetColor.W));

        public static Vector3 DegreesToRadians(Vector3 degrees) =>
            new(
                MathUtil.DegreesToRadians(degrees.X),
                MathUtil.DegreesToRadians(degrees.Y),
                MathUtil.DegreesToRadians(degrees.Z));
    }
}
