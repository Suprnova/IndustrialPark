using IndustrialPark.ArchiveEditors;
using System;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.Assets;

public class AssetAutocompleteTrackerTests
{
    [Fact]
    public void Reset_DeduplicatesNamesAndTracksReferenceCounts()
    {
        var tracker = new AssetAutocompleteTracker();

        string[] initial = tracker.Reset(["PLAT_01", "TRIG_01", "PLAT_01", "", null, "MRKR_01"]);

        Assert.Equal(3, tracker.UniqueNameCount);
        Assert.Equal(2, tracker.GetCount("PLAT_01"));
        Assert.Equal(1, tracker.GetCount("TRIG_01"));
        Assert.Equal(1, tracker.GetCount("MRKR_01"));
        Assert.Equal(0, tracker.GetCount("MISSING"));
        Assert.Equal(["MRKR_01", "PLAT_01", "TRIG_01"], initial.OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void ApplyChanges_TracksReferenceCountsForIncrementalAddsAndRemovals()
    {
        var tracker = new AssetAutocompleteTracker(rebuildRemovalThreshold: 4);
        tracker.Reset(["PLAT_01", "PLAT_01", "TRIG_01"]);

        // Adding a duplicate name increments count without adding a duplicate UI entry
        AssetAutocompleteDiff addDuplicate = tracker.ApplyChanges(["PLAT_01", "NEW_ASSET"], []);
        Assert.False(addDuplicate.ShouldRebuild);
        Assert.Equal(["NEW_ASSET"], addDuplicate.NamesToAdd);
        Assert.Empty(addDuplicate.NamesToRemove);
        Assert.Equal(3, tracker.GetCount("PLAT_01"));
        Assert.Equal(1, tracker.GetCount("NEW_ASSET"));

        // Removing one instance of a duplicated name decrements count without removing from UI
        AssetAutocompleteDiff removeOneDuplicate = tracker.ApplyChanges([], ["PLAT_01"]);
        Assert.False(removeOneDuplicate.ShouldRebuild);
        Assert.Empty(removeOneDuplicate.NamesToAdd);
        Assert.Empty(removeOneDuplicate.NamesToRemove);
        Assert.Equal(2, tracker.GetCount("PLAT_01"));

        // Removing the last instance of a unique name removes it incrementally
        AssetAutocompleteDiff removeUnique = tracker.ApplyChanges([], ["TRIG_01"]);
        Assert.False(removeUnique.ShouldRebuild);
        Assert.Empty(removeUnique.NamesToAdd);
        Assert.Equal(["TRIG_01"], removeUnique.NamesToRemove);
        Assert.Equal(0, tracker.GetCount("TRIG_01"));

        // Removing an already-absent name is a safe no-op
        AssetAutocompleteDiff removeMissing = tracker.ApplyChanges([], ["TRIG_01", "NEVER_EXISTED"]);
        Assert.False(removeMissing.ShouldRebuild);
        Assert.Empty(removeMissing.NamesToAdd);
        Assert.Empty(removeMissing.NamesToRemove);
    }

    [Fact]
    public void ApplyChanges_CancelsSameBatchAddAndRemoveNetZero()
    {
        var tracker = new AssetAutocompleteTracker();
        tracker.Reset(["ASSET_A"]);

        AssetAutocompleteDiff diff = tracker.ApplyChanges(["ASSET_A", "ASSET_B"], ["ASSET_A", "ASSET_B"]);

        Assert.False(diff.ShouldRebuild);
        Assert.Empty(diff.NamesToAdd);
        Assert.Empty(diff.NamesToRemove);
        Assert.Equal(1, tracker.GetCount("ASSET_A"));
        Assert.Equal(0, tracker.GetCount("ASSET_B"));
    }

    [Fact]
    public void ApplyChanges_TriggersFullRebuildAtThresholdWithRemainingUniqueNames()
    {
        var tracker = new AssetAutocompleteTracker(rebuildRemovalThreshold: 3);
        tracker.Reset(["A", "B", "C", "D", "D"]);

        // Removing A, B, C reaches threshold (3 unique names removed); D remains (count 2) and E is added
        AssetAutocompleteDiff diff = tracker.ApplyChanges(["E"], ["A", "B", "C", "D"]);

        Assert.True(diff.ShouldRebuild);
        Assert.Empty(diff.NamesToAdd);
        Assert.Empty(diff.NamesToRemove);
        Assert.NotNull(diff.FullRebuildNames);
        Assert.Equal(["D", "E"], diff.FullRebuildNames.OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(1, tracker.GetCount("D"));
        Assert.Equal(1, tracker.GetCount("E"));
        Assert.Equal(0, tracker.GetCount("A"));
    }

    [Fact]
    public void Clear_AndConstructorValidation_WorkAsExpected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AssetAutocompleteTracker(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AssetAutocompleteTracker(-5));

        var tracker = new AssetAutocompleteTracker();
        tracker.Reset(["A", "B"]);
        Assert.Equal(2, tracker.UniqueNameCount);

        tracker.Clear();
        Assert.Equal(0, tracker.UniqueNameCount);
        Assert.Equal(0, tracker.GetCount("A"));
    }
}
