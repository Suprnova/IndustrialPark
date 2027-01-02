using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Assets;

[Collection("Asset visibility")]
public class AssetVisibilityRegistryTests
{
    [Fact]
    public void LegacyAssetVisibilityRegistry_DefaultInstance_RegistersAll80AssetKinds()
    {
        var registry = new LegacyAssetVisibilityRegistry();

        Assert.Equal(81, registry.RegisteredAssetKinds.Count);
        Assert.True(registry.Contains(AssetType.JSP));
        Assert.True(registry.Contains(AssetType.BSP));
        Assert.True(registry.Contains(AssetType.SimpleObject));
        Assert.True(registry.Contains(EvilHopExtensions.AssetTypeTrack));
        Assert.True(registry.Contains(DynamicKind.InteractionSwitchLever));
        Assert.False(registry.Contains(AssetType.Texture));
    }

    [Fact]
    public void LegacyAssetVisibilityRegistry_ExportAndImportDontRenderFlags_RoundTripsAll80Flags()
    {
        var registry = new LegacyAssetVisibilityRegistry();
        Dictionary<string, bool> snapshot = registry.ExportDontRenderFlags();

        try
        {
            Assert.Equal(81, snapshot.Count);

            // Set deterministic mixed visibility pattern across all 81 registered kinds.
            // Note: JSP/BSP share AssetJSP.dontRender, and SimpleObject/Track share AssetSIMP.dontRender.
            var expected = new Dictionary<AssetKind, bool>();
            int index = 0;
            foreach (AssetKind kind in registry.RegisteredAssetKinds)
            {
                bool hidden = (index++ % 2) == 0;
                registry.SetHidden(kind, hidden);
                expected[kind] = hidden;
            }

            // Re-read expected for shared backing fields after loop completes.
            expected[AssetType.JSP] = registry.IsHidden(AssetType.JSP);
            expected[AssetType.BSP] = registry.IsHidden(AssetType.BSP);
            expected[AssetType.SimpleObject] = registry.IsHidden(AssetType.SimpleObject);
            expected[EvilHopExtensions.AssetTypeTrack] = registry.IsHidden(EvilHopExtensions.AssetTypeTrack);

            Assert.Equal(expected[AssetType.JSP], expected[AssetType.BSP]);
            Assert.Equal(expected[AssetType.SimpleObject], expected[EvilHopExtensions.AssetTypeTrack]);

            Dictionary<string, bool> exported = registry.ExportDontRenderFlags();
            Assert.Equal(81, exported.Count);

            // Reset everything to visible, then import exported flags and verify exact round-trip.
            registry.SetAllVisible();
            foreach (AssetKind kind in registry.RegisteredAssetKinds)
                Assert.True(registry.IsVisible(kind));

            registry.ImportDontRenderFlags(exported);

            foreach (AssetKind kind in registry.RegisteredAssetKinds)
                Assert.Equal(expected[kind], registry.IsHidden(kind));
        }
        finally
        {
            registry.ImportDontRenderFlags(snapshot);
        }
    }

    [Fact]
    public void LegacyAssetVisibilityRegistry_ToggleAndSetVisible_UpdatesBackingDelegates()
    {
        bool buttonHidden = false;
        bool triggerHidden = true;

        var registry = new LegacyAssetVisibilityRegistry(
            new Dictionary<AssetKind, (Func<bool> GetHidden, Action<bool> SetHidden)>
            {
                [AssetType.Button] = (() => buttonHidden, value => buttonHidden = value),
                [AssetType.Trigger] = (() => triggerHidden, value => triggerHidden = value),
            });

        Assert.True(registry.IsVisible(AssetType.Button));
        Assert.True(registry.IsHidden(AssetType.Trigger));

        bool newHidden = registry.ToggleHidden(AssetType.Button);
        Assert.True(newHidden);
        Assert.True(buttonHidden);
        Assert.False(registry.IsVisible(AssetType.Button));

        registry.SetVisible(AssetType.Trigger, true);
        Assert.False(triggerHidden);
        Assert.True(registry.IsVisible(AssetType.Trigger));

        // Unknown asset kind returns safe defaults without throwing.
        Assert.False(registry.IsHidden(AssetType.Texture));
        Assert.True(registry.IsVisible(AssetType.Texture));
        Assert.False(registry.ToggleHidden(AssetType.Texture));
    }

    [Fact]
    public void LegacyAssetVisibilityRegistry_ImportDontRenderFlags_SupportsLegacyAndCanonicalKeys()
    {
        bool simpleHidden = false;
        bool portalHidden = false;

        var registry = new LegacyAssetVisibilityRegistry(
            new Dictionary<AssetKind, (Func<bool> GetHidden, Action<bool> SetHidden)>
            {
                [AssetType.SimpleObject] = (() => simpleHidden, value => simpleHidden = value),
                [AssetType.Button] = (() => portalHidden, value => portalHidden = value),
            });

        string legacySimpleKey = LegacyAssetNameTable.GetLegacyName(AssetType.SimpleObject);
        string canonicalButtonKey = LegacyAssetNameTable.GetCanonicalName(AssetType.Button);

        var flags = new Dictionary<string, bool>
        {
            [legacySimpleKey] = true,
            [canonicalButtonKey] = false,
        };

        registry.ImportDontRenderFlags(flags, defaultHidden: true);

        Assert.True(simpleHidden);
        Assert.False(portalHidden);
    }

    [Fact]
    public void LegacyAssetNameTable_TryGetUnambiguousCanonicalName_BlocksAllFiveCollidingPairsAndAllowsNonColliding()
    {
        // All five colliding canonical names belong to a different AssetKind as its legacy name.
        Assert.False(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(AssetType.NPC, out string npcCanonical));
        Assert.Null(npcCanonical);

        Assert.False(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(AssetType.Villain, out string villainCanonical));
        Assert.Null(villainCanonical);

        Assert.False(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(DynamicKind.Flythrough, out string flythroughCanonical));
        Assert.Null(flythroughCanonical);

        Assert.False(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(DynamicKind.Hangable, out string hangableCanonical));
        Assert.Null(hangableCanonical);

        Assert.False(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(DynamicKind.Turret, out string turretCanonical));
        Assert.Null(turretCanonical);

        // Non-colliding canonical names remain usable.
        Assert.True(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(AssetType.UI, out string uiCanonical));
        Assert.Equal("UI", uiCanonical);

        Assert.True(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(AssetType.SoundFX, out string sfxCanonical));
        Assert.Equal("SoundFX", sfxCanonical);

        Assert.True(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(DynamicKind.Teleport, out string teleportCanonical));
        Assert.Equal("Teleport", teleportCanonical);

        Assert.True(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(AssetType.Fly, out string flyCanonical));
        Assert.Equal("Fly", flyCanonical);

        Assert.True(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(AssetType.Hangable, out string assetHangableCanonical));
        Assert.Equal("Hangable", assetHangableCanonical);

        Assert.True(LegacyAssetNameTable.TryGetUnambiguousCanonicalName(DynamicKind.EnemySBTurret, out string enemyTurretCanonical));
        Assert.Equal("EnemySBTurret", enemyTurretCanonical);
    }

    [Fact]
    public void LegacyAssetVisibilityRegistry_ImportDontRenderFlags_DoesNotCrossReadCollidingCanonicalKeys()
    {
        var state = new Dictionary<AssetKind, bool>
        {
            [AssetType.NPC] = false,
            [AssetType.Villain] = false,
            [DynamicKind.Flythrough] = false,
            [DynamicKind.Hangable] = false,
            [DynamicKind.Turret] = false,
            [AssetType.UI] = true,
            [DynamicKind.Teleport] = true,
        };

        var accessors = state.Keys.ToDictionary(
            kind => kind,
            kind => ((Func<bool>)(() => state[kind]), (Action<bool>)(v => state[kind] = v)));
        var registry = new LegacyAssetVisibilityRegistry(accessors);

        // Each colliding kind's own legacy key is omitted, while the colliding canonical name is present as false.
        // Non-colliding canonical keys ("UI", "Teleport") are also present as false and should still apply.
        registry.ImportDontRenderFlags(new Dictionary<string, bool>
        {
            ["NPC"] = false,
            ["Flythrough"] = false,
            ["Hangable"] = false,
            ["Turret"] = false,
            ["UI"] = false,
            ["Teleport"] = false,
        }, defaultHidden: true);

        // AssetType.Villain owns legacy "NPC", so it reads false; AssetType.NPC must NOT read "NPC" and falls back to defaultHidden (true).
        Assert.False(state[AssetType.Villain]);
        Assert.True(state[AssetType.NPC]);

        // All three DYNA colliding kinds must fall back to defaultHidden (true) instead of reading another kind's legacy entry.
        Assert.True(state[DynamicKind.Flythrough]);
        Assert.True(state[DynamicKind.Hangable]);
        Assert.True(state[DynamicKind.Turret]);

        // Non-colliding canonical fallbacks still work.
        Assert.False(state[AssetType.UI]);
        Assert.False(state[DynamicKind.Teleport]);

        // Verify the reverse direction of the NPC/Villain swap: only "Villain" (legacy for AssetType.NPC) is present.
        state[AssetType.NPC] = true;
        state[AssetType.Villain] = false;
        registry.ImportDontRenderFlags(new Dictionary<string, bool>
        {
            ["Villain"] = false,
        }, defaultHidden: true);

        Assert.False(state[AssetType.NPC]);
        Assert.True(state[AssetType.Villain]);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void AssetVisibilityState_ImportDontRenderFlags_SimpleObjectWithoutTrack_PreservesExplicitFlagForPair(
        bool explicitHidden,
        bool defaultHidden)
    {
        var state = new AssetVisibilityState();
        var registry = new LegacyAssetVisibilityRegistry();
        var flags = new Dictionary<string, bool>
        {
            ["SimpleObject"] = explicitHidden,
        };

        state.ImportDontRenderFlags(flags, defaultHidden);
        registry.ImportDontRenderFlags(flags, defaultHidden);

        Assert.Equal(explicitHidden, state.IsHidden(AssetType.SimpleObject));
        Assert.Equal(explicitHidden, state.IsHidden(EvilHopExtensions.AssetTypeTrack));
        Assert.Equal(defaultHidden, state.IsHidden(AssetType.Button));

        Assert.Equal(explicitHidden, registry.IsHidden(AssetType.SimpleObject));
        Assert.Equal(explicitHidden, registry.IsHidden(EvilHopExtensions.AssetTypeTrack));
        Assert.Equal(defaultHidden, registry.IsHidden(AssetType.Button));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void AssetVisibilityState_ImportDontRenderFlags_JspWithoutBsp_PreservesExplicitFlagForPair(
        bool explicitHidden,
        bool defaultHidden)
    {
        var state = new AssetVisibilityState();
        var registry = new LegacyAssetVisibilityRegistry();
        var flags = new Dictionary<string, bool>
        {
            ["JSP"] = explicitHidden,
        };

        state.ImportDontRenderFlags(flags, defaultHidden);
        registry.ImportDontRenderFlags(flags, defaultHidden);

        Assert.Equal(explicitHidden, state.IsHidden(AssetType.JSP));
        Assert.Equal(explicitHidden, state.IsHidden(AssetType.BSP));
        Assert.Equal(defaultHidden, state.IsHidden(AssetType.Button));

        Assert.Equal(explicitHidden, registry.IsHidden(AssetType.JSP));
        Assert.Equal(explicitHidden, registry.IsHidden(AssetType.BSP));
        Assert.Equal(defaultHidden, registry.IsHidden(AssetType.Button));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void AssetVisibilityState_ImportDontRenderFlags_ReversePairsOnly_PreservesExplicitFlagForPair(
        bool explicitHidden,
        bool defaultHidden)
    {
        var trackOnlyState = new AssetVisibilityState();
        var trackOnlyRegistry = new LegacyAssetVisibilityRegistry();
        var trackFlags = new Dictionary<string, bool>
        {
            ["Track"] = explicitHidden,
        };

        trackOnlyState.ImportDontRenderFlags(trackFlags, defaultHidden);
        trackOnlyRegistry.ImportDontRenderFlags(trackFlags, defaultHidden);

        Assert.Equal(explicitHidden, trackOnlyState.IsHidden(AssetType.SimpleObject));
        Assert.Equal(explicitHidden, trackOnlyState.IsHidden(EvilHopExtensions.AssetTypeTrack));
        Assert.Equal(explicitHidden, trackOnlyRegistry.IsHidden(AssetType.SimpleObject));
        Assert.Equal(explicitHidden, trackOnlyRegistry.IsHidden(EvilHopExtensions.AssetTypeTrack));

        var bspOnlyState = new AssetVisibilityState();
        var bspOnlyRegistry = new LegacyAssetVisibilityRegistry();
        var bspFlags = new Dictionary<string, bool>
        {
            ["BSP"] = explicitHidden,
        };

        bspOnlyState.ImportDontRenderFlags(bspFlags, defaultHidden);
        bspOnlyRegistry.ImportDontRenderFlags(bspFlags, defaultHidden);

        Assert.Equal(explicitHidden, bspOnlyState.IsHidden(AssetType.JSP));
        Assert.Equal(explicitHidden, bspOnlyState.IsHidden(AssetType.BSP));
        Assert.Equal(explicitHidden, bspOnlyRegistry.IsHidden(AssetType.JSP));
        Assert.Equal(explicitHidden, bspOnlyRegistry.IsHidden(AssetType.BSP));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AssetVisibilityState_ImportDontRenderFlags_BothPairKeysAbsent_UsesDefaultHidden(bool defaultHidden)
    {
        var state = new AssetVisibilityState();
        var registry = new LegacyAssetVisibilityRegistry();
        var emptyFlags = new Dictionary<string, bool>();

        state.ImportDontRenderFlags(emptyFlags, defaultHidden);
        registry.ImportDontRenderFlags(emptyFlags, defaultHidden);

        Assert.Equal(defaultHidden, state.IsHidden(AssetType.JSP));
        Assert.Equal(defaultHidden, state.IsHidden(AssetType.BSP));
        Assert.Equal(defaultHidden, state.IsHidden(AssetType.SimpleObject));
        Assert.Equal(defaultHidden, state.IsHidden(EvilHopExtensions.AssetTypeTrack));

        Assert.Equal(defaultHidden, registry.IsHidden(AssetType.JSP));
        Assert.Equal(defaultHidden, registry.IsHidden(AssetType.BSP));
        Assert.Equal(defaultHidden, registry.IsHidden(AssetType.SimpleObject));
        Assert.Equal(defaultHidden, registry.IsHidden(EvilHopExtensions.AssetTypeTrack));
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, false, false)]
    public void AssetVisibilityState_ImportDontRenderFlags_BothPairKeysPresent_SynchronizesPairs(
        bool firstFlag,
        bool secondFlag,
        bool expectedHidden,
        bool defaultHidden)
    {
        var state = new AssetVisibilityState();
        var registry = new LegacyAssetVisibilityRegistry();
        var flags = new Dictionary<string, bool>
        {
            ["JSP"] = firstFlag,
            ["BSP"] = secondFlag,
            ["SimpleObject"] = firstFlag,
            ["Track"] = secondFlag,
        };

        state.ImportDontRenderFlags(flags, defaultHidden);
        registry.ImportDontRenderFlags(flags, defaultHidden);

        Assert.Equal(expectedHidden, state.IsHidden(AssetType.JSP));
        Assert.Equal(expectedHidden, state.IsHidden(AssetType.BSP));
        Assert.Equal(expectedHidden, state.IsHidden(AssetType.SimpleObject));
        Assert.Equal(expectedHidden, state.IsHidden(EvilHopExtensions.AssetTypeTrack));

        Assert.Equal(expectedHidden, registry.IsHidden(AssetType.JSP));
        Assert.Equal(expectedHidden, registry.IsHidden(AssetType.BSP));
        Assert.Equal(expectedHidden, registry.IsHidden(AssetType.SimpleObject));
        Assert.Equal(expectedHidden, registry.IsHidden(EvilHopExtensions.AssetTypeTrack));
    }

    [Fact]
    public void MenuToolTipConfigurator_AbsentOrNullToolTip_DegradesGracefullyWithoutThrowing()
    {
        RunOnSta(() =>
        {
            using var menuStrip = new MenuStrip();
            var rootItem = new ToolStripMenuItem("File");
            var nestedItem = new ToolStripMenuItem("Recent");
            nestedItem.DropDownItems.Add(new ToolStripMenuItem("Level1.hip"));
            rootItem.DropDownItems.Add(nestedItem);
            menuStrip.Items.Add(rootItem);

            // Case 1: Resolver returns null (simulating missing internal ToolStrip.ToolTip property)
            bool nullResult = MenuToolTipConfigurator.TryConfigureMenuToolTips(
                menuStrip,
                _ => null,
                _ => true);
            Assert.False(nullResult);

            // Case 2: Resolver throws InvalidOperationException
            bool throwResult = MenuToolTipConfigurator.TryConfigureMenuToolTips(
                menuStrip,
                _ => throw new InvalidOperationException("Simulated missing internal property"),
                _ => true);
            Assert.False(throwResult);

            // Case 3: Handle initializer returns false
            using var toolTip = new ToolTip();
            bool handleFailedResult = MenuToolTipConfigurator.TryConfigureMenuToolTips(
                menuStrip,
                _ => toolTip,
                _ => false);
            Assert.False(handleFailedResult);

            // Case 4: Valid ToolTip and handle configures all delays across nested dropdowns
            int configuredCount = 0;
            bool successResult = MenuToolTipConfigurator.TryConfigureMenuToolTips(
                menuStrip,
                _ =>
                {
                    configuredCount++;
                    return toolTip;
                },
                _ => true,
                autoPopDelay: 15000,
                initialDelay: 250,
                reshowDelay: 120);

            Assert.True(successResult);
            Assert.Equal(2, configuredCount);
            Assert.Equal(15000, toolTip.AutoPopDelay);
            Assert.Equal(250, toolTip.InitialDelay);
            Assert.Equal(120, toolTip.ReshowDelay);
        });
    }

    [Fact]
    public void MenuToolTipConfigurator_NullMenuStrip_ReturnsFalseWithoutThrowing()
    {
        Assert.False(MenuToolTipConfigurator.TryConfigureMenuToolTips(null));
    }

    private static void RunOnSta(Action action)
    {
        ExceptionDispatchInfo captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        captured?.Throw();
    }
}
