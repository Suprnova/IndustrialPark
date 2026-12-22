using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

public class AssetSelectionManager
{
    private readonly Dictionary<uint, AssetHost> selectedHostsById = new();
    private readonly HashSet<AssetHost> selectedHosts = new();
    private readonly HashSet<Asset> selectedLegacyAssets = new();
    private int selectionUpdateBatchDepth;
    private bool selectionChangedPending;

    public IReadOnlySet<AssetHost> SelectedHosts => selectedHosts;

    public IReadOnlySet<Asset> SelectedAssets => selectedLegacyAssets;

    public event Action SelectionChanged;

    public IEnumerable<uint> SelectedAssetIDs => selectedHostsById.Keys;

    public int SelectedAssetCount => selectedHostsById.Count;

    public bool IsSelectionUpdateBatchActive => selectionUpdateBatchDepth > 0;

    public AssetSelectionManager()
    {
    }

    public IDisposable BeginSelectionUpdate()
    {
        selectionUpdateBatchDepth++;
        return new SelectionUpdateScope(this);
    }

    private void NotifySelectionChanged()
    {
        if (selectionUpdateBatchDepth > 0)
        {
            selectionChangedPending = true;
            return;
        }

        SelectionChanged?.Invoke();
    }

    private void EndSelectionUpdate()
    {
        if (selectionUpdateBatchDepth <= 0)
            return;

        selectionUpdateBatchDepth--;
        if (selectionUpdateBatchDepth > 0 || !selectionChangedPending)
            return;

        selectionChangedPending = false;
        SelectionChanged?.Invoke();
    }

    private sealed class SelectionUpdateScope : IDisposable
    {
        private readonly AssetSelectionManager manager;
        private bool disposed;

        public SelectionUpdateScope(AssetSelectionManager manager)
        {
            this.manager = manager;
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            manager.EndSelectionUpdate();
        }
    }

    private static string GetTextureSelectionKey(AssetHost host) =>
        (host.AssetName ?? string.Empty).Replace(".rw3", "", StringComparison.InvariantCultureIgnoreCase);

    private bool SelectHostCore(AssetHost host)
    {
        if (host == null)
            return false;

        if (selectedHostsById.TryGetValue(host.AssetID, out var existing))
        {
            if (ReferenceEquals(existing, host))
            {
                host.IsSelected = true;
                return false;
            }

            UnselectHostCore(existing);
        }

        host.IsSelected = true;
        selectedHostsById[host.AssetID] = host;
        selectedHosts.Add(host);

        if (host.LegacyAsset != null)
            selectedLegacyAssets.Add(host.LegacyAsset);

        if (host.AssetType == AssetType.Texture)
            Program.TextureManager?.SelectedTextures.Add(GetTextureSelectionKey(host));

        return true;
    }

    public bool IsSelected(AssetHost host) =>
        host != null && selectedHosts.Contains(host);

    public void Select(AssetHost host)
    {
        if (SelectHostCore(host))
            NotifySelectionChanged();
    }

    public void SetSelected(params IEnumerable<AssetHost> hosts)
    {
        if (hosts == null)
        {
            UnselectAll();
            return;
        }

        var targetHosts = hosts as IReadOnlyCollection<AssetHost> ?? hosts.ToList();
        var targetIDs = new HashSet<uint>(targetHosts.Count);
        foreach (var host in targetHosts)
            if (host != null)
                targetIDs.Add(host.AssetID);

        bool changed = UnselectAllCore(targetIDs);
        foreach (var host in targetHosts)
            changed |= SelectHostCore(host);

        if (changed)
            NotifySelectionChanged();
    }

    public void SetSelected(IEnumerable<Asset> assets)
    {
        if (assets == null)
        {
            UnselectAll();
            return;
        }

        var existingByLegacy = new Dictionary<Asset, AssetHost>(selectedHosts.Count);
        foreach (var h in selectedHosts)
            if (h.LegacyAsset != null)
                existingByLegacy[h.LegacyAsset] = h;

        var hosts = new List<AssetHost>();
        foreach (var asset in assets)
        {
            if (asset == null)
                continue;

            hosts.Add(existingByLegacy.TryGetValue(asset, out var existingHost)
                ? existingHost
                : AssetHost.FromLegacy(asset, Platform.GameCube, asset.alignment));
        }

        SetSelected((IEnumerable<AssetHost>)hosts);
    }

    private bool UnselectHostCore(AssetHost host)
    {
        if (host == null)
            return false;

        AssetHost tracked = host;
        if (selectedHostsById.TryGetValue(host.AssetID, out var existing))
            tracked = existing;

        host.IsSelected = false;
        tracked.IsSelected = false;

        if (tracked.LegacyAsset != null)
            selectedLegacyAssets.Remove(tracked.LegacyAsset);

        if (tracked.AssetType == AssetType.Texture)
            Program.TextureManager?.SelectedTextures.Remove(GetTextureSelectionKey(tracked));

        selectedHosts.Remove(tracked);
        return selectedHostsById.Remove(tracked.AssetID);
    }

    public void Unselect(AssetHost host)
    {
        if (host != null && (host.IsSelected || selectedHostsById.ContainsKey(host.AssetID)) && UnselectHostCore(host))
            NotifySelectionChanged();
    }

    public void Unselect(params IEnumerable<AssetHost> hosts)
    {
        if (hosts == null)
            return;

        bool changed = false;
        foreach (var host in hosts)
        {
            if (host != null && (host.IsSelected || selectedHostsById.ContainsKey(host.AssetID)))
                changed |= UnselectHostCore(host);
        }

        if (changed)
            NotifySelectionChanged();
    }

    public void Unselect(IEnumerable<Asset> assets)
    {
        if (assets == null)
            return;

        var assetSet = assets as HashSet<Asset> ?? assets.Where(a => a != null).ToHashSet();
        if (assetSet.Count == 0)
            return;

        List<AssetHost> toRemove = null;
        foreach (var host in selectedHostsById.Values)
        {
            if (host.LegacyAsset != null && assetSet.Contains(host.LegacyAsset))
            {
                toRemove ??= new List<AssetHost>();
                toRemove.Add(host);
            }
        }

        bool changed = false;
        if (toRemove != null)
        {
            foreach (var host in toRemove)
                changed |= UnselectHostCore(host);
        }

        foreach (var asset in assetSet)
            asset.isSelected = false;

        if (changed)
            NotifySelectionChanged();
    }

    private bool UnselectAllCore(HashSet<uint> except)
    {
        if (selectedHostsById.Count == 0)
            return false;

        List<AssetHost> toRemove = null;
        foreach (var host in selectedHostsById.Values)
        {
            if (except == null || !except.Contains(host.AssetID))
            {
                toRemove ??= new List<AssetHost>();
                toRemove.Add(host);
            }
        }

        if (toRemove == null)
            return false;

        foreach (var host in toRemove)
            UnselectHostCore(host);

        return true;
    }

    public void UnselectAll(IEnumerable<uint> except = null)
    {
        var exceptSet = except == null ? null : except as HashSet<uint> ?? except.ToHashSet();
        if (UnselectAllCore(exceptSet))
            NotifySelectionChanged();
    }
}
