using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Archives;

public sealed class BitmapToRwtxImporter
{
    public static BitmapToRwtxImporter Default { get; } = new BitmapToRwtxImporter(ExternalTxdConverter.Default);

    private readonly IExternalTxdConverter converter;

    public BitmapToRwtxImporter(IExternalTxdConverter converter)
    {
        this.converter = converter ?? throw new ArgumentNullException(nameof(converter));
    }

    public AssetRecord CreateFromBitmap(
        GameVersion game,
        Platform platform,
        string fileName,
        bool appendRW3,
        bool flip,
        bool mipmaps,
        bool compress,
        bool transFix)
    {
        return CreateFromBitmaps(game, platform, new List<string> { fileName }, appendRW3, flip, mipmaps, compress, transFix)[0];
    }

    public List<AssetRecord> CreateFromBitmaps(
        GameVersion game,
        Platform platform,
        List<string> fileNames,
        bool appendRW3,
        bool flip,
        bool mipmaps,
        bool compress,
        bool transFix)
    {
        if (fileNames.Count == 0)
            return new List<AssetRecord>();

        if (transFix)
            compress = false;

        List<TextureNative_0015> textureNativeList = BuildTextureNatives(
            fileNames,
            game,
            appendRW3,
            flip,
            progress: null,
            cancellationToken: default);

        byte[] inputTxd = ReadFileMethods.ExportRenderWareFile(
            new TextureDictionary_0016(textureNativeList),
            RenderWareTextureVersionHelper.GetTextureVersion(game, platform));

        byte[] outputTxd = converter.ConvertTxdBytes(
            inputTxd,
            compress,
            mipmaps,
            BuildCustomOutputIni(platform),
            inputIsPcDir: true,
            waitMilliseconds: 300000);

        return PackageConvertedTextures(outputTxd, game, platform, appendRW3, transFix, default);
    }

    public async Task<List<AssetRecord>> CreateFromBitmapsAsync(
        GameVersion game,
        Platform platform,
        List<string> fileNames,
        bool appendRW3,
        bool flip,
        bool mipmaps,
        bool compress,
        bool transFix,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        if (fileNames.Count == 0)
            return new List<AssetRecord>();

        if (transFix)
            compress = false;

        int totalSteps = fileNames.Count + 1;
        List<TextureNative_0015> textureNativeList = BuildTextureNatives(
            fileNames,
            game,
            appendRW3,
            flip,
            progress,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        byte[] inputTxd = ReadFileMethods.ExportRenderWareFile(
            new TextureDictionary_0016(textureNativeList),
            RenderWareTextureVersionHelper.GetTextureVersion(game, platform));

        progress?.Report(OperationProgress.Create(fileNames.Count, totalSteps, "Compressing textures..."));

        byte[] outputTxd = await converter.ConvertTxdBytesAsync(
            inputTxd,
            compress,
            mipmaps,
            BuildCustomOutputIni(platform),
            inputIsPcDir: true,
            waitMilliseconds: 300000,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        List<AssetRecord> records = PackageConvertedTextures(outputTxd, game, platform, appendRW3, transFix, cancellationToken);
        progress?.Report(OperationProgress.Create(totalSteps, totalSteps, "Done"));
        return records;
    }

    private string BuildCustomOutputIni(Platform platform) =>
        $"gameRoot={converter.TempPcTxdsDir}\r\n" +
        $"outputRoot={converter.TempGcTxdsDir}\r\n" +
        "targetVersion=VC\r\n" +
        $"targetPlatform={RenderWareTextureVersionHelper.GetTargetPlatformName(platform)}\r\n";

    private static List<TextureNative_0015> BuildTextureNatives(
        List<string> fileNames,
        GameVersion game,
        bool appendRW3,
        bool flip,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken)
    {
        var textureNativeList = new List<TextureNative_0015>(fileNames.Count);
        int totalSteps = fileNames.Count + 1;

        for (int index = 0; index < fileNames.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string fileName = fileNames[index];
            string textureName = Path.GetFileNameWithoutExtension(fileName);
            progress?.Report(OperationProgress.Create(index, totalSteps, $"Decoding {textureName}..."));

            using Bitmap bitmap = new Bitmap(fileName);
            if (flip)
                bitmap.RotateFlip(RotateFlipType.RotateNoneFlipY);

            byte[] pixelBytes = ExtractBgra32Pixels(bitmap, cancellationToken);
            textureNativeList.Add(BuildTextureNative(textureName, bitmap.Width, bitmap.Height, pixelBytes, game, appendRW3));
        }

        return textureNativeList;
    }

    internal static TextureNative_0015 BuildTextureNative(
        string textureName,
        int width,
        int height,
        byte[] pixelBytes,
        GameVersion game,
        bool appendRW3) =>
        new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                textureName = textureName + (appendRW3 && game != GameVersion.N100F ? ".RW3" : ""),
                alphaName = "",
                height = (short)height,
                width = (short)width,
                mipMapCount = 1,
                addressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
                addressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
                filterMode = TextureFilterMode.FILTERLINEAR,
                bitDepth = 32,
                platformType = TexturePlatformID.PCD3D8,
                compression = 0,
                hasAlpha = false,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                type = 4,
                mipMaps = new MipMapEntry[] { new MipMapEntry(pixelBytes.Length, pixelBytes) },
            },
            textureNativeExtension = new Extension_0003()
        };

    internal static List<AssetRecord> PackageConvertedTextures(
        byte[] outputTxd,
        GameVersion game,
        Platform platform,
        bool appendRW3,
        bool transFix,
        CancellationToken cancellationToken)
    {
        var records = new List<AssetRecord>();
        RWVersion rwVersion = RenderWareTextureVersionHelper.GetTextureVersion(game, platform);
        var dictionary = (TextureDictionary_0016)ReadFileMethods.ReadRenderWareFile(outputTxd)[0];

        foreach (TextureNative_0015 texture in dictionary.textureNativeList)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string sanitizedTexture = game == GameVersion.N100F && appendRW3
                ? texture.textureNativeStruct.textureName + ".RW3"
                : texture.textureNativeStruct.textureName;
            byte[] data = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(texture), rwVersion);
            // fix for apparent transparency issue
            if (transFix && platform == Platform.GameCube)
                data[0x9B] = 0x01;

            records.Add(new AssetRecord(
                sanitizedTexture,
                AssetType.Texture,
                AssetService.AssetFlagsFromAssetType(AssetType.Texture, game, platform),
                data,
                game,
                platform));
        }

        return records;
    }

    internal static byte[] PackBgra32Scanlines(ReadOnlySpan<byte> source, int width, int height, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);

        int rowBytes = checked(width * 4);
        int totalBytes = checked(rowBytes * height);
        if (totalBytes == 0)
            return Array.Empty<byte>();

        long absStrideLong = Math.Abs((long)stride);
        if (absStrideLong < rowBytes || absStrideLong > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(stride), stride, $"Absolute stride must be at least {rowBytes} bytes.");

        int absStride = (int)absStrideLong;
        long requiredBytes = (long)(height - 1) * absStride + rowBytes;
        if (source.Length < requiredBytes)
            throw new ArgumentException($"Source buffer length ({source.Length}) is smaller than the required {requiredBytes} bytes.", nameof(source));

        byte[] output = new byte[totalBytes];
        if (stride == rowBytes)
        {
            source.Slice(0, totalBytes).CopyTo(output);
            return output;
        }

        if (stride > 0)
        {
            for (int j = 0; j < height; j++)
                source.Slice(j * stride, rowBytes).CopyTo(output.AsSpan(j * rowBytes, rowBytes));
        }
        else
        {
            for (int j = 0; j < height; j++)
                source.Slice((height - 1 - j) * absStride, rowBytes).CopyTo(output.AsSpan(j * rowBytes, rowBytes));
        }

        return output;
    }

    internal static byte[] CopyBgra32Scanlines(IntPtr scan0, int width, int height, int stride, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);

        int rowBytes = checked(width * 4);
        int totalBytes = checked(rowBytes * height);
        if (totalBytes == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Array.Empty<byte>();
        }

        if (scan0 == IntPtr.Zero)
            throw new ArgumentException("Scan0 pointer must not be zero.", nameof(scan0));

        long absStrideLong = Math.Abs((long)stride);
        if (absStrideLong < rowBytes || absStrideLong > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(stride), stride, $"Absolute stride must be at least {rowBytes} bytes.");

        cancellationToken.ThrowIfCancellationRequested();

        byte[] output = new byte[totalBytes];
        if (stride == rowBytes)
        {
            Marshal.Copy(scan0, output, 0, totalBytes);
            return output;
        }

        for (int j = 0; j < height; j++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Marshal.Copy(IntPtr.Add(scan0, checked(j * stride)), output, j * rowBytes, rowBytes);
        }

        return output;
    }

    private static byte[] ExtractBgra32Pixels(Bitmap bitmap, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        cancellationToken.ThrowIfCancellationRequested();

        int width = bitmap.Width;
        int height = bitmap.Height;
        BitmapData bitmapData = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            return CopyBgra32Scanlines(bitmapData.Scan0, width, height, bitmapData.Stride, cancellationToken);
        }
        finally
        {
            bitmap.UnlockBits(bitmapData);
        }
    }
}
