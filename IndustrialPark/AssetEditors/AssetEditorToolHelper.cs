using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using IndustrialPark.Rendering;

namespace IndustrialPark.AssetEditors;

public static class AssetEditorToolHelper
{
    public static bool CanShowToolError(bool isClosed, bool isDisposed, bool isDisposing) =>
        !isClosed && !isDisposed && !isDisposing;

    public static bool CanRunToolAction(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        AssetHost currentHost,
        Archive currentArchive = null,
        bool requireArchive = false,
        bool isBusy = false) =>
        !isClosed &&
        !isDisposed &&
        !isDisposing &&
        !isBusy &&
        currentHost != null &&
        (!requireArchive || currentArchive != null);

    public static bool CanStartJspInfoGeneration(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        bool isBusy,
        AssetHost currentHost,
        Archive currentArchive) =>
        InternalEditorActionHelper.CanStartModalAction(
            isClosed,
            isDisposed || isDisposing,
            isBusy,
            currentHost,
            currentArchive,
            requireArchive: true);

    internal static bool TryApplyCameraViewPosition(AssetHost host, SharpCamera camera)
    {
        if (host == null || camera == null)
            return false;

        return AssetEditorSceneActions.ApplyCameraViewPosition(host, camera.Position);
    }

    internal static bool TryApplyCameraViewDirection(AssetHost host, SharpCamera camera)
    {
        if (host == null || camera == null)
            return false;

        return AssetEditorSceneActions.ApplyCameraViewDirection(host, camera.Forward, camera.Up, camera.Right);
    }

    internal static bool TrySelectHostItems(AssetHost host, Action<List<uint>, bool> setSelectedAssets)
    {
        if (host == null || setSelectedAssets == null)
            return false;

        setSelectedAssets(EvilHopAddSelectedAdapter.GetItems(host), false);
        return true;
    }

    internal static bool TryAddSelectedItemsToHost(AssetHost host, IEnumerable<uint> selectedAssetIds)
    {
        if (host == null || selectedAssetIds == null)
            return false;

        return EvilHopAddSelectedAdapter.AddItems(host, selectedAssetIds);
    }

    internal static bool TryPreviewFog(AssetHost host, Asset legacyAsset, SharpRenderer renderer)
    {
        if (renderer == null)
            return false;

        if (AssetEditorSceneActions.TryCreateFogPreviewState(host, out var fogState))
        {
            renderer.ActiveFogState = fogState;
            return true;
        }

        return false;
    }

    internal static bool TryConvertScriptToTimerGroup(
        AssetHost host,
        Archive archive,
        Func<IDisposable> beginTransactionScope,
        Action<IReadOnlyList<AssetHost>> selectHosts)
    {
        if (host == null || archive == null || beginTransactionScope == null)
            return false;

        var newHosts = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimerHosts(host, archive.Platform, archive.ContainsAsset, archive.FormatProfile);
        if (newHosts.Count == 0)
            return false;

        List<AssetHost> addedHosts;
        using (beginTransactionScope())
        {
            var layer = archive.GetOrCreateLayerOfType(LayerType.Default);
            addedHosts = archive.AddMultipleAssetHosts(newHosts, layer, false);
        }

        if (addedHosts.Count == 0)
            return false;

        selectHosts?.Invoke(addedHosts);
        return true;
    }
}
