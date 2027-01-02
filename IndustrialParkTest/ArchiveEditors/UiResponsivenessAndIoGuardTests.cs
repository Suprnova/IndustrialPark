using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class UiResponsivenessAndIoGuardTests
{
    #region BuildISO cached size aggregation, snapshot scanning, and invalidation

    [Fact]
    public void BuildISO_ScanDirectoryTree_AndCalculateCachedIsoSizes_AvoidsDiskAccessOnCheckboxToggle()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_iso_cache_{Guid.NewGuid():N}");
        string subDir = Path.Combine(tempDir, "sub");
        Directory.CreateDirectory(subDir);

        try
        {
            string fileA = Path.Combine(tempDir, "root.hip");
            string fileB = Path.Combine(subDir, "nested.hop");
            File.WriteAllBytes(fileA, new byte[1024]);
            File.WriteAllBytes(fileB, new byte[2048]);

            BuildIsoScanResult scan = BuildISOHelper.ScanDirectoryTree(tempDir, TestContext.Current.CancellationToken);

            Assert.Equal(2, scan.FileLengths.Count);
            Assert.Equal(1024L, scan.FileLengths["root.hip"]);
            Assert.Equal(2048L, scan.FileLengths[Path.Combine("sub", "nested.hop")]);

            // Delete files on disk after scanning to prove CalculateCachedIsoSizes does not touch the filesystem.
            File.Delete(fileA);
            File.Delete(fileB);

            var container = new TreeNode();
            var rootNode = new TreeNode(scan.Root.Name) { Tag = scan.Root.RelativeKey, ImageIndex = 0, Checked = true };
            var subNode = new TreeNode("sub") { Tag = "sub", ImageIndex = 0, Checked = true };
            var nodeA = new TreeNode("root.hip") { Tag = "root.hip", Checked = true };
            var nodeB = new TreeNode("nested.hop") { Tag = Path.Combine("sub", "nested.hop"), Checked = true };
            subNode.Nodes.Add(nodeB);
            rootNode.Nodes.Add(subNode);
            rootNode.Nodes.Add(nodeA);
            container.Nodes.Add(rootNode);

            var (checkedAll, totalAll) = BuildISOHelper.CalculateCachedIsoSizes(container.Nodes, scan.FileLengths);
            Assert.Equal(3072L, checkedAll);
            Assert.Equal(3072L, totalAll);

            // Toggle checkbox off: cached size updates in memory even though disk files are gone.
            nodeB.Checked = false;
            var (checkedPartial, totalPartial) = BuildISOHelper.CalculateCachedIsoSizes(container.Nodes, scan.FileLengths);
            Assert.Equal(1024L, checkedPartial);
            Assert.Equal(3072L, totalPartial);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BuildISO_RefreshCachedFileSizes_AndRenameDeleteSynchronization_UpdateCache()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_iso_refresh_{Guid.NewGuid():N}");
        string subDir = Path.Combine(tempDir, "dirA");
        Directory.CreateDirectory(subDir);

        try
        {
            string filePath = Path.Combine(subDir, "level.hip");
            File.WriteAllBytes(filePath, new byte[512]);

            BuildIsoScanResult scan = BuildISOHelper.ScanDirectoryTree(tempDir, TestContext.Current.CancellationToken);
            string key = Path.Combine("dirA", "level.hip");
            Assert.Equal(512L, scan.FileLengths[key]);

            // Grow file on disk and refresh via SizeOnly helper.
            File.WriteAllBytes(filePath, new byte[4096]);
            Dictionary<string, long> refreshed = BuildISOHelper.RefreshCachedFileSizes(
                tempDir,
                [key, "missing.hip"],
                TestContext.Current.CancellationToken);

            Assert.Single(refreshed);
            Assert.Equal(4096L, refreshed[key]);

            // Rename directory prefix in cache.
            BuildISOHelper.UpdateCachedFileLengthsOnRename(refreshed, "dirA", "dirB");
            string renamedKey = Path.Combine("dirB", "level.hip");
            Assert.False(refreshed.ContainsKey(key));
            Assert.Equal(4096L, refreshed[renamedKey]);

            // Remove directory prefix from cache.
            BuildISOHelper.RemoveCachedFileLengths(refreshed, "dirB");
            Assert.Empty(refreshed);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BuildISO_ScanDirectoryTree_RespectsCancellation()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_iso_cancel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.Throws<OperationCanceledException>(() =>
                BuildISOHelper.ScanDirectoryTree(tempDir, cts.Token));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    #endregion

    #region TextureEditorCoordinator deferred SHA-256 hashing and cache-hit gating

    [Fact]
    public void TextureEditorCoordinator_ShouldSchedulePreviewRefresh_SkipsMetadataOnlyEditsAndTriggersOnDirty()
    {
        var tex = CreateTestPcRgbaTexture("tex_a", 2, 2, new byte[16]);
        byte[] fp = TextureEditorCoordinator.ComputeTexturePixelFingerprint(tex);
        var quickKey1 = TextureEditorCoordinator.CapturePreviewQuickKey(tex);

        // Clean state: metadata-only changes keep the exact same quick key -> skip refresh.
        tex.textureNativeStruct.textureName = "tex_b";
        tex.textureNativeStruct.filterMode = TextureFilterMode.FILTERLINEAR;
        tex.textureNativeStruct.addressModeU = TextureAddressMode.TEXTUREADDRESSCLAMP;
        var quickKey2 = TextureEditorCoordinator.CapturePreviewQuickKey(tex);

        Assert.False(TextureEditorCoordinator.ShouldSchedulePreviewRefresh(
            hasPreviewBitmap: true,
            lastDecodedFingerprint: fp,
            lastQuickKey: quickKey1,
            currentQuickKey: quickKey2,
            forceRefresh: false));

        // Forced refresh (e.g., after import/replace) triggers refresh.
        Assert.True(TextureEditorCoordinator.ShouldSchedulePreviewRefresh(
            hasPreviewBitmap: true,
            lastDecodedFingerprint: fp,
            lastQuickKey: quickKey1,
            currentQuickKey: quickKey2,
            forceRefresh: true));

        // Missing bitmap or fingerprint triggers refresh.
        Assert.True(TextureEditorCoordinator.ShouldSchedulePreviewRefresh(
            hasPreviewBitmap: false,
            lastDecodedFingerprint: fp,
            lastQuickKey: quickKey1,
            currentQuickKey: quickKey2,
            forceRefresh: false));
        Assert.True(TextureEditorCoordinator.ShouldSchedulePreviewRefresh(
            hasPreviewBitmap: true,
            lastDecodedFingerprint: null,
            lastQuickKey: quickKey1,
            currentQuickKey: quickKey2,
            forceRefresh: false));

        // Replaced TextureNative_0015 instance triggers background fingerprint check.
        var replaced = CreateTestPcRgbaTexture("tex_c", 2, 2, new byte[16]);
        var quickKeyReplaced = TextureEditorCoordinator.CapturePreviewQuickKey(replaced);
        Assert.True(TextureEditorCoordinator.ShouldSchedulePreviewRefresh(
            hasPreviewBitmap: true,
            lastDecodedFingerprint: fp,
            lastQuickKey: quickKey1,
            currentQuickKey: quickKeyReplaced,
            forceRefresh: false));
    }

    [Fact]
    public async Task TextureEditorCoordinator_EvaluateAndDecodePreviewAsync_SkipsDecodeOnFingerprintCacheHit()
    {
        var texOriginal = CreateTestPcRgbaTexture("tex_a", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        var texSamePixels = CreateTestPcRgbaTexture("tex_b", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        var texDifferentPixels = CreateTestPcRgbaTexture("tex_c", 2, 2, [99, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);

        byte[] previousFingerprint = TextureEditorCoordinator.ComputeTexturePixelFingerprint(texOriginal);
        int decodeCalls = 0;

        using var runner = new AsyncOperationRunner();

        // Cache hit: identical pixels on a different TextureNative_0015 skip decode.
        var hitResult = await runner.RunAsync(
            (_, ct) => TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                texSamePixels,
                hasExistingBitmap: true,
                previousFingerprint: previousFingerprint,
                decodeAsync: (_, _) =>
                {
                    Interlocked.Increment(ref decodeCalls);
                    return Task.FromResult<Bitmap>(null);
                },
                cancellationToken: ct),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(hitResult.SkippedDecode);
        Assert.Equal(0, decodeCalls);
        Assert.Equal(previousFingerprint, hitResult.Fingerprint);

        // Cache miss: changed pixels invoke decode.
        var missResult = await runner.RunAsync(
            (_, ct) => TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                texDifferentPixels,
                hasExistingBitmap: true,
                previousFingerprint: previousFingerprint,
                decodeAsync: (_, _) =>
                {
                    Interlocked.Increment(ref decodeCalls);
                    return Task.FromResult<Bitmap>(null);
                },
                cancellationToken: ct),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(missResult.SkippedDecode);
        Assert.Equal(1, decodeCalls);
        Assert.NotEqual(previousFingerprint, missResult.Fingerprint);
    }

    #endregion

    #region Startup archive async loading & shutdown persistence guard

    [Fact]
    public async Task MainForm_OpenStartupArchiveCoreAsync_UsesAsyncLoaderAndUpdatesStatusLabel()
    {
        string loadedPath = null;
        CancellationToken observedToken = default;
        int statusUpdates = 0;
        Exception reportedError = null;

        using var cts = new CancellationTokenSource();

        await MainForm.OpenStartupArchiveCoreAsync(
            "/levels/hb01.hip",
            (path, ct) =>
            {
                loadedPath = path;
                observedToken = ct;
                return Task.CompletedTask;
            },
            isDisposedOrClosing: () => false,
            updateProjectStatusLabel: () => statusUpdates++,
            onError: ex => reportedError = ex,
            cancellationToken: cts.Token);

        Assert.Equal("/levels/hb01.hip", loadedPath);
        Assert.Equal(cts.Token, observedToken);
        Assert.Equal(1, statusUpdates);
        Assert.Null(reportedError);
    }

    [Fact]
    public async Task MainForm_OpenStartupArchiveCoreAsync_SwallowsCancellationAndSkipsStatusWhenDisposed()
    {
        int statusUpdates = 0;
        Exception reportedError = null;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await MainForm.OpenStartupArchiveCoreAsync(
            "/levels/hb01.hip",
            (_, ct) => Task.FromCanceled(ct),
            isDisposedOrClosing: () => false,
            updateProjectStatusLabel: () => statusUpdates++,
            onError: ex => reportedError = ex,
            cancellationToken: cts.Token);

        Assert.Equal(0, statusUpdates);
        Assert.Null(reportedError);

        // When disposed during load, status label update is skipped.
        await MainForm.OpenStartupArchiveCoreAsync(
            "/levels/hb01.hip",
            (_, _) => Task.CompletedTask,
            isDisposedOrClosing: () => true,
            updateProjectStatusLabel: () => statusUpdates++,
            onError: ex => reportedError = ex,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0, statusUpdates);
        Assert.Null(reportedError);

        // Non-cancellation error is reported when not disposed.
        await MainForm.OpenStartupArchiveCoreAsync(
            "/levels/hb01.hip",
            (_, _) => Task.FromException(new IOException("Disk read failed")),
            isDisposedOrClosing: () => false,
            updateProjectStatusLabel: () => statusUpdates++,
            onError: ex => reportedError = ex,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0, statusUpdates);
        Assert.IsType<IOException>(reportedError);
    }

    [Fact]
    public async Task MainForm_StartupArchiveWorkflow_HoldsWorkspaceGateAndSuppressesUpdatesOnShutdown()
    {
        using var lifecycleCoordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        int statusUpdates = 0;
        Exception reportedError = null;

        Task<WorkspaceActionStatus> startupTask = WorkspaceWorkflowCoordinator.RunStartupArchiveLoadAsync(
            lifecycleCoordinator,
            "/levels/hb01.hip",
            (archivePath, ct) => MainForm.OpenStartupArchiveCoreAsync(
                archivePath,
                async (_, token) =>
                {
                    entered.SetResult();
                    await release.Task;
                    token.ThrowIfCancellationRequested();
                },
                isDisposedOrClosing: () => lifecycleCoordinator.IsShutdownRequested,
                updateProjectStatusLabel: () => statusUpdates++,
                onError: ex => reportedError = ex,
                cancellationToken: ct));

        await entered.Task;
        Assert.Equal(
            WorkspaceActionStatus.RejectedBusy,
            await lifecycleCoordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask));

        lifecycleCoordinator.CancelShutdown();
        release.SetResult();

        WorkspaceActionStatus status = await startupTask;
        Assert.Equal(WorkspaceActionStatus.Completed, status);
        Assert.Equal(0, statusUpdates);
        Assert.Null(reportedError);
        Assert.False(lifecycleCoordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public void MainForm_PersistShutdownState_CatchesIoErrorsLogsThemAndContinuesRemainingSteps()
    {
        var executed = new List<string>();
        var logged = new List<string>();

        MainForm.PersistShutdownState(
            autoSaveProject: true,
            saveProject: () =>
            {
                executed.Add("project");
                throw new IOException("Read-only filesystem");
            },
            saveSettings: () =>
            {
                executed.Add("settings");
                throw new UnauthorizedAccessException("Access denied");
            },
            saveNameRepository: () =>
            {
                executed.Add("names");
            },
            logError: logged.Add);

        Assert.Equal(["project", "settings", "names"], executed);
        Assert.Equal(2, logged.Count);
        Assert.Contains("save project", logged[0]);
        Assert.Contains("Read-only filesystem", logged[0]);
        Assert.Contains("save settings", logged[1]);
        Assert.Contains("Access denied", logged[1]);
    }

    [Fact]
    public void MainForm_PersistShutdownState_SkipsProjectWhenAutoSaveDisabled()
    {
        bool projectSaved = false;
        bool settingsSaved = false;
        bool namesSaved = false;

        MainForm.PersistShutdownState(
            autoSaveProject: false,
            saveProject: () => projectSaved = true,
            saveSettings: () => settingsSaved = true,
            saveNameRepository: () => namesSaved = true,
            logError: _ => { });

        Assert.False(projectSaved);
        Assert.True(settingsSaved);
        Assert.True(namesSaved);
    }

    #endregion

    #region UserTemplateManager guarded file I/O

    [Fact]
    public void UserTemplateManager_GuardedFileIo_HandlesMissingDirectoryCollisionsAndIoErrors()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_templates_{Guid.NewGuid():N}");
        string missingDir = Path.Combine(tempRoot, "missing_subdir");

        try
        {
            // Missing directory returns empty list without throwing.
            var listMissing = UserTemplateManager.TryListTemplateNames(missingDir);
            Assert.True(listMissing.Success);
            Assert.Empty(listMissing.Value);

            // Reading missing template returns failure with error message.
            var readMissing = UserTemplateManager.TryReadTemplateText(missingDir, "nope");
            Assert.False(readMissing.Success);
            Assert.False(string.IsNullOrWhiteSpace(readMissing.ErrorMessage));

            // Writing creates directory and saves template.
            var writeA = UserTemplateManager.TryWriteTemplateText(missingDir, "TemplateA", "[{\"test\":1}]");
            Assert.True(writeA.Success);

            var readA = UserTemplateManager.TryReadTemplateText(missingDir, "TemplateA");
            Assert.True(readA.Success);
            Assert.Equal("[{\"test\":1}]", readA.Value);

            // Write second template to test rename collision.
            var writeB = UserTemplateManager.TryWriteTemplateText(missingDir, "TemplateB", "[{\"test\":2}]");
            Assert.True(writeB.Success);

            var renameCollision = UserTemplateManager.TryRenameTemplate(missingDir, "TemplateA", "TemplateB");
            Assert.False(renameCollision.Success);
            Assert.Contains("already exists", renameCollision.ErrorMessage, StringComparison.OrdinalIgnoreCase);

            // Rename missing source fails cleanly.
            var renameMissing = UserTemplateManager.TryRenameTemplate(missingDir, "DoesNotExist", "TemplateC");
            Assert.False(renameMissing.Success);

            // Valid rename succeeds.
            var renameOk = UserTemplateManager.TryRenameTemplate(missingDir, "TemplateA", "TemplateC");
            Assert.True(renameOk.Success);
            Assert.True(File.Exists(Path.Combine(missingDir, "TemplateC")));
            Assert.False(File.Exists(Path.Combine(missingDir, "TemplateA")));

            // Listing returns both remaining templates.
            var listOk = UserTemplateManager.TryListTemplateNames(missingDir);
            Assert.True(listOk.Success);
            Assert.Equal(2, listOk.Value.Length);
            Assert.Contains("TemplateB", listOk.Value);
            Assert.Contains("TemplateC", listOk.Value);

            // Writing/reading/deleting over a directory path (triggers UnauthorizedAccessException/IOException) fails cleanly.
            string collidingSubdir = Path.Combine(missingDir, "LockedAsDirectory");
            Directory.CreateDirectory(collidingSubdir);

            var writeToDir = UserTemplateManager.TryWriteTemplateText(missingDir, "LockedAsDirectory", "data");
            Assert.False(writeToDir.Success);

            var readDir = UserTemplateManager.TryReadTemplateText(missingDir, "LockedAsDirectory");
            Assert.False(readDir.Success);

            // Deleting existing template succeeds.
            var deleteOk = UserTemplateManager.TryDeleteTemplate(missingDir, "TemplateB");
            Assert.True(deleteOk.Success);
            Assert.False(File.Exists(Path.Combine(missingDir, "TemplateB")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    #endregion

    private static TextureNative_0015 CreateTestPcRgbaTexture(string name, short width, short height, byte[] rgba)
    {
        return new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                textureName = name,
                alphaName = string.Empty,
                width = width,
                height = height,
                bitDepth = 32,
                mipMapCount = 1,
                type = 4,
                compression = 0,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                hasAlpha = true,
                mipMaps = [new MipMapEntry(rgba.Length, rgba)],
            },
            textureNativeExtension = new Extension_0003()
        };
    }
}
