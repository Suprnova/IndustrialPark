using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class ArchiveWorkspaceVisibilityCoordinator
{
    private HashSet<AssetHost> latestHiddenHosts;

    public bool HasLatestHiddenHosts => latestHiddenHosts is { Count: > 0 };

    public void ToggleHideSelectedHosts<TArchive>(
        IReadOnlyList<TArchive> editors,
        Func<TArchive, IEnumerable<AssetHost>> getSelectedHosts,
        Func<TArchive, AssetHost, bool> containsHost,
        Action<TArchive, HashSet<AssetHost>> hideHosts,
        Action<TArchive, HashSet<AssetHost>> unhideHosts,
        Action<TArchive, IReadOnlyList<AssetHost>> setSelectedHosts,
        Func<TArchive, bool> isBusyOrClosing = null)
        where TArchive : class =>
        ToggleHideSelectedHosts(
            editors,
            ref latestHiddenHosts,
            getSelectedHosts,
            containsHost,
            hideHosts,
            unhideHosts,
            setSelectedHosts,
            isBusyOrClosing);

    public void PruneClosedEditorHiddenHosts<TArchive>(
        IReadOnlyList<TArchive> openEditors,
        TArchive closedEditor,
        Func<TArchive, AssetHost, bool> containsHost)
        where TArchive : class =>
        PruneClosedEditorHiddenHosts(openEditors, closedEditor, ref latestHiddenHosts, containsHost);

    public static void ToggleHideSelectedHosts<TArchive>(
        IReadOnlyList<TArchive> editors,
        ref HashSet<AssetHost> latestHiddenHosts,
        Func<TArchive, IEnumerable<AssetHost>> getSelectedHosts,
        Func<TArchive, AssetHost, bool> containsHost,
        Action<TArchive, HashSet<AssetHost>> hideHosts,
        Action<TArchive, HashSet<AssetHost>> unhideHosts,
        Action<TArchive, IReadOnlyList<AssetHost>> setSelectedHosts,
        Func<TArchive, bool> isBusyOrClosing = null)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(getSelectedHosts);
        ArgumentNullException.ThrowIfNull(containsHost);
        ArgumentNullException.ThrowIfNull(hideHosts);
        ArgumentNullException.ThrowIfNull(unhideHosts);
        ArgumentNullException.ThrowIfNull(setSelectedHosts);

        var activeEditors = editors.Where(ae => ae != null && (isBusyOrClosing == null || !isBusyOrClosing(ae))).ToList();
        var hosts = activeEditors.SelectMany(ae => getSelectedHosts(ae) ?? Enumerable.Empty<AssetHost>()).Where(h => h != null).ToHashSet();
        if (hosts.Count > 0)
        {
            foreach (var host in hosts) host.IsInvisible = true;
            foreach (var ae in activeEditors) hideHosts(ae, hosts);
            latestHiddenHosts = hosts;
        }
        else if (latestHiddenHosts is { Count: > 0 })
        {
            HashSet<AssetHost> hostsToUnhide = isBusyOrClosing == null
                ? latestHiddenHosts
                : latestHiddenHosts.Where(host => activeEditors.Any(ae => containsHost(ae, host))).ToHashSet();

            if (hostsToUnhide.Count == 0)
                return;

            foreach (var host in hostsToUnhide) host.IsInvisible = false;
            foreach (var ae in activeEditors)
            {
                unhideHosts(ae, hostsToUnhide);
                var matchingHosts = hostsToUnhide.Where(host => containsHost(ae, host)).ToList();
                if (matchingHosts.Count > 0) setSelectedHosts(ae, matchingHosts);
            }

            if (isBusyOrClosing == null)
            {
                latestHiddenHosts = null;
            }
            else
            {
                latestHiddenHosts.ExceptWith(hostsToUnhide);
                if (latestHiddenHosts.Count == 0)
                    latestHiddenHosts = null;
            }
        }
    }

    public static void PruneClosedEditorHiddenHosts<TArchive>(
        IReadOnlyList<TArchive> openEditors,
        TArchive closedEditor,
        ref HashSet<AssetHost> latestHiddenHosts,
        Func<TArchive, AssetHost, bool> containsHost)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(containsHost);
        if (latestHiddenHosts is not { Count: > 0 }) return;
        if (openEditors is not { Count: > 0 }) { latestHiddenHosts = null; return; }

        latestHiddenHosts.RemoveWhere(host =>
            host == null ||
            (closedEditor != null && containsHost(closedEditor, host)) ||
            !openEditors.Any(ae => ae != null && !ReferenceEquals(ae, closedEditor) && containsHost(ae, host)));

        if (latestHiddenHosts.Count == 0)
            latestHiddenHosts = null;
    }

    public static bool UnhideAllAssets<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, bool> unhideAllAssets,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(unhideAllAssets);

        if (editors == null)
            return false;

        bool unhid = false;
        foreach (var ae in editors)
            if (ae != null && hasArchive(ae) && (isBusyOrClosing == null || !isBusyOrClosing(ae)))
                unhid |= unhideAllAssets(ae);
        return unhid;
    }
}
