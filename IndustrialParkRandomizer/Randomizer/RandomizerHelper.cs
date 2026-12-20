using IndustrialPark.Assets;
using System.Collections.Generic;
using System.Numerics;

namespace IndustrialPark.Randomizer
{
    public static class RandomizerHelper
    {
        public static readonly NpcType_BFBB[] importVilTypes = RandomizerLookupTables.importVilTypes;

        public static HashSet<string> scoobySkipPlats = RandomizerLookupTables.scoobySkipPlats;

        public static HashSet<PickupReference> Food = RandomizerLookupTables.Food;

        public static string[] GetLimitedSoundRandomizerNamesBfbb(string levelName) =>
            RandomizerLookupTables.GetLimitedSoundRandomizerNamesBfbb(levelName);

        public static string EditorFilesGameFolderName(GameVersion game) =>
            RandomizerLookupTables.EditorFilesGameFolderName(game);

        public static string EditorFilesPlatformFolderName(Platform platform) =>
            RandomizerLookupTables.EditorFilesPlatformFolderName(platform);

        public static bool IsWarpToSameLevel(string levelName, string warpName) =>
            WarpSkipRules.IsWarpToSameLevel(levelName, warpName);

        public static string[] GetMarkerNamesBfbb(string levelName) =>
            RandomizerLookupTables.GetMarkerNamesBfbb(levelName);

        public static string[] GetMarkerNamesScooby(string levelName) =>
            RandomizerLookupTables.GetMarkerNamesScooby(levelName);

        public static List<PickupReference> ScoobyPowerupsFrom(bool slippersLamp, bool monsterTokens, bool gumSoapUpgrades) =>
            RandomizerLookupTables.ScoobyPowerupsFrom(slippersLamp, monsterTokens, gumSoapUpgrades);

        public static ConditionalVariableScooby GetConditionalVariableScooby(PickupReference pick) =>
            RandomizerLookupTables.GetConditionalVariableScooby(pick);

        public static bool ReplacementAllowed(string levelName, PickupReference pickup, float x, float y, float z) =>
            ScoobyPickupRules.ReplacementAllowed(levelName, pickup, x, y, z);

        public static bool ReplacementAllowed(string levelName, PickupReference pickup, Vector3 position) =>
            ScoobyPickupRules.ReplacementAllowed(levelName, pickup, position);

        public static bool PortInToSkip(GameVersion game, string LevelName, string portAssetName, string destinationLevel, List<string> toSkip) =>
            WarpSkipRules.PortInToSkip(game, LevelName, portAssetName, destinationLevel, toSkip);
    }
}
