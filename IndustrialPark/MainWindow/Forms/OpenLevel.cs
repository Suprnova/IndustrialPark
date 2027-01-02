using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow.Forms
{
    public partial class OpenLevel : OwnerFocusForm
    {
        private readonly OpenLevelCoordinator coordinator = new();
        private readonly OpenLevelImportGuard importGuard = new();

        public OpenLevel()
        {
            InitializeComponent();
            RefreshImportButtonState();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            coordinator.CancelActiveScan();
            base.OnFormClosing(e);
        }

        private OpenLevelImportSelection BuildImportSelection()
        {
            var checkedLocalizationPaths = new List<string>(lvwLocalization.CheckedItems.Count);
            foreach (ListViewItem item in lvwLocalization.CheckedItems)
                checkedLocalizationPaths.Add(item.Text);

            return new OpenLevelImportSelection(
                HipChecked: chkHIP.Checked,
                HipPath: txtHIP.Text,
                HopChecked: chkHOP.Checked,
                HopPath: txtHOP.Text,
                BootChecked: chkBOOT.Checked,
                BootPath: txtBOOT.Text,
                CheckedLocalizationPaths: checkedLocalizationPaths);
        }

        private void RefreshImportButtonState(OpenLevelCheckTransition localizationTransition = OpenLevelCheckTransition.None)
        {
            btnImport.Enabled = OpenLevelCoordinator.CanImport(
                hipChecked: chkHIP.Checked,
                hipPath: txtHIP.Text,
                hopChecked: chkHOP.Checked,
                hopPath: txtHOP.Text,
                bootChecked: chkBOOT.Checked,
                bootPath: txtBOOT.Text,
                checkedLocalizationCount: lvwLocalization.CheckedItems.Count,
                localizationItemTransition: localizationTransition);
        }

        private void AddLocalizationPaths(IEnumerable<string> candidatePaths)
        {
            var existingPaths = new List<string>(lvwLocalization.Items.Count);
            foreach (ListViewItem item in lvwLocalization.Items)
                existingPaths.Add(item.Text);

            IReadOnlyList<OpenLevelLocalizationEntry> entriesToAdd =
                OpenLevelCoordinator.MergeLocalizationPaths(existingPaths, candidatePaths);

            if (entriesToAdd.Count == 0)
                return;

            lvwLocalization.BeginUpdate();
            try
            {
                foreach (OpenLevelLocalizationEntry entry in entriesToAdd)
                {
                    var item = new ListViewItem()
                    {
                        Text = entry.FilePath,
                        Checked = true,
                        ImageKey = entry.ImageKey
                    };
                    lvwLocalization.Items.Add(item);
                }
            }
            finally
            {
                lvwLocalization.EndUpdate();
            }
        }

        private void ShowUnexpectedError(string title, Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                MessageBox.Show(ModalOwnerResolver.Resolve(this), ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async void btnImport_Click(object sender, EventArgs e)
        {
            try
            {
                await importGuard.RunImportAsync(
                    isDisposed: () => IsDisposed || Disposing,
                    readSelection: BuildImportSelection,
                    resolveOwner: () => ModalOwnerResolver.Resolve(this),
                    runImportAsync: async toOpen =>
                    {
                        var mainForm = Program.MainForm;
                        if (mainForm == null || mainForm.IsDisposed || mainForm.Disposing)
                            return;

                        OpenLevelImportOutcome outcome = await WorkspaceWorkflowCoordinator.RunOpenLevelImportAsync(
                            mainForm.RunWorkspaceActionAsync,
                            entries: toOpen,
                            beginPauseMatrixRecalculation: () =>
                            {
                                var renderer = Program.Renderer;
                                return renderer != null && !renderer.IsDisposed
                                    ? renderer.Assets.BeginPauseMatrixRecalculation()
                                    : null;
                            },
                            addArchiveEditorAsync: async (filePath, ct) =>
                                await mainForm.AddArchiveEditorAsync(filePath, recalculateMatrices: false, cancellationToken: ct) != null,
                            updateCloseAllState: importSuccessful =>
                            {
                                if (!mainForm.IsDisposed && !mainForm.Disposing)
                                {
                                    bool hasOpenArchives = Program.ArchiveManager?.ArchiveEditors.Count > 0;
                                    mainForm.SetCloseAllArchivesEnabled(
                                        OpenLevelHelper.ComputeCloseAllArchivesEnabled(importSuccessful, hasOpenArchives));
                                }
                            },
                            recalculateMatricesAfterImport: () =>
                            {
                                var currentMainForm = Program.MainForm;
                                var currentRenderer = Program.Renderer;
                                OpenLevelHelper.TryRecalculateMatricesAfterImport(
                                    mainFormIsNullOrDisposed: currentMainForm == null || currentMainForm.IsDisposed || currentMainForm.Disposing,
                                    rendererIsNullOrDisposed: currentRenderer == null || currentRenderer.IsDisposed,
                                    recalculateMatrices: () => currentRenderer.Assets.RecalculateAllMatrices(currentRenderer));
                            },
                            onEntryError: (entry, ex) =>
                            {
                                if (!IsDisposed && !Disposing)
                                {
                                    MessageBox.Show(
                                        ModalOwnerResolver.Resolve(this),
                                        $"{entry.Label} could not be opened: " + ex.Message,
                                        "Open failed",
                                        MessageBoxButtons.OK,
                                        MessageBoxIcon.Error);
                                }
                            },
                            setDialogEnabled: enabled =>
                            {
                                if (!IsDisposed && !Disposing)
                                    Enabled = enabled;
                            },
                            isDialogOrMainFormDisposed: () => IsDisposed || Disposing || mainForm.IsDisposed || mainForm.Disposing);

                        if (outcome.ShouldCloseDialog && !IsDisposed && !Disposing)
                        {
                            Close();
                        }
                    });
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                ShowUnexpectedError("Import failed", ex);
            }
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            Close();
        }

        private async Task DiscoverAndApplyCorrespondingFilesAsync(string filePath, bool findHip, bool findHop)
        {
            OpenLevelDiscoveryResult result = await coordinator.DiscoverCorrespondingFilesAsync(filePath, findHip, findHop);

            if (IsDisposed || Disposing || !result.IsApplicable || !coordinator.IsCurrentGeneration(result.Generation))
                return;

            if (!string.IsNullOrEmpty(result.HipPath))
            {
                txtHIP.Text = result.HipPath;
                chkHIP.Checked = true;
                txtHIP.SelectionStart = txtHIP.Text.Length;
                txtHIP.SelectionLength = 0;
            }

            if (!string.IsNullOrEmpty(result.HopPath))
            {
                txtHOP.Text = result.HopPath;
                chkHOP.Checked = true;
                txtHOP.SelectionStart = txtHOP.Text.Length;
                txtHOP.SelectionLength = 0;
            }

            if (!string.IsNullOrEmpty(result.BootHipPath))
            {
                txtBOOT.Text = result.BootHipPath;
                chkBOOT.Checked = true;
                txtBOOT.SelectionStart = txtBOOT.Text.Length;
                txtBOOT.SelectionLength = 0;
            }

            if (result.LocalizationEntries.Count > 0)
            {
                AddLocalizationPaths(result.LocalizationEntries.Select(entry => entry.FilePath));
            }

            RefreshImportButtonState();

            if (result.HasWarning && !IsDisposed && !Disposing)
            {
                MessageBox.Show(
                    ModalOwnerResolver.Resolve(this),
                    $"Could not scan corresponding level files: {result.ErrorMessage}",
                    "File scan warning",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private async void btnHIPSelect_Click(object sender, EventArgs e)
        {
            try
            {
                using OpenFileDialog dialog = new OpenFileDialog();
                dialog.Filter = "HIP Files|*.hip";
                dialog.Title = "Please choose a HIP file";

                if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
                {
                    if (IsDisposed || Disposing)
                        return;

                    txtHIP.Text = dialog.FileName;
                    chkHIP.Checked = true;
                    Text = $"Open Level - {Path.GetFileNameWithoutExtension(dialog.FileName)}";
                    txtHIP.SelectionStart = txtHIP.Text.Length;
                    txtHIP.SelectionLength = 0;
                    RefreshImportButtonState();

                    await DiscoverAndApplyCorrespondingFilesAsync(dialog.FileName, findHip: false, findHop: true);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                ShowUnexpectedError("Failed to scan level files", ex);
            }
        }

        private async void btnHOPSelect_Click(object sender, EventArgs e)
        {
            try
            {
                using OpenFileDialog dialog = new OpenFileDialog();
                dialog.Filter = "HOP Files|*.hop";
                dialog.Title = "Please choose a HOP file";

                if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
                {
                    if (IsDisposed || Disposing)
                        return;

                    txtHOP.Text = dialog.FileName;
                    chkHOP.Checked = true;
                    Text = $"Open Level - {Path.GetFileNameWithoutExtension(dialog.FileName)}";
                    txtHOP.SelectionStart = txtHOP.Text.Length;
                    txtHOP.SelectionLength = 0;
                    RefreshImportButtonState();

                    await DiscoverAndApplyCorrespondingFilesAsync(dialog.FileName, findHip: true, findHop: false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                ShowUnexpectedError("Failed to scan level files", ex);
            }
        }

        private void btnBOOTSelect_Click(object sender, EventArgs e)
        {
            try
            {
                using OpenFileDialog dialog = new OpenFileDialog();
                dialog.Filter = "BOOT HIP Files|BOOT.hip";
                dialog.Title = "Please choose a BOOT.HIP file";

                if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
                {
                    if (IsDisposed || Disposing)
                        return;

                    txtBOOT.Text = dialog.FileName;
                    chkBOOT.Checked = true;
                    txtBOOT.SelectionStart = txtBOOT.Text.Length;
                    txtBOOT.SelectionLength = 0;
                    RefreshImportButtonState();
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void checkBoxUpdated(object sender, EventArgs e)
        {
            RefreshImportButtonState();
        }

        private void checkBoxUpdatedInList(object sender, ItemCheckEventArgs e)
        {
            // ListView.ItemCheck fires before the checked state changes, so pass the transition explicitly.
            OpenLevelCheckTransition transition = e.NewValue == e.CurrentValue
                ? OpenLevelCheckTransition.None
                : e.NewValue == CheckState.Checked
                    ? OpenLevelCheckTransition.Checking
                    : OpenLevelCheckTransition.Unchecking;

            RefreshImportButtonState(transition);
        }

        private void btnAddLocalizationFile_Click(object sender, EventArgs e)
        {
            try
            {
                using OpenFileDialog dialog = new OpenFileDialog();
                dialog.Filter = "Localization HIP files|*.hip";
                dialog.Title = "Please choose one or more localization HIP files";
                dialog.Multiselect = true;

                if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
                {
                    if (IsDisposed || Disposing)
                        return;

                    AddLocalizationPaths(dialog.FileNames);
                    RefreshImportButtonState();
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void copyPathToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (lvwLocalization.SelectedIndices.Count == 0)
                return;

            string selectedPath = lvwLocalization.Items[lvwLocalization.SelectedIndices[0]].Text;
            OpenLevelCoordinator.TryCopySelectedPath(
                new[] { selectedPath },
                Clipboard.SetText,
                out _);
        }

        private void pastePathToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (OpenLevelCoordinator.TryReadClipboardPath(Clipboard.GetText, out string pastedPath, out _))
            {
                AddLocalizationPaths(new[] { pastedPath });
                RefreshImportButtonState();
            }
        }

        private void ctxLocalization_Opening(object sender, CancelEventArgs e)
        {
            copyPathToolStripMenuItem.Enabled = lvwLocalization.SelectedIndices.Count > 0
                                                && lvwLocalization.Items.Count > 0;
        }

        private void btnResetAll_Click(object sender, EventArgs e)
        {
            coordinator.CancelActiveScan();
            txtHOP.Text = txtHIP.Text = txtBOOT.Text = string.Empty;
            chkHIP.Checked = chkHOP.Checked = chkBOOT.Checked = false;
            lvwLocalization.Items.Clear();
            RefreshImportButtonState();
            Text = "Open Level";
        }

        private void lvwLocalization_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete && lvwLocalization.SelectedIndices.Count > 0)
            {
                lvwLocalization.BeginUpdate();
                try
                {
                    for (int i = lvwLocalization.SelectedIndices.Count - 1; i >= 0; i--)
                        lvwLocalization.Items.RemoveAt(lvwLocalization.SelectedIndices[i]);
                }
                finally
                {
                    lvwLocalization.EndUpdate();
                }

                RefreshImportButtonState();
            }
        }
    }
}
