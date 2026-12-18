using IndustrialPark.Async;
using System;
using System.Collections.Generic;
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
                gameDirBox.Items.AddRange(recentGameDirPaths);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (buildCoordinator.IsBuilding)
            {
                e.Cancel = true;
                closeAfterBuildCompletes = true;
                statusClearTimer.Stop();
                toolStripStatusLabel1.Text = "Cancelling ISO build...";
                buildCoordinator.RequestCancel();
                return;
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

            if (fileSystemWatcher == null)
                return;

            fileSystemWatcher.EnableRaisingEvents = false;
            fileSystemWatcher.Renamed -= OnFileRenamed;
            fileSystemWatcher.Changed -= OnFileChanged;
            fileSystemWatcher.Deleted -= OnFileDeleted;
            fileSystemWatcher.Created -= OnFileCreated;
            fileSystemWatcher.Error -= OnFileSystemError;
            fileSystemWatcher.Dispose();
            fileSystemWatcher = null;
        }

        private void InitializeFileSystemWatcher(string path)
        {
            DisposeFileSystemWatcher();

            fileSystemWatcher = new FileSystemWatcher(path)
            {
                EnableRaisingEvents = true,
                IncludeSubdirectories = true,
                Filter = "*.*",
                NotifyFilter = NotifyFilters.Attributes | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
                SynchronizingObject = this
            };
            fileSystemWatcher.Renamed += OnFileRenamed;
            fileSystemWatcher.Changed += OnFileChanged;
            fileSystemWatcher.Deleted += OnFileDeleted;
            fileSystemWatcher.Created += OnFileCreated;
            fileSystemWatcher.Error += OnFileSystemError;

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

            if (!Directory.Exists(path))
            {
                MessageBox.Show("Not a valid directory path!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            string normalizedPath = Path.GetFullPath(path);
            bool sameDirectory = currentDirectory != null &&
                string.Equals(Path.GetFullPath(currentDirectory.FullName), normalizedPath, StringComparison.OrdinalIgnoreCase);

            if (!sameDirectory || fileSystemWatcher == null)
                InitializeFileSystemWatcher(normalizedPath);

            if (!gameDirBox.Items.Contains(path))
                gameDirBox.Items.Add(path);
            while (gameDirBox.Items.Count > 5)
                gameDirBox.Items.RemoveAt(0);
            recentGameDirPaths = gameDirBox.Items.Cast<string>().ToArray();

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

        private async Task RefreshCachedSizesAsync()
        {
            if (IsDisposed || Disposing)
                return;

            string rootDirectory = currentDirectory?.FullName ?? gameDirBox.Text;
            if (string.IsNullOrEmpty(rootDirectory))
                return;

            List<string> fileRelativeKeys = GetCheckedNodes(treeView1.Nodes, true)
                .Where(node => node.ImageIndex != 0 && node.Tag is string)
                .Select(node => (string)node.Tag)
                .ToList();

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

            if (IsDisposed || Disposing ||
                cancellationToken.IsCancellationRequested ||
                requestVersion != sizeRefreshRequestVersion ||
                scanVersion != treeScanRequestVersion)
                return;

            cachedFileLengths = refreshedSizes;
            CalculateTotalISOSize();
        }

        private async void buttonRunButton_Click(object sender, EventArgs e)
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
            if (buildCoordinator.IsBuilding)
                return false;

            string outputPath = outputDir;
            string rootDirectory = currentDirectory?.FullName ?? gameDirBox.Text;

            if (string.IsNullOrEmpty(outputPath) || !Directory.Exists(Path.GetDirectoryName(outputPath)) || string.IsNullOrEmpty(rootDirectory) || !Directory.Exists(rootDirectory))
            {
                MessageBox.Show($"\"{label4.Text}\" and/or \"{label3.Text}\" not specified or not a valid directory path", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            BuildIsoRequest request = BuildIsoCoordinator.PrepareRequest(
                rootDirectory,
                outputPath,
                GetCheckedNodes(treeView1.Nodes));

            statusClearTimer.Stop();
            toolStripStatusLabel1.Text = "Build in progress...";
            statusStrip1.Update();

            try
            {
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
            finally
            {
                if (closeAfterBuildCompletes && !IsDisposed && !Disposing)
                {
                    closeAfterBuildCompletes = false;
                    Close();
                }
            }
        }

        private async void button5_Click(object sender, EventArgs e)
        {
            await BuildPS2ISOAsync(outputIsoPath.Text);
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
            CreateDirectoryNodeTree(gameDirBox.Text);
        }

        private void ScheduleFileSystemRefresh(FileSystemRefreshKind kind)
        {
            if (IsDisposed || Disposing || kind == FileSystemRefreshKind.None)
                return;

            fsWatcherDebouncer.Schedule(kind);
        }

        private void OnFileSystemRefreshDebounced(FileSystemRefreshKind refreshKind)
        {
            if (refreshKind == FileSystemRefreshKind.None)
                return;

            UiThreadMarshaler.PostDeferred(this, () => ApplyFileSystemRefresh(refreshKind));
        }

        private void ApplyFileSystemRefresh(FileSystemRefreshKind refreshKind)
        {
            if (IsDisposed || Disposing || refreshKind == FileSystemRefreshKind.None)
                return;

            if (refreshKind == FileSystemRefreshKind.FullRebuild)
            {
                string targetPath = currentDirectory?.FullName ?? gameDirBox.Text;
                if (!string.IsNullOrEmpty(targetPath) && Directory.Exists(targetPath))
                    CreateDirectoryNodeTree(targetPath);
            }
            else if (refreshKind == FileSystemRefreshKind.SizeOnly)
            {
                _ = RefreshCachedSizesAsync();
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
                ScheduleFileSystemRefresh(FileSystemRefreshKind.SizeOnly);
            }
            else
                ScheduleFileSystemRefresh(FileSystemRefreshKind.FullRebuild);
        }

        private void OnFileChanged(object sender, FileSystemEventArgs e)
        {
            if (e.ChangeType != WatcherChangeTypes.Renamed)
                ScheduleFileSystemRefresh(FileSystemRefreshKind.SizeOnly);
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

            try
            {
                watcher.EnableRaisingEvents = false;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (IsDisposed || Disposing)
                return;

            MessageBox.Show($"Failed to watch for filesystem changes ({e?.GetException()})\n.FileSystemWatcher is now disabled", "FileSystemWatcher Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

}
