using HipHopFile;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.Archives;

public static class SoundService
{
    public static byte[] CreateSoundFile(GameVersion game, Platform platform, string fileName, bool ps2Looping = false, bool compress = true, bool forcemono = false, int samplerate = 0) => platform switch
    {
        Platform.Xbox => SoundUtility_XboxADPCM.ConvertSoundToXboxADPCM(fileName, compress, forcemono, samplerate),
        Platform.PlayStation2 => SoundUtility_PS2VAG.ConvertSoundToPS2VAG(fileName, ps2Looping, samplerate),
        Platform.GameCube when game >= GameVersion.Incredibles => SoundUtility_FMOD.ConvertSoundToFSB3(fileName, samplerate, forcemono, compress),
        Platform.GameCube => SoundUtility_DSP.ConvertSoundToDSP(fileName, samplerate),
        _ => null
    };

    public static Task<byte[]> CreateSoundFileAsync(
        GameVersion game,
        Platform platform,
        string fileName,
        bool ps2Looping = false,
        bool compress = true,
        bool forcemono = false,
        int samplerate = 0,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) => platform switch
        {
            Platform.Xbox => SoundUtility_XboxADPCM.ConvertSoundToXboxADPCMAsync(fileName, compress, forcemono, samplerate, progress, cancellationToken),
            Platform.PlayStation2 => SoundUtility_PS2VAG.ConvertSoundToPS2VAGAsync(fileName, ps2Looping, samplerate, progress, cancellationToken),
            Platform.GameCube when game >= GameVersion.Incredibles => SoundUtility_FMOD.ConvertSoundToFSB3Async(fileName, samplerate, forcemono, compress, progress, cancellationToken),
            Platform.GameCube => SoundUtility_DSP.ConvertSoundToDSPAsync(fileName, samplerate, progress, cancellationToken),
            _ => Task.FromResult<byte[]>(null)
        };

    public static IEnumerable<AssetSound> CreateSounds(GameVersion game, Platform platform, AssetType assetType, bool raw, string[] fileNames, Action<string> step = null)
    {
        var assets = new List<AssetSound>();

        foreach (var fileName in fileNames)
        {
            var assetName = Path.GetFileNameWithoutExtension(fileName);

            byte[] data = raw ? File.ReadAllBytes(fileName) : CreateSoundFile(game, platform, fileName);
            if (data == null)
                continue;

            var sound = new AssetSound(assetName, assetType, game, platform, data);
            assets.Add(sound);
            step?.Invoke(fileName);
        }

        return assets;
    }

    public static async Task<List<AssetSound>> CreateSoundsAsync(
        GameVersion game,
        Platform platform,
        AssetType assetType,
        bool raw,
        string[] fileNames,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        var assets = new List<AssetSound>();

        for (int i = 0; i < fileNames.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fileName = fileNames[i];
            var assetName = Path.GetFileNameWithoutExtension(fileName);
            progress?.Report(OperationProgress.Create(i, fileNames.Length, Path.GetFileName(fileName)));

            byte[] data = raw
                ? await File.ReadAllBytesAsync(fileName, cancellationToken).ConfigureAwait(false)
                : await CreateSoundFileAsync(game, platform, fileName, progress: progress, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (data == null)
                continue;

            var sound = new AssetSound(assetName, assetType, game, platform, data);
            assets.Add(sound);
            progress?.Report(OperationProgress.Create(i + 1, fileNames.Length, Path.GetFileName(fileName)));
        }

        return assets;
    }

    public static bool ConfirmRequiredEncodeToolsOnUiThread(GameVersion game, Platform platform, bool compress = true)
    {
        if (!SoundUtility_ffmpeg.IsInstalled())
        {
            var result = MessageBox.Show(
                "FFmpeg was not found. Do you wish to download it?",
                "FFmpeg not found",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
                return false;
        }

        if (platform == Platform.Xbox && compress && !SoundUtility_XboxADPCM.IsInstalled())
        {
            var result = MessageBox.Show(
                "XboxADPCM not found. Do you wish to download it?",
                "XboxADPCM not found",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
                return false;
        }
        else if (platform == Platform.PlayStation2 && !SoundUtility_PS2VAG.IsInstalled())
        {
            var result = MessageBox.Show(
                "PS2 VAG Tool not found. Do you wish to download it?",
                "PS2 VAG Tool not found",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
                return false;
        }
        else if (platform == Platform.GameCube && game < GameVersion.Incredibles && !SoundUtility_DSP.IsInstalled())
        {
            var result = MessageBox.Show(
                "VGAudio not found. Do you wish to download it?",
                "VGAudio not found",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
                return false;
        }

        return true;
    }

    public static bool ConfirmVgmstreamToolsOnUiThread(bool includeFfmpeg = false)
    {
        if (!SoundUtility_vgmstream.IsInstalled())
        {
            var result = MessageBox.Show(
                "vgmstream not found under /Resources/vgmstream. Do you wish to download it?",
                "vgmstream not found",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
                return false;
        }

        if (includeFfmpeg && !SoundUtility_ffmpeg.IsInstalled())
        {
            var result = MessageBox.Show(
                "FFmpeg was not found. Do you wish to download it?",
                "FFmpeg not found",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
                return false;
        }

        return true;
    }
}
