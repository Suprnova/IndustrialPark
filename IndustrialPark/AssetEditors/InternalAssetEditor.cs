using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Windows.Forms;
using IndustrialPark.ArchiveEditors;

namespace IndustrialPark.AssetEditors;

public partial class InternalAssetEditor : InternalEditor
{
    private readonly AsyncOperationRunner operationRunner = new();
    private readonly AsyncProgressCoordinator progressCoordinator;

    protected internal override bool IsModalActionBusy => progressCoordinator?.IsRunning ?? false;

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

        if (AssetEditorCapabilityResolver.CanSetupCam(assetHost))
            SetupForCam();
        else if (asset is AssetCSN)
            SetupForCsn();
        else if (AssetEditorCapabilityResolver.CanSetupAddSelected(assetHost))
            SetupForAddSelected();
        else if (AssetEditorCapabilityResolver.CanSetupScrp(assetHost))
            SetupForScrp();
        else if (AssetEditorCapabilityResolver.CanSetupWire(assetHost))
            SetupForWire();
        else if (AssetEditorCapabilityResolver.CanSetupFog(assetHost))
            SetupForFog();
        else if (asset is AssetJSP_INFO)
            SetupForJSPInfo();

        if (AssetEditorCapabilityResolver.CanSetupCopyPasteTransformation(assetHost))
            SetupForCopyPasteTransformation();

        if (AssetEditorCapabilityResolver.CanSetupBakeScaleRot(assetHost))
            SetupForBakeScaleRot();

        AddRow();

        AddTool("Find who targets me", (_, _) => Program.EditorManager?.OpenWhoTargetsAssetEditors(GetAssetID()));
        AddTool("Open wiki page", (_, _) => OpenWikiPage());

        for (int i = 1; i < tableLayoutPanel1.RowCount; i++)
        {
            var rs = new RowStyle(SizeType.Absolute, RowSizes[i]);
            if (i < tableLayoutPanel1.RowStyles.Count)
                tableLayoutPanel1.RowStyles[i] = rs;
            else
                tableLayoutPanel1.RowStyles.Add(rs);
        }

        PropertyGridNavigationHelper.SelectFirstProperty(propertyGridAsset.SelectedGridItem);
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
        propertyGridAsset.SelectedObject = editableTarget != null ? DynamicTypeDescriptor.Create(editableTarget, assetHost.FormatProfile) : null;
        viewToolStripMenuItem.Visible = InternalEditorActionHelper.CanViewAssetHost(assetHost);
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

    private T GetCurrentAsset<T>() where T : Asset => (T)asset;
}
