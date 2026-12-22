using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public readonly record struct HeaderEditResult(uint OldAssetID, AssetHost UpdatedHost);

public static class ArchiveAssetMutationCoordinator
{
    public static bool IsViewablePositionableHost(AssetHost host)
    {
        if (host == null)
            return false;
        if (host.LegacyAsset is AssetSFX { PlayIn3D: false })
            return false;
        if (host.EvilHopAsset is EvilHop.Assets.SoundFXAsset { Positional: false })
            return false;

        var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
        return adapter != null && adapter.IsPositionable;
    }

    public static AssetHost GetNextViewableHost(
        IEnumerable<AssetHost> selectedHosts,
        ref int currentView)
    {
        if (selectedHosts == null)
            return null;

        var hosts = selectedHosts
            .Where(IsViewablePositionableHost)
            .ToArray();
        if (hosts.Length == 0)
            return null;

        currentView++;
        if (currentView >= hosts.Length)
            currentView = 0;
        return hosts[currentView];
    }

    public static AssetHost CreateGroupHost(
        Archive archive,
        int layerIndex,
        IEnumerable<uint> selectedAssetIds)
    {
        ArgumentNullException.ThrowIfNull(archive);

        AssetHost groupHost = AssetFactory.GenerateTemplateHosts(
            archive.Game,
            archive.Platform,
            archive.ContainsAsset,
            AssetTemplate.Group,
            position: new Vector3(),
            formatProfile: archive.FormatProfile)[0];
        EvilHopAddSelectedAdapter.AddItems(groupHost, selectedAssetIds);
        return archive.AddNewAssetHost(groupHost, layerIndex);
    }

    public static bool TryAddMultipleAssetHosts(
        Archive archive,
        IEnumerable<AssetHost> hosts,
        int layerIndex,
        bool replaceExisting,
        Func<IEnumerable<AssetKind>, bool> confirmAssetTypes,
        Func<IDisposable> beginMutationBatch,
        Func<IDisposable> beginTransactionScope,
        Action<List<AssetHost>> onHostsAdded,
        out List<AssetHost> addedHosts,
        Func<bool> canContinue = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(hosts);
        ArgumentNullException.ThrowIfNull(confirmAssetTypes);

        var hostList = hosts.ToList();
        if (!confirmAssetTypes(hostList.Select(host => host.AssetKind)))
        {
            addedHosts = null;
            return false;
        }

        if (canContinue != null && !canContinue())
        {
            addedHosts = null;
            return false;
        }

        List<AssetHost> result;
        using (beginMutationBatch?.Invoke())
        {
            using (beginTransactionScope?.Invoke())
            {
                result = archive.AddMultipleAssetHosts(hostList, layerIndex, replaceExisting);
            }

            onHostsAdded?.Invoke(result);
        }

        addedHosts = result;
        return true;
    }

    public static bool TryRemoveAssetHosts(
        IEnumerable<uint> assetIDs,
        Action<HashSet<uint>> removeAssets,
        out HashSet<uint> removedAssetIds,
        Action beginTextureUpdates = null,
        Action endTextureUpdates = null)
    {
        ArgumentNullException.ThrowIfNull(removeAssets);

        if (assetIDs == null)
        {
            removedAssetIds = null;
            return false;
        }

        var ids = assetIDs as HashSet<uint> ?? assetIDs.ToHashSet();
        if (ids.Count == 0)
        {
            removedAssetIds = null;
            return false;
        }

        bool textureUpdatesBegun = false;
        try
        {
            if (beginTextureUpdates != null)
            {
                beginTextureUpdates();
                textureUpdatesBegun = true;
            }

            removeAssets(ids);
        }
        finally
        {
            if (textureUpdatesBegun)
                endTextureUpdates?.Invoke();
        }

        removedAssetIds = ids;
        return true;
    }

    public static AssetHost ApplyHeaderEditRecord(
        Archive archive,
        uint oldAssetID,
        int layerIndex,
        AssetRecord record,
        bool updateReferences = false,
        IEnumerable<Archive> referenceArchives = null,
        Func<Archive, IDisposable> beginPropertyChangeBatchForArchive = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(record);

        archive.RemoveAsset(oldAssetID, false);

        var result = archive.AddNewAssetHost(record, layerIndex);

        if (oldAssetID != result.AssetID)
            result.SyncEmbeddedSelfIds(force: true);

        if (updateReferences && oldAssetID != result.AssetID && referenceArchives != null)
        {
            foreach (var targetArchive in referenceArchives)
            {
                if (targetArchive == null)
                    continue;

                using (beginPropertyChangeBatchForArchive?.Invoke(targetArchive))
                {
                    targetArchive.Transformer.ReplaceReferences(oldAssetID, result.AssetID);
                }
            }
        }

        return result;
    }

    public static AssetHost ExecuteImportAsset(
        Archive targetArchive,
        int selectedLayerIndex,
        Func<bool> canContinue,
        Func<AssetRecord> showInitialHeaderDialog,
        Func<AssetRecord, DialogResult> showOverwriteDialog,
        Func<AssetRecord, AssetRecord> showRetryHeaderDialog,
        Func<AssetKind, bool> confirmAssetType,
        Func<IDisposable> beginTransactionScope)
    {
        ArgumentNullException.ThrowIfNull(targetArchive);
        ArgumentNullException.ThrowIfNull(canContinue);
        ArgumentNullException.ThrowIfNull(showInitialHeaderDialog);
        ArgumentNullException.ThrowIfNull(showOverwriteDialog);
        ArgumentNullException.ThrowIfNull(showRetryHeaderDialog);
        ArgumentNullException.ThrowIfNull(confirmAssetType);

        if (!targetArchive.AutoLayers && selectedLayerIndex == -1)
            return null;

        AssetRecord record = ArchiveEditorPromptWorkflows.ResolveAssetHeaderWithArchiveGuard(
            canContinue: canContinue,
            showInitialHeaderDialog: showInitialHeaderDialog,
            requiresOverwriteConfirmation: r => targetArchive.ContainsAsset(r.AssetID),
            showOverwriteDialog: showOverwriteDialog,
            showRetryHeaderDialog: showRetryHeaderDialog,
            confirmAssetTypes: r => confirmAssetType(r.AssetKind));

        if (record == null)
            return null;

        if (!targetArchive.AutoLayers && (selectedLayerIndex < 0 || selectedLayerIndex >= targetArchive.LayerCount))
            return null;

        using (beginTransactionScope?.Invoke())
        {
            return targetArchive.AddNewAssetHost(record, selectedLayerIndex);
        }
    }

    public static HeaderEditResult? ExecuteHeaderEdit(
        Archive targetArchive,
        AssetHost host,
        Func<bool> canContinue,
        Func<AssetRecord, AssetRecord> showInitialHeaderDialog,
        Func<AssetRecord, DialogResult> showOverwriteDialog,
        Func<AssetRecord, AssetRecord> showRetryHeaderDialog,
        Func<AssetKind, bool> confirmAssetType,
        Func<IDisposable> beginTransactionScope,
        bool updateReferences = false,
        Func<IEnumerable<Archive>> getReferenceArchives = null,
        Func<Archive, IDisposable> beginPropertyChangeBatchForArchive = null)
    {
        ArgumentNullException.ThrowIfNull(targetArchive);
        ArgumentNullException.ThrowIfNull(canContinue);
        ArgumentNullException.ThrowIfNull(showInitialHeaderDialog);
        ArgumentNullException.ThrowIfNull(showOverwriteDialog);
        ArgumentNullException.ThrowIfNull(showRetryHeaderDialog);
        ArgumentNullException.ThrowIfNull(confirmAssetType);

        if (host == null)
            return null;

        var oldAssetID = host.AssetID;

        AssetRecord record = ArchiveEditorPromptWorkflows.ResolveAssetHeaderWithArchiveGuard(
            canContinue: canContinue,
            showInitialHeaderDialog: () => showInitialHeaderDialog(
                host.ToAssetRecord(targetArchive.Game, targetArchive.Platform)),
            requiresOverwriteConfirmation: r => oldAssetID != r.AssetID && targetArchive.ContainsAsset(r.AssetID),
            showOverwriteDialog: showOverwriteDialog,
            showRetryHeaderDialog: showRetryHeaderDialog,
            confirmAssetTypes: r => r.AssetKind == host.AssetKind || confirmAssetType(r.AssetKind));

        if (record == null)
            return null;

        if (!targetArchive.ContainsAsset(oldAssetID))
            return null;

        int oldLayer = targetArchive.GetLayerFromAssetID(oldAssetID);

        IEnumerable<Archive> referenceArchives = getReferenceArchives?.Invoke();
        AssetHost updatedHost;
        using (beginTransactionScope?.Invoke())
        {
            updatedHost = ApplyHeaderEditRecord(
                targetArchive,
                oldAssetID,
                oldLayer,
                record,
                updateReferences,
                referenceArchives,
                beginPropertyChangeBatchForArchive);
        }

        return new HeaderEditResult(oldAssetID, updatedHost);
    }

    public static List<AssetHost> ExecuteDuplicateAssetHosts(
        Archive archive,
        AssetClipboardAndTemplateCoordinator clipboardAndTemplateCoordinator,
        IEnumerable<AssetHost> selectedHosts,
        bool updateReferencesOnCopy,
        Func<IDisposable> beginMutationBatch,
        Func<IDisposable> beginTransactionScope,
        Action<IEnumerable<AssetHost>> onHostsDuplicated)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(clipboardAndTemplateCoordinator);

        var selectedList = selectedHosts?.ToList() ?? [];
        if (selectedList.Count == 0)
            return [];

        var duplicated = clipboardAndTemplateCoordinator.PrepareDuplicateAssetHosts(
            selectedList,
            archive.GetLayerFromAssetID,
            archive.ContainsAsset,
            updateReferencesOnCopy);

        var addedHosts = new List<AssetHost>(duplicated.Count);
        using (beginMutationBatch?.Invoke())
        {
            using (beginTransactionScope?.Invoke())
            {
                foreach (var (host, layerIndex) in duplicated)
                    addedHosts.Add(archive.AddNewAssetHost(host, layerIndex));
            }

            onHostsDuplicated?.Invoke(addedHosts);
        }

        return addedHosts;
    }

    public static List<AssetHost> ExecuteTemplatePlacement(
        Archive archive,
        AssetClipboardAndTemplateCoordinator coordinator,
        AssetTemplate template,
        IReadOnlyList<Vector3> positions,
        int selectedLayerIndex,
        Func<IEnumerable<AssetKind>, bool> confirmAssetTypes,
        Func<IDisposable> beginMutationBatch,
        Func<IDisposable> beginTransactionScope,
        Action<List<AssetHost>> onHostsAdded,
        Action<string, string> showPlacementError,
        Func<bool> canContinue = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(coordinator);

        if (positions == null || positions.Count == 0)
            return null;

        TemplateHostPlacementResult placement = coordinator.PrepareTemplatePlacementHostsBatch(
            template,
            positions,
            archive.AutoLayers,
            selectedLayerIndex,
            archive.Game,
            archive.Platform,
            archive.ContainsAsset,
            formatProfile: archive.FormatProfile);

        if (!placement.Succeeded)
        {
            showPlacementError?.Invoke(placement.ErrorMessage, placement.ErrorTitle);
            return null;
        }

        if (placement.Hosts == null || placement.Hosts.Count == 0 ||
            !TryAddMultipleAssetHosts(
                archive,
                placement.Hosts,
                selectedLayerIndex,
                replaceExisting: false,
                confirmAssetTypes,
                beginMutationBatch,
                beginTransactionScope,
                onHostsAdded,
                out List<AssetHost> addedHosts,
                canContinue))
        {
            return null;
        }

        return addedHosts;
    }
}
