using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using RenderWareFile;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.ArchiveEditors.Dialogs;
using IndustrialPark.Rendering;

namespace IndustrialPark.AssetEditors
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
        private uint highlightedAssetId;
        private bool suppressHighlightValueChanged;

        internal RWAnalyze CurrentRwAnalyzeWindow => rwAnalyzeController.CurrentForm;

        public InternalModelEditor(AssetRenderWareModel asset, ArchiveEditor archive) : base (asset, archive)
        {
            InitializeComponent();
            highlightedAssetId = asset.assetID;
            progressCoordinator = Lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(
                this,
                operationRunner,
                isExternalBusy: () => modelImportInProgress));
            Lifecycle.Track(operationRunner);
            Lifecycle.OnConfirmedClose(rwAnalyzeController.Close);
            Lifecycle.OnConfirmedClose(CancelActiveModelImport);
            Lifecycle.OnConfirmedClose(() => ClearAtomicHighlight(highlightedAssetId));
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

            UpdateExportButtonState();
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
                if (Lifecycle.IsClosed || IsDisposed || !IsHandleCreated)
                    return;

                if (asset.assetType == AssetType.Model)
                    ReloadAllTableBoxes();

                if (ModelEditorWorkflowCoordinator.CanStartEditorAction(
                        Lifecycle.IsClosed,
                        IsDisposed,
                        Disposing,
                        progressCoordinator?.IsRunning ?? false,
                        assetHost))
                {
                    RefreshAtomicsBoxIfOpen();
                }

                RefreshGridIfAlive(propertyGridCollision);
                RefreshGridIfAlive(propertyGridPipeInfo);
                RefreshGridIfAlive(propertyGridShadow);
                RefreshGridIfAlive(propertyGridLevelOfDetail);
            });
        }

        private bool CanStartEditorAction(bool requireArchive = false) =>
            ModelEditorWorkflowCoordinator.CanStartEditorAction(
                Lifecycle.IsClosed,
                IsDisposed,
                Disposing,
                progressCoordinator?.IsRunning ?? false,
                assetHost,
                archiveEditor?.archive,
                requireArchive);

        private static RenderWareModelFile ResolveRenderedModel(uint assetId) =>
            Program.Renderer?.Assets?.GetModelFromRenderingDictionary(assetId);

        private static void ClearAtomicHighlight(uint assetId) =>
            ModelEditorWorkflowCoordinator.ClearAtomicHighlight(assetId, ResolveRenderedModel);

        private void ResetNumericHighlightAtomicControl()
        {
            if (numericHighlightAtomic != null &&
                !numericHighlightAtomic.IsDisposed &&
                !numericHighlightAtomic.Disposing &&
                numericHighlightAtomic.Value != -1)
            {
                numericHighlightAtomic.Value = -1;
            }
        }

        private void InternalAssetEditor_FormClosing(object sender, FormClosingEventArgs e)
        {
            // Highlight teardown is registered with Lifecycle.OnConfirmedClose so both
            // floating closes and docked disposals clear highlightAtomic consistently.
        }

        private new AssetRenderWareModel asset => (AssetRenderWareModel)base.asset;

        protected internal override bool IsModalActionBusy => progressCoordinator?.IsRunning ?? false;

        protected override void OnAssetReplaced()
        {
            CancelActiveModelImport();
            highlightedAssetId = ModelEditorWorkflowCoordinator.SyncAtomicHighlightOnAssetReplaced(
                highlightedAssetId,
                GetAssetID(),
                ResolveRenderedModel,
                suppressed => suppressHighlightValueChanged = suppressed,
                ResetNumericHighlightAtomicControl);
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
            UpdateExportButtonState();
            RefreshRwAnalyzeIfOpen();
        }

        internal Task<AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)>> RunModelTransformAsync(
            string title,
            string statusMessage,
            Func<IProgress<OperationProgress>, CancellationToken, Task<(byte[] Data, RWVersion RenderWareVersion)>> transformAsync,
            Action<(byte[] Data, RWVersion RenderWareVersion)> onAfterApply = null,
            Action<Exception> onError = null,
            EditorModalContext? modalContext = null) =>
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
                onError: onError,
                modalContext: modalContext);

        private Task<AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)>> RunModelTransformWorkAsync(
            ModelTransformWorkItem workItem,
            Action<(byte[] Data, RWVersion RenderWareVersion)> onAfterApply = null,
            EditorModalContext? modalContext = null) =>
            RunModelTransformAsync(
                workItem.Title,
                workItem.StatusMessage,
                workItem.WorkAsync,
                onAfterApply: onAfterApply,
                onError: ex => MessageBox.Show(this, $"{workItem.ErrorPrefix}: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                modalContext: modalContext);

        private async void buttonApplyVertexColors_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();
            var (color, operation) = ApplyVertexColors.GetColor(this);
            if (!color.HasValue || !CanContinueModalAction(context, requireArchive: context.ExpectedArchive != null))
                return;

            await RunModelTransformWorkAsync(
                ModelEditorWorkflowCoordinator.CreateVertexColorTransformWork(asset, color.Value, operation),
                modalContext: context);
        }

        private async void buttonApplyRotation_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();
            var factor = ApplyScale.GetVector(true, this);
            if (!factor.HasValue || !CanContinueModalAction(context, requireArchive: context.ExpectedArchive != null))
                return;

            await RunModelTransformWorkAsync(
                ModelEditorWorkflowCoordinator.CreateRotationTransformWork(asset, factor.Value),
                modalContext: context);
        }

        private async void buttonApplyScale_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();
            var factor = ApplyScale.GetVector(false, this);
            if (!factor.HasValue || !CanContinueModalAction(context, requireArchive: context.ExpectedArchive != null))
                return;

            await RunModelTransformWorkAsync(
                ModelEditorWorkflowCoordinator.CreateScaleTransformWork(asset, factor.Value),
                modalContext: context);
        }

        private async void buttonMaterialEditor_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();
            if (!ModelEditorWorkflowCoordinator.TryReadValidatedMaterials(asset, out var currentMaterials, out var readError))
            {
                MessageBox.Show(this, $"Unable to read model materials: {readError.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var materials = MaterialEffectEditor.GetMaterials(currentMaterials, this);
            if (materials == null || !CanContinueModalAction(context, requireArchive: context.ExpectedArchive != null))
                return;

            await RunModelTransformWorkAsync(
                ModelEditorWorkflowCoordinator.CreateMaterialsTransformWork(asset, materials),
                onAfterApply: _ => SetupTexturesBox(),
                modalContext: context);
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

        private void numericHighlightAtomic_ValueChanged(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanHandleHighlightChange(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    assetHost,
                    suppressHighlightValueChanged))
                return;

            if (ModelEditorWorkflowCoordinator.TryApplyAtomicHighlight(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    assetHost,
                    suppressHighlightValueChanged,
                    GetAssetID(),
                    (int)numericHighlightAtomic.Value,
                    ResolveRenderedModel,
                    out uint updatedAssetId))
            {
                highlightedAssetId = updatedAssetId;
            }
        }

        private void numericHighlightMaterial_ValueChanged(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanHandleHighlightChange(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    assetHost,
                    suppressHighlightValueChanged))
                return;

            highlightedAssetId = GetAssetID();
            ModelEditorWorkflowCoordinator.ResetAtomicHighlight(
                highlightedAssetId,
                ResolveRenderedModel,
                suppressed => suppressHighlightValueChanged = suppressed,
                ResetNumericHighlightAtomicControl);
        }

        private void RefreshRwAnalyzeIfOpen() =>
            rwAnalyzeController.RefreshIfOpen(() => asset.ModelAsRWSections);

        private void buttonRWanalyze_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    progressCoordinator.IsRunning,
                    assetHost))
                return;

            try
            {
                var (sections, _) = AssetRenderWareModel.ReadValidatedRenderWareSections(asset.Data);
                rwAnalyzeController.Open(sections, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Unable to analyze RenderWare model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void buttonEditHeader_Click(object sender, EventArgs e)
        {
            TryEditHeaderWithModalGuard(
                host => archiveEditor?.archive != null ? archiveEditor.EditHeader(host) : null,
                newHost => Program.EditorManager?.OpenAssetEditor(newHost, MousePosition));
        }
    }
}
