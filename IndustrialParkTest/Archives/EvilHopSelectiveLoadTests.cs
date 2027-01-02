using EvilHop.Blocks;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Randomizer;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Archive = IndustrialPark.Archives.Archive;

namespace IndustrialParkTest.Archives;

public sealed class EvilHopSelectiveLoadTests : IDisposable
{
    private readonly string tempDir = Directory.CreateTempSubdirectory("IndustrialParkSelectiveLoad").FullName;

    public void Dispose() => Directory.Delete(tempDir, recursive: true);

    public static TheoryData<GameVersion> AllGames => new()
    {
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    };

    public static TheoryData<string, GameVersion, Platform> PrototypeBuilds => new()
    {
        { "b301", GameVersion.BFBB, Platform.GameCube },
        { "b301", GameVersion.BFBB, Platform.Xbox },
        { "db05", GameVersion.BFBB, Platform.GameCube },
        { "db05", GameVersion.BFBB, Platform.PlayStation2 },
        { "db05 Xbox", GameVersion.BFBB, Platform.Xbox },
        { "gl01", GameVersion.BFBB, Platform.GameCube },
        { "Incredibles prototype", GameVersion.Incredibles, Platform.GameCube }
    };

    [Theory]
    [MemberData(nameof(AllGames))]
    public void SelectiveAndPayloadFreeLoadMatchUnfilteredAcrossAllGames(GameVersion game)
    {
        var platform = Platform.GameCube;
        byte[] archiveBytes = BuildMultiAssetArchiveBytes(game, platform);
        string path = Path.Combine(tempDir, $"{game}.HIP");
        File.WriteAllBytes(path, archiveBytes);

        var adapter = new EvilHopContainerAdapter();
        var full = adapter.Load(path, knownGame: game);
        Assert.NotNull(full.EvilHopArchive);

        // Filtered load selecting only PORT and DYNA(UIBox)
        Func<AssetKind, bool> filter = static k =>
            k.AssetType == AssetType.Portal ||
            (k.AssetType == AssetType.Dynamic && k.DynamicKind == DynamicKind.UIBox);

        var filtered = adapter.Load(path, new ArchiveContainerLoadOptions
        {
            KnownGame = game,
            AssetTypeFilter = filter,
            LoadAssetPayloads = true
        });

        Assert.Null(filtered.EvilHopArchive);
        Assert.Equal(full.Game, filtered.Game);
        Assert.Equal(full.Platform, filtered.Platform);
        Assert.Equal(full.FormatProfile, filtered.FormatProfile);
        Assert.Equal(full.AssetTableInf, filtered.AssetTableInf);
        Assert.Equal(full.LayerTableInf, filtered.LayerTableInf);

        var expectedAssets = full.Assets.Where(a => filter(a.AssetKind)).ToList();
        Assert.Equal(expectedAssets.Count, filtered.Assets.Count);
        for (int i = 0; i < expectedAssets.Count; i++)
        {
            Assert.Equal(expectedAssets[i].AssetID, filtered.Assets[i].AssetID);
            Assert.Equal(expectedAssets[i].AssetKind, filtered.Assets[i].AssetKind);
            Assert.Equal(expectedAssets[i].AssetName, filtered.Assets[i].AssetName);
            Assert.Equal(expectedAssets[i].Flags, filtered.Assets[i].Flags);
            Assert.Equal(expectedAssets[i].FileOffset, filtered.Assets[i].FileOffset);
            Assert.Equal(expectedAssets[i].FileSize, filtered.Assets[i].FileSize);
            Assert.Equal(expectedAssets[i].Data, filtered.Assets[i].Data);
        }

        var expectedIds = expectedAssets.Select(a => a.AssetID).ToHashSet();
        Assert.Equal(full.Layers.Count, filtered.Layers.Count);
        for (int i = 0; i < full.Layers.Count; i++)
        {
            Assert.Equal(full.Layers[i].Type, filtered.Layers[i].Type);
            Assert.Equal(
                full.Layers[i].AssetIds.Where(id => expectedIds.Contains(id)).ToList(),
                filtered.Layers[i].AssetIds);
        }

        // Payload-free load (manifest inspection path)
        var payloadFree = adapter.Load(path, new ArchiveContainerLoadOptions
        {
            KnownGame = game,
            LoadAssetPayloads = false
        });

        Assert.Null(payloadFree.EvilHopArchive);
        Assert.Equal(full.Game, payloadFree.Game);
        Assert.Equal(full.Platform, payloadFree.Platform);
        Assert.Equal(full.Assets.Count, payloadFree.Assets.Count);
        for (int i = 0; i < full.Assets.Count; i++)
        {
            Assert.Equal(full.Assets[i].AssetID, payloadFree.Assets[i].AssetID);
            Assert.Equal(full.Assets[i].AssetKind, payloadFree.Assets[i].AssetKind);
            Assert.Equal(full.Assets[i].FileSize, payloadFree.Assets[i].FileSize);
            Assert.Empty(payloadFree.Assets[i].Data);
        }

        // Saving a selectively loaded container rebuilds cleanly via EvilHop.Archive.Create
        string resavedPath = Path.Combine(tempDir, $"{game}_resaved.HIP");
        adapter.Save(filtered, resavedPath, includeHipb: false);
        var reloaded = adapter.Load(resavedPath, knownGame: game);
        Assert.Equal(filtered.Assets.Count, reloaded.Assets.Count);
        for (int i = 0; i < filtered.Assets.Count; i++)
        {
            Assert.Equal(filtered.Assets[i].AssetID, reloaded.Assets[i].AssetID);
            Assert.Equal(filtered.Assets[i].Data, reloaded.Assets[i].Data);
        }
    }

    [Theory]
    [InlineData(Platform.GameCube, 0x00000006u)]
    [InlineData(Platform.Xbox, 0x05000000u)]
    [InlineData(Platform.PlayStation2, 0x50533200u)]
    public void ReadTexturePlatformFallbackMatchesUnfilteredWithoutPlatBlock(Platform expectedPlatform, uint rwPlatformId)
    {
        var texData = new byte[128];
        texData[0] = 0x16;
        BinaryPrimitives.WriteUInt32BigEndian(texData.AsSpan(52, 4), rwPlatformId);

        var dynaData = BuildDynaPayload(DynamicKind.UIBox, expectedPlatform, totalLength: 32);

        var container = new ArchiveContainer(
            GameVersion.N100F,
            expectedPlatform,
            new ArchivePackageMetadata
            {
                CreatedDate = 0, // Avoid N100F date heuristic so ReadTexturePlatform is exercised
                Platform = null
            },
            [
                new AssetRecord
                {
                    AssetID = 0x11110001,
                    AssetKind = new AssetKind(AssetType.Texture),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "TEX_PLAT",
                    Data = texData,
                    Game = GameVersion.N100F,
                    Platform = expectedPlatform
                },
                new AssetRecord
                {
                    AssetID = 0x11110002,
                    AssetKind = AssetKind.FromDynamic(DynamicKind.UIBox),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "DYNA_UIBOX",
                    Data = dynaData,
                    Game = GameVersion.N100F,
                    Platform = expectedPlatform
                }
            ],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [0x11110001, 0x11110002] }],
            formatProfile: Serializer.Create(GameVersion.N100F, expectedPlatform).Profile);

        string path = Path.Combine(tempDir, $"no_plat_{expectedPlatform}.HIP");
        ArchiveContainerAdapter.Default.Save(container, path, includeHipb: false);

        var adapter = new EvilHopContainerAdapter();
        var full = adapter.Load(path);
        var filtered = adapter.Load(path, new ArchiveContainerLoadOptions
        {
            AssetTypeFilter = static k => k.AssetType == AssetType.Dynamic && k.DynamicKind == DynamicKind.UIBox,
            LoadAssetPayloads = true
        });
        var payloadFree = adapter.Load(path, new ArchiveContainerLoadOptions { LoadAssetPayloads = false });

        Assert.Equal(expectedPlatform, full.Platform);
        Assert.Equal(expectedPlatform, filtered.Platform);
        Assert.Equal(expectedPlatform, payloadFree.Platform);
        Assert.Single(filtered.Assets);
        Assert.Equal(AssetKind.FromDynamic(DynamicKind.UIBox), filtered.Assets[0].AssetKind);
        Assert.Equal(
            full.Assets.Select(a => (a.AssetID, a.AssetKind)),
            payloadFree.Assets.Select(a => (a.AssetID, a.AssetKind)));
    }

    [Fact]
    public void DynamicSubtypeFilteringWorksWithKnownAndUnknownPlatform()
    {
        // N100F archive with no PLAT, no RWTX, and CreatedDate=0 so platform is unknown at Load time.
        var gcUiBox = BuildDynaPayload(DynamicKind.UIBox, Platform.GameCube, totalLength: 28);
        var gcFlame = BuildDynaPayload(DynamicKind.FlameEmitter, Platform.GameCube, totalLength: 28);

        var container = new ArchiveContainer(
            GameVersion.N100F,
            Platform.GameCube,
            new ArchivePackageMetadata
            {
                CreatedDate = 0,
                Platform = null
            },
            [
                new AssetRecord
                {
                    AssetID = 0x22220001,
                    AssetKind = AssetKind.FromDynamic(DynamicKind.UIBox),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "DYNA_UIBOX",
                    Data = gcUiBox,
                    Game = GameVersion.N100F,
                    Platform = Platform.GameCube
                },
                new AssetRecord
                {
                    AssetID = 0x22220002,
                    AssetKind = AssetKind.FromDynamic(DynamicKind.FlameEmitter),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "DYNA_FLAME",
                    Data = gcFlame,
                    Game = GameVersion.N100F,
                    Platform = Platform.GameCube
                },
                new AssetRecord
                {
                    AssetID = 0x22220003,
                    AssetKind = new AssetKind(AssetType.Model),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "MODL_SKIPPED",
                    Data = new byte[4096],
                    Game = GameVersion.N100F,
                    Platform = Platform.GameCube
                }
            ],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [0x22220001, 0x22220002, 0x22220003] }],
            formatProfile: Serializer.Create(GameVersion.N100F, Platform.GameCube).Profile);

        string path = Path.Combine(tempDir, "unknown_plat_dyna.HIP");
        ArchiveContainerAdapter.Default.Save(container, path, includeHipb: false);

        Func<AssetKind, bool> uiBoxOnly = static k =>
            k.AssetType == AssetType.Dynamic && k.DynamicKind == DynamicKind.UIBox;

        // 1. With KnownPlatform: filtered directly during LoadSeekableSelective
        var knownRes = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = GameVersion.N100F,
            KnownPlatform = Platform.GameCube,
            AssetTypeFilter = uiBoxOnly
        });
        using (knownRes.Archive)
        {
            Assert.Equal(Platform.GameCube, knownRes.Archive.Platform);
            Assert.Single(knownRes.InitialAssetBytes);
            Assert.True(knownRes.InitialAssetBytes.ContainsKey(0x22220001));
            Assert.Equal(AssetKind.FromDynamic(DynamicKind.UIBox), knownRes.AssetTypes[0x22220001]);
        }

        // 2. With unknown platform resolved via ResolveUnknownPlatform callback in Archive.Open:
        //    DYNA assets are retained until platform is resolved, then re-filtered accurately.
        var unknownRes = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = GameVersion.N100F,
            ResolveUnknownPlatform = () => Platform.GameCube,
            AssetTypeFilter = uiBoxOnly
        });
        using (unknownRes.Archive)
        {
            Assert.Equal(Platform.GameCube, unknownRes.Archive.Platform);
            Assert.Single(unknownRes.InitialAssetBytes);
            Assert.True(unknownRes.InitialAssetBytes.ContainsKey(0x22220001));
            Assert.Equal(AssetKind.FromDynamic(DynamicKind.UIBox), unknownRes.AssetTypes[0x22220001]);
        }
    }

    [Theory]
    [MemberData(nameof(PrototypeBuilds))]
    public void FormatProfileDetectorMatchesUnfilteredUnderMetadataOnlyAndPass1WarpsFilters(
        string build,
        GameVersion game,
        Platform platform)
    {
        FormatProfile expectedProfile = ProfileOf(build, game, platform);
        string path = SavePrototypeArchive(expectedProfile);

        var pass1WarpsFilter = RandomizerWarpGraphPlanner.SelectPass1Filter(
            needsWarps: true, needsTokens: false, needsScoobyPowerups: false);
        var metadataOnlyFilter = RandomizerWarpGraphPlanner.SelectPass1Filter(
            needsWarps: false, needsTokens: false, needsScoobyPowerups: false);

        var fullResult = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = game
        });
        var metaResult = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = game,
            AssetTypeFilter = metadataOnlyFilter
        });
        var warpResult = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = game,
            AssetTypeFilter = pass1WarpsFilter
        });

        using (fullResult.Archive)
        using (metaResult.Archive)
        using (warpResult.Archive)
        {
            Assert.Equal(expectedProfile, fullResult.Archive.FormatProfile);
            Assert.Equal(expectedProfile, metaResult.Archive.FormatProfile);
            Assert.Equal(expectedProfile, warpResult.Archive.FormatProfile);
            Assert.Equal(0, metaResult.Archive.AssetCount);
            Assert.Equal(1, warpResult.Archive.AssetCount);
        }

        // Verify PreDecodedEvilHopAssets on selectively loaded container contains ONLY retained matched assets
        var adapter = new EvilHopContainerAdapter();
        var filteredContainer = adapter.Load(path, new ArchiveContainerLoadOptions
        {
            KnownGame = game,
            AssetTypeFilter = pass1WarpsFilter,
            LoadAssetPayloads = true
        });
        Assert.Equal(expectedProfile, filteredContainer.FormatProfile);
        Assert.Null(filteredContainer.PreDecodedEvilHopAssets);

        // When a DependsOnBuild asset IS matched, only retained matched assets are pre-decoded
        AssetKind matchedBuildKind = game == GameVersion.BFBB
            ? new AssetKind(AssetType.SimpleObject)
            : AssetKind.FromDynamic(DynamicKind.UIBox);
        var partialContainer = adapter.Load(path, new ArchiveContainerLoadOptions
        {
            KnownGame = game,
            AssetTypeFilter = k => k == matchedBuildKind,
            LoadAssetPayloads = true
        });
        Assert.Equal(expectedProfile, partialContainer.FormatProfile);
        var retainedIds = partialContainer.Assets.Select(a => a.AssetID).ToHashSet();
        Assert.NotEmpty(retainedIds);
        if (partialContainer.PreDecodedEvilHopAssets != null)
        {
            Assert.All(partialContainer.PreDecodedEvilHopAssets.Keys, id => Assert.Contains(id, retainedIds));
        }
    }

    [Fact]
    public void OutOfBoundsAssetOffsetThrowsInvalidDataExceptionParity()
    {
        byte[] validBytes = BuildMultiAssetArchiveBytes(GameVersion.BFBB, Platform.GameCube);

        // Locate the AHDR for the large RWTX asset (ID 0x30000002) and corrupt its offset beyond DPAK bounds.
        byte[] corrupted = (byte[])validBytes.Clone();
        int ahdrIdIndex = FindBigEndianUInt32(corrupted, 0x30000002u);
        Assert.True(ahdrIdIndex >= 0, "Expected to locate RWTX asset ID in AHDR block.");
        // AHDR layout after ID (4 bytes): Type (4 bytes), Offset (4 bytes), Size (4 bytes)
        int offsetFieldIndex = ahdrIdIndex + 8;
        BinaryPrimitives.WriteUInt32BigEndian(corrupted.AsSpan(offsetFieldIndex, 4), 0x7FFFFFF0u);

        var adapter = new EvilHopContainerAdapter();

        // Unfiltered throws InvalidDataException
        Assert.Throws<InvalidDataException>(() =>
        {
            using var ms = new MemoryStream(corrupted);
            adapter.Load(ms, knownGame: GameVersion.BFBB);
        });

        // Filtered (even though RWTX is excluded!) must also throw InvalidDataException
        Assert.Throws<InvalidDataException>(() =>
        {
            using var ms = new MemoryStream(corrupted);
            adapter.Load(ms, new ArchiveContainerLoadOptions
            {
                KnownGame = GameVersion.BFBB,
                AssetTypeFilter = static _ => false,
                LoadAssetPayloads = true
            });
        });

        // Payload-free (InspectManifest path) must also throw InvalidDataException
        Assert.Throws<InvalidDataException>(() =>
        {
            using var ms = new MemoryStream(corrupted);
            adapter.Load(ms, new ArchiveContainerLoadOptions
            {
                KnownGame = GameVersion.BFBB,
                LoadAssetPayloads = false
            });
        });
    }

    [Fact]
    public void NonSeekableStreamFallsBackCleanlyForSelectiveLoad()
    {
        byte[] archiveBytes = BuildMultiAssetArchiveBytes(GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopContainerAdapter();
        Func<AssetKind, bool> portOnly = static k => k.AssetType == AssetType.Portal;

        using var seekable = new MemoryStream(archiveBytes);
        var expected = adapter.Load(seekable, new ArchiveContainerLoadOptions
        {
            KnownGame = GameVersion.BFBB,
            AssetTypeFilter = portOnly,
            LoadAssetPayloads = true
        });

        using var nonSeekable = new NonSeekableStream(new MemoryStream(archiveBytes));
        var actual = adapter.Load(nonSeekable, new ArchiveContainerLoadOptions
        {
            KnownGame = GameVersion.BFBB,
            AssetTypeFilter = portOnly,
            LoadAssetPayloads = true
        });

        Assert.Null(actual.EvilHopArchive);
        Assert.Equal(expected.Assets.Count, actual.Assets.Count);
        Assert.Equal(expected.Assets[0].AssetID, actual.Assets[0].AssetID);
        Assert.Equal(expected.Assets[0].Data, actual.Assets[0].Data);
    }

    [Fact]
    public void SelectiveAndManifestLoadsSkipUnmatchedDpakBytes()
    {
        const int largeAssetCount = 64;
        const int largeAssetSize = 65536;
        const long totalLargePayloadBytes = (long)largeAssetCount * largeAssetSize; // 4,194,304 bytes

        (byte[] archiveBytes, string path) = BuildLargeDpakRegressionArchive(largeAssetCount, largeAssetSize, "large_regression_bytes.HIP");
        var adapter = new EvilHopContainerAdapter();
        var pass1WarpsFilter = RandomizerWarpGraphPlanner.SelectPass1Filter(
            needsWarps: true, needsTokens: false, needsScoobyPowerups: false);
        var metadataOnlyFilter = RandomizerWarpGraphPlanner.SelectPass1Filter(
            needsWarps: false, needsTokens: false, needsScoobyPowerups: false);

        // 1. Payload-free load (InspectManifest adapter path) via byte-counting stream
        long manifestBytesRead;
        using (var counting = new ByteCountingStream(new MemoryStream(archiveBytes)))
        {
            var manifestContainer = adapter.Load(counting, new ArchiveContainerLoadOptions { LoadAssetPayloads = false });
            manifestBytesRead = counting.TotalBytesRead;

            Assert.Equal(10 + largeAssetCount, manifestContainer.Assets.Count);
            Assert.All(manifestContainer.Assets, a => Assert.Empty(a.Data));
        }

        // 2. MetadataOnlyFilter via byte-counting stream
        long metaBytesRead;
        using (var counting = new ByteCountingStream(new MemoryStream(archiveBytes)))
        {
            var metaContainer = adapter.Load(counting, new ArchiveContainerLoadOptions { AssetTypeFilter = metadataOnlyFilter });
            metaBytesRead = counting.TotalBytesRead;

            Assert.Empty(metaContainer.Assets);
        }

        // 3. Pass1WarpsOnlyFilter via byte-counting stream
        long warpBytesRead;
        using (var counting = new ByteCountingStream(new MemoryStream(archiveBytes)))
        {
            var warpContainer = adapter.Load(counting, new ArchiveContainerLoadOptions { AssetTypeFilter = pass1WarpsFilter });
            warpBytesRead = counting.TotalBytesRead;

            Assert.Equal(10, warpContainer.Assets.Count);
            Assert.All(warpContainer.Assets, a => Assert.Equal(24, a.Data.Length));
        }

        // 4. Archive.InspectManifest(path) count check
        var manifest = Archive.InspectManifest(path);
        Assert.Equal(10 + largeAssetCount, manifest.Count);

        // Deterministic invariants: bytes read must be far below the 4 MiB DPAK payload size
        long maxExpectedBytesRead = totalLargePayloadBytes / 20; // < 5% of DPAK payload
        Assert.True(manifestBytesRead < maxExpectedBytesRead, $"Expected manifest bytes read ({manifestBytesRead}) < {maxExpectedBytesRead}.");
        Assert.True(metaBytesRead < maxExpectedBytesRead, $"Expected MetadataOnlyFilter bytes read ({metaBytesRead}) < {maxExpectedBytesRead}.");
        Assert.True(warpBytesRead < maxExpectedBytesRead, $"Expected Pass1WarpsOnlyFilter bytes read ({warpBytesRead}) < {maxExpectedBytesRead}.");
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void SelectiveAndManifestLoadsAvoidUnmatchedPayloadAllocations()
    {
        const int largeAssetCount = 64;
        const int largeAssetSize = 65536;
        const long totalLargePayloadBytes = (long)largeAssetCount * largeAssetSize; // 4,194,304 bytes

        (byte[] archiveBytes, string path) = BuildLargeDpakRegressionArchive(largeAssetCount, largeAssetSize, "large_regression_alloc.HIP");
        var adapter = new EvilHopContainerAdapter();
        var pass1WarpsFilter = RandomizerWarpGraphPlanner.SelectPass1Filter(
            needsWarps: true, needsTokens: false, needsScoobyPowerups: false);
        var metadataOnlyFilter = RandomizerWarpGraphPlanner.SelectPass1Filter(
            needsWarps: false, needsTokens: false, needsScoobyPowerups: false);

        // Warmup once to avoid one-time JIT/type-init allocations in measurement
        _ = adapter.Load(new MemoryStream(archiveBytes), new ArchiveContainerLoadOptions { LoadAssetPayloads = false });
        _ = adapter.Load(new MemoryStream(archiveBytes), new ArchiveContainerLoadOptions { AssetTypeFilter = metadataOnlyFilter });
        _ = adapter.Load(new MemoryStream(archiveBytes), new ArchiveContainerLoadOptions { AssetTypeFilter = pass1WarpsFilter });
        _ = Archive.InspectManifest(path);

        long manifestAlloc;
        using (var counting = new ByteCountingStream(new MemoryStream(archiveBytes)))
        {
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var manifestContainer = adapter.Load(counting, new ArchiveContainerLoadOptions { LoadAssetPayloads = false });
            manifestAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            Assert.Equal(10 + largeAssetCount, manifestContainer.Assets.Count);
        }

        long metaAlloc;
        using (var counting = new ByteCountingStream(new MemoryStream(archiveBytes)))
        {
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var metaContainer = adapter.Load(counting, new ArchiveContainerLoadOptions { AssetTypeFilter = metadataOnlyFilter });
            metaAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            Assert.Empty(metaContainer.Assets);
        }

        long warpAlloc;
        using (var counting = new ByteCountingStream(new MemoryStream(archiveBytes)))
        {
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var warpContainer = adapter.Load(counting, new ArchiveContainerLoadOptions { AssetTypeFilter = pass1WarpsFilter });
            warpAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            Assert.Equal(10, warpContainer.Assets.Count);
        }

        long inspectAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        var manifest = Archive.InspectManifest(path);
        long inspectAlloc = GC.GetAllocatedBytesForCurrentThread() - inspectAllocBefore;
        Assert.Equal(10 + largeAssetCount, manifest.Count);

        long maxExpectedAllocBytes = totalLargePayloadBytes / 10; // < 10% of DPAK payload
        Assert.True(manifestAlloc < maxExpectedAllocBytes, $"Expected manifest alloc ({manifestAlloc}) < {maxExpectedAllocBytes}.");
        Assert.True(metaAlloc < maxExpectedAllocBytes, $"Expected MetadataOnlyFilter alloc ({metaAlloc}) < {maxExpectedAllocBytes}.");
        Assert.True(warpAlloc < maxExpectedAllocBytes, $"Expected Pass1WarpsOnlyFilter alloc ({warpAlloc}) < {maxExpectedAllocBytes}.");
        Assert.True(inspectAlloc < maxExpectedAllocBytes, $"Expected Archive.InspectManifest alloc ({inspectAlloc}) < {maxExpectedAllocBytes}.");
    }

    private (byte[] ArchiveBytes, string Path) BuildLargeDpakRegressionArchive(int largeAssetCount, int largeAssetSize, string fileName)
    {
        // Build a synthetic 4+ MiB BFBB GameCube archive:
        // 10 PORT warps (240 bytes total) + 64 large 65,536-byte RWTX/MODL assets (4,194,304 bytes).
        var assets = new List<AssetRecord>(10 + largeAssetCount);
        var layerIds = new List<uint>(10 + largeAssetCount);
        uint nextId = 0x40000001u;

        for (int i = 0; i < 10; i++)
        {
            uint id = nextId++;
            var data = new byte[24];
            data[0] = (byte)(i + 1);
            assets.Add(new AssetRecord
            {
                AssetID = id,
                AssetKind = new AssetKind(AssetType.Portal),
                Flags = AssetFlags.SourceVirtual,
                AssetName = $"PORT_{i:D2}",
                Data = data,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            });
            layerIds.Add(id);
        }

        for (int i = 0; i < largeAssetCount; i++)
        {
            uint id = nextId++;
            var data = new byte[largeAssetSize];
            data[0] = (byte)(i + 1);
            assets.Add(new AssetRecord
            {
                AssetID = id,
                AssetKind = new AssetKind(i % 2 == 0 ? AssetType.Texture : AssetType.Model),
                Flags = AssetFlags.SourceVirtual,
                AssetName = $"LARGE_{i:D2}",
                Data = data,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            });
            layerIds.Add(id);
        }

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            new ArchivePackageMetadata
            {
                Platform = new ArchivePlatformMetadata
                {
                    PlatformId = "GC",
                    PlatformName = "GameCube",
                    Region = "NTSC",
                    Language = "US Common",
                    GameName = "Sponge Bob"
                }
            },
            assets,
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = layerIds }],
            formatProfile: Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile);

        byte[] archiveBytes = ArchiveContainerAdapter.Default.SaveToBytes(container, includeHipb: false);
        string path = Path.Combine(tempDir, fileName);
        File.WriteAllBytes(path, archiveBytes);
        return (archiveBytes, path);
    }

    private static byte[] BuildMultiAssetArchiveBytes(GameVersion game, Platform platform)
    {
        var portData = new byte[24];
        portData[0] = 0x42;
        portData[23] = 0x99;

        var rwtxData = new byte[1024];
        rwtxData[0] = 0x16;
        BinaryPrimitives.WriteUInt32BigEndian(rwtxData.AsSpan(52, 4), 0x00000006u);

        var dynaUiBox = BuildDynaPayload(DynamicKind.UIBox, platform, totalLength: 32);
        var dynaFlame = BuildDynaPayload(DynamicKind.FlameEmitter, platform, totalLength: 32);

        ArchivePlatformMetadata platMeta = game == GameVersion.N100F
            ? null
            : new ArchivePlatformMetadata
            {
                PlatformId = "GC",
                PlatformName = "GameCube",
                Region = "NTSC",
                Language = "US Common",
                GameName = game.ToString()
            };

        var container = new ArchiveContainer(
            game,
            platform,
            new ArchivePackageMetadata
            {
                CreatedDate = game == GameVersion.N100F
                    ? (int)new DateTimeOffset(2002, 8, 15, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds()
                    : 0,
                Platform = platMeta
            },
            [
                new AssetRecord
                {
                    AssetID = 0x30000001,
                    AssetKind = new AssetKind(AssetType.Portal),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "PORT_TEST",
                    Data = portData,
                    Game = game,
                    Platform = platform
                },
                new AssetRecord
                {
                    AssetID = 0x30000002,
                    AssetKind = new AssetKind(AssetType.Texture),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "RWTX_TEST",
                    Data = rwtxData,
                    Game = game,
                    Platform = platform
                },
                new AssetRecord
                {
                    AssetID = 0x30000003,
                    AssetKind = AssetKind.FromDynamic(DynamicKind.UIBox),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "DYNA_UIBOX",
                    Data = dynaUiBox,
                    Game = game,
                    Platform = platform
                },
                new AssetRecord
                {
                    AssetID = 0x30000004,
                    AssetKind = AssetKind.FromDynamic(DynamicKind.FlameEmitter),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "DYNA_FLAME",
                    Data = dynaFlame,
                    Game = game,
                    Platform = platform
                },
                new AssetRecord
                {
                    AssetID = 0x30000005,
                    AssetKind = new AssetKind(AssetType.Model),
                    Flags = AssetFlags.SourceVirtual,
                    AssetName = "MODL_EMPTY",
                    Data = [],
                    Game = game,
                    Platform = platform
                }
            ],
            [
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = [0x30000001, 0x30000002, 0x30000003, 0x30000004, 0x30000005]
                }
            ],
            formatProfile: Serializer.Create(game, platform).Profile);

        return ArchiveContainerAdapter.Default.SaveToBytes(container, includeHipb: false);
    }

    private static byte[] BuildDynaPayload(DynamicKind kind, Platform platform, int totalLength)
    {
        var data = new byte[totalLength];
        if (platform == Platform.GameCube)
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8, 4), (uint)kind);
        else
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8, 4), (uint)kind);
        return data;
    }

    private static FormatProfile ProfileOf(string build, GameVersion game, Platform platform)
    {
        var release = Serializer.Create(game, platform).Profile;
        return build switch
        {
            "b301" => release with { SurfaceHasDamageFields = false },
            "db05" => release with
            {
                TimerHasRandomRange = false,
                BoulderHasSoundFalloff = false,
                ShrapnelSoundHasExtendedFields = false,
            },
            "db05 Xbox" => release with
            {
                EntityHasPadding = false,
                TimerHasRandomRange = false,
                BoulderHasSoundFalloff = false,
                ShrapnelHasExtendedFragFields = false,
                ShrapnelSoundHasExtendedFields = false,
                ShrapnelProjectileHasIntermediateFields = true,
            },
            "gl01" => release with
            {
                EntityHasPadding = false,
                VillainHasTaskWidgetSecondId = false,
                TimerHasRandomRange = false,
                SurfaceHasDamageFields = false,
                DestructibleObjectHasSwapEffects = false,
                BoulderHasSoundFalloff = false,
                ShrapnelHasExtendedFragFields = false,
                ShrapnelSoundHasExtendedFields = false,
            },
            "Incredibles prototype" => release with
            {
                PickupTypesHasPulseFields = false,
                UIHasForceAlphaWrite = false,
                FlameEmitterHasSound = false,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(build))
        };
    }

    private string SavePrototypeArchive(FormatProfile profile)
    {
        AssetKind[] kinds = profile.Game == GameVersion.BFBB
            ? [
                new(AssetType.Portal),
                new(AssetType.SimpleObject),
                new(AssetType.Surface),
                new(AssetType.Timer),
                new(AssetType.Villain),
                new(AssetType.Boulder),
                new(AssetType.DestructibleObject)
            ]
            : [
                new(AssetType.Portal),
                AssetKind.FromDynamic(DynamicKind.UIBox),
                AssetKind.FromDynamic(DynamicKind.UIImage),
                AssetKind.FromDynamic(DynamicKind.FlameEmitter)
            ];

        using var archive = new Archive(
            profile.Platform.Value,
            profile.Game,
            new DateTime(2003, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            "Mon Sep 01 00:00:00 2003",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            formatProfile: profile);

        int layer = archive.AddLayer(LayerType.Default);
        foreach (var kind in kinds)
        {
            string name = $"{kind.AssetType}_{kind.DynamicKind}";
            var record = new AssetRecord
            {
                AssetID = AssetRecord.BKDRHash(name),
                AssetName = name,
                AssetFileName = "",
                AssetKind = kind,
                Flags = AssetFlags.SourceVirtual
            };
            var host = Archive.CreateDefaultAssetHost(record, profile.Game, profile.Platform.Value, out _, profile);
            archive.AddNewAssetHost(host, layer);
        }

        string path = Path.Combine(tempDir, $"{profile.Game}_{profile.Platform}_{Guid.NewGuid():N}.HIP");
        archive.LegacySave = true;
        archive.Save(path);
        return path;
    }

    [Fact]
    public void OverlappingAhdrSlicesThrowInvalidDataExceptionInSelectiveLoadWhileManifestInspectionSucceeds()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 9, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        byte[] largePayload = new byte[256];
        for (int i = 0; i < largePayload.Length; i++)
            largePayload[i] = (byte)(i & 0xFF);

        var firstPortal = new AssetRecord
        {
            AssetID = 0x20000001,
            AssetKind = new AssetKind(AssetType.Portal),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "PORTAL_1",
            Data = largePayload,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        var overlappingPortal = new AssetRecord
        {
            AssetID = 0x20000002,
            AssetKind = new AssetKind(AssetType.Portal),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "PORTAL_2",
            Data = [0x01, 0x02, 0x03, 0x04],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        var ignoredText = new AssetRecord
        {
            AssetID = 0x20000003,
            AssetKind = new AssetKind(AssetType.Text),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "TEXT_1",
            Data = [0x05, 0x06, 0x07, 0x08],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            [firstPortal, overlappingPortal, ignoredText],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [firstPortal.AssetID, overlappingPortal.AssetID, ignoredText.AssetID], DebugValue = -1 }],
            hipb: new ArchiveHipbMetadata());

        byte[] crafted = adapter.SaveToBytes(container, includeHipb: false);
        CopyAhdrSlice(crafted, sourceAssetId: firstPortal.AssetID, targetAssetId: overlappingPortal.AssetID);

        using (var selectiveStream = new MemoryStream(crafted))
        {
            var ex = Assert.Throws<InvalidDataException>(() => adapter.Load(selectiveStream, new ArchiveContainerLoadOptions
            {
                KnownGame = GameVersion.BFBB,
                AssetTypeFilter = static k => k.AssetType == AssetType.Portal,
                LoadAssetPayloads = true
            }));
            Assert.Contains($"{overlappingPortal.AssetID:X8}", ex.Message);
        }

        // Manifest inspection (LoadAssetPayloads = false) does not allocate payloads and continues working.
        using (var manifestStream = new MemoryStream(crafted))
        {
            var manifest = adapter.Load(manifestStream, new ArchiveContainerLoadOptions
            {
                KnownGame = GameVersion.BFBB,
                LoadAssetPayloads = false
            });
            Assert.Equal(3, manifest.Assets.Count);
            Assert.All(manifest.Assets, a => Assert.Empty(a.Data));
        }
    }

    [Fact]
    public void OverlappingFormatProfileProbeSlicesThrowInvalidDataExceptionInSelectiveLoad()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 9, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        byte[] largePayload = new byte[256];
        for (int i = 0; i < largePayload.Length; i++)
            largePayload[i] = (byte)(i & 0xFF);

        var retainedPortal = new AssetRecord
        {
            AssetID = 0x30000001,
            AssetKind = new AssetKind(AssetType.Portal),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "RETAINED_PORTAL",
            Data = largePayload,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        var probeSurface1 = new AssetRecord
        {
            AssetID = 0x30000002,
            AssetKind = new AssetKind(AssetType.Surface),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "PROBE_SURF_1",
            Data = [0x01, 0x02, 0x03, 0x04],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        var probeSurface2 = new AssetRecord
        {
            AssetID = 0x30000003,
            AssetKind = new AssetKind(AssetType.Surface),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "PROBE_SURF_2",
            Data = [0x05, 0x06, 0x07, 0x08],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            [retainedPortal, probeSurface1, probeSurface2],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [retainedPortal.AssetID, probeSurface1.AssetID, probeSurface2.AssetID], DebugValue = -1 }],
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);

        // Case 1: Retained asset + unretained format-profile probe together exceed DPAK length.
        byte[] retainedPlusProbe = (byte[])saved.Clone();
        CopyAhdrSlice(retainedPlusProbe, sourceAssetId: retainedPortal.AssetID, targetAssetId: probeSurface1.AssetID);
        using (var stream = new MemoryStream(retainedPlusProbe))
        {
            var ex = Assert.Throws<InvalidDataException>(() => adapter.Load(stream, new ArchiveContainerLoadOptions
            {
                KnownGame = GameVersion.BFBB,
                AssetTypeFilter = static k => k.AssetType == AssetType.Portal,
                LoadAssetPayloads = true
            }));
            Assert.Contains($"{probeSurface1.AssetID:X8}", ex.Message);
        }

        // Case 2: Multiple unretained format-profile probes alone exceed DPAK length when 0 assets are retained.
        byte[] probesOnly = (byte[])saved.Clone();
        CopyAhdrSlice(probesOnly, sourceAssetId: retainedPortal.AssetID, targetAssetId: probeSurface1.AssetID);
        CopyAhdrSlice(probesOnly, sourceAssetId: retainedPortal.AssetID, targetAssetId: probeSurface2.AssetID);
        using (var stream = new MemoryStream(probesOnly))
        {
            var ex = Assert.Throws<InvalidDataException>(() => adapter.Load(stream, new ArchiveContainerLoadOptions
            {
                KnownGame = GameVersion.BFBB,
                AssetTypeFilter = static k => k.AssetType == AssetType.Text,
                LoadAssetPayloads = true
            }));
            Assert.Contains($"{probeSurface2.AssetID:X8}", ex.Message);
        }
    }

    [Fact]
    public void MultipleZeroByteAssetsSharingOffsetZeroLoadNormallyInSelectiveLoad()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 9, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        var empty1 = new AssetRecord
        {
            AssetID = 0x40000001,
            AssetKind = new AssetKind(AssetType.Portal),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "EMPTY_PORTAL_1",
            Data = [],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        var empty2 = new AssetRecord
        {
            AssetID = 0x40000002,
            AssetKind = new AssetKind(AssetType.Portal),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "EMPTY_PORTAL_2",
            Data = [],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        var nonEmpty = new AssetRecord
        {
            AssetID = 0x40000003,
            AssetKind = new AssetKind(AssetType.Portal),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "VALID_PORTAL",
            Data = [0xAA, 0xBB, 0xCC, 0xDD],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            [empty1, empty2, nonEmpty],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [empty1.AssetID, empty2.AssetID, nonEmpty.AssetID], DebugValue = -1 }],
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);
        foreach (uint id in new[] { empty1.AssetID, empty2.AssetID })
        {
            int ahdr = FindAhdrIndex(saved, id);
            Assert.True(ahdr >= 0, $"Could not locate AHDR for {id:X8}.");
            BinaryPrimitives.WriteUInt32BigEndian(saved.AsSpan(ahdr + 16, 4), 0u);
        }

        using var stream = new MemoryStream(saved);
        var loaded = adapter.Load(stream, new ArchiveContainerLoadOptions
        {
            KnownGame = GameVersion.BFBB,
            AssetTypeFilter = static k => k.AssetType == AssetType.Portal,
            LoadAssetPayloads = true
        });

        Assert.Equal(3, loaded.Assets.Count);
        Assert.Empty(Assert.Single(loaded.Assets, a => a.AssetID == empty1.AssetID).Data);
        Assert.Empty(Assert.Single(loaded.Assets, a => a.AssetID == empty2.AssetID).Data);
        Assert.Equal(nonEmpty.Data, Assert.Single(loaded.Assets, a => a.AssetID == nonEmpty.AssetID).Data);
    }

    private static int FindAhdrIndex(byte[] archiveBytes, uint assetId)
    {
        for (int i = 0; i <= archiveBytes.Length - 24; i++)
        {
            if (archiveBytes[i] == (byte)'A' && archiveBytes[i + 1] == (byte)'H' && archiveBytes[i + 2] == (byte)'D' && archiveBytes[i + 3] == (byte)'R')
            {
                uint id = BinaryPrimitives.ReadUInt32BigEndian(archiveBytes.AsSpan(i + 8, 4));
                if (id == assetId)
                    return i;
            }
        }

        return -1;
    }

    private static void CopyAhdrSlice(byte[] archiveBytes, uint sourceAssetId, uint targetAssetId)
    {
        int sourceAhdr = FindAhdrIndex(archiveBytes, sourceAssetId);
        int targetAhdr = FindAhdrIndex(archiveBytes, targetAssetId);
        Assert.True(sourceAhdr >= 0, $"Could not locate AHDR for {sourceAssetId:X8}.");
        Assert.True(targetAhdr >= 0, $"Could not locate AHDR for {targetAssetId:X8}.");

        uint offset = BinaryPrimitives.ReadUInt32BigEndian(archiveBytes.AsSpan(sourceAhdr + 16, 4));
        uint size = BinaryPrimitives.ReadUInt32BigEndian(archiveBytes.AsSpan(sourceAhdr + 20, 4));
        BinaryPrimitives.WriteUInt32BigEndian(archiveBytes.AsSpan(targetAhdr + 16, 4), offset);
        BinaryPrimitives.WriteUInt32BigEndian(archiveBytes.AsSpan(targetAhdr + 20, 4), size);
    }

    private static int FindBigEndianUInt32(byte[] buffer, uint value)
    {
        Span<byte> needle = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(needle, value);
        return buffer.AsSpan().IndexOf(needle);
    }

    private sealed class ByteCountingStream(Stream inner) : Stream
    {
        public long TotalBytesRead { get; private set; }

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            TotalBytesRead += read;
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = inner.Read(buffer);
            TotalBytesRead += read;
            return read;
        }

        public override int ReadByte()
        {
            int b = inner.ReadByte();
            if (b >= 0)
                TotalBytesRead++;
            return b;
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override int ReadByte() => inner.ReadByte();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
