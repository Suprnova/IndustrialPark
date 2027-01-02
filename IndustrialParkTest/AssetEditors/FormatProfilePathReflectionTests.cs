using EvilHop.Assets;
using IndustrialPark.AssetEditors;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using Xunit;

namespace IndustrialParkTest.AssetEditors;

public sealed class FormatProfilePathReflectionTests
{
    private enum SampleEnum
    {
        None = 0,
        One = 1
    }

    private struct SampleStruct
    {
        public int Value { get; set; }
    }

    private interface IBaseContract
    {
        int BaseValue { get; }
    }

    private interface IDerivedContract : IBaseContract
    {
        string DerivedValue { get; }
    }

    private class BaseHolder
    {
        public int BaseOnly { get; set; }
        public virtual string Shared { get; set; }
    }

    private sealed class DerivedHolder : BaseHolder
    {
        public new int Shared { get; set; }
        public double DerivedOnly { get; set; }
    }

    private sealed class CustomReadOnlyList<T> : IReadOnlyList<T>
    {
        public T this[int index] => throw new NotSupportedException();
        public int Count => 0;
        public IEnumerator<T> GetEnumerator() => throw new NotSupportedException();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CustomList<T> : IList<T>
    {
        public T this[int index] { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public int Count => 0;
        public bool IsReadOnly => true;
        public void Add(T item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(T item) => false;
        public void CopyTo(T[] array, int arrayIndex) => throw new NotSupportedException();
        public IEnumerator<T> GetEnumerator() => throw new NotSupportedException();
        public int IndexOf(T item) => -1;
        public void Insert(int index, T item) => throw new NotSupportedException();
        public bool Remove(T item) => false;
        public void RemoveAt(int index) => throw new NotSupportedException();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class LeafNested
    {
        public int Code { get; set; }
    }

    private sealed class NestedPhysicalView
    {
        public uint SurfaceId { get; set; }
    }

    private sealed class MiddleNested
    {
        public LeafNested Leaf { get; set; }
        public ImmutableArray<LeafNested> Leaves { get; set; }
        public NestedPhysicalView Physical { get; set; }
    }

    private sealed class FakeRootOwner
    {
        public MiddleNested Single { get; set; }
        public MiddleNested[] Items { get; set; }
        public IBaseContract InterfaceProp { get; set; }
        public string Name { get; set; }
    }

    [Theory]
    [InlineData("Speed", "Speed")]
    [InlineData("Items[]", "Items")]
    [InlineData("Items[].Speed", "Items")]
    [InlineData("Physical.SurfaceId", "Physical")]
    [InlineData("Outer.Inner[].Leaf", "Outer")]
    [InlineData("", "")]
    public void ExtractFirstSegment_StringAndSpan_ExtractsAndStripsIndexer(string path, string expected)
    {
        Assert.Equal(expected, FormatProfilePathReflection.ExtractFirstSegment(path));
        Assert.Equal(expected, FormatProfilePathReflection.ExtractFirstSegment(path.AsSpan()));
    }

    [Theory]
    [InlineData("Items[]", "Items")]
    [InlineData("Items", "Items")]
    [InlineData("[]", "")]
    [InlineData("", "")]
    [InlineData(null, null)]
    public void StripIndexerSuffix_RemovesTrailingEmptyBracketsOnly(string segment, string expected)
    {
        Assert.Equal(expected, FormatProfilePathReflection.StripIndexerSuffix(segment));
    }

    [Fact]
    public void IsTrackableNestedType_ExcludesPrimitivesStringsInterfacesEnumsAndAssets()
    {
        Assert.False(FormatProfilePathReflection.IsTrackableNestedType(null));
        Assert.False(FormatProfilePathReflection.IsTrackableNestedType(typeof(object)));
        Assert.False(FormatProfilePathReflection.IsTrackableNestedType(typeof(ValueType)));
        Assert.False(FormatProfilePathReflection.IsTrackableNestedType(typeof(IBaseContract)));
        Assert.False(FormatProfilePathReflection.IsTrackableNestedType(typeof(int)));
        Assert.False(FormatProfilePathReflection.IsTrackableNestedType(typeof(SampleEnum)));
        Assert.False(FormatProfilePathReflection.IsTrackableNestedType(typeof(string)));
        Assert.False(FormatProfilePathReflection.IsTrackableNestedType(typeof(Asset)));
        Assert.False(FormatProfilePathReflection.IsTrackableNestedType(typeof(SimpleObjectAsset)));

        Assert.True(FormatProfilePathReflection.IsTrackableNestedType(typeof(MiddleNested)));
        Assert.True(FormatProfilePathReflection.IsTrackableNestedType(typeof(SampleStruct)));
    }

    [Fact]
    public void FindProperty_ResolvesDirectInheritedShadowedAndInterfaceProperties()
    {
        PropertyInfo direct = FormatProfilePathReflection.FindProperty(typeof(DerivedHolder), nameof(DerivedHolder.DerivedOnly));
        Assert.NotNull(direct);
        Assert.Equal(typeof(DerivedHolder), direct.DeclaringType);

        PropertyInfo inherited = FormatProfilePathReflection.FindProperty(typeof(DerivedHolder), nameof(BaseHolder.BaseOnly));
        Assert.NotNull(inherited);
        Assert.Equal(typeof(BaseHolder), inherited.DeclaringType);

        PropertyInfo shadowed = FormatProfilePathReflection.FindProperty(typeof(DerivedHolder), nameof(DerivedHolder.Shared));
        Assert.NotNull(shadowed);
        Assert.Equal(typeof(DerivedHolder), shadowed.DeclaringType);
        Assert.Equal(typeof(int), shadowed.PropertyType);

        PropertyInfo ifaceDirect = FormatProfilePathReflection.FindProperty(typeof(IDerivedContract), nameof(IDerivedContract.DerivedValue));
        Assert.NotNull(ifaceDirect);
        Assert.Equal(typeof(IDerivedContract), ifaceDirect.DeclaringType);

        PropertyInfo ifaceInherited = FormatProfilePathReflection.FindProperty(typeof(IDerivedContract), nameof(IBaseContract.BaseValue));
        Assert.NotNull(ifaceInherited);
        Assert.Equal(typeof(IBaseContract), ifaceInherited.DeclaringType);

        Assert.Null(FormatProfilePathReflection.FindProperty(typeof(DerivedHolder), "Missing"));
        Assert.Null(FormatProfilePathReflection.FindProperty(typeof(IDerivedContract), "Missing"));
        Assert.Null(FormatProfilePathReflection.FindProperty(null, "Any"));
        Assert.Null(FormatProfilePathReflection.FindProperty(typeof(DerivedHolder), ""));
    }

    [Fact]
    public void GetCollectionElementType_ResolvesSupportedCollectionShapes()
    {
        Assert.Equal(typeof(LeafNested), FormatProfilePathReflection.GetCollectionElementType(typeof(LeafNested[])));
        Assert.Equal(typeof(LeafNested), FormatProfilePathReflection.GetCollectionElementType(typeof(ImmutableArray<LeafNested>)));
        Assert.Equal(typeof(LeafNested), FormatProfilePathReflection.GetCollectionElementType(typeof(List<LeafNested>)));
        Assert.Equal(typeof(LeafNested), FormatProfilePathReflection.GetCollectionElementType(typeof(IList<LeafNested>)));
        Assert.Equal(typeof(LeafNested), FormatProfilePathReflection.GetCollectionElementType(typeof(IReadOnlyList<LeafNested>)));
        Assert.Equal(typeof(LeafNested), FormatProfilePathReflection.GetCollectionElementType(typeof(CustomReadOnlyList<LeafNested>)));
        Assert.Equal(typeof(LeafNested), FormatProfilePathReflection.GetCollectionElementType(typeof(CustomList<LeafNested>)));

        Assert.Null(FormatProfilePathReflection.GetCollectionElementType(null));
        Assert.Null(FormatProfilePathReflection.GetCollectionElementType(typeof(string)));
        Assert.Null(FormatProfilePathReflection.GetCollectionElementType(typeof(int)));
        Assert.Null(FormatProfilePathReflection.GetCollectionElementType(typeof(LeafNested)));
    }

    [Fact]
    public void WalkNestedSegments_WalksInlineAndIndexedMultiLevelPaths()
    {
        IReadOnlyList<NestedSegmentStep> steps = FormatProfilePathReflection.WalkNestedSegments(
            typeof(FakeRootOwner),
            "Items[].Leaves[].Code",
            FieldSurface.Logical);

        Assert.Equal(2, steps.Count);

        Assert.Equal(typeof(FakeRootOwner), steps[0].ParentTrackableType);
        Assert.Equal(typeof(MiddleNested), steps[0].NestedType);
        Assert.Equal("Items[].", steps[0].PathPrefix);
        Assert.Equal("Leaves", steps[0].MemberName);
        Assert.False(steps[0].IsPhysicalMember);

        Assert.Equal(typeof(MiddleNested), steps[1].ParentTrackableType);
        Assert.Equal(typeof(LeafNested), steps[1].NestedType);
        Assert.Equal("Items[].Leaves[].", steps[1].PathPrefix);
        Assert.Equal("Code", steps[1].MemberName);
        Assert.False(steps[1].IsPhysicalMember);
    }

    [Fact]
    public void WalkNestedSegments_MarksNestedPhysicalMemberWhenSurfaceIsPhysical()
    {
        IReadOnlyList<NestedSegmentStep> steps = FormatProfilePathReflection.WalkNestedSegments(
            typeof(FakeRootOwner),
            "Single.Physical.SurfaceId",
            FieldSurface.Physical);

        Assert.Equal(2, steps.Count);

        Assert.Equal(typeof(MiddleNested), steps[0].NestedType);
        Assert.Equal("Single.", steps[0].PathPrefix);
        Assert.Equal("SurfaceId", steps[0].MemberName);
        Assert.True(steps[0].IsPhysicalMember);

        Assert.Equal(typeof(NestedPhysicalView), steps[1].NestedType);
        Assert.Equal("Single.Physical.", steps[1].PathPrefix);
        Assert.Equal("SurfaceId", steps[1].MemberName);
        Assert.False(steps[1].IsPhysicalMember);
    }

    [Fact]
    public void WalkNestedSegments_HandlesMissingInvalidAndNonTrackableSegmentsGracefully()
    {
        Assert.Empty(FormatProfilePathReflection.WalkNestedSegments(null, "Single.Leaf.Code", FieldSurface.Logical));
        Assert.Empty(FormatProfilePathReflection.WalkNestedSegments(typeof(FakeRootOwner), "", FieldSurface.Logical));
        Assert.Empty(FormatProfilePathReflection.WalkNestedSegments(typeof(FakeRootOwner), "Single", FieldSurface.Logical));
        Assert.Empty(FormatProfilePathReflection.WalkNestedSegments(typeof(FakeRootOwner), "DoesNotExist.Code", FieldSurface.Logical));
        Assert.Empty(FormatProfilePathReflection.WalkNestedSegments(typeof(FakeRootOwner), "Name[].Length", FieldSurface.Logical));
        Assert.Empty(FormatProfilePathReflection.WalkNestedSegments(typeof(FakeRootOwner), "InterfaceProp.BaseValue", FieldSurface.Logical));
    }
}
