using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors;

namespace IndustrialPark.AssetEditors;

public abstract partial class InternalEditor : OwnerFocusForm
{
    public static bool EnableAssetToolButtons = false;

    protected readonly EditorLifecycleHelper Lifecycle = new();
    protected readonly ArchiveEditor archiveEditor;
    protected AssetHost assetHost;
    protected Asset asset;
    private long assetGeneration;
    private InternalEditorAsyncGuardRunner asyncGuardRunner;

    public long AssetGeneration => Volatile.Read(ref assetGeneration);

    public bool IsDocked = false;
    public bool CanBeDocked => InternalEditorActionHelper.CanDockAssetEditor(assetHost);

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

    internal bool IsClosedOrDisposing =>
        InternalEditorActionHelper.IsClosedOrDisposing(Lifecycle?.IsClosed ?? false, IsDisposed, Disposing);

    protected internal virtual bool IsModalActionBusy => false;

    private InternalEditorAsyncGuardRunner GetAsyncGuardRunner() =>
        asyncGuardRunner ??= new InternalEditorAsyncGuardRunner(
            isClosed: () => Lifecycle?.IsClosed ?? false,
            isDisposedOrDisposing: () => IsDisposed || Disposing,
            isModalActionBusy: () => IsModalActionBusy,
            getAssetGeneration: () => AssetGeneration,
            getAssetHost: () => assetHost,
            getArchive: () => archiveEditor?.archive);

    protected internal EditorModalContext CaptureModalContext() =>
        GetAsyncGuardRunner().CaptureModalContext();

    protected internal bool CanContinueModalAction(
        EditorModalContext context,
        bool requireArchive = false,
        bool? isBusyOverride = null) =>
        GetAsyncGuardRunner().CanContinueModalAction(context, requireArchive, isBusyOverride);

    protected internal bool IsAssetCurrent(long capturedGeneration, AssetHost expectedHost) =>
        GetAsyncGuardRunner().IsAssetCurrent(capturedGeneration, expectedHost);

    protected internal DialogResult ShowModalDialog(CommonDialog dialog) =>
        ModalOwnerResolver.ShowDialog(dialog, this);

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
        EditorModalContext? modalContext = null) =>
        GetAsyncGuardRunner().RunAssetGuardedAsync(
            coordinator,
            title,
            work,
            cancellable,
            initialProgress,
            cancellationToken,
            onProgress,
            onSuccess,
            onError,
            onFinally,
            expectedArchive,
            modalContext);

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
        EditorModalContext? modalContext = null) =>
        GetAsyncGuardRunner().RunAssetGuardedAsync(
            coordinator,
            title,
            work,
            cancellable,
            initialProgress,
            cancellationToken,
            onProgress,
            onSuccess,
            onError,
            onFinally,
            expectedArchive,
            modalContext);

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
}
