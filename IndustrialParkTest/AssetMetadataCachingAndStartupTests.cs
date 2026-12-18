using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class AssetMetadataCachingAndStartupTests
{
    [Fact]
    public async Task BootstrapCoordinator_BlocksConcurrentCallersUntilInitializationCompletes()
    {
        var coordinator = new AssetMetadataBootstrapCoordinator();
        using var initEntered = new ManualResetEventSlim(false);
        using var allowInitComplete = new ManualResetEventSlim(false);

        int initCount = 0;
        int publishedState = 0;

        const int callerCount = 8;
        var tasks = new Task[callerCount];
        for (int i = 0; i < callerCount; i++)
        {
            tasks[i] = Task.Run(() =>
            {
                coordinator.EnsureInitialized(() =>
                {
                    Interlocked.Increment(ref initCount);
                    initEntered.Set();
                    allowInitComplete.Wait(TimeSpan.FromSeconds(10));
                    Volatile.Write(ref publishedState, 1);
                });

                Assert.True(coordinator.IsInitialized);
                Assert.Equal(1, Volatile.Read(ref publishedState));
            }, TestContext.Current.CancellationToken);
        }

        Assert.True(initEntered.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        // Give other callers a brief moment to reach the lock and confirm none return early
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(coordinator.IsInitialized);
        Assert.All(tasks, t => Assert.False(t.IsCompleted));

        allowInitComplete.Set();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.True(coordinator.IsInitialized);
        Assert.Equal(1, Volatile.Read(ref initCount));
    }

    [Fact]
    public void BootstrapCoordinator_ExceptionDuringInit_ReleasesLockWithoutPoisoningStartup()
    {
        var coordinator = new AssetMetadataBootstrapCoordinator();
        int attempts = 0;

        Assert.Throws<InvalidOperationException>((Action)(() =>
            coordinator.EnsureInitialized(() =>
            {
                attempts++;
                throw new InvalidOperationException("Simulated startup failure");
            })));

        Assert.False(coordinator.IsInitialized);
        Assert.Equal(1, attempts);

        coordinator.EnsureInitialized(() => attempts++);
        Assert.True(coordinator.IsInitialized);
        Assert.Equal(2, attempts);

        // Subsequent calls are no-ops once initialized
        coordinator.EnsureInitialized(() => attempts++);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void RegistrationBatch_DefersVersionBumpAndDeduplicatesTypeRefreshes()
    {
        var refreshedTypes = new List<Type>();
        var registry = new AssetMetadataRegistry(refreshedTypes.Add);

        using (registry.BeginRegistrationBatch())
        {
            AssetMetadataRegistration.RegisterDefaultMetadata(registry);
            // Simulate explicit and EvilHop provider notifications for overlapping types
            registry.NotifyMetadataChanged(typeof(AssetID));
            registry.NotifyMetadataChanged(typeof(EvilHop.Assets.EntityAsset));
            registry.NotifyMetadataChanged(typeof(EvilHop.Assets.Physical.IParticleSystemAsset));

            Assert.Equal(0, registry.Version);
            Assert.Empty(refreshedTypes);
        }

        Assert.Equal(1, registry.Version);
        Assert.NotEmpty(refreshedTypes);
        Assert.Equal(refreshedTypes.Count, refreshedTypes.Distinct().Count());

        // Empty batch does not bump version or refresh
        refreshedTypes.Clear();
        using (registry.BeginRegistrationBatch())
        {
        }

        Assert.Equal(1, registry.Version);
        Assert.Empty(refreshedTypes);

        // Nested batches defer until outermost batch disposes, and double-dispose is safe
        IDisposable outer = registry.BeginRegistrationBatch();
        IDisposable inner = registry.BeginRegistrationBatch();
        registry.RegisterType(typeof(BatchSampleType), typeof(SampleConverterA));
        registry.RegisterProperty(typeof(BatchSampleType), nameof(BatchSampleType.Value), new PropertyMetadataOverride { Category = "Cat" });

        inner.Dispose();
        inner.Dispose();
        Assert.Equal(1, registry.Version);
        Assert.Empty(refreshedTypes);

        outer.Dispose();
        outer.Dispose();
        Assert.Equal(2, registry.Version);
        Assert.Single(refreshedTypes);
        Assert.Equal(typeof(BatchSampleType), refreshedTypes[0]);
    }

    [Fact]
    public void SharedProviderCache_ReusedAcrossMultipleProvidersBoundToSameRegistryAndInvalidatedTogether()
    {
        var registry = new AssetMetadataRegistry(_ => { });
        registry.RegisterType(typeof(SharedCacheTypeA), typeof(SampleConverterA), typeof(SampleEditorA), typeof(UITypeEditor));
        registry.RegisterType(typeof(SharedCacheTypeB), typeof(SampleConverterA), typeof(SampleEditorA), typeof(UITypeEditor));

        var providerA = new AssetTypeDescriptionProvider(TypeDescriptor.GetProvider(typeof(SharedCacheTypeA)), registry);
        var providerB = new AssetTypeDescriptionProvider(TypeDescriptor.GetProvider(typeof(SharedCacheTypeB)), registry);

        AssetMetadataRegistry.ProviderCache cacheBefore = providerA.GetCache();
        Assert.Same(cacheBefore, providerB.GetCache());

        TypeConverter converterA = providerA.GetTypeDescriptor(typeof(SharedCacheTypeA)).GetConverter();
        TypeConverter converterB = providerB.GetTypeDescriptor(typeof(SharedCacheTypeB)).GetConverter();
        Assert.IsType<SampleConverterA>(converterA);
        Assert.Same(converterA, converterB);

        object editorA = providerA.GetTypeDescriptor(typeof(SharedCacheTypeA)).GetEditor(typeof(UITypeEditor));
        object editorB = providerB.GetTypeDescriptor(typeof(SharedCacheTypeB)).GetEditor(typeof(UITypeEditor));
        Assert.IsType<SampleEditorA>(editorA);
        Assert.Same(editorA, editorB);

        // Registry mutation invalidates the single shared cache observed by both providers
        registry.RegisterType(typeof(SharedCacheTypeA), typeof(SampleConverterB), typeof(SampleEditorB), typeof(UITypeEditor));

        AssetMetadataRegistry.ProviderCache cacheAfter = providerA.GetCache();
        Assert.NotSame(cacheBefore, cacheAfter);
        Assert.Same(cacheAfter, providerB.GetCache());
        Assert.IsType<SampleConverterB>(providerA.GetTypeDescriptor(typeof(SharedCacheTypeA)).GetConverter());
    }

    [Fact]
    public async Task RegisterType_ConcurrentUpdatesWithTryGetTypeOverride_NeverExposePartialSnapshot()
    {
        var registry = new AssetMetadataRegistry(_ => { });
        registry.RegisterProperty(
            typeof(AtomicOverrideTarget),
            nameof(AtomicOverrideTarget.Number),
            new PropertyMetadataOverride { Category = "Preserved" });
        registry.RegisterType(
            typeof(AtomicOverrideTarget),
            typeof(SampleConverterA),
            typeof(SampleEditorA),
            typeof(CustomEditorBaseA));

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var stopFlag = 0;

        Task writer = Task.Run(() =>
        {
            for (int i = 0; i < 5000; i++)
            {
                if ((i & 1) == 0)
                {
                    registry.RegisterType(
                        typeof(AtomicOverrideTarget),
                        typeof(SampleConverterB),
                        typeof(SampleEditorB),
                        typeof(CustomEditorBaseB));
                }
                else
                {
                    registry.RegisterType(
                        typeof(AtomicOverrideTarget),
                        typeof(SampleConverterA),
                        typeof(SampleEditorA),
                        typeof(CustomEditorBaseA));
                }
            }

            Volatile.Write(ref stopFlag, 1);
        }, cts.Token);

        var readers = new Task[4];
        for (int r = 0; r < readers.Length; r++)
        {
            readers[r] = Task.Run(() =>
            {
                while (Volatile.Read(ref stopFlag) == 0)
                {
                    Assert.True(registry.TryGetTypeOverride(typeof(AtomicOverrideTarget), out TypeMetadataOverride snapshot));
                    Assert.NotNull(snapshot);

                    bool isA = snapshot.TypeConverterType == typeof(SampleConverterA)
                        && snapshot.EditorType == typeof(SampleEditorA)
                        && snapshot.EditorBaseType == typeof(CustomEditorBaseA);
                    bool isB = snapshot.TypeConverterType == typeof(SampleConverterB)
                        && snapshot.EditorType == typeof(SampleEditorB)
                        && snapshot.EditorBaseType == typeof(CustomEditorBaseB);

                    Assert.True(isA || isB, $"Observed torn TypeMetadataOverride: Converter={snapshot.TypeConverterType?.Name}, Editor={snapshot.EditorType?.Name}, Base={snapshot.EditorBaseType?.Name}");
                }
            }, cts.Token);
        }

        await Task.WhenAll(readers.Append(writer)).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);

        // Property overrides registered on the same type remain preserved across atomic replacements
        Assert.True(registry.TryGetPropertyOverride(typeof(AtomicOverrideTarget), nameof(AtomicOverrideTarget.Number), out PropertyMetadataOverride propOverride));
        Assert.Equal("Preserved", propOverride.Category);
    }

    [Fact]
    public void IsolatedRegistryMutation_DoesNotInvalidateDefaultCaches()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var simp = new SimpleObjectAsset();
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(typeof(SimpleObjectAsset))[nameof(SimpleObjectAsset.Physical)];
        Assert.NotNull(physicalProp);

        var converter = new EvilHopPhysicalTypeConverter();
        var context = new SimpleTypeDescriptorContext(simp, physicalProp);

        // Warm all four Default-bound descriptor caches
        PropertyDescriptorCollection dtdBefore = new DynamicTypeDescriptor(typeof(SimpleObjectAsset)).OriginalProperties;
        PropertyDescriptorCollection physBefore = converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]);
        PropertyDescriptor segBefore = AssetReferenceStateCache.ResolveSegmentProperty(simp, nameof(SimpleObjectAsset.Position));
        AssetMetadataRegistry.ProviderCache providerCacheBefore = AssetMetadataRegistry.Default.GetProviderCache();
        long defaultVersionBefore = AssetMetadataRegistry.Default.Version;

        Assert.NotNull(segBefore);

        // Mutate a completely isolated AssetMetadataRegistry
        var isolatedRegistry = new AssetMetadataRegistry(_ => { });
        isolatedRegistry.RegisterType(typeof(IsolatedMutationTarget), typeof(SampleConverterA), typeof(SampleEditorA), typeof(UITypeEditor));
        isolatedRegistry.RegisterProperty(typeof(IsolatedMutationTarget), nameof(IsolatedMutationTarget.Value), new PropertyMetadataOverride { Category = "Isolated" });
        AssetMetadataRegistration.RegisterProviderForType(typeof(IsolatedProviderTarget), isolatedRegistry);

        // None of AssetMetadataRegistry.Default's caches or version should be affected
        Assert.Equal(defaultVersionBefore, AssetMetadataRegistry.Default.Version);
        Assert.Same(providerCacheBefore, AssetMetadataRegistry.Default.GetProviderCache());
        Assert.Same(dtdBefore, new DynamicTypeDescriptor(typeof(SimpleObjectAsset)).OriginalProperties);
        Assert.Same(physBefore, converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]));
        Assert.Same(segBefore, AssetReferenceStateCache.ResolveSegmentProperty(simp, nameof(SimpleObjectAsset.Position)));
    }

    [Fact]
    public void LazyEvilHopProviderRegistration_InvalidatesAllDescriptorCachesViaVersion()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // Locate a genuine EvilHop type not yet registered with AssetTypeDescriptionProvider
        Type lazyEvilHopType = typeof(EvilAsset).Assembly
            .GetExportedTypes()
            .FirstOrDefault(t =>
                !t.IsInterface &&
                !t.IsEnum &&
                !t.IsAbstract &&
                !t.ContainsGenericParameters &&
                !typeof(EvilAsset).IsAssignableFrom(t) &&
                AssetTypeDescriptionProvider.IsEvilHopType(t) &&
                !AssetMetadataRegistration.IsProviderRegisteredForType(t));

        Assert.NotNull(lazyEvilHopType);

        var simp = new SimpleObjectAsset();
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(typeof(SimpleObjectAsset))[nameof(SimpleObjectAsset.Physical)];
        Assert.NotNull(physicalProp);

        var converter = new EvilHopPhysicalTypeConverter();
        var context = new SimpleTypeDescriptorContext(simp, physicalProp);

        // Warm all four Default-bound descriptor caches
        PropertyDescriptorCollection dtdBefore = new DynamicTypeDescriptor(typeof(SimpleObjectAsset)).OriginalProperties;
        PropertyDescriptorCollection physBefore = converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]);
        PropertyDescriptor segBefore = AssetReferenceStateCache.ResolveSegmentProperty(simp, nameof(SimpleObjectAsset.Position));
        AssetMetadataRegistry.ProviderCache providerCacheBefore = AssetMetadataRegistry.Default.GetProviderCache();
        long versionBefore = AssetMetadataRegistry.Default.Version;

        Assert.Same(dtdBefore, new DynamicTypeDescriptor(typeof(SimpleObjectAsset)).OriginalProperties);
        Assert.Same(physBefore, converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]));
        Assert.Same(segBefore, AssetReferenceStateCache.ResolveSegmentProperty(simp, nameof(SimpleObjectAsset.Position)));

        // Lazily register the EvilHop type outside the startup batch
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(lazyEvilHopType);

        Assert.Equal(versionBefore + 1, AssetMetadataRegistry.Default.Version);
        Assert.True(AssetMetadataRegistration.IsProviderRegisteredForType(lazyEvilHopType));

        // All four descriptor caches lazily invalidate on next read
        AssetMetadataRegistry.ProviderCache providerCacheAfter = AssetMetadataRegistry.Default.GetProviderCache();
        PropertyDescriptorCollection dtdAfter = new DynamicTypeDescriptor(typeof(SimpleObjectAsset)).OriginalProperties;
        PropertyDescriptorCollection physAfter = converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]);
        PropertyDescriptor segAfter = AssetReferenceStateCache.ResolveSegmentProperty(simp, nameof(SimpleObjectAsset.Position));

        Assert.NotSame(providerCacheBefore, providerCacheAfter);
        Assert.NotSame(dtdBefore, dtdAfter);
        Assert.NotSame(physBefore, physAfter);
        Assert.NotSame(segBefore, segAfter);

        // Repeat lazy registration call is a no-op and does not bump version again
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(lazyEvilHopType);
        Assert.Equal(versionBefore + 1, AssetMetadataRegistry.Default.Version);
    }

    [Fact]
    public void RuntimeRegisterProviderForType_AndExplicitClearMethods_InvalidateCaches()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var simp = new SimpleObjectAsset();
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(typeof(SimpleObjectAsset))[nameof(SimpleObjectAsset.Physical)];
        var converter = new EvilHopPhysicalTypeConverter();
        var context = new SimpleTypeDescriptorContext(simp, physicalProp);

        PropertyDescriptorCollection dtdBefore = new DynamicTypeDescriptor(typeof(SimpleObjectAsset)).OriginalProperties;
        AssetMetadataRegistry.ProviderCache cacheBefore = AssetMetadataRegistry.Default.GetProviderCache();
        long versionBefore = AssetMetadataRegistry.Default.Version;

        AssetMetadataRegistration.RegisterProviderForType(typeof(RuntimeDefaultProviderTarget));

        Assert.Equal(versionBefore + 1, AssetMetadataRegistry.Default.Version);
        Assert.NotSame(cacheBefore, AssetMetadataRegistry.Default.GetProviderCache());
        PropertyDescriptorCollection dtdAfterProvider = new DynamicTypeDescriptor(typeof(SimpleObjectAsset)).OriginalProperties;
        Assert.NotSame(dtdBefore, dtdAfterProvider);

        // Explicit cache clear methods remain functional without requiring a version bump
        long stableVersion = AssetMetadataRegistry.Default.Version;
        PropertyDescriptorCollection physBeforeClear = converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]);
        PropertyDescriptor segBeforeClear = AssetReferenceStateCache.ResolveSegmentProperty(simp, nameof(SimpleObjectAsset.Position));

        DynamicTypeDescriptor.ClearTypeMetadataCache();
        EvilHopPhysicalTypeConverter.ClearCache();
        AssetReferenceStateCache.ClearSegmentDescriptorCache();

        Assert.Equal(stableVersion, AssetMetadataRegistry.Default.Version);
        Assert.NotSame(physBeforeClear, converter.GetProperties(context, simp.Physical, [BrowsableAttribute.Yes]));
        Assert.NotNull(AssetReferenceStateCache.ResolveSegmentProperty(simp, nameof(SimpleObjectAsset.Position)));
        Assert.NotNull(segBeforeClear);
    }

    private sealed class BatchSampleType
    {
        public int Value { get; set; }
    }

    private sealed class SharedCacheTypeA { }
    private sealed class SharedCacheTypeB { }

    private sealed class AtomicOverrideTarget
    {
        public int Number { get; set; }
    }

    private sealed class IsolatedMutationTarget
    {
        public int Value { get; set; }
    }

    private sealed class IsolatedProviderTarget { }
    private sealed class RuntimeDefaultProviderTarget { }

    private sealed class SampleConverterA : TypeConverter { }
    private sealed class SampleConverterB : TypeConverter { }
    private class CustomEditorBaseA : UITypeEditor { }
    private class CustomEditorBaseB : UITypeEditor { }
    private sealed class SampleEditorA : CustomEditorBaseA { }
    private sealed class SampleEditorB : CustomEditorBaseB { }

    private sealed class SimpleTypeDescriptorContext(object instance, PropertyDescriptor propertyDescriptor = null) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }
}
