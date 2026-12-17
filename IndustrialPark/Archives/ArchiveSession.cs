using IndustrialPark.Archives.Container;
using System;
using System.IO;

namespace IndustrialPark.Archives;

public class ArchiveSession
{
    public ArchivePackageMetadata Package { get; private set; }

    public GameVersion Game { get; private set; }

    public Platform Platform { get; private set; }

    public string CurrentFilePath { get; set; }

    public string LevelName => string.IsNullOrEmpty(CurrentFilePath) ? "" : Path.GetFileNameWithoutExtension(CurrentFilePath).ToLower();

    public event Action<Platform, GameVersion, DateTime, string> ArchiveHeaderSet;

    public event Action<int> ModDateSet;

    public ArchiveSession(Platform platform, GameVersion game, ArchivePackageMetadata package, string fileName)
    {
        this.Platform = platform;
        this.Game = game;
        this.Package = package ?? new ArchivePackageMetadata();
        CurrentFilePath = fileName;
    }

    public ArchiveSession(Platform platform, GameVersion game, DateTime fileDate, string dateString)
    {
        this.Platform = platform;
        this.Game = game;
        this.Package = ArchiveService.GeneratePackage(platform, game, fileDate, dateString);
        CurrentFilePath = null;
    }

    public void SetArchiveHeader(Platform platform, GameVersion game, DateTime fileDate, string dateString)
    {
        this.Platform = platform;
        this.Game = game;
        this.Package = ArchiveService.GeneratePackage(platform, game, fileDate, dateString);

        ArchiveHeaderSet?.Invoke(platform, game, fileDate, dateString);
    }

    public void SetModDate(int value)
    {
        Package = Package with { ModifiedDate = value };

        ModDateSet?.Invoke(value);
    }
}
