using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Properties;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class InternalAssetEditor : InternalEditor
{
    private readonly AsyncOperationRunner operationRunner = new();
    private readonly AsyncProgressCoordinator progressCoordinator;

    public InternalAssetEditor(Asset asset, ArchiveEditor archive)
        : this(ResolveAssetHost(asset, archive), archive, progressDialogFactory: null)
    {
    }

    public InternalAssetEditor(AssetHost assetHost, ArchiveEditor archive)
        : this(assetHost, archive, progressDialogFactory: null)
    {
    }

    internal InternalAssetEditor(Asset asset, ArchiveEditor archive, IProgressDialogFactory progressDialogFactory)
        : this(ResolveAssetHost(asset, archive), archive, progressDialogFactory)
    {
    }

    internal InternalAssetEditor(AssetHost assetHost, ArchiveEditor archive, IProgressDialogFactory progressDialogFactory) : base(assetHost, archive)
    {
        InitializeComponent();
        progressCoordinator = Lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(this, operationRunner, dialogFactory: progressDialogFactory));
        Lifecycle.Track(operationRunner);

        SetAsset(assetHost);

        if (AssetEditorActionCoordinator.CanSetupCam(assetHost))
            SetupForCam();
        else if (asset is AssetCSN)
            SetupForCsn();
        else if (AssetEditorActionCoordinator.CanSetupAddSelected(assetHost))
            SetupForAddSelected();
        else if (AssetEditorActionCoordinator.CanSetupScrp(assetHost))
            SetupForScrp();
        else if (AssetEditorActionCoordinator.CanSetupWire(assetHost))
            SetupForWire();
        else if (AssetEditorActionCoordinator.CanSetupFog(assetHost))
            SetupForFog();
        else if (asset is AssetJSP_INFO)
            SetupForJSPInfo();

        if (AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(assetHost))
            SetupForCopyPasteTransformation();

        if (AssetEditorActionCoordinator.CanSetupBakeScaleRot(assetHost))
            SetupForBakeScaleRot();

        AddRow();

        AddTool("Find who targets me", (_, _) => Program.EditorManager.OpenWhoTargetsAssetEditors(GetAssetID()));
        AddTool("Open wiki page", (_, _) => OpenWikiPage());

        for (int i = 1; i < tableLayoutPanel1.RowCount; i++)
        {
            var rs = new RowStyle(SizeType.Absolute, RowSizes[i]);
            if (i < tableLayoutPanel1.RowStyles.Count)
                tableLayoutPanel1.RowStyles[i] = rs;
            else
                tableLayoutPanel1.RowStyles.Add(rs);
        }

        SelectFirstProperty(propertyGridAsset.SelectedGridItem);
    }

    protected override void OnAssetReplaced()
    {
        object editableTarget = (object)assetHost.EvilHopAsset ?? asset;
        if (propertyGridAsset is AssetReferencePropertyGrid refGrid)
        {
            refGrid.LinkContextProvider = new HostLinkContextProvider(assetHost);
            refGrid.PropertyChangeNotifier = CreatePropertyChangeNotifier(
                () => assetHost,
                () => Program.MainForm?.gizmoManager?.InvalidatePlacementCache(),
                () =>
                {
                    if (!IsDisposed && !Disposing && propertyGridAsset != null && !propertyGridAsset.IsDisposed && !propertyGridAsset.Disposing)
                        propertyGridAsset.Refresh();
                });
        }
        propertyGridAsset.SelectedObject = editableTarget != null ? DynamicTypeDescriptor.Create(editableTarget) : null;
        viewToolStripMenuItem.Visible = CanViewAssetHost(assetHost);
    }

    public override void RefreshPropertyGrid()
    {
        MarshalToUiThread(() =>
        {
            if (IsHandleCreated && propertyGridAsset != null && !propertyGridAsset.IsDisposed && !propertyGridAsset.Disposing)
                propertyGridAsset.Refresh();
        });
    }

    private void propertyGridAsset_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
    {
        if (asset != null)
            asset.InvokePropertyChanged(true);
        else
            assetHost.NotifyAssetChanged(true);

        Program.MainForm?.gizmoManager?.InvalidatePlacementCache();
    }

    internal static ILinkContextProvider CreateLinkContextProvider(AssetHost host) =>
        new HostLinkContextProvider(host);

    internal static IAssetPropertyChangeNotifier CreatePropertyChangeNotifier(
        Func<AssetHost> getHost,
        Action invalidatePlacementCache = null,
        Action refreshGrid = null) =>
        new SingleAssetPropertyChangeNotifier(getHost, invalidatePlacementCache, refreshGrid);

    private sealed class SingleAssetPropertyChangeNotifier(
        Func<AssetHost> getHost,
        Action invalidatePlacementCache,
        Action refreshGrid) : IAssetPropertyChangeNotifier
    {
        public void NotifyPropertyChanged()
        {
            var currentHost = getHost?.Invoke();
            if (currentHost?.LegacyAsset != null)
                currentHost.LegacyAsset.InvokePropertyChanged(true);
            else
                currentHost?.NotifyAssetChanged(true);

            invalidatePlacementCache?.Invoke();
            refreshGrid?.Invoke();
        }
    }

    private readonly List<int> RowSizes = new List<int>() { -1 };
    private const int ButtonSize = 28;

    private int AddRow()
    {
        if (!EnableAssetToolButtons)
            return -1;
        tableLayoutPanel1.RowCount += 1;
        RowSizes.Add(ButtonSize);
        return tableLayoutPanel1.RowCount - 1;
    }

    private (Button button, ToolStripMenuItem menuItem) AddTool(string text, EventHandler click, bool doubleSpan = false)
    {
        Button button = null;
        if (EnableAssetToolButtons)
        {
            button = new Button() { Dock = DockStyle.Fill, Text = text, AutoSize = true };
            button.Click += click;
            tableLayoutPanel1.Controls.Add(button);
            if (doubleSpan)
                tableLayoutPanel1.SetColumnSpan(button, 2);
        }

        var menuItem = new ToolStripMenuItem(text);
        menuItem.Click += click;
        this.toolsToolStripMenuItem.DropDownItems.Add(menuItem);

        return (button, menuItem);
    }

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
                    MessageBox.Show($"Unable to generate JSPInfo: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
        Action<List<Asset>> selectAssets)
    {
        if (host == null || archive == null || beginTransactionScope == null)
            return false;

        var newAssets = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimers(host, archive.Platform, archive.ContainsAsset);
        if (newAssets.Count == 0)
            return false;

        using (beginTransactionScope())
        {
            var layer = archive.GetOrCreateLayerOfType(LayerType.Default);
            archive.AddMultipleAssets(newAssets, layer, false);
        }

        selectAssets?.Invoke(newAssets);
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
                Program.ArchiveManager != null ? assets => Program.ArchiveManager.SetSelectedAssets(assets) : null);
        }, true);
    }

    private void SetupForCsn()
    {
        AddRow();
        AddTool("Export All", async (_, _) =>
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            using var openFolder = new FolderBrowserDialog();
            if (openFolder.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed)
                return;

            var currentAsset = GetCurrentAsset<AssetCSN>();
            string assetName = currentAsset.assetName;
            string targetFolder = openFolder.SelectedPath;
            var endianness = archiveEditor.archive.Platform.Endianness();

            CutsceneExtractionSnapshot snapshot;
            try
            {
                snapshot = currentAsset.CaptureExtractionSnapshot(endianness);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to export cutscene: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            await RunAssetGuardedAsync(
                progressCoordinator,
                "Exporting Cutscene",
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    AssetCSN.WriteExtractionSnapshot(snapshot, targetFolder, ct);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                onError: ex => MessageBox.Show($"Unable to export cutscene: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }, true);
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
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            using OpenFileDialog openFile = new OpenFileDialog
            {
                Filter = "OBJ Files|*.obj|All files|*.*",
            };

            if (openFile.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed)
                return;

            var currentHost = assetHost;
            string filePath = openFile.FileName;

            await RunWireframeImportAsync(
                currentHost,
                Path.GetFileName(filePath),
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult(ParseWireframeObj(filePath));
                },
                ex => MessageBox.Show($"Unable to import OBJ: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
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
                ex => MessageBox.Show($"Unable to export OBJ: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        });
    }

    internal Task<AsyncProgressResult<ParsedWireframeObj>> RunWireframeImportAsync(
        AssetHost targetHost,
        string displayName,
        Func<IProgress<OperationProgress>, CancellationToken, Task<ParsedWireframeObj>> parseAsync,
        Action<Exception> onError) =>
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
            onError: onError);

    internal async Task<AsyncProgressResult<bool>> RunWireframeExportAsync(
        Func<string, string> selectOutputPath,
        Func<WireframeExportSnapshot, string, CancellationToken, Task> exportAsync,
        Action<Exception> onError)
    {
        if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: null);

        string initialFileName = assetHost.AssetName;
        string filePath = selectOutputPath(initialFileName);
        if (string.IsNullOrEmpty(filePath))
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: null);

        if (Lifecycle.IsClosed || IsDisposed)
            return new AsyncProgressResult<bool>(Executed: false, Canceled: false, Value: false, Error: null);

        var currentHost = assetHost;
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
            onError: onError);
    }

    private void SetupForCopyPasteTransformation()
    {
        AddRow();

        AddTool("Copy Transformation", (_, _) =>
        {
            if (AssetEditorActionCoordinator.GetHostTransformation(assetHost) is AssetTransformation transformation)
            {
                try
                {
                    Clipboard.SetText(JsonConvert.SerializeObject(transformation));
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Unable to copy transformation to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        });

        AddTool("Paste Transformation", (_, _) =>
        {
            AssetTransformation transformation;
            try
            {
                transformation = JsonConvert.DeserializeObject<AssetTransformation>(Clipboard.GetText()) ?? throw new Exception("no transformation found");
            }
            catch (Exception ex)
            {
                MessageBox.Show(AssetEditorActionCoordinator.FormatPasteTransformationError(ex.Message));
                return;
            }
            AssetEditorActionCoordinator.SetHostTransformation(assetHost, transformation);
        });
    }

    internal static IWin32Window ResolveToolTipTarget(Button button, ToolStripMenuItem menuItem, IWin32Window fallbackWindow) =>
        (IWin32Window)button ?? menuItem?.GetCurrentParent() ?? menuItem?.Owner ?? fallbackWindow;

    private void SetupForBakeScaleRot()
    {
        AddRow();

        components ??= new System.ComponentModel.Container();
        var toolTip = new ToolTip(components);
        (var button, var menuItem) = AddTool("Bake Rotation", (_, _) =>
        {
            TryRunConfirmedAction(
                canStart: () => !Lifecycle.IsClosed && !IsDisposed && !progressCoordinator.IsRunning && assetHost != null,
                confirm: () => MessageBox.Show(Resources.BakeRotationDescription, "Bake Rotation", MessageBoxButtons.OKCancel) == DialogResult.OK,
                canApplyAfterConfirm: () => !Lifecycle.IsClosed && !IsDisposed && assetHost != null,
                apply: () => AssetEditorActionCoordinator.ApplyHostBakeRotation(assetHost),
                onError: ex =>
                {
                    if (!Lifecycle.IsClosed && !IsDisposed)
                        MessageBox.Show($"Unable to bake rotation: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
        });
        var bakeRotationButton = button;
        var bakeRotationMenuItem = menuItem;
        if (bakeRotationButton != null)
            bakeRotationButton.MouseHover += (_, _) => toolTip.Show(Resources.BakeRotationDescription, bakeRotationButton);
        if (bakeRotationMenuItem != null)
            bakeRotationMenuItem.MouseHover += (_, _) =>
            {
                var target = ResolveToolTipTarget(bakeRotationButton, bakeRotationMenuItem, this);
                if (target != null)
                    toolTip.Show(Resources.BakeRotationDescription, target);
            };

        (button, menuItem) = AddTool("Bake Scale", (_, _) =>
        {
            TryRunConfirmedAction(
                canStart: () => !Lifecycle.IsClosed && !IsDisposed && !progressCoordinator.IsRunning && assetHost != null,
                confirm: () => MessageBox.Show(Resources.BakeScaleDescription, "Bake Scale", MessageBoxButtons.OKCancel) == DialogResult.OK,
                canApplyAfterConfirm: () => !Lifecycle.IsClosed && !IsDisposed && assetHost != null,
                apply: () => AssetEditorActionCoordinator.ApplyHostBakeScale(assetHost),
                onError: ex =>
                {
                    if (!Lifecycle.IsClosed && !IsDisposed)
                        MessageBox.Show($"Unable to bake scale: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
        });
        var bakeScaleButton = button;
        var bakeScaleMenuItem = menuItem;
        if (bakeScaleButton != null)
            bakeScaleButton.MouseHover += (_, _) => toolTip.Show(Resources.BakeScaleDescription, bakeScaleButton);
        if (bakeScaleMenuItem != null)
            bakeScaleMenuItem.MouseHover += (_, _) =>
            {
                var target = ResolveToolTipTarget(bakeScaleButton, bakeScaleMenuItem, this);
                if (target != null)
                    toolTip.Show(Resources.BakeScaleDescription, target);
            };
    }

    private T GetCurrentAsset<T>() where T : Asset => (T)asset;
}
