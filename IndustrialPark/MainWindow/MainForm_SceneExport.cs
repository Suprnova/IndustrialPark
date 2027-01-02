using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private async void exportSceneToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Assimp.ExportFormatDescription format = null;
        string textureExtension = null;
        string outputFolder = null;
        string[] textureNames = null;

        await WorkspaceWorkflowCoordinator.RunSceneExportAsync(
            RunWorkspaceActionAsync,
            isIoCoordinatorRunning: () => ioCoordinator.IsRunning,
            selectFormatAndFolder: () =>
            {
                while (format == null)
                {
                    bool ok;
                    (ok, format, textureExtension) = Models.ChooseTarget.GetTarget(this);

                    if (!ok)
                    {
                        format = null;
                        break;
                    }

                    if (format == null || textureExtension == null)
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unsupported format for exporting scene");
                }

                if (format == null)
                    return false;

                using FolderBrowserDialog a = new FolderBrowserDialog();
                if (a.ShowDialog(ModalOwnerResolver.Resolve(this)) != DialogResult.OK)
                    return false;

                outputFolder = a.SelectedPath;
                return true;
            },
            exportSceneAsync: async ct =>
            {
                if (!TryGetLiveRendererAssets(out SharpRenderer activeRenderer))
                    return false;

                SceneExportReferenceSnapshot sceneSnapshot = activeRenderer.Assets.CaptureSceneExportReferenceSnapshot();
                ArchiveIoOutcome<SceneExportResult> sceneOutcome = await ioCoordinator.RunAsync(
                    "Export Scene",
                    (progress, token) => Task.FromResult(
                        SceneExportService.ExportScene(sceneSnapshot, outputFolder, format, textureExtension, progress, token)),
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate("Exporting scene..."),
                    cancellationToken: ct);

                if (!sceneOutcome.Executed || sceneOutcome.Canceled || IsDisposed || Disposing)
                    return false;

                if (sceneOutcome.Error != null)
                {
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error exporting scene: {sceneOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }

                if (sceneOutcome.Result.Warnings.Count > 0)
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n\n", sceneOutcome.Result.Warnings), "Export Scene Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                textureNames = sceneOutcome.Result.TextureNames;
                return true;
            },
            confirmExportTextures: () =>
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Do you also wish to export textures?", "Export Textures", MessageBoxButtons.YesNo) == DialogResult.Yes,
            exportTexturesAsync: async ct =>
            {
                var archivesSnapshot = ArchiveEditors.Where(ae => ae.archive != null).Select(ae => ae.archive).ToList();
                TextureArchiveReferenceSnapshot archiveTextures = TextureConverter.CaptureArchiveTextureReferences(archivesSnapshot);

                ArchiveIoOutcome<IReadOnlyList<string>> textureOutcome = await ioCoordinator.RunAsync(
                    "Export Scene Textures",
                    (progress, token) =>
                    {
                        TexturePngExportSnapshot textureSnapshot = TextureConverter.CapturePngExportSnapshot(archiveTextures, textureNames, token);
                        TextureConverter.ExportTexturesAsPng(textureSnapshot, outputFolder, progress, token);
                        return Task.FromResult(textureSnapshot.Warnings);
                    },
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate("Exporting scene textures..."),
                    cancellationToken: ct);

                if (textureOutcome.Error != null && !IsDisposed && !Disposing)
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error exporting textures: {textureOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                else if (textureOutcome.Succeeded && textureOutcome.Result is { Count: > 0 } && !IsDisposed && !Disposing)
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n", textureOutcome.Result), "Export Texture Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                return textureOutcome.Succeeded;
            },
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error exporting scene: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }
}
