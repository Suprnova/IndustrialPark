using IndustrialPark;
using IndustrialPark.Updater;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class UpdaterTests : IDisposable
{
    private readonly string root;
    private readonly string appDir;

    public UpdaterTests()
    {
        root = Path.Combine(Path.GetTempPath(), "IndustrialParkUpdaterTests_" + Guid.NewGuid().ToString("N"));
        appDir = Path.Combine(root, "IndustrialPark");
        Directory.CreateDirectory(appDir);
    }

    public void Dispose()
    {
        AutomaticUpdater.DiscardPendingRelease();
        if (Directory.Exists(root))
            Directory.Delete(root, true);
    }

    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content);
    }

    private string CreateDummyUpdateZip(Dictionary<string, string> files)
    {
        string zipPath = Path.Combine(root, "update.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var pair in files)
            {
                var entry = archive.CreateEntry(pair.Key);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(pair.Value);
            }
        }
        return zipPath;
    }

    private sealed class FakeReleaseProvider : IReleaseProvider
    {
        private readonly ReleaseInfo release;
        private readonly string zipPath;

        public int DownloadCount { get; private set; }
        public int LookupCount { get; private set; }

        public FakeReleaseProvider(ReleaseInfo release, string zipPath)
        {
            this.release = release;
            this.zipPath = zipPath;
        }

        public ReleaseInfo GetLatestRelease()
        {
            LookupCount++;
            return release;
        }

        public void DownloadRelease(ReleaseInfo release, string destinationZipPath)
        {
            DownloadCount++;
            File.Copy(zipPath, destinationZipPath, true);
        }
    }

    [Fact]
    public void UpdateFoundDownloadedAndInstalled()
    {
        WriteFile(Path.Combine(appDir, "IndustrialPark.exe"), "old exe");
        WriteFile(Path.Combine(appDir, "IndustrialPark.dll"), "old dll");
        WriteFile(Path.Combine(appDir, "User", "settings.txt"), "user data");

        string zip = CreateDummyUpdateZip(new Dictionary<string, string>
        {
            ["IndustrialPark.exe"] = "new exe",
            ["IndustrialPark.dll"] = "new dll",
        });

        var release = new ReleaseInfo { TagName = "v2.0.0", Name = "2.0.0", Body = "", DownloadUrl = "dummy" };
        var provider = new FakeReleaseProvider(release, zip);
        var service = new UpdateService(provider);

        ReleaseInfo available = service.GetAvailableRelease("1.0.0");
        Assert.NotNull(available);
        Assert.Equal("v2.0.0", available.TagName);

        service.InstallUpdate(available, appDir);

        Assert.Equal(1, provider.DownloadCount);
        Assert.Equal("new exe", File.ReadAllText(Path.Combine(appDir, "IndustrialPark.exe")));
        Assert.Equal("new dll", File.ReadAllText(Path.Combine(appDir, "IndustrialPark.dll")));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(appDir, "IndustrialPark_old", "IndustrialPark.exe")));
        Assert.Equal("old dll", File.ReadAllText(Path.Combine(appDir, "IndustrialPark_old", "IndustrialPark.dll")));
        Assert.Equal("user data", File.ReadAllText(Path.Combine(appDir, "User", "settings.txt")));
        Assert.Equal("user data", File.ReadAllText(Path.Combine(appDir, "IndustrialPark_old", "User", "settings.txt")));
    }

    [Fact]
    public void UpdateNotAvailableWhenVersionMatches()
    {
        var release = new ReleaseInfo { TagName = "v1.0.0", Name = "1.0.0", Body = "", DownloadUrl = "dummy" };
        var provider = new FakeReleaseProvider(release, null);
        var service = new UpdateService(provider);

        Assert.Null(service.GetAvailableRelease("1.0.0"));
        Assert.Equal(0, provider.DownloadCount);
    }

    [Theory]
    [InlineData("2026.11.25", "v2026.11.25.0", 0)]
    [InlineData("2026.11.25.1", "v2026.11.25", -1)]
    [InlineData("2026.11.25", "v2026.11.25.1", 1)]
    [InlineData("2026.12.01", "v2026.11.30", -1)]
    [InlineData("2026.11.25", "v2026.12.01", 1)]
    [InlineData("2026.11.25-beta", "v2026.11.25", 0)]
    [InlineData("2026.11.25.1-beta", "v2026.11.25", -1)]
    [InlineData("2026.11.25-beta", "v2026.11.25.1", 1)]
    [InlineData("2026.11.25.BETA.7", "v2026.11.26", 1)]
    [InlineData("2026.11.25-rc.1+build", "v2026.11.26", 1)]
    public void InAppChecksOnlyOfferNewerReleasesButStandaloneOffersAll(string installed, string tag, int expected)
    {
        var release = new ReleaseInfo { TagName = tag };
        var provider = new FakeReleaseProvider(release, null);
        var service = new UpdateService(provider);

        Assert.Equal(expected > 0 ? release : null, service.GetAvailableRelease(installed));
        Assert.Same(release, service.GetAvailableRelease(installed, true, out int comparison));
        Assert.Equal(expected, Math.Sign(comparison));
        Assert.Equal(2, provider.LookupCount);
    }

    [Fact]
    public void InvalidReleaseTagIsReported()
    {
        var service = new UpdateService(new FakeReleaseProvider(new ReleaseInfo { TagName = "latest" }, null));
        Assert.Throws<InvalidDataException>(() => service.GetAvailableRelease("2026.11.25"));
    }
    [Fact]
    public void InvalidUpdateDoesNotMoveInstallationOrDeletePreviousBackup()
    {
        WriteFile(Path.Combine(appDir, "IndustrialPark.exe"), "old exe");
        WriteFile(Path.Combine(appDir, "IndustrialPark_old", "previous.txt"), "previous backup");
        string zip = Path.Combine(root, "invalid.zip");
        File.WriteAllText(zip, "not a zip");
        var release = new ReleaseInfo();
        var service = new UpdateService(new FakeReleaseProvider(release, zip));

        Assert.Throws<InvalidDataException>(() => service.InstallUpdate(release, appDir));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(appDir, "IndustrialPark.exe")));
        Assert.Equal("previous backup", File.ReadAllText(Path.Combine(appDir, "IndustrialPark_old", "previous.txt")));
    }

    [Fact]
    public void FailedInstallRestoresMovedFilesAndPreviousBackup()
    {
        WriteFile(Path.Combine(appDir, "IndustrialPark.exe"), "old exe");
        WriteFile(Path.Combine(appDir, "Library", "old.dll"), "old library");
        WriteFile(Path.Combine(appDir, "IndustrialPark_old", "previous.txt"), "previous backup");
        WriteFile(Path.Combine(appDir, "notes.txt"), "existing notes");
        WriteFile(Path.Combine(appDir, "blocked"), "existing file");
        string zip = CreateDummyUpdateZip(new Dictionary<string, string>
        {
            ["IndustrialPark.exe"] = "new exe",
            ["notes.txt"] = "new notes",
            ["Library/new.dll"] = "new library",
            ["blocked/file.txt"] = "cannot create directory",
        });
        var release = new ReleaseInfo();
        var service = new UpdateService(new FakeReleaseProvider(release, zip));

        Assert.ThrowsAny<IOException>(() => service.InstallUpdate(release, appDir));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(appDir, "IndustrialPark.exe")));
        Assert.Equal("old library", File.ReadAllText(Path.Combine(appDir, "Library", "old.dll")));
        Assert.Equal("existing notes", File.ReadAllText(Path.Combine(appDir, "notes.txt")));
        Assert.Equal("existing file", File.ReadAllText(Path.Combine(appDir, "blocked")));
        Assert.False(File.Exists(Path.Combine(appDir, "Library", "new.dll")));
        Assert.Equal("previous backup", File.ReadAllText(Path.Combine(appDir, "IndustrialPark_old", "previous.txt")));
    }

    [Fact]
    public void FailedBackupRestoresItemsMovedBeforeFailure()
    {
        string exe = Path.Combine(appDir, "IndustrialPark.exe");
        WriteFile(exe, "old exe");
        WriteFile(Path.Combine(appDir, "Library", "old.dll"), "old library");
        WriteFile(Path.Combine(appDir, "IndustrialPark_old", "previous.txt"), "previous backup");
        string zip = CreateDummyUpdateZip(new Dictionary<string, string> { ["IndustrialPark.exe"] = "new exe" });
        var release = new ReleaseInfo();
        var service = new UpdateService(new FakeReleaseProvider(release, zip));

        using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => service.InstallUpdate(release, appDir));

        Assert.Equal("old exe", File.ReadAllText(exe));
        Assert.Equal("old library", File.ReadAllText(Path.Combine(appDir, "Library", "old.dll")));
        Assert.Equal("previous backup", File.ReadAllText(Path.Combine(appDir, "IndustrialPark_old", "previous.txt")));
    }

    [Theory]
    [InlineData(null, "{\"version\":\"2026.01.01\"}", UpdateStatus.Error)]
    [InlineData("", "{\"version\":\"2026.01.01\"}", UpdateStatus.Error)]
    [InlineData("   ", "{\"version\":\"2026.01.01\"}", UpdateStatus.Error)]
    [InlineData("null", "{\"version\":\"2026.01.01\"}", UpdateStatus.Error)]
    [InlineData("{}", "{\"version\":\"2026.01.01\"}", UpdateStatus.Error)]
    [InlineData("{\"version\":null}", "{\"version\":\"2026.01.01\"}", UpdateStatus.Error)]
    [InlineData("{\"version\":\"   \"}", "{\"version\":\"2026.01.01\"}", UpdateStatus.Error)]
    [InlineData("{malformed", "{\"version\":\"2026.01.01\"}", UpdateStatus.Error)]
    [InlineData("{\"version\":\"2026.01.01\"}", null, UpdateStatus.Error)]
    [InlineData("{\"version\":\"2026.01.01\"}", "null", UpdateStatus.Error)]
    [InlineData("{\"version\":\"2026.01.01\"}", "{}", UpdateStatus.Error)]
    [InlineData("{\"version\":\"2026.01.01\"}", "{\"version\":null}", UpdateStatus.Error)]
    [InlineData("{\"version\":\"2026.01.01\"}", "{\"version\":\"\"}", UpdateStatus.Error)]
    [InlineData("{\"version\":\"2026.01.01\"}", "{\"version\":123}", UpdateStatus.Error)]
    [InlineData("{\"version\":\"2026.01.01\"}", "{not json", UpdateStatus.Error)]
    [InlineData("{\"version\":\"2026.01.01\"}", "{\"version\":\"2026.01.01\"}", UpdateStatus.AlreadyUpToDate)]
    [InlineData("{\"version\":\"2026.01.01\"}", "{\"version\":\"2026.02.01\"}", UpdateStatus.Available)]
    public void CompareEditorFileVersions_ValidatesNullAndMalformedJsonPayloads(
        string localJson,
        string remoteJson,
        UpdateStatus expected)
    {
        Assert.Equal(expected, AutomaticUpdater.CompareEditorFileVersions(localJson, remoteJson));
    }

    [Fact]
    public async Task VerifyEditorFilesAsync_ReturnsErrorOnNullOrMalformedJsonWithoutThrowing()
    {
        string editorDir = Path.Combine(root, "EditorFiles");
        string versionPath = Path.Combine(editorDir, "version.json");
        var ct = TestContext.Current.CancellationToken;

        // Missing folder/file returns DoesNotExist
        Assert.Equal(
            UpdateStatus.DoesNotExist,
            await AutomaticUpdater.VerifyEditorFilesAsync(editorDir, _ => Task.FromResult("{\"version\":\"2\"}"), cancellationToken: ct));

        // Local null JSON returns Error without fetching remote
        WriteFile(versionPath, "null");
        int remoteCalls = 0;
        Assert.Equal(
            UpdateStatus.Error,
            await AutomaticUpdater.VerifyEditorFilesAsync(editorDir, _ =>
            {
                remoteCalls++;
                return Task.FromResult("{\"version\":\"2\"}");
            }, cancellationToken: ct));
        Assert.Equal(0, remoteCalls);

        // Valid local JSON + null remote JSON returns Error
        WriteFile(versionPath, "{\"version\":\"1.0\"}");
        Assert.Equal(
            UpdateStatus.Error,
            await AutomaticUpdater.VerifyEditorFilesAsync(editorDir, _ => Task.FromResult<string>(null), cancellationToken: ct));

        // Valid local JSON + newer remote JSON returns Available
        Assert.Equal(
            UpdateStatus.Available,
            await AutomaticUpdater.VerifyEditorFilesAsync(editorDir, _ => Task.FromResult("{\"version\":\"2.0\"}"), cancellationToken: ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DownloadAndUnzipCoreAsync_LockedTempFileCleanup_DoesNotThrow(bool throwUnauthorized)
    {
        string sourceZip = CreateDummyUpdateZip(new Dictionary<string, string>
        {
            ["version.json"] = "{\"version\":\"2.0\"}",
        });
        string destZip = Path.Combine(root, "download.zip");
        string destFolder = Path.Combine(root, "extracted");
        int deleteAttempts = 0;

        bool succeeded = await AutomaticUpdater.DownloadAndUnzipCoreAsync(
            "https://example.invalid/editorfiles.zip",
            destZip,
            destFolder,
            "EditorFiles",
            downloadToFileAsync: (_, path, _) =>
            {
                File.Copy(sourceZip, path, overwrite: true);
                return Task.CompletedTask;
            },
            deleteTempFile: _ =>
            {
                deleteAttempts++;
                throw throwUnauthorized
                    ? new UnauthorizedAccessException("access denied")
                    : new IOException("temp zip is locked");
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(succeeded);
        Assert.Equal(1, deleteAttempts);
        Assert.Equal("{\"version\":\"2.0\"}", File.ReadAllText(Path.Combine(destFolder, "version.json")));
    }

    [Fact]
    public async Task DownloadAndUnzipCoreAsync_DeletesTempZipNormallyAndOnFailure()
    {
        string sourceZip = CreateDummyUpdateZip(new Dictionary<string, string>
        {
            ["hello.txt"] = "world",
        });
        string destZip = Path.Combine(root, "normal.zip");
        string destFolder = Path.Combine(root, "extracted_normal");

        bool succeeded = await AutomaticUpdater.DownloadAndUnzipCoreAsync(
            "https://example.invalid/editorfiles.zip",
            destZip,
            destFolder,
            "EditorFiles",
            downloadToFileAsync: (_, path, _) =>
            {
                File.Copy(sourceZip, path, overwrite: true);
                return Task.CompletedTask;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(succeeded);
        Assert.False(File.Exists(destZip));
        Assert.Equal("world", File.ReadAllText(Path.Combine(destFolder, "hello.txt")));

        string failedZip = Path.Combine(root, "failed.zip");
        string reportedError = null;
        bool failedResult = await AutomaticUpdater.DownloadAndUnzipCoreAsync(
            "https://example.invalid/bad.zip",
            failedZip,
            destFolder,
            "EditorFiles",
            downloadToFileAsync: (_, path, _) =>
            {
                File.WriteAllText(path, "partial");
                throw new IOException("network interrupted");
            },
            showError: msg => reportedError = msg,
            deleteTempFile: _ => throw new IOException("still locked"),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(failedResult);
        Assert.Contains("network interrupted", reportedError);
    }

    [Fact]
    public void CreateApplyUpdateProcessStartInfo_PreservesApplyCliContract()
    {
        var start = AutomaticUpdater.CreateApplyUpdateProcessStartInfo(
            releasePath: @"C:\Temp\release.json",
            updaterPath: @"C:\App\Updater.exe",
            executablePath: @"C:\App\IndustrialPark.exe",
            processId: 4242);

        Assert.Equal(@"C:\App\Updater.exe", start.FileName);
        Assert.False(start.UseShellExecute);
        Assert.Equal(["--apply", @"C:\App\IndustrialPark.exe", @"C:\Temp\release.json", "4242"], start.ArgumentList);
    }

    private sealed class FakeUpdaterProcessHandle : AutomaticUpdater.IUpdaterProcessHandle
    {
        private readonly Func<CancellationToken, Task> waitAsync;
        private readonly List<string> events;

        public FakeUpdaterProcessHandle(Func<CancellationToken, Task> waitAsync, List<string> events, int exitCode = 0)
        {
            this.waitAsync = waitAsync;
            this.events = events;
            ExitCode = exitCode;
        }

        public int ExitCode { get; }
        public bool HasExited { get; private set; }
        public bool KilledEntireProcessTree { get; private set; }
        public bool Disposed { get; private set; }

        public Task WaitForExitAsync(CancellationToken cancellationToken) => waitAsync(cancellationToken);

        public void Kill(bool entireProcessTree)
        {
            KilledEntireProcessTree = entireProcessTree;
            HasExited = true;
            events.Add(entireProcessTree ? "kill:tree" : "kill:single");
        }

        public void Dispose()
        {
            Disposed = true;
            events.Add("dispose");
        }
    }

    private sealed class FakeProcessWaitHandle : UpdateWorker.IProcessWaitHandle
    {
        private readonly Func<int, bool> waitFunc;

        public FakeProcessWaitHandle(Func<int, bool> waitFunc)
        {
            this.waitFunc = waitFunc;
        }

        public int? ObservedTimeoutMs { get; private set; }
        public bool Disposed { get; private set; }

        public bool WaitForExit(int milliseconds)
        {
            ObservedTimeoutMs = milliseconds;
            return waitFunc(milliseconds);
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class TrackingDisposable : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public async Task CheckForUpdatesCoreAsync_OnCancellation_KillsProcessTreeBeforeDeletingReleaseFileAndDisposing()
    {
        var events = new List<string>();
        string releasePath = Path.Combine(root, "pending_release.json");
        File.WriteAllText(releasePath, "{\"TagName\":\"v2.0.0\"}");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        FakeUpdaterProcessHandle handle = null;

        UpdateStatus status = await AutomaticUpdater.CheckForUpdatesCoreAsync(
            throttle: false,
            updaterPath: Path.Combine(appDir, "Updater.exe"),
            fileExists: _ => true,
            startUpdater: _ =>
            {
                handle = new FakeUpdaterProcessHandle(
                    waitAsync: async ct =>
                    {
                        cts.Cancel();
                        await Task.Delay(Timeout.Infinite, ct);
                    },
                    events: events);
                return handle;
            },
            checkEditorFilesAsync: _ => Task.FromResult(UpdateStatus.AlreadyUpToDate),
            prompts: new UpdatePromptCallbacks(),
            deleteTempFile: path =>
            {
                events.Add("delete");
                if (File.Exists(path))
                    File.Delete(path);
            },
            releasePath: releasePath,
            workingDirectory: appDir,
            cancellationToken: cts.Token);

        Assert.Equal(UpdateStatus.UserDeclined, status);
        Assert.NotNull(handle);
        Assert.True(handle.KilledEntireProcessTree);
        Assert.True(handle.Disposed);
        Assert.False(File.Exists(releasePath));
        Assert.Equal(["kill:tree", "delete", "dispose"], events);
    }

    [Fact]
    public async Task CheckForUpdatesCoreAsync_OnStartFailure_RoutesErrorThroughPromptCallbacks()
    {
        string capturedError = null;
        var prompts = new UpdatePromptCallbacks
        {
            ShowError = msg => capturedError = msg,
        };

        UpdateStatus status = await AutomaticUpdater.CheckForUpdatesCoreAsync(
            throttle: false,
            updaterPath: Path.Combine(appDir, "Updater.exe"),
            fileExists: _ => true,
            startUpdater: _ => throw new Win32Exception("cannot start updater"),
            checkEditorFilesAsync: _ => Task.FromResult(UpdateStatus.AlreadyUpToDate),
            prompts: prompts,
            releasePath: Path.Combine(root, "release.json"),
            workingDirectory: appDir,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(UpdateStatus.Error, status);
        Assert.NotNull(capturedError);
        Assert.Contains("cannot start updater", capturedError);
    }

    [Fact]
    public void HandleCheckForUpdatesNowStatus_RoutesInfoErrorAndCloseCallbacks()
    {
        string infoMessage = null;
        string errorMessage = null;
        int closeCount = 0;

        var prompts = new UpdatePromptCallbacks
        {
            ShowInfo = msg => infoMessage = msg,
            ShowError = msg => errorMessage = msg,
        };

        AutomaticUpdater.HandleCheckForUpdatesNowStatus(UpdateStatus.AlreadyUpToDate, prompts, () => closeCount++);
        Assert.Equal("No update found.", infoMessage);
        Assert.Null(errorMessage);
        Assert.Equal(0, closeCount);

        AutomaticUpdater.HandleCheckForUpdatesNowStatus(UpdateStatus.Error, prompts, () => closeCount++);
        Assert.Equal("There was an error checking for updates.", errorMessage);
        Assert.Equal(0, closeCount);

        AutomaticUpdater.HandleCheckForUpdatesNowStatus(UpdateStatus.Downloaded, prompts, () => closeCount++);
        Assert.Equal(1, closeCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("-42")]
    [InlineData("99999999999999999999")]
    public void ParseProcessId_RejectsInvalidNonPositiveAndOverflowingValues(string rawPid)
    {
        Assert.Throws<ArgumentException>(() => UpdateWorker.ParseProcessId(rawPid, "pid"));
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("4242", 4242)]
    public void ParseProcessId_AcceptsPositiveIntegers(string rawPid, int expected)
    {
        Assert.Equal(expected, UpdateWorker.ParseProcessId(rawPid, "pid"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("99999999999999999999")]
    public void UpdaterCommands_RejectInvalidPidArgumentsWithArgumentException(string badPid)
    {
        bool installed = false;

        Assert.Throws<ArgumentException>(() =>
            UpdaterCommands.Run(["--apply", "IndustrialPark.exe", "release.json", badPid], ref installed));

        Assert.Throws<ArgumentException>(() =>
            UpdaterCommands.Run(["--cleanup", Path.Combine(root, "dir"), badPid], ref installed));

        Assert.Throws<ArgumentException>(() =>
            UpdaterCommands.Run(["--install", appDir, "release.json", badPid, "1234", "IndustrialPark.exe"], ref installed));

        Assert.Throws<ArgumentException>(() =>
            UpdaterCommands.Run(["--install", appDir, "release.json", "1234", badPid, "IndustrialPark.exe"], ref installed));
    }

    [Fact]
    public void UpdateWorker_WaitForExit_HandlesNormalExitAndAlreadyExitedExceptionsAndDisposesHandle()
    {
        var normalHandle = new FakeProcessWaitHandle(_ => true);
        UpdateWorker.WaitForExit(1234, TimeSpan.FromSeconds(5), _ => normalHandle);
        Assert.Equal(5000, normalHandle.ObservedTimeoutMs);
        Assert.True(normalHandle.Disposed);

        // Already exited before handle lookup
        UpdateWorker.WaitForExit(1234, TimeSpan.FromSeconds(5), _ => throw new ArgumentException("not running"));

        // Exited during WaitForExit with InvalidOperationException
        var invalidOpHandle = new FakeProcessWaitHandle(_ => throw new InvalidOperationException("no process"));
        UpdateWorker.WaitForExit(1234, TimeSpan.FromSeconds(5), _ => invalidOpHandle);
        Assert.True(invalidOpHandle.Disposed);

        // Exited/inaccessible during WaitForExit with Win32Exception
        var win32Handle = new FakeProcessWaitHandle(_ => throw new Win32Exception("access denied"));
        UpdateWorker.WaitForExit(1234, TimeSpan.FromSeconds(5), _ => win32Handle);
        Assert.True(win32Handle.Disposed);
    }

    [Fact]
    public void UpdateWorker_WaitForExit_ThrowsTimeoutExceptionAndDisposesHandleWhenExpired()
    {
        var hungHandle = new FakeProcessWaitHandle(_ => false);

        Assert.Throws<TimeoutException>(() =>
            UpdateWorker.WaitForExit(5678, TimeSpan.FromMilliseconds(250), _ => hungHandle));

        Assert.Equal(250, hungHandle.ObservedTimeoutMs);
        Assert.True(hungHandle.Disposed);
    }

    [Fact]
    public void UpdateWorker_LaunchApplication_DisposesStartedProcessHandle()
    {
        ProcessStartInfo capturedStartInfo = null;
        var handle = new TrackingDisposable();

        UpdateWorker.LaunchApplication(@"C:\App\IndustrialPark.exe", info =>
        {
            capturedStartInfo = info;
            return handle;
        });

        Assert.NotNull(capturedStartInfo);
        Assert.Equal(@"C:\App\IndustrialPark.exe", capturedStartInfo.FileName);
        Assert.True(capturedStartInfo.UseShellExecute);
        Assert.True(handle.Disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateWorker_StartInstaller_IsolatesCleanupErrorsInFinally(bool throwUnauthorized)
    {
        foreach (string name in new[] { "Updater.exe", "Updater.dll", "Updater.deps.json", "Updater.runtimeconfig.json", "IndustrialPark.dll" })
            WriteFile(Path.Combine(appDir, name), "dummy");
        WriteFile(Path.Combine(appDir, "Library", "dep.dll"), "dep");

        string createdWorkerDir = null;
        try
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                UpdateWorker.StartInstaller(
                    appDir,
                    Path.Combine(appDir, "IndustrialPark.exe"),
                    Path.Combine(root, "release.json"),
                    appProcessId: 4242,
                    startProcess: _ => throw new InvalidOperationException("installer launch failed"),
                    deleteDirectory: dir =>
                    {
                        createdWorkerDir = dir;
                        throw throwUnauthorized
                            ? new UnauthorizedAccessException("worker dir access denied")
                            : new IOException("worker dir locked");
                    }));

            Assert.Equal("installer launch failed", ex.Message);
            Assert.NotNull(createdWorkerDir);
        }
        finally
        {
            if (createdWorkerDir != null && Directory.Exists(createdWorkerDir))
                Directory.Delete(createdWorkerDir, true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateService_InstallUpdate_IsolatesCleanupErrorsOnInstallFailure(bool throwUnauthorized)
    {
        WriteFile(Path.Combine(appDir, "IndustrialPark.exe"), "old exe");
        WriteFile(Path.Combine(appDir, "blocked"), "existing file");
        string zip = CreateDummyUpdateZip(new Dictionary<string, string>
        {
            ["IndustrialPark.exe"] = "new exe",
            ["blocked/file.txt"] = "cannot create directory",
        });

        string leakedZipPath = null;
        string leakedWorkDir = null;
        var release = new ReleaseInfo();
        var service = new UpdateService(
            new FakeReleaseProvider(release, zip),
            deleteFile: path =>
            {
                leakedZipPath = path;
                throw throwUnauthorized
                    ? new UnauthorizedAccessException("zip access denied")
                    : new IOException("zip locked");
            },
            deleteDirectory: path =>
            {
                leakedWorkDir = path;
                throw throwUnauthorized
                    ? new UnauthorizedAccessException("workdir access denied")
                    : new IOException("workdir locked");
            });

        try
        {
            var ex = Assert.ThrowsAny<IOException>(() => service.InstallUpdate(release, appDir));
            Assert.DoesNotContain("zip locked", ex.Message);
            Assert.DoesNotContain("workdir locked", ex.Message);
            Assert.NotNull(leakedZipPath);
            Assert.NotNull(leakedWorkDir);
            Assert.Equal("old exe", File.ReadAllText(Path.Combine(appDir, "IndustrialPark.exe")));
        }
        finally
        {
            if (leakedZipPath != null && File.Exists(leakedZipPath))
                File.Delete(leakedZipPath);
            if (leakedWorkDir != null && Directory.Exists(leakedWorkDir))
                Directory.Delete(leakedWorkDir, true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateService_InstallUpdate_IsolatesZipCleanupErrorOnRollbackFailureAndPreservesRecoveryDir(bool throwUnauthorized)
    {
        WriteFile(Path.Combine(appDir, "IndustrialPark.exe"), "old exe");
        WriteFile(Path.Combine(appDir, "blocked"), "existing file");
        string zip = CreateDummyUpdateZip(new Dictionary<string, string>
        {
            ["IndustrialPark.exe"] = "new exe",
            ["blocked/file.txt"] = "cannot create directory",
        });

        string leakedZipPath = null;
        bool workDirDeleteAttempted = false;
        var release = new ReleaseInfo();
        var service = new UpdateService(
            new FakeReleaseProvider(release, zip),
            deleteFile: path =>
            {
                leakedZipPath = path;
                throw throwUnauthorized
                    ? new UnauthorizedAccessException("zip access denied")
                    : new IOException("zip locked");
            },
            deleteDirectory: _ => workDirDeleteAttempted = true,
            onRollback: () => throw new IOException("rollback step failed"));

        try
        {
            var agg = Assert.Throws<AggregateException>(() => service.InstallUpdate(release, appDir));
            Assert.Equal(2, agg.InnerExceptions.Count);
            Assert.Contains(agg.InnerExceptions, e => e.Message.Contains("rollback step failed"));
            Assert.NotNull(leakedZipPath);
            Assert.False(workDirDeleteAttempted);
        }
        finally
        {
            if (leakedZipPath != null && File.Exists(leakedZipPath))
                File.Delete(leakedZipPath);
        }
    }

    private async Task<string> StagePendingReleaseAsync(string fileName)
    {
        string releasePath = Path.Combine(root, fileName);
        File.WriteAllText(releasePath, "{\"TagName\":\"v2.0.0\"}");
        var events = new List<string>();

        UpdateStatus status = await AutomaticUpdater.CheckForUpdatesCoreAsync(
            throttle: false,
            updaterPath: Path.Combine(appDir, "Updater.exe"),
            fileExists: _ => true,
            startUpdater: _ => new FakeUpdaterProcessHandle(_ => Task.CompletedTask, events, exitCode: 0),
            checkEditorFilesAsync: _ => Task.FromResult(UpdateStatus.AlreadyUpToDate),
            prompts: new UpdatePromptCallbacks(),
            releasePath: releasePath,
            workingDirectory: appDir,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(UpdateStatus.Downloaded, status);
        Assert.Equal(releasePath, AutomaticUpdater.PendingReleasePath);
        return releasePath;
    }

    [Fact]
    public async Task DiscardPendingRelease_ClearsPendingPathAndDeletesTempFile()
    {
        string releasePath = await StagePendingReleaseAsync("discard_me.json");
        Assert.True(File.Exists(releasePath));

        AutomaticUpdater.DiscardPendingRelease();

        Assert.Null(AutomaticUpdater.PendingReleasePath);
        Assert.False(File.Exists(releasePath));

        // Second discard is a safe no-op.
        AutomaticUpdater.DiscardPendingRelease();
        Assert.Null(AutomaticUpdater.PendingReleasePath);
    }

    [Fact]
    public async Task CloseForUpdateWithLifecycle_PreservesPendingReleaseOnDeferredClose_AndLaunchesWhenClosed()
    {
        string releasePath = await StagePendingReleaseAsync("deferred_update.json");
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();

        AutomaticUpdater.CloseForUpdateWithLifecycle(
            isFormUnavailable: () => false,
            closeForm: () => lifecycle.BeginDeferredClose(),
            lifecycleCoordinator: lifecycle);

        Assert.Null(AutomaticUpdater.PendingReleasePath);
        Assert.Equal(ShutdownState.DeferringClose, lifecycle.State);
        Assert.Equal(releasePath, lifecycle.PendingUpdateReleasePath);
        Assert.True(File.Exists(releasePath));

        int closeInvocations = 0;
        Assert.True(lifecycle.CompleteDeferredClose(
            invokeClose: () =>
            {
                closeInvocations++;
                lifecycle.MarkClosing();
            },
            isUiDisposed: () => false));
        Assert.Equal(1, closeInvocations);
        Assert.Equal(ShutdownState.Closing, lifecycle.State);
        Assert.True(File.Exists(releasePath));

        string launchedPath = null;
        int launchCount = 0;
        Assert.True(lifecycle.TryLaunchPendingUpdate(path =>
        {
            launchCount++;
            launchedPath = path;
        }));
        Assert.Equal(1, launchCount);
        Assert.Equal(releasePath, launchedPath);
        Assert.True(File.Exists(releasePath));
    }

    [Fact]
    public async Task CloseForUpdateWithLifecycle_DeletesPendingRelease_WhenCloseCanceledOrFormUnavailableOrShuttingDown()
    {
        // Case 1: FormClosing leaves State == Idle (close canceled)
        string canceledPath = await StagePendingReleaseAsync("close_canceled.json");
        using (var lifecycle = new MainFormAsyncLifecycleCoordinator())
        {
            AutomaticUpdater.CloseForUpdateWithLifecycle(
                isFormUnavailable: () => false,
                closeForm: () => { },
                lifecycleCoordinator: lifecycle);

            Assert.Null(AutomaticUpdater.PendingReleasePath);
            Assert.Null(lifecycle.PendingUpdateReleasePath);
            Assert.False(File.Exists(canceledPath));
        }

        // Case 2: Form unavailable / disposed
        string disposedPath = await StagePendingReleaseAsync("form_disposed.json");
        using (var lifecycle = new MainFormAsyncLifecycleCoordinator())
        {
            int closeCalls = 0;
            AutomaticUpdater.CloseForUpdateWithLifecycle(
                isFormUnavailable: () => true,
                closeForm: () => closeCalls++,
                lifecycleCoordinator: lifecycle);

            Assert.Equal(0, closeCalls);
            Assert.Null(AutomaticUpdater.PendingReleasePath);
            Assert.Null(lifecycle.PendingUpdateReleasePath);
            Assert.False(File.Exists(disposedPath));
        }

        // Case 3: Lifecycle already shutting down
        string shuttingDownPath = await StagePendingReleaseAsync("shutting_down.json");
        using (var lifecycle = new MainFormAsyncLifecycleCoordinator())
        {
            lifecycle.CancelShutdown();
            int closeCalls = 0;
            AutomaticUpdater.CloseForUpdateWithLifecycle(
                isFormUnavailable: () => false,
                closeForm: () => closeCalls++,
                lifecycleCoordinator: lifecycle);

            Assert.Equal(0, closeCalls);
            Assert.Null(AutomaticUpdater.PendingReleasePath);
            Assert.Null(lifecycle.PendingUpdateReleasePath);
            Assert.False(File.Exists(shuttingDownPath));
        }
    }

    [Fact]
    public async Task CheckForUpdatesNowCoreAsync_DiscardsPendingRelease_OnCancelShutdownOrDisposal()
    {
        // Case 1: Cancellation requested after UpdateStatus.Downloaded
        string canceledPath = await StagePendingReleaseAsync("now_canceled.json");
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
        {
            int closeCalls = 0;
            await AutomaticUpdater.CheckForUpdatesNowCoreAsync(
                checkForUpdatesAsync: _ =>
                {
                    cts.Cancel();
                    return Task.FromResult(UpdateStatus.Downloaded);
                },
                isFormUnavailable: () => false,
                closeForUpdate: () => closeCalls++,
                prompts: new UpdatePromptCallbacks(),
                cancellationToken: cts.Token);

            Assert.Equal(0, closeCalls);
            Assert.Null(AutomaticUpdater.PendingReleasePath);
            Assert.False(File.Exists(canceledPath));
        }

        // Case 2: Lifecycle shutdown requested after UpdateStatus.Downloaded
        string shutdownPath = await StagePendingReleaseAsync("now_shutdown.json");
        using (var lifecycle = new MainFormAsyncLifecycleCoordinator())
        {
            int closeCalls = 0;
            await AutomaticUpdater.CheckForUpdatesNowCoreAsync(
                checkForUpdatesAsync: _ =>
                {
                    lifecycle.CancelShutdown();
                    return Task.FromResult(UpdateStatus.Downloaded);
                },
                isFormUnavailable: () => false,
                closeForUpdate: () => closeCalls++,
                lifecycleCoordinator: lifecycle,
                prompts: new UpdatePromptCallbacks(),
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(0, closeCalls);
            Assert.Null(AutomaticUpdater.PendingReleasePath);
            Assert.False(File.Exists(shutdownPath));
        }

        // Case 3: Form disposed after UpdateStatus.Downloaded
        string disposedPath = await StagePendingReleaseAsync("now_disposed.json");
        {
            int closeCalls = 0;
            await AutomaticUpdater.CheckForUpdatesNowCoreAsync(
                checkForUpdatesAsync: _ => Task.FromResult(UpdateStatus.Downloaded),
                isFormUnavailable: () => true,
                closeForUpdate: () => closeCalls++,
                prompts: new UpdatePromptCallbacks(),
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(0, closeCalls);
            Assert.Null(AutomaticUpdater.PendingReleasePath);
            Assert.False(File.Exists(disposedPath));
        }
    }
}
