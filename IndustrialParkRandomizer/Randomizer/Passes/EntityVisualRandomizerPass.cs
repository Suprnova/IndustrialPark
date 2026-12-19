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
    /// Wave 1 entity, platform speed, scale, floating block, color, visibility, LODT, and widescreen menu passes.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class EntityVisualRandomizerPass
    {
        private readonly IRandomizerArchiveContext context;

        public EntityVisualRandomizerPass(IRandomizerArchiveContext context)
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
            var types = new[]
            {
                AssetType.Boulder,
                AssetType.Button,
                AssetType.DestructibleObject,
                AssetType.Platform,
                AssetType.SimpleObject
            };

            var hosts = context.GetHostsWhere(h =>
                Array.IndexOf(types, h.AssetType) >= 0 &&
                !h.AssetName.Contains("track", StringComparison.OrdinalIgnoreCase));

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

            bool result = rings.Count != 0;
            var committed = new List<AssetHost>(rings.Count);

            while (rings.Count > 0)
            {
                int index = context.Random.Next(0, rings.Count);
                float scale = NextRandomFloat(context.Random, settings.ringScaleMin, settings.ringScaleMax);

                rings[index].Ring.Physical.Scale *= scale;
                rings[index].Ring.Physical.Radius *= 2 * scale;

                committed.Add(rings[index].Host);
                rings.RemoveAt(index);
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
                    uint fbPlatformHash = BKDRHash.Calculate("fb_platform");
                    var platforms = context.GetHostsByType(AssetType.Platform);

                    for (int i = 0; i < platforms.Count; i++)
                    {
                        var host = platforms[i];
                        bool exclude =
                            host.AssetName.Contains("dizzy", StringComparison.OrdinalIgnoreCase) ||
                            (context.LevelName == "fb03" && (host.AssetName.Equals("SPRING_SPRING_06") || host.AssetName.Equals("SPRING_DRIVE_MECH_06")));

                        if (!exclude && host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PlatformAsset evilPlat))
                        {
                            exclude = evilPlat.Physical.ModelId.Value == fbPlatformHash ||
                                      evilPlat.Links.Any(l => l.DestinationEvent == (short)TSSMEvent.Drivenby);
                        }

                        if (exclude)
                            platforms.RemoveAt(i--);
                    }

                    var positions = new List<Vector3>(platforms.Count);
                    foreach (var host in platforms)
                    {
                        if (TryGetEntityPosition(host, out var pos))
                            positions.Add(pos);
                    }

                    var drivenByPlatform = platforms.Count > 0 ? BuildDrivenByEntityIndex() : null;

                    foreach (var host in platforms)
                    {
                        int value = context.Random.Next(0, positions.Count);
                        TryGetEntityPosition(host, out var currentPos);
                        var delta = positions[value] - currentPos;

                        SetEntityPosition(host, positions[value]);
                        SetDeltaToDriven(host.AssetID, delta, drivenByPlatform);

                        positions.RemoveAt(value);
                    }

                    context.CommitAssetHosts(platforms);
                    return true;
                }
                default:
                    return false;
            }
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

        private void SetDeltaToDriven(uint assetID, Vector3 delta, Dictionary<uint, List<AssetHost>> drivenByPlatform)
        {
            if (drivenByPlatform == null || !drivenByPlatform.TryGetValue(assetID, out var drivenHosts))
                return;

            var committed = new List<AssetHost>(drivenHosts.Count);
            foreach (var existing in drivenHosts)
            {
                var host = context.TryGetHost(existing.AssetID, out var liveHost) ? liveHost : existing;
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
                {
                    evilEntity.Position += delta;
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity))
                {
                    legacyEntity.PositionX += delta.X;
                    legacyEntity.PositionY += delta.Y;
                    legacyEntity.PositionZ += delta.Z;
                    committed.Add(host);
                }
            }

            context.CommitAssetHosts(committed);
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

        public bool ShufflePlaceableColors(bool brightColors, bool strongColors)
        {
            var allowed = new[]
            {
                AssetType.Boulder, AssetType.Button, AssetType.DestructibleObject, AssetType.Hangable,
                AssetType.NPC, AssetType.Pendulum, AssetType.Pickup, AssetType.Platform,
                AssetType.Player, AssetType.SimpleObject, AssetType.Villain
            };

            var hosts = context.GetHostsByTypes(allowed);
            return context.MutateHosts<EvilEntityAsset, LegacyEntityAsset>(
                hosts,
                (_, evilEntity) =>
                {
                    var color = GetRandomColorVector(context.Random, brightColors, strongColors);
                    evilEntity.ColorMultiplier = new Rgba(color.X, color.Y, color.Z, evilEntity.ColorMultiplier.A);
                    return true;
                },
                (_, legacyEntity) =>
                {
                    var color = GetRandomColorVector(context.Random, brightColors, strongColors);
                    legacyEntity.ColorRed = color.X;
                    legacyEntity.ColorGreen = color.Y;
                    legacyEntity.ColorBlue = color.Z;
                    return true;
                });
        }

        public bool ShufflePlaceableDynaColors(bool brightColors, bool strongColors)
        {
            var hosts = context.GetHostsWhere(h => h.AssetKind.IsDynamic);
            return context.MutateHosts<DynamicAsset, DynaEnemy>(
                hosts,
                (_, evilDynamic) =>
                {
                    switch (evilDynamic)
                    {
                        case EnemySBDynamicAsset enemySb:
                        {
                            var color = GetRandomColorVector(context.Random, brightColors, strongColors);
                            enemySb.ColorMultiplier = new Rgba(color.X, color.Y, color.Z, enemySb.ColorMultiplier.A);
                            return true;
                        }
                        case EnemyIN2DynamicAsset enemyIn2:
                        {
                            var color = GetRandomColorVector(context.Random, brightColors, strongColors);
                            enemyIn2.ColorMultiplier = new Rgba(color.X, color.Y, color.Z, enemyIn2.ColorMultiplier.A);
                            return true;
                        }
                        case EnemyRATSDynamicAsset enemyRats:
                        {
                            var color = GetRandomColorVector(context.Random, brightColors, strongColors);
                            enemyRats.ColorMultiplier = new Rgba(color.X, color.Y, color.Z, enemyRats.ColorMultiplier.A);
                            return true;
                        }
                        default:
                            return false;
                    }
                },
                (_, legacyEnemy) =>
                {
                    var color = GetRandomColorVector(context.Random, brightColors, strongColors);
                    legacyEnemy.ColorRed = color.X;
                    legacyEnemy.ColorGreen = color.Y;
                    legacyEnemy.ColorBlue = color.Z;
                    return true;
                });
        }

        public bool MakeObjectsInvisible()
        {
            uint[] keepVisible =
            [
                BKDRHash.Calculate("fruit_throw.MINF"),
                BKDRHash.Calculate("fruit_freezy_bind.MINF"),
                BKDRHash.Calculate("trailer_hitch")
            ];

            var hosts = context.GetHostsByType(AssetType.SimpleObject);
            return context.MutateHosts<SimpleObjectAsset>(
                hosts,
                (_, simp) =>
                {
                    if (Array.IndexOf(keepVisible, simp.Physical.ModelId.Value) >= 0)
                        return false;

                    var c = simp.ColorMultiplier;
                    simp.ColorMultiplier = new Rgba(c.R, c.G, c.B, 0f);
                    simp.EntityFlags = EntityFlags.None;
                    return true;
                });
        }

        public bool WidescreenMenu()
        {
            uint[] scaledIds =
            [
                BKDRHash.Calculate("AAA MNU4 CAUSTICS SURFACE UI"),
                BKDRHash.Calculate("BLUE ALPHA 1 BAMBOO UI"),
                BKDRHash.Calculate("BLUE ALPHA 2 BAMBOO UI"),
                BKDRHash.Calculate("BLUE ALPHA 3 BAMBOO UI")
            ];

            foreach (var id in scaledIds)
            {
                var host = context.GetAssetHost(id);
                context.MutateHost<UIAsset>(
                    host,
                    ui => ui.Scale = new Vector3(ui.Scale.X * 4f / 3f, ui.Scale.Y, ui.Scale.Z));
            }

            uint[] widenedIds =
            [
                BKDRHash.Calculate("BLUE ALPHA 1 UI"),
                BKDRHash.Calculate("BLUE ALPHA 2 UI"),
                BKDRHash.Calculate("BLUE ALPHA 3 UI")
            ];

            foreach (var id in widenedIds)
            {
                var host = context.GetAssetHost(id);
                context.MutateHost<UIAsset>(
                    host,
                    ui =>
                    {
                        ui.Width = unchecked((ushort)(short)(ui.Width * 4f / 3f));
                        ui.Position = new Vector3(ui.Position.X - 107f, ui.Position.Y, ui.Position.Z);
                    });
            }

            return true;
        }
    }
}
