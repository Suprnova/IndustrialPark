using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest.Randomizer
{
    [Collection("Asset reference display")]
    public class RandomizerPassServicesTests
    {
        private sealed class FakeRandomizerArchiveContext : IRandomizerArchiveContext
        {
            private readonly Dictionary<uint, AssetHost> hosts = new();
            private readonly Dictionary<uint, byte[]> payloads = new();
            private readonly Dictionary<string, uint[]> removableIdsByHip = new(StringComparer.OrdinalIgnoreCase);

            public List<AssetHost> CommittedHosts { get; } = new();
            public List<uint> RemovedAssetIds { get; } = new();
            public List<string> ImportedHipFiles { get; } = new();
            public int ContainsAssetCallCount { get; private set; }

            public GameVersion Game { get; set; } = GameVersion.BFBB;
            public Platform Platform { get; set; } = Platform.GameCube;
            public string LevelName { get; set; } = "hb01";
            public string CurrentFilePath { get; set; } = "/fake/hb01.hip";
            public string EditorFilesFolder { get; set; } = "/fake/editor_files";
            public Random Random { get; set; } = new Random(12345);

            public void AddHost(AssetHost host) => hosts[host.AssetID] = host;

            public void SetRemovableIds(string hipFileName, uint[] ids) => removableIdsByHip[hipFileName] = ids;

            public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds) =>
                removableIdsByHip.TryGetValue(hipFileName, out assetIds);

            public bool ContainsAsset(uint assetId)
            {
                ContainsAssetCallCount++;
                return hosts.ContainsKey(assetId);
            }
            public bool ContainsAssetWithType(AssetType assetType) => hosts.Values.Any(h => h.AssetType == assetType);
            public bool ContainsAssetWithType(AssetKind kind) => hosts.Values.Any(h => h.AssetKind == kind);

            public AssetHost GetAssetHost(uint assetId) => hosts[assetId];
            public IReadOnlyList<AssetHost> GetAssetHosts() => hosts.Values.ToList();
            public IEnumerable<AssetHost> RawHosts => hosts.Values;
            public List<AssetHost> TargetingHosts { get; } = new();
            public IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId) => TargetingHosts;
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

            public List<AssetHost> GetHostsByType(AssetType assetType) =>
                hosts.Values.Where(h => h.AssetType == assetType).ToList();

            public List<AssetHost> GetHostsByKind(AssetKind kind) =>
                hosts.Values.Where(h => h.AssetKind == kind).ToList();

            public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) =>
                hosts.Values.Where(h => Array.IndexOf(assetTypes, h.AssetType) >= 0).ToList();

            public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate) =>
                hosts.Values.Where(predicate).ToList();

            public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset
            {
                var list = new List<(AssetHost, T)>();
                foreach (var host in hosts.Values)
                {
                    if (host.AssetType == assetType && host.TryGetEvilHopAsset(out T typed))
                        list.Add((host, typed));
                }
                return list;
            }

            public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset
            {
                var list = new List<(AssetHost, T)>();
                foreach (var host in hosts.Values)
                {
                    if (host.AssetKind == kind && host.TryGetEvilHopAsset(out T typed))
                        list.Add((host, typed));
                }
                return list;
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
                string name = assetName ?? template.ToString().ToUpperInvariant();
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

            public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true)
            {
                ImportedHipFiles.Add(hipFileName);
                return Array.Empty<uint>();
            }
        }

        private static AssetHost MakeHost(EvilAsset asset, GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube) =>
            AssetHost.FromEvilHop(asset, game, platform);

        [Fact]
        public void WorldGameplayPass_RandomizeTimers_ScalesAndCommitsTimers()
        {
            var ctx = new FakeRandomizerArchiveContext();
            var timer = new TimerAsset { Id = new AssetId(1), Name = "TIMR_1", Seconds = 10f };
            ctx.AddHost(MakeHost(timer));

            var pass = new WorldGameplayPass(ctx);
            bool changed = pass.RandomizeTimers(0.5f, 2.0f);

            Assert.True(changed);
            Assert.InRange(timer.Seconds, 5f, 20f);
            Assert.Single(ctx.CommittedHosts);
        }

        [Fact]
        public void WorldGameplayPass_DisableFlys_TruncatesFlyKeysToFirstFrame()
        {
            var ctx = new FakeRandomizerArchiveContext();
            var fly = new FlyAsset { Id = new AssetId(2), Name = "FLY_1" };
            fly.Keys.Add(new FlyAsset.Key { Frame = 0 });
            fly.Keys.Add(new FlyAsset.Key { Frame = 1 });
            fly.Keys.Add(new FlyAsset.Key { Frame = 2 });
            ctx.AddHost(MakeHost(fly));

            var pass = new WorldGameplayPass(ctx);
            bool changed = pass.DisableFlys();

            Assert.True(changed);
            Assert.Single(fly.Keys);
            Assert.Equal(0, fly.Keys[0].Frame);
        }

        [Fact]
        public void EntityTransformPass_MultiplyLODT_ScalesLodDistances()
        {
            var ctx = new FakeRandomizerArchiveContext();
            var lodt = new LODTableAsset { Id = new AssetId(3), Name = "LODT_1" };
            lodt.Entries.Add(new LODTableAsset.Entry
            {
                NoRenderDistance = 100f,
                Lod1Distance = 20f,
                Lod2Distance = 40f,
                Lod3Distance = 60f
            });
            ctx.AddHost(MakeHost(lodt));

            var pass = new EntityTransformPass(ctx);
            bool changed = pass.MultiplyLODT(2f);

            Assert.True(changed);
            Assert.Equal(200f, lodt.Entries[0].NoRenderDistance);
            Assert.Equal(40f, lodt.Entries[0].Lod1Distance);
            Assert.Equal(80f, lodt.Entries[0].Lod2Distance);
            Assert.Equal(120f, lodt.Entries[0].Lod3Distance);
        }

        [Fact]
        public void EntityVisualPass_MakeObjectsInvisible_ClearsVisibleFlag()
        {
            var ctx = new FakeRandomizerArchiveContext();
            var simp = new SimpleObjectAsset { Id = new AssetId(4), Name = "SIMP_1", EntityFlags = EntityFlags.Visible };
            ctx.AddHost(MakeHost(simp));

            var pass = new EntityVisualPass(ctx);
            bool changed = pass.MakeObjectsInvisible();

            Assert.True(changed);
            Assert.Equal(EntityFlags.None, simp.EntityFlags);
        }

        [Fact]
        public void BfbbVillainPass_GetEnemyTypes_ReturnsDistinctKnownEnemies()
        {
            var ctx = new FakeRandomizerArchiveContext();
            ctx.AddHost(MakeHost(new VillainAsset { Id = new AssetId(10), Name = "VIL_1", NpcModelId = new AssetId((uint)NpcType_BFBB.ham_bind) }));
            ctx.AddHost(MakeHost(new VillainAsset { Id = new AssetId(11), Name = "VIL_2", NpcModelId = new AssetId((uint)NpcType_BFBB.robot_tar_bind) }));
            ctx.AddHost(MakeHost(new VillainAsset { Id = new AssetId(12), Name = "VIL_3", NpcModelId = new AssetId(0xDEADBEEFu) }));

            var pass = new BfbbVillainPass(ctx, new RandomizerHipImportService(ctx));
            var types = pass.GetEnemyTypes();

            Assert.Contains(NpcType_BFBB.ham_bind, types);
            Assert.Contains(NpcType_BFBB.robot_tar_bind, types);
            Assert.Equal(2, types.Count);
        }

        [Fact]
        public void CutscenePass_OpenTeleportBoxes_CreatesDispatcherTargetingTeleportBoxes()
        {
            var ctx = new FakeRandomizerArchiveContext();
            var tele = new TeleportDynamicAsset { Id = new AssetId(20), Name = "TELE_1" };
            ctx.AddHost(MakeHost(tele));

            var pass = new CutscenePass(ctx);
            bool changed = pass.OpenTeleportBoxes();

            Assert.True(changed);
            var dispatchers = ctx.GetEvilHopHostsByType<DispatcherAsset>(AssetType.Dispatcher);
            Assert.Single(dispatchers);
            Assert.Single(dispatchers[0].Asset.Links);
            Assert.Equal(20u, dispatchers[0].Asset.Links[0].DestinationAssetId.Value);
        }

        [Fact]
        public void MusicPlaylistPass_RandomizePlaylistLocal_RewiresPlayMusicLinksToMusicGroup()
        {
            var ctx = new FakeRandomizerArchiveContext();
            uint musicDispId = BKDRHash.Calculate("MUSIC_DISP");
            ctx.AddHost(MakeHost(new DispatcherAsset { Id = new AssetId(musicDispId), Name = "MUSIC_DISP" }));

            var trigger = new TriggerAsset { Id = new AssetId(31), Name = "TRIG_MUSIC" };
            trigger.Links.Add(RandomizerEvilHopHelpers.CreateEvilLink(BFBBEvent.SceneBegin, BFBBEvent.PlayMusic, musicDispId));
            var triggerHost = MakeHost(trigger);
            ctx.AddHost(triggerHost);
            ctx.TargetingHosts.Add(triggerHost);

            var pass = new MusicPlaylistPass(ctx);
            bool changed = pass.RandomizePlaylistLocal();

            Assert.True(changed);
            Assert.Equal((short)BFBBEvent.Run, trigger.Links[0].DestinationEvent);
            Assert.Equal(BKDRHash.Calculate("IP_RANDO_GROUP_01"), trigger.Links[0].DestinationAssetId.Value);
        }

        [Fact]
        public void ScoobyProgressionPass_Hedge1UnlockGate_EnablesTargetTriggerOnlyInE001()
        {
            var ctx = new FakeRandomizerArchiveContext { Game = GameVersion.N100F, LevelName = "h001" };
            var trigger = new TriggerAsset { Id = new AssetId(0xC91CA497u), Name = "GATE_TRIG", IsEnabled = false };
            ctx.AddHost(MakeHost(trigger, GameVersion.N100F));

            var pass = new ScoobyProgressionPass(ctx, new RandomizerHipImportService(ctx));
            Assert.False(pass.Hedge1_UnlockGate());
            Assert.False(trigger.IsEnabled);

            ctx.LevelName = "e001";
            Assert.True(pass.Hedge1_UnlockGate());
            Assert.True(trigger.IsEnabled);
        }

        [Fact]
        public void TextureAndModelRandomizerPass_RandomizeTextures_SwapsPayloadsAndCommits()
        {
            var ctx = new FakeRandomizerArchiveContext();
            var tex1 = AssetHost.FromRecord(new AssetRecord
            {
                AssetID = 100,
                AssetName = "tex_a.RW3",
                AssetType = AssetType.Texture,
                Data = [1, 2, 3],
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            }, preferEvilHop: true);
            var tex2 = AssetHost.FromRecord(new AssetRecord
            {
                AssetID = 101,
                AssetName = "tex_b.RW3",
                AssetType = AssetType.Texture,
                Data = [4, 5, 6],
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            }, preferEvilHop: true);
            ctx.AddHost(tex1);
            ctx.AddHost(tex2);
            ctx.SetPayloadData(tex1, [1, 2, 3]);
            ctx.SetPayloadData(tex2, [4, 5, 6]);

            var pass = new TextureAndModelRandomizerPass(ctx);
            bool changed = pass.RandomizeTextures(hud: false);

            Assert.True(changed);
            Assert.Equal(2, ctx.CommittedHosts.Count);
        }

        [Fact]
        public void WarpRandomizerPass_SetWarpNames_AvoidsSameLevelAndRefillsFromUniquePool()
        {
            var ctx = new FakeRandomizerArchiveContext { LevelName = "hb01" };
            var portal = new PortalAsset
            {
                Id = new AssetId(50),
                Name = "PORTAL_1",
                SceneId = "jf01",
                MarkerId = new AssetId(1234)
            };
            ctx.AddHost(MakeHost(portal));

            var pass = new WarpRandomizerPass(ctx);
            var warpNames = new List<string> { "hb01" }; // only same-level left -> must refill from unique
            var unique = new HashSet<string> { "hb01", "bb01" };
            var output = new List<(string, string, string)>();
            var markers = new Dictionary<string, List<string>>();

            bool changed = pass.SetWarpNames(new List<string>(), ref warpNames, ref output, unique, ref markers);

            Assert.True(changed);
            Assert.Equal("bb01", portal.SceneId);
            Assert.Single(output);
            Assert.Equal(("HB01", "JF01", "BB01"), output[0]);
        }

        [Fact]
        public void RandomizerHipImportService_UnimportHip_UsesCachedRemovableAssetIds()
        {
            var ctx = new FakeRandomizerArchiveContext();
            ctx.AddHost(MakeHost(new TimerAsset { Id = new AssetId(700), Name = "T700" }));
            ctx.AddHost(MakeHost(new TimerAsset { Id = new AssetId(701), Name = "T701" }));
            ctx.SetRemovableIds("fake_enemy.hip", [700u, 999u]);

            var service = new RandomizerHipImportService(ctx);
            service.UnimportHip("fake_enemy.hip");

            Assert.False(ctx.ContainsAsset(700u));
            Assert.True(ctx.ContainsAsset(701u));
            Assert.Equal([700u], ctx.RemovedAssetIds);
        }

        [Fact]
        public void BfbbVillainPass_ShuffleVilTypes_KillKidsBeforeMutation_AndCreateKidsAfterMutation()
        {
            var ctx = new FakeRandomizerArchiveContext
            {
                Game = GameVersion.BFBB,
                LevelName = "bc01",
                Random = new Random(77)
            };

            uint tubeletMinf = BKDRHash.Calculate("tubelet_bind.MINF");
            ctx.AddHost(MakeHost(new DispatcherAsset { Id = new AssetId(tubeletMinf), Name = "tubelet_bind.MINF" }));

            var dog0 = new VillainAsset { Id = new AssetId(BKDRHash.Calculate("ARFDOG_NPC_01")), Name = "ARFDOG_NPC_01" };
            var dog1 = new VillainAsset { Id = new AssetId(BKDRHash.Calculate("ARFDOG_NPC_010")), Name = "ARFDOG_NPC_010" };
            var dog2 = new VillainAsset { Id = new AssetId(BKDRHash.Calculate("ARFDOG_NPC_011")), Name = "ARFDOG_NPC_011" };
            ctx.AddHost(MakeHost(dog0));
            ctx.AddHost(MakeHost(dog1));
            ctx.AddHost(MakeHost(dog2));

            var arfHostAsset = new VillainAsset
            {
                Id = new AssetId(BKDRHash.Calculate("ARF_NPC_01")),
                Name = "ARF_NPC_01",
                NpcModelId = new AssetId((uint)NpcType_BFBB.robot_arf_bind)
            };
            arfHostAsset.Links.Add(RandomizerEvilHopHelpers.CreateEvilLink(
                BFBBEvent.SceneBegin,
                BFBBEvent.ConnectToChild,
                dog0.Id.Value));
            var hamHostAsset = new VillainAsset
            {
                Id = new AssetId(BKDRHash.Calculate("HAM_NPC_01")),
                Name = "HAM_NPC_01",
                NpcModelId = new AssetId((uint)NpcType_BFBB.ham_bind)
            };
            ctx.AddHost(MakeHost(arfHostAsset));
            ctx.AddHost(MakeHost(hamHostAsset));

            var pass = new BfbbVillainPass(ctx, new RandomizerHipImportService(ctx));
            bool changed = pass.ShuffleVilTypes(
                [NpcType_BFBB.robot_arf_bind, NpcType_BFBB.ham_bind],
                [NpcType_BFBB.tubelet_bind],
                mixModels: false,
                veryRandom: true,
                enemies: true);

            Assert.True(changed);
            Assert.Contains(dog0.Id.Value, ctx.RemovedAssetIds);
            Assert.Contains(dog1.Id.Value, ctx.RemovedAssetIds);
            Assert.Contains(dog2.Id.Value, ctx.RemovedAssetIds);

            Assert.Equal((uint)NpcType_BFBB.tubelet_bind, arfHostAsset.NpcModelId.Value);
            Assert.Equal(tubeletMinf, arfHostAsset.Physical.ModelId.Value);
            Assert.Equal((uint)NpcType_BFBB.tubelet_bind, hamHostAsset.NpcModelId.Value);
            Assert.Equal(tubeletMinf, hamHostAsset.Physical.ModelId.Value);

            // Both hosts received 2 newly created TubeletSlave children and 3 links per child (ConnectToChild, Off, On).
            Assert.Equal(6, arfHostAsset.Links.Count);
            Assert.Equal(6, hamHostAsset.Links.Count);
            Assert.DoesNotContain(arfHostAsset.Links, l => l.DestinationAssetId.Value == dog0.Id.Value);
            Assert.True(ctx.TryGetHost(BKDRHash.Calculate("ARF_NPC_01_SLAVE0"), out _));
            Assert.True(ctx.TryGetHost(BKDRHash.Calculate("ARF_NPC_01_SLAVE1"), out _));
            Assert.True(ctx.TryGetHost(BKDRHash.Calculate("HAM_NPC_01_SLAVE0"), out _));
            Assert.True(ctx.TryGetHost(BKDRHash.Calculate("HAM_NPC_01_SLAVE1"), out _));

            // ImportNpcFile should only check ContainsAsset once for the single distinct destination type.
            Assert.Equal(1, ctx.ContainsAssetCallCount);
        }

        [Fact]
        public void BfbbVillainPass_RandomizeEnemies_RespectsArfAndTubeletsAllowlists()
        {
            var settings = new RandomizerSettings
            {
                Enemy_Types = true,
                Enemies_Allow_Any_Type = true
            };
            settings.EnemyProbabilities.Fodder = -1;
            settings.EnemyProbabilities.Hammer = -1;
            settings.EnemyProbabilities.Tartar = -1;
            settings.EnemyProbabilities.GLove = -1;
            settings.EnemyProbabilities.Chuck = -1;
            settings.EnemyProbabilities.Monsoon = -1;
            settings.EnemyProbabilities.Sleepytime = -1;
            settings.EnemyProbabilities.Slick = -1;
            settings.EnemyProbabilities.BombBot = -1;
            settings.EnemyProbabilities.BzztBot = -1;
            settings.EnemyProbabilities.ChompBot = -1;
            settings.EnemyProbabilities.Arf = 1;
            settings.EnemyProbabilities.Tubelets = -1;

            var disallowedArfCtx = new FakeRandomizerArchiveContext { Game = GameVersion.BFBB, LevelName = "hb07" };
            disallowedArfCtx.AddHost(MakeHost(new VillainAsset
            {
                Id = new AssetId(1001),
                Name = "ARF_1",
                NpcModelId = new AssetId((uint)NpcType_BFBB.robot_arf_bind)
            }));
            var disallowedArfPass = new BfbbVillainPass(disallowedArfCtx, new RandomizerHipImportService(disallowedArfCtx));
            Assert.False(disallowedArfPass.RandomizeEnemies(settings));

            settings.EnemyProbabilities.Arf = -1;
            settings.EnemyProbabilities.Tubelets = 1;

            var disallowedTubeletCtx = new FakeRandomizerArchiveContext { Game = GameVersion.BFBB, LevelName = "jf01" };
            disallowedTubeletCtx.AddHost(MakeHost(new VillainAsset
            {
                Id = new AssetId(1002),
                Name = "TUBE_1",
                NpcModelId = new AssetId((uint)NpcType_BFBB.tubelet_bind)
            }));
            var disallowedTubeletPass = new BfbbVillainPass(disallowedTubeletCtx, new RandomizerHipImportService(disallowedTubeletCtx));
            Assert.False(disallowedTubeletPass.RandomizeEnemies(settings));
        }

        [Fact]
        public void RandomizerHipImportService_ImportNpcFile_UsesPrecomputedHashAndFolderRouting()
        {
            var ctx = new FakeRandomizerArchiveContext
            {
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            };
            var service = new RandomizerHipImportService(ctx);

            service.ImportNpcFile(NpcType_BFBB.robot_sleepytime_bind);
            service.ImportNpcFile(NpcType_BFBB.tiki_wooden_bind);

            Assert.Equal(2, ctx.ImportedHipFiles.Count);
            Assert.EndsWith(System.IO.Path.Combine("Enemies", "sleepytime.HIP"), ctx.ImportedHipFiles[0]);
            Assert.EndsWith(System.IO.Path.Combine("Utility", "tiki_wooden.HIP"), ctx.ImportedHipFiles[1]);

            // When sleepy-time MINF exists, ImportNpcFile skips importing.
            uint sleepyMinfId = BKDRHash.Calculate("robot_sleepy-time_bind.MINF");
            ctx.AddHost(MakeHost(new DispatcherAsset { Id = new AssetId(sleepyMinfId), Name = "robot_sleepy-time_bind.MINF" }));
            service.ImportNpcFile(NpcType_BFBB.robot_sleepytime_bind);
            Assert.Equal(2, ctx.ImportedHipFiles.Count);

            // Unmapped enum values fall back to BKDRHash.Calculate(npcType + ".MINF").
            var unmapped = (NpcType_BFBB)0x12345678u;
            uint unmappedMinfId = BKDRHash.Calculate(unmapped + ".MINF");
            ctx.AddHost(MakeHost(new DispatcherAsset { Id = new AssetId(unmappedMinfId), Name = unmapped + ".MINF" }));
            service.ImportNpcFile(unmapped);
            Assert.Equal(2, ctx.ImportedHipFiles.Count);
        }
    }
}
