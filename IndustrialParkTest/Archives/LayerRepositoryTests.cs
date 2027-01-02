using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.Undo.Actions;

namespace IndustrialParkTest.Archives;

public class LayerRepositoryTests
{
    [Fact]
    public void AddAssetAndGetLayerFromAssetID_TracksLowestIndexAndIgnoresDuplicatesInSameLayer()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.Add(LayerType.Model);
        repo.Add(LayerType.Texture);

        var addedEvents = new List<(int Layer, uint AssetID)>();
        repo.LayerAssetAdded += (layer, id) => addedEvents.Add((layer, id));

        repo.AddAsset(1, 0x100u);
        repo.AddAsset(1, 0x100u); // duplicate in same layer -> no-op
        repo.AddAsset(99, 0x200u); // invalid layer -> no-op
        repo.AddAsset(-1, 0x300u); // invalid layer -> no-op

        Assert.Equal(1, repo.GetLayerFromAssetID(0x100u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(0x200u));
        Assert.Equal([0x100u], repo.GetLayerAssetIDs(1));
        Assert.Equal([(1, 0x100u)], addedEvents);

        // Cross-layer duplicate: adding to higher layer keeps lower index
        repo.AddAsset(2, 0x100u);
        Assert.Equal(1, repo.GetLayerFromAssetID(0x100u));
        Assert.Equal([0x100u], repo.GetLayerAssetIDs(2));
        Assert.Equal(2, addedEvents.Count);

        // Re-adding to higher layer is still a no-op
        repo.AddAsset(2, 0x100u);
        Assert.Equal([0x100u], repo.GetLayerAssetIDs(2));
        Assert.Equal(2, addedEvents.Count);

        // Cross-layer duplicate: adding to lower layer updates index to lower layer
        repo.AddAsset(0, 0x100u);
        Assert.Equal(0, repo.GetLayerFromAssetID(0x100u));
        Assert.Equal([0x100u], repo.GetLayerAssetIDs(0));
        Assert.Equal(3, addedEvents.Count);
    }

    [Fact]
    public void RemoveAsset_RemovesFromLowestLayerAndPromotesDuplicates()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.Add(LayerType.Model);
        repo.Add(LayerType.Texture);

        repo.AddAsset(0, 0x10u);
        repo.AddAsset(2, 0x10u);
        repo.AddAsset(1, 0x20u);

        var removedEvents = new List<(int Layer, uint AssetID, int ObservedLookup)>();
        repo.LayerAssetRemoved += (layer, id) =>
            removedEvents.Add((layer, id, repo.GetLayerFromAssetID(id)));

        Assert.False(repo.RemoveAsset(0x999u));

        // Removing 0x20 removes it completely
        Assert.True(repo.RemoveAsset(0x20u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(0x20u));
        Assert.Empty(repo.GetLayerAssetIDs(1));

        // First removal of 0x10 removes from layer 0 and promotes to layer 2
        Assert.True(repo.RemoveAsset(0x10u));
        Assert.Equal(2, repo.GetLayerFromAssetID(0x10u));
        Assert.Empty(repo.GetLayerAssetIDs(0));
        Assert.Equal([0x10u], repo.GetLayerAssetIDs(2));

        // Second removal of 0x10 removes from layer 2
        Assert.True(repo.RemoveAsset(0x10u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(0x10u));
        Assert.Empty(repo.GetLayerAssetIDs(2));

        Assert.False(repo.RemoveAsset(0x10u));

        Assert.Equal(
            [(1, 0x20u, -1), (0, 0x10u, 2), (2, 0x10u, -1)],
            removedEvents);
    }

    [Fact]
    public void ArchiveEntryConstructor_IndexesLoadedAssetsAndHandlesSameLayerDuplicates()
    {
        var entries = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [1u, 2u, 2u] },
            new() { Type = LayerType.Model, AssetIds = [2u, 3u] },
            new() { Type = LayerType.Texture, AssetIds = [4u] }
        };

        var repo = new LayerRepository(entries, i => $"L{i}");

        Assert.Equal(0, repo.GetLayerFromAssetID(1u));
        Assert.Equal(0, repo.GetLayerFromAssetID(2u));
        Assert.Equal(1, repo.GetLayerFromAssetID(3u));
        Assert.Equal(2, repo.GetLayerFromAssetID(4u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(5u));

        // Remove first duplicate of 2u in layer 0 -> still in layer 0
        Assert.True(repo.RemoveAsset(2u));
        Assert.Equal(0, repo.GetLayerFromAssetID(2u));

        // Remove second duplicate of 2u in layer 0 -> promoted to layer 1
        Assert.True(repo.RemoveAsset(2u));
        Assert.Equal(1, repo.GetLayerFromAssetID(2u));

        // Remove last copy of 2u in layer 1 -> gone
        Assert.True(repo.RemoveAsset(2u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(2u));
    }

    [Fact]
    public void AddAtMiddleIndex_ShiftsReverseIndexBeforeLayerAddedEvent()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.Add(LayerType.Model);
        repo.AddAsset(0, 10u);
        repo.AddAsset(1, 20u);

        int observed10 = -2;
        int observed20 = -2;
        repo.LayerAdded += _ =>
        {
            observed10 = repo.GetLayerFromAssetID(10u);
            observed20 = repo.GetLayerFromAssetID(20u);
        };

        int insertedIndex = repo.Add(LayerType.Texture, 1);

        Assert.Equal(1, insertedIndex);
        Assert.Equal(0, observed10);
        Assert.Equal(2, observed20);
        Assert.Equal(0, repo.GetLayerFromAssetID(10u));
        Assert.Equal(2, repo.GetLayerFromAssetID(20u));

        // Insert at 0 shifts everything right
        repo.Add(LayerType.Animation, 0);
        Assert.Equal(1, repo.GetLayerFromAssetID(10u));
        Assert.Equal(3, repo.GetLayerFromAssetID(20u));
    }

    [Fact]
    public void AddEnumerableLayers_IndexesAppendedAssetsBeforeLayerAddedEvent()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.AddAsset(0, 1u);

        var layer1 = new Layer(LayerType.Model);
        layer1.AssetIDs.AddRange([1u, 2u]); // 1u is duplicate with layer 0
        var layer2 = new Layer(LayerType.Texture);
        layer2.AssetIDs.Add(3u);

        var observedAtEvent = new List<(int AddedIndex, int Lookup1, int Lookup2, int Lookup3)>();
        repo.LayerAdded += idx =>
            observedAtEvent.Add((
                idx,
                repo.GetLayerFromAssetID(1u),
                repo.GetLayerFromAssetID(2u),
                repo.GetLayerFromAssetID(3u)));

        repo.Add(layer1, layer2);

        Assert.Equal(0, repo.GetLayerFromAssetID(1u));
        Assert.Equal(1, repo.GetLayerFromAssetID(2u));
        Assert.Equal(2, repo.GetLayerFromAssetID(3u));
        Assert.Equal(
            [(1, 0, 1, -1), (2, 0, 1, 2)],
            observedAtEvent);
    }

    [Fact]
    public void RemoveLayer_FiresEventBeforeRemovalAndRebuildsIndexAfter()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.Add(LayerType.Model);
        repo.Add(LayerType.Texture);

        repo.AddAsset(0, 1u);
        repo.AddAsset(1, 2u);
        repo.AddAsset(2, 2u); // duplicate in layer 2
        repo.AddAsset(2, 3u);

        int observedDuringEvent = -2;
        int countDuringEvent = -1;
        repo.LayerRemoved += idx =>
        {
            observedDuringEvent = repo.GetLayerFromAssetID(2u);
            countDuringEvent = repo.GetLayerAssetIDs(idx).Count;
        };

        repo.RemoveLayer(1);

        Assert.Equal(1, observedDuringEvent);
        Assert.Equal(1, countDuringEvent);
        Assert.Equal(0, repo.GetLayerFromAssetID(1u));
        Assert.Equal(1, repo.GetLayerFromAssetID(2u)); // promoted from old layer 2 -> new layer 1
        Assert.Equal(1, repo.GetLayerFromAssetID(3u));
    }

    [Fact]
    public void RemoveLayersOfType_KeepsIndexConsistentAcrossMultipleRemovals()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Texture); // 0
        repo.Add(LayerType.Default); // 1
        repo.Add(LayerType.Texture); // 2
        repo.Add(LayerType.Model);   // 3

        repo.AddAsset(0, 10u);
        repo.AddAsset(1, 20u);
        repo.AddAsset(2, 30u);
        repo.AddAsset(3, 40u);

        var observations = new List<(int RemovedIdx, int Lookup20, int Lookup40)>();
        repo.LayerRemoved += idx =>
            observations.Add((idx, repo.GetLayerFromAssetID(20u), repo.GetLayerFromAssetID(40u)));

        repo.RemoveLayersOfType(LayerType.Texture);

        // First removal sees old indices (1 and 3); second removal sees shifted indices (0 and 2)
        Assert.Equal([(0, 1, 3), (1, 0, 2)], observations);
        Assert.Equal(-1, repo.GetLayerFromAssetID(10u));
        Assert.Equal(0, repo.GetLayerFromAssetID(20u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(30u));
        Assert.Equal(1, repo.GetLayerFromAssetID(40u));
    }

    [Fact]
    public void ClearLayers_ClearsReverseIndexAfterEvents()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.Add(LayerType.Model);
        repo.AddAsset(0, 1u);
        repo.AddAsset(1, 2u);

        var removedIndices = new List<int>();
        repo.LayerRemoved += idx => removedIndices.Add(idx);

        repo.ClearLayers();

        Assert.Equal([1, 0], removedIndices);
        Assert.Equal(0, repo.LayerCount);
        Assert.Equal(-1, repo.GetLayerFromAssetID(1u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(2u));
    }

    [Fact]
    public void SwapLayersMoveUpAndMoveDown_UpdateIndicesBeforeLayerSwappedEvent()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.Add(LayerType.Model);
        repo.Add(LayerType.Texture);

        repo.AddAsset(0, 100u);
        repo.AddAsset(1, 200u);
        repo.AddAsset(2, 300u);

        var eventSnapshots = new List<(int I1, int I2, int L100, int L200, int L300)>();
        repo.LayerSwapped += (i1, i2) =>
            eventSnapshots.Add((
                i1,
                i2,
                repo.GetLayerFromAssetID(100u),
                repo.GetLayerFromAssetID(200u),
                repo.GetLayerFromAssetID(300u)));

        Assert.True(repo.SwapLayers(0, 2));
        Assert.Equal(2, repo.GetLayerFromAssetID(100u));
        Assert.Equal(1, repo.GetLayerFromAssetID(200u));
        Assert.Equal(0, repo.GetLayerFromAssetID(300u));

        Assert.True(repo.MoveLayerUp(2)); // swaps 2 and 1 -> [300, 100, 200]
        Assert.Equal(1, repo.GetLayerFromAssetID(100u));
        Assert.Equal(2, repo.GetLayerFromAssetID(200u));
        Assert.Equal(0, repo.GetLayerFromAssetID(300u));

        Assert.True(repo.MoveLayerDown(0)); // swaps 0 and 1 -> [100, 300, 200]
        Assert.Equal(0, repo.GetLayerFromAssetID(100u));
        Assert.Equal(2, repo.GetLayerFromAssetID(200u));
        Assert.Equal(1, repo.GetLayerFromAssetID(300u));

        Assert.True(repo.SwapLayers(1, 1)); // self-swap
        Assert.False(repo.MoveLayerUp(0));  // out of bounds
        Assert.False(repo.MoveLayerDown(2)); // out of bounds

        Assert.Equal(
            [
                (0, 2, 2, 1, 0),
                (2, 1, 1, 2, 0),
                (0, 1, 0, 2, 1),
                (1, 1, 0, 2, 1)
            ],
            eventSnapshots);
    }

    [Fact]
    public void SwapLayers_WithCrossLayerDuplicates_PreservesLowestIndexSemantics()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default); // 0
        repo.Add(LayerType.Model);   // 1
        repo.Add(LayerType.Texture); // 2

        repo.AddAsset(0, 1u);
        repo.AddAsset(1, 1u); // duplicate in intermediate layer 1
        repo.AddAsset(2, 2u);

        Assert.Equal(0, repo.GetLayerFromAssetID(1u));

        // Swapping 0 and 2 moves layer 0's copy of 1u to layer 2; lowest copy is now layer 1
        Assert.True(repo.SwapLayers(0, 2));
        Assert.Equal(0, repo.GetLayerFromAssetID(2u));
        Assert.Equal(1, repo.GetLayerFromAssetID(1u));
    }

    [Fact]
    public void SetLayerIndices_RebuildsReverseIndexBeforeEvent()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.Add(LayerType.Model);
        repo.Add(LayerType.Texture);
        repo.AddAsset(0, 1u);
        repo.AddAsset(1, 2u);
        repo.AddAsset(2, 3u);

        int[] observed = null;
        repo.LayerIndicesSet += _ =>
            observed = [repo.GetLayerFromAssetID(1u), repo.GetLayerFromAssetID(2u), repo.GetLayerFromAssetID(3u)];

        // Permutation: old 0->2, old 1->0, old 2->1
        repo.SetLayerIndices([2, 0, 1]);

        Assert.Equal([2, 0, 1], observed);
        Assert.Equal(2, repo.GetLayerFromAssetID(1u));
        Assert.Equal(0, repo.GetLayerFromAssetID(2u));
        Assert.Equal(1, repo.GetLayerFromAssetID(3u));
    }

    [Fact]
    public void SetLayers_RebuildsReverseIndexBeforeLayerAddedEvents()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.AddAsset(0, 1u);

        var newLayer0 = new Layer(LayerType.Texture);
        newLayer0.AssetIDs.Add(10u);
        var newLayer1 = new Layer(LayerType.Model);
        newLayer1.AssetIDs.Add(20u);

        int removedLookup1 = -2;
        repo.LayerRemoved += _ => removedLookup1 = repo.GetLayerFromAssetID(1u);

        var addedObservations = new List<(int Idx, int L1, int L10, int L20)>();
        repo.LayerAdded += idx =>
            addedObservations.Add((
                idx,
                repo.GetLayerFromAssetID(1u),
                repo.GetLayerFromAssetID(10u),
                repo.GetLayerFromAssetID(20u)));

        repo.SetLayers([newLayer0, newLayer1]);

        Assert.Equal(0, removedLookup1);
        Assert.Equal([(0, -1, 0, 1), (1, -1, 0, 1)], addedObservations);
        Assert.Equal(-1, repo.GetLayerFromAssetID(1u));
        Assert.Equal(0, repo.GetLayerFromAssetID(10u));
        Assert.Equal(1, repo.GetLayerFromAssetID(20u));
    }

    [Fact]
    public void SortLayers_RebuildsReverseIndexBeforeLayerIndicesSetEvent()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.SRAM);    // sorts later in BFBB
        repo.Add(LayerType.Texture); // sorts earlier in BFBB
        repo.Add(LayerType.Default);

        repo.AddAsset(0, 1u);
        repo.AddAsset(1, 2u);
        repo.AddAsset(2, 3u);

        int[] observed = null;
        repo.LayerIndicesSet += _ =>
            observed = [repo.GetLayerFromAssetID(1u), repo.GetLayerFromAssetID(2u), repo.GetLayerFromAssetID(3u)];

        repo.SortLayers(GameVersion.BFBB);

        int expected1 = Enumerable.Range(0, repo.LayerCount).First(i => repo.GetLayerAssetIDs(i).Contains(1u));
        int expected2 = Enumerable.Range(0, repo.LayerCount).First(i => repo.GetLayerAssetIDs(i).Contains(2u));
        int expected3 = Enumerable.Range(0, repo.LayerCount).First(i => repo.GetLayerAssetIDs(i).Contains(3u));

        Assert.Equal([expected1, expected2, expected3], observed);
        Assert.Equal(expected1, repo.GetLayerFromAssetID(1u));
        Assert.Equal(expected2, repo.GetLayerFromAssetID(2u));
        Assert.Equal(expected3, repo.GetLayerFromAssetID(3u));
    }

    [Fact]
    public void AutoLayersMode_DisablesLookupsAndMutationsAndRestoresWhenDisabled()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.AddAsset(0, 42u);
        Assert.Equal(0, repo.GetLayerFromAssetID(42u));

        repo.AutoLayers = true;
        Assert.Equal(-1, repo.GetLayerFromAssetID(42u));
        Assert.Equal(-1, repo.Add(LayerType.Model));
        repo.AddAsset(0, 99u);
        Assert.False(repo.RemoveAsset(42u));

        repo.AutoLayers = false;
        Assert.Equal(0, repo.GetLayerFromAssetID(42u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(99u));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void GetLayerFromAssetID_ZeroManagedAllocationsAcross5000Assets()
    {
        const int layerCount = 10;
        const int assetCount = 5000;

        var repo = new LayerRepository(autoLayers: false);
        for (int i = 0; i < layerCount; i++)
            repo.Add(LayerType.Default);

        for (uint id = 1; id <= assetCount; id++)
            repo.AddAsset((int)((id - 1) % layerCount), id);

        long warmupSum = 0;
        for (uint id = 1; id <= assetCount; id++)
            warmupSum += repo.GetLayerFromAssetID(id);

        long sum = 0;
        AllocationAssert.ZeroBytes(
            () =>
            {
                long localSum = 0;
                for (uint id = 1; id <= assetCount; id++)
                    localSum += repo.GetLayerFromAssetID(id);
                sum = localSum;
            },
            warmupIterations: 2);

        Assert.Equal(warmupSum, sum);
        Assert.Equal(22500L, sum);
    }

    [Fact]
    public void InsertLayer_AtHeadMiddleTailAndOutOfRange_UpdatesReverseIndexAndRaisesExactIndex()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);
        repo.AddAsset(0, 10u);
        repo.RenameLayer(0, "Base");

        var events = new List<(int Index, int Lookup10, int Lookup20, int Lookup30, int Lookup40, int Lookup50, int Lookup60)>();
        repo.LayerAdded += idx => events.Add((
            idx,
            repo.GetLayerFromAssetID(10u),
            repo.GetLayerFromAssetID(20u),
            repo.GetLayerFromAssetID(30u),
            repo.GetLayerFromAssetID(40u),
            repo.GetLayerFromAssetID(50u),
            repo.GetLayerFromAssetID(60u)));

        // Insert at head (index 0)
        var headLayer = new Layer(LayerType.Texture) { LayerName = "Head", AssetIDs = [20u] };
        Assert.Equal(0, repo.Insert(0, headLayer));

        // Insert at middle (index 1) -> [Head(20), Middle(30), Base(10)]
        var middleLayer = new Layer(LayerType.Model) { LayerName = "Middle", AssetIDs = [30u] };
        Assert.Equal(1, repo.Insert(1, middleLayer));

        // Insert at tail (index == LayerCount == 3) -> [Head(20), Middle(30), Base(10), Tail(40)]
        var tailLayer = new Layer(LayerType.BSP) { LayerName = "Tail", AssetIDs = [40u] };
        Assert.Equal(3, repo.Insert(3, tailLayer));

        // Out-of-range negative index clamps to tail (index 4)
        var negLayer = new Layer(LayerType.Animation) { LayerName = "Neg", AssetIDs = [50u] };
        Assert.Equal(4, repo.Insert(-5, negLayer));

        // Out-of-range high index clamps to tail (index 5)
        var highLayer = new Layer(LayerType.SRAM) { LayerName = "High", AssetIDs = [60u] };
        Assert.Equal(5, repo.Insert(99, highLayer));

        Assert.Equal(6, repo.LayerCount);
        Assert.Equal(
            [LayerType.Texture, LayerType.Model, LayerType.Default, LayerType.BSP, LayerType.Animation, LayerType.SRAM],
            Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        Assert.Equal(
            ["Head", "Middle", "Base", "Tail", "Neg", "High"],
            Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerName).ToArray());

        Assert.Equal(0, repo.GetLayerFromAssetID(20u));
        Assert.Equal(1, repo.GetLayerFromAssetID(30u));
        Assert.Equal(2, repo.GetLayerFromAssetID(10u));
        Assert.Equal(3, repo.GetLayerFromAssetID(40u));
        Assert.Equal(4, repo.GetLayerFromAssetID(50u));
        Assert.Equal(5, repo.GetLayerFromAssetID(60u));

        Assert.Equal(
            [
                (0, 1, 0, -1, -1, -1, -1),
                (1, 2, 0, 1, -1, -1, -1),
                (3, 2, 0, 1, 3, -1, -1),
                (4, 2, 0, 1, 3, 4, -1),
                (5, 2, 0, 1, 3, 4, 5)
            ],
            events);
    }

    [Fact]
    public void InsertLayer_WithCrossLayerDuplicates_RebuildsLowestIndexBeforeEventAndPromotesOnRemove()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default); // 0
        repo.Add(LayerType.Texture); // 1
        repo.AddAsset(0, 100u);
        repo.AddAsset(1, 200u);

        var observations = new List<(int Index, int Lookup100, int Lookup200)>();
        repo.LayerAdded += idx => observations.Add((idx, repo.GetLayerFromAssetID(100u), repo.GetLayerFromAssetID(200u)));

        // Non-tail insert at index 0 containing duplicate 100u
        var dupHead = new Layer(LayerType.Model) { AssetIDs = [100u] };
        Assert.Equal(0, repo.Insert(0, dupHead));

        // Tail insert containing duplicate 200u
        var dupTail = new Layer(LayerType.BSP) { AssetIDs = [200u] };
        Assert.Equal(3, repo.Insert(3, dupTail));

        Assert.Equal([(0, 0, 2), (3, 0, 2)], observations);

        // Removing 100u removes from layer 0 and promotes to layer 1
        Assert.True(repo.RemoveAsset(100u));
        Assert.Equal(1, repo.GetLayerFromAssetID(100u));

        // Removing 200u removes from layer 2 and promotes to tail layer 3
        Assert.True(repo.RemoveAsset(200u));
        Assert.Equal(3, repo.GetLayerFromAssetID(200u));
    }

    [Fact]
    public void InsertLayer_GuardsAutoLayersAndNullLayer()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default);

        int eventCount = 0;
        repo.LayerAdded += _ => eventCount++;

        Assert.Equal(-1, repo.Insert(0, null));
        Assert.Equal(1, repo.LayerCount);
        Assert.Equal(0, eventCount);

        repo.AutoLayers = true;
        Assert.Equal(-1, repo.Insert(0, new Layer(LayerType.Model)));
        Assert.Equal(1, repo.LayerCount);
        Assert.Equal(0, eventCount);
    }

    [Fact]
    public void LayerAddedAction_UndoAndRedoNonTailRemovalAndInsertion_RestoresExactIndexAndAssets()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Texture);
        repo.Add(LayerType.Model);
        repo.Add(LayerType.Default);
        repo.RenameLayer(0, "Textures");
        repo.RenameLayer(1, "Models");
        repo.RenameLayer(2, "Objects");
        repo.AddAsset(0, 10u);
        repo.AddAsset(1, 20u);
        repo.AddAsset(1, 21u);
        repo.AddAsset(2, 30u);

        // Non-tail RemoveLayer(1) undo and redo
        LayerAddedAction removeAction = null;
        void OnRemoved(int idx) => removeAction = new LayerAddedAction(repo, idx, layerRemoved: true);
        repo.LayerRemoved += OnRemoved;
        repo.RemoveLayer(1);
        repo.LayerRemoved -= OnRemoved;

        Assert.NotNull(removeAction);
        Assert.Equal(2, repo.LayerCount);
        Assert.Equal([LayerType.Texture, LayerType.Default], [repo.GetLayerType(0), repo.GetLayerType(1)]);
        Assert.Equal(1, repo.GetLayerFromAssetID(30u));

        removeAction.Undo();
        Assert.Equal(3, repo.LayerCount);
        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], [repo.GetLayerType(0), repo.GetLayerType(1), repo.GetLayerType(2)]);
        Assert.Equal(["Textures", "Models", "Objects"], [repo.GetLayerName(0), repo.GetLayerName(1), repo.GetLayerName(2)]);
        Assert.Equal([20u, 21u], repo.GetLayerAssetIDs(1));
        Assert.Equal(0, repo.GetLayerFromAssetID(10u));
        Assert.Equal(1, repo.GetLayerFromAssetID(20u));
        Assert.Equal(1, repo.GetLayerFromAssetID(21u));
        Assert.Equal(2, repo.GetLayerFromAssetID(30u));

        removeAction.Redo();
        Assert.Equal(2, repo.LayerCount);
        Assert.Equal([LayerType.Texture, LayerType.Default], [repo.GetLayerType(0), repo.GetLayerType(1)]);
        Assert.Equal(["Textures", "Objects"], [repo.GetLayerName(0), repo.GetLayerName(1)]);
        Assert.Equal(-1, repo.GetLayerFromAssetID(20u));
        Assert.Equal(1, repo.GetLayerFromAssetID(30u));

        removeAction.Undo();
        Assert.Equal(3, repo.LayerCount);
        Assert.Equal(LayerType.Model, repo.GetLayerType(1));
        Assert.Equal("Models", repo.GetLayerName(1));

        // Non-tail insertion via CreateNewTextureLayer() (inserts at index 1 before Models and Objects)
        LayerAddedAction addAction = null;
        void OnAdded(int idx) => addAction = new LayerAddedAction(repo, idx, layerRemoved: false);
        repo.LayerAdded += OnAdded;
        int insertedTexIndex = repo.CreateNewTextureLayer();
        repo.LayerAdded -= OnAdded;

        Assert.Equal(1, insertedTexIndex);
        Assert.NotNull(addAction);
        Assert.Equal(4, repo.LayerCount);
        Assert.Equal(
            [LayerType.Texture, LayerType.Texture, LayerType.Model, LayerType.Default],
            Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());

        addAction.Undo();
        Assert.Equal(3, repo.LayerCount);
        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], [repo.GetLayerType(0), repo.GetLayerType(1), repo.GetLayerType(2)]);
        Assert.Equal(["Textures", "Models", "Objects"], [repo.GetLayerName(0), repo.GetLayerName(1), repo.GetLayerName(2)]);
        Assert.Equal(1, repo.GetLayerFromAssetID(20u));
        Assert.Equal(2, repo.GetLayerFromAssetID(30u));

        addAction.Redo();
        Assert.Equal(4, repo.LayerCount);
        Assert.Equal(
            [LayerType.Texture, LayerType.Texture, LayerType.Model, LayerType.Default],
            Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        Assert.Equal(["Textures", null, "Models", "Objects"], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerName).ToArray());
        Assert.Equal(2, repo.GetLayerFromAssetID(20u));
        Assert.Equal(3, repo.GetLayerFromAssetID(30u));

        // Second Undo must remove the restored texture layer at index 1, not Objects
        addAction.Undo();
        Assert.Equal(3, repo.LayerCount);
        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], [repo.GetLayerType(0), repo.GetLayerType(1), repo.GetLayerType(2)]);
        Assert.Equal(["Textures", "Models", "Objects"], [repo.GetLayerName(0), repo.GetLayerName(1), repo.GetLayerName(2)]);
    }

    private static (ArchiveTransformer Transformer, LayerRepository Layers, AssetRepository Assets, UndoBuffer UndoBuffer) CreateTransformerWithUndo(bool autoLayers)
    {
        var session = new ArchiveSession(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var assets = new AssetRepository();
        var layers = new LayerRepository(autoLayers);
        var transformer = new ArchiveTransformer(session, assets, layers, HeadlessArchiveHost.Instance);
        var undoBuffer = new UndoBuffer();

        layers.AutoLayersChanged += value => undoBuffer.AddActionToTransaction(null, new AutoLayersChangedAction(layers, value));
        layers.LayerAdded += index => undoBuffer.AddActionToTransaction(null, new LayerAddedAction(layers, index));
        layers.LayerRemoved += index => undoBuffer.AddActionToTransaction(null, new LayerAddedAction(layers, index, true));

        return (transformer, layers, assets, undoBuffer);
    }

    [Fact]
    public void SetAutoLayersTrue_UndoAndRedo_PreservesLayersNamesAssetIDsAndReverseIndex()
    {
        var (transformer, layers, _, undoBuffer) = CreateTransformerWithUndo(autoLayers: false);
        layers.Add(LayerType.Texture);
        layers.Add(LayerType.Model);
        layers.Add(LayerType.Default);
        layers.RenameLayer(0, "Textures");
        layers.RenameLayer(1, "Models");
        layers.AddAsset(0, 100u);
        layers.AddAsset(1, 200u);
        layers.AddAsset(1, 201u);
        layers.AddAsset(2, 300u);

        undoBuffer.BeginTransaction(null);
        Assert.True(transformer.SetAutoLayers(true));
        undoBuffer.EndTransaction(null);

        Assert.True(layers.AutoLayers);
        Assert.Equal(0, layers.LayerCount);
        Assert.Empty(layers.GetLayerAssetIDs(0));
        Assert.Equal(-1, layers.GetLayerFromAssetID(100u));

        // Undo must flip AutoLayers back to false first, then restore every layer, name, and asset assignment
        undoBuffer.Undo();
        Assert.False(layers.AutoLayers);
        Assert.Equal(3, layers.LayerCount);
        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], [layers.GetLayerType(0), layers.GetLayerType(1), layers.GetLayerType(2)]);
        Assert.Equal(["Textures", "Models", null], [layers.GetLayerName(0), layers.GetLayerName(1), layers.GetLayerName(2)]);
        Assert.Equal([100u], layers.GetLayerAssetIDs(0));
        Assert.Equal([200u, 201u], layers.GetLayerAssetIDs(1));
        Assert.Equal([300u], layers.GetLayerAssetIDs(2));
        Assert.Equal(0, layers.GetLayerFromAssetID(100u));
        Assert.Equal(1, layers.GetLayerFromAssetID(200u));
        Assert.Equal(1, layers.GetLayerFromAssetID(201u));
        Assert.Equal(2, layers.GetLayerFromAssetID(300u));

        // Redo clears all layers and re-enables AutoLayers
        undoBuffer.Redo();
        Assert.True(layers.AutoLayers);
        Assert.Equal(0, layers.LayerCount);
        Assert.Equal(-1, layers.GetLayerFromAssetID(200u));

        // Second Undo restores everything identically
        undoBuffer.Undo();
        Assert.False(layers.AutoLayers);
        Assert.Equal(3, layers.LayerCount);
        Assert.Equal(["Textures", "Models", null], [layers.GetLayerName(0), layers.GetLayerName(1), layers.GetLayerName(2)]);
        Assert.Equal([200u, 201u], layers.GetLayerAssetIDs(1));
        Assert.Equal(1, layers.GetLayerFromAssetID(201u));
    }

    [Fact]
    public void SetAutoLayersFalse_UndoAndRedo_LeavesZeroStaleLayersOnUndoAndRestoresRebuiltLayersOnRedo()
    {
        var (transformer, layers, assets, undoBuffer) = CreateTransformerWithUndo(autoLayers: true);

        var texRecord = new AssetRecord("tex_auto", AssetType.Texture, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2);
        var textRecord = new AssetRecord("txt_auto", AssetType.Text, AssetFlags.SourceFile, [5, 6, 7, 8], GameVersion.BFBB, Platform.PlayStation2);
        assets.AddHost(AssetHost.FromLegacy(new AssetGeneric(texRecord), Platform.PlayStation2, -1));
        assets.AddHost(AssetHost.FromLegacy(new AssetGeneric(textRecord), Platform.PlayStation2, -1));

        undoBuffer.BeginTransaction(null);
        Assert.True(transformer.SetAutoLayers(false));
        undoBuffer.EndTransaction(null);

        Assert.False(layers.AutoLayers);
        Assert.Equal(2, layers.LayerCount);
        Assert.Equal([LayerType.Texture, LayerType.Default], [layers.GetLayerType(0), layers.GetLayerType(1)]);
        Assert.Equal([texRecord.AssetID], layers.GetLayerAssetIDs(0));
        Assert.Equal([textRecord.AssetID], layers.GetLayerAssetIDs(1));
        Assert.Equal(0, layers.GetLayerFromAssetID(texRecord.AssetID));
        Assert.Equal(1, layers.GetLayerFromAssetID(textRecord.AssetID));

        // Undo removes all rebuilt layers while AutoLayers is still false, then re-enables AutoLayers
        undoBuffer.Undo();
        Assert.True(layers.AutoLayers);
        Assert.Equal(0, layers.LayerCount);
        Assert.Equal(-1, layers.GetLayerFromAssetID(texRecord.AssetID));
        Assert.Equal(-1, layers.GetLayerFromAssetID(textRecord.AssetID));

        // Redo flips AutoLayers to false and restores all rebuilt layers
        undoBuffer.Redo();
        Assert.False(layers.AutoLayers);
        Assert.Equal(2, layers.LayerCount);
        Assert.Equal([LayerType.Texture, LayerType.Default], [layers.GetLayerType(0), layers.GetLayerType(1)]);
        Assert.Equal([texRecord.AssetID], layers.GetLayerAssetIDs(0));
        Assert.Equal([textRecord.AssetID], layers.GetLayerAssetIDs(1));
        Assert.Equal(0, layers.GetLayerFromAssetID(texRecord.AssetID));
        Assert.Equal(1, layers.GetLayerFromAssetID(textRecord.AssetID));
    }

    [Fact]
    public void SetAutoLayers_IdempotentCalls_AreNoOpsWithoutRecordingUndoActions()
    {
        var (transformer, layers, _, undoBuffer) = CreateTransformerWithUndo(autoLayers: false);
        layers.Add(LayerType.Default);
        layers.RenameLayer(0, "Objects");
        layers.AddAsset(0, 42u);

        int eventCount = 0;
        layers.AutoLayersChanged += _ => eventCount++;
        layers.LayerAdded += _ => eventCount++;
        layers.LayerRemoved += _ => eventCount++;

        undoBuffer.BeginTransaction(null);
        Assert.True(transformer.SetAutoLayers(false));
        undoBuffer.EndTransaction(null);

        Assert.Equal(0, eventCount);
        Assert.Equal(0, undoBuffer.ActionCount);
        Assert.False(layers.AutoLayers);
        Assert.Equal(1, layers.LayerCount);
        Assert.Equal("Objects", layers.GetLayerName(0));
        Assert.Equal([42u], layers.GetLayerAssetIDs(0));

        // Transition to true, then verify redundant SetAutoLayers(true) is also a no-op
        undoBuffer.BeginTransaction(null);
        Assert.True(transformer.SetAutoLayers(true));
        undoBuffer.EndTransaction(null);
        int actionsAfterToggle = undoBuffer.ActionCount;
        eventCount = 0;

        undoBuffer.BeginTransaction(null);
        Assert.True(transformer.SetAutoLayers(true));
        undoBuffer.EndTransaction(null);

        Assert.Equal(0, eventCount);
        Assert.Equal(actionsAfterToggle, undoBuffer.ActionCount);
        Assert.True(layers.AutoLayers);
        Assert.Equal(0, layers.LayerCount);
    }

    [Fact]
    public void SetAutoLayersFalse_WhenBuildLayersThrows_RollsBackCleanlyWithNoUndoActions()
    {
        var (transformer, layers, assets, undoBuffer) = CreateTransformerWithUndo(autoLayers: true);

        var jspInfo = new AssetJSP_INFO("ORPHAN_TEST_JSPINFO", GameVersion.BFBB, Platform.PlayStation2);
        var orphanBsp = new AssetRecord("ORPHAN_BSP", AssetType.BSP, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2);
        assets.AddHost(AssetHost.FromLegacy(jspInfo, Platform.PlayStation2, -1));
        assets.AddHost(AssetHost.FromLegacy(new AssetGeneric(orphanBsp), Platform.PlayStation2, -1));

        int eventCount = 0;
        layers.AutoLayersChanged += _ => eventCount++;
        layers.LayerAdded += _ => eventCount++;
        layers.LayerRemoved += _ => eventCount++;

        undoBuffer.BeginTransaction(null);
        Assert.False(transformer.SetAutoLayers(false));
        undoBuffer.EndTransaction(null);

        Assert.True(layers.AutoLayers);
        Assert.Equal(0, layers.LayerCount);
        Assert.Equal(0, eventCount);
        Assert.Equal(0, undoBuffer.ActionCount);
        Assert.False(undoBuffer.CanUndo);
    }

    [Fact]
    public void ReplaceAsset_PreservesSlotUpdatesReverseIndexOpenedOrderAndFiresEvent()
    {
        var entries = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [0x300u, 0x100u, 0x400u, 0x200u] }
        };
        var repo = new LayerRepository(entries, _ => null);

        var replacedEvents = new List<(int Layer, uint OldId, uint NewId, int OldLookup, int NewLookup)>();
        repo.LayerAssetReplaced += (layer, oldId, newId) =>
            replacedEvents.Add((layer, oldId, newId, repo.GetLayerFromAssetID(oldId), repo.GetLayerFromAssetID(newId)));

        Assert.True(repo.ReplaceAsset(0, 0x100u, 0x500u));
        Assert.Equal([0x300u, 0x500u, 0x400u, 0x200u], repo.GetLayerAssetIDs(0));
        Assert.Equal(-1, repo.GetLayerFromAssetID(0x100u));
        Assert.Equal(0, repo.GetLayerFromAssetID(0x500u));
        Assert.True(repo.ToLayerEntries().Single().KeepsOpenedOrder);
        Assert.Equal([(0, 0x100u, 0x500u, -1, 0)], replacedEvents);

        // Same-ID replacement is a no-op that succeeds without firing an extra event
        Assert.True(repo.ReplaceAsset(0, 0x500u, 0x500u));
        Assert.Single(replacedEvents);
        Assert.Equal([0x300u, 0x500u, 0x400u, 0x200u], repo.GetLayerAssetIDs(0));

        // Guard cases: invalid layer, missing old ID, duplicate target ID in same layer, and AutoLayers
        Assert.False(repo.ReplaceAsset(-1, 0x500u, 0x600u));
        Assert.False(repo.ReplaceAsset(99, 0x500u, 0x600u));
        Assert.False(repo.ReplaceAsset(0, 0x999u, 0x600u));
        Assert.False(repo.ReplaceAsset(0, 0x500u, 0x400u));
        Assert.Single(replacedEvents);

        repo.AutoLayers = true;
        Assert.False(repo.ReplaceAsset(0, 0x500u, 0x600u));
        Assert.Single(replacedEvents);
    }

    [Fact]
    public void ReplaceAsset_WithCrossLayerDuplicates_PreservesLowestIndexSemantics()
    {
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Default); // 0
        repo.Add(LayerType.Model);   // 1
        repo.Add(LayerType.Texture); // 2

        repo.AddAsset(0, 0x10u);
        repo.AddAsset(0, 0x30u);
        repo.AddAsset(2, 0x10u);

        Assert.Equal(0, repo.GetLayerFromAssetID(0x10u));

        // Replacing 0x10 in layer 0 promotes its remaining copy in layer 2
        Assert.True(repo.ReplaceAsset(0, 0x10u, 0x20u));
        Assert.Equal([0x20u, 0x30u], repo.GetLayerAssetIDs(0));
        Assert.Equal(0, repo.GetLayerFromAssetID(0x20u));
        Assert.Equal(2, repo.GetLayerFromAssetID(0x10u));

        // Replacing 0x30 in layer 0 with 0x10 updates lowest layer back to 0 and preserves promotion on remove
        Assert.True(repo.ReplaceAsset(0, 0x30u, 0x10u));
        Assert.Equal([0x20u, 0x10u], repo.GetLayerAssetIDs(0));
        Assert.Equal(0, repo.GetLayerFromAssetID(0x10u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(0x30u));

        Assert.True(repo.RemoveAsset(0x10u));
        Assert.Equal(2, repo.GetLayerFromAssetID(0x10u));
    }

    [Fact]
    public void LayerAssetReplacedAction_UndoAndRedo_PreservesSlotReverseIndexAndOpenedOrder()
    {
        var entries = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [0x300u, 0x100u, 0x400u, 0x200u] }
        };
        var repo = new LayerRepository(entries, _ => null);
        var undoBuffer = new UndoBuffer();
        repo.LayerAssetReplaced += (index, oldId, newId) =>
            undoBuffer.AddActionToTransaction(null, new LayerAssetReplacedAction(repo, index, oldId, newId));

        undoBuffer.BeginTransaction(null);
        Assert.True(repo.ReplaceAsset(0, 0x100u, 0x500u));
        undoBuffer.EndTransaction(null);

        Assert.Equal([0x300u, 0x500u, 0x400u, 0x200u], repo.GetLayerAssetIDs(0));
        Assert.True(repo.ToLayerEntries().Single().KeepsOpenedOrder);

        undoBuffer.Undo();
        Assert.Equal([0x300u, 0x100u, 0x400u, 0x200u], repo.GetLayerAssetIDs(0));
        Assert.Equal(0, repo.GetLayerFromAssetID(0x100u));
        Assert.Equal(-1, repo.GetLayerFromAssetID(0x500u));
        Assert.True(repo.ToLayerEntries().Single().KeepsOpenedOrder);

        undoBuffer.Redo();
        Assert.Equal([0x300u, 0x500u, 0x400u, 0x200u], repo.GetLayerAssetIDs(0));
        Assert.Equal(-1, repo.GetLayerFromAssetID(0x100u));
        Assert.Equal(0, repo.GetLayerFromAssetID(0x500u));
        Assert.True(repo.ToLayerEntries().Single().KeepsOpenedOrder);
    }
}
