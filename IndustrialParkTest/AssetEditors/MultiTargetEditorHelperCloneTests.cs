using IndustrialPark.Assets;
using System;
using System.Collections.Immutable;
using System.Reflection;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

public sealed class MultiTargetEditorHelperCloneTests
{
    private readonly struct ImmutableCompositeStruct
    {
        public readonly int Count;
        public readonly string Label;
        public readonly AssetID Target;
        public readonly ImmutableArray<int> Numbers;

        public ImmutableCompositeStruct(int count, string label, AssetID target, ImmutableArray<int> numbers)
        {
            Count = count;
            Label = label;
            Target = target;
            Numbers = numbers;
        }
    }

    private struct ImmutableSelfReferentialStruct
    {
        public int Value;
        public ImmutableArray<ImmutableSelfReferentialStruct> Children;
    }

    private struct MutableSelfReferentialStruct
    {
        public ImmutableArray<MutableSelfReferentialStruct> Children;
        public MutableLeaf Payload;
    }

    private sealed class MutableLeaf
    {
        public int Value;
        public string Name;
    }

    private class BaseWithPrivateFields
    {
        private MutableLeaf _privateBaseLeaf;
        private int _privateBaseNumber;

        public BaseWithPrivateFields(MutableLeaf leaf, int number)
        {
            _privateBaseLeaf = leaf;
            _privateBaseNumber = number;
        }

        public MutableLeaf GetPrivateBaseLeaf() => _privateBaseLeaf;
        public int GetPrivateBaseNumber() => _privateBaseNumber;
    }

    private sealed class DerivedComposite : BaseWithPrivateFields
    {
        private MutableLeaf _privateDerivedLeaf;
        public int[] Scores;

        public DerivedComposite(MutableLeaf baseLeaf, int baseNumber, MutableLeaf derivedLeaf, int[] scores)
            : base(baseLeaf, baseNumber)
        {
            _privateDerivedLeaf = derivedLeaf;
            Scores = scores;
        }

        public MutableLeaf GetPrivateDerivedLeaf() => _privateDerivedLeaf;
    }

    private sealed class CyclicNode
    {
        public string Name;
        public CyclicNode Next;
        public CyclicNode Self;
    }

    private sealed class DiamondRoot
    {
        public MutableLeaf Left;
        public MutableLeaf Right;
    }

    [Fact]
    public void CloneElement_NullAndImmutableValues_ReturnAsIs()
    {
        Assert.Null(MultiTargetEditorHelper.CloneElement(null));

        string text = "immutable-string";
        Assert.Same(text, MultiTargetEditorHelper.CloneElement(text));

        Type reflectionType = typeof(Link);
        Assert.Same(reflectionType, MultiTargetEditorHelper.CloneElement(reflectionType));

        MethodInfo methodInfo = typeof(string).GetMethod(nameof(string.Trim), Type.EmptyTypes)!;
        Assert.Same(methodInfo, MultiTargetEditorHelper.CloneElement(methodInfo));

        Assembly assembly = typeof(Link).Assembly;
        Assert.Same(assembly, MultiTargetEditorHelper.CloneElement(assembly));

        Action callback = static () => { };
        Assert.Same(callback, MultiTargetEditorHelper.CloneElement(callback));

        Assert.Equal(42, MultiTargetEditorHelper.CloneElement(42));
        Assert.Equal(LinkType.TimedRotu, MultiTargetEditorHelper.CloneElement(LinkType.TimedRotu));
        Assert.Equal(12.34m, MultiTargetEditorHelper.CloneElement(12.34m));

        var dt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        Assert.Equal(dt, MultiTargetEditorHelper.CloneElement(dt));

        var dto = new DateTimeOffset(dt);
        Assert.Equal(dto, MultiTargetEditorHelper.CloneElement(dto));

        var ts = TimeSpan.FromSeconds(15);
        Assert.Equal(ts, MultiTargetEditorHelper.CloneElement(ts));

        var guid = Guid.NewGuid();
        Assert.Equal(guid, MultiTargetEditorHelper.CloneElement(guid));

        var immutableNumbers = ImmutableArray.Create(1, 2, 3);
        object boxedImmutableNumbers = immutableNumbers;
        Assert.Same(boxedImmutableNumbers, MultiTargetEditorHelper.CloneElement(boxedImmutableNumbers));

        var immutableStruct = new ImmutableCompositeStruct(7, "ok", 0x12345678u, immutableNumbers);
        object boxedImmutableStruct = immutableStruct;
        Assert.Same(boxedImmutableStruct, MultiTargetEditorHelper.CloneElement(boxedImmutableStruct));
    }

    [Fact]
    public void CloneElement_Link_ReturnsIsolatedCopyWithMatchingFields()
    {
        var original = new Link(GameVersion.BFBB)
        {
            TargetAsset = 0xAABBCCDDu,
            EventReceiveID = 11,
            EventSendID = 22,
            Parameter1 = 0x01020304u,
            Parameter2 = 0x05060708u,
            Parameter3 = 0x090A0B0Cu,
            Parameter4 = 0x0D0E0F10u,
            ParameterKind1 = LinkParameterKind.Int,
            ParameterKind2 = LinkParameterKind.Float,
            ParameterKind3 = LinkParameterKind.AssetId,
            ParameterKind4 = LinkParameterKind.Raw,
            ArgumentAsset = 0x11223344u,
            SourceCheckAsset = 0x55667788u,
            Time = 3.5f,
            Flags = 99,
            Enabled = false,
            LinkType = LinkType.TimedRotu
        };

        var clone = Assert.IsType<Link>(MultiTargetEditorHelper.CloneElement(original));

        Assert.NotSame(original, clone);
        Assert.Equal(original.TargetAsset, clone.TargetAsset);
        Assert.Equal(original.EventReceiveID, clone.EventReceiveID);
        Assert.Equal(original.EventSendID, clone.EventSendID);
        Assert.Equal(original.Parameter1, clone.Parameter1);
        Assert.Equal(original.Parameter2, clone.Parameter2);
        Assert.Equal(original.Parameter3, clone.Parameter3);
        Assert.Equal(original.Parameter4, clone.Parameter4);
        Assert.Equal(original.ParameterKind1, clone.ParameterKind1);
        Assert.Equal(original.ParameterKind2, clone.ParameterKind2);
        Assert.Equal(original.ParameterKind3, clone.ParameterKind3);
        Assert.Equal(original.ParameterKind4, clone.ParameterKind4);
        Assert.Equal(original.ArgumentAsset, clone.ArgumentAsset);
        Assert.Equal(original.SourceCheckAsset, clone.SourceCheckAsset);
        Assert.Equal(original.Time, clone.Time);
        Assert.Equal(original.Flags, clone.Flags);
        Assert.Equal(original.Enabled, clone.Enabled);
        Assert.Equal(original.LinkType, clone.LinkType);

        clone.TargetAsset = 0xDEADBEEFu;
        clone.Time = 99.0f;
        clone.Enabled = true;

        Assert.Equal((AssetID)0xAABBCCDDu, original.TargetAsset);
        Assert.Equal(3.5f, original.Time);
        Assert.False(original.Enabled);
    }

    [Fact]
    public void CloneElement_CompositeWithInheritedPrivateFields_DeepClonesFullHierarchy()
    {
        var original = new DerivedComposite(
            new MutableLeaf { Value = 10, Name = "base" },
            123,
            new MutableLeaf { Value = 20, Name = "derived" },
            [1, 2, 3]);

        var clone = Assert.IsType<DerivedComposite>(MultiTargetEditorHelper.CloneElement(original));

        Assert.NotSame(original, clone);
        Assert.Equal(123, clone.GetPrivateBaseNumber());
        Assert.NotSame(original.GetPrivateBaseLeaf(), clone.GetPrivateBaseLeaf());
        Assert.Equal(10, clone.GetPrivateBaseLeaf().Value);
        Assert.Equal("base", clone.GetPrivateBaseLeaf().Name);
        Assert.NotSame(original.GetPrivateDerivedLeaf(), clone.GetPrivateDerivedLeaf());
        Assert.Equal(20, clone.GetPrivateDerivedLeaf().Value);
        Assert.NotSame(original.Scores, clone.Scores);
        Assert.Equal(new[] { 1, 2, 3 }, clone.Scores);

        clone.GetPrivateBaseLeaf().Value = 999;
        clone.GetPrivateDerivedLeaf().Value = 888;
        clone.Scores[0] = 777;

        Assert.Equal(10, original.GetPrivateBaseLeaf().Value);
        Assert.Equal(20, original.GetPrivateDerivedLeaf().Value);
        Assert.Equal(1, original.Scores[0]);
    }

    [Fact]
    public void CloneElement_CyclicGraph_PreservesCyclesWithoutInfiniteRecursion()
    {
        var a = new CyclicNode { Name = "A" };
        var b = new CyclicNode { Name = "B" };
        a.Self = a;
        a.Next = b;
        b.Self = b;
        b.Next = a;

        var clonedA = Assert.IsType<CyclicNode>(MultiTargetEditorHelper.CloneElement(a));

        Assert.NotSame(a, clonedA);
        Assert.Same(clonedA, clonedA.Self);
        Assert.NotSame(b, clonedA.Next);
        Assert.Same(clonedA.Next, clonedA.Next.Self);
        Assert.Same(clonedA, clonedA.Next.Next);
        Assert.Equal("A", clonedA.Name);
        Assert.Equal("B", clonedA.Next.Name);
    }

    [Fact]
    public void CloneElement_SharedDiamondReferences_PreservesGraphIdentity()
    {
        var shared = new MutableLeaf { Value = 55, Name = "shared" };
        var root = new DiamondRoot { Left = shared, Right = shared };

        var clone = Assert.IsType<DiamondRoot>(MultiTargetEditorHelper.CloneElement(root));

        Assert.NotSame(root, clone);
        Assert.NotSame(shared, clone.Left);
        Assert.Same(clone.Left, clone.Right);
        Assert.Equal(55, clone.Left.Value);

        clone.Left.Value = 100;
        Assert.Equal(100, clone.Right.Value);
        Assert.Equal(55, shared.Value);
    }

    [Fact]
    public void CloneElement_Arrays_HandlesImmutableMutableAndMultiDimensionalArrays()
    {
        int[] intArray = [1, 2, 3];
        var clonedIntArray = Assert.IsType<int[]>(MultiTargetEditorHelper.CloneElement(intArray));
        Assert.NotSame(intArray, clonedIntArray);
        Assert.Equal(intArray, clonedIntArray);
        clonedIntArray[0] = 99;
        Assert.Equal(1, intArray[0]);

        string[,] stringGrid = { { "a", "b" }, { "c", "d" } };
        var clonedStringGrid = Assert.IsType<string[,]>(MultiTargetEditorHelper.CloneElement(stringGrid));
        Assert.NotSame(stringGrid, clonedStringGrid);
        Assert.Equal("a", clonedStringGrid[0, 0]);
        Assert.Equal("d", clonedStringGrid[1, 1]);
        clonedStringGrid[0, 0] = "z";
        Assert.Equal("a", stringGrid[0, 0]);

        var sharedLeaf = new MutableLeaf { Value = 7, Name = "cell" };
        var mutableGrid = new MutableLeaf[2, 2]
        {
            { sharedLeaf, new MutableLeaf { Value = 8, Name = "other" } },
            { null, sharedLeaf }
        };
        var clonedMutableGrid = Assert.IsType<MutableLeaf[,]>(MultiTargetEditorHelper.CloneElement(mutableGrid));
        Assert.NotSame(mutableGrid, clonedMutableGrid);
        Assert.NotSame(sharedLeaf, clonedMutableGrid[0, 0]);
        Assert.Same(clonedMutableGrid[0, 0], clonedMutableGrid[1, 1]);
        Assert.NotSame(mutableGrid[0, 1], clonedMutableGrid[0, 1]);
        Assert.Equal(8, clonedMutableGrid[0, 1].Value);
        Assert.Null(clonedMutableGrid[1, 0]);

        clonedMutableGrid[0, 0].Value = 42;
        Assert.Equal(42, clonedMutableGrid[1, 1].Value);
        Assert.Equal(7, sharedLeaf.Value);
    }

    [Fact]
    public void CloneElement_ImmutableArrayWithMutableElements_DeepClonesElements()
    {
        var leaf1 = new MutableLeaf { Value = 1, Name = "one" };
        var leaf2 = new MutableLeaf { Value = 2, Name = "two" };
        ImmutableArray<MutableLeaf> original = ImmutableArray.Create(leaf1, leaf2);

        var cloned = Assert.IsType<ImmutableArray<MutableLeaf>>(MultiTargetEditorHelper.CloneElement(original));

        Assert.Equal(2, cloned.Length);
        Assert.NotSame(leaf1, cloned[0]);
        Assert.NotSame(leaf2, cloned[1]);
        Assert.Equal(1, cloned[0].Value);
        Assert.Equal(2, cloned[1].Value);

        cloned[0].Value = 100;
        Assert.Equal(1, leaf1.Value);

        ImmutableArray<MutableLeaf> defaultArray = default;
        var clonedDefault = Assert.IsType<ImmutableArray<MutableLeaf>>(MultiTargetEditorHelper.CloneElement(defaultArray));
        Assert.True(clonedDefault.IsDefault);
    }

    [Fact]
    public void CloneElement_SelfReferentialAndMutuallyRecursiveStructs_HandleCyclesWithoutPoisoningCache()
    {
        var immutableTree = new ImmutableSelfReferentialStruct
        {
            Value = 1,
            Children = ImmutableArray.Create(new ImmutableSelfReferentialStruct
            {
                Value = 2,
                Children = ImmutableArray<ImmutableSelfReferentialStruct>.Empty
            })
        };
        object boxedImmutableTree = immutableTree;
        Assert.Same(boxedImmutableTree, MultiTargetEditorHelper.CloneElement(boxedImmutableTree));

        var mutableLeaf = new MutableLeaf { Value = 5, Name = "root" };
        var childLeaf = new MutableLeaf { Value = 6, Name = "child" };
        var mutableTree = new MutableSelfReferentialStruct
        {
            Payload = mutableLeaf,
            Children = ImmutableArray.Create(new MutableSelfReferentialStruct
            {
                Payload = childLeaf,
                Children = ImmutableArray<MutableSelfReferentialStruct>.Empty
            })
        };

        var clonedMutableTree = Assert.IsType<MutableSelfReferentialStruct>(MultiTargetEditorHelper.CloneElement(mutableTree));
        Assert.NotSame(mutableLeaf, clonedMutableTree.Payload);
        Assert.NotSame(childLeaf, clonedMutableTree.Children[0].Payload);
        Assert.Equal(5, clonedMutableTree.Payload.Value);
        Assert.Equal(6, clonedMutableTree.Children[0].Payload.Value);

        clonedMutableTree.Children[0].Payload.Value = 600;
        Assert.Equal(6, childLeaf.Value);

        // Evaluating MutableSelfReferentialStruct first must not prematurely cache ImmutableArray<MutableSelfReferentialStruct> as immutable.
        ImmutableArray<MutableSelfReferentialStruct> arrayOfMutableTrees = ImmutableArray.Create(mutableTree);
        var clonedArray = Assert.IsType<ImmutableArray<MutableSelfReferentialStruct>>(
            MultiTargetEditorHelper.CloneElement(arrayOfMutableTrees));
        Assert.NotSame(mutableLeaf, clonedArray[0].Payload);
        Assert.NotSame(childLeaf, clonedArray[0].Children[0].Payload);
        clonedArray[0].Payload.Value = 500;
        Assert.Equal(5, mutableLeaf.Value);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void CloneElement_WarmedLinkFastPath_ExcludesPerCallDictionaryAndReflectionAllocations()
    {
        const int Iterations = 1_000;
        var link = new Link(GameVersion.BFBB)
        {
            TargetAsset = 0x12345678u,
            EventReceiveID = 3,
            EventSendID = 4,
            Parameter1 = 0x00000001u,
            Time = 1.5f,
            Enabled = true
        };

        // Warm caches and JIT before measuring steady-state allocations.
        for (int i = 0; i < 32; i++)
            _ = MultiTargetEditorHelper.CloneElement(link);

        long minAllocated = long.MaxValue;
        for (int trial = 0; trial < 8; trial++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < Iterations; i++)
            {
                _ = MultiTargetEditorHelper.CloneElement(link);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        // Uncached reflection + per-call Dictionary<object, object> allocates ~896 bytes/call (~896,000 B for 1,000 clones).
        // With cached reflection and the zero-mutable-field fast path, only the shallow Link copy itself (~88 B) is allocated.
        Assert.True(
            minAllocated > 0 && minAllocated <= 160_000,
            $"Expected 1,000 warmed Link clones to allocate only the Link copies (<= 160,000 B), but measured {minAllocated:N0} B.");
    }

    [Fact]
    public void MultiTargetValueCloner_CloneElement_DirectlyHandlesImmutableCyclesMultiDimensionalArraysAndParity()
    {
        Assert.Null(MultiTargetValueCloner.CloneElement(null));
        Assert.Null(MultiTargetEditorHelper.CloneElement(null));

        string text = "direct-cloner";
        Assert.Same(text, MultiTargetValueCloner.CloneElement(text));
        Assert.Same(text, MultiTargetEditorHelper.CloneElement(text));

        var immutableStruct = new ImmutableCompositeStruct(3, "imm", 0xCAFEBABEu, ImmutableArray.Create(4, 5));
        object boxedImmutable = immutableStruct;
        Assert.Same(boxedImmutable, MultiTargetValueCloner.CloneElement(boxedImmutable));
        Assert.Same(boxedImmutable, MultiTargetEditorHelper.CloneElement(boxedImmutable));

        var nodeA = new CyclicNode { Name = "NodeA" };
        var nodeB = new CyclicNode { Name = "NodeB" };
        nodeA.Self = nodeA;
        nodeA.Next = nodeB;
        nodeB.Self = nodeB;
        nodeB.Next = nodeA;

        var directCyclic = Assert.IsType<CyclicNode>(MultiTargetValueCloner.CloneElement(nodeA));
        var forwardedCyclic = Assert.IsType<CyclicNode>(MultiTargetEditorHelper.CloneElement(nodeA));

        Assert.NotSame(nodeA, directCyclic);
        Assert.NotSame(nodeA, forwardedCyclic);
        Assert.NotSame(directCyclic, forwardedCyclic);
        Assert.Same(directCyclic, directCyclic.Self);
        Assert.Same(directCyclic, directCyclic.Next.Next);
        Assert.Same(forwardedCyclic, forwardedCyclic.Self);
        Assert.Same(forwardedCyclic, forwardedCyclic.Next.Next);
        Assert.Equal("NodeA", directCyclic.Name);
        Assert.Equal("NodeB", directCyclic.Next.Name);
        Assert.Equal(directCyclic.Name, forwardedCyclic.Name);
        Assert.Equal(directCyclic.Next.Name, forwardedCyclic.Next.Name);

        var sharedLeaf = new MutableLeaf { Value = 12, Name = "shared" };
        Array nonZeroLowerBound = Array.CreateInstance(typeof(MutableLeaf), [2, 2], [1, 2]);
        nonZeroLowerBound.SetValue(sharedLeaf, 1, 2);
        nonZeroLowerBound.SetValue(new MutableLeaf { Value = 34, Name = "unique" }, 1, 3);
        nonZeroLowerBound.SetValue(sharedLeaf, 2, 3);

        var directArray = Assert.IsAssignableFrom<Array>(MultiTargetValueCloner.CloneElement(nonZeroLowerBound));
        var forwardedArray = Assert.IsAssignableFrom<Array>(MultiTargetEditorHelper.CloneElement(nonZeroLowerBound));

        Assert.Equal(1, directArray.GetLowerBound(0));
        Assert.Equal(2, directArray.GetLowerBound(1));
        Assert.Equal(1, forwardedArray.GetLowerBound(0));
        Assert.Equal(2, forwardedArray.GetLowerBound(1));

        var directCell00 = Assert.IsType<MutableLeaf>(directArray.GetValue(1, 2));
        var directCell11 = Assert.IsType<MutableLeaf>(directArray.GetValue(2, 3));
        var forwardedCell00 = Assert.IsType<MutableLeaf>(forwardedArray.GetValue(1, 2));
        var forwardedCell11 = Assert.IsType<MutableLeaf>(forwardedArray.GetValue(2, 3));

        Assert.NotSame(sharedLeaf, directCell00);
        Assert.Same(directCell00, directCell11);
        Assert.NotSame(sharedLeaf, forwardedCell00);
        Assert.Same(forwardedCell00, forwardedCell11);
        Assert.NotSame(directCell00, forwardedCell00);
        Assert.Null(directArray.GetValue(2, 2));
        Assert.Null(forwardedArray.GetValue(2, 2));

        directCell00.Value = 77;
        Assert.Equal(77, directCell11.Value);
        Assert.Equal(12, forwardedCell00.Value);
        Assert.Equal(12, sharedLeaf.Value);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void MultiTargetValueCloner_CloneElement_WarmedLinkFastPath_ExcludesPerCallDictionaryAndReflectionAllocations()
    {
        const int Iterations = 1_000;
        var link = new Link(GameVersion.BFBB)
        {
            TargetAsset = 0x12345678u,
            EventReceiveID = 3,
            EventSendID = 4,
            Parameter1 = 0x00000001u,
            Time = 1.5f,
            Enabled = true
        };

        for (int i = 0; i < 32; i++)
            _ = MultiTargetValueCloner.CloneElement(link);

        long minAllocated = long.MaxValue;
        for (int trial = 0; trial < 8; trial++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < Iterations; i++)
            {
                _ = MultiTargetValueCloner.CloneElement(link);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        Assert.True(
            minAllocated > 0 && minAllocated <= 160_000,
            $"Expected 1,000 warmed MultiTargetValueCloner Link clones to allocate <= 160,000 B, but measured {minAllocated:N0} B.");
    }
}
