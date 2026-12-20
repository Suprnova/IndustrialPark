#nullable enable
using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class ArchiveImportAndTableMergePerformanceTests
{
    private sealed class CountingCollection<T> : ICollection<T>
    {
        private readonly List<T> inner;

        public CountingCollection(IEnumerable<T> items)
        {
            inner = [.. items];
        }

        public int RemoveCallCount { get; private set; }
        public int ClearCallCount { get; private set; }
        public int AddCallCount { get; private set; }

        public int Count => inner.Count;
        public bool IsReadOnly => false;

        public void Add(T item)
        {
            AddCallCount++;
            inner.Add(item);
        }

        public void Clear()
        {
            ClearCallCount++;
            inner.Clear();
        }

        public bool Contains(T item) => inner.Contains(item);

        public void CopyTo(T[] array, int arrayIndex) => inner.CopyTo(array, arrayIndex);

        public bool Remove(T item)
        {
            RemoveCallCount++;
            return inner.Remove(item);
        }

        public IEnumerator<T> GetEnumerator() => inner.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => inner.GetEnumerator();
    }

    private static Archive CreateArchive(GameVersion game, Platform platform, bool autoLayers = false) =>
        new(platform, game, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), "test", autoLayers, false, false, HeadlessArchiveHost.Instance);

    private static byte[] CreateValidJspInfoBytes(GameVersion game, Platform platform)
    {
        var jspInfo = new AssetJSP_INFO("JSP_INFO_TEMPLATE", game, platform);
        var host = AssetHost.FromLegacy(jspInfo, platform);
        return host.ToAssetRecord(game, platform, includePayload: true).Data;
    }

    private static ArchiveContainer BuildJspInfoImportContainer(int totalAssets, int jspInfoCount, byte[] validJspInfoBytes)
    {
        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "alloc_test");
        var records = new List<AssetRecord>(totalAssets);
        var layers = new List<ArchiveLayerEntry>();

        int fillerCount = totalAssets - (jspInfoCount * 2);
        var defaultIds = new List<uint>(fillerCount);
        for (int i = 0; i < fillerCount; i++)
        {
            var rec = new AssetRecord(
                $"FILLER_{i:D5}",
                AssetType.JSP,
                AssetFlags.SourceFile,
                [1, 2, 3, 4],
                GameVersion.BFBB,
                Platform.GameCube);
            records.Add(rec);
            defaultIds.Add(rec.AssetID);
        }
        layers.Add(new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = defaultIds });

        for (int j = 0; j < jspInfoCount; j++)
        {
            var jspRec = new AssetRecord(
                $"LEVEL_JSP_{j:D3}",
                AssetType.JSP,
                AssetFlags.SourceFile,
                [1, 2, 3, 4],
                GameVersion.BFBB,
                Platform.GameCube);
            var infoRec = new AssetRecord(
                $"LEVEL_JSP_INFO_{j:D3}",
                AssetKind.JspInfo,
                AssetFlags.SourceFile,
                validJspInfoBytes,
                GameVersion.BFBB,
                Platform.GameCube);
            records.Add(jspRec);
            records.Add(infoRec);
            layers.Add(new ArchiveLayerEntry { Type = LayerType.BSP, AssetIds = [jspRec.AssetID] });
            layers.Add(new ArchiveLayerEntry { Type = LayerType.JSPInfo, AssetIds = [infoRec.AssetID] });
        }

        return new ArchiveContainer(GameVersion.BFBB, Platform.GameCube, package, records, layers);
    }

    private static long MeasureImportAllocations(int totalAssets, int jspInfoCount, byte[] validJspInfoBytes)
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var container = BuildJspInfoImportContainer(totalAssets, jspInfoCount, validJspInfoBytes);

        long before = GC.GetAllocatedBytesForCurrentThread();
        archive.Transformer.ImportHip(container, forceOverwrite: true);
        long after = GC.GetAllocatedBytesForCurrentThread();
        return after - before;
    }

    [Fact]
    public void ImportHip_JspInfoLazyLookup_KeepsAllocationDeltaUnder512KBFor50JspInfoAssets()
    {
        byte[] validJspInfoBytes = CreateValidJspInfoBytes(GameVersion.BFBB, Platform.GameCube);

        // Warm up JIT and static metadata caches on both paths before measuring.
        _ = MeasureImportAllocations(totalAssets: 40, jspInfoCount: 0, validJspInfoBytes);
        _ = MeasureImportAllocations(totalAssets: 40, jspInfoCount: 2, validJspInfoBytes);

        long allocJ0 = MeasureImportAllocations(totalAssets: 2000, jspInfoCount: 0, validJspInfoBytes);
        long allocJ50 = MeasureImportAllocations(totalAssets: 2000, jspInfoCount: 50, validJspInfoBytes);
        long deltaBytes = allocJ50 - allocJ0;

        Assert.True(
            deltaBytes < 512L * 1024L,
            $"Expected ImportHip allocation delta for J=50 vs J=0 on 2,000 assets to stay under 512 KB, but got {deltaBytes:N0} bytes ({deltaBytes / 1024.0:F1} KB).");
    }

    [Fact]
    public void TableAssetManager_MergeEntriesByKey_InvokesKeySelectorLinearlyWithoutPerEntryRemoves()
    {
        const int targetCount = 1000;
        const int incomingCount = 500;

        // 1. List<T> fast path
        var targetList = Enumerable.Range(0, targetCount).Select(i => (Key: i, Value: $"old_{i}")).ToList();
        var incomingList = Enumerable.Range(0, incomingCount).Select(i => (Key: i * 2, Value: $"new_{i * 2}")).ToList();

        int listKeyInvocations = 0;
        TableAssetManager.MergeEntriesByKey(targetList, incomingList, item =>
        {
            listKeyInvocations++;
            return item.Key;
        });

        Assert.Equal(targetCount + incomingCount, listKeyInvocations);
        Assert.Equal(targetCount, targetList.Count);
        Assert.Equal("new_0", targetList.Single(x => x.Key == 0).Value);
        Assert.Equal("old_1", targetList.Single(x => x.Key == 1).Value);

        // 2. Non-list ICollection<T> single-pass Clear+rebuild fallback
        var targetCollection = new CountingCollection<(int Key, string Value)>(
            Enumerable.Range(0, targetCount).Select(i => (Key: i, Value: $"old_{i}")));

        int collectionKeyInvocations = 0;
        TableAssetManager.MergeEntriesByKey(targetCollection, incomingList, item =>
        {
            collectionKeyInvocations++;
            return item.Key;
        });

        Assert.Equal(targetCount + incomingCount, collectionKeyInvocations);
        Assert.Equal(0, targetCollection.RemoveCallCount);
        Assert.Equal(1, targetCollection.ClearCallCount);
        Assert.Equal(targetCount, targetCollection.Count);
        Assert.Equal("new_0", targetCollection.Single(x => x.Key == 0).Value);
        Assert.Equal("old_1", targetCollection.Single(x => x.Key == 1).Value);
    }

    [Fact]
    public void ImportHip_DeclinedCollisions_RemovesDeclinedAssetsFromHipLayersAndExcludesFromJspInfo()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube, autoLayers: false);
        int existingLayer = archive.AddLayer(LayerType.BSP);

        var declinedJsp = new AssetRecord("JSP_DECLINED", AssetType.JSP, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
        var keptJsp = new AssetRecord("JSP_KEPT", AssetType.JSP, AssetFlags.SourceFile, [5, 6, 7, 8], GameVersion.BFBB, Platform.GameCube);
        var jspInfoRec = new AssetRecord(
            "LEVEL_JSP_INFO",
            AssetKind.JspInfo,
            AssetFlags.SourceFile,
            CreateValidJspInfoBytes(GameVersion.BFBB, Platform.GameCube),
            GameVersion.BFBB,
            Platform.GameCube);

        // Pre-seed declinedJsp in target archive so forceOverwrite: false declines it.
        var existingHost = Archive.CreateAssetHostForStorage(declinedJsp, GameVersion.BFBB, Platform.GameCube, testBuild: true, out _);
        archive.AddNewAssetHost(existingHost, existingLayer);

        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "parity");
        var bspLayer = new ArchiveLayerEntry
        {
            Type = LayerType.BSP,
            AssetIds = [declinedJsp.AssetID, keptJsp.AssetID]
        };
        var jspInfoLayer = new ArchiveLayerEntry
        {
            Type = LayerType.JSPInfo,
            AssetIds = [jspInfoRec.AssetID]
        };
        // Duplicate jspInfoRec in a trailing layer to verify first-layer-index matching.
        var duplicateTrailingLayer = new ArchiveLayerEntry
        {
            Type = LayerType.Default,
            AssetIds = [declinedJsp.AssetID, jspInfoRec.AssetID]
        };

        var hip = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            [declinedJsp, keptJsp, jspInfoRec],
            [bspLayer, jspInfoLayer, duplicateTrailingLayer]);

        var importedIds = archive.Transformer.ImportHip(hip, forceOverwrite: false).ToList();

        Assert.DoesNotContain(declinedJsp.AssetID, importedIds);
        Assert.Contains(keptJsp.AssetID, importedIds);
        Assert.Contains(jspInfoRec.AssetID, importedIds);

        // Post-condition: declined asset ID is removed from every layer in hip.Layers.
        Assert.DoesNotContain(declinedJsp.AssetID, bspLayer.AssetIds);
        Assert.Contains(keptJsp.AssetID, bspLayer.AssetIds);
        Assert.DoesNotContain(declinedJsp.AssetID, duplicateTrailingLayer.AssetIds);

        // AssetJSP_INFO excludes declined JSP asset and resolves against its first layer index (1).
        var importedJspInfo = Assert.IsType<AssetJSP_INFO>(archive.GetHost(jspInfoRec.AssetID).LegacyAsset);
        Assert.Equal([new AssetID(keptJsp.AssetID)], importedJspInfo.JSP_AssetIDs);

        // Direct overload parity check on JSPService.GetDefaultJspAssetIds.
        var lookup = hip.Assets.ToDictionary(r => r.AssetID);
        var withFilter = JSPService.GetDefaultJspAssetIds(hip, jspInfoLayerIndex: 1, lookup, new HashSet<uint> { keptJsp.AssetID });
        Assert.Empty(withFilter);
        var withoutFilter = JSPService.GetDefaultJspAssetIds(hip, jspInfoLayerIndex: 1);
        Assert.Equal([new AssetID(keptJsp.AssetID)], withoutFilter);
    }

    [Fact]
    public void TableAssetManager_PipeInfoAndSoundInfoMerges_PreserveReplacementBankOffsetsImmutabilityAndOrder()
    {
        // 1. PipeInfoTableAsset merge parity
        var piptArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var targetPiptHost = piptArchive.TableManager.GetPIPTHost(create: true);
        var targetPipt = Assert.IsType<PipeInfoTableAsset>(targetPiptHost.EvilHopAsset);
        targetPipt.Entries.Clear();
        targetPipt.Entries.Add(new PipeInfoTableAsset.Entry
        {
            ModelId = new AssetId(0x10000001u),
            SubObjectBits = 0xFFFFFFFFu,
            Flags = new PipeInfoTableAsset.RenderBehavior(1u)
        });
        targetPipt.Entries.Add(new PipeInfoTableAsset.Entry
        {
            ModelId = new AssetId(0x10000002u),
            SubObjectBits = 0xFFFFFFFFu,
            Flags = new PipeInfoTableAsset.RenderBehavior(2u)
        });

        var incomingPipt = new PipeInfoTableAsset { Id = new AssetId(0x20000001u), Name = "INCOMING_PIPT" };
        incomingPipt.Entries.Add(new PipeInfoTableAsset.Entry
        {
            ModelId = new AssetId(0x10000002u),
            SubObjectBits = 0xFFFFFFFFu,
            Flags = new PipeInfoTableAsset.RenderBehavior(22u)
        });
        incomingPipt.Entries.Add(new PipeInfoTableAsset.Entry
        {
            ModelId = new AssetId(0x10000003u),
            SubObjectBits = 0xFFFFFFFFu,
            Flags = new PipeInfoTableAsset.RenderBehavior(33u)
        });

        var incomingPiptHost = AssetHost.FromEvilHop(incomingPipt, GameVersion.BFBB, Platform.GameCube);
        Assert.True(piptArchive.TableManager.TryMergeHost(incomingPiptHost));

        Assert.Equal(3, targetPipt.Entries.Count);
        Assert.Equal(new PipeInfoTableAsset.RenderBehavior(1u), targetPipt.Entries.Single(e => e.ModelId.Value == 0x10000001u).Flags);
        Assert.Equal(new PipeInfoTableAsset.RenderBehavior(22u), targetPipt.Entries.Single(e => e.ModelId.Value == 0x10000002u).Flags);
        Assert.Equal(new PipeInfoTableAsset.RenderBehavior(33u), targetPipt.Entries.Single(e => e.ModelId.Value == 0x10000003u).Flags);

        // 2. SoundInfoAsset merge parity (GCN V2: colliding replacement, bank rebasing, source immutability, sorted order)
        var sndiArchive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
        var targetSndiHost = sndiArchive.TableManager.GetSNDIHost(create: true);
        var targetSndi = Assert.IsType<SoundInfoAsset>(targetSndiHost.EvilHopAsset);
        targetSndi.Sounds.Clear();
        targetSndi.SoundBanks.Clear();
        targetSndi.SoundBanks.Add(CreateBankWithSample("TARGET_BANK_0"));
        targetSndi.SoundBanks.Add(CreateBankWithSample("TARGET_BANK_1"));
        targetSndi.Sounds.Add(new SoundInfoAsset.Sound
        {
            SoundAssetId = new AssetId(0x50000003u),
            SoundBankIndex = 0,
            SampleIndex = 0
        });
        targetSndi.Sounds.Add(new SoundInfoAsset.Sound
        {
            SoundAssetId = new AssetId(0x50000002u),
            SoundBankIndex = 1,
            SampleIndex = 0
        });

        var incomingSndi = new SoundInfoAsset { Id = new AssetId(0x60000001u), Name = "INCOMING_SNDI" };
        incomingSndi.SoundBanks.Add(CreateBankWithSample("INCOMING_BANK_0"));
        var incomingCollidingSound = new SoundInfoAsset.Sound
        {
            SoundAssetId = new AssetId(0x50000002u),
            SoundBankIndex = 0,
            SampleIndex = 0
        };
        var incomingNewSound = new SoundInfoAsset.Sound
        {
            SoundAssetId = new AssetId(0x50000001u),
            SoundBankIndex = 0,
            SampleIndex = 0
        };
        incomingSndi.Sounds.Add(incomingCollidingSound);
        incomingSndi.Sounds.Add(incomingNewSound);

        var incomingSndiHost = AssetHost.FromEvilHop(incomingSndi, GameVersion.Incredibles, Platform.GameCube);
        Assert.True(sndiArchive.TableManager.TryMergeHost(incomingSndiHost));

        // Sorted ascending by SoundAssetId for GCN V2.
        Assert.Equal([0x50000001u, 0x50000002u, 0x50000003u], targetSndi.Sounds.Select(s => s.SoundAssetId.Value).ToArray());

        // Rebased bank index (+2) for incoming sounds, preserved (0) for retained target sound.
        Assert.Equal(2, targetSndi.Sounds[0].SoundBankIndex);
        Assert.Equal(2, targetSndi.Sounds[1].SoundBankIndex);
        Assert.Equal(0, targetSndi.Sounds[2].SoundBankIndex);
        Assert.Equal("INCOMING_BANK_0", targetSndi.SoundBanks[targetSndi.Sounds[0].SoundBankIndex].Samples[0].Name);
        Assert.Equal("INCOMING_BANK_0", targetSndi.SoundBanks[targetSndi.Sounds[1].SoundBankIndex].Samples[0].Name);
        Assert.Equal("TARGET_BANK_0", targetSndi.SoundBanks[targetSndi.Sounds[2].SoundBankIndex].Samples[0].Name);

        // Source immutability: incoming sounds keep original SoundBankIndex == 0 and are not shared by reference.
        Assert.Equal(0, incomingCollidingSound.SoundBankIndex);
        Assert.Equal(0, incomingNewSound.SoundBankIndex);
        Assert.DoesNotContain(targetSndi.Sounds, s => ReferenceEquals(s, incomingCollidingSound));
        Assert.DoesNotContain(targetSndi.Sounds, s => ReferenceEquals(s, incomingNewSound));
    }

    private static SoundInfoAsset.SoundBank CreateBankWithSample(string sampleName)
    {
        var bank = new SoundInfoAsset.SoundBank
        {
            Version = 196609u,
            Mode = SoundInfoAsset.BankMode.None,
            Padding = ImmutableArray<byte>.Empty
        };
        bank.Samples.Add(new SoundInfoAsset.Sample
        {
            Name = sampleName,
            SampleCount = 16,
            SampleRate = 32000,
            ChannelCount = 1,
            Data = ImmutableArray.Create<byte>(1, 2, 3, 4)
        });
        return bank;
    }
}
