using HipHopFile;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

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
}
