using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class AssetListControllerTests
{
    private static AssetTRIG CreateTrigger(string name) =>
        new(name, Vector3.Zero, AssetTemplate.Box_Trigger);

    private static AssetMRKR CreateMarker(string name) =>
        new(name, Vector3.Zero);

    [Fact]
    public void FilterAssets_MatchesByNameTypeAndHexIdWithoutDuplicates()
    {
        AssetTRIG trig = CreateTrigger("BOX_TRIGGER_01");
        AssetMRKR mrkr = CreateMarker("SPAWN_MARKER");
        var all = new Asset[] { trig, mrkr };
        var byId = all.ToDictionary(a => (uint)a.assetID);

        AssetSearchResult empty = AssetListController.FilterAssets(
            string.Empty,
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString());
        Assert.True(empty.IsEmptyQuery);
        Assert.False(empty.HasInvalidAssetId);
        Assert.Empty(empty.Assets);

        // Name match (case-insensitive)
        AssetSearchResult byName = AssetListController.FilterAssets(
            "spawn",
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString());
        Assert.False(byName.IsEmptyQuery);
        Assert.Single(byName.Assets);
        Assert.Same(mrkr, byName.Assets[0]);

        // Asset type display name match
        AssetSearchResult byType = AssetListController.FilterAssets(
            "Trigger",
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString());
        Assert.Single(byType.Assets);
        Assert.Same(trig, byType.Assets[0]);

        // Hex ID match
        string hexId = $"0x{mrkr.assetID:X8}";
        AssetSearchResult byHex = AssetListController.FilterAssets(
            hexId,
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString(),
            s => Convert.ToUInt32(s, 16));
        Assert.False(byHex.HasInvalidAssetId);
        Assert.Equal((uint)mrkr.assetID, byHex.ParsedAssetId);
        Assert.Single(byHex.Assets);
        Assert.Same(mrkr, byHex.Assets[0]);

        // Invalid hex ID sets HasInvalidAssetId while still returning name/type matches
        AssetSearchResult invalidId = AssetListController.FilterAssets(
            "spawn",
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString(),
            _ => throw new FormatException("bad hex"));
        Assert.True(invalidId.HasInvalidAssetId);
        Assert.Single(invalidId.Assets);
        Assert.Same(mrkr, invalidId.Assets[0]);
    }

    [Fact]
    public void ToggleSortColumn_AndCompareRows_SupportAscendingAndDescendingAcrossColumns()
    {
        var controller = new AssetListController();

        AssetSortState first = controller.ToggleSortColumn(0);
        Assert.Equal(0, first.Column);
        Assert.False(first.ReverseSorting);
        Assert.Equal("Name ▲", AssetListController.FormatColumnHeader("Name", true, first.ReverseSorting));

        AssetSortState second = controller.ToggleSortColumn(0);
        Assert.Equal(0, second.Column);
        Assert.True(second.ReverseSorting);
        Assert.Equal("Name ▼", AssetListController.FormatColumnHeader("Name ▲", true, second.ReverseSorting));
        Assert.Equal("Name", AssetListController.FormatColumnHeader("Name ▼", false, second.ReverseSorting));

        AssetSortState third = controller.ToggleSortColumn(4);
        Assert.Equal(4, third.Column);
        Assert.False(third.ReverseSorting);

        // Column 0: name text
        var a = new AssetRowSortKey(0x20, "ALPHA");
        var b = new AssetRowSortKey(0x10, "BETA");
        Assert.True(AssetListController.CompareRows(a, b, 0, reverseSorting: false) < 0);
        Assert.True(AssetListController.CompareRows(a, b, 0, reverseSorting: true) > 0);

        // Column 1: numeric assetID
        Assert.True(AssetListController.CompareRows(a, b, 1, reverseSorting: false) > 0);
        Assert.True(AssetListController.CompareRows(a, b, 1, reverseSorting: true) < 0);

        // Column 4: links count ("-" sorts before "0" and "10")
        var noLinks = new AssetRowSortKey(1, "-");
        var zeroLinks = new AssetRowSortKey(2, "0");
        var tenLinks = new AssetRowSortKey(3, "10");
        Assert.True(AssetListController.CompareRows(noLinks, zeroLinks, 4, reverseSorting: false) < 0);
        Assert.True(AssetListController.CompareRows(zeroLinks, tenLinks, 4, reverseSorting: false) < 0);
        Assert.True(AssetListController.CompareRows(zeroLinks, tenLinks, 4, reverseSorting: true) > 0);
    }

    [Fact]
    public void IsAssetVisible_EnforcesLayerAndTypeRules()
    {
        var layerMap = new Dictionary<uint, int>
        {
            [1u] = 0,
            [2u] = 1,
        };

        // Type filter mismatch -> hidden
        Assert.False(AssetListController.IsAssetVisible(AssetType.Marker, 1u, AssetType.Trigger, autoLayers: true, selectedLayerIndex: -1, id => layerMap[id]));

        // AutoLayers ignores selectedLayerIndex
        Assert.True(AssetListController.IsAssetVisible(AssetType.Trigger, 1u, AssetType.Trigger, autoLayers: true, selectedLayerIndex: -1, id => layerMap[id]));

        // Manual layers with no layer selected -> hidden
        Assert.False(AssetListController.IsAssetVisible(AssetType.Trigger, 1u, null, autoLayers: false, selectedLayerIndex: -1, id => layerMap[id]));

        // Manual layers matching vs non-matching layer
        Assert.True(AssetListController.IsAssetVisible(AssetType.Trigger, 1u, null, autoLayers: false, selectedLayerIndex: 0, id => layerMap[id]));
        Assert.False(AssetListController.IsAssetVisible(AssetType.Trigger, 2u, null, autoLayers: false, selectedLayerIndex: 0, id => layerMap[id]));
    }

    [Fact]
    public void ComputeMutationDiff_ReturnsRemovedAndVisibleNewAssetsOnly()
    {
        AssetTRIG existingListed = CreateTrigger("EXISTING");
        AssetTRIG newVisible = CreateTrigger("NEW_TRIG");
        AssetMRKR wrongType = CreateMarker("NEW_MRKR");
        AssetTRIG otherLayer = CreateTrigger("OTHER_LAYER_TRIG");

        var byId = new Dictionary<uint, Asset>
        {
            [existingListed.assetID] = existingListed,
            [newVisible.assetID] = newVisible,
            [wrongType.assetID] = wrongType,
            [otherLayer.assetID] = otherLayer,
        };
        var layers = new Dictionary<uint, int>
        {
            [existingListed.assetID] = 0,
            [newVisible.assetID] = 0,
            [wrongType.assetID] = 0,
            [otherLayer.assetID] = 1,
        };

        AssetMutationDiff diff = AssetListController.ComputeMutationDiff(
            addedAssetIds: [existingListed.assetID, newVisible.assetID, newVisible.assetID, wrongType.assetID, otherLayer.assetID, 0xDEADBEEFu],
            removedAssetIds: [0x11111111u, 0x22222222u],
            currentlyListedIds: new HashSet<uint> { existingListed.assetID },
            containsAsset: byId.ContainsKey,
            getAsset: id => byId[id],
            selectedType: AssetType.Trigger,
            autoLayers: false,
            selectedLayerIndex: 0,
            getLayerFromAssetId: id => layers[id]);

        Assert.Equal([0x11111111u, 0x22222222u], diff.RemovedIds.OrderBy(x => x).ToArray());
        Assert.Single(diff.AssetsToAdd);
        Assert.Same(newVisible, diff.AssetsToAdd[0]);
    }

    [Fact]
    public void ResolveSelectionTarget_AndPlanListedSelection_HandleLayerTypeAndMissingRows()
    {
        AssetTRIG trig = CreateTrigger("TRIG_A");
        AssetMRKR mrkr = CreateMarker("MRKR_B");
        var byId = new HashSet<uint> { trig.assetID, mrkr.assetID };
        var layers = new Dictionary<uint, int> { [trig.assetID] = 2, [mrkr.assetID] = 2 };

        // Empty with clearIfEmpty -> ClearSelection
        AssetSelectionTarget clear = AssetListController.ResolveSelectionTarget(
            [], clearIfEmpty: true, dontChangeType: false, alwaysListAllAssets: false,
            currentSelectedType: null, autoLayers: false, currentLayerIndex: 0,
            byId.Contains, id => layers[id]);
        Assert.Equal(AssetSelectionAction.ClearSelection, clear.Action);

        // Same layer and same type -> SelectInCurrentList
        AssetSelectionTarget inCurrent = AssetListController.ResolveSelectionTarget(
            [trig], clearIfEmpty: true, dontChangeType: false, alwaysListAllAssets: false,
            currentSelectedType: AssetType.Trigger, autoLayers: false, currentLayerIndex: 2,
            byId.Contains, id => layers[id]);
        Assert.Equal(AssetSelectionAction.SelectInCurrentList, inCurrent.Action);
        Assert.False(inCurrent.LayerChanged);

        // Different layer -> ReloadList with LayerChanged
        AssetSelectionTarget reload = AssetListController.ResolveSelectionTarget(
            [trig], clearIfEmpty: true, dontChangeType: false, alwaysListAllAssets: false,
            currentSelectedType: null, autoLayers: false, currentLayerIndex: 0,
            byId.Contains, id => layers[id]);
        Assert.Equal(AssetSelectionAction.ReloadList, reload.Action);
        Assert.True(reload.LayerChanged);
        Assert.Equal(2, reload.TargetLayerIndex);
        Assert.Equal((AssetKind)AssetType.Trigger, reload.TargetType);

        // PlanListedSelection adds missing asset IDs and computes final row indices
        ListedSelectionPlan plan = AssetListController.PlanListedSelection(
            wantedAssetIds: [trig.assetID, mrkr.assetID],
            listedAssetIds: [trig.assetID],
            addMissingAssets: true);
        Assert.True(plan.AllFound);
        Assert.Equal([(uint)mrkr.assetID], plan.MissingAssetIds);
        Assert.Equal([0, 1], plan.SelectedRowIndices);

        // Without addMissingAssets, missing row yields AllFound == false
        ListedSelectionPlan incomplete = AssetListController.PlanListedSelection(
            wantedAssetIds: [trig.assetID, mrkr.assetID],
            listedAssetIds: [trig.assetID],
            addMissingAssets: false);
        Assert.False(incomplete.AllFound);
    }
}
