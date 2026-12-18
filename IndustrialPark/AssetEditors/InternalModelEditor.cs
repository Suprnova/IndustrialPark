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
        private bool atomicsEditorOpen;
        private bool modelImportInProgress;

        public InternalModelEditor(AssetRenderWareModel asset, ArchiveEditor archive) : base (asset, archive)
        {
            InitializeComponent();
            progressCoordinator = Lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(
                this,
                operationRunner,
                isExternalBusy: () => modelImportInProgress));
            Lifecycle.Track(operationRunner);
            Lifecycle.OnConfirmedClose(CloseRwAnalyze);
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

        private void OnTrackedTableChanged(AssetType tableType)
        {
            if (asset.assetType != AssetType.Model)
                return;

            MarshalToUiThread(() =>
            {
                if (Lifecycle.IsClosed || IsDisposed)
                    return;

                ReloadTableBox(tableType);
            });
        }

        private IDisposable SuppressTableSync(AssetType tableType) =>
            tableSyncCoordinator?.SuppressNotifications(tableType);

        private void ReloadAllTableBoxes()
        {
            RefreshPiptBox();
            SetupLodtBox();
            SetupCollBox();
            SetupShdwBox();
        }

        private void ReloadTableBox(AssetType tableType)
        {
            switch (tableType)
            {
                case AssetType.PipeInfoTable:
                    RefreshPiptBox();
                    RefreshGridIfAlive(propertyGridPipeInfo);
                    break;
                case AssetType.LODTable:
                    SetupLodtBox();
                    RefreshGridIfAlive(propertyGridLevelOfDetail);
                    break;
                case AssetType.CollisionTable:
                    SetupCollBox();
                    RefreshGridIfAlive(propertyGridCollision);
                    break;
                case AssetType.SimpleShadowTable:
                    SetupShdwBox();
                    RefreshGridIfAlive(propertyGridShadow);
                    break;
            }
        }

        private static void RefreshGridIfAlive(PropertyGrid grid)
        {
            if (grid != null && !grid.IsDisposed && !grid.Disposing)
                grid.Refresh();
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

        internal static readonly object[] CachedAtomicFlags = Enum.GetValues(typeof(AtomicFlags)).Cast<object>().ToArray();

        private static void ClearAndDisposeControls(Control.ControlCollection controls)
        {
            if (controls.Count == 0)
                return;

            Control[] existing = new Control[controls.Count];
            controls.CopyTo(existing, 0);
            controls.Clear();
            foreach (Control control in existing)
                control.Dispose();
        }

        private void SetupTexturesBox()
        {
            flowLayoutPanelTextures.SuspendLayout();
            try
            {
                ClearAndDisposeControls(flowLayoutPanelTextures.Controls);
                var labels = asset.Textures
                    .OrderBy(s => s)
                    .Select(s => (Control)new Label() { Text = $"- {s}", Height = 16, AutoSize = true })
                    .ToArray();
                if (labels.Length > 0)
                    flowLayoutPanelTextures.Controls.AddRange(labels);
            }
            finally
            {
                flowLayoutPanelTextures.ResumeLayout(true);
            }
        }

        private void buttonEditAtomics_Click(object sender, EventArgs e)
        {
            atomicsEditorOpen = true;
            buttonEditAtomics.Visible = false;
            SetupAtomicsBox();
        }

        private void RefreshAtomicsBoxIfOpen()
        {
            if (atomicsEditorOpen)
                SetupAtomicsBox();
        }

        private void SetupAtomicsBox()
        {
            tableLayoutPanelAtomics.SuspendLayout();
            try
            {
                ClearAndDisposeControls(tableLayoutPanelAtomics.Controls);
                var atomics = asset.AtomicFlags;
                tableLayoutPanelAtomics.RowCount = atomics.Length;
                for (int i = 0; i < atomics.Length; i++)
                {
                    tableLayoutPanelAtomics.Controls.Add(new Label()
                    {
                        Text = i.ToString(),
                        AutoSize = true,
                        Dock = DockStyle.Fill,
                        TextAlign = System.Drawing.ContentAlignment.MiddleLeft
                    }, 0, i);
                    tableLayoutPanelAtomics.Controls.Add(CreateComboBox(atomics[i], i), 1, i);
                }
            }
            finally
            {
                tableLayoutPanelAtomics.ResumeLayout(true);
            }
        }

        private ComboBox CreateComboBox(AtomicFlags a, int index)
        {
            var cb = new ComboBox()
            {
                Width = 134,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cb.Items.AddRange(CachedAtomicFlags);
            cb.SelectedItem = a;
            cb.SelectedIndexChanged += (object sender, EventArgs e) =>
            {
                if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                    return;
                if (cb.SelectedItem is not AtomicFlags selectedFlag)
                    return;
                var flags = asset.AtomicFlags;
                if (index < 0 || index >= flags.Length)
                    return;
                flags[index] = selectedFlag;
                asset.AtomicFlags = flags;
                RefreshRwAnalyzeIfOpen();
                asset.InvokePropertyChanged(true);
            };
            return cb;
        }

        private void buttonApplyVertexColors_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            var (color, operation) = ApplyVertexColors.GetColor();
            if (color.HasValue)
            {
                asset.ApplyVertexColors(ModelExportAndCollisionCoordinator.CreateVertexColorTransform(color.Value, operation));
                RefreshRwAnalyzeIfOpen();
                asset.InvokePropertyChanged(true);
            }
        }

        private void buttonApplyRotation_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            var factor = ApplyScale.GetVector(true);
            if (factor.HasValue)
            {
                var radians = ModelExportAndCollisionCoordinator.DegreesToRadians(factor.Value);
                asset.ApplyRotation(radians.X, radians.Y, radians.Z);
                RefreshRwAnalyzeIfOpen();
                asset.InvokePropertyChanged(true);
            }
        }

        private void buttonApplyScale_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            var factor = ApplyScale.GetVector(false);
            if (factor.HasValue)
            {
                asset.ApplyScale(factor.Value);
                RefreshRwAnalyzeIfOpen();
                asset.InvokePropertyChanged(true);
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
                acquireModelAsync: () => ImportModel.GetSingleModelAsync(game, platform, assetType, this),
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
            TexturePngExportSnapshot textureSnapshot = null;
            if (exportTextures && archiveEditor?.archive is Archive exportArchive)
            {
                try
                {
                    string[] textureNames = asset.Textures?.ToArray() ?? Array.Empty<string>();
                    if (textureNames.Length > 0)
                        textureSnapshot = TextureConverter.CapturePngExportSnapshot([exportArchive], textureNames);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Unable to export model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            await RunExportModelAsync(
                assetName,
                (p, ct) => ModelExportAndCollisionCoordinator.ExportModelWithTextureSnapshotAsync(
                    fileName,
                    assetData,
                    assetType,
                    format,
                    textureExtension,
                    allowBspToObj: true,
                    textureSnapshot: textureSnapshot,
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

        private void buttonMaterialEditor_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            var materials = MaterialEffectEditor.GetMaterials(asset.Materials);
            if (materials != null)
            {
                asset.Materials = materials;
                RefreshRwAnalyzeIfOpen();
                asset.InvokePropertyChanged(true);
                SetupTexturesBox();
            }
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

        private void removeCollPlgButton_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            asset.RemoveCollisionTree();
            removeCollPlgButton.Enabled = false;
            RefreshRwAnalyzeIfOpen();
            asset.InvokePropertyChanged(true);
        }

        internal bool ApplyImportedCollisionBytes(byte[] collBytes)
        {
            if (archiveEditor?.archive is not Archive ac)
                return false;

            using (archiveEditor.BeginTransactionScope())
            {
                string collName = asset.assetName + "_COLL";
                var collModel = new AssetMODL(collName, collBytes);

                CollImportUpdateResult collUpdate;
                using (SuppressTableSync(AssetType.CollisionTable))
                {
                    collUpdate = collController.ApplyImportedCollisionModel(
                        asset.assetID,
                        collModel.assetID,
                        previousCollId =>
                        {
                            if (ac.ContainsAsset(previousCollId))
                                ac.RemoveAsset(previousCollId);
                        });
                }

                ApplyCollViewState(collUpdate.ViewState);
                if (!collUpdate.Updated)
                    return false;

                ac.AddNewAsset(collModel, ac.GetOrCreateLayerOfType(LayerType.Model));
                asset.RemoveCollisionTree();
                SetupCollButton();
                RefreshRwAnalyzeIfOpen();

                archiveEditor.PopulateAssetListAndComboBox();
                asset.InvokePropertyChanged(false);
                return true;
            }
        }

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

        private RWAnalyze rwAnalyze;

        private void CloseRwAnalyze()
        {
            var window = rwAnalyze;
            rwAnalyze = null;
            if (window == null)
                return;

            window.FormClosed -= RwAnalyze_FormClosed;
            if (!window.IsDisposed && !window.Disposing)
            {
                window.Close();
                if (!window.IsDisposed)
                    window.Dispose();
            }
        }

        private void RwAnalyze_FormClosed(object sender, FormClosedEventArgs e)
        {
            if (ReferenceEquals(rwAnalyze, sender))
                rwAnalyze = null;
            if (sender is RWAnalyze window)
                window.FormClosed -= RwAnalyze_FormClosed;
        }

        private void RefreshRwAnalyzeIfOpen()
        {
            if (rwAnalyze == null)
                return;

            if (rwAnalyze.IsDisposed || rwAnalyze.Disposing)
            {
                rwAnalyze = null;
                return;
            }

            try
            {
                rwAnalyze.SetData(asset.ModelAsRWSections);
            }
            catch
            {
                CloseRwAnalyze();
            }
        }

        private void buttonRWanalyze_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed)
                return;

            CloseRwAnalyze();
            var window = new RWAnalyze(asset.ModelAsRWSections);
            window.FormClosed += RwAnalyze_FormClosed;
            rwAnalyze = window;
            window.Show(this);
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
