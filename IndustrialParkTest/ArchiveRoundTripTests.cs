using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveRoundTripTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "IndustrialParkRoundTripTests_" + Guid.NewGuid().ToString("N"));

    public ArchiveRoundTripTests()
    {
        Directory.CreateDirectory(directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }

    private Archive SaveAndReload(Archive archive, string fileName, ArchiveOpenOptions options = null)
    {
        string path = Path.Combine(directory, fileName);
        archive.Save(path);

        var openOptions = options ?? new ArchiveOpenOptions { Subscriptions = false };
        var result = Archive.Open(path, openOptions);

        Assert.NotNull(result.Archive);
        Assert.Empty(result.Errors);
        return result.Archive;
    }

    public static IEnumerable<object[]> AllGamesAndPlatforms()
    {
        GameVersion[] games =
        [
            GameVersion.N100F,
            GameVersion.BFBB,
            GameVersion.Incredibles,
            GameVersion.ROTU,
            GameVersion.Ratatouille
        ];
        Platform[] platforms =
        [
            Platform.GameCube,
            Platform.PlayStation2,
            Platform.Xbox
        ];

        foreach (var game in games)
            foreach (var platform in platforms)
                yield return [game, platform];
    }

    public static IEnumerable<object[]> AllGames()
    {
        yield return [GameVersion.N100F];
        yield return [GameVersion.BFBB];
        yield return [GameVersion.Incredibles];
        yield return [GameVersion.ROTU];
        yield return [GameVersion.Ratatouille];
    }

    [Theory]
    [MemberData(nameof(AllGamesAndPlatforms))]
    public void RoundTripPreservesMetadataAssetsAndLayersAcrossAllGamesAndPlatforms(GameVersion game, Platform platform)
    {
        var fileDate = new DateTime(2020, 6, 15, 12, 30, 45, DateTimeKind.Utc);
        const string dateString = "Mon Jun 15 12:30:45 2020";

        var archive = new Archive(platform, game, fileDate, dateString, autoLayers: false, addDefaultAssets: false, subscriptions: false);

        int defaultLayer = archive.AddLayer(LayerType.Default);
        int extraLayer = archive.AddLayer(LayerType.Model);

        var counter = new AssetCNTR("RT_COUNTER") { Count = 42 };
        var timer = new AssetTIMR("RT_TIMER") { Time = 3.5f, RandomRange = 1.25f };
        var text = new TextAsset { Id = new AssetId(new AssetID("RT_TEXT")), Name = "RT_TEXT", Text = $"Hello {game} {platform}" };
        var extraText = new TextAsset { Id = new AssetId(new AssetID("RT_EXTRA_TEXT")), Name = "RT_EXTRA_TEXT", Text = $"Layer1 {game} {platform}" };

        archive.AddNewAsset(counter, defaultLayer);
        archive.AddNewAsset(timer, defaultLayer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(text, game, platform), defaultLayer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(extraText, game, platform), extraLayer);

        var reloaded = SaveAndReload(
            archive,
            $"rt_{game}_{platform}.hip",
            game == GameVersion.Incredibles
                ? new ArchiveOpenOptions { Subscriptions = false, ResolveUnknownGame = _ => game }
                : null);

        Assert.Equal(game, reloaded.Game);
        Assert.Equal(platform, reloaded.Platform);
        Assert.Equal(fileDate, reloaded.FileDate);
        Assert.Equal(dateString, reloaded.DateString);
        Assert.False(reloaded.AutoLayers);

        Assert.Equal(2, reloaded.LayerCount);
        Assert.Equal(LayerType.Default, reloaded.GetLayerTypeGeneric(0));
        Assert.Equal(LayerType.Model, reloaded.GetLayerTypeGeneric(1));

        Assert.Equal(4, reloaded.AssetCount);
        Assert.Equal(0, reloaded.GetLayerFromAssetID(counter.assetID));
        Assert.Equal(0, reloaded.GetLayerFromAssetID(timer.assetID));
        Assert.Equal(0, reloaded.GetLayerFromAssetID(text.Id.Value));
        Assert.Equal(1, reloaded.GetLayerFromAssetID(extraText.Id.Value));

        Assert.Equal(42, GetCounterCount(reloaded, counter.assetID));

        var (reloadedTime, reloadedRandomRange) = GetTimerValues(reloaded, timer.assetID);
        Assert.Equal(3.5f, reloadedTime);
        if (game != GameVersion.N100F)
            Assert.Equal(1.25f, reloadedRandomRange);

        Assert.Equal($"Hello {game} {platform}", GetTextValue(reloaded, text.Id.Value));
        Assert.Equal($"Layer1 {game} {platform}", GetTextValue(reloaded, extraText.Id.Value));
    }

    [Theory]
    [MemberData(nameof(AllGames))]
    public void LayerMutationsAndLayerTypeMappingSurviveRoundTrip(GameVersion game)
    {
        var fileDate = new DateTime(2020, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        var archive = new Archive(Platform.GameCube, game, fileDate, "test", autoLayers: false, addDefaultAssets: false, subscriptions: false);

        int layer0 = archive.AddLayer(LayerType.Default);
        int layer1 = archive.AddLayer(LayerType.Texture);
        int layer2 = archive.AddLayer(LayerType.Default);
        int layer3 = archive.AddLayer(LayerType.Default);

        // Exercise SetLayerType across both < LayerType.BSP and >= LayerType.BSP values
        // to cover LayerService pre-Incredibles vs Incredibles-era type mapping.
        archive.SetLayerType(layer2, LayerType.Model);
        archive.SetLayerType(layer3, LayerType.SRAM);

        Assert.True(archive.RenameLayer(layer0, "PrimaryDefault"));
        Assert.True(archive.RenameLayer(layer1, "CustomTexture"));
        Assert.True(archive.RenameLayer(layer2, "CustomModel"));
        Assert.True(archive.RenameLayer(layer3, "TempSram"));

        var keepOnDefault = new AssetCNTR("KEEP_DEFAULT") { Count = 10 };
        var removeIndividual = new AssetCNTR("REMOVE_SINGLE") { Count = 20 };
        var onTexture = new AssetTEXT("ON_TEXTURE") { Text = "tex-layer" };
        var onModel = new AssetTEXT("ON_MODEL") { Text = "model-layer" };
        var onRemovedLayer = new AssetCNTR("ON_REMOVED_LAYER") { Count = 30 };

        archive.AddNewAsset(keepOnDefault, layer0);
        archive.AddNewAsset(removeIndividual, layer0);
        archive.AddNewAsset(onTexture, layer1);
        archive.AddNewAsset(onModel, layer2);
        archive.AddNewAsset(onRemovedLayer, layer3);

        // Remove a single asset from layer0
        archive.RemoveAsset(removeIndividual.assetID);
        Assert.False(archive.ContainsAsset(removeIndividual.assetID));
        Assert.DoesNotContain(removeIndividual.assetID, archive.GetLayerAssetIDs(layer0));

        // Move layer1 ("CustomTexture") up to index 0 -> [CustomTexture, PrimaryDefault, CustomModel, TempSram]
        Assert.True(archive.MoveLayerUp(1));
        Assert.False(archive.MoveLayerUp(0));

        // Move index 1 ("PrimaryDefault") down to index 2 -> [CustomTexture, CustomModel, PrimaryDefault, TempSram]
        Assert.True(archive.MoveLayerDown(1));
        Assert.False(archive.MoveLayerDown(3));

        // Remove layer at index 3 ("TempSram") and verify its asset is also removed
        archive.RemoveLayer(3);
        Assert.False(archive.ContainsAsset(onRemovedLayer.assetID));
        Assert.Equal(3, archive.LayerCount);

        var reloaded = SaveAndReload(
            archive,
            $"layers_{game}.hip",
            game == GameVersion.Incredibles
                ? new ArchiveOpenOptions { Subscriptions = false, ResolveUnknownGame = _ => game }
                : null);

        Assert.Equal(3, reloaded.LayerCount);

        Assert.Equal(LayerType.Texture, reloaded.GetLayerTypeGeneric(0));
        Assert.Equal("CustomTexture", reloaded.GetLayerName(0));
        Assert.Equal([onTexture.assetID], reloaded.GetLayerAssetIDs(0).ToArray());

        Assert.Equal(LayerType.Model, reloaded.GetLayerTypeGeneric(1));
        Assert.Equal("CustomModel", reloaded.GetLayerName(1));
        Assert.Equal([onModel.assetID], reloaded.GetLayerAssetIDs(1).ToArray());

        Assert.Equal(LayerType.Default, reloaded.GetLayerTypeGeneric(2));
        Assert.Equal("PrimaryDefault", reloaded.GetLayerName(2));
        Assert.Equal([keepOnDefault.assetID], reloaded.GetLayerAssetIDs(2).ToArray());

        Assert.False(reloaded.ContainsAsset(removeIndividual.assetID));
        Assert.False(reloaded.ContainsAsset(onRemovedLayer.assetID));
        Assert.Equal(3, reloaded.AssetCount);
    }

    [Theory]
    [InlineData(GameVersion.N100F, Platform.GameCube)]
    [InlineData(GameVersion.N100F, Platform.PlayStation2)]
    [InlineData(GameVersion.N100F, Platform.Xbox)]
    [InlineData(GameVersion.ROTU, Platform.GameCube)]
    [InlineData(GameVersion.Ratatouille, Platform.PlayStation2)]
    public void HipbPreservesLayerNamesScoobyPlatformAndIncrediblesGame(GameVersion game, Platform platform)
    {
        // Use a date outside the 2002-2006 heuristic ranges so platform (Scooby)
        // and game (ROTU/Ratatouille) disambiguation must come from HIPB.
        var nonHeuristicDate = new DateTime(2020, 1, 15, 0, 0, 0, DateTimeKind.Utc);
        var archive = new Archive(platform, game, nonHeuristicDate, "2020/01/15", autoLayers: false, addDefaultAssets: false, subscriptions: false);

        int layer = archive.AddLayer(LayerType.Default);
        archive.RenameLayer(layer, "NamedViaHipb");
        var counter = new AssetCNTR("HIPB_CNTR") { Count = 7 };
        archive.AddNewAsset(counter, layer);

        var reloaded = SaveAndReload(archive, $"hipb_{game}_{platform}.hip");

        Assert.Equal(game, reloaded.Game);
        Assert.Equal(platform, reloaded.Platform);
        Assert.Equal("NamedViaHipb", reloaded.GetLayerName(0));
        Assert.Equal(7, GetCounterCount(reloaded, counter.assetID));
    }

    [Fact]
    public void AutoLayersRoundTripsAndCanToggleToManualLayers()
    {
        var fileDate = new DateTime(2020, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, fileDate, "test", autoLayers: true, addDefaultAssets: false, subscriptions: false);

        var counter = new AssetCNTR("AUTO_CNTR") { Count = 11 };
        var text = new AssetTEXT("AUTO_TEXT") { Text = "auto-layered" };
        archive.AddNewAsset(counter, -1);
        archive.AddNewAsset(text, -1);

        Assert.True(archive.AutoLayers);
        Assert.Equal(0, archive.LayerCount);

        var reloadedAuto = SaveAndReload(archive, "autolayers_on.hip");

        Assert.True(reloadedAuto.AutoLayers);
        Assert.Equal(0, reloadedAuto.LayerCount);
        Assert.Equal(2, reloadedAuto.AssetCount);
        Assert.Equal(11, GetCounterCount(reloadedAuto, counter.assetID));
        Assert.Equal("auto-layered", GetTextValue(reloadedAuto, text.assetID));

        reloadedAuto.Transformer.SetAutoLayers(false);
        Assert.False(reloadedAuto.AutoLayers);
        Assert.True(reloadedAuto.LayerCount > 0);
        Assert.True(reloadedAuto.GetLayerFromAssetID(counter.assetID) >= 0);
        Assert.True(reloadedAuto.GetLayerFromAssetID(text.assetID) >= 0);

        var reloadedManual = SaveAndReload(reloadedAuto, "autolayers_off.hip");

        Assert.False(reloadedManual.AutoLayers);
        Assert.Equal(reloadedAuto.LayerCount, reloadedManual.LayerCount);
        Assert.Equal(2, reloadedManual.AssetCount);
        Assert.Equal(11, GetCounterCount(reloadedManual, counter.assetID));
        Assert.Equal("auto-layered", GetTextValue(reloadedManual, text.assetID));
    }

    [Fact]
    public void LegacySaveOmitsHipbMetadata()
    {
        var nonHeuristicDate = new DateTime(2020, 1, 15, 0, 0, 0, DateTimeKind.Utc);

        // 1. Custom layer names are omitted when LegacySave is true
        var namedArchive = new Archive(Platform.GameCube, GameVersion.BFBB, nonHeuristicDate, "test", autoLayers: false, addDefaultAssets: false, subscriptions: false)
        {
            LegacySave = true
        };
        int layer = namedArchive.AddLayer(LayerType.Default);
        namedArchive.RenameLayer(layer, "ShouldBeOmitted");
        var counter = new AssetCNTR("LEGACY_CNTR") { Count = 5 };
        namedArchive.AddNewAsset(counter, layer);

        var reloadedNamed = SaveAndReload(namedArchive, "legacy_named.hip");
        Assert.Null(reloadedNamed.GetLayerName(0));
        Assert.Equal(5, GetCounterCount(reloadedNamed, counter.assetID));

        // 2. AutoLayers flag (HIPB.HasNoLayers) is omitted when LegacySave is true
        var autoArchive = new Archive(Platform.GameCube, GameVersion.BFBB, nonHeuristicDate, "test", autoLayers: true, addDefaultAssets: false, subscriptions: false)
        {
            LegacySave = true
        };
        autoArchive.AddNewAsset(new AssetCNTR("LEGACY_AUTO_CNTR") { Count = 9 }, -1);

        var reloadedAuto = SaveAndReload(autoArchive, "legacy_auto.hip");
        Assert.False(reloadedAuto.AutoLayers);
        Assert.True(reloadedAuto.LayerCount > 0);

        // 3. Scooby platform disambiguation (HIPB.ScoobyPlatform) is omitted when LegacySave is true,
        // requiring KnownPlatform fallback on reload.
        var scoobyArchive = new Archive(Platform.PlayStation2, GameVersion.N100F, nonHeuristicDate, "test", autoLayers: false, addDefaultAssets: false, subscriptions: false)
        {
            LegacySave = true
        };
        int scoobyLayer = scoobyArchive.AddLayer(LayerType.Default);
        var scoobyCounter = new AssetCNTR("SCOOBY_LEGACY_CNTR") { Count = 13 };
        scoobyArchive.AddNewAsset(scoobyCounter, scoobyLayer);
        string scoobyPath = Path.Combine(directory, "legacy_scooby.hip");
        scoobyArchive.Save(scoobyPath);

        Assert.Throws<InvalidDataException>(() => Archive.Open(scoobyPath, new ArchiveOpenOptions { Subscriptions = false }));

        var scoobyReloaded = Archive.Open(scoobyPath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownPlatform = Platform.PlayStation2
        });
        Assert.Empty(scoobyReloaded.Errors);
        Assert.Equal(GameVersion.N100F, scoobyReloaded.Archive.Game);
        Assert.Equal(Platform.PlayStation2, scoobyReloaded.Archive.Platform);
        Assert.Equal(13, GetCounterCount(scoobyReloaded.Archive, scoobyCounter.assetID));
    }

    [Fact]
    public void LegacyRotuArchiveWithInRangeDateReopensAsRotu()
    {
        var rotuInRangeDate = new DateTime(2005, 10, 15, 0, 0, 0, DateTimeKind.Utc);
        var rotuArchive = new Archive(Platform.GameCube, GameVersion.ROTU, rotuInRangeDate, "Sat Oct 15 00:00:00 2005", autoLayers: false, addDefaultAssets: false, subscriptions: false)
        {
            LegacySave = true
        };
        int rotuLayer = rotuArchive.AddLayer(LayerType.Default);
        var counter = new AssetCNTR("ROTU_LEGACY_CNTR") { Count = 17 };
        rotuArchive.AddNewAsset(counter, rotuLayer);

        var rotuReloaded = SaveAndReload(rotuArchive, "legacy_rotu_in_range.hip");
        Assert.Equal(GameVersion.ROTU, rotuReloaded.Game);
        Assert.Equal(17, GetCounterCount(rotuReloaded, counter.assetID));
    }

    [Fact]
    public void LegacyArchiveWithNoEvidenceCallsResolveUnknownGame()
    {
        var nonHeuristicDate = new DateTime(2020, 1, 15, 0, 0, 0, DateTimeKind.Utc);
        var rotuArchive = new Archive(Platform.GameCube, GameVersion.ROTU, nonHeuristicDate, "2020/01/15", autoLayers: false, addDefaultAssets: false, subscriptions: false)
        {
            LegacySave = true
        };
        int rotuLayer = rotuArchive.AddLayer(LayerType.Default);
        var counter = new AssetCNTR("NO_EVIDENCE_CNTR") { Count = 19 };
        rotuArchive.AddNewAsset(counter, rotuLayer);

        string path = Path.Combine(directory, "legacy_no_evidence.hip");
        rotuArchive.Save(path);

        bool resolverCalled = false;
        IReadOnlyList<GameVersion> receivedCandidates = null;
        var result = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            ResolveUnknownGame = candidates =>
            {
                resolverCalled = true;
                receivedCandidates = candidates;
                return GameVersion.ROTU;
            }
        });

        Assert.True(resolverCalled);
        Assert.NotNull(receivedCandidates);
        Assert.Equal(4, receivedCandidates.Count);
        Assert.Equal(
            new HashSet<GameVersion> { GameVersion.Incredibles, GameVersion.TSSM, GameVersion.ROTU, GameVersion.Ratatouille },
            receivedCandidates.ToHashSet());
        Assert.Empty(result.Errors);
        Assert.Equal(GameVersion.ROTU, result.Archive.Game);
        Assert.Equal(19, GetCounterCount(result.Archive, counter.assetID));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportHipFromHipAndIniInManualLayerModeImportsOverwritesAndSortsLayers(bool useIni)
    {
        var fileDate = new DateTime(2020, 6, 15, 0, 0, 0, DateTimeKind.Utc);

        // Build source archive with layers in reverse order (SRAM, Default, Texture)
        // plus a colliding asset ID and two new assets.
        var source = new Archive(Platform.GameCube, GameVersion.BFBB, fileDate, "source", autoLayers: false, addDefaultAssets: false, subscriptions: false);
        int srcSram = source.AddLayer(LayerType.SRAM);
        int srcDefault = source.AddLayer(LayerType.Default);
        int srcTexture = source.AddLayer(LayerType.Texture);

        var collidingUpdated = new AssetCNTR("SHARED_CNTR") { Count = 99 };
        var importedNewSram = new AssetTEXT("IMPORTED_SRAM_TEXT") { Text = "sram-slot" };
        var importedNewTex = new AssetTEXT("IMPORTED_TEX_TEXT") { Text = "tex-slot" };

        source.AddNewAsset(importedNewSram, srcSram);
        source.AddNewAsset(collidingUpdated, srcDefault);
        source.AddNewAsset(importedNewTex, srcTexture);

        string importPath;
        if (useIni)
        {
            string iniDir = Path.Combine(directory, "manual_ini_export");
            Directory.CreateDirectory(iniDir);
            source.ExportToIni(iniDir);
            importPath = Path.Combine(iniDir, "Settings.ini");
            Assert.True(File.Exists(importPath));
        }
        else
        {
            importPath = Path.Combine(directory, "manual_source.hip");
            source.Save(importPath);
        }

        // Build target archive with an existing colliding asset and an existing unique asset on Default layer.
        var target = new Archive(Platform.GameCube, GameVersion.BFBB, fileDate, "target", autoLayers: false, addDefaultAssets: false, subscriptions: false);
        int targetDefault = target.AddLayer(LayerType.Default);
        var collidingOriginal = new AssetCNTR("SHARED_CNTR") { Count = 1 };
        var existingUnique = new AssetCNTR("TARGET_ONLY_CNTR") { Count = 2 };
        target.AddNewAsset(collidingOriginal, targetDefault);
        target.AddNewAsset(existingUnique, targetDefault);

        var importedIds = target.Transformer.ImportHip(importPath, forceOverwrite: true)?.ToList();

        Assert.NotNull(importedIds);
        Assert.Equal(3, importedIds.Count);
        Assert.Contains(collidingUpdated.assetID, importedIds);
        Assert.Contains(importedNewSram.assetID, importedIds);
        Assert.Contains(importedNewTex.assetID, importedIds);

        Assert.Equal(4, target.AssetCount);
        Assert.Equal(99, GetCounterCount(target, collidingUpdated.assetID));
        Assert.Equal(2, GetCounterCount(target, existingUnique.assetID));
        Assert.Equal("sram-slot", GetTextValue(target, importedNewSram.assetID));
        Assert.Equal("tex-slot", GetTextValue(target, importedNewTex.assetID));

        // Verify layers were sorted by LayerComparer: Texture < Default < SRAM
        var layerTypes = Enumerable.Range(0, target.LayerCount)
            .Select(target.GetLayerTypeGeneric)
            .ToList();
        int firstTex = layerTypes.IndexOf(LayerType.Texture);
        int firstDefault = layerTypes.IndexOf(LayerType.Default);
        int lastDefault = layerTypes.LastIndexOf(LayerType.Default);
        int firstSram = layerTypes.IndexOf(LayerType.SRAM);

        Assert.True(firstTex >= 0 && firstTex < firstDefault);
        Assert.True(lastDefault < firstSram);

        // Save and reload the merged archive to verify everything persists cleanly.
        var reloaded = SaveAndReload(target, $"merged_manual_{(useIni ? "ini" : "hip")}.hip");
        Assert.Equal(4, reloaded.AssetCount);
        Assert.Equal(99, GetCounterCount(reloaded, collidingUpdated.assetID));
        Assert.Equal(2, GetCounterCount(reloaded, existingUnique.assetID));
        Assert.Equal("sram-slot", GetTextValue(reloaded, importedNewSram.assetID));
        Assert.Equal("tex-slot", GetTextValue(reloaded, importedNewTex.assetID));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportHipFromHipAndIniInAutoLayersModeImportsAndOverwrites(bool useIni)
    {
        var fileDate = new DateTime(2020, 6, 15, 0, 0, 0, DateTimeKind.Utc);

        var source = new Archive(Platform.PlayStation2, GameVersion.Incredibles, fileDate, "source", autoLayers: true, addDefaultAssets: false, subscriptions: false);
        var collidingUpdated = new AssetCNTR("AUTO_SHARED_CNTR") { Count = 77 };
        var importedNew = new AssetTEXT("AUTO_IMPORTED_TEXT") { Text = "imported-auto" };
        source.AddNewAsset(collidingUpdated, -1);
        source.AddNewAsset(importedNew, -1);

        string importPath;
        if (useIni)
        {
            string iniDir = Path.Combine(directory, "auto_ini_export");
            Directory.CreateDirectory(iniDir);
            source.ExportToIni(iniDir);
            importPath = Path.Combine(iniDir, "Settings.ini");
            Assert.True(File.Exists(importPath));
        }
        else
        {
            importPath = Path.Combine(directory, "auto_source.hip");
            source.Save(importPath);
        }

        var target = new Archive(Platform.PlayStation2, GameVersion.Incredibles, fileDate, "target", autoLayers: true, addDefaultAssets: false, subscriptions: false);
        var collidingOriginal = new AssetCNTR("AUTO_SHARED_CNTR") { Count = 3 };
        var existingUnique = new AssetCNTR("AUTO_TARGET_ONLY") { Count = 4 };
        target.AddNewAsset(collidingOriginal, -1);
        target.AddNewAsset(existingUnique, -1);

        var importedIds = target.Transformer.ImportHip(importPath, forceOverwrite: true, knownGame: GameVersion.Incredibles)?.ToList();

        Assert.NotNull(importedIds);
        Assert.Equal(2, importedIds.Count);
        Assert.True(target.AutoLayers);
        Assert.Equal(0, target.LayerCount);
        Assert.Equal(3, target.AssetCount);
        Assert.Equal(77, GetCounterCount(target, collidingUpdated.assetID));
        Assert.Equal(4, GetCounterCount(target, existingUnique.assetID));
        Assert.Equal("imported-auto", GetTextValue(target, importedNew.assetID));

        var reloaded = SaveAndReload(
            target,
            $"merged_auto_{(useIni ? "ini" : "hip")}.hip",
            new ArchiveOpenOptions { Subscriptions = false, ResolveUnknownGame = _ => GameVersion.Incredibles });
        Assert.True(reloaded.AutoLayers);
        Assert.Equal(0, reloaded.LayerCount);
        Assert.Equal(3, reloaded.AssetCount);
        Assert.Equal(77, GetCounterCount(reloaded, collidingUpdated.assetID));
        Assert.Equal(4, GetCounterCount(reloaded, existingUnique.assetID));
        Assert.Equal("imported-auto", GetTextValue(reloaded, importedNew.assetID));
    }

    private static short GetCounterCount(Archive archive, uint assetId)
    {
        AssetHost host = archive.GetHost(assetId);
        if (host.TryGetEvilHopAsset(out CounterAsset evilCounter))
            return evilCounter.InitialValue;
        return Assert.IsType<AssetCNTR>(host.LegacyAsset).Count;
    }

    private static (float Time, float RandomRange) GetTimerValues(Archive archive, uint assetId)
    {
        AssetHost host = archive.GetHost(assetId);
        if (host.TryGetEvilHopAsset(out TimerAsset evilTimer))
            return (evilTimer.Seconds, evilTimer.RandomRange);
        var legacyTimer = Assert.IsType<AssetTIMR>(host.LegacyAsset);
        return (legacyTimer.Time, legacyTimer.RandomRange);
    }

    private static string GetTextValue(Archive archive, uint assetId)
    {
        AssetHost host = archive.GetHost(assetId);
        if (host.TryGetEvilHopAsset(out TextAsset evilText))
            return evilText.Text;
        return Assert.IsType<AssetTEXT>(host.LegacyAsset).Text;
    }
}
