using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class BuildISO : OwnerFocusForm
    {
        public static string PCSX2Path;
        public static string[] recentGameDirPaths;

        private FileSystemWatcher fileSystemWatcher;
        private readonly System.Windows.Forms.Timer statusClearTimer;
        private readonly BuildIsoWatcherController watcherController;
        private readonly FileExtensionIconCache extensionIconCache = new();
        private readonly BuildIsoCoordinator buildCoordinator;
        private HashSet<string> lastCheckedNodes = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, long> cachedFileLengths = new(StringComparer.OrdinalIgnoreCase);
        private DirectoryInfo currentDirectory;
        private CancellationTokenSource treeScanCts;
        private int treeScanRequestVersion;
        private CancellationTokenSource sizeRefreshCts;
        private int sizeRefreshRequestVersion;
        private bool closeAfterBuildCompletes;
        private bool isUpdatingGameDirItems;

        public BuildISO()
        {
            InitializeComponent();

            statusClearTimer = new System.Windows.Forms.Timer(components) { Interval = 5000 };
            statusClearTimer.Tick += (_, _) =>
            {
                statusClearTimer.Stop();
                if (!IsDisposed && !Disposing)
                    toolStripStatusLabel1.Text = "";
            };

            watcherController = new BuildIsoWatcherController(
                onRefreshDebounced: OnFileSystemRefreshDebounced,
                tryHandleRename: TryHandleFileRenamed,
                tryHandleDelete: TryHandleFileDeleted,
                onInitializeError: (path, ex) => HandleWatcherError(
                    $"Failed to watch directory \"{path}\" for filesystem changes: {ex.Message}",
                    MessageBoxIcon.Warning),
                onWatcherError: msg => HandleWatcherError(msg, MessageBoxIcon.Error),
                onWatchingEnabled: OnWatcherEnabled,
                synchronizingObject: this);

            var progressCoordinator = new AsyncProgressCoordinator(
                host: new WinFormsProgressHost(this, SetBuildControlsEnabled),
                dialogFactory: new WinFormsProgressDialogFactory(this));
            buildCoordinator = new BuildIsoCoordinator(progressCoordinator, ownsProgressCoordinator: true);

            pcsx2PathTextBox.Text = PCSX2Path;
            if (recentGameDirPaths != null)
            {
                recentGameDirPaths = BuildISOHelper.UpdateRecentDirectories(recentGameDirPaths, null);
                UpdateGameDirComboBoxItems(recentGameDirPaths, preserveText: false);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            switch (BuildISOHelper.EvaluateCloseAction(buildCoordinator.IsBuilding, e.CloseReason))
            {
                case BuildIsoCloseAction.CancelBuildAndDeferClose:
                    e.Cancel = true;
                    closeAfterBuildCompletes = true;
                    statusClearTimer.Stop();
                    toolStripStatusLabel1.Text = "Cancelling ISO build...";
                    buildCoordinator.RequestCancel();
                    break;

                case BuildIsoCloseAction.CancelBuildAndAllowClose:
                    closeAfterBuildCompletes = false;
                    buildCoordinator.RequestCancel();
                    break;
            }

            base.OnFormClosing(e);
        }

        private void button1_Click(object sender, EventArgs e)
        {
            using OpenFileDialog dialog = new() { Filter = "EXE Files|*.exe", Title = "Please select the PCSX2 exe" };
            if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
                pcsx2PathTextBox.Text = dialog.FileName;
        }

        private void button2_Click(object sender, EventArgs e)
        {
            using var dialog = new FolderBrowserDialog();
            if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
            {
                gameDirBox.Text = dialog.SelectedPath;
                CreateDirectoryNodeTree(dialog.SelectedPath);
            }
        }

        private void button4_Click(object sender, EventArgs e)
        {
            using SaveFileDialog dialog = new() { Filter = "ISO Files|*.ISO" };
            if (dialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
                outputIsoPath.Text = Path.GetFullPath(dialog.FileName);
        }

        private void DisposeFileSystemWatcher()
        {
            watcherController?.StopWatcher();
            fileSystemWatcher = null;
        }

        private void InitializeFileSystemWatcher(string path)
        {
            watcherController.Initialize(path);
            fileSystemWatcher = watcherController.ActiveWatcher;
        }

        private void DisposeBackgroundOperations()
        {
            CancelAndDisposeCts(ref treeScanCts);
            CancelAndDisposeCts(ref sizeRefreshCts);
            watcherController?.Dispose();
            fileSystemWatcher = null;
            buildCoordinator?.Dispose();
        }

        private static CancellationToken ResetOperationCts(ref CancellationTokenSource cts, ref int versionCounter, out int requestVersion)
        {
            requestVersion = ++versionCounter;
            CancelAndDisposeCts(ref cts);
            cts = new CancellationTokenSource();
            return cts.Token;
        }

        private static void CancelAndDisposeCts(ref CancellationTokenSource cts)
        {
            var existing = cts;
            cts = null;
            if (existing == null)
                return;

            try { existing.Cancel(); } catch (ObjectDisposedException) { }
            existing.Dispose();
        }

        private void UpdateGameDirComboBoxItems(string[] paths, bool preserveText)
        {
            isUpdatingGameDirItems = true;
            try { BuildIsoTreeNodeHelper.UpdateComboBoxItems(gameDirBox, paths, preserveText); }
            finally { isUpdatingGameDirItems = false; }
        }

        internal void CreateDirectoryNodeTree(string path)
        {
            if (IsDisposed || Disposing)
                return;

            if (!BuildIsoRequestBuilder.TryNormalizePath(path, out string normalizedPath, out string pathError) || !Directory.Exists(normalizedPath))
            {
                string message = !string.IsNullOrEmpty(pathError) ? $"Not a valid directory path! {pathError}" : "Not a valid directory path!";
                MessageBox.Show(message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool sameDirectory = currentDirectory != null &&
                BuildIsoRequestBuilder.TryNormalizePath(currentDirectory.FullName, out string currentNormalizedPath, out _) &&
                string.Equals(currentNormalizedPath, normalizedPath, StringComparison.OrdinalIgnoreCase);

            if (!sameDirectory || !watcherController.HasActiveWatcher)
                InitializeFileSystemWatcher(normalizedPath);

            recentGameDirPaths = BuildISOHelper.UpdateRecentDirectories(
                gameDirBox.Items.Cast<object>().Select(item => item?.ToString()),
                path);
            UpdateGameDirComboBoxItems(recentGameDirPaths, preserveText: true);

            if (sameDirectory)
            {
                if (treeView1.Nodes.Count > 0)
                    lastCheckedNodes = BuildIsoTreeNodeHelper.CaptureCheckedRelativeKeys(treeView1.Nodes);
            }
            else
            {
                lastCheckedNodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            currentDirectory = new DirectoryInfo(normalizedPath);

            CancelAndDisposeCts(ref sizeRefreshCts);
            CancellationToken scanToken = ResetOperationCts(ref treeScanCts, ref treeScanRequestVersion, out int requestVersion);
            _ = LoadDirectoryNodeTreeAsync(normalizedPath, requestVersion, scanToken);
        }

        private async Task LoadDirectoryNodeTreeAsync(string normalizedPath, int requestVersion, CancellationToken cancellationToken)
        {
            BuildIsoScanResult scanResult;
            try
            {
                scanResult = await Task.Run(
                    () => BuildIsoDirectoryScanner.ScanDirectoryTree(normalizedPath, cancellationToken),
                    cancellationToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (Exception ex)
            {
                if (requestVersion == treeScanRequestVersion)
                    ShowError($"Failed to scan directory \"{normalizedPath}\": {ex.Message}");
                return;
            }

            if (IsDisposed || Disposing || cancellationToken.IsCancellationRequested || requestVersion != treeScanRequestVersion)
                return;

            cachedFileLengths = scanResult.FileLengths;
            BuildIsoTreeNodeHelper.PopulateDirectoryTree(treeView1, scanResult.Root, lastCheckedNodes, extensionIconCache, imageList1);
            CalculateTotalISOSize();
        }

        private void treeView1_AfterCheck(object sender, TreeViewEventArgs e)
        {
            if (e.Action == TreeViewAction.Unknown || e.Node == null)
                return;

            BuildIsoTreeNodeHelper.PropagateCheckState(treeView1, e.Node);
            CalculateTotalISOSize();
        }

        private void CalculateTotalISOSize()
        {
            if (IsDisposed || Disposing)
                return;

            var (checkedBytes, totalBytes) = BuildIsoTreeNodeHelper.CalculateCachedIsoSizes(treeView1.Nodes, cachedFileLengths);
            toolStripStatusLabel2.Text = BuildISOHelper.FormatIsoSizeSummary(checkedBytes, totalBytes);
        }

        private async Task RefreshCachedSizesAsync(FileSystemRefreshBatch batch)
        {
            if (IsDisposed || Disposing || batch == null)
                return;

            string rootDirectory = currentDirectory?.FullName ?? gameDirBox.Text;
            if (string.IsNullOrEmpty(rootDirectory))
                return;

            bool fullRefresh = batch.RequiresAllKeys;
            IReadOnlyCollection<string> fileRelativeKeys = fullRefresh
                ? BuildIsoTreeNodeHelper.GetAllFileRelativeKeys(treeView1.Nodes)
                : batch.DirtyRelativePaths;

            if (!fullRefresh && (fileRelativeKeys == null || fileRelativeKeys.Count == 0))
                return;

            int scanVersion = treeScanRequestVersion;
            CancellationToken cancellationToken = ResetOperationCts(ref sizeRefreshCts, ref sizeRefreshRequestVersion, out int requestVersion);

            Dictionary<string, long> refreshedSizes;
            try
            {
                refreshedSizes = await Task.Run(
                    () => BuildIsoDirectoryScanner.RefreshCachedFileSizes(rootDirectory, fileRelativeKeys, cancellationToken),
                    cancellationToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (Exception ex)
            {
                Debug.WriteLine($"BuildISO cached file size refresh failed: {ex}");
                if (!IsDisposed && !Disposing && !cancellationToken.IsCancellationRequested &&
                    requestVersion == sizeRefreshRequestVersion && scanVersion == treeScanRequestVersion)
                    ShowTransientStatus("Failed to refresh cached file sizes.");
                return;
            }

            if (IsDisposed || Disposing || cancellationToken.IsCancellationRequested ||
                requestVersion != sizeRefreshRequestVersion || scanVersion != treeScanRequestVersion)
                return;

            if (fullRefresh)
                cachedFileLengths = refreshedSizes;
            else
                BuildIsoDirectoryScanner.MergeRefreshedFileSizes(cachedFileLengths, fileRelativeKeys, refreshedSizes);

            CalculateTotalISOSize();
        }

        private async void buttonRunButton_Click(object sender, EventArgs e)
        {
            try
            {
                if (!await BuildPS2ISOAsync(outputIsoPath.Text) || IsDisposed || Disposing)
                    return;

                Pcsx2LaunchResult launchResult = Pcsx2LaunchHelper.Launch(
                    pcsx2PathTextBox.Text, outputIsoPath.Text, pcsx2ArgumentsTextBox.Text);
                if (!launchResult.Succeeded)
                    ShowError(launchResult.ErrorMessage);
            }
            catch (ObjectDisposedException) when (IsDisposed || Disposing) { }
            catch (Exception ex) { ShowError($"Unexpected error while building or running PS2 ISO: {ex.Message}"); }
        }

        private void SetBuildControlsEnabled(bool enabled)
        {
            foreach (Control control in new Control[] { buildButton, buildRunButton, button2, button3, button4, gameDirBox, outputIsoPath, treeView1 })
                control.Enabled = enabled;
        }

        private void ShowTransientStatus(string text)
        {
            statusClearTimer.Stop();
            toolStripStatusLabel1.Text = text;
            statusClearTimer.Start();
        }

        private void ShowError(string message, string title = "Error")
        {
            if (!IsDisposed && !Disposing)
                MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private async Task<bool> BuildPS2ISOAsync(string outputDir)
        {
            if (IsDisposed || Disposing || buildCoordinator.IsBuilding)
                return false;

            try
            {
                string rootDirectory = currentDirectory?.FullName ?? gameDirBox.Text;
                if (!BuildIsoRequestBuilder.TryPrepareRequest(
                    rootDirectory, outputDir, BuildIsoTreeNodeHelper.GetCheckedNodes(treeView1.Nodes),
                    out BuildIsoRequest request, out string validationError))
                {
                    ShowError(validationError);
                    return false;
                }

                string outputDirectory = Path.GetDirectoryName(request.OutputPath);
                if (string.IsNullOrEmpty(outputDirectory) || !Directory.Exists(outputDirectory) || !Directory.Exists(request.RootDirectory))
                {
                    ShowError($"\"{label4.Text}\" and/or \"{label3.Text}\" not specified or not a valid directory path");
                    return false;
                }

                statusClearTimer.Stop();
                toolStripStatusLabel1.Text = "Build in progress...";
                statusStrip1.Update();

                BuildIsoResult result = await buildCoordinator.BuildAsync(
                    request,
                    onProgress: report =>
                    {
                        if (!IsDisposed && !Disposing && !string.IsNullOrEmpty(report.Status))
                            toolStripStatusLabel1.Text = report.Status;
                    });

                if (IsDisposed || Disposing)
                    return false;

                BuildIsoOutcomeDisplay display = BuildISOHelper.FormatBuildOutcome(result);
                if (display != null)
                {
                    if (display.TransientStatus)
                        ShowTransientStatus(display.StatusText);
                    else
                        toolStripStatusLabel1.Text = display.StatusText;

                    if (display.DialogMessage != null)
                        ShowError(display.DialogMessage, display.DialogTitle ?? "Error");
                }

                return result.Succeeded && !closeAfterBuildCompletes;
            }
            catch (ObjectDisposedException) when (IsDisposed || Disposing) { return false; }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    toolStripStatusLabel1.Text = "ISO building failed!";
                ShowError($"Unexpected error while building PS2 ISO: {ex.Message}");
                return false;
            }
            finally
            {
                if (closeAfterBuildCompletes && !IsDisposed && !Disposing)
                {
                    closeAfterBuildCompletes = false;
                    try { Close(); } catch (ObjectDisposedException) { }
                }
            }
        }

        private async void button5_Click(object sender, EventArgs e)
        {
            try { await BuildPS2ISOAsync(outputIsoPath.Text); }
            catch (ObjectDisposedException) when (IsDisposed || Disposing) { }
            catch (Exception ex) { ShowError($"Unexpected error while building PS2 ISO: {ex.Message}"); }
        }

        private void pcsx2PathTextBox_TextChanged(object sender, EventArgs e) => PCSX2Path = pcsx2PathTextBox.Text;

        private void button3_Click(object sender, EventArgs e) => CreateDirectoryNodeTree(gameDirBox.Text);

        private void gameDirBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == (char)Keys.Enter)
                CreateDirectoryNodeTree(gameDirBox.Text);
        }

        private void gameDirBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!isUpdatingGameDirItems)
                CreateDirectoryNodeTree(gameDirBox.Text);
        }

        private void OnFileSystemRefreshDebounced(FileSystemRefreshBatch batch)
        {
            if (batch != null && batch.Kind != FileSystemRefreshKind.None)
                UiThreadMarshaler.PostDeferred(this, () => ApplyFileSystemRefresh(batch));
        }

        private void ApplyFileSystemRefresh(FileSystemRefreshBatch batch)
        {
            if (IsDisposed || Disposing || batch == null || batch.Kind == FileSystemRefreshKind.None)
                return;

            if (batch.Kind == FileSystemRefreshKind.FullRebuild)
            {
                string targetPath = currentDirectory?.FullName ?? gameDirBox.Text;
                if (!string.IsNullOrEmpty(targetPath) && Directory.Exists(targetPath))
                    CreateDirectoryNodeTree(targetPath);
            }
            else if (batch.Kind == FileSystemRefreshKind.SizeOnly)
            {
                _ = RefreshCachedSizesAsync(batch);
            }
        }

        private bool TryHandleFileRenamed(string oldName, string newName)
        {
            if (IsDisposed || Disposing)
                return true;

            if (!BuildIsoTreeNodeHelper.TryRenameNodeByRelativePath(treeView1.Nodes, oldName, newName))
                return false;

            BuildIsoDirectoryScanner.UpdateCachedFileLengthsOnRename(cachedFileLengths, oldName, newName);
            return true;
        }

        private bool TryHandleFileDeleted(string relativeName)
        {
            if (IsDisposed || Disposing)
                return true;

            if (!BuildIsoTreeNodeHelper.TryDeleteNodeByRelativePath(treeView1.Nodes, relativeName))
                return false;

            BuildIsoDirectoryScanner.RemoveCachedFileLengths(cachedFileLengths, relativeName);
            CalculateTotalISOSize();
            return true;
        }

        private void OnWatcherEnabled()
        {
            if (!IsDisposed && !Disposing &&
                string.Equals(toolStripStatusLabel1.Text, BuildIsoWatcherController.FileWatchingDisabledStatus, StringComparison.Ordinal))
            {
                toolStripStatusLabel1.Text = "";
            }
        }

        private void HandleWatcherError(string message, MessageBoxIcon icon)
        {
            fileSystemWatcher = null;
            if (IsDisposed || Disposing)
                return;

            statusClearTimer.Stop();
            toolStripStatusLabel1.Text = BuildIsoWatcherController.FileWatchingDisabledStatus;
            MessageBox.Show(message, "FileSystemWatcher Error", MessageBoxButtons.OK, icon);
        }

        internal void OnFileSystemError(object sender, ErrorEventArgs e)
        {
            if (IsDisposed || Disposing)
                return;

            watcherController.HandleError(sender, e);
            fileSystemWatcher = watcherController.ActiveWatcher;
        }
    }
}
