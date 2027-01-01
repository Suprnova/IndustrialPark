using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

internal sealed class AssetDataSwapRebinder
{
    private Archive dataSwapArchive;
    private uint? dataSwapAssetID;

    public void ExecuteSwap(Archive archive, uint assetID, Action applySwap)
    {
        ArgumentNullException.ThrowIfNull(applySwap);

        var previousArchive = dataSwapArchive;
        var previousAssetID = dataSwapAssetID;
        dataSwapArchive = archive;
        dataSwapAssetID = assetID;
        try
        {
            applySwap();
        }
        finally
        {
            dataSwapArchive = previousArchive;
            dataSwapAssetID = previousAssetID;
        }
    }

    public void SetAssetData(Archive archive, uint assetID, byte[] data, GameVersion game, Platform platform) =>
        ExecuteSwap(archive, assetID, () => archive.SetAssetData(assetID, data, game, platform));

    public bool IsAssetDataSwap(Archive archive, Asset asset) =>
        asset != null && ReferenceEquals(dataSwapArchive, archive) && dataSwapAssetID == asset.assetID;

    public bool IsAssetDataSwap(Archive archive, AssetHost host) =>
        host != null && ReferenceEquals(dataSwapArchive, archive) && dataSwapAssetID == host.AssetID;

    public bool TryRebind<TSingleEditor, TMultiEditor>(
        Archive archive,
        AssetHost host,
        List<TSingleEditor> singleEditors,
        Func<TSingleEditor, bool> isSingleAlive,
        Func<TSingleEditor, Archive, uint, bool> matchesSingle,
        Action<TSingleEditor, AssetHost> rebindSingle,
        List<TMultiEditor> multiEditors,
        Func<TMultiEditor, bool> isMultiAlive,
        Func<TMultiEditor, Archive, AssetHost, bool> tryRebindMulti)
        where TSingleEditor : class
    {
        if (!IsAssetDataSwap(archive, host))
            return false;

        bool rebound = false;
        var editor = AssetEditorLifecycleHelper.FindLive(
            singleEditors,
            isSingleAlive,
            e => matchesSingle(e, archive, host.AssetID));
        if (editor != null)
        {
            rebindSingle(editor, host);
            rebound = true;
        }

        foreach (var multiEditor in AssetEditorLifecycleHelper.GetLive(multiEditors, isMultiAlive))
        {
            if (tryRebindMulti(multiEditor, archive, host))
                rebound = true;
        }

        return rebound;
    }

    public bool TryRebindAssetEditor(
        Archive archive,
        Asset asset,
        List<InternalEditor> internalEditors,
        List<InternalMultiAssetEditor> multiInternalEditors,
        Func<Control, bool> isEditorAlive)
    {
        if (asset == null)
            return false;

        if (archive != null && archive.TryGetHost(asset.assetID, out var host) && ReferenceEquals(host.LegacyAsset, asset))
            return TryRebindAssetEditor(archive, host, internalEditors, multiInternalEditors, isEditorAlive);

        return TryRebindAssetEditor(
            archive,
            AssetHost.FromLegacy(asset, archive?.Platform ?? Platform.GameCube, asset.alignment),
            internalEditors,
            multiInternalEditors,
            isEditorAlive);
    }

    public bool TryRebindAssetEditor(
        Archive archive,
        AssetHost host,
        List<InternalEditor> internalEditors,
        List<InternalMultiAssetEditor> multiInternalEditors,
        Func<Control, bool> isEditorAlive) =>
        TryRebind(
            archive,
            host,
            internalEditors,
            isEditorAlive,
            static (e, targetArchive, assetID) => e.IsForArchive(targetArchive) && e.GetAssetID() == assetID,
            static (e, replacementHost) => e.SetAsset(replacementHost),
            multiInternalEditors,
            isEditorAlive,
            static (multiEditor, targetArchive, replacementHost) => multiEditor.TryRebindAsset(targetArchive, replacementHost));
}
