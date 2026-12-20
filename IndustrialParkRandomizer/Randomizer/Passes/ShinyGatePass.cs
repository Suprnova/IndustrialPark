using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles BFBB shiny object gate requirement shuffling across levels.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class ShinyGatePass
    {
        private readonly IRandomizerArchiveContext context;

        public ShinyGatePass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool ShuffleShinyGates(RandomizerSettings settings, out bool needToAddNumbers)
        {
            needToAddNumbers = false;

            switch (context.LevelName)
            {
                case "bb01":
                case "bb02":
                {
                    int originalShinyAmount = 2100;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX"), BKDRHash.Calculate("SHINYGATE_1_FORCE" + (context.LevelName == "bb01" ? "D" : "") + "_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    break;
                }
                case "bc02":
                {
                    int originalShinyAmount = 2300;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_2_COND"), BKDRHash.Calculate("SHINYGATE_2_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_2_TALKBOX"), BKDRHash.Calculate("SHINYGATE_2_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [0x03A7AC42u, BKDRHash.Calculate("shinyobjectgate_patteeter_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "bc03":
                {
                    int originalShinyAmount = 2300;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_1_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX"), BKDRHash.Calculate("SHINYGATE_1_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_highpath_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "db01":
                {
                    for (int i = 1; i <= 3; i++)
                    {
                        List<uint> numberPlats = i switch
                        {
                            1 => [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                            2 => [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_09"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_08"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_07"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_06")],
                            _ => [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_14"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_13"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_12"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_11")]
                        };

                        int originalShinyAmount = 1000;
                        SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                            [BKDRHash.Calculate("SHINYGATE_" + i + "_COND"), BKDRHash.Calculate("SHINYGATE_" + i + "_FORCE_COND")],
                            [BKDRHash.Calculate("SHINYGATE_" + i + "_TALKBOX"), BKDRHash.Calculate("SHINYGATE_" + i + "_FORCE_TALKBOX")],
                            numberPlats,
                            [BKDRHash.Calculate("shinyobjectgate_path_text_" + i), (uint)(0x03A7AC40 + i)]);
                    }
                    needToAddNumbers = true;
                    break;
                }
                case "db02":
                {
                    int originalShinyAmount = 2800;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_force_text"), BKDRHash.Calculate("shinyobjectgate_1_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gl01":
                {
                    int originalShinyAmount = 2200;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_CASTLE_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_CASTLE_TALKBOX"), BKDRHash.Calculate("SHINYGATE_CASTLE_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_castle_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gl03":
                {
                    int originalShinyAmount = 2200;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_1_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX"), BKDRHash.Calculate("SHINYGATE_1_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_bungee_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gy01":
                {
                    int originalShinyAmount = 2700;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_CHEST_COND"), BKDRHash.Calculate("SHINYGATE_CHEST_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_CHEST_TALKBOX"), BKDRHash.Calculate("SHINYGATE_CHEST_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_chest_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gy02":
                {
                    int originalShinyAmount = 2700;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_COND_1"), BKDRHash.Calculate("SHINYGATE_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_BUNGEE_TALKBOX"), BKDRHash.Calculate("SHINYGATE_BUNGEE_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [0x230ED0EDu, BKDRHash.Calculate("shinyobjectgate_bungee_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "hb01":
                {
                    int originalShinyAmount = 40000;
                    int shinyAmount = (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax));
                    SetGate(originalShinyAmount, shinyAmount,
                        [BKDRHash.Calculate("THEATER_CONDIT_01")],
                        [BKDRHash.Calculate("BOGUY_TALKBOX_01")],
                        [BKDRHash.Calculate("THEATRE_MECH_06"), BKDRHash.Calculate("THEATRE_MECH_05"), BKDRHash.Calculate("THEATRE_MECH_04"), BKDRHash.Calculate("THEATRE_MECH_03"), BKDRHash.Calculate("THEATRE_MECH_02")],
                        []);

                    string fortyThousand = "40,000";
                    GateAssetMutationHelper.ReplaceInText(context, 0x0001A923u, fortyThousand, shinyAmount.ToString());
                    GateAssetMutationHelper.ReplaceInText(context, 0x576E065Eu, fortyThousand, shinyAmount.ToString());
                    GateAssetMutationHelper.ReplaceInText(context, 0xD4F84AE7u, fortyThousand, shinyAmount.ToString());
                    GateAssetMutationHelper.ReplaceInText(context, 0x4C5ECE3Fu, fortyThousand, shinyAmount.ToString());
                    GateAssetMutationHelper.ReplaceInText(context, 0xEFFC2BB5u, fortyThousand, shinyAmount.ToString());
                    GateAssetMutationHelper.ReplaceInText(context, 0xEFFC2BB6u, fortyThousand, shinyAmount.ToString());
                    GateAssetMutationHelper.ReplaceInText(context, 0x65BF2EE7u, fortyThousand, shinyAmount.ToString());

                    needToAddNumbers = true;
                    break;
                }
                case "hb02":
                {
                    int originalShinyAmount50 = 50;
                    SetGate(originalShinyAmount50, (int)(originalShinyAmount50 * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SOGATE_COND_01")],
                        [BKDRHash.Calculate("SOGATE_COND_01")],
                        [BKDRHash.Calculate("SHINY_OBJ_MECH_04"), BKDRHash.Calculate("SHINY_OBJ_MECH_03")],
                        [0xB5FF7865u, 0x9AA7AE41u]);

                    int originalShinyAmount10 = 10;
                    SetGate(originalShinyAmount10, (int)(originalShinyAmount10 * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SOGATE_COND_02")],
                        [BKDRHash.Calculate("SOGATE_COND_02")],
                        [BKDRHash.Calculate("SHINY_OBJ_MECH_07"), BKDRHash.Calculate("SHINY_OBJ_MECH_06")],
                        [0x21BA9BE1u, 0x23CE2B75u]);

                    int originalShinyAmount20 = 20;
                    SetGate(originalShinyAmount20, (int)(originalShinyAmount20 * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SOGATE_COND_03")],
                        [BKDRHash.Calculate("SOGATE_COND_03")],
                        [BKDRHash.Calculate("SHINY_OBJ_MECH_10"), BKDRHash.Calculate("SHINY_OBJ_MECH_09")],
                        [0x21BA9BE2u, 0x23CE2B76u]);
                    needToAddNumbers = true;
                    break;
                }
                case "jf01":
                {
                    int originalShinyAmount = 125;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    break;
                }
                case "jf03":
                {
                    int originalShinyAmount = 2000;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("SO_NUMBER_0_MECH_03"), BKDRHash.Calculate("SO_NUMBER_0_MECH_02"), BKDRHash.Calculate("SO_NUMBER_0_MECH_01"), BKDRHash.Calculate("SO_NUMBER_2_MECH")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "kf02":
                {
                    int originalShinyAmount = 2600;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("SO_NUMBER_ 0_MECH_03"), BKDRHash.Calculate("SO_NUMBER_ 0_MECH_02"), BKDRHash.Calculate("SO_NUMBER_6_MECH_01"), BKDRHash.Calculate("SO_NUMBER_ 2_MECH")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "rb03":
                {
                    int originalShinyAmount = 2400;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("SO_NUMBER_0_MECH_01"), BKDRHash.Calculate("SO_NUMBER_0_MECH_02"), BKDRHash.Calculate("SO_NUMBER_4_MECH"), BKDRHash.Calculate("SO_NUMBER_2_MECH_01")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "sm01":
                {
                    for (int i = 2; i <= 4; i++)
                    {
                        int originalShinyAmount = 1500;
                        var texts = new List<uint>
                        {
                            BKDRHash.Calculate("shinydoor_2sm0" + i + "_force_text"),
                            BKDRHash.Calculate("shinydoor_2sm0" + i + "_notenough_text"),
                            BKDRHash.Calculate("shinydoor_2sm0" + i + "_text")
                        };

                        if (i == 2)
                            texts.Add(0xFB25C8DCu);
                        else if (i == 3)
                            texts.Add(0x586D0E0Fu);
                        else
                            texts.Add(0xB5B45342u);

                        SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                            [BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_COND"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_FORCE_COND")],
                            [BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_TALKBOX")],
                            [BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_05"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_04"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_03"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_02")],
                            texts);
                    }

                    int bungeeShinyAmount = 2500;
                    SetGate(bungeeShinyAmount, (int)(bungeeShinyAmount * NextRandomFloat(context.Random, settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = false;
                    break;
                }
                default:
                    return false;
            }

            return true;
        }

        private void SetGate(int originalValue, int newValue, List<uint> condAssetIDs, List<uint> shinyGiverAssetIDs, List<uint> numberPlatAssetIDs, List<uint> textAssetIDs)
        {
            foreach (uint u in condAssetIDs)
                GateAssetMutationHelper.SetCondEvaluationAmount(context, newValue, u);
            foreach (uint u in shinyGiverAssetIDs)
                GateAssetMutationHelper.SetGiveShinyObjects(context, -newValue, u);
            int i = 0;
            foreach (uint u in numberPlatAssetIDs)
                GateAssetMutationHelper.SetNumberPlats(context, newValue, i++, u);
            foreach (uint u in textAssetIDs)
                GateAssetMutationHelper.ReplaceInText(context, u, originalValue.ToString(), newValue.ToString());
        }
    }
}
