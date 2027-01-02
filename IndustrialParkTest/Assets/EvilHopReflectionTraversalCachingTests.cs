using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;
using EvilLink = EvilHop.Assets.Link;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public sealed class EvilHopReflectionTraversalCachingTests
{
    private sealed class StubArchiveContext(params uint[] existingIds) : IArchiveContext
    {
        private readonly HashSet<uint> existing = [.. existingIds];

        public bool AssetExists(uint assetID) => existing.Contains(assetID);
        public string GetAssetName(uint assetID) => $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => existing.Contains(assetID);
    }

    private interface ICustomOverrideBase
    {
        AssetId TargetRef { get; set; }
    }

    private interface ICustomOverrideDerived : ICustomOverrideBase
    {
    }

    private sealed class CustomOverrideSample : ICustomOverrideDerived
    {
        public AssetId TargetRef { get; set; }

        [ValidReferenceRequired]
        public AssetId AttributeRequiredRef { get; set; }

        [IgnoreVerification]
        public AssetId AttributeIgnoredVerificationRef { get; set; }

        [IgnoreReferenceDisplay]
        public AssetId AttributeIgnoredDisplayRef { get; set; }
    }

    private sealed class DefaultImmutableArraySample
    {
        public ImmutableArray<AssetId> DefaultIds { get; set; }
        public ImmutableArray<AssetId> PopulatedIds { get; set; }
    }

    private static AssetHost[] CreateSyntheticPlatformHosts(int count, uint modelId, uint surfaceId, uint linkTargetA, uint linkTargetB)
    {
        var hosts = new AssetHost[count];
        for (int i = 0; i < count; i++)
        {
            var plat = new PlatformAsset
            {
                Id = new AssetId(0x60000000u + (uint)i),
                Name = $"PLAT_{i:D4}",
            };
            plat.Physical.ModelId = new AssetId(modelId);
            plat.Physical.SurfaceId = new AssetId(surfaceId);
            plat.Links.Add(new EvilLink
            {
                DestinationAssetId = new AssetId(linkTargetA),
                Params = ImmutableArray.Create<Parameter>(
                    new FloatParameter(1.0f),
                    new FloatParameter(2.0f),
                    new FloatParameter(0.0f),
                    new FloatParameter(0.0f)),
            });
            plat.Links.Add(new EvilLink
            {
                DestinationAssetId = new AssetId(linkTargetB),
            });

            hosts[i] = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);
        }

        return hosts;
    }

    private static (long MedianBytes, double MedianMs) MeasurePasses(int measuredPasses, Action warmup, Action pass)
    {
        warmup();

        var bytesSamples = new long[measuredPasses];
        var msSamples = new double[measuredPasses];

        for (int i = 0; i < measuredPasses; i++)
        {
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long beforeTicks = Stopwatch.GetTimestamp();

            pass();

            long afterTicks = Stopwatch.GetTimestamp();
            long afterBytes = GC.GetAllocatedBytesForCurrentThread();

            bytesSamples[i] = afterBytes - beforeBytes;
            msSamples[i] = (afterTicks - beforeTicks) * 1000.0 / Stopwatch.Frequency;
        }

        Array.Sort(bytesSamples);
        Array.Sort(msSamples);
        return (bytesSamples[measuredPasses / 2], msSamples[measuredPasses / 2]);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Benchmark_PlatformAssetTraversals_StayWellBelowBaselineAllocations()
    {
        const int hostCount = 500;
        const int measuredPasses = 5;
        const uint modelId = 0x61000001u;
        const uint surfaceId = 0x61000002u;
        const uint linkTargetA = 0x61000003u;
        const uint linkTargetB = 0x61000004u;
        const uint missingQueryId = 0xDEADBEEFu;

        AssetMetadataRegistration.EnsureRegistered();
        AssetHost[] hosts = CreateSyntheticPlatformHosts(hostCount, modelId, surfaceId, linkTargetA, linkTargetB);
        var verificationService = new DefaultAssetVerificationService(
            new StubArchiveContext(modelId, surfaceId, linkTargetA, linkTargetB));

        int hasRefHits = 0;
        (long hasRefBytes, double hasRefMs) = MeasurePasses(
            measuredPasses,
            warmup: () =>
            {
                for (int i = 0; i < hosts.Length; i++)
                    _ = hosts[i].HasReference(missingQueryId);
            },
            pass: () =>
            {
                int hits = 0;
                for (int i = 0; i < hosts.Length; i++)
                {
                    if (hosts[i].HasReference(missingQueryId))
                        hits++;
                }
                hasRefHits = hits;
            });

        int hierarchyCount = 0;
        (long hierarchyBytes, double hierarchyMs) = MeasurePasses(
            measuredPasses,
            warmup: () =>
            {
                for (int i = 0; i < hosts.Length; i++)
                    _ = hosts[i].GetHierarchy();
            },
            pass: () =>
            {
                int total = 0;
                for (int i = 0; i < hosts.Length; i++)
                    total += hosts[i].GetHierarchy().Count;
                hierarchyCount = total;
            });

        var warnings = new List<string>();
        int warningCount = 0;
        (long verifyBytes, double verifyMs) = MeasurePasses(
            measuredPasses,
            warmup: () =>
            {
                for (int i = 0; i < hosts.Length; i++)
                {
                    warnings.Clear();
                    verificationService.VerifyAsset(hosts[i].EvilHopAsset, warnings);
                }
            },
            pass: () =>
            {
                int totalWarnings = 0;
                for (int i = 0; i < hosts.Length; i++)
                {
                    warnings.Clear();
                    verificationService.VerifyAsset(hosts[i].EvilHopAsset, warnings);
                    totalWarnings += warnings.Count;
                }
                warningCount = totalWarnings;
            });

        double hasRefBytesPerHost = (double)hasRefBytes / hostCount;
        double hierarchyBytesPerHost = (double)hierarchyBytes / hostCount;
        double verifyBytesPerHost = (double)verifyBytes / hostCount;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"500 PlatformAsset hosts (2 Links each) medians: " +
            $"HasReference={hasRefMs:F2} ms / {hasRefBytes / 1024.0:F1} KB ({hasRefBytesPerHost:F0} B/host), " +
            $"GetHierarchy={hierarchyMs:F2} ms / {hierarchyBytes / 1024.0:F1} KB ({hierarchyBytesPerHost:F0} B/host), " +
            $"VerifyAsset={verifyMs:F2} ms / {verifyBytes / 1024.0:F1} KB ({verifyBytesPerHost:F0} B/host)");

        Assert.Equal(0, hasRefHits);
        Assert.True(hierarchyCount >= hostCount * 4);
        Assert.Equal(0, warningCount);

        // Deterministic per-host allocation ceilings well below baseline
        // (baseline: 6.01 KB/host HasReference, 6.24 KB/host GetHierarchy, 15.42 KB/host VerifyAsset).
        Assert.True(hasRefBytesPerHost < 2500, $"HasReference allocated {hasRefBytesPerHost:F1} B/host (expected < 2500 B/host).");
        Assert.True(hierarchyBytesPerHost < 3000, $"GetHierarchy allocated {hierarchyBytesPerHost:F1} B/host (expected < 3000 B/host).");
        Assert.True(verifyBytesPerHost < 3000, $"VerifyAsset allocated {verifyBytesPerHost:F1} B/host (expected < 3000 B/host).");
    }

    [Fact]
    public void IsDefaultImmutableArray_HandlesDefaultEmptyPopulatedAndNonImmutableValues()
    {
        ImmutableArray<AssetId> defaultArray = default;
        ImmutableArray<AssetId> emptyArray = ImmutableArray<AssetId>.Empty;
        ImmutableArray<AssetId> populatedArray = ImmutableArray.Create(new AssetId(0x12345678u));
        ImmutableArray<Parameter> defaultParams = default;

        Assert.False(EvilHopReferenceTraversal.IsDefaultImmutableArray(null));
        Assert.False(EvilHopReferenceTraversal.IsDefaultImmutableArray("not-an-array"));
        Assert.False(EvilHopReferenceTraversal.IsDefaultImmutableArray(new List<AssetId>()));
        Assert.False(EvilHopReferenceTraversal.IsDefaultImmutableArray(42));
        Assert.False(EvilHopReferenceTraversal.IsDefaultImmutableArray(new AssetId(0x12345678u)));

        Assert.True(EvilHopReferenceTraversal.IsDefaultImmutableArray(defaultArray));
        Assert.True(EvilHopReferenceTraversal.IsDefaultImmutableArray(defaultParams));
        Assert.False(EvilHopReferenceTraversal.IsDefaultImmutableArray(emptyArray));
        Assert.False(EvilHopReferenceTraversal.IsDefaultImmutableArray(populatedArray));
    }

    [Fact]
    public void TraversalParity_NestedPhysicalViews_ImmutableArrays_AndRingControlSounds()
    {
        const uint modelId = 0x62000001u;
        const uint surfaceId = 0x62000002u;
        const uint animListId = 0x62000003u;
        const uint linkTargetId = 0x62000004u;
        const uint replacementId = 0x62000099u;
        const uint soundId0 = 0x62000010u;
        const uint soundId1 = 0x62000011u;

        // PlatformAsset with nested Physical view and Links (default and populated ImmutableArray<Parameter>)
        var plat = new PlatformAsset
        {
            Id = new AssetId(0x62000100u),
            Name = "PARITY_PLAT",
        };
        plat.Physical.ModelId = new AssetId(modelId);
        plat.Physical.SurfaceId = new AssetId(surfaceId);
        plat.Physical.AnimListId = new AssetId(animListId);
        plat.Links.Add(new EvilLink
        {
            DestinationAssetId = new AssetId(linkTargetId),
        });
        plat.Links.Add(new EvilLink
        {
            DestinationAssetId = new AssetId(linkTargetId),
            Params = ImmutableArray.Create<Parameter>(
                new AssetIdParameter(new AssetId(soundId1)),
                new FloatParameter(0.0f),
                new FloatParameter(0.0f),
                new FloatParameter(0.0f)),
        });

        AssetHost platHost = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);

        Assert.True(platHost.HasReference(modelId));
        Assert.True(platHost.HasReference(surfaceId));
        Assert.True(platHost.HasReference(animListId));
        Assert.True(platHost.HasReference(linkTargetId));
        Assert.True(platHost.HasReference(soundId1));
        Assert.False(platHost.HasReference(0xDEADBEEFu));

        List<uint> platHierarchy = platHost.GetHierarchy();
        Assert.Contains(modelId, platHierarchy);
        Assert.Contains(surfaceId, platHierarchy);
        Assert.Contains(animListId, platHierarchy);
        Assert.Contains(linkTargetId, platHierarchy);
        Assert.Contains(soundId1, platHierarchy);
        Assert.DoesNotContain(plat.Id.Value, platHierarchy);

        Assert.True(platHost.ReplaceReferences(linkTargetId, replacementId));
        Assert.False(platHost.HasReference(linkTargetId));
        Assert.True(platHost.HasReference(replacementId));
        Assert.All(plat.Links, link => Assert.Equal(replacementId, link.DestinationAssetId.Value));

        // RingControlDynamicAsset with populated ImmutableArray<AssetId> Sounds (index 0 only required)
        var rcValid = new RingControlDynamicAsset
        {
            Id = new AssetId(0x62000200u),
            Name = "PARITY_RC_VALID",
        };
        rcValid.Physical.ModelForRings = new AssetId(modelId);
        rcValid.Physical.Sounds = ImmutableArray.Create(new AssetId(soundId0), new AssetId(0u), new AssetId(0u), new AssetId(0u));

        AssetHost rcValidHost = AssetHost.FromEvilHop(rcValid, GameVersion.BFBB, Platform.GameCube);
        Assert.True(rcValidHost.HasReference(modelId));
        Assert.True(rcValidHost.HasReference(soundId0));
        Assert.Contains(modelId, rcValidHost.GetHierarchy());
        Assert.Contains(soundId0, rcValidHost.GetHierarchy());

        var verifyService = new DefaultAssetVerificationService(new StubArchiveContext(modelId, soundId0));
        var rcValidWarnings = new List<string>();
        verifyService.VerifyAsset(rcValid, rcValidWarnings);
        Assert.Empty(rcValidWarnings);

        // Default (uninitialized) ImmutableArray<AssetId> is safely skipped during verification without throwing
        var defaultImmutableHolder = new DefaultImmutableArraySample
        {
            DefaultIds = default,
            PopulatedIds = ImmutableArray.Create(new AssetId(soundId1)),
        };
        var defaultImmutableWarnings = new List<string>();
        verifyService.VerifyAsset(defaultImmutableHolder, defaultImmutableWarnings);
        Assert.Single(defaultImmutableWarnings);
        Assert.Contains($"0x{soundId1:X8}", defaultImmutableWarnings[0]);

        var rcPopulated = new RingControlDynamicAsset
        {
            Id = new AssetId(0x62000201u),
            Name = "PARITY_RC_POPULATED",
        };
        rcPopulated.Physical.ModelForRings = new AssetId(modelId);
        rcPopulated.Physical.Sounds = ImmutableArray.Create(new AssetId(0u), new AssetId(soundId1), new AssetId(0u), new AssetId(0u));

        AssetHost rcPopulatedHost = AssetHost.FromEvilHop(rcPopulated, GameVersion.BFBB, Platform.GameCube);
        Assert.True(rcPopulatedHost.HasReference(soundId1));
        Assert.Contains(soundId1, rcPopulatedHost.GetHierarchy());

        var rcPopulatedWarnings = new List<string>();
        verifyService.VerifyAsset(rcPopulated, rcPopulatedWarnings);
        Assert.Equal(2, rcPopulatedWarnings.Count);
        Assert.Single(rcPopulatedWarnings, w => w.Contains(nameof(EvilHop.Assets.Physical.IRingControlDynamicAsset.Sounds)) && w.Contains("is 0"));
        Assert.Single(rcPopulatedWarnings, w => w.Contains($"0x{soundId1:X8}"));

        Assert.True(rcPopulatedHost.ReplaceReferences(soundId1, soundId0));
        Assert.Equal(soundId0, rcPopulated.Physical.Sounds[1].Value);

        // TriggerAsset shadowed Physical view
        var trigger = new TriggerAsset
        {
            Id = new AssetId(0x62000300u),
            Name = "PARITY_TRIG",
        };
        trigger.Physical.ModelId = new AssetId(0u);
        var triggerWarnings = new List<string>();
        verifyService.VerifyAsset(trigger, triggerWarnings);
        Assert.Empty(triggerWarnings);
    }

    [Fact]
    public void ShrapnelIdTraversal_VisitsFreezableObjectReference_AndSkipsShrapnelAssetSelfId()
    {
        const uint existingShrapnelId = 0x64000010u;
        const uint replacementShrapnelId = 0x64000011u;
        const uint missingShrapnelId = 0x6400DEADu;
        const uint shrapnelAssetId = 0x64000200u;
        const uint shrapnelPrefixSelfId = 0x64000201u;

        AssetMetadataRegistration.EnsureRegistered();

        // FreezableObjectDynamicAsset implements EvilHop.Assets.Physical.IAsset, but its ShrapnelId is an external reference.
        var freezable = new FreezableObjectDynamicAsset
        {
            Id = new AssetId(0x64000100u),
            Name = "FREEZABLE_SHRP_REF",
            ShrapnelId = new AssetId(existingShrapnelId),
        };

        PropertyInfo freezableShrapnelProp = typeof(FreezableObjectDynamicAsset).GetProperty(
            nameof(FreezableObjectDynamicAsset.ShrapnelId))!;
        Assert.False(EvilHopReferenceTraversal.ShouldSkipProperty(freezable, freezableShrapnelProp));

        AssetHost freezableHost = AssetHost.FromEvilHop(freezable, GameVersion.Incredibles, Platform.GameCube);

        Assert.True(freezableHost.HasReference(existingShrapnelId));
        Assert.Contains(existingShrapnelId, freezableHost.GetHierarchy());
        Assert.DoesNotContain(freezable.Id.Value, freezableHost.GetHierarchy());

        var verifyService = new DefaultAssetVerificationService(
            new StubArchiveContext(existingShrapnelId, replacementShrapnelId));

        // Non-zero existing ShrapnelId emits no warning
        var existingWarnings = new List<string>();
        verifyService.VerifyAsset(freezable, existingWarnings);
        Assert.Empty(existingWarnings);

        // ReplaceReferences rewrites FreezableObjectDynamicAsset.ShrapnelId
        Assert.True(freezableHost.ReplaceReferences(existingShrapnelId, replacementShrapnelId));
        Assert.Equal(replacementShrapnelId, freezable.ShrapnelId.Value);
        Assert.False(freezableHost.HasReference(existingShrapnelId));
        Assert.True(freezableHost.HasReference(replacementShrapnelId));
        Assert.Contains(replacementShrapnelId, freezableHost.GetHierarchy());

        // Optional ShrapnelId == 0 emits no verification warning
        freezable.ShrapnelId = new AssetId(0u);
        var zeroWarnings = new List<string>();
        verifyService.VerifyAsset(freezable, zeroWarnings);
        Assert.Empty(zeroWarnings);

        // Non-zero missing ShrapnelId emits a verification warning
        freezable.ShrapnelId = new AssetId(missingShrapnelId);
        var missingWarnings = new List<string>();
        verifyService.VerifyAsset(freezable, missingWarnings);
        Assert.Single(missingWarnings, w => w.Contains(nameof(FreezableObjectDynamicAsset.ShrapnelId)) && w.Contains($"0x{missingShrapnelId:X8}"));

        // ShrapnelAsset's IShrapnelAsset.ShrapnelId is an embedded self-ID (including prefix-hashed values) and must remain skipped.
        var shrapnel = new ShrapnelAsset
        {
            Id = new AssetId(shrapnelAssetId),
            Name = "SHRP_SELF_ID",
        };
        shrapnel.Physical.ShrapnelId = new AssetId(shrapnelPrefixSelfId);

        PropertyInfo shrapnelSelfIdProp = typeof(EvilHop.Assets.Physical.IShrapnelAsset).GetProperty(
            nameof(EvilHop.Assets.Physical.IShrapnelAsset.ShrapnelId))!;
        Assert.True(EvilHopReferenceTraversal.ShouldSkipProperty(shrapnel.Physical, shrapnelSelfIdProp));

        AssetHost shrapnelHost = AssetHost.FromEvilHop(shrapnel, GameVersion.Incredibles, Platform.GameCube);

        Assert.False(shrapnelHost.HasReference(shrapnelPrefixSelfId));
        Assert.DoesNotContain(shrapnelPrefixSelfId, shrapnelHost.GetHierarchy());
        Assert.False(shrapnelHost.ReplaceReferences(shrapnelPrefixSelfId, replacementShrapnelId));
        Assert.Equal(shrapnelPrefixSelfId, shrapnel.Physical.ShrapnelId.Value);

        var shrapnelWarnings = new List<string>();
        verifyService.VerifyAsset(shrapnel, shrapnelWarnings);
        Assert.Empty(shrapnelWarnings);
    }

    [Fact]
    public void MetadataResolver_CachesPerProviderVersion_InvalidatesOnOverrideChange_AndIsolatesRegistries()
    {
        var isolatedRegistry = new AssetMetadataRegistry(_ => { });
        long defaultVersionBefore = AssetMetadataRegistry.Default.Version;

        PropertyInfo targetRefProp = typeof(CustomOverrideSample).GetProperty(nameof(CustomOverrideSample.TargetRef))!;
        PropertyInfo attrReqProp = typeof(CustomOverrideSample).GetProperty(nameof(CustomOverrideSample.AttributeRequiredRef))!;
        PropertyInfo attrIgnVerProp = typeof(CustomOverrideSample).GetProperty(nameof(CustomOverrideSample.AttributeIgnoredVerificationRef))!;
        PropertyInfo attrIgnDispProp = typeof(CustomOverrideSample).GetProperty(nameof(CustomOverrideSample.AttributeIgnoredDisplayRef))!;

        // Fallback custom attributes work without overrides
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(typeof(CustomOverrideSample), null, attrReqProp, isolatedRegistry));
        Assert.True(AssetReferenceMetadataResolver.IgnoreVerification(typeof(CustomOverrideSample), null, attrIgnVerProp, isolatedRegistry));
        Assert.True(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(typeof(CustomOverrideSample), null, attrIgnDispProp, isolatedRegistry));

        // Register base interface override -> takes effect immediately
        isolatedRegistry.RegisterPropertyReferenceRules(
            typeof(ICustomOverrideBase),
            nameof(ICustomOverrideBase.TargetRef),
            isValidReferenceRequired: true,
            ignoreVerification: false,
            ignoreReferenceDisplay: false);

        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));
        Assert.False(AssetReferenceMetadataResolver.IgnoreVerification(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));
        Assert.False(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));

        // Derived interface override supersedes base interface override
        isolatedRegistry.RegisterPropertyReferenceRules(
            typeof(ICustomOverrideDerived),
            nameof(ICustomOverrideBase.TargetRef),
            isValidReferenceRequired: false,
            ignoreVerification: true);

        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));
        Assert.True(AssetReferenceMetadataResolver.IgnoreVerification(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));
        Assert.False(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));

        // Concrete class override supersedes interface overrides and overrides fallback attribute
        isolatedRegistry.RegisterPropertyReferenceRules(
            typeof(CustomOverrideSample),
            nameof(CustomOverrideSample.TargetRef),
            isValidReferenceRequired: true,
            ignoreReferenceDisplay: true);
        isolatedRegistry.RegisterPropertyReferenceRules(
            typeof(CustomOverrideSample),
            nameof(CustomOverrideSample.AttributeRequiredRef),
            isValidReferenceRequired: false);

        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));
        Assert.True(AssetReferenceMetadataResolver.IgnoreVerification(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));
        Assert.True(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(typeof(CustomOverrideSample), null, targetRefProp, isolatedRegistry));
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(typeof(CustomOverrideSample), null, attrReqProp, isolatedRegistry));

        // Default registry remains untouched and unpolluted
        Assert.Equal(defaultVersionBefore, AssetMetadataRegistry.Default.Version);
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(typeof(CustomOverrideSample), null, targetRefProp, AssetMetadataRegistry.Default));
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(typeof(CustomOverrideSample), null, attrReqProp, AssetMetadataRegistry.Default));
    }

    [Fact]
    public async Task ConcurrentTraversalsAndMetadataLookups_AreThreadSafe()
    {
        const uint modelId = 0x63000001u;
        const uint surfaceId = 0x63000002u;
        const uint linkTargetA = 0x63000003u;
        const uint linkTargetB = 0x63000004u;

        AssetMetadataRegistration.EnsureRegistered();
        AssetHost[] hosts = CreateSyntheticPlatformHosts(32, modelId, surfaceId, linkTargetA, linkTargetB);
        var verificationService = new DefaultAssetVerificationService(
            new StubArchiveContext(modelId, surfaceId, linkTargetA, linkTargetB));

        var tasks = new Task[8];
        for (int t = 0; t < tasks.Length; t++)
        {
            tasks[t] = Task.Run(() =>
            {
                var warnings = new List<string>();
                for (int round = 0; round < 20; round++)
                {
                    for (int i = 0; i < hosts.Length; i++)
                    {
                        Assert.True(hosts[i].HasReference(modelId));
                        Assert.False(hosts[i].HasReference(0xDEADBEEFu));
                        Assert.Contains(linkTargetA, hosts[i].GetHierarchy());

                        warnings.Clear();
                        verificationService.VerifyAsset(hosts[i].EvilHopAsset, warnings);
                        Assert.Empty(warnings);
                    }
                }
            }, TestContext.Current.CancellationToken);
        }

        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }
}
