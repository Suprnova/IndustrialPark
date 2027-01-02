using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;
using EvilLink = EvilHop.Assets.Link;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public sealed class AssetVerificationPerformanceAndParityTests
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

    private struct CustomStructWithAssetId
    {
        public AssetId StructRef { get; set; }
        public int PlainNumber { get; set; }
    }

    private sealed class NestedNode
    {
        public AssetId NodeRef { get; set; }
        [ValidReferenceRequired]
        public AssetId RequiredNodeRef { get; set; }
    }

    private sealed class ThrowingPropertySample
    {
        public AssetId ThrowingRef => throw new InvalidOperationException("Simulated getter failure");
    }

    private sealed class ValueTypesAndCollectionsSample
    {
        public AssetID LegacyId { get; set; }
        public AssetID? NullableLegacyIdPresent { get; set; }
        public AssetID? NullableLegacyIdNull { get; set; }

        [ValidReferenceRequired]
        public AssetID RequiredZeroLegacyId { get; set; }

        public AssetId EvilHopId { get; set; }
        public AssetId? NullableEvilHopIdPresent { get; set; }
        public AssetId? NullableEvilHopIdNull { get; set; }

        [ValidReferenceRequired]
        public AssetId RequiredZeroEvilHopId { get; set; }

        public uint OrdinaryUInt32 { get; set; }
        public Rgba NoOpColorStruct { get; set; }
        public CustomStructWithAssetId StructWithRef { get; set; }
        public CustomStructWithAssetId? NullableStructWithRef { get; set; }

        public AssetID[] LegacyArray { get; set; }
        public List<AssetID> LegacyList { get; set; }
        public ImmutableArray<AssetID> LegacyImmutableArray { get; set; }
        public ImmutableArray<AssetID> DefaultLegacyImmutableArray { get; set; }
        public IEnumerable<AssetID> LegacyLazyEnumerable => YieldLegacyIds();

        public AssetId[] EvilHopArray { get; set; }
        public List<AssetId> EvilHopList { get; set; }
        public ImmutableArray<AssetId> EvilHopImmutableArray { get; set; }
        public ImmutableArray<AssetId> DefaultEvilHopImmutableArray { get; set; }
        public IEnumerable<AssetId> EvilHopLazyEnumerable => YieldEvilHopIds();

        public NestedNode[] NestedArray { get; set; }
        public List<NestedNode> NestedList { get; set; }
        public ImmutableArray<NestedNode> NestedImmutableArray { get; set; }
        public ImmutableArray<NestedNode> DefaultNestedImmutableArray { get; set; }
        public Collection<NestedNode> NestedCollection { get; set; }
        public IEnumerable NonGenericEnumerable => YieldMixedItems();

        public DynaSceneProperties NestedContainer { get; set; }

        [IgnoreVerification]
        public AssetId IgnoredId { get; set; }

        public uint LazyLegacyMissingId { get; set; }
        public uint LazyEvilHopMissingId { get; set; }
        public uint MixedNonGenericMissingId { get; set; }

        private IEnumerable<AssetID> YieldLegacyIds()
        {
            if (LazyLegacyMissingId != 0)
                yield return new AssetID(LazyLegacyMissingId);
        }

        private IEnumerable<AssetId> YieldEvilHopIds()
        {
            if (LazyEvilHopMissingId != 0)
                yield return new AssetId(LazyEvilHopMissingId);
        }

        private IEnumerable YieldMixedItems()
        {
            yield return null;
            if (MixedNonGenericMissingId != 0)
                yield return new AssetId(MixedNonGenericMissingId);
        }
    }

    private sealed class CyclicGraphNode
    {
        public AssetId RefId { get; set; }
        public CyclicGraphNode Self { get; set; }
        public CyclicGraphNode Peer { get; set; }
        public List<CyclicGraphNode> Children { get; } = [];
    }

    private sealed class DynamicOverrideSample
    {
        public uint RegisteredUIntRef { get; set; }
        public uint? RegisteredNullableUIntRef { get; set; }
        public AssetId DynamicTarget { get; set; }
    }

    private static object[] CreateMixedEvilHopAssets(
        int count,
        uint modelId,
        uint surfaceId,
        uint animListId,
        uint linkTargetA,
        uint linkTargetB,
        uint soundId0,
        uint cameraId,
        uint markerId,
        uint talkBoxId)
    {
        var assets = new object[count];
        for (int i = 0; i < count; i++)
        {
            uint baseId = 0x70000000u + (uint)i;
            switch (i % 6)
            {
                case 0:
                {
                    var plat = new PlatformAsset
                    {
                        Id = new AssetId(baseId),
                        Name = $"PLAT_{i:D4}",
                    };
                    plat.Physical.ModelId = new AssetId(modelId);
                    plat.Physical.SurfaceId = new AssetId(surfaceId);
                    plat.Physical.AnimListId = new AssetId(animListId);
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
                    assets[i] = plat;
                    break;
                }
                case 1:
                {
                    var simp = new SimpleObjectAsset
                    {
                        Id = new AssetId(baseId),
                        Name = $"SIMP_{i:D4}",
                    };
                    ((IHasModel)simp).ModelId = new AssetId(modelId);
                    ((IHasSurface)simp).SurfaceId = new AssetId(surfaceId);
                    ((IHasAnimList)simp).AnimListId = new AssetId(animListId);
                    simp.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetA) });
                    assets[i] = simp;
                    break;
                }
                case 2:
                {
                    var trigger = new TriggerAsset
                    {
                        Id = new AssetId(baseId),
                        Name = $"TRIG_{i:D4}",
                    };
                    trigger.Physical.ModelId = AssetId.None;
                    trigger.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetB) });
                    assets[i] = trigger;
                    break;
                }
                case 3:
                {
                    var rc = new RingControlDynamicAsset
                    {
                        Id = new AssetId(baseId),
                        Name = $"RING_{i:D4}",
                    };
                    rc.Physical.ModelForRings = new AssetId(modelId);
                    rc.Physical.Sounds = ImmutableArray.Create(
                        new AssetId(soundId0),
                        AssetId.None,
                        AssetId.None,
                        AssetId.None);
                    assets[i] = rc;
                    break;
                }
                case 4:
                {
                    assets[i] = new PortalAsset
                    {
                        Id = new AssetId(baseId),
                        Name = $"PORT_{i:D4}",
                        CameraId = new AssetId(cameraId),
                        MarkerId = new AssetId(markerId),
                        SceneId = "HB01",
                    };
                    break;
                }
                default:
                {
                    assets[i] = new TaskBoxDynamicAsset
                    {
                        Id = new AssetId(baseId),
                        Name = $"TBOX_{i:D4}",
                        TalkBoxId = new AssetId(talkBoxId),
                    };
                    break;
                }
            }
        }

        return assets;
    }

    [Fact]
    public void VerifyAsset_CoversValueTypesNullableTypesStructsCollectionsAndNestedContainers()
    {
        const uint existingId = 0x81000001u;
        const uint missingLegacy = 0x81000010u;
        const uint missingNullableLegacy = 0x81000011u;
        const uint missingEvilHop = 0x81000012u;
        const uint missingNullableEvilHop = 0x81000013u;
        const uint missingStructRef = 0x81000014u;
        const uint missingNullableStructRef = 0x81000015u;
        const uint missingLegacyArr = 0x81000016u;
        const uint missingLegacyList = 0x81000017u;
        const uint missingLegacyImm = 0x81000018u;
        const uint missingLegacyLazy = 0x81000019u;
        const uint missingEvilHopArr = 0x8100001Au;
        const uint missingEvilHopList = 0x8100001Bu;
        const uint missingEvilHopImm = 0x8100001Cu;
        const uint missingEvilHopLazy = 0x8100001Du;
        const uint missingNestedArr = 0x8100001Eu;
        const uint missingNestedList = 0x8100001Fu;
        const uint missingNestedImm = 0x81000020u;
        const uint missingNestedCol = 0x81000021u;
        const uint missingMixedNonGen = 0x81000022u;
        const uint missingNestedContainerRef = 0x81000023u;

        var sample = new ValueTypesAndCollectionsSample
        {
            LegacyId = missingLegacy,
            NullableLegacyIdPresent = missingNullableLegacy,
            NullableLegacyIdNull = null,
            RequiredZeroLegacyId = 0u,
            EvilHopId = new AssetId(missingEvilHop),
            NullableEvilHopIdPresent = new AssetId(missingNullableEvilHop),
            NullableEvilHopIdNull = null,
            RequiredZeroEvilHopId = AssetId.None,
            OrdinaryUInt32 = 0xDEAD0001u,
            NoOpColorStruct = new Rgba(10, 20, 30, 255),
            StructWithRef = new CustomStructWithAssetId { StructRef = new AssetId(missingStructRef), PlainNumber = 42 },
            NullableStructWithRef = new CustomStructWithAssetId { StructRef = new AssetId(missingNullableStructRef), PlainNumber = 7 },
            LegacyArray = [existingId, missingLegacyArr],
            LegacyList = [missingLegacyList],
            LegacyImmutableArray = ImmutableArray.Create(new AssetID(missingLegacyImm)),
            DefaultLegacyImmutableArray = default,
            LazyLegacyMissingId = missingLegacyLazy,
            EvilHopArray = [new AssetId(existingId), new AssetId(missingEvilHopArr)],
            EvilHopList = [new AssetId(missingEvilHopList)],
            EvilHopImmutableArray = ImmutableArray.Create(new AssetId(missingEvilHopImm)),
            DefaultEvilHopImmutableArray = default,
            LazyEvilHopMissingId = missingEvilHopLazy,
            NestedArray = [null, new NestedNode { NodeRef = new AssetId(missingNestedArr), RequiredNodeRef = new AssetId(existingId) }],
            NestedList = [new NestedNode { NodeRef = new AssetId(missingNestedList), RequiredNodeRef = AssetId.None }],
            NestedImmutableArray = ImmutableArray.Create(new NestedNode { NodeRef = new AssetId(missingNestedImm), RequiredNodeRef = new AssetId(existingId) }),
            DefaultNestedImmutableArray = default,
            NestedCollection = [new NestedNode { NodeRef = new AssetId(missingNestedCol), RequiredNodeRef = new AssetId(existingId) }],
            MixedNonGenericMissingId = missingMixedNonGen,
            NestedContainer = new DynaSceneProperties("SAMPLE_CNTR") { Links = [new IndustrialPark.Assets.Link(GameVersion.BFBB) { TargetAsset = missingNestedContainerRef }] },
            IgnoredId = new AssetId(0xDEAD9999u),
        };

        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));
        var warnings = new List<string>();
        service.VerifyAsset(sample, warnings);

        Assert.Contains(warnings, w => w.Contains($"0x{missingLegacy:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.LegacyId)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingNullableLegacy:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.NullableLegacyIdPresent)));
        Assert.Contains(warnings, w => w == $"{nameof(ValueTypesAndCollectionsSample.RequiredZeroLegacyId)} is 0");
        Assert.Contains(warnings, w => w.Contains($"0x{missingEvilHop:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.EvilHopId)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingNullableEvilHop:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.NullableEvilHopIdPresent)));
        Assert.Contains(warnings, w => w == $"{nameof(ValueTypesAndCollectionsSample.RequiredZeroEvilHopId)} is 0");
        Assert.Contains(warnings, w => w.Contains($"0x{missingStructRef:X8}") && w.Contains(nameof(CustomStructWithAssetId.StructRef)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingNullableStructRef:X8}") && w.Contains(nameof(CustomStructWithAssetId.StructRef)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingLegacyArr:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.LegacyArray)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingLegacyList:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.LegacyList)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingLegacyImm:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.LegacyImmutableArray)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingLegacyLazy:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.LegacyLazyEnumerable)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingEvilHopArr:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.EvilHopArray)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingEvilHopList:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.EvilHopList)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingEvilHopImm:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.EvilHopImmutableArray)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingEvilHopLazy:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.EvilHopLazyEnumerable)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingNestedArr:X8}") && w.Contains(nameof(NestedNode.NodeRef)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingNestedList:X8}") && w.Contains(nameof(NestedNode.NodeRef)));
        Assert.Contains(warnings, w => w == $"{nameof(NestedNode.RequiredNodeRef)} is 0");
        Assert.Contains(warnings, w => w.Contains($"0x{missingNestedImm:X8}") && w.Contains(nameof(NestedNode.NodeRef)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingNestedCol:X8}") && w.Contains(nameof(NestedNode.NodeRef)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingMixedNonGen:X8}") && w.Contains(nameof(ValueTypesAndCollectionsSample.NonGenericEnumerable)));
        Assert.Contains(warnings, w => w.Contains($"0x{missingNestedContainerRef:X8}"));

        Assert.DoesNotContain(warnings, w => w.Contains("0xDEAD0001"));
        Assert.DoesNotContain(warnings, w => w.Contains("0xDEAD9999"));
        Assert.DoesNotContain(warnings, w => w.Contains($"0x{existingId:X8}"));
    }

    [Fact]
    public void VerifyAsset_ReusesVisitedSetSafelyAcrossRepeatedCallsCyclesAndExceptions()
    {
        var nodeA = new CyclicGraphNode { RefId = new AssetId(0x82000001u) };
        var nodeB = new CyclicGraphNode { RefId = new AssetId(0x82000002u) };
        nodeA.Self = nodeA;
        nodeA.Peer = nodeB;
        nodeB.Peer = nodeA;
        nodeA.Children.Add(nodeA);
        nodeA.Children.Add(nodeB);

        var service = new DefaultAssetVerificationService(new StubArchiveContext());

        // First pass
        var pass1 = new List<string>();
        service.VerifyAsset(nodeA, pass1);
        Assert.Equal(2, pass1.Count);

        // Exception during a call must still clear and restore thread-local visited state
        var failing = new ThrowingPropertySample();
        Assert.Throws<InvalidOperationException>(() => service.VerifyAsset(failing, new List<string>()));

        // Subsequent pass on the exact same cyclic object graph must produce identical warnings (visited set was cleared)
        var pass2 = new List<string>();
        service.VerifyAsset(nodeA, pass2);
        Assert.Equal(pass1, pass2);
    }

    [Fact]
    public void VerifyAsset_InvalidatesCachedPlanWhenMetadataOverridesChange()
    {
        const uint missingUInt = 0x83000010u;
        const uint missingNullableUInt = 0x83000011u;

        var sample = new DynamicOverrideSample
        {
            RegisteredUIntRef = missingUInt,
            RegisteredNullableUIntRef = missingNullableUInt,
            DynamicTarget = AssetId.None,
        };

        var service = new DefaultAssetVerificationService(new StubArchiveContext());

        // Before overrides: ordinary uints are ignored and DynamicTarget == 0 is optional.
        var beforeWarnings = new List<string>();
        service.VerifyAsset(sample, beforeWarnings);
        Assert.Empty(beforeWarnings);

        // Register overrides on private test-only type -> bumps AssetMetadataRegistry.Default.Version.
        AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
            typeof(DynamicOverrideSample),
            nameof(DynamicOverrideSample.RegisteredUIntRef),
            isAssetReference: true);
        AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
            typeof(DynamicOverrideSample),
            nameof(DynamicOverrideSample.RegisteredNullableUIntRef),
            isAssetReference: true);
        AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
            typeof(DynamicOverrideSample),
            nameof(DynamicOverrideSample.DynamicTarget),
            isValidReferenceRequired: true);

        var afterWarnings = new List<string>();
        service.VerifyAsset(sample, afterWarnings);

        Assert.Equal(3, afterWarnings.Count);
        Assert.Contains(afterWarnings, w => w.Contains($"0x{missingUInt:X8}") && w.Contains(nameof(DynamicOverrideSample.RegisteredUIntRef)));
        Assert.Contains(afterWarnings, w => w.Contains($"0x{missingNullableUInt:X8}") && w.Contains(nameof(DynamicOverrideSample.RegisteredNullableUIntRef)));
        Assert.Contains(afterWarnings, w => w == $"{nameof(DynamicOverrideSample.DynamicTarget)} is 0");
    }

    [Fact]
    public async Task VerifyAsset_ConcurrentMixedEvilHopVerification_IsThreadSafeAndDeterministic()
    {
        const uint modelId = 0x84000001u;
        const uint surfaceId = 0x84000002u;
        const uint animListId = 0x84000003u;
        const uint linkTargetA = 0x84000004u;
        const uint linkTargetB = 0x84000005u;
        const uint soundId0 = 0x84000006u;
        const uint cameraId = 0x84000007u;
        const uint markerId = 0x84000008u;
        const uint talkBoxId = 0x84000009u;

        AssetMetadataRegistration.EnsureRegistered();
        object[] assets = CreateMixedEvilHopAssets(
            120, modelId, surfaceId, animListId, linkTargetA, linkTargetB, soundId0, cameraId, markerId, talkBoxId);

        // Omit linkTargetB so we verify deterministic non-empty warning counts across threads too.
        var service = new DefaultAssetVerificationService(
            new StubArchiveContext(modelId, surfaceId, animListId, linkTargetA, soundId0, cameraId, markerId, talkBoxId));

        var baselineCounts = new int[assets.Length];
        var warnings = new List<string>();
        for (int i = 0; i < assets.Length; i++)
        {
            warnings.Clear();
            service.VerifyAsset(assets[i], warnings);
            baselineCounts[i] = warnings.Count;
        }

        var tasks = new Task[8];
        for (int t = 0; t < tasks.Length; t++)
        {
            tasks[t] = Task.Run(() =>
            {
                var localWarnings = new List<string>();
                for (int round = 0; round < 10; round++)
                {
                    for (int i = 0; i < assets.Length; i++)
                    {
                        localWarnings.Clear();
                        service.VerifyAsset(assets[i], localWarnings);
                        Assert.Equal(baselineCounts[i], localWarnings.Count);
                    }
                }
            }, TestContext.Current.CancellationToken);
        }

        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Benchmark_VerifyAsset_2000MixedEvilHopAssets_AllocatesNearZeroPerAsset()
    {
        const int assetCount = 2000;
        const int measuredPasses = 5;
        const uint modelId = 0x85000001u;
        const uint surfaceId = 0x85000002u;
        const uint animListId = 0x85000003u;
        const uint linkTargetA = 0x85000004u;
        const uint linkTargetB = 0x85000005u;
        const uint soundId0 = 0x85000006u;
        const uint cameraId = 0x85000007u;
        const uint markerId = 0x85000008u;
        const uint talkBoxId = 0x85000009u;

        AssetMetadataRegistration.EnsureRegistered();
        object[] assets = CreateMixedEvilHopAssets(
            assetCount, modelId, surfaceId, animListId, linkTargetA, linkTargetB, soundId0, cameraId, markerId, talkBoxId);
        var service = new DefaultAssetVerificationService(
            new StubArchiveContext(modelId, surfaceId, animListId, linkTargetA, linkTargetB, soundId0, cameraId, markerId, talkBoxId));

        var warnings = new List<string>();

        // Warm up caches, compiled expression delegates, reusable visited set, and JIT.
        for (int i = 0; i < assets.Length; i++)
        {
            warnings.Clear();
            service.VerifyAsset(assets[i], warnings);
        }

        var bytesSamples = new long[measuredPasses];
        var msSamples = new double[measuredPasses];
        int totalWarnings = 0;

        for (int pass = 0; pass < measuredPasses; pass++)
        {
            int passWarnings = 0;
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long beforeTicks = Stopwatch.GetTimestamp();

            for (int i = 0; i < assets.Length; i++)
            {
                warnings.Clear();
                service.VerifyAsset(assets[i], warnings);
                passWarnings += warnings.Count;
            }

            long afterTicks = Stopwatch.GetTimestamp();
            long afterBytes = GC.GetAllocatedBytesForCurrentThread();

            bytesSamples[pass] = afterBytes - beforeBytes;
            msSamples[pass] = (afterTicks - beforeTicks) * 1000.0 / Stopwatch.Frequency;
            totalWarnings = passWarnings;
        }

        Array.Sort(bytesSamples);
        Array.Sort(msSamples);
        long medianBytes = bytesSamples[measuredPasses / 2];
        double medianMs = msSamples[measuredPasses / 2];
        double bytesPerAsset = (double)medianBytes / assetCount;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"2000 mixed EvilHop assets VerifyAsset median: {medianMs:F2} ms / {medianBytes / 1024.0:F2} KB ({bytesPerAsset:F2} B/asset)");

        Assert.Equal(0, totalWarnings);
        // With visited-set reuse, metadata caching, and compiled non-boxing accessors,
        // verification of clean EvilHop assets should allocate ~0 B/asset (well below a 64 B/asset guard).
        Assert.True(
            bytesPerAsset < 64.0,
            $"VerifyAsset allocated {bytesPerAsset:F2} B/asset across {assetCount} mixed EvilHop assets (expected < 64 B/asset).");
    }
}
