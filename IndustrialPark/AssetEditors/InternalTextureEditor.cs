using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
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
using System.Windows.Forms;
using static IndustrialPark.Archives.TextureIOHelper;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalTextureEditor : InternalEditor
    {
        private readonly AsyncOperationRunner previewRunner = new();
        private readonly AsyncOperationRunner importRunner = new();
        private readonly AsyncProgressCoordinator importCoordinator;
        private byte[] lastDecodedFingerprint;
        private TexturePreviewQuickKey? lastDecodedQuickKey;
        private bool previewDirty = true;
        private int previewRequestVersion;
        private bool previewRefreshPending;

        internal readonly record struct TexturePreviewQuickKey(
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

        internal readonly record struct TexturePreviewDecodeResult(
            bool SkippedDecode,
            Bitmap Bitmap,
            byte[] Fingerprint);

        internal static TexturePreviewQuickKey CapturePreviewQuickKey(TextureNative_0015 native)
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

        internal static bool ShouldSchedulePreviewRefresh(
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

        internal static async Task<TexturePreviewDecodeResult> EvaluateAndDecodePreviewAsync(
            TextureNative_0015 native,
            bool hasExistingBitmap,
            byte[] previousFingerprint,
            Func<TextureNative_0015, CancellationToken, Task<Bitmap>> decodeAsync,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(decodeAsync);
            cancellationToken.ThrowIfCancellationRequested();

            byte[] currentFingerprint = ComputeTexturePixelFingerprint(native);
            cancellationToken.ThrowIfCancellationRequested();

            if (hasExistingBitmap && previousFingerprint != null && previousFingerprint.SequenceEqual(currentFingerprint))
                return new TexturePreviewDecodeResult(SkippedDecode: true, Bitmap: null, Fingerprint: currentFingerprint);

            Bitmap bitmap = await decodeAsync(native, cancellationToken).ConfigureAwait(false);
            return new TexturePreviewDecodeResult(SkippedDecode: false, Bitmap: bitmap, Fingerprint: currentFingerprint);
        }

        public InternalTextureEditor(AssetRWTX asset, ArchiveEditor archive) : base(asset, archive)
        {
            InitializeComponent();
            importCoordinator = WinFormsAsyncProgress.CreateCoordinator(this, importRunner);

            propertyGridAsset.SelectedObject = DynamicTypeDescriptor.Create(asset);

            RefreshPropertyGrid();
        }

        public override void RefreshPropertyGrid()
        {
            if (IsDisposed || Disposing)
                return;

            propertyGridAsset.Refresh();

            var native = asset.Native;
            TexturePreviewQuickKey currentQuickKey = CapturePreviewQuickKey(native);
            if (!previewRunner.IsRunning &&
                !ShouldSchedulePreviewRefresh(b != null, lastDecodedFingerprint, lastDecodedQuickKey, currentQuickKey, previewDirty))
            {
                return;
            }

            StartPreviewDecodeAsync(native, currentQuickKey);
        }

        private async void StartPreviewDecodeAsync(TextureNative_0015 native, TexturePreviewQuickKey quickKey)
        {
            if (IsDisposed || Disposing)
                return;

            int requestVersion = ++previewRequestVersion;

            if (previewRunner.IsRunning)
            {
                previewDirty = true;
                previewRefreshPending = true;
                previewRunner.Cancel();
                return;
            }

            previewRefreshPending = false;
            bool hasExistingBitmap = b != null;
            byte[] previousFingerprint = lastDecodedFingerprint;

            try
            {
                TexturePreviewDecodeResult result = await previewRunner.RunAsync(
                    (_, ct) => EvaluateAndDecodePreviewAsync(
                        native,
                        hasExistingBitmap,
                        previousFingerprint,
                        TextureConverter.GetTextureAsBitmapAsync,
                        ct));

                if (result.SkippedDecode)
                {
                    ApplyUnchangedPreviewMetadata(requestVersion, result.Fingerprint, quickKey);
                }
                else
                {
                    ApplyDecodedPreview(result.Bitmap, requestVersion, result.Fingerprint, quickKey);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch
            {
                ClearDecodedPreview(requestVersion);
            }
            finally
            {
                if (previewRefreshPending && !IsDisposed && !Disposing)
                {
                    previewRefreshPending = false;
                    var latestNative = asset.Native;
                    StartPreviewDecodeAsync(latestNative, CapturePreviewQuickKey(latestNative));
                }
            }
        }

        private void ApplyUnchangedPreviewMetadata(int requestVersion, byte[] fingerprint, TexturePreviewQuickKey quickKey)
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                    return;

                try
                {
                    BeginInvoke(new Action(() => ApplyUnchangedPreviewMetadata(requestVersion, fingerprint, quickKey)));
                }
                catch
                {
                }
                return;
            }

            if (requestVersion != previewRequestVersion)
                return;

            lastDecodedFingerprint = fingerprint;
            lastDecodedQuickKey = quickKey;
            previewDirty = false;
        }

        private void ApplyDecodedPreview(Bitmap bitmap, int requestVersion, byte[] fingerprint, TexturePreviewQuickKey quickKey)
        {
            if (IsDisposed || Disposing)
            {
                bitmap?.Dispose();
                return;
            }

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    bitmap?.Dispose();
                    return;
                }

                try
                {
                    BeginInvoke(new Action(() => ApplyDecodedPreview(bitmap, requestVersion, fingerprint, quickKey)));
                }
                catch
                {
                    bitmap?.Dispose();
                }
                return;
            }

            if (requestVersion != previewRequestVersion)
            {
                bitmap?.Dispose();
                return;
            }

            pictureBox1.Image = bitmap;
            b?.Dispose();
            b = bitmap;
            lastDecodedFingerprint = fingerprint;
            lastDecodedQuickKey = quickKey;
            previewDirty = false;

            if (b != null)
            {
                tableLayoutPanel1.RowStyles[1].SizeType = SizeType.Absolute;
                tableLayoutPanel1.RowStyles[1].Height = b.Height + 16;
            }
        }

        private void ClearDecodedPreview(int requestVersion)
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                    return;

                try
                {
                    BeginInvoke(new Action(() => ClearDecodedPreview(requestVersion)));
                }
                catch
                {
                }
                return;
            }

            if (requestVersion != previewRequestVersion)
                return;

            pictureBox1.Image = null;
            b?.Dispose();
            b = null;
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
        }

        internal static byte[] ComputeTexturePixelFingerprint(TextureNative_0015 native)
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

        protected override void OnAssetReplaced()
        {
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
            propertyGridAsset.SelectedObject = DynamicTypeDescriptor.Create(asset);
        }

        private void InternalTextureEditor_FormClosing(object sender, FormClosingEventArgs e)
        {
            previewRefreshPending = false;
            previewRunner.Cancel();
            previewRunner.Dispose();
            importCoordinator.Cancel();
            importCoordinator.Dispose();
            importRunner.Cancel();
            importRunner.Dispose();

            pictureBox1.Image = null;
            b?.Dispose();
            b = null;
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
        }

        private new AssetRWTX asset => (AssetRWTX)base.asset;
        private Bitmap b;

        private void propertyGridAsset_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            asset.InvokePropertyChanged(true);
        }

        internal static byte[] CaptureTextureExportPayload(AssetRWTX currentAsset, string extension, Endianness endianness)
        {
            ArgumentNullException.ThrowIfNull(currentAsset);

            return extension switch
            {
                ".txd" => currentAsset.Serialize(endianness),
                ".rwtex" => CaptureRwtexBytes(currentAsset),
                _ => null
            };
        }

        private static byte[] CaptureRwtexBytes(AssetRWTX currentAsset)
        {
            var native = currentAsset.Native ?? throw new InvalidDataException("Texture asset has no native entry.");
            return native.GetBytes(native.renderWareVersion);
        }

        internal static async Task<AsyncProgressResult<bool>> RunTextureExportAsync(
            AsyncProgressCoordinator coordinator,
            string assetName,
            string fileName,
            byte[] serializedPayload,
            Bitmap bitmapCopy,
            ImageFormat imageFormat,
            Action<Exception> onError = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(coordinator);

            using (bitmapCopy)
            {
                return await coordinator.RunAsync(
                    "Exporting Texture",
                    async (_, ct) =>
                    {
                        ct.ThrowIfCancellationRequested();
                        if (serializedPayload != null)
                            await File.WriteAllBytesAsync(fileName, serializedPayload, ct).ConfigureAwait(false);
                        else if (bitmapCopy != null)
                            bitmapCopy.Save(fileName, imageFormat);
                    },
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                    cancellationToken: cancellationToken,
                    onError: onError);
            }
        }

        private async void buttonExport_Click(object sender, EventArgs e)
        {
            if (importCoordinator.IsRunning)
                return;

            using SaveFileDialog a = new SaveFileDialog()
            {
                Filter = "All supported formats|*.png;*.bmp;*.gif;*.jpeg;*.jpg;*.tiff;*.txd;*.rwtex" +
                "|PNG Files|*.png" +
                "|BMP Files|*.bmp" +
                "|GIF Files|*.gif" +
                "|JPG Files|*.jpeg;*.jpg;" +
                "|TIFF Files|*.tiff" +
                "|TXD Files|*.txd" +
                "|RWTEX Files|*.rwtex" +
                "|All Files|*",

                FileName = Path.ChangeExtension(asset.assetName, ".png")
            };
            if (a.ShowDialog() != DialogResult.OK)
                return;

            string fileName = a.FileName;
            string extension = Path.GetExtension(fileName).ToLower();
            var currentAsset = asset;
            string assetName = currentAsset.assetName;
            var endianness = archiveEditor.archive.Platform.Endianness();
            byte[] serializedPayload = null;
            Bitmap bitmapCopy = null;
            ImageFormat imageFormat = null;

            switch (extension)
            {
                case ".txd":
                case ".rwtex":
                    try
                    {
                        serializedPayload = CaptureTextureExportPayload(currentAsset, extension, endianness);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Unable to export texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    break;
                case ".png":
                case ".bmp":
                case ".gif":
                case ".jpg":
                case ".jpeg":
                case ".tiff":
                    if (b == null)
                    {
                        MessageBox.Show("Unable to export image: texture preview bitmap is not available.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }

                    imageFormat = extension switch
                    {
                        ".png" => ImageFormat.Png,
                        ".bmp" => ImageFormat.Bmp,
                        ".gif" => ImageFormat.Gif,
                        ".jpg" or ".jpeg" => ImageFormat.Jpeg,
                        ".tiff" => ImageFormat.Tiff,
                        _ => ImageFormat.Png
                    };
                    bitmapCopy = new Bitmap(b);
                    break;
                default:
                    MessageBox.Show("Unknown image format", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
            }

            await RunTextureExportAsync(
                importCoordinator,
                assetName,
                fileName,
                serializedPayload,
                bitmapCopy,
                imageFormat,
                onError: ex => MessageBox.Show($"Unable to export texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private async void buttonImport_Click(object sender, EventArgs e)
        {
            if (importCoordinator.IsRunning)
                return;

            using OpenFileDialog a = new OpenFileDialog()
            {
                Filter = ImportTextures.filter
            };

            if (a.ShowDialog(this) != DialogResult.OK)
                return;

            string filePath = a.FileName;
            var game = archiveEditor.archive.Game;
            var platform = archiveEditor.archive.Platform;
            bool flip = checkBoxFlipTextures.Checked;
            bool mipmaps = checkBoxMipmaps.Checked;
            bool compress = checkBoxCompress.Checked;
            bool transFix = checkBoxTransFix.Checked;
            bool isScooby = asset.game == GameVersion.N100F;

            await importCoordinator.RunAsync(
                "Importing Texture",
                async (progress, ct) =>
                {
                    ct.ThrowIfCancellationRequested();

                    byte[] importedData;
                    if (Path.GetExtension(filePath).ToLower().Equals(".rwtex"))
                    {
                        progress.Report(OperationProgress.Indeterminate($"Reading {Path.GetFileName(filePath)}..."));
                        byte[] rawBytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
                        importedData = ReadFileMethods.ExportRenderWareFile(
                            new TextureDictionary_0016(new TextureNative_0015(rawBytes)),
                            currentTextureVersion(game, platform));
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
                            ct).ConfigureAwait(false);
                        importedData = records[0].Data;
                    }

                    if (isScooby)
                    {
                        FixTextureForScooby(ref importedData);
                    }

                    return importedData;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Importing {Path.GetFileName(filePath)}..."),
                onSuccess: data =>
                {
                    if (data != null)
                    {
                        previewDirty = true;
                        asset.ReplaceDictionary(data);
                        asset.InvokePropertyChanged(true);
                    }
                },
                onError: ex => MessageBox.Show($"Unable to import texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private void checkBoxTransFix_CheckedChanged(object sender, EventArgs e)
        {
            if (checkBoxTransFix.Checked)
                checkBoxCompress.Checked = false;
        }

        private void checkBoxCompress_CheckedChanged(object sender, EventArgs e)
        {
            if (checkBoxCompress.Checked)
                checkBoxTransFix.Checked = false;
        }
    }
}
