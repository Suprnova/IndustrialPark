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

namespace IndustrialParkTest.Archives;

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

    [Theory]
    [InlineData(null, GameVersion.BFBB, Platform.GameCube)]
    [InlineData("b301", GameVersion.BFBB, Platform.GameCube)]
    [InlineData("db05", GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData("gl01", GameVersion.BFBB, Platform.GameCube)]
    [InlineData("Incredibles prototype", GameVersion.Incredibles, Platform.GameCube)]
    public void Detector_CachesDecodedAssetsInSingleReleasePass_AndArchiveAdoptsExactInstances(
        string build, GameVersion game, Platform platform)
    {
        var release = Serializer.Create(game, platform).Profile;
        var expectedProfile = build is null ? release : ProfileOf(build, game, platform);
        var kinds = KindsOf(game).ToArray();
        string path = SaveNewArchive(expectedProfile, kinds);

        var container = ArchiveContainerAdapter.Default.Load(path, game);
        container.Game = game;
        container.Platform = platform;

        int releaseDecodes = 0;
        int totalDecodes = 0;
        FormatProfileDetector.Apply(container, (_, decodeProfile) =>
        {
            totalDecodes++;
            if (decodeProfile == release)
                releaseDecodes++;
        });

        Assert.Equal(expectedProfile, container.FormatProfile);
        Assert.Equal(kinds.Length, releaseDecodes);
        if (build is null)
            Assert.Equal(kinds.Length, totalDecodes);

        Assert.NotNull(container.PreDecodedEvilHopAssets);
        Assert.Equal(expectedProfile, container.PreDecodedEvilHopProfile);
        Assert.Equal(kinds.Length, container.PreDecodedEvilHopAssets.Count);

        var expectedById = new Dictionary<uint, EvilHop.Assets.Asset>(container.PreDecodedEvilHopAssets);

        using var archive = new Archive(container, path, subscriptions: false, out var errors);

        Assert.Empty(errors);
        Assert.Null(container.PreDecodedEvilHopAssets);
        Assert.Null(container.PreDecodedEvilHopProfile);
        Assert.Equal(expectedProfile, archive.FormatProfile);
        Assert.Equal(kinds.Length, archive.AssetCount);

        foreach (var (assetId, expectedAsset) in expectedById)
        {
            var host = archive.GetHost(assetId);
            Assert.True(host.IsEvilHopBacked);
            Assert.Same(expectedAsset, host.EvilHopAsset);
        }
    }

    [Fact]
    public void Detector_WhenSeveralOlderLayoutsFit_DiscardsPreDecodedAssets()
    {
        var release = Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
        string path = SaveNewArchive(ProfileOf("b301", GameVersion.BFBB, Platform.GameCube), new AssetKind(AssetType.Surface));

        var container = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB);
        container.Game = GameVersion.BFBB;
        container.Platform = Platform.GameCube;

        FormatProfileDetector.Apply(container);

        Assert.Equal(release, container.FormatProfile);
        Assert.Null(container.PreDecodedEvilHopAssets);
        Assert.Null(container.PreDecodedEvilHopProfile);
    }

    [Fact]
    public void ArchiveContainer_InvalidatesPreDecodedAssets_WhenGamePlatformOrFormatProfileChanges()
    {
        var release = Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
        string path = SaveNewArchive(release, BfbbKinds);

        // FormatProfile change
        var c1 = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB);
        c1.Game = GameVersion.BFBB;
        c1.Platform = Platform.GameCube;
        FormatProfileDetector.Apply(c1);
        Assert.NotNull(c1.PreDecodedEvilHopAssets);
        c1.FormatProfile = release with { SurfaceHasDamageFields = false };
        Assert.Null(c1.PreDecodedEvilHopAssets);
        Assert.Null(c1.PreDecodedEvilHopProfile);

        // Platform change
        var c2 = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB);
        c2.Game = GameVersion.BFBB;
        c2.Platform = Platform.GameCube;
        FormatProfileDetector.Apply(c2);
        Assert.NotNull(c2.PreDecodedEvilHopAssets);
        c2.Platform = Platform.Xbox;
        Assert.Null(c2.PreDecodedEvilHopAssets);
        Assert.Null(c2.PreDecodedEvilHopProfile);

        // Game change
        var c3 = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB);
        c3.Game = GameVersion.BFBB;
        c3.Platform = Platform.GameCube;
        FormatProfileDetector.Apply(c3);
        Assert.NotNull(c3.PreDecodedEvilHopAssets);
        c3.Game = GameVersion.Incredibles;
        Assert.Null(c3.PreDecodedEvilHopAssets);
        Assert.Null(c3.PreDecodedEvilHopProfile);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("b301")]
    [InlineData("gl01")]
    public void ArchiveOpen_AdoptedHostsMatchBaselineFromRecordByteForByte(string build)
    {
        var release = Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
        var expectedProfile = build is null ? release : ProfileOf(build, GameVersion.BFBB, Platform.GameCube);
        string path = SaveNewArchive(expectedProfile, BfbbKinds);

        var rawContainer = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB);
        rawContainer.Game = GameVersion.BFBB;
        rawContainer.Platform = Platform.GameCube;

        var openResult = Archive.Open(path, new() { KnownGame = GameVersion.BFBB, KnownPlatform = Platform.GameCube });
        using var archive = openResult.Archive;

        Assert.Empty(openResult.Errors);
        Assert.Equal(expectedProfile, archive.FormatProfile);

        foreach (var record in rawContainer.Assets)
        {
            var normalized = record with { Game = GameVersion.BFBB, Platform = Platform.GameCube };
            var baseline = AssetHost.FromRecord(normalized, preferEvilHop: true, formatProfile: expectedProfile);
            var adopted = archive.GetHost(record.AssetID);

            Assert.Equal(baseline.IsEvilHopBacked, adopted.IsEvilHopBacked);
            Assert.Equal(baseline.FormatProfile, adopted.FormatProfile);
            Assert.Equal(baseline.Flags, adopted.Flags);
            Assert.Equal(baseline.Checksum, adopted.Checksum);
            Assert.Equal(baseline.Alignment, adopted.Alignment);
            Assert.Equal(baseline.AssetName, adopted.AssetName);
            Assert.Equal(baseline.AssetFileName, adopted.AssetFileName);
            Assert.Equal(baseline.AssetKind, adopted.AssetKind);

            byte[] baselineBytes = AssetCodec.Write(baseline.EvilHopAsset, baseline.FormatProfile);
            byte[] adoptedBytes = AssetCodec.Write(adopted.EvilHopAsset, adopted.FormatProfile);
            Assert.Equal(baselineBytes, adoptedBytes);
        }
    }

    [Fact]
    public void ArchiveOpen_WithAssetTypeFilter_ClearsUnusedPreDecodedAssets()
    {
        var release = Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
        string path = SaveNewArchive(release, BfbbKinds);

        var container = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB);
        container.Game = GameVersion.BFBB;
        container.Platform = Platform.GameCube;
        FormatProfileDetector.Apply(container);
        Assert.Equal(BfbbKinds.Length, container.PreDecodedEvilHopAssets.Count);

        var keepId = container.Assets.First(a => a.AssetType == AssetType.SimpleObject).AssetID;
        var expectedSimp = container.PreDecodedEvilHopAssets[keepId];

        container.Assets.RemoveAll(a => a.AssetID != keepId);
        foreach (var layer in container.Layers)
            layer.AssetIds.RemoveAll(id => id != keepId);

        using var archive = new Archive(container, path, subscriptions: false, out var errors);

        Assert.Empty(errors);
        Assert.Null(container.PreDecodedEvilHopAssets);
        Assert.Null(container.PreDecodedEvilHopProfile);
        Assert.Equal(1, archive.AssetCount);
        Assert.Same(expectedSimp, archive.GetHost(keepId).EvilHopAsset);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("b301")]
    [InlineData("gl01")]
    public void ImportHip_ClearsPreDecodedAssetsAndMatchesBaselineByteForByte(string build)
    {
        var release = Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
        var sourceProfile = build is null ? release : ProfileOf(build, GameVersion.BFBB, Platform.GameCube);
        string path = SaveNewArchive(sourceProfile, BfbbKinds);

        var hip = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB);
        hip.Game = GameVersion.BFBB;
        hip.Platform = Platform.GameCube;

        using var target = CreateArchive(release, []);
        var importedIds = target.Transformer.ImportHip(hip, forceOverwrite: true).ToList();

        Assert.Null(hip.PreDecodedEvilHopAssets);
        Assert.Null(hip.PreDecodedEvilHopProfile);
        Assert.Equal(BfbbKinds.Length, importedIds.Count);

        foreach (var record in hip.Assets)
        {
            var normalized = record with { Game = GameVersion.BFBB, Platform = Platform.GameCube };
            var baseline = AssetHost.FromRecord(normalized, preferEvilHop: true, formatProfile: sourceProfile);
            baseline.SetArchiveTarget(GameVersion.BFBB, Platform.GameCube, release);

            var imported = target.GetHost(record.AssetID);
            Assert.Equal(baseline.IsEvilHopBacked, imported.IsEvilHopBacked);
            Assert.Equal(baseline.FormatProfile, imported.FormatProfile);
            Assert.Equal(baseline.Flags, imported.Flags);
            Assert.Equal(baseline.Checksum, imported.Checksum);
            Assert.Equal(baseline.Alignment, imported.Alignment);

            byte[] baselineBytes = AssetCodec.Write(baseline.EvilHopAsset, release);
            byte[] importedBytes = AssetCodec.Write(imported.EvilHopAsset, release);
            Assert.Equal(baselineBytes, importedBytes);
        }
    }

    [Fact]
    public void CreateAssetHostForStorage_AdoptsPreDecodedAssetAndPreservesEmptyDataLegacyFallback()
    {
        var release = Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
        string path = SaveNewArchive(release, new AssetKind(AssetType.SimpleObject));

        var container = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB);
        container.Game = GameVersion.BFBB;
        container.Platform = Platform.GameCube;
        FormatProfileDetector.Apply(container);

        var record = Assert.Single(container.Assets);
        Assert.True(container.TryTakePreDecodedEvilHopAsset(record.AssetID, release, out var preDecoded));

        var adopted = Archive.CreateAssetHostForStorage(
            record, GameVersion.BFBB, Platform.GameCube, testBuild: true, out var error, release, preDecoded);
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.True(adopted.IsEvilHopBacked);
        Assert.Same(preDecoded, adopted.EvilHopAsset);

        // Empty-data record must still fall back to legacy even if a pre-decoded asset is provided.
        var emptyRecord = record with { Data = [] };
        var emptyHost = Archive.CreateAssetHostForStorage(
            emptyRecord, GameVersion.BFBB, Platform.GameCube, testBuild: true, out _, release, preDecoded);
        Assert.False(emptyHost.IsEvilHopBacked);
    }
}
