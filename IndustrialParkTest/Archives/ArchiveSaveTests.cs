using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.IO;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.Archives;

public class ArchiveSaveTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "IndustrialParkArchiveTests_" + Guid.NewGuid().ToString("N"));

    public ArchiveSaveTests()
    {
        Directory.CreateDirectory(directory);
    }

    public void Dispose()
    {
        Directory.Delete(directory, true);
    }

    private static Archive CreateArchive() =>
        new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "test", false, false, false);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaveNewFileDoesNotCreateBackup(bool createBackup)
    {
        string path = Path.Combine(directory, "new.hip");
        var archive = CreateArchive();

        archive.Save(path, createBackup);

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".bak"));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact]
    public void SaveKeepsPreviousFileAndUpdatesBackupOnSubsequentSave()
    {
        string path = Path.Combine(directory, "test.hip");
        File.WriteAllText(path, "original");
        var archive = CreateArchive();

        archive.Save(path, true);
        Assert.Equal("original", File.ReadAllText(path + ".bak"));
        byte[] firstSave = File.ReadAllBytes(path);
        Assert.NotEmpty(firstSave);

        archive.Save(createBackup: true);
        Assert.Equal(firstSave, File.ReadAllBytes(path + ".bak"));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaveWithoutBackupOverwritesFileAndLeavesBackupUntouched(bool hasBackup)
    {
        string path = Path.Combine(directory, "test.hip");
        File.WriteAllText(path, "original");
        if (hasBackup)
            File.WriteAllText(path + ".bak", "previous backup");
        var archive = CreateArchive();

        archive.Save(path, createBackup: false);

        Assert.NotEqual("original", File.ReadAllText(path));
        Assert.Equal(hasBackup, File.Exists(path + ".bak"));
        if (hasBackup)
            Assert.Equal("previous backup", File.ReadAllText(path + ".bak"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void BackupSettingRoundTrips(bool? value)
    {
        var settings = new IPSettings { CreateBackupWhenSaving = value };

        var loaded = JsonConvert.DeserializeObject<IPSettings>(JsonConvert.SerializeObject(settings));

        Assert.Equal(value, loaded.CreateBackupWhenSaving);
        Assert.Null(JsonConvert.DeserializeObject<IPSettings>("{}").CreateBackupWhenSaving);
    }

    private sealed class FailingSerializeAsset(string assetName) : Asset(assetName, AssetType.RawImage)
    {
        public override void Serialize(EvilHop.Primitives.EndianWriter writer) =>
            throw new InvalidOperationException("Simulated serialization failure");
    }

    [Fact]
    public void SerializationFailureBeforeWriteLeavesOriginalAndBackupUntouched()
    {
        string path = Path.Combine(directory, "test.hip");
        File.WriteAllText(path, "original");
        File.WriteAllText(path + ".bak", "previous backup");
        var archive = CreateArchive();
        int layer = archive.AddLayer();
        archive.AddNewAsset(new FailingSerializeAsset("FAILING_ASSET"), layer);

        Assert.Throws<InvalidOperationException>(() => archive.Save(path, true));
        Assert.Equal("original", File.ReadAllText(path));
        Assert.Equal("previous backup", File.ReadAllText(path + ".bak"));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact]
    public void ReplaceFailureCleansUpTempFileAndLeavesOriginalAndBackupUntouched()
    {
        string path = Path.Combine(directory, "test.hip");
        File.WriteAllText(path, "original");
        var archive = CreateArchive();

        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(path + ".bak", "previous backup");
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Throws<IOException>(() => archive.Save(path, createBackup: true));
            }
            Assert.Equal("previous backup", File.ReadAllText(path + ".bak"));
        }
        else
        {
            // On Unix, rename(2) ignores advisory FileShare.None locks, so place a directory at
            // the backup path so File.Replace fails after the temp file has been written.
            Directory.CreateDirectory(path + ".bak");
            Assert.ThrowsAny<IOException>(() => archive.Save(path, createBackup: true));
            Assert.True(Directory.Exists(path + ".bak"));
        }

        Assert.Equal("original", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }
}
