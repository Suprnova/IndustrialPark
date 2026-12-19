using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public sealed class GenericAssetDataContainerCachingTests
{
    private sealed class LeafContainer : GenericAssetDataContainer
    {
        public AssetID DirectRef { get; set; }
        public AssetID ReadOnlyRef { get; }
        public AssetID[] ArrayRefs { get; set; }
        public IEnumerable<AssetID> EnumerableRefs { get; set; }

        public LeafContainer(uint readOnlyRef = 0)
        {
            ReadOnlyRef = readOnlyRef;
        }

        public override void Serialize(EndianWriter writer) { }
    }

    private sealed class CustomHierarchyOverrideContainer : GenericAssetDataContainer
    {
        public AssetID BaseRef { get; set; }
        public uint ExtraHierarchyId { get; set; }
        public int GetHierarchyCallCount { get; private set; }

        public override List<uint> GetHierarchy()
        {
            GetHierarchyCallCount++;
            var result = base.GetHierarchy();
            if (ExtraHierarchyId != 0)
                result.Add(ExtraHierarchyId);
            return result;
        }

        public override void Serialize(EndianWriter writer) { }
    }

    private sealed class CustomHasReferenceOverrideContainer : GenericAssetDataContainer
    {
        public AssetID BaseRef { get; set; }
        public uint VirtualOnlyRef { get; set; }
        public bool SuppressBase { get; set; }
        public int HasReferenceCallCount { get; private set; }

        public override bool HasReference(uint assetID)
        {
            HasReferenceCallCount++;
            if (VirtualOnlyRef != 0 && assetID == VirtualOnlyRef)
                return true;
            return !SuppressBase && base.HasReference(assetID);
        }

        public override void Serialize(EndianWriter writer) { }
    }

    private sealed class MultiCategoryContainer : GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>, IEnumerable<AssetID>
    {
        private readonly List<GenericAssetDataContainer> _children = new();
        private readonly List<AssetID> _extraIds = new();

        public AssetID SelfRef { get; set; }

        public void AddChild(GenericAssetDataContainer child) => _children.Add(child);
        public void AddExtraId(AssetID id) => _extraIds.Add(id);

        public IEnumerator<GenericAssetDataContainer> GetEnumerator() => _children.GetEnumerator();
        IEnumerator<AssetID> IEnumerable<AssetID>.GetEnumerator() => _extraIds.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _children.GetEnumerator();

        public override void Serialize(EndianWriter writer) { }
    }

    private sealed class CompositeContainer : GenericAssetDataContainer
    {
        public AssetID PrimaryRef { get; set; }
        public AssetID ReadOnlyRef { get; }
        public AssetID[] RefArray { get; set; }
        public AssetID[] NullRefArray { get; set; }
        public IEnumerable<AssetID> LazyRefSequence { get; set; }
        public IEnumerable<AssetID> NullRefSequence { get; set; }
        public GenericAssetDataContainer SingleChild { get; set; }
        public GenericAssetDataContainer NullChild { get; set; }
        public GenericAssetDataContainer[] ChildArray { get; set; }
        public IEnumerable<GenericAssetDataContainer> LazyChildren { get; set; }
        public IEnumerable<GenericAssetDataContainer> NullChildren { get; set; }
        public MultiCategoryContainer MultiCategory { get; set; }

        // Indexer and write-only property must be ignored safely
        public AssetID this[int index] => PrimaryRef;
        public AssetID WriteOnlyRef { set => _writeOnlyBacking = value; }
        private AssetID _writeOnlyBacking;

        public CompositeContainer(uint readOnlyRef = 0)
        {
            ReadOnlyRef = readOnlyRef;
        }

        public override void Serialize(EndianWriter writer) { }
    }

    private static IEnumerable<AssetID> YieldAssetIds(params uint[] ids)
    {
        for (int i = 0; i < ids.Length; i++)
            yield return ids[i];
    }

    private static IEnumerable<GenericAssetDataContainer> YieldContainers(params GenericAssetDataContainer[] containers)
    {
        for (int i = 0; i < containers.Length; i++)
            yield return containers[i];
    }

    private static GenericAssetDataContainer[] CreateSyntheticDataset(
        int dscoCount,
        int jspInfoCount,
        int crdtCount,
        uint sharedRefA,
        uint sharedRefB)
    {
        var assets = new GenericAssetDataContainer[dscoCount + jspInfoCount + crdtCount];
        int idx = 0;

        for (int i = 0; i < dscoCount; i++)
        {
            var dsco = new AssetDSCO($"DSCO_{i:D4}")
            {
                TileName_FirstWhite = $"TILE_W_{i:D4}",
                TileName_FirstYellow = $"TILE_Y_{i:D4}",
                TileName_FirstRed = $"TILE_R_{i:D4}",
                Links =
                [
                    new Link(GameVersion.BFBB)
                    {
                        TargetAsset = sharedRefA,
                        ArgumentAsset = 0x10000000u + (uint)i,
                        SourceCheckAsset = sharedRefB,
                    },
                    new Link(GameVersion.BFBB)
                    {
                        TargetAsset = 0x11000000u + (uint)i,
                        Parameter1 = sharedRefA,
                    },
                ],
            };
            assets[idx++] = dsco;
        }

        for (int i = 0; i < jspInfoCount; i++)
        {
            var jsp = new AssetJSP_INFO($"JSP_INFO_{i:D4}", GameVersion.BFBB, Platform.GameCube)
            {
                JSP_AssetIDs =
                [
                    sharedRefA,
                    0x20000000u + (uint)i,
                    0x21000000u + (uint)i,
                ],
            };
            assets[idx++] = jsp;
        }

        for (int i = 0; i < crdtCount; i++)
        {
            var presetTex = new CreditsPreset
            {
                PresetType = PresetType.Texture,
            };
            presetTex.TextStyle_TextureFront.TextureAssetID = sharedRefA;
            presetTex.BackdropStyle_TextureBack.TextureAssetID = 0x30000000u + (uint)i;

            var presetText = new CreditsPreset
            {
                PresetType = PresetType.Textbox,
            };
            presetText.TextStyle_TextureFront.TextureAssetID = sharedRefB;

            var entry = new CreditsEntry
            {
                Presets = [presetTex, presetText],
                Titles =
                [
                    new CreditsHunk { Text = $"TITLE_{i:D4}" },
                ],
            };

            var crdt = new AssetCRDT($"CRDT_{i:D4}", GameVersion.BFBB)
            {
                CrdId = 0x31000000u + (uint)i,
                Sections = [entry],
            };
            assets[idx++] = crdt;
        }

        return assets;
    }

    private static (long MedianBytes, double MedianMs) MeasurePasses(int warmupPasses, int measuredPasses, Action pass)
    {
        for (int i = 0; i < warmupPasses; i++)
            pass();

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
    public void RealAssets_SetGame_HasReference_GetHierarchy_And_ReplaceReferences_WorkCorrectly()
    {
        const uint oldId = 0x41000001u;
        const uint newId = 0x41000099u;
        const uint otherId = 0x41000002u;
        const uint missingId = 0xDEADBEEFu;

        // AssetDSCO
        var dsco = new AssetDSCO("DSCO_TEST")
        {
            TileName_FirstWhite = "WHITE_TILE_01",
            TileName_FirstYellow = "YELLOW_TILE_01",
            TileName_FirstRed = "RED_TILE_01",
            Links =
            [
                new Link(GameVersion.BFBB) { TargetAsset = oldId, ArgumentAsset = otherId },
            ],
        };

        dsco.SetGame(GameVersion.Incredibles);
        Assert.Equal(GameVersion.Incredibles, dsco.game);
        Assert.Equal(GameVersion.Incredibles, dsco.Links[0].game);

        Assert.True(dsco.HasReference(BKDRHash.Calculate("WHITE_TILE_01")));
        Assert.True(dsco.HasReference(oldId));
        Assert.True(dsco.HasReference(otherId));
        Assert.False(dsco.HasReference(missingId));

        List<uint> dscoHierarchy = dsco.GetHierarchy();
        Assert.Contains(oldId, dscoHierarchy);
        Assert.Contains(otherId, dscoHierarchy);

        Assert.False(dsco.ReplaceReferences(0u, newId));
        Assert.True(dsco.ReplaceReferences(oldId, newId));
        Assert.Equal(newId, (uint)dsco.Links[0].TargetAsset);
        Assert.True(dsco.HasReference(newId));
        Assert.False(dsco.HasReference(oldId));

        // AssetJSP_INFO
        var jsp = new AssetJSP_INFO("JSP_INFO_TEST", GameVersion.BFBB, Platform.GameCube)
        {
            JSP_AssetIDs = [oldId, otherId, oldId],
        };

        jsp.SetGame(GameVersion.TSSM);
        Assert.Equal(GameVersion.TSSM, jsp.game);
        Assert.Equal(GameVersion.TSSM, jsp.Section1.game);
        Assert.Equal(GameVersion.TSSM, jsp.Section2.game);
        Assert.Equal(GameVersion.TSSM, jsp.Section3.game);

        Assert.True(jsp.HasReference(oldId));
        Assert.True(jsp.HasReference(otherId));
        Assert.False(jsp.HasReference(missingId));

        List<uint> jspHierarchy = jsp.GetHierarchy();
        Assert.Equal(2, jspHierarchy.Count);
        Assert.Contains(oldId, jspHierarchy);
        Assert.Contains(otherId, jspHierarchy);

        Assert.True(jsp.ReplaceReferences(oldId, newId));
        Assert.Equal(newId, (uint)jsp.JSP_AssetIDs[0]);
        Assert.Equal(otherId, (uint)jsp.JSP_AssetIDs[1]);
        Assert.Equal(newId, (uint)jsp.JSP_AssetIDs[2]);
        Assert.False(jsp.HasReference(oldId));
        Assert.True(jsp.HasReference(newId));

        // AssetCRDT
        var texPreset = new CreditsPreset { PresetType = PresetType.Texture };
        texPreset.TextStyle_TextureFront.TextureAssetID = oldId;
        texPreset.BackdropStyle_TextureBack.TextureAssetID = otherId;

        var textPreset = new CreditsPreset { PresetType = PresetType.Textbox };
        textPreset.TextStyle_TextureFront.TextureAssetID = 0x41000055u;

        var crdt = new AssetCRDT("CRDT_TEST", GameVersion.BFBB)
        {
            CrdId = oldId,
            Sections =
            [
                new CreditsEntry
                {
                    Presets = [texPreset, textPreset],
                    Titles = [new CreditsHunk { Text = "TEST" }],
                },
            ],
        };

        crdt.SetGame(GameVersion.Incredibles);
        Assert.Equal(GameVersion.Incredibles, crdt.game);
        Assert.Equal(GameVersion.Incredibles, crdt.Sections[0].game);
        Assert.Equal(GameVersion.Incredibles, texPreset.game);
        Assert.Equal(GameVersion.Incredibles, texPreset.TextStyle_TextureFront.game);
        Assert.Equal(GameVersion.Incredibles, crdt.Sections[0].Titles[0].game);

        // CreditsPreset overrides HasReference: Texture preset matches, Textbox preset returns false
        Assert.True(crdt.HasReference(oldId));
        Assert.True(crdt.HasReference(otherId));
        Assert.False(crdt.HasReference(0x41000055u));
        Assert.False(crdt.HasReference(missingId));

        List<uint> crdtHierarchy = crdt.GetHierarchy();
        Assert.Contains(oldId, crdtHierarchy);
        Assert.Contains(otherId, crdtHierarchy);
        Assert.Contains(0x41000055u, crdtHierarchy);
        Assert.Equal(crdtHierarchy.Count, new HashSet<uint>(crdtHierarchy).Count);

        Assert.True(crdt.ReplaceReferences(oldId, newId));
        Assert.Equal(newId, (uint)crdt.CrdId);
        Assert.Equal(newId, (uint)texPreset.TextStyle_TextureFront.TextureAssetID);
        Assert.False(crdt.HasReference(oldId));
        Assert.True(crdt.HasReference(newId));
    }

    [Fact]
    public void CustomContainers_HandleNulls_ReadOnlyProperties_Overrides_And_MultiCategoryPrecedence()
    {
        const uint primaryId = 0x51000001u;
        const uint readOnlyId = 0x51000002u;
        const uint arrayId = 0x51000003u;
        const uint lazyId = 0x51000004u;
        const uint singleChildId = 0x51000005u;
        const uint overrideExtraId = 0x51000006u;
        const uint virtualOnlyRefId = 0x51000007u;
        const uint suppressedBaseId = 0x51000008u;
        const uint multiSelfId = 0x51000009u;
        const uint multiChildId = 0x5100000Au;
        const uint multiExtraId = 0x5100000Bu;
        const uint lazyChildId = 0x5100000Cu;
        const uint replacementId = 0x51000099u;

        var hierarchyOverrideChild = new CustomHierarchyOverrideContainer
        {
            BaseRef = singleChildId,
            ExtraHierarchyId = overrideExtraId,
        };

        var hasRefOverrideChild = new CustomHasReferenceOverrideContainer
        {
            BaseRef = suppressedBaseId,
            VirtualOnlyRef = virtualOnlyRefId,
            SuppressBase = true,
        };

        var multiChildLeaf = new LeafContainer { DirectRef = multiChildId };
        var multiCategory = new MultiCategoryContainer { SelfRef = multiSelfId };
        multiCategory.AddChild(multiChildLeaf);
        multiCategory.AddExtraId(multiExtraId);

        var lazyChildLeaf = new LeafContainer { DirectRef = lazyChildId };

        var composite = new CompositeContainer(readOnlyId)
        {
            PrimaryRef = primaryId,
            RefArray = [arrayId, primaryId],
            NullRefArray = null,
            LazyRefSequence = YieldAssetIds(lazyId, arrayId),
            NullRefSequence = null,
            SingleChild = hierarchyOverrideChild,
            NullChild = null,
            ChildArray = [null, hasRefOverrideChild],
            LazyChildren = YieldContainers(null, lazyChildLeaf),
            NullChildren = null,
            MultiCategory = multiCategory,
        };

        // SetGame: preserves else-if precedence on MultiCategoryContainer (calls MultiCategory.SetGame, NOT its IEnumerable<GenericAssetDataContainer> elements)
        multiChildLeaf.SetGame(GameVersion.N100F);
        composite.SetGame(GameVersion.BFBB);
        Assert.Equal(GameVersion.BFBB, composite.game);
        Assert.Equal(GameVersion.BFBB, hierarchyOverrideChild.game);
        Assert.Equal(GameVersion.BFBB, hasRefOverrideChild.game);
        Assert.Equal(GameVersion.BFBB, lazyChildLeaf.game);
        Assert.Equal(GameVersion.BFBB, multiCategory.game);
        Assert.Equal(GameVersion.N100F, multiChildLeaf.game);

        // HasReference: checks all categories independently & preserves virtual overrides
        Assert.True(composite.HasReference(primaryId));
        Assert.True(composite.HasReference(readOnlyId));
        Assert.True(composite.HasReference(arrayId));
        Assert.True(composite.HasReference(lazyId));
        Assert.True(composite.HasReference(singleChildId));
        Assert.True(composite.HasReference(virtualOnlyRefId));
        Assert.False(composite.HasReference(suppressedBaseId)); // suppressed by override!
        Assert.True(hasRefOverrideChild.HasReferenceCallCount > 0);
        Assert.True(composite.HasReference(multiSelfId));
        Assert.True(composite.HasReference(multiChildId));
        Assert.True(composite.HasReference(multiExtraId));
        Assert.True(composite.HasReference(lazyChildId));
        Assert.False(composite.HasReference(0xDEADBEEFu));

        // GetHierarchy: invokes child GetHierarchy override, deduplicates IDs, and checks multi-category independently
        List<uint> hierarchy = composite.GetHierarchy();
        Assert.Equal(1, hierarchyOverrideChild.GetHierarchyCallCount);
        Assert.Equal(hierarchy.Count, new HashSet<uint>(hierarchy).Count);
        Assert.Contains(primaryId, hierarchy);
        Assert.Contains(readOnlyId, hierarchy);
        Assert.Contains(arrayId, hierarchy);
        Assert.Contains(lazyId, hierarchy);
        Assert.Contains(singleChildId, hierarchy);
        Assert.Contains(overrideExtraId, hierarchy);
        Assert.Contains(suppressedBaseId, hierarchy);
        Assert.Contains(multiSelfId, hierarchy);
        Assert.Contains(multiChildId, hierarchy);
        Assert.Contains(multiExtraId, hierarchy);
        Assert.Contains(lazyChildId, hierarchy);

        // ReplaceReferences: skips read-only AssetID without throwing, skips nulls, replaces writable AssetID / AssetID[] / nested containers
        Assert.False(composite.ReplaceReferences(readOnlyId, replacementId));
        Assert.Equal(readOnlyId, (uint)composite.ReadOnlyRef);

        Assert.True(composite.ReplaceReferences(primaryId, replacementId));
        Assert.Equal(replacementId, (uint)composite.PrimaryRef);
        Assert.Equal(replacementId, (uint)composite.RefArray[1]);

        Assert.True(composite.ReplaceReferences(lazyChildId, replacementId));
        Assert.Equal(replacementId, (uint)lazyChildLeaf.DirectRef);

        Assert.True(composite.ReplaceReferences(multiChildId, replacementId));
        Assert.Equal(replacementId, (uint)multiChildLeaf.DirectRef);

        // AssetTEXT nested inside a container must still invoke its GetHierarchy override
        var textAsset = new AssetTEXT("TEXT_EMBEDDED") { Text = "Hello {i:ICON_TEX} world" };
        var textHolder = new CompositeContainer { SingleChild = textAsset };
        List<uint> textHolderHierarchy = textHolder.GetHierarchy();
        Assert.Contains(BKDRHash.Calculate("ICON_TEX"), textHolderHierarchy);
        Assert.Contains(BKDRHash.Calculate("ICON_TEX.RW3"), textHolderHierarchy);
    }

    [Fact]
    public async Task ConcurrentTraversals_AreThreadSafe()
    {
        const uint sharedRefA = 0x52000001u;
        const uint sharedRefB = 0x52000002u;
        const uint missingId = 0xDEADBEEFu;

        GenericAssetDataContainer[] assets = CreateSyntheticDataset(20, 15, 15, sharedRefA, sharedRefB);

        var tasks = new Task[8];
        for (int t = 0; t < tasks.Length; t++)
        {
            tasks[t] = Task.Run(() =>
            {
                for (int round = 0; round < 10; round++)
                {
                    for (int i = 0; i < assets.Length; i++)
                    {
                        GenericAssetDataContainer asset = assets[i];
                        Assert.True(asset.HasReference(sharedRefA));
                        Assert.False(asset.HasReference(missingId));
                        List<uint> hierarchy = asset.GetHierarchy();
                        Assert.Contains(sharedRefA, hierarchy);
                        Assert.False(asset.ReplaceReferences(missingId, 0x52000099u));
                    }
                }
            }, TestContext.Current.CancellationToken);
        }

        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Benchmark_Synthetic1000Assets_ZeroSteadyStateAllocationsForHasReferenceReplaceReferencesSetGame_AndBoundedGetHierarchy()
    {
        const int dscoCount = 400;
        const int jspInfoCount = 300;
        const int crdtCount = 300;
        const int warmupPasses = 2;
        const int measuredPasses = 7;
        const uint sharedRefA = 0x61000001u;
        const uint sharedRefB = 0x61000002u;
        const uint missingQueryId = 0xDEADBEEFu;

        GenericAssetDataContainer[] assets = CreateSyntheticDataset(
            dscoCount,
            jspInfoCount,
            crdtCount,
            sharedRefA,
            sharedRefB);

        int hierarchyCount = 0;
        (long hierarchyBytes, double hierarchyMs) = MeasurePasses(
            warmupPasses,
            measuredPasses,
            () =>
            {
                int total = 0;
                for (int i = 0; i < assets.Length; i++)
                    total += assets[i].GetHierarchy().Count;
                hierarchyCount = total;
            });

        int hasRefHits = 0;
        (long hasRefBytes, double hasRefMs) = MeasurePasses(
            warmupPasses,
            measuredPasses,
            () =>
            {
                int hits = 0;
                for (int i = 0; i < assets.Length; i++)
                {
                    if (assets[i].HasReference(missingQueryId))
                        hits++;
                }
                hasRefHits = hits;
            });

        int replaceHits = 0;
        (long replaceBytes, double replaceMs) = MeasurePasses(
            warmupPasses,
            measuredPasses,
            () =>
            {
                int hits = 0;
                for (int i = 0; i < assets.Length; i++)
                {
                    if (assets[i].ReplaceReferences(missingQueryId, sharedRefB))
                        hits++;
                }
                replaceHits = hits;
            });

        (long setGameBytes, double setGameMs) = MeasurePasses(
            warmupPasses,
            measuredPasses,
            () =>
            {
                for (int i = 0; i < assets.Length; i++)
                    assets[i].SetGame(GameVersion.BFBB);
            });

        double totalMs = hierarchyMs + hasRefMs + replaceMs + setGameMs;
        long totalBytes = hierarchyBytes + hasRefBytes + replaceBytes + setGameBytes;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"1,000-asset synthetic dataset (400 DSCO, 300 JSP_INFO, 300 CRDT) medians: " +
            $"Total={totalMs:F3} ms / {totalBytes:N0} B | " +
            $"GetHierarchy={hierarchyMs:F3} ms / {hierarchyBytes:N0} B | " +
            $"HasReference={hasRefMs:F3} ms / {hasRefBytes:N0} B | " +
            $"ReplaceReferences={replaceMs:F3} ms / {replaceBytes:N0} B | " +
            $"SetGame={setGameMs:F3} ms / {setGameBytes:N0} B");

        Assert.True(hierarchyCount > 0);
        Assert.Equal(0, hasRefHits);
        Assert.Equal(0, replaceHits);

        // Zero steady-state allocations after warmup for HasReference, ReplaceReferences, and SetGame
        Assert.Equal(0L, hasRefBytes);
        Assert.Equal(0L, replaceBytes);
        Assert.Equal(0L, setGameBytes);

        // Bounded allocations for GetHierarchy (baseline: ~1.43 MB; cached plan: ~397 KB)
        Assert.True(
            hierarchyBytes < 700_000L,
            $"GetHierarchy allocated {hierarchyBytes:N0} bytes for 1,000 assets (expected < 700,000 bytes).");
    }
}
