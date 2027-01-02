using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public sealed class AssetReferenceGridPaintAndTraversalTests
{
    private sealed class StubArchiveContext(params uint[] presentAssetIds) : IArchiveContext
    {
        private readonly HashSet<uint> present = [.. presentAssetIds];

        public bool AssetExists(uint assetID) => present.Contains(assetID);
        public string GetAssetName(uint assetID) => $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out IndustrialPark.Archives.AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => present.Contains(assetID);
    }

    private sealed class MixedReferencePoco
    {
        [ValidReferenceRequired]
        public AssetID LegacyRequired { get; set; }

        public AssetID LegacyOptional { get; set; }

        [ValidReferenceRequired]
        public AssetId EvilHopRequired { get; set; }

        public AssetId EvilHopOptional { get; set; }
    }

    private sealed class NestedReferenceHolder
    {
        public MixedReferencePoco Inner { get; set; }
    }

    private static void WithArchiveContext(IArchiveContext context, Action action)
    {
        IArchiveContext previous = AssetServices.ArchiveContext;
        try
        {
            AssetServices.ArchiveContext = context;
            action();
        }
        finally
        {
            AssetServices.ArchiveContext = previous;
        }
    }

    [Fact]
    public void UnifiedMultiObjectTraversal_ResolveReferenceStateAndStateCache_ReturnIdenticalResults()
    {
        const uint presentId = 0x61000001u;
        const uint missingId = 0x61000002u;

        WithArchiveContext(new StubArchiveContext(presentId), () =>
        {
            var cache = new AssetReferenceStateCache();
            PropertyDescriptorCollection props = TypeDescriptor.GetProperties(typeof(MixedReferencePoco));

            var holderPresent = new NestedReferenceHolder
            {
                Inner = new MixedReferencePoco
                {
                    LegacyRequired = presentId,
                    LegacyOptional = presentId,
                    EvilHopRequired = new AssetId(presentId),
                    EvilHopOptional = new AssetId(presentId),
                }
            };
            var holderMissing = new NestedReferenceHolder
            {
                Inner = new MixedReferencePoco
                {
                    LegacyRequired = missingId,
                    LegacyOptional = missingId,
                    EvilHopRequired = new AssetId(missingId),
                    EvilHopOptional = new AssetId(missingId),
                }
            };
            var holderZero = new NestedReferenceHolder
            {
                Inner = new MixedReferencePoco
                {
                    LegacyRequired = 0u,
                    LegacyOptional = 0u,
                    EvilHopRequired = AssetId.None,
                    EvilHopOptional = AssetId.None,
                }
            };

            object[][] selections =
            [
                [holderPresent, holderMissing],
                [holderMissing, holderZero],
                [holderZero, holderMissing],
                [DynamicTypeDescriptor.Create(holderPresent), DynamicTypeDescriptor.Create(holderMissing)],
                [new NestedReferenceHolder { Inner = null }, holderMissing],
            ];

            string[] propertyNames =
            [
                nameof(MixedReferencePoco.LegacyRequired),
                nameof(MixedReferencePoco.LegacyOptional),
                nameof(MixedReferencePoco.EvilHopRequired),
                nameof(MixedReferencePoco.EvilHopOptional),
            ];

            foreach (object[] selected in selections)
            {
                cache.InvalidateSelection();
                foreach (string propName in propertyNames)
                {
                    PropertyDescriptor prop = props[propName];
                    string[] path = [nameof(NestedReferenceHolder.Inner), propName];
                    IEnumerable<string> lazyPath = path.Select(segment => segment);

                    AssetReferencePropertyGrid.ReferenceState directState =
                        AssetReferencePropertyGrid.ResolveReferenceState(prop, null, lazyPath, selected);
                    AssetReferencePropertyGrid.ReferenceState cachedState =
                        cache.GetOrResolve(prop, path, selected);

                    Assert.Equal(directState, cachedState);
                }
            }

            // Empty and null paths produce Normal in both code paths.
            PropertyDescriptor requiredProp = props[nameof(MixedReferencePoco.EvilHopRequired)];
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(requiredProp, null, Array.Empty<string>(), [holderZero]));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                cache.GetOrResolve(requiredProp, Array.Empty<string>(), [holderZero]));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferenceStateCache.ResolveAcrossSelectedObjects(null, [holderZero], required: true, stateResolver: null));
        });
    }

    [Fact]
    public void RowBoundsCache_RangeFindingAndPaintLoop_QueryEachRowIndexAtMostOnce()
    {
        const int totalRows = 1000;
        const int rowHeight = 20;
        const int scrollOffset = 400 * rowHeight;
        var fetchCounts = new Dictionary<int, int>();

        var cache = new PropertyGridRowBoundsCache<string>(index =>
        {
            fetchCounts[index] = fetchCounts.TryGetValue(index, out int count) ? count + 1 : 1;
            return ($"Row_{index}", new Rectangle(0, index * rowHeight - scrollOffset, 300, rowHeight));
        });

        cache.Reset(totalRows);
        var paintClip = new Rectangle(0, 40, 300, 100); // Rows 402..406

        PropertyGridRowRange range = PropertyGridViewportRangeFinder.FindVisibleRowRange(cache, paintClip);
        Assert.Equal(402, range.StartIndex);
        Assert.Equal(407, range.EndIndex);

        // Simulate paint loop reading both row payload and bounds for the visible range.
        for (int index = range.StartIndex; index < range.EndIndex; index++)
        {
            (string label, Rectangle bounds) = cache.GetRow(index);
            Assert.Equal($"Row_{index}", label);
            Assert.Equal(new Rectangle(0, index * rowHeight - scrollOffset, 300, rowHeight), bounds);
        }

        // Every queried row index (whether from binary search or paint loop) was fetched exactly once.
        Assert.NotEmpty(fetchCounts);
        Assert.All(fetchCounts.Values, count => Assert.Equal(1, count));
        Assert.Equal(fetchCounts.Count, cache.CachedCount);

        // Reset invalidates the cache for the next paint pass.
        cache.Reset(totalRows);
        Assert.Equal(0, cache.CachedCount);
        _ = cache.GetRow(402);
        Assert.Equal(2, fetchCounts[402]);

        cache.Clear();
        Assert.Equal(0, cache.RowCount);
        Assert.Equal(0, cache.CachedCount);
    }

    [Fact]
    public void MissingReferenceBoundsTracker_PartialAndFullRepaints_PreserveOutsideBoundsAndDetectChanges()
    {
        var tracker = new MissingReferenceBoundsTracker();
        var fullClient = new Rectangle(0, 0, 300, 200);
        var row1 = new Rectangle(120, 20, 180, 20);
        var row3 = new Rectangle(120, 60, 180, 20);
        var row6 = new Rectangle(120, 120, 180, 20);

        // Initial full paint populates missing bounds.
        Assert.True(tracker.ReplaceIntersecting(fullClient, [row1, row3, row6]));
        Assert.Equal(3, tracker.Count);
        Assert.True(tracker.Contains(new Point(150, 30)));
        Assert.True(tracker.Contains(new Point(150, 70)));
        Assert.True(tracker.Contains(new Point(150, 130)));

        // Identical partial repaint of row3 reports no change and preserves row1 & row6.
        var row3Clip = new Rectangle(120, 60, 180, 20);
        Assert.False(tracker.ReplaceIntersecting(row3Clip, [row3]));
        Assert.Equal(3, tracker.Count);

        // Partial repaint in label column (does not intersect value cells) reports no change.
        var labelClip = new Rectangle(0, 60, 100, 20);
        Assert.False(tracker.ReplaceIntersecting(labelClip, []));
        Assert.Equal(3, tracker.Count);

        // Partial repaint where row3 is no longer missing removes only row3, keeping row1 & row6.
        Assert.True(tracker.ReplaceIntersecting(row3Clip, []));
        Assert.Equal(2, tracker.Count);
        Assert.True(tracker.Contains(new Point(150, 30)));
        Assert.False(tracker.Contains(new Point(150, 70)));
        Assert.True(tracker.Contains(new Point(150, 130)));

        // Partial repaint where row4 becomes missing adds row4 without disturbing row1 or row6.
        var row4 = new Rectangle(120, 80, 180, 20);
        var row4Clip = new Rectangle(130, 82, 40, 16);
        Assert.True(tracker.ReplaceIntersecting(row4Clip, [row4]));
        Assert.Equal(3, tracker.Count);
        Assert.True(tracker.Contains(new Point(150, 90)));
        Assert.True(tracker.Contains(new Point(150, 30)));
        Assert.True(tracker.Contains(new Point(150, 130)));

        // Empty clip is a no-op.
        Assert.False(tracker.ReplaceIntersecting(Rectangle.Empty, []));
        Assert.Equal(3, tracker.Count);

        // Clear transitions non-empty -> empty (true), then empty -> empty (false).
        Assert.True(tracker.Clear());
        Assert.Equal(0, tracker.Count);
        Assert.False(tracker.Clear());
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void MissingReferenceBoundsTracker_ShouldUpdateToolTip_GatesOnCursorPresenceAndBoundsChange(
        bool hasCursor,
        bool boundsChanged,
        bool expected)
    {
        Point? mouseLocation = hasCursor ? new Point(150, 30) : null;
        Assert.Equal(expected, MissingReferenceBoundsTracker.ShouldUpdateToolTip(mouseLocation, boundsChanged));
    }
}
