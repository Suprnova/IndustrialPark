using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using Xunit;
using IndustrialPark.AssetEditors;
using EvilLink = EvilHop.Assets.Link;
using IpAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public sealed class EvilHopReferenceTraversalCompiledPlanTests
{
    private sealed class StubWorkspaceHost(Archive archive) : IArchiveWorkspaceHost
    {
        public IEnumerable<Archive> OpenArchives => [archive];
        public Archive FindArchiveContainingAsset(uint assetID) => archive.ContainsAsset(assetID) ? archive : null;
        public Archive FindArchiveContainingAsset(IpAsset asset) => asset != null && archive.ContainsAsset(asset.assetID) ? archive : null;
        public void CloseAssetEditor(IpAsset asset) { }
        public void CloseAssetEditor(AssetHost host) { }
        public void RegisterArchiveSubscriptions(Archive a) { }
    }

    private sealed class CycleNode
    {
        public AssetId DirectRef { get; set; }
        public CycleNode Next { get; set; }
        public List<CycleNode> Children { get; } = [];
    }

    private struct RefStruct
    {
        public AssetId PrimaryId { get; set; }
        public AssetId? OptionalId { get; set; }
        public int NonRefNumber { get; set; }
    }

    private sealed class StructAndCollectionHost
    {
        public RefStruct NestedStruct { get; set; }
        public RefStruct? NullableStruct { get; set; }
        public List<RefStruct> StructList { get; set; } = [];
        public RefStruct[] StructArray { get; set; } = [];
        public Collection<RefStruct> StructCollection { get; } = [];
        public ImmutableArray<RefStruct> ImmutableStructs { get; set; }
        public ImmutableArray<RefStruct> DefaultImmutableStructs { get; set; }
        public ImmutableArray<RefStruct> ReadOnlyImmutableStructs { get; } =
            ImmutableArray.Create(new RefStruct { PrimaryId = new AssetId(0xAA000099u) });
        public ImmutableArray<AssetId> ImmutableAssetIds { get; set; }
        public ImmutableArray<AssetId> DefaultImmutableAssetIds { get; set; }
        public ImmutableArray<AssetId> ReadOnlyImmutableAssetIds { get; } =
            ImmutableArray.Create(new AssetId(0xAA000088u));
        public object DynamicBoxedRef { get; set; }
    }

    private sealed class DynamicMetadataSample
    {
        public AssetId AlwaysRef { get; set; }
        public uint DynamicUInt { get; set; }
        public uint? DynamicNullableUInt { get; set; }
    }

    private static (AssetHost[] Hosts, Dictionary<string, uint[]> ExpectedReferencesByType) CreateEightAssetTypeFixture()
    {
        const uint modelId = 0x71000001u;
        const uint surfaceId = 0x71000002u;
        const uint animListId = 0x71000003u;
        const uint linkTargetA = 0x71000004u;
        const uint linkTargetB = 0x71000005u;
        const uint groupItemA = 0x71000006u;
        const uint groupItemB = 0x71000007u;
        const uint scriptTarget = 0x71000008u;
        const uint pickupHash = 0x71000009u;

        var simp = new SimpleObjectAsset { Id = new AssetId(0x70000001u), Name = "SIMP_TEST" };
        ((IHasModel)simp).ModelId = new AssetId(modelId);
        ((IHasSurface)simp).SurfaceId = new AssetId(surfaceId);
        ((IHasAnimList)simp).AnimListId = new AssetId(animListId);
        simp.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetA) });

        var plat = new PlatformAsset { Id = new AssetId(0x70000002u), Name = "PLAT_TEST" };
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
        plat.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetB) });

        var trig = new TriggerAsset { Id = new AssetId(0x70000003u), Name = "TRIG_TEST" };
        trig.Physical.ModelId = new AssetId(modelId);
        trig.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetB) });

        var grup = new GroupAsset { Id = new AssetId(0x70000004u), Name = "GRUP_TEST" };
        grup.Items.Add(new AssetId(groupItemA));
        grup.Items.Add(new AssetId(groupItemB));
        grup.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetA) });

        var cntr = new CounterAsset { Id = new AssetId(0x70000005u), Name = "CNTR_TEST", InitialValue = 3 };
        cntr.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetA) });
        cntr.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetB) });

        var scrp = new ScriptAsset { Id = new AssetId(0x70000006u), Name = "SCRP_TEST" };
        scrp.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 0.5f,
            WidgetId = new AssetId(scriptTarget),
            Param = ImmutableArray.Create<Parameter>(
                new FloatParameter(1.0f),
                new FloatParameter(0.0f),
                new FloatParameter(0.0f),
                new FloatParameter(0.0f)),
        });
        scrp.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetA) });

        var timr = new TimerAsset { Id = new AssetId(0x70000007u), Name = "TIMR_TEST", Seconds = 5.0f };
        timr.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetB) });

        var pkup = new PickupAsset { Id = new AssetId(0x70000008u), Name = "PKUP_TEST", PickupHash = pickupHash };
        pkup.Physical.ModelId = new AssetId(modelId);
        pkup.Physical.SurfaceId = new AssetId(surfaceId);
        pkup.Links.Add(new EvilLink { DestinationAssetId = new AssetId(linkTargetA) });

        AssetHost[] hosts =
        [
            AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(trig, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(grup, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(cntr, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(scrp, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(timr, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(pkup, GameVersion.BFBB, Platform.GameCube),
        ];

        var expected = new Dictionary<string, uint[]>
        {
            ["SIMP_TEST"] = [modelId, surfaceId, animListId, linkTargetA],
            ["PLAT_TEST"] = [modelId, surfaceId, animListId, linkTargetA, linkTargetB],
            ["TRIG_TEST"] = [modelId, linkTargetB],
            ["GRUP_TEST"] = [groupItemA, groupItemB, linkTargetA],
            ["CNTR_TEST"] = [linkTargetA, linkTargetB],
            ["SCRP_TEST"] = [scriptTarget, linkTargetA],
            ["TIMR_TEST"] = [linkTargetB],
            ["PKUP_TEST"] = [modelId, surfaceId, linkTargetA],
        };

        return (hosts, expected);
    }

    [Fact]
    public void EightEvilHopAssetTypes_HasReference_GetHierarchy_CollectHierarchy_ReplaceReferences_AndReferenceIndex_Parity()
    {
        const uint missingId = 0xDEADBEEFu;
        const uint replacementBase = 0x72000000u;

        AssetMetadataRegistration.EnsureRegistered();
        (AssetHost[] hosts, Dictionary<string, uint[]> expectedByName) = CreateEightAssetTypeFixture();

        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "PARITY",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        archive.AddLayer(LayerType.Default);

        var unionFromGetHierarchy = new HashSet<uint>();

        foreach (AssetHost host in hosts)
        {
            archive.AddNewAssetHost(host, 0);

            List<uint> hierarchy = host.GetHierarchy();
            var collected = new HashSet<uint>();
            host.CollectHierarchy(collected);

            // Exact set parity between GetHierarchy() and CollectHierarchy(HashSet<uint>)
            Assert.Equal(hierarchy.Count, collected.Count);
            Assert.True(collected.SetEquals(hierarchy), $"CollectHierarchy mismatch for {host.AssetName}");

            foreach (uint id in hierarchy)
                unionFromGetHierarchy.Add(id);

            // Every expected reference must be found by both HasReference and GetHierarchy
            foreach (uint expectedRef in expectedByName[host.AssetName])
            {
                Assert.True(host.HasReference(expectedRef), $"{host.AssetName} missing HasReference(0x{expectedRef:X8})");
                Assert.Contains(expectedRef, collected);
            }

            // Missing reference must return false
            Assert.False(host.HasReference(missingId), $"{host.AssetName} unexpectedly matched missing ID");
            Assert.False(host.ReplaceReferences(missingId, replacementBase + 0xFFu));
        }

        // OpenArchiveReferenceIndex.Build must match union of GetHierarchy across all 8 asset types
        var index = OpenArchiveReferenceIndex.Build(new StubWorkspaceHost(archive));
        foreach (uint expectedId in unionFromGetHierarchy)
            Assert.True(index.HasReference(expectedId), $"OpenArchiveReferenceIndex missing 0x{expectedId:X8}");
        Assert.False(index.HasReference(missingId));

        // ReplaceReferences on each expected reference and verify mutation
        uint nextReplacement = replacementBase + 1u;
        foreach (AssetHost host in hosts)
        {
            foreach (uint oldRef in expectedByName[host.AssetName])
            {
                uint newRef = nextReplacement++;
                Assert.True(host.ReplaceReferences(oldRef, newRef), $"ReplaceReferences failed on {host.AssetName} for 0x{oldRef:X8}");
                Assert.False(host.HasReference(oldRef), $"{host.AssetName} still references old ID 0x{oldRef:X8}");
                Assert.True(host.HasReference(newRef), $"{host.AssetName} missing replaced ID 0x{newRef:X8}");
            }
        }
    }

    [Fact]
    public void CyclicReferenceGraphs_TerminateAndPreserveTraversalAndReplacementSemantics()
    {
        const uint idA = 0x81000001u;
        const uint idB = 0x81000002u;
        const uint idReplaced = 0x81000099u;
        const uint missingId = 0x8100FFFFu;

        AssetMetadataRegistration.EnsureRegistered();

        var nodeA = new CycleNode { DirectRef = new AssetId(idA) };
        var nodeB = new CycleNode { DirectRef = new AssetId(idB), Next = nodeA };
        nodeA.Next = nodeB;
        nodeA.Children.Add(nodeA); // self-cycle in collection
        nodeA.Children.Add(nodeB);
        nodeB.Children.Add(nodeA);

        HashSet<EvilHopReferenceTraversal.VisitKey> visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            Assert.True(EvilHopReferenceTraversal.HasReference(nodeA, idA, visited));
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }

        visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            Assert.True(EvilHopReferenceTraversal.HasReference(nodeA, idB, visited));
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }

        visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            Assert.False(EvilHopReferenceTraversal.HasReference(nodeA, missingId, visited));
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }

        var hierarchy = new List<uint>();
        HashSet<uint> seenIds = EvilHopReferenceTraversal.RentSeenIdsSet();
        visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            EvilHopReferenceTraversal.CollectHierarchy(nodeA, hierarchy, seenIds, visited);
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
            EvilHopReferenceTraversal.ReturnSeenIdsSet(seenIds);
        }

        Assert.Equal([idA, idB], hierarchy);

        visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            Assert.True(EvilHopReferenceTraversal.ReplaceReferences(nodeA, idB, idReplaced, visited));
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }

        Assert.Equal(idReplaced, nodeB.DirectRef.Value);
        Assert.Equal(idA, nodeA.DirectRef.Value);
    }

    [Fact]
    public void ValueTypeStructs_AndImmutableArrayElements_TraverseAndWriteBackCorrectly()
    {
        const uint oldId = 0x91000001u;
        const uint newId = 0x91000002u;
        const uint keepId = 0x91000003u;
        const uint readOnlyStructId = 0xAA000099u;
        const uint readOnlyAssetId = 0xAA000088u;

        AssetMetadataRegistration.EnsureRegistered();

        var host = new StructAndCollectionHost
        {
            NestedStruct = new RefStruct { PrimaryId = new AssetId(oldId), OptionalId = new AssetId(oldId), NonRefNumber = 7 },
            NullableStruct = new RefStruct { PrimaryId = new AssetId(keepId), OptionalId = new AssetId(oldId), NonRefNumber = 9 },
            StructList =
            [
                new RefStruct { PrimaryId = new AssetId(oldId), NonRefNumber = 1 },
                new RefStruct { PrimaryId = new AssetId(keepId), NonRefNumber = 2 },
            ],
            StructArray =
            [
                new RefStruct { PrimaryId = new AssetId(keepId), OptionalId = new AssetId(oldId), NonRefNumber = 3 },
            ],
            ImmutableStructs = ImmutableArray.Create(
                new RefStruct { PrimaryId = new AssetId(keepId), NonRefNumber = 10 },
                new RefStruct { PrimaryId = new AssetId(oldId), OptionalId = new AssetId(oldId), NonRefNumber = 20 }),
            DefaultImmutableStructs = default,
            ImmutableAssetIds = ImmutableArray.Create(new AssetId(keepId), new AssetId(oldId), new AssetId(oldId)),
            DefaultImmutableAssetIds = default,
            DynamicBoxedRef = new AssetId(oldId),
        };
        host.StructCollection.Add(new RefStruct { PrimaryId = new AssetId(oldId), NonRefNumber = 4 });

        // CollectHierarchy must find oldId, keepId, and read-only ImmutableArray IDs without throwing on default ImmutableArrays
        var hierarchy = new List<uint>();
        HashSet<uint> seenIds = EvilHopReferenceTraversal.RentSeenIdsSet();
        HashSet<EvilHopReferenceTraversal.VisitKey> visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            EvilHopReferenceTraversal.CollectHierarchy(host, hierarchy, seenIds, visited);
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
            EvilHopReferenceTraversal.ReturnSeenIdsSet(seenIds);
        }

        Assert.Contains(oldId, hierarchy);
        Assert.Contains(keepId, hierarchy);
        Assert.Contains(readOnlyStructId, hierarchy);
        Assert.Contains(readOnlyAssetId, hierarchy);

        // ReplaceReferences must write back every mutable struct, collection, ImmutableArray, and boxed AssetId
        visited = EvilHopReferenceTraversal.RentVisitedSet();
        bool replaced;
        try
        {
            replaced = EvilHopReferenceTraversal.ReplaceReferences(host, oldId, newId, visited);
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }

        Assert.True(replaced);
        Assert.Equal(newId, host.NestedStruct.PrimaryId.Value);
        Assert.Equal(newId, host.NestedStruct.OptionalId!.Value.Value);
        Assert.Equal(7, host.NestedStruct.NonRefNumber);

        Assert.Equal(keepId, host.NullableStruct!.Value.PrimaryId.Value);
        Assert.Equal(newId, host.NullableStruct.Value.OptionalId!.Value.Value);
        Assert.Equal(9, host.NullableStruct.Value.NonRefNumber);

        Assert.Equal(newId, host.StructList[0].PrimaryId.Value);
        Assert.Equal(keepId, host.StructList[1].PrimaryId.Value);

        Assert.Equal(keepId, host.StructArray[0].PrimaryId.Value);
        Assert.Equal(newId, host.StructArray[0].OptionalId!.Value.Value);

        Assert.Equal(newId, host.StructCollection[0].PrimaryId.Value);

        Assert.Equal(keepId, host.ImmutableStructs[0].PrimaryId.Value);
        Assert.Equal(newId, host.ImmutableStructs[1].PrimaryId.Value);
        Assert.Equal(newId, host.ImmutableStructs[1].OptionalId!.Value.Value);
        Assert.Equal(20, host.ImmutableStructs[1].NonRefNumber);
        Assert.True(host.DefaultImmutableStructs.IsDefault);

        Assert.Equal(keepId, host.ImmutableAssetIds[0].Value);
        Assert.Equal(newId, host.ImmutableAssetIds[1].Value);
        Assert.Equal(newId, host.ImmutableAssetIds[2].Value);
        Assert.True(host.DefaultImmutableAssetIds.IsDefault);

        Assert.Equal(new AssetId(newId), host.DynamicBoxedRef);

        // Non-matching ImmutableArray replacement must not allocate/replace unnecessarily
        ImmutableArray<RefStruct> structsBefore = host.ImmutableStructs;
        ImmutableArray<AssetId> idsBefore = host.ImmutableAssetIds;
        visited = EvilHopReferenceTraversal.RentVisitedSet();
        bool missReplaced;
        try
        {
            missReplaced = EvilHopReferenceTraversal.ReplaceReferences(host, 0xDEADBEEFu, newId, visited);
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }

        Assert.False(missReplaced);
        Assert.Equal(structsBefore, host.ImmutableStructs);
        Assert.Equal(idsBefore, host.ImmutableAssetIds);

        // Read-only ImmutableArray<AssetId> property cannot be overwritten
        visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            Assert.False(EvilHopReferenceTraversal.ReplaceReferences(host, readOnlyAssetId, newId, visited));
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }
        Assert.Equal(readOnlyAssetId, host.ReadOnlyImmutableAssetIds[0].Value);
    }

    [Fact]
    public void DynamicMetadataOverrides_InvalidateCompiledPlans_WithoutRecompilingExistingAccessors()
    {
        const uint alwaysRefId = 0x92000001u;
        const uint dynamicUIntId = 0x92000002u;
        const uint dynamicNullableId = 0x92000003u;
        const uint replacedUIntId = 0x92000012u;
        const uint replacedNullableId = 0x92000013u;

        AssetMetadataRegistration.EnsureRegistered();

        var sample = new DynamicMetadataSample
        {
            AlwaysRef = new AssetId(alwaysRefId),
            DynamicUInt = dynamicUIntId,
            DynamicNullableUInt = dynamicNullableId,
        };

        // Before override: only AlwaysRef is recognized as a reference
        EvilHopReferenceTraversal.TypeTraversalPlan planBefore =
            EvilHopReferenceTraversal.GetTraversalPlan(typeof(DynamicMetadataSample), null);
        Delegate alwaysRefGetterBefore = planBefore.Steps[0].Getter;

        HashSet<EvilHopReferenceTraversal.VisitKey> visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            Assert.True(EvilHopReferenceTraversal.HasReference(sample, alwaysRefId, visited));
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }

        visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            Assert.False(EvilHopReferenceTraversal.HasReference(sample, dynamicUIntId, visited));
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }

        try
        {
            AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
                typeof(DynamicMetadataSample),
                nameof(DynamicMetadataSample.DynamicUInt),
                isAssetReference: true);
            AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
                typeof(DynamicMetadataSample),
                nameof(DynamicMetadataSample.DynamicNullableUInt),
                isAssetReference: true);

            EvilHopReferenceTraversal.TypeTraversalPlan planAfter =
                EvilHopReferenceTraversal.GetTraversalPlan(typeof(DynamicMetadataSample), null);

            Assert.NotSame(planBefore, planAfter);
            Assert.Equal(3, planAfter.Steps.Length);

            // Compiled accessor delegate for AlwaysRef must be reused across metadata invalidations
            Assert.Same(alwaysRefGetterBefore, planAfter.Steps[0].Getter);

            visited = EvilHopReferenceTraversal.RentVisitedSet();
            try
            {
                Assert.True(EvilHopReferenceTraversal.HasReference(sample, dynamicUIntId, visited));
            }
            finally
            {
                EvilHopReferenceTraversal.ReturnVisitedSet(visited);
            }

            visited = EvilHopReferenceTraversal.RentVisitedSet();
            try
            {
                Assert.True(EvilHopReferenceTraversal.HasReference(sample, dynamicNullableId, visited));
            }
            finally
            {
                EvilHopReferenceTraversal.ReturnVisitedSet(visited);
            }

            visited = EvilHopReferenceTraversal.RentVisitedSet();
            try
            {
                Assert.True(EvilHopReferenceTraversal.ReplaceReferences(sample, dynamicUIntId, replacedUIntId, visited));
            }
            finally
            {
                EvilHopReferenceTraversal.ReturnVisitedSet(visited);
            }

            visited = EvilHopReferenceTraversal.RentVisitedSet();
            try
            {
                Assert.True(EvilHopReferenceTraversal.ReplaceReferences(sample, dynamicNullableId, replacedNullableId, visited));
            }
            finally
            {
                EvilHopReferenceTraversal.ReturnVisitedSet(visited);
            }

            Assert.Equal(replacedUIntId, sample.DynamicUInt);
            Assert.Equal(replacedNullableId, sample.DynamicNullableUInt);
        }
        finally
        {
            AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
                typeof(DynamicMetadataSample),
                nameof(DynamicMetadataSample.DynamicUInt),
                isAssetReference: false);
            AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
                typeof(DynamicMetadataSample),
                nameof(DynamicMetadataSample.DynamicNullableUInt),
                isAssetReference: false);
        }

        // After restoring override to false, traversal must stop treating them as references
        visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            Assert.False(EvilHopReferenceTraversal.HasReference(sample, replacedUIntId, visited));
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }
    }

    [Fact]
    public void PooledSets_DiscardOversizedCapacity_AndReuseNormalCapacity()
    {
        HashSet<uint> normalSet = EvilHopReferenceTraversal.RentSeenIdsSet();
        normalSet.Add(1u);
        EvilHopReferenceTraversal.ReturnSeenIdsSet(normalSet);

        HashSet<uint> reusedSet = EvilHopReferenceTraversal.RentSeenIdsSet();
        Assert.Same(normalSet, reusedSet);
        Assert.Empty(reusedSet);

        // Grow beyond MaxRetainedSetCapacity (1024)
        for (uint i = 0; i < 2000; i++)
            reusedSet.Add(i);
        EvilHopReferenceTraversal.ReturnSeenIdsSet(reusedSet);

        HashSet<uint> freshSet = EvilHopReferenceTraversal.RentSeenIdsSet();
        Assert.NotSame(reusedSet, freshSet);
        EvilHopReferenceTraversal.ReturnSeenIdsSet(freshSet);

        HashSet<EvilHopReferenceTraversal.VisitKey> visitedSet = EvilHopReferenceTraversal.RentVisitedSet();
        for (int i = 0; i < 2000; i++)
            visitedSet.Add(new EvilHopReferenceTraversal.VisitKey(new object(), null));
        EvilHopReferenceTraversal.ReturnVisitedSet(visitedSet);

        HashSet<EvilHopReferenceTraversal.VisitKey> freshVisited = EvilHopReferenceTraversal.RentVisitedSet();
        Assert.NotSame(visitedSet, freshVisited);
        EvilHopReferenceTraversal.ReturnVisitedSet(freshVisited);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void SteadyStateAllocations_StayWithinTightCeilings_AcrossAllEightAssetTypes()
    {
        const int hostCount = 200;
        const uint missingId = 0xDEADBEEFu;
        const uint linkTargetA = 0x71000004u;
        const uint linkTargetAlt = 0x72000004u;

        AssetMetadataRegistration.EnsureRegistered();
        (AssetHost[] template, _) = CreateEightAssetTypeFixture();

        var hosts = new AssetHost[hostCount];
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "ALLOC",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        archive.AddLayer(LayerType.Default);

        for (int i = 0; i < hostCount; i++)
        {
            (AssetHost[] batch, _) = CreateEightAssetTypeFixture();
            AssetHost host = batch[i % 8];
            host.AssetID = 0x75000000u + (uint)i;
            hosts[i] = host;
            archive.AddNewAssetHost(host, 0);
        }

        var workspace = new StubWorkspaceHost(archive);
        var sharedTarget = new HashSet<uint>();

        // Warmup all plans, pooled sets, and sharedTarget capacity
        sharedTarget.Clear();
        for (int i = 0; i < hosts.Length; i++)
        {
            _ = hosts[i].HasReference(missingId);
            _ = hosts[i].GetHierarchy();
            hosts[i].CollectHierarchy(sharedTarget);
            _ = hosts[i].ReplaceReferences(missingId, linkTargetAlt);
        }
        _ = OpenArchiveReferenceIndex.Build(workspace);

        long beforeHasRef = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < hosts.Length; i++)
            Assert.False(hosts[i].HasReference(missingId));
        long hasRefBytes = GC.GetAllocatedBytesForCurrentThread() - beforeHasRef;

        sharedTarget.Clear();
        long beforeCollect = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < hosts.Length; i++)
            hosts[i].CollectHierarchy(sharedTarget);
        long collectBytes = GC.GetAllocatedBytesForCurrentThread() - beforeCollect;

        long beforeReplaceMiss = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < hosts.Length; i++)
            Assert.False(hosts[i].ReplaceReferences(missingId, linkTargetAlt));
        long replaceMissBytes = GC.GetAllocatedBytesForCurrentThread() - beforeReplaceMiss;

        long beforeReplaceHit = GC.GetAllocatedBytesForCurrentThread();
        int hitCount = 0;
        for (int i = 0; i < hosts.Length; i++)
        {
            if (hosts[i].ReplaceReferences(linkTargetA, linkTargetAlt))
                hitCount++;
        }
        long replaceHitBytes = GC.GetAllocatedBytesForCurrentThread() - beforeReplaceHit;
        Assert.True(hitCount > 0);

        long beforeGetHierarchy = GC.GetAllocatedBytesForCurrentThread();
        int totalRefs = 0;
        for (int i = 0; i < hosts.Length; i++)
            totalRefs += hosts[i].GetHierarchy().Count;
        long getHierarchyBytes = GC.GetAllocatedBytesForCurrentThread() - beforeGetHierarchy;
        Assert.True(totalRefs > 0);

        long beforeIndex = GC.GetAllocatedBytesForCurrentThread();
        var index = OpenArchiveReferenceIndex.Build(workspace);
        long indexBytes = GC.GetAllocatedBytesForCurrentThread() - beforeIndex;
        Assert.True(index.HasReference(linkTargetAlt));

        // Deterministic allocation ceilings (no wall-clock timing assertions)
        Assert.Equal(0, hasRefBytes);
        Assert.Equal(0, collectBytes);
        Assert.Equal(0, replaceMissBytes);
        Assert.Equal(0, replaceHitBytes);
        Assert.True((double)getHierarchyBytes / hostCount < 256.0,
            $"GetHierarchy allocated {(double)getHierarchyBytes / hostCount:F1} B/host (expected < 256 B/host).");
        Assert.True(indexBytes < 4096,
            $"OpenArchiveReferenceIndex.Build allocated {indexBytes} B for {hostCount} hosts (expected < 4096 B).");
    }

    private sealed class RefClass
    {
        public AssetId TargetId { get; set; }
    }

    private sealed class AllStepKindsHost : IHasModel, IHasSurface, IHasAnimList
    {
        public AssetId ModelId { get; set; }
        public AssetId SurfaceId { get; set; }
        public AssetId AnimListId { get; set; }

        public AssetId DirectId { get; set; }
        public AssetId? NullableId { get; set; }
        public AssetId? NullNullableId { get; set; }

        public ImmutableArray<AssetId> ImmutableIds { get; set; }
        public AssetId[] IdArray { get; set; }
        public List<AssetId> IdList { get; set; }
        public IList<AssetId> MutableIdIList { get; set; }
        public IList<AssetId> ReadOnlyIdIList { get; set; }
        public IReadOnlyList<AssetId> IdIReadOnlyList { get; set; }

        public List<RefClass> ClassList { get; set; }
        public RefClass[] ClassArray { get; set; }
        public Collection<RefClass> ClassCollection { get; } = [];
        public IReadOnlyList<RefClass> ClassReadOnlyList { get; set; }
        public ImmutableArray<RefClass> ImmutableClasses { get; set; }

        public List<RefStruct> StructList { get; set; }
        public RefStruct[] StructArray { get; set; }
        public Collection<RefStruct> StructCollection { get; } = [];
        public IList<RefStruct> ReadOnlyStructIList { get; set; }
        public IReadOnlyList<RefStruct> StructReadOnlyList { get; set; }
        public ImmutableArray<RefStruct> ImmutableStructs { get; set; }

        public System.Collections.ArrayList DynamicArrayList { get; set; }
        public System.Collections.IEnumerable GeneralEnumerable { get; set; }

        public object BoxedAssetId { get; set; }
        public object BoxedImmutableAssetIds { get; set; }
        public RefStruct NestedStruct { get; set; }
        public CycleNode CycleRoot { get; set; }
    }

    private static IEnumerable<object> YieldDynamicObjects(params object[] items)
    {
        foreach (object item in items)
            yield return item;
    }

    private static AllStepKindsHost CreateAllStepKindsHost()
    {
        const uint id1 = 0x81000001u;
        const uint id2 = 0x81000002u;
        const uint id3 = 0x81000003u;
        const uint id4 = 0x81000004u;
        const uint untouched = 0x81000099u;

        var cycleA = new CycleNode { DirectRef = new AssetId(id1) };
        var cycleB = new CycleNode { DirectRef = new AssetId(id2), Next = cycleA };
        cycleA.Next = cycleB;
        cycleA.Children.Add(cycleB);
        cycleB.Children.Add(cycleA);

        var host = new AllStepKindsHost
        {
            ModelId = new AssetId(id1),
            SurfaceId = new AssetId(id2),
            AnimListId = new AssetId(id3),
            DirectId = new AssetId(id4),
            NullableId = new AssetId(id1),
            NullNullableId = null,
            ImmutableIds = [new AssetId(id1), new AssetId(untouched), new AssetId(id2), new AssetId(id3)],
            IdArray = [new AssetId(id2), new AssetId(untouched), new AssetId(id4)],
            IdList = [new AssetId(id3), new AssetId(id1)],
            MutableIdIList = new Collection<AssetId> { new AssetId(id1), new AssetId(id4) },
            ReadOnlyIdIList = new ReadOnlyCollection<AssetId>([new AssetId(id1), new AssetId(id2)]),
            IdIReadOnlyList = new ReadOnlyCollection<AssetId>([new AssetId(id3)]),
            ClassList = [new RefClass { TargetId = new AssetId(id1) }, new RefClass { TargetId = new AssetId(id2) }],
            ClassArray = [new RefClass { TargetId = new AssetId(id3) }],
            ClassReadOnlyList = new ReadOnlyCollection<RefClass>([new RefClass { TargetId = new AssetId(id4) }]),
            ImmutableClasses = [new RefClass { TargetId = new AssetId(id1) }],
            StructList = [new RefStruct { PrimaryId = new AssetId(id1), OptionalId = new AssetId(id2) }],
            StructArray = [new RefStruct { PrimaryId = new AssetId(id3), OptionalId = null }],
            ReadOnlyStructIList = new ReadOnlyCollection<RefStruct>([new RefStruct { PrimaryId = new AssetId(id1) }]),
            StructReadOnlyList = new ReadOnlyCollection<RefStruct>([new RefStruct { PrimaryId = new AssetId(id2) }]),
            ImmutableStructs = [new RefStruct { PrimaryId = new AssetId(id1) }, new RefStruct { PrimaryId = new AssetId(id4) }],
            DynamicArrayList = [new AssetId(id1), new RefClass { TargetId = new AssetId(id2) }, new RefStruct { PrimaryId = new AssetId(id3) }],
            GeneralEnumerable = YieldDynamicObjects(new RefClass { TargetId = new AssetId(id4) }, new AssetId(id1)),
            BoxedAssetId = new AssetId(id2),
            BoxedImmutableAssetIds = ImmutableArray.Create(new AssetId(id3), new AssetId(id4)),
            NestedStruct = new RefStruct { PrimaryId = new AssetId(id1), OptionalId = new AssetId(id3) },
            CycleRoot = cycleA,
        };
        host.ClassCollection.Add(new RefClass { TargetId = new AssetId(id2) });
        host.StructCollection.Add(new RefStruct { PrimaryId = new AssetId(id4) });
        return host;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BatchReplaceReferences_MatchesSequentialSingleIdReplacement_AcrossAllTraversalStepKinds(bool wrapAsReadOnlyDictionary)
    {
        AssetMetadataRegistration.EnsureRegistered();

        var rawMap = new Dictionary<uint, uint>
        {
            [0x81000001u] = 0x91000001u,
            [0x81000002u] = 0x91000002u,
            [0x81000003u] = 0x91000003u,
            [0x81000004u] = 0x91000004u,
        };
        IReadOnlyDictionary<uint, uint> map = wrapAsReadOnlyDictionary
            ? new ReadOnlyDictionary<uint, uint>(rawMap)
            : rawMap;

        AllStepKindsHost sequential = CreateAllStepKindsHost();
        AllStepKindsHost batched = CreateAllStepKindsHost();

        HashSet<EvilHopReferenceTraversal.VisitKey> visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            foreach ((uint oldId, uint newId) in rawMap)
            {
                visited.Clear();
                Assert.True(EvilHopReferenceTraversal.ReplaceReferences(sequential, oldId, newId, visited));
            }

            visited.Clear();
            Assert.True(EvilHopReferenceTraversal.ReplaceReferences(batched, map, visited));
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }

        Assert.Equal(sequential.ModelId, batched.ModelId);
        Assert.Equal(sequential.SurfaceId, batched.SurfaceId);
        Assert.Equal(sequential.AnimListId, batched.AnimListId);
        Assert.Equal(sequential.DirectId, batched.DirectId);
        Assert.Equal(sequential.NullableId, batched.NullableId);
        Assert.Equal(sequential.NullNullableId, batched.NullNullableId);
        Assert.Equal(sequential.ImmutableIds, batched.ImmutableIds);
        Assert.Equal(sequential.IdArray, batched.IdArray);
        Assert.Equal(sequential.IdList, batched.IdList);
        Assert.Equal(sequential.MutableIdIList, batched.MutableIdIList);
        // Read-only IList<AssetId> and IReadOnlyList<AssetId> must stay untouched without throwing.
        Assert.Equal([new AssetId(0x81000001u), new AssetId(0x81000002u)], batched.ReadOnlyIdIList);
        Assert.Equal([new AssetId(0x81000003u)], batched.IdIReadOnlyList);
        Assert.Equal(sequential.ClassList.Select(c => c.TargetId), batched.ClassList.Select(c => c.TargetId));
        Assert.Equal(sequential.ClassArray.Select(c => c.TargetId), batched.ClassArray.Select(c => c.TargetId));
        Assert.Equal(sequential.ClassCollection.Select(c => c.TargetId), batched.ClassCollection.Select(c => c.TargetId));
        Assert.Equal(sequential.ClassReadOnlyList.Select(c => c.TargetId), batched.ClassReadOnlyList.Select(c => c.TargetId));
        Assert.Equal(sequential.ImmutableClasses.Select(c => c.TargetId), batched.ImmutableClasses.Select(c => c.TargetId));
        Assert.Equal(sequential.StructList, batched.StructList);
        Assert.Equal(sequential.StructArray, batched.StructArray);
        Assert.Equal(sequential.StructCollection, batched.StructCollection);
        Assert.Equal(sequential.ReadOnlyStructIList, batched.ReadOnlyStructIList);
        Assert.Equal(sequential.StructReadOnlyList, batched.StructReadOnlyList);
        Assert.Equal(sequential.ImmutableStructs, batched.ImmutableStructs);
        Assert.Equal((AssetId)sequential.DynamicArrayList[0]!, (AssetId)batched.DynamicArrayList[0]!);
        Assert.Equal(((RefClass)sequential.DynamicArrayList[1]!).TargetId, ((RefClass)batched.DynamicArrayList[1]!).TargetId);
        Assert.Equal((RefStruct)sequential.DynamicArrayList[2]!, (RefStruct)batched.DynamicArrayList[2]!);
        Assert.Equal(
            sequential.GeneralEnumerable.OfType<RefClass>().Single().TargetId,
            batched.GeneralEnumerable.OfType<RefClass>().Single().TargetId);
        Assert.Equal((AssetId)sequential.BoxedAssetId, (AssetId)batched.BoxedAssetId);
        Assert.Equal((ImmutableArray<AssetId>)sequential.BoxedImmutableAssetIds, (ImmutableArray<AssetId>)batched.BoxedImmutableAssetIds);
        Assert.Equal(sequential.NestedStruct, batched.NestedStruct);
        Assert.Equal(sequential.CycleRoot.DirectRef, batched.CycleRoot.DirectRef);
        Assert.Equal(sequential.CycleRoot.Next.DirectRef, batched.CycleRoot.Next.DirectRef);
    }

    [Fact]
    public void BatchReplaceReferences_UsesSimultaneousSemantics_AndSkipsInvalidOrNoOpEntries()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const uint idA = 0x82000001u;
        const uint idB = 0x82000002u;
        const uint idC = 0x82000003u;

        // Swap: { A -> B, B -> A }
        var swapGroup = new GroupAsset { Id = new AssetId(0x82000010u), Name = "SWAP_GRUP" };
        swapGroup.Items.Add(new AssetId(idA));
        swapGroup.Items.Add(new AssetId(idB));
        swapGroup.Items.Add(AssetId.None);
        var swapHost = AssetHost.FromEvilHop(swapGroup, GameVersion.BFBB, Platform.GameCube);

        Assert.True(swapHost.ReplaceReferences(new Dictionary<uint, uint>
        {
            [idA] = idB,
            [idB] = idA,
            [0u] = 0x99999999u,
        }));
        Assert.Equal(idB, swapGroup.Items[0].Value);
        Assert.Equal(idA, swapGroup.Items[1].Value);
        Assert.Equal(0u, swapGroup.Items[2].Value);

        // Chain: { A -> B, B -> C } must map A->B and B->C simultaneously (not A->C).
        var chainGroup = new GroupAsset { Id = new AssetId(0x82000011u), Name = "CHAIN_GRUP" };
        chainGroup.Items.Add(new AssetId(idA));
        chainGroup.Items.Add(new AssetId(idB));
        var chainHost = AssetHost.FromEvilHop(chainGroup, GameVersion.BFBB, Platform.GameCube);

        Assert.True(chainHost.ReplaceReferences(new Dictionary<uint, uint>
        {
            [idA] = idB,
            [idB] = idC,
        }));
        Assert.Equal(idB, chainGroup.Items[0].Value);
        Assert.Equal(idC, chainGroup.Items[1].Value);

        // Null, empty, 0 -> X, and X -> X must return false and leave values unchanged.
        Assert.False(chainHost.ReplaceReferences(null));
        Assert.False(chainHost.ReplaceReferences(new Dictionary<uint, uint>()));
        Assert.False(chainHost.ReplaceReferences(new Dictionary<uint, uint>
        {
            [0u] = 0x99999999u,
            [idB] = idB,
            [idC] = idC,
        }));
        Assert.Equal(idB, chainGroup.Items[0].Value);
        Assert.Equal(idC, chainGroup.Items[1].Value);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void BatchReplaceReferences_SteadyStateAllocations_AreZeroForMutableFields_AndSingleCopyForImmutableArray()
    {
        const int hostCount = 128;
        const uint missingId = 0xDEADBEEFu;
        const uint linkTargetA = 0x71000004u;
        const uint linkTargetB = 0x71000005u;
        const uint linkTargetAltA = 0x72000004u;
        const uint linkTargetAltB = 0x72000005u;

        AssetMetadataRegistration.EnsureRegistered();

        var hosts = new AssetHost[hostCount];
        for (int i = 0; i < hostCount; i++)
        {
            (AssetHost[] batch, _) = CreateEightAssetTypeFixture();
            AssetHost host = batch[i % 8];
            host.AssetID = 0x76000000u + (uint)i;
            hosts[i] = host;
        }

        var missMap = new Dictionary<uint, uint> { [missingId] = linkTargetAltA };
        var hitMap = new Dictionary<uint, uint>
        {
            [linkTargetA] = linkTargetAltA,
            [linkTargetB] = linkTargetAltB,
        };
        var readOnlyHitMap = new ReadOnlyDictionary<uint, uint>(new Dictionary<uint, uint>
        {
            [linkTargetAltA] = linkTargetA,
            [linkTargetAltB] = linkTargetB,
        });

        // Warmup all compiled plans, generic instantiations, and pooled sets.
        for (int i = 0; i < hosts.Length; i++)
        {
            _ = hosts[i].ReplaceReferences(missMap);
            _ = hosts[i].ReplaceReferences(hitMap);
            _ = hosts[i].ReplaceReferences(readOnlyHitMap);
        }

        long beforeMiss = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < hosts.Length; i++)
            Assert.False(hosts[i].ReplaceReferences(missMap));
        long missBytes = GC.GetAllocatedBytesForCurrentThread() - beforeMiss;

        long beforeHit = GC.GetAllocatedBytesForCurrentThread();
        int hitCount = 0;
        for (int i = 0; i < hosts.Length; i++)
        {
            if (hosts[i].ReplaceReferences(hitMap))
                hitCount++;
        }
        long hitBytes = GC.GetAllocatedBytesForCurrentThread() - beforeHit;

        long beforeReadOnlyHit = GC.GetAllocatedBytesForCurrentThread();
        int readOnlyHitCount = 0;
        for (int i = 0; i < hosts.Length; i++)
        {
            if (hosts[i].ReplaceReferences(readOnlyHitMap))
                readOnlyHitCount++;
        }
        long readOnlyHitBytes = GC.GetAllocatedBytesForCurrentThread() - beforeReadOnlyHit;

        Assert.True(hitCount > 0);
        Assert.Equal(hitCount, readOnlyHitCount);
        Assert.Equal(0, missBytes);
        Assert.Equal(0, hitBytes);
        Assert.Equal(0, readOnlyHitBytes);

        // Single-copy allocation invariant for ImmutableArray<AssetId> when multiple distinct keys match.
        var taskBox = new TaskBoxDynamicAsset
        {
            Id = new AssetId(0x76100001u),
            Name = "EVIL_TASK_ALLOC",
            Stages =
            [
                new AssetId(0x83000001u),
                new AssetId(0x83000002u),
                new AssetId(0x83000003u),
                new AssetId(0x83000004u),
                new AssetId(0x83000005u),
                new AssetId(0x83000006u),
            ]
        };
        var taskHost = AssetHost.FromEvilHop(taskBox, GameVersion.BFBB, Platform.GameCube);
        var forwardStages = new Dictionary<uint, uint>
        {
            [0x83000001u] = 0x84000001u,
            [0x83000002u] = 0x84000002u,
            [0x83000003u] = 0x84000003u,
            [0x83000004u] = 0x84000004u,
            [0x83000005u] = 0x84000005u,
            [0x83000006u] = 0x84000006u,
        };
        var reverseStages = new Dictionary<uint, uint>
        {
            [0x84000001u] = 0x83000001u,
            [0x84000002u] = 0x83000002u,
            [0x84000003u] = 0x83000003u,
            [0x84000004u] = 0x83000004u,
            [0x84000005u] = 0x83000005u,
            [0x84000006u] = 0x83000006u,
        };

        // Warmup
        Assert.True(taskHost.ReplaceReferences(forwardStages));
        Assert.True(taskHost.ReplaceReferences(reverseStages));

        long beforeImmutable = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(taskHost.ReplaceReferences(forwardStages));
        long immutableBytes = GC.GetAllocatedBytesForCurrentThread() - beforeImmutable;

        // Exactly one AssetId[6] array allocation (24 bytes header + 6 * 4 bytes = 48 bytes; ceiling < 96 bytes proves single copy vs 6 copies).
        Assert.True(immutableBytes > 0 && immutableBytes <= 96,
            $"Expected a single AssetId[6] buffer allocation, got {immutableBytes} B.");
        Assert.Equal(0x84000001u, taskBox.Stages[0].Value);
        Assert.Equal(0x84000006u, taskBox.Stages[5].Value);
    }
}
