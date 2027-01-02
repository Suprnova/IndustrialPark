using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.Other;
using Archive = IndustrialPark.Archives.Archive;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest.Archives;

[Collection("Asset reference display")]
public class AssetSessionLifecycleTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "IndustrialParkAssetSessionTests_" + Guid.NewGuid().ToString("N"));

    public AssetSessionLifecycleTests()
    {
        Directory.CreateDirectory(directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }

    public static IEnumerable<object[]> All18GamePlatformPairs()
    {
        var games = new[]
        {
            GameVersion.N100F,
            GameVersion.BFBB,
            GameVersion.Incredibles,
            GameVersion.TSSM,
            GameVersion.ROTU,
            GameVersion.Ratatouille
        };
        var platforms = new[]
        {
            Platform.PlayStation2,
            Platform.GameCube,
            Platform.Xbox
        };

        foreach (var game in games)
            foreach (var platform in platforms)
                yield return [game, platform];
    }

    [Theory]
    [MemberData(nameof(All18GamePlatformPairs))]
    public void GeneratePackageDelegatesToEvilHopArchiveCreateAcrossAll18Pairs(GameVersion game, Platform platform)
    {
        var fileDate = new DateTime(2004, 11, 5, 12, 30, 0, DateTimeKind.Utc);
        const string dateString = "Fri Nov 05 2004";
        int beforeUnix = (int)((DateTimeOffset)DateTime.Now).ToUnixTimeSeconds() - 2;

        var metadata = ArchiveService.GeneratePackage(platform, game, fileDate, dateString);

        int afterUnix = (int)((DateTimeOffset)DateTime.Now).ToUnixTimeSeconds() + 2;

        var expectedArchive = EvilHop.Archive.Create(Serializer.Create(game, platform));
        var expectedPack = expectedArchive.Roots.OfType<Package>().First();

        Assert.Equal(expectedPack.Version.SubVersion, metadata.SubVersion);
        Assert.Equal(expectedPack.Version.ClientVersion, metadata.ClientVersion);
        Assert.Equal(expectedPack.Version.CompatVersion, metadata.CompatVersion);
        Assert.Equal(expectedPack.Flags.Flags, metadata.Flags);
        Assert.Equal((int)((DateTimeOffset)fileDate).ToUnixTimeSeconds(), metadata.CreatedDate);
        Assert.Equal(dateString, metadata.CreatedDateString);
        Assert.InRange(metadata.ModifiedDate, beforeUnix, afterUnix);

        if (expectedPack.Platform == null)
        {
            Assert.Null(metadata.Platform);
        }
        else
        {
            Assert.NotNull(metadata.Platform);
            Assert.Equal(expectedPack.Platform.PlatformId ?? "", metadata.Platform.PlatformId);
            Assert.Equal(expectedPack.Platform.PlatformName, metadata.Platform.PlatformName);
            Assert.Equal(expectedPack.Platform.Region ?? "", metadata.Platform.Region);
            Assert.Equal(expectedPack.Platform.Language ?? "", metadata.Platform.Language);
            Assert.Equal(expectedPack.Platform.GameName ?? "", metadata.Platform.GameName);
        }
    }

    [Fact]
    public void LoadRetainsEvilHopArchiveOnArchiveContainer()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var text = new AssetRecord("retained_text", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };
        var hipb = new ArchiveHipbMetadata
        {
            ScoobyPlatform = Platform.PlayStation2,
            IncrediblesGame = GameVersion.BFBB,
            LayerNames = new Dictionary<int, string> { [0] = "RetainedLayer" }
        };

        byte[] bytes = adapter.SaveToBytes(new ArchiveContainer(GameVersion.BFBB, Platform.PlayStation2, package, [text], layers, hipb), includeHipb: true);

        using var ms = new MemoryStream(bytes);
        var loaded = adapter.Load(ms);

        Assert.NotNull(loaded.EvilHopArchive);
        Assert.Equal(GameVersion.BFBB, loaded.EvilHopArchive.Serializer.Profile.Game);
        Assert.Contains(loaded.EvilHopArchive.Roots, r => r is HIPA);
        Assert.Contains(loaded.EvilHopArchive.Roots, r => r is Package);
        Assert.Contains(loaded.EvilHopArchive.Roots, r => r is Dictionary);
        Assert.Contains(loaded.EvilHopArchive.Roots, r => r is AssetStream);
        Assert.Contains(loaded.EvilHopArchive.Roots, r => r is HIPB);
    }

    [Fact]
    public void LayerMutationsReindexHipbLayerNamesAndPersistAcrossSaveReload()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            int l0 = archive.AddLayer(LayerType.Default);
            int l1 = archive.AddLayer(LayerType.Model);
            int l2 = archive.AddLayer(LayerType.Texture);
            archive.RenameLayer(l0, "Zero");
            archive.RenameLayer(l1, "One");
            archive.RenameLayer(l2, "Two");

            // Insert at index 1 -> shifts "One" -> 2, "Two" -> 3
            int inserted = archive.AddLayer(LayerType.BSP, 1);
            Assert.Equal(1, inserted);
            Assert.Equal(4, archive.LayerCount);
            Assert.Equal(LayerType.BSP, archive.GetLayerTypeGeneric(1));
            Assert.Equal("Zero", archive.GetLayerName(0));
            Assert.Null(archive.GetLayerName(1));
            Assert.Equal("One", archive.GetLayerName(2));
            Assert.Equal("Two", archive.GetLayerName(3));

            // MoveLayerUp(3) swaps index 3 ("Two") and index 2 ("One")
            Assert.True(archive.MoveLayerUp(3));
            Assert.Equal(LayerType.Texture, archive.GetLayerTypeGeneric(2));
            Assert.Equal(LayerType.Model, archive.GetLayerTypeGeneric(3));
            Assert.Equal("Two", archive.GetLayerName(2));
            Assert.Equal("One", archive.GetLayerName(3));

            // MoveLayerDown(0) swaps index 0 ("Zero") and index 1 (BSP)
            Assert.True(archive.MoveLayerDown(0));
            Assert.Equal(LayerType.BSP, archive.GetLayerTypeGeneric(0));
            Assert.Equal(LayerType.Default, archive.GetLayerTypeGeneric(1));
            Assert.Null(archive.GetLayerName(0));
            Assert.Equal("Zero", archive.GetLayerName(1));

            // SetLayerType mutates LayerRepository layer type
            archive.SetLayerType(0, LayerType.Animation);
            Assert.Equal(LayerType.Animation, archive.GetLayerTypeGeneric(0));

            // RemoveLayer(0) shifts remaining names down by 1: 0="Zero", 1="Two", 2="One"
            archive.RemoveLayer(0);
            Assert.Equal(3, archive.LayerCount);
            Assert.Equal("Zero", archive.GetLayerName(0));
            Assert.Equal("Two", archive.GetLayerName(1));
            Assert.Equal("One", archive.GetLayerName(2));

            // Add an asset and verify persistence across save and reload
            var record = new AssetRecord("layer_test_text", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2);
            archive.AddNewAsset(record, 0);

            string path = Path.Combine(directory, "layer_mutations.hip");
            archive.Save(path);

            var reloaded = ArchiveContainerAdapter.Default.Load(path);
            Assert.Equal(3, reloaded.Layers.Count);
            Assert.Equal(LayerType.Default, reloaded.Layers[0].Type);
            Assert.Equal(LayerType.Texture, reloaded.Layers[1].Type);
            Assert.Equal(LayerType.Model, reloaded.Layers[2].Type);
            Assert.Equal("Zero", reloaded.Hipb.GetLayerName(0));
            Assert.Equal("Two", reloaded.Hipb.GetLayerName(1));
            Assert.Equal("One", reloaded.Hipb.GetLayerName(2));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void LayerRepositorySwapAndSetLayerIndicesPersistOrderAndHipbNamesAcrossSaveReload()
    {
        var session = new ArchiveSession(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test");
        var repo = new LayerRepository(autoLayers: false);

        repo.Add(LayerType.Default);
        repo.Add(LayerType.Model);
        repo.Add(LayerType.Texture);
        repo.Add(LayerType.Animation);
        repo.RenameLayer(0, "A");
        repo.RenameLayer(1, "B");
        repo.RenameLayer(2, "C");
        repo.RenameLayer(3, "D");

        var textA = new AssetRecord("swap_a", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
        var textD = new AssetRecord("swap_d", AssetType.Text, AssetFlags.SourceFile, [5, 6, 7, 8], GameVersion.BFBB, Platform.GameCube);
        repo.AddAsset(0, textA.AssetID);
        repo.AddAsset(3, textD.AssetID);

        // Non-adjacent swap: 0 ("A") <-> 3 ("D")
        Assert.True(repo.SwapLayers(0, 3));
        Assert.Equal([LayerType.Animation, LayerType.Model, LayerType.Texture, LayerType.Default], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        Assert.Equal("D", repo.GetLayerName(0));
        Assert.Equal("B", repo.GetLayerName(1));
        Assert.Equal("C", repo.GetLayerName(2));
        Assert.Equal("A", repo.GetLayerName(3));
        Assert.Equal(3, repo.GetLayerFromAssetID(textA.AssetID));
        Assert.Equal(0, repo.GetLayerFromAssetID(textD.AssetID));

        // SetLayerIndices permutation: old 0->2, 1->0, 2->3, 3->1 => [B, A, D, C]
        repo.SetLayerIndices([2, 0, 3, 1]);
        Assert.Equal([LayerType.Model, LayerType.Default, LayerType.Animation, LayerType.Texture], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        var layerNames = repo.GetLayerNames();
        Assert.Equal("B", layerNames[0]);
        Assert.Equal("A", layerNames[1]);
        Assert.Equal("D", layerNames[2]);
        Assert.Equal("C", layerNames[3]);
        Assert.Equal(1, repo.GetLayerFromAssetID(textA.AssetID));
        Assert.Equal(2, repo.GetLayerFromAssetID(textD.AssetID));

        var hosts = new[]
        {
            AssetHost.FromLegacy(new AssetGeneric(textA), Platform.GameCube),
            AssetHost.FromLegacy(new AssetGeneric(textD), Platform.GameCube)
        };
        var container = ArchiveService.BuildContainer(session, hosts, repo);
        var adapter = new EvilHopContainerAdapter();
        byte[] bytes = adapter.SaveToBytes(container, includeHipb: true);
        using var ms = new MemoryStream(bytes);
        var reloaded = adapter.Load(ms);

        Assert.Equal([LayerType.Model, LayerType.Default, LayerType.Animation, LayerType.Texture], reloaded.Layers.Select(l => l.Type).ToArray());
        Assert.Equal("B", reloaded.Hipb.GetLayerName(0));
        Assert.Equal("A", reloaded.Hipb.GetLayerName(1));
        Assert.Equal("D", reloaded.Hipb.GetLayerName(2));
        Assert.Equal("C", reloaded.Hipb.GetLayerName(3));
        Assert.Equal([textA.AssetID], reloaded.Layers[1].AssetIds.ToArray());
        Assert.Equal([textD.AssetID], reloaded.Layers[2].AssetIds.ToArray());
    }

    [Fact]
    public void ArchiveTransformerCreateJSPInfoAndBSPLayersPersistsOrderAndNamesAcrossSaveReload()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            int texLayer = archive.AddLayer(LayerType.Texture);
            int defLayer = archive.AddLayer(LayerType.Default);
            archive.RenameLayer(texLayer, "Textures");
            archive.RenameLayer(defLayer, "Objects");

            var vertices = new Vertex3[]
            {
                new(0f, 0f, 0f),
                new(1f, 0f, 0f),
                new(0f, 1f, 0f)
            };
            var triangles = new RenderWareFile.Triangle[]
            {
                new() { materialIndex = 0, vertex1 = 0, vertex2 = 1, vertex3 = 2 }
            };
            var geometry = new Geometry_000F(
                materialList: new MaterialList_0008([
                    new Material_0007(
                        materialStruct: new MaterialStruct_0001
                        {
                            color = new RenderWareFile.Color(255, 255, 255, 255),
                            ambient = 1f,
                            specular = 1f,
                            diffuse = 1f
                        },
                        texture: null,
                        materialExtension: new Extension_0003())
                ]),
                geometryStruct: new GeometryStruct_0001
                {
                    geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                    numTriangles = triangles.Length,
                    numVertices = vertices.Length,
                    numMorphTargets = 1,
                    ambient = 1f,
                    specular = 1f,
                    diffuse = 1f,
                    triangles = triangles,
                    morphTargets =
                    [
                        new MorphTarget
                        {
                            hasNormals = 0,
                            hasVertices = 1,
                            sphereCenter = new Vertex3(0.5f, 0.5f, 0f),
                            radius = 1f,
                            vertices = vertices
                        }
                    ]
                },
                geometryExtension: new Extension_0003([
                    new BinMeshPLG_050E
                    {
                        binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
                        numMeshes = 1,
                        totalIndexCount = 3,
                        binMeshList =
                        [
                            new BinMesh
                            {
                                materialIndex = 0,
                                indexCount = 3,
                                vertexIndices = [0, 1, 2]
                            }
                        ]
                    }
                ]));
            var clump = new Clump_0010(
                new FrameList_000E([new Frame()], [new Extension_0003()]),
                new GeometryList_001A([geometry]),
                [
                    new Atomic_0014
                    {
                        atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render | AtomicFlags.CollisionTest),
                        atomicExtension = new Extension_0003()
                    }
                ],
                new Extension_0003());
            byte[] jspBytes = RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);

            var jspRecord = new AssetRecord("level_part0", AssetType.JSP, AssetFlags.SourceFile, jspBytes, GameVersion.BFBB, Platform.GameCube);
            var createdInfos = archive.Transformer.CreateJSPInfoAndBSPLayers([[jspRecord]], overwrite: true, archive.ContainsAsset);

            Assert.Single(createdInfos);
            Assert.Equal(6, archive.LayerCount);
            Assert.Equal(LayerType.Texture, archive.GetLayerTypeGeneric(0));
            Assert.Equal(LayerType.BSP, archive.GetLayerTypeGeneric(1));
            Assert.Equal(LayerType.BSP, archive.GetLayerTypeGeneric(2));
            Assert.Equal(LayerType.BSP, archive.GetLayerTypeGeneric(3));
            Assert.Equal(LayerType.JSPInfo, archive.GetLayerTypeGeneric(4));
            Assert.Equal(LayerType.Default, archive.GetLayerTypeGeneric(5));
            Assert.Equal("Textures", archive.GetLayerName(0));
            Assert.Equal("Objects", archive.GetLayerName(5));

            string path = Path.Combine(directory, "jsp_bsp_layers.hip");
            archive.Save(path);

            var reloaded = ArchiveContainerAdapter.Default.Load(path);
            Assert.Equal(6, reloaded.Layers.Count);
            Assert.Equal(LayerType.BSP, reloaded.Layers[1].Type);
            Assert.Equal(LayerType.JSPInfo, reloaded.Layers[4].Type);
            Assert.Equal("Textures", reloaded.Hipb.GetLayerName(0));
            Assert.Equal("Objects", reloaded.Hipb.GetLayerName(5));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void HybridArchiveWithEvilHopBackedLegacyAndCustomFourCcRoundTripsExactBytes()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            int layer = archive.AddLayer(LayerType.Default);

            // 1. EvilHop-backed asset (PickupTableAsset)
            var evilPick = new PickupTableAsset
            {
                Id = new AssetId(AssetRecord.BKDRHash("hybrid_pick")),
                Name = "hybrid_pick",
                FileName = "pick.dat"
            };
            evilPick.Entries.Add(new PickupTableAsset.Entry
            {
                PickupHash = 0x11223344u,
                Flags = 3,
                ModelId = new AssetId(0x55667788u)
            });
            var evilHost = AssetHost.FromEvilHop(evilPick, GameVersion.BFBB, Platform.PlayStation2, flags: AssetFlags.SourceFile);
            Assert.True(evilHost.IsEvilHopBacked);
            byte[] expectedPickBytes = evilHost.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2).Data;
            archive.AddNewAssetHost(evilHost, layer);

            // 2. Legacy-backed asset
            var legacyCounter = new DynaEnemyIN2Rat("legacy_blob", new SharpDX.Vector3(7f, 0f, 0f));
            legacyCounter.SetGame(GameVersion.BFBB);
            byte[] legacyBytes = legacyCounter.Serialize(Endianness.Little);
            archive.AddNewAsset(legacyCounter, layer);

            // 3. Custom FourCC asset
            var customType = EvilHopExtensions.AssetTypeFromCode("X;Z ");
            byte[] customBytes = [0xDE, 0xAD, 0xBE, 0xEF];
            var customRecord = new AssetRecord("custom_blob", customType, AssetFlags.SourceVirtual, customBytes, GameVersion.BFBB, Platform.PlayStation2);
            archive.AddNewAsset(customRecord, layer);

            string path = Path.Combine(directory, "hybrid_roundtrip.hip");
            archive.Save(path);

            var reloaded = ArchiveContainerAdapter.Default.Load(path);

            var loadedPick = Assert.Single(reloaded.Assets, a => a.AssetID == evilHost.AssetID);
            Assert.Equal(AssetType.PickupTable, loadedPick.AssetType);
            Assert.Equal(expectedPickBytes, loadedPick.Data);

            var loadedLegacy = Assert.Single(reloaded.Assets, a => a.AssetID == legacyCounter.assetID);
            Assert.Equal(legacyBytes, loadedLegacy.Data);

            var loadedCustom = Assert.Single(reloaded.Assets, a => a.AssetID == customRecord.AssetID);
            Assert.Equal(customType, loadedCustom.AssetType);
            Assert.Equal("X;Z ", loadedCustom.GetAssetTypeCode());
            Assert.Equal(customBytes, loadedCustom.Data);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void LegacySaveOmitsHipbAndAllowsSubsequentSavesOnSameArchive()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            int l0 = archive.AddLayer(LayerType.Default);
            archive.RenameLayer(l0, "FirstLayer");
            var asset1 = LogicAssetHostTestFixtures.CreateTextHost("a1", "legacy_save_text", GameVersion.BFBB, Platform.PlayStation2);
            byte[] expectedAsset1Bytes = asset1.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2).Data;
            archive.AddNewAssetHost(asset1, l0);

            // 1. LegacySave = true omits HIPB block
            archive.LegacySave = true;
            string legacyPath = Path.Combine(directory, "legacy_save.hip");
            archive.Save(legacyPath);

            byte[] legacyBytes = File.ReadAllBytes(legacyPath);
            Assert.DoesNotContain("HIPB", System.Text.Encoding.ASCII.GetString(legacyBytes));
            var loadedLegacy = ArchiveContainerAdapter.Default.Load(legacyPath);
            Assert.Null(loadedLegacy.Hipb.GetLayerName(0));
            Assert.Equal(expectedAsset1Bytes, Assert.Single(loadedLegacy.Assets).Data);

            // 2. Second save with LegacySave = false writes HIPB with new layer edits
            archive.LegacySave = false;
            int l1 = archive.AddLayer(LayerType.Model);
            archive.RenameLayer(l1, "SecondLayer");
            string normalPath = Path.Combine(directory, "normal_after_legacy.hip");
            archive.Save(normalPath);

            var loadedNormal = ArchiveContainerAdapter.Default.Load(normalPath);
            Assert.Equal(2, loadedNormal.Layers.Count);
            Assert.Equal("FirstLayer", loadedNormal.Hipb.GetLayerName(0));
            Assert.Equal("SecondLayer", loadedNormal.Hipb.GetLayerName(1));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void AutoLayersRandomizableArchiveAndDisposeManageAssetSessionCleanly()
    {
        // 1. Create a standard archive and save it
        string seedPath = Path.Combine(directory, "seed.hip");
        byte[] expectedSeedBytes;
        var seed = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        try
        {
            int layer = seed.AddLayer(LayerType.Default);
            var seedText = LogicAssetHostTestFixtures.CreateTextHost("seed_text", "auto_layers_seed", GameVersion.BFBB, Platform.PlayStation2);
            expectedSeedBytes = seedText.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2).Data;
            seed.AddNewAssetHost(seedText, layer);
            seed.Save(seedPath);

            // Switching to AutoLayers clears layers
            seed.Transformer.SetAutoLayers(true);
            Assert.True(seed.AutoLayers);

            // Switching back to manual layers rebuilds layers
            seed.Transformer.SetAutoLayers(false);
            Assert.False(seed.AutoLayers);

            // Disposing archive cleans up cleanly (including idempotent double dispose)
            seed.Dispose();
            Assert.True(seed.IsDisposed);
        }
        finally
        {
            seed.Dispose();
        }

        // 2. RandomizableArchive opens with AutoLayers = true and saves cleanly via save-time AssetSession.Commit()
        var randomizable = RandomizableArchive.Open(seedPath, new ArchiveOpenOptions { Subscriptions = false });
        try
        {
            Assert.True(randomizable.AutoLayers);

            string randomizedPath = Path.Combine(directory, "randomized.hip");
            randomizable.Save(randomizedPath);

            var reloaded = ArchiveContainerAdapter.Default.Load(randomizedPath);
            Assert.Equal(1, reloaded.Hipb.HasNoLayers);
            var reloadedAsset = Assert.Single(reloaded.Assets);
            Assert.Equal(expectedSeedBytes, reloadedAsset.Data);
        }
        finally
        {
            randomizable.Dispose();
            Assert.True(randomizable.IsDisposed);
        }
    }

    [Fact]
    public void ArchiveSaveUpdatesRetainedArchiveAcrossNormalLegacyAndRepeatedSaves()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            archive.RenameLayer(layer, "LifecycleLayer");
            var evilPick = new PickupTableAsset
            {
                Id = new AssetId(AssetRecord.BKDRHash("session_lifecycle_pick")),
                Name = "session_lifecycle_pick",
                FileName = "pick.dat"
            };
            var host = AssetHost.FromEvilHop(evilPick, GameVersion.BFBB, Platform.PlayStation2, flags: AssetFlags.SourceFile);
            archive.AddNewAssetHost(host, layer);

            var archiveBeforeFirstSave = archive.EvilHopArchive;
            Assert.NotNull(archiveBeforeFirstSave);

            // 1. Normal save updates retained EvilHopArchive, detaches reused host asset, and persists HIPB layer name
            string firstPath = Path.Combine(directory, "save1.hip");
            archive.Save(firstPath);
            var archiveAfterFirstSave = archive.EvilHopArchive;
            Assert.NotNull(archiveAfterFirstSave);
            Assert.NotSame(archiveBeforeFirstSave, archiveAfterFirstSave);
            Assert.Null(evilPick.Layer);
            var reloadedFirst = ArchiveContainerAdapter.Default.Load(firstPath);
            Assert.Equal("LifecycleLayer", reloadedFirst.Hipb.GetLayerName(0));

            // 2. LegacySave = true updates retained EvilHopArchive, omits HIPB, and detaches reused host asset
            archive.LegacySave = true;
            string legacyPath = Path.Combine(directory, "save2_legacy.hip");
            archive.Save(legacyPath);
            var archiveAfterLegacySave = archive.EvilHopArchive;
            Assert.NotNull(archiveAfterLegacySave);
            Assert.NotSame(archiveAfterFirstSave, archiveAfterLegacySave);
            Assert.DoesNotContain("HIPB", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(legacyPath)));
            Assert.Null(evilPick.Layer);

            // 3. Repeated normal save updates retained EvilHopArchive again and persists HIPB layer name
            archive.LegacySave = false;
            string thirdPath = Path.Combine(directory, "save3_repeat.hip");
            archive.Save(thirdPath);
            var archiveAfterThirdSave = archive.EvilHopArchive;
            Assert.NotNull(archiveAfterThirdSave);
            Assert.NotSame(archiveAfterLegacySave, archiveAfterThirdSave);
            Assert.Null(evilPick.Layer);
            var reloadedThird = ArchiveContainerAdapter.Default.Load(thirdPath);
            Assert.Equal("LifecycleLayer", reloadedThird.Hipb.GetLayerName(0));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void EvilHopContainerAdapterSaveCleansUpHostAssetsAndLeavesArchiveUntouchedWhenSaveFails()
    {
        var adapter = new EvilHopContainerAdapter();
        var serializer = Serializer.Create(GameVersion.BFBB, Platform.PlayStation2);
        var evilArchive = EvilHop.Archive.Create(serializer);

        var evilPick = new PickupTableAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash("commit_fail_pick")),
            Name = "commit_fail_pick",
            FileName = "pick.dat"
        };
        const int originalChecksum = 0x12345678;
        evilPick.Physical.Checksum = unchecked((uint)originalChecksum);
        var host = AssetHost.FromEvilHop(evilPick, GameVersion.BFBB, Platform.PlayStation2, flags: AssetFlags.SourceFile);

        // Second record with invalid CustomAssetTypeCode throws InvalidDataException inside Save's try block after evilPick is attached
        var badRecord = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash("commit_fail_bad_fourcc"),
            AssetKind = new AssetKind(AssetType.Text),
            AssetName = "commit_fail_bad_fourcc",
            CustomAssetTypeCode = "INVALID_TOO_LONG",
            Game = GameVersion.BFBB,
            Platform = Platform.PlayStation2,
            Data = [1, 2, 3, 4]
        };

        var session = new ArchiveSession(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var layerRepo = new LayerRepository(autoLayers: false);
        int layer = layerRepo.Add(LayerType.Default);
        layerRepo.AddAsset(layer, host.AssetID);
        layerRepo.AddAsset(layer, badRecord.AssetID);

        var container = ArchiveService.BuildContainer(
            session,
            [host],
            layerRepo,
            evilArchive,
            deferEvilHopSerialization: true);
        container.Assets.Add(badRecord);

        Assert.Throws<InvalidDataException>(() => adapter.SaveToBytes(container));

        // Even on failure, finally must detach reused host assets, restore checksum, and leave container.EvilHopArchive untouched
        Assert.Same(evilArchive, container.EvilHopArchive);
        Assert.Null(evilPick.Layer);
        Assert.Equal(unchecked((uint)originalChecksum), evilPick.Physical.Checksum);
    }

    [Fact]
    public void DeferredEvilHopSerializationSkipsBuildContainerWriteAndPreservesPlatformOrderingLegacyAndDuplicateLhdr()
    {
        static AssetHost CreateEvilPlatform(string name, PlatformType platformType, EvilHop.Assets.Motion motion)
        {
            var plat = new PlatformAsset
            {
                Id = new AssetId(AssetRecord.BKDRHash(name)),
                Name = name,
                FileName = name + ".plat",
                Motion = motion
            };
            plat.Physical.PlatformType = platformType;
            return AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.PlayStation2, flags: AssetFlags.SourceFile);
        }

        var paddleHost = CreateEvilPlatform("plat_paddle", PlatformType.Paddle, new PlatformMotion.Paddle());
        var conveyorHost = CreateEvilPlatform("plat_conveyor", PlatformType.ConveyorBelt, new PlatformMotion.ConveyorBelt());
        var extendHost = CreateEvilPlatform("plat_extend", PlatformType.ExtendRetract, new EntityMotion.ExtendRetract());
        var legacyCounter = new DynaEnemyIN2Rat("legacy_order_cntr", new SharpDX.Vector3(3f, 0f, 0f));
        legacyCounter.SetGame(GameVersion.BFBB);
        byte[] expectedLegacyBytes = legacyCounter.Serialize(Endianness.Little);
        var legacyHost = AssetHost.FromLegacy(legacyCounter, Platform.PlayStation2);

        byte[] expectedPaddleBytes = paddleHost.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2).Data;
        byte[] expectedConveyorBytes = conveyorHost.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2).Data;
        byte[] expectedExtendBytes = extendHost.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2).Data;

        var session = new ArchiveSession(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var layerRepo = new LayerRepository(autoLayers: false);
        int l0 = layerRepo.Add(LayerType.Default);
        layerRepo.AddAsset(l0, paddleHost.AssetID);
        layerRepo.AddAsset(l0, conveyorHost.AssetID);
        layerRepo.AddAsset(l0, extendHost.AssetID);
        layerRepo.AddAsset(l0, legacyHost.AssetID);

        // 1. Default BuildContainer eagerly serializes EvilHop-backed assets
        var eagerContainer = ArchiveService.BuildContainer(session, [paddleHost, conveyorHost, extendHost, legacyHost], layerRepo);
        Assert.Equal(expectedPaddleBytes, eagerContainer.Assets.Single(a => a.AssetID == paddleHost.AssetID).Data);
        Assert.Equal(expectedLegacyBytes, eagerContainer.Assets.Single(a => a.AssetID == legacyHost.AssetID).Data);

        // 2. Deferred BuildContainer skips AssetCodec.Write for EvilHop-backed hosts while still serializing LegacyAsset
        var deferredContainer = ArchiveService.BuildContainer(
            session,
            [paddleHost, conveyorHost, extendHost, legacyHost],
            layerRepo,
            deferEvilHopSerialization: true);

        var deferredPaddle = deferredContainer.Assets.Single(a => a.AssetID == paddleHost.AssetID);
        var deferredConveyor = deferredContainer.Assets.Single(a => a.AssetID == conveyorHost.AssetID);
        var deferredExtend = deferredContainer.Assets.Single(a => a.AssetID == extendHost.AssetID);
        var deferredLegacy = deferredContainer.Assets.Single(a => a.AssetID == legacyHost.AssetID);

        Assert.Null(deferredPaddle.Data);
        Assert.Equal(0, deferredPaddle.FileSize);
        Assert.Null(deferredConveyor.Data);
        Assert.Null(deferredExtend.Data);
        Assert.Equal(expectedLegacyBytes, deferredLegacy.Data);

        // ArchiveAssetOrdering.GetCompareValue reads EvilHop PlatformType from host without record.Data
        Assert.Equal(270, ArchiveAssetOrdering.GetCompareValue(deferredPaddle, session.FormatProfile, paddleHost));
        Assert.Equal(220, ArchiveAssetOrdering.GetCompareValue(deferredConveyor, session.FormatProfile, conveyorHost));
        Assert.Equal(150, ArchiveAssetOrdering.GetCompareValue(deferredExtend, session.FormatProfile, extendHost));

        // 3. End-to-end Archive.Save sorts platforms correctly and round-trips exact bytes
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            int archiveLayer = archive.AddLayer(LayerType.Default);
            archive.AddNewAssetHost(paddleHost, archiveLayer);
            archive.AddNewAssetHost(conveyorHost, archiveLayer);
            archive.AddNewAssetHost(extendHost, archiveLayer);
            archive.AddNewAsset(legacyCounter, archiveLayer);

            string path = Path.Combine(directory, "deferred_platform_order.hip");
            archive.Save(path);

            var reloaded = ArchiveContainerAdapter.Default.Load(path);
            Assert.Equal(
                [extendHost.AssetID, conveyorHost.AssetID, paddleHost.AssetID, legacyCounter.assetID],
                reloaded.Layers[0].AssetIds.ToArray());

            Assert.Equal(expectedPaddleBytes, reloaded.Assets.Single(a => a.AssetID == paddleHost.AssetID).Data);
            Assert.Equal(expectedConveyorBytes, reloaded.Assets.Single(a => a.AssetID == conveyorHost.AssetID).Data);
            Assert.Equal(expectedExtendBytes, reloaded.Assets.Single(a => a.AssetID == extendHost.AssetID).Data);
            Assert.Equal(expectedLegacyBytes, reloaded.Assets.Single(a => a.AssetID == legacyCounter.assetID).Data);
        }
        finally
        {
            archive.Dispose();
        }

        // 4. Duplicate LHDR listings with deferred EvilHop serialization restore both layer references and exact bytes
        var dupLayers = new LayerRepository(autoLayers: false);
        int dl0 = dupLayers.Add(LayerType.Default);
        int dl1 = dupLayers.Add(LayerType.Default);
        dupLayers.AddAsset(dl0, extendHost.AssetID);
        dupLayers.AddAsset(dl1, extendHost.AssetID);

        var dupContainer = ArchiveService.BuildContainer(session, [extendHost], dupLayers, deferEvilHopSerialization: true);
        Assert.Null(Assert.Single(dupContainer.Assets).Data);

        var adapter = new EvilHopContainerAdapter();
        byte[] dupBytes = adapter.SaveToBytes(dupContainer);
        using var dupStream = new MemoryStream(dupBytes);
        var reloadedDup = adapter.Load(dupStream);

        Assert.Equal(2, reloadedDup.Layers.Count);
        Assert.Equal([extendHost.AssetID], reloadedDup.Layers[0].AssetIds.ToArray());
        Assert.Equal([extendHost.AssetID], reloadedDup.Layers[1].AssetIds.ToArray());
        Assert.Equal(expectedExtendBytes, Assert.Single(reloadedDup.Assets).Data);
    }

    [Fact]
    public void DeferredEvilHopFallbackSerializesAliasedHostWithoutCorruptingPrimaryAsset()
    {
        var sharedPick = new PickupTableAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash("aliased_primary")),
            Name = "aliased_primary",
            FileName = "shared.dat"
        };
        sharedPick.Entries.Add(new PickupTableAsset.Entry
        {
            PickupHash = 0xAABBCCDDu,
            Flags = 1,
            ModelId = new AssetId(0x11223344u)
        });

        var primaryHost = AssetHost.FromEvilHop(sharedPick, GameVersion.BFBB, Platform.PlayStation2, flags: AssetFlags.SourceFile);
        byte[] expectedBytes = primaryHost.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2).Data;

        // Second distinct AssetHost referencing the same EvilHop.Assets.Asset instance with a distinct AssetID/Name
        // (via a separate legacy backing identity) so SyncSessionLayersAndAssets hits the deferred else-branch fallback.
        var secondaryLegacy = new DynaEnemyIN2Rat("aliased_secondary", SharpDX.Vector3.Zero);
        var ctor = typeof(AssetHost).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Single();
        var aliasedHost = (AssetHost)ctor.Invoke([
            secondaryLegacy.assetID,
            "aliased_secondary",
            "shared.dat",
            new AssetKind(AssetType.PickupTable),
            AssetFlags.SourceFile,
            0,
            GameVersion.BFBB,
            Platform.PlayStation2,
            0,
            null,
            sharedPick,
            secondaryLegacy,
            null,
            null
        ]);

        var session = new ArchiveSession(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var layerRepo = new LayerRepository(autoLayers: false);
        int l0 = layerRepo.Add(LayerType.Default);
        layerRepo.AddAsset(l0, primaryHost.AssetID);
        layerRepo.AddAsset(l0, aliasedHost.AssetID);

        var container = ArchiveService.BuildContainer(session, [primaryHost, aliasedHost], layerRepo, deferEvilHopSerialization: true);
        Assert.All(container.Assets, a => Assert.Null(a.Data));

        var adapter = new EvilHopContainerAdapter();
        byte[] bytes = adapter.SaveToBytes(container);
        using var ms = new MemoryStream(bytes);
        var reloaded = adapter.Load(ms);

        var loadedPrimary = Assert.Single(reloaded.Assets, a => a.AssetID == primaryHost.AssetID);
        var loadedSecondary = Assert.Single(reloaded.Assets, a => a.AssetID == aliasedHost.AssetID);

        Assert.NotEqual(loadedPrimary.AssetID, loadedSecondary.AssetID);
        Assert.Equal("aliased_primary", loadedPrimary.AssetName);
        Assert.Equal("aliased_secondary", loadedSecondary.AssetName);
        Assert.Equal(expectedBytes, loadedPrimary.Data);
        Assert.Equal(expectedBytes, loadedSecondary.Data);
    }

    [Fact]
    public void AutoLayersSetterUpdatesPropertyBeforeRaisingAutoLayersChanged()
    {
        var repo = new LayerRepository(autoLayers: false);

        var observed = new List<(bool EventArg, bool PropertyValue)>();
        repo.AutoLayersChanged += newValue => observed.Add((newValue, repo.AutoLayers));

        // Transition false -> true: property must already be true inside handler
        repo.AutoLayers = true;
        Assert.True(repo.AutoLayers);
        Assert.Single(observed);
        Assert.Equal((true, true), observed[0]);

        // Setting true -> true again does not re-raise AutoLayersChanged
        repo.AutoLayers = true;
        Assert.Single(observed);

        // Transition true -> false: property must already be false inside handler
        repo.AutoLayers = false;
        Assert.False(repo.AutoLayers);
        Assert.Equal(2, observed.Count);
        Assert.Equal((false, false), observed[1]);

        // Also verify Archive toggles AutoLayers cleanly
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            archive.Transformer.SetAutoLayers(true);
            Assert.True(archive.AutoLayers);

            archive.Transformer.SetAutoLayers(false);
            Assert.False(archive.AutoLayers);
        }
        finally
        {
            archive.Dispose();
        }
    }

    public static IEnumerable<object[]> NonContiguousLayerLayouts()
    {
        yield return [new[] { LayerType.BSP, LayerType.JSPInfo, LayerType.BSP, LayerType.JSPInfo }];
        yield return [new[] { LayerType.Default, LayerType.Model, LayerType.Default }];
    }

    [Theory]
    [MemberData(nameof(NonContiguousLayerLayouts))]
    public void EvilHopContainerAdapterSavePreservesNonContiguousLayerOrderAssetsDebugValuesAndNames(LayerType[] expectedTypes)
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test");

        var assets = new List<AssetRecord>();
        var expectedAssetIds = new uint[expectedTypes.Length];
        var layers = new List<ArchiveLayerEntry>();
        var expectedDebugValues = new int[expectedTypes.Length];
        var layerNames = new Dictionary<int, string>();

        for (int i = 0; i < expectedTypes.Length; i++)
        {
            var record = new AssetRecord(
                $"adapter_noncontiguous_{i}_{expectedTypes[i]}",
                AssetType.Text,
                AssetFlags.SourceFile,
                [(byte)(i + 1), 0xAA, 0xBB, (byte)(0x10 + i)],
                GameVersion.BFBB,
                Platform.PlayStation2);
            assets.Add(record);
            expectedAssetIds[i] = record.AssetID;

            int debugValue = i == 0 ? -1 : 100 + i;
            expectedDebugValues[i] = debugValue;
            layers.Add(new ArchiveLayerEntry
            {
                Type = expectedTypes[i],
                AssetIds = [record.AssetID],
                DebugValue = debugValue
            });
            layerNames[i] = $"AdapterLayer_{i}_{expectedTypes[i]}";
        }

        var hipb = new ArchiveHipbMetadata
        {
            ScoobyPlatform = Platform.PlayStation2,
            IncrediblesGame = GameVersion.BFBB,
            LayerNames = layerNames
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            assets,
            layers,
            hipb);

        string path = Path.Combine(directory, $"adapter_noncontiguous_{expectedTypes.Length}.hip");
        adapter.Save(container, path, includeHipb: true);

        var reloaded = adapter.Load(path);

        Assert.Equal(expectedTypes.Length, reloaded.Layers.Count);
        Assert.Equal(expectedTypes, reloaded.Layers.Select(l => l.Type).ToArray());
        for (int i = 0; i < expectedTypes.Length; i++)
        {
            Assert.Equal(expectedTypes[i], reloaded.Layers[i].Type);
            Assert.Equal([expectedAssetIds[i]], reloaded.Layers[i].AssetIds.ToArray());
            Assert.Equal(expectedDebugValues[i], reloaded.Layers[i].DebugValue);
            Assert.Equal(layerNames[i], reloaded.Hipb.GetLayerName(i));
        }
    }

    [Theory]
    [MemberData(nameof(NonContiguousLayerLayouts))]
    public void ArchiveDetachedSaveSnapshotPreservesNonContiguousLayerOrderAssetsDebugValuesAndNames(LayerType[] expectedTypes)
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            var expectedAssetIds = new uint[expectedTypes.Length];
            var expectedLayerNames = new string[expectedTypes.Length];

            for (int i = 0; i < expectedTypes.Length; i++)
            {
                int layerIndex = archive.AddLayer(expectedTypes[i]);
                Assert.Equal(i, layerIndex);

                string layerName = $"SnapshotLayer_{i}_{expectedTypes[i]}";
                expectedLayerNames[i] = layerName;
                archive.RenameLayer(layerIndex, layerName);

                var record = new AssetRecord(
                    $"snapshot_noncontiguous_{i}_{expectedTypes[i]}",
                    AssetType.Text,
                    AssetFlags.SourceFile,
                    [(byte)(i + 1), 0xCC, 0xDD, (byte)(0x20 + i)],
                    GameVersion.BFBB,
                    Platform.PlayStation2);
                archive.AddNewAsset(record, layerIndex);
                expectedAssetIds[i] = record.AssetID;
            }

            string path = Path.Combine(directory, $"snapshot_noncontiguous_{expectedTypes.Length}.hip");
            var snapshot = archive.CaptureSaveSnapshot(path);
            Archive.WriteSaveSnapshot(snapshot);

            var reloaded = ArchiveContainerAdapter.Default.Load(path);

            Assert.Equal(expectedTypes.Length, reloaded.Layers.Count);
            Assert.Equal(expectedTypes, reloaded.Layers.Select(l => l.Type).ToArray());
            for (int i = 0; i < expectedTypes.Length; i++)
            {
                Assert.Equal(expectedTypes[i], reloaded.Layers[i].Type);
                Assert.Equal([expectedAssetIds[i]], reloaded.Layers[i].AssetIds.ToArray());
                Assert.Equal(-1, reloaded.Layers[i].DebugValue);
                Assert.Equal(expectedLayerNames[i], reloaded.Hipb.GetLayerName(i));
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    private sealed class HeadlessUndoHost(UndoBuffer undoBuffer) : IUndoTransactionHost
    {
        public object GetTransactionOwner(Asset asset) => null;
        public object GetTransactionOwner(AssetHost host) => null;
        public void BeginTransaction(object owner) => undoBuffer.BeginTransaction(null);
        public void EndTransaction(object owner) => undoBuffer.EndTransaction(null);
        public void AddActionToTransaction(object owner, IReversibleAction action) => undoBuffer.AddActionToTransaction(null, action);
    }

    [Fact]
    public void LayerAddedAction_NonTailRemoveAndInsert_PreservesLayerOrderNamesAndSaveReload()
    {
        var session = new ArchiveSession(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test");
        var repo = new LayerRepository(autoLayers: false);

        repo.Add(LayerType.Texture); // 0 - named
        repo.Add(LayerType.Model);   // 1 - named
        repo.Add(LayerType.BSP);     // 2 - unnamed
        repo.Add(LayerType.Default); // 3 - named
        repo.RenameLayer(0, "Textures");
        repo.RenameLayer(1, "Models");
        repo.RenameLayer(3, "Objects");
        repo.AddAsset(0, 1u);
        repo.AddAsset(1, 2u);
        repo.AddAsset(2, 3u);
        repo.AddAsset(3, 4u);

        // 1. Remove named non-tail layer at index 1 ("Models"), then Undo and Redo
        LayerAddedAction removeNamed = null;
        void CaptureNamedRemove(int idx) => removeNamed = new LayerAddedAction(repo, idx, layerRemoved: true);
        repo.LayerRemoved += CaptureNamedRemove;
        repo.RemoveLayer(1);
        repo.LayerRemoved -= CaptureNamedRemove;

        Assert.Equal([LayerType.Texture, LayerType.BSP, LayerType.Default], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        var namesAfterRemove = repo.GetLayerNames();
        Assert.Equal("Textures", namesAfterRemove[0]);
        Assert.False(namesAfterRemove.ContainsKey(1));
        Assert.Equal("Objects", namesAfterRemove[2]);

        removeNamed.Undo();
        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.BSP, LayerType.Default], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        Assert.Equal("Textures", repo.GetLayerName(0));
        Assert.Equal("Models", repo.GetLayerName(1));
        Assert.Null(repo.GetLayerName(2));
        Assert.Equal("Objects", repo.GetLayerName(3));
        var namesAfterUndo = repo.GetLayerNames();
        Assert.Equal("Textures", namesAfterUndo[0]);
        Assert.Equal("Models", namesAfterUndo[1]);
        Assert.False(namesAfterUndo.ContainsKey(2));
        Assert.Equal("Objects", namesAfterUndo[3]);
        Assert.Equal([1u, 2u, 3u, 4u], [repo.GetLayerAssetIDs(0)[0], repo.GetLayerAssetIDs(1)[0], repo.GetLayerAssetIDs(2)[0], repo.GetLayerAssetIDs(3)[0]]);
        Assert.Equal(1, repo.GetLayerFromAssetID(2u));
        Assert.Equal(3, repo.GetLayerFromAssetID(4u));

        // 2. Remove unnamed non-tail layer at index 2 (BSP), then Undo
        LayerAddedAction removeUnnamed = null;
        void CaptureUnnamedRemove(int idx) => removeUnnamed = new LayerAddedAction(repo, idx, layerRemoved: true);
        repo.LayerRemoved += CaptureUnnamedRemove;
        repo.RemoveLayer(2);
        repo.LayerRemoved -= CaptureUnnamedRemove;

        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        Assert.Equal("Objects", repo.GetLayerNames()[2]);

        removeUnnamed.Undo();
        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.BSP, LayerType.Default], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        Assert.Equal("Textures", repo.GetLayerName(0));
        Assert.Equal("Models", repo.GetLayerName(1));
        Assert.Null(repo.GetLayerName(2));
        Assert.Equal("Objects", repo.GetLayerName(3));
        var namesAfterUnnamedUndo = repo.GetLayerNames();
        Assert.False(namesAfterUnnamedUndo.ContainsKey(2));
        Assert.Equal("Objects", namesAfterUnnamedUndo[3]);

        // 3. Non-tail Add(LayerType.JSPInfo, 1) -> Undo -> Redo -> Save/Reload -> Undo
        LayerAddedAction addNonTail = null;
        void CaptureAdd(int idx) => addNonTail = new LayerAddedAction(repo, idx, layerRemoved: false);
        repo.LayerAdded += CaptureAdd;
        int inserted = repo.Add(LayerType.JSPInfo, 1);
        repo.LayerAdded -= CaptureAdd;

        Assert.Equal(1, inserted);
        Assert.Equal([LayerType.Texture, LayerType.JSPInfo, LayerType.Model, LayerType.BSP, LayerType.Default], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());

        addNonTail.Undo();
        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.BSP, LayerType.Default], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        Assert.Equal("Models", repo.GetLayerNames()[1]);
        Assert.Equal("Objects", repo.GetLayerNames()[3]);

        addNonTail.Redo();
        Assert.Equal([LayerType.Texture, LayerType.JSPInfo, LayerType.Model, LayerType.BSP, LayerType.Default], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        Assert.Equal("Textures", repo.GetLayerName(0));
        Assert.Null(repo.GetLayerName(1));
        Assert.Equal("Models", repo.GetLayerName(2));
        Assert.Null(repo.GetLayerName(3));
        Assert.Equal("Objects", repo.GetLayerName(4));

        var hosts = Enumerable.Range(1, 4).Select(id =>
            AssetHost.FromLegacy(
                new AssetGeneric(new AssetRecord($"undo_asset_{id}", AssetType.Text, AssetFlags.SourceFile, [(byte)id, 2, 3, 4], GameVersion.BFBB, Platform.GameCube) { AssetID = (uint)id }),
                Platform.GameCube)).ToArray();
        var container = ArchiveService.BuildContainer(session, hosts, repo);
        var adapter = new EvilHopContainerAdapter();
        byte[] bytes = adapter.SaveToBytes(container, includeHipb: true);
        using var ms = new MemoryStream(bytes);
        var reloaded = adapter.Load(ms);
        Assert.Equal([LayerType.Texture, LayerType.JSPInfo, LayerType.Model, LayerType.BSP, LayerType.Default], reloaded.Layers.Select(l => l.Type).ToArray());
        Assert.Equal("Textures", reloaded.Hipb.GetLayerName(0));
        Assert.Null(reloaded.Hipb.GetLayerName(1));
        Assert.Equal("Models", reloaded.Hipb.GetLayerName(2));
        Assert.Null(reloaded.Hipb.GetLayerName(3));
        Assert.Equal("Objects", reloaded.Hipb.GetLayerName(4));

        addNonTail.Undo();
        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.BSP, LayerType.Default], Enumerable.Range(0, repo.LayerCount).Select(repo.GetLayerType).ToArray());
        Assert.Equal("Models", repo.GetLayerName(1));
        Assert.Equal("Objects", repo.GetLayerName(3));
    }

    [Fact]
    public void ArchiveUndoRedo_NonTailLayerRemovalAndInsertion_PreservesOrderNamesAssetsAcrossSaveReload()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            var undoBuffer = new UndoBuffer();
            var undoHost = new HeadlessUndoHost(undoBuffer);
            archive.Subscriber.SetupUndoBuffer(owner: null, undoHost);

            int l0 = archive.AddLayer(LayerType.Texture);
            int l1 = archive.AddLayer(LayerType.Model);
            int l2 = archive.AddLayer(LayerType.Default);
            archive.RenameLayer(l0, "Textures");
            archive.RenameLayer(l1, "Models");

            var texAsset = new AssetRecord("tex_undo", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2);
            var modAsset = new AssetRecord("mod_undo", AssetType.Text, AssetFlags.SourceFile, [5, 6, 7, 8], GameVersion.BFBB, Platform.PlayStation2);
            var defAsset = new AssetRecord("def_undo", AssetType.Text, AssetFlags.SourceFile, [9, 10, 11, 12], GameVersion.BFBB, Platform.PlayStation2);
            archive.AddNewAsset(texAsset, l0);
            archive.AddNewAsset(modAsset, l1);
            archive.AddNewAsset(defAsset, l2);

            // 1. Remove non-tail layer 1 ("Models") inside an undo transaction
            undoHost.BeginTransaction(null);
            archive.RemoveLayer(1);
            undoHost.EndTransaction(null);

            Assert.Equal(2, archive.LayerCount);
            Assert.Equal([LayerType.Texture, LayerType.Default], Enumerable.Range(0, archive.LayerCount).Select(archive.GetLayerTypeGeneric).ToArray());
            Assert.Equal("Textures", archive.GetLayerName(0));
            Assert.Null(archive.GetLayerName(1));
            Assert.Equal(1, archive.GetLayerFromAssetID(defAsset.AssetID));

            // Undo restores "Models" and its asset at index 1
            undoBuffer.Undo();
            Assert.Equal(3, archive.LayerCount);
            Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], Enumerable.Range(0, archive.LayerCount).Select(archive.GetLayerTypeGeneric).ToArray());
            Assert.Equal("Textures", archive.GetLayerName(0));
            Assert.Equal("Models", archive.GetLayerName(1));
            Assert.Null(archive.GetLayerName(2));
            Assert.Equal(0, archive.GetLayerFromAssetID(texAsset.AssetID));
            Assert.Equal(1, archive.GetLayerFromAssetID(modAsset.AssetID));
            Assert.Equal(2, archive.GetLayerFromAssetID(defAsset.AssetID));

            string afterUndoRemovePath = Path.Combine(directory, "undo_remove_nontail.hip");
            archive.Save(afterUndoRemovePath);
            var reloadedAfterUndoRemove = ArchiveContainerAdapter.Default.Load(afterUndoRemovePath);
            Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], reloadedAfterUndoRemove.Layers.Select(l => l.Type).ToArray());
            Assert.Equal([texAsset.AssetID], reloadedAfterUndoRemove.Layers[0].AssetIds.ToArray());
            Assert.Equal([modAsset.AssetID], reloadedAfterUndoRemove.Layers[1].AssetIds.ToArray());
            Assert.Equal([defAsset.AssetID], reloadedAfterUndoRemove.Layers[2].AssetIds.ToArray());
            Assert.Equal("Textures", reloadedAfterUndoRemove.Hipb.GetLayerName(0));
            Assert.Equal("Models", reloadedAfterUndoRemove.Hipb.GetLayerName(1));
            Assert.Null(reloadedAfterUndoRemove.Hipb.GetLayerName(2));

            // Redo removes index 1 again; Undo restores it again
            undoBuffer.Redo();
            Assert.Equal(2, archive.LayerCount);
            Assert.Equal([LayerType.Texture, LayerType.Default], Enumerable.Range(0, archive.LayerCount).Select(archive.GetLayerTypeGeneric).ToArray());
            undoBuffer.Undo();
            Assert.Equal(3, archive.LayerCount);
            Assert.Equal("Models", archive.GetLayerName(1));

            // 2. Insert non-tail layer (JSPInfo) at index 1 inside an undo transaction
            undoHost.BeginTransaction(null);
            int insertedIndex = archive.AddLayer(LayerType.JSPInfo, 1);
            undoHost.EndTransaction(null);
            Assert.Equal(1, insertedIndex);

            undoBuffer.Undo();
            Assert.Equal(3, archive.LayerCount);
            Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], Enumerable.Range(0, archive.LayerCount).Select(archive.GetLayerTypeGeneric).ToArray());
            Assert.Equal("Models", archive.GetLayerName(1));

            undoBuffer.Redo();
            Assert.Equal(4, archive.LayerCount);
            Assert.Equal([LayerType.Texture, LayerType.JSPInfo, LayerType.Model, LayerType.Default], Enumerable.Range(0, archive.LayerCount).Select(archive.GetLayerTypeGeneric).ToArray());
            Assert.Equal("Textures", archive.GetLayerName(0));
            Assert.Null(archive.GetLayerName(1));
            Assert.Equal("Models", archive.GetLayerName(2));
            Assert.Null(archive.GetLayerName(3));
            Assert.Equal(0, archive.GetLayerFromAssetID(texAsset.AssetID));
            Assert.Equal(2, archive.GetLayerFromAssetID(modAsset.AssetID));
            Assert.Equal(3, archive.GetLayerFromAssetID(defAsset.AssetID));

            string afterRedoInsertPath = Path.Combine(directory, "redo_insert_nontail.hip");
            archive.Save(afterRedoInsertPath);
            var reloadedAfterRedoInsert = ArchiveContainerAdapter.Default.Load(afterRedoInsertPath);
            Assert.Equal([LayerType.Texture, LayerType.JSPInfo, LayerType.Model, LayerType.Default], reloadedAfterRedoInsert.Layers.Select(l => l.Type).ToArray());
            Assert.Equal([texAsset.AssetID], reloadedAfterRedoInsert.Layers[0].AssetIds.ToArray());
            Assert.Empty(reloadedAfterRedoInsert.Layers[1].AssetIds);
            Assert.Equal([modAsset.AssetID], reloadedAfterRedoInsert.Layers[2].AssetIds.ToArray());
            Assert.Equal([defAsset.AssetID], reloadedAfterRedoInsert.Layers[3].AssetIds.ToArray());
            Assert.Equal("Textures", reloadedAfterRedoInsert.Hipb.GetLayerName(0));
            Assert.Null(reloadedAfterRedoInsert.Hipb.GetLayerName(1));
            Assert.Equal("Models", reloadedAfterRedoInsert.Hipb.GetLayerName(2));
            Assert.Null(reloadedAfterRedoInsert.Hipb.GetLayerName(3));

            // Subsequent Undo removes JSPInfo at index 1 without corrupting Models or Default
            undoBuffer.Undo();
            Assert.Equal(3, archive.LayerCount);
            Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], Enumerable.Range(0, archive.LayerCount).Select(archive.GetLayerTypeGeneric).ToArray());
            Assert.Equal("Textures", archive.GetLayerName(0));
            Assert.Equal("Models", archive.GetLayerName(1));
            Assert.Null(archive.GetLayerName(2));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ClearLayers_ClearsLayerNamesAndSavesEmptyLayers()
    {
        var session = new ArchiveSession(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test");
        var repo = new LayerRepository(autoLayers: false);
        repo.Add(LayerType.Texture);
        repo.Add(LayerType.Default);
        repo.RenameLayer(0, "Textures");
        repo.RenameLayer(1, "Objects");
        repo.AddAsset(0, 1u);

        Assert.Equal(2, repo.GetLayerNames().Count);

        repo.ClearLayers();

        Assert.Equal(0, repo.LayerCount);
        Assert.Empty(repo.GetLayerNames());
        Assert.Equal(-1, repo.GetLayerFromAssetID(1u));

        var container = ArchiveService.BuildContainer(session, Array.Empty<AssetHost>(), repo);
        var adapter = new EvilHopContainerAdapter();
        byte[] bytes = adapter.SaveToBytes(container, includeHipb: true);
        using var ms = new MemoryStream(bytes);
        var reloaded = adapter.Load(ms);
        Assert.Empty(reloaded.Layers);
        Assert.Empty(reloaded.Hipb.LayerNames);
    }

    [Fact]
    public void ArchiveUndoRedo_AutoLayersEnableAndDisable_RoundTripsSavedMetadata()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            var undoBuffer = new UndoBuffer();
            var undoHost = new HeadlessUndoHost(undoBuffer);
            archive.Subscriber.SetupUndoBuffer(owner: null, undoHost);

            int l0 = archive.AddLayer(LayerType.Texture);
            int l1 = archive.AddLayer(LayerType.Default);
            archive.RenameLayer(l0, "CustomTextures");
            archive.RenameLayer(l1, "CustomObjects");

            var textAssetA = new AssetRecord("auto_undo_a", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2);
            var textAssetB = new AssetRecord("auto_undo_b", AssetType.Text, AssetFlags.SourceFile, [5, 6, 7, 8], GameVersion.BFBB, Platform.PlayStation2);
            archive.AddNewAsset(textAssetA, l0);
            archive.AddNewAsset(textAssetB, l1);

            // 1. Enable AutoLayers inside a transaction -> clears layers
            undoHost.BeginTransaction(null);
            Assert.True(archive.Transformer.SetAutoLayers(true));
            undoHost.EndTransaction(null);

            Assert.True(archive.AutoLayers);
            Assert.Equal(0, archive.LayerCount);

            // Undo restores exact layers, HIPB names, and asset assignments
            undoBuffer.Undo();
            Assert.False(archive.AutoLayers);
            Assert.Equal(2, archive.LayerCount);
            Assert.Equal([LayerType.Texture, LayerType.Default], Enumerable.Range(0, archive.LayerCount).Select(archive.GetLayerTypeGeneric).ToArray());
            Assert.Equal("CustomTextures", archive.GetLayerName(0));
            Assert.Equal("CustomObjects", archive.GetLayerName(1));
            Assert.Equal(0, archive.GetLayerFromAssetID(textAssetA.AssetID));
            Assert.Equal(1, archive.GetLayerFromAssetID(textAssetB.AssetID));

            string afterUndoEnablePath = Path.Combine(directory, "autolayers_undo_enable.hip");
            archive.Save(afterUndoEnablePath);
            var reloadedAfterUndoEnable = ArchiveContainerAdapter.Default.Load(afterUndoEnablePath);
            Assert.Equal(0, reloadedAfterUndoEnable.Hipb.HasNoLayers);
            Assert.Equal([LayerType.Texture, LayerType.Default], reloadedAfterUndoEnable.Layers.Select(l => l.Type).ToArray());
            Assert.Equal([textAssetA.AssetID], reloadedAfterUndoEnable.Layers[0].AssetIds.ToArray());
            Assert.Equal([textAssetB.AssetID], reloadedAfterUndoEnable.Layers[1].AssetIds.ToArray());
            Assert.Equal("CustomTextures", reloadedAfterUndoEnable.Hipb.GetLayerName(0));
            Assert.Equal("CustomObjects", reloadedAfterUndoEnable.Hipb.GetLayerName(1));

            // Redo re-enables AutoLayers
            undoBuffer.Redo();
            Assert.True(archive.AutoLayers);
            Assert.Equal(0, archive.LayerCount);

            // 2. Disable AutoLayers inside a transaction (paired with LegacySaveChangedAction)
            undoHost.BeginTransaction(null);
            Assert.True(archive.Transformer.SetAutoLayers(false));
            archive.LegacySave = true;
            undoHost.AddActionToTransaction(null, new LegacySaveChangedAction(archive, previousValue: false, newValue: true));
            undoHost.EndTransaction(null);

            Assert.False(archive.AutoLayers);
            Assert.True(archive.LegacySave);
            Assert.Equal(1, archive.LayerCount);
            Assert.Equal([LayerType.Default], Enumerable.Range(0, archive.LayerCount).Select(archive.GetLayerTypeGeneric).ToArray());
            Assert.Equal(0, archive.GetLayerFromAssetID(textAssetA.AssetID));
            Assert.Equal(0, archive.GetLayerFromAssetID(textAssetB.AssetID));

            // Undo disabling AutoLayers + LegacySave must restore LegacySave = false, AutoLayers = true, 0 layers
            undoBuffer.Undo();
            Assert.False(archive.LegacySave);
            Assert.True(archive.AutoLayers);
            Assert.Equal(0, archive.LayerCount);

            // Redo disabling AutoLayers + LegacySave must restore rebuilt layers and LegacySave = true
            undoBuffer.Redo();
            Assert.True(archive.LegacySave);
            Assert.False(archive.AutoLayers);
            Assert.Equal(1, archive.LayerCount);
            Assert.Equal([LayerType.Default], Enumerable.Range(0, archive.LayerCount).Select(archive.GetLayerTypeGeneric).ToArray());
            Assert.Equal(0, archive.GetLayerFromAssetID(textAssetA.AssetID));
            Assert.Equal(0, archive.GetLayerFromAssetID(textAssetB.AssetID));

            archive.LegacySave = false;
            string afterRedoDisablePath = Path.Combine(directory, "autolayers_redo_disable.hip");
            archive.Save(afterRedoDisablePath);
            var reloadedAfterRedoDisable = ArchiveContainerAdapter.Default.Load(afterRedoDisablePath);
            Assert.Equal(0, reloadedAfterRedoDisable.Hipb.HasNoLayers);
            Assert.Equal([LayerType.Default], reloadedAfterRedoDisable.Layers.Select(l => l.Type).ToArray());
            Assert.Equal(new[] { textAssetA.AssetID, textAssetB.AssetID }.OrderBy(id => id).ToArray(),
                reloadedAfterRedoDisable.Layers[0].AssetIds.OrderBy(id => id).ToArray());
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveUndoRedo_AutoLayersEnableOnZeroLayerArchive_RestoresStateCleanly()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            var undoBuffer = new UndoBuffer();
            var undoHost = new HeadlessUndoHost(undoBuffer);
            archive.Subscriber.SetupUndoBuffer(owner: null, undoHost);

            Assert.Equal(0, archive.LayerCount);

            undoHost.BeginTransaction(null);
            Assert.True(archive.Transformer.SetAutoLayers(true));
            undoHost.EndTransaction(null);

            Assert.True(archive.AutoLayers);
            Assert.Equal(0, archive.LayerCount);

            undoBuffer.Undo();
            Assert.False(archive.AutoLayers);
            Assert.Equal(0, archive.LayerCount);

            undoBuffer.Redo();
            Assert.True(archive.AutoLayers);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void Archive_SetAutoLayersFalse_WhenBuildLayersFails_KeepsAutoLayersTrue()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false);

        try
        {
            var undoBuffer = new UndoBuffer();
            var undoHost = new HeadlessUndoHost(undoBuffer);
            archive.Subscriber.SetupUndoBuffer(owner: null, undoHost);

            var jspInfo = new AssetJSP_INFO("AUTO_FAIL_JSPINFO", GameVersion.BFBB, Platform.PlayStation2);
            var orphanBsp = new AssetRecord("AUTO_FAIL_BSP", AssetType.BSP, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2);
            archive.AddNewAssetHost(AssetHost.FromLegacy(jspInfo, Platform.PlayStation2, -1), -1);
            archive.AddNewAssetHost(AssetHost.FromLegacy(new AssetGeneric(orphanBsp), Platform.PlayStation2, -1), -1);

            undoHost.BeginTransaction(null);
            Assert.False(archive.Transformer.SetAutoLayers(false));
            undoHost.EndTransaction(null);

            Assert.True(archive.AutoLayers);
            Assert.Equal(0, archive.LayerCount);
            Assert.Equal(0, undoBuffer.ActionCount);
            Assert.False(undoBuffer.CanUndo);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveOpenAndSavesDeferAssetSessionWithoutPostSaveOpenAssets()
    {
        string seedPath = Path.Combine(directory, "deferred_open_seed.hip");
        var evilPick = new PickupTableAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash("deferred_open_pick")),
            Name = "deferred_open_pick",
            FileName = "pick.dat"
        };
        evilPick.Entries.Add(new PickupTableAsset.Entry
        {
            PickupHash = 0x12345678u,
            Flags = 1,
            ModelId = new AssetId(0x87654321u)
        });

        using (var seed = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false))
        {
            int l0 = seed.AddLayer(LayerType.Default);
            seed.RenameLayer(l0, "Objects");
            seed.AddNewAssetHost(AssetHost.FromEvilHop(evilPick, GameVersion.BFBB, Platform.PlayStation2, flags: AssetFlags.SourceFile), l0);
            seed.AddNewAssetHost(LogicAssetHostTestFixtures.CreateTextHost("deferred_open_text", "hello", GameVersion.BFBB, Platform.PlayStation2), l0);
            seed.Save(seedPath);
        }

        var openResult = Archive.Open(seedPath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = GameVersion.BFBB,
            KnownPlatform = Platform.PlayStation2
        });

        using var opened = openResult.Archive;
        Assert.Empty(openResult.Errors);
        Assert.NotNull(opened.EvilHopArchive);
        Assert.Equal("Objects", opened.GetLayerName(0));
        Assert.True(opened.GetHost(evilPick.Id.Value).IsEvilHopBacked);

        // Synchronous save updates retained EvilHopArchive and preserves layers/names
        string syncPath = Path.Combine(directory, "deferred_sync_saved.hip");
        opened.Save(syncPath);
        Assert.NotNull(opened.EvilHopArchive);

        // Snapshot save + ApplySavedSnapshot updates retained EvilHopArchive
        string asyncPath = Path.Combine(directory, "deferred_async_saved.hip");
        var snapshot = opened.CaptureSaveSnapshot(asyncPath);
        Archive.WriteSaveSnapshot(snapshot);
        opened.ApplySavedSnapshot(snapshot);
        Assert.Same(snapshot.Container.EvilHopArchive, opened.EvilHopArchive);

        var reloaded = ArchiveContainerAdapter.Default.Load(asyncPath);
        Assert.Equal("Objects", reloaded.Hipb.GetLayerName(0));
        Assert.Equal(2, reloaded.Assets.Count);
    }

    [Fact]
    public void EvilHopContainerAdapterSaveSkipsStaleAssetDecodingAndSyncsHipbNames()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test");
        var staleRecord = new AssetRecord("stale_asset", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2);
        var initialContainer = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [staleRecord],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [staleRecord.AssetID], DebugValue = -1 }],
            new ArchiveHipbMetadata
            {
                ScoobyPlatform = Platform.PlayStation2,
                IncrediblesGame = GameVersion.BFBB,
                LayerNames = new Dictionary<int, string> { [0] = "OriginalName" }
            });

        byte[] initialBytes = adapter.SaveToBytes(initialContainer, includeHipb: true);
        using var ms = new MemoryStream(initialBytes);
        var loaded = adapter.Load(ms);
        var retained = loaded.EvilHopArchive;
        Assert.NotNull(retained);

        // Hold an active AssetSession on retained so its Dictionary/AssetStream/Package/HIPB blocks are locked;
        // direct OpenAssets(retained) or mutating retained's blocks throws InvalidOperationException.
        using var lockSession = retained.OpenAssets(Platform.PlayStation2);
        Assert.Throws<InvalidOperationException>(() => retained.OpenAssets(Platform.PlayStation2));

        // Saving with AssetSession == null must build a save-time archive with empty Dictionary/AssetStream,
        // skipping stale asset decoding while preserving non-asset roots and syncing updated HIPB layer names.
        var freshRecord = new AssetRecord("fresh_asset", AssetType.Text, AssetFlags.SourceFile, [9, 8, 7, 6], GameVersion.BFBB, Platform.PlayStation2);
        var saveContainer = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [freshRecord],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [freshRecord.AssetID], DebugValue = -1 }],
            new ArchiveHipbMetadata
            {
                ScoobyPlatform = Platform.PlayStation2,
                IncrediblesGame = GameVersion.BFBB,
                LayerNames = new Dictionary<int, string> { [0] = "RenamedOnSave" }
            },
            evilHopArchive: retained,
            formatProfile: loaded.FormatProfile);

        byte[] savedBytes = adapter.SaveToBytes(saveContainer, includeHipb: true);
        Assert.NotSame(retained, saveContainer.EvilHopArchive);
        // Retained archive's HIPB was not mutated during save.
        Assert.Equal("OriginalName", retained.Roots.OfType<HIPB>().Single().LayerNames[0]);

        using var savedStream = new MemoryStream(savedBytes);
        var reloaded = adapter.Load(savedStream);
        Assert.Equal("RenamedOnSave", reloaded.Hipb.GetLayerName(0));
        var reloadedAsset = Assert.Single(reloaded.Assets);
        Assert.Equal(freshRecord.AssetID, reloadedAsset.AssetID);
        Assert.Equal(freshRecord.Data, reloadedAsset.Data);
    }

    [Fact]
    public void EvilHopContainerAdapterSaveLeavesRetainedEvilHopArchiveUnmutatedWhenSaveThrows()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test");
        var initialRecord = new AssetRecord("initial_asset", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2);
        var initialContainer = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [initialRecord],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [initialRecord.AssetID], DebugValue = -1 }],
            new ArchiveHipbMetadata
            {
                ScoobyPlatform = Platform.PlayStation2,
                IncrediblesGame = GameVersion.BFBB,
                LayerNames = new Dictionary<int, string> { [0] = "KeepMe" }
            });

        byte[] initialBytes = adapter.SaveToBytes(initialContainer, includeHipb: true);
        using var ms = new MemoryStream(initialBytes);
        var loaded = adapter.Load(ms);
        var retained = loaded.EvilHopArchive;
        var originalDict = retained.Roots.OfType<Dictionary>().Single();
        var originalStream = retained.Roots.OfType<AssetStream>().Single();
        var originalPack = retained.Roots.OfType<Package>().Single();
        var originalHipb = retained.Roots.OfType<HIPB>().Single();
        uint originalAssetCount = originalPack.Counts.AssetCount;

        var badRecord = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash("bad_fourcc_deferred"),
            AssetKind = new AssetKind(AssetType.Text),
            AssetName = "bad_fourcc_deferred",
            CustomAssetTypeCode = "INVALID_TOO_LONG",
            Game = GameVersion.BFBB,
            Platform = Platform.PlayStation2,
            Data = [1, 2, 3, 4]
        };

        var failingContainer = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package with { CreatedDateString = "mutated_date" },
            [badRecord],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [badRecord.AssetID], DebugValue = -1 }],
            new ArchiveHipbMetadata
            {
                ScoobyPlatform = Platform.PlayStation2,
                IncrediblesGame = GameVersion.BFBB,
                LayerNames = new Dictionary<int, string> { [0] = "ShouldNotMutate" }
            },
            evilHopArchive: retained,
            formatProfile: loaded.FormatProfile);

        Assert.Throws<InvalidDataException>(() => adapter.SaveToBytes(failingContainer, includeHipb: true));

        // Retained archive reference and its blocks must remain untouched on failure.
        Assert.Same(retained, failingContainer.EvilHopArchive);
        Assert.Same(originalDict, retained.Roots.OfType<Dictionary>().Single());
        Assert.Same(originalStream, retained.Roots.OfType<AssetStream>().Single());
        Assert.Same(originalPack, retained.Roots.OfType<Package>().Single());
        Assert.Same(originalHipb, retained.Roots.OfType<HIPB>().Single());
        Assert.Single(originalDict.AssetTable.Headers);
        Assert.Equal(originalAssetCount, originalPack.Counts.AssetCount);
        Assert.Equal("test", originalPack.Created.CreatedDateString);
        Assert.Equal("KeepMe", originalHipb.LayerNames[0]);
    }

    [Fact]
    public void OpenedArchiveHipbLayerNamesPersistAcrossMutationsUndoRedoAndSaves()
    {
        string seedPath = Path.Combine(directory, "opened_hipb_undo_seed.hip");
        using (var seed = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false))
        {
            int l0 = seed.AddLayer(LayerType.Texture);
            int l1 = seed.AddLayer(LayerType.Default);
            seed.RenameLayer(l0, "InitialTex");
            seed.RenameLayer(l1, "InitialObj");
            seed.AddNewAsset(new AssetRecord("hipb_undo_txt", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.PlayStation2), l1);
            seed.Save(seedPath);
        }

        using var opened = Archive.Open(seedPath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = GameVersion.BFBB,
            KnownPlatform = Platform.PlayStation2
        }).Archive;

        Assert.Equal("InitialTex", opened.GetLayerName(0));
        Assert.Equal("InitialObj", opened.GetLayerName(1));

        var undoBuffer = new UndoBuffer();
        var undoHost = new HeadlessUndoHost(undoBuffer);
        opened.Subscriber.SetupUndoBuffer(owner: null, undoHost);

        undoHost.BeginTransaction(null);
        opened.RenameLayer(0, "RenamedTex");
        opened.AddLayer(LayerType.Model, 1);
        opened.RenameLayer(1, "InsertedMod");
        undoHost.EndTransaction(null);

        Assert.Equal("RenamedTex", opened.GetLayerName(0));
        Assert.Equal("InsertedMod", opened.GetLayerName(1));
        Assert.Equal("InitialObj", opened.GetLayerName(2));

        // Undo reverts rename + insert
        undoBuffer.Undo();
        Assert.Equal(2, opened.LayerCount);
        Assert.Equal("InitialTex", opened.GetLayerName(0));
        Assert.Equal("InitialObj", opened.GetLayerName(1));

        // Redo reapplies rename + insert
        undoBuffer.Redo();
        Assert.Equal(3, opened.LayerCount);
        Assert.Equal("RenamedTex", opened.GetLayerName(0));
        Assert.Equal("InsertedMod", opened.GetLayerName(1));
        Assert.Equal("InitialObj", opened.GetLayerName(2));

        string syncPath = Path.Combine(directory, "opened_hipb_undo_sync.hip");
        opened.Save(syncPath);

        var reloadedSync = ArchiveContainerAdapter.Default.Load(syncPath);
        Assert.Equal([LayerType.Texture, LayerType.Model, LayerType.Default], reloadedSync.Layers.Select(l => l.Type).ToArray());
        Assert.Equal("RenamedTex", reloadedSync.Hipb.GetLayerName(0));
        Assert.Equal("InsertedMod", reloadedSync.Hipb.GetLayerName(1));
        Assert.Equal("InitialObj", reloadedSync.Hipb.GetLayerName(2));
    }
}
