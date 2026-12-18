using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using RenderWareFile.Sections;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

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

        private sealed class AssetRwtxEditorSource(AssetRWTX asset, ArchiveEditor archiveEditor) : ITextureEditorAssetSource
        {
            public string AssetName => asset.assetName;
            public GameVersion Game => archiveEditor.archive.Game;
            public Platform Platform => archiveEditor.archive.Platform;
            public Endianness Endianness => archiveEditor.archive.Platform.Endianness();
            public TextureNative_0015 Native => asset.Native;
            public byte[] Serialize(Endianness endianness) => asset.Serialize(endianness);
            public void ReplaceDictionary(byte[] data) => asset.ReplaceDictionary(data);
        }

        public InternalTextureEditor(AssetRWTX asset, ArchiveEditor archive) : base(asset, archive)
        {
            InitializeComponent();
            importCoordinator = Lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(this, importRunner));
            Lifecycle.Track(previewRunner);
            Lifecycle.Track(importRunner);
            Lifecycle.OnConfirmedClose(() =>
            {
                previewRefreshPending = false;
                pictureBox1.Image = null;
                b?.Dispose();
                b = null;
                lastDecodedFingerprint = null;
                lastDecodedQuickKey = null;
            });

            propertyGridAsset.SelectedObject = DynamicTypeDescriptor.Create(asset);

            RefreshPropertyGrid();
        }

        private ITextureEditorAssetSource CreateAssetSource() => new AssetRwtxEditorSource(asset, archiveEditor);

        public override void RefreshPropertyGrid()
        {
            MarshalToUiThread(() =>
            {
                propertyGridAsset.Refresh();

                var native = asset.Native;
                TexturePreviewQuickKey currentQuickKey = TextureEditorCoordinator.CapturePreviewQuickKey(native);
                if (!previewRunner.IsRunning &&
                    !TextureEditorCoordinator.ShouldSchedulePreviewRefresh(
                        b != null,
                        lastDecodedFingerprint,
                        lastDecodedQuickKey,
                        currentQuickKey,
                        previewDirty))
                {
                    return;
                }

                StartPreviewDecodeAsync(native, currentQuickKey);
            });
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
                TextureNative_0015 nativeSnapshot = TextureEditorCoordinator.CaptureTextureNativeSnapshot(native);
                TexturePreviewDecodeResult result = await previewRunner.RunAsync(
                    (_, ct) => TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                        nativeSnapshot,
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
                    StartPreviewDecodeAsync(latestNative, TextureEditorCoordinator.CapturePreviewQuickKey(latestNative));
                }
            }
        }

        private void ApplyUnchangedPreviewMetadata(int requestVersion, byte[] fingerprint, TexturePreviewQuickKey quickKey)
        {
            MarshalToUiThread(() =>
            {
                if (requestVersion != previewRequestVersion)
                    return;

                lastDecodedFingerprint = fingerprint;
                lastDecodedQuickKey = quickKey;
                previewDirty = false;
            });
        }

        private void ApplyDecodedPreview(Bitmap bitmap, int requestVersion, byte[] fingerprint, TexturePreviewQuickKey quickKey)
        {
            bool posted = UiThreadMarshaler.Post(this, () =>
            {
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
            });

            if (!posted)
                bitmap?.Dispose();
        }

        private void ClearDecodedPreview(int requestVersion)
        {
            MarshalToUiThread(() =>
            {
                if (requestVersion != previewRequestVersion)
                    return;

                pictureBox1.Image = null;
                b?.Dispose();
                b = null;
                lastDecodedFingerprint = null;
                lastDecodedQuickKey = null;
                previewDirty = true;
            });
        }

        protected override void OnAssetReplaced()
        {
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
            propertyGridAsset.SelectedObject = DynamicTypeDescriptor.Create(asset);
        }

        private new AssetRWTX asset => (AssetRWTX)base.asset;
        private Bitmap b;

        private void propertyGridAsset_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            asset.InvokePropertyChanged(true);
        }

        private async void buttonExport_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || importCoordinator.IsRunning)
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
            if (a.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed)
                return;

            string fileName = a.FileName;
            string extension = Path.GetExtension(fileName).ToLowerInvariant();
            ITextureEditorAssetSource source = CreateAssetSource();
            string assetName = source.AssetName;
            byte[] serializedPayload = null;
            Bitmap bitmapCopy = null;
            TextureNative_0015 nativeSnapshot = null;
            ImageFormat imageFormat = null;

            if (extension is ".txd" or ".rwtex")
            {
                try
                {
                    serializedPayload = TextureEditorCoordinator.CaptureTextureExportPayload(source, extension);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Unable to export texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }
            else
            {
                imageFormat = TextureEditorCoordinator.ResolveImageFormat(extension);
                if (imageFormat == null)
                {
                    MessageBox.Show("Unknown image format", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (b != null)
                {
                    bitmapCopy = new Bitmap(b);
                }
                else
                {
                    try
                    {
                        nativeSnapshot = TextureEditorCoordinator.CaptureTextureNativeSnapshot(source.Native)
                            ?? throw new InvalidDataException("Texture asset has no native entry.");
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Unable to export texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                }
            }

            await TextureEditorCoordinator.RunTextureExportAsync(
                importCoordinator,
                assetName,
                fileName,
                serializedPayload,
                bitmapCopy,
                imageFormat,
                nativeSnapshot: nativeSnapshot,
                onError: ex => MessageBox.Show($"Unable to export texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private async void buttonImport_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || importCoordinator.IsRunning)
                return;

            using OpenFileDialog a = new OpenFileDialog()
            {
                Filter = ImportTextures.filter
            };

            if (a.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive == null)
                return;

            string filePath = a.FileName;
            long generation = AssetGeneration;
            AssetHost expectedHost = assetHost;
            ITextureEditorAssetSource source = CreateAssetSource();
            var game = source.Game;
            var platform = source.Platform;
            bool flip = checkBoxFlipTextures.Checked;
            bool mipmaps = checkBoxMipmaps.Checked;
            bool compress = checkBoxCompress.Checked;
            bool transFix = checkBoxTransFix.Checked;
            bool isScooby = asset.game == GameVersion.N100F;

            await importCoordinator.RunAsync(
                "Importing Texture",
                (progress, ct) => TextureEditorCoordinator.ImportTextureAsync(
                    filePath,
                    game,
                    platform,
                    flip,
                    mipmaps,
                    compress,
                    transFix,
                    isScooby,
                    progress,
                    ct),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Importing {Path.GetFileName(filePath)}..."),
                onSuccess: data =>
                {
                    if (!IsAssetCurrent(generation, expectedHost))
                        return;

                    if (data != null)
                    {
                        previewDirty = true;
                        source.ReplaceDictionary(data);
                        asset.InvokePropertyChanged(true);
                    }
                },
                onError: ex =>
                {
                    if (IsAssetCurrent(generation, expectedHost))
                        MessageBox.Show($"Unable to import texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
        }

        private void checkBoxTransFix_CheckedChanged(object sender, EventArgs e)
        {
            var flags = ImportTexturesCoordinator.ReconcileCompressionFlags(
                checkBoxTransFix.Checked,
                checkBoxCompress.Checked,
                transFixChanged: true);
            checkBoxCompress.Checked = flags.Compress;
        }

        private void checkBoxCompress_CheckedChanged(object sender, EventArgs e)
        {
            var flags = ImportTexturesCoordinator.ReconcileCompressionFlags(
                checkBoxTransFix.Checked,
                checkBoxCompress.Checked,
                transFixChanged: false);
            checkBoxTransFix.Checked = flags.TransFix;
        }
    }
}
