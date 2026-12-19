using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilLink = EvilHop.Assets.Link;
using LegacyBaseAsset = IndustrialPark.Assets.BaseAsset;
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;
using LegacyLink = IndustrialPark.Assets.Link;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles BFBB spatula/shiny gates, BFBB/Movie cutscene disabling, final boss cutscene removal,
    /// Treedome fix, and opening teleport boxes.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class GateAndCutscenePass
    {
        private readonly IRandomizerArchiveContext context;

        public GateAndCutscenePass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool OpenTeleportBoxes()
        {
            var teleportBoxes = context.GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Teleport));
            if (teleportBoxes.Count == 0)
                return false;

            var dispatcherHost = context.PlaceTemplateHost(AssetTemplate.Dispatcher, "IP_TELEBOX");
            context.MutateHost<DispatcherAsset>(
                dispatcherHost,
                dispatcher =>
                {
                    dispatcher.Links.Clear();
                    foreach (var box in teleportBoxes)
                    {
                        dispatcher.Links.Add(CreateEvilLink(
                            BFBBEvent.SceneBegin,
                            BFBBEvent.OpenTBox,
                            box.AssetID));
                    }
                });

            return true;
        }

        public bool DisableCutscenes()
        {
            switch (context.LevelName)
            {
                case "bb01":
                    SetBaseAssetEnabled(BKDRHash.Calculate("GLOVE_INTRO_DISP"), false);
                    SetBaseAssetEnabled(BKDRHash.Calculate("GLOVE_INTRO_TRIG"), false);
                    return true;

                case "bb02":
                    SetBaseAssetEnabled(BKDRHash.Calculate("CHUCK_CINEMATIC_OFF_DISP"), false);
                    return true;

                case "bc01":
                    SetBaseAssetEnabled(BKDRHash.Calculate("ARF_INTRO_TRIG_DISP"), false);
                    return true;

                case "gl01":
                    SetBaseAssetEnabled(BKDRHash.Calculate("MONSOON_INTRO_TRIG"), false);
                    return true;

                case "gy01":
                    SetBaseAssetEnabled(BKDRHash.Calculate("SLICK_INTRO_TRIG_DISP'"), false);
                    return true;

                case "jf01":
                    RemoveFirstBfbbPreloadLink(BKDRHash.Calculate("JF01_FLYTHOUGH_WIDGET"));
                    SetBaseAssetEnabled(BKDRHash.Calculate("SWCINEMA_DISP_01"), true);
                    SetBaseAssetEnabled(BKDRHash.Calculate("HAMMERCINEMA_DISP_01"), true);
                    return true;

                case "jf03":
                    SetBaseAssetEnabled(BKDRHash.Calculate("TARTAR_CUTSCENE_OFF_DISP"), true);
                    return true;

                case "kf01":
                {
                    uint kf01csnm = BKDRHash.Calculate("TUBELET_CUTSCENE_MGR");
                    uint kf01fly = BKDRHash.Calculate("KF01_FLYTHOUGH_WIDGET");

                    List<EvilLink> csnmEvilLinks = null;
                    List<LegacyLink> csnmLegacyLinks = null;

                    if (context.TryGetHost(kf01csnm, out var csnmHost))
                    {
                        TryGetHostLinksAsEvil(csnmHost, out csnmEvilLinks);
                        TryGetHostLinksAsLegacy(context, csnmHost, out csnmLegacyLinks);
                    }

                    context.MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                        kf01fly,
                        evilFly =>
                        {
                            if (csnmEvilLinks != null)
                            {
                                foreach (var link in csnmEvilLinks)
                                    evilFly.Links.Add(CloneEvilLink(link));
                            }

                            for (int i = 0; i < evilFly.Links.Count; i++)
                            {
                                if (evilFly.Links[i].SourceEvent == (short)BFBBEvent.Done)
                                    evilFly.Links[i].SourceEvent = (short)BFBBEvent.Stop;
                                else if (evilFly.Links[i].DestinationEvent == (short)BFBBEvent.Preload)
                                    evilFly.Links.RemoveAt(i--);
                            }
                        },
                        legacyFly =>
                        {
                            var flyLinks = legacyFly.Links.ToList();
                            if (csnmLegacyLinks != null)
                                flyLinks.AddRange(csnmLegacyLinks.Select(l => l.Clone()));

                            for (int i = 0; i < flyLinks.Count; i++)
                            {
                                if (flyLinks[i].EventReceiveBFBB == BFBBEvent.Done)
                                    flyLinks[i].EventReceiveBFBB = BFBBEvent.Stop;
                                else if (flyLinks[i].EventSendBFBB == BFBBEvent.Preload)
                                    flyLinks.RemoveAt(i--);
                            }

                            legacyFly.Links = flyLinks.ToArray();
                        });

                    return true;
                }

                case "rb01":
                    RemoveFirstBfbbPreloadLink(BKDRHash.Calculate("RB01_FLYTHOUGH_WIDGET"));
                    context.MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                        BKDRHash.Calculate("SLEEPY_DESP_02"),
                        evil => evil.IsPersistent = false,
                        legacy => legacy.StateIsPersistent = false);
                    return true;
            }

            return false;
        }

        public bool DisableCutscenesMovie()
        {
            switch (context.LevelName)
            {
                case "b101":
                {
                    uint frenchNarrId = BKDRHash.Calculate("FRENCH_NARR2PORTAL_SCRIPT");
                    context.MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                        BKDRHash.Calculate("AUTOSAVE_DONE_DISP"),
                        evil =>
                        {
                            if (evil.Links.Count > 0)
                            {
                                evil.Links[0].DestinationEvent = (short)TSSMEvent.Run;
                                evil.Links[0].DestinationAssetId = new AssetId(frenchNarrId);
                            }
                        },
                        legacy =>
                        {
                            var links = legacy.Links;
                            if (links.Length > 0)
                            {
                                links[0].EventSendTSSM = TSSMEvent.Run;
                                links[0].TargetAsset = "FRENCH_NARR2PORTAL_SCRIPT";
                                legacy.Links = links;
                            }
                        });

                    context.MutateHostById<ScriptAsset>(
                        BKDRHash.Calculate("BOSS_DEATH_HAVE_TOKEN_SCRIPT"),
                        script =>
                        {
                            if (script.Events.Count > 0)
                            {
                                script.Events[0].ParamEvent = (uint)TSSMEvent.Run;
                                script.Events[0].WidgetId = new AssetId(frenchNarrId);
                            }
                        });

                    uint frogFishId = BKDRHash.Calculate("FROG_FISH_NME");
                    context.MutateHostById<DispatcherAsset>(
                        BKDRHash.Calculate("CIN_PLAY_DISP"),
                        dpat =>
                        {
                            if (dpat.Links.Count > 0)
                            {
                                dpat.Links[0].DestinationEvent = (short)TSSMEvent.BossStageSet;
                                dpat.Links[0].DestinationAssetId = new AssetId(frogFishId);
                            }
                        });

                    return true;
                }

                case "b201":
                {
                    uint introDispId = BKDRHash.Calculate("INTRO_CINE_DISP_01");
                    if (context.ContainsAsset(introDispId))
                        context.RemoveAsset(introDispId);

                    context.MutateHostById<ScriptAsset>(
                        BKDRHash.Calculate("PRE_END_CUTSCENE_SCRIPT"),
                        script =>
                        {
                            if (script.Events.Count > 6)
                                script.Events[6].ParamEvent = (uint)TSSMEvent.Done;
                        });

                    return true;
                }
            }

            return false;
        }

        public bool FixTreedome()
        {
            if (context.LevelName != "hb01")
                return false;

            var spatulaHost = context.PlaceTemplateHost(AssetTemplate.Spatula, "SPATULA_EXTRA_FIX", new Vector3(8.774022f, 5.877692f, -23.492590f));
            context.MutateHost<PickupAsset>(
                spatulaHost,
                spatula =>
                {
                    spatula.Links.Clear();
                    spatula.Links.Add(CreateEvilLink(
                        BFBBEvent.Pickup,
                        BFBBEvent.Count2,
                        0x5F45B82Au));
                });

            context.MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                BKDRHash.Calculate("EXIT_TALKBOX_HB05"),
                talkbox => talkbox.Links.Clear(),
                legacyTalkbox => legacyTalkbox.Links = []);

            context.MutateHostById<TextAsset>(
                BKDRHash.Calculate("exit_hb05_text"),
                text => text.Text = "You have been forbidden from entering this level :3.");

            return true;
        }

        public bool KillFinalBossCutscenes()
        {
            switch (context.LevelName)
            {
                case "b302":
                {
                    uint dpatId = BKDRHash.Calculate("BOSS3_OPEN_DISP");
                    if (context.TryGetHost(dpatId, out var dpatHost) &&
                        dpatHost.TryGetEvilHopAsset<DispatcherAsset>(out _))
                    {
                        context.MutateHost<DispatcherAsset>(
                            dpatHost,
                            dpat => dpat.IsEnabled = false);

                        var timerHost = context.PlaceTemplateHost(AssetTemplate.Timer);
                        context.MutateHost<TimerAsset>(
                            timerHost,
                            t => t.Seconds = 1f);

                        uint bossId = BKDRHash.Calculate("BOSS_NPC");
                        if (context.TryGetHost(bossId, out var bossHost) &&
                            bossHost.TryGetEvilHopAsset<VillainAsset>(out _))
                        {
                            context.MutateHost<VillainAsset>(
                                bossHost,
                                vil =>
                                {
                                    foreach (var link in vil.Links)
                                    {
                                        if (link.DestinationEvent == (short)BFBBEvent.Preload)
                                        {
                                            link.DestinationAssetId = new AssetId(timerHost.AssetID);
                                            link.DestinationEvent = (short)BFBBEvent.Run;
                                        }
                                    }
                                });

                            uint transCutId = BKDRHash.Calculate("BOSS3_TRANSITION_CSNMANAGER");
                            if (context.TryGetHost(transCutId, out var cutHost) &&
                                TryGetHostLinksAsEvil(cutHost, out var evilCutLinks))
                            {
                                context.MutateHost<TimerAsset>(
                                    timerHost,
                                    timer =>
                                    {
                                        timer.Links.Clear();
                                        foreach (var link in evilCutLinks)
                                        {
                                            var remapped = CloneEvilLink(link);
                                            if (remapped.SourceEvent == (short)BFBBEvent.Play)
                                                remapped.SourceEvent = (short)BFBBEvent.Run;
                                            else if (remapped.SourceEvent == (short)BFBBEvent.Done)
                                                remapped.SourceEvent = (short)BFBBEvent.Expired;
                                            timer.Links.Add(remapped);
                                        }
                                    });
                            }
                        }

                        return true;
                    }
                    break;
                }

                case "b303":
                {
                    uint cutTimerId = BKDRHash.Calculate("CUTSCN_TIMER");
                    if (context.TryGetHost(cutTimerId, out var cutTimerHost) &&
                        cutTimerHost.TryGetEvilHopAsset<TimerAsset>(out _))
                    {
                        uint cutId = BKDRHash.Calculate("WIN_GAME_CTSNMANAGER");
                        if (context.TryGetHost(cutId, out var cutHost) &&
                            TryGetHostLinksAsEvil(cutHost, out var evilCutLinks))
                        {
                            context.MutateHost<TimerAsset>(
                                cutTimerHost,
                                timer =>
                                {
                                    foreach (var link in evilCutLinks)
                                        timer.Links.Add(CloneEvilLink(link));

                                    for (int i = 0; i < timer.Links.Count; i++)
                                    {
                                        if (timer.Links[i].DestinationEvent == (short)BFBBEvent.Preload)
                                            timer.Links.RemoveAt(i--);
                                        else if (timer.Links[i].SourceEvent == (short)BFBBEvent.Play)
                                            timer.Links[i].SourceEvent = (short)BFBBEvent.Run;
                                        else if (timer.Links[i].SourceEvent == (short)BFBBEvent.Done)
                                            timer.Links[i].SourceEvent = (short)BFBBEvent.Expired;
                                    }
                                });
                        }

                        return true;
                    }
                    break;
                }
            }

            return false;
        }

        public bool ShuffleSpatulaGates(bool shuffleSpatulaGates, RandomizerSettings settings, out bool needToAddNumbers)
        {
            needToAddNumbers = false;

            switch (context.LevelName)
            {
                case "hb01":
                {
                    if (!shuffleSpatulaGates)
                        return false;

                    // Downtown
                    {
                        uint spatMechAssetID = BKDRHash.Calculate("SPATULA_BB_MECH_01");
                        context.MutateHostById<PlatformAsset>(
                            spatMechAssetID,
                            plat => plat.Position = new Vector3(87.315510f, plat.Position.Y, 10.411270f));

                        var platAssetIDs = new List<uint>();

                        uint numRightAssetID = BKDRHash.Calculate("NUMBER_5_BB_MECH_01");
                        if (context.TryGetHost(numRightAssetID, out var numRightHost))
                        {
                            context.MutateHost<PlatformAsset>(
                                numRightHost,
                                plat => plat.Position = new Vector3(87.481760f, plat.Position.Y, 9.643267f));

                            var plat2Host = context.DuplicateHost(numRightHost);
                            context.MutateHost<PlatformAsset>(
                                plat2Host,
                                plat2 => plat2.Position = new Vector3(87.692600f, plat2.Position.Y, 8.692189f));

                            platAssetIDs.Add(numRightAssetID);
                            platAssetIDs.Add(plat2Host.AssetID);

                            context.MutateHost<PlatformAsset>(
                                numRightHost,
                                plat => plat.Links.Add(CreateEvilLink(
                                    BFBBEvent.Invisible,
                                    BFBBEvent.Invisible,
                                    plat2Host.AssetID,
                                    77f)));
                        }

                        int value = context.Random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_BB_COND_01"));
                        int i = 0;
                        foreach (uint u in platAssetIDs)
                            SetNumberPlats(value, i++, u);

                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_bb01_text"), "5", value.ToString());
                    }

                    // GL
                    {
                        int value = context.Random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_GL_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_GL_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_1_GL_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_gl01_text"), "10", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_GL_MECH_01"));
                    }
                    // H2
                    {
                        int value = context.Random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_H2_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_5_H2_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_1_H2_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_hub2_text"), "15", value.ToString());
                    }
                    // RB
                    {
                        int value = context.Random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_RB_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_5_RB_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_2_RB_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_rb01_text"), "25", value.ToString());
                    }
                    // SM
                    {
                        int value = context.Random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_SM_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_SM_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_3_SM_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_sm01_text"), "30", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_SM_MECH_01"));
                    }
                    // H3
                    {
                        int value = context.Random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_H3_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_H3_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_4_H3_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_hub3_text"), "40", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_H3_MECH_01"));
                    }
                    // KF
                    {
                        int value = context.Random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_KF_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_KF_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_5_KF_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_kf01_text"), "50", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_KF_MECH_01"));
                    }
                    // GY
                    {
                        int value = context.Random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_GY_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_GY_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_6_GY_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_gy01_text"), "60", value.ToString());
                    }

                    needToAddNumbers = true;
                    break;
                }
                case "hb08":
                {
                    if (context.ContainsAssetWithType(AssetType.Conditional))
                    {
                        int value = context.Random.Next(settings.spatReqMin, settings.spatReqMax + 1);

                        if (settings.spatReqChum != -1)
                            value = settings.spatReqChum;

                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_DOOR_CONDITIONAL_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_5_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_7_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("exit_b301_denial_text"), "75", value.ToString());
                        ReplaceInText(BKDRHash.Calculate("exit_b301_description_text"), "75", value.ToString());

                        if (value != 75)
                            needToAddNumbers = true;
                    }
                    break;
                }
                default:
                    return false;
            }

            return true;
        }

        public bool ShuffleShinyGates(RandomizerSettings settings, out bool needToAddNumbers)
        {
            needToAddNumbers = false;

            switch (context.LevelName)
            {
                case "bb01":
                case "bb02":
                {
                    int originalShinyAmount = 2100;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX"), BKDRHash.Calculate("SHINYGATE_1_FORCE" + (context.LevelName == "bb01" ? "D" : "") + "_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    break;
                }
                case "bc02":
                {
                    int originalShinyAmount = 2300;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_2_COND"), BKDRHash.Calculate("SHINYGATE_2_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_2_TALKBOX"), BKDRHash.Calculate("SHINYGATE_2_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [0x03A7AC42u, BKDRHash.Calculate("shinyobjectgate_patteeter_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "bc03":
                {
                    int originalShinyAmount = 2300;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_1_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX"), BKDRHash.Calculate("SHINYGATE_1_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_highpath_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "db01":
                {
                    for (int i = 1; i <= 3; i++)
                    {
                        List<uint> numberPlats = i switch
                        {
                            1 => [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                            2 => [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_09"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_08"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_07"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_06")],
                            _ => [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_14"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_13"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_12"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_11")]
                        };

                        int originalShinyAmount = 1000;
                        SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                            [BKDRHash.Calculate("SHINYGATE_" + i + "_COND"), BKDRHash.Calculate("SHINYGATE_" + i + "_FORCE_COND")],
                            [BKDRHash.Calculate("SHINYGATE_" + i + "_TALKBOX"), BKDRHash.Calculate("SHINYGATE_" + i + "_FORCE_TALKBOX")],
                            numberPlats,
                            [BKDRHash.Calculate("shinyobjectgate_path_text_" + i), (uint)(0x03A7AC40 + i)]);
                    }
                    needToAddNumbers = true;
                    break;
                }
                case "db02":
                {
                    int originalShinyAmount = 2800;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_force_text"), BKDRHash.Calculate("shinyobjectgate_1_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gl01":
                {
                    int originalShinyAmount = 2200;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_CASTLE_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_CASTLE_TALKBOX"), BKDRHash.Calculate("SHINYGATE_CASTLE_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_castle_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gl03":
                {
                    int originalShinyAmount = 2200;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_1_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX"), BKDRHash.Calculate("SHINYGATE_1_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_bungee_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gy01":
                {
                    int originalShinyAmount = 2700;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_CHEST_COND"), BKDRHash.Calculate("SHINYGATE_CHEST_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_CHEST_TALKBOX"), BKDRHash.Calculate("SHINYGATE_CHEST_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_chest_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gy02":
                {
                    int originalShinyAmount = 2700;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_COND_1"), BKDRHash.Calculate("SHINYGATE_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_BUNGEE_TALKBOX"), BKDRHash.Calculate("SHINYGATE_BUNGEE_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [0x230ED0EDu, BKDRHash.Calculate("shinyobjectgate_bungee_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "hb01":
                {
                    int originalShinyAmount = 40000;
                    int shinyAmount = (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax));
                    SetGate(originalShinyAmount, shinyAmount,
                        [BKDRHash.Calculate("THEATER_CONDIT_01")],
                        [BKDRHash.Calculate("BOGUY_TALKBOX_01")],
                        [BKDRHash.Calculate("THEATRE_MECH_06"), BKDRHash.Calculate("THEATRE_MECH_05"), BKDRHash.Calculate("THEATRE_MECH_04"), BKDRHash.Calculate("THEATRE_MECH_03"), BKDRHash.Calculate("THEATRE_MECH_02")],
                        []);

                    string fortyThousand = "40,000";
                    ReplaceInText(0x0001A923u, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0x576E065Eu, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0xD4F84AE7u, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0x4C5ECE3Fu, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0xEFFC2BB5u, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0xEFFC2BB6u, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0x65BF2EE7u, fortyThousand, shinyAmount.ToString());

                    needToAddNumbers = true;
                    break;
                }
                case "hb02":
                {
                    int originalShinyAmount50 = 50;
                    SetGate(originalShinyAmount50, (int)(originalShinyAmount50 * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SOGATE_COND_01")],
                        [BKDRHash.Calculate("SOGATE_COND_01")],
                        [BKDRHash.Calculate("SHINY_OBJ_MECH_04"), BKDRHash.Calculate("SHINY_OBJ_MECH_03")],
                        [0xB5FF7865u, 0x9AA7AE41u]);

                    int originalShinyAmount10 = 10;
                    SetGate(originalShinyAmount10, (int)(originalShinyAmount10 * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SOGATE_COND_02")],
                        [BKDRHash.Calculate("SOGATE_COND_02")],
                        [BKDRHash.Calculate("SHINY_OBJ_MECH_07"), BKDRHash.Calculate("SHINY_OBJ_MECH_06")],
                        [0x21BA9BE1u, 0x23CE2B75u]);

                    int originalShinyAmount20 = 20;
                    SetGate(originalShinyAmount20, (int)(originalShinyAmount20 * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SOGATE_COND_03")],
                        [BKDRHash.Calculate("SOGATE_COND_03")],
                        [BKDRHash.Calculate("SHINY_OBJ_MECH_10"), BKDRHash.Calculate("SHINY_OBJ_MECH_09")],
                        [0x21BA9BE2u, 0x23CE2B76u]);
                    needToAddNumbers = true;
                    break;
                }
                case "jf01":
                {
                    int originalShinyAmount = 125;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    break;
                }
                case "jf03":
                {
                    int originalShinyAmount = 2000;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("SO_NUMBER_0_MECH_03"), BKDRHash.Calculate("SO_NUMBER_0_MECH_02"), BKDRHash.Calculate("SO_NUMBER_0_MECH_01"), BKDRHash.Calculate("SO_NUMBER_2_MECH")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "kf02":
                {
                    int originalShinyAmount = 2600;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("SO_NUMBER_ 0_MECH_03"), BKDRHash.Calculate("SO_NUMBER_ 0_MECH_02"), BKDRHash.Calculate("SO_NUMBER_6_MECH_01"), BKDRHash.Calculate("SO_NUMBER_ 2_MECH")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "rb03":
                {
                    int originalShinyAmount = 2400;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("SO_NUMBER_0_MECH_01"), BKDRHash.Calculate("SO_NUMBER_0_MECH_02"), BKDRHash.Calculate("SO_NUMBER_4_MECH"), BKDRHash.Calculate("SO_NUMBER_2_MECH_01")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "sm01":
                {
                    for (int i = 2; i <= 4; i++)
                    {
                        int originalShinyAmount = 1500;
                        var texts = new List<uint>
                        {
                            BKDRHash.Calculate("shinydoor_2sm0" + i + "_force_text"),
                            BKDRHash.Calculate("shinydoor_2sm0" + i + "_notenough_text"),
                            BKDRHash.Calculate("shinydoor_2sm0" + i + "_text")
                        };

                        if (i == 2)
                            texts.Add(0xFB25C8DCu);
                        else if (i == 3)
                            texts.Add(0x586D0E0Fu);
                        else
                            texts.Add(0xB5B45342u);

                        SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                            [BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_COND"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_FORCE_COND")],
                            [BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_TALKBOX")],
                            [BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_05"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_04"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_03"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_02")],
                            texts);
                    }

                    int bungeeShinyAmount = 2500;
                    SetGate(bungeeShinyAmount, (int)(bungeeShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = false;
                    break;
                }
                default:
                    return false;
            }

            return true;
        }

        private void SetBaseAssetEnabled(uint assetId, bool enabled)
        {
            context.MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                assetId,
                evil => evil.IsEnabled = enabled,
                legacy => legacy.EnabledOnStart = enabled);
        }

        private void RemoveFirstBfbbPreloadLink(uint assetId)
        {
            context.MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                assetId,
                evil =>
                {
                    for (int i = 0; i < evil.Links.Count; i++)
                    {
                        if (evil.Links[i].DestinationEvent == (short)BFBBEvent.Preload)
                        {
                            evil.Links.RemoveAt(i);
                            break;
                        }
                    }
                },
                legacy =>
                {
                    var links = legacy.Links.ToList();
                    int idx = links.FindIndex(l => l.EventSendBFBB == BFBBEvent.Preload);
                    if (idx >= 0)
                    {
                        links.RemoveAt(idx);
                        legacy.Links = links.ToArray();
                    }
                });
        }

        private void RotatePlatformYaw180(uint assetId)
        {
            context.MutateHostById<PlatformAsset>(
                assetId,
                plat => plat.Angle = new Vector3(plat.Angle.X + MathF.PI, plat.Angle.Y, plat.Angle.Z));
        }

        private void SetGate(int originalValue, int newValue, List<uint> condAssetIDs, List<uint> shinyGiverAssetIDs, List<uint> numberPlatAssetIDs, List<uint> textAssetIDs)
        {
            foreach (uint u in condAssetIDs)
                SetCondEvaluationAmount(newValue, u);
            foreach (uint u in shinyGiverAssetIDs)
                SetGiveShinyObjects(-newValue, u);
            int i = 0;
            foreach (uint u in numberPlatAssetIDs)
                SetNumberPlats(newValue, i++, u);
            foreach (uint u in textAssetIDs)
                ReplaceInText(u, originalValue.ToString(), newValue.ToString());
        }

        private void ReplaceInText(uint assetID, string originalText, string newText)
        {
            if (!context.TryGetHost(assetID, out var host))
                return;

            context.TryMutateHost<TextAsset>(
                host,
                text =>
                {
                    if (text.Text == null || !text.Text.Contains(originalText))
                        return false;
                    text.Text = text.Text.Replace(originalText, newText);
                    return true;
                });
        }

        private void SetCondEvaluationAmount(int shinyAmount, uint assetID)
        {
            context.MutateHostById<ConditionalAsset>(
                assetID,
                cond => cond.EvaluationAmount = unchecked((uint)shinyAmount));
        }

        private void SetGiveShinyObjects(int shinyAmount, uint assetID)
        {
            if (!context.TryGetHost(assetID, out var host))
                return;

            context.TryMutateHost<EvilBaseAsset, LegacyBaseAsset>(
                host,
                evilBase =>
                {
                    bool changed = false;
                    foreach (var link in evilBase.Links)
                    {
                        if (link.DestinationEvent == (short)BFBBEvent.GiveShinyObjects)
                        {
                            SetEvilLinkFloatParam1(link, shinyAmount);
                            changed = true;
                        }
                    }
                    return changed;
                },
                legacyBase =>
                {
                    bool changed = false;
                    var links = legacyBase.Links;
                    for (int i = 0; i < links.Length; i++)
                    {
                        if (links[i].EventSendBFBB == BFBBEvent.GiveShinyObjects)
                        {
                            links[i].FloatParameter1 = shinyAmount;
                            changed = true;
                        }
                    }
                    if (changed)
                        legacyBase.Links = links;
                    return changed;
                });
        }

        private void SetNumberPlats(int shinyAmount, int power, uint assetID)
        {
            if (context.ContainsAsset(assetID))
            {
                int newNumber = (shinyAmount / (int)Math.Pow(10, power)) % 10;
                SetPlaceableAssetModel(assetID, "number_" + newNumber);
            }
        }

        private void SetPlaceableAssetModel(uint assetID, string modelName)
        {
            uint modelHash = BKDRHash.Calculate(modelName);
            context.MutateHostById<EvilEntityAsset, LegacyEntityAsset>(
                assetID,
                entity => entity.Physical.ModelId = new AssetId(modelHash),
                legacyEntity => legacyEntity.Model = modelName);
        }
    }
}
