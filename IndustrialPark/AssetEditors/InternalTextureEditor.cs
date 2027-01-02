using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using RenderWareFile.Sections;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialPark.AssetEditors
{
    public partial class InternalTextureEditor : InternalEditor
    {
        private readonly AsyncOperationRunner importRunner = new();
        private readonly AsyncProgressCoordinator importCoordinator;
        private readonly TexturePreviewController previewController;

        internal sealed class AssetRwtxEditorSource(AssetRWTX asset, ArchiveEditor archiveEditor) : ITextureEditorAssetSource
        {
            private readonly AssetRWTX asset = asset ?? throw new ArgumentNullException(nameof(asset));

            private Archive RequireArchive() =>
                archiveEditor?.archive ?? throw new InvalidOperationException("Texture archive is no longer available.");

            public string AssetName => asset.assetName;
            public GameVersion Game => RequireArchive().Game;
            public Platform Platform => RequireArchive().Platform;
            public Endianness Endianness => RequireArchive().Platform.Endianness();
            public TextureNative_0015 Native => asset.Native;
            public byte[] Serialize(Endianness endianness) => asset.Serialize(endianness);
            public void ReplaceDictionary(byte[] data) => asset.ReplaceDictionary(data);
        }

        public InternalTextureEditor(AssetRWTX asset, ArchiveEditor archive)
            : this(asset, archive, progressDialogFactory: null)
        {
        }

        internal InternalTextureEditor(AssetRWTX asset, ArchiveEditor archive, IProgressDialogFactory progressDialogFactory) : base(asset, archive)
        {
            InitializeComponent();
            previewController = Lifecycle.Track(new TexturePreviewController(
                isClosed: () => Lifecycle.IsClosed,
                isDisposed: () => IsDisposed,
                isDisposing: () => Disposing,
                getLatestNative: () => this.asset?.Native,
                postToUi: action => UiThreadMarshaler.Post(this, action),
                applyPreviewImage: bitmap =>
                {
                    pictureBox1.Image = bitmap;
                    if (bitmap != null)
                    {
                        tableLayoutPanel1.RowStyles[1].SizeType = SizeType.Absolute;
                        tableLayoutPanel1.RowStyles[1].Height = bitmap.Height + 16;
                    }
                },
                clearPreviewImage: () => pictureBox1.Image = null));
            importCoordinator = Lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(this, importRunner, dialogFactory: progressDialogFactory));
            Lifecycle.Track(importRunner);
            Lifecycle.OnConfirmedClose(previewController.HandleClose);

            propertyGridAsset.SelectedObject = DynamicTypeDescriptor.Create(asset);

            RefreshPropertyGrid();
        }

        private ITextureEditorAssetSource CreateAssetSource() => new AssetRwtxEditorSource(asset, archiveEditor);

        public override void RefreshPropertyGrid()
        {
            if (!TextureEditorCoordinator.CanStartPreviewDecode(Lifecycle.IsClosed, IsDisposed, Disposing))
                return;

            MarshalToUiThread(() =>
            {
                if (!TextureEditorCoordinator.CanStartPreviewDecode(Lifecycle.IsClosed, IsDisposed, Disposing))
                    return;

                propertyGridAsset.Refresh();
                _ = previewController.RequestRefreshAsync();
            });
        }

        protected override void OnAssetReplaced()
        {
            previewController.Invalidate();
            propertyGridAsset.SelectedObject = DynamicTypeDescriptor.Create(asset);
        }

        private new AssetRWTX asset => (AssetRWTX)base.asset;

        protected internal override bool IsModalActionBusy => importCoordinator?.IsRunning ?? false;

        private void propertyGridAsset_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            asset.InvokePropertyChanged(true);
        }

        private async void buttonExport_Click(object sender, EventArgs e)
        {
            if (!InternalEditorActionHelper.CanStartModalAction(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    IsModalActionBusy,
                    assetHost,
                    archiveEditor?.archive,
                    requireArchive: true))
                return;

            EditorModalContext context = CaptureModalContext();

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
            if (ShowModalDialog(a) != DialogResult.OK)
                return;

            if (!CanContinueModalAction(context, requireArchive: true))
                return;

            string fileName = a.FileName;
            string extension = Path.GetExtension(fileName).ToLowerInvariant();
            ITextureEditorAssetSource source = CreateAssetSource();
            string assetName = source.AssetName;
            byte[] serializedPayload = null;
            Bitmap bitmapCopy = null;
            byte[] nativeSnapshotBytes = null;
            ImageFormat imageFormat = null;

            if (extension is ".txd" or ".rwtex")
            {
                try
                {
                    serializedPayload = TextureEditorCoordinator.CaptureTextureExportPayload(source, extension);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"Unable to export texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }
            else
            {
                imageFormat = TextureEditorCoordinator.ResolveImageFormat(extension);
                if (imageFormat == null)
                {
                    MessageBox.Show(this, "Unknown image format", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                TextureNative_0015 native = source.Native;
                if (!previewController.TryCloneForExport(native, out bitmapCopy, out Exception cloneError))
                {
                    if (cloneError != null)
                    {
                        if (!Lifecycle.IsClosed && !IsDisposed && !Disposing)
                            MessageBox.Show(this, $"Unable to export texture: {cloneError.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }

                    try
                    {
                        nativeSnapshotBytes = TextureEditorCoordinator.CaptureTextureNativeBytes(native)
                            ?? throw new InvalidDataException("Texture asset has no native entry.");
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, $"Unable to export texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                }
            }

            await RunExportTextureAsync(
                assetName,
                fileName,
                serializedPayload,
                bitmapCopy,
                imageFormat,
                ex => MessageBox.Show(this, $"Unable to export texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                nativeSnapshotBytes: nativeSnapshotBytes,
                modalContext: context);
        }

        internal async Task<AsyncProgressResult<bool>> RunExportTextureAsync(
            string assetName,
            string fileName,
            byte[] serializedPayload,
            Bitmap bitmapCopy,
            ImageFormat imageFormat,
            Action<Exception> onError,
            TextureNative_0015 nativeSnapshot = null,
            Func<TextureNative_0015, CancellationToken, Task<Bitmap>> decodeAsync = null,
            CancellationToken cancellationToken = default,
            byte[] nativeSnapshotBytes = null,
            Func<IProgress<OperationProgress>, CancellationToken, Task> exportWorkAsync = null,
            EditorModalContext? modalContext = null)
        {
            using (bitmapCopy)
            {
                return await RunAssetGuardedAsync(
                    importCoordinator,
                    "Exporting Texture",
                    exportWorkAsync ?? ((_, ct) => TextureEditorCoordinator.ExportTextureAsync(
                        fileName,
                        serializedPayload,
                        bitmapCopy,
                        imageFormat,
                        nativeSnapshot,
                        decodeAsync,
                        ct,
                        nativeSnapshotBytes)),
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                    cancellationToken: cancellationToken,
                    onError: onError,
                    modalContext: modalContext);
            }
        }

        private async void buttonImport_Click(object sender, EventArgs e)
        {
            if (!InternalEditorActionHelper.CanStartModalAction(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    IsModalActionBusy,
                    assetHost,
                    archiveEditor?.archive,
                    requireArchive: true))
                return;

            EditorModalContext context = CaptureModalContext();

            using OpenFileDialog a = new OpenFileDialog()
            {
                Filter = ImportTextures.filter
            };

            if (ShowModalDialog(a) != DialogResult.OK)
                return;

            if (!CanContinueModalAction(context, requireArchive: true))
                return;

            Archive importArchive = context.ExpectedArchive;
            string filePath = a.FileName;
            ITextureEditorAssetSource source = CreateAssetSource();
            var game = source.Game;
            var platform = source.Platform;
            bool flip = checkBoxFlipTextures.Checked;
            bool mipmaps = checkBoxMipmaps.Checked;
            bool compress = checkBoxCompress.Checked;
            bool transFix = checkBoxTransFix.Checked;
            bool isScooby = asset.game == GameVersion.N100F;

            await RunImportTextureAsync(
                importArchive,
                Path.GetFileName(filePath),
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
                ex => MessageBox.Show(this, $"Unable to import texture: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                source,
                modalContext: context);
        }

        internal Task<AsyncProgressResult<byte[]>> RunImportTextureAsync(
            Archive importArchive,
            string displayName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> importAsync,
            Action<Exception> onError,
            ITextureEditorAssetSource source = null,
            EditorModalContext? modalContext = null)
        {
            ITextureEditorAssetSource targetSource = source ?? CreateAssetSource();
            return RunAssetGuardedAsync(
                importCoordinator,
                "Importing Texture",
                importAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Importing {displayName}..."),
                onSuccess: data =>
                {
                    if (data != null)
                    {
                        previewController.Invalidate();
                        targetSource.ReplaceDictionary(data);
                        asset.InvokePropertyChanged(true);
                    }
                },
                onError: onError,
                expectedArchive: importArchive,
                modalContext: modalContext);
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
