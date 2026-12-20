using IndustrialPark.Assets;
using System;
using System.Numerics;

namespace IndustrialPark.Randomizer
{
    public static class ScoobyPickupRules
    {
        public static bool ReplacementAllowed(string levelName, PickupReference pickup, float x, float y, float z) =>
            ReplacementAllowed(levelName, pickup, new Vector3(x, y, z));

        public static bool ReplacementAllowed(string levelName, PickupReference pickup, Vector3 position)
        {
            switch (levelName)
            {
                case "b001": // cellar 1
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Super_Smash &&
                        pickup != PickupReference.Soap_Bubble &&
                        pickup != PickupReference.Gum_Machine;
                case "b004": // cellar 4
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Super_Smash &&
                        pickup != PickupReference.Helmet;
                case "c003": // cliff 3
                    if (Vector3.Distance(position, new Vector3(-177.5f, -11f, -34)) < 20f || (position.Z <= -67f && position.Y >= -8f)) // distant platform or upper area
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Super_Smash &&
                            pickup != PickupReference.Helmet &&
                            pickup != PickupReference.Gum_Machine &&
                            pickup != PickupReference.Soap_Bubble;
                    return true;
                case "c005": // cave in 1
                    if (position.Y > -7.9f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Super_Smash &&
                            pickup != PickupReference.Gum_Machine &&
                            pickup != PickupReference.Soap_Bubble;
                    return true;
                case "c007": // cave in 3
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Super_Smash;
                case "e001":
                    if (Vector3.Distance(position, new Vector3(34.0f, 1.5f, -30.33f)) < 2f)
                        return pickup != PickupReference.Helmet;
                    return true;
                case "e002": // edge 2
                    return
                        pickup != PickupReference.TokenGreenGhost &&
                        pickup != PickupReference.TokenWolfman &&
                        pickup != PickupReference.TokenWitch &&
                        pickup != PickupReference.TokenTarMonster &&
                        pickup != PickupReference.TokenGhostDiver &&
                        pickup != PickupReference.TokenZombie &&
                        pickup != PickupReference.TokenGhost &&
                        pickup != PickupReference.TokenScarecrow &&
                        pickup != PickupReference.TokenGargoyle &&
                        pickup != PickupReference.TokenHeadlessSpectre &&
                        pickup != PickupReference.TokenGeronimo &&
                        pickup != PickupReference.TokenCaveman &&
                        pickup != PickupReference.TokenSeaCreature &&
                        pickup != PickupReference.TokenBlackKnight &&
                        pickup != PickupReference.TokenCreeper &&
                        pickup != PickupReference.TokenWitchDoctor &&
                        pickup != PickupReference.TokenFunlandRobot &&
                        pickup != PickupReference.TokenMastermind &&
                        pickup != PickupReference.TokenGhostCaptainMoody &&
                        pickup != PickupReference.TokenRedbeard &&
                        pickup != PickupReference.TokenSpaceKook;
                case "e003":
                    if (position.X > 285f && position.X < 296f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Boots &&
                            pickup != PickupReference.Super_Smash;
                    return true;
                case "e007": // chills 1
                    if (position.Y >= 20f) // above trees
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Gum_Machine &&
                            pickup != PickupReference.Soap_Bubble;
                    return true;
                case "e009": // chills 3
                    if (Vector3.Distance(position, new Vector3(-28.0f, 19.5f, 2.0f)) < 4f) // above jump on bat area
                        return pickup != PickupReference.Springs;
                    return true;
                case "f001": // shock 1
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Super_Smash;
                case "f003": // shock 2
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Boots &&
                        pickup != PickupReference.Gum_Machine &&
                        pickup != PickupReference.Soap_Bubble;
                case "f004": // fishy 1
                    if (position.X < -153f && position.Y > 8f) // token area
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Helmet &&
                            pickup != PickupReference.Super_Smash &&
                            pickup != PickupReference.Umbrella &&
                            pickup != PickupReference.Gum_Machine &&
                            pickup != PickupReference.Soap_Bubble;
                    return
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Super_Smash;
                case "f007": // fishy 4
                    if (position.Y > -3.3f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Umbrella &&
                            pickup != PickupReference.Gum_Machine &&
                            pickup != PickupReference.Soap_Bubble;
                    return true;
                case "f010": // pier 3
                    return true;
                case "g002": // grave plot 2
                    return true;
                case "g003": // crypt 1
                    if (position.Y >= 3.8f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Umbrella &&
                            pickup != PickupReference.Soap_Bubble;
                    return true;
                case "g005": // crypt 3
                    if (Vector3.Distance(position, new Vector3(96.39f, 3.5f, 85.22f)) < 6.77f)
                        return pickup != PickupReference.Helmet;
                    return true;
                case "g006": // crypt 4
                    return true;
                case "g008": // tomb 2
                    if (Vector3.Distance(position, new Vector3(11.0f, 11.0f, 77f)) < 2f)
                        return pickup != PickupReference.Helmet;
                    if (Vector3.Distance(position, new Vector3(13.8f, 16.3f, 39.5f)) < 5.6f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Super_Smash &&
                            pickup != PickupReference.Umbrella;
                    return true;
                case "g009": // tomb 3 green ghost
                    return pickup != PickupReference.Super_Smash;
                case "h001": // hub
                    return true;
                case "h002": // playground
                    return true;
                case "i001": // clamor 1
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Super_Smash &&
                        pickup != PickupReference.Soap_Bubble;
                case "i005": // manors 2
                    return true;
                case "l011": // coast 1
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Umbrella &&
                        pickup != PickupReference.Plungers;
                case "l013": // coast 2
                    if (position.Y > 0)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Helmet &&
                            pickup != PickupReference.Super_Smash &&
                            pickup != PickupReference.Soap_Bubble &&
                            pickup != PickupReference.Gum_Machine;
                    return true;
                case "l014": // coast 3
                    if (position.Z > 8.5f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Super_Smash &&
                            pickup != PickupReference.Soap_Bubble &&
                            pickup != PickupReference.Gum_Machine;
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Super_Smash;
                case "l017": // lighthouse 1
                    return pickup != PickupReference.Helmet;
                case "l019": // lighthouse 3
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Umbrella &&
                        pickup != PickupReference.Soap_Bubble;
                case "o001": // cower 1
                    if (position.Y >= 39.3f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Helmet &&
                            pickup != PickupReference.Boots;
                    return true;
                case "o002": // attic 2
                    if (position.X > -20f && position.X < 10f && position.Z > -246.35f && position.Z < -244.35f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Plungers &&
                            pickup != PickupReference.Helmet;
                    return true;
                case "o008": // black knight
                    return pickup != PickupReference.Helmet;
                case "p003": // creepy 3
                    if (position.Y > 18f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Gum_Machine &&
                            pickup != PickupReference.Soap_Bubble;
                    return true;
                case "r004": // don't look down 1
                    if (position.X < 107f && position.Y > 25f && position.Z < -160f)
                        return pickup != PickupReference.Super_Smash;
                    return true;
                case "r005": // don't look down 2
                    return
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Super_Smash;
                case "r020": // upstairs 2
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Plungers &&
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Umbrella;
                case "r021": // upstairs 3
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Helmet;
                case "s002": // lab 2
                    if (position.Y > 30.5f)
                        return
                            pickup != PickupReference.Shovel &&
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Helmet &&
                            pickup != PickupReference.Knight_Helmet &&
                            pickup != PickupReference.Boots &&
                            pickup != PickupReference.Super_Smash &&
                            pickup != PickupReference.Plungers &&
                            pickup != PickupReference.Super_Sonic_Smash &&
                            pickup != PickupReference.Umbrella &&
                            pickup != PickupReference.Gum_Machine &&
                            pickup != PickupReference.Soap_Bubble &&
                            pickup != PickupReference.Slippers &&
                            pickup != PickupReference.Lampshade;
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Super_Smash &&
                        pickup != PickupReference.Gum_Machine &&
                        pickup != PickupReference.Soap_Bubble;
                case "s003": // lab 3
                    if (position.Y > 26f)
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Helmet &&
                            pickup != PickupReference.Super_Smash &&
                            pickup != PickupReference.Umbrella &&
                            pickup != PickupReference.Gum_Machine &&
                            pickup != PickupReference.Soap_Bubble;
                    return true;
                case "w022": // wreck 3
                    return
                        pickup != PickupReference.Springs &&
                        pickup != PickupReference.Super_Smash &&
                        pickup != PickupReference.Umbrella &&
                        pickup != PickupReference.Gum_Machine &&
                        pickup != PickupReference.Soap_Bubble;
                case "w023": // aghast 1
                    if (position.X >= 241f && position.Z <= -24.5f) // secret ship
                        return
                            pickup != PickupReference.Springs &&
                            pickup != PickupReference.Umbrella &&
                            pickup != PickupReference.Super_Smash &&
                            pickup != PickupReference.Soap_Bubble;
                    return true;
                case "w025": // aghast 2
                    if (position.Y > -6f)
                        return
                           pickup != PickupReference.Springs &&
                           pickup != PickupReference.Umbrella &&
                           pickup != PickupReference.Helmet &&
                           pickup != PickupReference.Super_Smash &&
                           pickup != PickupReference.Gum_Machine &&
                           pickup != PickupReference.Soap_Bubble;
                    return
                        pickup != PickupReference.Helmet &&
                        pickup != PickupReference.Super_Smash;
                case "w028": // shiver 2 redbeard
                    return true;
                default:
                    throw new ArgumentException($"Unsupported level for Scooby Powerups: {levelName}");
            }
        }
    }
}
