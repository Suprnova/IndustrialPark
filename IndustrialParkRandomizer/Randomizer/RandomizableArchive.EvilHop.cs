using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerHelper;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Phase 3a EvilHop / <see cref="AssetHost"/> port for <see cref="RandomizableArchive"/>.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public partial class RandomizableArchive
    {
        /// <summary>
        /// Resolves an <see cref="AssetHost"/> for an asset in this archive, returning repository-owned
        /// EvilHop-backed hosts directly and otherwise preferring <see cref="EvilHop.Assets.Asset"/> via
        /// <see cref="AssetCodec"/> whenever EvilHop 0.7.0 provides non-Untyped support.
        /// </summary>
        public AssetHost GetAssetHost(uint assetId)
        {
            var host = assetRepository.GetHost(assetId);
            return EnsurePreferredHost(host);
        }

        /// <summary>
        /// Enumerates all assets in this archive as <see cref="AssetHost"/> instances in archive order.
        /// </summary>
        public IReadOnlyList<AssetHost> GetAssetHosts()
        {
            var hosts = new List<AssetHost>();
            foreach (var host in assetRepository.Hosts)
                hosts.Add(EnsurePreferredHost(host));
            return hosts;
        }

        /// <summary>
        /// Attempts to host the specified asset as a strongly-typed <see cref="EvilHop.Assets.Asset"/>.
        /// </summary>
        public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset
        {
            if (assetRepository.TryGetHost(assetId, out var existing))
            {
                var candidate = EnsurePreferredHost(existing);
                if (candidate.IsEvilHopBacked && candidate.TryGetEvilHopAsset(out evilAsset))
                {
                    host = candidate;
                    return true;
                }
            }

            host = null;
            evilAsset = null;
            return false;
        }

        /// <summary>
        /// Commits a mutated <see cref="AssetHost"/> in place inside the archive repository.
        /// EvilHop-backed hosts are stored natively in <see cref="AssetRepository"/> without converting
        /// back to legacy <see cref="IndustrialPark.Assets.Asset"/> models, so <see cref="Archive.Save"/>
        /// serializes them directly via <see cref="AssetHost.ToAssetRecord()"/>.
        /// </summary>
        public void CommitAssetHost(AssetHost host)
        {
            ArgumentNullException.ThrowIfNull(host);

            if (host.IsEvilHopBacked)
            {
                assetRepository.AddHost(host);
                host.NotifyAssetChanged();
                return;
            }

            host.NotifyAssetChanged();
        }

        private AssetHost EnsurePreferredHost(AssetHost host)
        {
            if (host.IsEvilHopBacked || host.LegacyAsset == null)
                return host;

            if (!host.AssetKind.IsDynamic && !host.AssetKind.IsJspInfo &&
                host.AssetType.IsKnownAssetType() &&
                AssetSupport.Of(host.AssetType, Game) == SupportState.Untyped)
            {
                return host;
            }

            return CreateAssetHost(host.LegacyAsset);
        }

        private AssetHost CreateAssetHost(IndustrialPark.Assets.Asset legacy)
        {
            legacy.SetGame(Game);
            var record = AssetService.BuildAssetRecord(legacy, Platform);
            return AssetHost.FromRecord(record, preferEvilHop: true, legacyFallback: _ => legacy);
        }

        private List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetType != assetType)
                    continue;

                var host = EnsurePreferredHost(existing);
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out T typed))
                    result.Add((host, typed));
            }

            return result;
        }

        private List<AssetHost> GetHostsByType(AssetType assetType)
        {
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetType != assetType)
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

            return result;
        }

        private List<AssetHost> GetHostsByKind(AssetKind kind)
        {
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetKind != kind)
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

            return result;
        }

        private void CommitAssetHosts(IEnumerable<AssetHost> hosts)
        {
            foreach (var host in hosts)
                CommitAssetHost(host);
        }

        private float NextRandomFloat(float min, float max) =>
            min + (max - min) * (float)random.NextDouble();

        private bool RandomizeTimers(float timerMin, float timerMax)
        {
            var timers = GetEvilHopHostsByType<TimerAsset>(AssetType.Timer);
            foreach (var (_, timr) in timers)
                timr.Seconds *= NextRandomFloat(timerMin, timerMax);

            CommitAssetHosts(timers.Select(t => t.Host));
            return timers.Count > 0;
        }

        private bool RandomizeSurfs(float surfMin, float surfMax)
        {
            var surfs = GetEvilHopHostsByType<SurfaceAsset>(AssetType.Surface);
            foreach (var (_, surf) in surfs)
            {
                if (surf.Uvfxs.Length == 0)
                    continue;

                var uvfx = surf.Uvfxs[0];
                var speed = uvfx.TranslationSpeed;
                float newX = speed.X == 0 ? NextRandomFloat(surfMin, surfMax) : speed.X * NextRandomFloat(surfMin, surfMax);
                float newY = speed.Y == 0 ? NextRandomFloat(surfMin, surfMax) : speed.Y * NextRandomFloat(surfMin, surfMax);
                uvfx.TranslationSpeed = new Vector3(newX, newY, speed.Z);
            }

            CommitAssetHosts(surfs.Select(s => s.Host));
            return surfs.Count > 0;
        }

        private bool DisableFlys()
        {
            var committed = new List<AssetHost>();
            foreach (var host in GetHostsByType(AssetType.Fly))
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

            CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        public bool RandomizePickupPositions(bool skipSprings)
        {
            var pickups = GetHostsByType(AssetType.Pickup)
                .Where(IsSupportedPickupHost)
                .ToList();

            if (pickups.Count < 2)
                return false;

            if (Game == GameVersion.BFBB)
                VerifyPickupsBFBB(ref pickups);
            else if (Game.IsIncrediblesOrTssm())
                VerifyPickupsMovie(ref pickups);
            else if (Game == GameVersion.N100F)
                VerifyPickupsScooby(ref pickups, skipSprings);

            var positions = new List<Vector3>(pickups.Count);
            foreach (var host in pickups)
            {
                if (TryGetPickupPosition(host, out var position))
                    positions.Add(position);
            }

            foreach (var host in pickups)
            {
                int value = random.Next(0, positions.Count);
                SetPickupPosition(host, positions[value]);
                positions.RemoveAt(value);

                if (Game.IsIncrediblesOrTssm())
                    RemoveFromVolume(host.AssetID);
            }

            CommitAssetHosts(pickups);
            return true;
        }

        private static bool IsSupportedPickupHost(AssetHost host) =>
            (host.IsEvilHopBacked && host.TryGetEvilHopAsset<PickupAsset>(out _)) ||
            host.TryGetLegacyAsset<AssetPKUP>(out _);

        private static bool TryGetPickupPosition(AssetHost host, out Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
            {
                position = evilPickup.Position;
                return true;
            }

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
            {
                position = new Vector3(legacyPickup.PositionX, legacyPickup.PositionY, legacyPickup.PositionZ);
                return true;
            }

            position = default;
            return false;
        }

        private static void SetPickupPosition(AssetHost host, Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
            {
                evilPickup.Position = position;
            }
            else if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
            {
                legacyPickup.PositionX = position.X;
                legacyPickup.PositionY = position.Y;
                legacyPickup.PositionZ = position.Z;
            }
        }

        private static bool TryGetPickupHash(AssetHost host, out uint pickupHash)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
            {
                pickupHash = evilPickup.PickupHash;
                return true;
            }

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
            {
                pickupHash = legacyPickup.PickReferenceID;
                return true;
            }

            pickupHash = 0;
            return false;
        }

        private static bool HasBfbbMountLink(AssetHost host)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
                return evilPickup.Links.Any(link => link.DestinationEvent == (short)EventBFBB.Mount);

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
                return legacyPickup.Links.Any(link => link.EventSendBFBB == EventBFBB.Mount);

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

        public bool RandomizeFood()
        {
            var pickups = GetEvilHopHostsByType<PickupAsset>(AssetType.Pickup)
                .Where(p => Food.Contains((PickupReference)p.Asset.PickupHash))
                .ToList();

            if (pickups.Count == 0)
                return false;

            var food = new List<PickupReference>();

            foreach (var (_, pickup) in pickups)
            {
                if (food.Count == 0)
                    food.AddRange(Food.OrderBy(f => f));

                int index = random.Next(0, food.Count);
                pickup.PickupHash = (uint)food[index];
                food.RemoveAt(index);
            }

            CommitAssetHosts(pickups.Select(p => p.Host));
            return true;
        }

        private bool RandomizeSnackGates(float snackGateMin, float snackGateMax)
        {
            var pickups = GetEvilHopHostsByType<PickupAsset>(AssetType.Pickup)
                .Where(p => p.Asset.PickupHash == (uint)PickupReference.Snack_Gate)
                .ToList();

            if (pickups.Count == 0)
                return false;

            foreach (var (_, pickup) in pickups)
                pickup.PickupValue = (short)(pickup.PickupValue * NextRandomFloat(snackGateMin, snackGateMax));

            CommitAssetHosts(pickups.Select(p => p.Host));
            return true;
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
            switch (LevelName)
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
                    else if (assetRepository.Contains(goldenSpatulaId))
                    {
                        var spatulaHost = GetAssetHost(goldenSpatulaId);
                        if (IsSupportedPickupHost(spatulaHost) && TryGetPickupPosition(spatulaHost, out var pos))
                        {
                            SetPickupPosition(spatulaHost, new Vector3(pos.X, pos.Y + 2f, pos.Z));
                            CommitAssetHost(spatulaHost);
                        }
                    }
                    break;
                case "gl03":
                    if (TryGetAsset(new AssetID(0x0B48E8AC), out AssetDYNA dyna))
                    {
                        dyna.Links = [];
                        var targetEntry = assets.FirstOrDefault(p => p.AssetID == 0xF70F6FEEu);
                        if (targetEntry != null)
                        {
                            EnableAndShowPickup(targetEntry);
                        }
                        else if (assetRepository.Contains(0xF70F6FEEu))
                        {
                            var targetHost = GetAssetHost(0xF70F6FEEu);
                            if (IsSupportedPickupHost(targetHost))
                            {
                                EnableAndShowPickup(targetHost);
                                CommitAssetHost(targetHost);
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
            switch (LevelName)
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
            switch (LevelName)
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
            if (DontRandomizeKeys.Contains(LevelName))
                assets.RemoveAll(entry => TryGetPickupHash(entry, out var pickupHash) && pickupHash == 0x6F24CBD8u); // keys
        }

        private bool ShuffleCameras()
        {
            var cameras = GetEvilHopHostsByType<CameraAsset>(AssetType.Camera)
                .Where(c => c.Host.AssetName != "STARTCAM")
                .ToList();

            if (cameras.Count == 0)
                return false;

            for (int i = 0; i < cameras.Count; i++)
            {
                var whoTargets = FindWhoTargets(cameras[i].Host.AssetID);
                if (whoTargets.Count > 0 && whoTargets[0] is AssetDYNA dyna
                    && (dyna.Type == DynamicKind.BusStop || dyna.Type == DynamicKind.Taxi))
                {
                    cameras.RemoveAt(i);
                    i--;
                }
            }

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
                int value1 = random.Next(0, positions.Count);
                int value2 = random.Next(0, angles.Count);

                cam.Position = positions[value1];
                cam.Forward = angles[value2][0];
                cam.Up = angles[value2][1];
                cam.Left = angles[value2][2];
                cam.ViewOffset = angles[value2][3];

                positions.RemoveAt(value1);
                angles.RemoveAt(value2);
            }

            CommitAssetHosts(cameras.Select(c => c.Host));
            return true;
        }

        private bool ShuffleRingScales(RandomizerSettings settings)
        {
            var rings = GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Ring))
                .Where(h => h.IsEvilHopBacked && h.EvilHopAsset is RingDynamicAsset)
                .Select(h => (Host: h, Ring: (RingDynamicAsset)h.EvilHopAsset))
                .ToList();

            bool result = rings.Count != 0;
            var committed = new List<AssetHost>(rings.Count);

            while (rings.Count > 0)
            {
                int index = random.Next(0, rings.Count);
                float scale = NextRandomFloat(settings.ringScaleMin, settings.ringScaleMax);

                rings[index].Ring.Physical.Scale *= scale;
                rings[index].Ring.Physical.Radius *= 2 * scale;

                committed.Add(rings[index].Host);
                rings.RemoveAt(index);
            }

            CommitAssetHosts(committed);
            return result;
        }

        private bool ShuffleBusStops()
        {
            var busStops = GetHostsByKind(AssetKind.FromDynamic(DynamicKind.BusStop))
                .Where(h => h.IsEvilHopBacked && h.EvilHopAsset is BusStopDynamicAsset)
                .Select(h => (Host: h, BusStop: (BusStopDynamicAsset)h.EvilHopAsset))
                .ToList();

            bool result = false;
            foreach (var (_, busStop) in busStops)
            {
                busStop.Physical.Character = (uint)random.Next(0, 2);
                result = true;
            }

            CommitAssetHosts(busStops.Select(b => b.Host));

            if (LevelName == "hb01")
            {
                for (int i = 1; i < 4; i++)
                {
                    SetTaskDynasForVil("BUBBLEBUDDY_NPC_0" + i.ToString());
                    SetTaskDynasForVil("MRKRABS_NPC_0" + i.ToString());
                    SetTaskDynasForVil("PLANKTON_NPC_0" + i.ToString());
                }
                SetTaskDynasForVil("PATRICK_NPC_01");
            }
            else if (LevelName == "db04")
                SetTaskDynasForVil("NPC_SQUIDWARD");
            else if (LevelName == "db06")
                SetTaskDynasForVil("NPC_PATRICK");

            return result;
        }

        /// <summary>
        /// Shuffles TSSM/Incredibles supply crate DYNA types. Uses EvilHop 0.7.0's typed
        /// <see cref="EnemySBSupplyCrateDynamicAsset"/> on TSSM and falls back cleanly to the
        /// transitional legacy <see cref="DynaEnemySupplyCrate"/> via <see cref="AssetHost"/> on Incredibles
        /// (where EvilHop 0.7.0 leaves Enemy:SB:SupplyCrate Untyped).
        /// </summary>
        private bool ShuffleBoxDynaTypes(List<EnemySupplyCrateType> chooseFrom, List<EnemySupplyCrateType> setTo)
        {
            if (setTo.Count == 0)
                return false;

            var crateHosts = GetHostsByKind(AssetKind.FromDynamic(DynamicKind.EnemySBSupplyCrate))
                .Where(h => TryGetSupplyCrateType(h, out var crateType) && chooseFrom.Contains(crateType))
                .ToList();

            var committed = new List<AssetHost>();
            foreach (var host in crateHosts)
            {
                int index = random.Next(0, setTo.Count);
                var nextType = setTo[index];

                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBSupplyCrateDynamicAsset evilCrate))
                {
                    evilCrate.Physical.ModelId = new AssetId((uint)nextType);
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out DynaEnemySupplyCrate legacyCrate))
                {
                    legacyCrate.CrateType = nextType;
                }

                ImportCrateType(nextType, false);
            }

            CommitAssetHosts(committed);
            return crateHosts.Count != 0;
        }

        private static bool TryGetSupplyCrateType(AssetHost host, out EnemySupplyCrateType crateType)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBSupplyCrateDynamicAsset evilCrate))
            {
                crateType = (EnemySupplyCrateType)evilCrate.Physical.ModelId.Value;
                return true;
            }

            if (host.TryGetLegacyAsset(out DynaEnemySupplyCrate legacyCrate))
            {
                crateType = legacyCrate.CrateType;
                return true;
            }

            crateType = default;
            return false;
        }

        /// <summary>
        /// Shuffles TSSM/Incredibles standard enemy DYNA types. Uses EvilHop 0.7.0's typed
        /// <see cref="EnemySBStandardDynamicAsset"/> on TSSM and falls back cleanly to the
        /// transitional legacy <see cref="DynaEnemyStandard"/> via <see cref="AssetHost"/> on Incredibles
        /// (where EvilHop 0.7.0 leaves Enemy:SB:Standard Untyped).
        /// </summary>
        private bool ShuffleEnemyDynaTypes(List<EnemyStandardType> chooseFrom, List<EnemyStandardType> setTo, bool veryRandom)
        {
            if (setTo.Count == 0)
                return false;

            var enemyHosts = GetHostsByKind(AssetKind.FromDynamic(DynamicKind.EnemySBStandard))
                .Where(h => TryGetStandardEnemyType(h, out var enemyType) && chooseFrom.Contains(enemyType))
                .ToList();

            var altSetTo = enemyHosts
                .Select(h => TryGetStandardEnemyType(h, out var enemyType) ? enemyType : default)
                .ToList();

            var committed = new List<AssetHost>();
            foreach (var host in enemyHosts)
            {
                EnemyStandardType nextType;
                if (veryRandom)
                {
                    int index = random.Next(0, setTo.Count);
                    nextType = setTo[index];

                    if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBStandardDynamicAsset evilEnemy))
                    {
                        evilEnemy.Physical.ModelId = new AssetId((uint)nextType);
                        evilEnemy.Physical.EnemyFlags = 12;
                        evilEnemy.Physical.Unknown1 = 0;
                        evilEnemy.Physical.Unknown2 = 0;
                        evilEnemy.Physical.Unknown3 = 0;
                        evilEnemy.Physical.Unknown4 = 0;
                        committed.Add(host);
                    }
                    else if (host.TryGetLegacyAsset(out DynaEnemyStandard legacyEnemy))
                    {
                        legacyEnemy.EnemyType = nextType;
                        legacyEnemy.EnemyFlags.FlagValueInt = 12;
                        legacyEnemy.Unknown5C = 0;
                        legacyEnemy.Unknown60 = 0;
                        legacyEnemy.Unknown64 = 0;
                        legacyEnemy.Unknown68 = 0;
                    }
                }
                else
                {
                    int index = random.Next(0, altSetTo.Count);
                    nextType = altSetTo[index];
                    altSetTo.RemoveAt(index);

                    if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBStandardDynamicAsset evilEnemy))
                    {
                        evilEnemy.Physical.ModelId = new AssetId((uint)nextType);
                        committed.Add(host);
                    }
                    else if (host.TryGetLegacyAsset(out DynaEnemyStandard legacyEnemy))
                    {
                        legacyEnemy.EnemyType = nextType;
                    }
                }

                ImportDynaEnemyTypes(nextType, false);
            }

            CommitAssetHosts(committed);
            return enemyHosts.Count != 0;
        }

        private static bool TryGetStandardEnemyType(AssetHost host, out EnemyStandardType enemyType)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBStandardDynamicAsset evilEnemy))
            {
                enemyType = (EnemyStandardType)evilEnemy.Physical.ModelId.Value;
                return true;
            }

            if (host.TryGetLegacyAsset(out DynaEnemyStandard legacyEnemy))
            {
                enemyType = legacyEnemy.EnemyType;
                return true;
            }

            enemyType = default;
            return false;
        }

        private bool ShuffleCombatArenas(int combatMin, int combatMax)
        {
            switch (LevelName)
            {
                case "am01":
                case "am02":
                case "am03":
                    short count1 = (short)random.Next(combatMin, combatMax + 1);
                    short count2 = (short)random.Next(combatMin, combatMax + 1);
                    short count3 = (short)random.Next(combatMin, combatMax + 1);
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

        private void SetCounterInitialValue(string counterName, short value)
        {
            uint id = BKDRHash.Calculate(counterName);
            if (!TryGetEvilHopHost(id, out var host, out CounterAsset counter))
                throw new KeyNotFoundException($"Counter asset '{counterName}' [{id:X8}] not present in archive.");

            counter.InitialValue = value;
            CommitAssetHost(host);
        }

        private bool RandomizeBoulderSettings(RandomizerSettings settings)
        {
            float min = settings.boulderMin;
            float max = settings.boulderMax;

            var committed = new List<AssetHost>();
            foreach (var host in GetHostsByType(AssetType.Boulder))
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out BoulderAsset boul))
                {
                    boul.Gravity *= NextRandomFloat(min, max);
                    boul.Mass *= NextRandomFloat(min, max);
                    boul.Bounce *= NextRandomFloat(min, max);
                    boul.Friction *= NextRandomFloat(min, max);
                    boul.StaticFriction *= NextRandomFloat(min, max);
                    boul.MaxVelocity *= NextRandomFloat(min, max);
                    boul.MaxAngularVelocity *= NextRandomFloat(min, max);
                    boul.Stickiness *= NextRandomFloat(min, max);
                    boul.BounceDamping *= NextRandomFloat(min, max);
                    boul.KillTimer *= NextRandomFloat(min, max);
                    boul.InnerRadius *= NextRandomFloat(min, max);
                    boul.OuterRadius *= NextRandomFloat(min, max);
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out AssetBOUL legacyBoul))
                {
                    legacyBoul.Gravity *= NextRandomFloat(min, max);
                    legacyBoul.Mass *= NextRandomFloat(min, max);
                    legacyBoul.BounceFactor *= NextRandomFloat(min, max);
                    legacyBoul.Friction *= NextRandomFloat(min, max);
                    legacyBoul.StartFriction *= NextRandomFloat(min, max);
                    legacyBoul.MaxLinearVelocity *= NextRandomFloat(min, max);
                    legacyBoul.MaxAngularVelocity *= NextRandomFloat(min, max);
                    legacyBoul.Stickiness *= NextRandomFloat(min, max);
                    legacyBoul.BounceDamp *= NextRandomFloat(min, max);
                    legacyBoul.KillTimer *= NextRandomFloat(min, max);
                    legacyBoul.InnerRadius *= NextRandomFloat(min, max);
                    legacyBoul.OuterRadius *= NextRandomFloat(min, max);
                    committed.Add(host);
                }
            }

            CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        private bool RandomizeMovePointRadius(RandomizerSettings settings)
        {
            float min = settings.mvptMin;
            float max = settings.mvptMax;

            var movePoints = GetEvilHopHostsByType<MovePointAsset>(AssetType.MovePoint);

            foreach (var (host, mvpt) in movePoints)
            {
                if (mvpt.ArenaRadius != -1)
                    mvpt.ArenaRadius *= NextRandomFloat(min, max);
                if (host.Game != GameVersion.N100F)
                {
                    if (mvpt.ZoneRadius != -1)
                        mvpt.ZoneRadius *= NextRandomFloat(min, max);
                    if (mvpt.Delay != -1)
                        mvpt.Delay *= NextRandomFloat(min, max);
                }
            }

            CommitAssetHosts(movePoints.Select(m => m.Host));
            return movePoints.Count != 0;
        }

        public List<(AssetHost Host, PortalAsset Portal)> ValidWarpHosts(List<string> toSkip) =>
            GetEvilHopHostsByType<PortalAsset>(AssetType.Portal)
                .Where(p => !IsWarpToSameLevel(LevelName, p.Asset.SceneId) &&
                            !PortInToSkip(Game, LevelName, p.Host.AssetName, p.Asset.SceneId, toSkip))
                .ToList();

        public List<string> GetWarpNames(List<string> toSkip) =>
            ValidWarpHosts(toSkip).Select(p => p.Portal.SceneId).ToList();

        public bool SetWarpNames(List<string> toSkip, ref List<string> warpNames, ref List<(string, string, string)> warpRandomizerOutput, HashSet<string> unique, ref Dictionary<string, List<string>> markerNames)
        {
            var warpsRandomizer = ValidWarpHosts(toSkip);

            foreach (var (_, port) in warpsRandomizer)
            {
                if (ShouldFillWithUnique(warpNames))
                    warpNames.AddRange(unique.OrderBy(x => x));

                var localWarpNames = warpNames.Where(name => !IsWarpToSameLevel(LevelName, name)).ToList();
                int index = random.Next(0, localWarpNames.Count);

                warpRandomizerOutput.Add((LevelName.ToUpper(), port.SceneId.ToUpper(), localWarpNames[index].ToUpper()));

                port.SceneId = localWarpNames[index];
                port.Angle = NextRandomFloat(0f, 360f);
                port.MarkerId = default;

                if (markerNames.TryGetValue(port.SceneId.ToLower(), out var localMarkerNames))
                {
                    if (localMarkerNames.Count == 0 && Game == GameVersion.N100F)
                        localMarkerNames.AddRange(GetMarkerNamesScooby(localWarpNames[index]));

                    if (localMarkerNames.Count > 0)
                    {
                        var mrkrIndex = random.Next(0, localMarkerNames.Count);
                        port.MarkerId = new AssetId(BKDRHash.Calculate(localMarkerNames[mrkrIndex]));
                        localMarkerNames.RemoveAt(mrkrIndex);
                    }
                }

                warpNames.Remove(localWarpNames[index]);
            }

            CommitAssetHosts(warpsRandomizer.Select(w => w.Host));

            if (Game == GameVersion.N100F && LevelName == "w026")
            {
                RemoveAsset(new AssetID("BLOCKER_SO"));
                RemoveAsset(new AssetID("GUM_COND"));
            }

            return warpsRandomizer.Count != 0;
        }

        public bool MultiplyLODT(float value)
        {
            var lodTables = GetHostsByType(AssetType.LODTable);
            var committed = new List<AssetHost>();

            foreach (var host in lodTables)
            {
                if (host.AssetFileName == "lodt_doubled")
                    continue;

                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out LODTableAsset lodt))
                {
                    host.AssetFileName = "lodt_doubled";

                    foreach (var entry in lodt.Entries)
                    {
                        entry.NoRenderDistance *= value;
                        entry.Lod1Distance *= value;
                        entry.Lod2Distance *= value;
                        entry.Lod3Distance *= value;
                    }

                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out AssetLODT legacyLodt))
                {
                    host.AssetFileName = "lodt_doubled";

                    foreach (var entry in legacyLodt.Entries)
                    {
                        entry.MaxDistance *= value;
                        entry.LOD1_MinDistance *= value;
                        entry.LOD2_MinDistance *= value;
                        entry.LOD3_MinDistance *= value;
                    }

                    committed.Add(host);
                }
            }

            CommitAssetHosts(committed);
            return committed.Count > 0;
        }
    }
}
