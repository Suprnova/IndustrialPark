using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class UiBatchingOptimizationTests
{
    private static List<Asset> CreateTestAssets(int count)
    {
        var assets = new List<Asset>(count);
        for (int i = 0; i < count; i++)
            assets.Add(new AssetTRIG($"trig_batch_{i}", new Vector3(i, 0f, 0f), AssetTemplate.Box_Trigger));
        return assets;
    }

    [Fact]
    public void AssetSelectionManager_SetSelected_FiresSelectionChangedOncePerBatch()
    {
        var manager = new AssetSelectionManager();
        var assets = CreateTestAssets(200);
        int notifications = 0;
        manager.SelectionChanged += () => notifications++;

        manager.SetSelected(assets);

        Assert.Equal(1, notifications);
        Assert.Equal(200, manager.SelectedAssetCount);
        Assert.All(assets, a => Assert.True(a.isSelected));

        // Selecting the exact same set again should be a no-op
        manager.SetSelected(assets);
        Assert.Equal(1, notifications);
        Assert.Equal(200, manager.SelectedAssetCount);

        // Replacing selection with a different subset should fire once
        var subset = assets.Take(50).ToList();
        manager.SetSelected(subset);
        Assert.Equal(2, notifications);
        Assert.Equal(50, manager.SelectedAssetCount);
        Assert.All(subset, a => Assert.True(a.isSelected));
        Assert.All(assets.Skip(50), a => Assert.False(a.isSelected));
    }

    [Fact]
    public void AssetSelectionManager_UnselectAndUnselectAll_FireOncePerBatch()
    {
        var manager = new AssetSelectionManager();
        var assets = CreateTestAssets(100);
        manager.SetSelected(assets);

        int notifications = 0;
        manager.SelectionChanged += () => notifications++;

        manager.Unselect(assets.Take(40));
        Assert.Equal(1, notifications);
        Assert.Equal(60, manager.SelectedAssetCount);

        // Unselecting already-unselected assets should not fire
        manager.Unselect(assets.Take(40));
        Assert.Equal(1, notifications);

        manager.UnselectAll();
        Assert.Equal(2, notifications);
        Assert.Equal(0, manager.SelectedAssetCount);
        Assert.All(assets, a => Assert.False(a.isSelected));

        // UnselectAll on empty selection should not fire
        manager.UnselectAll();
        Assert.Equal(2, notifications);
    }

    [Fact]
    public void ArchiveEditor_GetAssetTypeDisplayName_MatchesEnumToStringForAllValues()
    {
        foreach (AssetType assetType in Enum.GetValues<AssetType>())
            Assert.Equal(assetType.ToString(), ArchiveEditor.GetAssetTypeDisplayName(assetType));
    }

    [Fact]
    public void LinkEditor_AutocompleteCache_ReusesInstancesUntilAssetReferencesChanged()
    {
        var previousManager = Program.ArchiveManager;
        bool previousLegacy = HexUIntTypeConverter.Legacy;
        try
        {
            LinkEditor.DetachAutocompleteCache();
            HexUIntTypeConverter.Legacy = false;
            var manager = new ArchiveEditorManager();
            Program.ArchiveManager = manager;

            var first = LinkEditor.GetAutocompleteSources();
            var second = LinkEditor.GetAutocompleteSources();

            Assert.Same(first.Objects, second.Objects);
            Assert.Same(first.All, second.All);

            manager.NotifyAssetReferencesChanged();

            var third = LinkEditor.GetAutocompleteSources();
            Assert.NotSame(first.Objects, third.Objects);
            Assert.NotSame(first.All, third.All);
        }
        finally
        {
            LinkEditor.DetachAutocompleteCache();
            Program.ArchiveManager = previousManager;
            HexUIntTypeConverter.Legacy = previousLegacy;
        }
    }

    [Fact]
    public void LinkEditor_AutocompleteCache_InvalidatesOnNotifyArchiveStateChangedMenus()
    {
        RunOnSta(() =>
        {
            var previousManager = Program.ArchiveManager;
            bool previousLegacy = HexUIntTypeConverter.Legacy;
            try
            {
                LinkEditor.DetachAutocompleteCache();
                HexUIntTypeConverter.Legacy = false;
                var manager = new ArchiveEditorManager();
                Program.ArchiveManager = manager;

                using var archiveEditor = new ArchiveEditor(null, null)
                {
                    archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "test", false, false, false),
                };
                _ = archiveEditor.Handle;
                var asset = new AssetTRIG("trig_old_name", Vector3.Zero, AssetTemplate.Box_Trigger);
                archiveEditor.archive.AddNewAsset(asset, archiveEditor.archive.AddLayer());
                var host = archiveEditor.archive.GetHost(asset.assetID);
                manager.ArchiveEditors.Add(archiveEditor);

                var beforeRename = LinkEditor.GetAutocompleteSources();
                Assert.Contains("trig_old_name", beforeRename.Objects.Cast<string>());
                Assert.Contains("trig_old_name", beforeRename.All.Cast<string>());

                host.AssetName = "trig_new_name";
                archiveEditor.NotifyArchiveStateChanged(ArchiveRefreshKind.Menus);

                // Invalidation is coalesced into the deferred RefreshArchiveView flush
                var beforeFlush = LinkEditor.GetAutocompleteSources();
                Assert.Same(beforeRename.Objects, beforeFlush.Objects);
                Assert.Same(beforeRename.All, beforeFlush.All);

                System.Windows.Forms.Application.DoEvents();

                var afterRename = LinkEditor.GetAutocompleteSources();
                Assert.NotSame(beforeRename.Objects, afterRename.Objects);
                Assert.NotSame(beforeRename.All, afterRename.All);
                Assert.DoesNotContain("trig_old_name", afterRename.Objects.Cast<string>());
                Assert.Contains("trig_new_name", afterRename.Objects.Cast<string>());
                Assert.Contains("trig_new_name", afterRename.All.Cast<string>());
            }
            finally
            {
                LinkEditor.DetachAutocompleteCache();
                Program.ArchiveManager = previousManager;
                HexUIntTypeConverter.Legacy = previousLegacy;
            }
        });
    }

    [Fact]
    public void LinkEditorAutocompleteCache_IsSubscribedTo_TracksActiveArchiveManager()
    {
        var previousManager = Program.ArchiveManager;
        bool previousLegacy = HexUIntTypeConverter.Legacy;
        try
        {
            LinkEditor.DetachAutocompleteCache();
            HexUIntTypeConverter.Legacy = false;
            var managerA = new ArchiveEditorManager();
            var managerB = new ArchiveEditorManager();
            Program.ArchiveManager = managerA;

            Assert.False(LinkEditorAutocompleteCache.IsSubscribedTo(null));
            Assert.False(LinkEditorAutocompleteCache.IsSubscribedTo(managerA));

            _ = LinkEditor.GetAutocompleteSources();

            Assert.True(LinkEditorAutocompleteCache.IsSubscribedTo(managerA));
            Assert.False(LinkEditorAutocompleteCache.IsSubscribedTo(managerB));

            LinkEditor.DetachAutocompleteCache();
            Assert.False(LinkEditorAutocompleteCache.IsSubscribedTo(managerA));
        }
        finally
        {
            LinkEditor.DetachAutocompleteCache();
            Program.ArchiveManager = previousManager;
            HexUIntTypeConverter.Legacy = previousLegacy;
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "UI batching optimization test did not complete.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
