using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private void convertArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        bool converted;
        IEnumerable<string> unconvertable;
        using (BeginTransactionScope())
        {
            converted = archive.Transformer.EditPack(out unconvertable);
        }

        if (converted)
        {
            OnEditorUpdate();

            if (unconvertable != null && unconvertable.Any())
            {
                var text = "The following asset types could not be converted. You might need to re-create them or replace them with the appropriate version on the game and/or platform.\n\n" + string.Join("\n", unconvertable.OrderBy(x => x));
                new ScrollableMessageBox($"[{Path.GetFileName(archive.CurrentFilePath)}] Unconvertable assets", text).Show(Program.MainForm);
            }
        }
    }

    private async void importHIPArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || archive == null)
            return;

        using OpenFileDialog openFile = new OpenFileDialog()
        {
            Filter = "All supported file types|*.hip;*.hop;*.ini|HIP archives|*.hip|HOP archives|*.hop|HipHopTool INI|*.ini",
            Multiselect = true
        };

        if (openFile.ShowDialog(this) != DialogResult.OK)
            return;

        string[] fileNames = openFile.FileNames;
        foreach (var fileName in fileNames)
        {
            if (!Archive.IsSupportedArchiveImportExtension(fileName))
            {
                MessageBox.Show("Invalid file: " + fileName);
                return;
            }
        }

        AsyncOperationOutcome<List<AssetKind>> inspectOutcome = await asyncOperationHost.RunWithProgressAsync(
            "Inspecting Archives",
            (progress, ct) =>
            {
                var types = new List<AssetKind>();
                for (int i = 0; i < fileNames.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string fileName = fileNames[i];
                    progress.Report(OperationProgress.Create(i, fileNames.Length, Path.GetFileName(fileName)));
                    types.AddRange(Archive.InspectManifest(fileName).Select(entry => entry.AssetType));
                    progress.Report(OperationProgress.Create(i + 1, fileNames.Length, Path.GetFileName(fileName)));
                }
                return Task.FromResult(types);
            },
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Inspecting archives..."));

        if (!inspectOutcome.Executed || inspectOutcome.Canceled || IsDisposed || archive == null)
            return;

        if (inspectOutcome.Error != null)
        {
            MessageBox.Show($"Error inspecting archive: {inspectOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (!ConfirmAssetTypes(inspectOutcome.Result))
            return;

        bool overwrite = overwriteAssetsOnImportToolStripMenuItem.Checked;
        AsyncOperationOutcome<List<ArchiveContainer>> loadOutcome = await asyncOperationHost.RunWithProgressAsync(
            "Importing Archives",
            (progress, ct) => Task.FromResult(
                ArchiveEditorLayerAndImportHelper.LoadArchiveContainersForImport(
                    fileNames,
                    progress: progress,
                    cancellationToken: ct)),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Importing archives..."));

        if (!loadOutcome.Executed || loadOutcome.Canceled || IsDisposed || archive == null)
            return;

        if (loadOutcome.Error != null)
        {
            MessageBox.Show($"Error importing archive: {loadOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        try
        {
            using (BeginTransactionScope())
            {
                ArchiveEditorLayerAndImportHelper.ApplyImportedHipContainers(
                    loadOutcome.Result,
                    container => archive.Transformer.ImportHip(container, overwrite));
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show($"Error importing archive: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        if (!IsDisposed)
            OnEditorUpdate();
    }

    private async void exportAssetsIniToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (ioCoordinator.IsRunning || archive == null)
            return;

        using var openFile = new FolderBrowserDialog();
        if (openFile.ShowDialog(this) != DialogResult.OK)
            return;

        if (IsDisposed || archive == null)
            return;

        string outputPath = openFile.SelectedPath;
        ArchiveContainer containerSnapshot;
        try
        {
            containerSnapshot = archive.CaptureIniExportSnapshot();
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show($"Error exporting INI: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        ArchiveIoOutcome<bool> outcome = await ioCoordinator.RunAsync(
            "Export Assets (INI)",
            (_, _) =>
            {
                Archive.ExportContainerToIni(containerSnapshot, outputPath);
                return Task.CompletedTask;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate("Exporting assets to INI..."));

        if (outcome.Error != null && !IsDisposed)
            MessageBox.Show($"Error exporting INI: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private async void importModelsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || archive == null)
            return;

        await asyncOperationHost.RunGuardedAsync(async () =>
        {
            ImportModelResult result = await ImportModel.GetImportDataAsync(archive.Game, archive.Platform, this);

            if (result == null || IsDisposed || archive == null)
                return;

            List<AssetHost> hosts;
            using (BeginTransactionScope())
            {
                if (result.AssetType == AssetType.JSP)
                {
                    if (archive.Game == GameVersion.BFBB)
                    {
                        var assetsToRemove = archive.Hosts
                            .Where(h => h.AssetType is AssetType.BSP or AssetType.JSP)
                            .Select(h => h.AssetID);
                        RemoveAssets(assetsToRemove);
                        if (!archive.AutoLayers)
                        {
                            archive.RemoveLayerOfType(LayerType.BSP);
                            archive.RemoveLayerOfType(LayerType.JSPInfo);
                        }
                    }
                    var jspAssets = archive.Transformer.CreateJSPInfoAndBSPLayers(result.AssetCollections, result.Overwrite, archive.ContainsAsset);
                    hosts = jspAssets.Select(a => archive.GetHost(a.assetID)).Where(h => h != null).ToList();
                }
                else
                {
                    var layerIndex = SelectedLayerIndex;
                    var requiredType = result.AssetType == AssetType.Model ? LayerType.Model : LayerType.BSP;
                    if (!archive.AutoLayers && archive.GetLayerTypeGeneric(layerIndex) != requiredType)
                    {
                        MessageBox.Show($"You do not have a {requiredType} layer selected! Moving imported assets to a {requiredType} layer.");
                        layerIndex = archive.GetOrCreateLayerOfType(requiredType);
                    }

                    hosts = archive.ImportAssetHosts([.. result.AssetCollections.SelectMany(list => list)], layerIndex, result.Overwrite);

                    if (result.AssetType == AssetType.Model)
                    {
                        if (result.PiptVColors)
                            archive.Transformer.MakePiptVcolors(hosts.Where(h => h.LegacyAsset != null).Select(h => h.LegacyAsset).ToList());
                        if (result.GenerateSimps)
                            hosts.AddRange(archive.Transformer.MakeSimpHosts(hosts, result.VisibleSimps, result.SolidSimps, result.LedgeGrabSimps));
                    }
                }
            }

            SetSelectedHosts(hosts);
            refreshCoordinator.SkipNextSelectionRefresh = hosts.Count != 0;
            EditorUpdateKind updateKind = EditorUpdateClassifier.ClassifyHosts(hosts);
            if (result.AssetType == AssetType.JSP)
                updateKind |= EditorUpdateKind.WorkspaceUi | EditorUpdateKind.SceneMatrices;
            OnEditorUpdate(updateKind);
        });
    }

    private async void importMultipleAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || archive == null)
            return;

        (List<AssetRecord> records, bool overwrite) = ArchiveEditors.AddMultipleAssets.GetAssets(archive.Game, archive.Platform);

        if (records == null || records.Count == 0 || IsDisposed || archive == null)
            return;

        AsyncOperationOutcome<ArchiveEditorLayerAndImportHelper.PreparedAssetRecordImport> prepareOutcome = await asyncOperationHost.RunWithProgressAsync(
            "Preparing Assets for Import",
            (progress, ct) => Task.FromResult(
                ArchiveEditorLayerAndImportHelper.PrepareAssetRecordsForImport(records, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, records.Count, "Preparing assets for import..."));

        if (!prepareOutcome.Executed || prepareOutcome.Canceled || IsDisposed || archive == null)
            return;

        if (prepareOutcome.Error != null)
        {
            MessageBox.Show($"Error preparing assets for import: {prepareOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (prepareOutcome.Result.Records.Count == 0 || !ConfirmAssetTypes(prepareOutcome.Result.AssetKinds))
            return;

        List<AssetHost> hosts;
        try
        {
            using (BeginTransactionScope())
            {
                hosts = archive.ImportAssetHosts(prepareOutcome.Result.Records, SelectedLayerIndex, overwrite);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show($"Error importing assets: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (!IsDisposed)
        {
            OnEditorUpdate(EditorUpdateClassifier.ClassifyHosts(hosts));
            SetSelectedHosts(hosts);
            refreshCoordinator.SkipNextSelectionRefresh = hosts.Count != 0;
        }
    }

    private async void generateToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || !CanContinueAsyncOperation(requireArchive: true))
            return;

        if (string.IsNullOrEmpty(archive.CurrentFilePath))
        {
            MessageBox.Show("No file is currently open.");
            return;
        }

        bool unsaved = UnsavedChanges;
        ArchiveReportSnapshot reportSnapshot;
        try
        {
            reportSnapshot = ArchiveTransformer.CaptureReportSnapshot(archive, unsaved, archive.Host);
        }
        catch (Exception ex)
        {
            if (CanContinueAsyncOperation())
                MessageBox.Show($"Error generating report: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        AsyncOperationOutcome<string> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Generating Report",
            (_, ct) => Task.FromResult(ArchiveTransformer.GenerateReportTxt(reportSnapshot, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Generating archive report..."));

        if (!CanContinueAsyncOperation())
            return;

        if (outcome.Error != null)
            MessageBox.Show($"Error generating report: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else if (outcome.Succeeded && !string.IsNullOrEmpty(outcome.Result))
        {
            if (MessageBox.Show(
                $"Report \"{Path.GetFileName(outcome.Result)}\" generated. Open file?",
                "Report generated",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information) == DialogResult.Yes)
            {
                if (!CanContinueAsyncOperation())
                    return;

                if (!ArchiveEditorAsyncGuard.TryOpenFileWithShell(outcome.Result, out string launchError) &&
                    CanContinueAsyncOperation())
                {
                    MessageBox.Show($"Error opening report: {launchError}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }

    private async void verifyArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || archive == null)
            return;

        if (verifyResult != null)
            if (!verifyResult.IsDisposed)
                verifyResult.Close();

        ArchiveVerificationSnapshot verificationSnapshot;
        try
        {
            verificationSnapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show($"Error verifying archive: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        AsyncOperationOutcome<string> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Verify Archive",
            (progress, ct) => Task.FromResult(ArchiveTransformer.VerifyArchive(verificationSnapshot, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Verifying archive..."));

        if (outcome.Error != null && !IsDisposed)
            MessageBox.Show($"Error verifying archive: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else if (outcome.Succeeded && !IsDisposed)
        {
            verifyResult = new ScrollableMessageBox("Verify results on " + Text, outcome.Result);
            verifyResult.Show(Program.MainForm);
        }
    }

    private void applyScaleToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var assetTypes = ArchiveModelTransformer.ScalableAssetTypesOnArchive(archive).Select(a => new AssetTypeContainer(a)).OrderBy(t => t.ToString());
        var applyScale = ApplyScale.GetScaleWithAssets(assetTypes);
        if (applyScale.HasValue)
        {
            using (BeginTransactionScope())
            {
                ArchiveModelTransformer.ApplyScale(archive, applyScale.Value.Item1, applyScale.Value.Item2, applyScale.Value.Item3, applyScale.Value.Item4);
            }
            Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
        }
    }

    private void mergeSimilarAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using (BeginTransactionScope())
        {
            archive.TableManager.MergeTableAssets();
        }
    }

    private async void BuildCollTree(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || !CanContinueAsyncOperation(requireArchive: true))
            return;

        Enum.TryParse(((ToolStripMenuItem)sender).Tag.ToString(), out CollTreeVersion collVer);
        var models = archive.Assets
            .OfType<AssetMODL>()
            .Select(m => (Asset: m, Name: m.assetName, Data: m.Data, Game: m.game, IsNativeData: m.IsNativeData))
            .ToList();

        AsyncOperationOutcome<(List<(AssetMODL Asset, byte[] Data)> BuiltResults, List<string> Skipped)> outcome =
            await asyncOperationHost.RunWithProgressAsync(
                "Building Collision PLG...",
                (progress, ct) =>
                {
                    var results = new List<(AssetMODL Asset, byte[] Data)>(models.Count);
                    var skippedModels = new List<string>();

                    for (int i = 0; i < models.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();

                        var item = models[i];
                        progress.Report(OperationProgress.Create(i, models.Count, item.Name));

                        try
                        {
                            var (newData, _) = AssetRenderWareModel.BuildCollisionTreeData(item.Data, item.Game, item.IsNativeData, collVer, ct);
                            results.Add((item.Asset, newData));
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (NotSupportedException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            skippedModels.Add($"{item.Name} | Reason: {ex.Message}");
                        }

                        progress.Report(OperationProgress.Create(i + 1, models.Count, item.Name));
                    }

                    return Task.FromResult((results, skippedModels));
                },
                cancellable: true,
                initialProgress: OperationProgress.Create(0, models.Count, "Building collision trees..."));

        if (!CanContinueAsyncOperation())
            return;

        if (outcome.Error is NotSupportedException notSupportedEx)
        {
            MessageBox.Show(notSupportedEx.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            return;
        }

        if (outcome.Error != null)
        {
            MessageBox.Show($"Error building collision tree: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (outcome.Succeeded && CanContinueAsyncOperation(requireArchive: true))
        {
            try
            {
                var (builtResults, skipped) = outcome.Result;
                using (BeginTransactionScope())
                {
                    foreach (var (asset, newData) in builtResults)
                        asset.Data = newData;

                    CommitAssetPropertyChanges(builtResults.Select(result => result.Asset), hard: false);
                }

                if (skipped.Any() && CanContinueAsyncOperation())
                    MessageBox.Show($"Following models were skipped:\n{string.Join("\n", skipped)}", $"{skipped.Count} models skipped", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            }
            catch (Exception ex)
            {
                if (CanContinueAsyncOperation())
                    MessageBox.Show($"Error building collision tree: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
