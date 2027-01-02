using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

[Collection("Asset visibility")]
public class VisibilityMenuAndBatchUpdateTests
{
    [Fact]
    public void DiffVisibilityMenuEntries_NullCurrent_ReturnsRebuild()
    {
        var next = new[]
        {
            new AssetVisibilityMenuEntry(AssetType.Button, "Button", true),
        };

        Assert.Equal(
            AssetVisibilityMenuDiffKind.Rebuild,
            MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(null, next));
    }

    [Fact]
    public void DiffVisibilityMenuEntries_UnchangedSequence_ReturnsUnchanged()
    {
        var current = new[]
        {
            new AssetVisibilityMenuEntry(AssetType.Button, "Button", true),
            new AssetVisibilityMenuEntry(AssetType.Trigger, "Trigger", false),
        };
        var next = new[]
        {
            new AssetVisibilityMenuEntry(AssetType.Button, "Button", true),
            new AssetVisibilityMenuEntry(AssetType.Trigger, "Trigger", false),
        };

        Assert.Equal(
            AssetVisibilityMenuDiffKind.Unchanged,
            MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(current, next));
    }

    [Fact]
    public void DiffVisibilityMenuEntries_VisibilityOnlyChange_ReturnsUpdateVisibilityOnly()
    {
        var current = new[]
        {
            new AssetVisibilityMenuEntry(AssetType.Button, "Button", true),
            new AssetVisibilityMenuEntry(AssetType.Trigger, "Trigger", false),
        };
        var next = new[]
        {
            new AssetVisibilityMenuEntry(AssetType.Button, "Button", false),
            new AssetVisibilityMenuEntry(AssetType.Trigger, "Trigger", true),
        };

        Assert.Equal(
            AssetVisibilityMenuDiffKind.UpdateVisibilityOnly,
            MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(current, next));
    }

    [Fact]
    public void DiffVisibilityMenuEntries_LabelChange_ReturnsRebuild()
    {
        var registry = new LegacyAssetVisibilityRegistry();
        var snapshot = registry.ExportDontRenderFlags();
        bool previousLegacy = AssetTypeContainer.LegacyAssetNameFormat;

        try
        {
            registry.SetAllVisible();
            AssetTypeContainer.LegacyAssetNameFormat = false;

            var villainOnly = MainFormWorkspaceCoordinator.BuildVisibilityMenuEntries(
                [AssetType.Villain],
                registry);
            var villainWithDuplicator = MainFormWorkspaceCoordinator.BuildVisibilityMenuEntries(
                [AssetType.Villain, AssetType.Duplicator],
                registry);

            Assert.Single(villainOnly);
            Assert.Single(villainWithDuplicator);
            Assert.Equal(villainOnly[0].Kind, villainWithDuplicator[0].Kind);
            Assert.NotEqual(villainOnly[0].Label, villainWithDuplicator[0].Label);
            Assert.Equal(
                AssetVisibilityMenuDiffKind.Rebuild,
                MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(villainOnly, villainWithDuplicator));

            // Toggling LegacyAssetNameFormat changes labels and must trigger a rebuild.
            var canonicalEntries = MainFormWorkspaceCoordinator.BuildVisibilityMenuEntries(
                [AssetType.SimpleObject, AssetType.Villain],
                registry);

            AssetTypeContainer.LegacyAssetNameFormat = true;
            var legacyEntries = MainFormWorkspaceCoordinator.BuildVisibilityMenuEntries(
                [AssetType.SimpleObject, AssetType.Villain],
                registry);

            Assert.Equal(
                AssetVisibilityMenuDiffKind.Rebuild,
                MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(canonicalEntries, legacyEntries));
        }
        finally
        {
            AssetTypeContainer.LegacyAssetNameFormat = previousLegacy;
            registry.ImportDontRenderFlags(snapshot);
        }
    }

    [Fact]
    public void DiffVisibilityMenuEntries_KindAdditionRemovalOrReorder_ReturnsRebuild()
    {
        var baseline = new[]
        {
            new AssetVisibilityMenuEntry(AssetType.Button, "Button", true),
            new AssetVisibilityMenuEntry(AssetType.Trigger, "Trigger", true),
        };
        var added = new[]
        {
            new AssetVisibilityMenuEntry(AssetType.Button, "Button", true),
            new AssetVisibilityMenuEntry(AssetType.Platform, "Platform", true),
            new AssetVisibilityMenuEntry(AssetType.Trigger, "Trigger", true),
        };
        var removed = new[]
        {
            new AssetVisibilityMenuEntry(AssetType.Button, "Button", true),
        };
        var reordered = new[]
        {
            new AssetVisibilityMenuEntry(AssetType.Trigger, "Trigger", true),
            new AssetVisibilityMenuEntry(AssetType.Button, "Button", true),
        };

        Assert.Equal(
            AssetVisibilityMenuDiffKind.Rebuild,
            MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(baseline, added));
        Assert.Equal(
            AssetVisibilityMenuDiffKind.Rebuild,
            MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(baseline, removed));
        Assert.Equal(
            AssetVisibilityMenuDiffKind.Rebuild,
            MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(baseline, reordered));
    }

    [Fact]
    public void ApplyBulkVisibilityUpdate_EnableAllAndDisableAll_BatchRegistrySyncToolbarAndReopenOnce()
    {
        var state = new Dictionary<AssetKind, bool>
        {
            [AssetType.Button] = true,
            [AssetType.Trigger] = false,
            [AssetType.Platform] = true,
        };
        var registry = CreateCustomRegistry(state);
        AssetKind[] displayedKinds = [AssetType.Button, AssetType.Trigger, AssetType.Platform];
        var menuChecks = new Dictionary<AssetKind, bool>
        {
            [AssetType.Button] = false,
            [AssetType.Trigger] = true,
            [AssetType.Platform] = false,
        };

        int syncCalls = 0;
        int toolbarCalls = 0;
        int dropDownCalls = 0;

        var enablePlan = MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
            BulkAssetVisibilityAction.EnableAll,
            displayedKinds,
            registry,
            syncMenuCheckStates: () =>
            {
                syncCalls++;
                foreach (var kind in displayedKinds)
                    menuChecks[kind] = registry.IsVisible(kind);
            },
            updateToolbarVisibilityButtons: () => toolbarCalls++,
            showDropDowns: () => dropDownCalls++);

        Assert.True(enablePlan.ReopenDropDowns);
        Assert.Equal(1, syncCalls);
        Assert.Equal(1, toolbarCalls);
        Assert.Equal(1, dropDownCalls);
        Assert.All(displayedKinds, kind =>
        {
            Assert.True(registry.IsVisible(kind));
            Assert.True(menuChecks[kind]);
        });

        var disablePlan = MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
            BulkAssetVisibilityAction.DisableAll,
            displayedKinds,
            registry,
            syncMenuCheckStates: () =>
            {
                syncCalls++;
                foreach (var kind in displayedKinds)
                    menuChecks[kind] = registry.IsVisible(kind);
            },
            updateToolbarVisibilityButtons: () => toolbarCalls++,
            showDropDowns: () => dropDownCalls++);

        Assert.True(disablePlan.ReopenDropDowns);
        Assert.Equal(2, syncCalls);
        Assert.Equal(2, toolbarCalls);
        Assert.Equal(2, dropDownCalls);
        Assert.All(displayedKinds, kind =>
        {
            Assert.False(registry.IsVisible(kind));
            Assert.False(menuChecks[kind]);
        });
    }

    [Fact]
    public void ApplyBulkVisibilityUpdate_UiModeToggle_UpdatesUiAndNonUiWithoutReopeningDropDowns()
    {
        var state = new Dictionary<AssetKind, bool>
        {
            [AssetType.UI] = true,
            [AssetType.UIFont] = true,
            [AssetType.Button] = false,
            [AssetType.Trigger] = false,
        };
        var registry = CreateCustomRegistry(state);
        // Deliberately omit UIFont from displayedKinds to verify UI/UIFont are always updated.
        AssetKind[] displayedKinds = [AssetType.UI, AssetType.Button, AssetType.Trigger];
        var menuChecks = displayedKinds.ToDictionary(k => k, k => registry.IsVisible(k));

        int toolbarCalls = 0;
        int dropDownCalls = 0;

        var enableUiPlan = MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
            BulkAssetVisibilityAction.EnableUiMode,
            displayedKinds,
            registry,
            syncMenuCheckStates: () =>
            {
                foreach (var kind in displayedKinds)
                    menuChecks[kind] = registry.IsVisible(kind);
            },
            updateToolbarVisibilityButtons: () => toolbarCalls++,
            showDropDowns: () => dropDownCalls++);

        Assert.False(enableUiPlan.ReopenDropDowns);
        Assert.Equal(1, toolbarCalls);
        Assert.Equal(0, dropDownCalls);
        Assert.True(registry.IsVisible(AssetType.UI));
        Assert.True(registry.IsVisible(AssetType.UIFont));
        Assert.False(registry.IsVisible(AssetType.Button));
        Assert.False(registry.IsVisible(AssetType.Trigger));
        Assert.True(menuChecks[AssetType.UI]);
        Assert.False(menuChecks[AssetType.Button]);
        Assert.False(menuChecks[AssetType.Trigger]);

        var disableUiPlan = MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
            BulkAssetVisibilityAction.DisableUiMode,
            displayedKinds,
            registry,
            syncMenuCheckStates: () =>
            {
                foreach (var kind in displayedKinds)
                    menuChecks[kind] = registry.IsVisible(kind);
            },
            updateToolbarVisibilityButtons: () => toolbarCalls++,
            showDropDowns: () => dropDownCalls++);

        Assert.False(disableUiPlan.ReopenDropDowns);
        Assert.Equal(2, toolbarCalls);
        Assert.Equal(0, dropDownCalls);
        Assert.False(registry.IsVisible(AssetType.UI));
        Assert.False(registry.IsVisible(AssetType.UIFont));
        Assert.True(registry.IsVisible(AssetType.Button));
        Assert.True(registry.IsVisible(AssetType.Trigger));
        Assert.False(menuChecks[AssetType.UI]);
        Assert.True(menuChecks[AssetType.Button]);
        Assert.True(menuChecks[AssetType.Trigger]);
    }

    [Fact]
    public void ApplyBulkVisibilityUpdate_UnhideAll_MakesDisplayedKindsVisibleWithoutReopeningDropDowns()
    {
        var state = new Dictionary<AssetKind, bool>
        {
            [AssetType.Button] = true,
            [AssetType.Trigger] = true,
            [AssetType.Platform] = false,
        };
        var registry = CreateCustomRegistry(state);
        AssetKind[] displayedKinds = [AssetType.Button, AssetType.Trigger, AssetType.Platform];
        var menuChecks = displayedKinds.ToDictionary(k => k, k => registry.IsVisible(k));

        int toolbarCalls = 0;
        int dropDownCalls = 0;

        var plan = MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
            BulkAssetVisibilityAction.UnhideAll,
            displayedKinds,
            registry,
            syncMenuCheckStates: () =>
            {
                foreach (var kind in displayedKinds)
                    menuChecks[kind] = registry.IsVisible(kind);
            },
            updateToolbarVisibilityButtons: () => toolbarCalls++,
            showDropDowns: () => dropDownCalls++);

        Assert.False(plan.ReopenDropDowns);
        Assert.Equal(1, toolbarCalls);
        Assert.Equal(0, dropDownCalls);
        Assert.All(displayedKinds, kind =>
        {
            Assert.True(registry.IsVisible(kind));
            Assert.True(menuChecks[kind]);
        });
    }

    [Fact]
    public void ApplyBulkVisibilityUpdate_SharedBackingPairs_StaySynchronizedAcrossAllBulkActions()
    {
        var registry = new LegacyAssetVisibilityRegistry();
        var snapshot = registry.ExportDontRenderFlags();

        try
        {
            AssetKind[] displayedKinds =
            [
                AssetType.JSP,
                AssetType.BSP,
                AssetType.SimpleObject,
                EvilHopExtensions.AssetTypeTrack,
                AssetType.UI,
                AssetType.UIFont,
            ];
            var menuChecks = new Dictionary<AssetKind, bool>();
            void SyncMenu()
            {
                foreach (var kind in displayedKinds)
                    menuChecks[kind] = registry.IsVisible(kind);
            }

            int toolbarCalls = 0;
            int dropDownCalls = 0;

            // Disable all -> both pairs hidden and synchronized.
            MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
                BulkAssetVisibilityAction.DisableAll,
                displayedKinds,
                registry,
                SyncMenu,
                () => toolbarCalls++,
                () => dropDownCalls++);

            Assert.Equal(1, toolbarCalls);
            Assert.Equal(1, dropDownCalls);
            Assert.False(registry.IsVisible(AssetType.JSP));
            Assert.False(registry.IsVisible(AssetType.BSP));
            Assert.False(registry.IsVisible(AssetType.SimpleObject));
            Assert.False(registry.IsVisible(EvilHopExtensions.AssetTypeTrack));
            Assert.Equal(menuChecks[AssetType.JSP], menuChecks[AssetType.BSP]);
            Assert.Equal(menuChecks[AssetType.SimpleObject], menuChecks[EvilHopExtensions.AssetTypeTrack]);
            Assert.False(menuChecks[AssetType.JSP]);
            Assert.False(menuChecks[AssetType.SimpleObject]);

            // Enable all -> both pairs visible and synchronized.
            MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
                BulkAssetVisibilityAction.EnableAll,
                displayedKinds,
                registry,
                SyncMenu,
                () => toolbarCalls++,
                () => dropDownCalls++);

            Assert.Equal(2, toolbarCalls);
            Assert.Equal(2, dropDownCalls);
            Assert.True(registry.IsVisible(AssetType.JSP));
            Assert.True(registry.IsVisible(AssetType.BSP));
            Assert.True(registry.IsVisible(AssetType.SimpleObject));
            Assert.True(registry.IsVisible(EvilHopExtensions.AssetTypeTrack));
            Assert.True(menuChecks[AssetType.JSP]);
            Assert.True(menuChecks[AssetType.BSP]);
            Assert.True(menuChecks[AssetType.SimpleObject]);
            Assert.True(menuChecks[EvilHopExtensions.AssetTypeTrack]);

            // Enable UI mode -> UI/UIFont visible, both shared pairs hidden, dropdown not reopened.
            MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
                BulkAssetVisibilityAction.EnableUiMode,
                displayedKinds,
                registry,
                SyncMenu,
                () => toolbarCalls++,
                () => dropDownCalls++);

            Assert.Equal(3, toolbarCalls);
            Assert.Equal(2, dropDownCalls);
            Assert.True(registry.IsVisible(AssetType.UI));
            Assert.True(registry.IsVisible(AssetType.UIFont));
            Assert.False(registry.IsVisible(AssetType.JSP));
            Assert.False(registry.IsVisible(AssetType.BSP));
            Assert.False(registry.IsVisible(AssetType.SimpleObject));
            Assert.False(registry.IsVisible(EvilHopExtensions.AssetTypeTrack));
            Assert.False(menuChecks[AssetType.JSP]);
            Assert.False(menuChecks[AssetType.BSP]);
            Assert.False(menuChecks[AssetType.SimpleObject]);
            Assert.False(menuChecks[EvilHopExtensions.AssetTypeTrack]);

            // Unhide all -> both shared pairs visible again, dropdown not reopened.
            MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
                BulkAssetVisibilityAction.UnhideAll,
                displayedKinds,
                registry,
                SyncMenu,
                () => toolbarCalls++,
                () => dropDownCalls++);

            Assert.Equal(4, toolbarCalls);
            Assert.Equal(2, dropDownCalls);
            Assert.True(registry.IsVisible(AssetType.JSP));
            Assert.True(registry.IsVisible(AssetType.BSP));
            Assert.True(registry.IsVisible(AssetType.SimpleObject));
            Assert.True(registry.IsVisible(EvilHopExtensions.AssetTypeTrack));
            Assert.True(menuChecks[AssetType.JSP]);
            Assert.True(menuChecks[AssetType.BSP]);
            Assert.True(menuChecks[AssetType.SimpleObject]);
            Assert.True(menuChecks[EvilHopExtensions.AssetTypeTrack]);
        }
        finally
        {
            registry.ImportDontRenderFlags(snapshot);
        }
    }

    [Fact]
    public void PlanBulkVisibilityUpdate_HandlesNullDeduplicationAndValidation()
    {
        var nullEnablePlan = MainFormWorkspaceCoordinator.PlanBulkVisibilityUpdate(
            BulkAssetVisibilityAction.EnableAll,
            null);
        Assert.Empty(nullEnablePlan.Changes);
        Assert.True(nullEnablePlan.ReopenDropDowns);

        var nullUiPlan = MainFormWorkspaceCoordinator.PlanBulkVisibilityUpdate(
            BulkAssetVisibilityAction.EnableUiMode,
            null);
        Assert.Equal(
            [
                new AssetVisibilityChange(AssetType.UI, true),
                new AssetVisibilityChange(AssetType.UIFont, true),
            ],
            nullUiPlan.Changes);
        Assert.False(nullUiPlan.ReopenDropDowns);

        var dedupedPlan = MainFormWorkspaceCoordinator.PlanBulkVisibilityUpdate(
            BulkAssetVisibilityAction.DisableAll,
            [AssetType.Button, AssetType.Button, AssetType.Trigger]);
        Assert.Equal(
            [
                new AssetVisibilityChange(AssetType.Button, false),
                new AssetVisibilityChange(AssetType.Trigger, false),
            ],
            dedupedPlan.Changes);
        Assert.True(dedupedPlan.ReopenDropDowns);

        Assert.Throws<ArgumentNullException>(() =>
            MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries([], null));
        Assert.Throws<ArgumentNullException>(() =>
            MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(BulkAssetVisibilityAction.EnableAll, [], null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MainFormWorkspaceCoordinator.PlanBulkVisibilityUpdate((BulkAssetVisibilityAction)999, []));
    }

    private static LegacyAssetVisibilityRegistry CreateCustomRegistry(Dictionary<AssetKind, bool> hiddenState)
    {
        var accessors = hiddenState.Keys.ToDictionary(
            kind => kind,
            kind => ((Func<bool>)(() => hiddenState[kind]), (Action<bool>)(v => hiddenState[kind] = v)));
        return new LegacyAssetVisibilityRegistry(accessors);
    }
}
