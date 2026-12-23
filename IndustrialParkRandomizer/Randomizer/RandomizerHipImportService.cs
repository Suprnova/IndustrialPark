using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using static IndustrialPark.Randomizer.RandomizerHelper;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles bulk HIP import and unimport operations for randomizer archives.
    /// Kept free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class RandomizerHipImportService
    {
        private static readonly Dictionary<NpcType_BFBB, uint> BfbbNpcMinfHashes = BuildBfbbNpcMinfHashes();

        private readonly IRandomizerArchiveContext context;

        public RandomizerHipImportService(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public void ImportNpcFile(NpcType_BFBB npcType)
        {
            if (context.ContainsAsset(GetBfbbNpcMinfHash(npcType)))
                return;

            string hipFileName = GetBfbbNpcHipFileName(npcType);
            ProgImportHip(IsBfbbTikiNpc(npcType) ? "Utility" : "Enemies", hipFileName);
        }

        public void ImportCrateType(EnemySupplyCrateType v, bool unimport)
        {
            if (context.ContainsAsset(new AssetID(v.ToString() + ".MINF")) != unimport)
                return;

            string hipFileName = v switch
            {
                EnemySupplyCrateType.crate_wood_bind => "crate_wood.hip",
                EnemySupplyCrateType.crate_hover_bind => "crate_hover.hip",
                EnemySupplyCrateType.crate_explode_bind => "crate_explode.hip",
                EnemySupplyCrateType.crate_shrink_bind => "crate_shrink.hip",
                EnemySupplyCrateType.crate_steel_bind => "crate_steel.hip",
                _ => throw new Exception("Invalid Crate Type")
            };

            if (unimport)
                ProgUnimportHip("Utility", hipFileName);
            else
                ProgImportHip("Utility", hipFileName);
        }

        public void ImportDynaEnemyTypes(EnemyStandardType v, bool unimport)
        {
            if (context.ContainsAsset(new AssetID(v.ToString() + ".MINF")) != unimport)
                return;

            string hipFileName = v switch
            {
                EnemyStandardType.flinger_v1_bind => "flinger_desert.hip",
                EnemyStandardType.flinger_v2_bind => "flinger_trench.hip",
                EnemyStandardType.flinger_v3_bind => "flinger_junkyard.hip",
                EnemyStandardType.fogger_de_bind => "fogger_desert.HIP",
                EnemyStandardType.fogger_gg_bind => "fogger_goofy_goober.HIP",
                EnemyStandardType.fogger_jk_bind => "fogger_junkyard.hip",
                EnemyStandardType.fogger_pt_bind => "fogger_planktopolis.hip",
                EnemyStandardType.fogger_tr_bind => "fogger_trench.hip",
                EnemyStandardType.fogger_tt_bind => "fogger_thugtug.hip",
                EnemyStandardType.fogger_v1_bind => "fogger_v1.hip",
                EnemyStandardType.fogger_v2_bind => "fogger_v2.hip",
                EnemyStandardType.fogger_v3_bind => "fogger_v3.hip",
                EnemyStandardType.mervyn_v3_bind => "mervyn.hip",
                EnemyStandardType.minimerv_v1_bind => "mini_merv.hip",
                EnemyStandardType.popper_v1_bind => "popper_trench.hip",
                EnemyStandardType.popper_v3_bind => "popper_planktopolis.hip",
                EnemyStandardType.slammer_v1_bind => "slammer_goofy_goober.hip",
                EnemyStandardType.slammer_des_bind => "slammer_desert.hip",
                EnemyStandardType.slammer_v3_bind => "slammer_thugtug.hip",
                EnemyStandardType.spinner_v1_bind => "spinner_thugtug.hip",
                EnemyStandardType.spinner_v2_bind => "spinner_junkyard.hip",
                EnemyStandardType.spinner_v3_bind => "spinner_planktopolis.hip",
                _ => throw new Exception("Invalid Enemy Type")
            };

            if (unimport)
                ProgUnimportHip("Enemies", hipFileName);
            else
                ProgImportHip("Enemies", hipFileName);
        }

        public bool ImportCharacters()
        {
            bool patrick = false;
            bool sandy = false;

            switch (context.LevelName)
            {
                case "hb01":
                case "hb02":
                case "hb03":
                case "hb04":
                case "hb05":
                case "hb06":
                case "hb07":
                case "hb08":
                case "hb09":
                case "hb10":
                case "bc03":
                case "bc04":
                case "bc05":
                case "db01":
                case "db03":
                case "db04":
                case "db06":
                    patrick = sandy = true;
                    break;
                case "jf01":
                case "jf02":
                case "jf03":
                case "jf04":
                case "gl01":
                case "gl02":
                case "gl03":
                case "bc01":
                case "bc02":
                case "kf01":
                case "kf02":
                case "kf04":
                case "kf05":
                    sandy = true;
                    break;
                case "bb01":
                case "bb02":
                case "bb03":
                case "bb04":
                case "rb01":
                case "rb02":
                case "rb03":
                case "sm01":
                case "sm02":
                case "sm03":
                case "sm04":
                case "gy01":
                case "gy02":
                case "gy03":
                case "gy04":
                case "db02":
                    patrick = true;
                    break;
            }

            if (sandy)
                ProgImportHip("Utility", "sandy.hip");
            if (patrick)
                ProgImportHip("Utility", "patrick.hip");

            return patrick || sandy;
        }

        public bool UnimportCharacters()
        {
            switch (context.LevelName)
            {
                case "jf01":
                case "jf02":
                case "jf03":
                case "jf04":
                case "gl01":
                case "gl02":
                case "gl03":
                case "bc01":
                case "bc02":
                case "kf01":
                case "kf02":
                case "kf04":
                case "kf05":
                case "b101":
                    ProgUnimportHip("Utility", "patrick.hip");
                    break;
                case "bb01":
                case "bb02":
                case "bb03":
                case "bb04":
                case "rb01":
                case "rb02":
                case "rb03":
                case "sm01":
                case "sm02":
                case "sm03":
                case "sm04":
                case "gy01":
                case "gy02":
                case "gy03":
                case "gy04":
                case "db02":
                case "b201":
                    ProgUnimportHip("Utility", "sandy.hip");
                    break;
                default:
                    return false;
            }

            return true;
        }

        public bool UnimportEnemies(HashSet<NpcType_BFBB> enemyVils)
        {
            foreach (NpcType_BFBB v in enemyVils)
            {
                string hipFileName = GetBfbbNpcHipFileName(v);
                string folderName = IsBfbbTikiNpc(v) ? "Utility" : "Enemies";
                ProgUnimportHip(folderName, hipFileName);
            }

            return true;
        }

        public bool ImportNumbers()
        {
            ProgImportHip("Utility", "numbers.hip");
            return true;
        }

        public bool RestoreRobotLaugh()
        {
            uint assetID = new AssetID("RSB_laugh_8");
            context.RemoveAsset(assetID);
            ProgImportHip("Utility", "robot_laugh.HIP");
            return true;
        }

        public IEnumerable<uint> ProgImportHip(string folderName, string fileName)
        {
            var hipFileName = Path.Combine(
                context.EditorFilesFolder,
                EditorFilesGameFolderName(context.Game),
                EditorFilesPlatformFolderName(context.Platform),
                folderName,
                fileName);
            return context.ImportHipFile(hipFileName, true);
        }

        public void ProgUnimportHip(string folderName, string fileName)
        {
            var hipFileName = Path.Combine(
                context.EditorFilesFolder,
                EditorFilesGameFolderName(context.Game),
                EditorFilesPlatformFolderName(context.Platform),
                folderName,
                fileName);
            UnimportHip(hipFileName);
        }

        public void UnimportHip(string hipFileName)
        {
            if (context.TryGetRemovableAssetIds(hipFileName, out uint[] removableAssetIds))
            {
                for (int i = 0; i < removableAssetIds.Length; i++)
                    context.RemoveIfContains(removableAssetIds[i]);
                return;
            }

            foreach (var entry in Archive.InspectManifest(hipFileName))
            {
                if (UnimportManifestCache.IsPreservedAssetType(entry.AssetType.AssetType))
                    continue;

                context.RemoveIfContains(entry.AssetID);
            }
        }

        internal static uint GetBfbbNpcMinfHash(NpcType_BFBB npcType)
        {
            if (BfbbNpcMinfHashes.TryGetValue(npcType, out uint hash))
                return hash;

            return BKDRHash.Calculate(npcType == NpcType_BFBB.robot_sleepytime_bind
                ? "robot_sleepy-time_bind.MINF"
                : npcType + ".MINF");
        }

        private static Dictionary<NpcType_BFBB, uint> BuildBfbbNpcMinfHashes()
        {
            var values = Enum.GetValues<NpcType_BFBB>();
            var map = new Dictionary<NpcType_BFBB, uint>(values.Length);
            foreach (var npcType in values)
            {
                string minfName = npcType == NpcType_BFBB.robot_sleepytime_bind
                    ? "robot_sleepy-time_bind.MINF"
                    : npcType + ".MINF";
                map[npcType] = BKDRHash.Calculate(minfName);
            }
            return map;
        }

        private static bool IsBfbbTikiNpc(NpcType_BFBB npcType) => npcType is
            NpcType_BFBB.tiki_wooden_bind or
            NpcType_BFBB.tiki_lovey_dovey_bind or
            NpcType_BFBB.tiki_thunder_bind or
            NpcType_BFBB.tiki_stone_bind or
            NpcType_BFBB.tiki_shhhh_bind;

        private static string GetBfbbNpcHipFileName(NpcType_BFBB npcType) => npcType switch
        {
            NpcType_BFBB.g_love_bind => "g-love.HIP",
            NpcType_BFBB.ham_bind => "ham-mer.HIP",
            NpcType_BFBB.robot_0a_bomb_bind => "bomb-bot.HIP",
            NpcType_BFBB.robot_0a_bzzt_bind => "bzzt-bot.HIP",
            NpcType_BFBB.robot_0a_chomper_bind => "chomp-bot.HIP",
            NpcType_BFBB.robot_0a_fodder_bind => "fodder.HIP",
            NpcType_BFBB.robot_4a_monsoon_bind => "monsoon.HIP",
            NpcType_BFBB.robot_9a_bind => "slick.HIP",
            NpcType_BFBB.robot_chuck_bind => "chuck.HIP",
            NpcType_BFBB.robot_sleepytime_bind => "sleepytime.HIP",
            NpcType_BFBB.robot_tar_bind => "tar-tar.HIP",
            NpcType_BFBB.robot_arf_bind => "arf_arf-dawg.HIP",
            NpcType_BFBB.tubelet_bind => "tubelet.HIP",
            NpcType_BFBB.tiki_wooden_bind => "tiki_wooden.HIP",
            NpcType_BFBB.tiki_lovey_dovey_bind => "tiki_floating.HIP",
            NpcType_BFBB.tiki_thunder_bind => "tiki_thunder.HIP",
            NpcType_BFBB.tiki_stone_bind => "tiki_stone.HIP",
            NpcType_BFBB.tiki_shhhh_bind => "tiki_shhh.HIP",
            _ => throw new Exception("Invalid VilType")
        };
    }
}
