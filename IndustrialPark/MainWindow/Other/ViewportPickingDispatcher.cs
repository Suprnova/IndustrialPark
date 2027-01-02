using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;

namespace IndustrialPark.MainWindow.Other;

internal readonly record struct ViewportPickResult(
    bool HasHit,
    uint AssetId,
    AssetHost Host,
    Asset LegacyAsset);

internal static class ViewportPickingDispatcher
{
    public static bool? GetSelectionFilter(bool addToSelection, bool toggleSelection)
    {
        bool removeFromSelection = addToSelection && toggleSelection;
        return removeFromSelection ? true : addToSelection ? false : null;
    }

    public static bool DispatchClickSelection<TEditor>(
        ViewportPickResult pick,
        bool addToSelection,
        bool toggleSelection,
        IEnumerable<TEditor> editors,
        Func<AssetHost, TEditor> resolveEditorByHost,
        Func<Asset, TEditor> resolveEditorByAsset,
        Func<uint, TEditor> resolveEditorById,
        Func<TEditor, uint, AssetHost> tryGetHostFromEditor,
        Action<TEditor, uint?> removeFromSelection,
        Action<TEditor, AssetHost, bool, bool> setSelectedHost)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(resolveEditorByHost);
        ArgumentNullException.ThrowIfNull(resolveEditorByAsset);
        ArgumentNullException.ThrowIfNull(resolveEditorById);
        ArgumentNullException.ThrowIfNull(tryGetHostFromEditor);
        ArgumentNullException.ThrowIfNull(removeFromSelection);
        ArgumentNullException.ThrowIfNull(setSelectedHost);

        if (!pick.HasHit && (addToSelection || toggleSelection))
            return false;

        TEditor matchedEditor = null;
        AssetHost resolvedHost = pick.Host;
        uint? clickedAssetId = pick.HasHit ? pick.AssetId : null;

        if (pick.HasHit)
        {
            if (resolvedHost != null)
            {
                matchedEditor = resolveEditorByHost(resolvedHost);
            }
            else
            {
                if (pick.LegacyAsset != null)
                    matchedEditor = resolveEditorByAsset(pick.LegacyAsset);

                matchedEditor ??= resolveEditorById(pick.AssetId);

                if (matchedEditor != null)
                    resolvedHost = tryGetHostFromEditor(matchedEditor, pick.AssetId);
            }
        }

        bool isRemove = addToSelection && toggleSelection;
        foreach (TEditor editor in editors)
        {
            if (editor == null)
                continue;

            bool isMatch = ReferenceEquals(editor, matchedEditor);
            if (isRemove)
                removeFromSelection(editor, isMatch ? clickedAssetId : null);
            else
                setSelectedHost(editor, isMatch ? resolvedHost : null, addToSelection, toggleSelection);
        }

        return true;
    }
}
