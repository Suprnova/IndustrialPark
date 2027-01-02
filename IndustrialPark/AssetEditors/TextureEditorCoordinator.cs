using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.Other;
using static IndustrialPark.Archives.TextureIOHelper;

namespace IndustrialPark.ArchiveEditors
{
    public readonly record struct TexturePreviewQuickKey(
        TextureNative_0015 Native,
        TexturePlatformID PlatformType,
        short Width,
        short Height,
        byte BitDepth,
        byte Compression,
        byte Type,
        TextureRasterFormat RasterFormatFlags,
        int D3dFormat,
        bool HasAlpha,
        byte[] Mip0Data,
        int Mip0DataLength,
        RenderWareFile.Color[] Palette,
        int PaletteLength,
        uint Ps2Width,
        uint Ps2Height,
        uint Ps2Depth,
        uint Ps2FullRasterFormat,
        int Ps2GsMipmapDataSize,
        byte[] Ps2SectionData,
        int Ps2SectionDataLength);

    public readonly record struct TexturePreviewDecodeResult(
        bool SkippedDecode,
        Bitmap Bitmap,
        byte[] Fingerprint);

    public interface ITextureEditorAssetSource
    {
        string AssetName { get; }
        GameVersion Game { get; }
        Platform Platform { get; }
        Endianness Endianness { get; }
        TextureNative_0015 Native { get; }
        byte[] Serialize(Endianness endianness);
        void ReplaceDictionary(byte[] data);
    }

    public static class TextureEditorCoordinator
    {
        public static TexturePreviewQuickKey CapturePreviewQuickKey(TextureNative_0015 native)
        {
            if (native == null)
                return default;

            var s = native.textureNativeStruct;
            byte[] mip0Data = s?.mipMaps != null && s.mipMaps.Length > 0 ? s.mipMaps[0].data : null;
            var palette = s?.palette;
            var ps2 = native.PS2RasterFormat;

            return new TexturePreviewQuickKey(
                Native: native,
                PlatformType: s?.platformType ?? default,
                Width: s?.width ?? 0,
                Height: s?.height ?? 0,
                BitDepth: s?.bitDepth ?? 0,
                Compression: s?.compression ?? 0,
                Type: s?.type ?? 0,
                RasterFormatFlags: s?.rasterFormatFlags ?? default,
                D3dFormat: s != null ? (int)s.d3dFormat : 0,
                HasAlpha: s?.hasAlpha ?? false,
                Mip0Data: mip0Data,
                Mip0DataLength: mip0Data?.Length ?? 0,
                Palette: palette,
                PaletteLength: palette?.Length ?? 0,
                Ps2Width: ps2?.Width ?? 0,
                Ps2Height: ps2?.Height ?? 0,
                Ps2Depth: ps2?.Depth ?? 0,
                Ps2FullRasterFormat: ps2?.FullRasterFormat ?? 0,
                Ps2GsMipmapDataSize: ps2?.gsMipmapDataSize ?? 0,
                Ps2SectionData: ps2?.sectionData,
                Ps2SectionDataLength: ps2?.sectionData?.Length ?? 0);
        }

        public static bool ShouldSchedulePreviewRefresh(
            bool hasPreviewBitmap,
            byte[] lastDecodedFingerprint,
            TexturePreviewQuickKey? lastQuickKey,
            TexturePreviewQuickKey currentQuickKey,
            bool forceRefresh)
        {
            if (forceRefresh || !hasPreviewBitmap || lastDecodedFingerprint == null || !lastQuickKey.HasValue)
                return true;

            return !lastQuickKey.Value.Equals(currentQuickKey);
        }

        public static bool CanReusePreviewBitmapForExport(
            bool hasPreviewBitmap,
            bool previewDirty,
            bool isDecodeRunning,
            TexturePreviewQuickKey? lastDecodedQuickKey,
            TexturePreviewQuickKey currentQuickKey)
        {
            if (!hasPreviewBitmap || previewDirty || isDecodeRunning || !lastDecodedQuickKey.HasValue)
                return false;

            return lastDecodedQuickKey.Value.Equals(currentQuickKey);
        }

        public static bool TryClonePreviewBitmap(
            Bitmap previewBitmap,
            out Bitmap bitmapCopy,
            out Exception error,
            Func<Bitmap, Bitmap> cloneBitmap = null)
        {
            if (previewBitmap == null)
            {
                bitmapCopy = null;
                error = new InvalidOperationException("Texture preview bitmap is not available.");
                return false;
            }

            try
            {
                bitmapCopy = cloneBitmap != null ? cloneBitmap(previewBitmap) : new Bitmap(previewBitmap);
                if (bitmapCopy == null)
                {
                    error = new InvalidOperationException("Texture preview bitmap clone returned null.");
                    return false;
                }

                error = null;
                return true;
            }
            catch (Exception ex)
            {
                bitmapCopy = null;
                error = ex;
                return false;
            }
        }

        public static bool CanStartPreviewDecode(bool isClosed, bool isDisposed, bool disposing) =>
            !isClosed && !isDisposed && !disposing;

        public static bool ShouldApplyPreviewResult(
            bool isClosed,
            bool isDisposed,
            bool disposing,
            int requestVersion,
            int currentRequestVersion) =>
            !isClosed && !isDisposed && !disposing && requestVersion == currentRequestVersion;

        public static byte[] CaptureTextureNativeBytes(TextureNative_0015 native)
        {
            if (native == null)
                return null;

            return native.GetBytes(native.renderWareVersion);
        }

        public static TextureNative_0015 CaptureTextureNativeSnapshot(TextureNative_0015 native)
        {
            byte[] nativeBytes = CaptureTextureNativeBytes(native);
            if (nativeBytes == null)
                return null;

            return new TextureNative_0015(nativeBytes);
        }

        public static async Task<TexturePreviewDecodeResult> EvaluateAndDecodePreviewAsync(
            byte[] nativeSnapshotBytes,
            bool hasExistingBitmap,
            byte[] previousFingerprint,
            Func<TextureNative_0015, CancellationToken, Task<Bitmap>> decodeAsync,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(decodeAsync);
            cancellationToken.ThrowIfCancellationRequested();

            TextureNative_0015 nativeSnapshot = nativeSnapshotBytes != null
                ? new TextureNative_0015(nativeSnapshotBytes)
                : null;

            return await EvaluateAndDecodePreviewAsync(
                nativeSnapshot,
                hasExistingBitmap,
                previousFingerprint,
                decodeAsync,
                cancellationToken).ConfigureAwait(false);
        }

        public static async Task<TexturePreviewDecodeResult> EvaluateAndDecodePreviewAsync(
            TextureNative_0015 nativeSnapshot,
            bool hasExistingBitmap,
            byte[] previousFingerprint,
            Func<TextureNative_0015, CancellationToken, Task<Bitmap>> decodeAsync,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(decodeAsync);
            cancellationToken.ThrowIfCancellationRequested();

            byte[] currentFingerprint = ComputeTexturePixelFingerprint(nativeSnapshot);
            cancellationToken.ThrowIfCancellationRequested();

            if (hasExistingBitmap && previousFingerprint != null && previousFingerprint.SequenceEqual(currentFingerprint))
                return new TexturePreviewDecodeResult(SkippedDecode: true, Bitmap: null, Fingerprint: currentFingerprint);

            Bitmap bitmap = await decodeAsync(nativeSnapshot, cancellationToken).ConfigureAwait(false);
            return new TexturePreviewDecodeResult(SkippedDecode: false, Bitmap: bitmap, Fingerprint: currentFingerprint);
        }

        public static byte[] ComputeTexturePixelFingerprint(TextureNative_0015 native)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            if (native == null)
                return hash.GetHashAndReset();

            void AppendInt32(int value)
            {
                Span<byte> intBuffer = stackalloc byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(intBuffer, value);
                hash.AppendData(intBuffer);
            }

            var s = native.textureNativeStruct;
            if (s != null)
            {
                AppendInt32((int)s.platformType);
                AppendInt32(s.width);
                AppendInt32(s.height);
                AppendInt32(s.bitDepth);
                AppendInt32(s.compression);
                AppendInt32(s.type);
                AppendInt32((int)s.rasterFormatFlags);
                AppendInt32((int)s.d3dFormat);
                AppendInt32(s.hasAlpha ? 1 : 0);

                if (s.mipMaps != null && s.mipMaps.Length > 0 && s.mipMaps[0].data != null)
                {
                    AppendInt32(s.mipMaps[0].data.Length);
                    hash.AppendData(s.mipMaps[0].data);
                }

                if (s.palette != null)
                {
                    AppendInt32(s.palette.Length);
                    Span<byte> colorBuffer = stackalloc byte[4];
                    foreach (var color in s.palette)
                    {
                        colorBuffer[0] = color.R;
                        colorBuffer[1] = color.G;
                        colorBuffer[2] = color.B;
                        colorBuffer[3] = color.A;
                        hash.AppendData(colorBuffer);
                    }
                }
            }

            var ps2 = native.PS2RasterFormat;
            if (ps2 != null)
            {
                AppendInt32((int)ps2.Width);
                AppendInt32((int)ps2.Height);
                AppendInt32((int)ps2.Depth);
                AppendInt32((int)ps2.FullRasterFormat);
                AppendInt32(ps2.gsMipmapDataSize);
                if (ps2.sectionData != null)
                {
                    AppendInt32(ps2.sectionData.Length);
                    hash.AppendData(ps2.sectionData);
                }
            }

            return hash.GetHashAndReset();
        }

        public static ImageFormat ResolveImageFormat(string extension)
        {
            if (string.IsNullOrEmpty(extension))
                return null;

            return extension.ToLowerInvariant() switch
            {
                ".png" => ImageFormat.Png,
                ".bmp" => ImageFormat.Bmp,
                ".gif" => ImageFormat.Gif,
                ".jpg" or ".jpeg" => ImageFormat.Jpeg,
                ".tiff" => ImageFormat.Tiff,
                _ => null
            };
        }

        public static byte[] CaptureRwtexBytes(TextureNative_0015 native)
        {
            if (native == null)
                throw new InvalidDataException("Texture asset has no native entry.");

            return native.GetBytes(native.renderWareVersion);
        }

        public static byte[] CaptureTextureExportPayload(ITextureEditorAssetSource assetSource, string extension)
        {
            ArgumentNullException.ThrowIfNull(assetSource);

            return extension?.ToLowerInvariant() switch
            {
                ".txd" => assetSource.Serialize(assetSource.Endianness),
                ".rwtex" => CaptureRwtexBytes(assetSource.Native),
                _ => null
            };
        }

        public static byte[] CaptureTextureExportPayload(AssetRWTX currentAsset, string extension, Endianness endianness)
        {
            ArgumentNullException.ThrowIfNull(currentAsset);

            return extension?.ToLowerInvariant() switch
            {
                ".txd" => currentAsset.Serialize(endianness),
                ".rwtex" => CaptureRwtexBytes(currentAsset.Native),
                _ => null
            };
        }

        public static async Task ExportTextureAsync(
            string fileName,
            byte[] serializedPayload,
            Bitmap bitmapCopy,
            ImageFormat imageFormat,
            TextureNative_0015 nativeSnapshot = null,
            Func<TextureNative_0015, CancellationToken, Task<Bitmap>> decodeAsync = null,
            CancellationToken cancellationToken = default,
            byte[] nativeSnapshotBytes = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (serializedPayload != null)
            {
                await File.WriteAllBytesAsync(fileName, serializedPayload, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (imageFormat == null)
                throw new ArgumentNullException(nameof(imageFormat));

            if (bitmapCopy != null)
            {
                bitmapCopy.Save(fileName, imageFormat);
                return;
            }

            TextureNative_0015 resolvedSnapshot = nativeSnapshot;
            if (resolvedSnapshot == null && nativeSnapshotBytes != null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                resolvedSnapshot = new TextureNative_0015(nativeSnapshotBytes);
            }

            if (resolvedSnapshot == null)
                throw new InvalidDataException("Unable to export image: texture preview bitmap is not available.");

            var decoder = decodeAsync ?? TextureConverter.GetTextureAsBitmapAsync;
            using Bitmap decodedBitmap = await decoder(resolvedSnapshot, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (decodedBitmap == null)
                throw new InvalidDataException("Unable to export image: texture preview bitmap is not available.");

            decodedBitmap.Save(fileName, imageFormat);
        }

        public static async Task<AsyncProgressResult<bool>> RunTextureExportAsync(
            AsyncProgressCoordinator coordinator,
            string assetName,
            string fileName,
            byte[] serializedPayload,
            Bitmap bitmapCopy,
            ImageFormat imageFormat,
            TextureNative_0015 nativeSnapshot = null,
            Func<TextureNative_0015, CancellationToken, Task<Bitmap>> decodeAsync = null,
            Action<Exception> onError = null,
            CancellationToken cancellationToken = default,
            byte[] nativeSnapshotBytes = null)
        {
            ArgumentNullException.ThrowIfNull(coordinator);

            using (bitmapCopy)
            {
                return await coordinator.RunAsync(
                    "Exporting Texture",
                    (_, ct) => ExportTextureAsync(
                        fileName,
                        serializedPayload,
                        bitmapCopy,
                        imageFormat,
                        nativeSnapshot,
                        decodeAsync,
                        ct,
                        nativeSnapshotBytes),
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                    cancellationToken: cancellationToken,
                    onError: onError);
            }
        }

        public static async Task<byte[]> ImportTextureAsync(
            string filePath,
            GameVersion game,
            Platform platform,
            bool flip,
            bool mipmaps,
            bool compress,
            bool transFix,
            bool isScooby,
            IProgress<OperationProgress> progress = null,
            CancellationToken cancellationToken = default,
            Func<string, CancellationToken, Task<byte[]>> readFileBytesAsync = null,
            Func<GameVersion, Platform, string, bool, bool, bool, bool, IProgress<OperationProgress>, CancellationToken, Task<byte[]>> importBitmapAsync = null,
            Func<byte[], byte[]> fixForScooby = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
            cancellationToken.ThrowIfCancellationRequested();

            byte[] importedData;
            if (string.Equals(Path.GetExtension(filePath), ".rwtex", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report(OperationProgress.Indeterminate($"Reading {Path.GetFileName(filePath)}..."));
                byte[] rawBytes = readFileBytesAsync != null
                    ? await readFileBytesAsync(filePath, cancellationToken).ConfigureAwait(false)
                    : await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();
                importedData = ReadFileMethods.ExportRenderWareFile(
                    new TextureDictionary_0016(new TextureNative_0015(rawBytes)),
                    currentTextureVersion(game, platform));
            }
            else if (importBitmapAsync != null)
            {
                importedData = await importBitmapAsync(
                    game,
                    platform,
                    filePath,
                    flip,
                    mipmaps,
                    compress,
                    transFix,
                    progress,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var records = await CreateRWTXsFromBitmapsAsync(
                    game,
                    platform,
                    [filePath],
                    false,
                    flip,
                    mipmaps,
                    compress,
                    transFix,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                if (records == null || records.Count == 0)
                    throw new InvalidDataException($"Unable to import texture '{Path.GetFileName(filePath)}'.");

                importedData = records[0].Data;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (isScooby)
            {
                if (fixForScooby != null)
                    importedData = fixForScooby(importedData);
                else
                    FixTextureForScooby(ref importedData);
            }

            return importedData;
        }
    }
}
