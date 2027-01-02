using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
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
            if (!AssetEditorToolHelper.CanStartJspInfoGeneration(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    IsModalActionBusy,
                    assetHost,
                    archiveEditor?.archive))
                return;

            EditorModalContext context = CaptureModalContext();
            Archive archive = context.ExpectedArchive;
            Action<Exception> showError = ex => ShowToolError($"Unable to generate JSPInfo: {ex.Message}");

            if (!AssetTransferPreparationService.TryPrepareJspInfoGeneration(
                    () => GetCurrentAsset<AssetJSP_INFO>(),
                    () => archive.Game,
                    () => archive.Platform,
                    () => archive.Assets,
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
                showError,
                expectedArchive: archive,
                modalContext: context);
        });
    }

    internal Task<AsyncProgressResult<JspInfoBuildResult>> RunGenerateJspInfoAsync(
        AssetJSP_INFO targetAsset,
        Func<IProgress<OperationProgress>, CancellationToken, Task<JspInfoBuildResult>> buildAsync,
        Action<Exception> onError,
        Archive expectedArchive = null,
        EditorModalContext? modalContext = null) =>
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
            onError: onError,
            expectedArchive: expectedArchive ?? modalContext?.ExpectedArchive ?? archiveEditor?.archive,
            modalContext: modalContext);

    private void SetupForCsn()
    {
        AddRow();
        AddTool("Export All", async (_, _) =>
        {
            await RunCutsceneExportAsync(
                () =>
                {
                    using var openFolder = new FolderBrowserDialog();
                    return ShowModalDialog(openFolder) == DialogResult.OK ? openFolder.SelectedPath : null;
                },
                (snapshot, targetFolder, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    AssetCSN.WriteExtractionSnapshot(snapshot, targetFolder, ct);
                    return Task.CompletedTask;
                },
                ex => ShowToolError($"Unable to export cutscene: {ex.Message}"));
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

        if (!AssetTransferPreparationService.TryPrepareCutsceneExport(
                () => GetCurrentAsset<AssetCSN>(),
                () => archiveEditor?.archive?.Platform,
                out var input,
                out var prepareError))
        {
            if (AssetEditorToolHelper.CanShowToolError(Lifecycle.IsClosed, IsDisposed, Disposing))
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
                if (AssetEditorToolHelper.CanShowToolError(Lifecycle.IsClosed, IsDisposed, Disposing))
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

            if (ShowModalDialog(openFile) != DialogResult.OK)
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
                ex => ShowToolError($"Unable to import OBJ: {ex.Message}"),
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

                    return ShowModalDialog(saveFile) == DialogResult.OK ? saveFile.FileName : null;
                },
                (snapshot, filePath, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    WireframeObjCodec.ExportToFile(snapshot, filePath, ct);
                    return Task.CompletedTask;
                },
                ex => ShowToolError($"Unable to export OBJ: {ex.Message}"));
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
            if (AssetEditorToolHelper.CanShowToolError(Lifecycle.IsClosed, IsDisposed, Disposing))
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
}
