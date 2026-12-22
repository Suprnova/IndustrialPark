using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using EvilAsset = EvilHop.Assets.Asset;
using LegacyLink = IndustrialPark.Assets.Link;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using NumVector2 = System.Numerics.Vector2;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Archives;

public partial class AssetFactory
{
    private const BaseAssetFlags DefaultBaseFlags =
        BaseAssetFlags.Enabled |
        BaseAssetFlags.Valid |
        BaseAssetFlags.VisibleDuringCutscenes |
        BaseAssetFlags.ReceiveShadows;

    private const BaseAssetFlags PlayerBaseFlags = (BaseAssetFlags)0x0D;

    public static List<AssetHost> GenerateTemplateHosts(
        GameVersion game,
        Platform platform,
        Func<uint, bool> exists,
        AssetTemplate template,
        string assetName = null,
        Vector3? position = null,
        bool ignoreNumber = false,
        FormatProfile formatProfile = null) =>
        GenerateTemplateHosts(game, platform, exists, template, assetName, position, ignoreNumber, formatProfile, suffixCursor: null);

    internal static List<AssetHost> GenerateTemplateHosts(
        GameVersion game,
        Platform platform,
        Func<uint, bool> exists,
        AssetTemplate template,
        string assetName,
        Vector3? position,
        bool ignoreNumber,
        FormatProfile formatProfile,
        TemplateBatchSuffixCursor suffixCursor)
    {
        var factory = new AssetFactory(game, platform, exists, template, assetName, ignoreNumber, formatProfile, suffixCursor);
        factory.GenerateTemplateHost(position ?? Vector3.Zero, "", template);
        return factory.hosts;
    }

    public static (IEnumerable<Layer> layers, IEnumerable<AssetHost> assets) GenerateDefaultAssetHosts(
        GameVersion game,
        Platform platform,
        FormatProfile formatProfile = null)
    {
        static bool exists(uint _) => false;

        var defaultHosts = new List<AssetHost>();

        AssetHost bsp = null;

        if (game < GameVersion.Incredibles)
        {
            bsp = GenerateTemplateHosts(game, platform, exists, AssetTemplate.Empty_BSP, "empty_bsp", formatProfile: formatProfile)[0];
            defaultHosts.Add(bsp);
        }

        AssetHost playerHost = GenerateTemplateHosts(game, platform, exists, AssetTemplate.Player, playerName(game), formatProfile: formatProfile)[0];
        defaultHosts.Add(playerHost);

        AssetHost envHost = GenerateTemplateHosts(game, platform, exists, AssetTemplate.Environment, environmentName(game), formatProfile: formatProfile)[0];
        defaultHosts.Add(envHost);

        AssetHost startCamHost = GenerateTemplateHosts(game, platform, exists, AssetTemplate.Start_Camera, startCamName(game), new Vector3(0, 100, 100), formatProfile: formatProfile)[0];
        defaultHosts.Add(startCamHost);

        var env = (EnvironmentAsset)envHost.EvilHopAsset;
        var player = (PlayerAsset)playerHost.EvilHopAsset;
        env.StartCameraId = new AssetId(startCamHost.AssetID);

        if (game < GameVersion.Incredibles)
        {
            env.BspId = new AssetId(bsp.AssetID);
            AssetHost minf = GenerateTemplateHosts(game, platform, exists, AssetTemplate.Model_Info, pkupsMinfName, formatProfile: formatProfile)[0];
            defaultHosts.Add(minf);
        }

        if (game == GameVersion.BFBB)
        {
            AssetHost objlkit = GenerateTemplateHosts(game, platform, exists, AssetTemplate.LKIT_lights, "lights", formatProfile: formatProfile)[0];
            AssetHost playerlkit = GenerateTemplateHosts(game, platform, exists, AssetTemplate.LKIT_JF_SB_lights, "JF_SB_lights", formatProfile: formatProfile)[0];

            env.ObjectLightKitId = new AssetId(objlkit.AssetID);
            player.LightKitId = new AssetId(playerlkit.AssetID);

            defaultHosts.Add(objlkit);
            defaultHosts.Add(playerlkit);
        }
        else if (game >= GameVersion.Incredibles)
        {
            AssetHost lightKit = GenerateTemplateHosts(game, platform, exists, AssetTemplate.LKIT_lights, "jf01_light_kit", formatProfile: formatProfile)[0];

            player.LightKitId = new AssetId(lightKit.AssetID);
            env.ObjectLightKitId = new AssetId(lightKit.AssetID);

            AssetHost defaultGlowSceneProp = GenerateTemplateHosts(game, platform, exists, AssetTemplate.DefaultGlowSceneProp, formatProfile: formatProfile)[0];

            defaultHosts.Add(lightKit);
            defaultHosts.Add(defaultGlowSceneProp);
        }

        var layers = new List<Layer>();

        if (game < GameVersion.Incredibles)
        {
            var bspLayer = new Layer(LayerType.BSP);
            bspLayer.AssetIDs.Add(bsp.AssetID);
            layers.Add(bspLayer);
        }

        var defaultLayer = new Layer(LayerType.Default);
        defaultLayer.AssetIDs.AddRange(defaultHosts.Select(h => h.AssetID).Where(u => bsp == null || u != bsp.AssetID));
        layers.Add(defaultLayer);

        return (layers, defaultHosts);
    }

    private AssetID GetOrCreateSharedAssetHost(Vector3 position, string legacyName, AssetTemplate template)
    {
        var formattedName = new AssetID(FormatTemplateName(legacyName));
        if (exists(formattedName))
            return formattedName;

        var legacyAssetName = new AssetID(legacyName);
        if (exists(legacyAssetName))
            return legacyAssetName;

        return GenerateTemplateHost(position, legacyName, template).AssetID;
    }

    private AssetHost GenerateTemplateHost(Vector3 position, string assetName, AssetTemplate template, bool? ignoreNumber = null)
    {
        if (string.IsNullOrEmpty(assetName))
            assetName = this.assetName;
        else
        {
            assetName = GeneratedName(assetName);
            ignoreNumber ??= true;
            if (autoGeneratedName && exists(new AssetID(assetName)))
            {
                string prefix = assetName + (TemplateCase is TemplateNameCase.Camel or TemplateNameCase.Pascal ? "" : "_");
                int number = suffixCursor != null && suffixCursor.TryGetNextSuffix(prefix, out int startNumber) ? startNumber : 1;
                assetName = prefix + number.ToString("D2", CultureInfo.InvariantCulture);
                while (exists(new AssetID(assetName)))
                {
                    number++;
                    assetName = prefix + number.ToString("D2", CultureInfo.InvariantCulture);
                }
                suffixCursor?.SetNextSuffix(prefix, number + 1);
            }
        }

        if (exists(new AssetID(assetName)))
        {
            ignoreNumber ??= this.ignoreNumber;
            this.assetName = AssetService.GetUniqueAssetName(this.assetName, new AssetID(this.assetName), !ignoreNumber.Value, ignoreNumber.Value, exists);
        }

        AssetHost host = CreateHostFromTemplate(position, assetName, template);

        AssetFactoryService.AssignDefaultModelToTemplate(template, host);

        if (host == null)
            return null;

        if (host.IsEvilHopBacked)
        {
            var resolvedFlags = AssetService.AssetFlagsFromAssetType(host.AssetKind, game, platform);
            host.Flags = resolvedFlags;
            host.EvilHopAsset.Physical.Flags = resolvedFlags;
            EvilHopSelfIdSync.Sync(host.EvilHopAsset, host.EvilHopAsset.Id, preserveExistingSpecialIds: false);
            EvilHopEffectDynamicSync.SyncPolymorphicDiscriminators(host.EvilHopAsset);
        }
        else if (host.LegacyAsset != null)
        {
            host.LegacyAsset.SetGame(game);
            var resolvedFlags = AssetService.AssetFlagsFromAssetType(host.AssetKind, game, platform);
            host.LegacyAsset.flags = resolvedFlags;
            host.Flags = resolvedFlags;
        }

        hosts.Add(host);
        return host;
    }

    private static NumVector3 ToNumerics(Vector3 v) => new(v.X, v.Y, v.Z);
    private static AssetId HashId(string name) => new(BKDRHash.Calculate(name));
    private bool IsBigEndian => platform.Endianness() == Endianness.Big;

    private static void InitIdentity(EvilAsset asset, string assetName)
    {
        asset.Id = HashId(assetName);
        asset.Name = assetName;
        asset.FileName = "";
    }

    private static void InitBase(EvilBaseAsset asset, string assetName, BaseAssetFlags baseFlags = DefaultBaseFlags)
    {
        InitIdentity(asset, assetName);
        asset.Physical.BaseFlags = baseFlags;
    }

    private static void InitEntity(EvilEntityAsset entity, string assetName, Vector3 position, BaseAssetFlags baseFlags = DefaultBaseFlags)
    {
        InitBase(entity, assetName, baseFlags);
        entity.EntityFlags = EntityFlags.Visible;
        entity.Physical.CollisionFlags = CollisionFlags.PreciseCollision;
        entity.Position = ToNumerics(position);
        entity.Scale = NumVector3.One;
        entity.ColorMultiplier = new Rgba(1f, 1f, 1f, 1f);
        entity.Physical.SeeThroughSpeed = 255f;
    }

    private static void InitDynamic(DynamicAsset dyna, string assetName, short version, BaseAssetFlags baseFlags = DefaultBaseFlags)
    {
        InitBase(dyna, assetName, baseFlags);
        dyna.Physical.Version = version;
    }

    private static void InitEnemySB(EnemySBDynamicAsset enemy, string assetName, short version, Vector3 position, BaseAssetFlags baseFlags = DefaultBaseFlags)
    {
        InitDynamic(enemy, assetName, version, baseFlags);
        enemy.Physical.EntityBaseFlags = DefaultBaseFlags;
        enemy.EntityFlags = EntityFlags.Visible;
        enemy.Physical.CollisionFlags = (CollisionFlags)0x01;
        enemy.Position = ToNumerics(position);
        enemy.Scale = NumVector3.One;
        enemy.ColorMultiplier = new Rgba(1f, 1f, 1f, 1f);
    }

    private static void InitEnemyIN2(EnemyIN2DynamicAsset enemy, string assetName, short version, Vector3 position)
    {
        InitDynamic(enemy, assetName, version);
        enemy.Physical.EntityBaseFlags = DefaultBaseFlags;
        enemy.EntityFlags = EntityFlags.Visible;
        enemy.Physical.CollisionFlags = (CollisionFlags)0x01;
        enemy.Position = ToNumerics(position);
        enemy.Scale = NumVector3.One;
        enemy.ColorMultiplier = new Rgba(1f, 1f, 1f, 1f);
    }

    private static void InitEnemyRATS(EnemyRATSDynamicAsset enemy, string assetName, short version, Vector3 position)
    {
        InitDynamic(enemy, assetName, version);
        enemy.Physical.EntityBaseFlags = DefaultBaseFlags;
        enemy.EntityFlags = EntityFlags.Visible;
        enemy.Physical.CollisionFlags = (CollisionFlags)0x01;
        enemy.Position = ToNumerics(position);
        enemy.Scale = NumVector3.One;
        enemy.ColorMultiplier = new Rgba(1f, 1f, 1f, 1f);
        enemy.Physical.UpdateDistance = 250f;
        enemy.Physical.NPCFlags = 1u;
    }

    private static void InitEnemyRATSSwarm(EnemyRATSSwarmDynamicAsset swarm, string assetName, short version, Vector3 position)
    {
        InitEnemyRATS(swarm, assetName, version, position);
        swarm.Physical.MemberCount = 45;
        swarm.Physical.SpawnRadius = 10f;
        swarm.Physical.OneShotSoundMaxTime = 1f;
    }

    private void SetEvilLinks(EvilBaseAsset asset, params IndustrialPark.Assets.Link[] links)
    {
        asset.Links.Clear();
        foreach (var link in LinkListCodec.ToEvilHopLinks(links, IsBigEndian))
            asset.Links.Add(link);
    }

    private void SetEvilScriptEvents(ScriptAsset script, params IndustrialPark.Assets.Link[] links)
    {
        script.Events.Clear();
        foreach (var ev in LinkListCodec.ToEvilHopScriptEvents(links, IsBigEndian))
            script.Events.Add(ev);
    }

    private static readonly GameVersion[] FallbackSupportGames =
    [
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille,
        GameVersion.N100F
    ];

    private bool ShouldStoreEvilHopForCurrentGame(EvilAsset asset, AssetKind kind)
    {
        if (asset is DynamicAsset dyna)
            return EvilHopStoragePolicy.IsOptInDynamicKind(dyna.Kind)
                && AssetSupport.Of(dyna.Kind, game, dyna.Physical.Version) == SupportState.Typed;

        return EvilHopStoragePolicy.IsOptInKind(kind)
            && AssetSupport.Of(asset.Type, game) == SupportState.Typed;
    }

    private GameVersion FindSupportedGameForEncoding(EvilAsset asset)
    {
        foreach (GameVersion candidate in FallbackSupportGames)
        {
            SupportState state = asset is DynamicAsset dyna
                ? AssetSupport.Of(dyna.Kind, candidate, dyna.Physical.Version)
                : AssetSupport.Of(asset.Type, candidate);

            if (state == SupportState.Typed)
                return candidate;
        }

        return game;
    }

    private AssetHost WrapEvilHop(EvilAsset asset, AssetKind? assetKindOverride = null)
    {
        var kind = assetKindOverride ?? (asset is DynamicAsset dynaAsset
            ? AssetKind.FromDynamic(dynaAsset.Kind)
            : new AssetKind(asset.Type));
        var resolvedFlags = AssetService.AssetFlagsFromAssetType(kind, game, platform);
        asset.Physical.Flags = resolvedFlags;
        EvilHopSelfIdSync.Sync(asset, asset.Id, preserveExistingSpecialIds: false);
        EvilHopEffectDynamicSync.SyncPolymorphicDiscriminators(asset);

        if (!ShouldStoreEvilHopForCurrentGame(asset, kind))
        {
            GameVersion encodeGame = FindSupportedGameForEncoding(asset);
            var tempHost = AssetHost.FromEvilHop(
                asset,
                encodeGame,
                platform,
                flags: resolvedFlags,
                assetKindOverride: kind,
                formatProfile: formatProfile);
            var encodedRecord = tempHost.ToAssetRecord(encodeGame, platform);
            var targetRecord = new AssetRecord
            {
                AssetID = encodedRecord.AssetID,
                AssetKind = encodedRecord.AssetKind,
                Flags = encodedRecord.Flags,
                Alignment = encodedRecord.Alignment,
                AssetName = encodedRecord.AssetName,
                AssetFileName = encodedRecord.AssetFileName,
                Checksum = encodedRecord.Checksum,
                Data = encodedRecord.Data,
                Game = game,
                Platform = platform
            };
            var legacyAsset = AssetService.ConvertRecordToAsset(targetRecord, testBuild: false, out _, game);
            return WrapLegacy(legacyAsset);
        }

        return AssetHost.FromEvilHop(
            asset,
            game,
            platform,
            flags: resolvedFlags,
            assetKindOverride: kind,
            formatProfile: formatProfile);
    }

    private AssetHost WrapLegacy(IndustrialPark.Assets.Asset legacyAsset)
    {
        legacyAsset.SetGame(game);
        legacyAsset.flags = AssetService.AssetFlagsFromAssetType(legacyAsset.AssetKind, game, platform);
        return AssetHost.FromLegacy(legacyAsset, platform, legacyAsset.alignment, formatProfile);
    }

    private T CreateDefaultAsset<T>(AssetType assetType) where T : EvilAsset =>
        (T)EvilHopStoragePolicy.CreateDefaultAsset(assetType);

    private T CreateDefaultDynamic<T>(DynamicKind dynamicKind) where T : DynamicAsset =>
        (T)EvilHopStoragePolicy.CreateDefaultDynamicAsset(dynamicKind);

    private AssetHost CreateHostFromTemplate(Vector3 position, string assetName, AssetTemplate template)
    {
        switch (template)
        {
            case AssetTemplate.Boulder_Generator:
            {
                var boulderGen = CreateDefaultDynamic<BoulderGeneratorDynamicAsset>(DynamicKind.BoulderGenerator);
                InitDynamic(boulderGen, assetName, version: 1);
                return WrapEvilHop(boulderGen);
            }
            case AssetTemplate.Counter:
            {
                var cntr = CreateDefaultAsset<CounterAsset>(AssetType.Counter);
                InitBase(cntr, assetName);
                return WrapEvilHop(cntr);
            }
            case AssetTemplate.Conditional:
            {
                var cond = CreateDefaultAsset<ConditionalAsset>(AssetType.Conditional);
                InitBase(cond, assetName);
                return WrapEvilHop(cond);
            }
            case AssetTemplate.Dispatcher:
            {
                var dpat = CreateDefaultAsset<DispatcherAsset>(AssetType.Dispatcher);
                InitBase(dpat, assetName);
                return WrapEvilHop(dpat);
            }
            case AssetTemplate.Fog:
            {
                var fog = CreateDefaultAsset<FogAsset>(AssetType.Fog);
                InitBase(fog, assetName);
                fog.BackgroundColor = new Rgba(0f, 0f, 0f, 1f);
                fog.Color = new Rgba(0f, 0f, 0f, 1f);
                fog.Density = 1f;
                fog.StartDistance = 100f;
                fog.StopDistance = 400f;
                return WrapEvilHop(fog);
            }
            case AssetTemplate.Group:
            {
                var grup = CreateDefaultAsset<GroupAsset>(AssetType.Group);
                InitBase(grup, assetName);
                return WrapEvilHop(grup);
            }
            case AssetTemplate.Portal:
            {
                var port = CreateDefaultAsset<PortalAsset>(AssetType.Portal);
                InitBase(port, assetName);
                port.CameraId = HashId("STARTCAM");
                port.SceneId = "AA00";
                return WrapEvilHop(port);
            }
            case AssetTemplate.Progress_Script:
            {
                var pgrs = CreateDefaultAsset<ProgressScriptAsset>(AssetType.ProgressScript);
                InitBase(pgrs, assetName);
                return WrapEvilHop(pgrs);
            }
            case AssetTemplate.Script:
            case AssetTemplate.Scale_Block_Script:
            {
                var scrp = CreateDefaultAsset<ScriptAsset>(AssetType.Script);
                InitBase(scrp, assetName);
                scrp.ScaleFactor = 1f;
                return WrapEvilHop(scrp);
            }
            case AssetTemplate.Sound_Group:
            {
                var sgrp = CreateDefaultAsset<SoundGroupAsset>(AssetType.SoundGroup);
                InitBase(sgrp, assetName);
                sgrp.MaxPlays = 0x30;
                sgrp.Priority = 0x80;
                sgrp.Physical.InfoPad0 = 0x42;
                sgrp.InnerRadius = 8f;
                sgrp.OuterRadius = 25f;
                sgrp.Entries.Add(new SoundGroupAsset.Entry { Volume = 0.8f });
                return WrapEvilHop(sgrp);
            }
            case AssetTemplate.Text:
            {
                var text = CreateDefaultAsset<TextAsset>(AssetType.Text);
                InitIdentity(text, assetName);
                text.Text = "";
                return WrapEvilHop(text);
            }
            case AssetTemplate.Timer:
            {
                var timr = CreateDefaultAsset<TimerAsset>(AssetType.Timer);
                InitBase(timr, assetName);
                timr.Seconds = 1f;
                return WrapEvilHop(timr);
            }
            case AssetTemplate.Checkpoint_Timer:
            {
                var timer = CreateDefaultAsset<TimerAsset>(AssetType.Timer);
                InitBase(timer, assetName);
                timer.Seconds = 0.5f;

                AssetHost checkpointSimp = GenerateTemplateHost(new Vector3(position.X + 2f, position.Y, position.Z), $"{assetName}_SIMP", AssetTemplate.Checkpoint_SIMP);
                AssetID checkpointTalkbox = GetOrCreateSharedAssetHost(position, "CHECKPOINT_TALKBOX", AssetTemplate.Checkpoint_Talkbox);

                SetEvilLinks(timer,
                    new LegacyLink(game)
                    {
                        FloatParameter1 = 2,
                        TargetAsset = checkpointSimp.AssetID,
                        EventReceiveBFBB = BFBBEvent.Run,
                        EventSendBFBB = BFBBEvent.AnimPlay
                    },
                    new LegacyLink(game)
                    {
                        Parameter1 = "checkpoint_text",
                        TargetAsset = checkpointTalkbox,
                        EventReceiveBFBB = BFBBEvent.Run,
                        EventSendBFBB = BFBBEvent.StartConversation
                    },
                    new LegacyLink(game)
                    {
                        FloatParameter1 = 3,
                        TargetAsset = checkpointSimp.AssetID,
                        EventReceiveBFBB = BFBBEvent.Expired,
                        EventSendBFBB = BFBBEvent.AnimPlayLoop
                    },
                    new LegacyLink(game)
                    {
                        TargetAsset = timer.Id.Value,
                        EventReceiveBFBB = BFBBEvent.Expired,
                        EventSendBFBB = BFBBEvent.Disable
                    });
                return WrapEvilHop(timer);
            }
            case AssetTemplate.Cam_Tweak:
            {
                var camTweak = CreateDefaultDynamic<CameraTweakDynamicAsset>(DynamicKind.CameraTweak);
                InitDynamic(camTweak, assetName, version: (short)(game >= GameVersion.ROTU ? 2 : 1));
                return WrapEvilHop(camTweak);
            }
            case AssetTemplate.Duplicatotron_Settings:
            case AssetTemplate.NPC_Settings_Object:
            {
                var settings = CreateDefaultDynamic<NPCSettingsDynamicAsset>(DynamicKind.NPCSettings);
                InitDynamic(settings, assetName, version: 2);
                settings.Physical.BasisType = 0;
                settings.Physical.AllowDetect = 1;
                settings.Physical.UseNavSplines = 1;
                settings.Physical.DuploWaveMode = 0;
                settings.Physical.DuploSpawnLifeMax = -1;
                if (template == AssetTemplate.Duplicatotron_Settings)
                {
                    settings.Physical.ReduceCollide = 1;
                    settings.Physical.AllowAttack = 1;
                    settings.Physical.AssumeLineOfSight = 1;
                    settings.Physical.AssumeFieldOfView = 1;
                    settings.Physical.DuploSpawnDelay = 1f;
                }
                else
                {
                    settings.Physical.AllowWander = 1;
                    settings.Physical.AllowPatrol = 1;
                    settings.Physical.ReduceCollide = 0;
                    settings.Physical.AllowChase = 1;
                    settings.Physical.AllowAttack = 1;
                    settings.Physical.AssumeLineOfSight = 0;
                    settings.Physical.AssumeFieldOfView = 0;
                    settings.Physical.DuploSpawnDelay = 5f;
                }
                return WrapEvilHop(settings);
            }
            case AssetTemplate.Disco_Floor:
            {
                var dsco = CreateDefaultAsset<DiscoFloorAsset>(AssetType.DiscoFloor);
                InitBase(dsco, assetName);
                dsco.Physical.BaseType = 0x38;
                dsco.Flags = (DiscoFloorAsset.Behavior)3;
                dsco.TransitionDuration = 1f;
                dsco.StateDuration = 1f;
                dsco.OffPrefix = "";
                dsco.TransitionPrefix = "";
                dsco.OnPrefix = "";
                return WrapEvilHop(dsco);
            }
            case AssetTemplate.Camera:
            case AssetTemplate.Start_Camera:
            case AssetTemplate.Bus_Stop_Camera:
                return WrapEvilHop(CreateCameraAsset(assetName, position, template));
            case AssetTemplate.Marker:
            {
                var mrkr = CreateDefaultAsset<MarkerAsset>(AssetType.Marker);
                InitIdentity(mrkr, assetName);
                mrkr.Position = ToNumerics(position);
                return WrapEvilHop(mrkr);
            }
            case AssetTemplate.Box_Trigger:
            case AssetTemplate.Sphere_Trigger:
            case AssetTemplate.Cylinder_Trigger:
                return WrapEvilHop(CreateTriggerAsset(assetName, position, template));
            case AssetTemplate.Checkpoint_Set:
            case AssetTemplate.Checkpoint_Invisible:
            {
                var trigger = CreateTriggerAsset(assetName, position, template);
                AssetID checkpointDisp = GetOrCreateSharedAssetHost(position, "CHECKPOINT_DISP", AssetTemplate.Dispatcher);
                var links = new List<LegacyLink>
                {
                    new(game)
                    {
                        ArgumentAsset = game >= GameVersion.Incredibles
                            ? GenerateTemplateHost(position, $"{assetName}_POINTER", AssetTemplate.Pointer).AssetID
                            : GenerateTemplateHost(position, $"{assetName}_MARKER", AssetTemplate.Marker).AssetID,
                        TargetAsset = checkpointDisp,
                        EventReceiveBFBB = BFBBEvent.EnterPlayer,
                        EventSendBFBB = BFBBEvent.Dispatcher_StoreCheckPoint
                    }
                };

                if (template == AssetTemplate.Checkpoint_Set)
                {
                    if (game == GameVersion.BFBB)
                    {
                        links.Add(new LegacyLink(game)
                        {
                            TargetAsset = GenerateTemplateHost(position, $"{assetName}_TIMER", AssetTemplate.Checkpoint_Timer).AssetID,
                            EventReceiveBFBB = BFBBEvent.EnterPlayer,
                            EventSendBFBB = BFBBEvent.Run
                        });
                    }
                    else if (game.IsIncrediblesOrTssm())
                    {
                        links.Add(new LegacyLink(game)
                        {
                            TargetAsset = GenerateTemplateHost(position, $"{assetName}_SCRIPT", AssetTemplate.Checkpoint_Script).AssetID,
                            EventReceiveBFBB = BFBBEvent.EnterPlayer,
                            EventSendBFBB = BFBBEvent.Run
                        });
                        links.Add(new LegacyLink(game)
                        {
                            TargetAsset = trigger.Id.Value,
                            EventReceiveBFBB = BFBBEvent.EnterPlayer,
                            EventSendBFBB = BFBBEvent.Disable
                        });
                    }
                }

                SetEvilLinks(trigger, links.ToArray());
                return WrapEvilHop(trigger);
            }
            case AssetTemplate.Bus_Stop_Trigger:
            {
                var trigger = CreateTriggerAsset(assetName, position, template);
                AssetHost lightsSimp = GenerateTemplateHost(position, assetName.Replace("TRIG", "LIGHTS", StringComparison.OrdinalIgnoreCase), AssetTemplate.Bus_Stop_Lights);

                SetEvilLinks(trigger,
                    new LegacyLink(game)
                    {
                        TargetAsset = lightsSimp.AssetID,
                        EventReceiveBFBB = BFBBEvent.EnterPlayer,
                        EventSendBFBB = BFBBEvent.Visible
                    },
                    new LegacyLink(game)
                    {
                        TargetAsset = lightsSimp.AssetID,
                        EventReceiveBFBB = BFBBEvent.ExitPlayer,
                        EventSendBFBB = BFBBEvent.Invisible
                    });
                return WrapEvilHop(trigger);
            }
            case AssetTemplate.MovePoint_Arena:
            case AssetTemplate.MovePoint:
            {
                var mvpt = CreateDefaultAsset<MovePointAsset>(AssetType.MovePoint);
                InitBase(mvpt, assetName);
                mvpt.Position = ToNumerics(position);
                mvpt.Weight = 10000;
                mvpt.Role = 0;
                if (template == AssetTemplate.MovePoint_Arena)
                {
                    mvpt.Kind = MovePointAsset.PathKind.Arena;
                    mvpt.Delay = 360f;
                    mvpt.ZoneRadius = 4f;
                    mvpt.ArenaRadius = 8f;
                }
                else
                {
                    mvpt.Kind = MovePointAsset.PathKind.Zone;
                    mvpt.Delay = 0f;
                    mvpt.ZoneRadius = -1f;
                    mvpt.ArenaRadius = -1f;
                }
                return WrapEvilHop(mvpt);
            }
            case AssetTemplate.Pointer:
            {
                var pointer = CreateDefaultDynamic<PointerDynamicAsset>(DynamicKind.Pointer);
                InitDynamic(pointer, assetName, version: 1);
                pointer.Position = ToNumerics(position);
                return WrapEvilHop(pointer);
            }
            case AssetTemplate.Player:
            {
                var plyr = CreateDefaultAsset<PlayerAsset>(AssetType.Player);
                InitEntity(plyr, assetName, position, PlayerBaseFlags);
                plyr.Physical.CollisionFlags = CollisionFlags.None;
                plyr.ColorMultiplier = new Rgba(1f, 1f, 1f, 0f);
                plyr.Physical.SeeThroughSpeed = 0f;
                if (game == GameVersion.BFBB)
                    plyr.Physical.ModelId = new AssetId(0x003FE4D5u);
                else if (game == GameVersion.N100F)
                    plyr.Physical.ModelId = new AssetId(0x96E7F1D5u);
                return WrapEvilHop(plyr);
            }
            case AssetTemplate.Boulder:
            {
                var boul = CreateDefaultAsset<BoulderAsset>(AssetType.Boulder);
                InitEntity(boul, assetName, position);
                boul.Physical.CollisionFlags = CollisionFlags.None;
                boul.ColorMultiplier = new Rgba(1f, 1f, 1f, 0f);
                boul.Physical.SeeThroughSpeed = 0f;
                return WrapEvilHop(boul);
            }
            case AssetTemplate.Button:
            case AssetTemplate.Button_Red:
            case AssetTemplate.Button_Red_WithBase:
            case AssetTemplate.Pressure_Plate:
            case AssetTemplate.Red_Button:
            case AssetTemplate.Red_Button_Smash:
            case AssetTemplate.Floor_Button:
            case AssetTemplate.Floor_Button_Smash:
            {
                var button = CreateButtonAsset(assetName, position, template);
                if (template == AssetTemplate.Pressure_Plate)
                    GenerateTemplateHost(position, assetName + "_BASE", AssetTemplate.Pressure_Plate_Base);
                else if (template == AssetTemplate.Button_Red_WithBase)
                    GenerateTemplateHost(position, assetName + "_BASE", AssetTemplate.Button_Red_Base);
                else if (template == AssetTemplate.Red_Button)
                    GenerateTemplateHost(position, assetName + "_BASE", AssetTemplate.Red_Button_Base);
                else if (template == AssetTemplate.Red_Button_Smash)
                    GenerateTemplateHost(position, assetName + "_BASE", AssetTemplate.Red_Button_Smash_Base);
                else if (template == AssetTemplate.Floor_Button)
                    GenerateTemplateHost(position, assetName + "_BASE", AssetTemplate.Floor_Button_Base);
                else if (template == AssetTemplate.Floor_Button_Smash)
                    GenerateTemplateHost(position, assetName + "_BASE", AssetTemplate.Floor_Button_Smash_Base);
                return WrapEvilHop(button);
            }
            case AssetTemplate.Destructible_Object:
            case AssetTemplate.Crate:
            {
                var dstr = CreateDefaultAsset<DestructibleObjectAsset>(AssetType.DestructibleObject);
                InitEntity(dstr, assetName, position);
                dstr.CollisionType = 2;
                dstr.BlastRadius = 4f;
                dstr.BlastStrength = 1f;
                if (template == AssetTemplate.Crate)
                {
                    dstr.Health = 1;
                    dstr.HitFlags = (DestructibleObjectAsset.DamageSource)459u;
                    dstr.Physical.ModelId = HashId("destruct_crate_bind");
                    dstr.Physical.AnimListId = HashId("CRATE WOBBLE");
                    SetEvilLinks(dstr,
                        new LegacyLink(GameVersion.N100F)
                        {
                            EventReceiveScooby = N100FEvent.Destroy,
                            EventSendScooby = N100FEvent.LobMasterShootFromWidget,
                            TargetAsset = "CRATESHARDLOB"
                        },
                        new LegacyLink(GameVersion.N100F)
                        {
                            EventReceiveScooby = N100FEvent.Destroy,
                            EventSendScooby = N100FEvent.Play,
                            TargetAsset = "SMASH"
                        });
                }
                return WrapEvilHop(dstr);
            }
            case AssetTemplate.Electric_Arc_Generator:
            {
                var egen = CreateDefaultAsset<ElectricArcGeneratorAsset>(AssetType.ElectricArcGenerator);
                InitEntity(egen, assetName, position);
                egen.OnAnimationId = new AssetId(0xCE7F8131u);
                return WrapEvilHop(egen);
            }
            case AssetTemplate.Hangable:
            {
                var hang = CreateDefaultAsset<HangableAsset>(AssetType.Hangable);
                InitEntity(hang, assetName, position);
                return WrapEvilHop(hang);
            }
            case AssetTemplate.Villain:
            case AssetTemplate.Caveman:
            case AssetTemplate.Creeper:
            case AssetTemplate.Gargoyle:
            case AssetTemplate.Geronimo:
            case AssetTemplate.Ghost:
            case AssetTemplate.Ghost_of_Captain_Moody:
            case AssetTemplate.Ghost_Diver:
            case AssetTemplate.Funland_Robot:
            case AssetTemplate.Headless_Specter:
            case AssetTemplate.Sea_Creature:
            case AssetTemplate.Scarecrow:
            case AssetTemplate.Space_Kook:
            case AssetTemplate.Tar_Monster:
            case AssetTemplate.Witch:
            case AssetTemplate.Witch_Doctor:
            case AssetTemplate.Wolfman:
            case AssetTemplate.Zombie:
            case AssetTemplate.Bat:
            case AssetTemplate.Crab:
            case AssetTemplate.Flying_Fish:
            case AssetTemplate.Rat:
            case AssetTemplate.Spider:
            case AssetTemplate.Killer_Plant:
            case AssetTemplate.Holly:
            case AssetTemplate.Groundskeeper:
                return WrapEvilHop(CreateNpcAsset(assetName, position, template));
            case AssetTemplate.Pendulum:
            {
                var pend = CreateDefaultAsset<PendulumAsset>(AssetType.Pendulum);
                InitEntity(pend, assetName, position);
                pend.Motion = new EntityMotion.Pendulum();
                return WrapEvilHop(pend);
            }
            case AssetTemplate.Platform:
            case AssetTemplate.Texas_Hitch_Platform:
            case AssetTemplate.Swinger_Platform:
            case AssetTemplate.Springboard:
            case AssetTemplate.Hovering_Platform:
            case AssetTemplate.CollapsePlatform_Planktopolis:
            case AssetTemplate.CollapsePlatform_ThugTug:
            case AssetTemplate.CollapsePlatform_Spongeball:
            case AssetTemplate.Flower_Dig:
                return WrapEvilHop(CreatePlatformAsset(assetName, position, template));
            case AssetTemplate.Simple_Object:
            case AssetTemplate.Taxi_Stand:
            case AssetTemplate.Texas_Hitch:
            case AssetTemplate.Swinger:
            case AssetTemplate.Bus_Stop:
            case AssetTemplate.Throw_Fruit:
            case AssetTemplate.Freezy_Fruit:
            case AssetTemplate.Pressure_Plate_Base:
            case AssetTemplate.Throw_Fruit_Base:
            case AssetTemplate.Bus_Stop_BusSimp:
            case AssetTemplate.Bus_Stop_Lights:
            case AssetTemplate.Checkpoint_SIMP:
            case AssetTemplate.Checkpoint_SIMP_TSSM:
            case AssetTemplate.Bungee_Hook_SIMP:
            case AssetTemplate.Red_Button_Base:
            case AssetTemplate.Red_Button_Smash_Base:
            case AssetTemplate.Floor_Button_Base:
            case AssetTemplate.Floor_Button_Smash_Base:
            case AssetTemplate.Cauldron:
            case AssetTemplate.Flower:
            case AssetTemplate.Block_Spikes:
            case AssetTemplate.Button_Red_Base:
            {
                var simp = CreateSimpleObjectAsset(assetName, position, template);
                switch (template)
                {
                    case AssetTemplate.Bus_Stop:
                        GenerateTemplateHost(position, assetName + "_TRIG", AssetTemplate.Bus_Stop_Trigger);
                        position.Y += 0.1f;
                        GenerateTemplateHost(position, assetName + "_ASSET", AssetTemplate.Bus_Stop_DYNA);
                        break;
                    case AssetTemplate.Throw_Fruit:
                    case AssetTemplate.Freezy_Fruit:
                        GenerateTemplateHost(position, assetName + "_BASE", AssetTemplate.Throw_Fruit_Base);
                        break;
                    case AssetTemplate.Cauldron:
                    {
                        AssetHost sfxHost = GenerateTemplateHost(position, assetName + "_SFX", AssetTemplate.Cauldron_Sfx);
                        ((SoundFXAsset)sfxHost.EvilHopAsset).AttachId = simp.Id;
                        AssetHost liteHost = GenerateTemplateHost(position, assetName + "_LIGHT", AssetTemplate.Cauldron_Light);
                        ((LightAsset)liteHost.EvilHopAsset).AttachedEntityId = simp.Id;
                        position.Y += 1f;
                        GenerateTemplateHost(position, assetName + "_EMITTER", AssetTemplate.Cauldron_Emitter);
                        break;
                    }
                    case AssetTemplate.Flower:
                    {
                        position.X += 4f;
                        AssetHost dig = GenerateTemplateHost(position, assetName + "_DIG", AssetTemplate.Flower_Dig);
                        SetEvilLinks(simp,
                            new LegacyLink(game)
                            {
                                EventReceiveScooby = N100FEvent.Digup,
                                EventSendScooby = N100FEvent.Collision_Visible_On,
                                TargetAsset = dig.AssetID
                            });
                        break;
                    }
                }
                return WrapEvilHop(simp);
            }
            case AssetTemplate.NPC:
                return WrapEvilHop(CreateVillainAsset(assetName, position, template, 0));
            case AssetTemplate.User_Interface:
            {
                var ui = CreateDefaultAsset<UIAsset>(AssetType.UI);
                InitEntity(ui, assetName, position);
                ui.Flags = (UIFlags)0x34u;
                ui.TopRightUV = new NumVector2(1f, 0f);
                ui.BottomRightUV = new NumVector2(1f, 1f);
                ui.BottomLeftUV = new NumVector2(0f, 1f);
                return WrapEvilHop(ui);
            }
            case AssetTemplate.User_Interface_Font:
            {
                var uift = CreateDefaultAsset<UIFontAsset>(AssetType.UIFont);
                InitEntity(uift, assetName, position);
                uift.Flags = (UIFlags)0x34u;
                uift.TopRightUV = new NumVector2(1f, 0f);
                uift.BottomRightUV = new NumVector2(1f, 1f);
                uift.BottomLeftUV = new NumVector2(0f, 1f);
                uift.BackdropColor = new Rgba(128f / 255f, 128f / 255f, 128f / 255f, 128f / 255f);
                uift.Color = new Rgba(1f, 1f, 1f, 1f);
                uift.InsetTop = 2;
                uift.InsetBottom = 2;
                uift.InsetLeft = 2;
                uift.InsetRight = 2;
                uift.SpaceX = 24;
                uift.SpaceY = 24;
                uift.CharacterWidth = 24;
                uift.CharacterHeight = 24;
                return WrapEvilHop(uift);
            }
            case AssetTemplate.SFX_OnEvent:
            case AssetTemplate.SFX_OnRadius:
            case AssetTemplate.Cauldron_Sfx:
                return WrapEvilHop(CreateSoundFXAsset(assetName, position, template));
            case AssetTemplate.SDFX:
            case AssetTemplate.Scale_Block_Sdfx:
            {
                var sdfx = CreateDefaultAsset<SoundEffectAsset>(AssetType.SoundEffect);
                InitBase(sdfx, assetName);
                sdfx.Position = ToNumerics(position);
                return WrapEvilHop(sdfx);
            }
            case AssetTemplate.Light:
            case AssetTemplate.Cauldron_Light:
                return WrapEvilHop(CreateLightAsset(assetName, position, template));
            case AssetTemplate.Animation_List:
            {
                var alst = CreateDefaultAsset<AnimationListAsset>(AssetType.AnimationList);
                InitIdentity(alst, assetName);
                alst.Ids.Clear();
                for (int i = 0; i < 10; i++)
                    alst.Ids.Add(default);
                return WrapEvilHop(alst);
            }
            case AssetTemplate.Camera_Curve:
            {
                var ccrv = CreateDefaultAsset<CameraCurveAsset>(AssetType.CameraCurve);
                InitBase(ccrv, assetName);
                ccrv.Physical.Version = 4;
                return WrapEvilHop(ccrv);
            }
            case AssetTemplate.Collision_Table:
            {
                var coll = CreateDefaultAsset<CollisionTableAsset>(AssetType.CollisionTable);
                InitIdentity(coll, assetName);
                return WrapEvilHop(coll);
            }
            case AssetTemplate.Credits:
            {
                var crdt = CreateDefaultAsset<CreditsAsset>(AssetType.Credits);
                InitIdentity(crdt, assetName);
                crdt.Physical.Version = game >= GameVersion.Incredibles ? 512u : 256u;
                crdt.Physical.State = (CreditsAsset.State)1;
                return WrapEvilHop(crdt);
            }
            case AssetTemplate.Environment:
            {
                var env = CreateDefaultAsset<EnvironmentAsset>(AssetType.Environment);
                InitBase(env, assetName);
                env.StartCameraId = HashId(startCamName(game));
                env.Physical.LoldHeight = IsBigEndian ? BitConverter.Int32BitsToSingle(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(BitConverter.SingleToInt32Bits(10f))) : 10f;
                return WrapEvilHop(env);
            }
            case AssetTemplate.Flythrough:
            {
                var fly = CreateDefaultAsset<FlyAsset>(AssetType.Fly);
                InitIdentity(fly, assetName);
                AssetHost flyWidgetHost = GenerateTemplateHost(position, assetName + "_WIDGET", AssetTemplate.Flythrough_Widget);
                ((FlythroughDynamicAsset)flyWidgetHost.EvilHopAsset).FlyId = fly.Id;
                return WrapEvilHop(fly);
            }
            case AssetTemplate.Flythrough_Widget:
            {
                var widget = CreateDefaultDynamic<FlythroughDynamicAsset>(DynamicKind.Flythrough);
                InitDynamic(widget, assetName, version: 1);
                return WrapEvilHop(widget);
            }
            case AssetTemplate.Jaw_Data_Table:
            {
                var jaw = CreateDefaultAsset<JawDataTableAsset>(AssetType.JawDataTable);
                InitIdentity(jaw, assetName);
                return WrapEvilHop(jaw);
            }
            case AssetTemplate.Level_Of_Detail_Table:
            {
                var lodt = CreateDefaultAsset<LODTableAsset>(AssetType.LODTable);
                InitIdentity(lodt, assetName);
                return WrapEvilHop(lodt);
            }
            case AssetTemplate.Surface:
            {
                var surf = CreateDefaultAsset<SurfaceAsset>(AssetType.Surface);
                InitBase(surf, assetName);
                surf.ColorFx.Flags = SurfaceAsset.ColorEffect.ColorFlags.None;
                surf.Physical.StartsOn = 0;
                surf.Physical.DashImpactType = 0;
                surf.Physical.DashImpactThrowBack = 0f;
                surf.Physical.DashSprayMagnitude = 0f;
                surf.Physical.DashCoolRate = 0f;
                surf.Physical.DashCoolAmount = 0f;
                surf.Physical.DashPass = 0f;
                surf.Physical.DashRampMaxDistance = 0f;
                surf.Physical.DashRampMinDistance = 0f;
                surf.Physical.DashRampKeySpeed = 0f;
                surf.Physical.DashRampHeight = 0f;
                return WrapEvilHop(surf);
            }
            case AssetTemplate.Surface_Mapper:
            {
                var mapr = CreateDefaultAsset<SurfaceMapperAsset>(AssetType.SurfaceMapper);
                InitIdentity(mapr, assetName);
                return WrapEvilHop(mapr);
            }
            case AssetTemplate.Throwable_Table:
            {
                var trwt = CreateDefaultAsset<ThrowableTableAsset>(AssetType.ThrowableTable);
                InitBase(trwt, assetName);
                trwt.Version = 3;
                return WrapEvilHop(trwt);
            }
            case AssetTemplate.Model_Info:
            {
                var minf = CreateDefaultAsset<ModelInfoAsset>(AssetType.ModelInfo);
                InitIdentity(minf, assetName);
                return WrapEvilHop(minf);
            }
            case AssetTemplate.One_Liner:
            {
                var onel = CreateDefaultAsset<OneLinerAsset>(AssetType.OneLiner);
                InitIdentity(onel, assetName);
                return WrapEvilHop(onel);
            }
            case AssetTemplate.Pipe_Info_Table:
            {
                var pipt = CreateDefaultAsset<PipeInfoTableAsset>(AssetType.PipeInfoTable);
                InitIdentity(pipt, assetName);
                return WrapEvilHop(pipt);
            }
            case AssetTemplate.Shadow_Table:
            {
                var shdw = CreateDefaultAsset<SimpleShadowTableAsset>(AssetType.SimpleShadowTable);
                InitIdentity(shdw, assetName);
                return WrapEvilHop(shdw);
            }
            case AssetTemplate.Shrapnel:
            {
                var shrp = CreateDefaultAsset<ShrapnelAsset>(AssetType.Shrapnel);
                InitIdentity(shrp, assetName);
                return WrapEvilHop(shrp);
            }
            case AssetTemplate.Sound_Info:
            {
                var sndi = CreateDefaultAsset<SoundInfoAsset>(AssetType.SoundInfo);
                InitIdentity(sndi, assetName);
                return WrapEvilHop(sndi);
            }
            case AssetTemplate.Empty_BSP:
                return WrapLegacy(new AssetJSP(assetName, AssetType.BSP, GenerateBlankBSP()));
            case AssetTemplate.Shiny_Red:
            case AssetTemplate.Shiny_Yellow:
            case AssetTemplate.Shiny_Green:
            case AssetTemplate.Shiny_Blue:
            case AssetTemplate.Shiny_Purple:
            case AssetTemplate.Underwear:
            case AssetTemplate.Spatula:
            case AssetTemplate.Sock:
            case AssetTemplate.Spongeball:
            case AssetTemplate.Golden_Underwear:
            case AssetTemplate.Artwork:
            case AssetTemplate.Steering_Wheel:
            case AssetTemplate.Power_Crystal:
            case AssetTemplate.Smelly_Sundae:
            case AssetTemplate.Manliness_Red:
            case AssetTemplate.Manliness_Yellow:
            case AssetTemplate.Manliness_Green:
            case AssetTemplate.Manliness_Blue:
            case AssetTemplate.Manliness_Purple:
            case AssetTemplate.Krabby_Patty:
            case AssetTemplate.Goofy_Goober_Token:
            case AssetTemplate.Treasure_Chest:
            case AssetTemplate.Nitro:
            case AssetTemplate.Scooby_Snack:
            case AssetTemplate.Snack_Box:
            case AssetTemplate.Save_Point:
            case AssetTemplate.Warp_Gate:
            case AssetTemplate.Snack_Gate:
            case AssetTemplate.Clue:
            case AssetTemplate.Key:
            case AssetTemplate.Gum:
            case AssetTemplate.Gum_Pack:
            case AssetTemplate.Soap:
            case AssetTemplate.Soap_Pack:
            case AssetTemplate.Turkey:
            case AssetTemplate.Cake:
            case AssetTemplate.Hamburger:
            case AssetTemplate.Ice_Cream:
            case AssetTemplate.Sandwich:
            case AssetTemplate.Shovel:
            case AssetTemplate.Springs:
            case AssetTemplate.Slippers:
            case AssetTemplate.Lampshade:
            case AssetTemplate.Helmet:
            case AssetTemplate.Knight_Helmet:
            case AssetTemplate.Boots:
            case AssetTemplate.Super_Smash:
            case AssetTemplate.Plungers:
            case AssetTemplate.Super_Sonic_Smash:
            case AssetTemplate.Umbrella:
            case AssetTemplate.Gum_Machine:
            case AssetTemplate.Soap_Bubble:
                return WrapEvilHop(CreatePickupAsset(assetName, position, template));
            case AssetTemplate.Wooden_Tiki:
            case AssetTemplate.Floating_Tiki:
            case AssetTemplate.Thunder_Tiki:
            case AssetTemplate.Shhh_Tiki:
            case AssetTemplate.Stone_Tiki:
            case AssetTemplate.ArfDog:
            case AssetTemplate.TubeletSlave:
            case AssetTemplate.Duplicatotron:
            {
                var vil = CreateVillainAsset(assetName, position, template, 0);
                if (template == AssetTemplate.Duplicatotron)
                {
                    vil.NpcSettingsId = new AssetId(GenerateTemplateHost(position, assetName + "_SETTINGS", AssetTemplate.Duplicatotron_Settings).AssetID);
                    SetEvilLinks(vil,
                        new LegacyLink(game)
                        {
                            TargetAsset = GenerateTemplateHost(position, assetName + "_GROUP", AssetTemplate.Group).AssetID,
                            EventReceiveBFBB = BFBBEvent.SceneBegin,
                            EventSendBFBB = BFBBEvent.ConnectToChild
                        });
                }
                return WrapEvilHop(vil);
            }
            case AssetTemplate.Fodder:
            case AssetTemplate.Hammer:
            case AssetTemplate.TarTar:
            case AssetTemplate.ChompBot:
            case AssetTemplate.GLove:
            case AssetTemplate.Chuck:
            case AssetTemplate.Chuck_Trigger:
            case AssetTemplate.Monsoon:
            case AssetTemplate.Monsoon_Trigger:
            case AssetTemplate.Sleepytime:
            case AssetTemplate.Sleepytime_Moving:
            case AssetTemplate.Arf:
            case AssetTemplate.BombBot:
            case AssetTemplate.BzztBot:
            case AssetTemplate.Tubelet:
            case AssetTemplate.Slick:
            case AssetTemplate.Slick_Trigger:
            case AssetTemplate.Jellyfish_Pink:
            case AssetTemplate.Jellyfish_Blue:
            {
                AssetHost movePointHost = GenerateTemplateHost(position, assetName + "_MP", AssetTemplate.MovePoint_Arena);
                var vil = CreateVillainAsset(assetName, position, template, movePointHost.AssetID);
                if (template is AssetTemplate.Chuck_Trigger or AssetTemplate.Monsoon_Trigger or AssetTemplate.Slick_Trigger)
                {
                    SetEvilLinks(vil,
                        new LegacyLink(game)
                        {
                            TargetAsset = vil.Id.Value,
                            EventReceiveBFBB = BFBBEvent.SceneBegin,
                            EventSendBFBB = BFBBEvent.NPCDetectOff
                        });

                    AssetHost triggerHost = GenerateTemplateHost(position, assetName + "_TRIG", AssetTemplate.Sphere_Trigger);
                    var trigger = (TriggerAsset)triggerHost.EvilHopAsset;
                    trigger.TriggerPosition1 = new NumVector3(15f, trigger.TriggerPosition1.Y, trigger.TriggerPosition1.Z);
                    SetEvilLinks(trigger,
                        new LegacyLink(game)
                        {
                            TargetAsset = vil.Id.Value,
                            EventReceiveBFBB = BFBBEvent.EnterPlayer,
                            EventSendBFBB = BFBBEvent.NPCDetectOn
                        },
                        new LegacyLink(game)
                        {
                            TargetAsset = vil.Id.Value,
                            EventReceiveBFBB = BFBBEvent.ExitPlayer,
                            EventSendBFBB = BFBBEvent.NPCDetectOff
                        });
                }
                else if (template == AssetTemplate.Sleepytime)
                {
                    ((MovePointAsset)movePointHost.EvilHopAsset).ZoneRadius = -1f;
                }
                else if (template == AssetTemplate.Arf)
                {
                    var links = new List<LegacyLink>();
                    foreach (string suffix in new[] { "A", "B", "C" })
                    {
                        AssetHost dog = GenerateTemplateHost(position, assetName + "_DOG_" + suffix, AssetTemplate.ArfDog);
                        links.Add(new LegacyLink(game)
                        {
                            TargetAsset = dog.AssetID,
                            EventReceiveBFBB = BFBBEvent.SceneBegin,
                            EventSendBFBB = BFBBEvent.ConnectToChild
                        });
                    }
                    SetEvilLinks(vil, links.ToArray());
                }
                else if (template == AssetTemplate.Tubelet)
                {
                    var links = new List<LegacyLink>();
                    foreach (string suffix in new[] { "A", "B" })
                    {
                        AssetHost slave = GenerateTemplateHost(position, assetName + "_SLAVE_" + suffix, AssetTemplate.TubeletSlave);
                        links.Add(new LegacyLink(game)
                        {
                            TargetAsset = slave.AssetID,
                            EventReceiveBFBB = BFBBEvent.SceneBegin,
                            EventSendBFBB = BFBBEvent.ConnectToChild
                        });
                    }
                    SetEvilLinks(vil, links.ToArray());
                }
                return WrapEvilHop(vil);
            }
            case AssetTemplate.Wood_Crate:
            case AssetTemplate.Hover_Crate:
            case AssetTemplate.Explode_Crate:
            case AssetTemplate.Shrink_Crate:
            case AssetTemplate.Steel_Crate:
            {
                var crate = CreateDefaultDynamic<EnemySBSupplyCrateDynamicAsset>(DynamicKind.EnemySBSupplyCrate);
                InitEnemySB(crate, assetName, version: 2, position);
                uint crateType = template switch
                {
                    AssetTemplate.Wood_Crate => (uint)EnemySupplyCrateType.crate_wood_bind,
                    AssetTemplate.Hover_Crate => (uint)EnemySupplyCrateType.crate_hover_bind,
                    AssetTemplate.Explode_Crate => (uint)EnemySupplyCrateType.crate_explode_bind,
                    AssetTemplate.Shrink_Crate => (uint)EnemySupplyCrateType.crate_shrink_bind,
                    AssetTemplate.Steel_Crate => (uint)EnemySupplyCrateType.crate_steel_bind,
                    _ => 0u
                };
                crate.Physical.ModelId = new AssetId(crateType);
                return WrapEvilHop(crate);
            }
            case AssetTemplate.Jellyfish:
            case AssetTemplate.Jellyfish_Bucket:
            {
                AssetHost mvpt = GenerateTemplateHost(position, assetName + "_MP", AssetTemplate.MovePoint);
                var critter = CreateDefaultDynamic<EnemySBCritterDynamicAsset>(DynamicKind.EnemySBCritter);
                InitEnemySB(critter, assetName, version: 2, position, PlayerBaseFlags);
                uint critterType = template switch
                {
                    AssetTemplate.Jellyfish => (uint)EnemyCritterType.jellyfish_v1_bind,
                    AssetTemplate.Jellyfish_Bucket => (uint)EnemyCritterType.jellybucket_v1_bind,
                    _ => 0u
                };
                critter.Physical.ModelId = new AssetId(critterType);
                critter.MovePointId = new AssetId(mvpt.AssetID);
                return WrapEvilHop(critter);
            }
            case AssetTemplate.Fogger_GoofyGoober:
            case AssetTemplate.Fogger_Desert:
            case AssetTemplate.Fogger_ThugTug:
            case AssetTemplate.Fogger_Trench:
            case AssetTemplate.Fogger_Junkyard:
            case AssetTemplate.Fogger_Planktopolis:
            case AssetTemplate.Fogger_v1:
            case AssetTemplate.Fogger_v2:
            case AssetTemplate.Fogger_v3:
            case AssetTemplate.Slammer_GoofyGoober:
            case AssetTemplate.Slammer_Desert:
            case AssetTemplate.Slammer_ThugTug:
            case AssetTemplate.Spinner_ThugTug:
            case AssetTemplate.Spinner_Junkyard:
            case AssetTemplate.Spinner_Planktopolis:
            case AssetTemplate.Minimerv:
            case AssetTemplate.Mervyn:
            case AssetTemplate.Flinger_Desert:
            case AssetTemplate.Flinger_Trench:
            case AssetTemplate.Flinger_Junkyard:
            case AssetTemplate.Popper_Trench:
            case AssetTemplate.Popper_Planktopolis:
            {
                AssetHost mvpt = GenerateTemplateHost(
                    position,
                    assetName + "_MP",
                    (template.ToString().Contains("Flinger") || template.ToString().Contains("Popper"))
                        ? AssetTemplate.MovePoint
                        : AssetTemplate.MovePoint_Arena,
                    true);
                var standard = CreateDefaultDynamic<EnemySBStandardDynamicAsset>(DynamicKind.EnemySBStandard);
                InitEnemySB(standard, assetName, version: 7, position);
                standard.Physical.ModelId = new AssetId(GetEnemyStandardType(template));
                standard.MovePointId = new AssetId(mvpt.AssetID);
                standard.Physical.EnemyFlags = 8 | 4;
                return WrapEvilHop(standard);
            }
            case AssetTemplate.Turret_v1:
            case AssetTemplate.Turret_v2:
            case AssetTemplate.Turret_v3:
            {
                var turret = CreateDefaultDynamic<EnemySBTurretDynamicAsset>(DynamicKind.EnemySBTurret);
                InitEnemySB(turret, assetName, version: 4, position);
                uint turretType = template switch
                {
                    AssetTemplate.Turret_v1 => (uint)EnemyTurretType.turret_v1_bind,
                    AssetTemplate.Turret_v2 => (uint)EnemyTurretType.turret_v2_bind,
                    AssetTemplate.Turret_v3 => (uint)EnemyTurretType.turret_v3_bind,
                    _ => 0u
                };
                turret.Physical.ModelId = new AssetId(turretType);
                turret.Physical.Unknown1 = 30f;
                turret.Physical.Unknown3 = 1;
                return WrapEvilHop(turret);
            }
            case AssetTemplate.Spawner_BB:
            case AssetTemplate.Spawner_DE:
            case AssetTemplate.Spawner_GG:
            case AssetTemplate.Spawner_JK:
            case AssetTemplate.Spawner_TR:
            case AssetTemplate.Spawner_PT:
            {
                AssetHost group = GenerateTemplateHost(position, assetName + "_GROUP", AssetTemplate.Group);
                var bucket = CreateDefaultDynamic<EnemySBBucketOTronDynamicAsset>(DynamicKind.EnemySBBucketOTron);
                InitEnemySB(bucket, assetName, version: 4, position);
                uint bucketType = template switch
                {
                    AssetTemplate.Spawner_BB => (uint)EnemyBucketOTronType.buckotron_bb_bind,
                    AssetTemplate.Spawner_DE => (uint)EnemyBucketOTronType.buckotron_de_bind,
                    AssetTemplate.Spawner_GG => (uint)EnemyBucketOTronType.buckotron_gg_bind,
                    AssetTemplate.Spawner_TR => (uint)EnemyBucketOTronType.buckotron_tr_bind,
                    AssetTemplate.Spawner_JK => (uint)EnemyBucketOTronType.buckotron_jk_bind,
                    AssetTemplate.Spawner_PT => (uint)EnemyBucketOTronType.buckotron_pt_bind,
                    _ => 0u
                };
                bucket.Physical.ModelId = new AssetId(bucketType);
                bucket.SpawnGroupId = new AssetId(group.AssetID);
                return WrapEvilHop(bucket);
            }
            case AssetTemplate.Teleport_Box:
            {
                AssetHost mrkr = GenerateTemplateHost(position, assetName + "_MARKER", AssetTemplate.Marker);
                var teleport = CreateDefaultDynamic<TeleportDynamicAsset>(DynamicKind.Teleport);
                InitDynamic(teleport, assetName, version: 2);
                teleport.MarkerId = new AssetId(mrkr.AssetID);
                return WrapEvilHop(teleport);
            }
            case AssetTemplate.Bungee_Hook:
            {
                string simpName = assetName.Replace("HOOK", "SIMP", StringComparison.OrdinalIgnoreCase);
                AssetHost simp = GenerateTemplateHost(position, simpName, AssetTemplate.Bungee_Hook_SIMP);
                var hook = CreateDefaultDynamic<BungeeHookDynamicAsset>(DynamicKind.BungeeHook);
                InitDynamic(hook, assetName, version: 13);
                hook.EntityId = new AssetId(simp.AssetID);
                hook.Physical.AttachDistance = 3f;
                hook.Physical.AttachTravelTime = 0.5f;
                hook.Physical.DetachDistance = 10f;
                hook.Physical.DetachFreeFallTime = 1f;
                hook.Physical.DetachAcceleration = 2f;
                hook.Physical.TurnUnused1 = 25f;
                hook.Physical.TurnUnused2 = 0.95f;
                hook.Physical.VerticalFrequency = 2f;
                hook.Physical.VerticalGravity = 9.8f;
                hook.Physical.VerticalDive = 2f;
                hook.Physical.VerticalMinDistance = 2f;
                hook.Physical.VerticalMaxDistance = 40f;
                hook.Physical.VerticalDamp = 0.05f;
                hook.Physical.HorizontalMaxDistance = 2f;
                hook.Physical.CameraRestDistance = 5f;
                hook.Physical.CameraViewAngle = 220f;
                hook.Physical.CameraOffset = 0.5f;
                hook.Physical.CameraOffsetDirection = 180f;
                hook.Physical.CameraTurnSpeed = 0.05f;
                hook.Physical.CameraVelocityScale = 0f;
                hook.Physical.CameraRollSpeed = 0.05f;
                hook.Physical.CameraUnused1 = new NumVector3(0.2f, 0.25f, 0.2f);
                hook.Physical.CollisionHitLoss = 0.1f;
                hook.Physical.CollisionDamageVelocity = 0.6f;
                hook.Physical.CollisionHitVelocity = 0.2f;
                return WrapEvilHop(hook);
            }
            case AssetTemplate.Bungee_Drop:
            {
                AssetHost mrkr = GenerateTemplateHost(position, "BUNGEE_MARKER", AssetTemplate.Marker);
                var drop = CreateDefaultDynamic<BungeeDropDynamicAsset>(DynamicKind.BungeeDrop);
                InitDynamic(drop, assetName, version: 1);
                drop.MarkerId = new AssetId(mrkr.AssetID);
                drop.Physical.SetViewAngle = 1;
                return WrapEvilHop(drop);
            }
            case AssetTemplate.Bus_Stop_DYNA:
            {
                AssetHost mrkr = GenerateTemplateHost(position, assetName.Replace("ASSET", "MARKER", StringComparison.OrdinalIgnoreCase), AssetTemplate.Marker);
                AssetHost cam = GenerateTemplateHost(position, assetName.Replace("ASSET", "CAM", StringComparison.OrdinalIgnoreCase), AssetTemplate.Bus_Stop_Camera);
                AssetHost simp = GenerateTemplateHost(position, assetName.Replace("ASSET", "SIMP", StringComparison.OrdinalIgnoreCase), AssetTemplate.Bus_Stop_BusSimp);

                var busStop = CreateDefaultDynamic<BusStopDynamicAsset>(DynamicKind.BusStop);
                InitDynamic(busStop, assetName, version: 2);
                busStop.MarkerId = new AssetId(mrkr.AssetID);
                busStop.CameraId = new AssetId(cam.AssetID);
                busStop.BusId = new AssetId(simp.AssetID);
                busStop.Physical.Delay = 1.5f;
                return WrapEvilHop(busStop);
            }
            case AssetTemplate.Checkpoint_Talkbox:
            {
                var talkBox = CreateDefaultDynamic<TalkBoxDynamicAsset>(DynamicKind.TalkBox);
                InitDynamic(talkBox, assetName, version: 11);
                talkBox.DialogBoxId = new AssetId(0x9BC49154u);
                talkBox.AutoWait.WaitsForTime = true;
                talkBox.AutoWait.Delay = 2f;
                return WrapEvilHop(talkBox);
            }
            case AssetTemplate.Checkpoint_Script:
            {
                var scrp = CreateDefaultAsset<ScriptAsset>(AssetType.Script);
                InitBase(scrp, assetName);
                scrp.ScaleFactor = 1f;

                AssetHost checkpointSdfxHost = GenerateTemplateHost(new Vector3(position.X + 2f, position.Y, position.Z), "CHECKPOINT_SFX", AssetTemplate.SDFX, false);
                AssetHost checkpointSimpHost = GenerateTemplateHost(new Vector3(position.X + 2f, position.Y, position.Z), "CHECKPOINT_SIMP", AssetTemplate.Checkpoint_SIMP_TSSM, false);

                SetEvilScriptEvents(scrp,
                    new LegacyLink(game)
                    {
                        TargetAsset = checkpointSdfxHost.AssetID,
                        EventSendTSSM = TSSMEvent.Play
                    },
                    new LegacyLink(game)
                    {
                        FloatParameter4 = 10f,
                        TargetAsset = checkpointSimpHost.AssetID,
                        EventSendTSSM = TSSMEvent.LaunchFireWorks
                    },
                    new LegacyLink(game)
                    {
                        FloatParameter1 = 2f,
                        TargetAsset = checkpointSimpHost.AssetID,
                        EventSendTSSM = TSSMEvent.AnimPlay
                    },
                    new LegacyLink(game)
                    {
                        Time = 0.5f,
                        FloatParameter1 = 3f,
                        TargetAsset = checkpointSimpHost.AssetID,
                        EventSendTSSM = TSSMEvent.AnimPlayLoop
                    });

                var checkpointSdfx = (SoundEffectAsset)checkpointSdfxHost.EvilHopAsset;
                checkpointSdfx.SoundGroupId = HashId("CHECKPOINT_SGRP");
                checkpointSdfx.AttachId = new AssetId(checkpointSimpHost.AssetID);
                return WrapEvilHop(scrp);
            }
            case AssetTemplate.Ring:
            {
                var ring = CreateDefaultDynamic<RingDynamicAsset>(DynamicKind.Ring);
                InitDynamic(ring, assetName, version: 2);
                ring.Physical.Location = ToNumerics(position);
                ring.Physical.Scale = NumVector3.One;
                ring.Physical.TriggerBoundsType = 1;
                ring.Physical.Radius = 3.5f;
                ring.Physical.Width = 4f;
                ring.Physical.Height = 4f;
                ring.Physical.TimeOut = 5f;
                ring.Physical.WarningTime = -1f;
                return WrapEvilHop(ring);
            }
            case AssetTemplate.Ring_Control:
            {
                var ringControl = CreateDefaultDynamic<RingControlDynamicAsset>(DynamicKind.RingControl);
                InitDynamic(ringControl, assetName, version: 3);
                ringControl.Physical.ModelForRings = HashId("test_ring");
                ringControl.Physical.NotUsedOffset = 40;
                ringControl.Physical.Sounds = [HashId("RING_SGRP"), default, default, default];
                ringControl.Physical.NumNextRingsToShow = 1;
                return WrapEvilHop(ringControl);
            }
            case AssetTemplate.DefaultGlowSceneProp:
                return WrapLegacy(new DynaSceneProperties(assetName));
            case AssetTemplate.LKIT_lights:
            case AssetTemplate.LKIT_JF_SB_lights:
            case AssetTemplate.LKIT_jf01_light_kit:
            {
                string fileName = template switch
                {
                    AssetTemplate.LKIT_lights => "lights",
                    AssetTemplate.LKIT_JF_SB_lights => "JF_SB_lights",
                    AssetTemplate.LKIT_jf01_light_kit => "jf01_light_kit",
                    _ => ""
                };
                byte[] data = File.ReadAllBytes(Path.Combine(ArchiveHostDefaults.Current.Resources.ResourcesFolder, fileName));
                var tempRecord = new AssetRecord
                {
                    AssetID = HashId(assetName).Value,
                    AssetType = AssetType.LightKit,
                    AssetName = assetName,
                    AssetFileName = "",
                    Flags = AssetService.AssetFlagsFromAssetType(new AssetKind(AssetType.LightKit), game, platform),
                    Game = GameVersion.BFBB,
                    Platform = Platform.GameCube,
                    Data = data
                };
                var decoded = AssetHost.FromRecord(tempRecord).EvilHopAsset;
                InitIdentity(decoded, assetName);
                return WrapEvilHop(decoded);
            }
            case AssetTemplate.Health_10:
            case AssetTemplate.Health_25:
            case AssetTemplate.Health_50:
            case AssetTemplate.Power_25:
            case AssetTemplate.Power_50:
            case AssetTemplate.Bonus:
            {
                var pickup = CreateDefaultDynamic<INPickupDynamicAsset>(DynamicKind.INPickup);
                InitDynamic(pickup, assetName, version: 1);
                pickup.Physical.Position = ToNumerics(position);
                pickup.Physical.TypeHash = template switch
                {
                    AssetTemplate.Health_10 => 0x66BFB77Bu,
                    AssetTemplate.Health_25 => 0x66BFB803u,
                    AssetTemplate.Health_50 => 0x66BFB987u,
                    AssetTemplate.Power_25 => 0xD4F7394Au,
                    AssetTemplate.Power_50 => 0xD4F73ACEu,
                    AssetTemplate.Bonus => 0x91338C47u,
                    _ => 0u
                };
                return WrapEvilHop(pickup);
            }
            case AssetTemplate.Cauldron_Emitter:
            {
                var pare = CreateDefaultAsset<ParticleEmitterAsset>(AssetType.ParticleEmitter);
                InitBase(pare, assetName);
                pare.Position = ToNumerics(position);
                pare.Flags = (ParticleEmitterAsset.Behavior)0x01;
                pare.Kind = ParticleEmitterAsset.ShapeKind.Circle;
                pare.Shape = new ParticleEmitterShape.Circle { Radius = 0.5f };
                pare.Velocity = new NumVector3(0f, 1f, 0f);
                pare.VelocityAngleVariation = 5.2359879e-002f;
                pare.CullMode = 0x03;
                pare.CullDistanceSquared = 100f;
                pare.InlineProperties = new ParticleEmitterAsset.Properties
                {
                    Count = 0x03,
                    CountVariation = 0x01,
                    Interval = 0.1f,
                    ParSysId = HashId("CAULDRON SYSTEM"),
                    ColorBirth = new Rgba(0x20 / 255f, 0xC8 / 255f, 0x40 / 255f, 1f),
                    ColorDeath = new Rgba(0f, 0x96 / 255f, 0x40 / 255f, 0f),
                    SizeBirth = 0.15f,
                    SizeBirthVariation = 0.05f,
                    SizeDeath = 0.05f,
                    Life = 1.5f,
                    LifeVariation = 0.5f
                };
                return WrapEvilHop(pare);
            }
            case AssetTemplate.Destructible:
            {
                var dest = CreateDefaultAsset<DestructibleAsset>(AssetType.DestructibleAsset);
                InitIdentity(dest, assetName);
                return WrapEvilHop(dest);
            }
            case AssetTemplate.Gust:
            {
                var gust = CreateDefaultAsset<GustAsset>(AssetType.Gust);
                InitBase(gust, assetName);
                gust.Flags = (GustAsset.Behavior)1u;
                gust.Velocity = new NumVector3(0f, 1f, 0f);
                gust.Fade = 0.5f;
                gust.ParticleModifier = 1f;
                return WrapEvilHop(gust);
            }
            case AssetTemplate.Volume_Box:
            case AssetTemplate.Volume_Sphere:
            {
                var volu = CreateDefaultAsset<VolumeAsset>(AssetType.Volume);
                InitBase(volu, assetName);
                volu.PivotX = position.X;
                volu.PivotZ = position.Z;
                if (template == AssetTemplate.Volume_Box)
                {
                    volu.Shape = new VolumeAsset.Bound.Box
                    {
                        Center = ToNumerics(position),
                        Upper = new NumVector3(position.X + 5f, position.Y + 5f, position.Z + 5f),
                        Lower = new NumVector3(position.X - 5f, position.Y - 5f, position.Z - 5f)
                    };
                }
                else
                {
                    volu.Shape = new VolumeAsset.Bound.Sphere
                    {
                        Center = ToNumerics(position),
                        Radius = 5f
                    };
                }
                return WrapEvilHop(volu);
            }
            case AssetTemplate.Duplicator:
            {
                var dupc = CreateDefaultAsset<DuplicatorAsset>(AssetType.Duplicator);
                InitBase(dupc, assetName);
                dupc.InitialSpawn = 1;
                dupc.MaxInGame = 1;
                dupc.MaxToSpawn = 1;
                dupc.SpawnRate = 1f;
                dupc.Physical.TemplateBaseFlags = DefaultBaseFlags;
                dupc.Template.EntityFlags = EntityFlags.Visible;
                dupc.Template.Physical.CollisionFlags = CollisionFlags.PreciseCollision;
                dupc.Template.Position = ToNumerics(position);
                dupc.Template.Scale = NumVector3.One;
                dupc.Template.ColorMultiplier = new Rgba(1f, 1f, 1f, 1f);
                dupc.Template.Physical.SeeThroughSpeed = 255f;
                return WrapEvilHop(dupc);
            }
            case AssetTemplate.Zip_Line:
            {
                var zlin = CreateDefaultAsset<ZipLineAsset>(AssetType.ZipLine);
                InitBase(zlin, assetName);
                zlin.Position = ToNumerics(position);
                return WrapEvilHop(zlin);
            }
            case AssetTemplate.Rubble_Generator:
            {
                var rubble = CreateDefaultDynamic<RubbleGeneratorDynamicAsset>(DynamicKind.RubbleGenerator);
                InitDynamic(rubble, assetName, version: (short)(game >= GameVersion.ROTU ? 8 : 5));
                rubble.Physical.SpawnRate = 2f;
                rubble.Physical.MinVelocity = 10f;
                rubble.Physical.MaxVelocity = 15f;
                return WrapEvilHop(rubble);
            }
            case AssetTemplate.Floating_Block:
            case AssetTemplate.Floating_Block_Spiked:
            case AssetTemplate.Scale_Block:
            case AssetTemplate.Scale_Block_Driven:
            case AssetTemplate.Scale_Block_Spiked_Driven:
            case AssetTemplate.Ice_Block:
            case AssetTemplate.Ice_Block_Spiked:
            case AssetTemplate.Trampoline_Block:
            case AssetTemplate.Trampoline_Block_Driven:
            case AssetTemplate.Trampoline_Block_Spiked_Driven:
            case AssetTemplate.Wooden_Platform:
            case AssetTemplate.Block_Driver:
            {
                var block = CreatePlatformAsset(assetName, position, template);

                if (template is AssetTemplate.Floating_Block_Spiked
                    or AssetTemplate.Ice_Block_Spiked
                    or AssetTemplate.Scale_Block_Spiked_Driven
                    or AssetTemplate.Trampoline_Block_Spiked_Driven)
                {
                    AssetHost spikesHost = GenerateTemplateHost(position, block.Name + "_SPIKES", AssetTemplate.Block_Spikes);
                    SetEvilLinks((EvilBaseAsset)spikesHost.EvilHopAsset,
                        new LegacyLink(game)
                        {
                            EventReceiveTSSM = TSSMEvent.SceneBegin,
                            EventSendTSSM = TSSMEvent.Drivenby,
                            TargetAsset = block.Id.Value,
                            FloatParameter1 = 1f
                        });
                }

                var blockLinks = new List<LegacyLink>();

                if (template is AssetTemplate.Scale_Block_Driven
                    or AssetTemplate.Scale_Block_Spiked_Driven
                    or AssetTemplate.Trampoline_Block_Driven
                    or AssetTemplate.Trampoline_Block_Spiked_Driven)
                {
                    AssetHost driverHost = GenerateTemplateHost(position, block.Name + "_DRIVER", AssetTemplate.Block_Driver);
                    blockLinks.Add(new LegacyLink(game)
                    {
                        EventReceiveTSSM = TSSMEvent.SceneBegin,
                        EventSendTSSM = TSSMEvent.Drivenby,
                        TargetAsset = driverHost.AssetID,
                        FloatParameter1 = 1f
                    });
                }

                if (template is AssetTemplate.Scale_Block
                    or AssetTemplate.Scale_Block_Driven
                    or AssetTemplate.Scale_Block_Spiked_Driven)
                {
                    AssetHost sdfxHost = GenerateTemplateHost(position, block.Name + "_SDFX", AssetTemplate.Scale_Block_Sdfx);
                    var sdfx = (SoundEffectAsset)sdfxHost.EvilHopAsset;
                    sdfx.SoundGroupId = HashId("SHRINK_SGRP");
                    sdfx.AttachId = block.Id;
                    sdfx.Physical.SoundFlags = (SoundEffectAsset.Behavior)4u;

                    AssetHost scriptHost = GenerateTemplateHost(position, block.Name + "_SCRIPT", AssetTemplate.Scale_Block_Script);
                    var script = (ScriptAsset)scriptHost.EvilHopAsset;
                    SetEvilScriptEvents(script,
                        new LegacyLink(game)
                        {
                            Time = 0,
                            EventSendTSSM = TSSMEvent.Run,
                            TargetAsset = block.Id.Value
                        },
                        new LegacyLink(game)
                        {
                            Time = 1,
                            EventSendTSSM = TSSMEvent.Collision_Visible_Off,
                            TargetAsset = block.Id.Value
                        },
                        new LegacyLink(game)
                        {
                            Time = 1,
                            EventSendTSSM = TSSMEvent.Play,
                            TargetAsset = sdfxHost.AssetID
                        });

                    blockLinks.Add(new LegacyLink(game)
                    {
                        EventReceiveTSSM = TSSMEvent.Mount,
                        EventSendTSSM = TSSMEvent.Run,
                        TargetAsset = scriptHost.AssetID
                    });
                }

                if (blockLinks.Count > 0)
                    SetEvilLinks(block, blockLinks.ToArray());

                return WrapEvilHop(block);
            }
            case AssetTemplate.Jsp_Info:
                return WrapLegacy(new AssetJSP_INFO(assetName, game, platform));
            case AssetTemplate.Swarm_Bug:
            {
                var bug = CreateDefaultDynamic<EnemyRATSSwarmBugDynamicAsset>(DynamicKind.EnemyRATSSwarmBug);
                InitEnemyRATSSwarm(bug, assetName, version: 1, position);
                return WrapEvilHop(bug);
            }
            case AssetTemplate.Swarm_Owl:
            {
                var owl = CreateDefaultDynamic<EnemyRATSSwarmOwlDynamicAsset>(DynamicKind.EnemyRATSSwarmOwl);
                InitEnemyRATSSwarm(owl, assetName, version: 1, position);
                return WrapEvilHop(owl);
            }
            case AssetTemplate.Thief:
            {
                AssetHost mvpt = GenerateTemplateHost(position, assetName + "_MP", AssetTemplate.MovePoint, true);
                var thief = CreateDefaultDynamic<EnemyRATSThiefDynamicAsset>(DynamicKind.EnemyRATSThief);
                InitEnemyRATS(thief, assetName, version: 4, position);
                thief.MovePointId = new AssetId(mvpt.AssetID);
                return WrapEvilHop(thief);
            }
            case AssetTemplate.Waiter:
            {
                AssetHost mvpt = GenerateTemplateHost(position, assetName + "_MP", AssetTemplate.MovePoint, true);
                var waiter = CreateDefaultDynamic<EnemyRATSWaiterDynamicAsset>(DynamicKind.EnemyRATSWaiter);
                InitEnemyRATS(waiter, assetName, version: 2, position);
                waiter.MovePointId = new AssetId(mvpt.AssetID);
                return WrapEvilHop(waiter);
            }
            case AssetTemplate.Carryable_Property_Attract:
            {
                var prop = CreateDefaultDynamic<CarryingCarryablePropertyUsePropertyAttractDynamicAsset>(DynamicKind.CarryingCarryablePropertyUsePropertyAttract);
                InitDynamic(prop, assetName, version: 1);
                return WrapEvilHop(prop);
            }
            case AssetTemplate.Carryable_Property_Generic:
            {
                var prop = CreateDefaultDynamic<CarryingCarryablePropertyGenericUsePropertyDynamicAsset>(DynamicKind.CarryingCarryablePropertyGenericUseProperty);
                InitDynamic(prop, assetName, version: 1);
                return WrapEvilHop(prop);
            }
            case AssetTemplate.Carryable_Property_Repel:
            {
                var prop = CreateDefaultDynamic<CarryingCarryablePropertyUsePropertyRepelDynamicAsset>(DynamicKind.CarryingCarryablePropertyUsePropertyRepel);
                InitDynamic(prop, assetName, version: 1);
                return WrapEvilHop(prop);
            }
            case AssetTemplate.Carryable_Property_Swipe:
            {
                var prop = CreateDefaultDynamic<CarryingCarryablePropertyUsePropertySwipeDynamicAsset>(DynamicKind.CarryingCarryablePropertyUsePropertySwipe);
                InitDynamic(prop, assetName, version: 1);
                return WrapEvilHop(prop);
            }
            case AssetTemplate.Checkpoint:
            {
                var checkpoint = CreateDefaultDynamic<CheckpointDynamicAsset>(DynamicKind.Checkpoint);
                InitDynamic(checkpoint, assetName, version: 1);
                return WrapEvilHop(checkpoint);
            }
            case AssetTemplate.Light_Effect:
            {
                var light = CreateDefaultDynamic<EffectLightDynamicAsset>(DynamicKind.EffectLight);
                InitDynamic(light, assetName, version: 2);
                light.Physical.Center = ToNumerics(position);
                light.Physical.Radius = 2f;
                light.Physical.LightEffectSpeed = 1f;
                light.Physical.LightCardScale = 1f;
                return WrapEvilHop(light);
            }
            case AssetTemplate.Light_Effect_Flicker:
            case AssetTemplate.Light_Effect_Strobe:
            {
                AssetHost lightHost = GenerateTemplateHost(position, null, AssetTemplate.Light_Effect);
                var light = (EffectLightDynamicAsset)lightHost.EvilHopAsset;
                if (template == AssetTemplate.Light_Effect_Flicker)
                {
                    var flicker = CreateDefaultDynamic<EffectLightEffectFlickerDynamicAsset>(DynamicKind.EffectLightEffectFlicker);
                    InitDynamic(flicker, assetName, version: 1);
                    flicker.Physical.FlickerFlags = 1u;
                    light.LightEffectId = flicker.Id;
                    return WrapEvilHop(flicker);
                }

                var strobe = CreateDefaultDynamic<EffectLightEffectStrobeDynamicAsset>(DynamicKind.EffectLightEffectStrobe);
                InitDynamic(strobe, assetName, version: 1);
                light.LightEffectId = strobe.Id;
                return WrapEvilHop(strobe);
            }
            case AssetTemplate.Hud_Compass_System:
            {
                var system = CreateDefaultDynamic<HUDCompassSystemDynamicAsset>(DynamicKind.HUDCompassSystem);
                InitDynamic(system, assetName, version: 3);
                return WrapEvilHop(system);
            }
            case AssetTemplate.Hud_Compass_Object:
            {
                var obj = CreateDefaultDynamic<HUDCompassObjectDynamicAsset>(DynamicKind.HUDCompassObject);
                InitDynamic(obj, assetName, version: 1);
                obj.Physical.Location = ToNumerics(position);
                return WrapEvilHop(obj);
            }
            case AssetTemplate.Pole_Swing:
            {
                var pole = CreateDefaultDynamic<ContextObjectPoleSwingDynamicAsset>(DynamicKind.ContextObjectPoleSwing);
                InitDynamic(pole, assetName, version: 1);
                return WrapEvilHop(pole);
            }
            case AssetTemplate.CObject_SpringBoard:
            {
                var spring = CreateDefaultDynamic<ContextObjectSpringboardDynamicAsset>(DynamicKind.ContextObjectSpringboard);
                InitDynamic(spring, assetName, version: 4);
                spring.Physical.Position = ToNumerics(position);
                return WrapEvilHop(spring);
            }
            case AssetTemplate.Tightrope:
            {
                var rope = CreateDefaultDynamic<ContextObjectTightropeDynamicAsset>(DynamicKind.ContextObjectTightrope);
                InitDynamic(rope, assetName, version: 3);
                return WrapEvilHop(rope);
            }
            case AssetTemplate.Bomber:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2Bomber, assetName, position);
            case AssetTemplate.Boss_Underminer_Drill:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2BossUnderminerDrill, assetName, position);
            case AssetTemplate.Boss_Underminer_UM:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2BossUnderminerUM, assetName, position);
            case AssetTemplate.Chicken:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2Chicken, assetName, position);
            case AssetTemplate.Driller:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2Driller, assetName, position);
            case AssetTemplate.Enforcer:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2Enforcer, assetName, position);
            case AssetTemplate.Humanoid:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2Humanoid, assetName, position);
            case AssetTemplate.RotuRat:
                return WrapLegacy(new DynaEnemyIN2Rat(assetName, position));
            case AssetTemplate.RobotTank:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2RobotTank, assetName, position);
            case AssetTemplate.Scientist:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2Scientist, assetName, position);
            case AssetTemplate.Shooter:
                return CreateEnemyIN2Host(DynamicKind.EnemyIN2Shooter, assetName, position);
        }

        ArchiveHostDefaults.Current.Prompts.ShowMessage("Unsupported template");
        return null;
    }

    private AssetHost CreateEnemyIN2Host(DynamicKind dynamicKind, string assetName, Vector3 position)
    {
        var enemy = CreateDefaultDynamic<EnemyIN2DynamicAsset>(dynamicKind);
        InitEnemyIN2(enemy, assetName, version: 1, position);
        return WrapEvilHop(enemy);
    }

    private static CameraAsset CreateCameraAsset(string assetName, Vector3 position, AssetTemplate template)
    {
        if (template == AssetTemplate.Start_Camera)
        {
            var follow = new FollowCameraAsset
            {
                Position = ToNumerics(position),
                Forward = new NumVector3(0f, 0f, 1f),
                Up = new NumVector3(0f, 1f, 0f),
                Left = new NumVector3(1f, 0f, 0f),
                OffsetStartFrames = 30,
                OffsetEndFrames = 45,
                Fov = 85f,
                Distance = -2f,
                Height = 1f,
                RubberBand = 1f
            };
            InitBase(follow, assetName);
            follow.Physical.ValidFlags = 0x0001018Fu;
            return follow;
        }

        var cam = new StaticCameraAsset
        {
            Position = ToNumerics(position),
            Forward = new NumVector3(0f, 0f, 1f),
            Up = new NumVector3(0f, 1f, 0f),
            Left = new NumVector3(1f, 0f, 0f),
            OffsetStartFrames = 30,
            OffsetEndFrames = 45,
            Fov = 100f
        };
        InitBase(cam, assetName);
        cam.Physical.ValidFlags = 0x000101C0u;

        if (template == AssetTemplate.Bus_Stop_Camera)
        {
            cam.Position = new NumVector3(position.X - 7f, position.Y + 2f, position.Z);
            cam.Forward = new NumVector3(1f, 0f, 0f);
            cam.Up = new NumVector3(0f, 1f, 0f);
            cam.Left = new NumVector3(0f, 0f, 1f);
            cam.OffsetStartFrames = 30;
            cam.OffsetEndFrames = 45;
            cam.Fov = 60f;
            cam.TransitionTime = 0.5f;
            cam.Physical.ValidFlags = 0x0001018Fu;
        }

        return cam;
    }

    private static TriggerAsset CreateTriggerAsset(string assetName, Vector3 position, AssetTemplate template)
    {
        var trigger = new TriggerAsset();
        InitEntity(trigger, assetName, position);
        trigger.Physical.CollisionFlags = CollisionFlags.None;
        trigger.ColorMultiplier = new Rgba(1f, 1f, 1f, 0f);
        trigger.Physical.SeeThroughSpeed = 0f;
        trigger.Direction = new NumVector3(0f, 0f, 1f);

        switch (template)
        {
            case AssetTemplate.Box_Trigger:
                trigger.Kind = TriggerAsset.Shape.Box;
                trigger.TriggerPosition0 = new NumVector3(position.X - 5f, position.Y - 5f, position.Z - 5f);
                trigger.TriggerPosition1 = new NumVector3(position.X + 5f, position.Y + 5f, position.Z + 5f);
                break;
            case AssetTemplate.Sphere_Trigger:
            case AssetTemplate.Checkpoint_Set:
            case AssetTemplate.Checkpoint_Invisible:
            case AssetTemplate.Bus_Stop_Trigger:
                trigger.Kind = TriggerAsset.Shape.Sphere;
                trigger.TriggerPosition0 = ToNumerics(position);
                float radius = template == AssetTemplate.Sphere_Trigger ? 10f
                    : template == AssetTemplate.Bus_Stop_Trigger ? 2.5f
                    : 6f;
                trigger.TriggerPosition1 = new NumVector3(radius, 0f, 0f);
                break;
            case AssetTemplate.Cylinder_Trigger:
                trigger.Kind = TriggerAsset.Shape.Cylinder;
                trigger.TriggerPosition0 = ToNumerics(position);
                trigger.TriggerPosition1 = new NumVector3(10f, 5f, 0f);
                break;
        }

        return trigger;
    }

    private static ButtonAsset CreateButtonAsset(string assetName, Vector3 position, AssetTemplate template)
    {
        var button = new ButtonAsset();
        InitEntity(button, assetName, position);

        switch (template)
        {
            case AssetTemplate.Button_Red:
            case AssetTemplate.Button_Red_WithBase:
                button.Physical.ModelId = HashId("button");
                button.PressedModelId = HashId("button_grn");
                button.ActivatedBy = (ButtonAsset.Activators)(
                    (1u << 0) | (1u << 3) | (1u << 4) | (1u << 6) | (1u << 7) | (1u << 14) | (1u << 15));
                button.Motion = new EntityMotion.Mechanism
                {
                    Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                    SlideAxis = EntityMotion.Mechanism.Axis.Y,
                    SlideDistance = -0.2f,
                    SlideTime = 0.5f,
                    SlideDecelTime = 0.2f
                };
                button.Motion.Flags = (EvilHop.Assets.Motion.Behavior)4;
                break;
            case AssetTemplate.Pressure_Plate:
                button.Kind = ButtonAsset.ButtonKind.PressurePlate;
                button.Physical.ModelId = HashId("plate_pressure");
                button.PressedModelId = new AssetId(0xCE7F8131u);
                button.ActivatedBy = (ButtonAsset.Activators)(
                    (1u << 10) | (1u << 12) | (1u << 13) | (1u << 16));
                button.Motion = new EntityMotion.Mechanism
                {
                    Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                    SlideAxis = EntityMotion.Mechanism.Axis.Y,
                    SlideDistance = -0.15f,
                    SlideTime = 0.15f
                };
                button.Motion.Flags = (EvilHop.Assets.Motion.Behavior)4;
                break;
            case AssetTemplate.Red_Button:
                button.Angle = new NumVector3(0f, MathUtil.DegreesToRadians(-90f), 0f);
                button.Kind = (ButtonAsset.ButtonKind)2;
                button.Physical.ModelId = HashId("rbsi0001");
                button.Motion = new EntityMotion.Mechanism
                {
                    Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                    SlideAxis = EntityMotion.Mechanism.Axis.Y,
                    SlideDistance = -0.5f,
                    SlideTime = 0.15f
                };
                button.Motion.Flags = (EvilHop.Assets.Motion.Behavior)4;
                break;
            case AssetTemplate.Red_Button_Smash:
                button.Kind = ButtonAsset.ButtonKind.PressurePlate;
                button.Physical.ModelId = HashId("rbsl0001");
                button.Motion = new EntityMotion.Mechanism
                {
                    Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                    SlideAxis = EntityMotion.Mechanism.Axis.Y,
                    SlideDistance = -0.5f,
                    SlideTime = 0.15f
                };
                button.Motion.Flags = (EvilHop.Assets.Motion.Behavior)4;
                break;
            case AssetTemplate.Floor_Button:
                button.Kind = ButtonAsset.ButtonKind.Latching;
                button.Physical.ModelId = HashId("rbus0001");
                button.Motion = new EntityMotion.Mechanism
                {
                    Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                    SlideAxis = EntityMotion.Mechanism.Axis.Y,
                    SlideDistance = -0.3f,
                    SlideTime = 0.15f
                };
                button.Motion.Flags = (EvilHop.Assets.Motion.Behavior)4;
                break;
            case AssetTemplate.Floor_Button_Smash:
                button.Kind = ButtonAsset.ButtonKind.PressurePlate;
                button.Physical.ModelId = HashId("rbue0001");
                button.Motion = new EntityMotion.Mechanism
                {
                    Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                    SlideAxis = EntityMotion.Mechanism.Axis.Y,
                    SlideDistance = -0.3f,
                    SlideTime = 0.15f
                };
                button.Motion.Flags = (EvilHop.Assets.Motion.Behavior)4;
                break;
            default:
                button.Motion = new EntityMotion.Mechanism();
                break;
        }

        button.Activation = (ButtonAsset.ActivationMethod)(int)button.Kind;
        return button;
    }

    private static NPCAsset CreateNpcAsset(string assetName, Vector3 position, AssetTemplate template)
    {
        var npc = new NPCAsset();
        InitEntity(npc, assetName, position);
        npc.ColorMultiplier = new Rgba(1f, 1f, 1f, 0f);
        npc.Physical.SeeThroughSpeed = 0f;

        npc.ActivateRadius = 5f;
        npc.ActivateFOV = 90f;
        npc.DetectHeight = 2f;
        npc.DetectHeightOffset = 0f;
        npc.SpeedMovement = 2f;
        npc.SpeedPursue = 4f;
        npc.SpeedTurn = 300f;
        npc.PursuitRange = 10f;
        npc.DazedDuration = 5;
        npc.GloatDuration = 3;
        npc.GummedDuration = 5;
        npc.BubbleDuration = 5;
        npc.Hitpoints = 1;
        npc.BehaviorState = 1;
        npc.Physical.VillFlags = unchecked((uint)((1 << 0) | (1 << 1) | (1 << 2) | (1 << 3) | (1 << 4) | (1 << 5) | (1 << 6) | (1 << 31)));
        npc.LobSpeed = 2f;
        npc.LobDurReload = 1f;
        npc.LobRange = 4f;
        npc.LobSalvo = 1;
        npc.LobArcness = -1f;
        npc.LobHeavy = -1f;
        npc.ExtenderRange = 5f;
        npc.ExtenderWidth = 1f;
        npc.ExtenderDuration = 10f;
        npc.ExtenderRate = 2.5f;
        npc.ExtenderReloadTime = 10f;
        npc.Physical.PathAssetId = new AssetId(0xCDCDCDCDu);

        switch (template)
        {
            case AssetTemplate.Caveman:
                npc.Physical.ModelId = HashId("cv.MINF");
                npc.Physical.Subtype = (byte)VillainType.Caveman;
                break;
            case AssetTemplate.Creeper:
                npc.Physical.ModelId = HashId("cr.MINF");
                npc.Physical.Subtype = (byte)VillainType.Creeper;
                break;
            case AssetTemplate.Funland_Robot:
                npc.Physical.ModelId = HashId("ar.MINF");
                npc.Physical.Subtype = (byte)VillainType.FunlandRobot;
                break;
            case AssetTemplate.Gargoyle:
                npc.Physical.ModelId = HashId("ga.MINF");
                npc.Physical.Subtype = (byte)VillainType.Gargoyle;
                npc.ProjectileTypeId = HashId("FIREBALL");
                npc.LobHeavy = 9f;
                break;
            case AssetTemplate.Geronimo:
                npc.Physical.ModelId = HashId("bm.MINF");
                npc.Physical.Subtype = (byte)VillainType.Geronimo;
                break;
            case AssetTemplate.Ghost:
                npc.Physical.ModelId = HashId("gz.MINF");
                npc.Physical.Subtype = (byte)VillainType.Ghost;
                break;
            case AssetTemplate.Ghost_Diver:
                npc.Physical.ModelId = HashId("gd.MINF");
                npc.Physical.Subtype = (byte)VillainType.GhostDiver;
                break;
            case AssetTemplate.Ghost_of_Captain_Moody:
                npc.Physical.ModelId = HashId("cm.MINF");
                npc.Physical.Subtype = (byte)VillainType.GhostOfCaptainMoody;
                break;
            case AssetTemplate.Headless_Specter:
                npc.Physical.ModelId = HashId("hs.MINF");
                npc.Physical.Subtype = (byte)VillainType.HeadlessSpecter;
                break;
            case AssetTemplate.Scarecrow:
                npc.Physical.ModelId = HashId("sw.MINF");
                npc.Physical.Subtype = (byte)VillainType.Scarecrow;
                break;
            case AssetTemplate.Sea_Creature:
                npc.Physical.ModelId = HashId("sc.MINF");
                npc.Physical.Subtype = (byte)VillainType.SeaCreature;
                break;
            case AssetTemplate.Space_Kook:
                npc.Physical.ModelId = HashId("gs.MINF");
                npc.Physical.Subtype = (byte)VillainType.SpaceKook;
                break;
            case AssetTemplate.Tar_Monster:
                npc.Physical.ModelId = HashId("tm.MINF");
                npc.Physical.Subtype = (byte)VillainType.TarMonster;
                npc.ProjectileTypeId = HashId("TARBALL_PROJ");
                npc.LobSpeed = 10f;
                npc.LobDurReload = 1f;
                npc.LobRange = 10f;
                npc.LobSalvo = 1;
                npc.LobArcness = 0.5f;
                npc.LobHeavy = -4f;
                break;
            case AssetTemplate.Witch:
                npc.Physical.ModelId = HashId("wc.MINF");
                npc.Physical.Subtype = (byte)VillainType.Witch;
                break;
            case AssetTemplate.Witch_Doctor:
                npc.Physical.ModelId = HashId("wd.MINF");
                npc.Physical.Subtype = (byte)VillainType.Witch;
                npc.ProjectileTypeId = HashId("FIREBALL");
                npc.LobSpeed = 5f;
                npc.LobDurReload = 2f;
                npc.LobRange = 10f;
                npc.LobHeavy = 7f;
                break;
            case AssetTemplate.Wolfman:
                npc.Physical.ModelId = HashId("wm.MINF");
                npc.Physical.Subtype = (byte)VillainType.Wolfman;
                break;
            case AssetTemplate.Zombie:
                npc.Physical.ModelId = HashId("zz.MINF");
                npc.Physical.Subtype = (byte)VillainType.Zombie;
                break;
            case AssetTemplate.Bat:
                npc.Physical.ModelId = HashId("ba.MINF");
                npc.Physical.Subtype = (byte)VillainType.Bat;
                break;
            case AssetTemplate.Crab:
                npc.Physical.ModelId = HashId("cb.MINF");
                npc.Physical.Subtype = (byte)VillainType.Crab;
                break;
            case AssetTemplate.Flying_Fish:
                npc.Physical.ModelId = HashId("ff.MINF");
                npc.Physical.Subtype = (byte)VillainType.FlyingFish;
                break;
            case AssetTemplate.Rat:
                npc.Physical.ModelId = HashId("rt.MINF");
                npc.Physical.Subtype = (byte)VillainType.Rat;
                break;
            case AssetTemplate.Spider:
                npc.Physical.ModelId = HashId("sp.MINF");
                npc.Physical.Subtype = (byte)VillainType.Spider;
                break;
            case AssetTemplate.Killer_Plant:
                npc.Physical.ModelId = HashId("kp.MINF");
                npc.Physical.Subtype = (byte)VillainType.KillerPlant;
                npc.ActivateRadius = 10f;
                npc.ActivateFOV = 360f;
                npc.ExtenderRange = 7f;
                npc.ExtenderWidth = 1.5f;
                npc.ExtenderDuration = 3f;
                npc.ExtenderRate = 5f;
                npc.ExtenderReloadTime = 3f;
                break;
            case AssetTemplate.Groundskeeper:
                npc.Physical.ModelId = HashId("gr.MINF");
                npc.Physical.Subtype = (byte)VillainType.Groundskeeper;
                break;
            case AssetTemplate.Holly:
                npc.Physical.ModelId = HashId("ho.MINF");
                npc.Physical.Subtype = (byte)VillainType.Holly;
                break;
        }

        return npc;
    }

    private static PlatformAsset CreatePlatformAsset(string assetName, Vector3 position, AssetTemplate template)
    {
        var plat = new PlatformAsset
        {
            Motion = new EntityMotion.Mechanism()
        };
        InitEntity(plat, assetName, position);
        plat.Physical.PlatformType = PlatformType.Mechanism;
        plat.Physical.PlatformFlags = PlatformAsset.Behavior.Solid;

        switch (template)
        {
            case AssetTemplate.Hovering_Platform:
                plat.Physical.ModelId = new AssetId(0x335EE0C8u);
                plat.Physical.AnimListId = new AssetId(0x730847B6u);
                plat.Motion = new PlatformMotion.FullyManipulable();
                break;
            case AssetTemplate.Texas_Hitch_Platform:
            case AssetTemplate.Swinger:
                plat.Physical.ModelId = HashId("trailer_hitch");
                break;
            case AssetTemplate.Springboard:
                plat.Physical.ModelId = new AssetId(0x55E9EAB5u);
                plat.Physical.AnimListId = new AssetId(0x7AAA99BBu);
                plat.Physical.PlatformType = PlatformType.Springboard;
                plat.Motion = new PlatformMotion.Springboard
                {
                    JumpHeights = [10f, 10f, 10f],
                    BounceHeight = 10f,
                    SpringAnimationId = new AssetId(0x6DAE0759u),
                    IdleAnimationId = new AssetId(0xBC4A9A5Fu),
                    JumpDirection = new NumVector3(0f, 1f, 0f)
                };
                break;
            case AssetTemplate.CollapsePlatform_Planktopolis:
            case AssetTemplate.CollapsePlatform_ThugTug:
            case AssetTemplate.CollapsePlatform_Spongeball:
                plat.Physical.PlatformType = PlatformType.Breakaway;
                plat.Physical.AnimListId = new AssetId(0x7A9BF321u);
                if (template == AssetTemplate.CollapsePlatform_Planktopolis)
                    plat.Physical.ModelId = new AssetId(0x6F462432u);
                else if (template == AssetTemplate.CollapsePlatform_ThugTug)
                {
                    plat.Physical.AnimListId = new AssetId(0x62C6520Fu);
                    plat.Physical.ModelId = new AssetId(0xED7F1021u);
                }
                else
                    plat.Physical.ModelId = new AssetId(0x1A38B9ABu);
                plat.Motion = new PlatformMotion.Breakaway
                {
                    BreakDelay = template == AssetTemplate.CollapsePlatform_Spongeball ? 0.4f : 1f,
                    ResetDelay = 3f,
                    BreakFlags = (PlatformMotion.Breakaway.BreakawayBehavior)1u,
                    CollisionOffTime = 0.1f
                };
                break;
            case AssetTemplate.Flower_Dig:
                plat.EntityFlags = EntityFlags.None;
                plat.Physical.ModelId = HashId("path_dig_C.MINF");
                plat.Physical.PlatformType = PlatformType.ExtendRetract;
                var er = new EntityMotion.ExtendRetract
                {
                    RetractPosition = ToNumerics(position)
                };
                er.Flags = (EvilHop.Assets.Motion.Behavior)4;
                plat.Motion = er;
                break;
            case AssetTemplate.Floating_Block:
            case AssetTemplate.Floating_Block_Spiked:
                plat.Scale = new NumVector3(1.9f, 1.9f, 1.9f);
                plat.Motion = new EntityMotion.Mechanism
                {
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                    ScaleAmount = 1f,
                    ScaleDuration = 1f
                };
                plat.Physical.ModelId = HashId("block_basic");
                plat.Physical.SurfaceId = HashId("WALLHANG_SURF");
                plat.Physical.CollisionFlags = (CollisionFlags)0x82;
                break;
            case AssetTemplate.Scale_Block:
            case AssetTemplate.Scale_Block_Driven:
            case AssetTemplate.Scale_Block_Spiked_Driven:
                plat.Scale = new NumVector3(1.9f, 1.9f, 1.9f);
                var scaleMech = new EntityMotion.Mechanism
                {
                    Movement = (EntityMotion.Mechanism.Sequence)5,
                    Loop = (EntityMotion.Mechanism.LoopBehavior)2,
                    ScaleAxis = 6,
                    ScaleAmount = 0.01f,
                    ScaleDuration = 1f
                };
                scaleMech.Flags = (EvilHop.Assets.Motion.Behavior)4;
                plat.Motion = scaleMech;
                plat.Physical.ModelId = HashId("block_scale");
                plat.Physical.SurfaceId = HashId("WALLHANG_SURF");
                plat.Physical.CollisionFlags = (CollisionFlags)0x82;
                break;
            case AssetTemplate.Ice_Block:
            case AssetTemplate.Ice_Block_Spiked:
                plat.Scale = new NumVector3(1.9f, 1.9f, 1.9f);
                plat.Motion = new EntityMotion.Mechanism
                {
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                    ScaleAmount = 1f,
                    ScaleDuration = 1f
                };
                plat.Physical.ModelId = HashId("block_ice");
                plat.Physical.SurfaceId = HashId("ICE_SURF");
                plat.Physical.CollisionFlags = (CollisionFlags)0x82;
                break;
            case AssetTemplate.Trampoline_Block:
            case AssetTemplate.Trampoline_Block_Driven:
            case AssetTemplate.Trampoline_Block_Spiked_Driven:
                plat.Scale = new NumVector3(1.9f, 1.9f, 1.9f);
                plat.Physical.PlatformType = PlatformType.Springboard;
                plat.Motion = new PlatformMotion.Springboard
                {
                    JumpHeights = [18f, 18f, 18f],
                    BounceHeight = 18f,
                    SpringAnimationId = new AssetId(0x6B68D5DBu),
                    IdleAnimationId = new AssetId(0x6B68D5DBu),
                    JumpDirection = new NumVector3(0f, 1f, 0f),
                    SpringFlags = (PlatformMotion.Springboard.LockingBehavior)1u
                };
                plat.Physical.ModelId = HashId("block_spring");
                break;
            case AssetTemplate.Block_Driver:
                plat.Scale = NumVector3.One;
                plat.Motion = new EntityMotion.Mechanism
                {
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart
                };
                plat.Physical.ModelId = HashId("block_basic");
                plat.EntityFlags = EntityFlags.None;
                plat.Physical.CollisionFlags = CollisionFlags.None;
                plat.Physical.PlatformFlags = PlatformAsset.Behavior.None;
                break;
            case AssetTemplate.Wooden_Platform:
                plat.Scale = new NumVector3(0.6f, 0.6f, 0.6f);
                plat.Physical.ModelId = HashId("fb_platform");
                plat.Physical.SurfaceId = HashId("WALLHANG_SURF");
                plat.Physical.CollisionFlags = (CollisionFlags)0x82;
                break;
        }

        return plat;
    }

    private static SimpleObjectAsset CreateSimpleObjectAsset(string assetName, Vector3 position, AssetTemplate template)
    {
        var simp = new SimpleObjectAsset();
        InitEntity(simp, assetName, position);
        simp.Physical.AnimationSpeed = 1f;
        simp.Physical.Collision = (SimpleObjectAsset.CollisionKind)2;

        switch (template)
        {
            case AssetTemplate.Bungee_Hook_SIMP:
                simp.Physical.ModelId = HashId("bungee_hook");
                simp.Physical.Collision = SimpleObjectAsset.CollisionKind.None;
                break;
            case AssetTemplate.Bus_Stop:
                simp.Physical.ModelId = HashId("bus_stop");
                simp.Scale = new NumVector3(2f, 2f, 2f);
                break;
            case AssetTemplate.Bus_Stop_BusSimp:
                simp.Position = new NumVector3(position.X - 3f, position.Y, position.Z);
                simp.EntityFlags = EntityFlags.None;
                simp.Physical.CollisionFlags = CollisionFlags.None;
                simp.Physical.Collision = SimpleObjectAsset.CollisionKind.None;
                simp.Physical.ModelId = HashId("bus_bind");
                simp.Physical.AnimListId = HashId("BUSSTOP_ANIMLIST_01");
                break;
            case AssetTemplate.Bus_Stop_Lights:
                simp.Physical.ModelId = HashId("bus_stop_lights");
                simp.Scale = new NumVector3(2f, 2f, 2f);
                simp.EntityFlags = EntityFlags.None;
                simp.Physical.CollisionFlags = CollisionFlags.None;
                simp.Physical.Collision = SimpleObjectAsset.CollisionKind.None;
                break;
            case AssetTemplate.Checkpoint_SIMP:
                simp.Scale = new NumVector3(0.75f, 0.75f, 0.75f);
                simp.Physical.ModelId = HashId("checkpoint_bind");
                simp.Physical.AnimListId = HashId("CHECKPOINT_ANIMLIST_01");
                break;
            case AssetTemplate.Checkpoint_SIMP_TSSM:
                simp.Physical.ModelId = HashId("checkpoint_bind");
                simp.Physical.AnimListId = HashId("CHECKPOINT_ANIM");
                simp.Physical.CollisionFlags = (CollisionFlags)0x22;
                simp.Physical.SimpleFlags = (SimpleObjectAsset.Behavior)0x08;
                break;
            case AssetTemplate.Pressure_Plate_Base:
                simp.Physical.ModelId = HashId("plate_pressure_base");
                break;
            case AssetTemplate.Taxi_Stand:
                simp.Physical.ModelId = HashId("taxi_stand");
                break;
            case AssetTemplate.Texas_Hitch:
            case AssetTemplate.Swinger:
                simp.Physical.ModelId = HashId("trailer_hitch");
                break;
            case AssetTemplate.Throw_Fruit:
                simp.Physical.ModelId = HashId("fruit_throw.MINF");
                break;
            case AssetTemplate.Freezy_Fruit:
                simp.Physical.ModelId = HashId("fruit_freezy_bind.MINF");
                break;
            case AssetTemplate.Throw_Fruit_Base:
                simp.Physical.ModelId = HashId("fruit_throw_base");
                simp.Physical.Collision = SimpleObjectAsset.CollisionKind.None;
                break;
            case AssetTemplate.Red_Button_Base:
                simp.Physical.ModelId = HashId("rbsi0002");
                simp.Angle = new NumVector3(0f, MathUtil.DegreesToRadians(-90f), 0f);
                break;
            case AssetTemplate.Floor_Button_Base:
                simp.Physical.ModelId = HashId("rbus0002");
                break;
            case AssetTemplate.Red_Button_Smash_Base:
                simp.Physical.ModelId = HashId("rbsl0002");
                break;
            case AssetTemplate.Floor_Button_Smash_Base:
                simp.Physical.ModelId = HashId("rbue0002");
                break;
            case AssetTemplate.Cauldron:
                simp.Physical.ModelId = HashId("rcue0001");
                simp.Physical.SurfaceId = HashId("SCARE");
                break;
            case AssetTemplate.Flower:
                simp.Physical.ModelId = HashId("dig_flower_bind");
                simp.Physical.AnimListId = HashId("DIG_ANIM_TABLE");
                simp.Physical.CollisionFlags = (CollisionFlags)0x03;
                simp.Physical.Collision = SimpleObjectAsset.CollisionKind.None;
                break;
            case AssetTemplate.Block_Spikes:
                simp.Scale = new NumVector3(1.9f, 1.9f, 1.9f);
                simp.Physical.ModelId = HashId("block_spikes");
                simp.Physical.SurfaceId = HashId("SPIKE_SURF");
                simp.Physical.SimpleFlags = (SimpleObjectAsset.Behavior)0x08;
                break;
            case AssetTemplate.Button_Red_Base:
                simp.Physical.ModelId = HashId("button_base");
                break;
        }

        return simp;
    }

    private SoundFXAsset CreateSoundFXAsset(string assetName, Vector3 position, AssetTemplate template)
    {
        var sfx = new SoundFXAsset();
        InitBase(sfx, assetName);
        sfx.Position = ToNumerics(position);

        if (template == AssetTemplate.SFX_OnRadius)
        {
            sfx.Physical.SFXFlags = (SoundFXAsset.Behavior)0x01C2;
            SetEvilLinks(sfx,
                new LegacyLink(game)
                {
                    TargetAsset = sfx.Id.Value,
                    EventReceiveBFBB = BFBBEvent.SceneBegin,
                    EventSendBFBB = BFBBEvent.Play
                });
        }
        else if (template == AssetTemplate.SFX_OnEvent)
        {
            sfx.Physical.SFXFlags = (SoundFXAsset.Behavior)0x01C0;
        }

        sfx.FrequencyMultiplier = 1f;
        sfx.Priority = 128;
        sfx.Volume = 91;
        sfx.InnerRadius = 5f;
        sfx.OuterRadius = 10f;

        if (template == AssetTemplate.Cauldron_Sfx)
        {
            sfx.Physical.SFXFlags = (SoundFXAsset.Behavior)0x01CA;
            sfx.SoundId = HashId("cauldron_loop1");
            sfx.Volume = 100;
            sfx.InnerRadius = 20f;
            sfx.OuterRadius = 0f;
            SetEvilLinks(sfx,
                new LegacyLink(game)
                {
                    TargetAsset = sfx.Id.Value,
                    EventReceiveScooby = N100FEvent.SceneBegin,
                    EventSendScooby = N100FEvent.Play
                });
        }

        return sfx;
    }

    private static LightAsset CreateLightAsset(string assetName, Vector3 position, AssetTemplate template)
    {
        var lite = new LightAsset();
        InitBase(lite, assetName);
        lite.Position = ToNumerics(position);
        lite.Color = new Rgba(1f, 1f, 1f, 1f);
        lite.Radius = 10f;

        if (template == AssetTemplate.Cauldron_Light)
        {
            lite.Kind = (LightAsset.Shape)3;
            lite.Effect = LightAsset.Pattern.Cauldron;
            lite.Flags = (LightAsset.Behavior)55u;
            lite.Direction = new NumVector3(0f, 1f, 0f);
            lite.ConeAngle = 45f;
            lite.Radius = 5f;
            lite.Color = new Rgba(0.250980f, 0.917647f, 0.082353f, 1f);
        }

        return lite;
    }

    private PickupAsset CreatePickupAsset(string assetName, Vector3 position, AssetTemplate template)
    {
        bool persistent = false;
        uint pickupHash = 0;
        short pickupValue = 4;
        PickupAsset.Behavior flags = game != GameVersion.N100F
            ? PickupAsset.Behavior.EnabledOnStart
            : PickupAsset.Behavior.None;

        switch (template)
        {
            case AssetTemplate.Shiny_Red: pickupHash = 0x7C8AC53Eu; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Shiny_Yellow: pickupHash = 0xB3D6283Bu; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Shiny_Green: pickupHash = 0x079A0734u; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Shiny_Blue: pickupHash = 0x6D4A4181u; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Shiny_Purple: pickupHash = 0xFA607BCBu; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Underwear: pickupHash = 0x28F55613u; break;
            case AssetTemplate.Spatula: pickupHash = 0x8BDFE8DDu; persistent = true; break;
            case AssetTemplate.Sock: pickupHash = 0x74B46F24u; persistent = true; break;
            case AssetTemplate.Spongeball: pickupHash = 0xF09A1415u; flags = PickupAsset.Behavior.EnabledOnStart | PickupAsset.Behavior.ReappearAfterCollecting; break;
            case AssetTemplate.Golden_Underwear: pickupHash = 0xF650DA2Eu; persistent = true; break;
            case AssetTemplate.Artwork: pickupHash = 0x18140B10u; persistent = true; break;
            case AssetTemplate.Steering_Wheel: pickupHash = 0x4C67C832u; persistent = true; break;
            case AssetTemplate.Power_Crystal: pickupHash = 0xFE7A89BBu; persistent = true; break;
            case AssetTemplate.Smelly_Sundae: pickupHash = 0x6A779454u; break;
            case AssetTemplate.Manliness_Red: pickupHash = 0x7C134517u; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Manliness_Yellow: pickupHash = 0xFA454C5Au; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Manliness_Green: pickupHash = 0xA869F4D9u; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Manliness_Blue: pickupHash = 0x7BB95F4Cu; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Manliness_Purple: pickupHash = 0x3C48E68Au; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Krabby_Patty: pickupHash = 0xACC4FBD1u; break;
            case AssetTemplate.Goofy_Goober_Token: pickupHash = 0x60F808B7u; persistent = true; break;
            case AssetTemplate.Treasure_Chest: pickupHash = 0xA613E48Au; persistent = true; break;
            case AssetTemplate.Nitro: pickupHash = 0x630BD71Au; flags = PickupAsset.Behavior.EnabledOnStart | PickupAsset.Behavior.ReappearAfterCollecting; break;
            case AssetTemplate.Scooby_Snack: pickupHash = 0xA19FB2BCu; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Snack_Box: pickupHash = 0xBBE326ECu; persistent = AssetPKUP.persistentShinies; break;
            case AssetTemplate.Save_Point: pickupHash = 0x3842735Cu; persistent = true; break;
            case AssetTemplate.Warp_Gate: pickupHash = 0xE16EE363u; persistent = true; pickupValue = 0; break;
            case AssetTemplate.Snack_Gate: pickupHash = 0x25E4C286u; persistent = true; pickupValue = 0; break;
            case AssetTemplate.Key: pickupHash = 0x6F24CBD8u; break;
            case AssetTemplate.Clue: pickupHash = 0xDEC3B628u; persistent = true; break;
            case AssetTemplate.Gum: pickupHash = 0xE80B345Fu; break;
            case AssetTemplate.Gum_Pack: pickupHash = 0x9CAACD2Fu; persistent = true; break;
            case AssetTemplate.Soap: pickupHash = 0xDA8B4640u; break;
            case AssetTemplate.Soap_Pack: pickupHash = 0x15AC3C90u; persistent = true; break;
            case AssetTemplate.Sandwich: pickupHash = 0xDF2B6501u; break;
            case AssetTemplate.Turkey: pickupHash = 0xC729266Bu; break;
            case AssetTemplate.Ice_Cream: pickupHash = 0x9F257364u; break;
            case AssetTemplate.Hamburger: pickupHash = 0x48C67C0Cu; break;
            case AssetTemplate.Cake: pickupHash = 0x322226D1u; break;
            case AssetTemplate.Shovel: pickupHash = 0xA9D3F180u; persistent = true; break;
            case AssetTemplate.Springs: pickupHash = 0x36A529FAu; persistent = true; break;
            case AssetTemplate.Slippers: pickupHash = 0xF67E0CFFu; persistent = true; break;
            case AssetTemplate.Lampshade: pickupHash = 0x597E7EC4u; persistent = true; break;
            case AssetTemplate.Helmet: pickupHash = 0x731AF2B3u; persistent = true; break;
            case AssetTemplate.Knight_Helmet: pickupHash = 0x4B674863u; persistent = true; break;
            case AssetTemplate.Boots: pickupHash = 0x762BF547u; persistent = true; break;
            case AssetTemplate.Super_Smash: pickupHash = 0x8DE96F8Eu; persistent = true; break;
            case AssetTemplate.Plungers: pickupHash = 0x36302F2Du; persistent = true; break;
            case AssetTemplate.Super_Sonic_Smash: pickupHash = 0xC69693F0u; persistent = true; break;
            case AssetTemplate.Umbrella: pickupHash = 0xDB0201DDu; persistent = true; break;
            case AssetTemplate.Gum_Machine: pickupHash = 0xB296AAA2u; persistent = true; break;
            case AssetTemplate.Soap_Bubble: pickupHash = 0xD1840C2Bu; persistent = true; break;
        }

        var pkup = new PickupAsset
        {
            Kind = (PickupAsset.PickupKind)(byte)(pickupHash >> 24),
            Flags = flags,
            PickupHash = pickupHash,
            PickupValue = pickupValue
        };
        InitEntity(
            pkup,
            assetName,
            new Vector3(position.X, position.Y + 0.5f, position.Z),
            persistent ? DefaultBaseFlags | BaseAssetFlags.Persistent : DefaultBaseFlags);
        pkup.Physical.ModelId = game >= GameVersion.Incredibles
            ? new AssetId(0x94E25463u)
            : HashId(pkupsMinfName);
        return pkup;
    }

    private static VillainAsset CreateVillainAsset(string assetName, Vector3 position, AssetTemplate template, uint mvptAssetId)
    {
        var vil = new VillainAsset
        {
            MovePointId = new AssetId(mvptAssetId)
        };
        InitEntity(vil, assetName, position);

        (string modelName, NpcType_BFBB npcType) = template switch
        {
            AssetTemplate.Wooden_Tiki => ("tiki_wooden_bind.MINF", NpcType_BFBB.tiki_wooden_bind),
            AssetTemplate.Floating_Tiki => ("tiki_lovey_dovey_bind.MINF", NpcType_BFBB.tiki_lovey_dovey_bind),
            AssetTemplate.Thunder_Tiki => ("tiki_thunder_bind.MINF", NpcType_BFBB.tiki_thunder_bind),
            AssetTemplate.Shhh_Tiki => ("tiki_shhhh_bind.MINF", NpcType_BFBB.tiki_shhhh_bind),
            AssetTemplate.Stone_Tiki => ("tiki_stone_bind.MINF", NpcType_BFBB.tiki_stone_bind),
            AssetTemplate.Fodder => ("robot_0a_fodder_bind.MINF", NpcType_BFBB.robot_0a_fodder_bind),
            AssetTemplate.Hammer => ("ham_bind.MINF", NpcType_BFBB.ham_bind),
            AssetTemplate.TarTar => ("robot_tar_bind.MINF", NpcType_BFBB.robot_tar_bind),
            AssetTemplate.ChompBot => ("robot_0a_chomper_bind.MINF", NpcType_BFBB.robot_0a_chomper_bind),
            AssetTemplate.GLove => ("g_love_bind.MINF", NpcType_BFBB.g_love_bind),
            AssetTemplate.Chuck or AssetTemplate.Chuck_Trigger => ("robot_chuck_bind.MINF", NpcType_BFBB.robot_chuck_bind),
            AssetTemplate.Monsoon or AssetTemplate.Monsoon_Trigger => ("robot_4a_monsoon_bind.MINF", NpcType_BFBB.robot_4a_monsoon_bind),
            AssetTemplate.Sleepytime or AssetTemplate.Sleepytime_Moving => ("robot_sleepy-time_bind.MINF", NpcType_BFBB.robot_sleepytime_bind),
            AssetTemplate.Arf => ("robot_arf_bind.MINF", NpcType_BFBB.robot_arf_bind),
            AssetTemplate.ArfDog => ("robot_arf_dog_bind.MINF", NpcType_BFBB.robot_arf_dog_bind),
            AssetTemplate.BombBot => ("robot_0a_bomb_bind.MINF", NpcType_BFBB.robot_0a_bomb_bind),
            AssetTemplate.Tubelet => ("tubelet_bind.MINF", NpcType_BFBB.tubelet_bind),
            AssetTemplate.TubeletSlave => ("tubelet_slave_bind.MINF", NpcType_BFBB.tubelet_slave_bind),
            AssetTemplate.BzztBot => ("robot_0a_bzzt_bind.MINF", NpcType_BFBB.robot_0a_bzzt_bind),
            AssetTemplate.Slick or AssetTemplate.Slick_Trigger => ("robot_9a_bind.MINF", NpcType_BFBB.robot_9a_bind),
            AssetTemplate.Jellyfish_Pink => ("jellyfish_pink_bind.MINF", NpcType_BFBB.jellyfish_pink_bind),
            AssetTemplate.Jellyfish_Blue => ("jellyfish_blue_bind.MINF", NpcType_BFBB.jellyfish_blue_bind),
            AssetTemplate.Duplicatotron => ("duplicatotron1000_bind.MINF", NpcType_BFBB.duplicatotron1000_bind),
            _ => (null, (NpcType_BFBB)0)
        };

        if (modelName != null)
        {
            vil.Physical.ModelId = HashId(modelName);
            vil.NpcModelId = new AssetId((uint)npcType);
        }

        return vil;
    }

    private static uint GetEnemyStandardType(AssetTemplate template) => template switch
    {
        AssetTemplate.Fogger_GoofyGoober => (uint)EnemyStandardType.fogger_gg_bind,
        AssetTemplate.Fogger_Desert => (uint)EnemyStandardType.fogger_de_bind,
        AssetTemplate.Fogger_ThugTug => (uint)EnemyStandardType.fogger_tt_bind,
        AssetTemplate.Fogger_Trench => (uint)EnemyStandardType.fogger_tr_bind,
        AssetTemplate.Fogger_Junkyard => (uint)EnemyStandardType.fogger_jk_bind,
        AssetTemplate.Fogger_Planktopolis => (uint)EnemyStandardType.fogger_pt_bind,
        AssetTemplate.Fogger_v1 => (uint)EnemyStandardType.fogger_v1_bind,
        AssetTemplate.Fogger_v2 => (uint)EnemyStandardType.fogger_v2_bind,
        AssetTemplate.Fogger_v3 => (uint)EnemyStandardType.fogger_v3_bind,
        AssetTemplate.Slammer_GoofyGoober => (uint)EnemyStandardType.slammer_v1_bind,
        AssetTemplate.Slammer_Desert => (uint)EnemyStandardType.slammer_des_bind,
        AssetTemplate.Slammer_ThugTug => (uint)EnemyStandardType.slammer_v3_bind,
        AssetTemplate.Spinner_ThugTug => (uint)EnemyStandardType.spinner_v1_bind,
        AssetTemplate.Spinner_Junkyard => (uint)EnemyStandardType.spinner_v2_bind,
        AssetTemplate.Spinner_Planktopolis => (uint)EnemyStandardType.spinner_v3_bind,
        AssetTemplate.Minimerv => (uint)EnemyStandardType.minimerv_v1_bind,
        AssetTemplate.Mervyn => (uint)EnemyStandardType.mervyn_v3_bind,
        AssetTemplate.Flinger_Desert => (uint)EnemyStandardType.flinger_v1_bind,
        AssetTemplate.Flinger_Trench => (uint)EnemyStandardType.flinger_v2_bind,
        AssetTemplate.Flinger_Junkyard => (uint)EnemyStandardType.flinger_v3_bind,
        AssetTemplate.Popper_Trench => (uint)EnemyStandardType.popper_v1_bind,
        AssetTemplate.Popper_Planktopolis => (uint)EnemyStandardType.popper_v3_bind,
        _ => 0u
    };
}
