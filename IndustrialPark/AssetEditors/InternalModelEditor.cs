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
using System.Threading.Tasks;
using System.Windows.Forms;
using static IndustrialPark.Models.Assimp_IO;
using static IndustrialPark.Models.BSP_IO;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalModelEditor : InternalEditor
    {
        private readonly AsyncOperationRunner operationRunner = new();
        private readonly AsyncProgressCoordinator progressCoordinator;
        private readonly ModelPiptTableController piptController;
        private readonly SingleEntryTableController<EntryLODT> lodtController;
        private readonly ModelCollTableController collController;
        private readonly SingleEntryTableController<EntrySHDW> shdwController;
        private bool atomicsEditorOpen;

        public InternalModelEditor(AssetRenderWareModel asset, ArchiveEditor archive) : base (asset, archive)
        {
            InitializeComponent();
            progressCoordinator = WinFormsAsyncProgress.CreateCoordinator(this, operationRunner);
            Func<TableAssetManager> getTableManager = () => archiveEditor.archive.TableManager;
            piptController = new ModelPiptTableController(new TableManagerPiptAccess(getTableManager));
            lodtController = new SingleEntryTableController<EntryLODT>(new TableManagerLodtAccess(getTableManager));
            collController = new ModelCollTableController(new TableManagerCollAccess(getTableManager));
            shdwController = new SingleEntryTableController<EntrySHDW>(new TableManagerShdwAccess(getTableManager));

            FormClosing += (_, _) =>
            {
                progressCoordinator.Cancel();
                progressCoordinator.Dispose();
                operationRunner.Cancel();
                operationRunner.Dispose();
            };

            SetupTexturesBox();
            if (asset.assetType == AssetType.Model)
            {
                SetupPiptBox(0);
                SetupLodtBox();
                SetupCollBox();
                SetupShdwBox();
                SetupCollButton();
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

            if (asset.IsNativeData && archive.archive.Platform == Platform.PlayStation2)
                buttonExport.Enabled = false;
        }

        public override void RefreshPropertyGrid()
        {
            propertyGridCollision.Refresh();
            propertyGridPipeInfo.Refresh();
            propertyGridShadow.Refresh();
            propertyGridLevelOfDetail.Refresh();
        }

        private void InternalAssetEditor_FormClosing(object sender, FormClosingEventArgs e)
        {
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
                SetupPiptBox(piptController.CurrentIndex);
                SetupLodtBox();
                SetupCollBox();
                SetupShdwBox();
                SetupCollButton();
            }
            buttonExport.Enabled = !(asset.IsNativeData && archiveEditor.archive.Platform == Platform.PlayStation2);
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
                if (cb.SelectedItem is not AtomicFlags selectedFlag)
                    return;
                var flags = asset.AtomicFlags;
                if (index < 0 || index >= flags.Length)
                    return;
                flags[index] = selectedFlag;
                asset.AtomicFlags = flags;
                asset.InvokePropertyChanged(true);
            };
            return cb;
        }

        private void buttonApplyVertexColors_Click(object sender, EventArgs e)
        {
            var (color, operation) = ApplyVertexColors.GetColor();
            if (color.HasValue)
            {
                var performOperation = new Func<Vector4, Vector4>((Vector4 oldColor) => new Vector4(
                    operation.PerformAndClamp(oldColor.X, color.Value.X),
                    operation.PerformAndClamp(oldColor.Y, color.Value.Y),
                    operation.PerformAndClamp(oldColor.Z, color.Value.Z),
                    operation.PerformAndClamp(oldColor.W, color.Value.W)));
                asset.ApplyVertexColors(performOperation);
                asset.InvokePropertyChanged(true);
            }
        }

        private void buttonApplyRotation_Click(object sender, EventArgs e)
        {
            var factor = ApplyScale.GetVector(true);
            if (factor.HasValue)
            {
                asset.ApplyRotation(MathUtil.DegreesToRadians(factor.Value.X), MathUtil.DegreesToRadians(factor.Value.Y), MathUtil.DegreesToRadians(factor.Value.Z));
                asset.InvokePropertyChanged(true);
            }
        }

        private void buttonApplyScale_Click(object sender, EventArgs e)
        {
            var factor = ApplyScale.GetVector(false);
            if (factor.HasValue)
            {
                asset.ApplyScale(factor.Value);
                asset.InvokePropertyChanged(true);
            }
        }

        private async void buttonImport_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            Enabled = false;
            try
            {
                if (await ImportModel.GetSingleModelAsync(archiveEditor.archive.Game, archiveEditor.archive.Platform, asset.assetType, this) is byte[] newModel && !IsDisposed)
                {
                    asset.Data = newModel;
                    asset.InvokePropertyChanged(true);
                    SetupTexturesBox();
                    RefreshAtomicsBoxIfOpen();
                    SetupCollButton();
                }
            }
            finally
            {
                if (!IsDisposed)
                    Enabled = true;
            }
        }

        private async void buttonExport_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            (bool ok, ExportFormatDescription format, string textureExtension) = ChooseTarget.GetTarget();

            if (!ok)
                return;

            using SaveFileDialog a = new SaveFileDialog()
            {
                FileName = asset.assetName,
                Filter = format == null ? "RenderWare DFF|*.dff" : format.Description + "|*." + format.FileExtension,
            };

            if (a.ShowDialog() != DialogResult.OK)
                return;

            string fileName = a.FileName;
            byte[] assetData = asset.Data;
            AssetType assetType = asset.assetType;
            bool exportTextures = checkBoxExportTextures.Checked;
            string[] textureNames = exportTextures ? asset.Textures : null;
            var archive = archiveEditor.archive;

            await progressCoordinator.RunAsync(
                "Exporting Model",
                async (p, ct) =>
                {
                    ct.ThrowIfCancellationRequested();

                    if (format == null)
                        await File.WriteAllBytesAsync(fileName, assetData, ct).ConfigureAwait(false);
                    else if (format.FileExtension.ToLower().Equals("obj") && assetType == AssetType.BSP)
                        ConvertBSPtoOBJ(fileName, ReadFileMethods.ReadRenderWareFile(assetData), true);
                    else
                        ExportAssimp(Path.ChangeExtension(fileName, format.FileExtension), ReadFileMethods.ReadRenderWareFile(assetData), true, format, textureExtension, Matrix.Identity);

                    ct.ThrowIfCancellationRequested();

                    if (exportTextures)
                    {
                        p.Report(OperationProgress.Indeterminate("Exporting textures..."));
                        string folderName = Path.GetDirectoryName(fileName);
                        TextureConverter.ExportTexturesAsPng([archive], textureNames, folderName, p, ct);
                    }
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {asset.assetName}..."),
                onError: ex => MessageBox.Show($"Unable to export model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private void buttonMaterialEditor_Click(object sender, EventArgs e)
        {
            var materials = MaterialEffectEditor.GetMaterials(asset.Materials);
            if (materials != null)
            {
                asset.Materials = materials;
                asset.InvokePropertyChanged(true);
                SetupTexturesBox();
            }
        }


        private void ApplyPiptViewState(PiptEditorViewState state)
        {
            if (state.CurrentEntry != null)
            {
                propertyGridPipeInfo.Enabled = state.PropertyGridEnabled;
                var descriptor = DynamicTypeDescriptor.Create(state.CurrentEntry);
                descriptor.RemoveProperty(nameof(PipeInfo.Model));
                propertyGridPipeInfo.SelectedObject = descriptor;
            }
            else
            {
                propertyGridPipeInfo.SelectedObject = null;
                propertyGridPipeInfo.Enabled = false;
            }

            labelPipeInfos.Text = state.CountLabel;
            buttonArrowUp.Enabled = state.CanMoveUp;
            buttonArrowDown.Enabled = state.CanMoveDown;
            buttonDeletePipeInfo.Enabled = state.CanDelete;
        }

        private void SetupPiptBox(int index)
        {
            ApplyPiptViewState(piptController.Select(GetAssetID(), index));
        }

        private void buttonCreatePipeInfo_Click(object sender, EventArgs e)
        {
            using (archiveEditor.BeginTransactionScope())
            {
                ApplyPiptViewState(piptController.CreateEntry(GetAssetID(), asset.game));
            }
        }

        private void buttonDeletePipeInfo_Click(object sender, EventArgs e)
        {
            using (archiveEditor.BeginTransactionScope())
            {
                if (piptController.TryDeleteCurrent(GetAssetID(), out PiptEditorViewState state))
                    ApplyPiptViewState(state);
            }
        }

        private void buttonArrowUp_Click(object sender, EventArgs e)
        {
            ApplyPiptViewState(piptController.MoveUp(GetAssetID()));
        }

        private void buttonArrowDown_Click(object sender, EventArgs e)
        {
            ApplyPiptViewState(piptController.MoveDown(GetAssetID()));
        }

        private void propertyGridPipeInfo_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            piptController.NotifyEntryModified(GetAssetID());
        }

        private void ApplyLodtViewState(SingleEntryTableViewState<EntryLODT> state)
        {
            buttonCreateLevelOfDetail.Text = state.ActionButtonText;
            propertyGridLevelOfDetail.Enabled = state.PropertyGridEnabled;
            propertyGridLevelOfDetail.SelectedObject = state.HasEntry ? new LodtWrapper(state.Entry) : null;
        }

        private void SetupLodtBox()
        {
            ApplyLodtViewState(lodtController.Refresh(GetAssetID()));
        }

        private void buttonCreateLevelOfDetail_Click(object sender, EventArgs e)
        {
            using (archiveEditor.BeginTransactionScope())
            {
                ApplyLodtViewState(lodtController.ToggleCreateOrRemove(GetAssetID(), () =>
                {
                    var entry = new EntryLODT(archiveEditor.archive.Game)
                    {
                        BaseModel = GetAssetID()
                    };
                    entry.SetGame(asset.game);
                    return entry;
                }));
            }
        }

        private void propertyGridLevelOfDetail_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (propertyGridLevelOfDetail.SelectedObject == null)
                return;
            lodtController.NotifyEntryModified();
        }

        private void ApplyCollViewState(SingleEntryTableViewState<EntryCOLL> state)
        {
            buttonCreateCollision.Text = state.ActionButtonText;
            propertyGridCollision.Enabled = state.PropertyGridEnabled;
            propertyGridCollision.SelectedObject = state.HasEntry ? new CollWrapper(state.Entry) : null;
            buttonImportColl.Enabled = state.HasEntry;
        }

        private void SetupCollBox()
        {
            ApplyCollViewState(collController.Refresh(GetAssetID()));
        }

        private void buttonCreateCollision_Click(object sender, EventArgs e)
        {
            using (archiveEditor.BeginTransactionScope())
            {
                ApplyCollViewState(collController.ToggleCreateOrRemove(GetAssetID(), () =>
                {
                    var entry = new EntryCOLL()
                    {
                        Model = GetAssetID()
                    };
                    entry.SetGame(asset.game);
                    return entry;
                }));
            }
        }

        private void propertyGridCollision_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (propertyGridCollision.SelectedObject == null)
                return;
            collController.NotifyEntryModified();
        }

        private void ApplyShdwViewState(SingleEntryTableViewState<EntrySHDW> state)
        {
            buttonCreateShadow.Text = state.ActionButtonText;
            propertyGridShadow.Enabled = state.PropertyGridEnabled;
            propertyGridShadow.SelectedObject = state.HasEntry ? new ShdwWrapper(state.Entry) : null;
        }

        private void SetupShdwBox()
        {
            ApplyShdwViewState(shdwController.Refresh(GetAssetID()));
        }

        private void buttonCreateShadow_Click(object sender, EventArgs e)
        {
            using (archiveEditor.BeginTransactionScope())
            {
                ApplyShdwViewState(shdwController.ToggleCreateOrRemove(GetAssetID(), () =>
                {
                    var entry = new EntrySHDW()
                    {
                        Model = GetAssetID()
                    };
                    entry.SetGame(asset.game);
                    return entry;
                }));
            }
        }

        private void propertyGridShadow_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (propertyGridShadow.SelectedObject == null)
                return;
            shdwController.NotifyEntryModified();
        }

        private void checkBoxUseTemplates_CheckedChanged(object sender, EventArgs e)
        {
            if (checkBoxUseTemplates.Checked)
            {
                Program.EditorManager.ClearModelTemplateFocus(this);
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
            buildCollTreeButton.Enabled = !asset.IsNativeData;
            removeCollPlgButton.Enabled = asset.HasCollisionPLG;
        }

        private async void buildCollTreeButton_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            byte[] originalData = asset.Data;
            GameVersion game = asset.game;
            bool isNative = asset.IsNativeData;

            await progressCoordinator.RunAsync(
                "Building Collision Tree",
                (_, ct) => Task.FromResult(AssetRenderWareModel.BuildCollisionTreeData(originalData, game, isNative, cancellationToken: ct)),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Building collision tree for {asset.assetName}..."),
                onSuccess: result =>
                {
                    asset.Data = result.Data;
                    SetupCollButton();
                    asset.InvokePropertyChanged(true);
                },
                onError: ex => MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation));
        }

        private void removeCollPlgButton_Click(object sender, EventArgs e)
        {
            asset.RemoveCollisionTree();
            removeCollPlgButton.Enabled = false;
            asset.InvokePropertyChanged(true);
        }

        internal bool ApplyImportedCollisionBytes(byte[] collBytes)
        {
            using (archiveEditor.BeginTransactionScope())
            {
                var ac = archiveEditor.archive;
                string collName = asset.assetName + "_COLL";
                var collModel = new AssetMODL(collName, collBytes);

                CollImportUpdateResult collUpdate = collController.ApplyImportedCollisionModel(
                    asset.assetID,
                    collModel.assetID,
                    previousCollId =>
                    {
                        if (ac.ContainsAsset(previousCollId))
                            ac.RemoveAsset(previousCollId);
                    });

                ApplyCollViewState(collUpdate.ViewState);
                if (!collUpdate.Updated)
                    return false;

                ac.AddNewAsset(collModel, ac.GetOrCreateLayerOfType(LayerType.Model));
                asset.RemoveCollisionTree();
                SetupCollButton();

                archiveEditor.PopulateAssetListAndComboBox();
                asset.InvokePropertyChanged(false);
                return true;
            }
        }

        private async void buttonImportColl_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            using OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = GetImportFilter(),
            };

            if (openFile.ShowDialog() != DialogResult.OK)
                return;

            string fileName = openFile.FileName;
            RWVersion rwVersion = asset.RenderWareVersion;

            await progressCoordinator.RunAsync(
                "Importing Collision Model",
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    RWSection rwmodel = CreateCollDFFFromAssimp(fileName);
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult(rwmodel.GetBytes(rwVersion));
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Converting {Path.GetFileName(fileName)}..."),
                onSuccess: collBytes => ApplyImportedCollisionBytes(collBytes),
                onError: ex => MessageBox.Show($"Unable to import collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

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

        private void buttonRWanalyze_Click(object sender, EventArgs e)
        {
            if (this.rwAnalyze != null)
            {
                this.rwAnalyze.Close();
                this.rwAnalyze.Dispose();
            }
            this.rwAnalyze = new RWAnalyze(asset.ModelAsRWSections);
            this.rwAnalyze.Show(this);
        }

        private void buttonEditHeader_Click(object sender, EventArgs e)
        {
            if (archiveEditor.EditHeader(asset) is Asset newAsset)
                Program.EditorManager.OpenAssetEditor(newAsset, MousePosition);
        }
    }
}
