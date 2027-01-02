using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Models;
using RenderWareFile;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.ArchiveEditors.Dialogs;
using static IndustrialPark.Models.Assimp_IO;

namespace IndustrialPark.AssetEditors
{
    public partial class InternalModelEditor
    {
        internal void UpdateExportButtonState()
        {
            buttonExport.Enabled = ModelExportAndCollisionCoordinator.CanExportModel(
                asset.IsNativeData,
                archiveEditor?.archive?.Platform ?? assetHost.Platform);
        }

        private void CancelActiveModelImport()
        {
            var cts = modelImportCts;
            if (cts == null)
                return;

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async void buttonImport_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost,
                    archiveEditor?.archive,
                    requireArchive: true))
                return;

            EditorModalContext context = CaptureModalContext();
            if (context.ExpectedArchive is not Archive importArchive)
                return;

            GameVersion game = importArchive.Game;
            Platform platform = importArchive.Platform;
            AssetType assetType = asset.assetType;

            await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
                isBusy: () => progressCoordinator.IsRunning,
                setBusy: busy =>
                {
                    modelImportInProgress = busy;
                    if (!Lifecycle.IsClosed && !IsDisposed && !Disposing)
                        Enabled = !busy;
                },
                acquireModelAsync: async () =>
                {
                    var importCts = new CancellationTokenSource();
                    modelImportCts = importCts;
                    try
                    {
                        return await ImportModel.GetSingleModelAsync(
                            game,
                            platform,
                            assetType,
                            this,
                            importCts.Token,
                            canShowUi: () => IsAssetCurrent(context.Generation, context.ExpectedHost) && IsForArchive(context.ExpectedArchive));
                    }
                    finally
                    {
                        if (ReferenceEquals(modelImportCts, importCts))
                            modelImportCts = null;
                        importCts.Dispose();
                    }
                },
                applyModel: newModel =>
                {
                    asset.Data = newModel;
                    asset.InvokePropertyChanged(true);
                    SetupTexturesBox();
                    RefreshAtomicsBoxIfOpen();
                    SetupCollButton();
                    UpdateExportButtonState();
                    RefreshRwAnalyzeIfOpen();
                },
                onError: ex => MessageBox.Show(this, $"Unable to import model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                isDisposed: () => Lifecycle.IsClosed || IsDisposed || Disposing,
                canApply: () => IsAssetCurrent(context.Generation, context.ExpectedHost) && IsForArchive(context.ExpectedArchive));
        }

        private async void buttonExport_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();

            (bool ok, ExportFormatDescription format, string textureExtension) = ChooseTarget.GetTarget(this);

            if (!ok || !CanContinueModalAction(context, requireArchive: context.ExpectedArchive != null))
                return;

            using SaveFileDialog a = new SaveFileDialog()
            {
                FileName = asset.assetName,
                Filter = ModelExportAndCollisionCoordinator.BuildExportDialogFilter(format),
            };

            if (ShowModalDialog(a) != DialogResult.OK)
                return;

            if (!CanContinueModalAction(context, requireArchive: context.ExpectedArchive != null))
                return;

            string fileName = a.FileName;
            string assetName = asset.assetName;
            byte[] assetData = asset.Data?.ToArray();
            AssetType assetType = asset.assetType;
            bool exportTextures = checkBoxExportTextures.Checked;
            TextureArchiveReferenceSnapshot archiveTextures =
                ModelEditorWorkflowCoordinator.CaptureExportTextureSnapshot(exportTextures, context.ExpectedArchive);

            await RunExportModelAsync(
                assetName,
                (p, ct) => ModelExportAndCollisionCoordinator.ExportModelWithArchiveTexturesAsync(
                    fileName,
                    assetData,
                    assetType,
                    format,
                    textureExtension,
                    allowBspToObj: true,
                    archiveTextures: archiveTextures,
                    progress: p,
                    cancellationToken: ct),
                warnings => MessageBox.Show(this, string.Join("\n", warnings), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning),
                ex => MessageBox.Show(this, $"Unable to export model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                modalContext: context);
        }

        internal Task<AsyncProgressResult<IReadOnlyList<string>>> RunExportModelAsync(
            string assetName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<IReadOnlyList<string>>> exportAsync,
            Action<IReadOnlyList<string>> onWarnings,
            Action<Exception> onError,
            EditorModalContext? modalContext = null) =>
            RunAssetGuardedAsync(
                progressCoordinator,
                "Exporting Model",
                exportAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                onSuccess: warnings =>
                {
                    if (warnings != null && warnings.Count > 0)
                        onWarnings?.Invoke(warnings);
                },
                onError: onError,
                modalContext: modalContext);

        private void SetupCollButton()
        {
            var states = ModelExportAndCollisionCoordinator.GetCollisionButtonStates(asset.IsNativeData, asset.HasCollisionPLG);
            buildCollTreeButton.Enabled = states.BuildEnabled;
            removeCollPlgButton.Enabled = states.RemoveEnabled;
        }

        private async void buildCollTreeButton_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();
            byte[] originalData = asset.Data?.ToArray();
            string assetName = asset.assetName;
            GameVersion game = asset.game;
            bool isNative = asset.IsNativeData;

            await RunBuildCollisionTreeAsync(
                assetName,
                (_, ct) => ModelExportAndCollisionCoordinator.BuildCollisionTreeAsync(originalData, game, isNative, ct),
                ex => MessageBox.Show(this, ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation),
                modalContext: context);
        }

        internal Task<AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)>> RunBuildCollisionTreeAsync(
            string assetName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<(byte[] Data, RWVersion RenderWareVersion)>> buildAsync,
            Action<Exception> onError,
            EditorModalContext? modalContext = null) =>
            RunAssetGuardedAsync(
                progressCoordinator,
                "Building Collision Tree",
                buildAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Building collision tree for {assetName}..."),
                onSuccess: result =>
                {
                    asset.Data = result.Data;
                    SetupCollButton();
                    RefreshRwAnalyzeIfOpen();
                    asset.InvokePropertyChanged(true);
                },
                onError: onError,
                modalContext: modalContext);

        private async void removeCollPlgButton_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();
            await RunModelTransformWorkAsync(
                ModelEditorWorkflowCoordinator.CreateRemoveCollisionTreeWork(asset),
                onAfterApply: _ => SetupCollButton(),
                modalContext: context);
        }

        internal bool ApplyImportedCollisionBytes(byte[] collBytes) =>
            ModelEditorWorkflowCoordinator.ApplyImportedCollisionBytes(
                archiveEditor?.archive,
                asset,
                collController,
                collBytes,
                beginTransactionScope: () => archiveEditor.BeginTransactionScope(),
                suppressCollisionTableSync: () => SuppressTableSync(AssetType.CollisionTable),
                applyCollViewState: ApplyCollViewState,
                onCollisionApplied: () =>
                {
                    SetupCollButton();
                    RefreshRwAnalyzeIfOpen();
                    archiveEditor.PopulateAssetListAndComboBox();
                });

        private async void buttonImportColl_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost,
                    archiveEditor?.archive,
                    requireArchive: true))
                return;

            EditorModalContext context = CaptureModalContext();

            using OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = GetImportFilter(),
            };

            if (ShowModalDialog(openFile) != DialogResult.OK)
                return;

            if (!CanContinueModalAction(context, requireArchive: true) || context.ExpectedArchive is not Archive importArchive)
                return;

            string fileName = openFile.FileName;
            RWVersion rwVersion = asset.RenderWareVersion;

            await RunImportCollisionModelAsync(
                importArchive,
                Path.GetFileName(fileName),
                (_, ct) => ModelExportAndCollisionCoordinator.ConvertCollisionModelAsync(fileName, rwVersion, ct),
                ex => MessageBox.Show(this, $"Unable to import collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                modalContext: context);
        }

        internal Task<AsyncProgressResult<byte[]>> RunImportCollisionModelAsync(
            Archive importArchive,
            string displayName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> convertAsync,
            Action<Exception> onError,
            EditorModalContext? modalContext = null) =>
            RunAssetGuardedAsync(
                progressCoordinator,
                "Importing Collision Model",
                convertAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Converting {displayName}..."),
                onSuccess: collBytes => ApplyImportedCollisionBytes(collBytes),
                onError: onError,
                expectedArchive: importArchive,
                modalContext: modalContext);
    }
}
