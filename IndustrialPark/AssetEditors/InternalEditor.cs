using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Gizmos;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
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
    public bool CanBeDocked => CanDockAssetEditor(assetHost);
    public static bool CanDockAssetEditor(Asset asset) => asset is not (AssetSound or AssetRenderWareModel);
    public static bool CanDockAssetEditor(AssetHost host)
    {
        if (host == null)
            return false;

        if (host.LegacyAsset != null)
            return CanDockAssetEditor(host.LegacyAsset);

        return host.AssetType switch
        {
            AssetType.Sound or AssetType.StreamingSound or AssetType.Model or AssetType.BSP => false,
            AssetType.JSP => host.AssetKind.IsJspInfo,
            _ => true,
        };
    }

    internal static bool CanViewAssetHost(AssetHost host)
    {
        if (host == null)
            return false;

        if (host.LegacyAsset != null)
            return host.LegacyAsset is IPositionableAsset && host.LegacyAsset is not AssetSFX { PlayIn3D: false };

        if (host.EvilHopAsset is EvilHop.Assets.SoundFXAsset { Positional: false })
            return false;

        return DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host)?.IsPositionable == true;
    }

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
        Archive expectedArchive = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(work);

        long capturedGeneration = AssetGeneration;
        AssetHost expectedHost = assetHost;
        bool IsStillCurrent() =>
            IsAssetCurrent(capturedGeneration, expectedHost) &&
            (expectedArchive == null || IsForArchive(expectedArchive));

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
                ? () =>
                {
                    if (IsStillCurrent())
                        onSuccess();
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
        Archive expectedArchive = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(work);

        long capturedGeneration = AssetGeneration;
        AssetHost expectedHost = assetHost;
        bool IsStillCurrent() =>
            IsAssetCurrent(capturedGeneration, expectedHost) &&
            (expectedArchive == null || IsForArchive(expectedArchive));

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
    private const int WM_MOVING = 0x0216;
    private const int WM_EXITSIZEMOVE = 0x0232;
    private bool isInDockingZone;
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        if (IsDocked || this.Owner is not MainForm mainForm)
            return;

        if (m.Msg == WM_MOVING)
        {
            isInDockingZone = mainForm.IsPointerInDockingZone();
        }
        else if (m.Msg == WM_EXITSIZEMOVE)
        {
            if (isInDockingZone)
            {
                isInDockingZone = false;
                FormDropped?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public static string[] GetPropertyPath(GridItem item)
    {
        var path = new List<string>();
        while (item != null)
        {
            if (item.GridItemType == GridItemType.Property)
                path.Add(item.PropertyDescriptor.Name);
            item = item.Parent;
        }
        path.Reverse();
        return path.ToArray();
    }

    public static void SelectFirstProperty(GridItem gridItem)
    {
        if (gridItem == null)
            return;

        var root = gridItem;
        while (root.Parent != null)
            root = root.Parent;
        FindFirstPropertyRecursive(root)?.Select();
    }

    public static GridItem FindFirstPropertyRecursive(GridItem item)
    {
        if (item?.GridItems == null)
            return null;

        foreach (GridItem child in item.GridItems)
        {
            if (child.GridItemType == GridItemType.Property)
                return child;
            if (child.GridItemType == GridItemType.Category && child.GridItems.Count > 0)
            {
                var nested = FindFirstPropertyRecursive(child);
                if (nested != null)
                    return nested;
            }
        }
        return null;
    }

    internal static bool TryRunConfirmedAction(
        Func<bool> canStart,
        Func<bool> confirm,
        Func<bool> canApplyAfterConfirm,
        Action apply,
        Action<Exception> onError = null)
    {
        if (canStart?.Invoke() != true)
            return false;

        if (confirm?.Invoke() != true)
            return false;

        if (canApplyAfterConfirm?.Invoke() != true)
            return false;

        try
        {
            apply?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
            return false;
        }
    }

    internal static bool TryOpenWikiUrl(
        string url,
        Action<System.Diagnostics.ProcessStartInfo> startProcess,
        Action<Exception> onError = null)
    {
        if (string.IsNullOrWhiteSpace(url) || startProcess == null)
            return false;

        try
        {
            startProcess(new System.Diagnostics.ProcessStartInfo() { FileName = url, UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
            return false;
        }
    }

    public void OpenWikiPage()
    {
        if (assetHost == null)
            return;

        // todo: add more options of wiki pages
        var code = assetHost.AssetType.GetCode();
        if (assetHost.AssetType == AssetType.Dynamic)
        {
            var typeString = asset?.TypeString ?? assetHost.AssetKind.DynamicKind?.ToString();
            if (!string.IsNullOrEmpty(typeString))
                code += $"/{typeString}";
        }

        string url = AboutBox.WikiLink + code;
        TryOpenWikiUrl(
            url,
            startInfo =>
            {
                using var _ = System.Diagnostics.Process.Start(startInfo);
            },
            ex =>
            {
                if (!Lifecycle.IsClosed && !IsDisposed)
                    MessageBox.Show($"Unable to open wiki page '{url}': {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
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

    internal static bool TryEditHeader(AssetHost host, Func<AssetHost, AssetHost> editHeader, Action<AssetHost> openEditor)
    {
        if (host == null || editHeader == null)
            return false;

        if (editHeader(host) is AssetHost newHost)
        {
            openEditor?.Invoke(newHost);
            return true;
        }

        return false;
    }

    internal static bool TryViewHost(AssetHost host, SharpCamera camera, AssetRenderer assetRenderer = null)
    {
        if (!CanViewAssetHost(host) || camera == null)
            return false;

        camera.ShowAssetOnViewport(host, assetRenderer);
        return true;
    }

    internal static string SerializeHostForClipboard(AssetHost host, Archive archive)
    {
        if (host == null || archive == null)
            return null;

        var clipboard = AssetService.AssetHostsToClipboard([host], archive.Platform, archive.GetSoundData);
        return JsonConvert.SerializeObject(clipboard, Formatting.None);
    }

    internal static string SerializeHostHierarchyForClipboard(AssetHost host, Archive archive, IArchiveWorkspaceHost workspace = null)
    {
        if (host == null || archive == null)
            return null;

        List<AssetHost> hosts = [.. AssetService.GetAssetHostsAndHierarchy([host], workspace)];
        var clipboard = AssetService.AssetHostsToClipboard(hosts, archive.Platform, archive.GetSoundData);
        return JsonConvert.SerializeObject(clipboard, Formatting.None);
    }

    protected void editHeaderToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryEditHeader(
            assetHost,
            host => archiveEditor?.EditHeader(host),
            newHost => Program.EditorManager?.OpenAssetEditor(newHost, MousePosition));
    }

    protected void viewToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryViewHost(assetHost, Program.Renderer?.Camera, Program.Renderer?.Assets);
    }

    protected void copyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (assetHost == null || archiveEditor?.archive == null)
            return;
        try
        {
            var json = SerializeHostForClipboard(assetHost, archiveEditor.archive);
            if (json != null)
                Clipboard.SetText(json);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Unable to copy asset to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    protected void copyHierarchyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (assetHost == null || archiveEditor?.archive == null)
            return;
        try
        {
            var json = SerializeHostHierarchyForClipboard(assetHost, archiveEditor.archive);
            if (json != null)
                Clipboard.SetText(json);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Unable to copy asset hierarchy to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    protected void removeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryRunConfirmedAction(
            canStart: () => !Lifecycle.IsClosed && !IsDisposed && assetHost != null && archiveEditor != null,
            confirm: () => MessageBox.Show(
                $"Are you sure you want to delete asset [{assetHost.AssetID:X8}] {assetHost.AssetName} ({AssetTypeContainer.AssetTypeToString(assetHost.AssetType)})?",
                "Confirm asset removal",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes,
            canApplyAfterConfirm: () => !Lifecycle.IsClosed && !IsDisposed && assetHost != null && archiveEditor != null,
            apply: () =>
            {
                using (archiveEditor.BeginTransactionScope())
                {
                    archiveEditor.RemoveAssets([assetHost.AssetID]);
                }
            },
            onError: ex =>
            {
                if (!Lifecycle.IsClosed && !IsDisposed)
                    MessageBox.Show($"Unable to remove asset: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            });
    }
}