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
            currentlyListedIds: new HashSet<uint> { existingListed.assetID, 0x11111111u },
            containsAsset: byId.ContainsKey,
            getAsset: id => byId[id],
            selectedType: AssetType.Trigger,
            autoLayers: false,
            selectedLayerIndex: 0,
            getLayerFromAssetId: id => layers[id]);

        Assert.Equal([0x11111111u], diff.RemovedIds.OrderBy(x => x).ToArray());
        Assert.Single(diff.AssetsToAdd);
        Assert.Same(newVisible, diff.AssetsToAdd[0]);
    }

    [Fact]
    public void ComputeMutationDiff_AndComputeHostMutationDiff_FilterRemovedIdsAgainstCurrentlyListedIds()
    {
        AssetTRIG listedRemoved = CreateTrigger("LISTED_REMOVED");
        AssetTRIG replacedListed = CreateTrigger("REPLACED_LISTED");
        AssetTRIG alreadyRemoved = CreateTrigger("ALREADY_REMOVED");

        var assetById = new Dictionary<uint, Asset>
        {
            [replacedListed.assetID] = replacedListed,
        };
        var hostById = new Dictionary<uint, AssetHost>
        {
            [replacedListed.assetID] = AssetHost.FromLegacy(replacedListed, Platform.GameCube, 0),
        };
        var layers = new Dictionary<uint, int>
        {
            [listedRemoved.assetID] = 0,
            [replacedListed.assetID] = 0,
            [alreadyRemoved.assetID] = 0,
        };

        var currentlyListed = new HashSet<uint> { listedRemoved.assetID, replacedListed.assetID };

        AssetMutationDiff legacyDiff = AssetListController.ComputeMutationDiff(
            addedAssetIds: [replacedListed.assetID],
            removedAssetIds: [listedRemoved.assetID, replacedListed.assetID, alreadyRemoved.assetID],
            currentlyListedIds: currentlyListed,
            containsAsset: assetById.ContainsKey,
            getAsset: id => assetById[id],
            selectedType: null,
            autoLayers: true,
            selectedLayerIndex: 0,
            getLayerFromAssetId: id => layers[id]);

        Assert.Equal(
            new[] { (uint)listedRemoved.assetID, (uint)replacedListed.assetID }.OrderBy(x => x).ToArray(),
            legacyDiff.RemovedIds.OrderBy(x => x).ToArray());
        Assert.DoesNotContain((uint)alreadyRemoved.assetID, legacyDiff.RemovedIds);
        Assert.Single(legacyDiff.AssetsToAdd);
        Assert.Same(replacedListed, legacyDiff.AssetsToAdd[0]);

        AssetHostMutationDiff hostDiff = AssetListController.ComputeHostMutationDiff(
            addedAssetIds: [replacedListed.assetID],
            removedAssetIds: [listedRemoved.assetID, replacedListed.assetID, alreadyRemoved.assetID],
            currentlyListedIds: currentlyListed,
            containsAsset: hostById.ContainsKey,
            getHost: id => hostById[id],
            selectedType: null,
            autoLayers: true,
            selectedLayerIndex: 0,
            getLayerFromAssetId: id => layers[id]);

        Assert.Equal(
            new[] { (uint)listedRemoved.assetID, (uint)replacedListed.assetID }.OrderBy(x => x).ToArray(),
            hostDiff.RemovedIds.OrderBy(x => x).ToArray());
        Assert.DoesNotContain((uint)alreadyRemoved.assetID, hostDiff.RemovedIds);
        Assert.Single(hostDiff.HostsToAdd);
        Assert.Same(hostById[replacedListed.assetID], hostDiff.HostsToAdd[0]);

        // When all removed IDs are already absent from the list, RemovedIds is empty
        AssetHostMutationDiff alreadyClearedDiff = AssetListController.ComputeHostMutationDiff(
            addedAssetIds: [],
            removedAssetIds: [alreadyRemoved.assetID],
            currentlyListedIds: new HashSet<uint>(),
            containsAsset: _ => false,
            getHost: _ => null,
            selectedType: null,
            autoLayers: true,
            selectedLayerIndex: 0,
            getLayerFromAssetId: _ => 0);
        Assert.Empty(alreadyClearedDiff.RemovedIds);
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

    [Fact]
    public void ResolveTypeFilterRefresh_PreservesAllRetainsSpecificAndFallsBackToAllWhenTypeDisappears()
    {
        AssetKind trigger = AssetType.Trigger;
        AssetKind marker = AssetType.Marker;
        AssetKind timer = AssetType.Timer;

        // No type set change -> no dropdown rebuild or list rebuild
        AssetTypeFilterRefreshResult unchanged = AssetListController.ResolveTypeFilterRefresh(
            currentSelectedType: trigger,
            expectedTypes: [trigger, marker],
            currentTypes: [marker, trigger]);
        Assert.False(unchanged.TypesChanged);
        Assert.Equal(trigger, unchanged.NextSelectedType);
        Assert.False(unchanged.SelectAllOption);
        Assert.False(unchanged.RequiresFullListRebuild);

        // Active filter is All (null) and types change -> stay on All without full list rebuild
        AssetTypeFilterRefreshResult allPreserved = AssetListController.ResolveTypeFilterRefresh(
            currentSelectedType: null,
            expectedTypes: [trigger, marker, timer],
            currentTypes: [trigger, marker]);
        Assert.True(allPreserved.TypesChanged);
        Assert.Null(allPreserved.NextSelectedType);
        Assert.True(allPreserved.SelectAllOption);
        Assert.False(allPreserved.RequiresFullListRebuild);

        // Active filter is specific type and remains present -> keep specific type without full list rebuild
        AssetTypeFilterRefreshResult specificRetained = AssetListController.ResolveTypeFilterRefresh(
            currentSelectedType: trigger,
            expectedTypes: [trigger, timer],
            currentTypes: [trigger, marker]);
        Assert.True(specificRetained.TypesChanged);
        Assert.Equal(trigger, specificRetained.NextSelectedType);
        Assert.False(specificRetained.SelectAllOption);
        Assert.False(specificRetained.RequiresFullListRebuild);

        // Active filter is specific type and disappears -> fall back to All and trigger full list rebuild
        AssetTypeFilterRefreshResult fallbackToAll = AssetListController.ResolveTypeFilterRefresh(
            currentSelectedType: marker,
            expectedTypes: [trigger, timer],
            currentTypes: [trigger, marker]);
        Assert.True(fallbackToAll.TypesChanged);
        Assert.Null(fallbackToAll.NextSelectedType);
        Assert.True(fallbackToAll.SelectAllOption);
        Assert.True(fallbackToAll.RequiresFullListRebuild);

        // Active filter is specific type and layer becomes empty -> fall back to All and trigger full list rebuild
        AssetTypeFilterRefreshResult emptyLayerFallback = AssetListController.ResolveTypeFilterRefresh(
            currentSelectedType: trigger,
            expectedTypes: [],
            currentTypes: [trigger]);
        Assert.True(emptyLayerFallback.TypesChanged);
        Assert.Null(emptyLayerFallback.NextSelectedType);
        Assert.True(emptyLayerFallback.SelectAllOption);
        Assert.True(emptyLayerFallback.RequiresFullListRebuild);
    }

    [Fact]
    public void PlanListedSelection_DictionaryOverloads_ResolveOnlyTargetIdsAndSortIndices()
    {
        var listedRows = new Dictionary<uint, (string Name, int RowIndex)>
        {
            [0x10u] = ("A", 0),
            [0x20u] = ("B", 1),
            [0x30u] = ("C", 2),
        };

        // Out-of-order and duplicate wanted IDs -> sorted unique row indices
        ListedSelectionPlan found = AssetListController.PlanListedSelection(
            wantedAssetIds: [0x30u, 0x10u, 0x30u],
            listedItemsByAssetId: listedRows,
            getRowIndex: static item => item.RowIndex,
            addMissingAssets: false);
        Assert.True(found.AllFound);
        Assert.Empty(found.MissingAssetIds);
        Assert.Equal([0, 2], found.SelectedRowIndices);

        // Missing IDs appended when addMissingAssets is true
        var indexMap = new Dictionary<uint, int> { [0x10u] = 0, [0x20u] = 1 };
        ListedSelectionPlan withMissing = AssetListController.PlanListedSelection(
            wantedAssetIds: [0x20u, 0x40u, 0x50u, 0x40u],
            listedRowIndicesByAssetId: indexMap,
            addMissingAssets: true);
        Assert.True(withMissing.AllFound);
        Assert.Equal([0x40u, 0x50u], withMissing.MissingAssetIds);
        Assert.Equal([1, 2, 3], withMissing.SelectedRowIndices);

        // Missing IDs fail when addMissingAssets is false
        ListedSelectionPlan incomplete = AssetListController.PlanListedSelection(
            wantedAssetIds: [0x20u, 0x40u],
            listedRowIndicesByAssetId: indexMap,
            addMissingAssets: false);
        Assert.False(incomplete.AllFound);
        Assert.Empty(incomplete.MissingAssetIds);

        // Empty wanted list yields AllFound == false
        ListedSelectionPlan empty = AssetListController.PlanListedSelection(
            wantedAssetIds: [],
            listedRowIndicesByAssetId: indexMap,
            addMissingAssets: true);
        Assert.False(empty.AllFound);
        Assert.Empty(empty.SelectedRowIndices);
    }

    [Fact]
    public void FilterHosts_UsesOrdinalIgnoreCaseUnderTurkishCulture()
    {
        AssetHost triggerHost = AssetHost.FromLegacy(CreateTrigger("ITEM_TRIGGER_01"), Platform.GameCube, 0);
        AssetHost markerHost = AssetHost.FromLegacy(CreateMarker("SPAWN_MARKER"), Platform.GameCube, 0);
        AssetHost[] all = [triggerHost, markerHost];
        var byId = all.ToDictionary(h => h.AssetID);

        var previousCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");

            // Under tr-TR, CurrentCultureIgnoreCase fails to match ASCII 'i' with ASCII 'I',
            // while OrdinalIgnoreCase matches reliably.
            AssetHostSearchResult byLowerI = AssetListController.FilterHosts(
                "item_trigger",
                all,
                byId.ContainsKey,
                id => byId[id],
                t => t.ToString());
            Assert.Single(byLowerI.Hosts);
            Assert.Same(triggerHost, byLowerI.Hosts[0]);

            AssetHostSearchResult byTypeLowerI = AssetListController.FilterHosts(
                "TRIGGER",
                all,
                byId.ContainsKey,
                id => byId[id],
                t => t.ToString());
            Assert.Single(byTypeLowerI.Hosts);
            Assert.Same(triggerHost, byTypeLowerI.Hosts[0]);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void MatchesListedAssetIds_DetectsUnchangedAndChangedFilterSets()
    {
        AssetHost trig = AssetHost.FromLegacy(CreateTrigger("TRIG_1"), Platform.GameCube, 0);
        AssetHost mrkr = AssetHost.FromLegacy(CreateMarker("MRKR_1"), Platform.GameCube, 0);

        var listed = new Dictionary<uint, int>
        {
            [trig.AssetID] = 0,
            [mrkr.AssetID] = 1,
        };

        Assert.True(AssetListController.MatchesListedAssetIds([mrkr, trig], listed));
        Assert.False(AssetListController.MatchesListedAssetIds([trig], listed));
        Assert.False(AssetListController.MatchesListedAssetIds([trig, trig], listed));
        Assert.True(AssetListController.MatchesListedAssetIds([], new Dictionary<uint, int>()));
    }
}
