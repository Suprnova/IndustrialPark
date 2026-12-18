using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class OpenLevel : OwnerFocusForm
    {
        public OpenLevel()
        {
            InitializeComponent();
        }

        private string _getLocalizationImageKeyFromFilename(string filename) =>
            OpenLevelHelper.GetLocalizationImageKeyFromFilename(filename);

        private async void btnImport_Click(object sender, EventArgs e)
        {
            // Check for duplicates and warn as necessary
            List<string> files = new List<string>();
            
            // Only add the files that are checked
            if (chkHIP.Checked)
                files.Add(txtHIP.Text);
            if (chkHOP.Checked)
                files.Add(txtHOP.Text);
            if (chkBOOT.Checked)
                files.Add(txtBOOT.Text);
            
            foreach (var item in lvwLocalization.CheckedItems)
            {
                files.Add(((ListViewItem)item).Text);
            }

            if (files.Count != files.Distinct().Count())
            {
                if (MessageBox.Show("Are you sure you want to open duplicate files?",
                    "Duplicate files detected",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) == DialogResult.No)
                {
                    return;
                }
            }

            var toOpen = new List<OpenLevelImportEntry>();
            if (chkHIP.Checked && txtHIP.TextLength > 0)
                toOpen.Add(new OpenLevelImportEntry(txtHIP.Text, "HIP", UpdateCloseAll: true));
            if (chkHOP.Checked && txtHOP.TextLength > 0)
                toOpen.Add(new OpenLevelImportEntry(txtHOP.Text, "HOP", UpdateCloseAll: false));
            if (chkBOOT.Checked && txtBOOT.TextLength > 0)
                toOpen.Add(new OpenLevelImportEntry(txtBOOT.Text, "BOOT.HIP", UpdateCloseAll: false));
            foreach (var item in lvwLocalization.CheckedItems)
                toOpen.Add(new OpenLevelImportEntry(((ListViewItem)item).Text, "Localization file", UpdateCloseAll: false));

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
                    MessageBox.Show($"{entry.Label} could not be opened: " + ex.Message, "Open failed", MessageBoxButtons.OK, MessageBoxIcon.Error),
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
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void _findCorrespondingFiles(string filePath, bool findHIP, bool findHOP)
        {
            string directory = Path.GetDirectoryName(filePath);
            string baseName = Path.GetFileNameWithoutExtension(filePath);

            // Try to find HIP
            if (findHIP && !string.IsNullOrEmpty(directory))
            {
                string hipPath = Path.Combine(directory, baseName + ".HIP");
                if (File.Exists(hipPath))
                {
                    txtHIP.Text = hipPath;
                    chkHIP.Checked = true;

                    txtHIP.SelectionStart = txtHIP.Text.Length;
                    txtHIP.SelectionLength = 0;
                }
            }

            // Try to find HOP
            if (findHOP && !string.IsNullOrEmpty(directory))
            {
                string hopPath = Path.Combine(directory, baseName + ".HOP");
                if (File.Exists(hopPath))
                {
                    txtHOP.Text = hopPath;
                    chkHOP.Checked = true;

                    txtHOP.SelectionStart = txtHOP.Text.Length;
                    txtHOP.SelectionLength = 0;
                }
            }

            if (OpenLevelHelper.TryGetBootHipPath(filePath, File.Exists, out string bootHipPath))
            {
                txtBOOT.Text = bootHipPath;
                chkBOOT.Checked = true;

                txtBOOT.SelectionStart = txtBOOT.Text.Length;
                txtBOOT.SelectionLength = 0;
            }

            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            {
                Regex regex = OpenLevelHelper.CreateLocalizationRegex(filePath);

                // Find localization files
                lvwLocalization.BeginUpdate();
                try
                {
                    foreach (string fileName in Directory.GetFiles(directory))
                    {
                        if (OpenLevelHelper.IsMatchingLocalizationFile(regex, fileName))
                        {
                            var item = new ListViewItem()
                            {
                                Text = fileName,
                                Checked = true,
                                ImageKey = _getLocalizationImageKeyFromFilename(fileName)
                            };
                            lvwLocalization.Items.Add(item);
                        }
                    }
                }
                finally
                {
                    lvwLocalization.EndUpdate();
                }
            }

            checkBoxUpdated(null, null);
        }

        private void btnHIPSelect_Click(object sender, EventArgs e)
        {
            using OpenFileDialog dialog = new OpenFileDialog();
            dialog.Filter = "HIP Files|*.hip";
            dialog.Title = "Please choose a HIP file";

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                txtHIP.Text = dialog.FileName;
                chkHIP.Checked = true;
                Text = $"Open Level - {Path.GetFileNameWithoutExtension(dialog.FileName)}";
                txtHIP.SelectionStart = txtHIP.Text.Length;
                txtHIP.SelectionLength = 0;

                _findCorrespondingFiles(dialog.FileName, false, true);
            }
        }

        private void btnHOPSelect_Click(object sender, EventArgs e)
        {
            using OpenFileDialog dialog = new OpenFileDialog();
            dialog.Filter = "HOP Files|*.hop";
            dialog.Title = "Please choose a HOP file";

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                txtHOP.Text = dialog.FileName;
                chkHOP.Checked = true;
                Text = $"Open Level - {Path.GetFileNameWithoutExtension(dialog.FileName)}";
                txtHOP.SelectionStart = txtHOP.Text.Length;
                txtHOP.SelectionLength = 0;

                _findCorrespondingFiles(dialog.FileName, true, false);
            }
        }

        private void btnBOOTSelect_Click(object sender, EventArgs e)
        {
            using OpenFileDialog dialog = new OpenFileDialog();
            dialog.Filter = "BOOT HIP Files|BOOT.hip";
            dialog.Title = "Please choose a BOOT.HIP file";

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                txtBOOT.Text = dialog.FileName;
                chkBOOT.Checked = true;
                txtBOOT.SelectionStart = txtBOOT.Text.Length;
                txtBOOT.SelectionLength = 0;
            }
        }

        private void checkBoxUpdated(object sender, EventArgs e)
        {
            btnImport.Enabled = chkHIP.Checked && txtHIP.Text.Length > 0
                || chkHOP.Checked && txtHOP.Text.Length > 0
                || chkBOOT.Checked && txtBOOT.Text.Length > 0
                || lvwLocalization.CheckedItems.Count > 0;
        }

        private void checkBoxUpdatedInList(object sender, ItemCheckEventArgs e)
        {
            // This is different to the above event handler since the CheckedListBox's
            // ItemCheck event is fired before the state is changed, instead of
            // after, like the regular checkboxes.
            btnImport.Enabled = chkHIP.Checked && txtHIP.Text.Length > 0
                || chkHOP.Checked && txtHOP.Text.Length > 0
                || chkBOOT.Checked && txtBOOT.Text.Length > 0
                || (e.NewValue == CheckState.Checked)
                || (e.NewValue == CheckState.Unchecked && lvwLocalization.CheckedItems.Count > 1);
        }

        private void btnAddLocalizationFile_Click(object sender, EventArgs e)
        {
            using OpenFileDialog dialog = new OpenFileDialog();
            dialog.Filter = "Localization HIP files|*.hip";
            dialog.Title = "Please choose one or more localization HIP files";
            dialog.Multiselect = true;

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                lvwLocalization.BeginUpdate();
                try
                {
                    foreach (string file in dialog.FileNames)
                    {
                        var item = new ListViewItem()
                        {
                            Text = file,
                            Checked = true,
                            ImageKey = _getLocalizationImageKeyFromFilename(file)
                        };
                        lvwLocalization.Items.Add(item);
                    }
                }
                finally
                {
                    lvwLocalization.EndUpdate();
                }
            }
        }

        private void copyPathToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Clipboard.SetText(lvwLocalization.Items[lvwLocalization.SelectedIndices[0]].Text);
        }

        private void pastePathToolStripMenuItem_Click(object sender, EventArgs e)
        {
            string clipboardText = Clipboard.GetText();

            var item = new ListViewItem()
            {
                Text = clipboardText,
                Checked = true,
                ImageKey = _getLocalizationImageKeyFromFilename(clipboardText)
            };
            lvwLocalization.Items.Add(item);
        }

        private void ctxLocalization_Opening(object sender, CancelEventArgs e)
        {
            copyPathToolStripMenuItem.Enabled = lvwLocalization.SelectedIndices.Count > 0
                                                && lvwLocalization.Items.Count > 0;
        }

        private void btnResetAll_Click(object sender, EventArgs e)
        {
            txtHOP.Text = txtHIP.Text = txtBOOT.Text = string.Empty;
            lvwLocalization.Items.Clear();
            checkBoxUpdated(sender, e);
            Text = "Open Level";
        }

        private void lvwLocalization_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete && lvwLocalization.SelectedIndices.Count > 0)
            {
                lvwLocalization.Items.RemoveAt(lvwLocalization.SelectedIndices[0]);
            }
        }
    }
}
