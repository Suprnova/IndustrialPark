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
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using LegacyBaseAsset = IndustrialPark.Assets.BaseAsset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Gameplay randomization pass covering timers, surfs, flythroughs, disco floors, boulders,
    /// pickups, food, snack gates, move points, cameras, combat arenas, bus stops, and position assets.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class GameplayRandomizerPass
    {
        private static readonly HashSet<string> DontRandomizeKeys =
            ["b003", "g001", "g007", "g009", "i001", "i003", "i005", "p002", "p003", "p005"];

        private readonly IRandomizerArchiveContext context;

        public GameplayRandomizerPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool RandomizeTimers(float timerMin, float timerMax)
        {
            var timers = context.GetEvilHopHostsByType<TimerAsset>(AssetType.Timer);
            foreach (var (_, timr) in timers)
                timr.Seconds *= NextRandomFloat(context.Random, timerMin, timerMax);

            context.CommitAssetHosts(timers.Select(t => t.Host));
            return timers.Count > 0;
        }

        public bool RandomizeSurfs(float surfMin, float surfMax)
        {
            var surfs = context.GetEvilHopHostsByType<SurfaceAsset>(AssetType.Surface);
            foreach (var (_, surf) in surfs)
            {
                if (surf.Uvfxs.Length == 0)
                    continue;

                var uvfx = surf.Uvfxs[0];
                var speed = uvfx.TranslationSpeed;
                float newX = speed.X == 0 ? NextRandomFloat(context.Random, surfMin, surfMax) : speed.X * NextRandomFloat(context.Random, surfMin, surfMax);
                float newY = speed.Y == 0 ? NextRandomFloat(context.Random, surfMin, surfMax) : speed.Y * NextRandomFloat(context.Random, surfMin, surfMax);
                uvfx.TranslationSpeed = new Vector3(newX, newY, speed.Z);
            }

            context.CommitAssetHosts(surfs.Select(s => s.Host));
            return surfs.Count > 0;
        }

        public bool DisableFlys()
        {
            var committed = new List<AssetHost>();
            foreach (var host in context.GetHostsByType(AssetType.Fly))
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out FlyAsset fly))
                {
                    if (fly.Keys.Count <= 1)
                        continue;

                    var firstKey = fly.Keys[0];
                    fly.Keys.Clear();
                    fly.Keys.Add(firstKey);
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out AssetFLY legacyFly))
                {
                    if (legacyFly.Frames == null || legacyFly.Frames.Length <= 1)
                        continue;

                    legacyFly.Frames = [legacyFly.Frames[0]];
                    committed.Add(host);
                }
            }

            context.CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        public bool RandomizeDisco()
        {
            var discoHosts = context.GetHostsByType(AssetType.DiscoFloor);
            var committed = new List<AssetHost>(discoHosts.Count);

            foreach (var host in discoHosts)
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out DiscoFloorAsset evilDsco))
                {
                    foreach (var state in evilDsco.States)
                    {
                        for (int i = 0; i < state.Tiles.Count; i++)
                            state.Tiles[i] = (DiscoFloorAsset.TileState)context.Random.Next(0, 3);
                    }
                    committed.Add(host);
                }
            }

            context.CommitAssetHosts(committed);
            return true;
        }

        public bool RandomizeBoulderSettings(RandomizerSettings settings)
        {
            float min = settings.boulderMin;
            float max = settings.boulderMax;

            var committed = new List<AssetHost>();
            foreach (var host in context.GetHostsByType(AssetType.Boulder))
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out BoulderAsset boul))
                {
                    boul.Gravity *= NextRandomFloat(context.Random, min, max);
                    boul.Mass *= NextRandomFloat(context.Random, min, max);
                    boul.Bounce *= NextRandomFloat(context.Random, min, max);
                    boul.Friction *= NextRandomFloat(context.Random, min, max);
                    boul.StaticFriction *= NextRandomFloat(context.Random, min, max);
                    boul.MaxVelocity *= NextRandomFloat(context.Random, min, max);
                    boul.MaxAngularVelocity *= NextRandomFloat(context.Random, min, max);
                    boul.Stickiness *= NextRandomFloat(context.Random, min, max);
                    boul.BounceDamping *= NextRandomFloat(context.Random, min, max);
                    boul.KillTimer *= NextRandomFloat(context.Random, min, max);
                    boul.InnerRadius *= NextRandomFloat(context.Random, min, max);
                    boul.OuterRadius *= NextRandomFloat(context.Random, min, max);
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out AssetBOUL legacyBoul))
                {
                    legacyBoul.Gravity *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.Mass *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.BounceFactor *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.Friction *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.StartFriction *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.MaxLinearVelocity *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.MaxAngularVelocity *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.Stickiness *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.BounceDamp *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.KillTimer *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.InnerRadius *= NextRandomFloat(context.Random, min, max);
                    legacyBoul.OuterRadius *= NextRandomFloat(context.Random, min, max);
                    committed.Add(host);
                }
            }

            context.CommitAssetHosts(committed);
            return committed.Count > 0;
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

            foreach (var host in pickups)
            {
                int value = context.Random.Next(0, positions.Count);
                SetPickupPosition(host, positions[value]);
                positions.RemoveAt(value);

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
            foreach (var host in pickups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int value = context.Random.Next(0, positions.Count);
                planned[host.AssetID] = positions[value];
                positions.RemoveAt(value);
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

            var food = new List<PickupReference>();

            foreach (var (_, pickup) in pickups)
            {
                if (food.Count == 0)
                    food.AddRange(Food.OrderBy(f => f));

                int index = context.Random.Next(0, food.Count);
                pickup.PickupHash = (uint)food[index];
                food.RemoveAt(index);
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

        public bool RandomizeMovePointRadius(RandomizerSettings settings)
        {
            float min = settings.mvptMin;
            float max = settings.mvptMax;

            var movePoints = context.GetEvilHopHostsByType<MovePointAsset>(AssetType.MovePoint);

            foreach (var (host, mvpt) in movePoints)
            {
                if (mvpt.ArenaRadius != -1)
                    mvpt.ArenaRadius *= NextRandomFloat(context.Random, min, max);
                if (host.Game != GameVersion.N100F)
                {
                    if (mvpt.ZoneRadius != -1)
                        mvpt.ZoneRadius *= NextRandomFloat(context.Random, min, max);
                    if (mvpt.Delay != -1)
                        mvpt.Delay *= NextRandomFloat(context.Random, min, max);
                }
            }

            context.CommitAssetHosts(movePoints.Select(m => m.Host));
            return movePoints.Count != 0;
        }

        public bool ShuffleCameras()
        {
            var cameras = context.GetEvilHopHostsByType<CameraAsset>(AssetType.Camera)
                .Where(c => c.Host.AssetName != "STARTCAM")
                .ToList();

            if (cameras.Count == 0)
                return false;

            HashSet<uint> excludedCameraIds = null;
            foreach (var host in context.RawHosts)
            {
                if (host.AssetKind.DynamicKind is DynamicKind.BusStop or DynamicKind.Taxi)
                {
                    excludedCameraIds ??= new HashSet<uint>();
                    foreach (uint referencedId in host.GetHierarchy())
                        excludedCameraIds.Add(referencedId);
                }
            }

            if (excludedCameraIds != null)
                cameras.RemoveAll(c => excludedCameraIds.Contains(c.Host.AssetID));

            var positions = cameras.Select(c => c.Asset.Position).ToList();
            var angles = cameras.Select(c => new Vector3[]
            {
                c.Asset.Forward,
                c.Asset.Up,
                c.Asset.Left,
                c.Asset.ViewOffset
            }).ToList();

            foreach (var (_, cam) in cameras)
            {
                int value1 = context.Random.Next(0, positions.Count);
                int value2 = context.Random.Next(0, angles.Count);

                cam.Position = positions[value1];
                cam.Forward = angles[value2][0];
                cam.Up = angles[value2][1];
                cam.Left = angles[value2][2];
                cam.ViewOffset = angles[value2][3];

                positions.RemoveAt(value1);
                angles.RemoveAt(value2);
            }

            context.CommitAssetHosts(cameras.Select(c => c.Host));
            return true;
        }

        public bool ShuffleCombatArenas(int combatMin, int combatMax)
        {
            switch (context.LevelName)
            {
                case "am01":
                case "am02":
                case "am03":
                    short count1 = (short)context.Random.Next(combatMin, combatMax + 1);
                    short count2 = (short)context.Random.Next(combatMin, combatMax + 1);
                    short count3 = (short)context.Random.Next(combatMin, combatMax + 1);
                    SetCounterInitialValue("WAVE_1_COUNTER_01", count1);
                    SetCounterInitialValue("WAVE_1_DONE_COUNTER_01", count1);
                    SetCounterInitialValue("WAVE_2_COUNTER_01", count2);
                    SetCounterInitialValue("WAVE_2_DONE_COUNTER_01", count2);
                    SetCounterInitialValue("WAVE_3_COUNTER_01", count3);
                    SetCounterInitialValue("WAVE_3_DONE_COUNTER_01", count3);
                    return true;
            }
            return false;
        }

        public bool ShuffleBusStops()
        {
            var busStops = context.GetHostsByKind(AssetKind.FromDynamic(DynamicKind.BusStop))
                .Where(h => h.IsEvilHopBacked && h.EvilHopAsset is BusStopDynamicAsset)
                .Select(h => (Host: h, BusStop: (BusStopDynamicAsset)h.EvilHopAsset))
                .ToList();

            bool result = false;
            foreach (var (_, busStop) in busStops)
            {
                busStop.Physical.Character = (uint)context.Random.Next(0, 2);
                result = true;
            }

            context.CommitAssetHosts(busStops.Select(b => b.Host));

            if (context.LevelName == "hb01")
            {
                for (int i = 1; i < 4; i++)
                {
                    SetTaskDynasForVil("BUBBLEBUDDY_NPC_0" + i.ToString());
                    SetTaskDynasForVil("MRKRABS_NPC_0" + i.ToString());
                    SetTaskDynasForVil("PLANKTON_NPC_0" + i.ToString());
                }
                SetTaskDynasForVil("PATRICK_NPC_01");
            }
            else if (context.LevelName == "db04")
                SetTaskDynasForVil("NPC_SQUIDWARD");
            else if (context.LevelName == "db06")
                SetTaskDynasForVil("NPC_PATRICK");

            return result;
        }

        public bool ShufflePositionAssets(bool markers, bool pointers, bool teleBox)
        {
            var positionHosts = new List<AssetHost>();

            if (markers && context.Game == GameVersion.BFBB)
            {
                foreach (var name in GetMarkerNamesBfbb(context.LevelName))
                    positionHosts.Add(context.GetAssetHost(BKDRHash.Calculate(name)));
            }

            if (context.Game == GameVersion.BFBB && context.LevelName == "sm02")
            {
                OffsetMarkerY(BKDRHash.Calculate("CHECKPOINT_MK_01"), 0.5f, positionHosts);
                OffsetMarkerY(BKDRHash.Calculate("CHECKPOINT_MK_02"), 0.5f, positionHosts);
            }

            if (pointers && context.Game.IsIncrediblesOrTssm())
            {
                foreach (var host in context.GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Pointer)))
                {
                    if (VerifyPointer(host))
                        positionHosts.Add(host);
                }
            }

            if (teleBox)
            {
                foreach (var teleHost in context.GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Teleport)))
                {
                    if (TryGetTeleportMarkerId(teleHost, out var markerId))
                        positionHosts.Add(context.GetAssetHost(markerId));
                }
            }

            var positions = new List<Vector3>(positionHosts.Count);
            foreach (var host in positionHosts)
            {
                if (TryGetPositionableHostPosition(host, out var pos))
                    positions.Add(pos);
            }

            foreach (var host in positionHosts)
            {
                int value = context.Random.Next(0, positions.Count);
                SetPositionableHostPosition(host, positions[value]);
                positions.RemoveAt(value);
            }

            context.CommitAssetHosts(positionHosts);
            return positionHosts.Count != 0;
        }

        private void SetTaskDynasForVil(string vilAssetID) =>
            context.MutateHostById<VillainAsset>(
                BKDRHash.Calculate(vilAssetID),
                vil => vil.TaskWidgetSecondId = vil.TaskWidgetPrimeId);

        private void SetCounterInitialValue(string counterName, short value)
        {
            uint id = BKDRHash.Calculate(counterName);
            if (!context.TryGetEvilHopHost(id, out var host, out CounterAsset counter))
                throw new KeyNotFoundException($"Counter asset '{counterName}' [{id:X8}] not present in archive.");

            counter.InitialValue = value;
            context.CommitAssetHost(host);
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

        private void OffsetMarkerY(uint markerId, float deltaY, List<AssetHost> activeList)
        {
            var existing = activeList.FirstOrDefault(h => h.AssetID == markerId);
            if (existing != null)
            {
                if (TryGetPositionableHostPosition(existing, out var pos))
                    SetPositionableHostPosition(existing, new Vector3(pos.X, pos.Y + deltaY, pos.Z));
            }
            else if (context.TryGetHost(markerId, out var host))
            {
                if (TryGetPositionableHostPosition(host, out var pos))
                {
                    SetPositionableHostPosition(host, new Vector3(pos.X, pos.Y + deltaY, pos.Z));
                    context.CommitAssetHost(host);
                }
            }
        }

        private static bool TryGetTeleportMarkerId(AssetHost host, out uint markerId)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TeleportDynamicAsset tele))
            {
                markerId = tele.MarkerId.Value;
                return true;
            }

            markerId = 0;
            return false;
        }

        private static bool TryGetPositionableHostPosition(AssetHost host, out Vector3 position)
        {
            if (host.IsEvilHopBacked)
            {
                if (host.TryGetEvilHopAsset(out MarkerAsset marker))
                {
                    position = marker.Position;
                    return true;
                }
                if (host.TryGetEvilHopAsset(out PointerDynamicAsset pointer))
                {
                    position = pointer.Position;
                    return true;
                }
                if (host.TryGetEvilHopAsset(out EvilEntityAsset entity))
                {
                    position = entity.Position;
                    return true;
                }
            }

            if (host.LegacyAsset is IPositionableAsset legacyPos)
            {
                position = new Vector3(legacyPos.PositionX, legacyPos.PositionY, legacyPos.PositionZ);
                return true;
            }

            position = default;
            return false;
        }

        private static void SetPositionableHostPosition(AssetHost host, Vector3 position)
        {
            if (host.IsEvilHopBacked)
            {
                if (host.TryGetEvilHopAsset(out MarkerAsset marker))
                {
                    marker.Position = position;
                    return;
                }
                if (host.TryGetEvilHopAsset(out PointerDynamicAsset pointer))
                {
                    pointer.Position = position;
                    return;
                }
                if (host.TryGetEvilHopAsset(out EvilEntityAsset entity))
                {
                    entity.Position = position;
                    return;
                }
            }

            if (host.LegacyAsset is IPositionableAsset legacyPos)
            {
                legacyPos.PositionX = position.X;
                legacyPos.PositionY = position.Y;
                legacyPos.PositionZ = position.Z;
            }
        }

        private bool VerifyPointer(AssetHost pointer)
        {
            if (context.Game.IsIncrediblesOrTssm())
            {
                switch (context.LevelName)
                {
                    case "bb03":
                    case "jk01":
                        if (pointer.AssetName.Contains("RINGRACE_POINTER"))
                            return false;
                        break;
                    case "tt01":
                        if (pointer.AssetName.Contains("SONICGUITAR_POINTER"))
                            return false;
                        break;
                    case "pt03":
                        if (pointer.AssetName.Contains("GGTOKEN_POINTER"))
                            return false;
                        break;
                }
            }
            return true;
        }
    }
}
