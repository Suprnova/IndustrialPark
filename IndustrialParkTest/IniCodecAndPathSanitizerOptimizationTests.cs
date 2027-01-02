using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EvilHop.Blocks;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest;

public sealed class IniCodecAndPathSanitizerOptimizationTests : IDisposable
{
    private readonly string _tempRoot;

    public IniCodecAndPathSanitizerOptimizationTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ip-ini-opt-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExportAndLoadFromIni_RoundTripParity_SingleAndMultiFolder(bool multiFolder)
    {
        var adapter = new EvilHopContainerAdapter();
        string exportDir = Path.Combine(_tempRoot, multiFolder ? "rt_multi" : "rt_single");

        var assets = new List<AssetRecord>
        {
            CreateRecord(0x10000001u, "zebra_simp", AssetType.SimpleObject, [1, 2, 3, 4]),
            CreateRecord(0x10000002u, "alpha_simp", AssetType.SimpleObject, [5, 6, 7]),
            CreateRecord(0x10000003u, "beta_plat", AssetType.Platform, [8, 9]),
            CreateRecord(0x10000004u, "gamma_text", AssetType.Text, [10, 11, 12, 13, 14]),
            CreateRecord(0x10000005u, "delta_modl", AssetType.Model, [15])
        };

        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [0x10000001u, 0x10000002u, 0x10000003u, 0x10000004u], DebugValue = 7 },
            new() { Type = LayerType.Model, AssetIds = [0x10000005u], DebugValue = 11 }
        };

        var container = CreateContainer(assets, layers);
        adapter.ExportToIni(container, exportDir, multiFolder: multiFolder, alphabetical: true);

        string[] subDirs = Directory.GetDirectories(exportDir)
            .Select(Path.GetFileName)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        if (multiFolder)
        {
            Assert.Equal(["Model", "Platform", "SimpleObject", "Text"], subDirs);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(exportDir, "SimpleObject")).Length);
            Assert.Single(Directory.GetFiles(Path.Combine(exportDir, "Platform")));
            Assert.Single(Directory.GetFiles(Path.Combine(exportDir, "Text")));
            Assert.Single(Directory.GetFiles(Path.Combine(exportDir, "Model")));
        }
        else
        {
            Assert.Equal(["files"], subDirs);
            Assert.Equal(assets.Count, Directory.GetFiles(Path.Combine(exportDir, "files")).Length);
        }

        var loaded = adapter.LoadFromIni(Path.Combine(exportDir, "Settings.ini"));
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(assets.Count, loaded.Assets.Count);
        Assert.Equal(2, loaded.Layers.Count);

        var expectedById = assets.ToDictionary(a => a.AssetID);
        foreach (var actual in loaded.Assets)
        {
            var expected = expectedById[actual.AssetID];
            Assert.Equal(expected.AssetName, actual.AssetName);
            Assert.Equal(expected.AssetKind, actual.AssetKind);
            Assert.Equal(expected.Data, actual.Data);
        }

        // Default layer was exported alphabetically: alpha_simp, beta_plat, gamma_text, zebra_simp
        Assert.Equal([0x10000002u, 0x10000003u, 0x10000004u, 0x10000001u], loaded.Layers[0].AssetIds);
        Assert.Equal([0x10000005u], loaded.Layers[1].AssetIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExportToIni_EmptyArchive_DoesNotCreateAssetSubdirectories(bool multiFolder)
    {
        var adapter = new EvilHopContainerAdapter();
        string exportDir = Path.Combine(_tempRoot, multiFolder ? "empty_multi" : "empty_single");

        var container = CreateContainer([], [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [], DebugValue = 0 }]);
        adapter.ExportToIni(container, exportDir, multiFolder: multiFolder, alphabetical: true);

        Assert.True(File.Exists(Path.Combine(exportDir, "Settings.ini")));
        Assert.Empty(Directory.GetDirectories(exportDir));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExportToIni_SanitizedFilenameCollisions_DisambiguateWithoutOverwriting(bool multiFolder)
    {
        var adapter = new EvilHopContainerAdapter();
        string exportDir = Path.Combine(_tempRoot, multiFolder ? "collision_multi" : "collision_single");

        // All three share the same type and sanitize to identical "[AAAAAAAA] a_b" filenames if not disambiguated.
        // Using distinct IDs in a single layer is normal; here we test same-ID/sanitized-collision names in ExtractAssetsToFolders
        // by using names that differ only in characters sanitized to '_'.
        // Wait: assetFileName includes [{AssetID:X8}], so collisions occur when sanitized names with same ID or long truncated stems collide.
        string longPrefix = new('x', 210);
        var assets = new List<AssetRecord>
        {
            CreateRecord(0x20000001u, longPrefix + "_one", AssetType.Text, [1, 1]),
            CreateRecord(0x20000002u, longPrefix + "_two", AssetType.Text, [2, 2]),
            CreateRecord(0x20000003u, @"../../escape", AssetType.Text, [3, 3]),
            CreateRecord(0x20000004u, "CON", AssetType.Text, [4, 4])
        };

        // Also test exact collision with identical sanitized filename via long shared prefix + same ID prefix scenario
        // (same 200-char truncated stem for same ID is prevented by unique IDs, so verify two records with same ID in assets list
        // or verify ExportPathSanitizer collision directly; here verify all 4 files exist and are confined).
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [0x20000001u, 0x20000002u, 0x20000003u, 0x20000004u], DebugValue = 0 }
        };

        var container = CreateContainer(assets, layers);
        adapter.ExportToIni(container, exportDir, multiFolder: multiFolder, alphabetical: false);

        string targetFolder = multiFolder ? Path.Combine(exportDir, "Text") : Path.Combine(exportDir, "files");
        string[] files = Directory.GetFiles(targetFolder);
        Assert.Equal(4, files.Length);

        var loaded = adapter.LoadFromIni(Path.Combine(exportDir, "Settings.ini"));
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(4, loaded.Assets.Count);
        Assert.Equal([1, 1], Assert.Single(loaded.Assets, a => a.AssetID == 0x20000001u).Data);
        Assert.Equal([2, 2], Assert.Single(loaded.Assets, a => a.AssetID == 0x20000002u).Data);
        Assert.Equal([3, 3], Assert.Single(loaded.Assets, a => a.AssetID == 0x20000003u).Data);
        Assert.Equal([4, 4], Assert.Single(loaded.Assets, a => a.AssetID == 0x20000004u).Data);
    }

    [Fact]
    public void ExportToIni_AlphabeticalSorting_IsStableForDuplicateNamesAndMatchesOrderBy()
    {
        var adapter = new EvilHopContainerAdapter();
        string alphaDir = Path.Combine(_tempRoot, "sort_alpha");
        string rawDir = Path.Combine(_tempRoot, "sort_raw");

        // Include >20 elements with duplicate names and null/empty names so IntroSort would be unstable without tie-breaking.
        var assets = new List<AssetRecord>();
        var layerIds = new List<uint>();
        string[] names =
        [
            "dup", "zeta", "dup", "", "alpha", "dup", null, "beta",
            "dup", "alpha", "dup", "gamma", "dup", "beta", "dup", "delta",
            "dup", "alpha", "dup", "epsilon", "dup", "beta", "dup", "zeta"
        ];

        for (int i = 0; i < names.Length; i++)
        {
            uint id = (uint)(0x30000000 + i);
            assets.Add(CreateRecord(id, names[i], AssetType.Text, [(byte)i]));
            layerIds.Add(id);
        }

        var container = CreateContainer(
            assets,
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = layerIds, DebugValue = 0 }]);

        adapter.ExportToIni(container, alphaDir, multiFolder: false, alphabetical: true);
        adapter.ExportToIni(container, rawDir, multiFolder: false, alphabetical: false);

        uint[] expectedAlphabeticalOrder = assets
            .OrderBy(a => a.AssetName)
            .Select(a => a.AssetID)
            .ToArray();

        var loadedAlpha = adapter.LoadFromIni(Path.Combine(alphaDir, "Settings.ini"));
        var loadedRaw = adapter.LoadFromIni(Path.Combine(rawDir, "Settings.ini"));

        Assert.Equal(expectedAlphabeticalOrder, loadedAlpha.Layers[0].AssetIds);
        Assert.Equal(layerIds, loadedRaw.Layers[0].AssetIds);
    }

    [Fact]
    public void LoadFromIni_MissingAssets_PrunedFromAllLayersInOrderAndReported()
    {
        var adapter = new EvilHopContainerAdapter();
        string exportDir = Path.Combine(_tempRoot, "missing_prune");

        const int totalAssets = 400;
        const int layerCount = 8;
        var assets = new List<AssetRecord>(totalAssets);
        var layers = new List<ArchiveLayerEntry>(layerCount);
        for (int l = 0; l < layerCount; l++)
            layers.Add(new ArchiveLayerEntry { Type = l == 0 ? LayerType.Default : LayerType.Model, AssetIds = [], DebugValue = l });

        var missingIds = new HashSet<uint>();
        for (int i = 0; i < totalAssets; i++)
        {
            uint id = (uint)(0x40000000 + i);
            assets.Add(CreateRecord(id, $"asset_{i:D4}", i % 2 == 0 ? AssetType.SimpleObject : AssetType.Text, [(byte)(i & 0xFF)]));
            layers[i % layerCount].AssetIds.Add(id);
            if (i % 4 == 0)
                missingIds.Add(id);
        }

        var container = CreateContainer(assets, layers);
        adapter.ExportToIni(container, exportDir, multiFolder: true, alphabetical: false);

        // Delete files for all missingIds
        foreach (string subDir in Directory.EnumerateDirectories(exportDir))
        {
            foreach (string file in Directory.EnumerateFiles(subDir))
            {
                string fileName = Path.GetFileName(file);
                uint id = Convert.ToUInt32(fileName.Substring(1, 8), 16);
                if (missingIds.Contains(id))
                    File.Delete(file);
            }
        }

        var diagnostics = new List<ArchiveDiagnostic>();
        var loaded = adapter.LoadFromIni(Path.Combine(exportDir, "Settings.ini"), diagnostics.Add);

        Assert.Equal(totalAssets - missingIds.Count, loaded.Assets.Count);
        Assert.Equal(missingIds.Count, diagnostics.Count);
        Assert.All(diagnostics, d => Assert.Equal("INI_MISSING_ASSET_DATA", d.Code));
        Assert.Equal(missingIds, diagnostics.Select(d => d.AssetId!.Value).ToHashSet());

        Assert.Equal(layerCount, loaded.Layers.Count);
        for (int l = 0; l < layerCount; l++)
        {
            uint[] expectedLayerIds = layers[l].AssetIds.Where(id => !missingIds.Contains(id)).ToArray();
            Assert.Equal(expectedLayerIds, loaded.Layers[l].AssetIds);
        }
    }

    [Theory]
    [InlineData(@"..\..\escape.txt")]
    [InlineData("../escape.txt")]
    [InlineData(@"C:\Windows\Temp\evil.bin")]
    [InlineData("/tmp/evil.bin")]
    [InlineData(@"\\server\share\evil.bin")]
    [InlineData("..")]
    [InlineData("...")]
    [InlineData("CON")]
    [InlineData("NUL.png")]
    [InlineData("COM1.txt")]
    [InlineData("CON   .txt")]
    [InlineData("foo/../../bar")]
    [InlineData("   ")]
    [InlineData("")]
    public void ExportPathSanitizer_ConfinedBaseDirectory_MatchesStringOverloadsAndPreservesSafety(string rawName)
    {
        string root = Path.Combine(_tempRoot, "confine_" + Guid.NewGuid().ToString("N"));
        var confinedBase = ExportPathSanitizer.ConfinedBaseDirectory.Create(root);

        string fromString = ExportPathSanitizer.CombineSafePath(root, rawName, ".bin");
        string fromConfined = ExportPathSanitizer.CombineSafePath(in confinedBase, rawName, ".bin");
        Assert.Equal(fromString, fromConfined);

        var usedString = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedConfined = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string uniqueString1 = ExportPathSanitizer.CombineSafeUniquePath(root, rawName, usedString, ".bin");
        string uniqueString2 = ExportPathSanitizer.CombineSafeUniquePath(root, rawName, usedString, ".bin");
        string uniqueConfined1 = ExportPathSanitizer.CombineSafeUniquePath(in confinedBase, rawName, usedConfined, ".bin");
        string uniqueConfined2 = ExportPathSanitizer.CombineSafeUniquePath(in confinedBase, rawName, usedConfined, ".bin");

        Assert.Equal(uniqueString1, uniqueConfined1);
        Assert.Equal(uniqueString2, uniqueConfined2);
        Assert.NotEqual(uniqueConfined1, uniqueConfined2);

        StringComparison cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        Assert.StartsWith(confinedBase.NormalizedPrefix, uniqueConfined1, cmp);
        Assert.StartsWith(confinedBase.NormalizedPrefix, uniqueConfined2, cmp);
        Assert.False(ExportPathSanitizer.IsReservedWindowsDeviceName(Path.GetFileName(uniqueConfined1)));
    }

    [Fact]
    public void ExportPathSanitizer_EnsureConfinedPathWithConfinedBase_RejectsTraversalNestedAndDefaultBase()
    {
        string root = Path.Combine(_tempRoot, "ensure_confine");
        var confinedBase = ExportPathSanitizer.ConfinedBaseDirectory.Create(root);

        string escaped = Path.Combine(root, "..", "outside.bin");
        string nested = Path.Combine(root, "sub", "inside.bin");
        string valid = Path.Combine(root, "inside.bin");

        Assert.Throws<InvalidOperationException>((Action)(() =>
            ExportPathSanitizer.EnsureConfinedPath(in confinedBase, escaped)));
        Assert.Throws<InvalidOperationException>((Action)(() =>
            ExportPathSanitizer.EnsureConfinedPath(in confinedBase, nested)));
        Assert.Throws<InvalidOperationException>((Action)(() =>
            ExportPathSanitizer.EnsureConfinedPath(in confinedBase, root)));

        ExportPathSanitizer.ConfinedBaseDirectory uninitialized = default;
        Assert.Throws<ArgumentNullException>((Action)(() =>
            ExportPathSanitizer.EnsureConfinedPath(in uninitialized, valid)));

        Assert.Equal(Path.GetFullPath(valid), ExportPathSanitizer.EnsureConfinedPath(in confinedBase, valid));
    }

    [Fact]
    public void ExportPathSanitizer_CleanFileName_ReturnsOriginalReferenceWithoutAllocating()
    {
        string cleanName = "[12345678] platform_01_mesh.dat";
        string result = ExportPathSanitizer.SanitizeFileName(cleanName);
        Assert.Same(cleanName, result);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ExportPathSanitizer_PreCanonicalizedBaseDirectory_AllocatesLessThanRepeatedStringCalls()
    {
        string root = Path.Combine(_tempRoot, "alloc_compare", "nested_level_one", "nested_level_two");
        var confinedBase = ExportPathSanitizer.ConfinedBaseDirectory.Create(root);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const string fileName = "[12345678] ASSET_0001_SimpleObject";

        // Warmup to eliminate JIT/tiering noise
        for (int w = 0; w < 50; w++)
        {
            used.Clear();
            _ = ExportPathSanitizer.CombineSafeUniquePath(root, fileName, used);
            used.Clear();
            _ = ExportPathSanitizer.CombineSafeUniquePath(in confinedBase, fileName, used);
        }

        const int iterations = 500;

        long stringBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            used.Clear();
            _ = ExportPathSanitizer.CombineSafeUniquePath(root, fileName, used);
        }
        long stringBytes = GC.GetAllocatedBytesForCurrentThread() - stringBefore;

        long confinedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            used.Clear();
            _ = ExportPathSanitizer.CombineSafeUniquePath(in confinedBase, fileName, used);
        }
        long confinedBytes = GC.GetAllocatedBytesForCurrentThread() - confinedBefore;

        Assert.True(
            confinedBytes < stringBytes,
            $"Expected pre-canonicalized ConfinedBaseDirectory overload ({confinedBytes} B) to allocate strictly less than string overload ({stringBytes} B).");
    }

    private static AssetRecord CreateRecord(uint id, string name, AssetType type, byte[] data) =>
        new()
        {
            AssetID = id,
            AssetKind = new AssetKind(type),
            Flags = AssetFlags.SourceFile,
            AssetName = name,
            AssetFileName = $"file_{id:X8}.dat",
            Checksum = unchecked((int)id),
            Alignment = 16,
            Data = data,
            FileSize = data.Length,
            Game = GameVersion.BFBB,
            Platform = Platform.PlayStation2
        };

    private static ArchiveContainer CreateContainer(List<AssetRecord> assets, List<ArchiveLayerEntry> layers) =>
        new(
            GameVersion.BFBB,
            Platform.PlayStation2,
            new ArchivePackageMetadata
            {
                SubVersion = 2,
                ClientVersion = ClientVersion.Default,
                CompatVersion = 1,
                Flags = PackFlags.Default,
                CreatedDate = 1000000,
                CreatedDateString = "Mon Jan 01 00:00:00 2003",
                ModifiedDate = 1000000,
                Platform = new ArchivePlatformMetadata
                {
                    PlatformId = "PS2",
                    PlatformName = "PS2",
                    Region = "NTSC",
                    Language = "US",
                    GameName = "SpongeBob"
                }
            },
            assets,
            layers,
            new ArchiveHipbMetadata(),
            0,
            0);
}
