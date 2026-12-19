using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using static IndustrialPark.Randomizer.RandomizerHelper;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Randomizes inter-level warp portals (PORT) and warp destination markers.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class WarpRandomizerPass
    {
        private readonly IRandomizerArchiveContext context;

        public WarpRandomizerPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public List<(AssetHost Host, PortalAsset Portal)> ValidWarpHosts(List<string> toSkip) =>
            context.GetEvilHopHostsByType<PortalAsset>(AssetType.Portal)
                .Where(p => !IsWarpToSameLevel(context.LevelName, p.Asset.SceneId) &&
                            !PortInToSkip(context.Game, context.LevelName, p.Host.AssetName, p.Asset.SceneId, toSkip))
                .ToList();

        public List<string> GetWarpNames(List<string> toSkip) =>
            ValidWarpHosts(toSkip).Select(p => p.Portal.SceneId).ToList();

        public bool ShouldFillWithUnique(List<string> items)
        {
            if (items.Count == 0)
                return true;
            for (int i = 0; i < items.Count; i++)
                if (!IsWarpToSameLevel(context.LevelName, items[i]))
                    return false;
            return true;
        }

        public bool SetWarpNames(
            List<string> toSkip,
            ref List<string> warpNames,
            ref List<(string, string, string)> warpRandomizerOutput,
            HashSet<string> unique,
            ref Dictionary<string, List<string>> markerNames)
        {
            var warpsRandomizer = ValidWarpHosts(toSkip);
            var modifiedHosts = new List<AssetHost>(warpsRandomizer.Count);

            foreach (var (host, port) in warpsRandomizer)
            {
                if (ShouldFillWithUnique(warpNames))
                    warpNames.AddRange(unique.OrderBy(x => x));

                var localWarpNames = warpNames.Where(name => !IsWarpToSameLevel(context.LevelName, name)).ToList();
                if (localWarpNames.Count == 0)
                    continue;

                int index = context.Random.Next(0, localWarpNames.Count);

                warpRandomizerOutput.Add((context.LevelName.ToUpper(), port.SceneId.ToUpper(), localWarpNames[index].ToUpper()));

                port.SceneId = localWarpNames[index];
                port.Angle = NextRandomFloat(context.Random, 0f, 360f);
                port.MarkerId = default;

                if (markerNames.TryGetValue(port.SceneId.ToLower(), out var localMarkerNames))
                {
                    if (localMarkerNames.Count == 0 && context.Game == GameVersion.N100F)
                        localMarkerNames.AddRange(GetMarkerNamesScooby(localWarpNames[index]));

                    if (localMarkerNames.Count > 0)
                    {
                        var mrkrIndex = context.Random.Next(0, localMarkerNames.Count);
                        port.MarkerId = new AssetId(BKDRHash.Calculate(localMarkerNames[mrkrIndex]));
                        localMarkerNames.RemoveAt(mrkrIndex);
                    }
                }

                warpNames.Remove(localWarpNames[index]);
                modifiedHosts.Add(host);
            }

            context.CommitAssetHosts(modifiedHosts);

            if (context.Game == GameVersion.N100F && context.LevelName == "w026")
            {
                context.RemoveAsset(new AssetID("BLOCKER_SO"));
                context.RemoveAsset(new AssetID("GUM_COND"));
            }

            return modifiedHosts.Count != 0;
        }
    }
}
