using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveMediaTransferCoordinatorTests
{
    private static Archive CreateArchive(bool autoLayers = true) =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers, false);

    private static AssetHost AddTestHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var record = new AssetRecord(name, new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
        return archive.ImportAssetHosts([record], layer, overwrite: true)[0];
    }

    private static ArchiveMediaTransferCoordinator CreateCoordinator(
        AsyncProgressOperationHost host,
        Func<Archive> getArchive,
        Func<bool> isDisposed = null,
        Func<IDisposable> beginTransaction = null) =>
        new(
            host,
            isDisposed ?? (() => false),
            () => false,
            () => false,
            getArchive,
            beginTransaction ?? (() => new NoopScope()));

    [Fact]
    public async Task ImportTexturesAsync_CancelledOrNullRecords_ReturnsFalse()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            bool noticeShown = false;
            bool imported = await coordinator.ImportTexturesAsync(
                getAssetsAsync: _ => Task.FromResult(((List<AssetRecord>)null, false)),
                getSelectedLayerIndex: () => 0,
                populateLayerComboBox: () => { },
                getLayerComboItemCount: () => 0,
                updateLayerLabel: (_, _) => { },
                setRequestedAndSelectedLayerIndex: _ => { },
                onEditorUpdate: _ => { },
                setSelectedHosts: _ => { },
                setSkipNextSelectionRefresh: _ => { },
                showNewLayerCreatedNotice: () => noticeShown = true);

            Assert.False(imported);
            Assert.False(noticeShown);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportAllTexturesAsync_HappyPathWarningsErrorAndCancel()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            IReadOnlyList<string> warnings = null;
            string error = null;
            bool ok = await coordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ => (true, "/tmp/tex"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                captureSnapshot: _ => new TexturePngExportSnapshot([], ["skipped texA"]),
                exportPngs: (_, _, _, _) => { });

            Assert.True(ok);
            Assert.Null(error);
            Assert.Equal(["skipped texA"], warnings);

            bool failed = await coordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ => (true, "/tmp/tex"),
                showError: msg => error = msg,
                showWarnings: _ => { },
                captureSnapshot: _ => new TexturePngExportSnapshot([], []),
                exportPngs: (_, _, _, _) => throw new InvalidOperationException("png write failed"));

            Assert.False(failed);
            Assert.Contains("png write failed", error);

            bool canceled = await coordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ => (false, null),
                showError: _ => { },
                showWarnings: _ => { });

            Assert.False(canceled);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ImportTxdAsync_HappyPathErrorAndCancel()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            string error = null;
            bool updated = false;

            bool ok = await coordinator.ImportTxdAsync(
                selectTxdFile: _ => (true, "textures.txd"),
                getSelectedLayerIndex: () => 0,
                setRequestedLayerIndex: _ => { },
                requestSelection: _ => { },
                onEditorUpdate: _ => updated = true,
                showError: msg => error = msg,
                importTxd: (_, _) => []);

            Assert.True(ok);
            Assert.False(updated);
            Assert.Null(error);

            bool failed = await coordinator.ImportTxdAsync(
                selectTxdFile: _ => (true, "broken.txd"),
                getSelectedLayerIndex: () => 0,
                setRequestedLayerIndex: _ => { },
                requestSelection: _ => { },
                onEditorUpdate: _ => { },
                showError: msg => error = msg,
                importTxd: (_, _) => throw new InvalidOperationException("bad txd"));

            Assert.False(failed);
            Assert.Contains("bad txd", error);

            bool canceled = await coordinator.ImportTxdAsync(
                selectTxdFile: _ => (false, null),
                getSelectedLayerIndex: () => 0,
                setRequestedLayerIndex: _ => { },
                requestSelection: _ => { },
                onEditorUpdate: _ => { },
                showError: _ => { });

            Assert.False(canceled);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportTxdAsync_HappyPathAndError()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            IReadOnlyList<string> warnings = null;
            string error = null;
            bool ok = await coordinator.ExportTxdAsync(
                selectOutputFile: _ => (true, "/tmp/out.txd"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                captureSnapshot: _ => new TextureTxdExportSnapshot([], 0, []),
                exportTxd: (_, _, prompt) => prompt.ShowMessage("missing rwtx"));

            Assert.True(ok);
            Assert.Null(error);
            Assert.Equal(["missing rwtx"], warnings);

            bool failed = await coordinator.ExportTxdAsync(
                selectOutputFile: _ => (true, "/tmp/out.txd"),
                showError: msg => error = msg,
                showWarnings: _ => { },
                captureSnapshot: _ => new TextureTxdExportSnapshot([], 0, []),
                exportTxd: (_, _, _) => throw new IOException("disk full"));

            Assert.False(failed);
            Assert.Contains("disk full", error);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ImportSoundsAsync_ToolCheckRejectedAndErrorHandling()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            bool createCalled = false;
            bool rejected = await coordinator.ImportSoundsAsync(
                raw: false,
                assetType: AssetType.Sound,
                selectSoundFiles: _ => (true, ["a.wav"]),
                confirmTools: (_, _) => false,
                getOverwrite: () => false,
                getLayerComboItemCount: () => 0,
                populateLayerComboBox: () => { },
                setRequestedAndSelectedLayerIndex: _ => { },
                onEditorUpdate: _ => { },
                setSelectedHosts: _ => { },
                setSkipNextSelectionRefresh: _ => { },
                showError: _ => { },
                createSoundsAsync: (_, _, _, _, _, _, _) =>
                {
                    createCalled = true;
                    return Task.FromResult(new List<AssetSound>());
                });

            Assert.False(rejected);
            Assert.False(createCalled);

            string error = null;
            bool failed = await coordinator.ImportSoundsAsync(
                raw: false,
                assetType: AssetType.Sound,
                selectSoundFiles: _ => (true, ["a.wav"]),
                confirmTools: (_, _) => true,
                getOverwrite: () => false,
                getLayerComboItemCount: () => 0,
                populateLayerComboBox: () => { },
                setRequestedAndSelectedLayerIndex: _ => { },
                onEditorUpdate: _ => { },
                setSelectedHosts: _ => { },
                setSkipNextSelectionRefresh: _ => { },
                showError: msg => error = msg,
                createSoundsAsync: (_, _, _, _, _, _, _) => Task.FromException<List<AssetSound>>(new InvalidOperationException("ffmpeg missing")));

            Assert.False(failed);
            Assert.Contains("ffmpeg missing", error);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportAllSoundsWavAndRawAsync_CancelledOrEmpty_ReturnsExpected()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            bool wavRejected = await coordinator.ExportAllSoundsWavAsync(
                selectOutputFolder: _ => (true, "/tmp/wav"),
                confirmVgmstream: (_, _) => false,
                showError: _ => { },
                showWarnings: _ => { });
            Assert.False(wavRejected);

            bool wavEmpty = await coordinator.ExportAllSoundsWavAsync(
                selectOutputFolder: _ => (true, "/tmp/wav"),
                confirmVgmstream: (_, _) => true,
                showError: _ => { },
                showWarnings: _ => { });
            Assert.True(wavEmpty);

            bool rawEmpty = await coordinator.ExportAllSoundsRawAsync(
                selectOutputFolder: _ => (true, "/tmp/raw"),
                showError: _ => { },
                showWarnings: _ => { });
            Assert.True(rawEmpty);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportRawAssetsAsync_SingleAndMultiAssetAndWriteError()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(archive, "asset_one");
            AssetHost h2 = AddTestHost(archive, "asset_two");
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            var written = new Dictionary<string, byte[]>();

            bool singleOk = await coordinator.ExportRawAssetsAsync(
                selectedHosts: [h1],
                selectSingleSaveFile: (_, _) => (true, "/tmp/one.bin"),
                selectOutputFolder: _ => (false, null),
                showError: _ => { },
                showWarnings: _ => { },
                writeBytes: (path, data) => written[path] = data);

            Assert.True(singleOk);
            Assert.True(written.ContainsKey("/tmp/one.bin"));

            written.Clear();
            bool multiOk = await coordinator.ExportRawAssetsAsync(
                selectedHosts: [h1, h2],
                selectSingleSaveFile: (_, _) => (false, null),
                selectOutputFolder: _ => (true, "/tmp/raw_out"),
                showError: _ => { },
                showWarnings: _ => { },
                writeBytes: (path, data) => written[path] = data);

            Assert.True(multiOk);
            Assert.Equal(2, written.Count);

            string writeError = null;
            bool failed = await coordinator.ExportRawAssetsAsync(
                selectedHosts: [h1],
                selectSingleSaveFile: (_, _) => (true, "/tmp/one.bin"),
                selectOutputFolder: _ => (false, null),
                showError: msg => writeError = msg,
                showWarnings: _ => { },
                writeBytes: (_, _) => throw new IOException("write fail"));

            Assert.False(failed);
            Assert.Contains("write fail", writeError);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ExportRawAssetSnapshot_RecordsPerItemFailuresAndRespectsCancellation()
    {
        var items = new[]
        {
            new ArchiveEditor.RawAssetExportItem("good", [1]),
            new ArchiveEditor.RawAssetExportItem("bad", [2])
        };

        var errors = ArchiveMediaTransferCoordinator.ExportRawAssetSnapshot(
            items,
            "/tmp/out",
            cancellationToken: TestContext.Current.CancellationToken,
            writeBytes: (path, _) =>
            {
                if (path.EndsWith("bad", StringComparison.Ordinal))
                    throw new IOException("denied");
            });

        Assert.Single(errors);
        Assert.Contains("bad", errors[0]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>((Action)(() =>
            ArchiveMediaTransferCoordinator.ExportRawAssetSnapshot(items, "/tmp/out", cancellationToken: cts.Token, writeBytes: (_, _) => { })));
    }

    private static byte[] BuildSyntheticXboxPcmWav(int payloadLength, byte seed)
    {
        byte[] body = new byte[payloadLength];
        for (int i = 0; i < body.Length; i++)
            body[i] = (byte)((i + seed) & 0xFF);

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write("RIFF"u8);
        bw.Write(4 + 8 + 0x10 + 8 + body.Length);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(0x10);
        bw.Write((short)XboxFormat.PCM);
        bw.Write((short)1);
        bw.Write(22050);
        bw.Write(44100);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(body.Length);
        bw.Write(body);
        return ms.ToArray();
    }

    [Fact]
    public async Task ExportAllSoundsWavAndRawAsync_AssemblesMatchingBytes_HandlesDuplicatesAndMissingSndi()
    {
        var archive = new Archive(Platform.Xbox, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers: false, false);
        try
        {
            int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);

            var sound1 = new AssetSound("dup_sound", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, BuildSyntheticXboxPcmWav(128, 1))
            {
                assetID = 0x10000001u
            };
            var sound2 = new AssetSound("dup_sound", AssetType.StreamingSound, GameVersion.BFBB, Platform.Xbox, BuildSyntheticXboxPcmWav(256, 2))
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
            var coordinator = CreateCoordinator(host, () => archive);

            var wavWritten = new Dictionary<string, byte[]>();
            IReadOnlyList<string> wavWarnings = null;
            string wavError = null;
            bool wavOk = await coordinator.ExportAllSoundsWavAsync(
                selectOutputFolder: _ => (true, "/tmp/wav_out"),
                confirmVgmstream: (_, _) => true,
                showError: msg => wavError = msg,
                showWarnings: w => wavWarnings = w,
                exportSoundToWavAsync: (data, path, _, _) =>
                {
                    wavWritten[path] = data;
                    return Task.CompletedTask;
                });

            Assert.True(wavOk);
            Assert.Null(wavError);
            Assert.Equal(2, wavWritten.Count);
            Assert.Contains(wavWritten.Values, bytes => bytes.AsSpan().SequenceEqual(expected1));
            Assert.Contains(wavWritten.Values, bytes => bytes.AsSpan().SequenceEqual(expected2));
            Assert.NotNull(wavWarnings);
            Assert.Single(wavWarnings);
            Assert.Contains("missing_sndi_sound", wavWarnings[0]);

            var rawWritten = new Dictionary<string, byte[]>();
            IReadOnlyList<string> rawWarnings = null;
            string rawError = null;
            bool rawOk = await coordinator.ExportAllSoundsRawAsync(
                selectOutputFolder: _ => (true, "/tmp/raw_out"),
                showError: msg => rawError = msg,
                showWarnings: w => rawWarnings = w,
                writeBytes: (path, data) => rawWritten[path] = data);

            Assert.True(rawOk);
            Assert.Null(rawError);
            Assert.Equal(2, rawWritten.Count);
            Assert.Contains(rawWritten.Values, bytes => bytes.AsSpan().SequenceEqual(expected1));
            Assert.Contains(rawWritten.Values, bytes => bytes.AsSpan().SequenceEqual(expected2));
            Assert.NotNull(rawWarnings);
            Assert.Single(rawWarnings);
            Assert.Contains("missing_sndi_sound", rawWarnings[0]);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void CaptureSoundExportSnapshots_DoNotCopySoundPayloadsOnUiThread()
    {
        var archive = new Archive(Platform.Xbox, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers: false, false);
        try
        {
            int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
            const int soundCount = 16;
            const int payloadSize = 64 * 1024;

            using (archive.SoundManager.BeginSoundInfoBatch())
            {
                for (int i = 0; i < soundCount; i++)
                {
                    var sound = new AssetSound($"snd_{i:D3}", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, BuildSyntheticXboxPcmWav(payloadSize, (byte)i))
                    {
                        assetID = 0x30000000u + (uint)i
                    };
                    archive.AddNewAsset(sound, sram);
                    archive.SoundManager.AddToSoundInfo(sound);
                }
            }

            // Warmup JIT/metadata caches.
            _ = ArchiveMediaTransferCoordinator.CaptureSoundWavExportSnapshot(archive);
            _ = ArchiveMediaTransferCoordinator.CaptureSoundRawExportSnapshot(archive);

            long beforeWav = GC.GetAllocatedBytesForCurrentThread();
            var wavSnapshot = ArchiveMediaTransferCoordinator.CaptureSoundWavExportSnapshot(archive);
            long wavCaptureBytes = GC.GetAllocatedBytesForCurrentThread() - beforeWav;

            long beforeRaw = GC.GetAllocatedBytesForCurrentThread();
            var rawSnapshot = ArchiveMediaTransferCoordinator.CaptureSoundRawExportSnapshot(archive);
            long rawCaptureBytes = GC.GetAllocatedBytesForCurrentThread() - beforeRaw;

            Assert.Equal(soundCount, wavSnapshot.Items.Count);
            Assert.Equal(soundCount, rawSnapshot.Items.Count);

            // Total sound payloads are 1 MiB (16 * 64 KiB); snapshot capture must not copy payloads.
            Assert.True(wavCaptureBytes < payloadSize, $"Expected WAV snapshot capture ({wavCaptureBytes} B) to avoid copying {payloadSize} B payloads.");
            Assert.True(rawCaptureBytes < payloadSize, $"Expected Raw snapshot capture ({rawCaptureBytes} B) to avoid copying {payloadSize} B payloads.");
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportSoundSnapshots_CancelBeforeAssembly_SkipsRemainingSoundsAndThrowsOperationCanceled()
    {
        var archive = new Archive(Platform.Xbox, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers: false, false);
        try
        {
            int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
            for (int i = 0; i < 4; i++)
            {
                var sound = new AssetSound($"cancel_snd_{i}", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, BuildSyntheticXboxPcmWav(1024, (byte)i))
                {
                    assetID = 0x40000000u + (uint)i
                };
                archive.AddNewAsset(sound, sram);
                archive.SoundManager.AddToSoundInfo(sound);
            }

            var wavSnapshot = ArchiveMediaTransferCoordinator.CaptureSoundWavExportSnapshot(archive);
            var rawSnapshot = ArchiveMediaTransferCoordinator.CaptureSoundRawExportSnapshot(archive);

            // 1. Pre-canceled token prevents assembling any sound.
            using (var preCanceled = new CancellationTokenSource())
            {
                preCanceled.Cancel();
                int wavCalls = 0;
                await Assert.ThrowsAsync<OperationCanceledException>(() =>
                    ArchiveMediaTransferCoordinator.ExportSoundWavSnapshotAsync(
                        wavSnapshot,
                        "/tmp/wav_cancel",
                        cancellationToken: preCanceled.Token,
                        exportSoundToWavAsync: (_, _, _, _) =>
                        {
                            wavCalls++;
                            return Task.CompletedTask;
                        }));
                Assert.Equal(0, wavCalls);

                int rawCalls = 0;
                Assert.Throws<OperationCanceledException>((Action)(() =>
                    ArchiveMediaTransferCoordinator.ExportSoundRawSnapshot(
                        rawSnapshot,
                        "/tmp/raw_cancel",
                        cancellationToken: preCanceled.Token,
                        writeBytes: (_, _) => rawCalls++)));
                Assert.Equal(0, rawCalls);
            }

            // 2. Canceling mid-export via AsyncProgressOperationHost stops before remaining sounds.
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            int exportedWavCount = 0;
            string wavError = null;
            bool wavResult = await coordinator.ExportAllSoundsWavAsync(
                selectOutputFolder: _ => (true, "/tmp/wav_cancel_mid"),
                confirmVgmstream: (_, _) => true,
                showError: msg => wavError = msg,
                showWarnings: _ => { },
                exportSoundToWavAsync: (_, _, _, _) =>
                {
                    exportedWavCount++;
                    host.Cancel();
                    return Task.CompletedTask;
                });

            Assert.False(wavResult);
            Assert.Null(wavError);
            Assert.Equal(1, exportedWavCount);

            int exportedRawCount = 0;
            string rawError = null;
            bool rawResult = await coordinator.ExportAllSoundsRawAsync(
                selectOutputFolder: _ => (true, "/tmp/raw_cancel_mid"),
                showError: msg => rawError = msg,
                showWarnings: _ => { },
                writeBytes: (_, _) =>
                {
                    exportedRawCount++;
                    host.Cancel();
                });

            Assert.False(rawResult);
            Assert.Null(rawError);
            Assert.Equal(1, exportedRawCount);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ImportTexturesAsync_HostCancelAndDrain_CancelsTokenAndSkipsArchiveMutation()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool tokenCanceled = false;
            bool updated = false;
            bool noticeShown = false;
            int initialAssetCount = archive.AssetCount;

            Task<bool> importTask = coordinator.ImportTexturesAsync(
                getAssetsAsync: async (_, ct) =>
                {
                    started.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        tokenCanceled = true;
                        throw;
                    }

                    return ([new AssetRecord("tex.RW3", new AssetKind(AssetType.Texture), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform)], true);
                },
                getSelectedLayerIndex: () => 0,
                populateLayerComboBox: () => { },
                getLayerComboItemCount: () => 0,
                updateLayerLabel: (_, _) => { },
                setRequestedAndSelectedLayerIndex: _ => { },
                onEditorUpdate: _ => updated = true,
                setSelectedHosts: _ => { },
                setSkipNextSelectionRefresh: _ => { },
                showNewLayerCreatedNotice: () => noticeShown = true);

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await host.CancelAndDrainAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            bool imported = await importTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(imported);
            Assert.True(tokenCanceled);
            Assert.False(updated);
            Assert.False(noticeShown);
            Assert.Equal(initialAssetCount, archive.AssetCount);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportAllSoundsRawAsync_CanceledAfterWarning_SuppressesShowWarnings()
    {
        var archive = new Archive(Platform.Xbox, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers: false, false);
        try
        {
            int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
            for (int i = 0; i < 3; i++)
            {
                var sound = new AssetSound($"raw_warn_cancel_{i}", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, BuildSyntheticXboxPcmWav(256, (byte)i))
                {
                    assetID = 0x50000000u + (uint)i
                };
                archive.AddNewAsset(sound, sram);
                archive.SoundManager.AddToSoundInfo(sound);
            }

            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            int writeCalls = 0;
            string error = null;
            IReadOnlyList<string> warnings = null;

            bool ok = await coordinator.ExportAllSoundsRawAsync(
                selectOutputFolder: _ => (true, "/tmp/raw_warn_cancel"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                writeBytes: (_, _) =>
                {
                    writeCalls++;
                    if (writeCalls == 1)
                        throw new IOException("per-item warning");
                    host.Cancel();
                });

            Assert.False(ok);
            Assert.Null(error);
            Assert.Null(warnings);
            Assert.Equal(2, writeCalls);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportTxdAsync_CanceledAfterWarning_SuppressesShowWarnings()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            string error = null;
            IReadOnlyList<string> warnings = null;

            bool ok = await coordinator.ExportTxdAsync(
                selectOutputFile: _ => (true, "/tmp/canceled.txd"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                captureSnapshot: _ => new TextureTxdExportSnapshot([], 0, []),
                exportTxd: (_, _, prompt) =>
                {
                    prompt.ShowMessage("warning before cancel");
                    throw new OperationCanceledException();
                });

            Assert.False(ok);
            Assert.Null(error);
            Assert.Null(warnings);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportRawAssetsAsync_SingleAssetRemovedDuringSaveDialog_ReturnsFalseWithoutExporting()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(archive, "removed_during_save");
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            var written = new Dictionary<string, byte[]>();
            string error = null;
            bool warningsCalled = false;

            bool ok = await coordinator.ExportRawAssetsAsync(
                selectedHosts: [h1],
                selectSingleSaveFile: (arch, _) =>
                {
                    arch.RemoveAsset(h1.AssetID, false);
                    return (true, "/tmp/removed.bin");
                },
                selectOutputFolder: _ => (false, null),
                showError: msg => error = msg,
                showWarnings: _ => warningsCalled = true,
                writeBytes: (path, data) => written[path] = data);

            Assert.False(ok);
            Assert.Null(error);
            Assert.False(warningsCalled);
            Assert.Empty(written);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportAllTexturesAsync_DefaultReferencePath_SurfacesWarningsAndSuppressesOnCancel()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            IReadOnlyList<string> warnings = null;
            string error = null;
            bool ok = await coordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ => (true, "/tmp/tex_ref"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                captureReferenceSnapshot: _ => TextureConverter.CapturePngReferenceSnapshot([]),
                exportReferencePngs: (_, _, _, _) => ["Unable to export texture broken: corrupt"]);

            Assert.True(ok);
            Assert.Null(error);
            Assert.Equal(["Unable to export texture broken: corrupt"], warnings);

            warnings = null;
            error = null;
            bool canceled = await coordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ => (true, "/tmp/tex_ref_cancel"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                captureReferenceSnapshot: _ => TextureConverter.CapturePngReferenceSnapshot([]),
                exportReferencePngs: (_, _, _, ct) =>
                {
                    host.Cancel();
                    ct.ThrowIfCancellationRequested();
                    return ["should not show"];
                });

            Assert.False(canceled);
            Assert.Null(error);
            Assert.Null(warnings);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportTxdAsync_DefaultReferencePath_ExportsAndRespectsCancellation()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            IReadOnlyList<string> warnings = null;
            string error = null;
            bool ok = await coordinator.ExportTxdAsync(
                selectOutputFile: _ => (true, "/tmp/ref_out.txd"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                captureReferenceSnapshot: _ => TextureConverter.CaptureTxdReferenceSnapshot([]),
                exportReferenceTxd: (_, _, prompt, _) => prompt.ShowMessage("Unable to add broken to TXD archive: corrupt"));

            Assert.True(ok);
            Assert.Null(error);
            Assert.Equal(["Unable to add broken to TXD archive: corrupt"], warnings);

            warnings = null;
            error = null;
            bool canceled = await coordinator.ExportTxdAsync(
                selectOutputFile: _ => (true, "/tmp/ref_cancel.txd"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                captureReferenceSnapshot: _ => TextureConverter.CaptureTxdReferenceSnapshot([]),
                exportReferenceTxd: (_, _, prompt, ct) =>
                {
                    prompt.ShowMessage("warning before cancel");
                    host.Cancel();
                    ct.ThrowIfCancellationRequested();
                });

            Assert.False(canceled);
            Assert.Null(error);
            Assert.Null(warnings);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task ExportRawAssetsAsync_BulkStreaming_MatchesEagerParity_AndRespectsMidExportCancellation()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(archive, "dup_raw");
            AssetHost h2 = AddTestHost(archive, "dup_raw");
            AssetHost h3 = AddTestHost(archive, "third_raw");
            AssetHost[] selected = [h1, h2, h3];

            // Verify exact byte and filename parity with eager CaptureRawAssetExportSnapshot + ExportRawAssetSnapshot
            var eagerWritten = new Dictionary<string, byte[]>();
            var eagerSnapshot = ArchiveMediaTransferCoordinator.CaptureRawAssetExportSnapshot(selected, archive.Game, archive.Platform);
            var eagerErrors = ArchiveMediaTransferCoordinator.ExportRawAssetSnapshot(
                eagerSnapshot,
                "/tmp/raw_parity",
                cancellationToken: TestContext.Current.CancellationToken,
                writeBytes: (path, data) => eagerWritten[path] = data);

            var streamWritten = new Dictionary<string, byte[]>();
            var refItems = ArchiveMediaTransferCoordinator.CaptureRawAssetExportReferences(selected);
            var streamErrors = ArchiveMediaTransferCoordinator.ExportRawAssetReferences(
                refItems,
                archive.Game,
                archive.Platform,
                "/tmp/raw_parity",
                cancellationToken: TestContext.Current.CancellationToken,
                writeBytes: (path, data) => streamWritten[path] = data);

            Assert.Empty(eagerErrors);
            Assert.Empty(streamErrors);
            Assert.Equal(eagerWritten.Count, streamWritten.Count);
            foreach (var (path, expectedBytes) in eagerWritten)
            {
                Assert.True(streamWritten.TryGetValue(path, out byte[] actualBytes));
                Assert.Equal(expectedBytes, actualBytes);
            }

            // Pre-canceled token prevents serializing or writing any host
            using (var preCanceled = new CancellationTokenSource())
            {
                preCanceled.Cancel();
                int calls = 0;
                Assert.Throws<OperationCanceledException>((Action)(() =>
                    ArchiveMediaTransferCoordinator.ExportRawAssetReferences(
                        refItems,
                        archive.Game,
                        archive.Platform,
                        "/tmp/raw_cancel",
                        cancellationToken: preCanceled.Token,
                        writeBytes: (_, _) => calls++)));
                Assert.Equal(0, calls);
            }

            // Mid-export cancellation via coordinator stops after first item with no error/warning dialogs
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive);

            int writeCount = 0;
            string error = null;
            IReadOnlyList<string> warnings = null;
            bool result = await coordinator.ExportRawAssetsAsync(
                selectedHosts: selected,
                selectSingleSaveFile: (_, _) => (false, null),
                selectOutputFolder: _ => (true, "/tmp/raw_cancel_mid"),
                showError: msg => error = msg,
                showWarnings: w => warnings = w,
                writeBytes: (_, _) =>
                {
                    writeCount++;
                    host.Cancel();
                });

            Assert.False(result);
            Assert.Null(error);
            Assert.Null(warnings);
            Assert.Equal(1, writeCount);
        }
        finally
        {
            archive.Dispose();
        }
    }

    private sealed class NoopScope : IDisposable
    {
        public void Dispose() { }
    }
}
