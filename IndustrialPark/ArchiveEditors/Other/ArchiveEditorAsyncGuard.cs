using IndustrialPark.Archives;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

internal static class ArchiveEditorAsyncGuard
{
    internal static bool CanContinue(
        bool isDisposed,
        bool disposing,
        bool isClosing,
        bool requireArchive = false,
        object archive = null,
        object expectedArchive = null)
    {
        if (isDisposed || disposing || isClosing)
            return false;

        if (expectedArchive != null)
            return ReferenceEquals(archive, expectedArchive);

        return !requireArchive || archive != null;
    }

    internal static bool CanMutateSynchronously(
        bool isBusyOrClosing,
        bool requireArchive = true,
        bool hasArchive = true)
    {
        if (isBusyOrClosing)
            return false;

        return !requireArchive || hasArchive;
    }

    internal static bool RunGuardedMutation(
        bool isBusyOrClosing,
        bool requireArchive,
        bool hasArchive,
        Action mutation)
    {
        if (mutation == null || !CanMutateSynchronously(isBusyOrClosing, requireArchive, hasArchive))
            return false;

        mutation();
        return true;
    }

    internal static bool TryRunGuardedMutation<T>(
        bool isBusyOrClosing,
        bool requireArchive,
        bool hasArchive,
        Func<T> mutation,
        out T result)
    {
        if (mutation == null || !CanMutateSynchronously(isBusyOrClosing, requireArchive, hasArchive))
        {
            result = default;
            return false;
        }

        result = mutation();
        return true;
    }

    internal static async Task<bool> RunGuardedHandlerAsync(
        Func<bool> isBusy,
        Func<bool> canContinue,
        Func<Task> action,
        Action<Exception> onError = null,
        Func<bool> isClosingOrDisposed = null)
    {
        if (action == null)
            return false;

        if (isBusy?.Invoke() == true)
            return false;

        if (canContinue != null && !canContinue())
            return false;

        try
        {
            await action();
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (ObjectDisposedException) when (IsEditorClosingOrDisposed(isClosingOrDisposed, canContinue))
        {
            return false;
        }
        catch (Exception ex)
        {
            if (!IsEditorClosingOrDisposed(isClosingOrDisposed, canContinue))
                onError?.Invoke(ex);
            return false;
        }
    }

    private static bool IsEditorClosingOrDisposed(Func<bool> isClosingOrDisposed, Func<bool> canContinue) =>
        isClosingOrDisposed != null
            ? isClosingOrDisposed()
            : canContinue != null && !canContinue();

    internal static bool TryPromptWithArchiveGuard<TArchive, TResult>(
        Func<bool> isBusy,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<bool> isClosing,
        Func<TArchive> getCurrentArchive,
        Func<TArchive, (bool Confirmed, TResult Value)> showDialog,
        out TArchive targetArchive,
        out TResult dialogResult)
        where TArchive : class
    {
        targetArchive = null;
        dialogResult = default;

        if (isBusy?.Invoke() == true)
            return false;

        TArchive capturedArchive = getCurrentArchive != null ? getCurrentArchive() : null;
        if (!CanContinue(
                isDisposed?.Invoke() ?? false,
                isDisposing?.Invoke() ?? false,
                isClosing?.Invoke() ?? false,
                requireArchive: true,
                archive: capturedArchive))
        {
            return false;
        }

        if (showDialog == null)
            return false;

        var (confirmed, value) = showDialog(capturedArchive);
        if (!confirmed)
            return false;

        TArchive currentArchive = getCurrentArchive != null ? getCurrentArchive() : null;
        if (!CanContinue(
                isDisposed?.Invoke() ?? false,
                isDisposing?.Invoke() ?? false,
                isClosing?.Invoke() ?? false,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: capturedArchive))
        {
            return false;
        }

        targetArchive = capturedArchive;
        dialogResult = value;
        return true;
    }

    internal static bool TryPromptWithArchiveGuard<TArchive, TFirst, TSecond>(
        Func<bool> isBusy,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<bool> isClosing,
        Func<TArchive> getCurrentArchive,
        Func<TArchive, (bool Confirmed, TFirst Value)> firstPrompt,
        Func<TArchive, TFirst, (bool Confirmed, TSecond Value)> secondPrompt,
        out TArchive targetArchive,
        out TFirst firstResult,
        out TSecond secondResult)
        where TArchive : class
    {
        targetArchive = null;
        firstResult = default;
        secondResult = default;

        if (!TryPromptWithArchiveGuard(
                isBusy,
                isDisposed,
                isDisposing,
                isClosing,
                getCurrentArchive,
                firstPrompt,
                out TArchive capturedArchive,
                out TFirst capturedFirst))
        {
            return false;
        }

        if (secondPrompt == null || isBusy?.Invoke() == true)
            return false;

        var (secondConfirmed, capturedSecond) = secondPrompt(capturedArchive, capturedFirst);
        if (!secondConfirmed)
            return false;

        TArchive currentArchive = getCurrentArchive != null ? getCurrentArchive() : null;
        if (!CanContinue(
                isDisposed?.Invoke() ?? false,
                isDisposing?.Invoke() ?? false,
                isClosing?.Invoke() ?? false,
                requireArchive: true,
                archive: currentArchive,
                expectedArchive: capturedArchive))
        {
            return false;
        }

        targetArchive = capturedArchive;
        firstResult = capturedFirst;
        secondResult = capturedSecond;
        return true;
    }

    internal static bool TryPromptWithArchiveGuard<TArchive, TResult>(
        Func<bool> isBusy,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<bool> isClosing,
        Func<TArchive> getCurrentArchive,
        Func<TArchive, (bool Confirmed, TResult Value)> showDialog,
        Func<TArchive, TResult, bool> confirmStep,
        out TArchive targetArchive,
        out TResult dialogResult)
        where TArchive : class
    {
        if (confirmStep == null)
        {
            targetArchive = null;
            dialogResult = default;
            return false;
        }

        return TryPromptWithArchiveGuard(
            isBusy,
            isDisposed,
            isDisposing,
            isClosing,
            getCurrentArchive,
            showDialog,
            (capturedArchive, firstValue) => (confirmStep(capturedArchive, firstValue), true),
            out targetArchive,
            out dialogResult,
            out _);
    }

    internal static bool TryOpenFileWithShell(
        string filePath,
        out string errorMessage,
        Func<ProcessStartInfo, IDisposable> processLauncher = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            errorMessage = "File path is empty.";
            return false;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = filePath,
            UseShellExecute = true
        };

        Func<ProcessStartInfo, IDisposable> launcher = processLauncher ?? (static info => Process.Start(info));

        try
        {
            using IDisposable process = launcher(startInfo);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    internal static bool TrySetClipboardText(
        string text,
        out string errorMessage,
        Action<string> clipboardSetter = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            errorMessage = "Clipboard text is empty.";
            return false;
        }

        Action<string> setter = clipboardSetter ?? Clipboard.SetText;

        try
        {
            setter(text);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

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

        if (!TryPromptWithArchiveGuard(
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
        if (!CanContinue(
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

            if (!TryPromptWithArchiveGuard(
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
            || !CanContinue(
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
            || !CanContinue(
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
