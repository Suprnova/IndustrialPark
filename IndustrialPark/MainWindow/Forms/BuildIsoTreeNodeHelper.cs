using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Forms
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
            if (node == null || node.GetNodeCount(false) == 0)
                return;

            TreeNodeCollection children = node.Nodes;
            int count = children.Count;
            bool isChecked = node.Checked;
            for (int i = 0; i < count; i++)
            {
                TreeNode child = children[i];
                child.Checked = isChecked;
                CheckAllChildNodes(child);
            }
        }

        public static void CheckAllParentNodes(TreeNode node)
        {
            TreeNode parent = node?.Parent;
            while (parent != null)
            {
                bool anyChecked = false;
                TreeNodeCollection siblings = parent.Nodes;
                int count = siblings.Count;
                for (int i = 0; i < count; i++)
                {
                    if (siblings[i].Checked)
                    {
                        anyChecked = true;
                        break;
                    }
                }

                parent.Checked = anyChecked;
                parent = parent.Parent;
            }
        }

        public static List<TreeNode> GetCheckedNodes(TreeNodeCollection nodes, bool allNodes = false)
        {
            var checkedNodes = new List<TreeNode>();
            CollectCheckedNodes(nodes, checkedNodes, allNodes);
            return checkedNodes;
        }

        public static void CollectCheckedNodes(TreeNodeCollection nodes, List<TreeNode> results, bool allNodes = false)
        {
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            if (nodes == null || nodes.Count == 0)
                return;

            CollectCheckedNodesCore(nodes, results, allNodes);
        }

        private static void CollectCheckedNodesCore(TreeNodeCollection nodes, List<TreeNode> results, bool allNodes)
        {
            int count = nodes.Count;
            for (int i = 0; i < count; i++)
            {
                TreeNode node = nodes[i];
                if (node.Checked || allNodes)
                    results.Add(node);

                if (node.GetNodeCount(false) > 0)
                    CollectCheckedNodesCore(node.Nodes, results, allNodes);
            }
        }

        public static HashSet<string> CaptureCheckedRelativeKeys(TreeNodeCollection nodes)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectCheckedRelativeKeys(nodes, keys);
            return keys;
        }

        public static void CollectCheckedRelativeKeys(TreeNodeCollection nodes, HashSet<string> results)
        {
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            if (nodes == null || nodes.Count == 0)
                return;

            CollectCheckedRelativeKeysCore(nodes, results);
        }

        private static void CollectCheckedRelativeKeysCore(TreeNodeCollection nodes, HashSet<string> results)
        {
            int count = nodes.Count;
            for (int i = 0; i < count; i++)
            {
                TreeNode node = nodes[i];
                if (node.Checked && node.Tag is string key)
                    results.Add(key);

                if (node.GetNodeCount(false) > 0)
                    CollectCheckedRelativeKeysCore(node.Nodes, results);
            }
        }

        public static List<string> GetAllFileRelativeKeys(TreeNodeCollection nodes)
        {
            var keys = new List<string>();
            CollectAllFileRelativeKeys(nodes, keys);
            return keys;
        }

        public static void CollectAllFileRelativeKeys(TreeNodeCollection nodes, List<string> results)
        {
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            if (nodes == null || nodes.Count == 0)
                return;

            CollectAllFileRelativeKeysCore(nodes, results);
        }

        private static void CollectAllFileRelativeKeysCore(TreeNodeCollection nodes, List<string> results)
        {
            int count = nodes.Count;
            for (int i = 0; i < count; i++)
            {
                TreeNode node = nodes[i];
                if (node.ImageIndex != 0 && node.Tag is string key)
                    results.Add(key);

                if (node.GetNodeCount(false) > 0)
                    CollectAllFileRelativeKeysCore(node.Nodes, results);
            }
        }

        public static (long CheckedBytes, long TotalBytes) CalculateCachedIsoSizes(
            TreeNodeCollection nodes,
            IReadOnlyDictionary<string, long> cachedFileLengths)
        {
            if (nodes == null || nodes.Count == 0 || cachedFileLengths == null || cachedFileLengths.Count == 0)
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
            int count = nodes.Count;
            for (int i = 0; i < count; i++)
            {
                TreeNode node = nodes[i];
                if (node.ImageIndex != 0 &&
                    node.Tag is string relativeKey &&
                    cachedFileLengths.TryGetValue(relativeKey, out long fileSize))
                {
                    totalBytes += fileSize;
                    if (node.Checked)
                        checkedBytes += fileSize;
                }

                if (node.GetNodeCount(false) > 0)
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
            string oldPrefixWithSeparator = normalizedOld + Path.DirectorySeparatorChar;
            UpdateNodeRelativePathPrefix(match, normalizedOld, oldPrefixWithSeparator, normalizedNew);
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

            int count = nodes.Count;
            for (int i = 0; i < count; i++)
            {
                TreeNode node = nodes[i];
                if (node.Tag is string tagPath &&
                    string.Equals(tagPath, normalizedRelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    return node;
                }

                if (node.GetNodeCount(false) > 0)
                {
                    TreeNode childMatch = FindNodeByRelativePath(node.Nodes, normalizedRelativePath);
                    if (childMatch != null)
                        return childMatch;
                }
            }

            return null;
        }

        private static void UpdateNodeRelativePathPrefix(
            TreeNode node,
            string oldPrefix,
            string oldPrefixWithSeparator,
            string newPrefix)
        {
            if (node.Tag is string currentTag)
            {
                if (string.Equals(currentTag, oldPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    node.Tag = newPrefix;
                }
                else if (currentTag.StartsWith(oldPrefixWithSeparator, StringComparison.OrdinalIgnoreCase))
                {
                    node.Tag = newPrefix + currentTag.Substring(oldPrefix.Length);
                }
            }

            if (node.GetNodeCount(false) == 0)
                return;

            TreeNodeCollection children = node.Nodes;
            int count = children.Count;
            for (int i = 0; i < count; i++)
                UpdateNodeRelativePathPrefix(children[i], oldPrefix, oldPrefixWithSeparator, newPrefix);
        }
    }
}
