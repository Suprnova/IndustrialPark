using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class MainForm
    {
        // The toolbar items are created in MainForm.Designer.cs; this file holds their behaviour.

        private Dictionary<GizmoMode, ToolStripButton> toolbarGizmoButtons;
        private Dictionary<ToolStripButton, AssetKind> toolbarVisibilityButtons;
        private bool updatingToolbar = false;

        private void SetupToolbar()
        {
            toolStripMain.Renderer = new SmoothImageToolStripRenderer();

            toolbarGizmoButtons = new Dictionary<GizmoMode, ToolStripButton>
            {
                { GizmoMode.Position, toolStripButtonGizmoPosition },
                { GizmoMode.Rotation, toolStripButtonGizmoRotation },
                { GizmoMode.Scale, toolStripButtonGizmoScale },
                { GizmoMode.PositionLocal, toolStripButtonGizmoPositionLocal },
            };

            SetupToolbarAssetTypeChooser();
            SetToolbarAssetTypes(DefaultToolbarAssetTypes);

            Program.UndoBuffer.Changed += UpdateToolbarUndoButtons;

            UpdateToolbarUndoButtons();
            UpdateToolbarArchives();
            UpdateToolbarGizmoButtons(gizmoManager.CurrentGizmoMode);
            UpdateToolbarVisibilityButtons();
            toolStripButtonWireframe.Checked = wireframeToolStripMenuItem.Checked;

            // The menu item is toggled by its click, the L key and project loading, so follow its checked state
            lightKitToolStripMenuItem.CheckedChanged += (sender, e) =>
                toolStripButtonLightKit.Checked = lightKitToolStripMenuItem.Checked;
            toolStripButtonLightKit.Checked = lightKitToolStripMenuItem.Checked;
        }

        private void showToolbarToolStripMenuItem_Click(object sender, EventArgs e)
        {
            SetToolbarVisible(!showToolbarToolStripMenuItem.Checked);
        }

        private void SetToolbarVisible(bool visible)
        {
            showToolbarToolStripMenuItem.Checked = visible;
            toolStripMain.Visible = visible;
            
            dockTargetArchiveEditorToolStripMenuItem.Enabled = ShowToolbar;
            dockTargetArchiveEditorToolStripMenuItem.Checked = ShowToolbar && AutoDockArchiveEditors;

            RefreshAssetListDock();
        }

        public bool ShowToolbar => showToolbarToolStripMenuItem.Checked;

        #region Undo and redo

        private void UpdateToolbarUndoButtons()
        {
            toolStripButtonUndo.Enabled = Program.UndoBuffer.CanUndo;
            toolStripButtonRedo.Enabled = Program.UndoBuffer.CanRedo;
        }

        private void toolStripButtonUndo_Click(object sender, EventArgs e) => Program.UndoBuffer.Undo();

        private void toolStripButtonRedo_Click(object sender, EventArgs e) => Program.UndoBuffer.Redo();

        #endregion

        #region Archive and layer

        internal sealed class ToolbarArchiveEntry
        {
            public ArchiveEditor Editor { get; }
            public string DisplayName { get; }

            public ToolbarArchiveEntry(ArchiveEditor editor, string displayName)
            {
                Editor = editor ?? throw new ArgumentNullException(nameof(editor));
                DisplayName = displayName ?? string.Empty;
            }

            public override string ToString() => DisplayName;
        }

        internal static (List<ToolbarArchiveEntry> Entries, int SelectedIndex) BuildToolbarArchiveEntries(IEnumerable<ArchiveEditor> editors)
        {
            var entries = new List<ToolbarArchiveEntry>();
            int selectedIndex = -1;

            if (editors == null)
                return (entries, selectedIndex);

            foreach (var ae in editors)
            {
                if (ae?.archive == null)
                    continue;

                string filePath = ae.GetCurrentFilePath();
                string displayName = string.IsNullOrEmpty(filePath) ? ae.Text : Path.GetFileName(filePath);
                entries.Add(new ToolbarArchiveEntry(ae, displayName));
                if (selectedIndex == -1 && ae.Targeted)
                    selectedIndex = entries.Count - 1;
            }

            return (entries, selectedIndex);
        }

        internal static ArchiveEditor ResolveToolbarActiveArchiveEditor(object selectedItem) =>
            selectedItem is ToolbarArchiveEntry entry ? entry.Editor : null;

        /// <summary>
        /// Rebuilds the archive dropdown from the open archive editors and selects the one with Target.
        /// </summary>
        public void UpdateToolbarArchives()
        {
            if (toolbarGizmoButtons == null || updatingToolbar)
                return;

            updatingToolbar = true;
            try
            {
                var (entries, selectedIndex) = BuildToolbarArchiveEntries(ArchiveEditors);
                toolStripComboBoxArchive.BeginUpdate();
                try
                {
                    toolStripComboBoxArchive.Items.Clear();
                    foreach (var entry in entries)
                        toolStripComboBoxArchive.Items.Add(entry);
                }
                finally
                {
                    toolStripComboBoxArchive.EndUpdate();
                }

                toolStripComboBoxArchive.SelectedIndex = selectedIndex;
                toolStripComboBoxArchive.Enabled = toolStripComboBoxArchive.Items.Count > 0;
            }
            finally
            {
                updatingToolbar = false;
            }

            UpdateToolbarLayers();
        }

        private ArchiveEditor ToolbarActiveArchiveEditor =>
            ResolveToolbarActiveArchiveEditor(toolStripComboBoxArchive.SelectedItem);

        /// <summary>
        /// Rebuilds the layer dropdown from the active archive. Disabled when there is no active archive or it has no layers.
        /// </summary>
        private void UpdateToolbarLayers()
        {
            if (toolbarGizmoButtons == null || updatingToolbar)
                return;

            updatingToolbar = true;
            try
            {
                toolStripComboBoxLayer.Items.Clear();

                var ae = ToolbarActiveArchiveEditor;
                if (ae == null || ae.archive == null || ae.archive.AutoLayers)
                {
                    toolStripComboBoxLayer.Enabled = false;
                    toolStripComboBoxLayer.ToolTipText = (ae?.archive?.AutoLayers ?? false) ? "This archive has no layers" : "No active archive";
                }
                else
                {
                    toolStripComboBoxLayer.Enabled = true;
                    toolStripComboBoxLayer.ToolTipText = "Active layer of the target archive: templates and pasted assets are placed here";
                    toolStripComboBoxLayer.Items.AddRange(ae.LayerNames.ToArray());
                    toolStripComboBoxLayer.SelectedIndex = ae.SelectedLayerIndex;
                }
            }
            finally
            {
                updatingToolbar = false;
            }
        }

        private void toolStripComboBoxArchive_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (updatingToolbar)
                return;

            ToolbarActiveArchiveEditor?.SetTargetedOn();
            UpdateToolbarLayers();
            renderPanel.Focus();
        }

        private void toolStripComboBoxLayer_DropDown(object sender, EventArgs e)
        {
            // Layers may have been added or renamed in the archive editor
            UpdateToolbarLayers();
        }

        private void toolStripComboBoxLayer_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (updatingToolbar)
                return;

            var ae = ToolbarActiveArchiveEditor;
            if (ae != null && ae.archive != null && !ae.archive.AutoLayers)
            {
                updatingToolbar = true;
                try
                {
                    ae.SelectedLayerIndex = toolStripComboBoxLayer.SelectedIndex;
                }
                finally
                {
                    updatingToolbar = false;
                }
            }
            renderPanel.Focus();
        }

        private void toolStripComboBox_DropDownClosed(object sender, EventArgs e)
        {
            // Give keyboard focus back to the 3D view so camera keys work
            renderPanel.Focus();
        }

        /// <summary>
        /// Called by an archive editor when its Template Focus or selected layer changes.
        /// </summary>
        private void ArchiveEditor_ToolbarStateChanged(ArchiveEditor sender)
        {
            if (updatingToolbar)
                return;

            if (sender.Targeted && ToolbarActiveArchiveEditor != sender)
                UpdateToolbarArchives();
            else if (ToolbarActiveArchiveEditor == sender)
            {
                if (sender.Targeted)
                    UpdateToolbarLayers();
                else
                    UpdateToolbarArchives();
            }
        }

        #endregion

        #region Gizmos

        private void UpdateToolbarGizmoButtons(GizmoMode mode)
        {
            if (toolbarGizmoButtons == null)
                return;

            foreach (var entry in toolbarGizmoButtons)
                entry.Value.Checked = entry.Key == mode;
        }

        private void toolStripButtonGizmoPosition_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.Position);

        private void toolStripButtonGizmoRotation_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.Rotation);

        private void toolStripButtonGizmoScale_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.Scale);

        private void toolStripButtonGizmoPositionLocal_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.PositionLocal);

        #endregion

        #region Asset visibility

        private const int MaxToolbarAssetTypes = 10;

        private static readonly AssetKind[] DefaultToolbarAssetTypes =
        {
            AssetType.Trigger,
            AssetType.Volume,
            AssetType.MovePoint,
            AssetType.SoundFX,
            AssetType.SoundEffect,
        };

        // Asset types with a visibility button on the toolbar, in toolbar order
        private readonly List<AssetKind> toolbarAssetTypes = new List<AssetKind>();

        /// <summary>
        /// Converts saved asset type names to editor AssetKinds, dropping unknown names, types without a visibility toggle and duplicates.
        /// Recognizes both legacy Industrial Park names (e.g. SFX, SDFX, TeleportBox) and canonical EvilHop names.
        /// </summary>
        internal static IEnumerable<AssetKind> ParseToolbarAssetTypes(IEnumerable<string> names, IAssetVisibilityRegistry registry = null)
        {
            var activeRegistry = registry ?? LegacyAssetVisibilityRegistry.Instance;
            foreach (var name in names)
                if (LegacyAssetNameTable.TryParse(name, out AssetKind assetKind) && activeRegistry.Contains(assetKind))
                    yield return assetKind;
        }

        /// <summary>
        /// Replaces the toolbar's visibility buttons with one per asset type (up to MaxToolbarAssetTypes), placed after the type chooser.
        /// </summary>
        private void SetToolbarAssetTypes(IEnumerable<AssetKind> assetTypes)
        {
            // Callers may pass a query over toolbarAssetTypes, which is cleared below, so evaluate it first
            var newAssetTypes = assetTypes.Where(visibilityRegistry.Contains).Distinct().Take(MaxToolbarAssetTypes).ToList();

            toolStripMain.SuspendLayout();

            if (toolbarVisibilityButtons != null)
                foreach (var button in toolbarVisibilityButtons.Keys)
                {
                    toolStripMain.Items.Remove(button);
                    button.Dispose();
                }

            toolbarAssetTypes.Clear();
            toolbarAssetTypes.AddRange(newAssetTypes);

            toolbarVisibilityButtons = new Dictionary<ToolStripButton, AssetKind>();
            int index = toolStripMain.Items.IndexOf(toolStripDropDownButtonShowTypes) + 1;
            foreach (var assetType in toolbarAssetTypes)
            {
                var button = new ToolStripButton { DisplayStyle = ToolStripItemDisplayStyle.Text };
                button.Click += toolStripButtonShow_Click;
                toolStripMain.Items.Insert(index++, button);
                toolbarVisibilityButtons.Add(button, assetType);
            }

            toolStripMain.ResumeLayout();

            UpdateToolbarVisibilityButtons();
        }

        private const int ToolbarAssetTypeListMaxHeight = 400;

        // The type chooser is a scrollable checked list hosted in the dropdown; a plain menu this long can only page with arrow buttons
        private CheckedListBox toolbarAssetTypeList;
        private ToolStripControlHost toolbarAssetTypeListHost;
        private ToolStripLabel toolbarAssetTypeCountLabel;

        // Asset types in the same order as the items of toolbarAssetTypeList
        private readonly List<AssetKind> toolbarAssetTypeChoices = new List<AssetKind>();

        private void SetupToolbarAssetTypeChooser()
        {
            toolbarAssetTypeList = new CheckedListBox
            {
                CheckOnClick = true,
                BorderStyle = BorderStyle.None,
                IntegralHeight = false,
            };
            toolbarAssetTypeList.ItemCheck += toolbarAssetTypeList_ItemCheck;

            toolbarAssetTypeListHost = new ToolStripControlHost(toolbarAssetTypeList)
            {
                AutoSize = false,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
            };

            toolbarAssetTypeCountLabel = new ToolStripLabel { Margin = new Padding(4, 2, 4, 2) };

            var dropDown = new ToolStripDropDown { Padding = new Padding(1) };
            dropDown.Items.AddRange(new ToolStripItem[] { toolbarAssetTypeListHost, toolbarAssetTypeCountLabel });
            dropDown.Opened += (sender, e) => toolbarAssetTypeList.Focus(); // so the mouse wheel scrolls the list
            toolStripDropDownButtonShowTypes.DropDown = dropDown;
        }

        private void toolStripDropDownButtonShowTypes_DropDownOpening(object sender, EventArgs e)
        {
            var choices = visibilityRegistry.RegisteredAssetKinds
                .Select(t => (assetType: t, name: AssetTypeContainer.AssetTypeToString(t)))
                .OrderBy(t => t.name)
                .ToList();

            updatingToolbar = true;
            try
            {
                toolbarAssetTypeChoices.Clear();
                toolbarAssetTypeList.BeginUpdate();
                try
                {
                    toolbarAssetTypeList.Items.Clear();
                    foreach (var (assetType, name) in choices)
                    {
                        toolbarAssetTypeChoices.Add(assetType);
                        toolbarAssetTypeList.Items.Add(name, toolbarAssetTypes.Contains(assetType));
                    }
                }
                finally
                {
                    toolbarAssetTypeList.EndUpdate();
                }
            }
            finally
            {
                updatingToolbar = false;
            }

            // Wide enough for the longest name plus the check box and scroll bar; tall enough for every item up to the maximum height
            int textWidth = choices.Count > 0
                ? choices.Max(t => TextRenderer.MeasureText(t.name, toolbarAssetTypeList.Font).Width)
                : TextRenderer.MeasureText("No asset types", toolbarAssetTypeList.Font).Width;
            int width = textWidth + SystemInformation.MenuCheckSize.Width + SystemInformation.VerticalScrollBarWidth + 12;
            int height = Math.Max(toolbarAssetTypeList.ItemHeight, Math.Min(choices.Count * toolbarAssetTypeList.ItemHeight, ToolbarAssetTypeListMaxHeight));
            toolbarAssetTypeListHost.Size = new System.Drawing.Size(width, height);

            UpdateToolbarAssetTypeCountLabel();
        }

        private void toolbarAssetTypeList_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (updatingToolbar)
                return;

            var assetType = toolbarAssetTypeChoices[e.Index];

            // New types go at the end so the existing buttons don't move
            if (e.NewValue == CheckState.Unchecked)
                SetToolbarAssetTypes(toolbarAssetTypes.Where(t => t != assetType));
            else if (toolbarAssetTypes.Count < MaxToolbarAssetTypes)
                SetToolbarAssetTypes(toolbarAssetTypes.Append(assetType));
            else
                e.NewValue = CheckState.Unchecked; // the toolbar is full

            UpdateToolbarAssetTypeCountLabel();
        }

        private void UpdateToolbarAssetTypeCountLabel()
        {
            toolbarAssetTypeCountLabel.Text = toolbarAssetTypes.Count >= MaxToolbarAssetTypes
                ? $"{MaxToolbarAssetTypes} of {MaxToolbarAssetTypes} selected (untick one to add another)"
                : $"{toolbarAssetTypes.Count} of {MaxToolbarAssetTypes} selected";
        }

        private void toolStripButtonShow_Click(object sender, EventArgs e)
        {
            var assetType = toolbarVisibilityButtons[(ToolStripButton)sender];

            bool isHidden = visibilityRegistry.ToggleHidden(assetType);

            if (assetViewToolStripMenuItems != null)
                foreach (var item in assetViewToolStripMenuItems)
                    if ((AssetKind)item.Tag == assetType)
                        item.Checked = !isHidden;

            UpdateToolbarVisibilityButtons();
        }

        /// <summary>
        /// Syncs the toolbar's visibility buttons with the visibility registry (which the Display menu also changes).
        /// </summary>
        private void UpdateToolbarVisibilityButtons()
        {
            if (toolbarVisibilityButtons == null)
                return;

            foreach (var entry in toolbarVisibilityButtons)
            {
                bool isHidden = visibilityRegistry.IsHidden(entry.Value);
                string name = AssetTypeContainer.AssetTypeToString(entry.Value);
                entry.Key.Text = name;
                entry.Key.Checked = !isHidden;
                entry.Key.ToolTipText = (isHidden ? "Show " : "Hide ") + name;
            }
        }

        #endregion

        #region Editing and testing

        private void toolStripButtonDropToGround_Click(object sender, EventArgs e) => Program.ArchiveManager.DropSelectedAssets();

        private void toolStripButtonWireframe_Click(object sender, EventArgs e) => wireframeToolStripMenuItem.PerformClick();

        private void toolStripButtonLightKit_Click(object sender, EventArgs e) => lightKitToolStripMenuItem.PerformClick();

        private void toolStripButtonSaveAll_Click(object sender, EventArgs e) => saveAllOpenHIPsToolStripMenuItem_Click(sender, e);

        private void toolStripButtonRunGame_Click(object sender, EventArgs e) => launchGameToolStripMenuItem_Click(sender, e);

        private async void toolStripButtonSaveAllAndRun_Click(object sender, EventArgs e)
        {
            toolStripButtonSaveAllAndRun.Enabled = false;
            try
            {
                // Save asynchronously before launching the game so all files are written first without blocking the UI
                foreach (var ae in ArchiveEditors.ToList())
                {
                    if (IsDisposed || Disposing || formClosingCts.IsCancellationRequested)
                        return;

                    if (ae.UnsavedChanges && !await ae.SaveAsync(formClosingCts.Token))
                    {
                        if (!IsDisposed && !Disposing)
                            MessageBox.Show($"{Path.GetFileName(ae.GetCurrentFilePath())} was not saved, so the game was not started.",
                                "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }

                if (!IsDisposed && !Disposing)
                    launchGameToolStripMenuItem_Click(sender, e);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    MessageBox.Show($"Failed to save archives before running game: {ex.Message}",
                        "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    toolStripButtonSaveAllAndRun.Enabled = true;
            }
        }

        #endregion
    }
}
