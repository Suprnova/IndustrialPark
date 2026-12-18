using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class BuildISO : OwnerFocusForm
    {
        private const string FileWatchingDisabledStatus = "File watching disabled for this directory.";
        public static string PCSX2Path;
        public static string[] recentGameDirPaths;
        private FileSystemWatcher fileSystemWatcher;
        private readonly System.Windows.Forms.Timer statusClearTimer;
        private readonly FileSystemEventDebouncer fsWatcherDebouncer;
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

            fsWatcherDebouncer = new FileSystemEventDebouncer(
                TimeSpan.FromMilliseconds(150),
                OnFileSystemRefreshDebounced);

            var progressCoordinator = new AsyncProgressCoordinator(
                host: new WinFormsProgressHost(this, SetBuildControlsEnabled),
                dialogFactory: new WinFormsProgressDialogFactory(this));
            buildCoordinator = new BuildIsoCoordinator(progressCoordinator, ownsProgressCoordinator: true);

            pcsx2PathTextBox.Text = PCSX2Path;
            if (recentGameDirPaths != null)
            {
                string[] initialRecentPaths = BuildISOHelper.UpdateRecentDirectories(recentGameDirPaths, null);
                recentGameDirPaths = initialRecentPaths;
                isUpdatingGameDirItems = true;
                try
                {
                    gameDirBox.Items.AddRange(initialRecentPaths);
                }
                finally
                {
                    isUpdatingGameDirItems = false;
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            BuildIsoCloseAction closeAction = BuildISOHelper.EvaluateCloseAction(buildCoordinator.IsBuilding, e.CloseReason);
            switch (closeAction)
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
            using OpenFileDialog dialog = new OpenFileDialog()
            {
                Filter = "EXE Files|*.exe",
                Title = "Please select the PCSX2 exe"
            };

            if (dialog.ShowDialog() == DialogResult.OK)
                pcsx2PathTextBox.Text = dialog.FileName;

        }

        private void button2_Click(object sender, EventArgs e)
        {
            using var dialog = new FolderBrowserDialog();

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                gameDirBox.Text = dialog.SelectedPath;
                CreateDirectoryNodeTree(dialog.SelectedPath);
            }
        }

        private void DisposeFileSystemWatcher()
        {
            fsWatcherDebouncer?.CancelPending();

            FileSystemWatcher watcher = fileSystemWatcher;
            fileSystemWatcher = null;
            if (watcher == null)
                return;

            try
            {
                watcher.EnableRaisingEvents = false;
            }
            catch (ObjectDisposedException)
            {
            }

            watcher.Renamed -= OnFileRenamed;
            watcher.Changed -= OnFileChanged;
            watcher.Deleted -= OnFileDeleted;
            watcher.Created -= OnFileCreated;
            watcher.Error -= OnFileSystemError;

            try
            {
                watcher.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void InitializeFileSystemWatcher(string path)
        {
            DisposeFileSystemWatcher();

            FileSystemWatcher watcher = null;
            try
            {
                watcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = true,
                    Filter = "*.*",
                    NotifyFilter = NotifyFilters.Attributes | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
                    SynchronizingObject = this
                };
                watcher.Renamed += OnFileRenamed;
                watcher.Changed += OnFileChanged;
                watcher.Deleted += OnFileDeleted;
                watcher.Created += OnFileCreated;
                watcher.Error += OnFileSystemError;
                watcher.EnableRaisingEvents = true;
                fileSystemWatcher = watcher;
                watcher = null;

                if (!IsDisposed && !Disposing &&
                    string.Equals(toolStripStatusLabel1.Text, FileWatchingDisabledStatus, StringComparison.Ordinal))
                {
                    toolStripStatusLabel1.Text = "";
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or Win32Exception)
            {
                if (watcher != null)
                {
                    watcher.Renamed -= OnFileRenamed;
                    watcher.Changed -= OnFileChanged;
                    watcher.Deleted -= OnFileDeleted;
                    watcher.Created -= OnFileCreated;
                    watcher.Error -= OnFileSystemError;
                    watcher.Dispose();
                }

                if (!IsDisposed && !Disposing)
                {
                    statusClearTimer.Stop();
                    toolStripStatusLabel1.Text = FileWatchingDisabledStatus;
                    MessageBox.Show(
                        $"Failed to watch directory \"{path}\" for filesystem changes: {ex.Message}",
                        "FileSystemWatcher Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
        }

        private void DisposeBackgroundOperations()
        {
            CancelAndDisposeCts(ref treeScanCts);
            CancelAndDisposeCts(ref sizeRefreshCts);
            fsWatcherDebouncer?.Dispose();
            buildCoordinator?.Dispose();
        }

        private static void CancelAndDisposeCts(ref CancellationTokenSource cts)
        {
            var existing = cts;
            cts = null;
            if (existing == null)
                return;

            try
            {
                existing.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            existing.Dispose();
        }

        internal void CreateDirectoryNodeTree(string path)
        {
            if (IsDisposed || Disposing)
                return;

            if (!BuildIsoCoordinator.TryNormalizePath(path, out string normalizedPath, out string pathError) || !Directory.Exists(normalizedPath))
            {
                string message = !string.IsNullOrEmpty(pathError)
                    ? $"Not a valid directory path! {pathError}"
                    : "Not a valid directory path!";
                MessageBox.Show(message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool sameDirectory = currentDirectory != null &&
                BuildIsoCoordinator.TryNormalizePath(currentDirectory.FullName, out string currentNormalizedPath, out _) &&
                string.Equals(currentNormalizedPath, normalizedPath, StringComparison.OrdinalIgnoreCase);

            if (!sameDirectory || fileSystemWatcher == null)
                InitializeFileSystemWatcher(normalizedPath);

            string[] updatedRecentPaths = BuildISOHelper.UpdateRecentDirectories(
                gameDirBox.Items.Cast<object>().Select(item => item?.ToString()),
                path);
            recentGameDirPaths = updatedRecentPaths;

            isUpdatingGameDirItems = true;
            try
            {
                gameDirBox.BeginUpdate();
                try
                {
                    string currentText = gameDirBox.Text;
                    gameDirBox.Items.Clear();
                    gameDirBox.Items.AddRange(updatedRecentPaths);
                    if (!string.Equals(gameDirBox.Text, currentText, StringComparison.Ordinal))
                        gameDirBox.Text = currentText;
                }
                finally
                {
                    gameDirBox.EndUpdate();
                }
            }
            finally
            {
                isUpdatingGameDirItems = false;
            }

            if (sameDirectory)
            {
                if (treeView1.Nodes.Count > 0)
                {
                    lastCheckedNodes = new HashSet<string>(
                        GetCheckedNodes(treeView1.Nodes)
                            .Select(node => node.Tag as string)
                            .Where(key => key != null),
                        StringComparer.OrdinalIgnoreCase);
                }
            }
            else
            {
                lastCheckedNodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            currentDirectory = new DirectoryInfo(normalizedPath);

            int requestVersion = ++treeScanRequestVersion;
            CancelAndDisposeCts(ref sizeRefreshCts);
            CancelAndDisposeCts(ref treeScanCts);
            treeScanCts = new CancellationTokenSource();

            _ = LoadDirectoryNodeTreeAsync(normalizedPath, requestVersion, treeScanCts.Token);
        }

        private async Task LoadDirectoryNodeTreeAsync(string normalizedPath, int requestVersion, CancellationToken cancellationToken)
        {
            BuildIsoScanResult scanResult;
            try
            {
                scanResult = await Task.Run(
                    () => BuildISOHelper.ScanDirectoryTree(normalizedPath, cancellationToken),
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing && requestVersion == treeScanRequestVersion)
                    MessageBox.Show($"Failed to scan directory \"{normalizedPath}\": {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (IsDisposed || Disposing || cancellationToken.IsCancellationRequested || requestVersion != treeScanRequestVersion)
                return;

            cachedFileLengths = scanResult.FileLengths;

            treeView1.BeginUpdate();
            try
            {
                treeView1.Nodes.Clear();
                treeView1.Nodes.Add(CreateDirectoryNodeFromSnapshot(scanResult.Root));
                treeView1.TopNode?.Expand();
            }
            finally
            {
                treeView1.EndUpdate();
            }

            CalculateTotalISOSize();
        }

        private TreeNode CreateDirectoryNodeFromSnapshot(BuildIsoDirectorySnapshot snapshot)
        {
            var directoryNode = new TreeNode(snapshot.Name)
            {
                Tag = snapshot.RelativeKey,
                Checked = lastCheckedNodes.Contains(snapshot.RelativeKey) || lastCheckedNodes.Count == 0,
                ImageIndex = 0,
                SelectedImageIndex = 0
            };

            foreach (var directory in snapshot.Directories)
                directoryNode.Nodes.Add(CreateDirectoryNodeFromSnapshot(directory));

            foreach (var file in snapshot.Files)
            {
                var fileNode = new TreeNode(file.Name)
                {
                    Tag = file.RelativeKey,
                    Checked = lastCheckedNodes.Contains(file.RelativeKey) || lastCheckedNodes.Count == 0
                };
                extensionIconCache.TryEnsureIcon(
                    file.Extension,
                    file.FullPath,
                    imageList1.Images.ContainsKey,
                    Icon.ExtractAssociatedIcon,
                    (ext, icon) => imageList1.Images.Add(ext, icon));
                fileNode.ImageKey = file.Extension;
                fileNode.SelectedImageKey = file.Extension;
                directoryNode.Nodes.Add(fileNode);
            }
            return directoryNode;
        }

        private void treeView1_AfterCheck(object sender, TreeViewEventArgs e)
        {
            if (e.Action == TreeViewAction.Unknown || e.Node == null)
                return;

            treeView1.BeginUpdate();
            try
            {
                CheckAllChildNodes(e.Node);
                CheckAllParentNodes(e.Node);
            }
            finally
            {
                treeView1.EndUpdate();
            }

            CalculateTotalISOSize();
        }

        private void CheckAllChildNodes(TreeNode node)
        {
            foreach (TreeNode child in node.Nodes)
            {
                child.Checked = node.Checked;
                CheckAllChildNodes(child);
            }
        }

        private void CheckAllParentNodes(TreeNode node)
        {
            if (node.Parent == null)
                return;

            node.Parent.Checked = node.Parent.Nodes.Cast<TreeNode>().Any(i => i.Checked);
            CheckAllParentNodes(node.Parent);
        }

        private void CalculateTotalISOSize()
        {
            if (IsDisposed || Disposing)
                return;

            var (totalISOSizeChecked, totalISOSize) = BuildISOHelper.CalculateCachedIsoSizes(treeView1.Nodes, cachedFileLengths);
            toolStripStatusLabel2.Text = BuildISOHelper.FormatIsoSizeSummary(totalISOSizeChecked, totalISOSize);
        }

        private async Task RefreshCachedSizesAsync(FileSystemRefreshBatch batch)
        {
            if (IsDisposed || Disposing || batch == null)
                return;

            string rootDirectory = currentDirectory?.FullName ?? gameDirBox.Text;
            if (string.IsNullOrEmpty(rootDirectory))
                return;

            bool fullRefresh = batch.RequiresAllKeys;
            IReadOnlyCollection<string> fileRelativeKeys;
            if (fullRefresh)
            {
                fileRelativeKeys = GetCheckedNodes(treeView1.Nodes, true)
                    .Where(node => node.ImageIndex != 0 && node.Tag is string)
                    .Select(node => (string)node.Tag)
                    .ToList();
            }
            else
            {
                fileRelativeKeys = batch.DirtyRelativePaths;
                if (fileRelativeKeys == null || fileRelativeKeys.Count == 0)
                    return;
            }

            int scanVersion = treeScanRequestVersion;
            int requestVersion = ++sizeRefreshRequestVersion;
            CancelAndDisposeCts(ref sizeRefreshCts);
            sizeRefreshCts = new CancellationTokenSource();
            CancellationToken cancellationToken = sizeRefreshCts.Token;

            Dictionary<string, long> refreshedSizes;
            try
            {
                refreshedSizes = await Task.Run(
                    () => BuildISOHelper.RefreshCachedFileSizes(rootDirectory, fileRelativeKeys, cancellationToken),
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"BuildISO cached file size refresh failed: {ex}");
                if (!IsDisposed && !Disposing &&
                    !cancellationToken.IsCancellationRequested &&
                    requestVersion == sizeRefreshRequestVersion &&
                    scanVersion == treeScanRequestVersion)
                {
                    statusClearTimer.Stop();
                    toolStripStatusLabel1.Text = "Failed to refresh cached file sizes.";
                    statusClearTimer.Start();
                }
                return;
            }

            if (IsDisposed || Disposing ||
                cancellationToken.IsCancellationRequested ||
                requestVersion != sizeRefreshRequestVersion ||
                scanVersion != treeScanRequestVersion)
                return;

            if (fullRefresh)
                cachedFileLengths = refreshedSizes;
            else
                BuildISOHelper.MergeRefreshedFileSizes(cachedFileLengths, fileRelativeKeys, refreshedSizes);

            CalculateTotalISOSize();
        }

        private async void buttonRunButton_Click(object sender, EventArgs e)
        {
            try
            {
                if (!await BuildPS2ISOAsync(outputIsoPath.Text) || IsDisposed || Disposing)
                    return;
                if (!File.Exists(pcsx2PathTextBox.Text))
                {
                    MessageBox.Show("Invalid PCSX2 path", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                ProcessStartInfo startInfo = new ProcessStartInfo()
                {
                    FileName = pcsx2PathTextBox.Text,
                    Arguments = $"\"{outputIsoPath.Text}\" {pcsx2ArgumentsTextBox.Text}",
                    UseShellExecute = false,
                    RedirectStandardOutput = false,
                    RedirectStandardError = false,
                    CreateNoWindow = true,
                };

                try
                {
                    using Process process = new Process() { StartInfo = startInfo };
                    process.Start();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Failed to start PCSX2: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (ObjectDisposedException) when (IsDisposed || Disposing)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    MessageBox.Show($"Unexpected error while building or running PS2 ISO: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void button4_Click(object sender, EventArgs e)
        {
            using SaveFileDialog dialog = new SaveFileDialog()
            {
                Filter = "ISO Files|*.ISO",
            };

            if (dialog.ShowDialog() == DialogResult.OK)
                outputIsoPath.Text = Path.GetFullPath(dialog.FileName);
        }

        private List<TreeNode> GetCheckedNodes(TreeNodeCollection nodes, bool allNodes = false)
        {
            List<TreeNode> checkedNodes = new List<TreeNode>();

            foreach (TreeNode node in nodes)
            {
                if (node.Checked || allNodes)
                    checkedNodes.Add(node);

                if (node.Nodes.Count > 0)
                    checkedNodes.AddRange(GetCheckedNodes(node.Nodes, allNodes));
            }

            return checkedNodes;
        }

        private void SetBuildControlsEnabled(bool enabled)
        {
            buildButton.Enabled = enabled;
            buildRunButton.Enabled = enabled;
            button2.Enabled = enabled;
            button3.Enabled = enabled;
            button4.Enabled = enabled;
            gameDirBox.Enabled = enabled;
            outputIsoPath.Enabled = enabled;
            treeView1.Enabled = enabled;
        }

        private async Task<bool> BuildPS2ISOAsync(string outputDir)
        {
            if (IsDisposed || Disposing || buildCoordinator.IsBuilding)
                return false;

            try
            {
                string outputPath = outputDir;
                string rootDirectory = currentDirectory?.FullName ?? gameDirBox.Text;

                if (!BuildIsoCoordinator.TryPrepareRequest(
                    rootDirectory,
                    outputPath,
                    GetCheckedNodes(treeView1.Nodes),
                    out BuildIsoRequest request,
                    out string validationError))
                {
                    if (!IsDisposed && !Disposing)
                        MessageBox.Show(validationError, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }

                string outputDirectory = Path.GetDirectoryName(request.OutputPath);
                if (string.IsNullOrEmpty(outputDirectory) || !Directory.Exists(outputDirectory) || !Directory.Exists(request.RootDirectory))
                {
                    if (!IsDisposed && !Disposing)
                        MessageBox.Show($"\"{label4.Text}\" and/or \"{label3.Text}\" not specified or not a valid directory path", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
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

                switch (result.Outcome)
                {
                    case BuildIsoOutcome.Succeeded:
                        toolStripStatusLabel1.Text = "ISO successfully built";
                        statusClearTimer.Stop();
                        statusClearTimer.Start();
                        return !closeAfterBuildCompletes;

                    case BuildIsoOutcome.Canceled:
                        toolStripStatusLabel1.Text = "ISO build cancelled";
                        statusClearTimer.Stop();
                        statusClearTimer.Start();
                        return false;

                    case BuildIsoOutcome.OutputPathInUse:
                        toolStripStatusLabel1.Text = "ISO build already in progress for this output path";
                        MessageBox.Show(
                            "An ISO build is already in progress for the selected output path.",
                            "Error",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                        return false;

                    case BuildIsoOutcome.Failed:
                        toolStripStatusLabel1.Text = "ISO building failed!";
                        MessageBox.Show(
                            result.Error?.Message ?? "ISO building failed!",
                            "Exception",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                        return false;

                    default:
                        return false;
                }
            }
            catch (ObjectDisposedException) when (IsDisposed || Disposing)
            {
                return false;
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    toolStripStatusLabel1.Text = "ISO building failed!";
                    MessageBox.Show(
                        $"Unexpected error while building PS2 ISO: {ex.Message}",
                        "Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                return false;
            }
            finally
            {
                if (closeAfterBuildCompletes && !IsDisposed && !Disposing)
                {
                    closeAfterBuildCompletes = false;
                    try
                    {
                        Close();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }

        private async void button5_Click(object sender, EventArgs e)
        {
            try
            {
                await BuildPS2ISOAsync(outputIsoPath.Text);
            }
            catch (ObjectDisposedException) when (IsDisposed || Disposing)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    MessageBox.Show($"Unexpected error while building PS2 ISO: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void pcsx2PathTextBox_TextChanged(object sender, EventArgs e)
        {
            PCSX2Path = pcsx2PathTextBox.Text;
        }

        private void button3_Click(object sender, EventArgs e)
        {
            CreateDirectoryNodeTree(gameDirBox.Text);
        }

        private void gameDirBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == (char)Keys.Enter)
                CreateDirectoryNodeTree(gameDirBox.Text);
        }

        private void gameDirBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (isUpdatingGameDirItems)
                return;

            CreateDirectoryNodeTree(gameDirBox.Text);
        }

        private void ScheduleFileSystemRefresh(FileSystemRefreshKind kind, string relativePath = null)
        {
            if (IsDisposed || Disposing || kind == FileSystemRefreshKind.None)
                return;

            fsWatcherDebouncer.Schedule(kind, relativePath);
        }

        private void OnFileSystemRefreshDebounced(FileSystemRefreshBatch batch)
        {
            if (batch == null || batch.Kind == FileSystemRefreshKind.None)
                return;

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

        private void OnFileRenamed(object sender, RenamedEventArgs e)
        {
            if (IsDisposed || Disposing)
                return;

            if (BuildISOHelper.TryRenameNodeByRelativePath(treeView1.Nodes, e.OldName, e.Name))
                BuildISOHelper.UpdateCachedFileLengthsOnRename(cachedFileLengths, e.OldName, e.Name);
            else
                ScheduleFileSystemRefresh(FileSystemRefreshKind.FullRebuild);
        }

        private void OnFileDeleted(object sender, FileSystemEventArgs e)
        {
            if (IsDisposed || Disposing)
                return;

            if (BuildISOHelper.TryDeleteNodeByRelativePath(treeView1.Nodes, e.Name))
            {
                BuildISOHelper.RemoveCachedFileLengths(cachedFileLengths, e.Name);
                CalculateTotalISOSize();
            }
            else
                ScheduleFileSystemRefresh(FileSystemRefreshKind.FullRebuild);
        }

        private void OnFileChanged(object sender, FileSystemEventArgs e)
        {
            if (e.ChangeType != WatcherChangeTypes.Renamed)
                ScheduleFileSystemRefresh(FileSystemRefreshKind.SizeOnly, e.Name);
        }

        private void OnFileCreated(object sender, FileSystemEventArgs e)
        {
            ScheduleFileSystemRefresh(FileSystemRefreshKind.FullRebuild);
        }

        internal void OnFileSystemError(object sender, ErrorEventArgs e)
        {
            if (IsDisposed || Disposing)
                return;

            FileSystemWatcher watcher = fileSystemWatcher;
            if (watcher == null)
                return;

            if (sender != null && !ReferenceEquals(sender, watcher))
                return;

            DisposeFileSystemWatcher();

            if (IsDisposed || Disposing)
                return;

            statusClearTimer.Stop();
            toolStripStatusLabel1.Text = FileWatchingDisabledStatus;

            MessageBox.Show(
                BuildISOHelper.FormatFileSystemWatcherErrorMessage(e?.GetException()),
                "FileSystemWatcher Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

}
