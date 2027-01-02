using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using IndustrialPark.Undo;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Undo.Actions;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private bool autoLayersForGroupBox = false;

    private void autoLayersToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        using (BeginTransactionScope())
        {
            archive.Transformer.SetAutoLayers(!autoLayersToolStripMenuItem.Checked);
        }
    }

    private void buildLayersToolStripMenuItem_Click(object sender, EventArgs e) => BuildLayersClick(false);

    private void buildLegacyToolStripMenuItem_Click(object sender, EventArgs e) => BuildLayersClick(true);

    private void BuildLayersClick(bool legacy)
    {
        if (!CanMutateSynchronously() || archive.AutoLayers)
            return;

        bool built;
        using (BeginTransactionScope())
        {
            built = archive.Transformer.BuildLayers(legacy);
        }

        if (built)
        {
            PopulateLayerComboBox();
            SelectFirstLayer();
            PopulateAssetListAndComboBox();
        }
    }

    private void renameLayerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously() || SelectedLayerIndex == -1)
            return;

        var index = SelectedLayerIndex;
        ArchiveEditorPromptWorkflows.TryRenameLayerWithArchiveGuard(
            isBusy: () => (asyncOperationHost?.IsRunning ?? false)
                || (operationRunner?.IsRunning ?? false)
                || (operationRunner?.HasActiveOperation ?? false),
            isDisposed: () => IsDisposed,
            isDisposing: () => Disposing,
            isClosing: () => isClosingEditor || (teardownCoordinator?.IsClosing ?? false),
            getCurrentArchive: () => archive,
            layerIndex: index,
            showRenameDialog: (capturedArchive, layerIndex) =>
            {
                using var renameLayer = new RenameLayer(capturedArchive.GetLayerName(layerIndex));
                return (renameLayer.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK, renameLayer.LayerName);
            },
            beginTransactionScope: BeginTransactionScope);
    }

    private void legacySaveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        bool isLegacy = ((ToolStripMenuItem)sender).Checked;
        bool previousLegacy = archive.LegacySave;

        using (BeginTransactionScope())
        {
            if (isLegacy && archive.AutoLayers && !archive.Transformer.SetAutoLayers(false))
            {
                SetMenuItemsEnabled();
                return;
            }

            if (previousLegacy != isLegacy)
            {
                archive.LegacySave = isLegacy;
                WinFormsArchiveHost.Instance.Undo.AddActionToTransaction(
                    this,
                    new LegacySaveChangedAction(archive, previousLegacy, isLegacy));
            }
        }

        SetMenuItemsEnabled();
    }

    private void comboBoxLayers_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff || archive == null || archive.AutoLayers)
            return;

        ResetSearchFilterState(SelectedLayerIndex);

        using (BeginUiMutation())
        {
            if (SelectedLayerIndex == -1 && !archive.AutoLayers)
            {
                comboBoxLayerTypes.SelectedItem = null;

                comboBoxAssetTypes.Items.Clear();
                comboBoxAssetTypes.SelectedIndex = -1;
                PopulateAssetList();
            }
            else
            {
                ShowSelectedLayerType();
                PopulateAssetListAndComboBox();
            }
        }
    }

    internal static bool TryResolveLayerTypeSelection(
        bool programIsChangingStuff,
        bool canMutateSynchronously,
        Archive archive,
        int selectedLayerIndex,
        object selectedItem,
        out LayerType layerType)
    {
        layerType = default;
        if (programIsChangingStuff
            || !canMutateSynchronously
            || archive == null
            || archive.AutoLayers
            || selectedLayerIndex < 0
            || selectedLayerIndex >= archive.LayerCount
            || selectedItem is not LayerType resolvedType)
        {
            return false;
        }

        layerType = resolvedType;
        return true;
    }

    private void comboBoxLayerTypes_SelectedIndexChanged(object sender, EventArgs e)
    {
        int layerIndex = SelectedLayerIndex;
        if (!TryResolveLayerTypeSelection(
                programIsChangingStuff,
                CanMutateSynchronously(),
                archive,
                layerIndex,
                comboBoxLayerTypes.SelectedItem,
                out LayerType layerType))
            return;

        using (BeginTransactionScope())
        {
            archive.SetLayerType(layerIndex, layerType);
            if (layerIndex < comboBoxLayers.Items.Count)
            {
                using (BeginUiMutation())
                {
                    comboBoxLayers.Items[layerIndex] = archive.LayerToString(layerIndex);
                }
            }
        }
    }

    private void buttonAddLayer_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        try
        {
            int index;
            using (BeginTransactionScope())
            {
                index = archive.AddLayer();
            }

            refreshCoordinator.RequestedLayerIndex = index;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Unable to add layer: " + ex.Message);
        }
    }

    private void buttonRemoveLayer_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        if (!ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => (asyncOperationHost?.IsRunning ?? false)
                    || (operationRunner?.IsRunning ?? false)
                    || (operationRunner?.HasActiveOperation ?? false),
                isDisposed: () => IsDisposed,
                isDisposing: () => Disposing,
                isClosing: () => isClosingEditor || (teardownCoordinator?.IsClosing ?? false),
                getCurrentArchive: () => archive,
                getSelectedLayerIndex: () => comboBoxLayers is { IsDisposed: false } ? SelectedLayerIndex : -1,
                showConfirmDialog: (_, _, assetCount) => MessageBox.Show(
                    this,
                    $"Are you sure you want to delete this layer with {assetCount} assets?",
                    "Warning",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning),
                out Archive removedFromArchive,
                out int nextLayerIndex,
                beginTransactionScope: BeginTransactionScope))
        {
            return;
        }

        if (refreshCoordinator != null)
            refreshCoordinator.RequestedLayerIndex = nextLayerIndex;

        UiThreadMarshaler.Invoke(this, () =>
        {
            if (ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
                    isDisposed: IsDisposed,
                    isDisposing: Disposing,
                    isClosing: isClosingEditor || (teardownCoordinator?.IsClosing ?? false),
                    currentArchive: archive,
                    expectedArchive: removedFromArchive,
                    isLayerComboBoxAvailable: comboBoxLayers is { IsDisposed: false },
                    comboBoxItemCount: comboBoxLayers is { IsDisposed: false } ? comboBoxLayers.Items.Count : 0,
                    nextLayerIndex: nextLayerIndex,
                    out int safeLayerIndex))
            {
                SelectedLayerIndex = safeLayerIndex;
            }
        });
    }

    private void buttonArrowUp_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        using (BeginTransactionScope())
        {
            var selected = SelectedLayerIndex;
            if (archive.MoveLayerUp(selected))
                refreshCoordinator.RequestedLayerIndex = selected - 1;
        }
    }

    private void buttonArrowDown_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        using (BeginTransactionScope())
        {
            var selected = SelectedLayerIndex;
            if (archive.MoveLayerDown(selected))
                refreshCoordinator.RequestedLayerIndex = selected + 1;
        }
    }

    private void PopulateLayerTypeComboBox()
    {
        if (archive.AutoLayers)
            return;

        using var _ = BeginUiMutation();
        comboBoxLayerTypes.BeginUpdate();
        try
        {
            comboBoxLayerTypes.Items.Clear();
            comboBoxLayerTypes.Items.AddRange(GetLayerTypesForGame(archive.Game).Cast<object>().ToArray());
        }
        finally
        {
            comboBoxLayerTypes.EndUpdate();
        }
    }

    public void PopulateLayerComboBox()
    {
        if (archive.AutoLayers)
            return;

        using var _ = BeginUiMutation();
        comboBoxLayers.BeginUpdate();
        try
        {
            comboBoxLayers.Items.Clear();
            for (int i = 0; i < archive.LayerCount; i++)
                comboBoxLayers.Items.Add(archive.LayerToString(i));
        }
        finally
        {
            comboBoxLayers.EndUpdate();
        }
    }

    private void RefreshLayerLabels()
    {
        if (archive == null || archive.AutoLayers)
            return;

        using (BeginUiMutation())
        {
            comboBoxLayers.BeginUpdate();
            try
            {
                for (int i = 0; i < archive.LayerCount && i < comboBoxLayers.Items.Count; i++)
                    comboBoxLayers.Items[i] = archive.LayerToString(i);
            }
            finally
            {
                comboBoxLayers.EndUpdate();
            }

            if (SelectedLayerIndex >= 0 && SelectedLayerIndex < archive.LayerCount)
                ShowSelectedLayerType();
        }
    }

    private void ShowSelectedLayerType()
    {
        comboBoxLayerTypes.SelectedItem = archive.GetLayerTypeGeneric(SelectedLayerIndex);
    }

    private void SelectFirstLayer()
    {
        comboBoxLayers.SelectedIndex = archive.GetFirstActiveLayerIndex();
    }

    internal void SetAutoLayers()
    {
        if (archive.AutoLayers)
        {
            autoLayersToolStripMenuItem.Checked = true;

            groupBoxLayers.Visible = false;

            if (!autoLayersForGroupBox)
            {
                groupBoxAssets.Location = new Point(groupBoxAssets.Location.X, groupBoxAssets.Location.Y - 53);
                groupBoxAssets.Size = new Size(groupBoxAssets.Size.Width, groupBoxAssets.Size.Height + 53);
                autoLayersForGroupBox = true;
            }
        }
        else
        {
            autoLayersToolStripMenuItem.Checked = false;

            groupBoxLayers.Visible = true;

            if (autoLayersForGroupBox)
            {
                groupBoxAssets.Location = new Point(groupBoxAssets.Location.X, groupBoxAssets.Location.Y + 53);
                groupBoxAssets.Size = new Size(groupBoxAssets.Size.Width, groupBoxAssets.Size.Height - 53);
                autoLayersForGroupBox = false;
            }

            using (BeginUiMutation())
            {
                PopulateLayerTypeComboBox();
                PopulateLayerComboBox();
                SelectFirstLayer();
                if (SelectedLayerIndex != -1)
                    ShowSelectedLayerType();
            }
        }

        PopulateAssetListAndComboBox();
    }
}
