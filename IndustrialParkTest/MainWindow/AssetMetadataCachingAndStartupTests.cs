using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest.MainWindow;

[Collection("Asset reference display")]
public sealed class AssetMetadataCachingAndStartupTests
{
    [Fact]
    public void BootstrapCoordinator_BlocksConcurrentCallersUntilInitializationCompletes()
    {
        var coordinator = new AssetMetadataBootstrapCoordinator();
        using var initEntered = new ManualResetEventSlim(false);
        using var allowInitComplete = new ManualResetEventSlim(false);

        const int callerCount = 3;
        using var callersReady = new CountdownEvent(callerCount);
        var callerCompletions = new ManualResetEventSlim[callerCount];
        var exceptions = new Exception[callerCount];
        var threads = new Thread[callerCount];

        int initCount = 0;
        int publishedState = 0;

        try
        {
            for (int i = 0; i < callerCount; i++)
            {
                int index = i;
                callerCompletions[index] = new ManualResetEventSlim(false);
                threads[index] = new Thread(() =>
                {
                    try
                    {
                        callersReady.Signal();
                        coordinator.EnsureInitialized(() =>
                        {
                            Interlocked.Increment(ref initCount);
                            initEntered.Set();
                            allowInitComplete.Wait(TimeSpan.FromSeconds(30));
                            Volatile.Write(ref publishedState, 1);
                        });

                        Assert.True(coordinator.IsInitialized);
                        Assert.Equal(1, Volatile.Read(ref publishedState));
                    }
                    catch (Exception ex)
                    {
                        exceptions[index] = ex;
                    }
                    finally
                    {
                        callerCompletions[index].Set();
                    }
                })
                {
                    IsBackground = true,
                    Name = $"BootstrapCoordinatorCaller_{index}"
                };
                threads[index].Start();
            }

            Assert.True(initEntered.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
            Assert.True(callersReady.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

            Assert.False(coordinator.IsInitialized);
            Assert.All(callerCompletions, c => Assert.False(c.IsSet));

            allowInitComplete.Set();

            foreach (Thread thread in threads)
                Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Bootstrap caller thread did not complete within timeout.");

            foreach (Exception ex in exceptions)
                Assert.Null(ex);

            Assert.True(coordinator.IsInitialized);
            Assert.Equal(1, Volatile.Read(ref initCount));
        }
        finally
        {
            allowInitComplete.Set();
            foreach (ManualResetEventSlim c in callerCompletions)
                c?.Dispose();
        }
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

    [Fact]
    public void MetadataOverlay_MatchesUnconditionalReflectionOracle_AcrossAllEvilHopAssetSubclasses()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Type[] assetTypes = typeof(EvilAsset).Assembly
            .GetExportedTypes()
            .Where(t => !t.IsAbstract && typeof(EvilAsset).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(assetTypes);

        FieldInfo innerField = typeof(MetadataOverlayPropertyDescriptor)
            .GetField("inner", BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo propOverrideField = typeof(MetadataOverlayPropertyDescriptor)
            .GetField("propOverride", BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo propTypeOverrideField = typeof(MetadataOverlayPropertyDescriptor)
            .GetField("propTypeOverride", BindingFlags.NonPublic | BindingFlags.Instance);
        MethodInfo buildMergedAttrsMethod = typeof(MetadataOverlayPropertyDescriptor)
            .GetMethod("BuildMergedAttributes", BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(innerField);
        Assert.NotNull(propOverrideField);
        Assert.NotNull(propTypeOverrideField);
        Assert.NotNull(buildMergedAttrsMethod);

        int overlayCount = 0;
        foreach (Type assetType in assetTypes)
        {
            PropertyDescriptorCollection props = TypeDescriptor.GetProperties(assetType);
            foreach (PropertyDescriptor prop in props)
            {
                if (prop is not MetadataOverlayPropertyDescriptor overlay)
                    continue;

                overlayCount++;
                var inner = (PropertyDescriptor)innerField.GetValue(overlay);
                var propOverride = (PropertyMetadataOverride)propOverrideField.GetValue(overlay);
                var propTypeOverride = (TypeMetadataOverride)propTypeOverrideField.GetValue(overlay);

                bool expectedHasDeclaredConverter = OracleHasDeclaredPropertyAttribute(
                    inner.ComponentType, inner.Name, typeof(TypeConverterAttribute));
                bool expectedHasDeclaredEditor = OracleHasDeclaredPropertyAttribute(
                    inner.ComponentType, inner.Name, typeof(EditorAttribute));

                var expectedAttrs = (AttributeCollection)buildMergedAttrsMethod.Invoke(
                    null,
                    [inner.Attributes, propOverride, propTypeOverride, expectedHasDeclaredConverter, expectedHasDeclaredEditor]);

                Assert.Equal(expectedAttrs.Count, overlay.Attributes.Count);
                for (int i = 0; i < expectedAttrs.Count; i++)
                    Assert.Equal(expectedAttrs[i], overlay.Attributes[i]);

                Type expectedConverterType = propOverride?.TypeConverterType ??
                    (!expectedHasDeclaredConverter ? propTypeOverride?.TypeConverterType : null);
                TypeConverter expectedConverter = expectedConverterType != null
                    ? overlay.Provider.GetOrCreateConverter(expectedConverterType)
                    : inner.Converter;
                Assert.Equal(expectedConverter?.GetType(), overlay.Converter?.GetType());

                object expectedEditor = OracleGetEditor(
                    inner,
                    propOverride,
                    propTypeOverride,
                    expectedHasDeclaredEditor,
                    overlay.Provider,
                    typeof(UITypeEditor));
                object actualEditor = overlay.GetEditor(typeof(UITypeEditor));
                Assert.Equal(expectedEditor?.GetType(), actualEditor?.GetType());
            }
        }

        Assert.True(overlayCount > 0, "Expected at least one MetadataOverlayPropertyDescriptor across EvilHop.Assets.Asset subclasses.");
    }

    [Fact]
    public void MetadataOverlay_PreservesGetEditorAndConverterFallbackPrecedence()
    {
        var registry = new AssetMetadataRegistry(_ => { });
        var provider = new AssetTypeDescriptionProvider(
            TypeDescriptor.GetProvider(typeof(DerivedDeclaredAttributesTarget)),
            registry);

        PropertyDescriptor inner = TypeDescriptor.GetProperties(typeof(DerivedDeclaredAttributesTarget))[
            nameof(BaseDeclaredAttributesTarget.DeclaredBoth)];
        Assert.NotNull(inner);

        // Neither propOverride nor propTypeOverride sets EditorType -> must fall back to inner.GetEditor
        var propOnlyOverlay = new MetadataOverlayPropertyDescriptor(
            inner,
            new PropertyMetadataOverride { Category = "Fallback" },
            propTypeOverride: null,
            provider,
            typeof(DerivedDeclaredAttributesTarget));

        Assert.IsType<SampleEditorA>(propOnlyOverlay.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<SampleConverterA>(propOnlyOverlay.Converter);

        // propTypeOverride sets converter & editor, but declared property attributes must win
        var typeOverride = new TypeMetadataOverride
        {
            TypeConverterType = typeof(SampleConverterB),
            EditorType = typeof(SampleEditorB),
            EditorBaseType = typeof(UITypeEditor)
        };
        var declaredWinsOverlay = new MetadataOverlayPropertyDescriptor(
            inner,
            new PropertyMetadataOverride { Category = "DeclaredWins" },
            typeOverride,
            provider,
            typeof(DerivedDeclaredAttributesTarget));

        Assert.IsType<SampleEditorA>(declaredWinsOverlay.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<SampleConverterA>(declaredWinsOverlay.Converter);

        // propOverride sets converter & editor -> must override declared property attributes
        var propOverrideWins = new MetadataOverlayPropertyDescriptor(
            inner,
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(SampleConverterB),
                EditorType = typeof(SampleEditorB),
                EditorBaseType = typeof(UITypeEditor)
            },
            typeOverride,
            provider,
            typeof(DerivedDeclaredAttributesTarget));

        Assert.IsType<SampleEditorB>(propOverrideWins.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<SampleConverterB>(propOverrideWins.Converter);
    }

    [Fact]
    public void MetadataOverlay_GuardsAndCoalescesHierarchyReflectionWalks()
    {
        var registry = new AssetMetadataRegistry(_ => { });
        var provider = new AssetTypeDescriptionProvider(
            TypeDescriptor.GetProvider(typeof(DerivedDeclaredAttributesTarget)),
            registry);

        PropertyDescriptor realDeclared = TypeDescriptor.GetProperties(typeof(DerivedDeclaredAttributesTarget))[
            nameof(BaseDeclaredAttributesTarget.DeclaredBoth)];
        Assert.NotNull(realDeclared);

        // 1. Property-only override with no propTypeOverride -> 0 reflection walks
        var counter1 = new ReflectionWalkCounter();
        var inner1 = new ComponentTypeOverridePropertyDescriptor(
            realDeclared,
            new CountingTypeDelegator(typeof(DerivedDeclaredAttributesTarget), counter1));
        _ = new MetadataOverlayPropertyDescriptor(
            inner1,
            new PropertyMetadataOverride { Category = "General" },
            propTypeOverride: null,
            provider);
        Assert.Equal(0, counter1.GetPropertyCalls);

        // 2. propOverride already supplies both converter and editor even when propTypeOverride supplies both -> 0 reflection walks
        var counter2 = new ReflectionWalkCounter();
        var inner2 = new ComponentTypeOverridePropertyDescriptor(
            realDeclared,
            new CountingTypeDelegator(typeof(DerivedDeclaredAttributesTarget), counter2));
        _ = new MetadataOverlayPropertyDescriptor(
            inner2,
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(SampleConverterB),
                EditorType = typeof(SampleEditorB),
                EditorBaseType = typeof(UITypeEditor)
            },
            new TypeMetadataOverride
            {
                TypeConverterType = typeof(SampleConverterA),
                EditorType = typeof(SampleEditorA),
                EditorBaseType = typeof(UITypeEditor)
            },
            provider);
        Assert.Equal(0, counter2.GetPropertyCalls);

        // 3. Both needConverterCheck and needEditorCheck are true on an inherited property (1 base hop):
        //    coalesced into ONE walk (2 GetProperty calls: Derived -> Base) instead of two walks (4 calls).
        var counter3 = new ReflectionWalkCounter();
        var inner3 = new ComponentTypeOverridePropertyDescriptor(
            realDeclared,
            new CountingTypeDelegator(typeof(DerivedDeclaredAttributesTarget), counter3));
        var coalescedOverlay = new MetadataOverlayPropertyDescriptor(
            inner3,
            new PropertyMetadataOverride { Category = "Coalesced" },
            new TypeMetadataOverride
            {
                TypeConverterType = typeof(SampleConverterB),
                EditorType = typeof(SampleEditorB),
                EditorBaseType = typeof(UITypeEditor)
            },
            provider);
        Assert.Equal(2, counter3.GetPropertyCalls);
        // Verify both declared attributes from base class were still detected in the single coalesced walk
        Assert.IsType<SampleConverterA>(coalescedOverlay.Converter);
        Assert.IsType<SampleEditorA>(coalescedOverlay.GetEditor(typeof(UITypeEditor)));
    }

    [Fact]
    public void CreateOverlayPropertyDescriptor_CachesProviderPerTargetTypeAndRegistry_AndInvalidatesOnVersionBump()
    {
        var registryA = new AssetMetadataRegistry(_ => { });
        var registryB = new AssetMetadataRegistry(_ => { });

        PropertyDescriptor inner = TypeDescriptor.GetProperties(typeof(BatchSampleType))[nameof(BatchSampleType.Value)];
        Assert.NotNull(inner);
        var propOverride = new PropertyMetadataOverride { Category = "OverlayCat" };

        var overlayA1 = Assert.IsType<MetadataOverlayPropertyDescriptor>(
            AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(inner, propOverride, typeof(SharedCacheTypeA), registryA));
        var overlayA2 = Assert.IsType<MetadataOverlayPropertyDescriptor>(
            AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(inner, propOverride, typeof(SharedCacheTypeA), registryA));
        Assert.Same(overlayA1.Provider, overlayA2.Provider);
        Assert.Equal(typeof(SharedCacheTypeA), overlayA1.TargetType);

        // Null targetType falls back to inner.ComponentType and shares the cached provider for inner.ComponentType
        var overlayNullTarget = Assert.IsType<MetadataOverlayPropertyDescriptor>(
            AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(inner, propOverride, targetType: null, registryA));
        var overlayComponentTarget = Assert.IsType<MetadataOverlayPropertyDescriptor>(
            AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(inner, propOverride, inner.ComponentType, registryA));
        Assert.Equal(inner.ComponentType, overlayNullTarget.TargetType);
        Assert.Same(overlayNullTarget.Provider, overlayComponentTarget.Provider);
        Assert.NotSame(overlayA1.Provider, overlayNullTarget.Provider);

        // Custom registry instances use isolated ProviderCache.OverlayProviders entries
        var overlayB = Assert.IsType<MetadataOverlayPropertyDescriptor>(
            AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(inner, propOverride, typeof(SharedCacheTypeA), registryB));
        Assert.NotSame(overlayA1.Provider, overlayB.Provider);

        AssetMetadataRegistry.ProviderCache cacheBeforeBump = registryA.GetProviderCache();
        Assert.Equal(2, cacheBeforeBump.OverlayProviders.Count);

        // Version bump invalidates ProviderCache and drops cached OverlayProviders
        registryA.NotifyMetadataChanged(typeof(SharedCacheTypeA));
        AssetMetadataRegistry.ProviderCache cacheAfterBump = registryA.GetProviderCache();
        Assert.NotSame(cacheBeforeBump, cacheAfterBump);
        Assert.Empty(cacheAfterBump.OverlayProviders);

        var overlayAAfterBump = Assert.IsType<MetadataOverlayPropertyDescriptor>(
            AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(inner, propOverride, typeof(SharedCacheTypeA), registryA));
        var overlayAAfterBump2 = Assert.IsType<MetadataOverlayPropertyDescriptor>(
            AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(inner, propOverride, typeof(SharedCacheTypeA), registryA));
        Assert.NotSame(overlayA1.Provider, overlayAAfterBump.Provider);
        Assert.Same(overlayAAfterBump.Provider, overlayAAfterBump2.Provider);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void CreateOverlayPropertyDescriptor_RepeatedCalls_StayWithinReducedAllocationBudget()
    {
        var registry = new AssetMetadataRegistry(_ => { });
        PropertyDescriptor inner = TypeDescriptor.GetProperties(typeof(BatchSampleType))[nameof(BatchSampleType.Value)];
        Assert.NotNull(inner);
        var propOverride = new PropertyMetadataOverride { Category = "Budget" };

        // Warm up cache and JIT
        PropertyDescriptor warmed = AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(
            inner, propOverride, typeof(SharedCacheTypeA), registry);
        Assert.IsType<MetadataOverlayPropertyDescriptor>(warmed);
        Assert.Single(registry.GetProviderCache().OverlayProviders);

        const int iterations = 200;
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            PropertyDescriptor created = AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(
                inner, propOverride, typeof(SharedCacheTypeA), registry);
            Assert.NotNull(created);
        }
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        // Provider is reused (no new OverlayProviders entry created) and per-call allocation stays bounded
        Assert.Single(registry.GetProviderCache().OverlayProviders);
        long bytesPerCall = allocatedBytes / iterations;
        Assert.True(
            bytesPerCall < 1024,
            $"Expected cached CreateOverlayPropertyDescriptor to allocate < 1024 B/call, but measured {bytesPerCall} B/call ({allocatedBytes} B over {iterations} calls).");
    }

    private static bool OracleHasDeclaredPropertyAttribute(Type componentType, string propertyName, Type attributeType)
    {
        const BindingFlags Flags =
            BindingFlags.DeclaredOnly |
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        for (Type current = componentType; current != null; current = current.BaseType)
        {
            PropertyInfo propInfo = current.GetProperty(propertyName, Flags);
            if (propInfo != null)
                return propInfo.IsDefined(attributeType, inherit: true);
        }

        return false;
    }

    private static object OracleGetEditor(
        PropertyDescriptor inner,
        PropertyMetadataOverride propOverride,
        TypeMetadataOverride propTypeOverride,
        bool hasDeclaredEditor,
        AssetTypeDescriptionProvider provider,
        Type editorBaseType)
    {
        if (editorBaseType != null)
        {
            if (propOverride?.EditorType != null &&
                editorBaseType.IsAssignableFrom(propOverride.EditorBaseType ?? typeof(UITypeEditor)))
            {
                return provider.GetOrCreateEditor(propOverride.EditorType);
            }

            if (hasDeclaredEditor)
            {
                object declaredEditor = inner.GetEditor(editorBaseType);
                if (declaredEditor != null)
                    return declaredEditor;
            }

            if (propTypeOverride?.EditorType != null &&
                editorBaseType.IsAssignableFrom(propTypeOverride.EditorBaseType ?? typeof(UITypeEditor)))
            {
                return provider.GetOrCreateEditor(propTypeOverride.EditorType);
            }
        }

        return inner.GetEditor(editorBaseType);
    }

    private sealed class ReflectionWalkCounter
    {
        public int GetPropertyCalls;
    }

    private sealed class CountingTypeDelegator(Type delegatingType, ReflectionWalkCounter counter) : TypeDelegator(delegatingType)
    {
        public override Type BaseType =>
            typeImpl.BaseType != null ? new CountingTypeDelegator(typeImpl.BaseType, counter) : null;

        protected override PropertyInfo GetPropertyImpl(
            string name,
            BindingFlags bindingAttr,
            Binder binder,
            Type returnType,
            Type[] types,
            ParameterModifier[] modifiers)
        {
            counter.GetPropertyCalls++;
            return typeImpl.GetProperty(name, bindingAttr, binder, returnType, types ?? Type.EmptyTypes, modifiers);
        }
    }

    private sealed class ComponentTypeOverridePropertyDescriptor(PropertyDescriptor inner, Type componentTypeOverride)
        : PropertyDescriptor(inner)
    {
        public override Type ComponentType => componentTypeOverride;
        public override bool IsReadOnly => inner.IsReadOnly;
        public override Type PropertyType => inner.PropertyType;
        public override bool CanResetValue(object component) => inner.CanResetValue(component);
        public override object GetValue(object component) => inner.GetValue(component);
        public override void ResetValue(object component) => inner.ResetValue(component);
        public override void SetValue(object component, object value) => inner.SetValue(component, value);
        public override bool ShouldSerializeValue(object component) => inner.ShouldSerializeValue(component);
    }

    private class BaseDeclaredAttributesTarget
    {
        [TypeConverter(typeof(SampleConverterA))]
        [Editor(typeof(SampleEditorA), typeof(UITypeEditor))]
        public int DeclaredBoth { get; set; }
    }

    private sealed class DerivedDeclaredAttributesTarget : BaseDeclaredAttributesTarget { }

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
