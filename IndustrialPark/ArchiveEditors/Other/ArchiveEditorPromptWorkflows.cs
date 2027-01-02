using IndustrialPark.Archives;
using System;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors.Other;

internal static class ArchiveEditorPromptWorkflows
{
    internal static AssetRecord ResolveAssetHeaderWithArchiveGuard(
        Func<bool> canContinue,
        Func<AssetRecord> showInitialHeaderDialog,
        Func<AssetRecord, bool> requiresOverwriteConfirmation,
        Func<AssetRecord, DialogResult> showOverwriteDialog,
        Func<AssetRecord, AssetRecord> showRetryHeaderDialog,
        Func<AssetRecord, bool> confirmAssetTypes)
    {
        if (canContinue == null || !canContinue() || showInitialHeaderDialog == null)
            return null;

        AssetRecord record = showInitialHeaderDialog();
        if (record == null || !canContinue())
            return null;

        while (requiresOverwriteConfirmation != null && requiresOverwriteConfirmation(record))
        {
            DialogResult result = showOverwriteDialog != null
                ? showOverwriteDialog(record)
                : DialogResult.Cancel;
            if (!canContinue())
                return null;

            if (result == DialogResult.Yes)
                break;
            if (result == DialogResult.No)
            {
                record = showRetryHeaderDialog != null ? showRetryHeaderDialog(record) : null;
                if (record == null || !canContinue())
                    return null;
            }
            else
            {
                return null;
            }
        }

        if (confirmAssetTypes != null)
        {
            if (!confirmAssetTypes(record) || !canContinue())
                return null;
        }

        return record;
    }

    internal static bool TryRenameLayerWithArchiveGuard(
        Func<bool> isBusy,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<bool> isClosing,
        Func<Archive> getCurrentArchive,
        int layerIndex,
        Func<Archive, int, (bool Confirmed, string LayerName)> showRenameDialog,
        Func<IDisposable> beginTransactionScope = null)
    {
        if (layerIndex < 0 || showRenameDialog == null)
            return false;

        Archive initialArchive = getCurrentArchive != null ? getCurrentArchive() : null;
        if (initialArchive == null || initialArchive.AutoLayers || layerIndex >= initialArchive.LayerCount)
            return false;

        if (!ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
                isBusy,
                isDisposed,
                isDisposing,
                isClosing,
                getCurrentArchive,
                capturedArchive => showRenameDialog(capturedArchive, layerIndex),
                out Archive targetArchive,
                out string dialogLayerName))
        {
            return false;
        }

        if (isBusy?.Invoke() == true
            || targetArchive.AutoLayers
            || layerIndex < 0
            || layerIndex >= targetArchive.LayerCount)
        {
            return false;
        }

        string normalizedName = string.IsNullOrWhiteSpace(dialogLayerName) ? null : dialogLayerName;
        using (beginTransactionScope?.Invoke())
        {
            return targetArchive.RenameLayer(layerIndex, normalizedName);
        }
    }

    internal static bool TryRemoveLayerWithArchiveGuard(
        Func<bool> isBusy,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<bool> isClosing,
        Func<Archive> getCurrentArchive,
        Func<int> getSelectedLayerIndex,
        Func<Archive, int, int, DialogResult> showConfirmDialog,
        out Archive targetArchive,
        out int nextLayerIndex,
        Func<IDisposable> beginTransactionScope = null)
    {
        targetArchive = null;
        nextLayerIndex = -1;

        if (isBusy?.Invoke() == true)
            return false;

        Archive initialArchive = getCurrentArchive != null ? getCurrentArchive() : null;
        if (!ArchiveEditorAsyncGuard.CanContinue(
                isDisposed?.Invoke() ?? false,
                isDisposing?.Invoke() ?? false,
                isClosing?.Invoke() ?? false,
                requireArchive: true,
                archive: initialArchive)
            || initialArchive.AutoLayers)
        {
            return false;
        }

        int layerIndex = getSelectedLayerIndex != null ? getSelectedLayerIndex() : -1;
        if (layerIndex < 0 || layerIndex >= initialArchive.LayerCount)
            return false;

        int assetCount = initialArchive.GetLayerAssetIDs(layerIndex).Count();
        Archive verifiedArchive = initialArchive;

        if (assetCount > 0)
        {
            if (showConfirmDialog == null)
                return false;

            if (!ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
                    isBusy,
                    isDisposed,
                    isDisposing,
                    isClosing,
                    getCurrentArchive,
                    capturedArchive => (showConfirmDialog(capturedArchive, layerIndex, assetCount) == DialogResult.Yes, true),
                    out verifiedArchive,
                    out _))
            {
                return false;
            }
        }

        Archive currentArchive = getCurrentArchive != null ? getCurrentArchive() : null;
        int currentSelectedLayerIndex = getSelectedLayerIndex != null ? getSelectedLayerIndex() : -1;
        if (isBusy?.Invoke() == true
            || !ArchiveEditorAsyncGuard.CanContinue(
                isDisposed?.Invoke() ?? false,
                isDisposing?.Invoke() ?? false,
                isClosing?.Invoke() ?? false,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: initialArchive)
            || !ReferenceEquals(verifiedArchive, initialArchive)
            || verifiedArchive.AutoLayers
            || layerIndex < 0
            || layerIndex >= verifiedArchive.LayerCount
            || currentSelectedLayerIndex != layerIndex)
        {
            return false;
        }

        using (beginTransactionScope?.Invoke())
        {
            verifiedArchive.RemoveLayer(layerIndex);
        }

        targetArchive = verifiedArchive;
        nextLayerIndex = ArchiveEditorLayerAndImportHelper.ClampLayerSelectionAfterRemoval(layerIndex, verifiedArchive.LayerCount);
        return true;
    }

    internal static bool TryResolvePostRemovalLayerSelection(
        bool isDisposed,
        bool isDisposing,
        bool isClosing,
        Archive currentArchive,
        Archive expectedArchive,
        bool isLayerComboBoxAvailable,
        int comboBoxItemCount,
        int nextLayerIndex,
        out int targetLayerIndex)
    {
        targetLayerIndex = -1;
        if (!isLayerComboBoxAvailable
            || !ArchiveEditorAsyncGuard.CanContinue(
                isDisposed,
                isDisposing,
                isClosing,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: expectedArchive)
            || currentArchive.AutoLayers)
        {
            return false;
        }

        if (nextLayerIndex == -1)
        {
            targetLayerIndex = -1;
            return true;
        }

        return ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
            currentArchive.AutoLayers,
            nextLayerIndex,
            comboBoxItemCount,
            out targetLayerIndex);
    }
}
