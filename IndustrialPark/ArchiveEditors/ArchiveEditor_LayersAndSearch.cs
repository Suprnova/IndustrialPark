using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Undo;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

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
        ArchiveEditorAsyncGuard.TryRenameLayerWithArchiveGuard(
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
                return (renameLayer.ShowDialog(this) == DialogResult.OK, renameLayer.LayerName);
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

    private void ResetSearchFilterState(int targetLayerIndex = -1)
    {
        if (!IsDisposed && !Disposing)
            findAssetDebounceTimer?.Stop();

        assetListController.SwitchLayerManually(targetLayerIndex);

        if (IsDisposed || Disposing || textBoxFindAsset == null || textBoxFindAsset.IsDisposed)
            return;

        using (BeginUiMutation())
        {
            if (!string.IsNullOrEmpty(textBoxFindAsset.Text))
                textBoxFindAsset.Text = string.Empty;
            textBoxFindAsset.BackColor = defaultColor;
        }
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
            MessageBox.Show("Unable to add layer: " + ex.Message);
        }
    }

    private void buttonRemoveLayer_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously() || SelectedLayerIndex < 0 || SelectedLayerIndex >= archive.LayerCount)
            return;

        int cnt = archive.GetLayerAssetIDs(SelectedLayerIndex).Count();
        if (cnt > 0 &&
            MessageBox.Show($"Are you sure you want to delete this layer with {cnt} assets?", "Warning",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No)
            return;

        if (!CanMutateSynchronously() || SelectedLayerIndex < 0 || SelectedLayerIndex >= archive.LayerCount)
            return;

        var index = SelectedLayerIndex;
        using (BeginTransactionScope())
        {
            archive.RemoveLayer(index);
        }

        int nextLayerIndex = ArchiveEditorLayerAndImportHelper.ClampLayerSelectionAfterRemoval(index, archive.LayerCount);
        refreshCoordinator.RequestedLayerIndex = nextLayerIndex;
        UiThreadMarshaler.Invoke(this, () =>
        {
            if (nextLayerIndex == -1)
                SelectedLayerIndex = -1;
            else if (ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                archive.AutoLayers,
                nextLayerIndex,
                comboBoxLayers.Items.Count,
                out int safeLayerIndex))
                SelectedLayerIndex = safeLayerIndex;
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

    private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff || archive == null || comboBoxAssetTypes.SelectedIndex == -1)
            return;

        AssetKind? selectedType = ((AssetTypeContainer)comboBoxAssetTypes.SelectedItem).assetType;
        AssetTypeSelectionPlan plan = assetListController.ResolveTypeSelection(
            selectedType,
            archive.AutoLayers,
            SelectedLayerIndex,
            archive.LayerCount,
            archive.GetFirstActiveLayerIndex(),
            archive.AssetTypesOnLayer);

        if (plan.ExitSearch)
            ResetSearchFilterState(plan.TargetLayerIndex);

        if (plan.RefreshAssetTypes)
        {
            using (BeginUiMutation())
            {
                if (plan.RestoreLayer && plan.TargetLayerIndex >= 0 && plan.TargetLayerIndex < comboBoxLayers.Items.Count)
                {
                    comboBoxLayers.SelectedIndex = plan.TargetLayerIndex;
                    ShowSelectedLayerType();
                }
                else if (plan.TargetLayerIndex < 0)
                {
                    comboBoxLayers.SelectedIndex = -1;
                    comboBoxLayerTypes.SelectedItem = null;
                }

                PopulateAssetTypeComboBox(false);

                if (plan.TargetType.HasValue)
                {
                    comboBoxAssetTypes.SelectedItem = comboBoxAssetTypes.Items
                        .Cast<AssetTypeContainer>()
                        .FirstOrDefault(container => container.assetType == plan.TargetType);
                }
                else if (comboBoxAssetTypes.Items.Count > 0)
                {
                    comboBoxAssetTypes.SelectedIndex = 0;
                }
            }
        }

        PopulateAssetList(plan.TargetType);
    }

    internal void textBoxFindAsset_TextChanged(object sender, EventArgs e)
    {
        if (IsDisposed || Disposing || IsBusyOrClosing)
        {
            StopFindAssetDebounceTimer();
            return;
        }

        if (programIsChangingStuff || archive == null || findAssetDebounceTimer == null)
            return;

        findAssetDebounceTimer.Stop();
        findAssetDebounceTimer.Start();
    }

    internal void FindAssetDebounceTimer_Tick(object sender, EventArgs e)
    {
        StopFindAssetDebounceTimer();
        if (IsDisposed || Disposing || IsBusyOrClosing)
            return;

        ApplyAssetSearchFilter();
    }

    internal bool CanApplyAssetSearchFilter() =>
        !IsDisposed &&
        !Disposing &&
        !IsBusyOrClosing &&
        archive != null &&
        assetListController != null &&
        textBoxFindAsset is { IsDisposed: false } &&
        comboBoxLayers is { IsDisposed: false } &&
        comboBoxLayerTypes is { IsDisposed: false } &&
        comboBoxAssetTypes is { IsDisposed: false } &&
        listViewAssets is { IsDisposed: false };

    internal void ApplyAssetSearchFilter()
    {
        if (!CanApplyAssetSearchFilter())
            return;

        AssetHostSearchResult searchResult = AssetHostSearchAndDiffHelper.FilterHosts(
            textBoxFindAsset.Text,
            archive.Hosts,
            archive.ContainsAsset,
            archive.GetHost,
            GetAssetTypeDisplayName);

        if (searchResult.IsEmptyQuery)
        {
            textBoxFindAsset.BackColor = defaultColor;
            if (assetListController.IsSearchActive)
            {
                int restoredLayerIndex = assetListController.ClearSearch(
                    archive.LayerCount,
                    archive.GetFirstActiveLayerIndex(),
                    archive.AutoLayers);

                if (!archive.AutoLayers)
                {
                    using (BeginUiMutation())
                    {
                        if (restoredLayerIndex >= 0 && restoredLayerIndex < comboBoxLayers.Items.Count)
                        {
                            comboBoxLayers.SelectedIndex = restoredLayerIndex;
                            ShowSelectedLayerType();
                        }
                        else
                        {
                            comboBoxLayers.SelectedIndex = -1;
                            comboBoxLayerTypes.SelectedItem = null;
                        }

                        PopulateAssetTypeComboBox(true);
                    }

                    PopulateAssetList();
                }
                else
                {
                    PopulateAssetListAndComboBox();
                }
            }
            return;
        }

        textBoxFindAsset.BackColor = searchResult.HasInvalidAssetId ? Color.Red : defaultColor;

        if (!assetListController.IsSearchActive)
            assetListController.BeginSearch(textBoxFindAsset.Text, SelectedLayerIndex, archive.AutoLayers);
        else
            assetListController.UpdateSearch(textBoxFindAsset.Text, SelectedLayerIndex, archive.AutoLayers);

        using (BeginUiMutation())
        {
            if (!archive.AutoLayers && searchResult.Hosts.Count != 0)
                comboBoxLayers.SelectedIndex = -1;

            if (comboBoxAssetTypes.Items.Count > 0)
                comboBoxAssetTypes.SelectedIndex = 0;
        }

        if (AssetListSelectionAndFilterPlanner.MatchesListedAssetIds(searchResult.Hosts, listViewItemsByAssetId))
        {
            curSelectedType = null;
            return;
        }

        PopulateAssetList(null, searchResult.Hosts, preserveSearchState: true);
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

            PopulateLayerTypeComboBox();
            PopulateLayerComboBox();
            SelectFirstLayer();
        }

        PopulateAssetListAndComboBox();
    }
}
