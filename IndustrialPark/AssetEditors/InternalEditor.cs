using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public abstract class InternalEditor : OwnerFocusForm
{
    public static bool EnableAssetToolButtons = false;

    protected readonly EditorLifecycleHelper Lifecycle = new();
    protected readonly ArchiveEditor archiveEditor;
    protected AssetHost assetHost;
    protected Asset asset;
    private long assetGeneration;

    public long AssetGeneration => Volatile.Read(ref assetGeneration);

    public bool IsDocked = false;
    public bool CanBeDocked => InternalEditorActionHelper.CanDockAssetEditor(assetHost);
    public static bool CanDockAssetEditor(Asset asset) => InternalEditorActionHelper.CanDockAssetEditor(asset);
    public static bool CanDockAssetEditor(AssetHost host) => InternalEditorActionHelper.CanDockAssetEditor(host);
    internal static bool CanViewAssetHost(AssetHost host) => InternalEditorActionHelper.CanViewAssetHost(host);

    public InternalEditor(AssetHost assetHost, ArchiveEditor archiveEditor)
    {
        this.assetHost = assetHost ?? throw new ArgumentNullException(nameof(assetHost));
        this.asset = assetHost.LegacyAsset;
        this.archiveEditor = archiveEditor;

        SubscribeAssetChanged();
    }

    public InternalEditor(Asset asset, ArchiveEditor archiveEditor)
        : this(ResolveAssetHost(asset, archiveEditor), archiveEditor)
    {
    }

    protected static AssetHost ResolveAssetHost(Asset asset, ArchiveEditor archiveEditor)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (archiveEditor?.archive != null &&
            archiveEditor.archive.TryGetHost(asset.assetID, out var existingHost) &&
            ReferenceEquals(existingHost.LegacyAsset, asset))
        {
            return existingHost;
        }

        return AssetHost.FromLegacy(asset, archiveEditor?.archive?.Platform ?? Platform.GameCube, asset.alignment);
    }

    public AssetHost GetAssetHost() => assetHost;
    public Asset GetAsset() => asset;
    public uint GetAssetID() => assetHost.AssetID;
    public bool IsForArchive(Archive archive) => ReferenceEquals(archiveEditor?.archive, archive);

    protected internal virtual bool IsModalActionBusy => false;

    protected internal EditorModalContext CaptureModalContext() =>
        new(AssetGeneration, assetHost, archiveEditor?.archive);

    protected internal bool CanContinueModalAction(
        EditorModalContext context,
        bool requireArchive = false,
        bool? isBusyOverride = null) =>
        InternalEditorActionHelper.CanContinueModalAction(
            context,
            Lifecycle.IsClosed,
            IsDisposed || Disposing,
            isBusyOverride ?? IsModalActionBusy,
            AssetGeneration,
            assetHost,
            archiveEditor?.archive,
            requireArchive);

    protected internal bool IsAssetCurrent(long capturedGeneration, AssetHost expectedHost) =>
        !Lifecycle.IsClosed &&
        !IsDisposed &&
        !Disposing &&
        AssetGeneration == capturedGeneration &&
        ReferenceEquals(assetHost, expectedHost);

    protected internal Task<AsyncProgressResult<bool>> RunAssetGuardedAsync(
        AsyncProgressCoordinator coordinator,
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default,
        Action<OperationProgress> onProgress = null,
        Action onSuccess = null,
        Action<Exception> onError = null,
        Action onFinally = null,
        Archive expectedArchive = null,
        EditorModalContext? modalContext = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(work);

        return RunAssetGuardedAsync<bool>(
            coordinator,
            title,
            async (progress, ct) =>
            {
                await work(progress, ct).ConfigureAwait(false);
                return true;
            },
            cancellable: cancellable,
            initialProgress: initialProgress,
            cancellationToken: cancellationToken,
            onProgress: onProgress,
            onSuccess: onSuccess != null ? _ => onSuccess() : null,
            onError: onError,
            onFinally: onFinally,
            expectedArchive: expectedArchive,
            modalContext: modalContext);
    }

    protected internal Task<AsyncProgressResult<T>> RunAssetGuardedAsync<T>(
        AsyncProgressCoordinator coordinator,
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task<T>> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default,
        Action<OperationProgress> onProgress = null,
        Action<T> onSuccess = null,
        Action<Exception> onError = null,
        Action onFinally = null,
        Archive expectedArchive = null,
        EditorModalContext? modalContext = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(work);

        long capturedGeneration = modalContext?.Generation ?? AssetGeneration;
        AssetHost expectedHost = modalContext.HasValue ? modalContext.Value.ExpectedHost : assetHost;
        Archive resolvedExpectedArchive = expectedArchive ?? modalContext?.ExpectedArchive;
        bool IsStillCurrent() =>
            IsAssetCurrent(capturedGeneration, expectedHost) &&
            (resolvedExpectedArchive == null || IsForArchive(resolvedExpectedArchive));

        if (modalContext.HasValue && !IsStillCurrent())
            return Task.FromResult(new AsyncProgressResult<T>(Executed: false, Canceled: false, Value: default, Error: null));

        return coordinator.RunAsync(
            title,
            work,
            cancellable: cancellable,
            initialProgress: initialProgress,
            cancellationToken: cancellationToken,
            onProgress: onProgress != null
                ? report =>
                {
                    if (IsStillCurrent())
                        onProgress(report);
                }
                : null,
            onSuccess: onSuccess != null
                ? result =>
                {
                    if (IsStillCurrent())
                        onSuccess(result);
                }
                : null,
            onError: onError != null
                ? ex =>
                {
                    if (IsStillCurrent())
                        onError(ex);
                }
                : null,
            onFinally: onFinally != null
                ? () =>
                {
                    if (!Lifecycle.IsClosed && !IsDisposed && !Disposing)
                        onFinally();
                }
                : null);
    }

    public virtual void SetAsset(AssetHost newHost)
    {
        ArgumentNullException.ThrowIfNull(newHost);
        if (assetHost.AssetID != newHost.AssetID || assetHost.AssetType != newHost.AssetType)
            throw new ArgumentException("Cannot change the asset identity or type of an InternalEditor.");

        Interlocked.Increment(ref assetGeneration);
        Lifecycle.CancelActiveOperations();
        UnsubscribeAssetChanged();
        assetHost = newHost;
        asset = newHost.LegacyAsset;
        SubscribeAssetChanged();
        Text = newHost.AssetName;
        OnAssetReplaced();
        if (IsHandleCreated)
            RefreshPropertyGrid();
    }

    public virtual void SetAsset(Asset newAsset)
    {
        SetAsset(ResolveAssetHost(newAsset, archiveEditor));
    }

    private void SubscribeAssetChanged()
    {
        if (asset != null)
            asset.PropertyChanged += RefreshPropertyGridDelegate;
        else if (assetHost != null)
            assetHost.AssetPropertyChanged += RefreshPropertyGridDelegate;
    }

    private void UnsubscribeAssetChanged()
    {
        if (asset != null)
            asset.PropertyChanged -= RefreshPropertyGridDelegate;
        else if (assetHost != null)
            assetHost.AssetPropertyChanged -= RefreshPropertyGridDelegate;
    }

    protected virtual void OnAssetReplaced()
    {
    }

    public virtual void RefreshPropertyGrid()
    {
    }

    protected void MarshalToUiThread(Action action) => UiThreadMarshaler.Post(this, action);

    protected void RefreshPropertyGridDelegate(bool propertyChanged) => RefreshPropertyGrid();

    internal virtual void ForceClose()
    {
        if (IsDisposed || Disposing)
            return;

        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel)
        {
            UnsubscribeAssetChanged();
            FormDropped = null;
        }
        Lifecycle.CompleteClose(e.Cancel);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UnsubscribeAssetChanged();
            FormDropped = null;
            Lifecycle.CompleteClose(cancelled: false);
        }
        base.Dispose(disposing);
    }

    public event EventHandler FormDropped;
    internal const int WM_MOVING = 0x0216;
    internal const int WM_EXITSIZEMOVE = 0x0232;
    private bool isInDockingZone;

    internal static bool ProcessDockingWindowMessage(
        int msg,
        bool isDocked,
        bool isMainFormLive,
        ref bool isInDockingZone,
        Func<bool> queryPointerInDockingZone,
        Action onFormDropped)
    {
        if (isDocked || !isMainFormLive)
        {
            isInDockingZone = false;
            return false;
        }

        if (msg == WM_MOVING)
        {
            isInDockingZone = queryPointerInDockingZone();
            return true;
        }

        if (msg == WM_EXITSIZEMOVE)
        {
            if (isInDockingZone)
            {
                isInDockingZone = false;
                onFormDropped?.Invoke();
                return true;
            }
        }

        return false;
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        MainForm mainForm = this.Owner as MainForm;
        ProcessDockingWindowMessage(
            m.Msg,
            IsDocked,
            LiveFormGuard.IsLive(mainForm),
            ref isInDockingZone,
            () => mainForm.IsPointerInDockingZone(),
            () => FormDropped?.Invoke(this, EventArgs.Empty));
    }

    public static string[] GetPropertyPath(GridItem item) =>
        PropertyGridNavigationHelper.GetPropertyPath(item);

    public static void SelectFirstProperty(GridItem gridItem) =>
        PropertyGridNavigationHelper.SelectFirstProperty(gridItem);

    public static GridItem FindFirstPropertyRecursive(GridItem item) =>
        PropertyGridNavigationHelper.FindFirstPropertyRecursive(item);

    internal static bool TryRunConfirmedAction(
        Func<bool> canStart,
        Func<bool> confirm,
        Func<bool> canApplyAfterConfirm,
        Action apply,
        Action<Exception> onError = null) =>
        InternalEditorActionHelper.TryRunConfirmedAction(canStart, confirm, canApplyAfterConfirm, apply, onError);

    internal static bool TryOpenWikiUrl(
        string url,
        Action<System.Diagnostics.ProcessStartInfo> startProcess,
        Action<Exception> onError = null) =>
        InternalEditorActionHelper.TryOpenWikiUrl(url, startProcess, onError);

    public void OpenWikiPage()
    {
        string url = InternalEditorActionHelper.BuildWikiUrl(assetHost, asset);
        if (string.IsNullOrWhiteSpace(url))
            return;

        InternalEditorActionHelper.TryOpenWikiUrl(
            url,
            startInfo =>
            {
                using var _ = System.Diagnostics.Process.Start(startInfo);
            },
            ex =>
            {
                if (!Lifecycle.IsClosed && !IsDisposed)
                    MessageBox.Show(this, $"Unable to open wiki page '{url}': {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            });
    }

    protected void buttonFindCallers_Click(object sender, EventArgs e)
    {
        Program.EditorManager?.OpenWhoTargetsAssetEditors(GetAssetID());
    }

    protected void buttonHelp_Click(object sender, EventArgs e)
    {
        OpenWikiPage();
    }

    internal static bool TryEditHeader(
        AssetHost host,
        Func<AssetHost, AssetHost> editHeader,
        Action<AssetHost> openEditor,
        Func<bool> canStart = null,
        Func<bool> canOpenEditor = null) =>
        InternalEditorActionHelper.TryEditHeader(host, editHeader, openEditor, canStart, canOpenEditor);

    private bool IsClosedOrDisposing => (Lifecycle?.IsClosed ?? false) || IsDisposed || Disposing;

    protected internal bool TryEditHeaderWithModalGuard(
        Func<AssetHost, AssetHost> editHeader,
        Action<AssetHost> openEditor)
    {
        if (Lifecycle == null ||
            !InternalEditorActionHelper.CanStartModalAction(
                Lifecycle.IsClosed,
                IsDisposed || Disposing,
                IsModalActionBusy,
                assetHost) ||
            archiveEditor == null)
        {
            return false;
        }

        EditorModalContext context = CaptureModalContext();
        return TryEditHeader(
            context.ExpectedHost,
            editHeader,
            openEditor,
            canOpenEditor: () => InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
                context,
                IsModalActionBusy,
                archiveEditor.IsDisposed || archiveEditor.Disposing,
                archiveEditor.IsBusyOrClosing,
                AssetGeneration,
                assetHost,
                archiveEditor.archive,
                requireArchive: context.ExpectedArchive != null));
    }

    protected internal bool TryCopyToClipboardWithGuard(
        Func<AssetHost, Archive, string> serialize,
        Action<string> setClipboardText,
        Action<Exception> onError)
    {
        if (IsClosedOrDisposing || assetHost == null || archiveEditor?.archive == null || serialize == null)
            return false;

        try
        {
            var json = serialize(assetHost, archiveEditor.archive);
            if (json == null || IsClosedOrDisposing)
                return false;

            setClipboardText?.Invoke(json);
            return true;
        }
        catch (Exception ex)
        {
            if (!IsClosedOrDisposing)
                onError?.Invoke(ex);
            return false;
        }
    }

    internal static bool TryViewHost(AssetHost host, SharpCamera camera, AssetRenderer assetRenderer = null) =>
        InternalEditorActionHelper.TryViewHost(host, camera, assetRenderer);

    internal static string SerializeHostForClipboard(AssetHost host, Archive archive) =>
        InternalEditorActionHelper.SerializeHostForClipboard(host, archive);

    internal static string SerializeHostHierarchyForClipboard(AssetHost host, Archive archive, IArchiveWorkspaceHost workspace = null) =>
        InternalEditorActionHelper.SerializeHostHierarchyForClipboard(host, archive, workspace);

    protected void editHeaderToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryEditHeaderWithModalGuard(
            host => archiveEditor?.EditHeader(host),
            newHost => Program.EditorManager?.OpenAssetEditor(newHost, MousePosition));
    }

    protected void viewToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryViewHost(assetHost, Program.Renderer?.Camera, Program.Renderer?.Assets);
    }

    protected void copyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryCopyToClipboardWithGuard(
            SerializeHostForClipboard,
            Clipboard.SetText,
            ex => MessageBox.Show(this, $"Unable to copy asset to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    protected void copyHierarchyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryCopyToClipboardWithGuard(
            (host, archive) => SerializeHostHierarchyForClipboard(host, archive),
            Clipboard.SetText,
            ex => MessageBox.Show(this, $"Unable to copy asset hierarchy to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    protected void removeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        EditorModalContext context = default;
        TryRunConfirmedAction(
            canStart: () =>
            {
                if (!InternalEditorActionHelper.CanStartModalAction(
                        Lifecycle.IsClosed,
                        IsDisposed || Disposing,
                        IsModalActionBusy,
                        assetHost) ||
                    archiveEditor == null)
                {
                    return false;
                }

                context = CaptureModalContext();
                return true;
            },
            confirm: () => MessageBox.Show(
                this,
                $"Are you sure you want to delete asset [{context.ExpectedHost.AssetID:X8}] {context.ExpectedHost.AssetName} ({AssetTypeContainer.AssetTypeToString(context.ExpectedHost.AssetType)})?",
                "Confirm asset removal",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes,
            canApplyAfterConfirm: () =>
                CanContinueModalAction(context, requireArchive: context.ExpectedArchive != null) &&
                !IsModalActionBusy &&
                archiveEditor != null,
            apply: () =>
            {
                using (archiveEditor.BeginTransactionScope())
                {
                    archiveEditor.RemoveAssets([context.ExpectedHost.AssetID]);
                }
            },
            onError: ex =>
            {
                if (!Lifecycle.IsClosed && !IsDisposed)
                    MessageBox.Show(this, $"Unable to remove asset: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            });
    }
}