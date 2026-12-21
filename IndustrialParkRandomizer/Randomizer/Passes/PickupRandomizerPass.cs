using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using static IndustrialPark.Randomizer.RandomizerHelper;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using LegacyBaseAsset = IndustrialPark.Assets.BaseAsset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles pickup position randomization, Scooby pickup position planning/application,
    /// per-game pickup verification, food shuffling, and snack gate randomization.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class PickupRandomizerPass
    {
        private static readonly HashSet<string> DontRandomizeKeys =
            ["b003", "g001", "g007", "g009", "i001", "i003", "i005", "p002", "p003", "p005"];

        private readonly IRandomizerArchiveContext context;

        public PickupRandomizerPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool RandomizePickupPositions(bool skipSprings)
        {
            var pickups = context.GetHostsByType(AssetType.Pickup)
                .Where(IsSupportedPickupHost)
                .ToList();

            if (pickups.Count < 2)
                return false;

            if (context.Game == GameVersion.BFBB)
                VerifyPickupsBFBB(ref pickups);
            else if (context.Game.IsIncrediblesOrTssm())
                VerifyPickupsMovie(ref pickups);
            else if (context.Game == GameVersion.N100F)
                VerifyPickupsScooby(ref pickups, skipSprings);

            var positions = new List<Vector3>(pickups.Count);
            foreach (var host in pickups)
            {
                if (TryGetPickupPosition(host, out var position))
                    positions.Add(position);
            }

            var removedPickupIds = context.Game.IsIncrediblesOrTssm()
                ? new HashSet<AssetId>(pickups.Count)
                : null;

            var positionPool = new IndexedRemovalPool<Vector3>(positions);
            foreach (var host in pickups)
            {
                int value = context.Random.Next(0, positionPool.RemainingCount);
                SetPickupPosition(host, positionPool.TakeAt(value));

                removedPickupIds?.Add(new AssetId(host.AssetID));
            }

            if (removedPickupIds is { Count: > 0 })
                RemoveFromVolumes(context, removedPickupIds);

            context.CommitAssetHosts(pickups);
            return true;
        }

        public Dictionary<uint, Vector3> PlanScoobyPickupPositions(bool skipSprings, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pickups = context.GetHostsByType(AssetType.Pickup)
                .Where(IsSupportedPickupHost)
                .ToList();

            if (pickups.Count < 2)
                return null;

            VerifyPickupsScooby(ref pickups, skipSprings);

            if (pickups.Count < 2)
                return null;

            var positions = new List<Vector3>(pickups.Count);
            foreach (var host in pickups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (TryGetPickupPosition(host, out var position))
                    positions.Add(position);
            }

            if (positions.Count == 0)
                return null;

            var planned = new Dictionary<uint, Vector3>(pickups.Count);
            var positionPool = new IndexedRemovalPool<Vector3>(positions);
            foreach (var host in pickups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int value = context.Random.Next(0, positionPool.RemainingCount);
                planned[host.AssetID] = positionPool.TakeAt(value);
            }

            return planned;
        }

        public bool ApplyScoobyPickupPositions(IReadOnlyDictionary<uint, Vector3> plannedPositions, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (plannedPositions == null || plannedPositions.Count == 0)
                return false;

            var mutated = new List<AssetHost>(plannedPositions.Count);
            foreach (var host in context.GetHostsByType(AssetType.Pickup))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsSupportedPickupHost(host) && plannedPositions.TryGetValue(host.AssetID, out var targetPos))
                {
                    SetPickupPosition(host, targetPos);
                    mutated.Add(host);
                }
            }

            if (mutated.Count == 0)
                return false;

            context.CommitAssetHosts(mutated);
            return true;
        }

        public bool RandomizeFood()
        {
            var pickups = context.GetEvilHopHostsByType<PickupAsset>(AssetType.Pickup)
                .Where(p => Food.Contains((PickupReference)p.Asset.PickupHash))
                .ToList();

            if (pickups.Count == 0)
                return false;

            var sortedFood = Food.OrderBy(f => f).ToArray();
            IndexedRemovalPool<PickupReference> foodPool = null;

            foreach (var (_, pickup) in pickups)
            {
                if (foodPool == null || foodPool.RemainingCount == 0)
                    foodPool = new IndexedRemovalPool<PickupReference>((IReadOnlyList<PickupReference>)sortedFood);

                int index = context.Random.Next(0, foodPool.RemainingCount);
                pickup.PickupHash = (uint)foodPool.TakeAt(index);
            }

            context.CommitAssetHosts(pickups.Select(p => p.Host));
            return true;
        }

        public bool RandomizeSnackGates(float snackGateMin, float snackGateMax)
        {
            var pickups = context.GetEvilHopHostsByType<PickupAsset>(AssetType.Pickup)
                .Where(p => p.Asset.PickupHash == (uint)PickupReference.Snack_Gate)
                .ToList();

            if (pickups.Count == 0)
                return false;

            foreach (var (_, pickup) in pickups)
                pickup.PickupValue = (short)(pickup.PickupValue * NextRandomFloat(context.Random, snackGateMin, snackGateMax));

            context.CommitAssetHosts(pickups.Select(p => p.Host));
            return true;
        }

        private static bool HasBfbbMountLink(AssetHost host)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
                return evilPickup.Links.Any(link => link.DestinationEvent == (short)BFBBEvent.Mount);

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
                return legacyPickup.Links.Any(link => link.EventSendBFBB == BFBBEvent.Mount);

            return false;
        }

        private static void EnableAndShowPickup(AssetHost host)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
            {
                evilPickup.Flags = PickupAsset.Behavior.EnabledOnStart;
                evilPickup.EntityFlags = EntityFlags.Visible;
            }
            else if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
            {
                legacyPickup.PickupFlags = EPickupFlags.InitiallyVisible;
                legacyPickup.VisibilityFlags.FlagValueByte = 1;
            }
        }

        private static void RemovePickupHostsByName(ref List<AssetHost> assets, params string[] names)
        {
            for (int i = 0; i < assets.Count; i++)
                foreach (string s in names)
                    if (assets[i].AssetName.Equals(s))
                    {
                        assets.RemoveAt(i--);
                        break;
                    }
        }

        private static void RemovePickupHostsByContains(ref List<AssetHost> assets, params string[] names)
        {
            for (int i = 0; i < assets.Count; i++)
                foreach (string s in names)
                    if (assets[i].AssetName.Contains(s))
                    {
                        assets.RemoveAt(i--);
                        break;
                    }
        }

        private void VerifyPickupsBFBB(ref List<AssetHost> assets)
        {
            switch (context.LevelName)
            {
                case "hb01":
                    RemovePickupHostsByName(ref assets, "GREENSHINY_PICKUP_02", "GREENSHINY_PICKUP_03", "GREENSHINY_PICKUP_18", "GREENSHINY_PICKUP_20", "YELLOWSHINY_PICKUP_21");
                    RemovePickupHostsByContains(ref assets, "GS_MRKRABS_PICKUP", "GS_PATRICK_PICKUP");
                    break;
                case "hb02":
                    for (int i = 0; i < assets.Count; i++)
                        if (assets[i].AssetName.Contains("RED"))
                        {
                            int shinyNum = Convert.ToInt32(assets[i].AssetName.Split('_')[2]);
                            if (shinyNum >= 32 && shinyNum <= 47 && shinyNum != 42)
                            {
                                assets.RemoveAt(i);
                                i--;
                            }
                        }
                    break;
                case "bb01":
                    RemovePickupHostsByName(ref assets, "SHINY_RED_018", "SHINY_RED_019");
                    break;
                case "gl01":
                    RemovePickupHostsByName(ref assets, "SHINY_YELLOW_004");
                    uint goldenSpatulaId = BKDRHash.Calculate("GOLDENSPATULA_04");
                    var existingSpatula = assets.FirstOrDefault(p => p.AssetID == goldenSpatulaId);
                    if (existingSpatula != null && TryGetPickupPosition(existingSpatula, out var existingPos))
                    {
                        SetPickupPosition(existingSpatula, new Vector3(existingPos.X, existingPos.Y + 2f, existingPos.Z));
                    }
                    else if (context.ContainsAsset(goldenSpatulaId))
                    {
                        var spatulaHost = context.GetAssetHost(goldenSpatulaId);
                        if (IsSupportedPickupHost(spatulaHost) && TryGetPickupPosition(spatulaHost, out var pos))
                        {
                            SetPickupPosition(spatulaHost, new Vector3(pos.X, pos.Y + 2f, pos.Z));
                            context.CommitAssetHost(spatulaHost);
                        }
                    }
                    break;
                case "gl03":
                    if (context.TryGetHost(0x0B48E8ACu, out var dynaHost) &&
                        context.MutateHost<EvilBaseAsset, LegacyBaseAsset>(
                            dynaHost,
                            evil => evil.Links.Clear(),
                            legacy => legacy.Links = []))
                    {
                        var targetEntry = assets.FirstOrDefault(p => p.AssetID == 0xF70F6FEEu);
                        if (targetEntry != null)
                        {
                            EnableAndShowPickup(targetEntry);
                        }
                        else if (context.ContainsAsset(0xF70F6FEEu))
                        {
                            var targetHost = context.GetAssetHost(0xF70F6FEEu);
                            if (IsSupportedPickupHost(targetHost))
                            {
                                EnableAndShowPickup(targetHost);
                                context.CommitAssetHost(targetHost);
                            }
                        }
                    }
                    break;
                case "sm02":
                    RemovePickupHostsByName(ref assets, "PU_SHINY_RED", "PU_SHINY_GREEN", "PU_SHINY_YELLOW", "PU_SHINY_BLUE", "PU_SHINY_PURPLE");
                    break;
                case "jf01":
                case "bc01":
                case "rb03":
                case "sm01":
                    for (int i = 0; i < assets.Count; i++)
                    {
                        if (HasBfbbMountLink(assets[i]))
                        {
                            assets.RemoveAt(i);
                            i--;
                        }
                    }
                    break;
            }
        }

        private void VerifyPickupsMovie(ref List<AssetHost> assets)
        {
            switch (context.LevelName)
            {
                case "am04":
                case "b101":
                case "b201":
                case "b301":
                case "b401":
                case "bb01":
                case "de02":
                case "fb01":
                case "fb02":
                case "fb03":
                case "gg02":
                case "pt02":
                case "pt03":
                case "sc02":
                case "tr01":
                case "tt02":
                    for (int i = 0; i < assets.Count; i++)
                        if (TryGetPickupHash(assets[i], out var pickupHash) && pickupHash == 0x60F808B7u)
                            assets.RemoveAt(i--);
                    break;
            }
        }

        private void VerifyPickupsScooby(ref List<AssetHost> assets, bool skipSprings)
        {
            switch (context.LevelName)
            {
                case "e002":
                    RemovePickupHostsByContains(ref assets, "SLIPPERS");
                    RemovePickupHostsByContains(ref assets, "LAMPSHADE");
                    break;
                case "f010" when skipSprings:
                    RemovePickupHostsByContains(ref assets, "SPRINGS");
                    break;
                case "g009":
                    RemovePickupHostsByContains(ref assets, "FLOAT");
                    break;
                case "o008":
                    RemovePickupHostsByContains(ref assets, "BOOTS");
                    break;
                case "w028":
                    RemovePickupHostsByContains(ref assets, "GUMMACHINE");
                    break;
            }
            if (DontRandomizeKeys.Contains(context.LevelName))
                assets.RemoveAll(entry => TryGetPickupHash(entry, out var pickupHash) && pickupHash == 0x6F24CBD8u);
        }
    }
}
