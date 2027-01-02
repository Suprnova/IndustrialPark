using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow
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
            if (IsDisposed || Disposing || Program.UndoBuffer == null)
                return;

            bool canUndo = Program.UndoBuffer.CanUndo;
            bool canRedo = Program.UndoBuffer.CanRedo;
            UiThreadMarshaler.Post(this, () =>
            {
                if (toolStripButtonUndo != null && !toolStripButtonUndo.IsDisposed)
                    toolStripButtonUndo.Enabled = canUndo;
                if (toolStripButtonRedo != null && !toolStripButtonRedo.IsDisposed)
                    toolStripButtonRedo.Enabled = canRedo;
            });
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
                string displayName = ToolbarStateCoordinator.ResolveArchiveDisplayName(filePath, ae.Text);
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
                var layerState = ToolbarStateCoordinator.ResolveLayerDropdownState(ae?.archive != null, ae?.archive?.AutoLayers ?? false);
                toolStripComboBoxLayer.Enabled = layerState.Enabled;
                toolStripComboBoxLayer.ToolTipText = layerState.ToolTipText;
                if (layerState.Enabled)
                {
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

            switch (ToolbarStateCoordinator.DetermineArchiveUpdateKind(sender.Targeted, ToolbarActiveArchiveEditor == sender))
            {
                case ToolbarArchiveUpdateKind.RefreshArchives:
                    UpdateToolbarArchives();
                    break;
                case ToolbarArchiveUpdateKind.RefreshLayers:
                    UpdateToolbarLayers();
                    break;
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

        private static AssetKind[] DefaultToolbarAssetTypes => ToolbarStateCoordinator.DefaultToolbarAssetTypes;

        // Asset types with a visibility button on the toolbar, in toolbar order
        private readonly List<AssetKind> toolbarAssetTypes = new List<AssetKind>();

        internal static IEnumerable<AssetKind> ParseToolbarAssetTypes(IEnumerable<string> names, IAssetVisibilityRegistry registry = null) =>
            ToolbarStateCoordinator.ParseToolbarAssetTypes(names, registry);

        /// <summary>
        /// Replaces the toolbar's visibility buttons with one per asset type (up to MaxToolbarAssetTypes), placed after the type chooser.
        /// </summary>
        private void SetToolbarAssetTypes(IEnumerable<AssetKind> assetTypes)
        {
            // Callers may pass a query over toolbarAssetTypes, which is cleared below, so evaluate it first
            var newAssetTypes = ToolbarStateCoordinator.NormalizeToolbarAssetTypes(assetTypes, visibilityRegistry);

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

        private ToolbarAssetTypeChooserController toolbarAssetTypeChooser;

        private void SetupToolbarAssetTypeChooser()
        {
            toolbarAssetTypeChooser?.Dispose();
            toolbarAssetTypeChooser = new ToolbarAssetTypeChooserController(
                toolStripDropDownButtonShowTypes,
                getSelectedAssetTypes: () => toolbarAssetTypes,
                applySelectedAssetTypes: SetToolbarAssetTypes,
                getRegisteredAssetKinds: () => visibilityRegistry.RegisteredAssetKinds,
                isUpdatingToolbar: () => updatingToolbar,
                setUpdatingToolbar: value => updatingToolbar = value);
        }

        private void DisposeToolbarAssetTypeChooser()
        {
            if (toolbarAssetTypeChooser != null)
            {
                toolbarAssetTypeChooser.Dispose();
                toolbarAssetTypeChooser = null;
            }
        }

        private void toolStripDropDownButtonShowTypes_DropDownOpening(object sender, EventArgs e)
        {
            toolbarAssetTypeChooser?.PopulateOnDropDownOpening();
        }

        private void toolStripButtonShow_Click(object sender, EventArgs e)
        {
            var assetType = toolbarVisibilityButtons[(ToolStripButton)sender];

            bool isHidden = visibilityRegistry.ToggleHidden(assetType);

            assetVisibilityMenuController?.SetKindChecked(assetType, !isHidden);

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
                entry.Key.ToolTipText = ToolbarStateCoordinator.FormatVisibilityButtonTooltip(name, isHidden);
            }
        }

        #endregion

        #region Editing and testing

        private void toolStripButtonDropToGround_Click(object sender, EventArgs e) => Program.ArchiveManager.DropSelectedAssets();

        private void toolStripButtonWireframe_Click(object sender, EventArgs e) => wireframeToolStripMenuItem.PerformClick();

        private void toolStripButtonLightKit_Click(object sender, EventArgs e) => lightKitToolStripMenuItem.PerformClick();

        private void toolStripButtonSaveAll_Click(object sender, EventArgs e) => saveAllOpenHIPsToolStripMenuItem_Click(sender, e);

        private void toolStripButtonRunGame_Click(object sender, EventArgs e) => launchGameToolStripMenuItem_Click(sender, e);

        #endregion
    }
}
