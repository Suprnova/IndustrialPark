using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

public static class ArchiveWorkspaceCoordinator
{
    public static TEditor GetTargetArchiveEditor<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> isTargeted,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(isTargeted);
        ArgumentNullException.ThrowIfNull(hasArchive);

        if (editors == null)
            return null;

        return editors.FirstOrDefault(ae =>
            ae != null &&
            isTargeted(ae) &&
            hasArchive(ae) &&
            (isBusyOrClosing == null || !isBusyOrClosing(ae)));
    }

    /// <summary>
    /// Finds the game that an archive which could belong to several games shares with the archives already open.
    /// </summary>
    /// <param name="openGames">The game of each open archive.</param>
    /// <param name="candidates">The games the archive could belong to, or an empty list when any game is possible.</param>
    /// <returns>The open archives' game, or <see langword="null"/> if they don't agree on one of the candidates.</returns>
    public static GameVersion? FindSharedGame(IEnumerable<GameVersion> openGames, IReadOnlyList<GameVersion> candidates) =>
        openGames.Distinct().ToList() is [var game] && (candidates.Count == 0 || candidates.Contains(game)) ? game : null;

    public static TEditor FindEditorContainingAsset<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> containsAsset)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(containsAsset);

        if (editors == null)
            return null;

        return editors.FirstOrDefault(ae => ae != null && containsAsset(ae));
    }

    public static TEditor FindEditorContainingHost<TEditor>(
        IEnumerable<TEditor> editors,
        AssetHost host,
        Func<TEditor, AssetHost, bool> containsExactHost,
        Func<TEditor, uint, bool> containsAssetId)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(containsExactHost);
        ArgumentNullException.ThrowIfNull(containsAssetId);

        if (editors == null || host == null)
            return null;

        var editorList = editors as IReadOnlyList<TEditor> ?? editors.ToList();
        return editorList.FirstOrDefault(ae => ae != null && containsExactHost(ae, host))
            ?? editorList.FirstOrDefault(ae => ae != null && containsAssetId(ae, host.AssetID));
    }

    public static void SetSelectedAssetIds<TEditor>(
        IEnumerable<TEditor> editors,
        IEnumerable<uint> assetIDs,
        bool clearIfEmpty,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, uint, AssetHost> resolveHostById,
        Action<TEditor, IReadOnlyList<AssetHost>, bool> setSelectedHosts)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(resolveHostById);
        ArgumentNullException.ThrowIfNull(setSelectedHosts);

        if (editors == null)
            return;

        var idList = assetIDs?.ToList() ?? [];
        foreach (var ae in editors)
        {
            if (ae == null || !hasArchive(ae))
                continue;

            var matchingHosts = new List<AssetHost>();
            foreach (uint id in idList)
            {
                AssetHost host = resolveHostById(ae, id);
                if (host != null)
                    matchingHosts.Add(host);
            }

            setSelectedHosts(ae, matchingHosts, clearIfEmpty);
        }
    }

    public static void SetSelectedHosts<TEditor>(
        IEnumerable<TEditor> editors,
        IEnumerable<AssetHost> hosts,
        bool clearIfEmpty,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, AssetHost, bool> containsHost,
        Action<TEditor, IReadOnlyList<AssetHost>, bool> setSelectedHosts)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(containsHost);
        ArgumentNullException.ThrowIfNull(setSelectedHosts);

        if (editors == null)
            return;

        var hostList = hosts?.Where(h => h != null).ToList() ?? [];
        foreach (var ae in editors)
        {
            if (ae == null || !hasArchive(ae))
                continue;

            var matchingHosts = hostList.Where(host => containsHost(ae, host)).ToList();
            setSelectedHosts(ae, matchingHosts, clearIfEmpty);
        }
    }

    public static void SetSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        IEnumerable<Asset> assets,
        bool clearIfEmpty,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, Asset, AssetHost> resolveOwnedHost,
        Action<TEditor, IReadOnlyList<AssetHost>, bool> setSelectedHosts)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(resolveOwnedHost);
        ArgumentNullException.ThrowIfNull(setSelectedHosts);

        if (editors == null)
            return;

        var assetList = assets?.Where(a => a != null).ToList() ?? [];
        foreach (var ae in editors)
        {
            if (ae == null || !hasArchive(ae))
                continue;

            var matchingHosts = new List<AssetHost>();
            foreach (var asset in assetList)
            {
                var host = resolveOwnedHost(ae, asset);
                if (host != null)
                    matchingHosts.Add(host);
            }

            setSelectedHosts(ae, matchingHosts, clearIfEmpty);
        }
    }

    public static int GetNumberOfSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(getSelectedHosts);

        if (editors == null)
            return 0;

        return editors.Where(ae => ae != null).Sum(ae => getSelectedHosts(ae)?.Count() ?? 0);
    }
}
