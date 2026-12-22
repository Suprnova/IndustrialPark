using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using static IndustrialPark.Randomizer.RandomizerHelper;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Randomizes BFBB villain/tiki types, queries missing enemy models, and creates random player spawn switching.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class BfbbVillainPass
    {
        private readonly IRandomizerArchiveContext context;
        private readonly RandomizerHipImportService hipImportService;

        public BfbbVillainPass(IRandomizerArchiveContext context, RandomizerHipImportService hipImportService)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
            this.hipImportService = hipImportService ?? throw new ArgumentNullException(nameof(hipImportService));
        }

        public bool RandomizeTikis(RandomizerSettings settings)
        {
            if (context.Game != GameVersion.BFBB || !settings.Tiki_Types || !context.ContainsAssetWithType(AssetType.Villain))
                return false;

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

        public bool RandomizeEnemies(RandomizerSettings settings)
        {
            if (context.Game != GameVersion.BFBB || !settings.Enemy_Types || !context.ContainsAssetWithType(AssetType.Villain))
                return false;

            bool arfAllowed = ArfAllowed();
            bool tubeletsAllowed = TubeletsAllowed();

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
            if (settings.EnemyProbabilities.Arf >= 0 && arfAllowed)
                chooseFrom.Add(NpcType_BFBB.robot_arf_bind);
            if (settings.EnemyProbabilities.Tubelets >= 0 && tubeletsAllowed)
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
            if (arfAllowed)
                for (int i = 0; i < settings.EnemyProbabilities.Arf; i++)
                    setTo.Add(NpcType_BFBB.robot_arf_bind);
            if (tubeletsAllowed)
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

            if (setTo.Count == 0 || chooseFrom.Count == 0)
                return false;

            var allVillainHosts = context.GetHostsByType(AssetType.Villain);
            if (allVillainHosts.Count == 0)
                return false;

            var chooseFromSet = new HashSet<NpcType_BFBB>(chooseFrom);
            var vilHosts = new List<AssetHost>(allVillainHosts.Count);
            var villains = new List<VillainAsset>(allVillainHosts.Count);
            var vilTypes = new NpcType_BFBB[allVillainHosts.Count];
            var models = new uint[allVillainHosts.Count];

            for (int i = 0; i < allVillainHosts.Count; i++)
            {
                var host = allVillainHosts[i];
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out VillainAsset vil))
                {
                    var npcType = (NpcType_BFBB)vil.NpcModelId.Value;
                    if (chooseFromSet.Contains(npcType))
                    {
                        int matchedIndex = vilHosts.Count;
                        vilHosts.Add(host);
                        villains.Add(vil);
                        vilTypes[matchedIndex] = npcType;
                        models[matchedIndex] = vil.Physical.ModelId.Value;
                    }
                }
            }

            if (vilHosts.Count == 0)
                return false;

            if (vilHosts.Count < vilTypes.Length)
            {
                Array.Resize(ref vilTypes, vilHosts.Count);
                Array.Resize(ref models, vilHosts.Count);
            }

            var vilTypesPool = new IndexedRemovalPool<NpcType_BFBB>(vilTypes);
            var modelsPool = new IndexedRemovalPool<uint>(models);
            var importedTypes = new HashSet<NpcType_BFBB>();

            for (int i = 0; i < vilHosts.Count; i++)
            {
                var host = vilHosts[i];
                var vil = villains[i];
                var currentType = (NpcType_BFBB)vil.NpcModelId.Value;
                if (currentType == NpcType_BFBB.robot_arf_bind || currentType == NpcType_BFBB.tubelet_bind)
                {
                    VillainChildLifecycleHelper.KillKids(context, host);
                }

                int vilTypesIndex = context.Random.Next(0, vilTypesPool.RemainingCount);
                int modelIndex = mixModels ? context.Random.Next(0, vilTypesPool.RemainingCount) : vilTypesIndex;

                var pulledType = vilTypesPool.TakeAt(vilTypesIndex);
                uint pulledModelId = modelsPool.TakeAt(modelIndex);

                var nextType = veryRandom ? setTo[context.Random.Next(0, setTo.Count)] : pulledType;
                uint nextModelId = enemies && veryRandom
                    ? RandomizerHipImportService.GetBfbbNpcMinfHash(nextType)
                    : pulledModelId;

                vil.NpcModelId = new AssetId((uint)nextType);
                vil.Physical.ModelId = new AssetId(nextModelId);

                if (nextType == NpcType_BFBB.robot_arf_bind || nextType == NpcType_BFBB.tubelet_bind)
                    VillainChildLifecycleHelper.CreateKids(context, host);

                if (importedTypes.Add(nextType))
                    hipImportService.ImportNpcFile(nextType);
            }

            context.CommitAssetHosts(vilHosts);
            return true;
        }

        private bool ArfAllowed() => context.LevelName is not ("hb07" or "bb02" or "rb01" or "sm03");

        private bool TubeletsAllowed() => context.LevelName is not ("jf01" or "jf02" or "jf03" or "bb02" or "gl01" or "rb01" or "sm03" or "db04");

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
    }
}
