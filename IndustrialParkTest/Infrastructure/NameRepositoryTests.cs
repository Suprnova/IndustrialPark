using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest.Infrastructure;

public sealed class NameRepositoryTests
{
    private sealed class TestPayloadAsset(AssetType type) : PayloadAsset(type)
    {
    }

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"IndustrialPark_NameRepositoryTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }

    [Fact]
    public void Save_ProducesByteForByteIdenticalUtf8NoBomIndentedJson()
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "nested", "name_repository.json");
        try
        {
            var expected = new Dictionary<uint, string>
            {
                [0x00000001u] = "SIMPLE_NAME",
                [0x12345678u] = "hero_mesh.dff",
                [0xAABBCCDDu] = "quoted \"value\" \\ slash / unicode \u00E9\u2603",
                [uint.MaxValue] = string.Empty,
            };

            var repo = new NameRepository { Persistent = true };
            foreach (var kvp in expected)
                repo.Add(kvp.Key, kvp.Value);

            repo.Save(repoPath);

            byte[] actualBytes = File.ReadAllBytes(repoPath);
            byte[] expectedBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
                .GetBytes(JsonConvert.SerializeObject(expected, Formatting.Indented));

            Assert.Equal(expectedBytes, actualBytes);
            // Verify no UTF-8 BOM prefix (0xEF, 0xBB, 0xBF)
            Assert.False(actualBytes.Length >= 3 && actualBytes[0] == 0xEF && actualBytes[1] == 0xBB && actualBytes[2] == 0xBF);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(repoPath)!, "*.tmp"));
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void Save_EmptyRepository_ProducesByteForByteIdenticalJson()
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "empty_name_repository.json");
        try
        {
            var repo = new NameRepository { Persistent = true };
            repo.Save(repoPath);

            byte[] actualBytes = File.ReadAllBytes(repoPath);
            byte[] expectedBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
                .GetBytes(JsonConvert.SerializeObject(new Dictionary<uint, string>(), Formatting.Indented));

            Assert.Equal(expectedBytes, actualBytes);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void Load_EnforcesTakeLast10000Cap()
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "large_name_repository.json");
        try
        {
            const int totalEntries = 10_050;
            const int cap = 10_000;
            const int droppedCount = totalEntries - cap;

            var source = new Dictionary<uint, string>(totalEntries);
            for (uint i = 1; i <= totalEntries; i++)
                source[i] = $"ASSET_{i:D5}";

            File.WriteAllText(
                repoPath,
                JsonConvert.SerializeObject(source, Formatting.Indented),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var repo = new NameRepository { Persistent = true };
            var errors = new List<string>();
            repo.Load(repoPath, errors.Add);

            Assert.Empty(errors);

            // First 50 entries must be excluded by TakeLast(10000).
            for (uint i = 1; i <= droppedCount; i++)
                Assert.Equal($"0x{i:X8}", repo.Get(i));

            // Remaining 10,000 entries must be loaded.
            Assert.Equal($"ASSET_{droppedCount + 1:D5}", repo.Get((uint)(droppedCount + 1)));
            Assert.Equal($"ASSET_{totalEntries:D5}", repo.Get((uint)totalEntries));
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Theory]
    [InlineData("{invalid json", true)]
    [InlineData("{\"1\": \"unterminated", true)]
    [InlineData("[1, 2, 3]", true)]
    [InlineData("null", false)]
    [InlineData("", false)]
    public void Load_HandlesMalformedOrEmptyJsonAndLogsErrors(string content, bool expectError)
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "name_repository.json");
        try
        {
            File.WriteAllText(repoPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var repo = new NameRepository { Persistent = true };
            repo.Add(0x00000099u, "PRESERVED");
            var errors = new List<string>();

            repo.Load(repoPath, errors.Add);

            Assert.Equal("PRESERVED", repo.Get(0x00000099u));
            if (expectError)
            {
                Assert.Single(errors);
                Assert.Contains(repoPath, errors[0], StringComparison.Ordinal);
            }
            else
            {
                Assert.Empty(errors);
            }
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void Load_SkipsWhenNotPersistentOrFileMissing()
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "name_repository.json");
        string missingPath = Path.Combine(tempDir, "does_not_exist.json");
        try
        {
            File.WriteAllText(repoPath, "{\"1\": \"SHOULD_NOT_LOAD\"}");

            var nonPersistent = new NameRepository { Persistent = false };
            var errors = new List<string>();
            nonPersistent.Load(repoPath, errors.Add);
            Assert.Empty(errors);
            Assert.Equal("0x00000001", nonPersistent.Get(1u));

            var missingRepo = new NameRepository { Persistent = true };
            missingRepo.Load(missingPath, errors.Add);
            Assert.Empty(errors);
            Assert.Equal("0x00000001", missingRepo.Get(1u));
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void Reset_PreservesIncrediblesModelAliasesNullElementsAndNullHostsClear()
    {
        var repo = new NameRepository { Persistent = false };
        repo.Add(0xDEAD0001u, "STALE_ENTRY");

        var incrediblesModel = AssetHost.FromEvilHop(
            new TestPayloadAsset(AssetType.Model) { Id = new AssetId(new AssetID("dash_model.dff")), Name = "dash_model.dff" },
            GameVersion.Incredibles,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.Model));

        var rotuMinf = AssetHost.FromEvilHop(
            new ModelInfoAsset { Id = new AssetId(new AssetID("underliner.MINF")), Name = "underliner.MINF" },
            GameVersion.ROTU,
            Platform.GameCube);

        var bfbbModel = AssetHost.FromEvilHop(
            new TestPayloadAsset(AssetType.Model) { Id = new AssetId(new AssetID("patrick.dff")), Name = "patrick.dff" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.Model));

        var duplicateOverride = AssetHost.FromEvilHop(
            new ModelInfoAsset { Id = new AssetId(incrediblesModel.AssetID), Name = "dash_model_override.MINF" },
            GameVersion.Incredibles,
            Platform.GameCube);

        repo.Reset([null, incrediblesModel, rotuMinf, bfbbModel, duplicateOverride]);

        Assert.Equal("0xDEAD0001", repo.Get(0xDEAD0001u));
        Assert.Equal("dash_model_override.MINF", repo.Get(incrediblesModel.AssetID));
        Assert.Equal("dash_model", repo.Get(new AssetID("dash_model")));
        Assert.Equal("dash_model_override", repo.Get(new AssetID("dash_model_override")));
        Assert.Equal("underliner.MINF", repo.Get(rotuMinf.AssetID));
        Assert.Equal("underliner", repo.Get(new AssetID("underliner")));
        Assert.Equal("patrick.dff", repo.Get(bfbbModel.AssetID));
        Assert.Equal($"0x{(uint)new AssetID("patrick"):X8}", repo.Get(new AssetID("patrick")));

        // Reset(null) must clear existing entries and return early.
        repo.Reset(null);
        Assert.Equal($"0x{incrediblesModel.AssetID:X8}", repo.Get(incrediblesModel.AssetID));
        Assert.Equal($"0x{rotuMinf.AssetID:X8}", repo.Get(rotuMinf.AssetID));
        Assert.Equal($"0x{bfbbModel.AssetID:X8}", repo.Get(bfbbModel.AssetID));
    }

    [Fact]
    public async Task Save_ConcurrentSaversAndMutators_SucceedWithValidJsonAndNoLeftoverTempFiles()
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "concurrent_name_repository.json");
        try
        {
            var repo = new NameRepository { Persistent = true };
            for (uint i = 0; i < 200; i++)
                repo.Add(i, $"seed_{i}");

            CancellationToken ct = TestContext.Current.CancellationToken;

            Task[] tasks =
            [
                Task.Run(() =>
                {
                    for (uint i = 0; i < 400; i++)
                        repo.Add(10_000u + i, $"mut_{i}");
                }, ct),
                Task.Run(() =>
                {
                    for (int i = 0; i < 15; i++)
                        repo.Save(repoPath);
                }, ct),
                Task.Run(() =>
                {
                    for (int i = 0; i < 15; i++)
                        repo.Save(repoPath);
                }, ct),
                Task.Run(() =>
                {
                    for (int i = 0; i < 15; i++)
                        repo.Save(repoPath);
                }, ct),
            ];

            await Task.WhenAll(tasks);

            Assert.True(File.Exists(repoPath));
            var parsed = JsonConvert.DeserializeObject<Dictionary<uint, string>>(await File.ReadAllTextAsync(repoPath, ct));
            Assert.NotNull(parsed);
            Assert.NotEmpty(parsed);
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void SaveAndLoad_StreamJsonWithBoundedAllocations()
    {
        const int entryCount = 10_000;
        const int warmup = 2;
        const int trials = 4;

        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "streaming_alloc_test.json");
        try
        {
            var repo = new NameRepository { Persistent = true };
            for (uint i = 0; i < entryCount; i++)
                repo.Add(0x10000000u + i, $"ASSET_NAME_ENTRY_{i:D5}_MODEL.dff");

            for (int i = 0; i < warmup; i++)
                repo.Save(repoPath);

            long minSaveBytes = long.MaxValue;
            for (int i = 0; i < trials; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                repo.Save(repoPath);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (allocated < minSaveBytes)
                    minSaveBytes = allocated;
            }

            // Buffered JsonConvert.SerializeObject + File.WriteAllText allocates ~3.0 MB for 10k entries
            // (~510 KB JSON file -> ~1 MB UTF-16 StringBuilder + ~1 MB string + ~510 KB UTF-8 buffer + snapshot).
            // Streaming eliminates the full-document LOH string and stays well under 1.75 MB.
            Assert.InRange(minSaveBytes, 1L, 1_750_000L);

            for (int i = 0; i < warmup; i++)
            {
                var loader = new NameRepository { Persistent = true };
                loader.Load(repoPath);
            }

            long minLoadBytes = long.MaxValue;
            for (int i = 0; i < trials; i++)
            {
                var loader = new NameRepository { Persistent = true };
                long before = GC.GetAllocatedBytesForCurrentThread();
                loader.Load(repoPath);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (allocated < minLoadBytes)
                    minLoadBytes = allocated;
            }

            // Buffered File.ReadAllText + JsonConvert.DeserializeObject allocates ~5.5 MB for 10k entries.
            // Streaming eliminates the full-document LOH string allocation (~1 MB UTF-16 string + StringBuilder).
            Assert.InRange(minLoadBytes, 1L, 4_500_000L);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }
}
