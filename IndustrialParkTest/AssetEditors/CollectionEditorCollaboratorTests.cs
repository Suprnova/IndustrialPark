using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.AssetEditors;

public sealed class CollectionEditorCollaboratorTests
{
    private sealed class TestItem(string name)
    {
        public string Name { get; } = name;
        public override string ToString() => Name;
    }

    [Fact]
    public void TrySwapItems_UnfilteredFilteredAndSharedLists_SwapsInPlaceAndReturnsTrue()
    {
        var a = new TestItem("alpha");
        var b = new TestItem("beta");
        var c = new TestItem("gamma");
        var d = new TestItem("delta");

        // Unfiltered separate lists
        var all = new List<object> { a, b, c };
        var visible = new List<object> { a, b, c };
        Assert.True(CollectionEditorListOperations.TrySwapItems(all, visible, 0, 2));
        Assert.Equal([c, b, a], visible);
        Assert.Equal([c, b, a], all);

        // Filtered subset: swap non-adjacent backing entries while keeping hidden entries fixed
        var filteredAll = new List<object> { a, b, c, d };
        var filteredVisible = new List<object> { b, d };
        Assert.True(CollectionEditorCoordinator.TrySwapItems(filteredAll, filteredVisible, 0, 1));
        Assert.Equal([d, b], filteredVisible);
        Assert.Equal([a, d, c, b], filteredAll);

        // Shared list reference: must swap once, not double-swap
        var shared = new List<object> { a, b, c };
        Assert.True(CollectionEditorListOperations.TrySwapItems(shared, shared, 0, 1));
        Assert.Equal([b, a, c], shared);
    }

    [Fact]
    public void TrySwapItems_OutOfBoundsEqualIndicesAndMissingOrReboxedItems_ReturnsFalseWithoutMutation()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var missing = new TestItem("Missing");

        var all = new List<object> { a, b };
        var visible = new List<object> { a, b };

        // Out-of-bounds indices
        Assert.False(CollectionEditorListOperations.TrySwapItems(all, visible, -1, 0));
        Assert.False(CollectionEditorListOperations.TrySwapItems(all, visible, 0, -1));
        Assert.False(CollectionEditorListOperations.TrySwapItems(all, visible, 0, 2));
        Assert.False(CollectionEditorListOperations.TrySwapItems(all, visible, 2, 0));

        // Equal indices
        Assert.False(CollectionEditorListOperations.TrySwapItems(all, visible, 1, 1));
        Assert.Equal([a, b], all);
        Assert.Equal([a, b], visible);

        // Item absent from allItems
        var visibleWithMissing = new List<object> { a, missing };
        Assert.False(CollectionEditorListOperations.TrySwapItems(all, visibleWithMissing, 0, 1));
        Assert.Equal([a, b], all);
        Assert.Equal([a, missing], visibleWithMissing);

        // Re-boxed value type (distinct object reference from allItems)
        object boxed1 = 10;
        object boxed2 = 20;
        object reboxed2 = 20;
        Assert.False(ReferenceEquals(boxed2, reboxed2));

        var boxedAll = new List<object> { boxed1, boxed2 };
        var boxedVisible = new List<object> { boxed1, reboxed2 };
        Assert.False(CollectionEditorListOperations.TrySwapItems(boxedAll, boxedVisible, 0, 1));
        Assert.Same(boxed1, boxedAll[0]);
        Assert.Same(boxed2, boxedAll[1]);
        Assert.Same(boxed1, boxedVisible[0]);
        Assert.Same(reboxed2, boxedVisible[1]);

        // Null list arguments throw ArgumentNullException
        Assert.Throws<ArgumentNullException>((Action)(() =>
            CollectionEditorListOperations.TrySwapItems(null, visible, 0, 1)));
        Assert.Throws<ArgumentNullException>((Action)(() =>
            CollectionEditorListOperations.TrySwapItems(all, null, 0, 1)));
    }

    [Fact]
    public void TrySerializeItemsForClipboard_EmptyOrNullSelection_ReturnsFalseAndNullJson()
    {
        // Non-generic EvilHop type
        Assert.False(CollectionEditorClipboardCodec.TrySerializeItemsForClipboard(
            typeof(UIMotionCommand), Array.Empty<object>(), out string emptyEvilHopJson));
        Assert.Null(emptyEvilHopJson);

        Assert.False(CollectionEditorCoordinator.TrySerializeItemsForClipboard(
            typeof(UIMotionCommand), null, out string nullEvilHopJson));
        Assert.Null(nullEvilHopJson);

        // GenericAssetDataContainer type
        Assert.False(CollectionEditorCoordinator.TrySerializeItemsForClipboard(
            typeof(PipeInfo), Array.Empty<object>(), out string emptyGenericJson));
        Assert.Null(emptyGenericJson);

        // Non-empty selection returns true and matches SerializeItemsForClipboard
        var cmd = new UIMotionCommand.Move { DistanceX = 12f, DistanceY = 34f };
        Assert.True(CollectionEditorClipboardCodec.TrySerializeItemsForClipboard(
            typeof(UIMotionCommand), [cmd], out string serialized));
        Assert.False(string.IsNullOrWhiteSpace(serialized));
        Assert.Equal(CollectionEditorClipboardCodec.SerializeItemsForClipboard(typeof(UIMotionCommand), [cmd]), serialized);

        // Null type throws ArgumentNullException
        Assert.Throws<ArgumentNullException>((Action)(() =>
            CollectionEditorClipboardCodec.TrySerializeItemsForClipboard(null, [cmd], out _)));
    }

    [Fact]
    public void DeserializeItemsFromClipboard_NonGenericEvilHopSubtypes_RegistersTypeDescriptorProvidersAndReturnsUnwrapped()
    {
        // Polymorphic UIMotionCommand subtypes
        UIMotionCommand[] commands =
        [
            new UIMotionCommand.Move { DistanceX = 10f, DistanceY = 20f },
            new UIMotionCommand.UVScroll { AmountU = 0.5f, AmountV = -0.25f }
        ];
        string commandJson = CollectionEditorClipboardCodec.SerializeItemsForClipboard(typeof(UIMotionCommand), commands);
        List<object> pastedCommands = CollectionEditorClipboardCodec.DeserializeItemsFromClipboard(
            typeof(UIMotionCommand), GameVersion.BFBB, commandJson);

        Assert.Equal(2, pastedCommands.Count);
        foreach (object pasted in pastedCommands)
        {
            Assert.IsNotType<DynamicTypeDescriptor>(pasted);
            Type runtimeType = pasted.GetType();
            Assert.True(AssetMetadataRegistration.IsProviderRegisteredForType(runtimeType),
                $"Expected metadata provider registration for {runtimeType.FullName}.");
            Assert.NotEmpty(TypeDescriptor.GetProperties(pasted));
        }

        // Polymorphic SoundInfoAsset.SoundHeader subtypes
        SoundInfoAsset.SoundHeader[] headers =
        [
            new SoundInfoAsset.DspHeader { SoundAssetId = new AssetId(0x11111111u), SampleRate = 32000 },
            new SoundInfoAsset.WaveHeader { SoundAssetId = new AssetId(0x22222222u), SampleRate = 44100 },
            new SoundInfoAsset.VagHeader { SoundAssetId = new AssetId(0x33333333u), SampleRate = 22050 }
        ];
        string headerJson = CollectionEditorClipboardCodec.SerializeItemsForClipboard(typeof(SoundInfoAsset.SoundHeader), headers);
        List<object> pastedHeaders = CollectionEditorClipboardCodec.DeserializeItemsFromClipboard(
            typeof(SoundInfoAsset.SoundHeader), GameVersion.BFBB, headerJson);

        Assert.Equal(3, pastedHeaders.Count);
        foreach (object pasted in pastedHeaders)
        {
            Assert.IsNotType<DynamicTypeDescriptor>(pasted);
            Type runtimeType = pasted.GetType();
            Assert.True(HasRegisteredProviderInHierarchy(runtimeType),
                $"Expected metadata provider registration for {runtimeType.FullName} or its base type.");
            Assert.NotEmpty(TypeDescriptor.GetProperties(pasted));
        }
    }

    private static bool HasRegisteredProviderInHierarchy(Type type)
    {
        for (Type current = type; current != null; current = current.BaseType)
        {
            if (AssetMetadataRegistration.IsProviderRegisteredForType(current))
                return true;
        }
        return false;
    }

    [Fact]
    public void Collaborators_DirectCalls_FilterAddRemoveReorderFactoryAndClipboardBehaveConsistently()
    {
        // CollectionEditorListOperations direct calls
        var a = new TestItem("match_a");
        var b = new TestItem("other_b");
        var c = new TestItem("match_c");
        var all = new List<object> { a, b };
        var visible = CollectionEditorListOperations.FilterItems(all, "match");
        Assert.Equal([a], visible);

        List<int> added = CollectionEditorListOperations.AddItemsWithFilter(all, visible, [c], "match");
        Assert.Equal([1], added);
        Assert.Equal([a, b, c], all);
        Assert.Equal([a, c], visible);

        CollectionEditorCoordinator.ReorderResult reorder = CollectionEditorListOperations.ReorderItems(all, visible, [1], moveUp: true);
        Assert.True(reorder.Changed);
        Assert.Equal([0], reorder.NewSelectedIndices);
        Assert.Equal([c, a], visible);
        Assert.Equal([c, b, a], all);

        CollectionEditorCoordinator.RemoveResult remove = CollectionEditorListOperations.RemoveItems(all, visible, [0]);
        Assert.True(remove.Changed);
        Assert.Equal(0, remove.NewSelectedIndex);
        Assert.Equal([a], visible);
        Assert.Equal([b, a], all);

        // CollectionEditorItemFactory direct calls
        Assert.Empty(CollectionEditorItemFactory.GetValidEvilHopShrapnelKinds(GameVersion.N100F));
        Assert.Empty(CollectionEditorItemFactory.GetValidEvilHopShrapnelKinds((GameVersion)99));
        var bfbbKinds = CollectionEditorItemFactory.GetValidEvilHopShrapnelKinds(GameVersion.BFBB);
        var incrediblesKinds = CollectionEditorItemFactory.GetValidEvilHopShrapnelKinds(GameVersion.Incredibles);
        var tssmKinds = CollectionEditorItemFactory.GetValidEvilHopShrapnelKinds(GameVersion.TSSM);
        var rotuKinds = CollectionEditorItemFactory.GetValidEvilHopShrapnelKinds(GameVersion.ROTU);
        var ratatouilleKinds = CollectionEditorItemFactory.GetValidEvilHopShrapnelKinds(GameVersion.Ratatouille);

        Assert.Equal(6, bfbbKinds.Count);
        Assert.Contains(ShrapnelAsset.FragmentKind.Shrapnel, bfbbKinds);
        Assert.Contains(ShrapnelAsset.FragmentKind.Shockwave, bfbbKinds);
        Assert.DoesNotContain(ShrapnelAsset.FragmentKind.Inactive, bfbbKinds);
        Assert.DoesNotContain(ShrapnelAsset.FragmentKind.Group, bfbbKinds);
        Assert.Equal(9, incrediblesKinds.Count);
        Assert.Equal(9, tssmKinds.Count);
        Assert.Equal(12, rotuKinds.Count);
        Assert.Equal(12, ratatouilleKinds.Count);

        var bfbbParticle = CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Particle, GameVersion.BFBB);
        Assert.Equal(ShrapnelAsset.FragmentKind.Particle, bfbbParticle.Kind);
        Assert.Equal(444, bfbbParticle.Data.Length);
        Assert.All(bfbbParticle.Data, b => Assert.Equal((byte)0, b));

        Assert.Equal(476, CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Particle, GameVersion.Incredibles).Data.Length);
        Assert.Equal(480, CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Particle, GameVersion.TSSM).Data.Length);
        Assert.Equal(476, CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Particle, GameVersion.ROTU).Data.Length);
        Assert.Equal(476, CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Particle, GameVersion.Ratatouille).Data.Length);
        Assert.Equal(60, CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Shockwave, GameVersion.BFBB).Data.Length);
        Assert.Equal(8, CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Shrapnel, GameVersion.BFBB).Data.Length);

        Assert.Throws<ArgumentException>(() => CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Particle, GameVersion.N100F));
        Assert.Throws<ArgumentException>(() => CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Particle, (GameVersion)99));
        Assert.Throws<ArgumentException>(() => CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Inactive, GameVersion.BFBB));
        Assert.Throws<ArgumentException>(() => CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Group, GameVersion.BFBB));
        Assert.Throws<ArgumentException>(() => CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Explosion, GameVersion.BFBB));
        Assert.Throws<ArgumentException>(() => CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Light, GameVersion.Incredibles));
        Assert.Throws<ArgumentException>(() => CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Light, GameVersion.TSSM));

        // ShrapnelAsset.Fragment clipboard round-trip preserves Kind, Id, and exact Data bytes
        var copiedFrag = CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Shockwave, GameVersion.BFBB);
        copiedFrag.Id = new AssetId(0x64000077u);
        copiedFrag.Data[0] = 0x5A;
        copiedFrag.Data[^1] = 0xC3;
        Assert.True(CollectionEditorClipboardCodec.TrySerializeItemsForClipboard(typeof(ShrapnelAsset.Fragment), [copiedFrag], out string fragJson));
        var pastedFrags = CollectionEditorClipboardCodec.DeserializeItemsFromClipboard(typeof(ShrapnelAsset.Fragment), GameVersion.BFBB, fragJson);
        var pastedFrag = Assert.IsType<ShrapnelAsset.Fragment>(CollectionEditorCoordinator.UnwrapItemIfNeeded(Assert.Single(pastedFrags)));
        Assert.NotSame(copiedFrag, pastedFrag);
        Assert.Equal(ShrapnelAsset.FragmentKind.Shockwave, pastedFrag.Kind);
        Assert.Equal(new AssetId(0x64000077u), pastedFrag.Id);
        Assert.Equal(copiedFrag.Data, pastedFrag.Data);

        Assert.IsType<UIMotionCommand.Scale>(CollectionEditorItemFactory.CreateEvilHopUIMotionCommand(UIMotionCommand.Command.Scale));
        Assert.IsType<SoundInfoAsset.DspHeader>(CollectionEditorItemFactory.CreateEvilHopSoundHeader(Platform.GameCube));
        Assert.Equal(Platform.Xbox, CollectionEditorItemFactory.InferSoundHeaderPlatform(new object[] { new SoundInfoAsset.WaveHeader() }));
        Assert.IsType<LODTableAsset.Entry>(CollectionEditorItemFactory.CreateDefaultItem(typeof(LODTableAsset.Entry), GameVersion.BFBB));

        // CollectionEditorClipboardCodec allowlist enforcement direct call
        const string disallowed = "[{\"$type\":\"System.Diagnostics.Process, System.Diagnostics.Process\"}]";
        Assert.Throws<JsonSerializationException>((Action)(() =>
            CollectionEditorClipboardCodec.DeserializeItemsFromClipboard(typeof(UIMotionCommand), GameVersion.BFBB, disallowed)));
    }
}
