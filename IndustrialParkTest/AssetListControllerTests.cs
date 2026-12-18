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

    private static AssetHost CreateTriggerHost(string name) =>
        AssetHost.FromLegacy(CreateTrigger(name), Platform.GameCube, 0);

    private static AssetHost CreateMarkerHost(string name) =>
        AssetHost.FromLegacy(CreateMarker(name), Platform.GameCube, 0);

    [Fact]
    public void FilterHosts_MatchesByNameTypeAndHexIdWithoutDuplicates()
    {
        AssetHost trig = CreateTriggerHost("BOX_TRIGGER_01");
        AssetHost mrkr = CreateMarkerHost("SPAWN_MARKER");
        AssetHost[] all = [trig, mrkr];
        var byId = all.ToDictionary(h => h.AssetID);

        AssetHostSearchResult empty = AssetHostSearchAndDiffHelper.FilterHosts(
            string.Empty,
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString());
        Assert.True(empty.IsEmptyQuery);
        Assert.False(empty.HasInvalidAssetId);
        Assert.Empty(empty.Hosts);

        // Name match (case-insensitive)
        AssetHostSearchResult byName = AssetHostSearchAndDiffHelper.FilterHosts(
            "spawn",
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString());
        Assert.False(byName.IsEmptyQuery);
        Assert.Single(byName.Hosts);
        Assert.Same(mrkr, byName.Hosts[0]);

        // Asset type display name match
        AssetHostSearchResult byType = AssetHostSearchAndDiffHelper.FilterHosts(
            "Trigger",
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString());
        Assert.Single(byType.Hosts);
        Assert.Same(trig, byType.Hosts[0]);

        // Hex ID match
        string hexId = $"0x{mrkr.AssetID:X8}";
        AssetHostSearchResult byHex = AssetHostSearchAndDiffHelper.FilterHosts(
            hexId,
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString(),
            s => Convert.ToUInt32(s, 16));
        Assert.False(byHex.HasInvalidAssetId);
        Assert.Equal(mrkr.AssetID, byHex.ParsedAssetId);
        Assert.Single(byHex.Hosts);
        Assert.Same(mrkr, byHex.Hosts[0]);

        // Invalid hex ID sets HasInvalidAssetId while still returning name/type matches
        AssetHostSearchResult invalidId = AssetHostSearchAndDiffHelper.FilterHosts(
            "spawn",
            all,
            byId.ContainsKey,
            id => byId[id],
            t => t.ToString(),
            _ => throw new FormatException("bad hex"));
        Assert.True(invalidId.HasInvalidAssetId);
        Assert.Single(invalidId.Hosts);
        Assert.Same(mrkr, invalidId.Hosts[0]);
    }

    [Fact]
    public void ToggleSortColumn_AndCompareRows_SupportAscendingAndDescendingAcrossColumns()
    {
        var controller = new AssetListController();

        AssetSortState first = controller.ToggleSortColumn(0);
        Assert.Equal(0, first.Column);
        Assert.False(first.ReverseSorting);
        Assert.Equal("Name ▲", AssetListSortHelper.FormatColumnHeader("Name", true, first.ReverseSorting));

        AssetSortState second = controller.ToggleSortColumn(0);
        Assert.Equal(0, second.Column);
        Assert.True(second.ReverseSorting);
        Assert.Equal("Name ▼", AssetListSortHelper.FormatColumnHeader("Name ▲", true, second.ReverseSorting));
        Assert.Equal("Name", AssetListSortHelper.FormatColumnHeader("Name ▼", false, second.ReverseSorting));
        Assert.Equal("Name", AssetListSortHelper.StripSortIndicator("Name ▲"));
        Assert.Equal(string.Empty, AssetListSortHelper.TruncateInfo(null));
        Assert.Equal(new string('a', 47) + "...", AssetListSortHelper.TruncateInfo(new string('a', 60)));

        AssetSortState third = controller.ToggleSortColumn(4);
        Assert.Equal(4, third.Column);
        Assert.False(third.ReverseSorting);

        // Column 0: name text
        var a = new AssetRowSortKey(0x20, "ALPHA");
        var b = new AssetRowSortKey(0x10, "BETA");
        Assert.True(AssetListSortHelper.CompareRows(a, b, 0, reverseSorting: false) < 0);
        Assert.True(AssetListSortHelper.CompareRows(a, b, 0, reverseSorting: true) > 0);

        // Column 1: numeric assetID
        Assert.True(AssetListSortHelper.CompareRows(a, b, 1, reverseSorting: false) > 0);
        Assert.True(AssetListSortHelper.CompareRows(a, b, 1, reverseSorting: true) < 0);

        // Column 4: links count ("-" sorts before "0" and "10")
        var noLinks = new AssetRowSortKey(1, "-");
        var zeroLinks = new AssetRowSortKey(2, "0");
        var tenLinks = new AssetRowSortKey(3, "10");
        Assert.True(AssetListSortHelper.CompareRows(noLinks, zeroLinks, 4, reverseSorting: false) < 0);
        Assert.True(AssetListSortHelper.CompareRows(zeroLinks, tenLinks, 4, reverseSorting: false) < 0);
        Assert.True(AssetListSortHelper.CompareRows(zeroLinks, tenLinks, 4, reverseSorting: true) > 0);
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
        Assert.False(AssetListSelectionAndFilterPlanner.IsAssetVisible(AssetType.Marker, 1u, AssetType.Trigger, autoLayers: true, selectedLayerIndex: -1, id => layerMap[id]));

        // AutoLayers ignores selectedLayerIndex
        Assert.True(AssetListSelectionAndFilterPlanner.IsAssetVisible(AssetType.Trigger, 1u, AssetType.Trigger, autoLayers: true, selectedLayerIndex: -1, id => layerMap[id]));

        // Manual layers with no layer selected -> hidden
        Assert.False(AssetListSelectionAndFilterPlanner.IsAssetVisible(AssetType.Trigger, 1u, null, autoLayers: false, selectedLayerIndex: -1, id => layerMap[id]));

        // Manual layers matching vs non-matching layer
        Assert.True(AssetListSelectionAndFilterPlanner.IsAssetVisible(AssetType.Trigger, 1u, null, autoLayers: false, selectedLayerIndex: 0, id => layerMap[id]));
        Assert.False(AssetListSelectionAndFilterPlanner.IsAssetVisible(AssetType.Trigger, 2u, null, autoLayers: false, selectedLayerIndex: 0, id => layerMap[id]));

        // AssetHost overload handles null and delegates to kind/ID rules
        AssetHost trigHost = CreateTriggerHost("VIS_TRIG");
        Assert.False(AssetListSelectionAndFilterPlanner.IsAssetVisible((AssetHost)null, null, autoLayers: true, selectedLayerIndex: -1, _ => 0));
        Assert.True(AssetListSelectionAndFilterPlanner.IsAssetVisible(trigHost, AssetType.Trigger, autoLayers: false, selectedLayerIndex: 0, _ => 0));
        Assert.False(AssetListSelectionAndFilterPlanner.IsAssetVisible(trigHost, AssetType.Marker, autoLayers: true, selectedLayerIndex: -1, _ => 0));
    }

    [Fact]
    public void ComputeHostMutationDiff_ReturnsRemovedAndVisibleNewHostsOnly()
    {
        AssetHost existingListed = CreateTriggerHost("EXISTING");
        AssetHost newVisible = CreateTriggerHost("NEW_TRIG");
        AssetHost wrongType = CreateMarkerHost("NEW_MRKR");
        AssetHost otherLayer = CreateTriggerHost("OTHER_LAYER_TRIG");

        var byId = new Dictionary<uint, AssetHost>
        {
            [existingListed.AssetID] = existingListed,
            [newVisible.AssetID] = newVisible,
            [wrongType.AssetID] = wrongType,
            [otherLayer.AssetID] = otherLayer,
        };
        var layers = new Dictionary<uint, int>
        {
            [existingListed.AssetID] = 0,
            [newVisible.AssetID] = 0,
            [wrongType.AssetID] = 0,
            [otherLayer.AssetID] = 1,
        };

        AssetHostMutationDiff diff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIds: [existingListed.AssetID, newVisible.AssetID, newVisible.AssetID, wrongType.AssetID, otherLayer.AssetID, 0xDEADBEEFu],
            removedAssetIds: [0x11111111u, 0x22222222u],
            currentlyListedIds: new HashSet<uint> { existingListed.AssetID, 0x11111111u },
            containsAsset: byId.ContainsKey,
            getHost: id => byId[id],
            selectedType: AssetType.Trigger,
            autoLayers: false,
            selectedLayerIndex: 0,
            getLayerFromAssetId: id => layers[id]);

        Assert.Equal([0x11111111u], diff.RemovedIds.OrderBy(x => x).ToArray());
        Assert.Single(diff.HostsToAdd);
        Assert.Same(newVisible, diff.HostsToAdd[0]);
    }

    [Fact]
    public void ComputeHostMutationDiff_FiltersRemovedIdsAgainstCurrentlyListedIds()
    {
        AssetHost listedRemoved = CreateTriggerHost("LISTED_REMOVED");
        AssetHost replacedListed = CreateTriggerHost("REPLACED_LISTED");
        AssetHost alreadyRemoved = CreateTriggerHost("ALREADY_REMOVED");

        var hostById = new Dictionary<uint, AssetHost>
        {
            [replacedListed.AssetID] = replacedListed,
        };
        var layers = new Dictionary<uint, int>
        {
            [listedRemoved.AssetID] = 0,
            [replacedListed.AssetID] = 0,
            [alreadyRemoved.AssetID] = 0,
        };

        var currentlyListed = new HashSet<uint> { listedRemoved.AssetID, replacedListed.AssetID };

        AssetHostMutationDiff hostDiff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIds: [replacedListed.AssetID],
            removedAssetIds: [listedRemoved.AssetID, replacedListed.AssetID, alreadyRemoved.AssetID],
            currentlyListedIds: currentlyListed,
            containsAsset: hostById.ContainsKey,
            getHost: id => hostById[id],
            selectedType: null,
            autoLayers: true,
            selectedLayerIndex: 0,
            getLayerFromAssetId: id => layers[id]);

        Assert.Equal(
            new[] { listedRemoved.AssetID, replacedListed.AssetID }.OrderBy(x => x).ToArray(),
            hostDiff.RemovedIds.OrderBy(x => x).ToArray());
        Assert.DoesNotContain(alreadyRemoved.AssetID, hostDiff.RemovedIds);
        Assert.Single(hostDiff.HostsToAdd);
        Assert.Same(replacedListed, hostDiff.HostsToAdd[0]);

        // When all removed IDs are already absent from the list, RemovedIds is empty
        AssetHostMutationDiff alreadyClearedDiff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIds: [],
            removedAssetIds: [alreadyRemoved.AssetID],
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
    public void ResolveHostSelectionTarget_AndPlanListedSelection_HandleLayerTypeAndMissingRows()
    {
        AssetHost trig = CreateTriggerHost("TRIG_A");
        AssetHost mrkr = CreateMarkerHost("MRKR_B");
        var byId = new HashSet<uint> { trig.AssetID, mrkr.AssetID };
        var layers = new Dictionary<uint, int> { [trig.AssetID] = 2, [mrkr.AssetID] = 2 };

        // Empty with clearIfEmpty -> ClearSelection
        AssetSelectionTarget clear = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [], clearIfEmpty: true, dontChangeType: false, alwaysListAllAssets: false,
            currentSelectedType: null, autoLayers: false, currentLayerIndex: 0,
            byId.Contains, id => layers[id]);
        Assert.Equal(AssetSelectionAction.ClearSelection, clear.Action);

        // Same layer and same type -> SelectInCurrentList
        AssetSelectionTarget inCurrent = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [trig], clearIfEmpty: true, dontChangeType: false, alwaysListAllAssets: false,
            currentSelectedType: AssetType.Trigger, autoLayers: false, currentLayerIndex: 2,
            byId.Contains, id => layers[id]);
        Assert.Equal(AssetSelectionAction.SelectInCurrentList, inCurrent.Action);
        Assert.False(inCurrent.LayerChanged);

        // Different layer -> ReloadList with LayerChanged
        AssetSelectionTarget reload = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [trig], clearIfEmpty: true, dontChangeType: false, alwaysListAllAssets: false,
            currentSelectedType: null, autoLayers: false, currentLayerIndex: 0,
            byId.Contains, id => layers[id]);
        Assert.Equal(AssetSelectionAction.ReloadList, reload.Action);
        Assert.True(reload.LayerChanged);
        Assert.Equal(2, reload.TargetLayerIndex);
        Assert.Equal((AssetKind)AssetType.Trigger, reload.TargetType);

        // PlanListedSelection<TItem> adds missing asset IDs and computes final row indices
        var listedRows = new Dictionary<uint, int> { [trig.AssetID] = 0 };
        ListedSelectionPlan plan = AssetListSelectionAndFilterPlanner.PlanListedSelection(
            wantedAssetIds: [trig.AssetID, mrkr.AssetID],
            listedItemsByAssetId: listedRows,
            getRowIndex: static index => index,
            addMissingAssets: true);
        Assert.True(plan.AllFound);
        Assert.Equal([mrkr.AssetID], plan.MissingAssetIds);
        Assert.Equal([0, 1], plan.SelectedRowIndices);

        // Without addMissingAssets, missing row yields AllFound == false
        ListedSelectionPlan incomplete = AssetListSelectionAndFilterPlanner.PlanListedSelection(
            wantedAssetIds: [trig.AssetID, mrkr.AssetID],
            listedItemsByAssetId: listedRows,
            getRowIndex: static index => index,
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
        AssetTypeFilterRefreshResult unchanged = AssetListSelectionAndFilterPlanner.ResolveTypeFilterRefresh(
            currentSelectedType: trigger,
            expectedTypes: [trigger, marker],
            currentTypes: [marker, trigger]);
        Assert.False(unchanged.TypesChanged);
        Assert.Equal(trigger, unchanged.NextSelectedType);
        Assert.False(unchanged.SelectAllOption);
        Assert.False(unchanged.RequiresFullListRebuild);

        // Active filter is All (null) and types change -> stay on All without full list rebuild
        AssetTypeFilterRefreshResult allPreserved = AssetListSelectionAndFilterPlanner.ResolveTypeFilterRefresh(
            currentSelectedType: null,
            expectedTypes: [trigger, marker, timer],
            currentTypes: [trigger, marker]);
        Assert.True(allPreserved.TypesChanged);
        Assert.Null(allPreserved.NextSelectedType);
        Assert.True(allPreserved.SelectAllOption);
        Assert.False(allPreserved.RequiresFullListRebuild);

        // Active filter is specific type and remains present -> keep specific type without full list rebuild
        AssetTypeFilterRefreshResult specificRetained = AssetListSelectionAndFilterPlanner.ResolveTypeFilterRefresh(
            currentSelectedType: trigger,
            expectedTypes: [trigger, timer],
            currentTypes: [trigger, marker]);
        Assert.True(specificRetained.TypesChanged);
        Assert.Equal(trigger, specificRetained.NextSelectedType);
        Assert.False(specificRetained.SelectAllOption);
        Assert.False(specificRetained.RequiresFullListRebuild);

        // Active filter is specific type and disappears -> fall back to All and trigger full list rebuild
        AssetTypeFilterRefreshResult fallbackToAll = AssetListSelectionAndFilterPlanner.ResolveTypeFilterRefresh(
            currentSelectedType: marker,
            expectedTypes: [trigger, timer],
            currentTypes: [trigger, marker]);
        Assert.True(fallbackToAll.TypesChanged);
        Assert.Null(fallbackToAll.NextSelectedType);
        Assert.True(fallbackToAll.SelectAllOption);
        Assert.True(fallbackToAll.RequiresFullListRebuild);

        // Active filter is specific type and layer becomes empty -> fall back to All and trigger full list rebuild
        AssetTypeFilterRefreshResult emptyLayerFallback = AssetListSelectionAndFilterPlanner.ResolveTypeFilterRefresh(
            currentSelectedType: trigger,
            expectedTypes: [],
            currentTypes: [trigger]);
        Assert.True(emptyLayerFallback.TypesChanged);
        Assert.Null(emptyLayerFallback.NextSelectedType);
        Assert.True(emptyLayerFallback.SelectAllOption);
        Assert.True(emptyLayerFallback.RequiresFullListRebuild);
    }

    [Fact]
    public void PlanListedSelection_GenericDictionary_ResolvesOnlyTargetIdsAndSortsIndices()
    {
        var listedRows = new Dictionary<uint, (string Name, int RowIndex)>
        {
            [0x10u] = ("A", 0),
            [0x20u] = ("B", 1),
            [0x30u] = ("C", 2),
        };

        // Out-of-order and duplicate wanted IDs -> sorted unique row indices
        ListedSelectionPlan found = AssetListSelectionAndFilterPlanner.PlanListedSelection(
            wantedAssetIds: [0x30u, 0x10u, 0x30u],
            listedItemsByAssetId: listedRows,
            getRowIndex: static item => item.RowIndex,
            addMissingAssets: false);
        Assert.True(found.AllFound);
        Assert.Empty(found.MissingAssetIds);
        Assert.Equal([0, 2], found.SelectedRowIndices);

        // Missing IDs appended when addMissingAssets is true
        var indexMap = new Dictionary<uint, int> { [0x10u] = 0, [0x20u] = 1 };
        ListedSelectionPlan withMissing = AssetListSelectionAndFilterPlanner.PlanListedSelection(
            wantedAssetIds: [0x20u, 0x40u, 0x50u, 0x40u],
            listedItemsByAssetId: indexMap,
            getRowIndex: static index => index,
            addMissingAssets: true);
        Assert.True(withMissing.AllFound);
        Assert.Equal([0x40u, 0x50u], withMissing.MissingAssetIds);
        Assert.Equal([1, 2, 3], withMissing.SelectedRowIndices);

        // Missing IDs fail when addMissingAssets is false
        ListedSelectionPlan incomplete = AssetListSelectionAndFilterPlanner.PlanListedSelection(
            wantedAssetIds: [0x20u, 0x40u],
            listedItemsByAssetId: indexMap,
            getRowIndex: static index => index,
            addMissingAssets: false);
        Assert.False(incomplete.AllFound);
        Assert.Empty(incomplete.MissingAssetIds);

        // Empty wanted list yields AllFound == false
        ListedSelectionPlan empty = AssetListSelectionAndFilterPlanner.PlanListedSelection(
            wantedAssetIds: [],
            listedItemsByAssetId: indexMap,
            getRowIndex: static index => index,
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
            AssetHostSearchResult byLowerI = AssetHostSearchAndDiffHelper.FilterHosts(
                "item_trigger",
                all,
                byId.ContainsKey,
                id => byId[id],
                t => t.ToString());
            Assert.Single(byLowerI.Hosts);
            Assert.Same(triggerHost, byLowerI.Hosts[0]);

            AssetHostSearchResult byTypeLowerI = AssetHostSearchAndDiffHelper.FilterHosts(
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

        Assert.True(AssetListSelectionAndFilterPlanner.MatchesListedAssetIds([mrkr, trig], listed));
        Assert.False(AssetListSelectionAndFilterPlanner.MatchesListedAssetIds([trig], listed));
        Assert.False(AssetListSelectionAndFilterPlanner.MatchesListedAssetIds([trig, trig], listed));
        Assert.True(AssetListSelectionAndFilterPlanner.MatchesListedAssetIds([], new Dictionary<uint, int>()));
    }

    [Fact]
    public void SortState_TracksHasActiveSort_ResetsCleanly_AndSynchronizesColumnHeaders()
    {
        var controller = new AssetListController();
        string[] headers = ["Name ▲", "ID", "Type", "Info", "Links"];

        // Initially no active sort; formatting strips any stale sort indicators
        Assert.False(controller.HasActiveSort);
        Assert.Equal(-1, controller.SortColumn);
        Assert.False(controller.ReverseSorting);
        Assert.Equal("Name", controller.FormatColumnHeader(headers[0], 0));
        Assert.Equal("ID", controller.FormatColumnHeader(headers[1], 1));

        // Activate sort on column 0 (ascending)
        controller.ToggleSortColumn(0);
        Assert.True(controller.HasActiveSort);
        Assert.Equal(0, controller.SortColumn);
        Assert.False(controller.ReverseSorting);
        Assert.Equal("Name ▲", controller.FormatColumnHeader("Name", 0));
        Assert.Equal("Links", controller.FormatColumnHeader("Links ▼", 4));

        // Toggle same column -> descending
        controller.ToggleSortColumn(0);
        Assert.True(controller.HasActiveSort);
        Assert.Equal(0, controller.SortColumn);
        Assert.True(controller.ReverseSorting);
        Assert.Equal("Name ▼", controller.FormatColumnHeader("Name ▲", 0));

        // Switch to column 4 -> ascending, previous column arrow stripped
        controller.ToggleSortColumn(4);
        Assert.True(controller.HasActiveSort);
        Assert.Equal(4, controller.SortColumn);
        Assert.False(controller.ReverseSorting);
        Assert.Equal("Name", controller.FormatColumnHeader("Name ▼", 0));
        Assert.Equal("Links ▲", controller.FormatColumnHeader("Links", 4));

        // ResetSort clears active sort and strips arrows from all columns
        controller.ResetSort();
        Assert.False(controller.HasActiveSort);
        Assert.Equal(-1, controller.SortColumn);
        Assert.False(controller.ReverseSorting);
        Assert.Equal("Links", controller.FormatColumnHeader("Links ▲", 4));
    }

    [Fact]
    public void SearchAndLayerTransitions_PreserveRestoreFallbackAndClearCleanly()
    {
        var controller = new AssetListController();

        // Manual-layer search captures pre-search layer and preserves it across query updates
        controller.BeginSearch("tri", currentLayerIndex: 2, autoLayers: false);
        Assert.True(controller.IsSearchActive);
        Assert.Equal("tri", controller.ActiveSearchQuery);
        Assert.Equal(2, controller.PreSearchLayerIndex);

        // Subsequent search updates after comboBoxLayers.SelectedIndex becomes -1 preserve prior layer 2
        controller.UpdateSearch("trigger", currentLayerIndex: -1, autoLayers: false);
        Assert.True(controller.IsSearchActive);
        Assert.Equal("trigger", controller.ActiveSearchQuery);
        Assert.Equal(2, controller.PreSearchLayerIndex);

        // Clearing search restores prior valid layer 2
        int restored = controller.ClearSearch(layerCount: 4, firstActiveLayerIndex: 0, autoLayers: false);
        Assert.Equal(2, restored);
        Assert.False(controller.IsSearchActive);
        Assert.Equal(string.Empty, controller.ActiveSearchQuery);
        Assert.Equal(-1, controller.PreSearchLayerIndex);

        // Prior layer removed during search -> falls back to first active layer
        controller.BeginSearch("spawn", currentLayerIndex: 3, autoLayers: false);
        int fallbackActive = controller.ClearSearch(layerCount: 2, firstActiveLayerIndex: 1, autoLayers: false);
        Assert.Equal(1, fallbackActive);
        Assert.False(controller.IsSearchActive);
        Assert.Equal(-1, controller.PreSearchLayerIndex);

        // Prior layer removed and no active layer exists -> clamps to last valid layer
        controller.BeginSearch("spawn", currentLayerIndex: 3, autoLayers: false);
        int clamped = controller.ClearSearch(layerCount: 2, firstActiveLayerIndex: -1, autoLayers: false);
        Assert.Equal(1, clamped);

        // All layers removed -> returns -1
        controller.BeginSearch("spawn", currentLayerIndex: 1, autoLayers: false);
        int noLayers = controller.ClearSearch(layerCount: 0, firstActiveLayerIndex: -1, autoLayers: false);
        Assert.Equal(-1, noLayers);

        // AutoLayers mode never stores a manual pre-search layer and clears to -1
        controller.BeginSearch("spawn", currentLayerIndex: 0, autoLayers: true);
        Assert.True(controller.IsSearchActive);
        Assert.Equal(-1, controller.PreSearchLayerIndex);
        Assert.Equal(-1, controller.ClearSearch(layerCount: 3, firstActiveLayerIndex: 0, autoLayers: true));

        // Manual layer switch during active search clears search mode and stale pre-search layer
        controller.BeginSearch("trig", currentLayerIndex: 2, autoLayers: false);
        controller.SwitchLayerManually(0);
        Assert.False(controller.IsSearchActive);
        Assert.Equal(string.Empty, controller.ActiveSearchQuery);
        Assert.Equal(-1, controller.PreSearchLayerIndex);
    }

    [Fact]
    public void ComputeHostMutationDiff_AutoLayers_RespectsActiveSearchFilter()
    {
        AssetHost listedMatch = AssetHost.FromLegacy(CreateMarker("SPAWN_MARKER_01"), Platform.GameCube, 0);
        AssetHost addedNameMatch = AssetHost.FromLegacy(CreateMarker("SPAWN_MARKER_02"), Platform.GameCube, 0);
        AssetHost addedNonMatch = AssetHost.FromLegacy(CreateTrigger("BOX_TRIGGER_01"), Platform.GameCube, 0);
        AssetHost removedListed = AssetHost.FromLegacy(CreateMarker("SPAWN_OLD"), Platform.GameCube, 0);
        AssetHost removedUnlisted = AssetHost.FromLegacy(CreateTrigger("UNLISTED_OLD"), Platform.GameCube, 0);

        var hostsById = new Dictionary<uint, AssetHost>
        {
            [listedMatch.AssetID] = listedMatch,
            [addedNameMatch.AssetID] = addedNameMatch,
            [addedNonMatch.AssetID] = addedNonMatch,
        };

        var currentlyListed = new HashSet<uint> { listedMatch.AssetID, removedListed.AssetID };

        // Name search in AutoLayers mode: includes matching addition, blocks unrelated addition, removes listed deletion
        AssetHostMutationDiff nameDiff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIds: [listedMatch.AssetID, addedNameMatch.AssetID, addedNonMatch.AssetID],
            removedAssetIds: [removedListed.AssetID, removedUnlisted.AssetID],
            currentlyListedIds: currentlyListed,
            containsAsset: hostsById.ContainsKey,
            getHost: id => hostsById[id],
            selectedType: null,
            autoLayers: true,
            selectedLayerIndex: -1,
            getLayerFromAssetId: _ => -1,
            isSearchActive: true,
            searchQuery: "spawn",
            getTypeDisplayName: t => t.ToString());

        Assert.Equal([removedListed.AssetID], nameDiff.RemovedIds.ToArray());
        Assert.Single(nameDiff.HostsToAdd);
        Assert.Same(addedNameMatch, nameDiff.HostsToAdd[0]);

        // Type display name search matches Trigger host only
        AssetHostMutationDiff typeDiff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIds: [addedNameMatch.AssetID, addedNonMatch.AssetID],
            removedAssetIds: [],
            currentlyListedIds: new HashSet<uint>(),
            containsAsset: hostsById.ContainsKey,
            getHost: id => hostsById[id],
            selectedType: null,
            autoLayers: true,
            selectedLayerIndex: -1,
            getLayerFromAssetId: _ => -1,
            isSearchActive: true,
            searchQuery: "Trigger",
            getTypeDisplayName: t => t.ToString());

        Assert.Single(typeDiff.HostsToAdd);
        Assert.Same(addedNonMatch, typeDiff.HostsToAdd[0]);

        // Hex asset ID search matches exact host by ID
        string hexId = $"0x{addedNonMatch.AssetID:X8}";
        AssetHostMutationDiff idDiff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIds: [addedNameMatch.AssetID, addedNonMatch.AssetID],
            removedAssetIds: [],
            currentlyListedIds: new HashSet<uint>(),
            containsAsset: hostsById.ContainsKey,
            getHost: id => hostsById[id],
            selectedType: null,
            autoLayers: true,
            selectedLayerIndex: -1,
            getLayerFromAssetId: _ => -1,
            isSearchActive: true,
            searchQuery: hexId,
            getTypeDisplayName: t => t.ToString(),
            parseAssetId: s => Convert.ToUInt32(s, 16));

        Assert.Single(idDiff.HostsToAdd);
        Assert.Same(addedNonMatch, idDiff.HostsToAdd[0]);
    }

    [Fact]
    public void ComputeHostMutationDiff_ManualLayers_IncludesMatchingAdditionsAcrossLayersDuringSearch()
    {
        AssetHost layer0Match = AssetHost.FromLegacy(CreateTrigger("TRIG_LAYER_0"), Platform.GameCube, 0);
        AssetHost layer2Match = AssetHost.FromLegacy(CreateTrigger("TRIG_LAYER_2"), Platform.GameCube, 0);
        AssetHost layer0NonMatch = AssetHost.FromLegacy(CreateMarker("SPAWN_LAYER_0"), Platform.GameCube, 0);
        AssetHost removedListed = AssetHost.FromLegacy(CreateTrigger("TRIG_REMOVED"), Platform.GameCube, 0);

        var hostsById = new Dictionary<uint, AssetHost>
        {
            [layer0Match.AssetID] = layer0Match,
            [layer2Match.AssetID] = layer2Match,
            [layer0NonMatch.AssetID] = layer0NonMatch,
        };
        var layerById = new Dictionary<uint, int>
        {
            [layer0Match.AssetID] = 0,
            [layer2Match.AssetID] = 2,
            [layer0NonMatch.AssetID] = 0,
            [removedListed.AssetID] = 1,
        };

        var currentlyListed = new HashSet<uint> { removedListed.AssetID };

        // During manual-layer search, selectedLayerIndex is -1; matching additions on any layer must be included
        AssetHostMutationDiff diff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIds: [layer0Match.AssetID, layer2Match.AssetID, layer0NonMatch.AssetID],
            removedAssetIds: [removedListed.AssetID],
            currentlyListedIds: currentlyListed,
            containsAsset: hostsById.ContainsKey,
            getHost: id => hostsById[id],
            selectedType: null,
            autoLayers: false,
            selectedLayerIndex: -1,
            getLayerFromAssetId: id => layerById[id],
            isSearchActive: true,
            searchQuery: "trig",
            getTypeDisplayName: t => t.ToString());

        Assert.Equal([removedListed.AssetID], diff.RemovedIds.ToArray());
        Assert.Equal(2, diff.HostsToAdd.Count);
        Assert.Contains(layer0Match, diff.HostsToAdd);
        Assert.Contains(layer2Match, diff.HostsToAdd);
        Assert.DoesNotContain(layer0NonMatch, diff.HostsToAdd);

        // When search is inactive and selectedLayerIndex is -1, manual-layer mode hides all additions as before
        AssetHostMutationDiff inactiveSearchDiff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIds: [layer0Match.AssetID, layer2Match.AssetID],
            removedAssetIds: [],
            currentlyListedIds: new HashSet<uint>(),
            containsAsset: hostsById.ContainsKey,
            getHost: id => hostsById[id],
            selectedType: null,
            autoLayers: false,
            selectedLayerIndex: -1,
            getLayerFromAssetId: id => layerById[id],
            isSearchActive: false,
            searchQuery: "trig",
            getTypeDisplayName: t => t.ToString());

        Assert.Empty(inactiveSearchDiff.HostsToAdd);
    }

    [Fact]
    public void ResolveHostSelectionTarget_DuringActiveSearch_PreservesSearchForListedHostsAndExitsForOffListHosts()
    {
        AssetHost trigLayer0 = AssetHost.FromLegacy(CreateTrigger("TRIG_0"), Platform.GameCube, 0);
        AssetHost mrkrLayer2 = AssetHost.FromLegacy(CreateMarker("MRKR_2"), Platform.GameCube, 0);
        AssetHost offListTrigLayer1 = AssetHost.FromLegacy(CreateTrigger("OFFLIST_TRIG_1"), Platform.GameCube, 0);

        var archiveIds = new HashSet<uint> { trigLayer0.AssetID, mrkrLayer2.AssetID, offListTrigLayer1.AssetID };
        var layers = new Dictionary<uint, int>
        {
            [trigLayer0.AssetID] = 0,
            [mrkrLayer2.AssetID] = 2,
            [offListTrigLayer1.AssetID] = 1,
        };
        var listedSearchIds = new HashSet<uint> { trigLayer0.AssetID, mrkrLayer2.AssetID };

        // Manual-layer search (currentLayerIndex == -1): all requested hosts already listed -> SelectInCurrentList & preserve search
        AssetSelectionTarget manualInList = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [trigLayer0, mrkrLayer2],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            archiveIds.Contains,
            id => layers[id],
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.SelectInCurrentList, manualInList.Action);
        Assert.True(manualInList.PreserveSearchState);
        Assert.False(manualInList.ExitSearch);
        Assert.False(manualInList.LayerChanged);

        // Auto-layer search: listed host -> SelectInCurrentList & preserve search regardless of type/AlwaysListAllAssets
        AssetSelectionTarget autoInList = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [trigLayer0],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: true,
            currentLayerIndex: -1,
            archiveIds.Contains,
            id => layers[id],
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.SelectInCurrentList, autoInList.Action);
        Assert.True(autoInList.PreserveSearchState);
        Assert.False(autoInList.ExitSearch);
        Assert.False(autoInList.LayerChanged);

        // Manual-layer search: off-list host -> ReloadList, ExitSearch, LayerChanged to host's layer, TargetType set to host kind
        AssetSelectionTarget manualOffList = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [offListTrigLayer1],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            archiveIds.Contains,
            id => layers[id],
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.ReloadList, manualOffList.Action);
        Assert.False(manualOffList.PreserveSearchState);
        Assert.True(manualOffList.ExitSearch);
        Assert.True(manualOffList.LayerChanged);
        Assert.Equal(1, manualOffList.TargetLayerIndex);
        Assert.Equal((AssetKind)AssetType.Trigger, manualOffList.TargetType);

        // Partial overlap (one listed, one off-list) -> ReloadList & ExitSearch, mixed types -> TargetType null
        AssetSelectionTarget partialOffList = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [mrkrLayer2, offListTrigLayer1],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            archiveIds.Contains,
            id => layers[id],
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.ReloadList, partialOffList.Action);
        Assert.False(partialOffList.PreserveSearchState);
        Assert.True(partialOffList.ExitSearch);
        Assert.True(partialOffList.LayerChanged);
        Assert.Equal(2, partialOffList.TargetLayerIndex);
        Assert.Null(partialOffList.TargetType);

        // Auto-layer search with AlwaysListAllAssets: off-list host still forces ReloadList & ExitSearch (not SelectInCurrentList)
        AssetSelectionTarget autoOffListAllAssets = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [offListTrigLayer1],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: true,
            currentSelectedType: null,
            autoLayers: true,
            currentLayerIndex: -1,
            archiveIds.Contains,
            id => layers[id],
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.ReloadList, autoOffListAllAssets.Action);
        Assert.False(autoOffListAllAssets.PreserveSearchState);
        Assert.True(autoOffListAllAssets.ExitSearch);
        Assert.False(autoOffListAllAssets.LayerChanged);
        Assert.Equal(-1, autoOffListAllAssets.TargetLayerIndex);
        Assert.Null(autoOffListAllAssets.TargetType);

        // Auto-layer search with dontChangeType: off-list host forces ReloadList & ExitSearch while preserving currentSelectedType
        AssetSelectionTarget autoOffListDontChangeType = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [offListTrigLayer1],
            clearIfEmpty: true,
            dontChangeType: true,
            alwaysListAllAssets: false,
            currentSelectedType: AssetType.Marker,
            autoLayers: true,
            currentLayerIndex: -1,
            archiveIds.Contains,
            id => layers[id],
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.ReloadList, autoOffListDontChangeType.Action);
        Assert.False(autoOffListDontChangeType.PreserveSearchState);
        Assert.True(autoOffListDontChangeType.ExitSearch);
        Assert.Equal((AssetKind)AssetType.Marker, autoOffListDontChangeType.TargetType);

        // Empty selection during active search preserves search state
        AssetSelectionTarget clearDuringSearch = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            archiveIds.Contains,
            id => layers[id],
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.ClearSelection, clearDuringSearch.Action);
        Assert.True(clearDuringSearch.PreserveSearchState);
        Assert.False(clearDuringSearch.ExitSearch);

        AssetSelectionTarget noOpDuringSearch = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [],
            clearIfEmpty: false,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            archiveIds.Contains,
            id => layers[id],
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.NoOp, noOpDuringSearch.Action);
        Assert.True(noOpDuringSearch.PreserveSearchState);
        Assert.False(noOpDuringSearch.ExitSearch);
    }

    [Fact]
    public void ResolveTypeSelection_RestoresLayerAndPreservesOrFallsBackAssetTypeOnSearchExit()
    {
        var controller = new AssetListController();
        AssetKind trigger = AssetType.Trigger;
        AssetKind marker = AssetType.Marker;
        AssetKind timer = AssetType.Timer;

        var typesByLayer = new Dictionary<int, AssetKind[]>
        {
            [0] = [marker],
            [1] = [timer],
            [2] = [trigger, marker],
        };

        // Inactive search: pass through selected type with no search exit or layer restoration
        AssetTypeSelectionPlan inactive = controller.ResolveTypeSelection(
            selectedType: trigger,
            autoLayers: false,
            currentLayerIndex: 2,
            layerCount: 3,
            firstActiveLayerIndex: 0,
            layer => typesByLayer[layer]);
        Assert.False(inactive.ExitSearch);
        Assert.False(inactive.RestoreLayer);
        Assert.False(inactive.RefreshAssetTypes);
        Assert.Equal(2, inactive.TargetLayerIndex);
        Assert.Equal(trigger, inactive.TargetType);

        // Manual-layer active search (currentLayerIndex == -1): restores pre-search layer 2 and preserves Trigger
        controller.BeginSearch("spawn", currentLayerIndex: 2, autoLayers: false);
        AssetTypeSelectionPlan manualRestorePreserved = controller.ResolveTypeSelection(
            selectedType: trigger,
            autoLayers: false,
            currentLayerIndex: -1,
            layerCount: 3,
            firstActiveLayerIndex: 0,
            layer => typesByLayer[layer]);
        Assert.False(controller.IsSearchActive);
        Assert.Equal(-1, controller.PreSearchLayerIndex);
        Assert.True(manualRestorePreserved.ExitSearch);
        Assert.True(manualRestorePreserved.RestoreLayer);
        Assert.True(manualRestorePreserved.RefreshAssetTypes);
        Assert.Equal(2, manualRestorePreserved.TargetLayerIndex);
        Assert.Equal(trigger, manualRestorePreserved.TargetType);

        // Pre-search layer removed during search -> falls back to layer 0 where Trigger is absent -> TargetType falls back to null (All)
        controller.BeginSearch("spawn", currentLayerIndex: 2, autoLayers: false);
        AssetTypeSelectionPlan manualFallbackTypeMissing = controller.ResolveTypeSelection(
            selectedType: trigger,
            autoLayers: false,
            currentLayerIndex: -1,
            layerCount: 2,
            firstActiveLayerIndex: 0,
            layer => typesByLayer[layer]);
        Assert.False(controller.IsSearchActive);
        Assert.True(manualFallbackTypeMissing.ExitSearch);
        Assert.True(manualFallbackTypeMissing.RestoreLayer);
        Assert.True(manualFallbackTypeMissing.RefreshAssetTypes);
        Assert.Equal(0, manualFallbackTypeMissing.TargetLayerIndex);
        Assert.Null(manualFallbackTypeMissing.TargetType);

        // All layers removed during search -> no layer restored, TargetType becomes null
        controller.BeginSearch("spawn", currentLayerIndex: 1, autoLayers: false);
        AssetTypeSelectionPlan manualNoLayers = controller.ResolveTypeSelection(
            selectedType: timer,
            autoLayers: false,
            currentLayerIndex: -1,
            layerCount: 0,
            firstActiveLayerIndex: -1,
            layer => typesByLayer[layer]);
        Assert.False(controller.IsSearchActive);
        Assert.True(manualNoLayers.ExitSearch);
        Assert.False(manualNoLayers.RestoreLayer);
        Assert.True(manualNoLayers.RefreshAssetTypes);
        Assert.Equal(-1, manualNoLayers.TargetLayerIndex);
        Assert.Null(manualNoLayers.TargetType);

        // Manual-layer active search where layer remained selected (e.g. 0-result search) -> exits search without layer restore
        controller.BeginSearch("no_match", currentLayerIndex: 1, autoLayers: false);
        AssetTypeSelectionPlan manualLayerAlreadySelected = controller.ResolveTypeSelection(
            selectedType: timer,
            autoLayers: false,
            currentLayerIndex: 1,
            layerCount: 3,
            firstActiveLayerIndex: 0,
            layer => typesByLayer[layer]);
        Assert.False(controller.IsSearchActive);
        Assert.True(manualLayerAlreadySelected.ExitSearch);
        Assert.False(manualLayerAlreadySelected.RestoreLayer);
        Assert.False(manualLayerAlreadySelected.RefreshAssetTypes);
        Assert.Equal(1, manualLayerAlreadySelected.TargetLayerIndex);
        Assert.Equal(timer, manualLayerAlreadySelected.TargetType);

        // Auto-layer active search -> exits search, no layer restoration, preserves selected type
        controller.BeginSearch("spawn", currentLayerIndex: -1, autoLayers: true);
        AssetTypeSelectionPlan autoExit = controller.ResolveTypeSelection(
            selectedType: marker,
            autoLayers: true,
            currentLayerIndex: -1,
            layerCount: 0,
            firstActiveLayerIndex: -1);
        Assert.False(controller.IsSearchActive);
        Assert.True(autoExit.ExitSearch);
        Assert.False(autoExit.RestoreLayer);
        Assert.False(autoExit.RefreshAssetTypes);
        Assert.Equal(-1, autoExit.TargetLayerIndex);
        Assert.Equal(marker, autoExit.TargetType);
    }

    [Fact]
    public void ResolveHostSelectionTarget_EnforcesHostOwnershipAndNullGuards_RegardlessOfClearIfEmpty()
    {
        AssetHost localHost = AssetHost.FromLegacy(CreateTrigger("LOCAL_OWNERSHIP_TRIG"), Platform.GameCube, 0);
        AssetHost collidingForeignHost = AssetHost.FromLegacy(CreateTrigger("LOCAL_OWNERSHIP_TRIG"), Platform.GameCube, 0);
        AssetHost foreignHost = AssetHost.FromLegacy(CreateMarker("FOREIGN_OWNERSHIP_MRKR"), Platform.GameCube, 0);

        Assert.Equal(localHost.AssetID, collidingForeignHost.AssetID);
        Assert.NotSame(localHost, collidingForeignHost);

        var ownedHosts = new Dictionary<uint, AssetHost>
        {
            [localHost.AssetID] = localHost,
        };
        bool ContainsOwnedHost(AssetHost host) =>
            ownedHosts.TryGetValue(host.AssetID, out var found) && ReferenceEquals(found, host);

        var listedSearchIds = new HashSet<uint> { localHost.AssetID };
        int getLayerCalls = 0;
        int GetLayer(uint id)
        {
            getLayerCalls++;
            return 0;
        }

        // Foreign host with clearIfEmpty: false returns NoOp and never calls getLayerFromAssetId.
        AssetSelectionTarget foreignNoOp = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [foreignHost],
            clearIfEmpty: false,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: AssetType.Trigger,
            autoLayers: false,
            currentLayerIndex: 1,
            containsHost: ContainsOwnedHost,
            getLayerFromAssetId: GetLayer,
            isSearchActive: false,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.NoOp, foreignNoOp.Action);
        Assert.Equal((AssetKind)AssetType.Trigger, foreignNoOp.TargetType);
        Assert.Equal(1, foreignNoOp.TargetLayerIndex);
        Assert.False(foreignNoOp.LayerChanged);
        Assert.False(foreignNoOp.PreserveSearchState);
        Assert.False(foreignNoOp.ExitSearch);
        Assert.Equal(0, getLayerCalls);

        // Foreign host with clearIfEmpty: true returns ClearSelection and never calls getLayerFromAssetId.
        AssetSelectionTarget foreignClear = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [foreignHost],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: AssetType.Trigger,
            autoLayers: false,
            currentLayerIndex: 1,
            containsHost: ContainsOwnedHost,
            getLayerFromAssetId: GetLayer,
            isSearchActive: false,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.ClearSelection, foreignClear.Action);
        Assert.Equal(0, getLayerCalls);

        // Existing Func<uint, bool> overload delegates and also rejects foreign hosts when clearIfEmpty is false.
        AssetSelectionTarget idOverloadForeignNoOp = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [foreignHost],
            clearIfEmpty: false,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: 0,
            containsAsset: ownedHosts.ContainsKey,
            getLayerFromAssetId: GetLayer,
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.NoOp, idOverloadForeignNoOp.Action);
        Assert.True(idOverloadForeignNoOp.PreserveSearchState);
        Assert.False(idOverloadForeignNoOp.ExitSearch);
        Assert.Equal(0, getLayerCalls);

        // Colliding AssetID host instance is rejected even when ID is currently listed during active search.
        AssetSelectionTarget collidingNoOp = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [collidingForeignHost],
            clearIfEmpty: false,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            containsHost: ContainsOwnedHost,
            getLayerFromAssetId: GetLayer,
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.NoOp, collidingNoOp.Action);
        Assert.True(collidingNoOp.PreserveSearchState);
        Assert.False(collidingNoOp.ExitSearch);
        Assert.Equal(0, getLayerCalls);

        AssetSelectionTarget collidingClear = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [collidingForeignHost],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            containsHost: ContainsOwnedHost,
            getLayerFromAssetId: GetLayer,
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.ClearSelection, collidingClear.Action);
        Assert.True(collidingClear.PreserveSearchState);
        Assert.False(collidingClear.ExitSearch);
        Assert.Equal(0, getLayerCalls);

        // Mixed local + foreign hosts are rejected even when clearIfEmpty is false.
        AssetSelectionTarget mixedNoOp = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [localHost, collidingForeignHost],
            clearIfEmpty: false,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: 0,
            containsHost: ContainsOwnedHost,
            getLayerFromAssetId: GetLayer,
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.NoOp, mixedNoOp.Action);
        Assert.True(mixedNoOp.PreserveSearchState);
        Assert.False(mixedNoOp.ExitSearch);
        Assert.Equal(0, getLayerCalls);

        // Null entries are rejected cleanly with search-state preservation and without calling getLayerFromAssetId.
        AssetSelectionTarget nullEntryNoOp = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [localHost, null],
            clearIfEmpty: false,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            containsHost: ContainsOwnedHost,
            getLayerFromAssetId: GetLayer,
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.NoOp, nullEntryNoOp.Action);
        Assert.True(nullEntryNoOp.PreserveSearchState);
        Assert.False(nullEntryNoOp.ExitSearch);
        Assert.Equal(0, getLayerCalls);

        AssetSelectionTarget nullEntryClear = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [null],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            containsHost: ContainsOwnedHost,
            getLayerFromAssetId: GetLayer,
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.ClearSelection, nullEntryClear.Action);
        Assert.True(nullEntryClear.PreserveSearchState);
        Assert.False(nullEntryClear.ExitSearch);
        Assert.Equal(0, getLayerCalls);

        // Owned host listed during active search still selects in current list and preserves search state.
        AssetSelectionTarget ownedListed = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [localHost],
            clearIfEmpty: false,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: -1,
            containsHost: ContainsOwnedHost,
            getLayerFromAssetId: GetLayer,
            isSearchActive: true,
            currentlyListedIds: listedSearchIds);
        Assert.Equal(AssetSelectionAction.SelectInCurrentList, ownedListed.Action);
        Assert.True(ownedListed.PreserveSearchState);
        Assert.False(ownedListed.ExitSearch);
        Assert.Equal(0, getLayerCalls);
    }
}
