using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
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
using EvilArchive = EvilHop.Archive;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class RandomizerEvilHopWave2Tests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_w2_{Guid.NewGuid():N}");

    public RandomizerEvilHopWave2Tests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void Wave2_Bfbb_VolumeRemoval_TaskDynas_TeleportBoxes_PlayerOnSpawn_PositionAssets_RoundTrip()
    {
        var sourcePath = Path.Combine(tempRoot, "hb01.hip");
        var outputPath = Path.Combine(tempRoot, "hb01_out.hip");

        var pickup1 = new AssetPKUP("PKUP_01", GameVersion.BFBB, new SharpDX.Vector3(10f, 10f, 10f), AssetTemplate.Shiny_Red);
        var pickup2 = new AssetPKUP("PKUP_02", GameVersion.BFBB, new SharpDX.Vector3(20f, 20f, 20f), AssetTemplate.Shiny_Blue);
        var volumeGroup = CreateRawAssetFromEvilHop(
            new GroupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TEST_VOLUME_GRUP")),
                Name = "TEST_VOLUME_GRUP",
                Items = { new EvilHop.Common.AssetId(pickup1.assetID), new EvilHop.Common.AssetId(pickup2.assetID) }
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Group);

        var bubbleBuddy = new AssetVIL("BUBBLEBUDDY_NPC_01", new SharpDX.Vector3(0f, 0f, 0f), AssetTemplate.Wooden_Tiki, 0u)
        {
            TaskBox1 = 0x11112222,
            TaskBox2 = 0x33334444
        };
        var busStop = CreateRawAssetFromEvilHop(
            new BusStopDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("GL01_BUSSTOP")),
                Name = "GL01_BUSSTOP",
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic);

        var teleMarker1 = new AssetMRKR("TELE_MK_01", new SharpDX.Vector3(100f, 1f, 0f));
        var teleMarker2 = new AssetMRKR("TELE_MK_02", new SharpDX.Vector3(200f, 2f, 0f));
        var tele1 = new DynaGObjectTeleport("TELE_BOX_01", teleMarker1.assetID) { PositionX = 100f };
        var tele2 = new DynaGObjectTeleport("TELE_BOX_02", teleMarker2.assetID) { PositionX = 200f };

        WriteSyntheticHip(
            sourcePath,
            GameVersion.BFBB,
            Platform.GameCube,
            [pickup1, pickup2, volumeGroup, bubbleBuddy, busStop, teleMarker1, teleMarker2, tele1, tele2]);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 99);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Pickups = true;
        settings.PlayerCharacters = true;
        settings.openTeleportBoxes = true;
        settings.Markers = false;
        settings.Pointers = true; // triggers ShufflePositionAssets with teleBox
        settings.Teleport_Box_Positions = true;

        Assert.True(archive.Randomize(settings));
        Assert.True(archive.RandomizePlayerOnSpawn());

        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
        var assets = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();

        // SetTaskDynasForVil synced TaskWidgetSecondId to TaskWidgetPrimeId on BUBBLEBUDDY_NPC_01.
        var savedVil = assets.OfType<VillainAsset>().Single(v => v.Id.Value == bubbleBuddy.assetID);
        Assert.Equal(savedVil.TaskWidgetPrimeId, savedVil.TaskWidgetSecondId);

        // OpenTeleportBoxes created IP_TELEBOX_01 dispatcher with OpenTeleportBox links.
        var teleDisp = assets.OfType<DispatcherAsset>().Single(d => d.Id.Value == BKDRHash.Calculate("IP_TELEBOX_01"));
        Assert.Equal(2, teleDisp.Links.Count);
        Assert.All(teleDisp.Links, l => Assert.Equal((short)BFBBEvent.OpenTBox, l.DestinationEvent));

        // RandomizePlayerOnSpawn created IP_RANDO_PLAYER_GRUP_01 with 3 timers.
        var playerGroup = assets.OfType<GroupAsset>().Single(g => g.Id.Value == BKDRHash.Calculate("IP_RANDO_PLAYER_GRUP_01"));
        Assert.Equal(GroupAsset.EventMode.Random, playerGroup.GroupFlags);
        Assert.Equal(3, playerGroup.Items.Count);

        // RemoveFromVolume clears pickup IDs from volume groups on TSSM/Incredibles.
        var tssmVolPath = Path.Combine(tempRoot, "am01_vol.hip");
        var tssmVolOut = Path.Combine(tempRoot, "am01_vol_out.hip");
        var tssmPickup1 = new AssetPKUP("TSSM_PKUP_01", GameVersion.TSSM, new SharpDX.Vector3(1f, 2f, 3f), AssetTemplate.Manliness_Red);
        var tssmPickup2 = new AssetPKUP("TSSM_PKUP_02", GameVersion.TSSM, new SharpDX.Vector3(4f, 5f, 6f), AssetTemplate.Manliness_Blue);
        var tssmVolumeGroup = CreateRawAssetFromEvilHop(
            new GroupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TEST_VOLUME_GRUP")),
                Name = "TEST_VOLUME_GRUP",
                Items = { new EvilHop.Common.AssetId(tssmPickup1.assetID), new EvilHop.Common.AssetId(tssmPickup2.assetID) }
            },
            GameVersion.TSSM,
            Platform.GameCube,
            AssetType.Group);
        WriteSyntheticHip(tssmVolPath, GameVersion.TSSM, Platform.GameCube, [tssmPickup1, tssmPickup2, tssmVolumeGroup]);
        var tssmVolArchive = OpenRandomizable(tssmVolPath, GameVersion.TSSM, Platform.GameCube, 100);
        var tssmVolSettings = new RandomizerSettings();
        tssmVolSettings.SetAllFalse();
        tssmVolSettings.Pickups = true;
        Assert.True(tssmVolArchive.Randomize(tssmVolSettings));
        tssmVolArchive.Save(tssmVolOut);
        using var tssmVolFs = File.OpenRead(tssmVolOut);
        var tssmEvil = EvilArchive.Load(tssmVolFs, Serializer.Create(GameVersion.TSSM, Platform.GameCube));
        var savedTssmVolume = tssmEvil.ReadAssets().Layers.SelectMany(l => l.Assets).OfType<GroupAsset>().Single(g => g.Id.Value == tssmVolumeGroup.assetID);
        Assert.Empty(savedTssmVolume.Items);
    }

    [Fact]
    public void Wave2_Bfbb_ShuffleVilTypes_KillKids_CreateKids_GetEnemyTypes_RoundTrip()
    {
        var sourcePath = Path.Combine(tempRoot, "bc01.hip");
        var outputPath = Path.Combine(tempRoot, "bc01_out.hip");

        var arf = new AssetVIL("ARF_NPC_01", new SharpDX.Vector3(10f, 2f, 3f), AssetTemplate.Arf, 0u)
        {
            NpcType_BFBB = NpcType_BFBB.robot_arf_bind,
            Model = "robot_arf_bind.MINF"
        };
        var dog1 = new AssetVIL("ARFDOG_NPC_01", new SharpDX.Vector3(10f, 2f, 3f), AssetTemplate.ArfDog, 0u);
        var dog2 = new AssetVIL("ARFDOG_NPC_010", new SharpDX.Vector3(10f, 2f, 3f), AssetTemplate.ArfDog, 0u);
        var dog3 = new AssetVIL("ARFDOG_NPC_011", new SharpDX.Vector3(10f, 2f, 3f), AssetTemplate.ArfDog, 0u);
        arf.Links =
        [
            new IndustrialPark.Assets.Link(GameVersion.BFBB)
            {
                EventReceiveBFBB = BFBBEvent.SceneBegin,
                EventSendBFBB = BFBBEvent.ConnectToChild,
                TargetAsset = dog1.assetID
            }
        ];

        var fodder = new AssetVIL("FODDER_NPC_01", new SharpDX.Vector3(20f, 2f, 3f), AssetTemplate.Fodder, 0u)
        {
            NpcType_BFBB = NpcType_BFBB.robot_0a_fodder_bind,
            Model = "robot_0a_fodder_bind.MINF"
        };

        // Pre-populate MINF markers so ImportNpcFile does not require external EditorFiles.
        var arfMinf = WaveATestFixtures.CreateSyntheticMinf("robot_arf_bind.MINF");
        var fodderMinf = WaveATestFixtures.CreateSyntheticMinf("robot_0a_fodder_bind.MINF");
        // Intentionally leave ham_bind.MINF absent to test GetEnemyTypes().
        var hammer = new AssetVIL("HAM_NPC_01", new SharpDX.Vector3(30f, 2f, 3f), AssetTemplate.Hammer, 0u)
        {
            NpcType_BFBB = NpcType_BFBB.ham_bind,
            Model = "ham_bind.MINF"
        };

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [arf, dog1, dog2, dog3, fodder, hammer, arfMinf, fodderMinf]);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 123);

        // GetEnemyTypes finds hammer since ham_bind.MINF is not in archive.
        var missingTypes = archive.GetEnemyTypes();
        Assert.Contains(NpcType_BFBB.ham_bind, missingTypes);
        Assert.DoesNotContain(NpcType_BFBB.robot_0a_fodder_bind, missingTypes);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Enemy_Types = true;
        settings.Enemies_Allow_Any_Type = true;
        settings.EnemyProbabilities.Fodder = 0;
        settings.EnemyProbabilities.Hammer = -1;
        settings.EnemyProbabilities.Tartar = -1;
        settings.EnemyProbabilities.GLove = -1;
        settings.EnemyProbabilities.Chuck = -1;
        settings.EnemyProbabilities.Monsoon = -1;
        settings.EnemyProbabilities.Sleepytime = -1;
        settings.EnemyProbabilities.Arf = 1;
        settings.EnemyProbabilities.Tubelets = -1;
        settings.EnemyProbabilities.Slick = -1;
        settings.EnemyProbabilities.BombBot = -1;
        settings.EnemyProbabilities.BzztBot = -1;
        settings.EnemyProbabilities.ChompBot = -1;

        Assert.True(archive.Randomize(settings));
        archive.Save(outputPath);

        // Old arf dogs were killed by KillKids; new dogs were created by CreateKids.
        Assert.False(archive.ContainsAsset(dog1.assetID));

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
        var vils = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).OfType<VillainAsset>().ToList();
        Assert.Equal(3, vils.Count(v => v.Name.StartsWith("FODDER_NPC_01_DOG", StringComparison.Ordinal)));
        var savedFodder = vils.Single(v => v.Id.Value == fodder.assetID);
        Assert.Equal((uint)NpcType_BFBB.robot_arf_bind, savedFodder.NpcModelId.Value);
        Assert.Contains(savedFodder.Links, l => l.DestinationEvent == (short)BFBBEvent.ConnectToChild);
    }

    [Fact]
    public void Wave2_Cutscenes_FixTreedome_FinalBossCutscenes_Playlist_RoundTrip()
    {
        // 1. BFBB hb01: FixTreedome + RandomizePlaylist + RandomizePlaylistLocal
        var hb01Path = Path.Combine(tempRoot, "hb01.hip");
        var hb01Out = Path.Combine(tempRoot, "hb01_out.hip");
        var talkboxModel = new TalkBoxDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EXIT_TALKBOX_HB05")),
            Name = "EXIT_TALKBOX_HB05",
        };
        talkboxModel.Links.Add(new EvilHop.Assets.Link
        {
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Run,
            DestinationAssetId = new EvilHop.Common.AssetId(0x12345678u),
        });
        var talkbox = CreateRawAssetFromEvilHop(talkboxModel, GameVersion.BFBB, Platform.GameCube, AssetType.Dynamic);
        var exitText = CreateRawAssetFromEvilHop(
            new TextAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("exit_hb05_text")),
                Name = "exit_hb05_text",
                Text = "Enter Treedome?"
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Text);
        var musicDisp = CreateRawAssetFromEvilHop(
            new DispatcherAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("MUSIC_DISP")),
                Name = "MUSIC_DISP",
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dispatcher);
        var musicCaller = new AssetTRIG("MUSIC_CALLER", new SharpDX.Vector3(0f, 0f, 0f), AssetTemplate.Box_Trigger)
        {
            Links =
            [
                new IndustrialPark.Assets.Link(GameVersion.BFBB)
                {
                    EventReceiveBFBB = BFBBEvent.EnterPlayer,
                    EventSendBFBB = BFBBEvent.PlayMusic,
                    TargetAsset = musicDisp.assetID
                }
            ]
        };

        WriteSyntheticHip(hb01Path, GameVersion.BFBB, Platform.GameCube, [talkbox, exitText, musicDisp, musicCaller]);
        var hb01 = OpenRandomizable(hb01Path, GameVersion.BFBB, Platform.GameCube, 5);

        Assert.True(hb01.FixTreedome());
        Assert.True(hb01.RandomizePlaylist());
        Assert.True(hb01.RandomizePlaylistLocal());
        hb01.Save(hb01Out);

        using (var fs = File.OpenRead(hb01Out))
        {
            var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
            var assets = evil.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();
            var savedText = assets.OfType<TextAsset>().Single(t => t.Id.Value == exitText.assetID);
            Assert.Contains("forbidden", savedText.Text);
            var savedTalk = assets.OfType<TalkBoxDynamicAsset>().Single(t => t.Id.Value == talkbox.assetID);
            Assert.Empty(savedTalk.Links);
            var savedCaller = assets.OfType<TriggerAsset>().Single(t => t.Id.Value == musicCaller.assetID);
            Assert.Equal((short)BFBBEvent.Run, savedCaller.Links[0].DestinationEvent);
            Assert.Equal(BKDRHash.Calculate("IP_RANDO_GROUP_01"), savedCaller.Links[0].DestinationAssetId.Value);
            var musicGroup = assets.OfType<GroupAsset>().Single(g => g.Id.Value == BKDRHash.Calculate("IP_RANDO_GROUP_01"));
            Assert.Equal(15, musicGroup.Items.Count);
        }

        // 2. BFBB b302: KillFinalBossCutscenes
        var b302Path = Path.Combine(tempRoot, "b302.hip");
        var bossOpen = CreateRawAssetFromEvilHop(
            new DispatcherAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BOSS3_OPEN_DISP")),
                Name = "BOSS3_OPEN_DISP",
                IsEnabled = true,
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dispatcher);
        var bossNpc = new AssetVIL("BOSS_NPC", new SharpDX.Vector3(0f, 0f, 0f), AssetTemplate.Fodder, 0u)
        {
            Links =
            [
                new IndustrialPark.Assets.Link(GameVersion.BFBB)
                {
                    EventReceiveBFBB = BFBBEvent.Death,
                    EventSendBFBB = BFBBEvent.Preload,
                    TargetAsset = BKDRHash.Calculate("BOSS3_TRANSITION_CSNMANAGER")
                }
            ]
        };
        var transCutEvil = new CutsceneManagerAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BOSS3_TRANSITION_CSNMANAGER")),
            Name = "BOSS3_TRANSITION_CSNMANAGER"
        };
        transCutEvil.Links.Add(new EvilHop.Assets.Link
        {
            SourceEvent = (short)BFBBEvent.Done,
            DestinationEvent = (short)BFBBEvent.Visible,
            DestinationAssetId = new EvilHop.Common.AssetId(bossOpen.assetID)
        });
        var transCut = CreateRawAssetFromEvilHop(
            transCutEvil,
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.CutsceneManager);
        WriteSyntheticHip(b302Path, GameVersion.BFBB, Platform.GameCube, [bossOpen, bossNpc, transCut]);
        var b302 = OpenRandomizable(b302Path, GameVersion.BFBB, Platform.GameCube, 6);
        Assert.True(b302.KillFinalBossCutscenes());
        var bossOpenHost = b302.GetAssetHost(bossOpen.assetID);
        Assert.True(bossOpenHost.TryGetEvilHopAsset<DispatcherAsset>(out var evilBossOpen));
        Assert.False(evilBossOpen.IsEnabled);

        // 3. TSSM b101: DisableCutscenesMovie
        var b101Path = Path.Combine(tempRoot, "b101.hip");
        var b101Out = Path.Combine(tempRoot, "b101_out.hip");
        var autoDispModel = new DispatcherAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("AUTOSAVE_DONE_DISP")),
            Name = "AUTOSAVE_DONE_DISP",
        };
        autoDispModel.Links.Add(new EvilHop.Assets.Link
        {
            SourceEvent = (short)TSSMEvent.SceneBegin,
            DestinationEvent = (short)TSSMEvent.Visible,
            DestinationAssetId = new EvilHop.Common.AssetId(0x11111111u),
        });
        var autoDisp = CreateRawAssetFromEvilHop(autoDispModel, GameVersion.TSSM, Platform.GameCube, AssetType.Dispatcher);
        var deathScriptModel = new ScriptAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BOSS_DEATH_HAVE_TOKEN_SCRIPT")),
            Name = "BOSS_DEATH_HAVE_TOKEN_SCRIPT",
        };
        deathScriptModel.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 1.0f,
            ParamEvent = (uint)TSSMEvent.Visible,
            WidgetId = new EvilHop.Common.AssetId(0x22222222u),
        });
        var deathScript = CreateRawAssetFromEvilHop(deathScriptModel, GameVersion.TSSM, Platform.GameCube, AssetType.Script);
        WriteSyntheticHip(b101Path, GameVersion.TSSM, Platform.GameCube, [autoDisp, deathScript]);
        var b101 = OpenRandomizable(b101Path, GameVersion.TSSM, Platform.GameCube, 7);
        var cutSettings = new RandomizerSettings();
        cutSettings.SetAllFalse();
        cutSettings.disableCutscenes = true;
        Assert.True(b101.Randomize(cutSettings));
        b101.Save(b101Out);

        using (var fs = File.OpenRead(b101Out))
        {
            var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.TSSM, Platform.GameCube));
            var assets = evil.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();
            var savedScript = assets.OfType<ScriptAsset>().Single(s => s.Id.Value == deathScript.assetID);
            Assert.Equal((uint)TSSMEvent.Run, savedScript.Events[0].ParamEvent);
            Assert.Equal(BKDRHash.Calculate("FRENCH_NARR2PORTAL_SCRIPT"), savedScript.Events[0].WidgetId.Value);
        }
    }

    [Fact]
    public void Wave2_Bfbb_SpatulaGates_And_ShinyGates_RoundTrip()
    {
        // 1. hb08 Spatula Gate (with fixed spatReqChum so deterministic)
        var hb08Path = Path.Combine(tempRoot, "hb08.hip");
        var hb08Out = Path.Combine(tempRoot, "hb08_out.hip");
        var tollCond = CreateRawAssetFromEvilHop(
            new ConditionalAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TOLL_DOOR_CONDITIONAL_01")),
                Name = "TOLL_DOOR_CONDITIONAL_01",
                EvaluationAmount = 74,
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Conditional);
        var num5 = new AssetPLAT("NUMBER_5_MECH_01", new SharpDX.Vector3(0f, 0f, 0f), AssetTemplate.Platform);
        var num7 = new AssetPLAT("NUMBER_7_MECH_01", new SharpDX.Vector3(1f, 0f, 0f), AssetTemplate.Platform);
        var denialText = CreateRawAssetFromEvilHop(
            new TextAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("exit_b301_denial_text")),
                Name = "exit_b301_denial_text",
                Text = "Need 75 spatulas!"
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Text);
        var descText = CreateRawAssetFromEvilHop(
            new TextAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("exit_b301_description_text")),
                Name = "exit_b301_description_text",
                Text = "Requires 75 spatulas."
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Text);

        WriteSyntheticHip(hb08Path, GameVersion.BFBB, Platform.GameCube, [tollCond, num5, num7, denialText, descText]);
        var hb08 = OpenRandomizable(hb08Path, GameVersion.BFBB, Platform.GameCube, 1);
        var spatSettings = new RandomizerSettings();
        spatSettings.SetAllFalse();
        spatSettings.Spatula_Gates = true;
        spatSettings.spatReqChum = 42;
        // Provide empty numbers.hip in tempRoot so ImportNumbers() succeeds without external files.
        CreateEmptyEditorHip(GameVersion.BFBB, Platform.GameCube, "Utility", "numbers.hip");

        Assert.True(hb08.Randomize(spatSettings));
        hb08.Save(hb08Out);

        using (var fs = File.OpenRead(hb08Out))
        {
            var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
            var assets = evil.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();
            Assert.Equal(41u, assets.OfType<ConditionalAsset>().Single(c => c.Id.Value == tollCond.assetID).EvaluationAmount);
            Assert.Equal(BKDRHash.Calculate("number_2"), assets.OfType<PlatformAsset>().Single(p => p.Id.Value == num5.assetID).Physical.ModelId.Value);
            Assert.Equal(BKDRHash.Calculate("number_4"), assets.OfType<PlatformAsset>().Single(p => p.Id.Value == num7.assetID).Physical.ModelId.Value);
            Assert.Equal("Need 42 spatulas!", assets.OfType<TextAsset>().Single(t => t.Id.Value == denialText.assetID).Text);
        }

        // 2. hb02 Shiny Gates
        var hb02Path = Path.Combine(tempRoot, "hb02.hip");
        var hb02Out = Path.Combine(tempRoot, "hb02_out.hip");
        var soCondModel = new ConditionalAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SOGATE_COND_01")),
            Name = "SOGATE_COND_01",
            EvaluationAmount = 50,
        };
        var soLink = new EvilHop.Assets.Link
        {
            SourceEvent = (short)BFBBEvent.True,
            DestinationEvent = (short)BFBBEvent.GiveShinyObjects,
            DestinationAssetId = new EvilHop.Common.AssetId(BKDRHash.Calculate("SPONGEBOB")),
            Params = [new FloatParameter(-50f), new FloatParameter(0f), new FloatParameter(0f), new FloatParameter(0f)],
        };
        soCondModel.Links.Add(soLink);
        var soCond = CreateRawAssetFromEvilHop(soCondModel, GameVersion.BFBB, Platform.GameCube, AssetType.Conditional);
        var mech4 = new AssetPLAT("SHINY_OBJ_MECH_04", new SharpDX.Vector3(0f, 0f, 0f), AssetTemplate.Platform);
        var mech3 = new AssetPLAT("SHINY_OBJ_MECH_03", new SharpDX.Vector3(1f, 0f, 0f), AssetTemplate.Platform);
        var gateText = CreateRawAssetFromEvilHop(
            new TextAsset
            {
                Id = new EvilHop.Common.AssetId(0xB5FF7865u),
                Name = "SHINY_TEXT",
                Text = "Pay 50 shiny objects."
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Text);

        WriteSyntheticHip(hb02Path, GameVersion.BFBB, Platform.GameCube, [soCond, mech4, mech3, gateText]);
        var hb02 = OpenRandomizable(hb02Path, GameVersion.BFBB, Platform.GameCube, 2);
        var shinySettings = new RandomizerSettings();
        shinySettings.SetAllFalse();
        shinySettings.Shiny_Object_Gates = true;
        shinySettings.shinyReqMin = 2.0f;
        shinySettings.shinyReqMax = 2.0f;

        Assert.True(hb02.Randomize(shinySettings));
        hb02.Save(hb02Out);

        using (var fs = File.OpenRead(hb02Out))
        {
            var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
            var assets = evil.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();
            var savedCond = assets.OfType<ConditionalAsset>().Single(c => c.Id.Value == soCond.assetID);
            Assert.Equal(100u, savedCond.EvaluationAmount);
            var savedParam0 = savedCond.Links[0].Params[0];
            float paramValue = savedParam0 switch
            {
                FloatParameter fp => fp.Value,
                RawParameter rp => BitConverter.ToSingle(BitConverter.IsLittleEndian ? rp.Bytes.Reverse().ToArray() : rp.Bytes.ToArray(), 0),
                _ => throw new Xunit.Sdk.XunitException($"Unexpected parameter type: {savedParam0.GetType().Name}")
            };
            Assert.Equal(-100f, paramValue, 3);
            Assert.Equal("Pay 100 shiny objects.", assets.OfType<TextAsset>().Single(t => t.Id.Value == 0xB5FF7865u).Text);
        }
    }

    [Fact]
    public void Wave2_N100F_PickEntries_PowerupLevels_LevelFixes_And_WarpGates_RoundTrip()
    {
        // 1. h001: GetPickEntries + UnlockGroundskeeper + RandomizePowerupLevels (token replacement)
        var h001Path = Path.Combine(tempRoot, "h001.hip");
        var h001Out = Path.Combine(tempRoot, "h001_out.hip");

        var pickTableEvil = new PickupTableAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SCOOBY_PICK")),
            Name = "SCOOBY_PICK"
        };
        pickTableEvil.Entries.Add(new PickupTableAsset.Entry
        {
            PickupHash = (uint)PickupReference.TokenGhost,
            ModelId = new EvilHop.Common.AssetId(BKDRHash.Calculate("token_ghost_modl"))
        });
        var pickTable = CreateRawAssetFromEvilHop(
            pickTableEvil,
            GameVersion.N100F,
            Platform.GameCube,
            AssetType.PickupTable);
        var shovel = new AssetPKUP("SHOVEL", GameVersion.N100F, new SharpDX.Vector3(1f, 2f, 3f), AssetTemplate.Null)
        {
            PickReferenceID = (uint)PickupReference.Shovel
        };
        var checkShovelCond = CreateRawAssetFromEvilHop(
            new ConditionalAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("CHECK SHOVEL CONDITIONAL")),
                Name = "CHECK SHOVEL CONDITIONAL",
            },
            GameVersion.N100F,
            Platform.GameCube,
            AssetType.Conditional);

        WriteSyntheticHip(h001Path, GameVersion.N100F, Platform.GameCube, [pickTable, shovel, checkShovelCond]);
        var h001 = OpenRandomizable(h001Path, GameVersion.N100F, Platform.GameCube, 10);

        var pickEntries = new Dictionary<uint, uint>();
        h001.GetPickEntries(pickEntries);
        Assert.Equal(BKDRHash.Calculate("token_ghost_modl"), pickEntries[(uint)PickupReference.TokenGhost]);

        Assert.True(h001.UnlockGroundskeeper());

        var tokenModel = new AssetMODL("token_ghost_modl", [0x00, 0x00, 0x00, 0x00]);
        var tokenModelHost = AssetHost.FromLegacy(tokenModel, Platform.GameCube, tokenModel.alignment);
        var tokens = new Dictionary<uint, List<AssetHost>>
        {
            [tokenModel.assetID] = [tokenModelHost]
        };
        var powerupsFrom = new HashSet<PickupReference> { PickupReference.Shovel };
        var powerupsTo = new List<uint> { (uint)PickupReference.TokenGhost };

        Assert.True(h001.RandomizePowerupLevels(powerupsFrom, powerupsTo, false, tokens, pickEntries));
        h001.Save(h001Out);

        using (var fs = File.OpenRead(h001Out))
        {
            var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.N100F, Platform.GameCube));
            var assets = evil.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();
            var savedShovel = assets.OfType<PickupAsset>().Single(p => p.Id.Value == shovel.assetID);
            Assert.Equal((uint)PickupReference.TokenGhost, savedShovel.PickupHash);
            Assert.Contains(savedShovel.Links, l => l.DestinationAssetId.Value == 0x1F21DCB5u);
        }

        // 2. w020: Wreck1_Softlock
        var w020Path = Path.Combine(tempRoot, "w020.hip");
        var scooby = new AssetPLYR("SCOOBY", new SharpDX.Vector3(0f, 0f, 0f), GameVersion.N100F);
        var fromLighthouse = new AssetMRKR("FROMLIGHTHOUSE", new SharpDX.Vector3(11f, 22f, 33f));
        WriteSyntheticHip(w020Path, GameVersion.N100F, Platform.GameCube, [scooby, fromLighthouse]);
        var w020 = OpenRandomizable(w020Path, GameVersion.N100F, Platform.GameCube, 20);
        Assert.True(w020.Wreck1_Softlock());
        Assert.True(w020.GetAssetHost(scooby.assetID).TryGetEvilHopAsset<PlayerAsset>(out var evilScooby));
        Assert.Equal(new Vector3(11f, 22f, 33f), evilScooby.Position);

        // 3. w023: Aghast1_PlungersOnDeck
        var w023Path = Path.Combine(tempRoot, "w023.hip");
        var deckSurf = CreateRawAssetFromEvilHop(
            new SurfaceAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("DECK_OF_SHIP")),
                Name = "DECK_OF_SHIP"
            },
            GameVersion.N100F,
            Platform.GameCube,
            AssetType.Surface);
        WriteSyntheticHip(w023Path, GameVersion.N100F, Platform.GameCube, [deckSurf]);
        var w023 = OpenRandomizable(w023Path, GameVersion.N100F, Platform.GameCube, 23);
        Assert.True(w023.Aghast1_PlungersOnDeck());
        Assert.True(w023.GetAssetHost(deckSurf.assetID).TryGetEvilHopAsset<SurfaceAsset>(out var evilDeck));
        Assert.Equal(3u, (uint)evilDeck.PhysFlags);

        // 4. e001: Hedge1_UnlockGate
        var e001Path = Path.Combine(tempRoot, "e001.hip");
        var hedgeTrig = new AssetTRIG("HEDGE_TRIG", new SharpDX.Vector3(0f, 0f, 0f), AssetTemplate.Box_Trigger)
        {
            assetID = 0xC91CA497,
            EnabledOnStart = false
        };
        WriteSyntheticHip(e001Path, GameVersion.N100F, Platform.GameCube, [hedgeTrig]);
        var e001 = OpenRandomizable(e001Path, GameVersion.N100F, Platform.GameCube, 24);
        Assert.True(e001.Hedge1_UnlockGate());
        Assert.True(e001.GetAssetHost(0xC91CA497).TryGetEvilHopAsset<TriggerAsset>(out var evilTrig));
        Assert.True(evilTrig.IsEnabled);

        // 5. w028: AddWarpGateToRedbeard
        CreateEmptyEditorHip(GameVersion.N100F, Platform.GameCube, "Pickups", "warp_gate.hip");
        var w028Path = Path.Combine(tempRoot, "w028.hip");
        var w028Out = Path.Combine(tempRoot, "w028_out.hip");
        WriteSyntheticHip(w028Path, GameVersion.N100F, Platform.GameCube, [CreateRawAssetFromEvilHop(
            new DispatcherAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("DUMMY")),
                Name = "DUMMY",
            },
            GameVersion.N100F,
            Platform.GameCube,
            AssetType.Dispatcher)]);
        var w028 = OpenRandomizable(w028Path, GameVersion.N100F, Platform.GameCube, 28);
        w028.AddWarpGateToRedbeard();
        w028.Save(w028Out);

        using (var fs = File.OpenRead(w028Out))
        {
            var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.N100F, Platform.GameCube));
            var assets = evil.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();
            Assert.Contains(assets.OfType<ConditionalAsset>(), c => c.Id.Value == BKDRHash.Calculate("NoHelmetCond_01"));
            Assert.Contains(assets.OfType<ConditionalAsset>(), c => c.Id.Value == BKDRHash.Calculate("NoSmashCond_01"));
            var warpGate = Assert.Single(assets.OfType<PickupAsset>());
            Assert.Equal(EntityFlags.None, warpGate.EntityFlags);
        }
    }

    private static AssetGeneric CreateRawAssetFromEvilHop(
        EvilHop.Assets.Asset evilAsset,
        GameVersion game,
        Platform platform,
        AssetType assetType)
    {
        byte[] data = AssetCodec.Write(evilAsset, Serializer.Create(game, platform).Profile);
        return new AssetGeneric(evilAsset.Name, assetType, data) { assetID = evilAsset.Id.Value };
    }

    private void CreateEmptyEditorHip(GameVersion game, Platform platform, string folderName, string fileName)
    {
        var gameFolder = RandomizerHelper.EditorFilesGameFolderName(game);
        var platformFolder = RandomizerHelper.EditorFilesPlatformFolderName(platform);
        var dir = Path.Combine(tempRoot, gameFolder, platformFolder, folderName);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        WriteSyntheticHip(path, game, platform, []);
    }

    private RandomizableArchive OpenRandomizable(string path, GameVersion game, Platform platform, int seed)
    {
        return RandomizableArchive.Open(
            path,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            },
            new Random(seed),
            tempRoot);
    }

    private static void WriteSyntheticHip(
        string outputPath,
        GameVersion game,
        Platform platform,
        IReadOnlyList<IndustrialPark.Assets.Asset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath));

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var records = new List<AssetRecord>(assets.Count);
        foreach (var asset in assets)
        {
            asset.SetGame(game);
            records.Add(AssetService.BuildAssetRecord(asset, platform));
        }

        var layers = LayerService.BuildLayers(assets, game).Select(l => l.ToLayerEntry()).ToList();
        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = []
        };

        var container = new ArchiveContainer(game, platform, package, records, layers, hipb);
        new EvilHopContainerAdapter().Save(container, outputPath, includeHipb: true);
    }
}
