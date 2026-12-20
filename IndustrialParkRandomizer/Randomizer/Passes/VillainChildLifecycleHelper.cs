using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System.Collections.Generic;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using EvilLink = EvilHop.Assets.Link;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Manages child NPC lifecycle (Arf Dogs and Tubelet Slaves) when BFBB villain types are randomized.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    internal static class VillainChildLifecycleHelper
    {
        internal static void KillKids(IRandomizerArchiveContext context, AssetHost vilHost)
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

        internal static void CreateKids(IRandomizerArchiveContext context, AssetHost vilHost)
        {
            TryGetEntityPosition(vilHost, out var position);
            NpcType_BFBB npcType = vilHost.IsEvilHopBacked && vilHost.TryGetEvilHopAsset(out VillainAsset existingVil)
                ? (NpcType_BFBB)existingVil.NpcModelId.Value
                : default;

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
