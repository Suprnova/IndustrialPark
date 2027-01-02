using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Archives;

public static class TextureIOHelper
{
    public static readonly object locker = new object();
    internal static SemaphoreSlim ConverterLock => ExternalTxdConverter.Default.ConverterLock;

    internal static Action<bool, bool, string, int> ExternalConversionSyncOverride
    {
        get => ExternalTxdConverter.Default.SyncOverride;
        set => ExternalTxdConverter.Default.SyncOverride = value;
    }

    internal static Func<bool, bool, string, int, CancellationToken, Task> ExternalConversionAsyncOverride
    {
        get => ExternalTxdConverter.Default.AsyncOverride;
        set => ExternalTxdConverter.Default.AsyncOverride = value;
    }

    public static string txdGenFolder => ExternalTxdConverter.Default.TxdGenFolder;
    public static string tempGcTxdsDir => ExternalTxdConverter.Default.TempGcTxdsDir;
    public static string tempPcTxdsDir => ExternalTxdConverter.Default.TempPcTxdsDir;
    public static string pathToGcTXD => ExternalTxdConverter.Default.PathToGcTxd;
    public static string pathToPcTXD => ExternalTxdConverter.Default.PathToPcTxd;

    public static void PerformTXDConversionExternal(bool compress = false, bool generateMipmaps = false, string custom_output = null) =>
        ExternalTxdConverter.Default.Convert(compress, generateMipmaps, custom_output);

    internal static void PerformTXDDecodingExternal() =>
        ExternalTxdConverter.Default.Decode();

    internal static void PerformTXDDecodingExternalUnlocked() =>
        ExternalTxdConverter.Default.DecodeUnlocked();

    public static void initConverter() => ExternalTxdConverter.Default.Initialize();

    public static void closeConverter() => ExternalTxdConverter.Default.Close();

    public static void CheckTXDConversionExternal() => ExternalTxdConverter.Default.CheckProcessState();

    public static RWVersion currentTextureVersion(GameVersion game, Platform platform) =>
        RenderWareTextureVersionHelper.GetTextureVersion(game, platform);

    public static void ExportSingleTextureToRWTEX(TextureNative_0015 texture, string fileName) =>
        RenderWareTextureVersionHelper.ExportSingleTextureToRwtex(texture, fileName);

    public static AssetRecord CreateRWTXFromBitmap(GameVersion game, Platform platform, string fileName, bool appendRW3, bool flip, bool mipmaps, bool compress, bool transFix) =>
        BitmapToRwtxImporter.Default.CreateFromBitmap(game, platform, fileName, appendRW3, flip, mipmaps, compress, transFix);

    public static List<AssetRecord> CreateRWTXsFromBitmaps(
        GameVersion game,
        Platform platform,
        List<string> fileNames,
        bool appendRW3,
        bool flip,
        bool mipmaps,
        bool compress,
        bool transFix) =>
        BitmapToRwtxImporter.Default.CreateFromBitmaps(game, platform, fileNames, appendRW3, flip, mipmaps, compress, transFix);

    public static Task PerformTXDConversionExternalAsync(
        bool compress = false,
        bool generateMipmaps = false,
        string custom_output = null,
        int waitMilliseconds = 300000,
        CancellationToken cancellationToken = default) =>
        ExternalTxdConverter.Default.ConvertAsync(compress, generateMipmaps, custom_output, waitMilliseconds, cancellationToken);

    internal static Task PerformTXDDecodingExternalAsyncUnlocked(CancellationToken cancellationToken = default) =>
        ExternalTxdConverter.Default.DecodeAsyncUnlocked(cancellationToken);

    public static Task<List<AssetRecord>> CreateRWTXsFromBitmapsAsync(
        GameVersion game,
        Platform platform,
        List<string> fileNames,
        bool appendRW3,
        bool flip,
        bool mipmaps,
        bool compress,
        bool transFix,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        BitmapToRwtxImporter.Default.CreateFromBitmapsAsync(
            game,
            platform,
            fileNames,
            appendRW3,
            flip,
            mipmaps,
            compress,
            transFix,
            progress,
            cancellationToken);

    internal static byte[] PackBgra32Scanlines(ReadOnlySpan<byte> source, int width, int height, int stride) =>
        BitmapToRwtxImporter.PackBgra32Scanlines(source, width, height, stride);

    internal static byte[] CopyBgra32Scanlines(IntPtr scan0, int width, int height, int stride, CancellationToken cancellationToken = default) =>
        BitmapToRwtxImporter.CopyBgra32Scanlines(scan0, width, height, stride, cancellationToken);

    public static void FixTextureForScooby(ref byte[] data) =>
        RenderWareTextureVersionHelper.FixTextureForScooby(ref data);
}
