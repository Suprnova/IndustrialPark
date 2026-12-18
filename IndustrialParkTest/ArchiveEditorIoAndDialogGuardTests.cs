using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveEditorIoAndDialogGuardTests
{
    private sealed class DelegateRawAssetFileLoader(Func<string, CancellationToken, Task<byte[]>> readFunc) : IRawAssetFileLoader
    {
        public Task<byte[]> ReadAllBytesAsync(string filePath, CancellationToken cancellationToken = default) =>
            readFunc(filePath, cancellationToken);
    }

    private sealed class MinimalSettingsTarget(Action onLoadNameRepository) : ISettingsWorkspaceTarget
    {
        public bool ShowAboutOnStartup { get; set; }
        public bool AutosaveOnClose { get; set; }
        public bool AutoloadOnStartup { get; set; }
        public string CurrentProjectPath { get; set; } = string.Empty;
        public bool? CreateBackupWhenSaving { get; set; }
        public bool? ReplaceAssetsOnPaste { get; set; }
        public bool CheckForUpdatesOnStartup { get; set; }
        public DateTime LastCheckedForUpdate { get; set; }
        public bool DrawOnlyFirstMinf { get; set; }
        public bool RenderBasedOnLodt { get; set; }
        public bool RenderBasedOnPipt { get; set; }
        public bool DrawMvptsAsPoints { get; set; }
        public bool DontDrawInvisible { get; set; }
        public bool ShowToolbar { get; set; }
        public string[] ToolbarAssetTypes { get; set; } = [];
        public void ApplyToolbarAssetTypes(string[] toolbarAssetTypes) => ToolbarAssetTypes = [.. toolbarAssetTypes];
        public bool PersistentShinies { get; set; }
        public TemplateNameCase TemplateCase { get; set; }
        public bool LegacyAssetIDFormat { get; set; }
        public bool LegacyAssetTypeFormat { get; set; }
        public bool DiscordRichPresence { get; set; }
        public bool AlwaysListAllAssets { get; set; }
        public bool RotationGizmoLocalAxis { get; set; }
        public bool EnableAssetToolButtons { get; set; }
        public bool AutoDockArchiveEditors { get; set; }
        public bool AutoDockAssetEditors { get; set; }
        public bool AutoDockSelectedAssetEditors { get; set; }
        public bool GizmoCones { get; set; }
        public bool WireframeWidgets { get; set; }
        public bool Fog { get; set; }
        public RendererColors Colors { get; set; } = new();
        public int DockLeftSizeInit { get; set; }
        public int DockRightSizeInit { get; set; }
        public int DockLeftSizeSave { get; set; }
        public int DockRightSizeSave { get; set; }
        public string Pcsx2Path { get; set; } = string.Empty;
        public string[] RecentBuildIsoGamePaths { get; set; } = [];
        public string DolphinPath { get; set; } = string.Empty;
        public float CameraSpeed { get; set; }
        public float CameraSpeedRot { get; set; }
        public bool ShowEditorsWhenLoadingProject { get; set; }
        public int FlyModeCursor { get; set; }
        public bool TranslucentWhenOutOfFocus { get; set; }
        public SystemColorMode ColorMode { get; set; }
        public bool PersistentNameRepository { get; set; }
        public int LoadNameRepositoryCalls { get; private set; }
        public void LoadNameRepository()
        {
            LoadNameRepositoryCalls++;
            onLoadNameRepository?.Invoke();
        }

        public IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> DefaultKeyBindings { get; set; } =
            [(KeyboardAction.Copy, new MainForm.KeyBinding(Keys.C, Keys.Control))];
        public List<(KeyboardAction Action, MainForm.KeyBinding Binding)> AppliedKeyBindings { get; } = [];
        public List<(KeyboardAction Action, MainForm.KeyBinding Binding)> GetUserKeyBindings() => [.. AppliedKeyBindings];
        public void SetKeyBinding(KeyboardAction action, MainForm.KeyBinding binding) => AppliedKeyBindings.Add((action, binding));
        public List<string> AddedRecentArchives { get; } = [];
        public string[] RecentArchivePaths => [.. AddedRecentArchives];
        public void AddRecentArchivePath(string path) => AddedRecentArchives.Add(path);
        public void OpenStartupArchive(string archivePath) { }
        public void OpenStartupBanner(string bannerPath) { }
    }

    private static string CreateTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ip_guard_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch
        {
        }
    }

    #region NameRepository Persistence

    [Fact]
    public async Task NameRepository_Save_HandlesConcurrentMutationsAndConcurrentSavesWithoutThrowing()
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "name_repository.json");
        try
        {
            var repo = new NameRepository { Persistent = true };
            for (uint i = 0; i < 100; i++)
                repo.Add(i, $"initial_{i}");

            CancellationToken ct = TestContext.Current.CancellationToken;
            using var stopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            Task mutator1 = Task.Run(() =>
            {
                for (uint i = 0; i < 500 && !stopCts.IsCancellationRequested; i++)
                {
                    repo.Add(1000 + i, $"added_{i}");
                    if (i > 10)
                        repo.Remove(1000 + i - 10);
                }
            }, ct);

            Task mutator2 = Task.Run(() =>
            {
                for (uint i = 0; i < 500 && !stopCts.IsCancellationRequested; i++)
                    repo.Add(2000 + (i % 50), $"updated_{i}");
            }, ct);

            Task saver1 = Task.Run(() =>
            {
                for (int i = 0; i < 20 && !stopCts.IsCancellationRequested; i++)
                    repo.Save(repoPath);
            }, ct);

            Task saver2 = Task.Run(() =>
            {
                for (int i = 0; i < 20 && !stopCts.IsCancellationRequested; i++)
                    repo.Save(repoPath);
            }, ct);

            await Task.WhenAll(mutator1, mutator2, saver1, saver2);

            Assert.True(File.Exists(repoPath));
            string json = await File.ReadAllTextAsync(repoPath, ct);
            var parsed = JsonConvert.DeserializeObject<Dictionary<uint, string>>(json);
            Assert.NotNull(parsed);
            Assert.NotEmpty(parsed);

            string[] leftoverTempFiles = Directory.GetFiles(tempDir, "*.tmp");
            Assert.Empty(leftoverTempFiles);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void NameRepository_SaveAndLoad_RoundTripsEntries()
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "name_repository.json");
        try
        {
            var writer = new NameRepository { Persistent = true };
            writer.Add(0x12345678u, "HERO_MODEL");
            writer.Add(0xAABBCCDDu, "LEVEL_TRIG");
            writer.Save(repoPath);

            var reader = new NameRepository { Persistent = true };
            var errors = new List<string>();
            reader.Load(repoPath, errors.Add);

            Assert.Empty(errors);
            Assert.Equal("HERO_MODEL", reader.Get(0x12345678u));
            Assert.Equal("LEVEL_TRIG", reader.Get(0xAABBCCDDu));
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Theory]
    [InlineData("{not valid json", true)]
    [InlineData("{\"1\": \"truncated_value", true)]
    [InlineData("null", false)]
    public void NameRepository_Load_RecoversFromCorruptTruncatedOrNullJson(string jsonContent, bool expectLoggedError)
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "name_repository.json");
        try
        {
            File.WriteAllText(repoPath, jsonContent);

            var repo = new NameRepository { Persistent = true };
            repo.Add(0x00000042u, "EXISTING_ASSET");
            var errors = new List<string>();

            repo.Load(repoPath, errors.Add);

            Assert.Equal("EXISTING_ASSET", repo.Get(0x00000042u));
            if (expectLoggedError)
                Assert.Single(errors);
            else
                Assert.Empty(errors);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void NameRepository_Load_LogsAndRecoversOnUnreadableFile()
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "name_repository.json");
        try
        {
            File.WriteAllText(repoPath, "{\"1\": \"ASSET_ONE\"}");
            var repo = new NameRepository { Persistent = true };
            var errors = new List<string>();

            if (OperatingSystem.IsWindows())
            {
                using var exclusiveLock = new FileStream(repoPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                repo.Load(repoPath, errors.Add);
            }
            else
            {
                File.SetUnixFileMode(repoPath, UnixFileMode.None);
                try
                {
                    repo.Load(repoPath, errors.Add);
                }
                finally
                {
                    File.SetUnixFileMode(repoPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
            }

            Assert.Single(errors);
            Assert.Equal("0x00000001", repo.Get(1u));
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Theory]
    [InlineData("{corrupt json")]
    [InlineData("{\"1\": \"truncated")]
    [InlineData("null")]
    public void SettingsAndProjectCoordinator_ApplySettings_ContinuesWhenNameRepositoryJsonIsInvalid(string jsonContent)
    {
        string tempDir = CreateTempDirectory();
        string repoPath = Path.Combine(tempDir, "name_repository.json");
        try
        {
            File.WriteAllText(repoPath, jsonContent);

            var repo = new NameRepository { Persistent = true };
            var errors = new List<string>();
            var target = new MinimalSettingsTarget(() =>
            {
                repo.Persistent = true;
                repo.Load(repoPath, errors.Add);
            });

            var expectedBinding = new MainForm.KeyBinding(Keys.F5, Keys.Control);
            var settings = new IPSettings
            {
                PersistentNameRepository = true,
                UserKeyBindings = [(KeyboardAction.Paste, expectedBinding)],
                recentArchivePaths = ["C:\\levels\\hb01.hip", "C:\\levels\\bb01.hop"],
            };

            var coordinator = new SettingsAndProjectCoordinator();
            coordinator.ApplySettings(settings, target);

            Assert.Equal(1, target.LoadNameRepositoryCalls);
            Assert.Single(target.AppliedKeyBindings);
            Assert.Equal((KeyboardAction.Paste, expectedBinding), target.AppliedKeyBindings[0]);
            Assert.Equal(["C:\\levels\\hb01.hip", "C:\\levels\\bb01.hop"], target.AddedRecentArchives);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    #endregion

    #region ArchiveEditorAsyncGuard.TrySetClipboardText

    [Fact]
    public void AsyncGuard_TrySetClipboardText_InvokesSetterAndReturnsTrueForValidText()
    {
        string captured = null;

        bool succeeded = ArchiveEditorAsyncGuard.TrySetClipboardText(
            "\"ASSET_A\", \"ASSET_B\"",
            out string errorMessage,
            text => captured = text);

        Assert.True(succeeded);
        Assert.Null(errorMessage);
        Assert.Equal("\"ASSET_A\", \"ASSET_B\"", captured);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AsyncGuard_TrySetClipboardText_RejectsNullOrEmptyWithoutInvokingSetter(string text)
    {
        bool invoked = false;

        bool succeeded = ArchiveEditorAsyncGuard.TrySetClipboardText(
            text,
            out string errorMessage,
            _ => invoked = true);

        Assert.False(succeeded);
        Assert.False(invoked);
        Assert.False(string.IsNullOrWhiteSpace(errorMessage));
    }

    [Fact]
    public void AsyncGuard_TrySetClipboardText_CatchesSetterExceptionAndReturnsErrorMessage()
    {
        bool succeeded = ArchiveEditorAsyncGuard.TrySetClipboardText(
            "[{\"EventReceiveID\":1}]",
            out string errorMessage,
            _ => throw new ExternalException("Requested Clipboard operation did not succeed."));

        Assert.False(succeeded);
        Assert.Contains("Clipboard operation did not succeed", errorMessage, StringComparison.Ordinal);
    }

    #endregion

    #region Single-File RawAssetFileLoaderHelper

    [Fact]
    public async Task RawAssetFileLoaderHelper_SingleFileLoad_ReturnsDataOnSuccess()
    {
        byte[] expected = [0xDE, 0xAD, 0xBE, 0xEF];
        var loader = new DelegateRawAssetFileLoader((_, _) => Task.FromResult(expected));

        RawAssetFileLoadResult result = await RawAssetFileLoaderHelper.LoadFilesAsync(
            ["C:\\raw\\mesh.dff"],
            loader,
            TestContext.Current.CancellationToken);

        Assert.Empty(result.Errors);
        RawAssetFileLoadEntry entry = Assert.Single(result.LoadedFiles);
        Assert.Equal("C:\\raw\\mesh.dff", entry.FilePath);
        Assert.Equal(expected, entry.Data);
    }

    [Fact]
    public async Task RawAssetFileLoaderHelper_SingleFileLoad_CollectsErrorWithoutThrowing()
    {
        var loader = new DelegateRawAssetFileLoader((_, _) =>
            Task.FromException<byte[]>(new IOException("The file is locked by another process.")));

        RawAssetFileLoadResult result = await RawAssetFileLoaderHelper.LoadFilesAsync(
            ["C:\\raw\\locked.raw"],
            loader,
            TestContext.Current.CancellationToken);

        Assert.Empty(result.LoadedFiles);
        RawAssetFileLoadError error = Assert.Single(result.Errors);
        Assert.Equal("C:\\raw\\locked.raw", error.FilePath);
        Assert.IsType<IOException>(error.Error);
        Assert.Contains("locked", error.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RawAssetFileLoaderHelper_SingleFileLoad_PropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        var loader = new DelegateRawAssetFileLoader(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return [0x01];
        });

        Task<RawAssetFileLoadResult> loadTask = RawAssetFileLoaderHelper.LoadFilesAsync(
            ["C:\\raw\\slow.raw"],
            loader,
            cts.Token);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loadTask);
    }

    #endregion

    #region Dialog Disposed-CTS Import Guards & Vertex Color Preview

    private sealed class TestableAssetHeader(IRawAssetFileLoader loader)
        : AssetHeader(GameVersion.BFBB, Platform.GameCube, loader)
    {
        public void SimulateClose() => OnFormClosed(new FormClosedEventArgs(CloseReason.UserClosing));
    }

    private sealed class TestableAddMultipleAssets(IRawAssetFileLoader loader)
        : AddMultipleAssets(GameVersion.BFBB, Platform.GameCube, loader)
    {
        public void SimulateClose() => OnFormClosed(new FormClosedEventArgs(CloseReason.UserClosing));
    }

    private static void RunOnSta(Action action)
    {
        ExceptionDispatchInfo captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        captured?.Throw();
    }

    [Fact]
    public void RawDataImportGuards_BlockStartWhenLoadingDisposedOrCtsDisposed()
    {
        Assert.True(AssetHeader.CanStartRawDataImport(isLoading: false, isDisposed: false, disposing: false, loadCtsDisposed: false));
        Assert.False(AssetHeader.CanStartRawDataImport(isLoading: true, isDisposed: false, disposing: false, loadCtsDisposed: false));
        Assert.False(AssetHeader.CanStartRawDataImport(isLoading: false, isDisposed: true, disposing: false, loadCtsDisposed: false));
        Assert.False(AssetHeader.CanStartRawDataImport(isLoading: false, isDisposed: false, disposing: true, loadCtsDisposed: false));
        Assert.False(AssetHeader.CanStartRawDataImport(isLoading: false, isDisposed: false, disposing: false, loadCtsDisposed: true));

        Assert.True(AddMultipleAssets.CanStartRawDataImport(isLoading: false, isDisposed: false, disposing: false, loadCtsDisposed: false));
        Assert.False(AddMultipleAssets.CanStartRawDataImport(isLoading: true, isDisposed: false, disposing: false, loadCtsDisposed: false));
        Assert.False(AddMultipleAssets.CanStartRawDataImport(isLoading: false, isDisposed: true, disposing: false, loadCtsDisposed: false));
        Assert.False(AddMultipleAssets.CanStartRawDataImport(isLoading: false, isDisposed: false, disposing: true, loadCtsDisposed: false));
        Assert.False(AddMultipleAssets.CanStartRawDataImport(isLoading: false, isDisposed: false, disposing: false, loadCtsDisposed: true));
    }

    [Fact]
    public void RawDataImportGuards_AbortAfterAwaitWithoutThrowingOnDisposedCts()
    {
        var cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;

        Assert.False(AssetHeader.ShouldAbortRawDataImport(isDisposed: false, disposing: false, loadCtsDisposed: false, token));
        Assert.False(AddMultipleAssets.ShouldAbortRawDataImport(isDisposed: false, disposing: false, loadCtsDisposed: false, token));

        cts.Cancel();
        cts.Dispose();

        Assert.True(AssetHeader.ShouldAbortRawDataImport(isDisposed: false, disposing: false, loadCtsDisposed: true, token));
        Assert.True(AddMultipleAssets.ShouldAbortRawDataImport(isDisposed: false, disposing: false, loadCtsDisposed: true, token));

        // Even with a non-canceled token, loadCtsDisposed alone must abort safely.
        var uncancelledCts = new CancellationTokenSource();
        CancellationToken uncancelledToken = uncancelledCts.Token;
        uncancelledCts.Dispose();

        Assert.True(AssetHeader.ShouldAbortRawDataImport(isDisposed: false, disposing: false, loadCtsDisposed: true, uncancelledToken));
        Assert.True(AddMultipleAssets.ShouldAbortRawDataImport(isDisposed: false, disposing: false, loadCtsDisposed: true, uncancelledToken));
    }

    [Fact]
    public void AssetHeader_ImportRawDataFileAsync_DoesNotThrowWhenClosedDuringOrBeforeLoad()
    {
        RunOnSta(() =>
        {
            TestableAssetHeader dialog = null;
            int readCalls = 0;
            var loader = new DelegateRawAssetFileLoader((_, _) =>
            {
                readCalls++;
                dialog.SimulateClose();
                return Task.FromResult<byte[]>([0x01, 0x02, 0x03]);
            });

            using (dialog = new TestableAssetHeader(loader))
            {
                // Closing during load disposes loadCts before post-await guard runs.
                dialog.ImportRawDataFileAsync("C:\\raw\\asset.bin").GetAwaiter().GetResult();
                Assert.Equal(1, readCalls);

                // Subsequent import after loadCts disposal must exit at the entry guard.
                dialog.ImportRawDataFileAsync("C:\\raw\\asset2.bin").GetAwaiter().GetResult();
                Assert.Equal(1, readCalls);
            }
        });
    }

    [Fact]
    public void AddMultipleAssets_ImportRawDataFilesAsync_DoesNotThrowWhenClosedDuringOrBeforeLoad()
    {
        RunOnSta(() =>
        {
            TestableAddMultipleAssets dialog = null;
            int readCalls = 0;
            var loader = new DelegateRawAssetFileLoader((_, _) =>
            {
                readCalls++;
                dialog.SimulateClose();
                return Task.FromResult<byte[]>([0x04, 0x05]);
            });

            using (dialog = new TestableAddMultipleAssets(loader))
            {
                // Closing during load disposes loadCts before post-await guard runs.
                dialog.ImportRawDataFilesAsync(["C:\\raw\\asset1.bin"]).GetAwaiter().GetResult();
                Assert.Equal(1, readCalls);

                // Subsequent import after loadCts disposal must exit at the entry guard.
                dialog.ImportRawDataFilesAsync(["C:\\raw\\asset2.bin"]).GetAwaiter().GetResult();
                Assert.Equal(1, readCalls);
            }
        });
    }

    [Fact]
    public void ApplyVertexColors_ComputePreviewColor_ScalesAndClampsIncludingExtremeDecimalBounds()
    {
        Assert.Equal(Color.FromArgb(255, 0, 0, 0), ApplyVertexColors.ComputePreviewColor(0m, 0m, 0m));
        Assert.Equal(Color.FromArgb(255, 255, 255, 255), ApplyVertexColors.ComputePreviewColor(1m, 1m, 1m));
        Assert.Equal(Color.FromArgb(255, 127, 63, 191), ApplyVertexColors.ComputePreviewColor(0.5m, 0.25m, 0.75m));
        Assert.Equal(Color.FromArgb(255, 0, 255, 127), ApplyVertexColors.ComputePreviewColor(-1.5m, 2.5m, 0.5m));
        Assert.Equal(Color.FromArgb(255, 0, 255, 127), ApplyVertexColors.ComputePreviewColor(decimal.MinValue, decimal.MaxValue, 0.5m));
    }

    #endregion
}
