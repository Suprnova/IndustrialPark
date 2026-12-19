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
    private async void convertArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await bulkTransformCoordinator.ConvertArchiveAsync(
            convertArchive: targetArchive =>
            {
                bool converted = targetArchive.Transformer.EditPack(out IEnumerable<string> unconvertable);
                return (converted, unconvertable);
            },
            onConverted: (targetArchive, unconvertable) =>
            {
                OnEditorUpdate();

                if (unconvertable.Count > 0)
                {
                    var text = "The following asset types could not be converted. You might need to re-create them or replace them with the appropriate version on the game and/or platform.\n\n" + string.Join("\n", unconvertable.OrderBy(x => x));
                    new ScrollableMessageBox($"[{Path.GetFileName(targetArchive.CurrentFilePath)}] Unconvertable assets", text).Show(Program.MainForm);
                }
            });
    }

    private async void importHIPArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Import HIP Archive", async () =>
        {
            Archive targetArchive = archive;
            using OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = "All supported file types|*.hip;*.hop;*.ini|HIP archives|*.hip|HOP archives|*.hop|HipHopTool INI|*.ini",
                Multiselect = true
            };

            if (openFile.ShowDialog(this) != DialogResult.OK)
                return;

            if (!CanContinueAsyncOperation(targetArchive))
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

            if (!inspectOutcome.Executed || inspectOutcome.Canceled || !CanContinueAsyncOperation(targetArchive))
                return;

            if (inspectOutcome.Error != null)
            {
                MessageBox.Show($"Error inspecting archive: {inspectOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (!ConfirmAssetTypes(inspectOutcome.Result) || !CanContinueAsyncOperation(targetArchive))
                return;

            bool overwrite = overwriteAssetsOnImportToolStripMenuItem.Checked;
            AsyncOperationOutcome<List<ArchiveContainer>> loadOutcome = await asyncOperationHost.RunWithProgressAsync(
                "Importing Archives",
                (progress, ct) => Task.FromResult(
                    ArchiveEditorLayerAndImportHelper.LoadArchiveContainersForImport(
                        fileNames,
                        progress: progress,
                        cancellationToken: ct,
                        resolveAmbiguousGame: candidates => InvokeOnUiThread(() => ChooseGame.GetGame(candidates)))),
                cancellable: true,
                initialProgress: OperationProgress.Create(0, fileNames.Length, "Importing archives..."));

            if (!loadOutcome.Executed || loadOutcome.Canceled || !CanContinueAsyncOperation(targetArchive))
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
                        container => targetArchive.Transformer.ImportHip(container, overwrite));
                }
            }
            catch (Exception ex)
            {
                if (CanContinueAsyncOperation(targetArchive))
                    MessageBox.Show($"Error importing archive: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            if (CanContinueAsyncOperation(targetArchive))
                OnEditorUpdate();
        }, requireArchive: true);
    }

    private async void exportAssetsIniToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export Assets (INI)", async () =>
        {
            if (!TryPromptWithArchiveGuard(
                    _ =>
                    {
                        using var openFile = new FolderBrowserDialog();
                        return openFile.ShowDialog(this) == DialogResult.OK
                            ? (true, openFile.SelectedPath)
                            : (false, (string)null);
                    },
                    out Archive targetArchive,
                    out string outputPath))
                return;

            ArchiveContainer containerSnapshot;
            try
            {
                containerSnapshot = targetArchive.CaptureIniExportSnapshot();
            }
            catch (Exception ex)
            {
                if (CanContinueAsyncOperation(targetArchive))
                    MessageBox.Show($"Error exporting INI: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Export Assets (INI)",
                (_, _) =>
                {
                    Archive.ExportContainerToIni(containerSnapshot, outputPath);
                    return Task.CompletedTask;
                },
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate("Exporting assets to INI..."));

            if (!CanContinueAsyncOperation(targetArchive))
                return;

            if (outcome.Error != null)
                MessageBox.Show($"Error exporting INI: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }, requireArchive: true);
    }

    private async void importModelsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || !CanContinueAsyncOperation(requireArchive: true))
            return;

        Archive targetArchive = archive;
        await asyncOperationHost.RunGuardedAsync(async () =>
        {
            ImportModelResult result = await ImportModel.GetImportDataAsync(targetArchive.Game, targetArchive.Platform, this);

            if (result == null || !CanContinueAsyncOperation(targetArchive))
                return;

            List<AssetHost> hosts;
            using (BeginTransactionScope())
            {
                if (result.AssetType == AssetType.JSP)
                {
                    if (targetArchive.Game == GameVersion.BFBB)
                    {
                        var assetsToRemove = targetArchive.Hosts
                            .Where(h => h.AssetType is AssetType.BSP or AssetType.JSP)
                            .Select(h => h.AssetID);
                        RemoveAssets(assetsToRemove);
                        if (!targetArchive.AutoLayers)
                        {
                            targetArchive.RemoveLayerOfType(LayerType.BSP);
                            targetArchive.RemoveLayerOfType(LayerType.JSPInfo);
                        }
                    }
                    var jspAssets = targetArchive.Transformer.CreateJSPInfoAndBSPLayers(result.AssetCollections, result.Overwrite, targetArchive.ContainsAsset);
                    hosts = jspAssets.Select(a => targetArchive.GetHost(a.assetID)).Where(h => h != null).ToList();
                }
                else
                {
                    var layerIndex = SelectedLayerIndex;
                    var requiredType = result.AssetType == AssetType.Model ? LayerType.Model : LayerType.BSP;
                    if (!targetArchive.AutoLayers && targetArchive.GetLayerTypeGeneric(layerIndex) != requiredType)
                    {
                        MessageBox.Show($"You do not have a {requiredType} layer selected! Moving imported assets to a {requiredType} layer.");
                        if (!CanContinueAsyncOperation(targetArchive))
                            return;
                        layerIndex = targetArchive.GetOrCreateLayerOfType(requiredType);
                    }

                    hosts = targetArchive.ImportAssetHosts([.. result.AssetCollections.SelectMany(list => list)], layerIndex, result.Overwrite);

                    if (result.AssetType == AssetType.Model)
                    {
                        if (result.PiptVColors)
                            targetArchive.Transformer.MakePiptVcolors(hosts.Where(h => h.LegacyAsset != null).Select(h => h.LegacyAsset).ToList());
                        if (result.GenerateSimps)
                            hosts.AddRange(targetArchive.Transformer.MakeSimpHosts(hosts, result.VisibleSimps, result.SolidSimps, result.LedgeGrabSimps));
                    }
                }
            }

            if (!CanContinueAsyncOperation(targetArchive))
                return;

            SetSelectedHosts(hosts);
            refreshCoordinator.SkipNextSelectionRefresh = hosts.Count != 0;
            EditorUpdateKind updateKind = EditorUpdateClassifier.ClassifyHosts(hosts);
            if (result.AssetType == AssetType.JSP)
                updateKind |= EditorUpdateKind.WorkspaceUi | EditorUpdateKind.SceneMatrices;
            OnEditorUpdate(updateKind);
        }, operationName: "Import Models");
    }

    private async void importMultipleAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Import Multiple Assets", async () =>
        {
            Archive targetArchive = archive;
            (List<AssetRecord> records, bool overwrite) = ArchiveEditors.AddMultipleAssets.GetAssets(targetArchive.Game, targetArchive.Platform);

            if (records == null || records.Count == 0 || !CanContinueAsyncOperation(targetArchive))
                return;

            AsyncOperationOutcome<ArchiveEditorLayerAndImportHelper.PreparedAssetRecordImport> prepareOutcome = await asyncOperationHost.RunWithProgressAsync(
                "Preparing Assets for Import",
                (progress, ct) => Task.FromResult(
                    ArchiveEditorLayerAndImportHelper.PrepareAssetRecordsForImport(records, progress, ct)),
                cancellable: true,
                initialProgress: OperationProgress.Create(0, records.Count, "Preparing assets for import..."));

            if (!prepareOutcome.Executed || prepareOutcome.Canceled || !CanContinueAsyncOperation(targetArchive))
                return;

            if (prepareOutcome.Error != null)
            {
                MessageBox.Show($"Error preparing assets for import: {prepareOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (prepareOutcome.Result.Records.Count == 0 ||
                !ConfirmAssetTypes(prepareOutcome.Result.AssetKinds) ||
                !CanContinueAsyncOperation(targetArchive))
                return;

            List<AssetHost> hosts;
            try
            {
                using (BeginTransactionScope())
                {
                    hosts = targetArchive.ImportAssetHosts(prepareOutcome.Result.Records, SelectedLayerIndex, overwrite);
                }
            }
            catch (Exception ex)
            {
                if (CanContinueAsyncOperation(targetArchive))
                    MessageBox.Show($"Error importing assets: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (CanContinueAsyncOperation(targetArchive))
            {
                OnEditorUpdate(EditorUpdateClassifier.ClassifyHosts(hosts));
                SetSelectedHosts(hosts);
                refreshCoordinator.SkipNextSelectionRefresh = hosts.Count != 0;
            }
        }, requireArchive: true);
    }

    private async void generateToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Generate Report", async () =>
        {
            Archive targetArchive = archive;
            if (!CanContinueAsyncOperation(targetArchive))
                return;

            if (string.IsNullOrEmpty(targetArchive.CurrentFilePath))
            {
                MessageBox.Show("No file is currently open.");
                return;
            }

            bool unsaved = UnsavedChanges;
            ArchiveReportSnapshot reportSnapshot;
            try
            {
                reportSnapshot = ArchiveTransformer.CaptureReportSnapshot(targetArchive, unsaved, targetArchive.Host);
            }
            catch (Exception ex)
            {
                if (CanContinueAsyncOperation(targetArchive))
                    MessageBox.Show($"Error generating report: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            AsyncOperationOutcome<string> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Generating Report",
                (_, ct) => Task.FromResult(ArchiveTransformer.GenerateReportTxt(reportSnapshot, ct)),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Generating archive report..."));

            if (!CanContinueAsyncOperation(targetArchive))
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
                    if (!CanContinueAsyncOperation(targetArchive))
                        return;

                    if (!ArchiveEditorAsyncGuard.TryOpenFileWithShell(outcome.Result, out string launchError) &&
                        CanContinueAsyncOperation(targetArchive))
                    {
                        MessageBox.Show($"Error opening report: {launchError}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }, requireArchive: true);
    }

    private async void verifyArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Verify Archive", async () =>
        {
            Archive targetArchive = archive;
            if (verifyResult != null)
                if (!verifyResult.IsDisposed)
                    verifyResult.Close();

            ArchiveVerificationSnapshot verificationSnapshot;
            try
            {
                verificationSnapshot = ArchiveTransformer.CaptureVerificationSnapshot(targetArchive);
            }
            catch (Exception ex)
            {
                if (CanContinueAsyncOperation(targetArchive))
                    MessageBox.Show($"Error verifying archive: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            AsyncOperationOutcome<string> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Verify Archive",
                (progress, ct) => Task.FromResult(ArchiveTransformer.VerifyArchive(verificationSnapshot, progress, ct)),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Verifying archive..."));

            if (!CanContinueAsyncOperation(targetArchive))
                return;

            if (outcome.Error != null)
                MessageBox.Show($"Error verifying archive: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else if (outcome.Succeeded)
            {
                verifyResult = new ScrollableMessageBox("Verify results on " + Text, outcome.Result);
                verifyResult.Show(Program.MainForm);
            }
        }, requireArchive: true);
    }

    private async void applyScaleToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Apply Scale", async () =>
        {
            var promptCollector = new CollectingPromptService();
            AsyncOperationOutcome<bool> outcome = await bulkTransformCoordinator.ApplyScaleAsync(
                promptScale: targetArchive =>
                {
                    var assetTypes = ArchiveModelTransformer.ScalableAssetTypesOnArchive(targetArchive)
                        .Select(a => new AssetTypeContainer(a))
                        .OrderBy(t => t.ToString())
                        .ToArray();
                    var applyScale = ApplyScale.GetScaleWithAssets(assetTypes);
                    if (!applyScale.HasValue)
                        return null;

                    return new ApplyScaleRequest(
                        applyScale.Value.Item1,
                        applyScale.Value.Item2,
                        applyScale.Value.Item3,
                        applyScale.Value.Item4);
                },
                applyScale: (targetArchive, request) => ArchiveModelTransformer.ApplyScale(
                    targetArchive,
                    request.Scale,
                    request.AssetTypes,
                    request.BakeEntityUnproportionalScales,
                    request.BakeNpcVilScales,
                    host: new PromptCollectingArchiveHost(targetArchive.Host, promptCollector),
                    notifyPerHost: false),
                commitAssetPropertyChanges: mutatedHosts => CommitAssetPropertyChanges(mutatedHosts, hard: false),
                recalculateAllMatrices: () => Program.Renderer?.Assets.RecalculateAllMatrices(Program.Renderer));

            if (outcome.Succeeded && promptCollector.Messages.Count > 0 && CanContinueAsyncOperation())
                MessageBox.Show(string.Join("\n", promptCollector.Messages));
        }, requireArchive: true);
    }

    private sealed class PromptCollectingArchiveHost(IArchiveHost inner, IArchivePromptService prompts) : IArchiveHost
    {
        public IArchivePromptService Prompts => prompts;
        public IArchiveWorkspaceHost Workspace => inner.Workspace;
        public IArchiveDisplaySink Display => inner.Display;
        public IRaycastProvider Raycast => inner.Raycast;
        public IUndoTransactionHost Undo => inner.Undo;
        public IResourcePathProvider Resources => inner.Resources;
    }

    private async void mergeSimilarAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await bulkTransformCoordinator.MergeSimilarAssetsAsync(
            targetArchive => targetArchive.TableManager.MergeTableAssets());
    }

    internal static List<AssetMODL> ApplyBuiltCollisionTrees(
        Archive targetArchive,
        IEnumerable<(AssetMODL Asset, byte[] Data)> builtResults)
    {
        var appliedModels = new List<AssetMODL>();
        if (targetArchive == null || builtResults == null)
            return appliedModels;

        foreach (var (asset, newData) in builtResults)
        {
            if (asset == null || !targetArchive.ContainsAsset(asset))
                continue;

            asset.Data = newData;
            appliedModels.Add(asset);
        }

        return appliedModels;
    }

    internal static bool TryParseCollTreeVersion(object sender, out CollTreeVersion version)
    {
        if (sender is not ToolStripItem item)
        {
            version = default;
            return false;
        }

        return TryParseCollTreeVersionTag(item.Tag, out version);
    }

    internal static bool TryParseCollTreeVersionTag(object tag, out CollTreeVersion version)
    {
        version = default;
        if (tag == null)
            return false;

        string tagText = tag.ToString();
        if (string.IsNullOrWhiteSpace(tagText))
            return false;

        if (!Enum.TryParse(tagText, ignoreCase: false, out CollTreeVersion parsed))
            return false;

        if (!Enum.IsDefined(parsed) || parsed == CollTreeVersion.NONE)
            return false;

        version = parsed;
        return true;
    }

    private async void BuildCollTree(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Build Collision Tree", async () =>
        {
            Archive targetArchive = archive;
            CollTreeVersion collVer;
            List<(AssetMODL Asset, string Name, byte[] Data, GameVersion Game, bool IsNativeData)> models;
            try
            {
                if (!TryParseCollTreeVersion(sender, out collVer))
                {
                    Program.Logger?.Log(this, "Error building collision tree: invalid collision tree version menu tag.", true);
                    if (CanContinueAsyncOperation(targetArchive))
                        MessageBox.Show("Error building collision tree: invalid collision tree version.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                models = targetArchive.Assets
                    .OfType<AssetMODL>()
                    .Select(m => (Asset: m, Name: m.assetName, Data: m.Data, Game: m.game, IsNativeData: m.IsNativeData))
                    .ToList();
            }
            catch (Exception ex)
            {
                Program.Logger?.Log(this, $"Error preparing collision tree build: {ex.Message}", true);
                if (CanContinueAsyncOperation(targetArchive))
                    MessageBox.Show($"Error building collision tree: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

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

            if (!CanContinueAsyncOperation(targetArchive))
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

            if (outcome.Succeeded && CanContinueAsyncOperation(targetArchive))
            {
                try
                {
                    var (builtResults, skipped) = outcome.Result;
                    var liveResults = builtResults
                        .Where(result => result.Asset != null && targetArchive.ContainsAsset(result.Asset))
                        .ToList();

                    if (liveResults.Count > 0)
                    {
                        using (BeginTransactionScope())
                        {
                            List<AssetMODL> appliedModels = ApplyBuiltCollisionTrees(targetArchive, liveResults);
                            if (appliedModels.Count > 0)
                                CommitAssetPropertyChanges(appliedModels, hard: false);
                        }
                    }

                    if (skipped.Any() && CanContinueAsyncOperation(targetArchive))
                        MessageBox.Show($"Following models were skipped:\n{string.Join("\n", skipped)}", $"{skipped.Count} models skipped", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                }
                catch (Exception ex)
                {
                    if (CanContinueAsyncOperation(targetArchive))
                        MessageBox.Show($"Error building collision tree: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }, requireArchive: true);
    }
}
