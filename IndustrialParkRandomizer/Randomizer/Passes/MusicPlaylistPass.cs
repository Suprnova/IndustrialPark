using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using LegacyBaseAsset = IndustrialPark.Assets.BaseAsset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Randomizes level and boot music playlist dispatchers, groups, and timers.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class MusicPlaylistPass
    {
        private const string MusicDispAssetName = "IP_RANDO_DISP";
        private const string MusicGroupAssetName = "IP_RANDO_GROUP";

        private readonly IRandomizerArchiveContext context;

        public MusicPlaylistPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool RandomizePlaylistLocal()
        {
            uint musicDispId = BKDRHash.Calculate("MUSIC_DISP");
            if (!context.ContainsAsset(musicDispId))
                return false;

            uint targetGroupId = BKDRHash.Calculate(MusicGroupAssetName + "_01");
            var targetingHosts = context.FindWhoTargetsHosts(musicDispId);

            context.MutateHosts<EvilBaseAsset, LegacyBaseAsset>(
                targetingHosts,
                (_, evilBase) =>
                {
                    bool changed = false;
                    foreach (var link in evilBase.Links)
                    {
                        if (link.DestinationEvent == (short)BFBBEvent.PlayMusic)
                        {
                            link.DestinationEvent = (short)BFBBEvent.Run;
                            link.DestinationAssetId = new AssetId(targetGroupId);
                            changed = true;
                        }
                    }
                    return changed;
                },
                (_, legacyBase) =>
                {
                    bool changed = false;
                    var links = legacyBase.Links;
                    foreach (var link in links)
                    {
                        if (link.EventSendBFBB == BFBBEvent.PlayMusic)
                        {
                            link.EventSendBFBB = BFBBEvent.Run;
                            link.TargetAsset = MusicGroupAssetName + "_01";
                            changed = true;
                        }
                    }
                    if (changed)
                        legacyBase.Links = links;
                    return changed;
                });

            return true;
        }

        public bool RandomizePlaylist()
        {
            if (context.ContainsAsset(BKDRHash.Calculate(MusicDispAssetName + "_01")) &&
                context.ContainsAsset(BKDRHash.Calculate(MusicGroupAssetName + "_01")))
            {
                return false;
            }

            var dpatHost = context.PlaceTemplateHost(AssetTemplate.Dispatcher, MusicDispAssetName);
            var groupHost = context.PlaceTemplateHost(AssetTemplate.Group, MusicGroupAssetName);

            var timerIds = new List<uint>();
            for (int i = 0; i < 17; i++)
            {
                if (i == 7 || i == 14)
                    continue;

                int trackIndex = i;
                var timerHost = context.PlaceTemplateHost(AssetTemplate.Timer, "IP_RANDO_TIMR");
                context.MutateHost<TimerAsset>(
                    timerHost,
                    timer =>
                    {
                        timer.Seconds = 0.1f;
                        timer.Links.Clear();
                        timer.Links.Add(CreateEvilLink(
                            BFBBEvent.Expired,
                            BFBBEvent.PlayMusic,
                            dpatHost.AssetID,
                            trackIndex));
                        timer.Links.Add(CreateEvilLink(
                            BFBBEvent.Expired,
                            BFBBEvent.Reset,
                            timerHost.AssetID));
                    });

                timerIds.Add(timerHost.AssetID);
            }

            context.MutateHost<GroupAsset>(
                groupHost,
                group =>
                {
                    group.GroupFlags = GroupAsset.EventMode.Random;
                    group.Links.Clear();
                    group.Links.Add(CreateEvilLink(
                        BFBBEvent.SceneBegin,
                        BFBBEvent.Run,
                        groupHost.AssetID));
                    group.Items.Clear();
                    foreach (var id in timerIds)
                        group.Items.Add(new AssetId(id));
                });

            return true;
        }
    }
}
