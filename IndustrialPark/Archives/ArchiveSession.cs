using EvilHop.Serialization;
using IndustrialPark.Archives.Container;
using System;
using System.IO;

namespace IndustrialPark.Archives;

public class ArchiveSession
{
    public ArchivePackageMetadata Package { get; private set; }

    public GameVersion Game { get; private set; }

    public Platform Platform { get; private set; }

    public FormatProfile FormatProfile { get; private set; }

    public string CurrentFilePath { get; set; }

    public string LevelName => string.IsNullOrEmpty(CurrentFilePath) ? "" : Path.GetFileNameWithoutExtension(CurrentFilePath).ToLower();

    public event Action<Platform, GameVersion, DateTime, string> ArchiveHeaderSet;

    public event Action<int> ModDateSet;

    public ArchiveSession(Platform platform, GameVersion game, ArchivePackageMetadata package, string fileName, FormatProfile formatProfile = null)
    {
        this.Platform = platform;
        this.Game = game;
        this.FormatProfile = ResolveFormatProfile(formatProfile, game, platform);
        this.Package = package ?? new ArchivePackageMetadata();
        CurrentFilePath = fileName;
    }

    public ArchiveSession(Platform platform, GameVersion game, DateTime fileDate, string dateString, FormatProfile formatProfile = null)
    {
        this.Platform = platform;
        this.Game = game;
        this.FormatProfile = ResolveFormatProfile(formatProfile, game, platform);
        this.Package = ArchiveService.GeneratePackage(platform, game, fileDate, dateString, this.FormatProfile);
        CurrentFilePath = null;
    }

    public void SetArchiveHeader(Platform platform, GameVersion game, DateTime fileDate, string dateString)
    {
        this.Platform = platform;
        this.Game = game;
        this.FormatProfile = ResolveFormatProfile(this.FormatProfile, game, platform);
        this.Package = ArchiveService.GeneratePackage(platform, game, fileDate, dateString, this.FormatProfile);

        ArchiveHeaderSet?.Invoke(platform, game, fileDate, dateString);
    }

    internal static FormatProfile ResolveFormatProfile(FormatProfile profile, GameVersion game, Platform platform) =>
        profile != null && profile.Game == game
            ? profile with { Platform = platform }
            : Serializer.Create(game, platform).Profile;

    public void SetModDate(int value)
    {
        Package = Package with { ModifiedDate = value };

        ModDateSet?.Invoke(value);
    }
}
