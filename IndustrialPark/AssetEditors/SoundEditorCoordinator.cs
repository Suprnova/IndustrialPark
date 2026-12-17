using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;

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

    public static class SoundEditorCoordinator
    {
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

        public static SoundInfoDisplaySnapshot BuildDisplaySnapshot(Asset sndi, AssetSound asset)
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
                        new SoundInfoPs2Wrapper(entry, asset.Data, asset.assetType == AssetType.StreamingSound),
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
    }
}
