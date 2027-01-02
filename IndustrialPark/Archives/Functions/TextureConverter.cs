using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Archives;

public static class TextureConverter
{
    public static void SetupTextureDisplay(
        IEnumerable<AssetRWTX> assets,
        IArchiveDisplaySink displaySink = null,
        IArchivePromptService promptService = null) =>
        TextureDisplayService.Default.SetupTextureDisplay(assets, displaySink, promptService);

    public static bool TryDecodeTextureForDisplay(
        AssetRWTX rwtx,
        out PreDecodedTexture preDecoded,
        out TextureDecodeError error) =>
        TextureDisplayService.Default.TryDecodeTextureForDisplay(rwtx, out preDecoded, out error);

    public static PreDecodedTextureBatch PreDecodeTexturesForDisplay(
        IEnumerable<AssetRWTX> assets,
        CancellationToken cancellationToken = default) =>
        TextureDisplayService.Default.PreDecodeTexturesForDisplay(assets, cancellationToken);

    public static void UploadPreDecodedTextures(
        PreDecodedTextureBatch batch,
        IArchiveDisplaySink displaySink = null) =>
        TextureDisplayService.Default.UploadPreDecodedTextures(batch, displaySink);

    internal static void UploadPreDecodedTexturesCore(
        PreDecodedTextureBatch batch,
        IArchiveDisplaySink displaySink) =>
        TextureDisplayService.UploadPreDecodedTexturesCore(batch, displaySink);

    public static void EnableTextureForDisplay(
        AssetRWTX RWTX,
        IArchiveDisplaySink displaySink = null,
        IArchivePromptService promptService = null) =>
        TextureDisplayService.Default.EnableTextureForDisplay(RWTX, displaySink, promptService);

    public static TextureTxdReferenceSnapshot CaptureTxdReferenceSnapshot(IEnumerable<AssetRWTX> assets) =>
        TextureTxdArchiveService.Default.CaptureTxdReferenceSnapshot(assets);

    public static TextureTxdExportSnapshot CaptureTxdExportSnapshot(
        TextureTxdReferenceSnapshot referenceSnapshot,
        CancellationToken cancellationToken = default) =>
        TextureTxdArchiveService.Default.CaptureTxdExportSnapshot(referenceSnapshot, cancellationToken);

    public static TextureTxdExportSnapshot CaptureTxdExportSnapshot(IEnumerable<AssetRWTX> assets) =>
        TextureTxdArchiveService.Default.CaptureTxdExportSnapshot(assets);

    public static void ExportTXD(IEnumerable<AssetRWTX> assets, string fileName, IArchivePromptService promptService = null) =>
        TextureTxdArchiveService.Default.ExportTxd(assets, fileName, promptService);

    public static void ExportTXD(
        TextureTxdReferenceSnapshot referenceSnapshot,
        string fileName,
        IArchivePromptService promptService = null,
        CancellationToken cancellationToken = default) =>
        TextureTxdArchiveService.Default.ExportTxd(referenceSnapshot, fileName, promptService, cancellationToken);

    public static void ExportTXD(TextureTxdExportSnapshot snapshot, string fileName, IArchivePromptService promptService = null) =>
        TextureTxdArchiveService.Default.ExportTxd(snapshot, fileName, promptService);

    public static List<AssetRWTX> ImportTXD(string fileName, GameVersion game) =>
        TextureTxdArchiveService.Default.ImportTxd(fileName, game);

    public static Bitmap GetTextureAsBitmap(TextureNative_0015 texture) =>
        TextureBitmapDecoder.Default.GetTextureAsBitmap(texture);

    public static Task<Bitmap> GetTextureAsBitmapAsync(TextureNative_0015 texture, CancellationToken cancellationToken = default) =>
        TextureBitmapDecoder.Default.GetTextureAsBitmapAsync(texture, cancellationToken);

    internal static TextureNative_0015 CloneTexture(TextureNative_0015 texture, bool baseMipOnly = false) =>
        TextureNativeCloner.Clone(texture, baseMipOnly);

    public static List<(string, Bitmap)> GetTexturesAsBitmaps(IEnumerable<AssetRWTX> assets) =>
        TextureBitmapDecoder.Default.GetTexturesAsBitmaps(assets);

    public static Dictionary<string, Bitmap> GetTexturesAsBitmaps(Archive archive, string[] textureNames) =>
        TextureBitmapDecoder.Default.GetTexturesAsBitmaps(archive, textureNames);

    public static TexturePngReferenceSnapshot CapturePngReferenceSnapshot(IEnumerable<AssetRWTX> assets) =>
        TexturePngBatchExporter.Default.CapturePngReferenceSnapshot(assets);

    public static TexturePngExportSnapshot CapturePngExportSnapshot(
        TexturePngReferenceSnapshot referenceSnapshot,
        CancellationToken cancellationToken = default) =>
        TexturePngBatchExporter.Default.CapturePngExportSnapshot(referenceSnapshot, cancellationToken);

    public static TexturePngExportSnapshot CapturePngExportSnapshot(IEnumerable<AssetRWTX> assets) =>
        TexturePngBatchExporter.Default.CapturePngExportSnapshot(assets);

    public static TexturePngExportSnapshot CapturePngExportSnapshot(
        IEnumerable<Archive> archives,
        IEnumerable<string> textureNames) =>
        TexturePngBatchExporter.Default.CapturePngExportSnapshot(archives, textureNames);

    public static TextureArchiveReferenceSnapshot CaptureArchiveTextureReferences(IEnumerable<Archive> archives) =>
        TexturePngBatchExporter.Default.CaptureArchiveTextureReferences(archives);

    public static TexturePngExportSnapshot CapturePngExportSnapshot(
        TextureArchiveReferenceSnapshot archiveTextures,
        IEnumerable<string> textureNames,
        CancellationToken cancellationToken = default) =>
        TexturePngBatchExporter.Default.CapturePngExportSnapshot(archiveTextures, textureNames, cancellationToken);

    public static IReadOnlyList<string> ExportTexturesAsPng(
        TexturePngReferenceSnapshot referenceSnapshot,
        string folder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        TexturePngBatchExporter.Default.ExportTexturesAsPng(referenceSnapshot, folder, progress, cancellationToken);

    public static void ExportTexturesAsPng(
        TexturePngExportSnapshot snapshot,
        string folder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        TexturePngBatchExporter.Default.ExportTexturesAsPng(snapshot, folder, progress, cancellationToken);

    public static void ExportTexturesAsPng(IEnumerable<AssetRWTX> assets, string folder) =>
        TexturePngBatchExporter.Default.ExportTexturesAsPng(assets, folder);

    public static void ExportTexturesAsPng(IEnumerable<Archive> archives, string[] textureNames, string folder) =>
        TexturePngBatchExporter.Default.ExportTexturesAsPng(archives, textureNames, folder);

    public static void ExportTexturesAsPng(
        IEnumerable<Archive> archives,
        string[] textureNames,
        string folder,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken) =>
        TexturePngBatchExporter.Default.ExportTexturesAsPng(archives, textureNames, folder, progress, cancellationToken);

    public static void ExportTexturesAsPng(
        IEnumerable<AssetRWTX> assets,
        string folder,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken) =>
        TexturePngBatchExporter.Default.ExportTexturesAsPng(assets, folder, progress, cancellationToken);
}
