using EvilHop.Assets;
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

    private string SaveSampleArchive(string fileName, Platform platform = Platform.GameCube, GameVersion game = GameVersion.BFBB, params AssetHost[] hosts)
    {
        string path = Path.Combine(directory, fileName);
        var archive = new Archive(platform, game, DateTime.UtcNow, "test", false, false, false);
        int layer = archive.AddLayer();
        foreach (var host in hosts)
            archive.AddNewAssetHost(host, layer);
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
        var counter = AssetHost.FromEvilHop(new CounterAsset { Id = new AssetId(new AssetID("COUNTER_TEST")), Name = "COUNTER_TEST", InitialValue = 42 }, GameVersion.BFBB, Platform.GameCube);
        var timer = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(new AssetID("TIMER_TEST")), Name = "TIMER_TEST" }, GameVersion.BFBB, Platform.GameCube);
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
        Assert.Equal(AssetType.Counter, result.AssetTypes[counter.AssetID]);
        Assert.Equal(AssetType.Timer, result.AssetTypes[timer.AssetID]);
        Assert.Equal(counter.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data, result.InitialAssetBytes[counter.AssetID]);
    }

    [Fact]
    public void OpenAppliesAssetTypeFilterAndMetadataValidation()
    {
        var counter = AssetHost.FromEvilHop(new CounterAsset { Id = new AssetId(new AssetID("COUNTER_KEEP")), Name = "COUNTER_KEEP" }, GameVersion.BFBB, Platform.PlayStation2);
        var timer = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(new AssetID("TIMER_SKIP")), Name = "TIMER_SKIP" }, GameVersion.BFBB, Platform.PlayStation2);
        string path = SaveSampleArchive("filtered.hip", Platform.PlayStation2, GameVersion.BFBB, counter, timer);

        var result = Archive.Open(path, new ArchiveOpenOptions
        {
            AssetTypeFilter = type => type == AssetType.Counter
        });

        Assert.Single(result.Archive.Hosts);
        Assert.True(result.Archive.GetHost(counter.AssetID).IsEvilHopBacked);
        Assert.True(result.Archive.ContainsAsset(counter.AssetID));
        Assert.False(result.Archive.ContainsAsset(timer.AssetID));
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
        var counter = AssetHost.FromEvilHop(new CounterAsset { Id = new AssetId(new AssetID("MANIFEST_CNTR")), Name = "MANIFEST_CNTR" }, GameVersion.BFBB, Platform.GameCube);
        var timer = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(new AssetID("MANIFEST_TIMR")), Name = "MANIFEST_TIMR" }, GameVersion.BFBB, Platform.GameCube);
        string path = SaveSampleArchive("manifest.hip", Platform.GameCube, GameVersion.BFBB, counter, timer);

        var manifest = Archive.InspectManifest(path);

        Assert.Equal(2, manifest.Count);
        Assert.Contains(manifest, entry => entry.AssetID == counter.AssetID && entry.AssetType == AssetType.Counter);
        Assert.Contains(manifest, entry => entry.AssetID == timer.AssetID && entry.AssetType == AssetType.Timer);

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
        var counter = AssetHost.FromEvilHop(new CounterAsset { Id = new AssetId(new AssetID("TURKISH_CNTR")), Name = "TURKISH_CNTR", InitialValue = 3 }, GameVersion.BFBB, Platform.GameCube);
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
            Assert.Contains(hipManifest, entry => entry.AssetID == counter.AssetID && entry.AssetType == AssetType.Counter);

            var iniManifest = Archive.InspectManifest(upperIniPath);
            Assert.Contains(iniManifest, entry => entry.AssetID == counter.AssetID && entry.AssetType == AssetType.Counter);

            var targetFromHip = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "test", false, false, false);
            var importedFromHip = targetFromHip.Transformer.ImportHip(upperHipPath, forceOverwrite: true);
            Assert.NotNull(importedFromHip);
            Assert.Contains(counter.AssetID, importedFromHip);
            Assert.True(targetFromHip.ContainsAsset(counter.AssetID));

            var targetFromIni = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "test", false, false, false);
            var importedFromIni = targetFromIni.Transformer.ImportHip(upperIniPath, forceOverwrite: true);
            Assert.NotNull(importedFromIni);
            Assert.Contains(counter.AssetID, importedFromIni);
            Assert.True(targetFromIni.ContainsAsset(counter.AssetID));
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

        var counterHost = AssetHost.FromEvilHop(new CounterAsset { Id = new AssetId(new AssetID("UNDO_CNTR")), Name = "UNDO_CNTR", InitialValue = 5 }, GameVersion.BFBB, Platform.GameCube);
        repository.AddHost(counterHost);

        var action = new AssetAddedAction(session, repository, counterHost);
        Assert.Equal(counterHost.AssetID, action.AssetID);
        Assert.Equal("UNDO_CNTR", action.Record.AssetName);

        action.Undo();
        Assert.False(repository.Contains(counterHost.AssetID));

        var modified = AssetHost.FromEvilHop(new CounterAsset { Id = new AssetId(new AssetID("UNDO_CNTR")), Name = "UNDO_CNTR", InitialValue = 12 }, GameVersion.BFBB, Platform.GameCube);
        var modifiedBytes = modified.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data;
        action.UpdateAssetData(modifiedBytes);
        Assert.Equal(modifiedBytes, action.AssetData);

        action.Redo();
        Assert.True(repository.Contains(counterHost.AssetID));
        var restoredHost = repository.GetHost(counterHost.AssetID);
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

        // Constructing an Asset from an AssetRecord with null Game must also throw instead of defaulting to BFBB
        var unknownGameRecord = new AssetRecord(
            "UNKNOWN_GAME",
            new AssetKind(AssetType.Counter),
            default,
            new byte[16],
            game: null,
            Platform.GameCube);
        Assert.Throws<InvalidDataException>(() => new AssetGeneric(unknownGameRecord));
    }
}
