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

        public InternalModelEditor(AssetRenderWareModel asset, ArchiveEditor archive) : base (asset, archive)
        {
            InitializeComponent();
            FormClosing += (_, _) =>
            {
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
            if (asset.assetType == AssetType.Model)
            {
                SetupPiptBox(currentPipeInfo);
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
            buttonEditAtomics.Visible = false;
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
                Width = 134
            };
            cb.Items.AddRange(CachedAtomicFlags);
            cb.SelectedItem = a;
            cb.SelectedIndexChanged += (object sender, EventArgs e) =>
            {
                var flags = asset.AtomicFlags;
                flags[index] = (AtomicFlags)cb.SelectedItem;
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
            if (operationRunner.IsRunning)
                return;

            Enabled = false;
            try
            {
                if (await ImportModel.GetSingleModelAsync(archiveEditor.archive.Game, archiveEditor.archive.Platform, asset.assetType, this) is byte[] newModel && !IsDisposed)
                {
                    asset.Data = newModel;
                    asset.InvokePropertyChanged(true);
                    SetupTexturesBox();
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
            if (operationRunner.IsRunning)
                return;

            (bool ok, ExportFormatDescription format, string textureExtension) = ChooseTarget.GetTarget();

            if (!ok)
                return;

            SaveFileDialog a = new SaveFileDialog()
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

            using var progressBar = new ProgressBar("Exporting Model", cancellable: true);
            progressBar.CancelRequested += (_, _) => operationRunner.Cancel();
            progressBar.ReportProgress(OperationProgress.Indeterminate($"Exporting {asset.assetName}..."));
            progressBar.Show(this);

            Enabled = false;
            try
            {
                await operationRunner.RunAsync(async (p, ct) =>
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
                        TextureConverter.ExportTexturesAsPng([archive], textureNames, folderName);
                    }
                }, progressBar.CreateProgress(), progressBar.CancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show($"Unable to export model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!progressBar.IsDisposed)
                    progressBar.Close();
                if (!IsDisposed)
                    Enabled = true;
            }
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


        private List<PipeInfo> pipeInfos = null;
        private int currentPipeInfo = -1;

        private void GetPipeInfos()
        {
            var pipt = archiveEditor.archive.TableManager.GetPIPT(false);
            pipeInfos = new List<PipeInfo>();
            if (pipt != null)
                foreach (var pipeInfo in pipt.Entries)
                    if (pipeInfo.Model == GetAssetID())
                        pipeInfos.Add(pipeInfo);
        }

        private void SetupPiptBox(int index)
        {
            GetPipeInfos();
            if (pipeInfos.Count > 0 && index > -1 && index < pipeInfos.Count)
            {
                propertyGridPipeInfo.Enabled = true;
                var descriptor = DynamicTypeDescriptor.Create(pipeInfos[index]);
                descriptor.RemoveProperty(nameof(PipeInfo.Model));
                propertyGridPipeInfo.SelectedObject = descriptor;
                currentPipeInfo = index;
                labelPipeInfos.Text = $"{index + 1}/{pipeInfos.Count} entries";
            }
            else
            {
                currentPipeInfo = -1;
                labelPipeInfos.Text = $"0/0 entries";
                propertyGridPipeInfo.SelectedObject = null;
                propertyGridPipeInfo.Enabled = false;
            }
            SetupArrowVisibility();
        }

        private void buttonCreatePipeInfo_Click(object sender, EventArgs e)
        {
            archiveEditor.BeginTransaction();

            var pipt = archiveEditor.archive.TableManager.GetPIPT(true);
            var entry = PipeInfo.Create(asset.game);
            entry.Model = GetAssetID();
            entry.SetGame(asset.game);
            pipt.AddEntry(entry);

            SetupPiptBox(pipeInfos.Count);

            pipt.InvokePropertyChanged(false);
            archiveEditor.EndTransaction();
        }

        private void buttonDeletePipeInfo_Click(object sender, EventArgs e)
        {
            if (pipeInfos.Count > 0 && currentPipeInfo > -1 && currentPipeInfo < pipeInfos.Count)
            {
                archiveEditor.BeginTransaction();

                pipeInfos.RemoveAt(currentPipeInfo);
                var pipt = archiveEditor.archive.TableManager.GetPIPT();
                pipt.RemoveEntry(GetAssetID());
                pipt.AddEntries(pipeInfos);
                SetupPiptBox(currentPipeInfo < 1 ? 0 : currentPipeInfo - 1);

                pipt.InvokePropertyChanged(false);
                archiveEditor.EndTransaction();
            }
        }

        private void SetupArrowVisibility()
        {
            buttonArrowUp.Enabled = currentPipeInfo != 0;
            buttonArrowDown.Enabled = currentPipeInfo < pipeInfos.Count - 1;
            buttonDeletePipeInfo.Enabled = pipeInfos.Any();
        }

        private void buttonArrowUp_Click(object sender, EventArgs e)
        {
            SetupPiptBox(currentPipeInfo - 1);
        }

        private void buttonArrowDown_Click(object sender, EventArgs e)
        {
            SetupPiptBox(currentPipeInfo + 1);
        }

        private void propertyGridPipeInfo_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            var pipt = archiveEditor.archive.TableManager.GetPIPT();
            pipt.RemoveEntry(GetAssetID());
            pipt.AddEntries(pipeInfos);
            pipt.InvokePropertyChanged(true);
        }

        private void SetupLodtBox()
        {
            var lodt = archiveEditor.archive.TableManager.GetLODT();
            if (lodt != null)
            {
                foreach (var entry in lodt.Entries)
                    if (entry.BaseModel == GetAssetID())
                    {
                        buttonCreateLevelOfDetail.Text = "Remove";
                        propertyGridLevelOfDetail.Enabled = true;
                        propertyGridLevelOfDetail.SelectedObject = new LodtWrapper(entry);
                        return;
                    }
            }
            propertyGridLevelOfDetail.SelectedObject = null;
            propertyGridLevelOfDetail.Enabled = false;
        }

        private void buttonCreateLevelOfDetail_Click(object sender, EventArgs e)
        {
            archiveEditor.BeginTransaction();

            var lodt = archiveEditor.archive.TableManager.GetLODT(true);
            if (propertyGridLevelOfDetail.SelectedObject == null)
            {
                var entry = new EntryLODT(archiveEditor.archive.Game)
                {
                    BaseModel = GetAssetID()
                };
                entry.SetGame(asset.game);
                lodt.AddEntry(entry);
                SetupLodtBox();
            }
            else
            {
                lodt.RemoveEntry(GetAssetID());
                buttonCreateLevelOfDetail.Text = "Create";
                propertyGridLevelOfDetail.SelectedObject = null;
                propertyGridLevelOfDetail.Enabled = false;
            }

            lodt.InvokePropertyChanged(false);
            archiveEditor.EndTransaction();
        }

        private void propertyGridLevelOfDetail_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (propertyGridLevelOfDetail.SelectedObject == null)
                return;
            var lodt = archiveEditor.archive.TableManager.GetLODT();
            lodt.AddEntry(((LodtWrapper)propertyGridLevelOfDetail.SelectedObject).Entry);
            lodt.InvokePropertyChanged(true);
        }

        private void SetupCollBox()
        {
            buttonCreateCollision.Text = "Create";
            buttonImportColl.Enabled = false;
            var coll = archiveEditor.archive.TableManager.GetCOLL();
            if (coll != null)
            {
                foreach (var entry in coll.Entries)
                    if (entry.Model == GetAssetID())
                    {
                        buttonCreateCollision.Text = "Remove";
                        propertyGridCollision.Enabled = true;
                        propertyGridCollision.SelectedObject = new CollWrapper(entry);
                        buttonImportColl.Enabled = true;
                        return;
                    }
            }
            propertyGridCollision.SelectedObject = null;
            propertyGridCollision.Enabled = false;
        }

        private void buttonCreateCollision_Click(object sender, EventArgs e)
        {
            archiveEditor.BeginTransaction();

            var coll = archiveEditor.archive.TableManager.GetCOLL(true);
            if (propertyGridCollision.SelectedObject == null)
            {
                var entry = new EntryCOLL()
                {
                    Model = GetAssetID()
                };
                entry.SetGame(asset.game);
                coll.AddEntry(entry);
                SetupCollBox();
            }
            else
            {
                coll.RemoveEntry(GetAssetID());
                buttonCreateCollision.Text = "Create";
                propertyGridCollision.SelectedObject = null;
                propertyGridCollision.Enabled = false;
                buttonImportColl.Enabled = false;
            }

            coll.InvokePropertyChanged(false);
            archiveEditor.EndTransaction();
        }

        private void propertyGridCollision_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (propertyGridCollision.SelectedObject == null)
                return;
            var coll = archiveEditor.archive.TableManager.GetCOLL();
            coll.AddEntry(((CollWrapper)propertyGridCollision.SelectedObject).Entry);
            coll.InvokePropertyChanged(true);
        }

        private void SetupShdwBox()
        {
            buttonCreateShadow.Text = "Create";
            var shdw = archiveEditor.archive.TableManager.GetSHDW();
            if (shdw != null)
            {
                foreach (var entry in shdw.Entries)
                    if (entry.Model == GetAssetID())
                    {
                        buttonCreateShadow.Text = "Remove";
                        propertyGridShadow.Enabled = true;
                        propertyGridShadow.SelectedObject = new ShdwWrapper(entry);
                        return;
                    }
            }
            propertyGridShadow.SelectedObject = null;
            propertyGridShadow.Enabled = false;
        }

        private void buttonCreateShadow_Click(object sender, EventArgs e)
        {
            archiveEditor.BeginTransaction();

            var shdw = archiveEditor.archive.TableManager.GetSHDW(true);
            if (propertyGridShadow.SelectedObject == null)
            {
                var entry = new EntrySHDW()
                {
                    Model = GetAssetID()
                };
                entry.SetGame(asset.game);
                shdw.AddEntry(entry);
                SetupShdwBox();
            }
            else
            {
                shdw.RemoveEntry(GetAssetID());
                buttonCreateShadow.Text = "Create";
                propertyGridShadow.SelectedObject = null;
                propertyGridShadow.Enabled = false;
            }

            shdw.InvokePropertyChanged(false);
            archiveEditor.EndTransaction();
        }

        private void propertyGridShadow_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (propertyGridShadow.SelectedObject == null)
                return;
            var shdw = archiveEditor.archive.TableManager.GetSHDW();
            shdw.AddEntry(((ShdwWrapper)propertyGridShadow.SelectedObject).Entry);
            shdw.InvokePropertyChanged(true);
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
            if (operationRunner.IsRunning)
                return;

            byte[] originalData = asset.Data;
            GameVersion game = asset.game;
            bool isNative = asset.IsNativeData;

            using var progressBar = new ProgressBar("Building Collision Tree", cancellable: true);
            progressBar.CancelRequested += (_, _) => operationRunner.Cancel();
            progressBar.ReportProgress(OperationProgress.Indeterminate($"Building collision tree for {asset.assetName}..."));
            progressBar.Show(this);

            Enabled = false;
            try
            {
                var (newData, _) = await operationRunner.RunAsync(
                    (_, ct) => Task.FromResult(AssetRenderWareModel.BuildCollisionTreeData(originalData, game, isNative, cancellationToken: ct)),
                    progressBar.CreateProgress(),
                    progressBar.CancellationToken);

                if (!IsDisposed)
                {
                    asset.Data = newData;
                    SetupCollButton();
                    asset.InvokePropertyChanged(true);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            }
            finally
            {
                if (!progressBar.IsDisposed)
                    progressBar.Close();
                if (!IsDisposed)
                    Enabled = true;
            }
        }

        private void removeCollPlgButton_Click(object sender, EventArgs e)
        {
            asset.RemoveCollisionTree();
            removeCollPlgButton.Enabled = false;
            asset.InvokePropertyChanged(true);
        }

        private async void buttonImportColl_Click(object sender, EventArgs e)
        {
            if (operationRunner.IsRunning)
                return;

            OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = GetImportFilter(),
            };

            if (openFile.ShowDialog() != DialogResult.OK)
                return;

            string fileName = openFile.FileName;
            RWVersion rwVersion = asset.RenderWareVersion;

            using var progressBar = new ProgressBar("Importing Collision Model", cancellable: true);
            progressBar.CancelRequested += (_, _) => operationRunner.Cancel();
            progressBar.ReportProgress(OperationProgress.Indeterminate($"Converting {Path.GetFileName(fileName)}..."));
            progressBar.Show(this);

            Enabled = false;
            try
            {
                byte[] collBytes = await operationRunner.RunAsync((_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    RWSection rwmodel = CreateCollDFFFromAssimp(fileName);
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult(rwmodel.GetBytes(rwVersion));
                }, progressBar.CreateProgress(), progressBar.CancellationToken);

                if (IsDisposed)
                    return;

                archiveEditor.BeginTransaction();
                try
                {
                    var ac = archiveEditor.archive;
                    string collName = asset.assetName + "_COLL";
                    var collModel = new AssetMODL(collName, collBytes);

                    ac.AddNewAsset(collModel, ac.GetOrCreateLayerOfType(LayerType.Model));

                    var coll = ac.TableManager.GetCOLL();
                    foreach (var item in coll.Entries)
                        if (item.Model == asset.assetID)
                        {
                            if (item.CollisionModel != 0 && ac.ContainsAsset(item.CollisionModel))
                                ac.RemoveAsset(item.CollisionModel);
                            item.CollisionModel = collModel.assetID;
                            propertyGridCollision.SelectedObject = new CollWrapper(item);
                        }
                    asset.RemoveCollisionTree();

                    archiveEditor.PopulateAssetListAndComboBox();

                    asset.InvokePropertyChanged(false);
                    coll.InvokePropertyChanged(false);
                }
                finally
                {
                    archiveEditor.EndTransaction();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show($"Unable to import collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!progressBar.IsDisposed)
                    progressBar.Close();
                if (!IsDisposed)
                    Enabled = true;
            }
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
