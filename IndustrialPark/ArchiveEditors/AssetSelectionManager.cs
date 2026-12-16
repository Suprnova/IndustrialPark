using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

public class AssetSelectionManager
{
    private readonly HashSet<Asset> selectedAssets = new();

    public IReadOnlySet<Asset> SelectedAssets => selectedAssets;

    public event Action SelectionChanged;

    public IEnumerable<uint> SelectedAssetIDs => selectedAssets.Select(a => a.assetID);

    public int SelectedAssetCount => selectedAssets.Count;

    public AssetSelectionManager()
    {
    }

    private bool SelectAssetCore(Asset asset)
    {
        asset.isSelected = true;
        if (!selectedAssets.Add(asset))
            return false;

        if (asset is AssetRWTX)
            Program.TextureManager?.SelectedTextures.Add(asset.assetName.Replace(".rw3", "", StringComparison.InvariantCultureIgnoreCase));

        return true;
    }

    public void SetSelected(params IEnumerable<Asset> assets)
    {
        if (assets == null)
        {
            UnselectAll();
            return;
        }

        var targetAssets = assets as IReadOnlyCollection<Asset> ?? assets.ToList();
        var targetIDs = new HashSet<uint>(targetAssets.Count);
        foreach (var asset in targetAssets)
            targetIDs.Add(asset.assetID);

        bool changed = UnselectAllCore(targetIDs);
        foreach (var asset in targetAssets)
            changed |= SelectAssetCore(asset);

        if (changed)
            SelectionChanged?.Invoke();
    }

    private bool UnselectAssetCore(Asset asset)
    {
        asset.isSelected = false;
        if (asset is AssetRWTX)
            Program.TextureManager?.SelectedTextures.Remove(asset.assetName.Replace(".rw3", "", StringComparison.InvariantCultureIgnoreCase));
        return selectedAssets.Remove(asset);
    }

    public void Unselect(params IEnumerable<Asset> assets)
    {
        if (assets == null)
            return;

        bool changed = false;
        foreach (var asset in assets)
        {
            if (asset.isSelected)
                changed |= UnselectAssetCore(asset);
        }

        if (changed)
            SelectionChanged?.Invoke();
    }

    private bool UnselectAllCore(HashSet<uint> except)
    {
        if (selectedAssets.Count == 0)
            return false;

        List<Asset> toRemove = null;
        foreach (var asset in selectedAssets)
        {
            if (except == null || !except.Contains(asset.assetID))
            {
                toRemove ??= new List<Asset>();
                toRemove.Add(asset);
            }
        }

        if (toRemove == null)
            return false;

        foreach (var asset in toRemove)
            UnselectAssetCore(asset);

        return true;
    }

    public void UnselectAll(IEnumerable<uint> except = null)
    {
        var exceptSet = except == null ? null : except as HashSet<uint> ?? except.ToHashSet();
        if (UnselectAllCore(exceptSet))
            SelectionChanged?.Invoke();
    }
}
