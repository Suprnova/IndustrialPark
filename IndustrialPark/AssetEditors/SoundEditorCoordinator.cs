using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialPark.ArchiveEditors
{
    public readonly record struct SoundEditorCapabilities(
        bool CompressEnabled,
        bool Ps2LoopingEnabled,
        bool ForceMonoEnabled);

    public readonly record struct SoundInfoDisplaySnapshot(
        object SelectedObject,
        string SizeText,
        TimeSpan? Duration);

    public readonly record struct SoundEditorActionState(
        bool PlayEnabled,
        bool StopEnabled,
        bool ImportSoundEnabled,
        bool ImportRawEnabled,
        bool ExportRawEnabled,
        bool ExportEnabled,
        bool GenerateJawDataEnabled,
        bool ImportJawDataEnabled);

    public readonly record struct SoundEditorImportLabelState(
        string StatusText,
        bool SoundLengthVisible,
        bool SoundSizeVisible)
    {
        public static SoundEditorImportLabelState Idle => new(string.Empty, true, true);
        public static SoundEditorImportLabelState InProgress => new("Import in progress...", false, false);
    }

    public static class SoundEditorCoordinator
    {
        public static SoundEditorActionState GetSoundActionState(bool actionsEnabled) =>
            new(
                PlayEnabled: actionsEnabled,
                StopEnabled: true,
                ImportSoundEnabled: actionsEnabled,
                ImportRawEnabled: actionsEnabled,
                ExportRawEnabled: actionsEnabled,
                ExportEnabled: actionsEnabled,
                GenerateJawDataEnabled: actionsEnabled,
                ImportJawDataEnabled: actionsEnabled);

        public static bool CanBeginSoundImport(bool isClosed, bool isDisposed, bool isOperationRunning) =>
            !isClosed && !isDisposed && !isOperationRunning;

        public static bool CanBeginSoundPlayback(bool isClosed, bool isDisposed, bool isOperationRunning) =>
            !isClosed && !isDisposed && !isOperationRunning;

        public static bool ShouldRestoreSoundActionsAfterPlayback(bool isClosed, bool isDisposed, bool isOperationRunning) =>
            !isClosed && !isDisposed && !isOperationRunning;

        public static bool ShouldRestoreImportLabels(bool isClosed, bool isDisposed, bool executed, bool onFinallyInvoked) =>
            !isClosed && !isDisposed && (!executed || !onFinallyInvoked);

        public static SoundEditorImportLabelState ResolveImportLabelState(
            SoundEditorImportLabelState currentState,
            bool importCompleted,
            bool executed,
            bool isClosed = false,
            bool isDisposed = false)
        {
            if (isClosed || isDisposed)
                return currentState;

            if (!importCompleted)
                return SoundEditorImportLabelState.InProgress;

            // Both completed and rejected/unavailable runs (executed == false) restore idle labels.
            return SoundEditorImportLabelState.Idle;
        }

        public static (GameVersion Game, Platform Platform) ResolveGameAndPlatform(Archive archive, AssetHost fallbackHost)
        {
            if (archive != null)
                return (archive.Game, archive.Platform);

            ArgumentNullException.ThrowIfNull(fallbackHost);
            return (fallbackHost.Game, fallbackHost.Platform);
        }

        public static AssetHost TryGetSndiHost(Archive archive) =>
            archive?.TableManager?.GetSNDIHost();

        public static byte[] GetRequiredSoundData(Archive archive, uint assetId, byte[] assetData)
        {
            if (archive == null)
                throw new InvalidOperationException("Archive is no longer available.");

            return archive.GetSoundData(assetId, assetData);
        }

        public static bool TryApplySoundInfoEdit(Archive archive, AssetSound asset, object selectedObject)
        {
            if (archive == null || asset == null || selectedObject == null)
                return false;

            AssetHost sndiHost = TryGetSndiHost(archive);
            if (sndiHost == null)
                return false;

            ApplySoundInfoEdit(sndiHost, asset, selectedObject);
            return true;
        }

        public static bool TryApplyJawData(Archive archive, AssetSound asset, byte[] jawData)
        {
            if (archive?.TableManager is not TableAssetManager tableManager || asset == null || jawData == null)
                return false;

            return ApplyJawData(tableManager, asset, jawData);
        }

        public static SoundEditorCapabilities GetCapabilities(GameVersion game, Platform platform, AssetType assetType)
        {
            bool compressEnabled = platform == Platform.Xbox ||
                (platform == Platform.GameCube && game >= GameVersion.Incredibles && assetType == AssetType.StreamingSound);
            bool ps2LoopingEnabled = platform == Platform.PlayStation2 && assetType != AssetType.StreamingSound;
            bool forceMonoEnabled = platform == Platform.Xbox ||
                (platform == Platform.GameCube && game >= GameVersion.Incredibles);

            return new SoundEditorCapabilities(compressEnabled, ps2LoopingEnabled, forceMonoEnabled);
        }

        public static string GetRawExportExtension(GameVersion game, Platform platform) =>
            (platform == Platform.GameCube && game < GameVersion.Incredibles) ? ".DSP" :
            (platform == Platform.Xbox) ? ".WAV" :
            (platform == Platform.PlayStation2) ? ".VAG" :
            "";

        public static bool TrySnapshotRawSoundData(
            Func<byte[]> snapshotSoundData,
            out byte[] soundData,
            out Exception error)
        {
            ArgumentNullException.ThrowIfNull(snapshotSoundData);
            try
            {
                soundData = snapshotSoundData();
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                soundData = null;
                error = ex;
                return false;
            }
        }

        public static async Task<bool> ExportRawSoundAsync(
            Func<byte[]> snapshotSoundData,
            Func<byte[], CancellationToken, Task> writeSoundDataAsync,
            Action<Exception> onError = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(snapshotSoundData);
            ArgumentNullException.ThrowIfNull(writeSoundDataAsync);

            if (!TrySnapshotRawSoundData(snapshotSoundData, out byte[] soundData, out Exception snapshotError))
            {
                onError?.Invoke(snapshotError);
                return false;
            }

            await writeSoundDataAsync(soundData, cancellationToken).ConfigureAwait(false);
            return true;
        }

        public static Task<byte[]> ReadSoundFileBytesAsync(
            string filePath,
            CancellationToken cancellationToken = default,
            Func<string, CancellationToken, Task<byte[]>> readFileBytesAsync = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
            cancellationToken.ThrowIfCancellationRequested();

            return readFileBytesAsync != null
                ? readFileBytesAsync(filePath, cancellationToken)
                : File.ReadAllBytesAsync(filePath, cancellationToken);
        }

        public static int ResolveImportSampleRate(bool forceSampleRate, decimal numericValue) =>
            forceSampleRate ? (int)numericValue : 0;

        public static TimeSpan? TryCalculateDuration(double numerator, double rate)
        {
            if (!double.IsFinite(numerator) || !double.IsFinite(rate) || numerator < 0 || rate <= 0)
                return null;

            double seconds = numerator / rate;
            if (!double.IsFinite(seconds) || seconds < 0 || seconds > TimeSpan.MaxValue.TotalSeconds)
                return null;

            return TimeSpan.FromSeconds(seconds);
        }

        public static TimeSpan? CalculateSoundDuration(EntrySoundInfo_XBOX entry) =>
            entry == null ? null : TryCalculateDuration(entry.dataSize, entry.nAvgBytesPerSec);

        public static TimeSpan? CalculateSoundDuration(EntrySoundInfo_PS2 entry) =>
            entry == null ? null : TryCalculateDuration((entry.DataSize / 0x10) * 28.0, entry.SampleRate);

        public static TimeSpan? CalculateSoundDuration(EntrySoundInfo_GCN_V1 entry) =>
            entry == null ? null : TryCalculateDuration(entry.num_samples, entry.sample_rate);

        public static TimeSpan? CalculateSoundDuration(FSB3_SampleHeader entry) =>
            entry == null ? null : TryCalculateDuration(entry.LengthSamples, entry.Frequency);

        public static string FormatSoundLength(TimeSpan? duration) =>
            duration.HasValue ? $"Length: {duration.Value:mm\\:ss\\.fff}" : "Length: Unknown";

        public static SoundInfoDisplaySnapshot BuildDisplaySnapshot(
            AssetHost sndiHost,
            AssetSound asset,
            Action<string> onStreamLoopWarning = null)
        {
            ArgumentNullException.ThrowIfNull(asset);
            string sizeText = ArchiveSizeFormatter.FormatSize(asset.Data?.Length ?? 0);

            if (sndiHost == null)
                return new SoundInfoDisplaySnapshot(null, sizeText, null);

            if (sndiHost.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
            {
                if (sndiHost.Platform == Platform.PlayStation2)
                {
                    var entry = EvilHopSoundInfoAdapter.GetPs2Entry(evilSndi, asset.assetID, asset.assetType);
                    return new SoundInfoDisplaySnapshot(
                        new SoundInfoPs2Wrapper(entry, asset.Data, asset.assetType == AssetType.StreamingSound, onStreamLoopWarning),
                        sizeText,
                        CalculateSoundDuration(entry));
                }

                if (sndiHost.Platform == Platform.Xbox)
                {
                    var entry = EvilHopSoundInfoAdapter.GetXboxEntry(evilSndi, asset.assetID, asset.assetType);
                    return new SoundInfoDisplaySnapshot(
                        new SoundInfoXboxWrapper(entry),
                        sizeText,
                        CalculateSoundDuration(entry));
                }

                if (EvilHopSoundInfoAdapter.IsGcnV1(sndiHost.Game, sndiHost.Platform))
                {
                    var entry = EvilHopSoundInfoAdapter.GetGcnV1Entry(evilSndi, asset.assetID, asset.assetType);
                    return new SoundInfoDisplaySnapshot(
                        new SoundInfoGcn1Wrapper(entry),
                        sizeText,
                        CalculateSoundDuration(entry));
                }

                if (EvilHopSoundInfoAdapter.IsGcnV2(sndiHost.Game, sndiHost.Platform))
                {
                    var entry = EvilHopSoundInfoAdapter.GetGcnV2Entry(evilSndi, asset.assetID);
                    return new SoundInfoDisplaySnapshot(
                        entry.Clone(),
                        ArchiveSizeFormatter.FormatSize(entry.LengthCompressedBytes),
                        CalculateSoundDuration(entry));
                }

                return new SoundInfoDisplaySnapshot(null, sizeText, null);
            }

            return BuildDisplaySnapshot(sndiHost.LegacyAsset, asset, onStreamLoopWarning);
        }

        public static SoundInfoDisplaySnapshot BuildDisplaySnapshot(
            Asset sndi,
            AssetSound asset,
            Action<string> onStreamLoopWarning = null)
        {
            ArgumentNullException.ThrowIfNull(asset);
            string sizeText = ArchiveSizeFormatter.FormatSize(asset.Data?.Length ?? 0);

            if (sndi == null)
                return new SoundInfoDisplaySnapshot(null, sizeText, null);

            switch (sndi)
            {
                case AssetSNDI_PS2 ps2:
                {
                    var entry = ps2.GetEntry(asset.assetID, asset.assetType);
                    return new SoundInfoDisplaySnapshot(
                        new SoundInfoPs2Wrapper(entry, asset.Data, asset.assetType == AssetType.StreamingSound, onStreamLoopWarning),
                        sizeText,
                        CalculateSoundDuration(entry));
                }
                case AssetSNDI_XBOX xbox:
                {
                    var entry = xbox.GetEntry(asset.assetID, asset.assetType);
                    return new SoundInfoDisplaySnapshot(
                        new SoundInfoXboxWrapper(entry),
                        sizeText,
                        CalculateSoundDuration(entry));
                }
                case AssetSNDI_GCN_V1 gcn1:
                {
                    var entry = gcn1.GetEntry(asset.assetID, asset.assetType);
                    return new SoundInfoDisplaySnapshot(
                        new SoundInfoGcn1Wrapper(entry),
                        sizeText,
                        CalculateSoundDuration(entry));
                }
                case AssetSNDI_GCN_V2 gcn2:
                {
                    var entry = gcn2.GetEntry(asset.assetID);
                    return new SoundInfoDisplaySnapshot(
                        entry.Clone(),
                        ArchiveSizeFormatter.FormatSize(entry.LengthCompressedBytes),
                        CalculateSoundDuration(entry));
                }
                default:
                    return new SoundInfoDisplaySnapshot(null, sizeText, null);
            }
        }

        public static void ApplySoundInfoEdit(AssetHost sndiHost, AssetSound asset, object selectedObject)
        {
            if (sndiHost == null || asset == null || selectedObject == null)
                return;

            if (sndiHost.TryGetEvilHopAsset(out SoundInfoAsset evilSndi))
            {
                if (sndiHost.Platform == Platform.PlayStation2 && selectedObject is SoundInfoPs2Wrapper ps2Wrapper)
                {
                    EvilHopSoundInfoAdapter.SetPs2Entry(evilSndi, ps2Wrapper.Entry, asset.assetType);
                    asset.Data = ps2Wrapper.SoundData;
                    sndiHost.NotifyAssetChanged(false);
                    asset.InvokePropertyChanged(false);
                }
                else if (sndiHost.Platform == Platform.Xbox && selectedObject is SoundInfoXboxWrapper xboxWrapper)
                {
                    EvilHopSoundInfoAdapter.SetXboxEntry(evilSndi, xboxWrapper.Entry, asset.assetType);
                    sndiHost.NotifyAssetChanged(false);
                }
                else if (EvilHopSoundInfoAdapter.IsGcnV1(sndiHost.Game, sndiHost.Platform) && selectedObject is SoundInfoGcn1Wrapper gcn1Wrapper)
                {
                    EvilHopSoundInfoAdapter.SetGcnV1Entry(evilSndi, gcn1Wrapper.Entry, asset.assetType);
                    sndiHost.NotifyAssetChanged(false);
                }
                else if (EvilHopSoundInfoAdapter.IsGcnV2(sndiHost.Game, sndiHost.Platform) && selectedObject is FSB3_SampleHeader sampleHeader)
                {
                    EvilHopSoundInfoAdapter.SetGcnV2Entry(evilSndi, sampleHeader);
                    sndiHost.NotifyAssetChanged(false);
                }
                return;
            }

            if (sndiHost.LegacyAsset != null)
            {
                if (sndiHost.LegacyAsset is AssetSNDI_PS2 ps2 && selectedObject is SoundInfoPs2Wrapper ps2Wrapper)
                {
                    ps2.SetEntry(ps2Wrapper.Entry, asset.assetType);
                    asset.Data = ps2Wrapper.SoundData;
                    sndiHost.NotifyAssetChanged(false);
                    asset.InvokePropertyChanged(false);
                }
                else if (sndiHost.LegacyAsset is AssetSNDI_XBOX xbox && selectedObject is SoundInfoXboxWrapper xboxWrapper)
                {
                    xbox.SetEntry(xboxWrapper.Entry, asset.assetType);
                    sndiHost.NotifyAssetChanged(false);
                }
                else if (sndiHost.LegacyAsset is AssetSNDI_GCN_V1 gcn1 && selectedObject is SoundInfoGcn1Wrapper gcn1Wrapper)
                {
                    gcn1.SetEntry(gcn1Wrapper.Entry, asset.assetType);
                    sndiHost.NotifyAssetChanged(false);
                }
                else if (sndiHost.LegacyAsset is AssetSNDI_GCN_V2 gcn2 && selectedObject is FSB3_SampleHeader sampleHeader)
                {
                    gcn2.SetEntry(sampleHeader);
                    sndiHost.NotifyAssetChanged(false);
                }
            }
        }

        public static void ApplySoundInfoEdit(Asset sndi, AssetSound asset, object selectedObject)
        {
            if (sndi == null || asset == null || selectedObject == null)
                return;

            if (sndi is AssetSNDI_PS2 ps2 && selectedObject is SoundInfoPs2Wrapper ps2Wrapper)
            {
                ps2.SetEntry(ps2Wrapper.Entry, asset.assetType);
                asset.Data = ps2Wrapper.SoundData;
                sndi.InvokePropertyChanged(false);
                asset.InvokePropertyChanged(false);
            }
            else if (sndi is AssetSNDI_XBOX xbox && selectedObject is SoundInfoXboxWrapper xboxWrapper)
            {
                xbox.SetEntry(xboxWrapper.Entry, asset.assetType);
                xbox.InvokePropertyChanged(false);
            }
            else if (sndi is AssetSNDI_GCN_V1 gcn1 && selectedObject is SoundInfoGcn1Wrapper gcn1Wrapper)
            {
                gcn1.SetEntry(gcn1Wrapper.Entry, asset.assetType);
                gcn1.InvokePropertyChanged(false);
            }
            else if (sndi is AssetSNDI_GCN_V2 gcn2 && selectedObject is FSB3_SampleHeader sampleHeader)
            {
                gcn2.SetEntry(sampleHeader);
                gcn2.InvokePropertyChanged(false);
            }
        }

        public static bool ApplyJawData(TableAssetManager tableManager, AssetSound asset, byte[] jawData)
        {
            ArgumentNullException.ThrowIfNull(tableManager);
            ArgumentNullException.ThrowIfNull(asset);
            ArgumentNullException.ThrowIfNull(jawData);

            AssetHost jawHost = tableManager.GetJAWHost(true);
            if (jawHost == null)
                return false;

            if (jawHost.TryGetEvilHopAsset(out JawDataTableAsset evilJaw))
            {
                var existing = evilJaw.Entries.Where(e => e.SoundId.Value == asset.assetID).ToList();
                foreach (var item in existing)
                    evilJaw.Entries.Remove(item);

                var entry = new JawDataTableAsset.Entry
                {
                    SoundId = new AssetId(asset.assetID)
                };
                entry.JawData.Clear();
                foreach (byte b in jawData)
                    entry.JawData.Add(b);

                evilJaw.Entries.Add(entry);

                asset.InvokePropertyChanged(false);
                jawHost.NotifyAssetChanged(false);
                return true;
            }

            if (jawHost.TryGetLegacyAsset(out AssetJAW legacyJaw))
            {
                legacyJaw.AddEntry(jawData, asset.assetID);
                asset.InvokePropertyChanged(false);
                jawHost.NotifyAssetChanged(false);
                return true;
            }

            return false;
        }
    }
}
