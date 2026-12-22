using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Archive = IndustrialPark.Archives.Archive;

namespace IndustrialParkTest;

public sealed class FormatProfileDetectionTests : IDisposable
{
    private static readonly AssetKind[] BfbbKinds =
    [
        new(AssetType.SimpleObject), new(AssetType.Surface), new(AssetType.Timer),
        new(AssetType.Villain), new(AssetType.Boulder), new(AssetType.DestructibleObject)
    ];

    private static readonly AssetKind[] IncrediblesKinds =
    [
        AssetKind.FromDynamic(DynamicKind.UIBox), AssetKind.FromDynamic(DynamicKind.UIImage),
        AssetKind.FromDynamic(DynamicKind.FlameEmitter)
    ];

    private readonly string directory = Directory.CreateTempSubdirectory("IndustrialParkFormatProfile").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    public static TheoryData<string, GameVersion, Platform> OlderBuilds => new()
    {
        { "b301", GameVersion.BFBB, Platform.GameCube },
        { "b301", GameVersion.BFBB, Platform.Xbox },
        { "db05", GameVersion.BFBB, Platform.GameCube },
        { "db05", GameVersion.BFBB, Platform.PlayStation2 },
        { "db05 Xbox", GameVersion.BFBB, Platform.Xbox },
        { "gl01", GameVersion.BFBB, Platform.GameCube },
        { "Incredibles prototype", GameVersion.Incredibles, Platform.GameCube },
    };

    private static FormatProfile ProfileOf(string build, GameVersion game, Platform platform)
    {
        var release = Serializer.Create(game, platform).Profile;
        return build switch
        {
            "b301" => release with { SurfaceHasDamageFields = false },
            "db05" => release with
            {
                TimerHasRandomRange = false,
                BoulderHasSoundFalloff = false,
                ShrapnelSoundHasExtendedFields = false,
            },
            "db05 Xbox" => release with
            {
                EntityHasPadding = false,
                TimerHasRandomRange = false,
                BoulderHasSoundFalloff = false,
                ShrapnelHasExtendedFragFields = false,
                ShrapnelSoundHasExtendedFields = false,
                ShrapnelProjectileHasIntermediateFields = true,
            },
            "gl01" => release with
            {
                EntityHasPadding = false,
                VillainHasTaskWidgetSecondId = false,
                TimerHasRandomRange = false,
                SurfaceHasDamageFields = false,
                DestructibleObjectHasSwapEffects = false,
                BoulderHasSoundFalloff = false,
                ShrapnelHasExtendedFragFields = false,
                ShrapnelSoundHasExtendedFields = false,
            },
            "Incredibles prototype" => release with
            {
                PickupTypesHasPulseFields = false,
                UIHasForceAlphaWrite = false,
                FlameEmitterHasSound = false,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(build))
        };
    }

    private static Archive CreateArchive(FormatProfile profile, IEnumerable<AssetKind> kinds)
    {
        var archive = new Archive(
            profile.Platform.Value, profile.Game, new DateTime(2003, 9, 1, 0, 0, 0, DateTimeKind.Utc), "Mon Sep 01 00:00:00 2003",
            autoLayers: false, addDefaultAssets: false, subscriptions: false, formatProfile: profile);
        int layer = archive.AddLayer(LayerType.Default);
        foreach (var kind in kinds)
            archive.AddNewAssetHost(CreateHost(kind, $"{kind.AssetType}_{kind.DynamicKind}", profile), layer);
        return archive;
    }

    private static AssetHost CreateHost(AssetKind kind, string name, FormatProfile profile)
    {
        var record = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash(name),
            AssetName = name,
            AssetFileName = "",
            AssetKind = kind,
            Flags = AssetFlags.SourceVirtual,
        };
        var host = Archive.CreateDefaultAssetHost(record, profile.Game, profile.Platform.Value, out _, profile);
        Assert.True(host.IsEvilHopBacked);
        return host;
    }

    private string SaveToFile(Archive archive, string name = "level.HIP")
    {
        string path = Path.Combine(directory, name);
        archive.LegacySave = true;
        archive.Save(path);
        return path;
    }

    private string SaveNewArchive(FormatProfile profile, params IEnumerable<AssetKind> kinds)
    {
        using var archive = CreateArchive(profile, kinds);
        return SaveToFile(archive);
    }

    private static IEnumerable<AssetKind> KindsOf(GameVersion game) =>
        game == GameVersion.BFBB ? BfbbKinds : IncrediblesKinds;

    [Theory]
    [MemberData(nameof(OlderBuilds))]
    public void Open_WhenAssetsUseAnOlderLayout_ReadsThemWithItsProfile(string build, GameVersion game, Platform platform)
    {
        var profile = ProfileOf(build, game, platform);
        string path = SaveNewArchive(profile, KindsOf(game));

        var result = Archive.Open(path, new() { KnownGame = game, KnownPlatform = platform });
        using var archive = result.Archive;

        Assert.Equal(profile, archive.FormatProfile);
        Assert.Empty(result.Errors);
        Assert.All(archive.Hosts, host => Assert.True(host.IsEvilHopBacked));
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.BFBB, Platform.Xbox)]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2)]
    public void Open_WhenAssetsUseTheReleaseLayout_KeepsTheReleaseProfile(GameVersion game, Platform platform)
    {
        var release = Serializer.Create(game, platform).Profile;
        string path = SaveNewArchive(release, KindsOf(game));

        using var archive = Archive.Open(path, new() { KnownGame = game, KnownPlatform = platform }).Archive;

        Assert.Equal(release, archive.FormatProfile);
    }

    [Fact]
    public void Open_WhenSeveralOlderLayoutsFit_KeepsTheReleaseProfile()
    {
        var release = Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
        string path = SaveNewArchive(ProfileOf("b301", GameVersion.BFBB, Platform.GameCube), new AssetKind(AssetType.Surface));

        using var archive = Archive.Open(path, new() { KnownGame = GameVersion.BFBB, KnownPlatform = Platform.GameCube }).Archive;

        Assert.Equal(release, archive.FormatProfile);
    }

    [Theory]
    [MemberData(nameof(OlderBuilds))]
    public void Open_AfterAddingAnAssetAndSaving_FindsTheSameProfile(string build, GameVersion game, Platform platform)
    {
        var profile = ProfileOf(build, game, platform);
        var options = new ArchiveOpenOptions { KnownGame = game, KnownPlatform = platform };
        string path = SaveNewArchive(profile, KindsOf(game));
        using (var archive = Archive.Open(path, options).Archive)
        {
            archive.AddNewAssetHost(CreateHost(KindsOf(game).First(), "added", archive.FormatProfile), 0);
            archive.Save(path);
        }

        var reopened = Archive.Open(path, options);
        using var result = reopened.Archive;

        Assert.Equal(profile, result.FormatProfile);
        Assert.Empty(reopened.Errors);
        Assert.Equal(KindsOf(game).Count() + 1, result.AssetCount);
    }

    [Fact]
    public void ExportToIni_WhenAnOlderLayoutWasDetected_KeepsItsProfile()
    {
        var profile = ProfileOf("gl01", GameVersion.BFBB, Platform.GameCube);
        string path = SaveNewArchive(profile, BfbbKinds);
        string export = Path.Combine(directory, "export");
        using (var archive = Archive.Open(path, new() { KnownGame = GameVersion.BFBB, KnownPlatform = Platform.GameCube }).Archive)
            archive.ExportToIni(export);

        var container = ArchiveContainerAdapter.Default.LoadFromIni(Path.Combine(export, "Settings.ini"));

        Assert.Equal(profile, container.FormatProfile);
    }

    [Fact]
    public void ImportHip_WhenTheFileUsesAnOlderLayout_ConvertsItsAssets()
    {
        var release = Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
        string path = SaveNewArchive(ProfileOf("gl01", GameVersion.BFBB, Platform.GameCube), BfbbKinds);
        using var archive = CreateArchive(release, []);

        archive.Transformer.ImportHip(path, true, GameVersion.BFBB);

        Assert.Equal(BfbbKinds.Length, archive.AssetCount);
        Assert.All(archive.Hosts, host =>
        {
            Assert.True(host.IsEvilHopBacked);
            Assert.Equal(release, host.FormatProfile);
        });
    }
}
