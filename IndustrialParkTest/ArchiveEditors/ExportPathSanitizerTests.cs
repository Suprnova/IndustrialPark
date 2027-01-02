using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using RenderWareFile;
using SharpDX;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.ArchiveEditors;

public class ExportPathSanitizerTests
{
    [Theory]
    [InlineData(@"..\..\escape.txt")]
    [InlineData("../escape.txt")]
    [InlineData(@"C:\Windows\Temp\evil.bin")]
    [InlineData("/tmp/evil.bin")]
    [InlineData(@"\\server\share\evil.bin")]
    [InlineData("..")]
    [InlineData("...")]
    [InlineData("CON")]
    [InlineData("PRN")]
    [InlineData("AUX")]
    [InlineData("NUL")]
    [InlineData("COM1")]
    [InlineData("COM9")]
    [InlineData("LPT1")]
    [InlineData("LPT9")]
    [InlineData("com1.txt")]
    [InlineData("nul.png")]
    [InlineData("CON   .txt")]
    [InlineData("foo/../../bar")]
    [InlineData("   ")]
    [InlineData("")]
    public void CombineSafePath_ConfinesCraftedNamesInsideRoot(string rawName)
    {
        string root = Path.Combine(Path.GetTempPath(), "ip-export-test-" + Guid.NewGuid().ToString("N"));
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        string result = ExportPathSanitizer.CombineSafePath(root, rawName, ".png");
        string fullResult = Path.GetFullPath(result);
        string fileName = Path.GetFileName(fullResult);

        Assert.StartsWith(fullRoot, fullResult, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("..", fileName, StringComparison.Ordinal);
        Assert.DoesNotContain('/', fileName);
        Assert.DoesNotContain('\\', fileName);
        Assert.DoesNotContain(':', fileName);
        Assert.EndsWith(".png", fullResult, StringComparison.OrdinalIgnoreCase);
        Assert.False(ExportPathSanitizer.IsReservedWindowsDeviceName(fileName));
    }

    [Fact]
    public void SanitizeFileName_ReplacesControlCharsAndInvalidChars_AndStripsEdgeSpacesAndDots()
    {
        string raw = "  ..hello\0\r\n\t/world\\a:b*c?d<e>f|g\"h..  ";
        string sanitized = ExportPathSanitizer.SanitizeFileName(raw);

        Assert.False(string.IsNullOrWhiteSpace(sanitized));
        Assert.DoesNotContain("..", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain('\0', sanitized);
        Assert.DoesNotContain('\r', sanitized);
        Assert.DoesNotContain('\n', sanitized);
        Assert.DoesNotContain('\t', sanitized);
        Assert.DoesNotContain('/', sanitized);
        Assert.DoesNotContain('\\', sanitized);
        Assert.DoesNotContain(':', sanitized);
        Assert.DoesNotContain('*', sanitized);
        Assert.DoesNotContain('?', sanitized);
        Assert.DoesNotContain('<', sanitized);
        Assert.DoesNotContain('>', sanitized);
        Assert.DoesNotContain('|', sanitized);
        Assert.DoesNotContain('"', sanitized);
        Assert.False(sanitized.StartsWith(' ') || sanitized.StartsWith('.'));
        Assert.False(sanitized.EndsWith(' ') || sanitized.EndsWith('.'));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("...")]
    [InlineData(" . . . ")]
    public void SanitizeFileName_EmptyOrDotsOnly_UsesFallback(string raw)
    {
        Assert.Equal(ExportPathSanitizer.DefaultFallbackName, ExportPathSanitizer.SanitizeFileName(raw));
        Assert.Equal(string.Empty, ExportPathSanitizer.SanitizeFileName(raw, fallbackName: string.Empty));
    }

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("con", "_con")]
    [InlineData("NUL", "_NUL")]
    [InlineData("COM1.txt", "_COM1.txt")]
    [InlineData("lpt9.wav", "_lpt9.wav")]
    [InlineData("AUX.foo.bar", "_AUX.foo.bar")]
    public void SanitizeFileName_ReservedWindowsDeviceNames_ArePrefixedSafely(string raw, string expected)
    {
        string sanitized = ExportPathSanitizer.SanitizeFileName(raw);
        Assert.Equal(expected, sanitized);
        Assert.False(ExportPathSanitizer.IsReservedWindowsDeviceName(sanitized));
    }

    [Fact]
    public void SanitizeFileNameWithExtension_EnforcesLengthLimitWhilePreservingExtension()
    {
        string veryLong = new('a', 300);
        string result = ExportPathSanitizer.SanitizeFileNameWithExtension(veryLong, ".png", maxLength: 64);

        Assert.True(result.Length <= 64);
        Assert.EndsWith(".png", result, StringComparison.Ordinal);
    }

    [Fact]
    public void SanitizeFileNameWithExtension_RejectsTraversalOrSeparatorsInExtension()
    {
        Assert.Throws<ArgumentException>((Action)(() =>
            ExportPathSanitizer.SanitizeFileNameWithExtension("asset", "../evil")));
        Assert.Throws<ArgumentException>((Action)(() =>
            ExportPathSanitizer.SanitizeFileNameWithExtension("asset", @"\evil")));
        Assert.Throws<ArgumentException>((Action)(() =>
            ExportPathSanitizer.SanitizeFileNameWithExtension("asset", "..png")));
    }

    [Fact]
    public void EnsureConfinedPath_ThrowsWhenCandidateEscapesBaseDirectory()
    {
        string root = Path.Combine(Path.GetTempPath(), "ip-confine-" + Guid.NewGuid().ToString("N"));
        string escaped = Path.Combine(root, "..", "outside.bin");
        string nested = Path.Combine(root, "sub", "inside.bin");

        Assert.Throws<InvalidOperationException>((Action)(() =>
            ExportPathSanitizer.EnsureConfinedPath(root, escaped)));
        Assert.Throws<InvalidOperationException>((Action)(() =>
            ExportPathSanitizer.EnsureConfinedPath(root, nested)));
        Assert.Throws<InvalidOperationException>((Action)(() =>
            ExportPathSanitizer.EnsureConfinedPath(root, root)));
    }

    [Fact]
    public void CombineSafeUniquePath_DisambiguatesSanitizedCollisionsInsideRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "ip-unique-" + Guid.NewGuid().ToString("N"));
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string first = ExportPathSanitizer.CombineSafeUniquePath(root, "a/b", used, ".wav");
        string second = ExportPathSanitizer.CombineSafeUniquePath(root, @"a\b", used, ".wav");
        string third = ExportPathSanitizer.CombineSafeUniquePath(root, "a:b", used, ".wav");

        Assert.StartsWith(fullRoot, first, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(fullRoot, second, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(fullRoot, third, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("a_b.wav", Path.GetFileName(first));
        Assert.Equal("a_b_1.wav", Path.GetFileName(second));
        Assert.Equal("a_b_2.wav", Path.GetFileName(third));
    }

    [Fact]
    public void ArchiveEditorMenuStateCoordinator_SanitizesCraftedAssetAndSoundExportNames()
    {
        string rawAsset = ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName(@"..\..\pwn.bin", "");
        Assert.DoesNotContain("..", rawAsset, StringComparison.Ordinal);
        Assert.DoesNotContain('\\', rawAsset);
        Assert.DoesNotContain('/', rawAsset);

        string anmAsset = ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName("WALK", @"..\..\evil.anm");
        Assert.DoesNotContain("..", anmAsset, StringComparison.Ordinal);
        Assert.DoesNotContain('\\', anmAsset);
        Assert.EndsWith(".anm", anmAsset, StringComparison.OrdinalIgnoreCase);

        string reservedSound = ArchiveEditorMenuStateCoordinator.ResolveRawSoundExportFileName("CON", Platform.Xbox, GameVersion.BFBB);
        Assert.Equal("_CON.WAV", reservedSound);

        string traversalSound = ArchiveEditorMenuStateCoordinator.ResolveRawSoundExportFileName("../evil/sound", Platform.GameCube, GameVersion.BFBB);
        Assert.DoesNotContain("..", traversalSound, StringComparison.Ordinal);
        Assert.DoesNotContain('/', traversalSound);
        Assert.EndsWith(".DSP", traversalSound, StringComparison.Ordinal);

        string traversalSoundWithExt = ArchiveEditorMenuStateCoordinator.ResolveRawSoundExportFileName(@"..\..\evil.dsp", Platform.GameCube, GameVersion.BFBB);
        Assert.DoesNotContain("..", traversalSoundWithExt, StringComparison.Ordinal);
        Assert.DoesNotContain('\\', traversalSoundWithExt);
        Assert.EndsWith(".dsp", traversalSoundWithExt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExportRawAssetReferences_ConfinesCraftedFileNamesAndAvoidsCollisions()
    {
        string root = Path.Combine(Path.GetTempPath(), "ip-raw-export-" + Guid.NewGuid().ToString("N"));
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        using var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false);
        var items = new[]
        {
            new ArchiveRawAssetExportCoordinator.RawAssetExportReferenceItem(
                AssetHost.FromLegacy(new AssetGeneric("a", AssetType.Texture, [1]) { assetID = 1 }, Platform.GameCube),
                @"..\..\escape.bin"),
            new ArchiveRawAssetExportCoordinator.RawAssetExportReferenceItem(
                AssetHost.FromLegacy(new AssetGeneric("b", AssetType.Texture, [2]) { assetID = 2 }, Platform.GameCube),
                "../escape.bin"),
            new ArchiveRawAssetExportCoordinator.RawAssetExportReferenceItem(
                AssetHost.FromLegacy(new AssetGeneric("c", AssetType.Texture, [3]) { assetID = 3 }, Platform.GameCube),
                "CON"),
            new ArchiveRawAssetExportCoordinator.RawAssetExportReferenceItem(
                AssetHost.FromLegacy(new AssetGeneric("d", AssetType.Texture, [4]) { assetID = 4 }, Platform.GameCube),
                "/tmp/evil")
        };

        var writtenPaths = new List<string>();
        var errors = ArchiveRawAssetExportCoordinator.ExportRawAssetReferences(
            items,
            new ArchiveRawAssetExportCoordinator.RawAssetExportOptions(
                archive.Game,
                archive.Platform,
                root,
                new FakeRawAssetExportWriter((path, _) => writtenPaths.Add(path))),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(errors);
        Assert.Equal(4, writtenPaths.Count);
        Assert.Equal(4, writtenPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (string path in writtenPaths)
        {
            Assert.StartsWith(fullRoot, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("..", Path.GetFileName(path), StringComparison.Ordinal);
            Assert.False(ExportPathSanitizer.IsReservedWindowsDeviceName(Path.GetFileName(path)));
        }
    }

    [Fact]
    public async Task ExportAllSoundsWavAndRaw_ConfineCraftedSoundNamesInsideOutputFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "ip-sound-export-" + Guid.NewGuid().ToString("N"));
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, DateTime.UtcNow, "", true, false);
        try
        {
            var sound1 = new AssetSound(@"..\..\escape_a", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag("SND1"));
            var sound2 = new AssetSound("../escape_a", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag("SND2"));
            var sound3 = new AssetSound("CON", AssetType.StreamingSound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag("SND3"));
            archive.ImportSoundHosts([sound1, sound2, sound3], true);

            using var host = new AsyncProgressOperationHost();
            var guard = ArchiveMediaTransferTestSupport.CreateGuard(host, () => archive);
            var editorHost = new FakeArchiveMediaEditorHost();

            var wavPaths = new List<string>();
            var rawPaths = new List<string>();
            var coordinator = new ArchiveSoundTransferCoordinator(
                guard,
                editorHost,
                new FakeSoundTransferBackend
                {
                    ExportSoundToWavFunc = (_, path, _, _) =>
                    {
                        wavPaths.Add(path);
                        return Task.CompletedTask;
                    },
                    WriteRawSoundBytesAction = (path, _) => rawPaths.Add(path)
                });

            bool wavOk = await coordinator.ExportAllSoundsWavAsync(
                selectOutputFolder: _ => (true, root),
                confirmVgmstream: (_, _) => true);

            Assert.True(wavOk);
            Assert.Empty(editorHost.Errors);
            Assert.Empty(editorHost.Warnings);
            Assert.Equal(3, wavPaths.Count);
            Assert.Equal(3, wavPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            foreach (string path in wavPaths)
            {
                Assert.StartsWith(fullRoot, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
                Assert.EndsWith(".wav", path, StringComparison.OrdinalIgnoreCase);
                Assert.False(ExportPathSanitizer.IsReservedWindowsDeviceName(Path.GetFileName(path)));
            }

            bool rawOk = await coordinator.ExportAllSoundsRawAsync(
                selectOutputFolder: _ => (true, root));

            Assert.True(rawOk);
            Assert.Empty(editorHost.Errors);
            Assert.Empty(editorHost.Warnings);
            Assert.Equal(3, rawPaths.Count);
            Assert.Equal(3, rawPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            foreach (string path in rawPaths)
            {
                Assert.StartsWith(fullRoot, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
                Assert.EndsWith(".VAG", path, StringComparison.OrdinalIgnoreCase);
                Assert.False(ExportPathSanitizer.IsReservedWindowsDeviceName(Path.GetFileName(path)));
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    private static byte[] BuildSyntheticPs2Vag(string trackName)
    {
        byte[] body = new byte[64];
        byte[] header = new byte[0x30];
        header[0] = (byte)'V';
        header[1] = (byte)'A';
        header[2] = (byte)'G';
        header[3] = (byte)'p';
        header[7] = 3;
        header[15] = (byte)body.Length;
        header[18] = 0x56;
        header[19] = 0x22;
        byte[] nameBytes = System.Text.Encoding.ASCII.GetBytes(trackName.PadRight(16, '\0'));
        Buffer.BlockCopy(nameBytes, 0, header, 32, 16);
        return [.. header, .. body];
    }

    [Fact]
    public void SceneExportService_ExportScene_ConfinesCraftedAssetNamesInsideFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "ip-scene-export-" + Guid.NewGuid().ToString("N"));
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        var payload = new SceneExportModelPayload([1, 2, 3], []);
        var snapshot = new SceneExportSnapshot(
            items:
            [
                new SceneExportItem(@"..\..\evil_model", "evil1", payload, Matrix.Identity),
                new SceneExportItem("../evil_model", "evil2", payload, Matrix.Identity),
                new SceneExportItem("CON", "evil3", payload, Matrix.Identity)
            ],
            failedAssets: [],
            skippedAssets: [],
            warnings: []);

        var exportedPaths = new List<string>();
        SceneExportResult result = SceneExportService.ExportScene(
            snapshot,
            root,
            format: null,
            textureExtension: ".png",
            progress: null,
            cancellationToken: TestContext.Current.CancellationToken,
            exportModel: (path, _, _) => exportedPaths.Add(path),
            readRenderWareFile: _ => []);

        Assert.Empty(result.FailedAssets);
        Assert.Equal(3, exportedPaths.Count);
        Assert.Equal(3, exportedPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (string path in exportedPaths)
        {
            Assert.StartsWith(fullRoot, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("..", Path.GetFileName(path), StringComparison.Ordinal);
            Assert.False(ExportPathSanitizer.IsReservedWindowsDeviceName(Path.GetFileName(path)));
        }
    }

    [Fact]
    public void AssetCSN_WriteExtractionSnapshot_ConfinesCraftedNamesInsideFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "ip-csn-export-" + Guid.NewGuid().ToString("N"));
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);

        try
        {
            var snapshot = new CutsceneExtractionSnapshot(
            [
                new CutsceneExtractionEntry(@"[Model] ..\..\escape", [1, 2, 3]),
                new CutsceneExtractionEntry("[Sound] /etc/passwd", [4, 5, 6]),
                new CutsceneExtractionEntry("CON", [7, 8, 9])
            ]);

            AssetCSN.WriteExtractionSnapshot(snapshot, root, TestContext.Current.CancellationToken);

            string[] files = Directory.GetFiles(root);
            Assert.Equal(3, files.Length);
            foreach (string file in files)
            {
                string fullFile = Path.GetFullPath(file);
                Assert.StartsWith(fullRoot, fullFile, StringComparison.OrdinalIgnoreCase);
                Assert.EndsWith("_0", fullFile, StringComparison.Ordinal);
                Assert.DoesNotContain("..", Path.GetFileName(fullFile), StringComparison.Ordinal);
                Assert.False(ExportPathSanitizer.IsReservedWindowsDeviceName(Path.GetFileName(fullFile)));
            }
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(@"[PLAT] \..\..\canary_traversal")]
    [InlineData("[TEXT] ../../canary_traversal")]
    [InlineData("[PLAT] CON")]
    [InlineData("   ")]
    [InlineData("")]
    public void CombineSafePath_DebugBuildDumpSuffixes_ConfinesPathsAndPreservesSuffixes(string rawAssetName)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ip-build-test-out-" + Guid.NewGuid().ToString("N"));
        string fullFolder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullFolderPrefix = fullFolder + Path.DirectorySeparatorChar;

        foreach (string suffix in new[] { " correct", " incorct" })
        {
            string result = ExportPathSanitizer.CombineSafePath(folder, rawAssetName, suffix);
            string fullResult = Path.GetFullPath(result);
            string fileName = Path.GetFileName(fullResult);

            Assert.StartsWith(fullFolderPrefix, fullResult, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(fullFolder, Path.GetDirectoryName(fullResult), StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain("..", fileName, StringComparison.Ordinal);
            Assert.DoesNotContain('/', fileName);
            Assert.DoesNotContain('\\', fileName);
            Assert.DoesNotContain(':', fileName);
            Assert.EndsWith(suffix, fileName, StringComparison.Ordinal);
            Assert.True(fileName.Length <= ExportPathSanitizer.DefaultMaxFileNameLength);
            Assert.False(ExportPathSanitizer.IsReservedWindowsDeviceName(fileName));
        }
    }

    [Fact]
    public void CombineSafePath_DebugBuildDumpSuffixes_TruncatesOverlongNamesWhilePreservingSuffixes()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ip-build-test-out-long-" + Guid.NewGuid().ToString("N"));
        string fullFolder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string overlongAssetName = "[PLAT] " + new string('a', 300);

        foreach (string suffix in new[] { " correct", " incorct" })
        {
            string result = ExportPathSanitizer.CombineSafePath(folder, overlongAssetName, suffix);
            string fullResult = Path.GetFullPath(result);
            string fileName = Path.GetFileName(fullResult);

            Assert.Equal(fullFolder, Path.GetDirectoryName(fullResult), StringComparer.OrdinalIgnoreCase);
            Assert.EndsWith(suffix, fileName, StringComparison.Ordinal);
            Assert.True(fileName.Length <= ExportPathSanitizer.DefaultMaxFileNameLength);
        }
    }

#if DEBUG
    [Fact]
    public void AssetService_ConvertRecordToAsset_ConfinesDebugBuildDumpPathsInsideBuildTestOut()
    {
        string canaryToken = "canary_traversal_" + Guid.NewGuid().ToString("N");
        string traversalAssetName = $@"\..\..\{canaryToken}";

        // Valid AssetSIMP payload with trailing padding bytes so re-serialization mismatches.
        var simp = new DynaEnemyIN2Rat(traversalAssetName, SharpDX.Vector3.Zero);
        simp.SetGame(GameVersion.BFBB);
        byte[] expectedBuiltData = AssetService.BuildAssetRecord(simp, Platform.PlayStation2).Data;
        byte[] mismatchedCounterData = [.. expectedBuiltData, 0xFF, 0xFF];
        var record = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash(traversalAssetName),
            AssetType = AssetType.SimpleObject,
            AssetName = traversalAssetName,
            Data = mismatchedCounterData,
            Game = GameVersion.BFBB,
            Platform = Platform.PlayStation2,
            FileSize = mismatchedCounterData.Length
        };

        string assemblyDir = Path.GetDirectoryName(typeof(AssetService).Assembly.Location);
        if (string.IsNullOrEmpty(assemblyDir))
            assemblyDir = AppContext.BaseDirectory;
        string buildTestOutDir = Path.Combine(assemblyDir, "build_test_out");
        string fullBuildTestOutDir = Path.GetFullPath(buildTestOutDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string formattedName = $"[{record.AssetType}] {record.AssetName}";
        string expectedCorrectPath = ExportPathSanitizer.CombineSafePath(buildTestOutDir, formattedName, " correct");
        string expectedIncorrectPath = ExportPathSanitizer.CombineSafePath(buildTestOutDir, formattedName, " incorct");
        string escapedCorrectPath = Path.GetFullPath(Path.Combine(buildTestOutDir, formattedName + " correct"));
        string escapedIncorrectPath = Path.GetFullPath(Path.Combine(buildTestOutDir, formattedName + " incorct"));

        try
        {
            Asset result = AssetService.ConvertRecordToAsset(record, testBuild: true, out AssetError error);

            Assert.Equal(ErrorReason.CannotBuild, error.reason);
            Assert.IsType<AssetGeneric>(result);
            Assert.Equal(fullBuildTestOutDir, Path.GetDirectoryName(Path.GetFullPath(expectedCorrectPath)), StringComparer.OrdinalIgnoreCase);
            Assert.Equal(fullBuildTestOutDir, Path.GetDirectoryName(Path.GetFullPath(expectedIncorrectPath)), StringComparer.OrdinalIgnoreCase);
            Assert.True(File.Exists(expectedCorrectPath));
            Assert.True(File.Exists(expectedIncorrectPath));
            Assert.False(File.Exists(escapedCorrectPath));
            Assert.False(File.Exists(escapedIncorrectPath));
            Assert.Equal(mismatchedCounterData, File.ReadAllBytes(expectedCorrectPath));
            Assert.Equal(expectedBuiltData, File.ReadAllBytes(expectedIncorrectPath));
        }
        finally
        {
            if (File.Exists(expectedCorrectPath))
                File.Delete(expectedCorrectPath);
            if (File.Exists(expectedIncorrectPath))
                File.Delete(expectedIncorrectPath);
            if (File.Exists(escapedCorrectPath))
                File.Delete(escapedCorrectPath);
            if (File.Exists(escapedIncorrectPath))
                File.Delete(escapedIncorrectPath);
        }
    }
#endif

    private sealed class NoopDisposable : IDisposable
    {
        public void Dispose() { }
    }
}
