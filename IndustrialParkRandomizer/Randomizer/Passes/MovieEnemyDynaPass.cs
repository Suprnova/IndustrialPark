using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Randomizes TSSM/Incredibles supply crate and standard enemy DYNA types.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class MovieEnemyDynaPass
    {
        private readonly IRandomizerArchiveContext context;
        private readonly RandomizerHipImportService hipImportService;

        public MovieEnemyDynaPass(IRandomizerArchiveContext context, RandomizerHipImportService hipImportService)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
            this.hipImportService = hipImportService ?? throw new ArgumentNullException(nameof(hipImportService));
        }

        public bool RandomizeCrates(RandomizerSettings settings)
        {
            if (!context.Game.IsIncrediblesOrTssm() || !settings.Tiki_Types || !context.ContainsAssetWithType(DynamicKind.EnemySBSupplyCrate))
                return false;

            List<EnemySupplyCrateType> chooseFrom = new List<EnemySupplyCrateType>();
            if (settings.TikiProbabilities.WoodenTiki >= 0)
                chooseFrom.Add(EnemySupplyCrateType.crate_wood_bind);
            if (settings.TikiProbabilities.FloatingTiki >= 0)
                chooseFrom.Add(EnemySupplyCrateType.crate_hover_bind);
            if (settings.TikiProbabilities.ThunderTiki >= 0)
                chooseFrom.Add(EnemySupplyCrateType.crate_explode_bind);
            if (settings.TikiProbabilities.ShhhTiki >= 0)
                chooseFrom.Add(EnemySupplyCrateType.crate_shrink_bind);
            if (settings.TikiProbabilities.StoneTiki >= 0)
                chooseFrom.Add(EnemySupplyCrateType.crate_steel_bind);

            List<EnemySupplyCrateType> setTo = new List<EnemySupplyCrateType>();
            for (int i = 0; i < settings.TikiProbabilities.WoodenTiki; i++)
                setTo.Add(EnemySupplyCrateType.crate_wood_bind);
            for (int i = 0; i < settings.TikiProbabilities.FloatingTiki; i++)
                setTo.Add(EnemySupplyCrateType.crate_hover_bind);
            for (int i = 0; i < settings.TikiProbabilities.ThunderTiki; i++)
                setTo.Add(EnemySupplyCrateType.crate_explode_bind);
            for (int i = 0; i < settings.TikiProbabilities.ShhhTiki; i++)
                setTo.Add(EnemySupplyCrateType.crate_shrink_bind);
            for (int i = 0; i < settings.TikiProbabilities.StoneTiki; i++)
                setTo.Add(EnemySupplyCrateType.crate_steel_bind);

            return ShuffleBoxDynaTypes(chooseFrom, setTo);
        }

        public bool RandomizeEnemies(RandomizerSettings settings)
        {
            if (!context.Game.IsIncrediblesOrTssm() || !settings.Enemy_Types || !context.ContainsAssetWithType(DynamicKind.EnemySBStandard))
                return false;

            List<EnemyStandardType> chooseFrom = new List<EnemyStandardType>(24);

            if (settings.EnemyProbabilitiesMovie.Flinger_Desert >= 0)
                chooseFrom.Add(EnemyStandardType.flinger_v1_bind);
            if (settings.EnemyProbabilitiesMovie.Flinger_Trench >= 0)
                chooseFrom.Add(EnemyStandardType.flinger_v2_bind);
            if (settings.EnemyProbabilitiesMovie.Flinger_Junk >= 0)
                chooseFrom.Add(EnemyStandardType.flinger_v3_bind);
            if (settings.EnemyProbabilitiesMovie.Fogger_Desert >= 0)
                chooseFrom.Add(EnemyStandardType.fogger_de_bind);
            if (settings.EnemyProbabilitiesMovie.Fogger_Goofy >= 0)
                chooseFrom.Add(EnemyStandardType.fogger_gg_bind);
            if (settings.EnemyProbabilitiesMovie.Fogger_Junk >= 0)
                chooseFrom.Add(EnemyStandardType.fogger_jk_bind);
            if (settings.EnemyProbabilitiesMovie.Fogger_Plankton >= 0)
                chooseFrom.Add(EnemyStandardType.fogger_pt_bind);
            if (settings.EnemyProbabilitiesMovie.Fogger_Trench >= 0)
                chooseFrom.Add(EnemyStandardType.fogger_tr_bind);
            if (settings.EnemyProbabilitiesMovie.Fogger_Thug >= 0)
                chooseFrom.Add(EnemyStandardType.fogger_tt_bind);
            if (settings.EnemyProbabilitiesMovie.Fogger_Arena1 >= 0)
                chooseFrom.Add(EnemyStandardType.fogger_v1_bind);
            if (settings.EnemyProbabilitiesMovie.Fogger_Arena2 >= 0)
                chooseFrom.Add(EnemyStandardType.fogger_v2_bind);
            if (settings.EnemyProbabilitiesMovie.Fogger_Arena3 >= 0)
                chooseFrom.Add(EnemyStandardType.fogger_v3_bind);
            if (settings.EnemyProbabilitiesMovie.Mervyn >= 0)
                chooseFrom.Add(EnemyStandardType.mervyn_v3_bind);
            if (settings.EnemyProbabilitiesMovie.Minimerv >= 0)
                chooseFrom.Add(EnemyStandardType.minimerv_v1_bind);
            if (settings.EnemyProbabilitiesMovie.Popper_Trench >= 0)
                chooseFrom.Add(EnemyStandardType.popper_v1_bind);
            if (settings.EnemyProbabilitiesMovie.Popper_Plankton >= 0)
                chooseFrom.Add(EnemyStandardType.popper_v3_bind);
            if (settings.EnemyProbabilitiesMovie.Slammer_Goofy >= 0)
                chooseFrom.Add(EnemyStandardType.slammer_v1_bind);
            if (settings.EnemyProbabilitiesMovie.Slammer_Desert >= 0)
                chooseFrom.Add(EnemyStandardType.slammer_des_bind);
            if (settings.EnemyProbabilitiesMovie.Slammer_Thug >= 0)
                chooseFrom.Add(EnemyStandardType.slammer_v3_bind);
            if (settings.EnemyProbabilitiesMovie.Spinner_Thug >= 0)
                chooseFrom.Add(EnemyStandardType.spinner_v1_bind);
            if (settings.EnemyProbabilitiesMovie.Spinner_Junk >= 0)
                chooseFrom.Add(EnemyStandardType.spinner_v2_bind);
            if (settings.EnemyProbabilitiesMovie.Spinner_Plankton >= 0)
                chooseFrom.Add(EnemyStandardType.spinner_v3_bind);

            List<EnemyStandardType> setTo = new List<EnemyStandardType>();
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Flinger_Desert; i++)
                setTo.Add(EnemyStandardType.flinger_v1_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Flinger_Trench; i++)
                setTo.Add(EnemyStandardType.flinger_v2_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Flinger_Junk; i++)
                setTo.Add(EnemyStandardType.flinger_v3_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Desert; i++)
                setTo.Add(EnemyStandardType.fogger_de_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Goofy; i++)
                setTo.Add(EnemyStandardType.fogger_gg_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Junk; i++)
                setTo.Add(EnemyStandardType.fogger_jk_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Plankton; i++)
                setTo.Add(EnemyStandardType.fogger_pt_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Trench; i++)
                setTo.Add(EnemyStandardType.fogger_tr_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Thug; i++)
                setTo.Add(EnemyStandardType.fogger_tt_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Arena1; i++)
                setTo.Add(EnemyStandardType.fogger_v1_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Arena2; i++)
                setTo.Add(EnemyStandardType.fogger_v2_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Arena3; i++)
                setTo.Add(EnemyStandardType.fogger_v3_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Mervyn; i++)
                setTo.Add(EnemyStandardType.mervyn_v3_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Minimerv; i++)
                setTo.Add(EnemyStandardType.minimerv_v1_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Popper_Trench; i++)
                setTo.Add(EnemyStandardType.popper_v1_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Popper_Plankton; i++)
                setTo.Add(EnemyStandardType.popper_v3_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Slammer_Goofy; i++)
                setTo.Add(EnemyStandardType.slammer_v1_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Slammer_Desert; i++)
                setTo.Add(EnemyStandardType.slammer_des_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Slammer_Thug; i++)
                setTo.Add(EnemyStandardType.slammer_v3_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Spinner_Thug; i++)
                setTo.Add(EnemyStandardType.spinner_v1_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Spinner_Junk; i++)
                setTo.Add(EnemyStandardType.spinner_v2_bind);
            for (int i = 0; i < settings.EnemyProbabilitiesMovie.Spinner_Plankton; i++)
                setTo.Add(EnemyStandardType.spinner_v3_bind);

            return ShuffleEnemyDynaTypes(chooseFrom, setTo, settings.Enemies_Allow_Any_Type);
        }

        public bool ShuffleBoxDynaTypes(List<EnemySupplyCrateType> chooseFrom, List<EnemySupplyCrateType> setTo)
        {
            if (setTo.Count == 0)
                return false;

            var crateHosts = context.GetHostsByKind(AssetKind.FromDynamic(DynamicKind.EnemySBSupplyCrate))
                .Where(h => TryGetSupplyCrateType(h, out var crateType) && chooseFrom.Contains(crateType))
                .ToList();

            var committed = new List<AssetHost>();
            foreach (var host in crateHosts)
            {
                int index = context.Random.Next(0, setTo.Count);
                var nextType = setTo[index];

                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBSupplyCrateDynamicAsset evilCrate))
                {
                    evilCrate.Physical.ModelId = new AssetId((uint)nextType);
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out DynaEnemySupplyCrate legacyCrate))
                {
                    legacyCrate.CrateType = nextType;
                    committed.Add(host);
                }

                hipImportService.ImportCrateType(nextType, false);
            }

            context.CommitAssetHosts(committed);
            return crateHosts.Count != 0;
        }

        public bool ShuffleEnemyDynaTypes(List<EnemyStandardType> chooseFrom, List<EnemyStandardType> setTo, bool veryRandom)
        {
            if (setTo.Count == 0)
                return false;

            var enemyHosts = context.GetHostsByKind(AssetKind.FromDynamic(DynamicKind.EnemySBStandard))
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
                    int index = context.Random.Next(0, setTo.Count);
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
                        committed.Add(host);
                    }
                }
                else
                {
                    int index = context.Random.Next(0, altSetTo.Count);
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
                        committed.Add(host);
                    }
                }

                hipImportService.ImportDynaEnemyTypes(nextType, false);
            }

            context.CommitAssetHosts(committed);
            return enemyHosts.Count != 0;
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
    }
}
