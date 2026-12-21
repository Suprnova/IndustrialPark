using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles placeable entity colors, DYNA enemy colors, object visibility, and widescreen menu UI scaling.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class EntityVisualPass
    {
        private readonly IRandomizerArchiveContext context;

        public EntityVisualPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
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
                        case TrainCarDynamicAsset trainCar:
                        {
                            var color = GetRandomColorVector(context.Random, brightColors, strongColors);
                            trainCar.ColorMultiplier = new Rgba(color.X, color.Y, color.Z, trainCar.ColorMultiplier.A);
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
