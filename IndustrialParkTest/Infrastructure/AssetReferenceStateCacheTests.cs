using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Assets;
using System.Collections.Generic;
using System.ComponentModel;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.Infrastructure;

[Collection("Asset reference display")]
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
        Assert.Equal(0, cache.CachedEntryCount);
        AssetReferencePropertyGrid.ReferenceState third = cache.GetOrResolveSingleValue(optionalProp, path, value, out bool thirdHit);
        Assert.False(thirdHit);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.Normal, third);
        Assert.Equal(2, resolverCalls);
    }

    [Fact]
    public void CombinedSingleAndMultiValueCache_TracksEntryCountAndIsolatesMutablePathLists()
    {
        int resolverCalls = 0;
        var missingIds = new HashSet<uint> { 0xDEAD0020u };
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
        PropertyDescriptor requiredProp = TypeDescriptor.GetProperties(typeof(SampleTarget))[nameof(SampleTarget.RequiredRef)];

        // Single-value entry
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.NotLoaded,
            cache.GetOrResolveSingleValue(optionalProp, [nameof(SampleTarget.OptionalRef)], new AssetID(0xDEAD0020u), out bool singleHit1));
        Assert.False(singleHit1);
        Assert.Equal(1, cache.CachedEntryCount);

        // Multi-value entry using a mutable List<string> that is subsequently mutated (simulating reused pathBuffer)
        var reusablePath = new List<string> { nameof(NestedHolder.Child), nameof(SampleTarget.OptionalRef) };
        object[] objects =
        [
            new NestedHolder { Child = new SampleTarget { OptionalRef = 0x10000001u, RequiredRef = 0x10000001u } },
            new NestedHolder { Child = new SampleTarget { OptionalRef = 0xDEAD0020u, RequiredRef = 0u } },
        ];

        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.NotLoaded,
            cache.GetOrResolve(optionalProp, reusablePath, objects, out bool multiHit1));
        Assert.False(multiHit1);
        Assert.Equal(2, cache.CachedEntryCount);

        // Mutating reusablePath to query a different property must not corrupt the previously stored key
        reusablePath[1] = nameof(SampleTarget.RequiredRef);
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            cache.GetOrResolve(requiredProp, reusablePath, objects, out bool multiHit2));
        Assert.False(multiHit2);
        Assert.Equal(3, cache.CachedEntryCount);

        // Restoring path hits the previously cached entry with zero additional resolver calls
        int callsBeforeHit = resolverCalls;
        reusablePath[1] = nameof(SampleTarget.OptionalRef);
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.NotLoaded,
            cache.GetOrResolve(optionalProp, reusablePath, objects, out bool multiHit3));
        Assert.True(multiHit3);
        Assert.Equal(callsBeforeHit, resolverCalls);

        // Invalidating selection clears both single-value and multi-value dictionaries
        cache.InvalidateSelection();
        Assert.Equal(0, cache.CachedEntryCount);
    }

    [Fact]
    public void ResolveAcrossSelectedObjects_CachesSegmentDescriptorsForNestedEvilHopPhysicalObjects()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetReferenceStateCache.ClearSegmentDescriptorCache();

        const uint presentId = 0x50000001u;
        const uint missingId = 0x50000002u;

        var first = new SimpleObjectAsset();
        first.Physical.ModelId = new AssetId(presentId);
        var second = new SimpleObjectAsset();
        second.Physical.ModelId = new AssetId(missingId);

        // Segment resolution returns cached PropertyDescriptor instances across repeated lookups
        PropertyDescriptor physicalDesc1 = AssetReferenceStateCache.ResolveSegmentProperty(first, nameof(SimpleObjectAsset.Physical));
        PropertyDescriptor physicalDesc2 = AssetReferenceStateCache.ResolveSegmentProperty(second, nameof(SimpleObjectAsset.Physical));
        Assert.NotNull(physicalDesc1);
        Assert.Same(physicalDesc1, physicalDesc2);

        PropertyDescriptor modelDesc1 = AssetReferenceStateCache.ResolveSegmentProperty(
            first.Physical,
            nameof(EvilHop.Assets.Physical.IEntityAsset.ModelId),
            physicalDesc1);
        PropertyDescriptor modelDesc2 = AssetReferenceStateCache.ResolveSegmentProperty(
            second.Physical,
            nameof(EvilHop.Assets.Physical.IEntityAsset.ModelId),
            physicalDesc2);
        Assert.NotNull(modelDesc1);
        Assert.Same(modelDesc1, modelDesc2);

        // Multi-select state cache resolves nested EvilHop Physical.ModelId path and caches the result
        int resolverCalls = 0;
        var cache = new AssetReferenceStateCache((id, required) =>
        {
            resolverCalls++;
            if (required && id == 0)
                return AssetReferencePropertyGrid.ReferenceState.RequiredZero;
            return id == missingId
                ? AssetReferencePropertyGrid.ReferenceState.NotLoaded
                : AssetReferencePropertyGrid.ReferenceState.Normal;
        });

        string[] path = [nameof(SimpleObjectAsset.Physical), nameof(EvilHop.Assets.Physical.IEntityAsset.ModelId)];
        object[] selected = [first, second];

        AssetReferencePropertyGrid.ReferenceState state1 = cache.GetOrResolve(modelDesc1, path, selected, out bool hit1);
        Assert.False(hit1);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.NotLoaded, state1);
        Assert.Equal(2, resolverCalls);

        AssetReferencePropertyGrid.ReferenceState state2 = cache.GetOrResolve(modelDesc1, path, selected, out bool hit2);
        Assert.True(hit2);
        Assert.Equal(AssetReferencePropertyGrid.ReferenceState.NotLoaded, state2);
        Assert.Equal(2, resolverCalls);
    }
}
