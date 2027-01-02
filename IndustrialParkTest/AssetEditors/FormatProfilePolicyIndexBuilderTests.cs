using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.AssetEditors;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest.AssetEditors;

public sealed class FormatProfilePolicyIndexBuilderTests
{
    private static readonly FormatProfile ProfileA =
        new(GameVersion.BFBB, Platform.GameCube, default(PlatformFieldOrder), StreamDataHasPaddingField: false);

    private static readonly FormatProfile ProfileB =
        ProfileA with { EntityHasExtendedFields = false };

    private sealed class LeafItem
    {
        public int LeafA { get; set; }
        public int LeafB { get; set; }
    }

    private sealed class NestedPhysical
    {
        public uint Flags { get; set; }
        public uint ExtraFlag { get; set; }
    }

    private sealed class NestedChild
    {
        public int Common { get; set; }
        public int Extended { get; set; }
        public LeafItem Leaf { get; set; }
        public NestedPhysical Physical { get; set; }
    }

    private abstract class AbstractFakeAsset
    {
        public int BaseField { get; set; }
        public NestedChild Child { get; set; }
    }

    private sealed class ConcreteFakeAsset : AbstractFakeAsset
    {
        public int ConcreteField { get; set; }
        public NestedChild[] Children { get; set; }
        public NestedPhysical Physical { get; set; }
    }

    private sealed class EmptyFakeAsset
    {
    }

    private sealed class FakeSchemaProvider(
        IReadOnlyList<FormatProfile> profiles,
        Func<FormatProfile, IReadOnlyList<Type>> classesOf,
        Func<Type, FormatProfile, IReadOnlyList<FieldPath>> pathsOf) : IFormatProfileSchemaProvider
    {
        public IReadOnlyList<FormatProfile> GetCanonicalProfiles() => profiles;
        public IReadOnlyList<Type> GetAssetClasses(FormatProfile profile) => classesOf(profile);
        public IReadOnlyList<FieldPath> GetFieldPaths(Type assetType, FormatProfile profile) => pathsOf(assetType, profile);
    }

    private static FieldPath Logical(string path) =>
        new() { Path = path, Surface = FieldSurface.Logical, Kind = FieldKind.U32 };

    private static FieldPath Physical(string path) =>
        new() { Path = path, Surface = FieldSurface.Physical, Kind = FieldKind.U32 };

    private static FieldPath Unmodeled(string path) =>
        new() { Path = path, Surface = FieldSurface.Unmodeled, Kind = FieldKind.U32 };

    [Fact]
    public void Build_NullSchemaProvider_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => FormatProfilePolicyIndexBuilder.Build(null));
    }

    [Fact]
    public void Build_SyntheticSchema_AggregatesLogicalPhysicalNestedAndChildGraph()
    {
        var provider = new FakeSchemaProvider(
            [ProfileA, ProfileB],
            _ => [typeof(ConcreteFakeAsset), typeof(AbstractFakeAsset), typeof(EmptyFakeAsset)],
            (assetType, profile) =>
            {
                if (assetType == typeof(EmptyFakeAsset))
                    return Array.Empty<FieldPath>();

                if (assetType == typeof(AbstractFakeAsset))
                {
                    return
                    [
                        Logical("BaseField"),
                        Logical("Child.Common")
                    ];
                }

                if (assetType == typeof(ConcreteFakeAsset) && profile == ProfileA)
                {
                    return
                    [
                        Logical("ConcreteField"),
                        Logical("Children[].Common"),
                        Logical("Children[].Extended"),
                        Logical("Children[].Leaf.LeafA"),
                        Physical("Physical.Flags"),
                        Physical("Physical.ExtraFlag"),
                        Physical("Children[].Physical.Flags"),
                        Physical("Children[].Physical.ExtraFlag"),
                        Physical("NoPrefixPhysical"),
                        Unmodeled("IgnoredUnmodeled")
                    ];
                }

                if (assetType == typeof(ConcreteFakeAsset) && profile == ProfileB)
                {
                    return
                    [
                        Logical("ConcreteField"),
                        Logical("Children[].Common"),
                        Logical("Children[].Leaf.LeafB"),
                        Physical("Physical.Flags"),
                        Physical("Children[].Physical.Flags")
                    ];
                }

                return Array.Empty<FieldPath>();
            });

        FormatProfilePolicyIndex index = FormatProfilePolicyIndexBuilder.Build(provider);

        // Top-level logical properties
        Assert.False(index.AllLogicalPropertiesByAsset.ContainsKey(typeof(EmptyFakeAsset)));
        Assert.True(index.AllLogicalPropertiesByAsset.TryGetValue(typeof(ConcreteFakeAsset), out FrozenSet<string> concreteLogical));
        Assert.Contains("ConcreteField", (IReadOnlySet<string>)concreteLogical);
        Assert.Contains("Children", (IReadOnlySet<string>)concreteLogical);
        Assert.DoesNotContain("IgnoredUnmodeled", (IReadOnlySet<string>)concreteLogical);

        // Abstract classes still index top-level logical properties, but do not register nested owners
        Assert.True(index.AllLogicalPropertiesByAsset.TryGetValue(typeof(AbstractFakeAsset), out FrozenSet<string> abstractLogical));
        Assert.Contains("BaseField", (IReadOnlySet<string>)abstractLogical);
        Assert.Contains("Child", (IReadOnlySet<string>)abstractLogical);

        // Top-level physical properties (only Physical.* prefix included)
        Assert.True(index.AllPhysicalPropertiesByAsset.TryGetValue(typeof(ConcreteFakeAsset), out FrozenSet<string> concretePhysical));
        Assert.Equal(2, concretePhysical.Count);
        Assert.Contains("Flags", (IReadOnlySet<string>)concretePhysical);
        Assert.Contains("ExtraFlag", (IReadOnlySet<string>)concretePhysical);
        Assert.DoesNotContain("NoPrefixPhysical", (IReadOnlySet<string>)concretePhysical);

        // Nested metadata for NestedChild (only ConcreteFakeAsset owner, not AbstractFakeAsset)
        Assert.True(index.NestedTypes.TryGetValue(typeof(NestedChild), out NestedTypeMetadata childMeta));
        (Type OwnerAssetType, string PathPrefix) singleOwner = Assert.Single(childMeta.Owners);
        Assert.Equal(typeof(ConcreteFakeAsset), singleOwner.OwnerAssetType);
        Assert.Equal("Children[].", singleOwner.PathPrefix);
        Assert.Contains("Common", (IReadOnlySet<string>)childMeta.AllProperties);
        Assert.Contains("Extended", (IReadOnlySet<string>)childMeta.AllProperties);
        Assert.Contains("Leaf", (IReadOnlySet<string>)childMeta.AllProperties);
        Assert.Contains("Flags", (IReadOnlySet<string>)childMeta.AllPhysicalProperties);
        Assert.Contains("ExtraFlag", (IReadOnlySet<string>)childMeta.AllPhysicalProperties);

        // Nested metadata for LeafItem aggregated across both profiles
        Assert.True(index.NestedTypes.TryGetValue(typeof(LeafItem), out NestedTypeMetadata leafMeta));
        Assert.Contains("LeafA", (IReadOnlySet<string>)leafMeta.AllProperties);
        Assert.Contains("LeafB", (IReadOnlySet<string>)leafMeta.AllProperties);
        Assert.Empty(leafMeta.AllPhysicalProperties);

        // Child nested type reachability graph
        Assert.True(index.ChildNestedTypes.TryGetValue(typeof(ConcreteFakeAsset), out Type[] rootChildren));
        Assert.Contains(typeof(NestedChild), rootChildren);
        Assert.True(index.ChildNestedTypes.TryGetValue(typeof(NestedChild), out Type[] nestedChildren));
        Assert.Contains(typeof(LeafItem), nestedChildren);
    }
}
