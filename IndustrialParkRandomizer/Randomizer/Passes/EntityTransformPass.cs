using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using static IndustrialPark.Randomizer.RandomizerHelper;
using EvilAsset = EvilHop.Assets.Asset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles LODT scaling, platform/pendulum speeds, entity and ring scales, and floating block shuffles.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class EntityTransformPass
    {
        private static readonly uint FbPlatformModelHash = BKDRHash.Calculate("fb_platform");

        private static readonly AssetType[] ScaleTypes =
        [
            AssetType.Boulder,
            AssetType.Button,
            AssetType.DestructibleObject,
            AssetType.Platform,
            AssetType.SimpleObject
        ];

        private readonly IRandomizerArchiveContext context;

        public EntityTransformPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool MultiplyLODT(float value)
        {
            var lodTables = context.GetHostsByType(AssetType.LODTable);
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

            context.CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        public bool ShufflePlatSpeeds(RandomizerSettings settings)
        {
            if (context.Game == GameVersion.N100F && scoobySkipPlats.Contains(context.LevelName))
                return false;

            float minMultiSpeed = settings.speedMin;
            float maxMultiSpeed = settings.speedMax;
            float minMultiTime = settings.speedMax == 0 ? 0 : 1f / settings.speedMax;
            float maxMultiTime = settings.speedMin == 0 ? 0 : 1f / settings.speedMin;

            var hosts = context.GetHostsByTypes(AssetType.Platform, AssetType.Pendulum);
            return context.MutateHosts<EvilAsset>(
                hosts,
                (_, evilAsset) =>
                {
                    if (evilAsset is PlatformAsset plat)
                    {
                        MutateEvilMotion(plat.Motion, minMultiSpeed, maxMultiSpeed, minMultiTime, maxMultiTime);
                        return true;
                    }

                    if (evilAsset is PendulumAsset pend)
                    {
                        MutateEvilMotion(pend.Motion, minMultiSpeed, maxMultiSpeed, minMultiTime, maxMultiTime);
                        return true;
                    }

                    return false;
                });
        }

        private void MutateEvilMotion(EvilHop.Assets.Motion motion, float minMultiSpeed, float maxMultiSpeed, float minMultiTime, float maxMultiTime)
        {
            switch (motion)
            {
                case PlatformMotion.ConveyorBelt conveyor:
                    conveyor.Speed *= NextRandomFloat(context.Random, minMultiSpeed, maxMultiSpeed);
                    break;
                case PlatformMotion.Falling falling:
                    falling.Speed *= NextRandomFloat(context.Random, minMultiSpeed, maxMultiSpeed);
                    break;
                case PlatformMotion.Breakaway breakaway:
                    breakaway.BreakDelay *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    breakaway.ResetDelay *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    break;
                case PlatformMotion.TeeterTotter teeterTotter:
                    teeterTotter.InverseMass *= NextRandomFloat(context.Random, minMultiSpeed, maxMultiSpeed);
                    break;
                case EntityMotion.MovePoint movePoint:
                    movePoint.Speed *= NextRandomFloat(context.Random, minMultiSpeed, maxMultiSpeed);
                    break;
                case EntityMotion.Mechanism mechanism:
                    mechanism.PostReturnDelay *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    mechanism.ReturnDelay *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    mechanism.RotateAccelTime *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    mechanism.RotateDecelTime *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    mechanism.RotateTime *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    mechanism.SlideAccelTime *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    mechanism.SlideDecelTime *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    mechanism.SlideTime *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    break;
                case EntityMotion.Pendulum pendulum:
                    pendulum.Length *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    pendulum.Period *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    pendulum.Phase *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    pendulum.Range *= NextRandomFloat(context.Random, minMultiTime, maxMultiTime);
                    break;
            }
        }

        public bool ShuffleScales(RandomizerSettings settings)
        {
            var hosts = context.GetHostsByTypesWhere(
                ScaleTypes,
                h => !h.AssetName.Contains("track", StringComparison.OrdinalIgnoreCase));

            var committed = new List<AssetHost>();
            foreach (var host in hosts)
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
                {
                    if (evilEntity.Links.Any(l =>
                        l.DestinationEvent == (short)BFBBEvent.SetSkyDome &&
                        l.DestinationAssetId.Value == host.AssetID))
                    {
                        continue;
                    }

                    float scale = NextRandomFloat(context.Random, settings.scaleMin, settings.scaleMax);
                    evilEntity.Scale *= scale;

                    if (evilEntity is PlatformAsset plat && plat.Motion is PlatformMotion.Springboard springboard)
                    {
                        var heights = springboard.JumpHeights;
                        if (heights != null && heights.Length == 3)
                        {
                            springboard.JumpHeights = [heights[0] * scale, heights[1] * scale, heights[2] * scale];
                        }
                        springboard.BounceHeight *= scale;
                    }

                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity))
                {
                    bool isSkydome = false;
                    foreach (var l in legacyEntity.Links)
                    {
                        if (l.EventSendBFBB == BFBBEvent.SetSkyDome && l.TargetAsset.Equals(legacyEntity.assetID))
                        {
                            isSkydome = true;
                            break;
                        }
                    }

                    if (isSkydome)
                        continue;

                    float scale = NextRandomFloat(context.Random, settings.scaleMin, settings.scaleMax);
                    legacyEntity.ScaleX *= scale;
                    legacyEntity.ScaleY *= scale;
                    legacyEntity.ScaleZ *= scale;

                    if (legacyEntity is AssetPLAT plat && plat.PlatformSpecific is PlatSpecific_Springboard springboard)
                    {
                        springboard.Height1 *= scale;
                        springboard.Height2 *= scale;
                        springboard.Height3 *= scale;
                        springboard.HeightBubbleBounce *= scale;
                    }

                    committed.Add(host);
                }
            }

            context.CommitAssetHosts(committed);
            return hosts.Count != 0;
        }

        public bool ShuffleRingScales(RandomizerSettings settings)
        {
            var rings = context.GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Ring))
                .Where(h => h.IsEvilHopBacked && h.EvilHopAsset is RingDynamicAsset)
                .Select(h => (Host: h, Ring: (RingDynamicAsset)h.EvilHopAsset))
                .ToList();

            var ringPool = new IndexedRemovalPool<(AssetHost Host, RingDynamicAsset Ring)>(rings);
            bool result = ringPool.RemainingCount != 0;
            var committed = new List<AssetHost>(ringPool.RemainingCount);

            while (ringPool.RemainingCount > 0)
            {
                int index = context.Random.Next(0, ringPool.RemainingCount);
                float scale = NextRandomFloat(context.Random, settings.ringScaleMin, settings.ringScaleMax);

                var (host, ring) = ringPool.TakeAt(index);
                ring.Physical.Scale *= scale;
                ring.Physical.Radius *= 2 * scale;

                committed.Add(host);
            }

            context.CommitAssetHosts(committed);
            return result;
        }

        public bool ShuffleFloatingBlocks()
        {
            switch (context.LevelName)
            {
                case "fb01":
                case "fb02":
                case "fb03":
                {
                    bool isFb03 = context.LevelName == "fb03";
                    var platforms = context.GetHostsByType(AssetType.Platform);

                    int writeIndex = 0;
                    for (int i = 0; i < platforms.Count; i++)
                    {
                        var host = platforms[i];
                        bool exclude =
                            host.AssetName.Contains("dizzy", StringComparison.OrdinalIgnoreCase) ||
                            (isFb03 && (host.AssetName.Equals("SPRING_SPRING_06") || host.AssetName.Equals("SPRING_DRIVE_MECH_06")));

                        if (!exclude && host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PlatformAsset evilPlat))
                        {
                            exclude = evilPlat.Physical.ModelId.Value == FbPlatformModelHash ||
                                      HasDrivenByLink(evilPlat.Links);
                        }

                        if (!exclude)
                            platforms[writeIndex++] = host;
                    }

                    if (writeIndex < platforms.Count)
                        platforms.RemoveRange(writeIndex, platforms.Count - writeIndex);

                    var positions = new List<Vector3>(platforms.Count);
                    foreach (var host in platforms)
                    {
                        if (TryGetEntityPosition(host, out var pos))
                            positions.Add(pos);
                    }

                    var drivenByPlatform = platforms.Count > 0 ? BuildDrivenByEntityIndex() : null;
                    var committedDriven = drivenByPlatform is { Count: > 0 } ? new List<AssetHost>(drivenByPlatform.Count) : null;

                    var positionPool = new IndexedRemovalPool<Vector3>(positions);
                    foreach (var host in platforms)
                    {
                        int value = context.Random.Next(0, positionPool.RemainingCount);
                        var targetPos = positionPool.TakeAt(value);
                        TryGetEntityPosition(host, out var currentPos);
                        var delta = targetPos - currentPos;

                        SetEntityPosition(host, targetPos);
                        SetDeltaToDriven(host.AssetID, delta, drivenByPlatform, committedDriven);
                    }

                    if (committedDriven != null && committedDriven.Count > 0)
                        platforms.AddRange(committedDriven);

                    context.CommitAssetHosts(platforms);
                    return true;
                }
                default:
                    return false;
            }
        }

        private static bool HasDrivenByLink(IReadOnlyList<EvilHop.Assets.Link> links)
        {
            if (links == null)
                return false;

            for (int i = 0; i < links.Count; i++)
            {
                if (links[i].DestinationEvent == (short)TSSMEvent.Drivenby)
                    return true;
            }

            return false;
        }

        private Dictionary<uint, List<AssetHost>> BuildDrivenByEntityIndex()
        {
            var drivenByPlatform = new Dictionary<uint, List<AssetHost>>();

            foreach (var existing in context.RawHosts)
            {
                if (existing.IsEvilHopBacked && existing.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
                {
                    foreach (var link in evilEntity.Links)
                    {
                        if (link.DestinationEvent == (short)TSSMEvent.Drivenby)
                            AddDrivenHost(drivenByPlatform, link.DestinationAssetId.Value, existing);
                    }
                }
                else if (existing.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity) && legacyEntity.Links != null)
                {
                    foreach (var link in legacyEntity.Links)
                    {
                        if (link.EventSendTSSM == TSSMEvent.Drivenby)
                            AddDrivenHost(drivenByPlatform, link.TargetAsset, existing);
                    }
                }
            }

            return drivenByPlatform;
        }

        private static void AddDrivenHost(
            Dictionary<uint, List<AssetHost>> drivenByPlatform,
            uint driverAssetId,
            AssetHost drivenHost)
        {
            if (!drivenByPlatform.TryGetValue(driverAssetId, out var drivenHosts))
            {
                drivenHosts = new List<AssetHost>(1);
                drivenByPlatform[driverAssetId] = drivenHosts;
            }

            if (drivenHosts.Count == 0 || !ReferenceEquals(drivenHosts[^1], drivenHost))
                drivenHosts.Add(drivenHost);
        }

        private void SetDeltaToDriven(
            uint assetID,
            Vector3 delta,
            Dictionary<uint, List<AssetHost>> drivenByPlatform,
            List<AssetHost> committedDriven)
        {
            if (drivenByPlatform == null || !drivenByPlatform.TryGetValue(assetID, out var drivenHosts))
                return;

            foreach (var existing in drivenHosts)
            {
                var host = context.TryGetHost(existing.AssetID, out var liveHost) ? liveHost : existing;
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
                {
                    evilEntity.Position += delta;
                    committedDriven.Add(host);
                }
                else if (host.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity))
                {
                    legacyEntity.PositionX += delta.X;
                    legacyEntity.PositionY += delta.Y;
                    legacyEntity.PositionZ += delta.Z;
                    committedDriven.Add(host);
                }
            }
        }

        private static bool TryGetEntityPosition(AssetHost host, out Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
            {
                position = evilEntity.Position;
                return true;
            }

            if (host.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity))
            {
                position = new Vector3(legacyEntity.PositionX, legacyEntity.PositionY, legacyEntity.PositionZ);
                return true;
            }

            position = default;
            return false;
        }

        private static void SetEntityPosition(AssetHost host, Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
            {
                evilEntity.Position = position;
            }
            else if (host.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity))
            {
                legacyEntity.PositionX = position.X;
                legacyEntity.PositionY = position.Y;
                legacyEntity.PositionZ = position.Z;
            }
        }
    }
}
