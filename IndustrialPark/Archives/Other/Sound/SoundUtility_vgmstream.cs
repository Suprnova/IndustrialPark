using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Media;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.SoundUtility;

internal interface IVgmstreamSoundPlayer : IDisposable
{
    void Play();
    void Stop();
}

public static class SoundUtility_vgmstream
{
    private const string VgmstreamDownloadUrl = "https://github.com/vgmstream/vgmstream/releases/download/r1866/vgmstream-win.zip";

    private static readonly SemaphoreSlim initializationLock = new(1, 1);
    private static readonly object playerLock = new();

    private readonly record struct SoundCacheKey(uint AssetId, string ContentHash);

    private sealed class SystemSoundPlayerWrapper : IVgmstreamSoundPlayer
    {
        private readonly MemoryStream stream;
        private readonly SoundPlayer soundPlayer;

        public SystemSoundPlayerWrapper(byte[] wavBytes)
        {
            stream = new MemoryStream(wavBytes, writable: false);
            try
            {
                soundPlayer = new SoundPlayer(stream);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public void Play() => soundPlayer.Play();

        public void Stop() => soundPlayer.Stop();

        public void Dispose()
        {
            try
            {
                soundPlayer.Stop();
            }
            catch
            {
            }

            soundPlayer.Dispose();
            stream.Dispose();
        }
    }

    private static string GetResourcesFolder(IResourcePathProvider resourcePathProvider = null) =>
        (resourcePathProvider ?? ArchiveHostDefaults.Current.Resources).ResourcesFolder;
    private static string GetVgmsFolder(IResourcePathProvider resourcePathProvider = null) =>
        Path.Combine(GetResourcesFolder(resourcePathProvider), "vgmstream");
    private static string GetVgmsPath(IResourcePathProvider resourcePathProvider = null) =>
        Path.Combine(GetVgmsFolder(resourcePathProvider), "vgmstream-cli.exe");

    private static IVgmstreamSoundPlayer player;
    private static SoundCacheKey? playerSoundCacheKey;
    private static long playbackGeneration;
    private static bool disposed;

    public static bool IsInstalled(IResourcePathProvider resourcePathProvider = null) => File.Exists(GetVgmsPath(resourcePathProvider));

    public static void DownloadVgmstream()
    {
        DownloadVgmstreamAsync().GetAwaiter().GetResult();
    }

    public static Task DownloadVgmstreamAsync(
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        DownloadVgmstreamAsync(
            progress,
            resourcePathProvider: null,
            processRunner: null,
            cancellationToken: cancellationToken);

    internal static async Task DownloadVgmstreamAsync(
        IProgress<OperationProgress> progress,
        IResourcePathProvider resourcePathProvider,
        IExternalProcessRunner processRunner = null,
        CancellationToken cancellationToken = default)
    {
        await initializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await DownloadVgmstreamCoreAsync(progress, resourcePathProvider, processRunner, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            initializationLock.Release();
        }
    }

    private static async Task DownloadVgmstreamCoreAsync(
        IProgress<OperationProgress> progress,
        IResourcePathProvider resourcePathProvider,
        IExternalProcessRunner processRunner,
        CancellationToken cancellationToken)
    {
        var runner = processRunner ?? ExternalProcessRunner.Default;
        string targetResourcesFolder = GetResourcesFolder(resourcePathProvider);
        string targetVgmsFolder = GetVgmsFolder(resourcePathProvider);
        string patchPath = Path.Combine(targetResourcesFolder, "vgmstream_ip_fix.zip");

        string tempFolder = Path.Combine(targetResourcesFolder, $"vgmstream-temp-{Guid.NewGuid():N}");
        string stagingFolder = Path.Combine(targetResourcesFolder, $"vgmstream-staging-{Guid.NewGuid():N}");
        string backupFolder = Path.Combine(targetResourcesFolder, $"vgmstream-backup-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(targetResourcesFolder);

            if (!File.Exists(patchPath))
                throw new FileNotFoundException("vgmstream patch archive not found.", patchPath);

            Directory.CreateDirectory(tempFolder);
            Directory.CreateDirectory(stagingFolder);

            string destZipPath = Path.Combine(tempFolder, "vgmstream-win.zip");

            await runner.DownloadFileAsync(
                VgmstreamDownloadUrl,
                destZipPath,
                progress,
                cancellationToken).ConfigureAwait(false);

            progress?.Report(OperationProgress.Indeterminate("Extracting vgmstream..."));
            await Task.Run(() => ZipFile.ExtractToDirectory(destZipPath, stagingFolder, overwriteFiles: true), cancellationToken)
                .ConfigureAwait(false);

            if (!File.Exists(patchPath))
                throw new FileNotFoundException("vgmstream patch archive not found.", patchPath);

            await Task.Run(() => ZipFile.ExtractToDirectory(patchPath, stagingFolder, overwriteFiles: true), cancellationToken)
                .ConfigureAwait(false);

            string stagedVgmsPath = Path.Combine(stagingFolder, "vgmstream-cli.exe");
            if (!File.Exists(stagedVgmsPath))
                throw new FileNotFoundException("vgmstream-cli.exe was not found after extraction.", stagedVgmsPath);

            if (Directory.Exists(targetVgmsFolder))
                Directory.Move(targetVgmsFolder, backupFolder);

            try
            {
                Directory.Move(stagingFolder, targetVgmsFolder);
            }
            catch
            {
                if (Directory.Exists(backupFolder) && !Directory.Exists(targetVgmsFolder))
                    Directory.Move(backupFolder, targetVgmsFolder);

                throw;
            }

            if (Directory.Exists(backupFolder))
                SoundUtility_ffmpeg.TryDeleteDirectory(backupFolder);
        }
        finally
        {
            SoundUtility_ffmpeg.TryDeleteDirectory(stagingFolder);
            SoundUtility_ffmpeg.TryDeleteDirectory(tempFolder);
        }
    }

    public static Task<bool> EnsureInstalledAsync(
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        EnsureInstalledAsync(
            progress,
            resourcePathProvider: null,
            processRunner: null,
            cancellationToken: cancellationToken);

    internal static async Task<bool> EnsureInstalledAsync(
        IProgress<OperationProgress> progress,
        IResourcePathProvider resourcePathProvider,
        IExternalProcessRunner processRunner = null,
        CancellationToken cancellationToken = default)
    {
        if (IsInstalled(resourcePathProvider))
            return true;

        await initializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsInstalled(resourcePathProvider))
                return true;

            await DownloadVgmstreamCoreAsync(progress, resourcePathProvider, processRunner, cancellationToken)
                .ConfigureAwait(false);
            return IsInstalled(resourcePathProvider);
        }
        finally
        {
            initializationLock.Release();
        }
    }

    internal static bool InitVgmstream(
        IArchivePromptService promptService = null,
        IResourcePathProvider resourcePathProvider = null,
        IExternalProcessRunner processRunner = null)
    {
        if (IsInstalled(resourcePathProvider))
            return true;

        var prompts = promptService ?? ArchiveHostDefaults.Current.Prompts;
        var shouldDownload = prompts.Confirm(
            "vgmstream not found under /Resources/vgmstream. Do you wish to download it?",
            "vgmstream not found",
            ArchivePromptIcon.Error);

        if (!shouldDownload)
            return false;

        DownloadVgmstreamAsync(
            progress: null,
            resourcePathProvider: resourcePathProvider,
            processRunner: processRunner)
            .GetAwaiter()
            .GetResult();
        return IsInstalled(resourcePathProvider);
    }

    public static void ConvertVgmstream(
        string inPath,
        string outPath,
        double loopCount = -1,
        double fadeTime = -1,
        double fadeDelay = -1,
        bool ignoreLooping = false) =>
        ConvertVgmstreamAsync(inPath, outPath, loopCount, fadeTime, fadeDelay, ignoreLooping)
            .GetAwaiter()
            .GetResult();

    public static Task ConvertVgmstreamAsync(
        string inPath,
        string outPath,
        double loopCount = -1,
        double fadeTime = -1,
        double fadeDelay = -1,
        bool ignoreLooping = false,
        CancellationToken cancellationToken = default) =>
        ConvertVgmstreamAsync(
            inPath,
            outPath,
            processRunner: null,
            resourcePathProvider: null,
            loopCount: loopCount,
            fadeTime: fadeTime,
            fadeDelay: fadeDelay,
            ignoreLooping: ignoreLooping,
            cancellationToken: cancellationToken);

    internal static async Task ConvertVgmstreamAsync(
        string inPath,
        string outPath,
        IExternalProcessRunner processRunner,
        IResourcePathProvider resourcePathProvider = null,
        double loopCount = -1,
        double fadeTime = -1,
        double fadeDelay = -1,
        bool ignoreLooping = false,
        CancellationToken cancellationToken = default)
    {
        var args = new List<string>();

        if (loopCount >= 0)
        {
            args.Add("-l");
            args.Add(loopCount.ToString(CultureInfo.InvariantCulture));
        }

        if (fadeTime >= 0)
        {
            args.Add("-f");
            args.Add(fadeTime.ToString(CultureInfo.InvariantCulture));
        }

        if (fadeDelay >= 0)
        {
            args.Add("-d");
            args.Add(fadeDelay.ToString(CultureInfo.InvariantCulture));
        }

        if (ignoreLooping)
            args.Add("-i");

        args.Add("-o");
        args.Add(outPath);
        args.Add(inPath);

        var runner = processRunner ?? ExternalProcessRunner.Default;
        var result = await runner.RunAsync(
            new ExternalProcessRequest(
                FileName: GetVgmsPath(resourcePathProvider),
                Arguments: args,
                WorkingDirectory: GetVgmsFolder(resourcePathProvider)),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
        {
            string stderr = result.StandardError?.Trim();
            string message = string.IsNullOrEmpty(stderr)
                ? $"vgmstream exited with code {result.ExitCode}."
                : $"vgmstream exited with code {result.ExitCode}: {stderr}";
            throw new InvalidOperationException(message);
        }
    }

    public static void ExportToFile(AssetSound asset, Archive archive, string fileName, IArchivePromptService promptService = null)
    {
        var prompts = promptService ?? archive?.Host.Prompts ?? ArchiveHostDefaults.Current.Prompts;
        var resources = archive?.Host.Resources;

        try
        {
            if (!InitVgmstream(prompts, resources))
                return;

            ExportToFileAsync(
                archive.GetSoundData(asset.assetID, asset.Data),
                fileName,
                processRunner: null,
                resourcePathProvider: resources)
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex)
        {
            prompts.ShowMessage(
                $"Unable to export [{asset.assetID:X8}] {asset.assetName}: " + ex);
        }
    }

    public static Task ExportToFileAsync(
        byte[] soundData,
        string fileName,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        ExportToFileAsync(
            soundData,
            fileName,
            processRunner: null,
            resourcePathProvider: null,
            progress: progress,
            cancellationToken: cancellationToken);

    internal static async Task ExportToFileAsync(
        byte[] soundData,
        string fileName,
        IExternalProcessRunner processRunner,
        IResourcePathProvider resourcePathProvider = null,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsInstalled(resourcePathProvider) &&
            !await EnsureInstalledAsync(progress, resourcePathProvider, processRunner, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"vgmstream_export_{Guid.NewGuid():N}");
        string tempInPath = Path.Combine(tempDir, "sound_in");
        string tempOutPath = Path.Combine(tempDir, "sound_out.wav");

        try
        {
            Directory.CreateDirectory(tempDir);
            await File.WriteAllBytesAsync(tempInPath, soundData, cancellationToken).ConfigureAwait(false);

            await ConvertVgmstreamAsync(
                tempInPath,
                tempOutPath,
                processRunner: processRunner,
                resourcePathProvider: resourcePathProvider,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!File.Exists(tempOutPath))
                throw new InvalidOperationException("vgmstream did not produce the expected output file.");

            cancellationToken.ThrowIfCancellationRequested();

            string outputDirectory = Path.GetDirectoryName(fileName);
            if (!string.IsNullOrEmpty(outputDirectory))
                Directory.CreateDirectory(outputDirectory);

            File.Move(tempOutPath, fileName, overwrite: true);
        }
        finally
        {
            SoundUtility_ffmpeg.TryDeleteDirectory(tempDir);
        }
    }

    public static void PlaySound(AssetSound asset, Archive archive, IArchivePromptService promptService = null)
    {
        var prompts = promptService ?? archive?.Host.Prompts ?? ArchiveHostDefaults.Current.Prompts;
        var resources = archive?.Host.Resources;

        try
        {
            if (!InitVgmstream(prompts, resources))
                return;

            PlaySoundAsync(
                asset.assetID,
                archive.GetSoundData(asset.assetID, asset.Data),
                processRunner: null,
                resourcePathProvider: resources)
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex)
        {
            prompts.ShowMessage("Unable to play sound: " + ex);
        }
    }

    public static Task PlaySoundAsync(
        uint assetId,
        byte[] soundData,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        PlaySoundAsync(
            assetId,
            soundData,
            processRunner: null,
            resourcePathProvider: null,
            playerFactory: null,
            progress: progress,
            cancellationToken: cancellationToken);

    internal static async Task PlaySoundAsync(
        uint assetId,
        byte[] soundData,
        IExternalProcessRunner processRunner,
        IResourcePathProvider resourcePathProvider = null,
        Func<byte[], IVgmstreamSoundPlayer> playerFactory = null,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        lock (playerLock)
        {
            if (disposed)
                return;
        }

        if (!IsInstalled(resourcePathProvider) &&
            !await EnsureInstalledAsync(progress, resourcePathProvider, processRunner, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var cacheKey = CreateSoundCacheKey(assetId, soundData);
        long requestGeneration;

        lock (playerLock)
        {
            if (disposed)
                return;

            requestGeneration = ++playbackGeneration;
            if (player != null && playerSoundCacheKey == cacheKey)
            {
                player.Play();
                return;
            }
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"vgmstream_play_{Guid.NewGuid():N}");
        string tempInPath = Path.Combine(tempDir, "sound_in");
        string tempOutPath = Path.Combine(tempDir, "sound_out.wav");

        byte[] wavBytes;
        try
        {
            Directory.CreateDirectory(tempDir);
            await File.WriteAllBytesAsync(tempInPath, soundData, cancellationToken).ConfigureAwait(false);

            await ConvertVgmstreamAsync(
                tempInPath,
                tempOutPath,
                processRunner: processRunner,
                resourcePathProvider: resourcePathProvider,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!File.Exists(tempOutPath))
                throw new InvalidOperationException("vgmstream did not produce the expected WAV file.");

            wavBytes = await File.ReadAllBytesAsync(tempOutPath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            SoundUtility_ffmpeg.TryDeleteDirectory(tempDir);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var createPlayer = playerFactory ?? (bytes => new SystemSoundPlayerWrapper(bytes));
        var newPlayer = createPlayer(wavBytes);
        bool installed = false;

        try
        {
            lock (playerLock)
            {
                if (disposed || playbackGeneration != requestGeneration || cancellationToken.IsCancellationRequested)
                    return;

                DisposePlayer();
                player = newPlayer;
                playerSoundCacheKey = cacheKey;
                installed = true;
                player.Play();
            }
        }
        finally
        {
            if (!installed)
                newPlayer.Dispose();
        }
    }

    private static SoundCacheKey CreateSoundCacheKey(uint assetId, byte[] soundData)
    {
        byte[] hash = SHA256.HashData(soundData ?? Array.Empty<byte>());
        return new SoundCacheKey(assetId, Convert.ToHexString(hash));
    }

    public static void ClearSound()
    {
        lock (playerLock)
        {
            playbackGeneration++;
            DisposePlayer();
            playerSoundCacheKey = null;
        }
    }

    public static void StopSound()
    {
        lock (playerLock)
        {
            playbackGeneration++;
            player?.Stop();
        }
    }

    public static void Dispose()
    {
        lock (playerLock)
        {
            disposed = true;
            playbackGeneration++;
            DisposePlayer();
            playerSoundCacheKey = null;
        }
    }

    internal static void ResetPlaybackStateForTests()
    {
        lock (playerLock)
        {
            playbackGeneration++;
            DisposePlayer();
            playerSoundCacheKey = null;
            disposed = false;
        }
    }

    private static void DisposePlayer()
    {
        player?.Stop();
        player?.Dispose();
        player = null;
    }

    public static byte[] GenerateJawData(byte[] bytes, float multiplier, IArchivePromptService promptService = null, IResourcePathProvider resourcePathProvider = null)
    {
        var prompts = promptService ?? ArchiveHostDefaults.Current.Prompts;

        try
        {
            if (!InitVgmstream(prompts, resourcePathProvider))
                return null;

            if (!SoundUtility_ffmpeg.InitFfmpeg(prompts, resourcePathProvider))
                return null;

            return GenerateJawDataAsync(bytes, multiplier).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            prompts.ShowMessage("Unable to convert sound: " + ex);
            return null;
        }
    }

    public static async Task<byte[]> GenerateJawDataAsync(
        byte[] bytes,
        float multiplier,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!await EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false))
            return null;

        if (!await SoundUtility_ffmpeg.EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false))
            return null;

        string tempDir = Path.Combine(Path.GetTempPath(), $"vgmstream_jaw_{Guid.NewGuid():N}");
        string tempInPath = Path.Combine(tempDir, "sound_in");
        string tempOutPath = Path.Combine(tempDir, "sound_out.wav");
        string tempFfmpegOutPath = Path.Combine(tempDir, "jaw_out.wav");

        try
        {
            Directory.CreateDirectory(tempDir);
            await File.WriteAllBytesAsync(tempInPath, bytes, cancellationToken).ConfigureAwait(false);

            await ConvertVgmstreamAsync(tempInPath, tempOutPath, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!File.Exists(tempOutPath))
                throw new InvalidOperationException("vgmstream did not produce the expected WAV file.");

            await ConvertFfmpegJawAsync(tempOutPath, tempFfmpegOutPath, cancellationToken).ConfigureAwait(false);

            if (!File.Exists(tempFfmpegOutPath))
                throw new InvalidOperationException("FFmpeg did not produce the expected PCM file.");

            byte[] file = await File.ReadAllBytesAsync(tempFfmpegOutPath, cancellationToken).ConfigureAwait(false);

            if (file.Length < 0x4E)
                throw new InvalidDataException("The generated WAV file is too small.");

            return ConvertToJaw(file.Skip(0x4E).ToArray(), multiplier);
        }
        finally
        {
            SoundUtility_ffmpeg.TryDeleteDirectory(tempDir);
        }
    }

    private static Task ConvertFfmpegJawAsync(string inPath, string outPath, CancellationToken cancellationToken) =>
        SoundUtility_ffmpeg.ConvertFfmpegAsync(
            $"-i \"{inPath}\" -ac 1 -ar 60 -sample_fmt s16 \"{outPath}\"",
            cancellationToken);

    private static byte[] ConvertToJaw(byte[] bytes, float multiplier)
    {
        if (bytes.Length % 2 != 0)
            throw new Exception("Invalid PCM data: expected 16-bit samples.");

        var data = new int[bytes.Length / 2];
        int max = 0;

        for (int i = 0; i < data.Length; i++)
        {
            data[i] = Math.Abs((int)BitConverter.ToInt16(bytes, i * 2));

            if (data[i] > max)
                max = data[i];
        }

        var result = new byte[data.Length];

        if (max == 0)
            return result;

        for (int i = 0; i < data.Length; i++)
        {
            float value = multiplier * data[i] / max;
            result[i] = (byte)Math.Clamp(value, 0, 255);
        }

        return result;
    }
}
