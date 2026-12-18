using HipHopFile;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveFacadeTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "IndustrialParkFacadeTests_" + Guid.NewGuid().ToString("N"));

    public ArchiveFacadeTests()
    {
        Directory.CreateDirectory(directory);
    }

    public void Dispose()
    {
        Directory.Delete(directory, true);
    }

    private string SaveSampleArchive(string fileName, Platform platform = Platform.GameCube, GameVersion game = GameVersion.BFBB, params Asset[] assets)
    {
        string path = Path.Combine(directory, fileName);
        var archive = new Archive(platform, game, DateTime.UtcNow, "test", false, false, false);
        int layer = archive.AddLayer();
        foreach (var asset in assets)
            archive.AddNewAsset(asset, layer);
        archive.Save(path);
        return path;
    }

    private sealed class RecordingProgressBar : IProgressBar
    {
        public int Min { get; private set; }
        public int Max { get; private set; }
        public int Step { get; private set; }
        public int StepsPerformed { get; private set; }

        public void SetProgressBar(int min, int max, int step)
        {
            Min = min;
            Max = max;
            Step = step;
        }

        public void PerformStep(string label = "") => StepsPerformed++;
    }

    [Fact]
    public void OpenPopulatesResultMetadataProgressAndInitialBytes()
    {
        var counter = new AssetCNTR("COUNTER_TEST") { Count = 42 };
        var timer = new AssetTIMR("TIMER_TEST");
        string path = SaveSampleArchive("sample.hip", Platform.GameCube, GameVersion.BFBB, counter, timer);

        var progressBar = new RecordingProgressBar();
        int? reportedCount = null;
        GameVersion? validatedGame = null;
        Platform? validatedPlatform = null;

        var result = Archive.Open(path, new ArchiveOpenOptions
        {
            ProgressBar = progressBar,
            OnAssetCountKnown = count => reportedCount = count,
            ValidateMetadata = (g, p) =>
            {
                validatedGame = g;
                validatedPlatform = p;
            }
        });

        Assert.NotNull(result.Archive);
        Assert.Empty(result.Errors);
        Assert.Null(result.VersionMismatchWarning);
        Assert.Equal(GameVersion.BFBB, validatedGame);
        Assert.Equal(Platform.GameCube, validatedPlatform);
        Assert.Equal(2, reportedCount);
        Assert.Equal(2, progressBar.Max);
        Assert.Equal(2, progressBar.StepsPerformed);
        Assert.Equal(2, result.InitialAssetBytes.Count);
        Assert.Equal(2, result.AssetTypes.Count);
        Assert.Equal(AssetType.Counter, result.AssetTypes[counter.assetID]);
        Assert.Equal(AssetType.Timer, result.AssetTypes[timer.assetID]);
        Assert.Equal(counter.Serialize(Platform.GameCube.Endianness()), result.InitialAssetBytes[counter.assetID]);
    }

    [Fact]
    public void OpenAppliesAssetTypeFilterAndMetadataValidation()
    {
        var counter = new AssetCNTR("COUNTER_KEEP");
        var timer = new AssetTIMR("TIMER_SKIP");
        string path = SaveSampleArchive("filtered.hip", Platform.PlayStation2, GameVersion.BFBB, counter, timer);

        var result = Archive.Open(path, new ArchiveOpenOptions
        {
            AssetTypeFilter = type => type == AssetType.Counter
        });

        Assert.Single(result.Archive.Hosts);
        Assert.True(result.Archive.GetHost(counter.assetID).IsEvilHopBacked);
        Assert.True(result.Archive.ContainsAsset(counter.assetID));
        Assert.False(result.Archive.ContainsAsset(timer.assetID));
        Assert.Single(result.InitialAssetBytes);
        Assert.Single(result.AssetTypes);

        Assert.Throws<InvalidDataException>(() =>
            Archive.Open(path, new ArchiveOpenOptions
            {
                ValidateMetadata = (g, p) =>
                {
                    if (p != Platform.Xbox)
                        throw new InvalidDataException("Expected Xbox");
                }
            }));
    }

    [Fact]
    public void InspectManifestReturnsAssetHeadersAndRejectsUnsupportedExtensions()
    {
        var counter = new AssetCNTR("MANIFEST_CNTR");
        var timer = new AssetTIMR("MANIFEST_TIMR");
        string path = SaveSampleArchive("manifest.hip", Platform.GameCube, GameVersion.BFBB, counter, timer);

        var manifest = Archive.InspectManifest(path);

        Assert.Equal(2, manifest.Count);
        Assert.Contains(manifest, entry => entry.AssetID == counter.assetID && entry.AssetType == AssetType.Counter);
        Assert.Contains(manifest, entry => entry.AssetID == timer.assetID && entry.AssetType == AssetType.Timer);

        Assert.True(Archive.IsSupportedArchiveImportExtension("test.hip"));
        Assert.True(Archive.IsSupportedArchiveImportExtension("test.HOP"));
        Assert.True(Archive.IsSupportedArchiveImportExtension("test.ini"));
        Assert.False(Archive.IsSupportedArchiveImportExtension("test.txt"));
        Assert.False(Archive.IsSupportedArchiveImportExtension(null));
        Assert.False(Archive.IsSupportedArchiveImportExtension(string.Empty));

        Assert.Throws<InvalidDataException>(() => Archive.InspectManifest(Path.Combine(directory, "bad.txt")));
        Assert.Throws<InvalidDataException>(() => Archive.InspectManifest(null));
    }

    [Fact]
    public void ArchiveImportAndManifestHandleUppercaseExtensionsUnderTurkishCulture()
    {
        var counter = new AssetCNTR("TURKISH_CNTR") { Count = 3 };
        string upperHipPath = SaveSampleArchive("HB01.HIP", Platform.GameCube, GameVersion.BFBB, counter);

        string iniDir = Path.Combine(directory, "ini_export");
        Directory.CreateDirectory(iniDir);
        var sourceArchive = Archive.Open(upperHipPath).Archive;
        sourceArchive.ExportToIni(iniDir);
        string settingsIni = Path.Combine(iniDir, "Settings.ini");
        string upperIniPath = Path.Combine(iniDir, "HB01.INI");
        File.Move(settingsIni, upperIniPath);

        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            Assert.True(Archive.IsSupportedArchiveImportExtension(upperHipPath));
            Assert.True(Archive.IsSupportedArchiveImportExtension("HB01.HOP"));
            Assert.True(Archive.IsSupportedArchiveImportExtension(upperIniPath));

            var hipManifest = Archive.InspectManifest(upperHipPath);
            Assert.Contains(hipManifest, entry => entry.AssetID == counter.assetID && entry.AssetType == AssetType.Counter);

            var iniManifest = Archive.InspectManifest(upperIniPath);
            Assert.Contains(iniManifest, entry => entry.AssetID == counter.assetID && entry.AssetType == AssetType.Counter);

            var targetFromHip = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "test", false, false, false);
            var importedFromHip = targetFromHip.Transformer.ImportHip(upperHipPath, forceOverwrite: true);
            Assert.NotNull(importedFromHip);
            Assert.Contains(counter.assetID, importedFromHip);
            Assert.True(targetFromHip.ContainsAsset(counter.assetID));

            var targetFromIni = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "test", false, false, false);
            var importedFromIni = targetFromIni.Transformer.ImportHip(upperIniPath, forceOverwrite: true);
            Assert.NotNull(importedFromIni);
            Assert.Contains(counter.assetID, importedFromIni);
            Assert.True(targetFromIni.ContainsAsset(counter.assetID));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void AssetRecordRoundTripsThroughArchiveAndImportAssets()
    {
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "test", false, false, false);
        int layer = archive.AddLayer();

        var original = new AssetTEXT("RECORD_TEXT") { Text = "initial" };
        original.SetGame(GameVersion.BFBB);
        var record = AssetService.BuildAssetRecord(original, Platform.GameCube);

        Assert.Equal(original.assetID, record.AssetID);
        Assert.Equal(AssetType.Text, record.AssetType);
        Assert.Equal("RECORD_TEXT", record.AssetName);
        Assert.Equal(GameVersion.BFBB, record.Game);
        Assert.Equal(Platform.GameCube, record.Platform);

        var added = archive.AddNewAssetHost(record, layer);
        Assert.True(added.IsEvilHopBacked);
        Assert.Equal("initial", Assert.IsType<EvilHop.Assets.TextAsset>(added.EvilHopAsset).Text);

        // Import without overwrite should rename duplicate without mutating the input record
        var importedNoOverwrite = archive.ImportAssetHosts([record], layer, overwrite: false);
        Assert.Single(importedNoOverwrite);
        Assert.NotEqual(record.AssetID, importedNoOverwrite[0].AssetID);
        Assert.Equal("RECORD_TEXT", record.AssetName);

        // Import with overwrite should replace existing asset with updated data
        var updatedText = new AssetTEXT("RECORD_TEXT") { Text = "updated" };
        updatedText.SetGame(GameVersion.BFBB);
        var updatedRecord = record with { Data = updatedText.Serialize(Platform.GameCube.Endianness()) };

        var importedOverwrite = archive.ImportAssetHosts([updatedRecord], layer, overwrite: true);
        Assert.Single(importedOverwrite);
        Assert.Equal("updated", Assert.IsType<EvilHop.Assets.TextAsset>(archive.GetHost(record.AssetID).EvilHopAsset).Text);
    }

    [Fact]
    public void AssetAddedActionStoresAndRestoresAssetRecord()
    {
        var session = new ArchiveSession(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "test");
        var repository = new AssetRepository();

        var counter = new AssetCNTR("UNDO_CNTR") { Count = 5 };
        counter.SetGame(GameVersion.BFBB);
        repository.Add(counter);

        var action = new AssetAddedAction(session, repository, counter);
        Assert.Equal(counter.assetID, action.AssetID);
        Assert.Equal("UNDO_CNTR", action.Record.AssetName);

        action.Undo();
        Assert.False(repository.Contains(counter.assetID));

        var modified = new AssetCNTR("UNDO_CNTR") { Count = 12 };
        modified.SetGame(GameVersion.BFBB);
        var modifiedBytes = modified.Serialize(Platform.GameCube.Endianness());
        action.UpdateAssetData(modifiedBytes);
        Assert.Equal(modifiedBytes, action.AssetData);

        action.Redo();
        Assert.True(repository.Contains(counter.assetID));
        var restoredHost = repository.GetHost(counter.assetID);
        Assert.True(restoredHost.IsEvilHopBacked);
        Assert.Equal(12, Assert.IsType<EvilHop.Assets.CounterAsset>(restoredHost.EvilHopAsset).InitialValue);
    }

    [Fact]
    public void OpenAlwaysInvokesValidateMetadataWithNullablePlatformAndDoesNotDefaultUnknownMetadata()
    {
        // Save a Scooby archive in legacy mode (no HIPB) so platform cannot be detected from the file alone
        string path = Path.Combine(directory, "unknown_platform.hip");
        var scoobyArchive = new Archive(Platform.GameCube, GameVersion.N100F, DateTime.UtcNow, "test", false, false, false)
        {
            LegacySave = true
        };
        scoobyArchive.AddLayer();
        scoobyArchive.Save(path);

        bool validatorCalled = false;
        GameVersion? seenGame = null;
        Platform? seenPlatform = Platform.GameCube;

        Assert.Throws<InvalidDataException>(() =>
            Archive.Open(path, new ArchiveOpenOptions
            {
                ValidateMetadata = (g, p) =>
                {
                    validatorCalled = true;
                    seenGame = g;
                    seenPlatform = p;
                    if (g != GameVersion.BFBB || (p != Platform.GameCube && p != Platform.PlayStation2))
                        throw new InvalidDataException("Rejected unknown platform");
                }
            }));

        Assert.True(validatorCalled);
        Assert.Equal(GameVersion.N100F, seenGame);
        Assert.Null(seenPlatform);

        // Even without ValidateMetadata, Archive.Open must reject unknown platform instead of silently defaulting
        Assert.Throws<InvalidDataException>(() => Archive.Open(path));

        // Constructing an Asset from an AHDR with Game.Unknown must also throw instead of defaulting to BFBB
        var unknownGameAhdr = new Section_AHDR(
            "UNKNOWN_GAME",
            HipHopFile.AssetType.Counter,
            0,
            new byte[16],
            HipHopFile.Game.Unknown,
            HipHopFile.Platform.GameCube);
        Assert.Throws<InvalidDataException>(() => new AssetGeneric(unknownGameAhdr));
    }
}
