using System.IO;

namespace IndustrialPark.ArchiveEditors.Other;

public static class GameConfigIniDetector
{
    private static readonly (string FileName, int GameId)[] IniMappings =
    [
        ("sd2.ini", 1),
        ("sb.ini", 2),
        ("sb04.ini", 3),
        ("in.ini", 4),
        ("in2.ini", 5),
        ("rats.ini", 6),
    ];

    /// <summary>
    /// Detects the game ID by checking for known game INI files in the same directory or its parent directory.
    /// </summary>
    /// <param name="filepath">The filepath of the HIP/HOP archive.</param>
    /// <returns>0: Unknown, 1: Scooby, 2: BFBB, 3: TSSM, 4: Incredibles, 5: ROTU, 6: Ratatouille Prototype.</returns>
    public static int DetectGameFromIni(string filepath)
    {
        if (string.IsNullOrWhiteSpace(filepath))
            return 0;

        string directory = Path.GetDirectoryName(filepath);
        return DetectGameFromDirectory(directory);
    }

    public static int DetectGameFromDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return 0;

        string parentDirectory = Directory.GetParent(directory)?.FullName;

        for (int i = 0; i < IniMappings.Length; i++)
        {
            var (fileName, gameId) = IniMappings[i];
            if (File.Exists(Path.Combine(directory, fileName)) ||
                (parentDirectory != null && File.Exists(Path.Combine(parentDirectory, fileName))))
            {
                return gameId;
            }
        }

        return 0;
    }
}
