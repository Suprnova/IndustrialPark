using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// World gameplay randomization pass covering timers, surfs, flythroughs, disco floors,
    /// boulder settings, move points, cameras, combat arenas, and bus stops.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class WorldGameplayPass
    {
        private readonly IRandomizerArchiveContext context;

        public WorldGameplayPass(IRandomizerArchiveContext context)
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
            CollectExcludedCameraIds(context.GetHostsByKind(DynamicKind.BusStop), ref excludedCameraIds);
            CollectExcludedCameraIds(context.GetHostsByKind(DynamicKind.Taxi), ref excludedCameraIds);

            if (excludedCameraIds != null)
                cameras.RemoveAll(c => excludedCameraIds.Contains(c.Host.AssetID));

            var positions = new Vector3[cameras.Count];
            var angles = new (Vector3 Forward, Vector3 Up, Vector3 Left, Vector3 ViewOffset)[cameras.Count];
            for (int i = 0; i < cameras.Count; i++)
            {
                var cam = cameras[i].Asset;
                positions[i] = cam.Position;
                angles[i] = (cam.Forward, cam.Up, cam.Left, cam.ViewOffset);
            }

            var positionPool = new IndexedRemovalPool<Vector3>(positions);
            var anglePool = new IndexedRemovalPool<(Vector3 Forward, Vector3 Up, Vector3 Left, Vector3 ViewOffset)>(angles);

            foreach (var (_, cam) in cameras)
            {
                int value1 = context.Random.Next(0, positionPool.RemainingCount);
                int value2 = context.Random.Next(0, anglePool.RemainingCount);

                cam.Position = positionPool.TakeAt(value1);
                var (forward, up, left, viewOffset) = anglePool.TakeAt(value2);
                cam.Forward = forward;
                cam.Up = up;
                cam.Left = left;
                cam.ViewOffset = viewOffset;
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
                    short count1 = (short)NextRandomIntInclusive(context.Random, combatMin, combatMax);
                    short count2 = (short)NextRandomIntInclusive(context.Random, combatMin, combatMax);
                    short count3 = (short)NextRandomIntInclusive(context.Random, combatMin, combatMax);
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

        private static void CollectExcludedCameraIds(List<AssetHost> hosts, ref HashSet<uint> excludedCameraIds)
        {
            foreach (var host in hosts)
            {
                excludedCameraIds ??= new HashSet<uint>();
                foreach (uint referencedId in host.GetHierarchy())
                    excludedCameraIds.Add(referencedId);
            }
        }
    }
}
