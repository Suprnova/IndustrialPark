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
using EvilLink = EvilHop.Assets.Link;
using LegacyBaseAsset = IndustrialPark.Assets.BaseAsset;
using LegacyLink = IndustrialPark.Assets.Link;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles BFBB/Movie cutscene disabling, final boss cutscene removal,
    /// Treedome fix, and opening teleport boxes.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class CutscenePass
    {
        private readonly IRandomizerArchiveContext context;

        public CutscenePass(IRandomizerArchiveContext context)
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
    }
}
