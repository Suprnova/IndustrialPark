using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Models.CollisionTree;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Dialogs;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private async void convertArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Convert Archive", () =>
            bulkTransformCoordinator.ConvertArchiveAsync(
                promptArchiveHeader: targetArchive => targetArchive.Transformer.PromptEditArchiveHeader(),
                captureSnapshot: (targetArchive, headerEdit) => targetArchive.Transformer.CaptureEditPackSnapshot(headerEdit),
                prepareConversion: ArchiveTransformer.PrepareEditPack,
                applyPreparedConversion: (targetArchive, prepared) => targetArchive.Transformer.ApplyPreparedEditPack(prepared),
                onConverted: (targetArchive, unconvertable) =>
                {
                    Program.UndoBuffer?.RemoveActionsOfArchive(this);
                    historyManager?.RefreshFromArchive();
                    OnEditorUpdate();

                    if (unconvertable.Count > 0)
                    {
                        var text = "The following asset types could not be converted. You might need to re-create them or replace them with the appropriate version on the game and/or platform.\n\n" + string.Join("\n", unconvertable.OrderBy(x => x));
                        ShowReportDialog(ref convertResult, $"[{Path.GetFileName(targetArchive.CurrentFilePath)}] Unconvertable assets", text);
                    }
                }),
            requireArchive: true);
    }

    private void ShowReportDialog(ref ScrollableMessageBox dialogSlot, string title, string text)
    {
        TryShowReportDialog(
            ref dialogSlot,
            isBusyOrClosing: IsBusyOrClosing,
            mainForm: Program.MainForm,
            resolveOwner: () => ModalOwnerResolver.Resolve(this),
            createDialog: () => new ScrollableMessageBox(title, text),
            showDialog: (dialog, owner) =>
            {
                if (owner != null)
                    dialog.Show(owner);
                else
                    dialog.Show();
            },
            isDisposed: dialog => dialog.IsDisposed,
            closeDialog: dialog =>
            {
                if (!dialog.IsDisposed && !dialog.Disposing)
                    dialog.Close();
            },
            disposeDialog: dialog => dialog.Dispose());
    }

    internal static bool TryShowReportDialog<TDialog>(
        ref TDialog dialogSlot,
        bool isBusyOrClosing,
        MainForm mainForm,
        Func<IWin32Window> resolveOwner,
        Func<TDialog> createDialog,
        Action<TDialog, IWin32Window> showDialog,
        Func<TDialog, bool> isDisposed,
        Action<TDialog> closeDialog,
        Action<TDialog> disposeDialog)
        where TDialog : class
    {
        ArgumentNullException.ThrowIfNull(createDialog);
        ArgumentNullException.ThrowIfNull(showDialog);
        ArgumentNullException.ThrowIfNull(isDisposed);
        ArgumentNullException.ThrowIfNull(closeDialog);
        ArgumentNullException.ThrowIfNull(disposeDialog);

        if (isBusyOrClosing)
            return false;

        if (mainForm != null && !AssetEditorLifecycleHelper.IsMainFormLive(mainForm))
            return false;

        var existing = dialogSlot;
        dialogSlot = null;
        if (existing != null)
        {
            if (!isDisposed(existing))
                closeDialog(existing);
            if (!isDisposed(existing))
                disposeDialog(existing);
        }

        IWin32Window owner = resolveOwner?.Invoke();
        var dialog = createDialog();
        if (dialog == null)
            return false;

        bool shown = false;
        try
        {
            showDialog(dialog, owner);
            if (!isDisposed(dialog))
                dialogSlot = dialog;
            shown = true;
            return true;
        }
        finally
        {
            if (!shown)
            {
                if (ReferenceEquals(dialogSlot, dialog))
                    dialogSlot = null;
                if (!isDisposed(dialog))
                    disposeDialog(dialog);
            }
        }
    }

    private async void importHIPArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Import HIP Archive", () =>
            importExportCoordinator.ImportHipArchivesAsync(
                selectFiles: () =>
                {
                    using OpenFileDialog openFile = new OpenFileDialog()
                    {
                        Filter = "All supported file types|*.hip;*.hop;*.ini|HIP archives|*.hip|HOP archives|*.hop|HipHopTool INI|*.ini",
                        Multiselect = true
                    };
                    return openFile.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK ? openFile.FileNames : null;
                },
                confirmAssetTypes: ConfirmAssetTypes,
                getOverwrite: () => overwriteAssetsOnImportToolStripMenuItem.Checked,
                showInvalidFile: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message),
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                onEditorUpdate: () => OnEditorUpdate(),
                resolveAmbiguousGame: candidates => InvokeOnUiThread(() => ChooseGame.GetGame(candidates, this))),
            requireArchive: true);
    }

    private async void exportAssetsIniToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export Assets (INI)", () =>
            importExportCoordinator.ExportAssetsIniAsync(
                selectOutputFolder: _ =>
                {
                    using var openFile = new FolderBrowserDialog();
                    return openFile.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                        ? (true, openFile.SelectedPath)
                        : (false, (string)null);
                },
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)),
            requireArchive: true);
    }

    private async void importModelsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Import Models", () =>
            importExportCoordinator.ImportModelsAsync(
                getImportDataAsync: (targetArchive, ct) => ImportModel.GetImportDataAsync(
                    targetArchive.Game,
                    targetArchive.Platform,
                    this,
                    ct,
                    canShowUi: () => CanContinueAsyncOperation(targetArchive)),
                getSelectedLayerIndex: () => SelectedLayerIndex,
                removeAssets: RemoveAssets,
                showLayerWarning: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message),
                setSelectedHosts: hosts => SetSelectedHosts(hosts),
                setSkipNextSelectionRefresh: skip => refreshCoordinator.SkipNextSelectionRefresh = skip,
                onEditorUpdate: OnEditorUpdate),
            requireArchive: true);
    }

    private async void importMultipleAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Import Multiple Assets", () =>
            importExportCoordinator.ImportMultipleAssetsAsync(
                promptRecords: targetArchive => Dialogs.AddMultipleAssets.GetAssets(targetArchive.Game, targetArchive.Platform, this),
                confirmAssetTypes: ConfirmAssetTypes,
                getSelectedLayerIndex: () => SelectedLayerIndex,
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                onEditorUpdate: OnEditorUpdate,
                setSelectedHosts: hosts => SetSelectedHosts(hosts),
                setSkipNextSelectionRefresh: skip => refreshCoordinator.SkipNextSelectionRefresh = skip),
            requireArchive: true);
    }

    private async void generateToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Generate Report", () =>
            importExportCoordinator.GenerateReportAsync(
                getUnsavedChanges: () => UnsavedChanges,
                showNoFileOpen: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message),
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                confirmOpenGeneratedReport: reportPath => MessageBox.Show(
                    ModalOwnerResolver.Resolve(this),
                    $"Report \"{Path.GetFileName(reportPath)}\" generated. Open file?",
                    "Report generated",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information) == DialogResult.Yes),
            requireArchive: true);
    }

    private async void verifyArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Verify Archive", () =>
            importExportCoordinator.VerifyArchiveAsync(
                closeExistingResult: () => CloseAndDisposeReportDialog(ref verifyResult),
                showResult: report => ShowReportDialog(ref verifyResult, "Verify results on " + Text, report),
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)),
            requireArchive: true);
    }

    private async void applyScaleToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Apply Scale", async () =>
        {
            List<ArchiveEditor> scaleTransactionParticipants = null;
            IReadOnlyList<string> collectedMessages = Array.Empty<string>();
            AsyncOperationOutcome<bool> outcome = await bulkTransformCoordinator.ApplyScaleAsync(
                promptScale: targetArchive =>
                {
                    var assetTypes = ArchiveModelTransformer.ScalableAssetTypesOnArchive(targetArchive)
                        .Select(a => new AssetTypeContainer(a))
                        .OrderBy(t => t.ToString())
                        .ToArray();
                    var applyScale = ApplyScale.GetScaleWithAssets(assetTypes, this);
                    if (!applyScale.HasValue)
                        return null;

                    return new ApplyScaleRequest(
                        applyScale.Value.Item1,
                        applyScale.Value.Item2,
                        applyScale.Value.Item3,
                        applyScale.Value.Item4);
                },
                captureSnapshot: (targetArchive, request) => ArchiveModelTransformer.CaptureApplyScaleSnapshot(
                    targetArchive,
                    request.Scale,
                    request.AssetTypes,
                    request.BakeEntityUnproportionalScales,
                    request.BakeNpcVilScales,
                    host: targetArchive.Host),
                prepareScale: ArchiveModelTransformer.PrepareApplyScale,
                applyPreparedScale: (targetArchive, prepared) => ArchiveModelTransformer.ApplyPreparedScale(
                    targetArchive,
                    prepared,
                    notifyPerHost: false),
                commitAssetPropertyChanges: mutatedHosts => CommitAssetPropertyChanges(mutatedHosts, hard: false),
                recalculateAllMatrices: () => Program.Renderer?.Assets.RecalculateAllMatrices(Program.Renderer),
                onCompleted: prepared => collectedMessages = prepared.Messages,
                canCommitPrepared: (_, prepared) => ArchiveEditorBulkTransformCoordinator.TryResolveScaleTransactionParticipants(
                    this,
                    prepared,
                    Program.ArchiveEditors,
                    out scaleTransactionParticipants),
                beginPreparedTransactionScope: (_, _) =>
                    Program.UndoBuffer != null && scaleTransactionParticipants is { Count: > 0 }
                        ? Program.UndoBuffer.BeginTransactionScope(scaleTransactionParticipants)
                        : BeginTransactionScope());

            if (outcome.Succeeded && collectedMessages.Count > 0 && CanContinueAsyncOperation())
                MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n", collectedMessages));
        }, requireArchive: true);
    }

    private async void mergeSimilarAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Merge Similar Assets", () =>
            bulkTransformCoordinator.MergeSimilarAssetsAsync(
                captureSnapshot: targetArchive => targetArchive.TableManager.CaptureMergeTableAssetsSnapshot(),
                prepareMerge: TableAssetManager.PrepareMergeTableAssets,
                applyPreparedMerge: (targetArchive, prepared) => targetArchive.TableManager.ApplyPreparedMergeTableAssets(prepared)),
            requireArchive: true);
    }

    internal static List<AssetMODL> ApplyBuiltCollisionTrees(
        Archive targetArchive,
        IEnumerable<(AssetMODL Asset, byte[] Data)> builtResults) =>
        ArchiveImportExportCoordinator.ApplyBuiltCollisionTrees(targetArchive, builtResults);

    internal static bool TryParseCollTreeVersion(object sender, out CollTreeVersion version)
    {
        if (sender is not ToolStripItem item)
        {
            version = default;
            return false;
        }

        return TryParseCollTreeVersionTag(item.Tag, out version);
    }

    internal static bool TryParseCollTreeVersionTag(object tag, out CollTreeVersion version) =>
        ArchiveImportExportCoordinator.TryParseCollTreeVersionTag(tag, out version);

    private async void BuildCollTree(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Build Collision Tree", () =>
            importExportCoordinator.BuildCollisionTreesAsync(
                parseVersion: () => (TryParseCollTreeVersion(sender, out CollTreeVersion ver), ver),
                logError: message => Program.Logger?.Log(this, message, true),
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                showNotSupported: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation),
                showSkippedModels: skipped => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Following models were skipped:\n{string.Join("\n", skipped)}", $"{skipped.Count} models skipped", MessageBoxButtons.OK, MessageBoxIcon.Exclamation),
                commitAppliedModels: appliedModels => CommitAssetPropertyChanges(appliedModels, hard: false)),
            requireArchive: true);
    }
}
