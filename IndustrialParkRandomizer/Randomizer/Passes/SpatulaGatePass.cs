using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using LegacyBaseAsset = IndustrialPark.Assets.BaseAsset;
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles BFBB spatula gate requirement shuffling in hb01 and hb08.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class SpatulaGatePass
    {
        private readonly IRandomizerArchiveContext context;

        public SpatulaGatePass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool ShuffleSpatulaGates(bool shuffleSpatulaGates, RandomizerSettings settings, out bool needToAddNumbers)
        {
            needToAddNumbers = false;

            switch (context.LevelName)
            {
                case "hb01":
                {
                    if (!shuffleSpatulaGates)
                        return false;

                    // Downtown
                    {
                        uint spatMechAssetID = BKDRHash.Calculate("SPATULA_BB_MECH_01");
                        context.MutateHostById<PlatformAsset>(
                            spatMechAssetID,
                            plat => plat.Position = new Vector3(87.315510f, plat.Position.Y, 10.411270f));

                        var platAssetIDs = new List<uint>();

                        uint numRightAssetID = BKDRHash.Calculate("NUMBER_5_BB_MECH_01");
                        if (context.TryGetHost(numRightAssetID, out var numRightHost))
                        {
                            context.MutateHost<PlatformAsset>(
                                numRightHost,
                                plat => plat.Position = new Vector3(87.481760f, plat.Position.Y, 9.643267f));

                            var plat2Host = context.DuplicateHost(numRightHost);
                            context.MutateHost<PlatformAsset>(
                                plat2Host,
                                plat2 => plat2.Position = new Vector3(87.692600f, plat2.Position.Y, 8.692189f));

                            platAssetIDs.Add(numRightAssetID);
                            platAssetIDs.Add(plat2Host.AssetID);

                            context.MutateHost<PlatformAsset>(
                                numRightHost,
                                plat => plat.Links.Add(CreateEvilLink(
                                    BFBBEvent.Invisible,
                                    BFBBEvent.Invisible,
                                    plat2Host.AssetID,
                                    77f)));
                        }

                        int value = NextRandomIntInclusive(context.Random, settings.spatReqMin, settings.spatReqMax);
                        GateAssetMutationHelper.SetCondEvaluationAmount(context, value - 1, BKDRHash.Calculate("TOLL_BOOTH_BB_COND_01"));
                        int i = 0;
                        foreach (uint u in platAssetIDs)
                            GateAssetMutationHelper.SetNumberPlats(context, value, i++, u);

                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("Spatula_exit_bb01_text"), "5", value.ToString());
                    }

                    // GL
                    {
                        int value = NextRandomIntInclusive(context.Random, settings.spatReqMin, settings.spatReqMax);
                        GateAssetMutationHelper.SetCondEvaluationAmount(context, value - 1, BKDRHash.Calculate("TOLL_BOOTH_GL_COND_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 0, BKDRHash.Calculate("NUMBER_0_GL_MECH_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 1, BKDRHash.Calculate("NUMBER_1_GL_MECH_01"));
                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("Spatula_exit_gl01_text"), "10", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_GL_MECH_01"));
                    }
                    // H2
                    {
                        int value = NextRandomIntInclusive(context.Random, settings.spatReqMin, settings.spatReqMax);
                        GateAssetMutationHelper.SetCondEvaluationAmount(context, value - 1, BKDRHash.Calculate("TOLL_BOOTH_H2_COND_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 0, BKDRHash.Calculate("NUMBER_5_H2_MECH_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 1, BKDRHash.Calculate("NUMBER_1_H2_MECH_01"));
                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("Spatula_exit_hub2_text"), "15", value.ToString());
                    }
                    // RB
                    {
                        int value = NextRandomIntInclusive(context.Random, settings.spatReqMin, settings.spatReqMax);
                        GateAssetMutationHelper.SetCondEvaluationAmount(context, value - 1, BKDRHash.Calculate("TOLL_BOOTH_RB_COND_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 0, BKDRHash.Calculate("NUMBER_5_RB_MECH_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 1, BKDRHash.Calculate("NUMBER_2_RB_MECH_01"));
                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("Spatula_exit_rb01_text"), "25", value.ToString());
                    }
                    // SM
                    {
                        int value = NextRandomIntInclusive(context.Random, settings.spatReqMin, settings.spatReqMax);
                        GateAssetMutationHelper.SetCondEvaluationAmount(context, value - 1, BKDRHash.Calculate("TOLL_BOOTH_SM_COND_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 0, BKDRHash.Calculate("NUMBER_0_SM_MECH_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 1, BKDRHash.Calculate("NUMBER_3_SM_MECH_01"));
                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("Spatula_exit_sm01_text"), "30", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_SM_MECH_01"));
                    }
                    // H3
                    {
                        int value = NextRandomIntInclusive(context.Random, settings.spatReqMin, settings.spatReqMax);
                        GateAssetMutationHelper.SetCondEvaluationAmount(context, value - 1, BKDRHash.Calculate("TOLL_BOOTH_H3_COND_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 0, BKDRHash.Calculate("NUMBER_0_H3_MECH_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 1, BKDRHash.Calculate("NUMBER_4_H3_MECH_01"));
                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("Spatula_exit_hub3_text"), "40", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_H3_MECH_01"));
                    }
                    // KF
                    {
                        int value = NextRandomIntInclusive(context.Random, settings.spatReqMin, settings.spatReqMax);
                        GateAssetMutationHelper.SetCondEvaluationAmount(context, value - 1, BKDRHash.Calculate("TOLL_BOOTH_KF_COND_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 0, BKDRHash.Calculate("NUMBER_0_KF_MECH_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 1, BKDRHash.Calculate("NUMBER_5_KF_MECH_01"));
                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("Spatula_exit_kf01_text"), "50", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_KF_MECH_01"));
                    }
                    // GY
                    {
                        int value = NextRandomIntInclusive(context.Random, settings.spatReqMin, settings.spatReqMax);
                        GateAssetMutationHelper.SetCondEvaluationAmount(context, value - 1, BKDRHash.Calculate("TOLL_BOOTH_GY_COND_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 0, BKDRHash.Calculate("NUMBER_0_GY_MECH_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 1, BKDRHash.Calculate("NUMBER_6_GY_MECH_01"));
                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("Spatula_exit_gy01_text"), "60", value.ToString());
                    }

                    needToAddNumbers = true;
                    break;
                }
                case "hb08":
                {
                    if (context.ContainsAssetWithType(AssetType.Conditional))
                    {
                        int value = settings.spatReqChum != -1
                            ? settings.spatReqChum
                            : NextRandomIntInclusive(context.Random, settings.spatReqMin, settings.spatReqMax);

                        GateAssetMutationHelper.SetCondEvaluationAmount(context, value - 1, BKDRHash.Calculate("TOLL_DOOR_CONDITIONAL_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 0, BKDRHash.Calculate("NUMBER_5_MECH_01"));
                        GateAssetMutationHelper.SetNumberPlats(context, value, 1, BKDRHash.Calculate("NUMBER_7_MECH_01"));
                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("exit_b301_denial_text"), "75", value.ToString());
                        GateAssetMutationHelper.ReplaceInText(context, BKDRHash.Calculate("exit_b301_description_text"), "75", value.ToString());

                        if (value != 75)
                            needToAddNumbers = true;
                    }
                    break;
                }
                default:
                    return false;
            }

            return true;
        }

        private void RotatePlatformYaw180(uint assetId)
        {
            context.MutateHostById<PlatformAsset>(
                assetId,
                plat => plat.Angle = new Vector3(plat.Angle.X + MathF.PI, plat.Angle.Y, plat.Angle.Z));
        }
    }

    internal static class GateAssetMutationHelper
    {
        public static void ReplaceInText(IRandomizerArchiveContext context, uint assetID, string originalText, string newText)
        {
            if (!context.TryGetHost(assetID, out var host))
                return;

            context.TryMutateHost<TextAsset>(
                host,
                text =>
                {
                    if (text.Text == null || !text.Text.Contains(originalText))
                        return false;
                    text.Text = text.Text.Replace(originalText, newText);
                    return true;
                });
        }

        public static void SetCondEvaluationAmount(IRandomizerArchiveContext context, int shinyAmount, uint assetID)
        {
            context.MutateHostById<ConditionalAsset>(
                assetID,
                cond => cond.EvaluationAmount = unchecked((uint)shinyAmount));
        }

        public static void SetGiveShinyObjects(IRandomizerArchiveContext context, int shinyAmount, uint assetID)
        {
            if (!context.TryGetHost(assetID, out var host))
                return;

            context.TryMutateHost<EvilBaseAsset, LegacyBaseAsset>(
                host,
                evilBase =>
                {
                    bool changed = false;
                    foreach (var link in evilBase.Links)
                    {
                        if (link.DestinationEvent == (short)BFBBEvent.GiveShinyObjects)
                        {
                            SetEvilLinkFloatParam1(link, shinyAmount);
                            changed = true;
                        }
                    }
                    return changed;
                },
                legacyBase =>
                {
                    bool changed = false;
                    var links = legacyBase.Links;
                    for (int i = 0; i < links.Length; i++)
                    {
                        if (links[i].EventSendBFBB == BFBBEvent.GiveShinyObjects)
                        {
                            links[i].FloatParameter1 = shinyAmount;
                            changed = true;
                        }
                    }
                    if (changed)
                        legacyBase.Links = links;
                    return changed;
                });
        }

        public static void SetNumberPlats(IRandomizerArchiveContext context, int shinyAmount, int power, uint assetID)
        {
            if (context.ContainsAsset(assetID))
            {
                int newNumber = (shinyAmount / (int)Math.Pow(10, power)) % 10;
                SetPlaceableAssetModel(context, assetID, "number_" + newNumber);
            }
        }

        private static void SetPlaceableAssetModel(IRandomizerArchiveContext context, uint assetID, string modelName)
        {
            uint modelHash = BKDRHash.Calculate(modelName);
            context.MutateHostById<EvilEntityAsset, LegacyEntityAsset>(
                assetID,
                entity => entity.Physical.ModelId = new AssetId(modelHash),
                legacyEntity => legacyEntity.Model = modelName);
        }
    }
}
