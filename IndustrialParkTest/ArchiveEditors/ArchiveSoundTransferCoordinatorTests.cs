using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveSoundTransferCoordinatorTests
{
    [Fact]
    public async Task ImportSoundsAsync_ToolCheckRejectedAndErrorHandling()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();

        bool createCalled = false;
        var coordinator = new ArchiveSoundTransferCoordinator(
            guard,
            editorHost,
            new FakeSoundTransferBackend
            {
                CreateSoundsFunc = (_, _, _) =>
                {
                    createCalled = true;
                    return Task.FromResult(new List<AssetSound>());
                }
            });

        bool rejected = await coordinator.ImportSoundsAsync(
            raw: false,
            assetType: AssetType.Sound,
            selectSoundFiles: _ => (true, ["a.wav"]),
            confirmTools: (_, _) => false,
            getOverwrite: () => false);

        Assert.False(rejected);
        Assert.False(createCalled);

        var failingCoordinator = new ArchiveSoundTransferCoordinator(
            guard,
            editorHost,
            new FakeSoundTransferBackend
            {
                CreateSoundsFunc = (_, _, _) => Task.FromException<List<AssetSound>>(new InvalidOperationException("ffmpeg missing"))
            });

        bool failed = await failingCoordinator.ImportSoundsAsync(
            raw: false,
            assetType: AssetType.Sound,
            selectSoundFiles: _ => (true, ["a.wav"]),
            confirmTools: (_, _) => true,
            getOverwrite: () => false);

        Assert.False(failed);
        Assert.Contains("ffmpeg missing", editorHost.LastError);
    }

    [Fact]
    public async Task ExportAllSoundsWavAndRawAsync_CancelledOrEmpty_ReturnsExpected()
    {
        using var archive = ArchiveMediaTransferTestSupport.CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();
        var coordinator = new ArchiveSoundTransferCoordinator(guard, editorHost, new FakeSoundTransferBackend());

        bool wavRejected = await coordinator.ExportAllSoundsWavAsync(
            selectOutputFolder: _ => (true, "/tmp/wav"),
            confirmVgmstream: (_, _) => false);
        Assert.False(wavRejected);

        bool wavEmpty = await coordinator.ExportAllSoundsWavAsync(
            selectOutputFolder: _ => (true, "/tmp/wav"),
            confirmVgmstream: (_, _) => true);
        Assert.True(wavEmpty);

        bool rawEmpty = await coordinator.ExportAllSoundsRawAsync(
            selectOutputFolder: _ => (true, "/tmp/raw"));
        Assert.True(rawEmpty);
    }

    [Fact]
    public async Task ExportAllSoundsWavAndRawAsync_AssemblesMatchingBytes_HandlesDuplicatesAndMissingSndi()
    {
        using var archive = new Archive(Platform.Xbox, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers: false, false);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);

        var sound1 = new AssetSound("dup_sound", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, ArchiveMediaTransferTestSupport.BuildSyntheticXboxPcmWav(128, 1))
        {
            assetID = 0x10000001u
        };
        var sound2 = new AssetSound("dup_sound", AssetType.StreamingSound, GameVersion.BFBB, Platform.Xbox, ArchiveMediaTransferTestSupport.BuildSyntheticXboxPcmWav(256, 2))
        {
            assetID = 0x10000002u
        };
        var orphanSound = new AssetSound("missing_sndi_sound", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, [1, 2, 3, 4])
        {
            assetID = 0x10000003u
        };

        archive.AddNewAsset(sound1, sram);
        archive.AddNewAsset(sound2, sram);
        archive.AddNewAsset(orphanSound, sram);
        archive.SoundManager.AddToSoundInfo(sound1);
        archive.SoundManager.AddToSoundInfo(sound2);

        byte[] expected1 = archive.GetSoundData(sound1.assetID, sound1.Data);
        byte[] expected2 = archive.GetSoundData(sound2.assetID, sound2.Data);

        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();

        var wavWritten = new Dictionary<string, byte[]>();
        var rawWritten = new Dictionary<string, byte[]>();
        var coordinator = new ArchiveSoundTransferCoordinator(
            guard,
            editorHost,
            new FakeSoundTransferBackend
            {
                ExportSoundToWavFunc = (data, path, _, _) =>
                {
                    wavWritten[path] = data;
                    return Task.CompletedTask;
                },
                WriteRawSoundBytesAction = (path, data) => rawWritten[path] = data
            });

        bool wavOk = await coordinator.ExportAllSoundsWavAsync(
            selectOutputFolder: _ => (true, "/tmp/wav_out"),
            confirmVgmstream: (_, _) => true);

        Assert.True(wavOk);
        Assert.Null(editorHost.LastError);
        Assert.Equal(2, wavWritten.Count);
        Assert.Contains(wavWritten.Values, bytes => bytes.AsSpan().SequenceEqual(expected1));
        Assert.Contains(wavWritten.Values, bytes => bytes.AsSpan().SequenceEqual(expected2));
        Assert.NotNull(editorHost.LastWarnings);
        Assert.Single(editorHost.LastWarnings);
        Assert.Contains("missing_sndi_sound", editorHost.LastWarnings[0]);

        editorHost.ClearNotifications();
        bool rawOk = await coordinator.ExportAllSoundsRawAsync(
            selectOutputFolder: _ => (true, "/tmp/raw_out"));

        Assert.True(rawOk);
        Assert.Null(editorHost.LastError);
        Assert.Equal(2, rawWritten.Count);
        Assert.Contains(rawWritten.Values, bytes => bytes.AsSpan().SequenceEqual(expected1));
        Assert.Contains(rawWritten.Values, bytes => bytes.AsSpan().SequenceEqual(expected2));
        Assert.NotNull(editorHost.LastWarnings);
        Assert.Single(editorHost.LastWarnings);
        Assert.Contains("missing_sndi_sound", editorHost.LastWarnings[0]);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void CaptureSoundExportSnapshots_DoNotCopySoundPayloadsOnUiThread()
    {
        using var archive = new Archive(Platform.Xbox, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers: false, false);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        const int soundCount = 16;
        const int payloadSize = 64 * 1024;

        using (archive.SoundManager.BeginSoundInfoBatch())
        {
            for (int i = 0; i < soundCount; i++)
            {
                var sound = new AssetSound($"snd_{i:D3}", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, ArchiveMediaTransferTestSupport.BuildSyntheticXboxPcmWav(payloadSize, (byte)i))
                {
                    assetID = 0x30000000u + (uint)i
                };
                archive.AddNewAsset(sound, sram);
                archive.SoundManager.AddToSoundInfo(sound);
            }
        }

        _ = ArchiveSoundTransferCoordinator.CaptureSoundWavExportSnapshot(archive);
        _ = ArchiveSoundTransferCoordinator.CaptureSoundRawExportSnapshot(archive);

        long beforeWav = GC.GetAllocatedBytesForCurrentThread();
        var wavSnapshot = ArchiveSoundTransferCoordinator.CaptureSoundWavExportSnapshot(archive);
        long wavCaptureBytes = GC.GetAllocatedBytesForCurrentThread() - beforeWav;

        long beforeRaw = GC.GetAllocatedBytesForCurrentThread();
        var rawSnapshot = ArchiveSoundTransferCoordinator.CaptureSoundRawExportSnapshot(archive);
        long rawCaptureBytes = GC.GetAllocatedBytesForCurrentThread() - beforeRaw;

        Assert.Equal(soundCount, wavSnapshot.Items.Count);
        Assert.Equal(soundCount, rawSnapshot.Items.Count);
        Assert.True(wavCaptureBytes < payloadSize, $"Expected WAV snapshot capture ({wavCaptureBytes} B) to avoid copying {payloadSize} B payloads.");
        Assert.True(rawCaptureBytes < payloadSize, $"Expected Raw snapshot capture ({rawCaptureBytes} B) to avoid copying {payloadSize} B payloads.");
    }

    [Fact]
    public async Task ExportSoundSnapshots_CancelBeforeAssembly_SkipsRemainingSoundsAndThrowsOperationCanceled()
    {
        using var archive = new Archive(Platform.Xbox, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers: false, false);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        for (int i = 0; i < 4; i++)
        {
            var sound = new AssetSound($"cancel_snd_{i}", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, ArchiveMediaTransferTestSupport.BuildSyntheticXboxPcmWav(1024, (byte)i))
            {
                assetID = 0x40000000u + (uint)i
            };
            archive.AddNewAsset(sound, sram);
            archive.SoundManager.AddToSoundInfo(sound);
        }

        var wavSnapshot = ArchiveSoundTransferCoordinator.CaptureSoundWavExportSnapshot(archive);
        var rawSnapshot = ArchiveSoundTransferCoordinator.CaptureSoundRawExportSnapshot(archive);

        using (var preCanceled = new CancellationTokenSource())
        {
            preCanceled.Cancel();
            int wavCalls = 0;
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                ArchiveSoundTransferCoordinator.ExportSoundWavSnapshotAsync(
                    wavSnapshot,
                    "/tmp/wav_cancel",
                    backend: new FakeSoundTransferBackend
                    {
                        ExportSoundToWavFunc = (_, _, _, _) =>
                        {
                            wavCalls++;
                            return Task.CompletedTask;
                        }
                    },
                    cancellationToken: preCanceled.Token));
            Assert.Equal(0, wavCalls);

            int rawCalls = 0;
            Assert.Throws<OperationCanceledException>((Action)(() =>
                ArchiveSoundTransferCoordinator.ExportSoundRawSnapshot(
                    rawSnapshot,
                    "/tmp/raw_cancel",
                    backend: new FakeSoundTransferBackend
                    {
                        WriteRawSoundBytesAction = (_, _) => rawCalls++
                    },
                    cancellationToken: preCanceled.Token)));
            Assert.Equal(0, rawCalls);
        }

        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();

        int exportedWavCount = 0;
        int exportedRawCount = 0;
        var coordinator = new ArchiveSoundTransferCoordinator(
            guard,
            editorHost,
            new FakeSoundTransferBackend
            {
                ExportSoundToWavFunc = (_, _, _, _) =>
                {
                    exportedWavCount++;
                    host.Cancel();
                    return Task.CompletedTask;
                },
                WriteRawSoundBytesAction = (_, _) =>
                {
                    exportedRawCount++;
                    host.Cancel();
                }
            });

        bool wavResult = await coordinator.ExportAllSoundsWavAsync(
            selectOutputFolder: _ => (true, "/tmp/wav_cancel_mid"),
            confirmVgmstream: (_, _) => true);

        Assert.False(wavResult);
        Assert.Null(editorHost.LastError);
        Assert.Equal(1, exportedWavCount);

        bool rawResult = await coordinator.ExportAllSoundsRawAsync(
            selectOutputFolder: _ => (true, "/tmp/raw_cancel_mid"));

        Assert.False(rawResult);
        Assert.Null(editorHost.LastError);
        Assert.Equal(1, exportedRawCount);
    }

    [Fact]
    public async Task ExportAllSoundsRawAsync_CanceledAfterWarning_SuppressesShowWarnings()
    {
        using var archive = new Archive(Platform.Xbox, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers: false, false);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        for (int i = 0; i < 3; i++)
        {
            var sound = new AssetSound($"raw_warn_cancel_{i}", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, ArchiveMediaTransferTestSupport.BuildSyntheticXboxPcmWav(256, (byte)i))
            {
                assetID = 0x50000000u + (uint)i
            };
            archive.AddNewAsset(sound, sram);
            archive.SoundManager.AddToSoundInfo(sound);
        }

        using var host = new AsyncProgressOperationHost();
        var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
        var editorHost = new FakeArchiveMediaEditorHost();

        int writeCalls = 0;
        var coordinator = new ArchiveSoundTransferCoordinator(
            guard,
            editorHost,
            new FakeSoundTransferBackend
            {
                WriteRawSoundBytesAction = (_, _) =>
                {
                    writeCalls++;
                    if (writeCalls == 1)
                        throw new IOException("per-item warning");
                    host.Cancel();
                }
            });

        bool ok = await coordinator.ExportAllSoundsRawAsync(
            selectOutputFolder: _ => (true, "/tmp/raw_warn_cancel"));

        Assert.False(ok);
        Assert.Null(editorHost.LastError);
        Assert.Null(editorHost.LastWarnings);
        Assert.Equal(2, writeCalls);
    }
}
