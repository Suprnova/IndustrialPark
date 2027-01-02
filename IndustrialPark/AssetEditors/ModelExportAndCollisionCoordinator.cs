using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Other.Async;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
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
                    ConvertBSPtoOBJ(fileName, RenderWareModelSectionUtility.ReadSections(assetData, out RWVersion _, treatStuffAsByteArray: false), true);
            }
            else
            {
                string outputPath = Path.ChangeExtension(fileName, format.FileExtension);
                if (exportAssimp != null)
                    exportAssimp(outputPath, assetData, format, textureExtension);
                else
                    ExportAssimp(outputPath, RenderWareModelSectionUtility.ReadSections(assetData, out RWVersion _, treatStuffAsByteArray: false), true, format, textureExtension, Matrix.Identity);
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (exportTexturesAsync != null)
            {
                progress?.Report(OperationProgress.Indeterminate("Exporting textures..."));
                string folderName = Path.GetDirectoryName(fileName);
                await exportTexturesAsync(folderName, progress, cancellationToken).ConfigureAwait(false);
            }
        }

        public static async Task<IReadOnlyList<string>> ExportModelWithTextureSnapshotAsync(
            string fileName,
            byte[] assetData,
            AssetType assetType,
            ExportFormatDescription format,
            string textureExtension,
            bool allowBspToObj,
            TexturePngExportSnapshot textureSnapshot,
            Action<TexturePngExportSnapshot, string, IProgress<OperationProgress>, CancellationToken> exportTextureSnapshot = null,
            IProgress<OperationProgress> progress = null,
            CancellationToken cancellationToken = default,
            Func<string, byte[], CancellationToken, Task> writeRawBytesAsync = null,
            Action<string, byte[]> exportBspObj = null,
            Action<string, byte[], ExportFormatDescription, string> exportAssimp = null)
        {
            IReadOnlyList<string> warnings = Array.Empty<string>();

            Func<string, IProgress<OperationProgress>, CancellationToken, Task> exportTexturesAsync = null;
            if (textureSnapshot != null)
            {
                warnings = textureSnapshot.Warnings ?? Array.Empty<string>();
                exportTexturesAsync = (folderName, p, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (exportTextureSnapshot != null)
                        exportTextureSnapshot(textureSnapshot, folderName, p, ct);
                    else
                        TextureConverter.ExportTexturesAsPng(textureSnapshot, folderName, p, ct);
                    return Task.CompletedTask;
                };
            }

            await ExportModelAsync(
                fileName,
                assetData,
                assetType,
                format,
                textureExtension,
                allowBspToObj,
                exportTexturesAsync: exportTexturesAsync,
                progress: progress,
                cancellationToken: cancellationToken,
                writeRawBytesAsync: writeRawBytesAsync,
                exportBspObj: exportBspObj,
                exportAssimp: exportAssimp).ConfigureAwait(false);

            return warnings;
        }

        public static async Task<IReadOnlyList<string>> ExportModelWithArchiveTexturesAsync(
            string fileName,
            byte[] assetData,
            AssetType assetType,
            ExportFormatDescription format,
            string textureExtension,
            bool allowBspToObj,
            TextureArchiveReferenceSnapshot archiveTextures,
            Func<byte[], CancellationToken, string[]> extractTextureNames = null,
            Func<TextureArchiveReferenceSnapshot, IEnumerable<string>, CancellationToken, TexturePngExportSnapshot> captureTextureSnapshot = null,
            Action<TexturePngExportSnapshot, string, IProgress<OperationProgress>, CancellationToken> exportTextureSnapshot = null,
            IProgress<OperationProgress> progress = null,
            CancellationToken cancellationToken = default,
            Func<string, byte[], CancellationToken, Task> writeRawBytesAsync = null,
            Action<string, byte[]> exportBspObj = null,
            Action<string, byte[], ExportFormatDescription, string> exportAssimp = null)
        {
            IReadOnlyList<string> warnings = Array.Empty<string>();

            Func<string, IProgress<OperationProgress>, CancellationToken, Task> exportTexturesAsync = null;
            if (archiveTextures != null && archiveTextures.Count > 0)
            {
                exportTexturesAsync = (folderName, p, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    p?.Report(OperationProgress.Indeterminate("Preparing textures..."));

                    string[] textureNames = extractTextureNames != null
                        ? extractTextureNames(assetData, ct)
                        : AssetRenderWareModel.ExtractTextureNames(assetData, ct);

                    if (textureNames == null || textureNames.Length == 0)
                        return Task.CompletedTask;

                    ct.ThrowIfCancellationRequested();

                    TexturePngExportSnapshot textureSnapshot = captureTextureSnapshot != null
                        ? captureTextureSnapshot(archiveTextures, textureNames, ct)
                        : TextureConverter.CapturePngExportSnapshot(archiveTextures, textureNames, ct);

                    warnings = textureSnapshot?.Warnings ?? Array.Empty<string>();

                    if (textureSnapshot != null && textureSnapshot.Count > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (exportTextureSnapshot != null)
                            exportTextureSnapshot(textureSnapshot, folderName, p, ct);
                        else
                            TextureConverter.ExportTexturesAsPng(textureSnapshot, folderName, p, ct);
                    }

                    return Task.CompletedTask;
                };
            }

            await ExportModelAsync(
                fileName,
                assetData,
                assetType,
                format,
                textureExtension,
                allowBspToObj,
                exportTexturesAsync: exportTexturesAsync,
                progress: progress,
                cancellationToken: cancellationToken,
                writeRawBytesAsync: writeRawBytesAsync,
                exportBspObj: exportBspObj,
                exportAssimp: exportAssimp).ConfigureAwait(false);

            return warnings;
        }

        public static async Task<bool> RunGuardedModelImportAsync(
            Func<bool> isBusy,
            Action<bool> setBusy,
            Func<Task<byte[]>> acquireModelAsync,
            Action<byte[]> applyModel,
            Action<Exception> onError = null,
            Func<bool> isDisposed = null,
            Func<bool> canApply = null)
        {
            ArgumentNullException.ThrowIfNull(isBusy);
            ArgumentNullException.ThrowIfNull(setBusy);
            ArgumentNullException.ThrowIfNull(acquireModelAsync);
            ArgumentNullException.ThrowIfNull(applyModel);

            if (isBusy())
                return false;

            setBusy(true);
            try
            {
                if (await acquireModelAsync() is byte[] newModel &&
                    !(isDisposed?.Invoke() ?? false) &&
                    (canApply?.Invoke() ?? true))
                {
                    applyModel(newModel);
                    return true;
                }

                return false;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                if (!(isDisposed?.Invoke() ?? false) && (canApply?.Invoke() ?? true))
                    onError?.Invoke(ex);
                return false;
            }
            finally
            {
                setBusy(false);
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

        public static Task<(byte[] Data, RWVersion RenderWareVersion)> RemoveCollisionTreeAsync(
            byte[] originalData,
            CancellationToken cancellationToken = default,
            Func<byte[], CancellationToken, (byte[] Data, RWVersion RenderWareVersion)> remover = null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = remover != null
                ? remover(originalData, cancellationToken)
                : AssetRenderWareModel.RemoveCollisionTreeData(originalData, cancellationToken);

            return Task.FromResult(result);
        }

        public static Task<(byte[] Data, RWVersion RenderWareVersion)> ApplyVertexColorsAsync(
            byte[] originalData,
            Func<Vector4, Vector4> getColor,
            CancellationToken cancellationToken = default,
            Func<byte[], Func<Vector4, Vector4>, CancellationToken, (byte[] Data, RWVersion RenderWareVersion)> applier = null)
        {
            ArgumentNullException.ThrowIfNull(getColor);
            cancellationToken.ThrowIfCancellationRequested();

            var result = applier != null
                ? applier(originalData, getColor, cancellationToken)
                : AssetRenderWareModel.ApplyVertexColorsData(originalData, getColor, cancellationToken);

            return Task.FromResult(result);
        }

        public static Task<(byte[] Data, RWVersion RenderWareVersion)> ApplyScaleAsync(
            byte[] originalData,
            Vector3 factor,
            CancellationToken cancellationToken = default,
            Func<byte[], Vector3, CancellationToken, (byte[] Data, RWVersion RenderWareVersion)> applier = null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = applier != null
                ? applier(originalData, factor, cancellationToken)
                : AssetRenderWareModel.ApplyScaleData(originalData, factor, cancellationToken);

            return Task.FromResult(result);
        }

        public static Task<(byte[] Data, RWVersion RenderWareVersion)> ApplyRotationAsync(
            byte[] originalData,
            float yaw,
            float pitch,
            float roll,
            CancellationToken cancellationToken = default,
            Func<byte[], float, float, float, CancellationToken, (byte[] Data, RWVersion RenderWareVersion)> applier = null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = applier != null
                ? applier(originalData, yaw, pitch, roll, cancellationToken)
                : AssetRenderWareModel.ApplyRotationData(originalData, yaw, pitch, roll, cancellationToken);

            return Task.FromResult(result);
        }

        public static Task<(byte[] Data, RWVersion RenderWareVersion)> ApplyAtomicFlagsAsync(
            byte[] originalData,
            AtomicFlags[] flags,
            CancellationToken cancellationToken = default,
            Func<byte[], AtomicFlags[], CancellationToken, (byte[] Data, RWVersion RenderWareVersion)> applier = null)
        {
            ArgumentNullException.ThrowIfNull(flags);
            cancellationToken.ThrowIfCancellationRequested();

            var result = applier != null
                ? applier(originalData, flags, cancellationToken)
                : AssetRenderWareModel.ApplyAtomicFlagsData(originalData, flags, cancellationToken);

            return Task.FromResult(result);
        }

        public static Task<(byte[] Data, RWVersion RenderWareVersion)> ApplyMaterialsAsync(
            byte[] originalData,
            Material_0007[] materials,
            CancellationToken cancellationToken = default,
            Func<byte[], Material_0007[], CancellationToken, (byte[] Data, RWVersion RenderWareVersion)> applier = null)
        {
            ArgumentNullException.ThrowIfNull(materials);
            cancellationToken.ThrowIfCancellationRequested();

            var result = applier != null
                ? applier(originalData, materials, cancellationToken)
                : AssetRenderWareModel.ApplyMaterialsData(originalData, materials, cancellationToken);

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
            return Task.FromResult(RenderWareModelSectionUtility.ExportSections([rwModel], renderWareVersion, treatStuffAsByteArray: false));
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
