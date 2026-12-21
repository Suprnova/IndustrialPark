using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class InternalAssetEditor
{
    private void SetupForJSPInfo()
    {
        AddRow();
        AddTool("Generate JSPInfo", async (s, e) =>
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            Action<Exception> showError = ex =>
            {
                if (!IsDisposed)
                    MessageBox.Show(this, $"Unable to generate JSPInfo: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            if (!AssetEditorActionCoordinator.TryPrepareJspInfoGeneration(
                    () => GetCurrentAsset<AssetJSP_INFO>(),
                    () => archiveEditor.archive.Game,
                    () => archiveEditor.archive.Platform,
                    () => archiveEditor.archive.Assets,
                    out var input,
                    out var prepareError))
            {
                showError(prepareError);
                return;
            }

            AssetJSP_INFO targetAsset = input.TargetAsset;
            GameVersion game = input.Game;
            Platform platform = input.Platform;
            IReadOnlyList<byte[]> jspData = input.JspData;

            await RunGenerateJspInfoAsync(
                targetAsset,
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult(JSPService.BuildJSPInfoData(game, platform, jspData, ct));
                },
                showError);
        });
    }

    internal Task<AsyncProgressResult<JspInfoBuildResult>> RunGenerateJspInfoAsync(
        AssetJSP_INFO targetAsset,
        Func<IProgress<OperationProgress>, CancellationToken, Task<JspInfoBuildResult>> buildAsync,
        Action<Exception> onError) =>
        RunAssetGuardedAsync(
            progressCoordinator,
            "Generating JSPInfo",
            buildAsync,
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Generating JSPInfo..."),
            onSuccess: built =>
            {
                built?.ApplyTo(targetAsset);
                targetAsset.InvokePropertyChanged(true);
            },
            onError: onError);

    internal static bool TryApplyCameraViewPosition(AssetHost host, SharpCamera camera)
    {
        if (host == null || camera == null)
            return false;

        return AssetEditorActionCoordinator.ApplyCameraViewPosition(host, camera.Position);
    }

    internal static bool TryApplyCameraViewDirection(AssetHost host, SharpCamera camera)
    {
        if (host == null || camera == null)
            return false;

        return AssetEditorActionCoordinator.ApplyCameraViewDirection(host, camera.Forward, camera.Up, camera.Right);
    }

    internal static bool TrySelectHostItems(AssetHost host, Action<List<uint>, bool> setSelectedAssets)
    {
        if (host == null || setSelectedAssets == null)
            return false;

        setSelectedAssets(AssetEditorActionCoordinator.GetAddSelectedItems(host), false);
        return true;
    }

    internal static bool TryAddSelectedItemsToHost(AssetHost host, IEnumerable<uint> selectedAssetIds)
    {
        if (host == null || selectedAssetIds == null)
            return false;

        return AssetEditorActionCoordinator.AddSelectedItemsToHost(host, selectedAssetIds);
    }

    internal static bool TryPreviewFog(AssetHost host, Asset legacyAsset, SharpRenderer renderer)
    {
        if (renderer == null)
            return false;

        if (legacyAsset is AssetFOG legacyFog)
        {
            renderer.Fog = legacyFog;
            return true;
        }

        if (AssetEditorActionCoordinator.TryCreateFogPreviewState(host, out var fogState))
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

        var newAssets = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimers(host, archive.Platform, archive.ContainsAsset);
        if (newAssets.Count == 0)
            return false;

        List<AssetHost> addedHosts;
        using (beginTransactionScope())
        {
            var layer = archive.GetOrCreateLayerOfType(LayerType.Default);
            addedHosts = archive.AddMultipleAssetHosts(
                newAssets.Select(asset => AssetHost.FromLegacy(asset, archive.Platform, asset.alignment, archive.FormatProfile)),
                layer,
                false);
        }

        if (addedHosts.Count == 0)
            return false;

        selectHosts?.Invoke(addedHosts);
        return true;
    }

    private void SetupForCam()
    {
        AddRow();

        AddTool("Get View Position", (_, _) =>
        {
            if (Lifecycle.IsClosed || IsDisposed)
                return;

            TryApplyCameraViewPosition(assetHost, Program.Renderer?.Camera);
        });

        AddTool("Get View Direction", (_, _) =>
        {
            if (Lifecycle.IsClosed || IsDisposed)
                return;

            TryApplyCameraViewDirection(assetHost, Program.Renderer?.Camera);
        });
    }

    private void SetupForAddSelected()
    {
        AddRow();
        string itemsText = AssetEditorActionCoordinator.GetAddSelectedItemsText(assetHost);
        AddTool($"Select {itemsText} assets", (_, _) =>
        {
            if (Lifecycle.IsClosed || IsDisposed || Program.ArchiveManager == null)
                return;

            TrySelectHostItems(assetHost, Program.ArchiveManager.SetSelectedAssets);
        });
        AddTool($"Add selected to {itemsText}", (_, _) =>
        {
            if (Lifecycle.IsClosed || IsDisposed || archiveEditor == null)
                return;

            TryAddSelectedItemsToHost(assetHost, archiveEditor.SelectedAssetIDs);
        });
    }

    private void SetupForFog()
    {
        AddRow();
        AddTool("Preview Fog", (_, _) =>
        {
            if (Lifecycle.IsClosed || IsDisposed)
                return;

            TryPreviewFog(assetHost, asset, Program.Renderer);
        }, true);
    }

    private void SetupForScrp()
    {
        AddRow();
        AddTool("Convert to group of timers", (_, _) =>
        {
            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive == null)
                return;

            TryConvertScriptToTimerGroup(
                assetHost,
                archiveEditor.archive,
                archiveEditor.BeginTransactionScope,
                Program.ArchiveManager != null ? hosts => Program.ArchiveManager.SetSelectedHosts(hosts) : null);
        }, true);
    }

    private void SetupForCsn()
    {
        AddRow();
        AddTool("Export All", async (_, _) =>
        {
            await RunCutsceneExportAsync(
                () =>
                {
                    using var openFolder = new FolderBrowserDialog();
                    return openFolder.ShowDialog(this) == DialogResult.OK ? openFolder.SelectedPath : null;
                },
                (snapshot, targetFolder, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    AssetCSN.WriteExtractionSnapshot(snapshot, targetFolder, ct);
                    return Task.CompletedTask;
                },
                ex =>
                {
                    if (!Lifecycle.IsClosed && !IsDisposed)
                        MessageBox.Show(this, $"Unable to export cutscene: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
        }, true);
    }

    internal async Task<AsyncProgressResult<bool>> RunCutsceneExportAsync(
        Func<string> selectTargetFolder,
        Func<CutsceneExtractionSnapshot, string, CancellationToken, Task> exportAsync,
        Action<Exception> onError)
    {
        if (!InternalEditorActionHelper.CanStartModalAction(
                Lifecycle.IsClosed,
                IsDisposed || Disposing,
                IsModalActionBusy,
                assetHost))
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: null);

        EditorModalContext context = CaptureModalContext();
        string targetFolder = selectTargetFolder?.Invoke();
        if (string.IsNullOrEmpty(targetFolder))
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: null);

        if (!CanContinueModalAction(context))
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: null);

        if (!AssetEditorActionCoordinator.TryPrepareCutsceneExport(
                () => GetCurrentAsset<AssetCSN>(),
                () => archiveEditor?.archive?.Platform,
                out var input,
                out var prepareError))
        {
            if (!Lifecycle.IsClosed && !IsDisposed)
                onError?.Invoke(prepareError);
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: prepareError);
        }

        return await RunAssetGuardedAsync(
            progressCoordinator,
            "Exporting Cutscene",
            (_, ct) => exportAsync(input.Snapshot, targetFolder, ct),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate($"Exporting {input.AssetName}..."),
            onError: ex =>
            {
                if (!Lifecycle.IsClosed && !IsDisposed)
                    onError?.Invoke(ex);
            },
            modalContext: context);
    }

    internal static ParsedWireframeObj ParseWireframeObj(string filePath) =>
        WireframeObjCodec.ParseFromFile(filePath);

    internal static void ApplyParsedWireframe(AssetHost host, ParsedWireframeObj parsed) =>
        WireframeObjCodec.ApplyParsed(host, parsed);

    internal static void ImportWireframeFromObj(AssetHost host, string filePath) =>
        WireframeObjCodec.ImportFromFile(host, filePath);

    private void SetupForWire()
    {
        AddRow();

        AddTool("Import", async (_, _) =>
        {
            if (!InternalEditorActionHelper.CanStartModalAction(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    IsModalActionBusy,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();
            using OpenFileDialog openFile = new OpenFileDialog
            {
                Filter = "OBJ Files|*.obj|All files|*.*",
            };

            if (openFile.ShowDialog(this) != DialogResult.OK)
                return;

            if (!CanContinueModalAction(context))
                return;

            var currentHost = context.ExpectedHost;
            string filePath = openFile.FileName;

            await RunWireframeImportAsync(
                currentHost,
                Path.GetFileName(filePath),
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult(ParseWireframeObj(filePath));
                },
                ex => MessageBox.Show(this, $"Unable to import OBJ: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                modalContext: context);
        });

        AddTool("Export", async (_, _) =>
        {
            await RunWireframeExportAsync(
                initialFileName =>
                {
                    using SaveFileDialog saveFile = new SaveFileDialog()
                    {
                        Filter = "OBJ Files|*.obj|All files|*.*",
                        FileName = initialFileName
                    };

                    return saveFile.ShowDialog(this) == DialogResult.OK ? saveFile.FileName : null;
                },
                (snapshot, filePath, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    WireframeObjCodec.ExportToFile(snapshot, filePath, ct);
                    return Task.CompletedTask;
                },
                ex => MessageBox.Show(this, $"Unable to export OBJ: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        });
    }

    internal Task<AsyncProgressResult<ParsedWireframeObj>> RunWireframeImportAsync(
        AssetHost targetHost,
        string displayName,
        Func<IProgress<OperationProgress>, CancellationToken, Task<ParsedWireframeObj>> parseAsync,
        Action<Exception> onError,
        EditorModalContext? modalContext = null) =>
        RunAssetGuardedAsync(
            progressCoordinator,
            "Importing Wireframe OBJ",
            parseAsync,
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate($"Importing {displayName}..."),
            onSuccess: parsed =>
            {
                ApplyParsedWireframe(targetHost, parsed);
                if (targetHost.LegacyAsset != null)
                    targetHost.LegacyAsset.InvokePropertyChanged(true);
                else
                    targetHost.NotifyAssetChanged(true);
            },
            onError: onError,
            modalContext: modalContext);

    internal async Task<AsyncProgressResult<bool>> RunWireframeExportAsync(
        Func<string, string> selectOutputPath,
        Func<WireframeExportSnapshot, string, CancellationToken, Task> exportAsync,
        Action<Exception> onError)
    {
        if (!InternalEditorActionHelper.CanStartModalAction(
                Lifecycle.IsClosed,
                IsDisposed || Disposing,
                IsModalActionBusy,
                assetHost))
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: null);

        EditorModalContext context = CaptureModalContext();
        string initialFileName = context.ExpectedHost.AssetName;
        string filePath = selectOutputPath(initialFileName);
        if (string.IsNullOrEmpty(filePath))
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: null);

        if (!CanContinueModalAction(context))
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: null);

        var currentHost = context.ExpectedHost;
        string assetName = currentHost.AssetName;

        WireframeExportSnapshot snapshot;
        try
        {
            snapshot = WireframeObjCodec.CaptureExportSnapshot(currentHost);
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: ex);
        }

        return await RunAssetGuardedAsync(
            progressCoordinator,
            "Exporting Wireframe OBJ",
            (_, ct) => exportAsync(snapshot, filePath, ct),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
            onError: onError,
            modalContext: context);
    }

    private void SetupForCopyPasteTransformation()
    {
        AddRow();

        AddTool("Copy Transformation", (_, _) =>
        {
            if (Lifecycle.IsClosed || IsDisposed || assetHost == null)
                return;

            if (!AssetEditorActionCoordinator.TryCopyHostTransformation(assetHost, Clipboard.SetText, out var error) &&
                error != null &&
                !Lifecycle.IsClosed &&
                !IsDisposed)
            {
                MessageBox.Show(this, $"Unable to copy transformation to clipboard: {error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        });

        AddTool("Paste Transformation", (_, _) =>
        {
            if (Lifecycle.IsClosed || IsDisposed || assetHost == null)
                return;

            if (!AssetEditorActionCoordinator.TryPasteHostTransformation(assetHost, Clipboard.GetText, out var error) &&
                error != null &&
                !Lifecycle.IsClosed &&
                !IsDisposed)
            {
                MessageBox.Show(this, AssetEditorActionCoordinator.FormatPasteTransformationError(error.Message));
            }
        });
    }

    internal static IWin32Window ResolveToolTipTarget(Button button, ToolStripMenuItem menuItem, IWin32Window fallbackWindow) =>
        (IWin32Window)button ?? menuItem?.GetCurrentParent() ?? menuItem?.Owner ?? fallbackWindow;

    private void SetupForBakeScaleRot()
    {
        AddRow();

        components ??= new System.ComponentModel.Container();
        var toolTip = new ToolTip(components);

        void AddBakeTool(string label, string description, string errorAction, Action<AssetHost> applyBake)
        {
            (var button, var menuItem) = AddTool(label, (_, _) =>
            {
                EditorModalContext context = default;
                TryRunConfirmedAction(
                    canStart: () =>
                    {
                        if (!InternalEditorActionHelper.CanStartModalAction(
                                Lifecycle.IsClosed,
                                IsDisposed || Disposing,
                                IsModalActionBusy,
                                assetHost))
                        {
                            return false;
                        }

                        context = CaptureModalContext();
                        return true;
                    },
                    confirm: () => MessageBox.Show(this, description, label, MessageBoxButtons.OKCancel) == DialogResult.OK,
                    canApplyAfterConfirm: () => CanContinueModalAction(context),
                    apply: () => applyBake(context.ExpectedHost),
                    onError: ex =>
                    {
                        if (!Lifecycle.IsClosed && !IsDisposed)
                            MessageBox.Show(this, $"Unable to {errorAction}: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
            });
            if (button != null)
                button.MouseHover += (_, _) => toolTip.Show(description, button);
            if (menuItem != null)
                menuItem.MouseHover += (_, _) =>
                {
                    var target = ResolveToolTipTarget(button, menuItem, this);
                    if (target != null)
                        toolTip.Show(description, target);
                };
        }

        AddBakeTool("Bake Rotation", Resources.BakeRotationDescription, "bake rotation", host => AssetEditorActionCoordinator.ApplyHostBakeRotation(host));
        AddBakeTool("Bake Scale", Resources.BakeScaleDescription, "bake scale", host => AssetEditorActionCoordinator.ApplyHostBakeScale(host));
    }
}
