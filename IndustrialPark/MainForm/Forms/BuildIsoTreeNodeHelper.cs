using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark
{
    internal static class BuildIsoTreeNodeHelper
    {
        public static string ResolveNodeAbsolutePath(string gameDirectory, TreeNode node)
        {
            if (string.IsNullOrEmpty(gameDirectory) || node == null)
                return string.Empty;

            if (node.Tag is string relativeKey)
                return string.IsNullOrEmpty(relativeKey)
                    ? gameDirectory
                    : Path.Combine(gameDirectory, relativeKey);

            return ResolveNodeAbsolutePath(gameDirectory, node.FullPath);
        }

        public static string ResolveNodeAbsolutePath(string gameDirectory, string nodeFullPath)
        {
            if (string.IsNullOrEmpty(gameDirectory))
                return nodeFullPath ?? string.Empty;

            if (string.IsNullOrEmpty(nodeFullPath))
                return gameDirectory;

            DirectoryInfo parent = Directory.GetParent(gameDirectory);
            if (parent != null)
                return Path.Combine(parent.FullName, nodeFullPath);

            // Drive root (e.g., "C:\") has no parent directory.
            // Strip the root node label prefix from nodeFullPath and combine with gameDirectory.
            string rootName = new DirectoryInfo(gameDirectory).Name;
            string trimmedRoot = rootName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalizedNodePath = nodeFullPath.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

            if (string.Equals(normalizedNodePath, rootName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalizedNodePath, trimmedRoot, StringComparison.OrdinalIgnoreCase))
                return gameDirectory;

            if (normalizedNodePath.StartsWith(rootName, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = normalizedNodePath.Substring(rootName.Length).TrimStart(Path.DirectorySeparatorChar);
                return string.IsNullOrEmpty(suffix) ? gameDirectory : Path.Combine(gameDirectory, suffix);
            }

            if (normalizedNodePath.StartsWith(trimmedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = normalizedNodePath.Substring(trimmedRoot.Length + 1).TrimStart(Path.DirectorySeparatorChar);
                return string.IsNullOrEmpty(suffix) ? gameDirectory : Path.Combine(gameDirectory, suffix);
            }

            return Path.Combine(gameDirectory, normalizedNodePath.TrimStart(Path.DirectorySeparatorChar));
        }

        public static TreeNode CreateDirectoryNodeFromSnapshot(
            BuildIsoDirectorySnapshot snapshot,
            HashSet<string> lastCheckedNodes,
            FileExtensionIconCache extensionIconCache,
            ImageList imageList)
        {
            var directoryNode = new TreeNode(snapshot.Name)
            {
                Tag = snapshot.RelativeKey,
                Checked = lastCheckedNodes.Contains(snapshot.RelativeKey) || lastCheckedNodes.Count == 0,
                ImageIndex = 0,
                SelectedImageIndex = 0
            };

            foreach (var directory in snapshot.Directories)
                directoryNode.Nodes.Add(CreateDirectoryNodeFromSnapshot(directory, lastCheckedNodes, extensionIconCache, imageList));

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
                    imageList.Images.ContainsKey,
                    Icon.ExtractAssociatedIcon,
                    (ext, icon) => imageList.Images.Add(ext, icon));
                fileNode.ImageKey = file.Extension;
                fileNode.SelectedImageKey = file.Extension;
                directoryNode.Nodes.Add(fileNode);
            }

            return directoryNode;
        }

        public static void PopulateDirectoryTree(
            TreeView treeView,
            BuildIsoDirectorySnapshot rootSnapshot,
            HashSet<string> lastCheckedNodes,
            FileExtensionIconCache extensionIconCache,
            ImageList imageList)
        {
            treeView.BeginUpdate();
            try
            {
                treeView.Nodes.Clear();
                treeView.Nodes.Add(CreateDirectoryNodeFromSnapshot(rootSnapshot, lastCheckedNodes, extensionIconCache, imageList));
                treeView.TopNode?.Expand();
            }
            finally
            {
                treeView.EndUpdate();
            }
        }

        public static void PropagateCheckState(TreeView treeView, TreeNode node)
        {
            treeView.BeginUpdate();
            try
            {
                CheckAllChildNodes(node);
                CheckAllParentNodes(node);
            }
            finally
            {
                treeView.EndUpdate();
            }
        }

        public static void UpdateComboBoxItems(ComboBox comboBox, string[] items, bool preserveText)
        {
            comboBox.BeginUpdate();
            try
            {
                string currentText = preserveText ? comboBox.Text : null;
                comboBox.Items.Clear();
                comboBox.Items.AddRange(items);
                if (preserveText && !string.Equals(comboBox.Text, currentText, StringComparison.Ordinal))
                    comboBox.Text = currentText;
            }
            finally
            {
                comboBox.EndUpdate();
            }
        }

        public static void CheckAllChildNodes(TreeNode node)
        {
            if (node == null)
                return;

            foreach (TreeNode child in node.Nodes)
            {
                child.Checked = node.Checked;
                CheckAllChildNodes(child);
            }
        }

        public static void CheckAllParentNodes(TreeNode node)
        {
            if (node?.Parent == null)
                return;

            node.Parent.Checked = node.Parent.Nodes.Cast<TreeNode>().Any(i => i.Checked);
            CheckAllParentNodes(node.Parent);
        }

        public static List<TreeNode> GetCheckedNodes(TreeNodeCollection nodes, bool allNodes = false)
        {
            var checkedNodes = new List<TreeNode>();
            if (nodes == null)
                return checkedNodes;

            foreach (TreeNode node in nodes)
            {
                if (node.Checked || allNodes)
                    checkedNodes.Add(node);

                if (node.Nodes.Count > 0)
                    checkedNodes.AddRange(GetCheckedNodes(node.Nodes, allNodes));
            }

            return checkedNodes;
        }

        public static HashSet<string> CaptureCheckedRelativeKeys(TreeNodeCollection nodes) =>
            new(
                GetCheckedNodes(nodes)
                    .Select(node => node.Tag as string)
                    .Where(key => key != null),
                StringComparer.OrdinalIgnoreCase);

        public static List<string> GetAllFileRelativeKeys(TreeNodeCollection nodes) =>
            GetCheckedNodes(nodes, allNodes: true)
                .Where(node => node.ImageIndex != 0 && node.Tag is string)
                .Select(node => (string)node.Tag)
                .ToList();

        public static (long CheckedBytes, long TotalBytes) CalculateCachedIsoSizes(
            TreeNodeCollection nodes,
            IReadOnlyDictionary<string, long> cachedFileLengths)
        {
            if (nodes == null || cachedFileLengths == null || cachedFileLengths.Count == 0)
                return (0, 0);

            long checkedBytes = 0;
            long totalBytes = 0;
            AccumulateCachedIsoSizes(nodes, cachedFileLengths, ref checkedBytes, ref totalBytes);
            return (checkedBytes, totalBytes);
        }

        private static void AccumulateCachedIsoSizes(
            TreeNodeCollection nodes,
            IReadOnlyDictionary<string, long> cachedFileLengths,
            ref long checkedBytes,
            ref long totalBytes)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.ImageIndex != 0 &&
                    node.Tag is string relativeKey &&
                    cachedFileLengths.TryGetValue(relativeKey, out long fileSize))
                {
                    totalBytes += fileSize;
                    if (node.Checked)
                        checkedBytes += fileSize;
                }

                if (node.Nodes.Count > 0)
                    AccumulateCachedIsoSizes(node.Nodes, cachedFileLengths, ref checkedBytes, ref totalBytes);
            }
        }

        public static bool TryRenameNodeByRelativePath(TreeNodeCollection nodes, string oldRelativePath, string newRelativePath)
        {
            string normalizedOld = BuildIsoDirectoryScanner.NormalizeRelativePath(oldRelativePath);
            string normalizedNew = BuildIsoDirectoryScanner.NormalizeRelativePath(newRelativePath);
            if (string.IsNullOrEmpty(normalizedOld) || string.IsNullOrEmpty(normalizedNew))
                return false;

            TreeNode match = FindNodeByRelativePath(nodes, normalizedOld);
            if (match == null)
                return false;

            match.Text = Path.GetFileName(normalizedNew);
            UpdateNodeRelativePathPrefix(match, normalizedOld, normalizedNew);
            return true;
        }

        public static bool TryDeleteNodeByRelativePath(TreeNodeCollection nodes, string relativePath)
        {
            string normalized = BuildIsoDirectoryScanner.NormalizeRelativePath(relativePath);
            if (string.IsNullOrEmpty(normalized))
                return false;

            TreeNode match = FindNodeByRelativePath(nodes, normalized);
            if (match == null)
                return false;

            match.Remove();
            return true;
        }

        public static TreeNode FindNodeByRelativePath(TreeNodeCollection nodes, string normalizedRelativePath)
        {
            if (nodes == null)
                return null;

            foreach (TreeNode node in nodes)
            {
                if (node.Tag is string tagPath &&
                    string.Equals(tagPath, normalizedRelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    return node;
                }

                if (node.Nodes.Count > 0)
                {
                    TreeNode childMatch = FindNodeByRelativePath(node.Nodes, normalizedRelativePath);
                    if (childMatch != null)
                        return childMatch;
                }
            }

            return null;
        }

        private static void UpdateNodeRelativePathPrefix(TreeNode node, string oldPrefix, string newPrefix)
        {
            if (node.Tag is string currentTag)
            {
                if (string.Equals(currentTag, oldPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    node.Tag = newPrefix;
                }
                else if (currentTag.StartsWith(oldPrefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    node.Tag = newPrefix + currentTag.Substring(oldPrefix.Length);
                }
            }

            foreach (TreeNode child in node.Nodes)
                UpdateNodeRelativePathPrefix(child, oldPrefix, newPrefix);
        }
    }
}
