using IndustrialPark;
using IndustrialPark.Assets;
using System.Collections.Generic;
using System.ComponentModel;
using Xunit;

namespace IndustrialParkTest;

public class AssetReferenceStateCacheTests
{
    private sealed class SampleTarget
    {
        [ValidReferenceRequired]
        public AssetID RequiredRef { get; set; }

        public AssetID OptionalRef { get; set; }

        [IgnoreReferenceDisplay]
        public AssetID IgnoredRef { get; set; }

        public int NonReference { get; set; }
    }

    private sealed class NestedHolder
    {
        public SampleTarget Child { get; set; }
    }

    [Fact]
    public void GetOrResolve_ReusesCachedEntryUntilInvalidated()
    {
        int resolverCalls = 0;
        var missingIds = new HashSet<uint> { 0xDEAD0001u };
        var cache = new AssetReferenceStateCache((id, required) =>
        {
            resolverCalls++;
            if (required && id == 0)
                return AssetReferencePropertyGrid.ReferenceState.RequiredZero;
            return missingIds.Contains(id)
                ? AssetReferencePropertyGrid.ReferenceState.NotLoaded
                : AssetReferencePropertyGrid.ReferenceState.Normal;
        });

        var objects = new object[]
        {
            new SampleTarget { OptionalRef = 0x10000001u },
            new SampleTarget { OptionalRef = 0xDEAD0001u },
        };
        PropertyDescriptor descriptor = TypeDescriptor.GetProperties(typeof(SampleTarget))[nameof(SampleTarget.OptionalRef)];
        string[] path = [nameof(SampleTarget.OptionalRef)];

        AssetReferencePropertyGrid.ReferenceState first = cache.GetOrResolve(descriptor, path, objects, out bool firstHit);
        Assert.False(firstHit);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.NotLoaded, first);
        Assert.Equal(2, resolverCalls);
        Assert.Equal(1, cache.CachedEntryCount);

        AssetReferencePropertyGrid.ReferenceState second = cache.GetOrResolve(descriptor, path, objects, out bool secondHit);
        Assert.True(secondHit);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.NotLoaded, second);
        Assert.Equal(2, resolverCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetOrResolve_RequiredZeroTakesPrecedenceOverNotLoaded(bool reverseOrder)
    {
        var missingIds = new HashSet<uint> { 0xDEAD0002u };
        var cache = new AssetReferenceStateCache((id, required) =>
        {
            if (required && id == 0)
                return AssetReferencePropertyGrid.ReferenceState.RequiredZero;
            return missingIds.Contains(id)
                ? AssetReferencePropertyGrid.ReferenceState.NotLoaded
                : AssetReferencePropertyGrid.ReferenceState.Normal;
        });

        var missingTarget = new SampleTarget { RequiredRef = 0xDEAD0002u };
        var zeroTarget = new SampleTarget { RequiredRef = 0u };
        object[] objects = reverseOrder
            ? [zeroTarget, missingTarget]
            : [missingTarget, zeroTarget];

        PropertyDescriptor descriptor = TypeDescriptor.GetProperties(typeof(SampleTarget))[nameof(SampleTarget.RequiredRef)];
        string[] path = [nameof(SampleTarget.RequiredRef)];

        AssetReferencePropertyGrid.ReferenceState state = cache.GetOrResolve(descriptor, path, objects, out bool cacheHit);
        Assert.False(cacheHit);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.RequiredZero, state);
    }

    [Fact]
    public void InvalidationMethods_ClearCacheAndReflectUpdatedValuesOrReferences()
    {
        var missingIds = new HashSet<uint> { 0xDEAD0003u };
        var cache = new AssetReferenceStateCache((id, required) =>
        {
            if (required && id == 0)
                return AssetReferencePropertyGrid.ReferenceState.RequiredZero;
            return missingIds.Contains(id)
                ? AssetReferencePropertyGrid.ReferenceState.NotLoaded
                : AssetReferencePropertyGrid.ReferenceState.Normal;
        });

        var first = new NestedHolder { Child = new SampleTarget { OptionalRef = 0x10000001u } };
        var second = new NestedHolder { Child = new SampleTarget { OptionalRef = 0xDEAD0003u } };
        object[] objects = [first, second];
        PropertyDescriptor descriptor = TypeDescriptor.GetProperties(typeof(SampleTarget))[nameof(SampleTarget.OptionalRef)];
        string[] path = [nameof(NestedHolder.Child), nameof(SampleTarget.OptionalRef)];

        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.NotLoaded, cache.GetOrResolve(descriptor, path, objects, out bool hit1));
        Assert.False(hit1);

        // References become available -> InvalidateReferences forces recomputation.
        missingIds.Clear();
        cache.InvalidateReferences();
        Assert.Equal(1, cache.ReferenceGeneration);
        Assert.Equal(0, cache.CachedEntryCount);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.Normal, cache.GetOrResolve(descriptor, path, objects, out bool hit2));
        Assert.False(hit2);

        // Property value changes -> InvalidatePropertyValues forces recomputation.
        missingIds.Add(0xDEAD0004u);
        second.Child.OptionalRef = 0xDEAD0004u;
        cache.InvalidatePropertyValues();
        Assert.Equal(1, cache.ValueGeneration);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.NotLoaded, cache.GetOrResolve(descriptor, path, objects, out bool hit3));
        Assert.False(hit3);

        // Selection changes -> InvalidateSelection forces recomputation.
        object[] newSelection = [first];
        cache.InvalidateSelection();
        Assert.Equal(1, cache.SelectionGeneration);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.Normal, cache.GetOrResolve(descriptor, path, newSelection, out bool hit4));
        Assert.False(hit4);
    }

    [Fact]
    public void GetOrResolve_IgnoredAndNonReferenceProperties_ReturnNormalWithoutCaching()
    {
        int resolverCalls = 0;
        var cache = new AssetReferenceStateCache((_, _) =>
        {
            resolverCalls++;
            return AssetReferencePropertyGrid.ReferenceState.NotLoaded;
        });

        var objects = new object[] { new SampleTarget { IgnoredRef = 0xDEAD0005u, NonReference = 42 } };

        PropertyDescriptor ignoredProp = TypeDescriptor.GetProperties(typeof(SampleTarget))[nameof(SampleTarget.IgnoredRef)];
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            cache.GetOrResolve(ignoredProp, [nameof(SampleTarget.IgnoredRef)], objects, out bool ignoredHit));
        Assert.False(ignoredHit);

        PropertyDescriptor nonRefProp = TypeDescriptor.GetProperties(typeof(SampleTarget))[nameof(SampleTarget.NonReference)];
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            cache.GetOrResolve(nonRefProp, [nameof(SampleTarget.NonReference)], objects, out bool nonRefHit));
        Assert.False(nonRefHit);

        Assert.Equal(0, resolverCalls);
        Assert.Equal(0, cache.CachedEntryCount);
    }

    [Fact]
    public void GetOrResolveSingleValue_CachesSingleObjectStateUntilInvalidated()
    {
        int resolverCalls = 0;
        var missingIds = new HashSet<uint> { 0xDEAD0010u };
        var cache = new AssetReferenceStateCache((id, required) =>
        {
            resolverCalls++;
            if (required && id == 0)
                return AssetReferencePropertyGrid.ReferenceState.RequiredZero;
            return missingIds.Contains(id)
                ? AssetReferencePropertyGrid.ReferenceState.NotLoaded
                : AssetReferencePropertyGrid.ReferenceState.Normal;
        });

        PropertyDescriptor optionalProp = TypeDescriptor.GetProperties(typeof(SampleTarget))[nameof(SampleTarget.OptionalRef)];
        string[] path = [nameof(SampleTarget.OptionalRef)];
        object value = new AssetID(0xDEAD0010u);

        AssetReferencePropertyGrid.ReferenceState first = cache.GetOrResolveSingleValue(optionalProp, path, value, out bool firstHit);
        Assert.False(firstHit);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.NotLoaded, first);
        Assert.Equal(1, resolverCalls);
        Assert.Equal(1, cache.CachedEntryCount);

        AssetReferencePropertyGrid.ReferenceState second = cache.GetOrResolveSingleValue(optionalProp, path, value, out bool secondHit);
        Assert.True(secondHit);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.NotLoaded, second);
        Assert.Equal(1, resolverCalls);

        // InvalidateReferences clears single-object cached entries and reflects new state.
        missingIds.Clear();
        cache.InvalidateReferences();
        AssetReferencePropertyGrid.ReferenceState third = cache.GetOrResolveSingleValue(optionalProp, path, value, out bool thirdHit);
        Assert.False(thirdHit);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.Normal, third);
        Assert.Equal(2, resolverCalls);
    }
}
