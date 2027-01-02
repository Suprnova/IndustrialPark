using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Models;
using Newtonsoft.Json;
using SharpDX;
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

    #region ShellAndClipboardHelper.TrySetClipboardText

    [Fact]
    public void AsyncGuard_TrySetClipboardText_InvokesSetterAndReturnsTrueForValidText()
    {
        string captured = null;

        bool succeeded = ShellAndClipboardHelper.TrySetClipboardText(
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

        bool succeeded = ShellAndClipboardHelper.TrySetClipboardText(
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
        bool succeeded = ShellAndClipboardHelper.TrySetClipboardText(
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
    public void AssetHeader_Dispose_CancelsAndDisposesLoadCtsIdempotentlyForUnshownAndClosedDialogs()
    {
        RunOnSta(() =>
        {
            var loader = new DelegateRawAssetFileLoader((_, _) => Task.FromResult<byte[]>([0x01]));

            // Unshown dialog disposed directly must cancel and dispose loadCts, and tolerate repeated Dispose().
            var unshown = new TestableAssetHeader(loader);
            CancellationToken unshownToken = unshown.LoadCancellationToken;
            Assert.False(unshownToken.IsCancellationRequested);
            Assert.False(unshown.IsLoadCtsDisposed);

            unshown.Dispose();
            Assert.True(unshownToken.IsCancellationRequested);
            Assert.True(unshown.IsLoadCtsDisposed);
            Assert.Throws<ObjectDisposedException>(() => _ = unshown.LoadCancellationToken);
            Assert.Null(Record.Exception(() => unshown.Dispose()));

            // Dialog closed via OnFormClosed and then disposed via using must not throw ObjectDisposedException.
            var closed = new TestableAssetHeader(loader);
            CancellationToken closedToken = closed.LoadCancellationToken;
            closed.SimulateClose();
            Assert.True(closedToken.IsCancellationRequested);
            Assert.True(closed.IsLoadCtsDisposed);
            Assert.Throws<ObjectDisposedException>(() => _ = closed.LoadCancellationToken);
            Assert.Null(Record.Exception(() => closed.Dispose()));
        });
    }

    [Fact]
    public void AddMultipleAssets_Dispose_CancelsAndDisposesLoadCtsIdempotentlyForUnshownAndClosedDialogs()
    {
        RunOnSta(() =>
        {
            var loader = new DelegateRawAssetFileLoader((_, _) => Task.FromResult<byte[]>([0x01]));

            // Unshown dialog disposed directly must cancel and dispose loadCts, and tolerate repeated Dispose().
            var unshown = new TestableAddMultipleAssets(loader);
            CancellationToken unshownToken = unshown.LoadCancellationToken;
            Assert.False(unshownToken.IsCancellationRequested);
            Assert.False(unshown.IsLoadCtsDisposed);

            unshown.Dispose();
            Assert.True(unshownToken.IsCancellationRequested);
            Assert.True(unshown.IsLoadCtsDisposed);
            Assert.Throws<ObjectDisposedException>(() => _ = unshown.LoadCancellationToken);
            Assert.Null(Record.Exception(() => unshown.Dispose()));

            // Dialog closed via OnFormClosed and then disposed via using must not throw ObjectDisposedException.
            var closed = new TestableAddMultipleAssets(loader);
            CancellationToken closedToken = closed.LoadCancellationToken;
            closed.SimulateClose();
            Assert.True(closedToken.IsCancellationRequested);
            Assert.True(closed.IsLoadCtsDisposed);
            Assert.Throws<ObjectDisposedException>(() => _ = closed.LoadCancellationToken);
            Assert.Null(Record.Exception(() => closed.Dispose()));
        });
    }

    [Fact]
    public void AssetHeader_ConfirmationState_RequiresValidAssetTypeForNewAssetAndPreservesEditMode()
    {
        RunOnSta(() =>
        {
            var loader = new DelegateRawAssetFileLoader((_, _) => Task.FromResult<byte[]>([0xAA, 0xBB]));
            using (var dialog = new TestableAssetHeader(loader))
            {
                var buttonOK = (Button)dialog.Controls.Find("buttonOK", true).Single();
                var comboBox = (ComboBox)dialog.Controls.Find("comboBoxAssetTypes", true).Single();
                var textBoxAssetID = (TextBox)dialog.Controls.Find("textBoxAssetID", true).Single();
                var textBoxChecksum = (TextBox)dialog.Controls.Find("textBoxChecksum", true).Single();

                Assert.False(buttonOK.Enabled);
                Assert.Equal("0x00000000", textBoxChecksum.Text);

                // Importing raw data without selecting an asset type must keep OK disabled.
                dialog.ImportRawDataFileAsync("C:\\raw\\asset.bin").GetAwaiter().GetResult();
                Assert.False(buttonOK.Enabled);

                // Selecting a valid known asset type enables OK.
                comboBox.SelectedItem = comboBox.Items.OfType<AssetTypeContainer>().First(c => c.assetType?.AssetType == AssetType.SimpleObject);
                Assert.True(buttonOK.Enabled);

                // Invalid Asset ID hex text disables OK; valid hex text restores it.
                textBoxAssetID.Text = "0xZZZZ";
                Assert.False(buttonOK.Enabled);
                textBoxAssetID.Text = "0x1234ABCD";
                Assert.True(buttonOK.Enabled);

                // Invalid Checksum hex text disables OK; valid high-bit hex text restores it.
                textBoxChecksum.Text = "0x";
                Assert.False(buttonOK.Enabled);
                textBoxChecksum.Text = "0x80000000";
                Assert.True(buttonOK.Enabled);

                // Clearing selection disables OK again without entering Custom mode.
                comboBox.SelectedIndex = -1;
                Assert.False(buttonOK.Enabled);

                // Switching to Custom mode enables OK.
                comboBox.SelectedItem = "Custom";
                Assert.True(buttonOK.Enabled);
            }

            // Existing-record edit mode must keep OK enabled on open and gate OK on hex validity.
            var existingRecord = new AssetRecord("existing_simp", AssetType.SimpleObject, AssetFlags.SourceFile, [0x01, 0x02], GameVersion.BFBB, Platform.GameCube);
            using (var editDialog = new AssetHeader(existingRecord, GameVersion.BFBB, Platform.GameCube))
            {
                var buttonOK = (Button)editDialog.Controls.Find("buttonOK", true).Single();
                var textBoxAssetID = (TextBox)editDialog.Controls.Find("textBoxAssetID", true).Single();
                var textBoxChecksum = (TextBox)editDialog.Controls.Find("textBoxChecksum", true).Single();
                Assert.True(buttonOK.Enabled);

                textBoxAssetID.Text = "not-hex";
                Assert.False(buttonOK.Enabled);
                textBoxAssetID.Text = "0xCAFEBABE";
                Assert.True(buttonOK.Enabled);

                textBoxChecksum.Text = "100000000";
                Assert.False(buttonOK.Enabled);
                textBoxChecksum.Text = "0xFFFFFFFF";
                Assert.True(buttonOK.Enabled);
            }
        });
    }

    [Fact]
    public void AddMultipleAssets_BuildRecords_ThrowsWithoutValidTypeAndKeepsButtonOkSyncedAcrossTypeChanges()
    {
        RunOnSta(() =>
        {
            var loader = new DelegateRawAssetFileLoader((_, _) => Task.FromResult<byte[]>([0x10, 0x20]));
            using var dialog = new TestableAddMultipleAssets(loader);

            var buttonOK = (Button)dialog.Controls.Find("buttonOK", true).Single();
            var comboBox = (ComboBox)dialog.Controls.Find("comboBoxAssetTypes", true).Single();
            var listBox = (ListBox)dialog.Controls.Find("listBox1", true).Single();
            var customTypeText = (TextBox)dialog.Controls.Find("customTypeText", true).Single();

            Assert.False(buttonOK.Enabled);

            // Importing files without selecting a type must keep OK disabled and reject BuildRecords.
            dialog.ImportRawDataFilesAsync(["C:\\raw\\walk.anm"]).GetAwaiter().GetResult();
            Assert.False(buttonOK.Enabled);
            Assert.Equal(["walk"], listBox.Items.Cast<string>().ToArray());
            Assert.Throws<InvalidOperationException>(() => dialog.BuildRecords(GameVersion.BFBB, Platform.GameCube));

            // Selecting Animation enables OK, restores extension, and builds Animation records.
            comboBox.SelectedItem = AssetType.Animation;
            Assert.True(buttonOK.Enabled);
            Assert.Equal(["walk.anm"], listBox.Items.Cast<string>().ToArray());
            List<AssetRecord> animRecords = dialog.BuildRecords(GameVersion.BFBB, Platform.GameCube);
            Assert.Single(animRecords);
            Assert.Equal(AssetType.Animation, animRecords[0].AssetType);
            Assert.Equal("walk.anm", animRecords[0].AssetName);

            // Clearing selection disables OK and rejects BuildRecords again.
            comboBox.SelectedIndex = -1;
            Assert.False(buttonOK.Enabled);
            Assert.Throws<InvalidOperationException>(() => dialog.BuildRecords(GameVersion.BFBB, Platform.GameCube));

            // Switching to Custom mode enables OK, strips extension, and builds custom-type records.
            comboBox.SelectedItem = "Custom";
            customTypeText.Text = "TEST";
            Assert.True(buttonOK.Enabled);
            Assert.Equal(["walk"], listBox.Items.Cast<string>().ToArray());
            List<AssetRecord> customRecords = dialog.BuildRecords(GameVersion.BFBB, Platform.GameCube);
            Assert.Single(customRecords);
            Assert.Equal("TEST", customRecords[0].CustomAssetTypeCode);
            Assert.Equal("walk", customRecords[0].AssetName);
        });
    }

    [Fact]
    public void ApplyVertexColors_ComputePreviewColor_ScalesAndClampsIncludingExtremeDecimalBounds()
    {
        Assert.Equal(System.Drawing.Color.FromArgb(255, 0, 0, 0), ApplyVertexColors.ComputePreviewColor(0m, 0m, 0m));
        Assert.Equal(System.Drawing.Color.FromArgb(255, 255, 255, 255), ApplyVertexColors.ComputePreviewColor(1m, 1m, 1m));
        Assert.Equal(System.Drawing.Color.FromArgb(255, 127, 63, 191), ApplyVertexColors.ComputePreviewColor(0.5m, 0.25m, 0.75m));
        Assert.Equal(System.Drawing.Color.FromArgb(255, 0, 255, 127), ApplyVertexColors.ComputePreviewColor(-1.5m, 2.5m, 0.5m));
        Assert.Equal(System.Drawing.Color.FromArgb(255, 0, 255, 127), ApplyVertexColors.ComputePreviewColor(decimal.MinValue, decimal.MaxValue, 0.5m));
    }

    #endregion

    #region BuildCollTree Tag Parsing

    [Theory]
    [InlineData("COLLTREE_31", CollTreeVersion.COLLTREE_31)]
    [InlineData("COLLTREE_36", CollTreeVersion.COLLTREE_36)]
    [InlineData("COLLTREE_36_SORTTRIANGLES", CollTreeVersion.COLLTREE_36_SORTTRIANGLES)]
    public void BuildCollTree_TryParseCollTreeVersionTag_ParsesValidTags(string tag, CollTreeVersion expected)
    {
        bool parsed = ArchiveEditor.TryParseCollTreeVersionTag(tag, out CollTreeVersion actual);

        Assert.True(parsed);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("NONE")]
    [InlineData("INVALID_VERSION")]
    [InlineData("999")]
    public void BuildCollTree_TryParseCollTreeVersionTag_RejectsInvalidOrMissingTags(object tag)
    {
        bool parsed = ArchiveEditor.TryParseCollTreeVersionTag(tag, out CollTreeVersion actual);

        Assert.False(parsed);
        Assert.Equal(default, actual);
    }

    [Fact]
    public void BuildCollTree_TryParseCollTreeVersion_RejectsNullAndNonMenuItemSenders()
    {
        Assert.False(ArchiveEditor.TryParseCollTreeVersion(null, out _));
        Assert.False(ArchiveEditor.TryParseCollTreeVersion("COLLTREE_31", out _));
        Assert.False(ArchiveEditor.TryParseCollTreeVersion(new object(), out _));
    }

    #endregion

    #region Post-Modal Archive-Swap Guards

    [Fact]
    public void ResolveAssetHeaderWithArchiveGuard_ReturnsRecord_WhenArchiveRemainsStable()
    {
        var originalArchive = new object();
        object currentArchive = originalArchive;
        var expectedRecord = new AssetRecord("TEST_TRIG", AssetType.Trigger, AssetFlags.SourceVirtual, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);

        AssetRecord actual = ArchiveEditor.ResolveAssetHeaderWithArchiveGuard(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: false,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: originalArchive),
            showInitialHeaderDialog: () => expectedRecord,
            requiresOverwriteConfirmation: _ => false,
            showOverwriteDialog: _ => DialogResult.Cancel,
            showRetryHeaderDialog: r => r,
            confirmAssetTypes: _ => true);

        Assert.Same(expectedRecord, actual);
    }

    [Fact]
    public void ResolveAssetHeaderWithArchiveGuard_Aborts_WhenArchiveSwapsDuringInitialHeaderDialog()
    {
        var originalArchive = new object();
        object currentArchive = originalArchive;
        bool overwritePromptCalled = false;
        bool confirmTypesCalled = false;
        var candidate = new AssetRecord("TEST_TRIG", AssetType.Trigger, AssetFlags.SourceVirtual, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);

        AssetRecord actual = ArchiveEditor.ResolveAssetHeaderWithArchiveGuard(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: false,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: originalArchive),
            showInitialHeaderDialog: () =>
            {
                currentArchive = new object();
                return candidate;
            },
            requiresOverwriteConfirmation: _ =>
            {
                overwritePromptCalled = true;
                return true;
            },
            showOverwriteDialog: _ => DialogResult.Yes,
            showRetryHeaderDialog: r => r,
            confirmAssetTypes: _ =>
            {
                confirmTypesCalled = true;
                return true;
            });

        Assert.Null(actual);
        Assert.False(overwritePromptCalled);
        Assert.False(confirmTypesCalled);
    }

    [Fact]
    public void ResolveAssetHeaderWithArchiveGuard_Aborts_WhenArchiveSwapsDuringOverwriteMessageBox()
    {
        var originalArchive = new object();
        object currentArchive = originalArchive;
        bool retryDialogCalled = false;
        bool confirmTypesCalled = false;
        var candidate = new AssetRecord("TEST_TRIG", AssetType.Trigger, AssetFlags.SourceVirtual, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);

        AssetRecord actual = ArchiveEditor.ResolveAssetHeaderWithArchiveGuard(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: false,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: originalArchive),
            showInitialHeaderDialog: () => candidate,
            requiresOverwriteConfirmation: _ => true,
            showOverwriteDialog: _ =>
            {
                currentArchive = null;
                return DialogResult.Yes;
            },
            showRetryHeaderDialog: r =>
            {
                retryDialogCalled = true;
                return r;
            },
            confirmAssetTypes: _ =>
            {
                confirmTypesCalled = true;
                return true;
            });

        Assert.Null(actual);
        Assert.False(retryDialogCalled);
        Assert.False(confirmTypesCalled);
    }

    [Fact]
    public void ResolveAssetHeaderWithArchiveGuard_Aborts_WhenArchiveSwapsDuringRetryHeaderDialogOrConfirmTypes()
    {
        var originalArchive = new object();
        object currentArchive = originalArchive;
        var candidate = new AssetRecord("TEST_TRIG", AssetType.Trigger, AssetFlags.SourceVirtual, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
        bool confirmCalledOnRetrySwap = false;

        AssetRecord retrySwapResult = ArchiveEditor.ResolveAssetHeaderWithArchiveGuard(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: false,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: originalArchive),
            showInitialHeaderDialog: () => candidate,
            requiresOverwriteConfirmation: _ => true,
            showOverwriteDialog: _ => DialogResult.No,
            showRetryHeaderDialog: r =>
            {
                currentArchive = new object();
                return r;
            },
            confirmAssetTypes: _ =>
            {
                confirmCalledOnRetrySwap = true;
                return true;
            });

        Assert.Null(retrySwapResult);
        Assert.False(confirmCalledOnRetrySwap);

        currentArchive = originalArchive;
        AssetRecord confirmSwapResult = ArchiveEditor.ResolveAssetHeaderWithArchiveGuard(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: false,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: originalArchive),
            showInitialHeaderDialog: () => candidate,
            requiresOverwriteConfirmation: _ => false,
            showOverwriteDialog: _ => DialogResult.Cancel,
            showRetryHeaderDialog: r => r,
            confirmAssetTypes: _ =>
            {
                currentArchive = new object();
                return true;
            });

        Assert.Null(confirmSwapResult);
    }

    #endregion

    #region Null-Archive Selection Removal Guard

    [Fact]
    public void TryBuildSelectionWithoutAsset_ReturnsFalseWithoutThrowing_WhenArchiveOrAssetIdIsNull()
    {
        var host = AssetHost.FromLegacy(new AssetSIMP("trig_1", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube);

        bool nullArchiveResult = ArchiveEditor.TryBuildSelectionWithoutAsset(
            archive: null,
            assetID: host.AssetID,
            selectedHosts: [host],
            out List<AssetHost> updatedWhenNullArchive);

        Assert.False(nullArchiveResult);
        Assert.Null(updatedWhenNullArchive);

        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, string.Empty, true, false, host: HeadlessArchiveHost.Instance);
        try
        {
            bool nullIdResult = ArchiveEditor.TryBuildSelectionWithoutAsset(
                archive: archive,
                assetID: null,
                selectedHosts: [host],
                out List<AssetHost> updatedWhenNullId);

            Assert.False(nullIdResult);
            Assert.Null(updatedWhenNullId);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void TryBuildSelectionWithoutAsset_RemovesMatchingAsset_WhenArchiveContainsAsset()
    {
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, string.Empty, true, false, host: HeadlessArchiveHost.Instance);
        try
        {
            AssetHost host1 = archive.AddNewAssetHost(
                AssetHost.FromLegacy(new AssetSIMP("trig_keep", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
                0);
            AssetHost host2 = archive.AddNewAssetHost(
                AssetHost.FromLegacy(new AssetSIMP("trig_remove", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
                0);

            bool removed = ArchiveEditor.TryBuildSelectionWithoutAsset(
                archive,
                host2.AssetID,
                [host1, host2],
                out List<AssetHost> updated);

            Assert.True(removed);
            AssetHost remaining = Assert.Single(updated);
            Assert.Same(host1, remaining);
        }
        finally
        {
            archive.Dispose();
        }
    }

    #endregion

    #region ArchiveEditorManager Clipboard Guard

    [Fact]
    public void ArchiveEditorManager_TryWriteClipboardPayload_SkipsEmptyClipboardWithoutInvokingSetter()
    {
        bool invoked = false;

        bool succeeded = ArchiveEditorManager.TryWriteClipboardPayload(
            [],
            out string errorMessage,
            _ => invoked = true);

        Assert.True(succeeded);
        Assert.Null(errorMessage);
        Assert.False(invoked);
    }

    [Fact]
    public void ArchiveEditorManager_TryWriteClipboardPayload_SerializesAndWritesNonEmptyPayload()
    {
        var host = AssetHost.FromLegacy(new AssetSIMP("trig_copy", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube);
        var fakeArchive = new object();
        List<AssetClipboard> clipboard = ArchiveEditorManager.BuildClipboardForHosts(
            [host],
            _ => fakeArchive,
            _ => Platform.GameCube,
            _ => (_, data) => data);

        string written = null;
        bool succeeded = ArchiveEditorManager.TryWriteClipboardPayload(
            clipboard,
            out string errorMessage,
            text => written = text);

        Assert.True(succeeded);
        Assert.Null(errorMessage);
        Assert.False(string.IsNullOrWhiteSpace(written));
        Assert.Contains("trig_copy", written, StringComparison.Ordinal);
    }

    [Fact]
    public void ArchiveEditorManager_TryWriteClipboardPayload_HandlesLockedClipboardExternalException()
    {
        var host = AssetHost.FromLegacy(new AssetSIMP("trig_locked", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube);
        var fakeArchive = new object();
        List<AssetClipboard> clipboard = ArchiveEditorManager.BuildClipboardForHosts(
            [host],
            _ => fakeArchive,
            _ => Platform.GameCube,
            _ => (_, data) => data);

        bool succeeded = ArchiveEditorManager.TryWriteClipboardPayload(
            clipboard,
            out string errorMessage,
            _ => throw new ExternalException("Requested Clipboard operation did not succeed."));

        Assert.False(succeeded);
        Assert.Contains("Clipboard operation did not succeed", errorMessage, StringComparison.Ordinal);
    }

    #endregion

    #region Layer Type Refresh & Post-Modal Layer Rename Guards

    private sealed class TrackingScope(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose?.Invoke();
    }

    private static Archive CreateManualLayerArchive(int layerCount = 2)
    {
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, string.Empty, autoLayers: false, addDefaultAssets: false, host: HeadlessArchiveHost.Instance);
        for (int i = 0; i < layerCount; i++)
            archive.AddLayer();
        return archive;
    }

    [Fact]
    public void TryRenameLayerWithArchiveGuard_RenamesLayerAndNormalizesWhitespaceToNull()
    {
        using var archive = CreateManualLayerArchive(2);
        int transactionStarts = 0;
        int transactionDisposals = 0;

        bool renamed = ArchiveEditorPromptWorkflows.TryRenameLayerWithArchiveGuard(
            isBusy: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            isClosing: () => false,
            getCurrentArchive: () => archive,
            layerIndex: 1,
            showRenameDialog: (_, _) => (true, "CustomLayer"),
            beginTransactionScope: () =>
            {
                transactionStarts++;
                return new TrackingScope(() => transactionDisposals++);
            });

        Assert.True(renamed);
        Assert.Equal("CustomLayer", archive.GetLayerName(1));
        Assert.Equal(1, transactionStarts);
        Assert.Equal(1, transactionDisposals);

        bool cleared = ArchiveEditorPromptWorkflows.TryRenameLayerWithArchiveGuard(
            isBusy: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            isClosing: () => false,
            getCurrentArchive: () => archive,
            layerIndex: 1,
            showRenameDialog: (_, _) => (true, "   "),
            beginTransactionScope: () =>
            {
                transactionStarts++;
                return new TrackingScope(() => transactionDisposals++);
            });

        Assert.True(cleared);
        Assert.Null(archive.GetLayerName(1));
        Assert.Equal(2, transactionStarts);
        Assert.Equal(2, transactionDisposals);
    }

    [Fact]
    public void TryRenameLayerWithArchiveGuard_RejectsOnArchiveSwapClosingAutoLayersOrRemovedLayer()
    {
        // 1. Archive swap during modal
        using (var originalArchive = CreateManualLayerArchive(2))
        using (var replacementArchive = CreateManualLayerArchive(2))
        {
            Archive currentArchive = originalArchive;
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRenameLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => currentArchive,
                layerIndex: 0,
                showRenameDialog: (_, _) =>
                {
                    currentArchive = replacementArchive;
                    return (true, "SwappedName");
                },
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Equal(0, transactionStarts);
            Assert.Null(originalArchive.GetLayerName(0));
            Assert.Null(replacementArchive.GetLayerName(0));
        }

        // 2. Closing state entered during modal
        using (var archive = CreateManualLayerArchive(2))
        {
            bool isClosing = false;
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRenameLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => isClosing,
                getCurrentArchive: () => archive,
                layerIndex: 0,
                showRenameDialog: (_, _) =>
                {
                    isClosing = true;
                    return (true, "ClosingName");
                },
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Equal(0, transactionStarts);
            Assert.Null(archive.GetLayerName(0));
        }

        // 3. AutoLayers toggled on during modal
        using (var archive = CreateManualLayerArchive(2))
        {
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRenameLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => archive,
                layerIndex: 0,
                showRenameDialog: (captured, _) =>
                {
                    captured.Transformer.SetAutoLayers(true);
                    return (true, "AutoLayerName");
                },
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Equal(0, transactionStarts);
            Assert.True(archive.AutoLayers);
        }

        // 4. Target layer removed during modal (index becomes out-of-bounds)
        using (var archive = CreateManualLayerArchive(2))
        {
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRenameLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => archive,
                layerIndex: 1,
                showRenameDialog: (captured, idx) =>
                {
                    captured.RemoveLayer(idx);
                    return (true, "RemovedLayerName");
                },
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Equal(0, transactionStarts);
            Assert.Equal(1, archive.LayerCount);
            Assert.Null(archive.GetLayerName(0));
        }

        // 5. Out-of-bounds or negative index rejected pre-modal without showing dialog
        using (var archive = CreateManualLayerArchive(1))
        {
            bool dialogShown = false;

            Assert.False(ArchiveEditorPromptWorkflows.TryRenameLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => archive,
                layerIndex: -1,
                showRenameDialog: (_, _) => { dialogShown = true; return (true, "Nope"); }));

            Assert.False(ArchiveEditorPromptWorkflows.TryRenameLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => archive,
                layerIndex: 1,
                showRenameDialog: (_, _) => { dialogShown = true; return (true, "Nope"); }));

            Assert.False(dialogShown);
        }
    }

    [Fact]
    public void TryResolveLayerTypeSelection_EnforcesReentrancyBoundsAutoLayersAndNullItemGuards()
    {
        using var manualArchive = CreateManualLayerArchive(2);
        using var autoArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, string.Empty, autoLayers: true, addDefaultAssets: false, host: HeadlessArchiveHost.Instance);

        // Valid manual selection succeeds
        Assert.True(ArchiveEditor.TryResolveLayerTypeSelection(
            programIsChangingStuff: false,
            canMutateSynchronously: true,
            archive: manualArchive,
            selectedLayerIndex: 1,
            selectedItem: LayerType.BSP,
            out LayerType resolved));
        Assert.Equal(LayerType.BSP, resolved);

        // Re-entrant UI mutation is blocked
        Assert.False(ArchiveEditor.TryResolveLayerTypeSelection(
            programIsChangingStuff: true,
            canMutateSynchronously: true,
            archive: manualArchive,
            selectedLayerIndex: 1,
            selectedItem: LayerType.BSP,
            out _));

        // Cannot mutate synchronously is blocked
        Assert.False(ArchiveEditor.TryResolveLayerTypeSelection(
            programIsChangingStuff: false,
            canMutateSynchronously: false,
            archive: manualArchive,
            selectedLayerIndex: 1,
            selectedItem: LayerType.BSP,
            out _));

        // Null archive or AutoLayers archive is blocked
        Assert.False(ArchiveEditor.TryResolveLayerTypeSelection(
            programIsChangingStuff: false,
            canMutateSynchronously: true,
            archive: null,
            selectedLayerIndex: 0,
            selectedItem: LayerType.BSP,
            out _));

        Assert.False(ArchiveEditor.TryResolveLayerTypeSelection(
            programIsChangingStuff: false,
            canMutateSynchronously: true,
            archive: autoArchive,
            selectedLayerIndex: 0,
            selectedItem: LayerType.BSP,
            out _));

        // Out-of-bounds layer indices are blocked
        Assert.False(ArchiveEditor.TryResolveLayerTypeSelection(
            programIsChangingStuff: false,
            canMutateSynchronously: true,
            archive: manualArchive,
            selectedLayerIndex: -1,
            selectedItem: LayerType.BSP,
            out _));

        Assert.False(ArchiveEditor.TryResolveLayerTypeSelection(
            programIsChangingStuff: false,
            canMutateSynchronously: true,
            archive: manualArchive,
            selectedLayerIndex: manualArchive.LayerCount,
            selectedItem: LayerType.BSP,
            out _));

        // Null or non-LayerType SelectedItem is rejected cleanly without NullReferenceException
        Assert.False(ArchiveEditor.TryResolveLayerTypeSelection(
            programIsChangingStuff: false,
            canMutateSynchronously: true,
            archive: manualArchive,
            selectedLayerIndex: 0,
            selectedItem: null,
            out _));

        Assert.False(ArchiveEditor.TryResolveLayerTypeSelection(
            programIsChangingStuff: false,
            canMutateSynchronously: true,
            archive: manualArchive,
            selectedLayerIndex: 0,
            selectedItem: "NotALayerType",
            out _));
    }

    [Fact]
    public void RefreshArchiveView_LayerMetadata_InvokesRefreshLayerLabelsOnlyForManualLayersAndSuppressesReentrantTypeMutation()
    {
        using var manualArchive = CreateManualLayerArchive(2);
        var refreshCoordinator = new ArchiveRefreshCoordinator(a => a(), () => true, _ => { });
        bool programIsChangingStuff = false;
        int refreshLayerLabelsCalls = 0;
        bool reentrantLayerTypeMutationAttempted = false;

        var batch = new ArchiveRefreshBatch(
            Kind: ArchiveRefreshKind.LayerMetadata | ArchiveRefreshKind.Menus,
            AddedAssetIDs: [],
            RemovedAssetIDs: [],
            AddedAutocompleteNames: [],
            RemovedAutocompleteNames: [],
            MovedAssetIDs: new HashSet<uint>(),
            MovedMarkerIDs: new HashSet<uint>(),
            InvalidateAssetReferences: false,
            InvalidateLinkAutocomplete: false);

        ArchiveViewRefreshCoordinator.RefreshArchiveView(
            manualArchive,
            refreshCoordinator,
            batch,
            new ArchiveViewRefreshAdapters
            {
                IsDisposed = () => false,
                GetSelectedLayerIndex = () => 0,
                GetAutoLayersMenuChecked = () => false,
                RefreshLayerLabels = () =>
                {
                    refreshLayerLabelsCalls++;
                    using (UiMutationScope.Enter(ref programIsChangingStuff))
                    {
                        // Simulate ShowSelectedLayerType triggering SelectedIndexChanged while inside BeginUiMutation
                        if (ArchiveEditor.TryResolveLayerTypeSelection(
                                programIsChangingStuff,
                                canMutateSynchronously: true,
                                archive: manualArchive,
                                selectedLayerIndex: 0,
                                selectedItem: manualArchive.GetLayerTypeGeneric(0),
                                out _))
                        {
                            reentrantLayerTypeMutationAttempted = true;
                        }
                    }
                },
                SetMenuItemsEnabled = () => { }
            });

        Assert.Equal(1, refreshLayerLabelsCalls);
        Assert.False(reentrantLayerTypeMutationAttempted);
        Assert.False(programIsChangingStuff);

        // When AutoLayers is enabled, LayerMetadata must not invoke RefreshLayerLabels.
        using var autoArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, string.Empty, autoLayers: true, addDefaultAssets: false, host: HeadlessArchiveHost.Instance);
        int autoRefreshCalls = 0;

        ArchiveViewRefreshCoordinator.RefreshArchiveView(
            autoArchive,
            refreshCoordinator,
            batch,
            new ArchiveViewRefreshAdapters
            {
                IsDisposed = () => false,
                GetSelectedLayerIndex = () => -1,
                GetAutoLayersMenuChecked = () => true,
                RefreshLayerLabels = () => autoRefreshCalls++,
                SetMenuItemsEnabled = () => { }
            });

        Assert.Equal(0, autoRefreshCalls);
    }

    [Fact]
    public void TryRemoveLayerWithArchiveGuard_EmptyLayer_SkipsConfirmationRemovesLayerAndClampsSelection()
    {
        using var archive = CreateManualLayerArchive(2);
        bool dialogShown = false;
        int transactionStarts = 0;
        int transactionDisposals = 0;

        bool removed = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
            isBusy: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            isClosing: () => false,
            getCurrentArchive: () => archive,
            getSelectedLayerIndex: () => 1,
            showConfirmDialog: (_, _, _) =>
            {
                dialogShown = true;
                return DialogResult.Yes;
            },
            out Archive targetArchive,
            out int nextLayerIndex,
            beginTransactionScope: () =>
            {
                transactionStarts++;
                return new TrackingScope(() => transactionDisposals++);
            });

        Assert.True(removed);
        Assert.False(dialogShown);
        Assert.Same(archive, targetArchive);
        Assert.Equal(1, archive.LayerCount);
        Assert.Equal(0, nextLayerIndex);
        Assert.Equal(1, transactionStarts);
        Assert.Equal(1, transactionDisposals);

        // Removing the last remaining empty layer works even with null showConfirmDialog and clamps to -1.
        bool removedLast = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
            isBusy: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            isClosing: () => false,
            getCurrentArchive: () => archive,
            getSelectedLayerIndex: () => 0,
            showConfirmDialog: null,
            out Archive lastTargetArchive,
            out int lastNextLayerIndex,
            beginTransactionScope: () =>
            {
                transactionStarts++;
                return new TrackingScope(() => transactionDisposals++);
            });

        Assert.True(removedLast);
        Assert.Same(archive, lastTargetArchive);
        Assert.Equal(0, archive.LayerCount);
        Assert.Equal(-1, lastNextLayerIndex);
        Assert.Equal(2, transactionStarts);
        Assert.Equal(2, transactionDisposals);
    }

    [Fact]
    public void TryRemoveLayerWithArchiveGuard_NonEmptyLayer_RequiresExplicitYesConfirmation()
    {
        using var archive = CreateManualLayerArchive(2);
        archive.AddNewAssetHost(
            AssetHost.FromLegacy(new AssetSIMP("trig_remove_1", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
            1);
        archive.AddNewAssetHost(
            AssetHost.FromLegacy(new AssetSIMP("trig_remove_2", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
            1);

        int observedLayerIndex = -1;
        int observedAssetCount = -1;
        int transactionStarts = 0;
        int transactionDisposals = 0;

        // DialogResult.No cancels removal.
        bool declined = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
            isBusy: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            isClosing: () => false,
            getCurrentArchive: () => archive,
            getSelectedLayerIndex: () => 1,
            showConfirmDialog: (_, idx, count) =>
            {
                observedLayerIndex = idx;
                observedAssetCount = count;
                return DialogResult.No;
            },
            out Archive declinedArchive,
            out int declinedNextIndex,
            beginTransactionScope: () =>
            {
                transactionStarts++;
                return new TrackingScope(() => transactionDisposals++);
            });

        Assert.False(declined);
        Assert.Null(declinedArchive);
        Assert.Equal(-1, declinedNextIndex);
        Assert.Equal(1, observedLayerIndex);
        Assert.Equal(2, observedAssetCount);
        Assert.Equal(2, archive.LayerCount);
        Assert.Equal(0, transactionStarts);

        // DialogResult.Cancel also cancels removal (only explicit Yes proceeds).
        bool canceled = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
            isBusy: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            isClosing: () => false,
            getCurrentArchive: () => archive,
            getSelectedLayerIndex: () => 1,
            showConfirmDialog: (_, _, _) => DialogResult.Cancel,
            out Archive canceledArchive,
            out int canceledNextIndex,
            beginTransactionScope: () =>
            {
                transactionStarts++;
                return new TrackingScope(() => transactionDisposals++);
            });

        Assert.False(canceled);
        Assert.Null(canceledArchive);
        Assert.Equal(-1, canceledNextIndex);
        Assert.Equal(2, archive.LayerCount);
        Assert.Equal(0, transactionStarts);

        // Null confirm dialog rejects non-empty layer removal.
        Assert.False(ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
            isBusy: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            isClosing: () => false,
            getCurrentArchive: () => archive,
            getSelectedLayerIndex: () => 1,
            showConfirmDialog: null,
            out _,
            out _));

        // Explicit DialogResult.Yes removes layer inside transaction scope and clamps next selection.
        bool confirmed = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
            isBusy: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            isClosing: () => false,
            getCurrentArchive: () => archive,
            getSelectedLayerIndex: () => 1,
            showConfirmDialog: (_, _, _) => DialogResult.Yes,
            out Archive confirmedArchive,
            out int confirmedNextIndex,
            beginTransactionScope: () =>
            {
                transactionStarts++;
                return new TrackingScope(() => transactionDisposals++);
            });

        Assert.True(confirmed);
        Assert.Same(archive, confirmedArchive);
        Assert.Equal(1, archive.LayerCount);
        Assert.Equal(0, confirmedNextIndex);
        Assert.Equal(1, transactionStarts);
        Assert.Equal(1, transactionDisposals);
    }

    [Fact]
    public void TryRemoveLayerWithArchiveGuard_RejectsOnArchiveSwapSelectionDriftLifecycleBusyAutoLayersOrBounds()
    {
        // 1. Archive swap during modal
        using (var originalArchive = CreateManualLayerArchive(2))
        using (var replacementArchive = CreateManualLayerArchive(2))
        {
            originalArchive.AddNewAssetHost(
                AssetHost.FromLegacy(new AssetSIMP("trig_swap", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
                0);
            Archive currentArchive = originalArchive;
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => currentArchive,
                getSelectedLayerIndex: () => 0,
                showConfirmDialog: (_, _, _) =>
                {
                    currentArchive = replacementArchive;
                    return DialogResult.Yes;
                },
                out Archive targetArchive,
                out int nextLayerIndex,
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Null(targetArchive);
            Assert.Equal(-1, nextLayerIndex);
            Assert.Equal(0, transactionStarts);
            Assert.Equal(2, originalArchive.LayerCount);
            Assert.Equal(2, replacementArchive.LayerCount);
        }

        // 2. Layer selection drift during modal
        using (var archive = CreateManualLayerArchive(2))
        {
            archive.AddNewAssetHost(
                AssetHost.FromLegacy(new AssetSIMP("trig_drift", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
                0);
            int selectedLayerIndex = 0;
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => archive,
                getSelectedLayerIndex: () => selectedLayerIndex,
                showConfirmDialog: (_, _, _) =>
                {
                    selectedLayerIndex = 1;
                    return DialogResult.Yes;
                },
                out Archive targetArchive,
                out int nextLayerIndex,
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Null(targetArchive);
            Assert.Equal(-1, nextLayerIndex);
            Assert.Equal(0, transactionStarts);
            Assert.Equal(2, archive.LayerCount);
        }

        // 3. Closing state entered during modal
        using (var archive = CreateManualLayerArchive(2))
        {
            archive.AddNewAssetHost(
                AssetHost.FromLegacy(new AssetSIMP("trig_closing", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
                0);
            bool isClosing = false;
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => isClosing,
                getCurrentArchive: () => archive,
                getSelectedLayerIndex: () => 0,
                showConfirmDialog: (_, _, _) =>
                {
                    isClosing = true;
                    return DialogResult.Yes;
                },
                out _,
                out _,
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Equal(0, transactionStarts);
            Assert.Equal(2, archive.LayerCount);
        }

        // 4. Busy state entered during modal
        using (var archive = CreateManualLayerArchive(2))
        {
            archive.AddNewAssetHost(
                AssetHost.FromLegacy(new AssetSIMP("trig_busy", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
                0);
            bool isBusy = false;
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => isBusy,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => archive,
                getSelectedLayerIndex: () => 0,
                showConfirmDialog: (_, _, _) =>
                {
                    isBusy = true;
                    return DialogResult.Yes;
                },
                out _,
                out _,
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Equal(0, transactionStarts);
            Assert.Equal(2, archive.LayerCount);
        }

        // 5. AutoLayers toggled on during modal
        using (var archive = CreateManualLayerArchive(2))
        {
            archive.AddNewAssetHost(
                AssetHost.FromLegacy(new AssetSIMP("trig_auto", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
                0);
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => archive,
                getSelectedLayerIndex: () => 0,
                showConfirmDialog: (captured, _, _) =>
                {
                    captured.Transformer.SetAutoLayers(true);
                    return DialogResult.Yes;
                },
                out _,
                out _,
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Equal(0, transactionStarts);
            Assert.True(archive.AutoLayers);
        }

        // 6. Target layer removed during modal (index becomes out-of-bounds)
        using (var archive = CreateManualLayerArchive(2))
        {
            archive.AddNewAssetHost(
                AssetHost.FromLegacy(new AssetSIMP("trig_removed", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
                1);
            int transactionStarts = 0;

            bool result = ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => archive,
                getSelectedLayerIndex: () => 1,
                showConfirmDialog: (captured, idx, _) =>
                {
                    captured.RemoveLayer(idx);
                    return DialogResult.Yes;
                },
                out _,
                out _,
                beginTransactionScope: () =>
                {
                    transactionStarts++;
                    return new TrackingScope(null);
                });

            Assert.False(result);
            Assert.Equal(0, transactionStarts);
            Assert.Equal(1, archive.LayerCount);
        }

        // 7. Pre-modal rejections (busy, AutoLayers, out-of-bounds) do not show confirmation dialog
        using (var manualArchive = CreateManualLayerArchive(1))
        using (var autoArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, string.Empty, autoLayers: true, addDefaultAssets: false, host: HeadlessArchiveHost.Instance))
        {
            manualArchive.AddNewAssetHost(
                AssetHost.FromLegacy(new AssetSIMP("trig_pre", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube),
                0);
            bool dialogShown = false;

            Assert.False(ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => true,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => manualArchive,
                getSelectedLayerIndex: () => 0,
                showConfirmDialog: (_, _, _) => { dialogShown = true; return DialogResult.Yes; },
                out _,
                out _));

            Assert.False(ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => autoArchive,
                getSelectedLayerIndex: () => 0,
                showConfirmDialog: (_, _, _) => { dialogShown = true; return DialogResult.Yes; },
                out _,
                out _));

            Assert.False(ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => manualArchive,
                getSelectedLayerIndex: () => -1,
                showConfirmDialog: (_, _, _) => { dialogShown = true; return DialogResult.Yes; },
                out _,
                out _));

            Assert.False(ArchiveEditorPromptWorkflows.TryRemoveLayerWithArchiveGuard(
                isBusy: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => manualArchive,
                getSelectedLayerIndex: () => 1,
                showConfirmDialog: (_, _, _) => { dialogShown = true; return DialogResult.Yes; },
                out _,
                out _));

            Assert.False(dialogShown);
            Assert.Equal(1, manualArchive.LayerCount);
        }
    }

    [Fact]
    public void TryResolvePostRemovalLayerSelection_EnforcesLifecycleArchiveComboBoxAndBoundsGuards()
    {
        using var expectedArchive = CreateManualLayerArchive(2);
        using var swappedArchive = CreateManualLayerArchive(2);
        using var autoArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, string.Empty, autoLayers: true, addDefaultAssets: false, host: HeadlessArchiveHost.Instance);

        // Valid clamped selection resolves
        Assert.True(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false,
            isDisposing: false,
            isClosing: false,
            currentArchive: expectedArchive,
            expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: true,
            comboBoxItemCount: 2,
            nextLayerIndex: 1,
            out int resolvedIndex));
        Assert.Equal(1, resolvedIndex);

        // Empty-remaining-layers (-1) selection resolves when editor and comboBox are healthy
        Assert.True(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false,
            isDisposing: false,
            isClosing: false,
            currentArchive: expectedArchive,
            expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: true,
            comboBoxItemCount: 0,
            nextLayerIndex: -1,
            out int emptyResolvedIndex));
        Assert.Equal(-1, emptyResolvedIndex);

        // Disposed, disposing, or closing editor is rejected
        Assert.False(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: true, isDisposing: false, isClosing: false,
            currentArchive: expectedArchive, expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: true, comboBoxItemCount: 2, nextLayerIndex: 0, out _));

        Assert.False(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false, isDisposing: true, isClosing: false,
            currentArchive: expectedArchive, expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: true, comboBoxItemCount: 2, nextLayerIndex: 0, out _));

        Assert.False(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false, isDisposing: false, isClosing: true,
            currentArchive: expectedArchive, expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: true, comboBoxItemCount: 2, nextLayerIndex: 0, out _));

        // Null or swapped archive is rejected
        Assert.False(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false, isDisposing: false, isClosing: false,
            currentArchive: null, expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: true, comboBoxItemCount: 2, nextLayerIndex: 0, out _));

        Assert.False(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false, isDisposing: false, isClosing: false,
            currentArchive: swappedArchive, expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: true, comboBoxItemCount: 2, nextLayerIndex: 0, out _));

        // Disposed/unavailable comboBoxLayers is rejected
        Assert.False(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false, isDisposing: false, isClosing: false,
            currentArchive: expectedArchive, expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: false, comboBoxItemCount: 2, nextLayerIndex: 0, out _));

        Assert.False(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false, isDisposing: false, isClosing: false,
            currentArchive: expectedArchive, expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: false, comboBoxItemCount: 0, nextLayerIndex: -1, out _));

        // AutoLayers archive is rejected
        Assert.False(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false, isDisposing: false, isClosing: false,
            currentArchive: autoArchive, expectedArchive: autoArchive,
            isLayerComboBoxAvailable: true, comboBoxItemCount: 2, nextLayerIndex: 0, out _));

        // Out-of-bounds comboBoxItemCount is rejected
        Assert.False(ArchiveEditorPromptWorkflows.TryResolvePostRemovalLayerSelection(
            isDisposed: false, isDisposing: false, isClosing: false,
            currentArchive: expectedArchive, expectedArchive: expectedArchive,
            isLayerComboBoxAvailable: true, comboBoxItemCount: 1, nextLayerIndex: 1, out _));
    }

    #endregion
}
