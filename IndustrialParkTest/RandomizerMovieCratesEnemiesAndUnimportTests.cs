using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class RandomizerMovieCratesEnemiesAndUnimportTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_movie_fixes_{Guid.NewGuid():N}");

    public RandomizerMovieCratesEnemiesAndUnimportTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Theory]
    [InlineData(GameVersion.TSSM)]
    [InlineData(GameVersion.Incredibles)]
    public void RandomizeTikisCrates_FloatingTikiWeightOnly_SelectsCrateHoverBind(GameVersion game)
    {
        var sourcePath = Path.Combine(tempRoot, $"{game}_crates.hip");
        var outputPath = Path.Combine(tempRoot, $"{game}_crates_out.hip");

        var crate = new DynaEnemySupplyCrate("TEST_WOOD_CRATE", AssetTemplate.Wood_Crate, new SharpDX.Vector3(1f, 2f, 3f));
        // Pre-populate MINF so ImportCrateType(..., unimport: false) does not require external EditorFiles.
        var hoverMinf = new AssetMINF($"{EnemySupplyCrateType.crate_hover_bind}.MINF");

        WriteSyntheticHip(sourcePath, game, Platform.GameCube, [crate, hoverMinf]);

        var archive = OpenRandomizable(sourcePath, game, seed: 42);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Tiki_Types = true;
        settings.TikiProbabilities.WoodenTiki = 0;
        settings.TikiProbabilities.FloatingTiki = 1;
        settings.TikiProbabilities.ThunderTiki = 0;
        settings.TikiProbabilities.ShhhTiki = 0;
        settings.TikiProbabilities.StoneTiki = 0;

        Assert.True(archive.Randomize(settings));
        Assert.Equal(EnemySupplyCrateType.crate_hover_bind, GetSupplyCrateType(archive, crate.assetID));

        archive.Save(outputPath);

        var reloaded = OpenRandomizable(outputPath, game, seed: 42);
        Assert.Equal(EnemySupplyCrateType.crate_hover_bind, GetSupplyCrateType(reloaded, crate.assetID));
    }

    [Theory]
    [InlineData(GameVersion.TSSM)]
    [InlineData(GameVersion.Incredibles)]
    public void RandomizeEnemies_FlingerDesertCandidateHandling_RespectsInclusionExclusionAndTargetWeight(GameVersion game)
    {
        // Case 1: Flinger_Desert >= 0 includes flinger_v1_bind in chooseFrom and randomizes it to spinner_v1_bind.
        var includePath = Path.Combine(tempRoot, $"{game}_flinger_include.hip");
        var flinger1 = new DynaEnemyStandard("TEST_FLINGER_INC", AssetTemplate.Flinger_Desert, new SharpDX.Vector3(1f, 2f, 3f), 0u);
        var spinnerMinf = new AssetMINF($"{EnemyStandardType.spinner_v1_bind}.MINF");
        WriteSyntheticHip(includePath, game, Platform.GameCube, [flinger1, spinnerMinf]);

        var includeArchive = OpenRandomizable(includePath, game, seed: 101);
        var includeSettings = CreateZeroedMovieEnemySettings();
        includeSettings.EnemyProbabilitiesMovie.Flinger_Desert = 0;
        includeSettings.EnemyProbabilitiesMovie.Spinner_Thug = 1;

        Assert.True(includeArchive.Randomize(includeSettings));
        Assert.Equal(EnemyStandardType.spinner_v1_bind, GetStandardEnemyType(includeArchive, flinger1.assetID));

        // Case 2: Flinger_Desert < 0 excludes flinger_v1_bind from chooseFrom, leaving it untouched.
        var excludePath = Path.Combine(tempRoot, $"{game}_flinger_exclude.hip");
        var flinger2 = new DynaEnemyStandard("TEST_FLINGER_EXC", AssetTemplate.Flinger_Desert, new SharpDX.Vector3(4f, 5f, 6f), 0u);
        WriteSyntheticHip(excludePath, game, Platform.GameCube, [flinger2, spinnerMinf]);

        var excludeArchive = OpenRandomizable(excludePath, game, seed: 101);
        var excludeSettings = CreateZeroedMovieEnemySettings();
        excludeSettings.EnemyProbabilitiesMovie.Flinger_Desert = -1;
        excludeSettings.EnemyProbabilitiesMovie.Spinner_Thug = 1;

        Assert.False(excludeArchive.Randomize(excludeSettings));
        Assert.Equal(EnemyStandardType.flinger_v1_bind, GetStandardEnemyType(excludeArchive, flinger2.assetID));

        // Case 3: Flinger_Desert > 0 as sole target weight selects flinger_v1_bind for eligible enemies.
        var targetPath = Path.Combine(tempRoot, $"{game}_flinger_target.hip");
        var fogger = new DynaEnemyStandard("TEST_FOGGER", AssetTemplate.Fogger_GoofyGoober, new SharpDX.Vector3(7f, 8f, 9f), 0u);
        var flingerMinf = new AssetMINF($"{EnemyStandardType.flinger_v1_bind}.MINF");
        WriteSyntheticHip(targetPath, game, Platform.GameCube, [fogger, flingerMinf]);

        var targetArchive = OpenRandomizable(targetPath, game, seed: 101);
        var targetSettings = CreateZeroedMovieEnemySettings();
        targetSettings.EnemyProbabilitiesMovie.Fogger_Goofy = 0;
        targetSettings.EnemyProbabilitiesMovie.Flinger_Desert = 1;

        Assert.True(targetArchive.Randomize(targetSettings));
        Assert.Equal(EnemyStandardType.flinger_v1_bind, GetStandardEnemyType(targetArchive, fogger.assetID));
    }

    [Fact]
    public void ImportCrateType_UnimportFalse_SkipsWhenMinfPresent_AndImportsWhenAbsent()
    {
        var minfName = $"{EnemySupplyCrateType.crate_hover_bind}.MINF";
        var minfId = new AssetID(minfName);

        // Guard path: .MINF already present -> skips without reading external .hip from disk.
        var presentPath = Path.Combine(tempRoot, "crate_import_present.hip");
        WriteSyntheticHip(presentPath, GameVersion.TSSM, Platform.GameCube, [new AssetMINF(minfName)]);

        var emptyEditorFiles = Path.Combine(tempRoot, "missing_editor_files_crate_import");
        var presentArchive = OpenRandomizable(presentPath, GameVersion.TSSM, seed: 7, editorFilesFolder: emptyEditorFiles);
        presentArchive.ImportCrateType(EnemySupplyCrateType.crate_hover_bind, unimport: false);
        Assert.True(presentArchive.ContainsAsset(minfId));

        // Import path: .MINF absent -> imports assets from EditorFiles/MovieGame/GameCube/Utility/crate_hover.hip.
        var editorFiles = Path.Combine(tempRoot, "editor_files_crate_import");
        var companion = new AssetTIMR("CRATE_HOVER_COMPANION") { Time = 3.0f };
        var externalHipPath = Path.Combine(editorFiles, "MovieGame", "GameCube", "Utility", "crate_hover.hip");
        WriteSyntheticHip(externalHipPath, GameVersion.TSSM, Platform.GameCube, [new AssetMINF(minfName), companion]);

        var absentPath = Path.Combine(tempRoot, "crate_import_absent.hip");
        var unrelated = new AssetTIMR("UNRELATED_TIMER") { Time = 1.0f };
        WriteSyntheticHip(absentPath, GameVersion.TSSM, Platform.GameCube, [unrelated]);

        var absentArchive = OpenRandomizable(absentPath, GameVersion.TSSM, seed: 7, editorFilesFolder: editorFiles);
        Assert.False(absentArchive.ContainsAsset(minfId));
        Assert.False(absentArchive.ContainsAsset(companion.assetID));

        absentArchive.ImportCrateType(EnemySupplyCrateType.crate_hover_bind, unimport: false);

        Assert.True(absentArchive.ContainsAsset(minfId));
        Assert.True(absentArchive.ContainsAsset(companion.assetID));
        Assert.True(absentArchive.ContainsAsset(unrelated.assetID));
    }

    [Fact]
    public void ImportCrateType_UnimportTrue_SkipsWhenMinfAbsent_AndUnimportsWhenPresent()
    {
        var minfName = $"{EnemySupplyCrateType.crate_hover_bind}.MINF";
        var minfId = new AssetID(minfName);

        // Guard path: .MINF absent -> returns early without reading external .hip from disk.
        var absentPath = Path.Combine(tempRoot, "crate_unimport_absent.hip");
        var unrelated = new AssetTIMR("UNRELATED_TIMER") { Time = 1.0f };
        WriteSyntheticHip(absentPath, GameVersion.TSSM, Platform.GameCube, [unrelated]);

        var missingEditorFiles = Path.Combine(tempRoot, "missing_editor_files_crate_unimport");
        var absentArchive = OpenRandomizable(absentPath, GameVersion.TSSM, seed: 8, editorFilesFolder: missingEditorFiles);
        absentArchive.ImportCrateType(EnemySupplyCrateType.crate_hover_bind, unimport: true);
        Assert.False(absentArchive.ContainsAsset(minfId));
        Assert.True(absentArchive.ContainsAsset(unrelated.assetID));

        // Unimport path: .MINF present -> runs ProgUnimportHip and removes manifest assets while preserving unrelated ones.
        var editorFiles = Path.Combine(tempRoot, "editor_files_crate_unimport");
        var companion = new AssetTIMR("CRATE_HOVER_COMPANION") { Time = 3.0f };
        var externalHipPath = Path.Combine(editorFiles, "MovieGame", "GameCube", "Utility", "crate_hover.hip");
        WriteSyntheticHip(externalHipPath, GameVersion.TSSM, Platform.GameCube, [new AssetMINF(minfName), companion]);

        var presentPath = Path.Combine(tempRoot, "crate_unimport_present.hip");
        WriteSyntheticHip(presentPath, GameVersion.TSSM, Platform.GameCube, [new AssetMINF(minfName), companion, unrelated]);

        var presentArchive = OpenRandomizable(presentPath, GameVersion.TSSM, seed: 8, editorFilesFolder: editorFiles);
        Assert.True(presentArchive.ContainsAsset(minfId));
        Assert.True(presentArchive.ContainsAsset(companion.assetID));

        presentArchive.ImportCrateType(EnemySupplyCrateType.crate_hover_bind, unimport: true);

        Assert.False(presentArchive.ContainsAsset(minfId));
        Assert.False(presentArchive.ContainsAsset(companion.assetID));
        Assert.True(presentArchive.ContainsAsset(unrelated.assetID));
    }

    [Fact]
    public void ImportDynaEnemyTypes_UnimportFalse_SkipsWhenMinfPresent_AndImportsWhenAbsent()
    {
        var minfName = $"{EnemyStandardType.flinger_v1_bind}.MINF";
        var minfId = new AssetID(minfName);

        // Guard path: .MINF already present -> skips without reading external .hip from disk.
        var presentPath = Path.Combine(tempRoot, "enemy_import_present.hip");
        WriteSyntheticHip(presentPath, GameVersion.TSSM, Platform.GameCube, [new AssetMINF(minfName)]);

        var emptyEditorFiles = Path.Combine(tempRoot, "missing_editor_files_enemy_import");
        var presentArchive = OpenRandomizable(presentPath, GameVersion.TSSM, seed: 9, editorFilesFolder: emptyEditorFiles);
        presentArchive.ImportDynaEnemyTypes(EnemyStandardType.flinger_v1_bind, unimport: false);
        Assert.True(presentArchive.ContainsAsset(minfId));

        // Import path: .MINF absent -> imports assets from EditorFiles/MovieGame/GameCube/Enemies/flinger_desert.hip.
        var editorFiles = Path.Combine(tempRoot, "editor_files_enemy_import");
        var companion = new AssetTIMR("FLINGER_DESERT_COMPANION") { Time = 4.0f };
        var externalHipPath = Path.Combine(editorFiles, "MovieGame", "GameCube", "Enemies", "flinger_desert.hip");
        WriteSyntheticHip(externalHipPath, GameVersion.TSSM, Platform.GameCube, [new AssetMINF(minfName), companion]);

        var absentPath = Path.Combine(tempRoot, "enemy_import_absent.hip");
        var unrelated = new AssetTIMR("UNRELATED_ENEMY_TIMER") { Time = 2.0f };
        WriteSyntheticHip(absentPath, GameVersion.TSSM, Platform.GameCube, [unrelated]);

        var absentArchive = OpenRandomizable(absentPath, GameVersion.TSSM, seed: 9, editorFilesFolder: editorFiles);
        Assert.False(absentArchive.ContainsAsset(minfId));
        Assert.False(absentArchive.ContainsAsset(companion.assetID));

        absentArchive.ImportDynaEnemyTypes(EnemyStandardType.flinger_v1_bind, unimport: false);

        Assert.True(absentArchive.ContainsAsset(minfId));
        Assert.True(absentArchive.ContainsAsset(companion.assetID));
        Assert.True(absentArchive.ContainsAsset(unrelated.assetID));
    }

    [Fact]
    public void ImportDynaEnemyTypes_UnimportTrue_SkipsWhenMinfAbsent_AndUnimportsWhenPresent()
    {
        var minfName = $"{EnemyStandardType.flinger_v1_bind}.MINF";
        var minfId = new AssetID(minfName);

        // Guard path: .MINF absent -> returns early without reading external .hip from disk.
        var absentPath = Path.Combine(tempRoot, "enemy_unimport_absent.hip");
        var unrelated = new AssetTIMR("UNRELATED_ENEMY_TIMER") { Time = 2.0f };
        WriteSyntheticHip(absentPath, GameVersion.TSSM, Platform.GameCube, [unrelated]);

        var missingEditorFiles = Path.Combine(tempRoot, "missing_editor_files_enemy_unimport");
        var absentArchive = OpenRandomizable(absentPath, GameVersion.TSSM, seed: 10, editorFilesFolder: missingEditorFiles);
        absentArchive.ImportDynaEnemyTypes(EnemyStandardType.flinger_v1_bind, unimport: true);
        Assert.False(absentArchive.ContainsAsset(minfId));
        Assert.True(absentArchive.ContainsAsset(unrelated.assetID));

        // Unimport path: .MINF present -> runs ProgUnimportHip and removes manifest assets while preserving unrelated ones.
        var editorFiles = Path.Combine(tempRoot, "editor_files_enemy_unimport");
        var companion = new AssetTIMR("FLINGER_DESERT_COMPANION") { Time = 4.0f };
        var externalHipPath = Path.Combine(editorFiles, "MovieGame", "GameCube", "Enemies", "flinger_desert.hip");
        WriteSyntheticHip(externalHipPath, GameVersion.TSSM, Platform.GameCube, [new AssetMINF(minfName), companion]);

        var presentPath = Path.Combine(tempRoot, "enemy_unimport_present.hip");
        WriteSyntheticHip(presentPath, GameVersion.TSSM, Platform.GameCube, [new AssetMINF(minfName), companion, unrelated]);

        var presentArchive = OpenRandomizable(presentPath, GameVersion.TSSM, seed: 10, editorFilesFolder: editorFiles);
        Assert.True(presentArchive.ContainsAsset(minfId));
        Assert.True(presentArchive.ContainsAsset(companion.assetID));

        presentArchive.ImportDynaEnemyTypes(EnemyStandardType.flinger_v1_bind, unimport: true);

        Assert.False(presentArchive.ContainsAsset(minfId));
        Assert.False(presentArchive.ContainsAsset(companion.assetID));
        Assert.True(presentArchive.ContainsAsset(unrelated.assetID));
    }

    private RandomizableArchive OpenRandomizable(string path, GameVersion game, int seed, string editorFilesFolder = null)
    {
        return RandomizableArchive.Open(
            path,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = Platform.GameCube
            },
            new Random(seed),
            editorFilesFolder ?? tempRoot);
    }

    private static RandomizerSettings CreateZeroedMovieEnemySettings()
    {
        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Enemy_Types = true;
        settings.Enemies_Allow_Any_Type = true;
        settings.EnemyProbabilitiesMovie = new EnemyProbabilitiesMovie
        {
            Fogger_Desert = 0,
            Fogger_Goofy = 0,
            Fogger_Junk = 0,
            Fogger_Plankton = 0,
            Fogger_Trench = 0,
            Fogger_Thug = 0,
            Fogger_Arena1 = 0,
            Fogger_Arena2 = 0,
            Fogger_Arena3 = 0,
            Slammer_Goofy = 0,
            Slammer_Desert = 0,
            Slammer_Thug = 0,
            Flinger_Desert = 0,
            Flinger_Trench = 0,
            Flinger_Junk = 0,
            Spinner_Thug = 0,
            Spinner_Junk = 0,
            Spinner_Plankton = 0,
            Popper_Trench = 0,
            Popper_Plankton = 0,
            Minimerv = 0,
            Mervyn = 0
        };
        return settings;
    }

    private static EnemySupplyCrateType GetSupplyCrateType(RandomizableArchive archive, uint assetId)
    {
        var host = archive.GetAssetHost(assetId);
        if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBSupplyCrateDynamicAsset evilCrate))
            return (EnemySupplyCrateType)evilCrate.Physical.ModelId.Value;

        Assert.True(host.TryGetLegacyAsset(out DynaEnemySupplyCrate legacyCrate));
        return legacyCrate.CrateType;
    }

    private static EnemyStandardType GetStandardEnemyType(RandomizableArchive archive, uint assetId)
    {
        var host = archive.GetAssetHost(assetId);
        if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBStandardDynamicAsset evilEnemy))
            return (EnemyStandardType)evilEnemy.Physical.ModelId.Value;

        Assert.True(host.TryGetLegacyAsset(out DynaEnemyStandard legacyEnemy));
        return legacyEnemy.EnemyType;
    }

    private static void WriteSyntheticHip(
        string path,
        GameVersion game,
        Platform platform,
        IReadOnlyList<IndustrialPark.Assets.Asset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var records = new List<AssetRecord>(assets.Count);
        foreach (var asset in assets)
        {
            asset.SetGame(game);
            records.Add(AssetService.BuildAssetRecord(asset, platform));
        }

        var layers = LayerService.BuildLayers(assets, game).Select(l => l.ToLayerEntry()).ToList();
        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = []
        };

        var container = new ArchiveContainer(game, platform, package, records, layers, hipb);
        new EvilHopContainerAdapter().Save(container, path, includeHipb: true);
    }
}
