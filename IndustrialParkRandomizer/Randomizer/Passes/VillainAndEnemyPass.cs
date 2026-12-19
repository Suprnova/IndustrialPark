using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using static IndustrialPark.Randomizer.RandomizerHelper;
using EvilLink = EvilHop.Assets.Link;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Randomizes BFBB villain/tiki types, TSSM/Incredibles crate and standard enemy DYNA types,
    /// Arf/Tubelet child management, and random player spawn switching.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class VillainAndEnemyPass
    {
        private readonly IRandomizerArchiveContext context;
        private readonly RandomizerHipImportService hipImportService;

        public VillainAndEnemyPass(IRandomizerArchiveContext context, RandomizerHipImportService hipImportService)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
            this.hipImportService = hipImportService ?? throw new ArgumentNullException(nameof(hipImportService));
        }

        public bool RandomizeTikisCrates(RandomizerSettings settings)
        {
            if (context.Game == GameVersion.BFBB)
            {
                if (settings.Tiki_Types && context.ContainsAssetWithType(AssetType.Villain))
                {
                    List<NpcType_BFBB> chooseFrom = new List<NpcType_BFBB>();
                    if (settings.TikiProbabilities.WoodenTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_wooden_bind);
                    if (settings.TikiProbabilities.FloatingTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_lovey_dovey_bind);
                    if (settings.TikiProbabilities.ThunderTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_thunder_bind);
                    if (settings.TikiProbabilities.ShhhTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_shhhh_bind);
                    if (settings.TikiProbabilities.StoneTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_stone_bind);

                    List<NpcType_BFBB> setTo = new List<NpcType_BFBB>();
                    for (int i = 0; i < settings.TikiProbabilities.WoodenTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_wooden_bind);
                    for (int i = 0; i < settings.TikiProbabilities.FloatingTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_lovey_dovey_bind);
                    for (int i = 0; i < settings.TikiProbabilities.ThunderTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_thunder_bind);
                    for (int i = 0; i < settings.TikiProbabilities.ShhhTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_shhhh_bind);
                    for (int i = 0; i < settings.TikiProbabilities.StoneTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_stone_bind);

                    if (context.LevelName == "kf04")
                        chooseFrom.Remove(NpcType_BFBB.tiki_stone_bind);

                    return ShuffleVilTypes(chooseFrom, setTo, settings.Tiki_Models, settings.Tiki_Allow_Any_Type, false);
                }
            }
            else if (context.Game.IsIncrediblesOrTssm())
            {
                if (settings.Tiki_Types && context.ContainsAssetWithType(DynamicKind.EnemySBSupplyCrate))
                {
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
            }

            return false;
        }

        public bool RandomizeEnemies(RandomizerSettings settings)
        {
            if (context.Game == GameVersion.BFBB)
            {
                if (settings.Enemy_Types && context.ContainsAssetWithType(AssetType.Villain))
                {
                    List<NpcType_BFBB> chooseFrom = new List<NpcType_BFBB>(16);
                    if (settings.EnemyProbabilities.Fodder >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_0a_fodder_bind);
                    if (settings.EnemyProbabilities.Hammer >= 0)
                        chooseFrom.Add(NpcType_BFBB.ham_bind);
                    if (settings.EnemyProbabilities.Tartar >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_tar_bind);
                    if (settings.EnemyProbabilities.GLove >= 0)
                        chooseFrom.Add(NpcType_BFBB.g_love_bind);
                    if (settings.EnemyProbabilities.Chuck >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_chuck_bind);
                    if (settings.EnemyProbabilities.Monsoon >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_4a_monsoon_bind);
                    if (settings.EnemyProbabilities.Sleepytime >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_sleepytime_bind);
                    if (settings.EnemyProbabilities.Arf >= 0 && ArfAllowed())
                        chooseFrom.Add(NpcType_BFBB.robot_arf_bind);
                    if (settings.EnemyProbabilities.Tubelets >= 0 && TubeletsAllowed())
                        chooseFrom.Add(NpcType_BFBB.tubelet_bind);
                    if (settings.EnemyProbabilities.Slick >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_9a_bind);
                    if (settings.EnemyProbabilities.BombBot >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_0a_bomb_bind);
                    if (settings.EnemyProbabilities.BzztBot >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_0a_bzzt_bind);
                    if (settings.EnemyProbabilities.ChompBot >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_0a_chomper_bind);

                    List<NpcType_BFBB> setTo = new List<NpcType_BFBB>();
                    for (int i = 0; i < settings.EnemyProbabilities.Fodder; i++)
                        setTo.Add(NpcType_BFBB.robot_0a_fodder_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Hammer; i++)
                        setTo.Add(NpcType_BFBB.ham_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Tartar; i++)
                        setTo.Add(NpcType_BFBB.robot_tar_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.GLove; i++)
                        setTo.Add(NpcType_BFBB.g_love_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Chuck; i++)
                        setTo.Add(NpcType_BFBB.robot_chuck_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Monsoon; i++)
                        setTo.Add(NpcType_BFBB.robot_4a_monsoon_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Sleepytime; i++)
                        setTo.Add(NpcType_BFBB.robot_sleepytime_bind);
                    if (ArfAllowed())
                        for (int i = 0; i < settings.EnemyProbabilities.Arf; i++)
                            setTo.Add(NpcType_BFBB.robot_arf_bind);
                    if (TubeletsAllowed())
                        for (int i = 0; i < settings.EnemyProbabilities.Tubelets; i++)
                            setTo.Add(NpcType_BFBB.tubelet_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Slick; i++)
                        setTo.Add(NpcType_BFBB.robot_9a_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.BombBot; i++)
                        setTo.Add(NpcType_BFBB.robot_0a_bomb_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.BzztBot; i++)
                        setTo.Add(NpcType_BFBB.robot_0a_bzzt_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.ChompBot; i++)
                        setTo.Add(NpcType_BFBB.robot_0a_chomper_bind);

                    return ShuffleVilTypes(chooseFrom, setTo, false, settings.Enemies_Allow_Any_Type, true);
                }
            }
            else if (context.Game.IsIncrediblesOrTssm())
            {
                if (settings.Enemy_Types && context.ContainsAssetWithType(DynamicKind.EnemySBStandard))
                {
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
            }

            return false;
        }

        public bool RandomizePlayerOnSpawn()
        {
            var groupHost = context.PlaceTemplateHost(AssetTemplate.Group, "IP_RANDO_PLAYER_GRUP");
            uint spongebobId = BKDRHash.Calculate("SPONGEBOB");

            var timerIds = new List<uint>(3);
            for (int i = 0; i < 3; i++)
            {
                int characterIndex = i;
                var timerHost = context.PlaceTemplateHost(AssetTemplate.Timer, "IP_RANDO_PLAYER_TIMR");
                context.MutateHost<TimerAsset>(
                    timerHost,
                    timer =>
                    {
                        timer.Seconds = 0.1f;
                        timer.Links.Clear();
                        timer.Links.Add(CreateEvilLink(
                            BFBBEvent.Expired,
                            BFBBEvent.PlrSwitchCharacter,
                            spongebobId,
                            characterIndex));
                        timer.Links.Add(CreateEvilLink(
                            BFBBEvent.Expired,
                            BFBBEvent.Reset,
                            timerHost.AssetID));
                    });

                timerIds.Add(timerHost.AssetID);
            }

            context.MutateHost<GroupAsset>(
                groupHost,
                group =>
                {
                    group.GroupFlags = GroupAsset.EventMode.Random;
                    group.Links.Clear();
                    group.Links.Add(CreateEvilLink(
                        BFBBEvent.SceneBegin,
                        BFBBEvent.Run,
                        groupHost.AssetID));
                    group.Items.Clear();
                    foreach (var id in timerIds)
                        group.Items.Add(new AssetId(id));
                });

            return true;
        }

        public HashSet<NpcType_BFBB> GetEnemyTypes()
        {
            var outSet = new HashSet<NpcType_BFBB>();
            foreach (var host in context.GetHostsByType(AssetType.Villain))
            {
                if (!TryGetVillainNpcType(host, out var npcType) || !importVilTypes.Contains(npcType))
                    continue;

                if (TryGetVillainModelId(host, out var modelId) && !context.ContainsAsset(modelId))
                    outSet.Add(npcType);
            }
            return outSet;
        }

        public bool ShuffleVilTypes(List<NpcType_BFBB> chooseFrom, List<NpcType_BFBB> setTo, bool mixModels, bool veryRandom, bool enemies)
        {
            if (veryRandom && (context.LevelName == "sm01" || context.LevelName == "gl01" || context.LevelName == "bb01" || context.LevelName == "bb02"))
            {
                HashSet<NpcType_BFBB> uniqueSetTo = [.. setTo];

                while (uniqueSetTo.Count > 6)
                {
                    NpcType_BFBB randomRemove = setTo[context.Random.Next(0, setTo.Count)];
                    setTo.RemoveAll(s => s == randomRemove);
                    uniqueSetTo.Remove(randomRemove);
                }
            }

            if (setTo.Count == 0)
                return false;

            var vilHosts = context.GetHostsByType(AssetType.Villain)
                .Where(h => TryGetVillainNpcType(h, out var npcType) && chooseFrom.Contains(npcType))
                .ToList();

            var vilTypes = vilHosts.Select(h => TryGetVillainNpcType(h, out var npcType) ? npcType : default).ToList();
            var models = vilHosts.Select(h => TryGetVillainModelId(h, out var modelId) ? modelId : 0u).ToList();

            foreach (var host in vilHosts)
            {
                if (TryGetVillainNpcType(host, out var currentType) &&
                    (currentType == NpcType_BFBB.robot_arf_bind || currentType == NpcType_BFBB.tubelet_bind))
                {
                    KillKids(host);
                }

                int vilTypesIndex = context.Random.Next(0, vilTypes.Count);
                int modelIndex = mixModels ? context.Random.Next(0, vilTypes.Count) : vilTypesIndex;

                var nextType = veryRandom ? setTo[context.Random.Next(0, setTo.Count)] : vilTypes[vilTypesIndex];
                uint nextModelId = enemies && veryRandom
                    ? BKDRHash.Calculate(nextType == NpcType_BFBB.robot_sleepytime_bind
                        ? "robot_sleepy-time_bind.MINF"
                        : nextType + ".MINF")
                    : models[modelIndex];

                SetVillainTypeAndModel(host, nextType, nextModelId);

                vilTypes.RemoveAt(vilTypesIndex);
                models.RemoveAt(modelIndex);

                if (nextType == NpcType_BFBB.robot_arf_bind || nextType == NpcType_BFBB.tubelet_bind)
                    CreateKids(host);

                context.CommitAssetHost(host);
                hipImportService.ImportNpcFile(nextType);
            }

            return vilHosts.Count != 0;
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

        private bool ArfAllowed() => !new[] { "hb07", "bb02", "rb01", "sm03" }.Contains(context.LevelName);

        private bool TubeletsAllowed() => !new[] { "jf01", "jf02", "jf03", "bb02", "gl01", "rb01", "sm03", "db04" }.Contains(context.LevelName);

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

        private static bool TryGetVillainNpcType(AssetHost host, out NpcType_BFBB npcType)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out VillainAsset vil))
            {
                npcType = (NpcType_BFBB)vil.NpcModelId.Value;
                return true;
            }

            npcType = default;
            return false;
        }

        private static bool TryGetVillainModelId(AssetHost host, out uint modelId)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out VillainAsset vil))
            {
                modelId = vil.Physical.ModelId.Value;
                return true;
            }

            modelId = 0;
            return false;
        }

        private static void SetVillainTypeAndModel(AssetHost host, NpcType_BFBB npcType, uint modelId)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out VillainAsset vil))
            {
                vil.NpcModelId = new AssetId((uint)npcType);
                vil.Physical.ModelId = new AssetId(modelId);
            }
        }

        private void KillKids(AssetHost vilHost)
        {
            switch (context.LevelName)
            {
                case "bc01":
                case "bc03":
                    if (vilHost.AssetName == "ARF_NPC_01")
                    {
                        context.RemoveAsset(new AssetID("ARFDOG_NPC_01"));
                        context.RemoveAsset(new AssetID("ARFDOG_NPC_010"));
                        context.RemoveAsset(new AssetID("ARFDOG_NPC_011"));
                    }
                    break;
                case "bc02":
                    if (vilHost.AssetName == "ARF_NPC_01")
                    {
                        foreach (var name in new[] { "ARF_01_DOG_01", "ARF_01_DOG_02", "ARF_01_DOG_03", "ARF_01_DOG_04", "ARF_01_DOG_05" })
                            context.RemoveAsset(new AssetID(name));
                    }
                    break;
                case "kf01":
                    if (vilHost.AssetName == "ROBOT_ARF_NPC_01")
                    {
                        context.RemoveAsset(new AssetID("ROBOT_ARFDOG_NPC_011"));
                        context.RemoveAsset(new AssetID("ROBOT_ARFDOG_NPC_012"));
                    }
                    else if (vilHost.AssetName == "ROBOTTUBELET_NPC_01")
                    {
                        context.RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_011"));
                        context.RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_012"));
                    }
                    else if (vilHost.AssetName == "ROBOTTUBELET_NPC_02")
                    {
                        context.RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_021"));
                        context.RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_022"));
                    }
                    else if (vilHost.AssetName == "ROBOTTUBELET_NPC_03")
                    {
                        context.RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_031"));
                        context.RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_032"));
                    }
                    break;
                case "kf02":
                    if (vilHost.AssetName == "ARF_NPC_01")
                    {
                        context.RemoveAsset(new AssetID("ARF_NPC_1_DOG_1"));
                        context.RemoveAsset(new AssetID("ARF_NPC_1_DOG_2"));
                        context.RemoveAsset(new AssetID("ARF_NPC_1_DOG_3"));
                    }
                    else if (vilHost.AssetName == "ARF_NPC_02")
                    {
                        context.RemoveAsset(new AssetID("ARF_NPC_2_DOG_1"));
                        context.RemoveAsset(new AssetID("ARF_NPC_2_DOG_2"));
                        context.RemoveAsset(new AssetID("ARF_NPC_2_DOG_3"));
                    }
                    break;
                case "gy01":
                    if (vilHost.AssetName == "TUBE_MAST_NPC_01")
                    {
                        context.RemoveAsset(new AssetID("TUBE_SLAV1_NPC_01"));
                        context.RemoveAsset(new AssetID("TUBE_SLAV2_NPC_01"));
                    }
                    break;
                case "gy02":
                    if (vilHost.AssetName == "TUBETRIP_NPC_01")
                    {
                        context.RemoveAsset(new AssetID("TUBETRIP_NPC_01A"));
                        context.RemoveAsset(new AssetID("TUBETRIP_NPC_01B"));
                    }
                    break;
            }

            if (vilHost.IsEvilHopBacked && vilHost.TryGetEvilHopAsset(out VillainAsset vil))
            {
                for (int i = vil.Links.Count - 1; i >= 0; i--)
                {
                    if (vil.Links[i].DestinationEvent == (short)BFBBEvent.ConnectToChild)
                        vil.Links.RemoveAt(i);
                }
            }
        }

        private void CreateKids(AssetHost vilHost)
        {
            TryGetEntityPosition(vilHost, out var position);
            TryGetVillainNpcType(vilHost, out var npcType);

            var childIds = new List<uint>();
            if (npcType == NpcType_BFBB.robot_arf_bind)
            {
                for (int i = 0; i < 3; i++)
                {
                    var dog = context.PlaceTemplateHost(AssetTemplate.ArfDog, vilHost.AssetName + "_DOG" + i, position);
                    childIds.Add(dog.AssetID);
                }
            }
            else if (npcType == NpcType_BFBB.tubelet_bind)
            {
                for (int i = 0; i < 2; i++)
                {
                    var slave = context.PlaceTemplateHost(AssetTemplate.TubeletSlave, vilHost.AssetName + "_SLAVE" + i, position);
                    childIds.Add(slave.AssetID);
                }
            }

            if (vilHost.IsEvilHopBacked && vilHost.TryGetEvilHopAsset(out VillainAsset vil))
            {
                var newLinks = new List<EvilLink>(childIds.Count * 3 + vil.Links.Count);
                foreach (var childId in childIds)
                {
                    newLinks.Add(CreateEvilLink(BFBBEvent.SceneBegin, BFBBEvent.ConnectToChild, childId));
                    newLinks.Add(CreateEvilLink(BFBBEvent.NPCSetActiveOff, BFBBEvent.NPCSetActiveOff, childId));
                    newLinks.Add(CreateEvilLink(BFBBEvent.NPCSetActiveOn, BFBBEvent.NPCSetActiveOn, childId));
                }
                newLinks.AddRange(vil.Links);
                vil.Links.Clear();
                foreach (var link in newLinks)
                    vil.Links.Add(link);
            }
        }
    }
}
