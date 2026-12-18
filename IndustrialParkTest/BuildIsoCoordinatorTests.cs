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

    [Theory]
    [InlineData(false, CloseReason.None, BuildIsoCloseAction.AllowClose)]
    [InlineData(false, CloseReason.WindowsShutDown, BuildIsoCloseAction.AllowClose)]
    [InlineData(false, CloseReason.MdiFormClosing, BuildIsoCloseAction.AllowClose)]
    [InlineData(false, CloseReason.UserClosing, BuildIsoCloseAction.AllowClose)]
    [InlineData(false, CloseReason.TaskManagerClosing, BuildIsoCloseAction.AllowClose)]
    [InlineData(false, CloseReason.FormOwnerClosing, BuildIsoCloseAction.AllowClose)]
    [InlineData(false, CloseReason.ApplicationExitCall, BuildIsoCloseAction.AllowClose)]
    [InlineData(true, CloseReason.UserClosing, BuildIsoCloseAction.CancelBuildAndDeferClose)]
    [InlineData(true, CloseReason.WindowsShutDown, BuildIsoCloseAction.CancelBuildAndAllowClose)]
    [InlineData(true, CloseReason.TaskManagerClosing, BuildIsoCloseAction.CancelBuildAndAllowClose)]
    [InlineData(true, CloseReason.ApplicationExitCall, BuildIsoCloseAction.CancelBuildAndAllowClose)]
    [InlineData(true, CloseReason.FormOwnerClosing, BuildIsoCloseAction.CancelBuildAndAllowClose)]
    [InlineData(true, CloseReason.MdiFormClosing, BuildIsoCloseAction.CancelBuildAndAllowClose)]
    [InlineData(true, CloseReason.None, BuildIsoCloseAction.CancelBuildAndAllowClose)]
    public void EvaluateCloseAction_CoversAllCloseReasons(
        bool isBuilding,
        CloseReason closeReason,
        BuildIsoCloseAction expected)
    {
        Assert.Equal(expected, BuildISOHelper.EvaluateCloseAction(isBuilding, closeReason));
    }

    [Fact]
    public void TryNormalizePath_ReturnsFailureWithoutThrowing_OnInvalidOrOverlongInputs()
    {
        Assert.False(BuildIsoCoordinator.TryNormalizePath(null, out string p1, out string e1));
        Assert.Null(p1);
        Assert.False(string.IsNullOrWhiteSpace(e1));

        Assert.False(BuildIsoCoordinator.TryNormalizePath("   ", out string p2, out string e2));
        Assert.Null(p2);
        Assert.False(string.IsNullOrWhiteSpace(e2));

        Assert.False(BuildIsoCoordinator.TryNormalizePath("game\0dir", out string p3, out string e3));
        Assert.Null(p3);
        Assert.False(string.IsNullOrWhiteSpace(e3));

        Assert.False(BuildIsoCoordinator.TryNormalizePath("bad|dir<name>", out string p4, out string e4));
        Assert.Null(p4);
        Assert.False(string.IsNullOrWhiteSpace(e4));

        string overlongPath = new string('a', 33000);
        Assert.False(BuildIsoCoordinator.TryNormalizePath(overlongPath, out string p5, out string e5));
        Assert.Null(p5);
        Assert.False(string.IsNullOrWhiteSpace(e5));

        Assert.False(BuildIsoCoordinator.TryNormalizePath(
            "valid",
            _ => throw new ArgumentException("bad arg"),
            out _,
            out string argErr));
        Assert.Contains("bad arg", argErr, StringComparison.Ordinal);

        Assert.False(BuildIsoCoordinator.TryNormalizePath(
            "valid",
            _ => throw new NotSupportedException("not supported"),
            out _,
            out string nsErr));
        Assert.Contains("not supported", nsErr, StringComparison.Ordinal);

        Assert.False(BuildIsoCoordinator.TryNormalizePath(
            "valid",
            _ => throw new PathTooLongException("too long"),
            out _,
            out string ptlErr));
        Assert.Contains("too long", ptlErr, StringComparison.Ordinal);
    }

    [Fact]
    public void TryPrepareRequest_ReturnsStructuredErrorsWithoutThrowing_AndSucceedsOnValidInputs()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "GameRoot");
            string outputIso = Path.Combine(tempRoot, "out.iso");
            string overlong = new string('x', 33000);

            // Invalid root directory cases
            Assert.False(BuildIsoCoordinator.TryPrepareRequest("", outputIso, ["a.bin"], out BuildIsoRequest r1, out string err1));
            Assert.Null(r1);
            Assert.False(string.IsNullOrWhiteSpace(err1));

            Assert.False(BuildIsoCoordinator.TryPrepareRequest("bad\0root", outputIso, ["a.bin"], out BuildIsoRequest r2, out string err2));
            Assert.Null(r2);
            Assert.False(string.IsNullOrWhiteSpace(err2));

            Assert.False(BuildIsoCoordinator.TryPrepareRequest(overlong, outputIso, ["a.bin"], out BuildIsoRequest r3, out string err3));
            Assert.Null(r3);
            Assert.False(string.IsNullOrWhiteSpace(err3));

            // Invalid output path cases
            Assert.False(BuildIsoCoordinator.TryPrepareRequest(gameDir, "out|bad.iso", ["a.bin"], out BuildIsoRequest r4, out string err4));
            Assert.Null(r4);
            Assert.False(string.IsNullOrWhiteSpace(err4));

            Assert.False(BuildIsoCoordinator.TryPrepareRequest(gameDir, "out\0.iso", ["a.bin"], out BuildIsoRequest r5, out string err5));
            Assert.Null(r5);
            Assert.False(string.IsNullOrWhiteSpace(err5));

            // Invalid entry key
            Assert.False(BuildIsoCoordinator.TryPrepareRequest(gameDir, outputIso, ["sub\0file.bin"], out BuildIsoRequest r6, out string err6));
            Assert.Null(r6);
            Assert.False(string.IsNullOrWhiteSpace(err6));

            // Invalid TreeNode overload
            var rootNode = new TreeNode("GameRoot") { Tag = string.Empty, Checked = true };
            var badNode = new TreeNode("bad.bin") { Tag = "bad|entry.bin", Checked = true };
            rootNode.Nodes.Add(badNode);
            Assert.False(BuildIsoCoordinator.TryPrepareRequest(gameDir, outputIso, [rootNode, badNode], out BuildIsoRequest r7, out string err7));
            Assert.Null(r7);
            Assert.False(string.IsNullOrWhiteSpace(err7));

            // Valid relative-keys overload
            Assert.True(BuildIsoCoordinator.TryPrepareRequest(gameDir, outputIso, ["SYSTEM.CNF"], out BuildIsoRequest validRel, out string relErr));
            Assert.Null(relErr);
            Assert.NotNull(validRel);
            Assert.Single(validRel.Entries);
            Assert.Equal("SYSTEM.CNF", validRel.Entries[0].RelativePath);

            // Valid TreeNode overload
            var goodNode = new TreeNode("SYSTEM.CNF") { Tag = "SYSTEM.CNF", Checked = true };
            var validRoot = new TreeNode("GameRoot") { Tag = string.Empty, Checked = true };
            validRoot.Nodes.Add(goodNode);
            Assert.True(BuildIsoCoordinator.TryPrepareRequest(gameDir, outputIso, [validRoot, goodNode], out BuildIsoRequest validTree, out string treeErr));
            Assert.Null(treeErr);
            Assert.NotNull(validTree);
            Assert.Single(validTree.Entries);
            Assert.Equal("SYSTEM.CNF", validTree.Entries[0].RelativePath);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void UpdateRecentDirectories_DeduplicatesCaseInsensitively_AndEvictsOldestBeyondMax()
    {
        string[] initial = BuildISOHelper.UpdateRecentDirectories(null, @"C:\Games\Dir1");
        Assert.Equal([@"C:\Games\Dir1"], initial);

        // Case-insensitive deduplication preserves existing order without duplicating.
        string[] deduped = BuildISOHelper.UpdateRecentDirectories(
            [@"C:\Games\Dir1", "", "   ", @"C:\Games\Dir2", @"c:\games\dir1"],
            @"C:\GAMES\DIR2");
        Assert.Equal([@"C:\Games\Dir1", @"C:\Games\Dir2"], deduped);

        // Adding beyond cap (5) evicts oldest items from index 0.
        string[] capped = BuildISOHelper.UpdateRecentDirectories(
            [@"C:\Games\D1", @"C:\Games\D2", @"C:\Games\D3", @"C:\Games\D4", @"C:\Games\D5"],
            @"C:\Games\D6");
        Assert.Equal(5, capped.Length);
        Assert.Equal(
            [@"C:\Games\D2", @"C:\Games\D3", @"C:\Games\D4", @"C:\Games\D5", @"C:\Games\D6"],
            capped);

        // Existing list exceeding cap is also trimmed to the 5 most recent entries.
        string[] trimmed = BuildISOHelper.UpdateRecentDirectories(
            [@"C:\D1", @"C:\D2", @"C:\D3", @"C:\D4", @"C:\D5", @"C:\D6", @"C:\D7"],
            null);
        Assert.Equal([@"C:\D3", @"C:\D4", @"C:\D5", @"C:\D6", @"C:\D7"], trimmed);
    }

    [Fact]
    public async Task Dispose_DuringActiveBuild_CancelsBuild_CleansUpTempFile_AndReleasesRegistry()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "Game");
            Directory.CreateDirectory(gameDir);
            await File.WriteAllBytesAsync(Path.Combine(gameDir, "a.bin"), [1, 2, 3], TestContext.Current.CancellationToken);

            string outputIso = Path.Combine(tempRoot, "existing.iso");
            await File.WriteAllTextAsync(outputIso, "PRESERVED_ISO", TestContext.Current.CancellationToken);

            var registry = new ActiveIsoOutputRegistry();
            using var buildStarted = new ManualResetEventSlim(false);
            using var releaseBuild = new ManualResetEventSlim(false);
            string stagedTempPath = null;

            var coordinator = new BuildIsoCoordinator(
                builderFactory: () => new FakeUdfIsoBuilder(
                    onBuild: path =>
                    {
                        stagedTempPath = path;
                        File.WriteAllText(path, "PARTIAL_ON_DISPOSE");
                        buildStarted.Set();
                        releaseBuild.Wait(TestContext.Current.CancellationToken);
                    }),
                activeOutputRegistry: registry);

            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(gameDir, outputIso, ["a.bin"]);
            Task<BuildIsoResult> buildTask = coordinator.BuildAsync(request, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(buildStarted.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.True(coordinator.IsBuilding);
            Assert.True(registry.IsActive(outputIso));

            // Dispose while the build is actively running; must request cancellation without throwing.
            coordinator.Dispose();
            releaseBuild.Set();

            BuildIsoResult result = await buildTask;
            Assert.Equal(BuildIsoOutcome.Canceled, result.Outcome);
            Assert.NotNull(stagedTempPath);
            Assert.False(File.Exists(stagedTempPath));
            Assert.Equal("PRESERVED_ISO", await File.ReadAllTextAsync(outputIso, TestContext.Current.CancellationToken));
            Assert.False(registry.IsActive(outputIso));
            Assert.False(coordinator.IsBuilding);

            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                coordinator.BuildAsync(request, cancellationToken: TestContext.Current.CancellationToken));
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
