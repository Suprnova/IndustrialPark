using Newtonsoft.Json;
using System.IO;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Writes settings.json to the destination directory and builds the completion summary message.
    /// </summary>
    public sealed class RandomizerRunSummaryWriter
    {
        public string WriteSummaryAndGetMessage(Randomizer randomizer, string destinationDir, bool hasWarpLog)
        {
            string message = "Randomization complete!";

            if (hasWarpLog)
                message += "\n* A warps_log.txt file with the result of the Warps randomizer was saved to your root folder. Don't look at that file, it spoils the fun.";

            Directory.CreateDirectory(destinationDir);
            File.WriteAllText(Path.Combine(destinationDir, "settings.json"), JsonConvert.SerializeObject(randomizer, Formatting.Indented));
            message += "\n* The settings.json file with the settings used was saved to your root folder.";

            return message;
        }
    }
}
