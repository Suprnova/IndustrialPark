using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.AssetEditors;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest.AssetEditors;

public sealed class FormatProfileFieldPolicyEngineTests
{
    private static readonly FormatProfile FullProfile =
        new(GameVersion.BFBB, Platform.GameCube, default(PlatformFieldOrder), StreamDataHasPaddingField: false, EntityHasExtendedFields: true);

    private static readonly FormatProfile LegacyProfile =
        FullProfile with { EntityHasExtendedFields = false };

    private static readonly FormatProfile UnsupportedProfile =
        FullProfile with { Game = GameVersion.Ratatouille };

    private static readonly FormatProfile PlatformlessProfile =
        FullProfile with { Platform = null };

    private sealed class DeepLeaf
    {
        public int Always { get; set; }
        public int ExtendedOnly { get; set; }
    }

    private sealed class NestedPhysicalBlock
    {
        public uint CoreFlag { get; set; }
        public uint ExtendedFlag { get; set; }
    }

    private class BaseNestedEntry
    {
        public int BaseCommon { get; set; }
        public int BaseExtended { get; set; }
        public DeepLeaf Deep { get; set; }
        public NestedPhysicalBlock Physical { get; set; }
    }

    private sealed class DerivedNestedEntry : BaseNestedEntry
    {
        public int DerivedCommon { get; set; }
        public int DerivedExtended { get; set; }
    }

    private sealed class CyclicNodeA
    {
        public int Id { get; set; }
        public CyclicNodeB Next { get; set; }
    }

    private sealed class CyclicNodeB
    {
        public int Id { get; set; }
        public CyclicNodeA Back { get; set; }
    }

    private sealed class SharedNested
    {
        public int SharedA { get; set; }
        public int SharedB { get; set; }
    }

    private sealed class PrimaryFakeAsset
    {
        public int CoreField { get; set; }
        public int ExtendedField { get; set; }
        public BaseNestedEntry BaseEntry { get; set; }
        public DerivedNestedEntry DerivedEntry { get; set; }
        public SharedNested Shared { get; set; }
        public NestedPhysicalBlock Physical { get; set; }
    }

    private sealed class SecondaryFakeAsset
    {
        public SharedNested Shared { get; set; }
    }

    private sealed class CyclicFakeAsset
    {
        public CyclicNodeA Root { get; set; }
    }

    private sealed class CountingFakeSchemaProvider : IFormatProfileSchemaProvider
    {
        private readonly IReadOnlyList<FormatProfile> _profiles;
        private readonly Func<FormatProfile, IReadOnlyList<Type>> _classesOf;
        private readonly Func<Type, FormatProfile, IReadOnlyList<FieldPath>> _pathsOf;

        public int CanonicalProfilesCalls { get; private set; }
        public int FieldPathsCalls { get; private set; }

        public CountingFakeSchemaProvider(
            IReadOnlyList<FormatProfile> profiles,
            Func<FormatProfile, IReadOnlyList<Type>> classesOf,
            Func<Type, FormatProfile, IReadOnlyList<FieldPath>> pathsOf)
        {
            _profiles = profiles;
            _classesOf = classesOf;
            _pathsOf = pathsOf;
        }

        public IReadOnlyList<FormatProfile> GetCanonicalProfiles()
        {
            CanonicalProfilesCalls++;
            return _profiles;
        }

        public IReadOnlyList<Type> GetAssetClasses(FormatProfile profile) =>
            _classesOf(profile);

        public IReadOnlyList<FieldPath> GetFieldPaths(Type assetType, FormatProfile profile)
        {
            FieldPathsCalls++;
            return _pathsOf(assetType, profile);
        }
    }

    private static FieldPath Logical(string path) =>
        new() { Path = path, Surface = FieldSurface.Logical, Kind = FieldKind.U32 };

    private static FieldPath Physical(string path) =>
        new() { Path = path, Surface = FieldSurface.Physical, Kind = FieldKind.U32 };

    private static CountingFakeSchemaProvider CreateRichFakeProvider()
    {
        return new CountingFakeSchemaProvider(
            [FullProfile, LegacyProfile],
            profile => profile == UnsupportedProfile
                ? Array.Empty<Type>()
                : [typeof(PrimaryFakeAsset), typeof(SecondaryFakeAsset), typeof(CyclicFakeAsset)],
            (assetType, profile) =>
            {
                if (profile == UnsupportedProfile)
                    return Array.Empty<FieldPath>();

                if (assetType == typeof(PrimaryFakeAsset))
                {
                    if (profile == FullProfile)
                    {
                        return
                        [
                            Logical("CoreField"),
                            Logical("ExtendedField"),
                            Logical("BaseEntry.BaseCommon"),
                            Logical("BaseEntry.BaseExtended"),
                            Logical("BaseEntry.Deep.Always"),
                            Logical("BaseEntry.Deep.ExtendedOnly"),
                            Logical("DerivedEntry.DerivedCommon"),
                            Logical("DerivedEntry.DerivedExtended"),
                            Logical("Shared.SharedA"),
                            Logical("Shared.SharedB"),
                            Physical("Physical.CoreFlag"),
                            Physical("Physical.ExtendedFlag"),
                            Physical("BaseEntry.Physical.CoreFlag"),
                            Physical("BaseEntry.Physical.ExtendedFlag"),
                            Physical("DerivedEntry.Physical.CoreFlag"),
                            Physical("DerivedEntry.Physical.ExtendedFlag")
                        ];
                    }

                    if (profile == LegacyProfile)
                    {
                        return
                        [
                            Logical("CoreField"),
                            Logical("BaseEntry.BaseCommon"),
                            Logical("BaseEntry.Deep.Always"),
                            Logical("DerivedEntry.DerivedCommon"),
                            Logical("Shared.SharedA"),
                            Physical("Physical.CoreFlag"),
                            Physical("BaseEntry.Physical.CoreFlag"),
                            Physical("DerivedEntry.Physical.CoreFlag")
                        ];
                    }
                }

                if (assetType == typeof(SecondaryFakeAsset))
                {
                    // SecondaryFakeAsset keeps Shared.SharedB present even on LegacyProfile
                    return
                    [
                        Logical("Shared.SharedA"),
                        Logical("Shared.SharedB")
                    ];
                }

                if (assetType == typeof(CyclicFakeAsset))
                {
                    return
                    [
                        Logical("Root.Id"),
                        Logical("Root.Next.Id"),
                        Logical("Root.Next.Back.Id")
                    ];
                }

                return Array.Empty<FieldPath>();
            });
    }

    [Fact]
    public void Constructor_NullProvider_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new FormatProfileFieldPolicyEngine(null));
    }

    [Fact]
    public void NullAndUnsupportedInputs_HideNothingAndDoNotNeedProfileContext()
    {
        var engine = new FormatProfileFieldPolicyEngine(CreateRichFakeProvider());

        Assert.Empty(engine.GetHiddenProperties(null, LegacyProfile));
        Assert.Empty(engine.GetHiddenProperties(typeof(PrimaryFakeAsset), null));
        Assert.Empty(engine.GetHiddenProperties(typeof(PrimaryFakeAsset), PlatformlessProfile));
        Assert.Empty(engine.GetHiddenProperties(typeof(PrimaryFakeAsset), UnsupportedProfile));

        Assert.Empty(engine.GetHiddenPhysicalProperties(null, LegacyProfile));
        Assert.Empty(engine.GetHiddenPhysicalProperties(typeof(PrimaryFakeAsset), null));
        Assert.Empty(engine.GetHiddenPhysicalProperties(typeof(PrimaryFakeAsset), PlatformlessProfile));
        Assert.Empty(engine.GetHiddenPhysicalProperties(typeof(PrimaryFakeAsset), UnsupportedProfile));

        Assert.False(engine.NeedsProfileContext(null, LegacyProfile));
        Assert.False(engine.NeedsProfileContext(typeof(PrimaryFakeAsset), null));
        Assert.False(engine.NeedsProfileContext(typeof(PrimaryFakeAsset), PlatformlessProfile));
        Assert.False(engine.NeedsProfileContext(typeof(PrimaryFakeAsset), UnsupportedProfile));

        Assert.False(engine.IsHidden(typeof(PrimaryFakeAsset), null, LegacyProfile));
        Assert.False(engine.IsPhysicalPropertyHidden(typeof(PrimaryFakeAsset), null, LegacyProfile));
    }

    [Fact]
    public void TopLevelLogicalAndPhysicalEvaluation_HidesAbsentFieldsOnly()
    {
        var engine = new FormatProfileFieldPolicyEngine(CreateRichFakeProvider());

        Assert.False(engine.HidesAnyProperty(typeof(PrimaryFakeAsset), FullProfile));
        Assert.False(engine.HidesAnyPhysicalProperty(typeof(PrimaryFakeAsset), FullProfile));

        Assert.True(engine.HidesAnyProperty(typeof(PrimaryFakeAsset), LegacyProfile));
        Assert.True(engine.IsHidden(typeof(PrimaryFakeAsset), nameof(PrimaryFakeAsset.ExtendedField), LegacyProfile));
        Assert.False(engine.IsHidden(typeof(PrimaryFakeAsset), nameof(PrimaryFakeAsset.CoreField), LegacyProfile));

        Assert.True(engine.HidesAnyPhysicalProperty(typeof(PrimaryFakeAsset), LegacyProfile));
        Assert.True(engine.IsPhysicalPropertyHidden(typeof(PrimaryFakeAsset), nameof(NestedPhysicalBlock.ExtendedFlag), LegacyProfile));
        Assert.False(engine.IsPhysicalPropertyHidden(typeof(PrimaryFakeAsset), nameof(NestedPhysicalBlock.CoreFlag), LegacyProfile));
    }

    [Fact]
    public void NestedLogicalAndPhysicalEvaluation_MergesBaseAndDerivedMetadataChains()
    {
        var engine = new FormatProfileFieldPolicyEngine(CreateRichFakeProvider());

        FrozenSet<string> baseHidden = engine.GetHiddenProperties(typeof(BaseNestedEntry), LegacyProfile);
        Assert.Contains(nameof(BaseNestedEntry.BaseExtended), (IReadOnlySet<string>)baseHidden);
        Assert.DoesNotContain(nameof(BaseNestedEntry.BaseCommon), (IReadOnlySet<string>)baseHidden);

        // DerivedNestedEntry inherits BaseNestedEntry metadata chain in addition to its own metadata
        FrozenSet<string> derivedHidden = engine.GetHiddenProperties(typeof(DerivedNestedEntry), LegacyProfile);
        Assert.Contains(nameof(BaseNestedEntry.BaseExtended), (IReadOnlySet<string>)derivedHidden);
        Assert.Contains(nameof(DerivedNestedEntry.DerivedExtended), (IReadOnlySet<string>)derivedHidden);
        Assert.DoesNotContain(nameof(BaseNestedEntry.BaseCommon), (IReadOnlySet<string>)derivedHidden);
        Assert.DoesNotContain(nameof(DerivedNestedEntry.DerivedCommon), (IReadOnlySet<string>)derivedHidden);

        // Nested physical properties
        FrozenSet<string> derivedPhysicalHidden = engine.GetHiddenPhysicalProperties(typeof(DerivedNestedEntry), LegacyProfile);
        Assert.Contains(nameof(NestedPhysicalBlock.ExtendedFlag), (IReadOnlySet<string>)derivedPhysicalHidden);
        Assert.DoesNotContain(nameof(NestedPhysicalBlock.CoreFlag), (IReadOnlySet<string>)derivedPhysicalHidden);
        Assert.Empty(engine.GetHiddenPhysicalProperties(typeof(DerivedNestedEntry), FullProfile));
    }

    [Fact]
    public void MultiOwnerNestedType_StaysVisibleWhenPresentInAnyOwner()
    {
        var engine = new FormatProfileFieldPolicyEngine(CreateRichFakeProvider());

        // PrimaryFakeAsset omits Shared.SharedB on LegacyProfile, but SecondaryFakeAsset keeps it present.
        Assert.Empty(engine.GetHiddenProperties(typeof(SharedNested), LegacyProfile));
        Assert.False(engine.IsHidden(typeof(SharedNested), nameof(SharedNested.SharedB), LegacyProfile));
    }

    [Fact]
    public void NeedsProfileContext_TraversesMultiHopNestedReachabilityAndHandlesCycles()
    {
        var engine = new FormatProfileFieldPolicyEngine(CreateRichFakeProvider());

        // Multi-hop reachability: PrimaryFakeAsset -> BaseNestedEntry -> DeepLeaf (hides ExtendedOnly)
        Assert.True(engine.NeedsProfileContext(typeof(DeepLeaf), LegacyProfile));
        Assert.True(engine.NeedsProfileContext(typeof(BaseNestedEntry), LegacyProfile));
        Assert.True(engine.NeedsProfileContext(typeof(DerivedNestedEntry), LegacyProfile));
        Assert.True(engine.NeedsProfileContext(typeof(PrimaryFakeAsset), LegacyProfile));

        Assert.False(engine.NeedsProfileContext(typeof(DeepLeaf), FullProfile));
        Assert.False(engine.NeedsProfileContext(typeof(PrimaryFakeAsset), FullProfile));

        // Cyclic graph: CyclicFakeAsset -> CyclicNodeA -> CyclicNodeB -> CyclicNodeA (no hidden fields)
        Assert.False(engine.NeedsProfileContext(typeof(CyclicFakeAsset), LegacyProfile));
        Assert.False(engine.NeedsProfileContext(typeof(CyclicNodeA), LegacyProfile));
    }

    [Fact]
    public void CombineHiddenProperties_HandlesNullEmptyIdentityAndCachesUnion()
    {
        var engine = new FormatProfileFieldPolicyEngine(CreateRichFakeProvider());
        FrozenSet<string> setA = new[] { "A", "B" }.ToFrozenSet(StringComparer.Ordinal);
        FrozenSet<string> setB = new[] { "B", "C" }.ToFrozenSet(StringComparer.Ordinal);

        Assert.Empty(engine.CombineHiddenProperties(null, null));
        Assert.Same(setA, engine.CombineHiddenProperties(setA, null));
        Assert.Same(setA, engine.CombineHiddenProperties(null, setA));
        Assert.Same(setA, engine.CombineHiddenProperties(setA, FrozenSet<string>.Empty));
        Assert.Same(setA, engine.CombineHiddenProperties(FrozenSet<string>.Empty, setA));
        Assert.Same(setA, engine.CombineHiddenProperties(setA, setA));

        FrozenSet<string> merged1 = engine.CombineHiddenProperties(setA, setB);
        FrozenSet<string> merged2 = engine.CombineHiddenProperties(setA, setB);
        Assert.Same(merged1, merged2);
        Assert.Equal(3, merged1.Count);
        Assert.Contains("A", (IReadOnlySet<string>)merged1);
        Assert.Contains("B", (IReadOnlySet<string>)merged1);
        Assert.Contains("C", (IReadOnlySet<string>)merged1);
    }

    [Fact]
    public void IsolatedEngineCaching_BuildsIndexLazilyOnceAndCachesSteadyStateQueries()
    {
        CountingFakeSchemaProvider providerA = CreateRichFakeProvider();
        CountingFakeSchemaProvider providerB = CreateRichFakeProvider();

        var engineA = new FormatProfileFieldPolicyEngine(providerA);
        var engineB = new FormatProfileFieldPolicyEngine(providerB);

        // Index is lazy: no calls until first query
        Assert.Equal(0, providerA.CanonicalProfilesCalls);
        Assert.Equal(0, providerB.CanonicalProfilesCalls);

        // Query engineA
        FrozenSet<string> first = engineA.GetHiddenProperties(typeof(PrimaryFakeAsset), LegacyProfile);
        Assert.Equal(1, providerA.CanonicalProfilesCalls);
        Assert.Equal(0, providerB.CanonicalProfilesCalls);

        int callsAfterWarmup = providerA.FieldPathsCalls;

        // Repeated lookups on engineA hit cache and make zero additional provider calls
        FrozenSet<string> second = engineA.GetHiddenProperties(typeof(PrimaryFakeAsset), LegacyProfile);
        Assert.Same(first, second);
        Assert.Equal(callsAfterWarmup, providerA.FieldPathsCalls);
        Assert.Equal(1, providerA.CanonicalProfilesCalls);

        // EngineB remains completely isolated
        Assert.Equal(0, providerB.CanonicalProfilesCalls);
        Assert.Equal(0, providerB.FieldPathsCalls);
        _ = engineB.GetHiddenProperties(typeof(PrimaryFakeAsset), LegacyProfile);
        Assert.Equal(1, providerB.CanonicalProfilesCalls);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void IsolatedEngine_SteadyStateLookups_AllocateZeroManagedBytes()
    {
        var engine = new FormatProfileFieldPolicyEngine(CreateRichFakeProvider());
        FrozenSet<string> setA = new[] { "A" }.ToFrozenSet(StringComparer.Ordinal);
        FrozenSet<string> setB = new[] { "B" }.ToFrozenSet(StringComparer.Ordinal);

        FrozenSet<string> expectedCombined = engine.CombineHiddenProperties(setA, setB);

        AllocationAssert.ZeroBytes(() =>
        {
            Assert.True(engine.HidesAnyProperty(typeof(PrimaryFakeAsset), LegacyProfile));
            Assert.True(engine.HidesAnyPhysicalProperty(typeof(PrimaryFakeAsset), LegacyProfile));
            Assert.True(engine.IsHidden(typeof(DerivedNestedEntry), nameof(BaseNestedEntry.BaseExtended), LegacyProfile));
            Assert.True(engine.IsPhysicalPropertyHidden(typeof(DerivedNestedEntry), nameof(NestedPhysicalBlock.ExtendedFlag), LegacyProfile));
            Assert.True(engine.NeedsProfileContext(typeof(PrimaryFakeAsset), LegacyProfile));
            Assert.Same(expectedCombined, engine.CombineHiddenProperties(setA, setB));
        });
    }
}
