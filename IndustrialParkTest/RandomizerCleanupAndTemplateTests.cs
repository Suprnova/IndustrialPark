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
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class RandomizerCleanupAndTemplateTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_cleanup_{Guid.NewGuid():N}");

    public RandomizerCleanupAndTemplateTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void PlaceTemplateHost_AllNineTemplates_EvilHopNative_MatchesLegacyDefaults_And_RoundTrips()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_templates.hip");
        var outputPath = Path.Combine(tempRoot, "bb01_templates_out.hip");

        var seedAsset = CreateRawAssetFromEvilHop(
            new DispatcherAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SEED_DPAT")),
                Name = "SEED_DPAT",
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dispatcher);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [seedAsset]);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 1234);

        var templates = new (AssetTemplate Template, string BaseName, Vector3 Position, AssetType ExpectedType)[]
        {
            (AssetTemplate.Dispatcher, "IP_RANDO_DISP", Vector3.Zero, AssetType.Dispatcher),
            (AssetTemplate.Group, "IP_RANDO_GRUP", Vector3.Zero, AssetType.Group),
            (AssetTemplate.Timer, "IP_RANDO_TIMR", Vector3.Zero, AssetType.Timer),
            (AssetTemplate.Conditional, "IP_RANDO_COND", Vector3.Zero, AssetType.Conditional),
            (AssetTemplate.Platform, "IP_RANDO_PLAT", new Vector3(1f, 2f, 3f), AssetType.Platform),
            (AssetTemplate.Spatula, "IP_RANDO_SPAT", new Vector3(4f, 5f, 6f), AssetType.Pickup),
            (AssetTemplate.Warp_Gate, "IP_RANDO_WARP", new Vector3(7f, 8f, 9f), AssetType.Pickup),
            (AssetTemplate.ArfDog, "IP_RANDO_DOG", new Vector3(10f, 11f, 12f), AssetType.Villain),
            (AssetTemplate.TubeletSlave, "IP_RANDO_SLAVE", new Vector3(13f, 14f, 15f), AssetType.Villain),
        };

        uint savedTemplateModel = AssetFactoryService.TemplateModelAssetID;
        try
        {
            AssetFactoryService.TemplateModelAssetID = 0;

            var placedIds = new List<uint>();
            foreach (var (template, baseName, position, expectedType) in templates)
            {
                var host = archive.PlaceTemplateHost(template, baseName, position);
                Assert.NotNull(host);
                Assert.True(host.IsEvilHopBacked);
                Assert.Equal(SupportState.Typed, host.SupportState);
                Assert.Equal(expectedType, host.AssetType);
                Assert.Equal($"{baseName}_01", host.AssetName);
                Assert.Equal(
                    AssetService.AssetFlagsFromAssetType(expectedType, GameVersion.BFBB, Platform.GameCube),
                    host.Flags);
                placedIds.Add(host.AssetID);

                // Verify unique name suffix increments on second placement.
                var secondHost = archive.PlaceTemplateHost(template, baseName, position);
                Assert.Equal($"{baseName}_02", secondHost.AssetName);
                Assert.NotEqual(host.AssetID, secondHost.AssetID);

                // Compare serialized bytes against AssetFactory.GenerateTemplateHosts.
                var factoryHost = Assert.Single(AssetFactory.GenerateTemplateHosts(
                    GameVersion.BFBB,
                    Platform.GameCube,
                    _ => false,
                    template,
                    host.AssetName,
                    new SharpVector3(position.X, position.Y, position.Z),
                    ignoreNumber: true));
                var factoryRecord = factoryHost.ToAssetRecord();

                Assert.Equal(factoryHost.AssetID, host.AssetID);
                Assert.Equal(factoryHost.Flags, host.Flags);

                var evilRecord = host.ToAssetRecord();
                Assert.Equal(factoryRecord.Data, evilRecord.Data);
            }

            // Spot-check key template fields directly on EvilHop assets.
            var timerHost = archive.GetAssetHost(BKDRHash.Calculate("IP_RANDO_TIMR_01"));
            Assert.True(timerHost.TryGetEvilHopAsset<TimerAsset>(out var timer));
            Assert.Equal(1f, timer.Seconds);

            var platHost = archive.GetAssetHost(BKDRHash.Calculate("IP_RANDO_PLAT_01"));
            Assert.True(platHost.TryGetEvilHopAsset<PlatformAsset>(out var plat));
            Assert.Equal(PlatformType.Mechanism, plat.Physical.PlatformType);
            Assert.Equal(PlatformAsset.Behavior.Solid, plat.Physical.PlatformFlags);
            Assert.IsType<EntityMotion.Mechanism>(plat.Motion);

            var spatHost = archive.GetAssetHost(BKDRHash.Calculate("IP_RANDO_SPAT_01"));
            Assert.True(spatHost.TryGetEvilHopAsset<PickupAsset>(out var spat));
            Assert.Equal(new Vector3(4f, 5.5f, 6f), spat.Position);
            Assert.Equal(0x8BDFE8DDu, spat.PickupHash);
            Assert.Equal((short)4, spat.PickupValue);
            Assert.Equal(PickupAsset.Behavior.EnabledOnStart, spat.Flags);
            Assert.True(spat.IsPersistent);

            var warpHost = archive.GetAssetHost(BKDRHash.Calculate("IP_RANDO_WARP_01"));
            Assert.True(warpHost.TryGetEvilHopAsset<PickupAsset>(out var warp));
            Assert.Equal(new Vector3(7f, 8.5f, 9f), warp.Position);
            Assert.Equal(0xE16EE363u, warp.PickupHash);
            Assert.Equal((short)0, warp.PickupValue);
            Assert.Equal(PickupAsset.Behavior.EnabledOnStart, warp.Flags);
            Assert.True(warp.IsPersistent);

            var dogHost = archive.GetAssetHost(BKDRHash.Calculate("IP_RANDO_DOG_01"));
            Assert.True(dogHost.TryGetEvilHopAsset<VillainAsset>(out var dog));
            Assert.Equal(new AssetId((uint)NpcType_BFBB.robot_arf_dog_bind), dog.NpcModelId);
            Assert.Equal(new AssetId(BKDRHash.Calculate("robot_arf_dog_bind.MINF")), dog.Physical.ModelId);

            var slaveHost = archive.GetAssetHost(BKDRHash.Calculate("IP_RANDO_SLAVE_01"));
            Assert.True(slaveHost.TryGetEvilHopAsset<VillainAsset>(out var slave));
            Assert.Equal(new AssetId((uint)NpcType_BFBB.tubelet_slave_bind), slave.NpcModelId);
            Assert.Equal(new AssetId(BKDRHash.Calculate("tubelet_slave_bind.MINF")), slave.Physical.ModelId);

            // Unsupported template must throw ArgumentOutOfRangeException.
            Assert.Throws<ArgumentOutOfRangeException>(() => archive.PlaceTemplateHost(AssetTemplate.Simple_Object));

            // Archive must save and reload cleanly with all placed templates intact.
            archive.Save(outputPath);
            using var fs = File.OpenRead(outputPath);
            var reloaded = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
            var reloadedIds = reloaded.ReadAssets().Layers.SelectMany(l => l.Assets).Select(a => a.Id.Value).ToHashSet();
            foreach (var id in placedIds)
                Assert.Contains(id, reloadedIds);
        }
        finally
        {
            AssetFactoryService.TemplateModelAssetID = savedTemplateModel;
        }
    }

    [Fact]
    public void PlaceTemplateHost_ScoobyPickup_ClearsEnabledOnStartFlag()
    {
        var sourcePath = Path.Combine(tempRoot, "h001_scooby_pkup.hip");
        WriteSyntheticHip(sourcePath, GameVersion.N100F, Platform.GameCube, [CreateRawAssetFromEvilHop(
            new DispatcherAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SEED_DPAT")),
                Name = "SEED_DPAT",
            },
            GameVersion.N100F,
            Platform.GameCube,
            AssetType.Dispatcher)]);

        var archive = OpenRandomizable(sourcePath, GameVersion.N100F, Platform.GameCube, 42);
        var host = archive.PlaceTemplateHost(AssetTemplate.Warp_Gate, "SCOOBY_WARP", new Vector3(1f, 2f, 3f));

        Assert.True(host.IsEvilHopBacked);
        Assert.True(host.TryGetEvilHopAsset<PickupAsset>(out var pkup));
        Assert.Equal(PickupAsset.Behavior.None, pkup.Flags);
        Assert.Equal(new Vector3(1f, 2.5f, 3f), pkup.Position);
    }

    [Fact]
    public void PreservedUntypedFallbacks_AllSixGameTypePairs_MutateAndRoundTrip()
    {
        // 1 & 2. Incredibles: Pickup, Enemy:SB:Standard, Enemy:SB:SupplyCrate
        {
            var incPath = Path.Combine(tempRoot, "inc_untyped.hip");
            var incOut = Path.Combine(tempRoot, "inc_untyped_out.hip");

            var pkup1 = new AssetPKUP("INC_PKUP_01", GameVersion.Incredibles, new SharpVector3(10f, 20f, 30f), AssetTemplate.Shiny_Red)
            {
                PickReferenceID = 0x11111111,
                PickupValue = 1
            };
            var pkup2 = new AssetPKUP("INC_PKUP_02", GameVersion.Incredibles, new SharpVector3(40f, 50f, 60f), AssetTemplate.Shiny_Yellow)
            {
                PickReferenceID = 0x22222222,
                PickupValue = 2
            };
            var enemy = new DynaEnemyStandard("INC_ENEMY_01", AssetTemplate.Fodder, new SharpVector3(5f, 6f, 7f), 0);
            var crate = new DynaEnemySupplyCrate("INC_CRATE_01", AssetTemplate.Wood_Crate, new SharpVector3(8f, 9f, 10f));

            WriteSyntheticHip(incPath, GameVersion.Incredibles, Platform.GameCube, [pkup1, pkup2, enemy, crate]);
            var archive = OpenRandomizable(incPath, GameVersion.Incredibles, Platform.GameCube, 99);

            Assert.Equal(SupportState.Untyped, archive.GetAssetHost(pkup1.assetID).SupportState);
            Assert.Equal(SupportState.Untyped, archive.GetAssetHost(enemy.assetID).SupportState);
            Assert.Equal(SupportState.Untyped, archive.GetAssetHost(crate.assetID).SupportState);

            var scale = new SharpVector3(2f, 2f, 2f);
            ArchiveModelTransformer.ApplyScale(archive, scale);
            archive.Save(incOut);

            var reloaded = OpenRandomizable(incOut, GameVersion.Incredibles, Platform.GameCube, 99);
            Assert.True(reloaded.GetAssetHost(pkup1.assetID).TryGetLegacyAsset<AssetPKUP>(out var reloadedPkup));
            Assert.Equal(20f, reloadedPkup.PositionX, 3);
            Assert.True(reloaded.GetAssetHost(enemy.assetID).TryGetLegacyAsset<DynaEnemyStandard>(out var reloadedEnemy));
            Assert.Equal(10f, reloadedEnemy.PositionX, 3);
            Assert.True(reloaded.GetAssetHost(crate.assetID).TryGetLegacyAsset<DynaEnemySupplyCrate>(out var reloadedCrate));
            Assert.Equal(16f, reloadedCrate.PositionX, 3);
        }

        // 3, 4, 5. N100F (Scooby): Fly, Boulder, LODTable
        {
            var scoobyPath = Path.Combine(tempRoot, "scooby_untyped.hip");
            var scoobyOut = Path.Combine(tempRoot, "scooby_untyped_out.hip");

            var fly = new AssetFLY("SCOOBY_FLY_01")
            {
                Frames = [new FlyFrame { FrameNumber = 0, CameraPosition = new WireVector(2f, 4f, 6f) }]
            };
            var boul = new AssetBOUL("SCOOBY_BOUL_01", new SharpVector3(3f, 6f, 9f))
            {
                ScaleX = 1f,
                ScaleY = 1f,
                ScaleZ = 1f,
                InnerRadius = 2f,
                OuterRadius = 8f
            };
            var lodt = new AssetLODT("SCOOBY_LODT_01")
            {
                Entries =
                [
                    new EntryLODT(GameVersion.N100F)
                    {
                        BaseModel = 0x12345678,
                        MaxDistance = 40f,
                        LOD1_MinDistance = 10f,
                        LOD2_MinDistance = 20f,
                        LOD3_MinDistance = 30f
                    }
                ]
            };

            WriteSyntheticHip(scoobyPath, GameVersion.N100F, Platform.GameCube, [fly, boul, lodt]);
            var archive = OpenRandomizable(scoobyPath, GameVersion.N100F, Platform.GameCube, 101);

            Assert.Equal(SupportState.Untyped, archive.GetAssetHost(fly.assetID).SupportState);
            Assert.Equal(SupportState.Untyped, archive.GetAssetHost(boul.assetID).SupportState);
            Assert.Equal(SupportState.Untyped, archive.GetAssetHost(lodt.assetID).SupportState);

            var scale = new SharpVector3(2f, 2f, 2f);
            ArchiveModelTransformer.ApplyScale(archive, scale);
            archive.Save(scoobyOut);

            var reloaded = OpenRandomizable(scoobyOut, GameVersion.N100F, Platform.GameCube, 101);
            Assert.True(reloaded.GetAssetHost(fly.assetID).TryGetLegacyAsset<AssetFLY>(out var reloadedFly));
            Assert.Equal(4f, reloadedFly.Frames[0].CameraPosition.X, 3);
            Assert.True(reloaded.GetAssetHost(boul.assetID).TryGetLegacyAsset<AssetBOUL>(out var reloadedBoul));
            Assert.Equal(6f, reloadedBoul.PositionX, 3);
            Assert.Equal(2f, reloadedBoul.ScaleX, 3);
            Assert.True(reloaded.GetAssetHost(lodt.assetID).TryGetLegacyAsset<AssetLODT>(out var reloadedLodt));
            Assert.Equal(80f, reloadedLodt.Entries[0].MaxDistance, 3);
        }

        // 6. TSSM: DestructibleObject (untyped raw preservation after legacy AssetDSTR retirement)
        {
            var tssmPath = Path.Combine(tempRoot, "tssm_untyped.hip");
            var tssmOut = Path.Combine(tempRoot, "tssm_untyped_out.hip");

            var dstr = CreateRawAssetFromEvilHop(
                new DestructibleObjectAsset
                {
                    Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TSSM_DSTR_01")),
                    Name = "TSSM_DSTR_01",
                    Position = new Vector3(5f, 10f, 15f),
                    Scale = Vector3.One,
                },
                GameVersion.BFBB,
                Platform.GameCube,
                AssetType.DestructibleObject);

            WriteSyntheticHip(tssmPath, GameVersion.TSSM, Platform.GameCube, [dstr]);
            var archive = OpenRandomizable(tssmPath, GameVersion.TSSM, Platform.GameCube, 202);

            Assert.Equal(SupportState.Untyped, archive.GetAssetHost(dstr.assetID).SupportState);

            var scale = new SharpVector3(2f, 2f, 2f);
            ArchiveModelTransformer.ApplyScale(archive, scale);
            archive.Save(tssmOut);

            var reloaded = OpenRandomizable(tssmOut, GameVersion.TSSM, Platform.GameCube, 202);
            Assert.True(reloaded.GetAssetHost(dstr.assetID).TryGetLegacyAsset<AssetGeneric>(out var reloadedDstr));
            Assert.Equal(dstr.Data, reloadedDstr.Data);
        }
    }

    [Fact]
    public void RandomizeSounds_PromotesLegacySoundInfo_SupportsGcnV1_GcnV2_Ps2_Xbox_And_NotifiesHost()
    {
        byte[] sndDataA = [0x01, 0x02, 0x03, 0x04];
        byte[] sndDataB = [0x05, 0x06, 0x07, 0x08];
        var sndA = new AssetWithData("SFX_A", AssetType.Sound, sndDataA);
        var sndB = new AssetWithData("SFX_B", AssetType.Sound, sndDataB);
        var sndsA = new AssetWithData("STRM_A", AssetType.StreamingSound, [0x11, 0x12, 0x13, 0x14]);
        var sndsB = new AssetWithData("STRM_B", AssetType.StreamingSound, [0x15, 0x16, 0x17, 0x18]);

        // 1. Legacy AssetSNDI_GCN_V1 promoted to EvilHop SoundInfoAsset
        {
            var gcn1Path = Path.Combine(tempRoot, "snd_fallback_gcn1.hip");
            WriteSyntheticHip(gcn1Path, GameVersion.BFBB, Platform.GameCube, [sndA, sndB, sndsA, sndsB]);
            var archive = OpenRandomizable(gcn1Path, GameVersion.BFBB, Platform.GameCube, 301);
            var sndi = new AssetSNDI_GCN_V1("LEGACY_SNDI_GCN1")
            {
                Entries_SND =
                [
                    new EntrySoundInfo_GCN_V1 { Sound = sndA.assetID, SoundHeader = CreateGcnHeader(22050) },
                    new EntrySoundInfo_GCN_V1 { Sound = sndB.assetID, SoundHeader = CreateGcnHeader(44100) }
                ],
                Entries_SNDS =
                [
                    new EntrySoundInfo_GCN_V1 { Sound = sndsA.assetID, SoundHeader = CreateGcnHeader(32000) },
                    new EntrySoundInfo_GCN_V1 { Sound = sndsB.assetID, SoundHeader = CreateGcnHeader(48000) }
                ]
            };
            sndi.SetGame(GameVersion.BFBB);
            archive.AddNewAssetHost(AssetHost.FromLegacy(sndi, Platform.GameCube), -1);

            Assert.True(archive.RandomizeSounds(mixTypes: false, scoobyBoot: false, limited: false));
            var promotedHost = archive.GetHost(sndi.assetID);
            Assert.True(promotedHost.IsEvilHopBacked);
            Assert.True(promotedHost.TryGetEvilHopAsset<SoundInfoAsset>(out var evilSndi));
            Assert.Equal([sndA.assetID, sndB.assetID], evilSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());

            int notifications = 0;
            promotedHost.AssetPropertyChanged += _ => notifications++;
            archive.CommitAssetHost(promotedHost);
            Assert.Equal(1, notifications);
        }

        // 2. Legacy AssetSNDI_GCN_V2 promoted to EvilHop SoundInfoAsset
        {
            var gcn2Path = Path.Combine(tempRoot, "snd_fallback_gcn2.hip");
            WriteSyntheticHip(gcn2Path, GameVersion.Incredibles, Platform.GameCube, [sndA, sndB, sndsA, sndsB]);
            var archive = OpenRandomizable(gcn2Path, GameVersion.Incredibles, Platform.GameCube, 302);

            static SoundInfoAsset.Sample MakeGcnV2Sample(string name, uint sampleRate)
            {
                var sample = new SoundInfoAsset.Sample
                {
                    Name = name,
                    SampleCount = 16000,
                    LoopStart = 0,
                    LoopEnd = 15999,
                    Mode = SoundInfoAsset.SampleMode.LoopOff | SoundInfoAsset.SampleMode.Mono | SoundInfoAsset.SampleMode.Hardware3D | SoundInfoAsset.SampleMode.GcAdpcm,
                    SampleRate = sampleRate,
                    Volume = 255,
                    Pan = 128,
                    Priority = 255,
                    ChannelCount = 1,
                    MinDistance = 1f,
                    MaxDistance = 1000000f,
                    Data = [0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0x10, 0x20]
                };
                var ch = new SoundInfoAsset.DspChannel { Gain = 0, PredictorScale = 0x10, History1 = 1, History2 = 2 };
                ch.Coefficients.Clear();
                for (int i = 0; i < 16; i++)
                    ch.Coefficients.Add((short)(i * 10));
                sample.DspChannels.Add(ch);
                return sample;
            }

            var seedSndi = new SoundInfoAsset { Id = new AssetId(new AssetID("LEGACY_SNDI_GCN2")), Name = "LEGACY_SNDI_GCN2" };
            var effectBank = new SoundInfoAsset.SoundBank { Version = 196609u, Mode = SoundInfoAsset.BankMode.None, Padding = [] };
            effectBank.Samples.Add(MakeGcnV2Sample("SFX_A", 22050));
            effectBank.Samples.Add(MakeGcnV2Sample("SFX_B", 44100));
            var streamBankA = new SoundInfoAsset.SoundBank { Version = 196609u, Mode = SoundInfoAsset.BankMode.None, Padding = [] };
            streamBankA.Samples.Add(MakeGcnV2Sample("STRM_A", 32000));
            var streamBankB = new SoundInfoAsset.SoundBank { Version = 196609u, Mode = SoundInfoAsset.BankMode.None, Padding = [] };
            streamBankB.Samples.Add(MakeGcnV2Sample("STRM_B", 48000));
            seedSndi.SoundBanks.Add(effectBank);
            seedSndi.SoundBanks.Add(streamBankA);
            seedSndi.SoundBanks.Add(streamBankB);
            seedSndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(sndA.assetID), SoundBankIndex = 0, SampleIndex = 0, Flags = 0 });
            seedSndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(sndB.assetID), SoundBankIndex = 0, SampleIndex = 1, Flags = 0 });
            seedSndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(sndsA.assetID), SoundBankIndex = 1, SampleIndex = 0, Flags = SoundInfoAsset.Sound.Identity.Streaming });
            seedSndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(sndsB.assetID), SoundBankIndex = 2, SampleIndex = 0, Flags = SoundInfoAsset.Sound.Identity.Streaming });

            var record = AssetHost.FromEvilHop(seedSndi, GameVersion.Incredibles, Platform.GameCube).ToAssetRecord();
            using var ms = new MemoryStream(record.Data);
            var sndi = new AssetSNDI_GCN_V2(record, new EvilHop.Primitives.EndianReader(ms, EvilHop.Primitives.Endianness.Big));
            sndi.SetGame(GameVersion.Incredibles);
            archive.AddNewAssetHost(AssetHost.FromLegacy(sndi, Platform.GameCube), -1);

            Assert.True(archive.RandomizeSounds(mixTypes: false, scoobyBoot: false, limited: false));
            var promotedHost = archive.GetHost(sndi.assetID);
            Assert.True(promotedHost.IsEvilHopBacked);
            Assert.True(promotedHost.TryGetEvilHopAsset<SoundInfoAsset>(out var evilSndi));
            var soundSet = evilSndi.Sounds
                .Where(s => (s.Flags & SoundInfoAsset.Sound.Identity.Streaming) == 0)
                .Select(s => s.SoundAssetId.Value)
                .ToHashSet();
            Assert.Equal([sndA.assetID, sndB.assetID], soundSet);

            int notifications = 0;
            promotedHost.AssetPropertyChanged += _ => notifications++;
            archive.CommitAssetHost(promotedHost);
            Assert.Equal(1, notifications);
        }

        // 3. Legacy AssetSNDI_PS2 promoted to EvilHop SoundInfoAsset
        {
            var ps2Path = Path.Combine(tempRoot, "snd_fallback_ps2.hip");
            WriteSyntheticHip(ps2Path, GameVersion.BFBB, Platform.PlayStation2, [sndA, sndB, sndsA, sndsB]);
            var archive = OpenRandomizable(ps2Path, GameVersion.BFBB, Platform.PlayStation2, 303);
            var sndi = new AssetSNDI_PS2("LEGACY_SNDI_PS2")
            {
                Entries_SND =
                [
                    new EntrySoundInfo_PS2 { SoundAssetID = sndA.assetID, SampleRate = 22050 },
                    new EntrySoundInfo_PS2 { SoundAssetID = sndB.assetID, SampleRate = 44100 }
                ],
                Entries_SNDS =
                [
                    new EntrySoundInfo_PS2 { SoundAssetID = sndsA.assetID, SampleRate = 32000 },
                    new EntrySoundInfo_PS2 { SoundAssetID = sndsB.assetID, SampleRate = 48000 }
                ]
            };
            sndi.SetGame(GameVersion.BFBB);
            archive.AddNewAssetHost(AssetHost.FromLegacy(sndi, Platform.PlayStation2), -1);

            Assert.True(archive.RandomizeSounds(mixTypes: false, scoobyBoot: false, limited: false));
            var promotedHost = archive.GetHost(sndi.assetID);
            Assert.True(promotedHost.IsEvilHopBacked);
            Assert.True(promotedHost.TryGetEvilHopAsset<SoundInfoAsset>(out var evilSndi));
            Assert.Equal([sndA.assetID, sndB.assetID], evilSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());

            int notifications = 0;
            promotedHost.AssetPropertyChanged += _ => notifications++;
            archive.CommitAssetHost(promotedHost);
            Assert.Equal(1, notifications);
        }

        // 4. Legacy AssetSNDI_XBOX promoted to EvilHop SoundInfoAsset
        {
            var xboxPath = Path.Combine(tempRoot, "snd_fallback_xbox.hip");
            WriteSyntheticHip(xboxPath, GameVersion.BFBB, Platform.Xbox, [sndA, sndB, sndsA, sndsB]);
            var archive = OpenRandomizable(xboxPath, GameVersion.BFBB, Platform.Xbox, 304);
            var sndi = new AssetSNDI_XBOX("LEGACY_SNDI_XBOX")
            {
                Entries_SND =
                [
                    new EntrySoundInfo_XBOX { Sound = sndA.assetID, nSamplesPerSec = 22050 },
                    new EntrySoundInfo_XBOX { Sound = sndB.assetID, nSamplesPerSec = 44100 }
                ],
                Entries_SNDS =
                [
                    new EntrySoundInfo_XBOX { Sound = sndsA.assetID, nSamplesPerSec = 32000 },
                    new EntrySoundInfo_XBOX { Sound = sndsB.assetID, nSamplesPerSec = 48000 }
                ]
            };
            sndi.SetGame(GameVersion.BFBB);
            archive.AddNewAssetHost(AssetHost.FromLegacy(sndi, Platform.Xbox), -1);

            Assert.True(archive.RandomizeSounds(mixTypes: false, scoobyBoot: false, limited: false));
            var promotedHost = archive.GetHost(sndi.assetID);
            Assert.True(promotedHost.IsEvilHopBacked);
            Assert.True(promotedHost.TryGetEvilHopAsset<SoundInfoAsset>(out var evilSndi));
            Assert.Equal([sndA.assetID, sndB.assetID], evilSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());

            int notifications = 0;
            promotedHost.AssetPropertyChanged += _ => notifications++;
            archive.CommitAssetHost(promotedHost);
            Assert.Equal(1, notifications);
        }
    }

    [Fact]
    public void RandomizeSounds_PlayStation2Mixed_PromotesLegacySndi_PreservesStreamsAndUnaliasesHeaders()
    {
        var effects = new List<AssetWithData>();
        var streams = new List<AssetWithData>();
        var effectEntries = new List<EntrySoundInfo_PS2>();
        var streamEntries = new List<EntrySoundInfo_PS2>();

        for (int i = 0; i < 6; i++)
        {
            var snd = new AssetWithData($"LEGACY_PS2_SND_{i:D2}", AssetType.Sound, [(byte)(0x10 + i), 0xA1, 0x00, 0x00]);
            effects.Add(snd);
            effectEntries.Add(new EntrySoundInfo_PS2
            {
                Version = 0x20,
                SoundAssetID = snd.assetID,
                DataSize = (uint)snd.Data.Length,
                SampleRate = (uint)(22050 + i * 10),
                StreamInterleaveSize = 0,
                StreamInterleaveCount = 0,
                reserved2 = (uint)(10 + i),
                TrackName = $"lsfx_{i:D2}"
            });

            var snds = new AssetWithData($"LEGACY_PS2_SNDS_{i:D2}", AssetType.StreamingSound, [(byte)(0x80 + i), 0xC3, 0x00, 0x00]);
            streams.Add(snds);
            streamEntries.Add(new EntrySoundInfo_PS2
            {
                Version = 0x20,
                SoundAssetID = snds.assetID,
                DataSize = (uint)snds.Data.Length,
                SampleRate = (uint)(48000 + i * 10),
                StreamInterleaveSize = (uint)(0x800 + i * 0x10),
                StreamInterleaveCount = (uint)(2 + i),
                reserved2 = (uint)(100 + i),
                TrackName = $"lstrm_{i:D2}"
            });
        }

        var ps2Path = Path.Combine(tempRoot, "snd_fallback_ps2_mixed.hip");
        WriteSyntheticHip(ps2Path, GameVersion.BFBB, Platform.PlayStation2, [.. effects, .. streams]);

        var archive = OpenRandomizable(ps2Path, GameVersion.BFBB, Platform.PlayStation2, 303);
        var sndi = new AssetSNDI_PS2("LEGACY_SNDI_PS2")
        {
            Entries_SND = effectEntries.ToArray(),
            Entries_SNDS = streamEntries.ToArray()
        };
        sndi.SetGame(GameVersion.BFBB);
        archive.AddNewAssetHost(AssetHost.FromLegacy(sndi, Platform.PlayStation2), -1);

        var originalEffectIds = sndi.Entries_SND.Select(e => (uint)e.SoundAssetID).ToArray();
        var originalStreams = sndi.Entries_SNDS
            .Select(e => (
                SoundAssetID: (uint)e.SoundAssetID,
                e.DataSize,
                e.SampleRate))
            .ToArray();

        Assert.True(archive.RandomizeSounds(mixTypes: true, scoobyBoot: false, limited: false));

        var promotedHost = archive.GetHost(sndi.assetID);
        Assert.True(promotedHost.IsEvilHopBacked);
        Assert.True(promotedHost.TryGetEvilHopAsset<SoundInfoAsset>(out var evilSndi));

        // Effects retain their target SoundAssetIDs and draw at least one stream entry.
        Assert.Equal(originalEffectIds, evilSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Contains(evilSndi.Effects.OfType<SoundInfoAsset.VagHeader>(), e => e.SampleRate >= 48000);

        // Streams retain all original IDs and metadata and share no references with Effects.
        Assert.Equal(originalStreams.Length, evilSndi.Streams.Count);
        for (int i = 0; i < originalStreams.Length; i++)
        {
            var actual = Assert.IsType<SoundInfoAsset.VagHeader>(evilSndi.Streams[i]);
            var expected = originalStreams[i];
            Assert.Equal(expected.SoundAssetID, actual.SoundAssetId.Value);
            Assert.Equal(expected.DataSize, actual.DataSize);
            Assert.Equal(expected.SampleRate, actual.SampleRate);

            foreach (var effect in evilSndi.Effects)
                Assert.False(ReferenceEquals(effect, actual));
        }

        // Saving and reloading produces valid sorted stream lookup tables.
        var outPath = Path.Combine(tempRoot, "snd_fallback_ps2_mixed_out.hip");
        archive.Save(outPath);

        var expectedSortedStreamIds = originalStreams.Select(s => s.SoundAssetID).OrderBy(id => id).ToArray();
        var reloaded = OpenRandomizable(outPath, GameVersion.BFBB, Platform.PlayStation2, 303);
        var reloadedSndiHost = reloaded.Hosts.Single(h => h.AssetType == AssetType.SoundInfo);
        Assert.True(reloadedSndiHost.TryGetEvilHopAsset<SoundInfoAsset>(out var reloadedSndi));
        Assert.Equal(expectedSortedStreamIds, reloadedSndi.Streams.Select(h => h.SoundAssetId.Value).ToArray());
    }

    [Fact]
    public void EntrySoundInfo_PS2_Clone_DeepCopiesFieldsAndHandlesNullOrShortMagic()
    {
        var original = new EntrySoundInfo_PS2
        {
            magic = [(byte)'V', (byte)'A', (byte)'G', (byte)'p'],
            Version = 0x20,
            SoundAssetID = 0x12345678u,
            DataSize = 0x400,
            SampleRate = 48000,
            StreamInterleaveSize = 0x800,
            StreamInterleaveCount = 4,
            reserved2 = 99,
            TrackName = "track_01"
        };

        var cloned = original.Clone();
        Assert.False(ReferenceEquals(original, cloned));
        Assert.False(ReferenceEquals(original.magic, cloned.magic));
        Assert.Equal(original.magic, cloned.magic);
        Assert.Equal(original.Version, cloned.Version);
        Assert.Equal(original.SoundAssetID, cloned.SoundAssetID);
        Assert.Equal(original.DataSize, cloned.DataSize);
        Assert.Equal(original.SampleRate, cloned.SampleRate);
        Assert.Equal(original.StreamInterleaveSize, cloned.StreamInterleaveSize);
        Assert.Equal(original.StreamInterleaveCount, cloned.StreamInterleaveCount);
        Assert.Equal(original.reserved2, cloned.reserved2);
        Assert.Equal(original.TrackName, cloned.TrackName);

        original.magic[0] = (byte)'X';
        original.SoundAssetID = 0xCAFEBABEu;
        original.TrackName = "mutated";
        Assert.Equal((byte)'V', cloned.magic[0]);
        Assert.Equal(0x12345678u, (uint)cloned.SoundAssetID);
        Assert.Equal("track_01", cloned.TrackName);

        var nullMagic = new EntrySoundInfo_PS2 { magic = null, SoundAssetID = 0x11111111u };
        var clonedNullMagic = nullMagic.Clone();
        Assert.Null(clonedNullMagic.magic);
        Assert.Equal(0x11111111u, (uint)clonedNullMagic.SoundAssetID);

        var shortMagic = new EntrySoundInfo_PS2 { magic = [(byte)'V', (byte)'A'], SoundAssetID = 0x22222222u };
        var clonedShortMagic = shortMagic.Clone();
        Assert.False(ReferenceEquals(shortMagic.magic, clonedShortMagic.magic));
        Assert.Equal([(byte)'V', (byte)'A'], clonedShortMagic.magic);
        Assert.Equal(0x22222222u, (uint)clonedShortMagic.SoundAssetID);
    }

    [Fact]
    public void PortInToSkip_HasOnlyStringOverload_And_FiltersPortalsByGameAndSkipList()
    {
        var portInToSkipMethods = typeof(RandomizerHelper)
            .GetMethods()
            .Where(m => m.Name == nameof(RandomizerHelper.PortInToSkip))
            .ToList();

        var singleMethod = Assert.Single(portInToSkipMethods);
        Assert.All(singleMethod.GetParameters(), p => Assert.NotEqual("AssetPORT", p.ParameterType.Name));

        // BFBB rules
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb01", "TOHB01", "hb01", []));
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb01", "ANY_PORT", "BB03", []));
        Assert.False(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb01", "TOBB02", "bb02", []));

        // N100F (Scooby) rules
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.N100F, "h001", "TOB001", "b001", []));
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.N100F, "s005", "ANY", "g001", []));
        Assert.False(RandomizerHelper.PortInToSkip(GameVersion.N100F, "g001", "TOG002", "g002", []));

        // TSSM rules
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.TSSM, "jk02", "RINGRACE_PORTAL", "jk01", []));
        Assert.False(RandomizerHelper.PortInToSkip(GameVersion.TSSM, "jk02", "OTHER_PORTAL", "jk01", []));

        // Explicit toSkip list
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb02", "TOBB01", "bb01", ["bb01"]));
    }

    [Fact]
    public void PortInToSkip_MatchesReversedDestinationIds_And_SkipsNullOrEmptySkipEntries()
    {
        // Reversed 4-character destination IDs match toSkip case-insensitively
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb02", "TOHB00", "00bh", ["hb00"]));
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb02", "TOHB00", "00BH", ["HB00"]));
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "jf01", "TOBB01", "10bb", ["bb01"]));

        // Non-matching destination IDs (forward and reversed) return false
        Assert.False(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb02", "TOGL01", "10lg", ["hb00", "jf01"]));
        Assert.False(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb02", "TOGL01", "gl01", ["hb00", "jf01"]));

        // Null and empty toSkip entries are skipped without throwing or matching everything
        Assert.False(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb02", "TOGL01", "gl01", [null, "", "hb00"]));
        Assert.True(RandomizerHelper.PortInToSkip(GameVersion.BFBB, "bb02", "TOHB00", "00bh", [null, "", "hb00"]));
    }

    private static byte[] CreateGcnHeader(uint sampleRate)
    {
        var header = new byte[0x60];
        header[8] = (byte)(sampleRate >> 24);
        header[9] = (byte)(sampleRate >> 16);
        header[10] = (byte)(sampleRate >> 8);
        header[11] = (byte)(sampleRate & 0xFF);
        return header;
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

    private static AssetGeneric CreateRawAssetFromEvilHop(
        EvilHop.Assets.Asset evilAsset,
        GameVersion game,
        Platform platform,
        AssetType assetType)
    {
        byte[] data = AssetCodec.Write(evilAsset, Serializer.Create(game, platform).Profile);
        return new AssetGeneric(evilAsset.Name, assetType, data) { assetID = evilAsset.Id.Value };
    }
}
