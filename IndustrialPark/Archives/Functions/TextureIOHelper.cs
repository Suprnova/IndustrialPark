using IndustrialPark.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Archives;

public static class TextureIOHelper
{
    public static readonly object locker = new object();
    internal static readonly SemaphoreSlim ConverterLock = new(1, 1);

    internal static Action<bool, bool, string, int> ExternalConversionSyncOverride;
    internal static Func<bool, bool, string, int, CancellationToken, Task> ExternalConversionAsyncOverride;

    public static string txdGenFolder => Path.Combine(ArchiveHostDefaults.Current.Resources.ResourcesFolder, "txdgen_1.0");
    public static string tempGcTxdsDir => Path.Combine(txdGenFolder, "Temp", "txds_gc");
    public static string tempPcTxdsDir => Path.Combine(txdGenFolder, "Temp", "txds_pc");
    public static string pathToGcTXD => Path.Combine(tempGcTxdsDir, "temp.txd");
    public static string pathToPcTXD => Path.Combine(tempPcTxdsDir, "temp.txd");

    public static void PerformTXDConversionExternal(bool compress = false, bool generateMipmaps = false, string custom_output = null)
    {
        ConverterLock.Wait();
        try
        {
            PerformTXDConversionExternalCoreUnlocked(compress, generateMipmaps, custom_output, 300000);
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    internal static void PerformTXDDecodingExternal()
    {
        ConverterLock.Wait();
        try
        {
            PerformTXDDecodingExternalUnlocked();
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    internal static void PerformTXDDecodingExternalUnlocked() =>
        PerformTXDConversionExternalCoreUnlocked(false, false, null, 60000);

    private static void PerformTXDConversionExternalCoreUnlocked(bool compress, bool generateMipmaps, string custom_output,
        int waitMilliseconds)
    {
        var syncOverride = ExternalConversionSyncOverride;
        if (syncOverride != null)
        {
            syncOverride(compress, generateMipmaps, custom_output, waitMilliseconds);
            return;
        }

        if (!converterInitialized || converterStarted)
            initConverter();

        string ini =
            "[Main]\r\n" +
            (custom_output ??
            $"gameRoot={tempGcTxdsDir}\r\n" +
            $"outputRoot={tempPcTxdsDir}\r\n" +
            "targetVersion=VC\r\n" +
            "targetPlatform=PC\r\n"
            ) +
            "clearMipmaps=false\r\n" +
            $"generateMipmaps={generateMipmaps.ToString().ToLower()}\r\n" +
            "mipGenMode=default\r\n" +
            "mipGenMaxLevel=10\r\n" +
            "improveFiltering=true\r\n" +
            $"compressTextures={compress.ToString().ToLower()}\r\n" +
            "compressionQuality=1.0\r\n" +
            "palRuntimeType=PNGQUANT\r\n" +
            "dxtRuntimeType=SQUISH\r\n" +
            "warningLevel=0\r\n" +
            "ignoreSecureWarnings=true\r\n" +
            "reconstructIMGArchives=false\r\n" +
            "fixIncompatibleRasters=true\r\n" +
            "dxtPackedDecompression=false\r\n" +
            "imgArchivesCompressed=false\r\n" +
            "ignoreSerializationRegions=true";

        File.WriteAllText(Path.Combine(txdGenFolder, "txdgen.ini"), ini);

        var errors = new StringBuilder();
        DataReceivedEventHandler onError = (_, e) =>
        {
            if (e.Data != null && errors.Length < 8192)
                errors.AppendLine(e.Data.Substring(0, System.Math.Min(e.Data.Length, 8192 - errors.Length)));
        };
        txdgenProcess.ErrorDataReceived += onError;
        try
        {
            txdgenProcess.Start();
            converterStarted = true;
            txdgenProcess.BeginOutputReadLine();
            txdgenProcess.BeginErrorReadLine();
            if (!txdgenProcess.WaitForExit(waitMilliseconds))
            {
                if (!txdgenProcess.HasExited)
                {
                    try { txdgenProcess.Kill(); }
                    catch (System.InvalidOperationException) when (txdgenProcess.HasExited) { }
                }
                txdgenProcess.WaitForExit();
                throw new System.TimeoutException("Texture conversion timed out.");
            }
            txdgenProcess.WaitForExit();
            if (txdgenProcess.ExitCode != 0)
                throw new IOException($"Texture conversion failed with exit code {txdgenProcess.ExitCode}: {errors}");
        }
        catch
        {
            if (converterStarted && !txdgenProcess.HasExited)
            {
                try { txdgenProcess.Kill(); }
                catch (System.InvalidOperationException) when (txdgenProcess.HasExited) { }
                txdgenProcess.WaitForExit();
            }
            throw;
        }
        finally
        {
            txdgenProcess.ErrorDataReceived -= onError;
        }
    }

    private static Process txdgenProcess;
    private static bool converterInitialized = false;
    private static bool converterStarted = false;

    public static void initConverter()
    {
        txdgenProcess?.Dispose();
        txdgenProcess = new Process();
        txdgenProcess.StartInfo.FileName = Path.Combine(txdGenFolder, "txdgen.exe");
        txdgenProcess.StartInfo.WorkingDirectory = txdGenFolder;
        txdgenProcess.StartInfo.CreateNoWindow = true;
        txdgenProcess.StartInfo.RedirectStandardOutput = true;
        txdgenProcess.StartInfo.RedirectStandardError = true;
        txdgenProcess.StartInfo.UseShellExecute = false;
        txdgenProcess.EnableRaisingEvents = true;
        converterInitialized = true;
        converterStarted = false;
    }

    public static void closeConverter()
    {
        if (converterInitialized && converterStarted && txdgenProcess != null && !txdgenProcess.HasExited)
            txdgenProcess.Kill();
    }

    public static void CheckTXDConversionExternal()
    {
        if (!txdgenProcess.HasExited)
        {
            txdgenProcess.Kill();
            txdgenProcess.WaitForExit();
            throw new System.TimeoutException("Texture conversion timed out.");
        }
        if (txdgenProcess.ExitCode != 0)
            throw new System.IO.IOException($"Texture conversion failed with exit code {txdgenProcess.ExitCode}.");
    }

    public static RWVersion currentTextureVersion(GameVersion game, Platform platform)
    {
        switch (game)
        {
            case GameVersion.N100F when platform == Platform.PlayStation2:
                return (3, 1, 0, 0);
            case GameVersion.N100F when platform == Platform.GameCube:
                return (3, 3, 0, 2);
            case GameVersion.BFBB when platform == Platform.GameCube:
                return (3, 4, 0, 3);
            case GameVersion.N100F when platform == Platform.Xbox:
                return (3, 4, 0, 5);
            case GameVersion.BFBB:
            case GameVersion.Incredibles when platform == Platform.PlayStation2:
            case GameVersion.TSSM when platform == Platform.PlayStation2:
                return (3, 5, 0, 0);
            default:
                return (3, 7, 0, 2, 0xA);
        }
    }

    public static void ExportSingleTextureToRWTEX(TextureNative_0015 texture, string fileName) =>
        File.WriteAllBytes(fileName, texture.GetBytes(texture.renderWareVersion));

    public static AssetRecord CreateRWTXFromBitmap(GameVersion game, Platform platform, string fileName, bool appendRW3, bool flip, bool mipmaps, bool compress, bool transFix)
    {
        return CreateRWTXsFromBitmaps(game, platform, new List<string>() { fileName }, appendRW3, flip, mipmaps, compress, transFix)[0];
    }

    public static List<AssetRecord> CreateRWTXsFromBitmaps
        (GameVersion game, Platform platform, List<string> fileNames, bool appendRW3, bool flip, bool mipmaps, bool compress, bool transFix)
    {
        if (fileNames.Count == 0)
            return new List<AssetRecord>();
        ConverterLock.Wait();
        try
        {
            if (transFix)
                compress = false;

            List<TextureNative_0015> textureNativeList = new List<TextureNative_0015>();

            foreach (string fileName in fileNames)
            {
                string textureName = Path.GetFileNameWithoutExtension(fileName);
                using Bitmap bitmap = new Bitmap(fileName);

                if (flip)
                    bitmap.RotateFlip(RotateFlipType.RotateNoneFlipY);

                byte[] pixelBytes = ExtractBgra32Pixels(bitmap);

                textureNativeList.Add(
                    new TextureNative_0015()
                    {
                        textureNativeStruct = new TextureNativeStruct_0001()
                        {
                            textureName = textureName + (appendRW3 && game != GameVersion.N100F ? ".RW3" : ""),
                            alphaName = "",
                            height = (short)bitmap.Height,
                            width = (short)bitmap.Width,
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
                    }
                );
            }

            if (!Directory.Exists(tempPcTxdsDir))
                Directory.CreateDirectory(tempPcTxdsDir);
            if (!Directory.Exists(tempGcTxdsDir))
                Directory.CreateDirectory(tempGcTxdsDir);

            var platformText = (platform == Platform.GameCube ? "Gamecube" :
                platform == Platform.Xbox ? "XBOX" :
                platform == Platform.PlayStation2 ? "PS2" : "PC");

            try
            {
                if (File.Exists(pathToGcTXD))
                    File.Delete(pathToGcTXD);
                File.WriteAllBytes(pathToPcTXD, ReadFileMethods.ExportRenderWareFile(
                    new TextureDictionary_0016(textureNativeList), currentTextureVersion(game, platform)));
                PerformTXDConversionExternalCoreUnlocked(compress, mipmaps,
                    $"gameRoot={tempPcTxdsDir}\r\n" +
                    $"outputRoot={tempGcTxdsDir}\r\n" +
                    "targetVersion=VC\r\n" +
                    $"targetPlatform={platformText}\r\n",
                    300000);

                if (!File.Exists(pathToGcTXD))
                    throw new InvalidDataException("External texture conversion did not produce an output dictionary.");

                List<AssetRecord> records = new List<AssetRecord>();

                foreach (TextureNative_0015 texture in ((TextureDictionary_0016)ReadFileMethods.ReadRenderWareFile(pathToGcTXD)[0]).textureNativeList)
                {
                    string sanitizedTexture = game == GameVersion.N100F && appendRW3 ? texture.textureNativeStruct.textureName + ".RW3" : texture.textureNativeStruct.textureName;
                    byte[] data = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(texture), currentTextureVersion(game, platform));
                    // fix for apparent transparency issue
                    if (transFix && platform == Platform.GameCube)
                        data[0x9B] = 0x01;

                    records.Add(new AssetRecord(sanitizedTexture, AssetType.Texture, AssetService.AssetFlagsFromAssetType(AssetType.Texture, game, platform), data, game, platform));
                }

                return records;
            }
            finally
            {
                if (File.Exists(pathToGcTXD))
                    File.Delete(pathToGcTXD);
                if (File.Exists(pathToPcTXD))
                    File.Delete(pathToPcTXD);
            }
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    public static async Task PerformTXDConversionExternalAsync(
        bool compress = false,
        bool generateMipmaps = false,
        string custom_output = null,
        int waitMilliseconds = 300000,
        CancellationToken cancellationToken = default)
    {
        await ConverterLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await PerformTXDConversionExternalAsyncUnlocked(
                compress,
                generateMipmaps,
                custom_output,
                waitMilliseconds,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    internal static Task PerformTXDDecodingExternalAsyncUnlocked(CancellationToken cancellationToken = default) =>
        PerformTXDConversionExternalAsyncUnlocked(false, false, null, 60000, cancellationToken);

    private static async Task PerformTXDConversionExternalAsyncUnlocked(
        bool compress = false,
        bool generateMipmaps = false,
        string custom_output = null,
        int waitMilliseconds = 300000,
        CancellationToken cancellationToken = default)
    {
        var asyncOverride = ExternalConversionAsyncOverride;
        if (asyncOverride != null)
        {
            await asyncOverride(compress, generateMipmaps, custom_output, waitMilliseconds, cancellationToken).ConfigureAwait(false);
            return;
        }

        string ini =
            "[Main]\r\n" +
            (custom_output ??
            $"gameRoot={tempGcTxdsDir}\r\n" +
            $"outputRoot={tempPcTxdsDir}\r\n" +
            "targetVersion=VC\r\n" +
            "targetPlatform=PC\r\n"
            ) +
            "clearMipmaps=false\r\n" +
            $"generateMipmaps={generateMipmaps.ToString().ToLower()}\r\n" +
            "mipGenMode=default\r\n" +
            "mipGenMaxLevel=10\r\n" +
            "improveFiltering=true\r\n" +
            $"compressTextures={compress.ToString().ToLower()}\r\n" +
            "compressionQuality=1.0\r\n" +
            "palRuntimeType=PNGQUANT\r\n" +
            "dxtRuntimeType=SQUISH\r\n" +
            "warningLevel=0\r\n" +
            "ignoreSecureWarnings=true\r\n" +
            "reconstructIMGArchives=false\r\n" +
            "fixIncompatibleRasters=true\r\n" +
            "dxtPackedDecompression=false\r\n" +
            "imgArchivesCompressed=false\r\n" +
            "ignoreSerializationRegions=true";

        await File.WriteAllTextAsync(Path.Combine(txdGenFolder, "txdgen.ini"), ini, cancellationToken).ConfigureAwait(false);

        var result = await ExternalProcessRunner.Default.RunAsync(
            new ExternalProcessRequest(
                FileName: Path.Combine(txdGenFolder, "txdgen.exe"),
                WorkingDirectory: txdGenFolder,
                Timeout: TimeSpan.FromMilliseconds(waitMilliseconds)),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
            throw new IOException($"Texture conversion failed with exit code {result.ExitCode}: {result.StandardError}");
    }

    public static async Task<List<AssetRecord>> CreateRWTXsFromBitmapsAsync(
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

        await ConverterLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (transFix)
                compress = false;

            List<TextureNative_0015> textureNativeList = new List<TextureNative_0015>();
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

                textureNativeList.Add(
                    new TextureNative_0015()
                    {
                        textureNativeStruct = new TextureNativeStruct_0001()
                        {
                            textureName = textureName + (appendRW3 && game != GameVersion.N100F ? ".RW3" : ""),
                            alphaName = "",
                            height = (short)bitmap.Height,
                            width = (short)bitmap.Width,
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
                    }
                );
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (!Directory.Exists(tempPcTxdsDir))
                Directory.CreateDirectory(tempPcTxdsDir);
            if (!Directory.Exists(tempGcTxdsDir))
                Directory.CreateDirectory(tempGcTxdsDir);

            var platformText = (platform == Platform.GameCube ? "Gamecube" :
                platform == Platform.Xbox ? "XBOX" :
                platform == Platform.PlayStation2 ? "PS2" : "PC");

            try
            {
                if (File.Exists(pathToGcTXD))
                    File.Delete(pathToGcTXD);

                await File.WriteAllBytesAsync(
                    pathToPcTXD,
                    ReadFileMethods.ExportRenderWareFile(
                        new TextureDictionary_0016(textureNativeList),
                        currentTextureVersion(game, platform)),
                    cancellationToken).ConfigureAwait(false);

                progress?.Report(OperationProgress.Create(fileNames.Count, totalSteps, "Compressing textures..."));

                await PerformTXDConversionExternalAsyncUnlocked(
                    compress,
                    mipmaps,
                    $"gameRoot={tempPcTxdsDir}\r\n" +
                    $"outputRoot={tempGcTxdsDir}\r\n" +
                    "targetVersion=VC\r\n" +
                    $"targetPlatform={platformText}\r\n",
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                if (!File.Exists(pathToGcTXD))
                    throw new InvalidDataException("External texture conversion did not produce an output dictionary.");

                List<AssetRecord> records = new List<AssetRecord>();

                foreach (TextureNative_0015 texture in ((TextureDictionary_0016)ReadFileMethods.ReadRenderWareFile(pathToGcTXD)[0]).textureNativeList)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string sanitizedTexture = game == GameVersion.N100F && appendRW3
                        ? texture.textureNativeStruct.textureName + ".RW3"
                        : texture.textureNativeStruct.textureName;
                    byte[] data = ReadFileMethods.ExportRenderWareFile(
                        new TextureDictionary_0016(texture),
                        currentTextureVersion(game, platform));
                    if (transFix && platform == Platform.GameCube)
                        data[0x9B] = 0x01;

                    records.Add(new AssetRecord(sanitizedTexture, AssetType.Texture, AssetService.AssetFlagsFromAssetType(AssetType.Texture, game, platform), data, game, platform));
                }

                progress?.Report(OperationProgress.Create(totalSteps, totalSteps, "Done"));
                return records;
            }
            finally
            {
                if (File.Exists(pathToGcTXD))
                    File.Delete(pathToGcTXD);
                if (File.Exists(pathToPcTXD))
                    File.Delete(pathToPcTXD);
            }
        }
        finally
        {
            ConverterLock.Release();
        }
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

    public static void FixTextureForScooby(ref byte[] data)
    {
        for (int j = 0x6D; j < 0x8C; j++)
            data[j] = 0xCD;
    }
}