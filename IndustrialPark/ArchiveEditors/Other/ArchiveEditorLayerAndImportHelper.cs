using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

internal static class ArchiveEditorLayerAndImportHelper
{
    internal static int ClampLayerSelectionAfterRemoval(int removedIndex, int remainingLayerCount)
    {
        if (remainingLayerCount <= 0)
            return -1;

        return Math.Clamp(removedIndex, 0, remainingLayerCount - 1);
    }

    internal static bool TryResolveSafeLayerSelectionIndex(
        bool autoLayers,
        int candidateLayerIndex,
        int comboBoxItemCount,
        out int selectedIndex)
    {
        if (!autoLayers && candidateLayerIndex >= 0 && candidateLayerIndex < comboBoxItemCount)
        {
            selectedIndex = candidateLayerIndex;
            return true;
        }

        selectedIndex = -1;
        return false;
    }

    internal static (List<AssetHost> Hosts, int LayerIndex, bool NewLayerCreated) ExecuteTextureImport(
        bool autoLayers,
        int selectedLayerIndex,
        int layerCount,
        Func<int, LayerType> getLayerType,
        Func<int> createNewTextureLayer,
        Func<IDisposable> beginTransactionScope,
        Func<int, List<AssetHost>> importAssetHosts,
        Action populateLayerComboBox,
        Func<int> getComboBoxItemCount,
        Action<int> updateLayerLabel)
    {
        ArgumentNullException.ThrowIfNull(getLayerType);
        ArgumentNullException.ThrowIfNull(createNewTextureLayer);
        ArgumentNullException.ThrowIfNull(beginTransactionScope);
        ArgumentNullException.ThrowIfNull(importAssetHosts);
        ArgumentNullException.ThrowIfNull(populateLayerComboBox);
        ArgumentNullException.ThrowIfNull(getComboBoxItemCount);
        ArgumentNullException.ThrowIfNull(updateLayerLabel);

        int layerIndex = selectedLayerIndex;
        bool newLayerCreated = false;
        List<AssetHost> hosts;

        using (beginTransactionScope())
        {
            if (!autoLayers)
            {
                bool isValidLayer = layerIndex >= 0 && layerIndex < layerCount;
                if (!isValidLayer || getLayerType(layerIndex) is not (LayerType.Texture or LayerType.TextureStream))
                {
                    layerIndex = createNewTextureLayer();
                    newLayerCreated = true;
                }
            }

            hosts = importAssetHosts(layerIndex);
        }

        if (!autoLayers)
        {
            if (newLayerCreated || layerIndex < 0 || layerIndex >= getComboBoxItemCount())
                populateLayerComboBox();

            if (layerIndex >= 0 && layerIndex < getComboBoxItemCount())
                updateLayerLabel(layerIndex);
        }

        return (hosts, layerIndex, newLayerCreated);
    }

    internal static ArchiveContainer LoadArchiveContainerForImport(
        string fileName,
        IArchiveContainerAdapter adapter = null,
        GameVersion? knownGame = null,
        Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null)
    {
        adapter ??= ArchiveContainerAdapter.Default;
        var extension = Path.GetExtension(fileName);

        if (string.Equals(extension, ".hip", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".hop", StringComparison.OrdinalIgnoreCase))
            return adapter.Load(fileName, knownGame, resolveAmbiguousGame);

        if (string.Equals(extension, ".ini", StringComparison.OrdinalIgnoreCase))
            return adapter.LoadFromIni(fileName);

        throw new InvalidOperationException("Invalid file: " + fileName);
    }

    internal static List<ArchiveContainer> LoadArchiveContainersForImport(
        IReadOnlyList<string> fileNames,
        IArchiveContainerAdapter adapter = null,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default,
        GameVersion? knownGame = null,
        Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null)
    {
        ArgumentNullException.ThrowIfNull(fileNames);

        var containers = new List<ArchiveContainer>(fileNames.Count);
        for (int i = 0; i < fileNames.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string fileName = fileNames[i];
            progress?.Report(OperationProgress.Create(i, fileNames.Count, Path.GetFileName(fileName)));
            containers.Add(LoadArchiveContainerForImport(fileName, adapter, knownGame, resolveAmbiguousGame));
            progress?.Report(OperationProgress.Create(i + 1, fileNames.Count, Path.GetFileName(fileName)));
        }

        return containers;
    }

    internal static void ApplyImportedHipContainers(
        IReadOnlyList<ArchiveContainer> containers,
        Action<ArchiveContainer> applyContainer)
    {
        ArgumentNullException.ThrowIfNull(containers);
        ArgumentNullException.ThrowIfNull(applyContainer);

        foreach (ArchiveContainer container in containers)
            applyContainer(container);
    }

    internal static async Task ImportHipContainersAsync(
        IReadOnlyList<string> fileNames,
        Func<string, ArchiveContainer> loadContainer,
        Func<IDisposable> beginTransactionScope,
        Action<ArchiveContainer> applyContainer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileNames);
        ArgumentNullException.ThrowIfNull(loadContainer);
        ArgumentNullException.ThrowIfNull(beginTransactionScope);
        ArgumentNullException.ThrowIfNull(applyContainer);

        List<ArchiveContainer> loadedContainers = await Task.Run(() =>
        {
            var containers = new List<ArchiveContainer>(fileNames.Count);
            for (int i = 0; i < fileNames.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                containers.Add(loadContainer(fileNames[i]));
            }
            return containers;
        }, cancellationToken);

        using (beginTransactionScope())
        {
            ApplyImportedHipContainers(loadedContainers, applyContainer);
        }
    }

    internal sealed record PreparedAssetRecordImport(
        List<AssetRecord> Records,
        List<AssetKind> AssetKinds);

    internal static PreparedAssetRecordImport PrepareAssetRecordsForImport(
        IReadOnlyList<AssetRecord> records,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);

        var preparedRecords = new List<AssetRecord>(records.Count);
        var distinctKinds = new HashSet<AssetKind>();
        var orderedKinds = new List<AssetKind>();

        for (int i = 0; i < records.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AssetRecord record = records[i];
            if (record == null)
                continue;

            preparedRecords.Add(record);
            if (distinctKinds.Add(record.AssetKind))
                orderedKinds.Add(record.AssetKind);

            progress?.Report(OperationProgress.Create(i + 1, records.Count, record.AssetName ?? string.Empty));
        }

        return new PreparedAssetRecordImport(preparedRecords, orderedKinds);
    }
}
