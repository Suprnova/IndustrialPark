using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Drawing;
using System.Linq;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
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

        if (AssetListSelectionAndFilterPlanner.MatchesListedAssetIds(searchResult.Hosts, listViewAssets.RowsByAssetID))
        {
            curSelectedType = null;
            return;
        }

        PopulateAssetList(null, searchResult.Hosts, preserveSearchState: true);
    }
}
