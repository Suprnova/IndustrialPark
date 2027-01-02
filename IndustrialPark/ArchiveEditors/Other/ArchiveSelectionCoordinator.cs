using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class ArchiveSelectionCoordinator
{
    private bool selectionUpdatePending;
    private bool pendingClearOtherEditors = true;
    private int selectionUpdateGeneration;

    public bool IsSelectionUpdatePending => selectionUpdatePending;
    public int CurrentGeneration => selectionUpdateGeneration;

    public void CancelPendingSelectionUpdate()
    {
        selectionUpdatePending = false;
        pendingClearOtherEditors = true;
        selectionUpdateGeneration++;
    }

    public void QueueSelectionChanged(
        bool shouldClearOthers,
        Func<Action, bool> scheduleDeferred,
        Action<int> applySelectionChanged)
    {
        ArgumentNullException.ThrowIfNull(applySelectionChanged);

        if (!selectionUpdatePending)
        {
            selectionUpdatePending = true;
            pendingClearOtherEditors = shouldClearOthers;
            int generation = selectionUpdateGeneration;

            bool scheduled = false;
            try
            {
                if (scheduleDeferred != null)
                {
                    scheduled = scheduleDeferred(() => applySelectionChanged(generation));
                }
                else
                {
                    applySelectionChanged(generation);
                    scheduled = true;
                }
            }
            finally
            {
                if (!scheduled)
                    RollbackPendingSelectionUpdateIfMatching(generation);
            }
        }
        else if (!shouldClearOthers)
        {
            pendingClearOtherEditors = false;
        }
    }

    private void RollbackPendingSelectionUpdateIfMatching(int generation)
    {
        if (selectionUpdatePending && selectionUpdateGeneration == generation)
        {
            selectionUpdatePending = false;
            pendingClearOtherEditors = true;
            selectionUpdateGeneration++;
        }
    }

    public bool TryConsumePendingSelectionUpdate(int generation, out bool clearOtherEditors)
    {
        if (generation != selectionUpdateGeneration)
        {
            clearOtherEditors = false;
            return false;
        }

        selectionUpdatePending = false;
        clearOtherEditors = pendingClearOtherEditors;
        pendingClearOtherEditors = true;
        return true;
    }

    public static List<AssetHost> BuildUpdatedSelection(
        IEnumerable<AssetHost> currentSelectedHosts,
        AssetHost host,
        bool addToSelection,
        bool toggleSelection)
    {
        var selected = new List<AssetHost>();
        if ((addToSelection || toggleSelection) && currentSelectedHosts != null)
            selected.AddRange(currentSelectedHosts);

        if (host != null)
        {
            if (toggleSelection && selected.Contains(host))
                selected.Remove(host);
            else
                selected.Add(host);
        }

        return selected;
    }

    public static bool TryBuildSelectionWithoutAsset(
        Archive archive,
        uint? assetID,
        IEnumerable<AssetHost> selectedHosts,
        out List<AssetHost> updatedSelection)
    {
        updatedSelection = null;
        if (archive == null || !assetID.HasValue || !archive.ContainsAsset(assetID.Value))
            return false;

        var hosts = selectedHosts?.ToList() ?? [];
        if (hosts.RemoveAll(h => h != null && h.AssetID == assetID.Value) == 0)
            return false;

        updatedSelection = hosts;
        return true;
    }

    public static AssetHost ResolveLegacyHost(Archive archive, Asset asset)
    {
        if (asset == null)
            return null;

        return archive != null && archive.TryGetHost(asset.assetID, out var existingHost)
            ? existingHost
            : AssetHost.FromLegacy(asset, archive?.Platform ?? Platform.GameCube, asset.alignment);
    }

    public static List<AssetHost> ResolveContainedLegacyHosts(Archive archive, IEnumerable<Asset> assets)
    {
        var hosts = new List<AssetHost>();
        if (archive == null || assets == null)
            return hosts;

        foreach (Asset asset in assets)
        {
            if (asset == null || !archive.ContainsAsset(asset.assetID))
                continue;

            hosts.Add(archive.TryGetHost(asset.assetID, out var existingHost)
                ? existingHost
                : AssetHost.FromLegacy(asset, archive.Platform, asset.alignment));
        }

        return hosts;
    }

    public static List<AssetHost> ResolveOwnedLegacyHosts(Archive archive, IEnumerable<Asset> assets)
    {
        var hosts = new List<AssetHost>();
        if (archive == null || assets == null)
            return hosts;

        foreach (Asset asset in assets)
        {
            if (asset != null && archive.TryGetHost(asset.assetID, out var existingHost) && ReferenceEquals(existingHost.LegacyAsset, asset))
                hosts.Add(existingHost);
        }

        return hosts;
    }

    public static HashSet<AssetHost> ResolveLegacyHostSet(Archive archive, IEnumerable<Asset> assets)
    {
        var hosts = new HashSet<AssetHost>();
        if (archive == null || assets == null)
            return hosts;

        foreach (Asset asset in assets)
        {
            if (asset != null && archive.TryGetHost(asset.assetID, out var host))
                hosts.Add(host);
        }

        return hosts;
    }

    public static List<AssetHost> ResolveAnyLegacyHosts(Archive archive, IEnumerable<Asset> assets)
    {
        var hosts = new List<AssetHost>();
        if (assets == null)
            return hosts;

        foreach (Asset asset in assets)
        {
            if (asset != null)
                hosts.Add(ResolveLegacyHost(archive, asset));
        }

        return hosts;
    }

    public static HashSet<uint> HideArchiveHostsById(Archive archive, IEnumerable<uint> assetIDs)
    {
        if (archive == null || assetIDs == null)
            return null;

        HashSet<uint> hiddenIDs = null;
        foreach (uint id in assetIDs)
        {
            if (archive.TryGetHost(id, out AssetHost host))
            {
                if (!host.IsInvisible)
                    host.IsInvisible = true;
                (hiddenIDs ??= []).Add(id);
            }
        }

        return hiddenIDs;
    }

    public static bool UnhideAllArchiveHosts(Archive archive)
    {
        if (archive == null)
            return false;

        bool unhid = false;
        foreach (AssetHost host in archive.Hosts)
        {
            if (host.IsInvisible)
            {
                host.IsInvisible = false;
                unhid = true;
            }
        }

        return unhid;
    }
}
