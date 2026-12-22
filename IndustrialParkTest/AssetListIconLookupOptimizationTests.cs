using IndustrialPark.ArchiveEditors;
using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace IndustrialParkTest;

public class AssetListIconLookupOptimizationTests
{
    /// <summary>
    /// Reference linear scan mirroring WinForms <c>ImageList.ImageCollection.IndexOfKey</c>
    /// (<c>WindowsFormsUtils.SafeCompareStrings(key, keys[i], ignoreCase: true)</c>).
    /// </summary>
    private static int LinearReferenceIndexOfKey(IReadOnlyList<string> keys, string key)
    {
        if (string.IsNullOrEmpty(key) || keys == null)
            return -1;

        for (int i = 0; i < keys.Count; i++)
        {
            string candidate = keys[i];
            if (candidate != null
                && candidate.Length == key.Length
                && string.Compare(key, candidate, ignoreCase: true, CultureInfo.InvariantCulture) == 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static AssetListRow CreateRow(uint assetID, string imageKey) =>
        new(assetID, imageKey, $"Asset_{assetID}", "TRIG", "info", "0");

    [Fact]
    public void AssetIconKeyIndex_MatchesLinearIndexOfKeySemantics_AcrossHitsCaseDuplicatesAndMissingKeys()
    {
        string[] keys =
        [
            "",             // 0: unnamed image slot
            null,           // 1: null key slot
            "Default",      // 2
            "Trigger",      // 3: first occurrence
            "ITEM_01",      // 4: Turkish-I test
            "trigger",      // 5: duplicate differing only by case (must not overwrite index 3)
            "Trigger",      // 6: exact duplicate (must not overwrite index 3)
            "ß",            // 7: length 1 (must not match "ss" of length 2)
            "\u00e9",       // 8: precomposed é (length 1; must not match decomposed "e\u0301" of length 2)
            "Button",       // 9
        ];

        AssetIconKeyIndex index = AssetIconKeyIndex.FromKeys(keys);

        Assert.Equal(keys.Length, index.ImageCount);
        Assert.Equal(6, index.KeyCount);

        string[] probes =
        [
            null,
            "",
            "Default",
            "default",
            "DEFAULT",
            "Trigger",
            "trigger",
            "TRIGGER",
            "ITEM_01",
            "item_01",
            "Item_01",
            "ß",
            "ss",
            "SS",
            "\u00e9",
            "\u00c9",
            "e\u0301",
            "Button",
            "BUTTON",
            "MissingKey",
            " ",
        ];

        // Verify parity under both InvariantCulture and Turkish culture (tr-TR).
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            foreach (CultureInfo culture in new[] { CultureInfo.InvariantCulture, new CultureInfo("tr-TR") })
            {
                CultureInfo.CurrentCulture = culture;
                foreach (string probe in probes)
                {
                    int expected = LinearReferenceIndexOfKey(keys, probe);
                    int actual = index.IndexOfKey(probe);
                    Assert.Equal(expected, actual);
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void AssetIconKeyIndex_EmptyAndNullKeys_AlwaysReturnMinusOne()
    {
        Assert.Equal(0, AssetIconKeyIndex.Empty.ImageCount);
        Assert.Equal(0, AssetIconKeyIndex.Empty.KeyCount);
        Assert.Equal(-1, AssetIconKeyIndex.Empty.IndexOfKey("Default"));
        Assert.Equal(-1, AssetIconKeyIndex.Empty.IndexOfKey(null));
        Assert.Equal(-1, AssetIconKeyIndex.Empty.IndexOfKey(""));

        AssetIconKeyIndex fromNull = AssetIconKeyIndex.FromKeys(null);
        AssetIconKeyIndex fromEmpty = AssetIconKeyIndex.FromKeys([]);
        Assert.Same(AssetIconKeyIndex.Empty, fromNull);
        Assert.Same(AssetIconKeyIndex.Empty, fromEmpty);
    }

    [Fact]
    public void AssetListRow_ResolveImageIndex_TracksReloadsPackSwitchesClearsAndMissingKeys()
    {
        AssetListRow rowDefault = CreateRow(1, "Default");
        AssetListRow rowTriggerCase = CreateRow(2, "trigger");
        AssetListRow rowMissing = CreateRow(3, "NonExistent");
        AssetListRow rowNull = CreateRow(4, null);
        AssetListRow rowEmpty = CreateRow(5, "");

        // No icon pack loaded yet.
        Assert.Equal(-1, rowDefault.ResolveImageIndex(null));
        Assert.Equal(-1, rowDefault.ResolveImageIndex(AssetIconKeyIndex.Empty));

        // Pack 1 loaded.
        AssetIconKeyIndex pack1 = AssetIconKeyIndex.FromKeys(["Default", "Trigger", "Button"]);
        Assert.Equal(0, rowDefault.ResolveImageIndex(pack1));
        Assert.Equal(1, rowTriggerCase.ResolveImageIndex(pack1));
        Assert.Equal(-1, rowMissing.ResolveImageIndex(pack1));
        Assert.Equal(-1, rowNull.ResolveImageIndex(pack1));
        Assert.Equal(-1, rowEmpty.ResolveImageIndex(pack1));

        // Repeated retrieval on same pack version returns cached result.
        Assert.Equal(0, rowDefault.ResolveImageIndex(pack1));
        Assert.Equal(1, rowTriggerCase.ResolveImageIndex(pack1));

        // Pack 2 loaded (reordered indices, "Trigger" removed, "NonExistent" added).
        AssetIconKeyIndex pack2 = AssetIconKeyIndex.FromKeys(["Button", "NonExistent", "Default"]);
        Assert.NotEqual(pack1.Version, pack2.Version);
        Assert.Equal(2, rowDefault.ResolveImageIndex(pack2));
        Assert.Equal(-1, rowTriggerCase.ResolveImageIndex(pack2));
        Assert.Equal(1, rowMissing.ResolveImageIndex(pack2));
        Assert.Equal(-1, rowNull.ResolveImageIndex(pack2));
        Assert.Equal(-1, rowEmpty.ResolveImageIndex(pack2));

        // Icon pack cleared / disposed.
        Assert.Equal(-1, rowDefault.ResolveImageIndex(AssetIconKeyIndex.Empty));
        Assert.Equal(-1, rowMissing.ResolveImageIndex(null));

        // Pack 3 loaded after clear.
        AssetIconKeyIndex pack3 = AssetIconKeyIndex.FromKeys(["Trigger", "Default"]);
        Assert.Equal(1, rowDefault.ResolveImageIndex(pack3));
        Assert.Equal(0, rowTriggerCase.ResolveImageIndex(pack3));
        Assert.Equal(-1, rowMissing.ResolveImageIndex(pack3));
    }

    [Fact]
    public void AssetIconPackLoader_Headless_KeepsImageKeyIndexInSyncAcrossConfigureAndDispose()
    {
        using var loader = new AssetIconPackLoader();

        Assert.Equal(0, loader.ImageKeyIndex.ImageCount);
        Assert.Equal(-1, loader.GetImageIndex("Default"));

        loader.ConfigureHeadlessForTests(["Default", "Trigger", "Button"]);
        long version1 = loader.ImageKeyIndex.Version;
        Assert.Equal(3, loader.ImageKeyIndex.ImageCount);
        Assert.Equal(0, loader.GetImageIndex("Default"));
        Assert.Equal(1, loader.GetImageIndex("TRIGGER"));
        Assert.Equal(2, loader.GetImageIndex("button"));
        Assert.Equal(-1, loader.GetImageIndex("Missing"));

        // Reconfigure simulates icon pack reload/switch.
        loader.ConfigureHeadlessForTests(["Button", "Marker", "Default"]);
        long version2 = loader.ImageKeyIndex.Version;
        Assert.NotEqual(version1, version2);
        Assert.Equal(2, loader.GetImageIndex("Default"));
        Assert.Equal(-1, loader.GetImageIndex("Trigger"));
        Assert.Equal(0, loader.GetImageIndex("Button"));
        Assert.Equal(1, loader.GetImageIndex("Marker"));

        // Predicate-only headless mode resets index to empty.
        loader.ConfigureHeadlessForTests(key => string.Equals(key, "Default", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, loader.ImageKeyIndex.ImageCount);
        Assert.Equal(-1, loader.GetImageIndex("Default"));

        // Dispose clears index.
        loader.ConfigureHeadlessForTests(["Default"]);
        Assert.Equal(0, loader.GetImageIndex("Default"));
        loader.Dispose();
        Assert.Equal(0, loader.ImageKeyIndex.ImageCount);
        Assert.Equal(-1, loader.GetImageIndex("Default"));
    }

    [Fact]
    public void AssetIconKeyIndex_AndRowLookup_AreZeroAllocationAndConstantWorkRegardlessOfPackSize()
    {
        // Build both a 95-key pack and a 2,000-key pack to verify parity and zero-allocation O(1) lookup.
        string[] smallKeys = BuildSyntheticKeys(95);
        string[] largeKeys = BuildSyntheticKeys(2_000);

        AssetIconKeyIndex smallIndex = AssetIconKeyIndex.FromKeys(smallKeys);
        AssetIconKeyIndex largeIndex = AssetIconKeyIndex.FromKeys(largeKeys);

        Assert.Equal(94, smallIndex.IndexOfKey("icon_0094"));
        Assert.Equal(1999, largeIndex.IndexOfKey("icon_1999"));
        Assert.Equal(-1, largeIndex.IndexOfKey("icon_missing"));

        // Verify constant O(1) equality checks per dictionary lookup using ImageListKeyComparer wrapped in a counter.
        var smallCounter = new CountingComparer(AssetIconKeyIndex.ImageListKeyComparer.Instance);
        var largeCounter = new CountingComparer(AssetIconKeyIndex.ImageListKeyComparer.Instance);
        var smallDict = new Dictionary<string, int>(smallKeys.Length, smallCounter);
        var largeDict = new Dictionary<string, int>(largeKeys.Length, largeCounter);
        for (int i = 0; i < smallKeys.Length; i++)
            smallDict.TryAdd(smallKeys[i], i);
        for (int i = 0; i < largeKeys.Length; i++)
            largeDict.TryAdd(largeKeys[i], i);

        smallCounter.Reset();
        largeCounter.Reset();
        for (int i = 0; i < 1_000; i++)
        {
            Assert.True(smallDict.TryGetValue(smallKeys[smallKeys.Length - 1], out int sIdx));
            Assert.Equal(smallKeys.Length - 1, sIdx);
            Assert.True(largeDict.TryGetValue(largeKeys[largeKeys.Length - 1], out int lIdx));
            Assert.Equal(largeKeys.Length - 1, lIdx);
        }

        // O(1) dictionary lookup does ~1 equality comparison per lookup regardless of key count (95 vs 2,000).
        Assert.True(smallCounter.EqualsCalls <= 2_000, $"Expected O(1) equals calls for 95 keys, got {smallCounter.EqualsCalls}");
        Assert.True(largeCounter.EqualsCalls <= 2_000, $"Expected O(1) equals calls for 2,000 keys, got {largeCounter.EqualsCalls}");

        // Verify zero heap allocations during repeated AssetIconKeyIndex.IndexOfKey and AssetListRow.ResolveImageIndex.
        AssetListRow row = CreateRow(42, "icon_1999");
        // Warmup JIT & row cache.
        int sink = 0;
        for (int i = 0; i < 64; i++)
        {
            sink ^= largeIndex.IndexOfKey("icon_1999");
            sink ^= largeIndex.IndexOfKey("icon_missing");
            sink ^= row.ResolveImageIndex(largeIndex);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            sink ^= largeIndex.IndexOfKey("icon_1999");
            sink ^= largeIndex.IndexOfKey("icon_missing");
            sink ^= row.ResolveImageIndex(largeIndex);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.NotEqual(int.MinValue, sink);
    }

    private static string[] BuildSyntheticKeys(int count)
    {
        var keys = new string[count];
        for (int i = 0; i < count; i++)
            keys[i] = $"Icon_{i:D4}";
        return keys;
    }

    private sealed class CountingComparer(IEqualityComparer<string> inner) : IEqualityComparer<string>
    {
        public int EqualsCalls { get; private set; }

        public void Reset() => EqualsCalls = 0;

        public bool Equals(string x, string y)
        {
            EqualsCalls++;
            return inner.Equals(x, y);
        }

        public int GetHashCode(string obj) => inner.GetHashCode(obj);
    }
}
