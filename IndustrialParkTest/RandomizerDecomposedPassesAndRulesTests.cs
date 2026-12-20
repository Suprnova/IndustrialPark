using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest
{
    public class RandomizerDecomposedPassesAndRulesTests : IDisposable
    {
        private readonly string tempDir;

        public RandomizerDecomposedPassesAndRulesTests()
        {
            tempDir = Path.Combine(Path.GetTempPath(), "ip_decomposed_passes_tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
            }
        }

        private sealed class FakeContext : IRandomizerArchiveContext
        {
            private readonly Dictionary<uint, AssetHost> hosts = new();
            private readonly Dictionary<uint, byte[]> payloads = new();

            public List<AssetHost> CommittedHosts { get; } = new();
            public List<uint> RemovedAssetIds { get; } = new();

            public GameVersion Game { get; set; } = GameVersion.BFBB;
            public Platform Platform { get; set; } = Platform.GameCube;
            public string LevelName { get; set; } = "hb01";
            public string CurrentFilePath { get; set; } = "/fake/hb01.hip";
            public string EditorFilesFolder { get; set; } = "/fake/editor_files";
            public Random Random { get; set; } = new Random(42);

            public void AddHost(AssetHost host) => hosts[host.AssetID] = host;
            public AssetHost AddEvil(EvilAsset asset)
            {
                var host = AssetHost.FromEvilHop(asset, Game, Platform);
                hosts[host.AssetID] = host;
                return host;
            }

            public bool ContainsAsset(uint assetId) => hosts.ContainsKey(assetId);
            public bool ContainsAssetWithType(AssetType assetType) => hosts.Values.Any(h => h.AssetType == assetType);
            public bool ContainsAssetWithType(AssetKind kind) => hosts.Values.Any(h => h.AssetKind == kind);
            public AssetHost GetAssetHost(uint assetId) => hosts[assetId];
            public IReadOnlyList<AssetHost> GetAssetHosts() => hosts.Values.ToList();
            public IEnumerable<AssetHost> RawHosts => hosts.Values;
            public IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId) => Array.Empty<AssetHost>();
            public bool TryGetHost(uint assetId, out AssetHost host) => hosts.TryGetValue(assetId, out host);

            public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset
            {
                if (hosts.TryGetValue(assetId, out var existing) && existing.TryGetEvilHopAsset(out evilAsset))
                {
                    host = existing;
                    return true;
                }
                host = null;
                evilAsset = null;
                return false;
            }

            public List<AssetHost> GetHostsByType(AssetType assetType) => hosts.Values.Where(h => h.AssetType == assetType).ToList();
            public List<AssetHost> GetHostsByKind(AssetKind kind) => hosts.Values.Where(h => h.AssetKind == kind).ToList();
            public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) => hosts.Values.Where(h => Array.IndexOf(assetTypes, h.AssetType) >= 0).ToList();
            public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate) => hosts.Values.Where(predicate).ToList();

            public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset
            {
                var result = new List<(AssetHost, T)>();
                foreach (var h in hosts.Values)
                    if (h.AssetType == assetType && h.TryGetEvilHopAsset(out T asset))
                        result.Add((h, asset));
                return result;
            }

            public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset
            {
                var result = new List<(AssetHost, T)>();
                foreach (var h in hosts.Values)
                    if (h.AssetKind == kind && h.TryGetEvilHopAsset(out T asset))
                        result.Add((h, asset));
                return result;
            }

            public void CommitAssetHost(AssetHost host) => CommittedHosts.Add(host);
            public void CommitAssetHosts(IEnumerable<AssetHost> committed)
            {
                foreach (var h in committed)
                    CommittedHosts.Add(h);
            }

            public void RemoveAsset(uint assetId)
            {
                hosts.Remove(assetId);
                RemovedAssetIds.Add(assetId);
            }

            public void RemoveIfContains(uint assetId)
            {
                if (hosts.ContainsKey(assetId))
                    RemoveAsset(assetId);
            }

            public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1)
            {
                hosts[host.AssetID] = host;
                return host;
            }

            public int GetLayerFromAssetID(uint assetId) => 0;

            public AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default)
            {
                string baseName = assetName ?? template.ToString().ToUpperInvariant();
                string name = baseName;
                int suffix = 1;
                while (hosts.ContainsKey(BKDRHash.Calculate(name)))
                    name = $"{baseName}_{suffix++:D2}";
                var (evilAsset, _) = RandomizerEvilHopHelpers.CreateRandomizerTemplateAsset(template, name, position, Game);
                var host = AssetHost.FromEvilHop(evilAsset, Game, Platform);
                hosts[host.AssetID] = host;
                return host;
            }

            public AssetHost DuplicateHost(AssetHost host) => host;

            public bool TryGetPayloadData(AssetHost host, out byte[] data)
            {
                if (payloads.TryGetValue(host.AssetID, out data))
                    return true;
                return host.TryGetPayloadBytes(out data);
            }

            public bool SetPayloadData(AssetHost host, byte[] data)
            {
                payloads[host.AssetID] = data;
                return true;
            }

            public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true) => Array.Empty<uint>();
            public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds)
            {
                assetIds = null;
                return false;
            }
        }

        [Fact]
        public void HelperModules_ForwardingAndRules_MatchDirectModules()
        {
            Assert.Same(RandomizerLookupTables.importVilTypes, RandomizerHelper.importVilTypes);
            Assert.Same(RandomizerLookupTables.scoobySkipPlats, RandomizerHelper.scoobySkipPlats);
            Assert.Same(RandomizerLookupTables.Food, RandomizerHelper.Food);

            var highPos = new Vector3(1f, 25f, 2f);
            var lowPos = new Vector3(1f, 10f, 2f);

            Assert.Equal(
                ScoobyPickupRules.ReplacementAllowed("e007", PickupReference.Springs, highPos),
                RandomizerHelper.ReplacementAllowed("e007", PickupReference.Springs, highPos));
            Assert.False(ScoobyPickupRules.ReplacementAllowed("e007", PickupReference.Springs, highPos));
            Assert.True(ScoobyPickupRules.ReplacementAllowed("e007", PickupReference.Springs, lowPos));
            Assert.Equal(
                ScoobyPickupRules.ReplacementAllowed("w025", PickupReference.Helmet, 0f, -10f, 0f),
                RandomizerHelper.ReplacementAllowed("w025", PickupReference.Helmet, 0f, -10f, 0f));

            Assert.Equal(
                RandomizerLookupTables.ScoobyPowerupsFrom(true, false, true),
                RandomizerHelper.ScoobyPowerupsFrom(true, false, true));
            Assert.Equal(
                RandomizerLookupTables.GetConditionalVariableScooby(PickupReference.Shovel),
                RandomizerHelper.GetConditionalVariableScooby(PickupReference.Shovel));
            Assert.Equal(
                RandomizerLookupTables.EditorFilesGameFolderName(GameVersion.BFBB),
                RandomizerHelper.EditorFilesGameFolderName(GameVersion.BFBB));
            Assert.Equal(
                RandomizerLookupTables.EditorFilesPlatformFolderName(Platform.GameCube),
                RandomizerHelper.EditorFilesPlatformFolderName(Platform.GameCube));

            var toSkip = new List<string>();
            Assert.Equal(
                WarpSkipRules.IsWarpToSameLevel("hb01", "HB01"),
                RandomizerHelper.IsWarpToSameLevel("hb01", "HB01"));
            Assert.Equal(
                WarpSkipRules.PortInToSkip(GameVersion.BFBB, "hb01", "HB01_PORT", "JF01", toSkip),
                RandomizerHelper.PortInToSkip(GameVersion.BFBB, "hb01", "HB01_PORT", "JF01", toSkip));
        }

        [Fact]
        public void SpatulaAndShinyGatePasses_RandomizeValuesWithinBounds()
        {
            var settings = new RandomizerSettings();
            settings.SetAllFalse();
            settings.spatReqChum = 40;
            settings.spatReqMin = 10;
            settings.spatReqMax = 20;
            settings.shinyReqMin = 0.5f;
            settings.shinyReqMax = 1.5f;

            var ctx = new FakeContext { LevelName = "hb01" };
            var bbCond = new ConditionalAsset
            {
                Id = new AssetId(BKDRHash.Calculate("TOLL_BOOTH_BB_COND_01")),
                Name = "TOLL_BOOTH_BB_COND_01",
                EvaluationAmount = 15
            };
            ctx.AddEvil(bbCond);

            var spatPass = new SpatulaGatePass(ctx);
            Assert.True(spatPass.ShuffleSpatulaGates(true, settings, out bool spatNumbers));
            Assert.True(spatNumbers);
            Assert.InRange(bbCond.EvaluationAmount, 9u, 19u);

            var shinyCtx = new FakeContext { LevelName = "bb01" };
            var shinyCond = new ConditionalAsset
            {
                Id = new AssetId(BKDRHash.Calculate("SHINYGATE_1_COND")),
                Name = "SHINYGATE_1_COND",
                EvaluationAmount = 2100
            };
            shinyCtx.AddEvil(shinyCond);

            var shinyPass = new ShinyGatePass(shinyCtx);
            Assert.True(shinyPass.ShuffleShinyGates(settings, out bool shinyNumbers));
            Assert.False(shinyNumbers);
            Assert.InRange(shinyCond.EvaluationAmount, 1050u, 3150u);
        }

        [Fact]
        public void PickupAndPositionAndWorldGameplayPasses_MutateExpectedAssets()
        {
            var ctx = new FakeContext { Game = GameVersion.BFBB, LevelName = "jf01" };
            var p1 = new PickupAsset { Id = new AssetId(1), Name = "PKUP_1", Position = new Vector3(1, 2, 3), PickupHash = 0x1111 };
            var p2 = new PickupAsset { Id = new AssetId(2), Name = "PKUP_2", Position = new Vector3(10, 20, 30), PickupHash = 0x2222 };
            ctx.AddEvil(p1);
            ctx.AddEvil(p2);

            var pickupPass = new PickupRandomizerPass(ctx);
            Assert.True(pickupPass.RandomizePickupPositions(skipSprings: false));
            var positions = new HashSet<Vector3> { p1.Position, p2.Position };
            Assert.Contains(new Vector3(1, 2, 3), positions);
            Assert.Contains(new Vector3(10, 20, 30), positions);

            var markerNames = RandomizerLookupTables.GetMarkerNamesBfbb("jf01");
            var markerAssets = new List<MarkerAsset>();
            for (int i = 0; i < markerNames.Length; i++)
            {
                var marker = new MarkerAsset
                {
                    Id = new AssetId(BKDRHash.Calculate(markerNames[i])),
                    Name = markerNames[i],
                    Position = new Vector3(i * 10f, 0, 0)
                };
                ctx.AddEvil(marker);
                markerAssets.Add(marker);
            }

            var positionPass = new PositionAssetPass(ctx);
            Assert.True(positionPass.ShufflePositionAssets(true, false, false));
            var markerPositions = markerAssets.Select(m => m.Position).ToHashSet();
            Assert.Equal(markerNames.Length, markerPositions.Count);

            var mp = new MovePointAsset { Id = new AssetId(20), Name = "MVPT_1", ArenaRadius = 10f };
            var bus = new BusStopDynamicAsset { Id = new AssetId(21), Name = "BUS_1" };
            bus.Physical.Character = 1u;
            ctx.AddEvil(mp);
            ctx.AddEvil(bus);

            var settings = new RandomizerSettings { mvptMin = 1.5f, mvptMax = 2.0f };
            var worldPass = new WorldGameplayPass(ctx);
            Assert.True(worldPass.RandomizeMovePointRadius(settings));
            Assert.InRange(mp.ArenaRadius, 15f, 20f);
            Assert.True(worldPass.ShuffleBusStops());
            Assert.InRange(bus.Physical.Character, 0u, 1u);
        }

        [Fact]
        public void BfbbVillainAndMovieEnemyPasses_AndChildLifecycle_WorkIndependently()
        {
            var bfbbCtx = new FakeContext { Game = GameVersion.BFBB, LevelName = "bc01" };
            var arf = new VillainAsset
            {
                Id = new AssetId(BKDRHash.Calculate("ARF_NPC_01")),
                Name = "ARF_NPC_01",
                NpcModelId = new AssetId((uint)NpcType_BFBB.robot_arf_bind),
                Position = new Vector3(3, 4, 5)
            };
            arf.Links.Add(RandomizerEvilHopHelpers.CreateEvilLink(BFBBEvent.SceneBegin, BFBBEvent.ConnectToChild, 999u));
            var arfHost = bfbbCtx.AddEvil(arf);
            bfbbCtx.AddEvil(new VillainAsset { Id = new AssetId(new AssetID("ARFDOG_NPC_01")), Name = "ARFDOG_NPC_01" });

            VillainChildLifecycleHelper.KillKids(bfbbCtx, arfHost);
            Assert.DoesNotContain(arf.Links, l => l.DestinationEvent == (short)BFBBEvent.ConnectToChild);
            Assert.Contains((uint)new AssetID("ARFDOG_NPC_01"), bfbbCtx.RemovedAssetIds);

            VillainChildLifecycleHelper.CreateKids(bfbbCtx, arfHost);
            Assert.Equal(3, arf.Links.Count(l => l.DestinationEvent == (short)BFBBEvent.ConnectToChild));

            var bfbbPass = new BfbbVillainPass(bfbbCtx, new RandomizerHipImportService(bfbbCtx));
            Assert.True(bfbbPass.RandomizePlayerOnSpawn());
            Assert.Single(bfbbCtx.GetEvilHopHostsByType<GroupAsset>(AssetType.Group));
            Assert.Equal(3, bfbbCtx.GetEvilHopHostsByType<TimerAsset>(AssetType.Timer).Count);

            var movieCtx = new FakeContext { Game = GameVersion.TSSM, LevelName = "bb01" };
            var crate = new EnemySBSupplyCrateDynamicAsset { Id = new AssetId(50), Name = "CRATE_1" };
            crate.Physical.ModelId = new AssetId((uint)EnemySupplyCrateType.crate_wood_bind);
            var enemy = new EnemySBStandardDynamicAsset { Id = new AssetId(51), Name = "ENEMY_1" };
            enemy.Physical.ModelId = new AssetId((uint)EnemyStandardType.fogger_de_bind);
            movieCtx.AddEvil(crate);
            movieCtx.AddEvil(enemy);

            var movieSettings = new RandomizerSettings();
            movieSettings.SetAllFalse();
            movieSettings.Tiki_Types = true;
            movieSettings.Enemy_Types = true;
            movieSettings.Enemies_Allow_Any_Type = true;

            var moviePass = new MovieEnemyDynaPass(movieCtx, new RandomizerHipImportService(movieCtx));
            Assert.True(moviePass.RandomizeCrates(movieSettings));
            Assert.True(moviePass.RandomizeEnemies(movieSettings));
            Assert.Equal((byte)12, enemy.Physical.EnemyFlags);
        }

        [Fact]
        public void SoundAndEntityVisualAndTransformPasses_MutateExpectedTargets()
        {
            var ctx = new FakeContext { Game = GameVersion.BFBB, LevelName = "hb01" };
            var s1 = new SoundInfoAsset { Id = new AssetId(100), Name = "SNDI_1" };
            s1.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(1001) });
            s1.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(1002) });
            ctx.AddEvil(s1);

            var soundPass = new SoundRandomizerPass(ctx);
            Assert.True(soundPass.RandomizeSounds(mixTypes: false));
            Assert.Equal(2, s1.Sounds.Count);
            Assert.Equal(new HashSet<uint> { 1001u, 1002u }, s1.Sounds.Select(e => e.SoundAssetId.Value).ToHashSet());

            var simp = new SimpleObjectAsset { Id = new AssetId(200), Name = "SIMP_COLOR", Scale = Vector3.One };
            ctx.AddEvil(simp);

            var transformPass = new EntityTransformPass(ctx);
            var settings = new RandomizerSettings { scaleMin = 1.5f, scaleMax = 1.5f };
            Assert.True(transformPass.ShuffleScales(settings));
            Assert.Equal(new Vector3(1.5f, 1.5f, 1.5f), simp.Scale);

            var visualPass = new EntityVisualPass(ctx);
            Assert.True(visualPass.ShufflePlaceableColors(brightColors: true, strongColors: false));
            Assert.NotEqual(default, simp.ColorMultiplier);
        }

        [Theory]
        [InlineData("jf01", false)]
        [InlineData("hb09", true)]
        public void RandomizableArchive_FixedSeed_ProducesDeterministicBytesAndRngState(string levelName, bool policeStation)
        {
            string sourcePath = Path.Combine(tempDir, $"{levelName}.hip");
            WriteSyntheticBfbbHip(sourcePath);

            var settings = new RandomizerSettings();
            settings.SetAllFalse();
            settings.Timers = true;
            settings.Pickups = true;
            settings.Colors = true;
            settings.Scale_Of_Things = true;
            settings.invisibleObjects = true;

            (byte[] Bytes, int NextRng) RunWithSeed(string outName)
            {
                string copyPath = Path.Combine(tempDir, outName);
                File.Copy(sourcePath, copyPath, overwrite: true);

                var rng = new Random(987654);
                using var archive = RandomizableArchive.Open(copyPath, new ArchiveOpenOptions(), rng, tempDir);
                bool changed = policeStation
                    ? archive.RandomizePoliceStation(settings)
                    : archive.Randomize(settings);
                Assert.True(changed);
                archive.Save();

                var adapter = new EvilHopContainerAdapter();
                var loaded = adapter.Load(copyPath, knownGame: GameVersion.BFBB);
                var normalized = new ArchiveContainer(
                    game: loaded.Game,
                    platform: loaded.Platform,
                    package: loaded.Package with { ModifiedDate = 0 },
                    assets: loaded.Assets,
                    layers: loaded.Layers,
                    hipb: loaded.Hipb,
                    assetTableInf: loaded.AssetTableInf,
                    layerTableInf: loaded.LayerTableInf);
                return (adapter.SaveToBytes(normalized, includeHipb: true), rng.Next());
            }

            var run1 = RunWithSeed($"{levelName}_run1.hip");
            var run2 = RunWithSeed($"{levelName}_run2.hip");

            Assert.Equal(run1.NextRng, run2.NextRng);
            Assert.Equal(run1.Bytes, run2.Bytes);
        }

        private static void WriteSyntheticBfbbHip(string filePath)
        {
            var game = GameVersion.BFBB;
            var platform = Platform.GameCube;
            var evilAssets = new EvilAsset[]
            {
                new TimerAsset { Id = new AssetId(BKDRHash.Calculate("TIMR_1")), Name = "TIMR_1", Seconds = 5f },
                new TimerAsset { Id = new AssetId(BKDRHash.Calculate("TIMR_2")), Name = "TIMR_2", Seconds = 12f },
                new PickupAsset { Id = new AssetId(BKDRHash.Calculate("PKUP_1")), Name = "PKUP_1", Position = new Vector3(1, 2, 3), PickupHash = 0x10 },
                new PickupAsset { Id = new AssetId(BKDRHash.Calculate("PKUP_2")), Name = "PKUP_2", Position = new Vector3(4, 5, 6), PickupHash = 0x20 },
                new SimpleObjectAsset { Id = new AssetId(BKDRHash.Calculate("SIMP_1")), Name = "SIMP_1", Scale = Vector3.One, EntityFlags = EntityFlags.Visible }
            };

            var records = evilAssets
                .Select(a => AssetHost.FromEvilHop(a, game, platform).ToAssetRecord(game, platform))
                .ToList();

            var package = ArchiveService.GeneratePackage(
                platform,
                game,
                new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                "2004-05-01");

            var container = new ArchiveContainer(
                game: game,
                platform: platform,
                package: package,
                assets: records,
                layers:
                [
                    new ArchiveLayerEntry
                    {
                        Type = LayerType.Default,
                        AssetIds = records.Select(r => r.AssetID).ToList(),
                        DebugValue = -1
                    }
                ],
                hipb: new ArchiveHipbMetadata
                {
                    ScoobyPlatform = platform,
                    IncrediblesGame = game
                });

            new EvilHopContainerAdapter().Save(container, filePath, includeHipb: true);
        }
    }
}
