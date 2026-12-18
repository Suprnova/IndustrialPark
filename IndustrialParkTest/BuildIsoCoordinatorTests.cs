using IndustrialPark;
using IndustrialPark.Async;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

public class BuildIsoCoordinatorTests
{
    [Fact]
    public void PrepareRequest_FromTreeNodes_ResolvesSingleRootWithoutParentTraversal()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string loadedGameDir = Path.Combine(tempRoot, "LoadedGameDir");
            string subDir = Path.Combine(loadedGameDir, "levels");
            string filePath = Path.Combine(subDir, "hb01.hip");
            string outputIso = Path.Combine(tempRoot, "out.iso");

            var rootNode = new TreeNode("LoadedGameDir") { Tag = string.Empty, Checked = true };
            var subNode = new TreeNode("levels") { Tag = "levels", Checked = true };
            var fileNode = new TreeNode("hb01.hip") { Tag = Path.Combine("levels", "hb01.hip"), Checked = true };
            subNode.Nodes.Add(fileNode);
            rootNode.Nodes.Add(subNode);

            // Simulate user editing gameDirBox.Text to a different directory without refreshing:
            // PrepareRequest receives only the loaded currentDirectory root, never gameDirBox.Text.
            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(
                loadedGameDir,
                outputIso,
                [rootNode, subNode, fileNode]);

            Assert.Equal(Path.GetFullPath(loadedGameDir), request.RootDirectory);
            Assert.Equal(Path.GetFullPath(outputIso), request.OutputPath);
            Assert.Equal("LoadedGameDir", request.VolumeIdentifier);
            Assert.Equal(2, request.Entries.Count);

            Assert.Equal(Path.GetFullPath(subDir), request.Entries[0].FullPath);
            Assert.Equal("levels", request.Entries[0].RelativePath);

            Assert.Equal(Path.GetFullPath(filePath), request.Entries[1].FullPath);
            Assert.Equal(Path.Combine("levels", "hb01.hip"), request.Entries[1].RelativePath);

            Assert.All(request.Entries, entry =>
                Assert.DoesNotContain("..", entry.RelativePath, StringComparison.Ordinal));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void PrepareRequest_FromRelativeKeys_SkipsRootAndEscapingPaths()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "GameRoot");
            string outputIso = Path.Combine(tempRoot, "game.iso");

            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(
                gameDir,
                outputIso,
                [
                    string.Empty,
                    ".",
                    Path.Combine("..", "escape.bin"),
                    Path.Combine("sub", "SYSTEM.CNF"),
                    "SLUS_206.17",
                ]);

            Assert.Equal(2, request.Entries.Count);
            Assert.Equal(Path.Combine("sub", "SYSTEM.CNF"), request.Entries[0].RelativePath);
            Assert.Equal("SLUS_206.17", request.Entries[1].RelativePath);
            Assert.All(request.Entries, entry =>
                Assert.DoesNotContain("..", entry.RelativePath, StringComparison.Ordinal));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task BuildAsync_StagesToTempFileInTargetDirectory_AtomicallyReplacesOutput_AndReportsStagedProgress()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "Game");
            string subDir = Path.Combine(gameDir, "sub");
            Directory.CreateDirectory(subDir);
            string filePath = Path.Combine(subDir, "data.bin");
            await File.WriteAllBytesAsync(filePath, [1, 2, 3, 4], TestContext.Current.CancellationToken);

            string outputIso = Path.Combine(tempRoot, "final.iso");
            await File.WriteAllTextAsync(outputIso, "OLD_ISO", TestContext.Current.CancellationToken);

            var fakeHost = new FakeProgressHost();
            var fakeDialogFactory = new FakeProgressDialogFactory();
            using var progressCoordinator = new AsyncProgressCoordinator(
                host: fakeHost,
                dialogFactory: fakeDialogFactory,
                sharedRunner: new AsyncOperationRunner(progressThrottleInterval: TimeSpan.Zero));

            string capturedBuildTarget = null;
            var addedDirs = new List<string>();
            var addedFiles = new List<(string Relative, string Source)>();
            var progressReports = new ConcurrentQueue<OperationProgress>();

            using var coordinator = new BuildIsoCoordinator(
                progressCoordinator,
                builderFactory: () => new FakeUdfIsoBuilder(
                    onAddDirectory: dir => addedDirs.Add(dir),
                    onAddFile: (rel, src) => addedFiles.Add((rel, src)),
                    onBuild: path =>
                    {
                        capturedBuildTarget = path;
                        File.WriteAllText(path, "NEW_ISO_CONTENT");
                    }),
                activeOutputRegistry: new ActiveIsoOutputRegistry());

            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(
                gameDir,
                outputIso,
                ["sub", Path.Combine("sub", "data.bin")]);

            BuildIsoResult result = await coordinator.BuildAsync(
                request,
                onProgress: p => progressReports.Enqueue(p),
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BuildIsoOutcome.Succeeded, result.Outcome);
            Assert.True(result.Succeeded);
            Assert.Null(result.Error);

            // Temp staging path must be in the same directory as outputIso and distinct from outputIso.
            Assert.NotNull(capturedBuildTarget);
            Assert.NotEqual(Path.GetFullPath(outputIso), Path.GetFullPath(capturedBuildTarget));
            Assert.Equal(Path.GetDirectoryName(Path.GetFullPath(outputIso)), Path.GetDirectoryName(capturedBuildTarget));
            Assert.False(File.Exists(capturedBuildTarget));

            // Final output must be atomically replaced with the staged file content.
            Assert.Equal("NEW_ISO_CONTENT", await File.ReadAllTextAsync(outputIso, TestContext.Current.CancellationToken));

            // Entries added properly.
            Assert.Single(addedDirs, "sub");
            Assert.Single(addedFiles, f => f.Relative == Path.Combine("sub", "data.bin") && f.Source == Path.GetFullPath(filePath));

            // Progress reports must be staged and include final completion.
            OperationProgress[] reports = progressReports.ToArray();
            Assert.Contains(reports, r => r.Status.Contains("Preparing", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(reports, r => r.Status.Contains("Writing ISO", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(reports, r => r.Status.Contains("Finalizing", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(reports, r => r.Status.Contains("ISO successfully built", StringComparison.OrdinalIgnoreCase));

            // Host controls disabled during build and re-enabled afterwards.
            Assert.Equal([false, true], fakeHost.EnabledTransitions);
            Assert.Single(fakeDialogFactory.CreatedDialogs);
            Assert.True(fakeDialogFactory.CreatedDialogs[0].WasShown);
            Assert.True(fakeDialogFactory.CreatedDialogs[0].WasClosed);
            Assert.False(coordinator.IsBuilding);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task BuildAsync_CanceledBetweenFileAdditions_SkipsBuild_PreservesExistingOutput_AndReEnablesHost()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "Game");
            Directory.CreateDirectory(gameDir);
            string file1 = Path.Combine(gameDir, "a.bin");
            string file2 = Path.Combine(gameDir, "b.bin");
            await File.WriteAllBytesAsync(file1, [1], TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(file2, [2], TestContext.Current.CancellationToken);

            string outputIso = Path.Combine(tempRoot, "existing.iso");
            await File.WriteAllTextAsync(outputIso, "KEEP_ME", TestContext.Current.CancellationToken);

            var fakeHost = new FakeProgressHost();
            using var progressCoordinator = new AsyncProgressCoordinator(host: fakeHost);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

            bool buildInvoked = false;
            int filesAdded = 0;

            using var coordinator = new BuildIsoCoordinator(
                progressCoordinator,
                builderFactory: () => new FakeUdfIsoBuilder(
                    onAddFile: (_, _) =>
                    {
                        filesAdded++;
                        cts.Cancel();
                    },
                    onBuild: _ => buildInvoked = true),
                activeOutputRegistry: new ActiveIsoOutputRegistry());

            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(gameDir, outputIso, ["a.bin", "b.bin"]);
            BuildIsoResult result = await coordinator.BuildAsync(request, cancellationToken: cts.Token);

            Assert.Equal(BuildIsoOutcome.Canceled, result.Outcome);
            Assert.False(result.Succeeded);
            Assert.Equal(1, filesAdded);
            Assert.False(buildInvoked);
            Assert.Equal("KEEP_ME", await File.ReadAllTextAsync(outputIso, TestContext.Current.CancellationToken));
            Assert.Empty(Directory.GetFiles(tempRoot, "*.tmp"));
            Assert.Equal([false, true], fakeHost.EnabledTransitions);
            Assert.False(coordinator.IsBuilding);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task BuildAsync_CanceledDuringSynchronousBuildWrite_DeletesTempFile_AndPreservesExistingOutput()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "Game");
            Directory.CreateDirectory(gameDir);
            await File.WriteAllBytesAsync(Path.Combine(gameDir, "a.bin"), [1], TestContext.Current.CancellationToken);

            string outputIso = Path.Combine(tempRoot, "existing.iso");
            await File.WriteAllTextAsync(outputIso, "ORIGINAL_GOOD_ISO", TestContext.Current.CancellationToken);

            var registry = new ActiveIsoOutputRegistry();
            using var progressCoordinator = new AsyncProgressCoordinator();
            string stagedTempPath = null;

            using var coordinator = new BuildIsoCoordinator(
                progressCoordinator,
                builderFactory: () => new FakeUdfIsoBuilder(
                    onBuild: path =>
                    {
                        stagedTempPath = path;
                        File.WriteAllText(path, "PARTIAL_CANCELED_DATA");
                        progressCoordinator.Cancel();
                    }),
                activeOutputRegistry: registry);

            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(gameDir, outputIso, ["a.bin"]);
            BuildIsoResult result = await coordinator.BuildAsync(request, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BuildIsoOutcome.Canceled, result.Outcome);
            Assert.NotNull(stagedTempPath);
            Assert.False(File.Exists(stagedTempPath));
            Assert.Equal("ORIGINAL_GOOD_ISO", await File.ReadAllTextAsync(outputIso, TestContext.Current.CancellationToken));
            Assert.False(registry.IsActive(outputIso));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task BuildAsync_OnBuildException_DeletesTempFile_PreservesExistingOutput_AndReleasesRegistry()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "Game");
            Directory.CreateDirectory(gameDir);
            await File.WriteAllBytesAsync(Path.Combine(gameDir, "a.bin"), [1], TestContext.Current.CancellationToken);

            string outputIso = Path.Combine(tempRoot, "existing.iso");
            await File.WriteAllTextAsync(outputIso, "ORIGINAL_GOOD_ISO", TestContext.Current.CancellationToken);

            var fakeHost = new FakeProgressHost();
            var registry = new ActiveIsoOutputRegistry();
            using var progressCoordinator = new AsyncProgressCoordinator(host: fakeHost);
            string stagedTempPath = null;

            using var coordinator = new BuildIsoCoordinator(
                progressCoordinator,
                builderFactory: () => new FakeUdfIsoBuilder(
                    onBuild: path =>
                    {
                        stagedTempPath = path;
                        File.WriteAllText(path, "CORRUPT_PARTIAL");
                        throw new IOException("Simulated disk full");
                    }),
                activeOutputRegistry: registry);

            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(gameDir, outputIso, ["a.bin"]);
            BuildIsoResult result = await coordinator.BuildAsync(request, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BuildIsoOutcome.Failed, result.Outcome);
            Assert.IsType<IOException>(result.Error);
            Assert.NotNull(stagedTempPath);
            Assert.False(File.Exists(stagedTempPath));
            Assert.Equal("ORIGINAL_GOOD_ISO", await File.ReadAllTextAsync(outputIso, TestContext.Current.CancellationToken));
            Assert.Equal([false, true], fakeHost.EnabledTransitions);
            Assert.False(registry.IsActive(outputIso));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task BuildAsync_BlocksConcurrentBuildTargetingSameOutputPath_UntilFirstCompletes()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "Game");
            Directory.CreateDirectory(gameDir);
            await File.WriteAllBytesAsync(Path.Combine(gameDir, "a.bin"), [1], TestContext.Current.CancellationToken);

            string outputIso = Path.Combine(tempRoot, "shared.iso");
            var registry = new ActiveIsoOutputRegistry();

            using var buildStarted = new ManualResetEventSlim(false);
            using var releaseBuild = new ManualResetEventSlim(false);

            using var coordinator1 = new BuildIsoCoordinator(
                builderFactory: () => new FakeUdfIsoBuilder(
                    onBuild: path =>
                    {
                        buildStarted.Set();
                        releaseBuild.Wait(TestContext.Current.CancellationToken);
                        File.WriteAllText(path, "FIRST_BUILD");
                    }),
                activeOutputRegistry: registry);

            using var coordinator2 = new BuildIsoCoordinator(
                builderFactory: () => new FakeUdfIsoBuilder(
                    onBuild: path => File.WriteAllText(path, "SECOND_BUILD")),
                activeOutputRegistry: registry);

            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(gameDir, outputIso, ["a.bin"]);

            Task<BuildIsoResult> firstBuildTask = coordinator1.BuildAsync(request, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(buildStarted.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.True(coordinator1.IsBuilding);
            Assert.True(registry.IsActive(outputIso));

            // Second coordinator targeting the same output path must be blocked immediately.
            BuildIsoResult blockedResult = await coordinator2.BuildAsync(request, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BuildIsoOutcome.OutputPathInUse, blockedResult.Outcome);

            releaseBuild.Set();
            BuildIsoResult firstResult = await firstBuildTask;
            Assert.Equal(BuildIsoOutcome.Succeeded, firstResult.Outcome);
            Assert.False(registry.IsActive(outputIso));

            // Once first build completes, a subsequent build targeting the same path succeeds.
            BuildIsoResult secondResult = await coordinator2.BuildAsync(request, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BuildIsoOutcome.Succeeded, secondResult.Outcome);
            Assert.Equal("SECOND_BUILD", await File.ReadAllTextAsync(outputIso, TestContext.Current.CancellationToken));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void FileExtensionIconCache_CachesFailedNullAndEmptyExtensions_AtMostOncePerDistinctExtension()
    {
        var cache = new FileExtensionIconCache();
        var storedIcons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var extractionCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        DummyDisposableIcon Extract(string filePath)
        {
            string ext = Path.GetExtension(filePath);
            extractionCounts[ext] = extractionCounts.GetValueOrDefault(ext) + 1;

            return ext.ToLowerInvariant() switch
            {
                "" => null,
                ".missing" => null,
                ".ioerr" => throw new IOException("io"),
                ".unauth" => throw new UnauthorizedAccessException("unauth"),
                ".badarg" => throw new ArgumentException("bad"),
                _ => new DummyDisposableIcon(),
            };
        }

        string[] files =
        [
            "README",
            "LICENSE",
            "file1.missing",
            "file2.MISSING",
            "a.ioerr",
            "b.ioerr",
            "c.unauth",
            "d.UNAUTH",
            "e.badarg",
            "f.badarg",
            "level1.hip",
            "level2.HIP",
        ];

        foreach (string file in files)
        {
            string ext = Path.GetExtension(file);
            cache.TryEnsureIcon(
                ext,
                file,
                storedIcons.Contains,
                Extract,
                (key, _) => storedIcons.Add(key));
        }

        Assert.Equal(1, extractionCounts[""]);
        Assert.Equal(1, extractionCounts[".missing"]);
        Assert.Equal(1, extractionCounts[".ioerr"]);
        Assert.Equal(1, extractionCounts[".unauth"]);
        Assert.Equal(1, extractionCounts[".badarg"]);
        Assert.Equal(1, extractionCounts[".hip"]);

        Assert.True(cache.IsFailedExtension(""));
        Assert.True(cache.IsFailedExtension(".missing"));
        Assert.True(cache.IsFailedExtension(".MISSING"));
        Assert.True(cache.IsFailedExtension(".ioerr"));
        Assert.False(cache.IsFailedExtension(".hip"));
        Assert.Contains(".hip", storedIcons);
    }

    [Fact]
    public async Task FileSystemEventDebouncer_CancelPendingAndDispose_PreventPostDisposalFlush_AndMarshalerGuardsDisposedControls()
    {
        int flushCount = 0;
        using var debouncer = new FileSystemEventDebouncer(
            TimeSpan.FromMilliseconds(40),
            _ => Interlocked.Increment(ref flushCount));

        debouncer.Schedule(FileSystemRefreshKind.FullRebuild);
        debouncer.CancelPending();
        await Task.Delay(90, TestContext.Current.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref flushCount));

        debouncer.Schedule(FileSystemRefreshKind.SizeOnly);
        debouncer.Dispose();
        await Task.Delay(90, TestContext.Current.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref flushCount));

        // Verify UiThreadMarshaler deferred evaluation skips disposed/disposing/no-handle controls.
        Assert.Equal(UiMarshalAction.Skip, UiThreadMarshaler.EvaluateDeferred(isDisposed: true, disposing: false, isHandleCreated: true));
        Assert.Equal(UiMarshalAction.Skip, UiThreadMarshaler.EvaluateDeferred(isDisposed: false, disposing: true, isHandleCreated: true));
        Assert.Equal(UiMarshalAction.Skip, UiThreadMarshaler.EvaluateDeferred(isDisposed: false, disposing: false, isHandleCreated: false));
        Assert.Equal(UiMarshalAction.InvokeOnUiThread, UiThreadMarshaler.EvaluateDeferred(isDisposed: false, disposing: false, isHandleCreated: true));
    }

    [Fact]
    public async Task BuildAsync_WithRealPs2UdfIsoBuilder_CreatesIsoAndCleansUpStagingFiles()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "TESTGAME");
            Directory.CreateDirectory(gameDir);
            string cnfPath = Path.Combine(gameDir, "SYSTEM.CNF");
            await File.WriteAllTextAsync(cnfPath, "BOOT2 = cdrom0:\\SLUS_000.01;1\r\n", TestContext.Current.CancellationToken);

            string outputIso = Path.Combine(tempRoot, "testgame.iso");
            using var coordinator = new BuildIsoCoordinator(activeOutputRegistry: new ActiveIsoOutputRegistry());
            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(gameDir, outputIso, ["SYSTEM.CNF"]);

            BuildIsoResult result = await coordinator.BuildAsync(request, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BuildIsoOutcome.Succeeded, result.Outcome);
            Assert.True(File.Exists(outputIso));
            Assert.True(new FileInfo(outputIso).Length > 0);
            Assert.Empty(Directory.GetFiles(tempRoot, "*.tmp"));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "IndustrialPark_BuildIsoTest_" + Guid.NewGuid().ToString("N"));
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
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class DummyDisposableIcon : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class FakeUdfIsoBuilder(
        Action<string> onAddDirectory = null,
        Action<string, string> onAddFile = null,
        Action<string> onBuild = null) : IUdfIsoBuilder
    {
        public string VolumeIdentifier { get; set; }

        public void AddDirectory(string path) => onAddDirectory?.Invoke(path);

        public void AddFile(string path, string sourcePath) => onAddFile?.Invoke(path, sourcePath);

        public void Build(string outputPath) => onBuild?.Invoke(outputPath);
    }

    private sealed class FakeProgressHost : IAsyncProgressHost
    {
        public List<bool> EnabledTransitions { get; } = [];
        public bool IsDisposed { get; set; }
        public void SetEnabled(bool enabled) => EnabledTransitions.Add(enabled);
    }

    private sealed class FakeProgressDialog : IProgressDialog
    {
        private readonly CancellationTokenSource cts = new();

        public event EventHandler CancelRequested;
        public CancellationToken CancellationToken => cts.Token;
        public bool IsDisposed { get; private set; }
        public bool WasShown { get; private set; }
        public bool WasClosed { get; private set; }
        public List<OperationProgress> Reports { get; } = [];

        public IProgress<OperationProgress> CreateProgress() => new InlineProgress(ReportProgress);

        public void ReportProgress(OperationProgress progress) => Reports.Add(progress);

        public void Show() => WasShown = true;

        public void Close() => WasClosed = true;

        public void TriggerCancel()
        {
            cts.Cancel();
            CancelRequested?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            IsDisposed = true;
            cts.Dispose();
        }

        private sealed class InlineProgress(Action<OperationProgress> report) : IProgress<OperationProgress>
        {
            public void Report(OperationProgress value) => report(value);
        }
    }

    private sealed class FakeProgressDialogFactory : IProgressDialogFactory
    {
        public List<FakeProgressDialog> CreatedDialogs { get; } = [];

        public IProgressDialog Create(string title, bool cancellable)
        {
            var dialog = new FakeProgressDialog();
            CreatedDialogs.Add(dialog);
            return dialog;
        }
    }
}
