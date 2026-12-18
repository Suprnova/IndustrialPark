using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class EvilHopEditorVerificationWarningTests
{
    private sealed class StubArchiveContext : IArchiveContext
    {
        private readonly HashSet<uint> _existingIds = new();

        public StubArchiveContext(params uint[] existingIds)
        {
            foreach (uint id in existingIds)
                _existingIds.Add(id);
        }

        public bool AssetExists(uint assetID) => _existingIds.Contains(assetID);
        public string GetAssetName(uint assetID) => $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out IndustrialPark.Archives.AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => _existingIds.Contains(assetID);
    }

    private sealed class EvilHopReferencePoco
    {
        public AssetId Optional { get; set; }

        [ValidReferenceRequired]
        public AssetId Required { get; set; }

        [IgnoreReferenceDisplay]
        public AssetId Ignored { get; set; } = new(0xCAFE0001u);

        [ValidReferenceRequired, IgnoreReferenceDisplay]
        public AssetId RequiredIgnored { get; set; }

        public int NonReference { get; set; } = 42;
    }

    private class EvilHopRequiredBase
    {
        [ValidReferenceRequired]
        public virtual AssetId Reference { get; set; }

        [ValidReferenceRequired]
        public AssetId InheritedRequired { get; set; }
    }

    private sealed class EvilHopOptionalOverride : EvilHopRequiredBase
    {
        public override AssetId Reference { get; set; }
    }

    [TypeConverter(typeof(ExpandableObjectConverter))]
    private sealed class NestedEvilHopPoco
    {
        public AssetId TargetId { get; set; }

        [ValidReferenceRequired]
        public AssetId RequiredTargetId { get; set; }
    }

    private sealed class OuterEvilHopPoco
    {
        public NestedEvilHopPoco Nested { get; set; } = new();
    }

    private sealed class SampleEditablePoco
    {
        public string Label { get; set; } = "default";
        public int Count { get; set; } = 7;
        public AssetId Target { get; set; } = new(0x11223344u);
    }

    private sealed class OptionalCtorPoco
    {
        public string Name { get; }

        public OptionalCtorPoco(string name = "optional-default")
        {
            Name = name;
        }
    }

    private sealed class VerificationPoco
    {
        public AssetId PresentEvilHopId { get; set; }
        public AssetId MissingEvilHopId { get; set; }
        public AssetId ZeroOptionalEvilHopId { get; set; }

        [ValidReferenceRequired]
        public AssetId ZeroRequiredEvilHopId { get; set; }

        [IgnoreVerification]
        public AssetId IgnoredMissingEvilHopId { get; set; } = new(0xBAD00001u);

        public AssetID MissingLegacyId { get; set; }

        public AssetId[] EvilHopArray { get; set; }
        public List<AssetId> EvilHopList { get; set; }

        [ValidReferenceRequired]
        public List<AssetID> RequiredLegacyList { get; set; }

        [IgnoreVerification]
        public AssetId[] IgnoredArray { get; set; } = [new AssetId(0xBAD00002u)];

        public NestedVerificationPoco Nested { get; set; }
        public List<NestedVerificationPoco> NestedList { get; set; }
        public AssetTEXT NestedContainer { get; set; }

        public string WriteOnly { set { } }
        public AssetId this[int index] => new((uint)(0xDEAD0000u + index));
    }

    private sealed class NestedVerificationPoco
    {
        public AssetId ChildRef { get; set; }

        [ValidReferenceRequired]
        public AssetId RequiredChildRef { get; set; }
    }

    private sealed class CyclicPoco
    {
        public AssetId RefId { get; set; }
        public CyclicPoco Self { get; set; }
        public CyclicPoco Peer { get; set; }
        public List<CyclicPoco> Children { get; set; } = new();
    }

    private static void WithArchiveContext(IArchiveContext context, Action action)
    {
        var previous = AssetServices.ArchiveContext;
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

    private static void WithWarningNotifier(Action<string> notifier, Action action)
    {
        var previous = AssetServices.WarningNotifier;
        try
        {
            AssetServices.WarningNotifier = notifier;
            action();
        }
        finally
        {
            AssetServices.WarningNotifier = previous;
        }
    }

    [Fact]
    public void AssetReferenceDisplay_IsMissing_SupportsUintAssetIdAndLegacyAssetID()
    {
        const uint presentId = 0x10000001u;
        const uint missingId = 0x20000002u;

        WithArchiveContext(new StubArchiveContext(presentId), () =>
        {
            // uint overload
            Assert.False(AssetReferenceDisplay.IsMissing(0u));
            Assert.False(AssetReferenceDisplay.IsMissing(presentId));
            Assert.True(AssetReferenceDisplay.IsMissing(missingId));

            // EvilHop.Common.AssetId overload
            Assert.False(AssetReferenceDisplay.IsMissing(AssetId.None));
            Assert.False(AssetReferenceDisplay.IsMissing(new AssetId(presentId)));
            Assert.True(AssetReferenceDisplay.IsMissing(new AssetId(missingId)));

            // Legacy AssetID overload compatibility
            Assert.False(AssetReferenceDisplay.IsMissing((AssetID)0u));
            Assert.False(AssetReferenceDisplay.IsMissing((AssetID)presentId));
            Assert.True(AssetReferenceDisplay.IsMissing((AssetID)missingId));
        });
    }

    [Fact]
    public void AssetReferencePropertyGrid_ResolveReferenceState_HandlesEvilHopAssetIdAndAttributes()
    {
        const uint presentId = 0x30000001u;
        const uint missingId = 0x30000002u;

        WithArchiveContext(new StubArchiveContext(presentId), () =>
        {
            var props = TypeDescriptor.GetProperties(typeof(EvilHopReferencePoco));

            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(props[nameof(EvilHopReferencePoco.Optional)], AssetId.None, null, null));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(props[nameof(EvilHopReferencePoco.Optional)], new AssetId(presentId), null, null));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                AssetReferencePropertyGrid.ResolveReferenceState(props[nameof(EvilHopReferencePoco.Optional)], new AssetId(missingId), null, null));

            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.RequiredZero,
                AssetReferencePropertyGrid.ResolveReferenceState(props[nameof(EvilHopReferencePoco.Required)], AssetId.None, null, null));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                AssetReferencePropertyGrid.ResolveReferenceState(props[nameof(EvilHopReferencePoco.Required)], new AssetId(missingId), null, null));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(props[nameof(EvilHopReferencePoco.Required)], new AssetId(presentId), null, null));

            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(props[nameof(EvilHopReferencePoco.Ignored)], new AssetId(missingId), null, null));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(props[nameof(EvilHopReferencePoco.RequiredIgnored)], AssetId.None, null, null));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(props[nameof(EvilHopReferencePoco.NonReference)], 42, null, null));

            // Overridden property does not inherit [ValidReferenceRequired]
            var overrideProps = TypeDescriptor.GetProperties(typeof(EvilHopOptionalOverride));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(overrideProps[nameof(EvilHopOptionalOverride.Reference)], AssetId.None, null, null));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                AssetReferencePropertyGrid.ResolveReferenceState(overrideProps[nameof(EvilHopOptionalOverride.Reference)], new AssetId(missingId), null, null));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.RequiredZero,
                AssetReferencePropertyGrid.ResolveReferenceState(overrideProps[nameof(EvilHopOptionalOverride.InheritedRequired)], AssetId.None, null, null));
        });
    }

    [Fact]
    public void AssetReferencePropertyGrid_ResolveReferenceState_HandlesMultiSelectionAndNestedEvilHopPaths()
    {
        const uint presentId = 0x40000001u;
        const uint missingId = 0x40000002u;

        WithArchiveContext(new StubArchiveContext(presentId), () =>
        {
            var props = TypeDescriptor.GetProperties(typeof(EvilHopReferencePoco));
            var requiredProp = props[nameof(EvilHopReferencePoco.Required)];
            var optionalProp = props[nameof(EvilHopReferencePoco.Optional)];

            var withMissing = new EvilHopReferencePoco { Required = new AssetId(missingId), Optional = new AssetId(missingId) };
            var withZero = new EvilHopReferencePoco { Required = AssetId.None, Optional = new AssetId(presentId) };
            var withPresent = new EvilHopReferencePoco { Required = new AssetId(presentId), Optional = new AssetId(presentId) };

            // RequiredZero takes priority over NotLoaded regardless of order
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.RequiredZero,
                AssetReferencePropertyGrid.ResolveReferenceState(requiredProp, null, [nameof(EvilHopReferencePoco.Required)], [withMissing, withZero]));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.RequiredZero,
                AssetReferencePropertyGrid.ResolveReferenceState(requiredProp, null, [nameof(EvilHopReferencePoco.Required)], [withZero, withMissing]));

            // Present + Missing => NotLoaded (also works with DynamicTypeDescriptor)
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                AssetReferencePropertyGrid.ResolveReferenceState(
                    optionalProp,
                    null,
                    [nameof(EvilHopReferencePoco.Optional)],
                    [DynamicTypeDescriptor.Create(withPresent), DynamicTypeDescriptor.Create(withMissing)]));

            // Nested POCO path traversal in multi-selection
            var nestedProps = TypeDescriptor.GetProperties(typeof(NestedEvilHopPoco));
            var outer1 = new OuterEvilHopPoco { Nested = new NestedEvilHopPoco { TargetId = new AssetId(presentId), RequiredTargetId = new AssetId(missingId) } };
            var outer2 = new OuterEvilHopPoco { Nested = new NestedEvilHopPoco { TargetId = new AssetId(missingId), RequiredTargetId = AssetId.None } };

            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                AssetReferencePropertyGrid.ResolveReferenceState(
                    nestedProps[nameof(NestedEvilHopPoco.TargetId)],
                    null,
                    [nameof(OuterEvilHopPoco.Nested), nameof(NestedEvilHopPoco.TargetId)],
                    [outer1, outer2]));

            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.RequiredZero,
                AssetReferencePropertyGrid.ResolveReferenceState(
                    nestedProps[nameof(NestedEvilHopPoco.RequiredTargetId)],
                    null,
                    [nameof(OuterEvilHopPoco.Nested), nameof(NestedEvilHopPoco.RequiredTargetId)],
                    [outer1, outer2]));
        });
    }

    [Fact]
    public void AssetPropertyCollectionEditor_Helpers_SupportEvilHopPocosAndAssetIdArrays()
    {
        // ResolveGameVersion handles GenericAssetDataContainer, DynamicTypeDescriptor, EvilHop POCOs, and null
        var legacy = new AssetCNTR("test_cntr");
        legacy.SetGame(GameVersion.Incredibles);
        Assert.Equal(GameVersion.Incredibles, AssetPropertyCollectionEditor.ResolveGameVersion(legacy));
        Assert.Equal(GameVersion.Incredibles, AssetPropertyCollectionEditor.ResolveGameVersion(DynamicTypeDescriptor.Create(legacy)));

        var evilHopPoco = new PortalAsset();
        Assert.Equal(default(GameVersion), AssetPropertyCollectionEditor.ResolveGameVersion(evilHopPoco));
        Assert.Equal(default(GameVersion), AssetPropertyCollectionEditor.ResolveGameVersion(DynamicTypeDescriptor.Create(evilHopPoco)));
        Assert.Equal(default(GameVersion), AssetPropertyCollectionEditor.ResolveGameVersion(null));

        // WrapForEditing and UnwrapEditedResult for EvilHop.Common.AssetId[]
        AssetId[] originalIds = [new AssetId(0x11111111u), new AssetId(0x22222222u)];
        Array wrappedEvilHop = AssetPropertyCollectionEditor.WrapForEditing(originalIds);
        var wrappedEvilHopTyped = Assert.IsType<AssetIdWrapper[]>(wrappedEvilHop);
        Assert.Equal(2, wrappedEvilHopTyped.Length);
        Assert.Equal((AssetID)0x11111111u, wrappedEvilHopTyped[0].Value);
        Assert.Equal((AssetID)0x22222222u, wrappedEvilHopTyped[1].Value);

        AssetIdWrapper[] editedWrappers = [new AssetIdWrapper(0x33333333u)];
        object unwrappedEvilHop = AssetPropertyCollectionEditor.UnwrapEditedResult(editedWrappers, typeof(AssetId), originalIds);
        var unwrappedEvilHopTyped = Assert.IsType<AssetId[]>(unwrappedEvilHop);
        Assert.Single(unwrappedEvilHopTyped);
        Assert.Equal(new AssetId(0x33333333u), unwrappedEvilHopTyped[0]);

        // WrapForEditing and UnwrapEditedResult for legacy AssetID[]
        AssetID[] originalLegacyIds = [0x44444444u];
        var wrappedLegacyTyped = Assert.IsType<AssetIdWrapper[]>(AssetPropertyCollectionEditor.WrapForEditing(originalLegacyIds));
        Assert.Single(wrappedLegacyTyped);
        Assert.Equal((AssetID)0x44444444u, wrappedLegacyTyped[0].Value);

        object unwrappedLegacy = AssetPropertyCollectionEditor.UnwrapEditedResult(editedWrappers, typeof(AssetID), originalLegacyIds);
        var unwrappedLegacyTyped = Assert.IsType<AssetID[]>(unwrappedLegacy);
        Assert.Single(unwrappedLegacyTyped);
        Assert.Equal((AssetID)0x33333333u, unwrappedLegacyTyped[0]);

        // Cancelled dialog (null result) returns original value unchanged
        Assert.Same(originalIds, AssetPropertyCollectionEditor.UnwrapEditedResult(null, typeof(AssetId), originalIds));

        // Non-ID POCO arrays pass through unchanged
        SampleEditablePoco[] pocoArray = [new SampleEditablePoco { Label = "item1" }];
        Assert.Same(pocoArray, AssetPropertyCollectionEditor.WrapForEditing(pocoArray));
        Assert.Same(pocoArray, AssetPropertyCollectionEditor.UnwrapEditedResult(pocoArray, typeof(SampleEditablePoco), pocoArray));
    }

    [Fact]
    public void CollectionEditor_Helpers_SupportEvilHopPocosAndPreserveLegacyBinaryCopyPaste()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // CreateDefaultItem for POCO class, optional-ctor POCO, and EvilHop AssetId struct
        var defaultPoco = Assert.IsType<SampleEditablePoco>(CollectionEditor.CreateDefaultItem(typeof(SampleEditablePoco), default));
        Assert.Equal("default", defaultPoco.Label);
        Assert.Equal(7, defaultPoco.Count);

        var optionalCtor = Assert.IsType<OptionalCtorPoco>(CollectionEditor.CreateDefaultItem(typeof(OptionalCtorPoco), default));
        Assert.Equal("optional-default", optionalCtor.Name);

        var defaultAssetId = Assert.IsType<AssetId>(CollectionEditor.CreateDefaultItem(typeof(AssetId), default));
        Assert.Equal(AssetId.None, defaultAssetId);

        // Wrap/Unwrap and BuildResultArray for POCO without casting to GenericAssetDataContainer
        var poco1 = new SampleEditablePoco { Label = "alpha", Count = 1, Target = new AssetId(0xAABBCCDDu) };
        var poco2 = new SampleEditablePoco { Label = "beta", Count = 2, Target = new AssetId(0x55667788u) };
        Assert.Same(poco1, CollectionEditor.WrapItemIfNeeded(poco1, isGenericAssetData: false));
        Assert.Same(poco1, CollectionEditor.UnwrapItemIfNeeded(poco1));
        Assert.Same(poco1, CollectionEditor.UnwrapItemIfNeeded(DynamicTypeDescriptor.Create(poco1)));

        var builtPocos = Assert.IsType<SampleEditablePoco[]>(CollectionEditor.BuildResultArray(typeof(SampleEditablePoco), [poco1, poco2]));
        Assert.Equal(2, builtPocos.Length);
        Assert.Same(poco1, builtPocos[0]);
        Assert.Same(poco2, builtPocos[1]);

        // JSON copy/paste round-trip for non-GenericAssetDataContainer POCOs
        string pocoJson = CollectionEditor.SerializeItemsForClipboard(typeof(SampleEditablePoco), [poco1, poco2]);
        List<object> pastedPocos = CollectionEditor.DeserializeItemsFromClipboard(typeof(SampleEditablePoco), default, pocoJson);
        Assert.Equal(2, pastedPocos.Count);
        var pasted1 = Assert.IsType<SampleEditablePoco>(pastedPocos[0]);
        var pasted2 = Assert.IsType<SampleEditablePoco>(pastedPocos[1]);
        Assert.Equal("alpha", pasted1.Label);
        Assert.Equal(1, pasted1.Count);
        Assert.Equal(new AssetId(0xAABBCCDDu), pasted1.Target);
        Assert.Equal("beta", pasted2.Label);
        Assert.Equal(2, pasted2.Count);
        Assert.Equal(new AssetId(0x55667788u), pasted2.Target);

        // Legacy GenericAssetDataContainer binary copy/paste round-trip preserved
        var wrapper1 = new AssetIdWrapper(0x12345678u);
        var wrapper2 = new AssetIdWrapper(0x9ABCDEF0u);
        object wrapped1 = CollectionEditor.WrapItemIfNeeded(wrapper1, isGenericAssetData: true);
        object wrapped2 = CollectionEditor.WrapItemIfNeeded(wrapper2, isGenericAssetData: true);
        string binaryJson = CollectionEditor.SerializeItemsForClipboard(typeof(AssetIdWrapper), [wrapped1, wrapped2]);
        List<object> pastedWrappers = CollectionEditor.DeserializeItemsFromClipboard(typeof(AssetIdWrapper), GameVersion.BFBB, binaryJson);
        Assert.Equal(2, pastedWrappers.Count);
        var builtWrappers = Assert.IsType<AssetIdWrapper[]>(CollectionEditor.BuildResultArray(typeof(AssetIdWrapper), pastedWrappers));
        Assert.Equal((AssetID)0x12345678u, builtWrappers[0].Value);
        Assert.Equal((AssetID)0x9ABCDEF0u, builtWrappers[1].Value);

        // Invalid clipboard JSON throws InvalidOperationException
        Assert.Throws<InvalidOperationException>(() => CollectionEditor.DeserializeItemsFromClipboard(typeof(SampleEditablePoco), default, "null"));
        Assert.Throws<InvalidOperationException>(() => CollectionEditor.DeserializeItemsFromClipboard(typeof(AssetIdWrapper), GameVersion.BFBB, "null"));
    }

    [Fact]
    public void DefaultAssetVerificationService_VerifiesEvilHopPocosCollectionsNestedGraphsAndCycles()
    {
        const uint existingId = 0x50000001u;
        const uint missing1 = 0x50000010u;
        const uint missing2 = 0x50000020u;
        const uint missing3 = 0x50000030u;
        const uint missing4 = 0x50000040u;
        const uint missing5 = 0x50000050u;
        const uint missing6 = 0x50000060u;

        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

        var poco = new VerificationPoco
        {
            PresentEvilHopId = new AssetId(existingId),
            MissingEvilHopId = new AssetId(missing1),
            ZeroOptionalEvilHopId = AssetId.None,
            ZeroRequiredEvilHopId = AssetId.None,
            MissingLegacyId = missing2,
            EvilHopArray = [new AssetId(existingId), new AssetId(missing3), AssetId.None],
            EvilHopList = [new AssetId(missing4)],
            RequiredLegacyList = [existingId, 0u],
            Nested = new NestedVerificationPoco { ChildRef = new AssetId(missing5), RequiredChildRef = AssetId.None },
            NestedList = [new NestedVerificationPoco { ChildRef = new AssetId(missing6), RequiredChildRef = new AssetId(existingId) }],
            NestedContainer = new AssetTEXT("NESTED_TEXT") { Text = "Broken {i:MISSING_TEXT_REF}" },
        };

        var results = new List<string>();
        service.VerifyAsset(poco, results);

        Assert.Contains(results, r => r.Contains($"0x{missing1:X8}") && r.Contains(nameof(VerificationPoco.MissingEvilHopId)));
        Assert.Contains(results, r => r == $"{nameof(VerificationPoco.ZeroRequiredEvilHopId)} is 0");
        Assert.Contains(results, r => r.Contains($"0x{missing2:X8}") && r.Contains(nameof(VerificationPoco.MissingLegacyId)));
        Assert.Contains(results, r => r.Contains($"0x{missing3:X8}") && r.Contains(nameof(VerificationPoco.EvilHopArray)));
        Assert.Contains(results, r => r.Contains($"0x{missing4:X8}") && r.Contains(nameof(VerificationPoco.EvilHopList)));
        Assert.Contains(results, r => r == $"{nameof(VerificationPoco.RequiredLegacyList)} is 0");
        Assert.Contains(results, r => r.Contains($"0x{missing5:X8}") && r.Contains(nameof(NestedVerificationPoco.ChildRef)));
        Assert.Contains(results, r => r == $"{nameof(NestedVerificationPoco.RequiredChildRef)} is 0");
        Assert.Contains(results, r => r.Contains($"0x{missing6:X8}") && r.Contains(nameof(NestedVerificationPoco.ChildRef)));
        Assert.Contains(results, r => r.Contains("MISSING_TEXT_REF"));

        // Ignored and existing/optional-zero properties must not be reported
        Assert.DoesNotContain(results, r => r.Contains("0xBAD00001"));
        Assert.DoesNotContain(results, r => r.Contains("0xBAD00002"));
        Assert.DoesNotContain(results, r => r.Contains($"0x{existingId:X8}"));
        Assert.DoesNotContain(results, r => r.Contains(nameof(VerificationPoco.ZeroOptionalEvilHopId)));

        // Cyclic graph terminates cleanly and reports each node once
        var nodeA = new CyclicPoco { RefId = new AssetId(0x60000001u) };
        var nodeB = new CyclicPoco { RefId = new AssetId(0x60000002u) };
        nodeA.Self = nodeA;
        nodeA.Peer = nodeB;
        nodeB.Peer = nodeA;
        nodeA.Children.Add(nodeA);
        nodeA.Children.Add(nodeB);

        var cycleResults = new List<string>();
        service.VerifyAsset(nodeA, cycleResults);
        Assert.Equal(2, cycleResults.Count);
        Assert.Contains(cycleResults, r => r.Contains("0x60000001"));
        Assert.Contains(cycleResults, r => r.Contains("0x60000002"));

        // Real EvilHop.Assets POCO (PortalAsset)
        var portal = new PortalAsset
        {
            CameraId = new AssetId(existingId),
            MarkerId = new AssetId(0x70000001u),
            SceneId = "HB01",
        };
        var portalResults = new List<string>();
        service.VerifyAsset(portal, portalResults);
        Assert.Single(portalResults);
        Assert.Contains("0x70000001", portalResults[0]);
    }

    [Fact]
    public void DefaultAssetVerificationService_VerifiesEvilHopPhysicalReferences_SkipsSelfIds_AndHandlesDefaultImmutableArrays()
    {
        const uint existingModelId = 0x71000010u;
        const uint missingModelId = 0x71000020u;
        const uint missingSurfaceId = 0x71000030u;
        const uint missingAnimListId = 0x71000040u;
        const uint simpSelfId = 0x71000001u;
        const uint simpBaseId = 0x71000002u;
        const uint taskBoxSelfId = 0x71000003u;

        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingModelId));

        // EvilHop entity with Physical explicit interface references and non-zero self-IDs
        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(simpSelfId),
            Name = "EVIL_SIMP"
        };
        ((EvilHop.Assets.Physical.IBaseAsset)simp).BaseId = new AssetId(simpBaseId);
        ((IHasModel)simp).ModelId = new AssetId(missingModelId);
        ((IHasSurface)simp).SurfaceId = new AssetId(missingSurfaceId);
        ((IHasAnimList)simp).AnimListId = new AssetId(missingAnimListId);

        var simpResults = new List<string>();
        service.VerifyAsset(simp, simpResults);

        Assert.Single(simpResults, r => r.Contains($"0x{missingModelId:X8}") && r.Contains(nameof(IHasModel.ModelId)));
        Assert.Single(simpResults, r => r.Contains($"0x{missingSurfaceId:X8}") && r.Contains(nameof(IHasSurface.SurfaceId)));
        Assert.Single(simpResults, r => r.Contains($"0x{missingAnimListId:X8}") && r.Contains(nameof(IHasAnimList.AnimListId)));
        Assert.Equal(3, simpResults.Count);
        Assert.DoesNotContain(simpResults, r => r.Contains($"0x{simpSelfId:X8}"));
        Assert.DoesNotContain(simpResults, r => r.Contains($"0x{simpBaseId:X8}"));

        // Existing Physical reference is not reported
        ((IHasModel)simp).ModelId = new AssetId(existingModelId);
        var simpWithExistingModelResults = new List<string>();
        service.VerifyAsset(simp, simpWithExistingModelResults);
        Assert.DoesNotContain(simpWithExistingModelResults, r => r.Contains($"0x{existingModelId:X8}"));
        Assert.Equal(2, simpWithExistingModelResults.Count);

        // EvilHop asset with default ImmutableArray<T> fields and non-zero self-ID does not crash
        var taskBox = new TaskBoxDynamicAsset
        {
            Id = new AssetId(taskBoxSelfId),
            Name = "DEFAULT_TASKBOX"
        };

        var taskBoxResults = new List<string>();
        service.VerifyAsset(taskBox, taskBoxResults);
        Assert.Empty(taskBoxResults);

        // Explicit default ImmutableArray<AssetId> and default ImmutableArray<NestedVerificationPoco> do not throw
        var defaultArraysHolder = new DefaultImmutableArrayPoco();
        Assert.True(defaultArraysHolder.DefaultAssetIds.IsDefault);
        Assert.True(defaultArraysHolder.DefaultNestedItems.IsDefault);

        var defaultArrayResults = new List<string>();
        service.VerifyAsset(defaultArraysHolder, defaultArrayResults);
        Assert.Empty(defaultArrayResults);
    }

    private sealed class DefaultImmutableArrayPoco
    {
        public System.Collections.Immutable.ImmutableArray<AssetId> DefaultAssetIds { get; set; }
        public System.Collections.Immutable.ImmutableArray<NestedVerificationPoco> DefaultNestedItems { get; set; }
    }

    [Fact]
    public void ArchiveTransformer_VerifyArchive_ReportsBrokenEvilHopPhysicalReferences_WithoutDefaultImmutableArrayCrash()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        const uint simpSelfId = 0x72000001u;
        const uint taskBoxSelfId = 0x72000002u;
        const uint missingModelId = 0x7200DEADu;
        const uint missingSurfaceId = 0x7200BEEFu;
        const uint missingAnimListId = 0x7200CAFEu;

        int layer = archive.GetOrCreateLayerOfType(LayerType.Default);

        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(simpSelfId),
            Name = "BROKEN_EVIL_SIMP"
        };
        ((IHasModel)simp).ModelId = new AssetId(missingModelId);
        ((IHasSurface)simp).SurfaceId = new AssetId(missingSurfaceId);
        ((IHasAnimList)simp).AnimListId = new AssetId(missingAnimListId);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube), layer);

        var taskBox = new TaskBoxDynamicAsset
        {
            Id = new AssetId(taskBoxSelfId),
            Name = "DEFAULT_IMMUTABLE_TASKBOX"
        };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(taskBox, GameVersion.BFBB, Platform.GameCube), layer);

        string report = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
        string[] lines = report.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.DoesNotContain("Failed verification", report);
        Assert.Single(lines, l => l.Contains("BROKEN_EVIL_SIMP") && l.Contains($"0x{missingModelId:X8}") && l.Contains(nameof(IHasModel.ModelId)));
        Assert.Single(lines, l => l.Contains("BROKEN_EVIL_SIMP") && l.Contains($"0x{missingSurfaceId:X8}") && l.Contains(nameof(IHasSurface.SurfaceId)));
        Assert.Single(lines, l => l.Contains("BROKEN_EVIL_SIMP") && l.Contains($"0x{missingAnimListId:X8}") && l.Contains(nameof(IHasAnimList.AnimListId)));
        Assert.DoesNotContain($"0x{simpSelfId:X8}", report);
        Assert.DoesNotContain($"0x{taskBoxSelfId:X8}", report);
        Assert.DoesNotContain("DEFAULT_IMMUTABLE_TASKBOX", report);
    }

    [Fact]
    public void AssetServices_WarningNotifier_DefaultsToHeadlessNoOpAndHandlesNullReset()
    {
        WithWarningNotifier(null, () =>
        {
            Assert.NotNull(AssetServices.WarningNotifier);
            AssetServices.NotifyWarning("headless no-op warning");
        });

        var captured = new List<string>();
        WithWarningNotifier(AssetServices.WarningNotifier, () =>
        {
            AssetServices.Configure(warningNotifier: captured.Add);
            AssetServices.NotifyWarning("configured warning");
        });

        Assert.Equal(["configured warning"], captured);
    }

    [Fact]
    public void DecoupledWarningCallSites_InvokeWarningNotifierWithoutMessageBox()
    {
        var warnings = new List<string>();
        WithWarningNotifier(warnings.Add, () =>
        {
            // 1 & 2: AssetTRIG GetTransformation / SetTransformation for Box shape
            var boxTrigger = new AssetTRIG("BOX_TRIG", Vector3.Zero, AssetTemplate.Box_Trigger);
            Assert.Null(boxTrigger.GetTransformation());
            boxTrigger.SetTransformation(new AssetTransformation());

            // Non-box trigger does NOT warn
            var sphereTrigger = new AssetTRIG("SPHERE_TRIG", Vector3.Zero, AssetTemplate.Sphere_Trigger);
            Assert.NotNull(sphereTrigger.GetTransformation());
            sphereTrigger.SetTransformation(new AssetTransformation());

            // 3: AssetPARP.Structs invalid length warns and normalizes to 14
            var parp = (AssetPARP)RuntimeHelpers.GetUninitializedObject(typeof(AssetPARP));
            parp.Structs = [new StructPARP(0)];
            Assert.Equal(14, parp.Structs.Length);
            parp.Structs = Enumerable.Range(0, 14).Select(i => new StructPARP(i)).ToArray();

            // 4: DynaLogicTask.RequiredTask invalid length warns and normalizes to 16
            var task = (DynaLogicTask)RuntimeHelpers.GetUninitializedObject(typeof(DynaLogicTask));
            task.RequiredTask = [0x1u];
            Assert.Equal(16, task.RequiredTask.Length);
            task.RequiredTask = new AssetID[16];

            // 5 & 6: DynaLogicMission.RequiredMission (4) and Task (16) invalid lengths warn and normalize
            var mission = (DynaLogicMission)RuntimeHelpers.GetUninitializedObject(typeof(DynaLogicMission));
            mission.RequiredMission = [0x1u];
            Assert.Equal(4, mission.RequiredMission.Length);
            mission.RequiredMission = new AssetID[4];

            mission.Task = [0x1u];
            Assert.Equal(16, mission.Task.Length);
            mission.Task = new AssetID[16];
        });

        Assert.Equal(
            [
                "Cannot copy transformation for box triggers",
                "Cannot paste transformation for box triggers",
                "Array of PARP structs must have exactly 14 entries!",
                "Array of RequiredTask AssetID's must have exactly 16 entries!",
                "Array of RequiredMission AssetID's must have exactly 4 entries!",
                "Array of Task AssetID's must have exactly 16 entries!",
            ],
            warnings);
    }
}
