using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Globalization;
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
                VerifyPickupsBFBB(pickups);
            else if (context.Game.IsIncrediblesOrTssm())
                VerifyPickupsMovie(pickups);
            else if (context.Game == GameVersion.N100F)
                VerifyPickupsScooby(pickups, skipSprings);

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

            VerifyPickupsScooby(pickups, skipSprings);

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
            {
                foreach (var link in evilPickup.Links)
                {
                    if (link.DestinationEvent == (short)BFBBEvent.Mount)
                        return true;
                }
                return false;
            }

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
            {
                foreach (var link in legacyPickup.Links)
                {
                    if (link.EventSendBFBB == BFBBEvent.Mount)
                        return true;
                }
                return false;
            }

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

        private static void RemovePickupHostsByName(List<AssetHost> assets, params ReadOnlySpan<string> names)
        {
            int writeIndex = 0;
            for (int readIndex = 0; readIndex < assets.Count; readIndex++)
            {
                var host = assets[readIndex];
                string assetName = host.AssetName;
                bool remove = false;
                for (int j = 0; j < names.Length; j++)
                {
                    if (assetName.Equals(names[j]))
                    {
                        remove = true;
                        break;
                    }
                }

                if (!remove)
                {
                    if (writeIndex != readIndex)
                        assets[writeIndex] = host;
                    writeIndex++;
                }
            }

            if (writeIndex < assets.Count)
                assets.RemoveRange(writeIndex, assets.Count - writeIndex);
        }

        private static void RemovePickupHostsByContains(List<AssetHost> assets, params ReadOnlySpan<string> names)
        {
            int writeIndex = 0;
            for (int readIndex = 0; readIndex < assets.Count; readIndex++)
            {
                var host = assets[readIndex];
                string assetName = host.AssetName;
                bool remove = false;
                for (int j = 0; j < names.Length; j++)
                {
                    if (assetName.Contains(names[j]))
                    {
                        remove = true;
                        break;
                    }
                }

                if (!remove)
                {
                    if (writeIndex != readIndex)
                        assets[writeIndex] = host;
                    writeIndex++;
                }
            }

            if (writeIndex < assets.Count)
                assets.RemoveRange(writeIndex, assets.Count - writeIndex);
        }

        internal static bool ShouldRemoveBfbbHb02RedPickup(string assetName)
        {
            if (!assetName.Contains("RED"))
                return false;

            ReadOnlySpan<char> span = assetName.AsSpan();
            int firstUnderscore = span.IndexOf('_');
            if (firstUnderscore < 0)
                throw new IndexOutOfRangeException();

            span = span.Slice(firstUnderscore + 1);
            int secondUnderscore = span.IndexOf('_');
            if (secondUnderscore < 0)
                throw new IndexOutOfRangeException();

            span = span.Slice(secondUnderscore + 1);
            int thirdUnderscore = span.IndexOf('_');
            if (thirdUnderscore >= 0)
                span = span.Slice(0, thirdUnderscore);

            int shinyNum = int.Parse(span, NumberStyles.Integer, CultureInfo.CurrentCulture);
            return shinyNum >= 32 && shinyNum <= 47 && shinyNum != 42;
        }

        private static AssetHost FindHostById(List<AssetHost> assets, uint assetId)
        {
            for (int i = 0; i < assets.Count; i++)
            {
                if (assets[i].AssetID == assetId)
                    return assets[i];
            }
            return null;
        }

        internal void VerifyPickupsBFBB(List<AssetHost> assets)
        {
            switch (context.LevelName)
            {
                case "hb01":
                    RemovePickupHostsByName(assets, "GREENSHINY_PICKUP_02", "GREENSHINY_PICKUP_03", "GREENSHINY_PICKUP_18", "GREENSHINY_PICKUP_20", "YELLOWSHINY_PICKUP_21");
                    RemovePickupHostsByContains(assets, "GS_MRKRABS_PICKUP", "GS_PATRICK_PICKUP");
                    break;
                case "hb02":
                    assets.RemoveAll(static host => ShouldRemoveBfbbHb02RedPickup(host.AssetName));
                    break;
                case "bb01":
                    RemovePickupHostsByName(assets, "SHINY_RED_018", "SHINY_RED_019");
                    break;
                case "gl01":
                    RemovePickupHostsByName(assets, "SHINY_YELLOW_004");
                    uint goldenSpatulaId = BKDRHash.Calculate("GOLDENSPATULA_04");
                    var existingSpatula = FindHostById(assets, goldenSpatulaId);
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
                        var targetEntry = FindHostById(assets, 0xF70F6FEEu);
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
                    RemovePickupHostsByName(assets, "PU_SHINY_RED", "PU_SHINY_GREEN", "PU_SHINY_YELLOW", "PU_SHINY_BLUE", "PU_SHINY_PURPLE");
                    break;
                case "jf01":
                case "bc01":
                case "rb03":
                case "sm01":
                    assets.RemoveAll(static host => HasBfbbMountLink(host));
                    break;
            }
        }

        internal void VerifyPickupsMovie(List<AssetHost> assets)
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
                    assets.RemoveAll(static host => TryGetPickupHash(host, out var pickupHash) && pickupHash == 0x60F808B7u);
                    break;
            }
        }

        internal void VerifyPickupsScooby(List<AssetHost> assets, bool skipSprings)
        {
            switch (context.LevelName)
            {
                case "e002":
                    RemovePickupHostsByContains(assets, "SLIPPERS", "LAMPSHADE");
                    break;
                case "f010" when skipSprings:
                    RemovePickupHostsByContains(assets, "SPRINGS");
                    break;
                case "g009":
                    RemovePickupHostsByContains(assets, "FLOAT");
                    break;
                case "o008":
                    RemovePickupHostsByContains(assets, "BOOTS");
                    break;
                case "w028":
                    RemovePickupHostsByContains(assets, "GUMMACHINE");
                    break;
            }
            if (DontRandomizeKeys.Contains(context.LevelName))
                assets.RemoveAll(static entry => TryGetPickupHash(entry, out var pickupHash) && pickupHash == 0x6F24CBD8u);
        }
    }
}
