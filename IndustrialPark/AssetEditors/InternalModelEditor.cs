using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static IndustrialPark.Models.Assimp_IO;

namespace IndustrialPark.ArchiveEditors
{
    public enum PropertyGridRefreshAction
    {
        Skip,
        InvokeOnUiThread,
        RefreshDirect,
    }

    public partial class InternalModelEditor : InternalEditor
    {
        private readonly AsyncOperationRunner operationRunner = new();
        private readonly AsyncProgressCoordinator progressCoordinator;
        private readonly ModelPiptTableController piptController;
        private readonly SingleEntryTableController<EntryLODT> lodtController;
        private readonly ModelCollTableController collController;
        private readonly SingleEntryTableController<EntrySHDW> shdwController;
        private readonly ModelTableSyncCoordinator tableSyncCoordinator;
        private readonly RwAnalyzeWindowController rwAnalyzeController = new();
        private bool atomicsEditorOpen;
        private bool modelImportInProgress;
        private CancellationTokenSource modelImportCts;

        internal RWAnalyze CurrentRwAnalyzeWindow => rwAnalyzeController.CurrentForm;

        public InternalModelEditor(AssetRenderWareModel asset, ArchiveEditor archive) : base (asset, archive)
        {
            InitializeComponent();
            progressCoordinator = Lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(
                this,
                operationRunner,
                isExternalBusy: () => modelImportInProgress));
            Lifecycle.Track(operationRunner);
            Lifecycle.OnConfirmedClose(rwAnalyzeController.Close);
            Lifecycle.OnConfirmedClose(CancelActiveModelImport);
            Func<TableAssetManager> getTableManager = () => archiveEditor?.archive?.TableManager;
            piptController = new ModelPiptTableController(new TableManagerPiptAccess(getTableManager));
            lodtController = new SingleEntryTableController<EntryLODT>(new TableManagerLodtAccess(getTableManager));
            collController = new ModelCollTableController(new TableManagerCollAccess(getTableManager));
            shdwController = new SingleEntryTableController<EntrySHDW>(new TableManagerShdwAccess(getTableManager));

            SetupTexturesBox();
            if (asset.assetType == AssetType.Model)
            {
                SetupPiptBox(0);
                SetupLodtBox();
                SetupCollBox();
                SetupShdwBox();
                SetupCollButton();
                if (archiveEditor?.archive != null)
                    tableSyncCoordinator = Lifecycle.Track(new ModelTableSyncCoordinator(archiveEditor.archive, OnTrackedTableChanged));
                if (AssetFactoryService.TemplateModelAssetID == GetAssetID())
                    checkBoxUseTemplates.Checked = true;
            }
            else
            {
                groupBoxPipeInfo.Enabled = false;
                groupBoxLevelOfDetail.Enabled = false;
                groupBoxCollisionModel.Enabled = false;
                groupBoxShadow.Enabled = false;
                checkBoxUseTemplates.Enabled = false;
            }

            buttonExport.Enabled = ModelExportAndCollisionCoordinator.CanExportModel(asset.IsNativeData, archiveEditor?.archive?.Platform ?? assetHost.Platform);
        }

        internal static PropertyGridRefreshAction EvaluateRefreshAction(
            bool isDisposed,
            bool disposing,
            bool isHandleCreated,
            bool invokeRequired) =>
            UiThreadMarshaler.Evaluate(
                isDisposed,
                disposing,
                isHandleCreated,
                invokeRequired,
                requireHandleForDirect: true) switch
            {
                UiMarshalAction.InvokeOnUiThread => PropertyGridRefreshAction.InvokeOnUiThread,
                UiMarshalAction.RunDirect => PropertyGridRefreshAction.RefreshDirect,
                _ => PropertyGridRefreshAction.Skip,
            };

        public override void RefreshPropertyGrid()
        {
            MarshalToUiThread(() =>
            {
                if (!IsHandleCreated)
                    return;

                if (asset.assetType == AssetType.Model)
                    ReloadAllTableBoxes();

                RefreshGridIfAlive(propertyGridCollision);
                RefreshGridIfAlive(propertyGridPipeInfo);
                RefreshGridIfAlive(propertyGridShadow);
                RefreshGridIfAlive(propertyGridLevelOfDetail);
            });
        }

        private void InternalAssetEditor_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.Cancel)
                return;

            var model = Program.Renderer?.Assets?.GetModelFromRenderingDictionary(asset.assetID);
            if (model != null)
                model.highlightAtomic = -1;
        }

        private new AssetRenderWareModel asset => (AssetRenderWareModel)base.asset;

        protected override void OnAssetReplaced()
        {
            CancelActiveModelImport();
            SetupTexturesBox();
            RefreshAtomicsBoxIfOpen();
            if (asset.assetType == AssetType.Model)
            {
                RefreshPiptBox();
                SetupLodtBox();
                SetupCollBox();
                SetupShdwBox();
                SetupCollButton();
            }
            buttonExport.Enabled = ModelExportAndCollisionCoordinator.CanExportModel(asset.IsNativeData, archiveEditor?.archive?.Platform ?? assetHost.Platform);
            RefreshRwAnalyzeIfOpen();
        }

        internal Task<AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)>> RunModelTransformAsync(
            string title,
            string statusMessage,
            Func<IProgress<OperationProgress>, CancellationToken, Task<(byte[] Data, RWVersion RenderWareVersion)>> transformAsync,
            Action<(byte[] Data, RWVersion RenderWareVersion)> onAfterApply = null,
            Action<Exception> onError = null) =>
            RunAssetGuardedAsync(
                progressCoordinator,
                title,
                transformAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate(statusMessage),
                onSuccess: result =>
                {
                    asset.Data = result.Data;
                    onAfterApply?.Invoke(result);
                    RefreshRwAnalyzeIfOpen();
                    asset.InvokePropertyChanged(true);
                },
                onError: onError);

        private Task<AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)>> RunModelTransformWorkAsync(
            ModelTransformWorkItem workItem,
            Action<(byte[] Data, RWVersion RenderWareVersion)> onAfterApply = null) =>
            RunModelTransformAsync(
                workItem.Title,
                workItem.StatusMessage,
                workItem.WorkAsync,
                onAfterApply: onAfterApply,
                onError: ex => MessageBox.Show($"{workItem.ErrorPrefix}: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));

        private async void buttonApplyVertexColors_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            var (color, operation) = ApplyVertexColors.GetColor();
            if (!color.HasValue || !ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            await RunModelTransformWorkAsync(ModelEditorWorkflowCoordinator.CreateVertexColorTransformWork(asset, color.Value, operation));
        }

        private async void buttonApplyRotation_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            var factor = ApplyScale.GetVector(true);
            if (!factor.HasValue || !ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            await RunModelTransformWorkAsync(ModelEditorWorkflowCoordinator.CreateRotationTransformWork(asset, factor.Value));
        }

        private async void buttonApplyScale_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            var factor = ApplyScale.GetVector(false);
            if (!factor.HasValue || !ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            await RunModelTransformWorkAsync(ModelEditorWorkflowCoordinator.CreateScaleTransformWork(asset, factor.Value));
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
            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive is not Archive importArchive)
                return;

            long generation = AssetGeneration;
            AssetHost expectedHost = assetHost;
            GameVersion game = importArchive.Game;
            Platform platform = importArchive.Platform;
            AssetType assetType = asset.assetType;

            await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
                isBusy: () => progressCoordinator.IsRunning,
                setBusy: busy =>
                {
                    modelImportInProgress = busy;
                    if (!Lifecycle.IsClosed && !IsDisposed)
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
                            canShowUi: () => IsAssetCurrent(generation, expectedHost));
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
                    RefreshRwAnalyzeIfOpen();
                },
                onError: ex => MessageBox.Show($"Unable to import model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                isDisposed: () => Lifecycle.IsClosed || IsDisposed,
                canApply: () => IsAssetCurrent(generation, expectedHost));
        }

        private async void buttonExport_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            (bool ok, ExportFormatDescription format, string textureExtension) = ChooseTarget.GetTarget();

            if (!ok || Lifecycle.IsClosed || IsDisposed)
                return;

            using SaveFileDialog a = new SaveFileDialog()
            {
                FileName = asset.assetName,
                Filter = ModelExportAndCollisionCoordinator.BuildExportDialogFilter(format),
            };

            if (a.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed)
                return;

            string fileName = a.FileName;
            string assetName = asset.assetName;
            byte[] assetData = asset.Data?.ToArray();
            AssetType assetType = asset.assetType;
            bool exportTextures = checkBoxExportTextures.Checked;
            TextureArchiveReferenceSnapshot archiveTextures =
                ModelEditorWorkflowCoordinator.CaptureExportTextureSnapshot(exportTextures, archiveEditor?.archive);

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
                warnings => MessageBox.Show(string.Join("\n", warnings), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning),
                ex => MessageBox.Show($"Unable to export model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        internal Task<AsyncProgressResult<IReadOnlyList<string>>> RunExportModelAsync(
            string assetName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<IReadOnlyList<string>>> exportAsync,
            Action<IReadOnlyList<string>> onWarnings,
            Action<Exception> onError) =>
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
                onError: onError);

        private async void buttonMaterialEditor_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            if (!ModelEditorWorkflowCoordinator.TryReadValidatedMaterials(asset, out var currentMaterials, out var readError))
            {
                MessageBox.Show($"Unable to read model materials: {readError.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var materials = MaterialEffectEditor.GetMaterials(currentMaterials);
            if (materials == null || !ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            await RunModelTransformWorkAsync(
                ModelEditorWorkflowCoordinator.CreateMaterialsTransformWork(asset, materials),
                onAfterApply: _ => SetupTexturesBox());
        }

        private void checkBoxUseTemplates_CheckedChanged(object sender, EventArgs e)
        {
            if (checkBoxUseTemplates.Checked)
            {
                Program.EditorManager?.ClearModelTemplateFocus(this);
                AssetFactoryService.TemplateModelAssetID = GetAssetID();
            }
            else if (AssetFactoryService.TemplateModelAssetID == GetAssetID())
            {
                AssetFactoryService.TemplateModelAssetID = 0;
            }
        }

        public void ClearModelTemplateFocus()
        {
            checkBoxUseTemplates.Checked = false;
        }

        private void SetupCollButton()
        {
            var states = ModelExportAndCollisionCoordinator.GetCollisionButtonStates(asset.IsNativeData, asset.HasCollisionPLG);
            buildCollTreeButton.Enabled = states.BuildEnabled;
            removeCollPlgButton.Enabled = states.RemoveEnabled;
        }

        private async void buildCollTreeButton_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            byte[] originalData = asset.Data?.ToArray();
            string assetName = asset.assetName;
            GameVersion game = asset.game;
            bool isNative = asset.IsNativeData;

            await RunBuildCollisionTreeAsync(
                assetName,
                (_, ct) => ModelExportAndCollisionCoordinator.BuildCollisionTreeAsync(originalData, game, isNative, ct),
                ex => MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation));
        }

        internal Task<AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)>> RunBuildCollisionTreeAsync(
            string assetName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<(byte[] Data, RWVersion RenderWareVersion)>> buildAsync,
            Action<Exception> onError) =>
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
                onError: onError);

        private async void removeCollPlgButton_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            await RunModelTransformWorkAsync(
                ModelEditorWorkflowCoordinator.CreateRemoveCollisionTreeWork(asset),
                onAfterApply: _ => SetupCollButton());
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
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning || archiveEditor?.archive == null)
                return;

            using OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = GetImportFilter(),
            };

            if (openFile.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive is not Archive importArchive)
                return;

            string fileName = openFile.FileName;
            RWVersion rwVersion = asset.RenderWareVersion;

            await RunImportCollisionModelAsync(
                importArchive,
                Path.GetFileName(fileName),
                (_, ct) => ModelExportAndCollisionCoordinator.ConvertCollisionModelAsync(fileName, rwVersion, ct),
                ex => MessageBox.Show($"Unable to import collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        internal Task<AsyncProgressResult<byte[]>> RunImportCollisionModelAsync(
            Archive importArchive,
            string displayName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> convertAsync,
            Action<Exception> onError) =>
            RunAssetGuardedAsync(
                progressCoordinator,
                "Importing Collision Model",
                convertAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Converting {displayName}..."),
                onSuccess: collBytes => ApplyImportedCollisionBytes(collBytes),
                onError: onError,
                expectedArchive: importArchive);

        private void numericHighlightAtomic_ValueChanged(object sender, EventArgs e)
        {
            var model = Program.Renderer?.Assets?.GetModelFromRenderingDictionary(asset.assetID);
            if (model != null)
                model.highlightAtomic = (int)numericHighlightAtomic.Value;
        }

        private void numericHighlightMaterial_ValueChanged(object sender, EventArgs e)
        {
            numericHighlightAtomic.Value = -1;
        }

        private void RefreshRwAnalyzeIfOpen() =>
            rwAnalyzeController.RefreshIfOpen(() => asset.ModelAsRWSections);

        private void buttonRWanalyze_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                return;

            try
            {
                var (sections, _) = AssetRenderWareModel.ReadValidatedRenderWareSections(asset.Data);
                rwAnalyzeController.Open(sections, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to analyze RenderWare model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void buttonEditHeader_Click(object sender, EventArgs e)
        {
            TryEditHeader(
                assetHost,
                host => archiveEditor?.archive != null ? archiveEditor.EditHeader(host) : null,
                newHost => Program.EditorManager?.OpenAssetEditor(newHost, MousePosition));
        }
    }
}
