using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors;

namespace IndustrialPark.AssetEditors;

public partial class InternalMultiAssetEditor : OwnerFocusForm
{
    public InternalMultiAssetEditor(Asset[] assets)
        : this((assets ?? throw new ArgumentNullException(nameof(assets)))
            .Select(a => AssetHost.FromLegacy(a, Platform.GameCube, a.alignment))
            .ToArray(),
            ownerArchives: null)
    {
    }

    public InternalMultiAssetEditor(AssetHost[] assetHosts)
        : this(assetHosts, ownerArchives: null)
    {
    }

    public InternalMultiAssetEditor(AssetHost[] assetHosts, Archive ownerArchive)
        : this(
            assetHosts,
            MultiAssetEditorSession.ResolveOwnerArchives(assetHosts, ownerArchive, resolveArchive: null))
    {
    }

    public InternalMultiAssetEditor(AssetHost[] assetHosts, Archive[] ownerArchives)
    {
        InitializeComponent();

        var hosts = assetHosts ?? throw new ArgumentNullException(nameof(assetHosts));
        var resolvedArchives = ownerArchives ?? MultiAssetEditorSession.ResolveOwnerArchives(
            hosts,
            explicitArchive: null,
            host => Program.ArchiveManager?.ArchiveEditorContainingAsset(host)?.archive);

        session = new MultiAssetEditorSession(hosts, resolvedArchives, RefreshPropertyGrid);

        if (propertyGridAsset is AssetReferencePropertyGrid refGrid)
        {
            refGrid.LinkContextProvider = CreateLinkContextProvider(session.AssetHosts);
            refGrid.PropertyChangeNotifier = CreatePropertyChangeNotifierForGrid();
        }

        propertyGridAsset.SelectedObjects = CreateDescriptors(session.AssetHosts);

        // Using PropertyGrid with multiple objects is broken with "Categorized" sorting after switching to .NET 10
        propertyGridAsset.PropertySort = PropertySort.CategorizedAlphabetical;

        labelAssetName.Text = FormatTitleLabel(session.AssetHosts);

        PropertyGridNavigationHelper.SelectFirstProperty(propertyGridAsset.SelectedGridItem);
    }

    internal static ILinkContextProvider CreateLinkContextProvider(AssetHost[] assetHosts) =>
        new HostLinkContextProvider(assetHosts);

    internal static bool ReplaceMatchingHosts(AssetHost[] hosts, AssetHost newHost)
    {
        if (hosts == null || newHost == null)
            return false;

        bool replaced = false;
        for (int i = 0; i < hosts.Length; i++)
        {
            if (hosts[i] != null && hosts[i].AssetID == newHost.AssetID && hosts[i].AssetType == newHost.AssetType)
            {
                hosts[i] = newHost;
                replaced = true;
            }
        }

        return replaced;
    }

    internal static bool ReplaceMatchingHosts(
        AssetHost[] hosts,
        Archive[] ownerArchives,
        Archive targetArchive,
        AssetHost newHost) =>
        MultiAssetEditorSession.ReplaceMatchingHosts(hosts, ownerArchives, targetArchive, newHost);

    internal static object[] CreateDescriptors(AssetHost[] hosts) =>
        (hosts ?? Array.Empty<AssetHost>())
            .Select(h => DynamicTypeDescriptor.Create((object)h.EvilHopAsset ?? h.LegacyAsset, h.FormatProfile))
            .ToArray();

    internal static string FormatTitleLabel(AssetHost[] hosts) =>
        string.Join(" | ", (hosts ?? Array.Empty<AssetHost>()).Select(h => h.AssetName));

    private readonly MultiAssetEditorSession session;
    public AssetHost[] AssetHosts => session.AssetHosts;
    public uint[] AssetIDs => session.AssetHosts.Where(a => a != null).Select(a => a.AssetID).ToArray();

    public bool ContainsAsset(Asset asset) => session.ContainsAsset(asset);
    public bool ContainsHost(AssetHost host) => session.ContainsHost(host);

    public bool TryRebindAsset(AssetHost newHost) =>
        TryRebindAsset(
            newHost != null ? Program.ArchiveManager?.ArchiveEditorContainingAsset(newHost)?.archive : null,
            newHost);

    public bool TryRebindAsset(Archive archive, AssetHost newHost)
    {
        if (!session.TryRebind(archive, newHost))
            return false;

        if (IsDisposed || Disposing)
            return true;

        if (propertyGridAsset is AssetReferencePropertyGrid refGrid)
        {
            refGrid.LinkContextProvider = CreateLinkContextProvider(session.AssetHosts);
            refGrid.PropertyChangeNotifier = CreatePropertyChangeNotifierForGrid();
        }

        propertyGridAsset.SelectedObjects = CreateDescriptors(session.AssetHosts);
        labelAssetName.Text = FormatTitleLabel(session.AssetHosts);
        RefreshPropertyGrid();
        return true;
    }

    internal static void NotifyAssetsChanged<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope,
        Func<TArchive, IDisposable> beginPropertyChangeBatch = null,
        Func<IReadOnlyList<TArchive>, IDisposable> beginMultiArchiveTransactionScope = null)
        where TArchive : class
    {
        if (hosts == null)
            return;

        var archiveOrder = new List<TArchive>();
        var groupedHosts = new Dictionary<TArchive, List<AssetHost>>();
        var unownedHosts = new List<AssetHost>();

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            var archive = resolveArchive?.Invoke(host);
            if (archive == null)
            {
                unownedHosts.Add(host);
                continue;
            }

            if (!groupedHosts.TryGetValue(archive, out var list))
            {
                list = [];
                groupedHosts[archive] = list;
                archiveOrder.Add(archive);
            }

            list.Add(host);
        }

        if (archiveOrder.Count > 0)
        {
            using var outerTransactionScope = archiveOrder.Count > 1
                ? beginMultiArchiveTransactionScope?.Invoke(archiveOrder)
                : null;

            foreach (var archive in archiveOrder)
            {
                using (outerTransactionScope == null ? beginTransactionScope?.Invoke(archive) : null)
                using (beginPropertyChangeBatch?.Invoke(archive))
                {
                    foreach (var host in groupedHosts[archive])
                    {
                        if (host.LegacyAsset != null)
                            host.LegacyAsset.InvokePropertyChanged(false);
                        else
                            host.NotifyAssetChanged(false);
                    }
                }
            }
        }

        foreach (var host in unownedHosts)
        {
            if (host.LegacyAsset != null)
                host.LegacyAsset.InvokePropertyChanged(true);
            else
                host.NotifyAssetChanged(true);
        }
    }

    private static Dictionary<Archive, ArchiveEditor> BuildArchiveEditorMap(ArchiveEditorManager archiveManager)
    {
        var editors = archiveManager?.ArchiveEditors;
        if (editors == null)
            return null;

        var map = new Dictionary<Archive, ArchiveEditor>(editors.Count, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < editors.Count; i++)
        {
            var editor = editors[i];
            if (editor?.archive != null)
                map.TryAdd(editor.archive, editor);
        }

        return map;
    }

    private Func<AssetHost, ArchiveEditor> CreatePerCallArchiveEditorResolver()
    {
        var archiveManager = Program.ArchiveManager;
        if (archiveManager == null)
            return static _ => null;

        var editorByArchive = BuildArchiveEditorMap(archiveManager);
        return host => ResolveArchiveEditorForSlotHost(host, archiveManager, editorByArchive);
    }

    private ArchiveEditor ResolveArchiveEditorForSlotHost(
        AssetHost host,
        ArchiveEditorManager archiveManager,
        IReadOnlyDictionary<Archive, ArchiveEditor> editorByArchive)
    {
        if (archiveManager == null || host == null)
            return null;

        if (session.TryGetOwnerArchive(host, out var ownerArchive) &&
            editorByArchive != null &&
            editorByArchive.TryGetValue(ownerArchive, out var matched))
        {
            return matched;
        }

        return archiveManager.ArchiveEditorContainingAsset(host);
    }

    private IAssetPropertyChangeNotifier CreatePropertyChangeNotifierForGrid() =>
        new MultiAssetPropertyChangeNotifier<ArchiveEditor>(
            session.AssetHosts,
            CreatePerCallArchiveEditorResolver,
            ae => ae.BeginTransactionScope(),
            () => Program.MainForm?.gizmoManager?.InvalidatePlacementCache(),
            () =>
            {
                if (!IsDisposed && !Disposing && propertyGridAsset != null && !propertyGridAsset.IsDisposed && !propertyGridAsset.Disposing)
                    propertyGridAsset.Refresh();
            },
            session.SuppressNotifications,
            ae => ae.BeginPropertyChangeBatch(),
            archives => Program.UndoBuffer?.BeginTransactionScope(archives));

    internal static IAssetPropertyChangeNotifier CreatePropertyChangeNotifier<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope,
        Action invalidatePlacementCache = null,
        Action refreshGrid = null,
        Func<IDisposable> suppressSelfRefresh = null,
        Func<TArchive, IDisposable> beginPropertyChangeBatch = null,
        Func<IReadOnlyList<TArchive>, IDisposable> beginMultiArchiveTransactionScope = null)
        where TArchive : class =>
        new MultiAssetPropertyChangeNotifier<TArchive>(
            hosts,
            () => resolveArchive,
            beginTransactionScope,
            invalidatePlacementCache,
            refreshGrid,
            suppressSelfRefresh,
            beginPropertyChangeBatch,
            beginMultiArchiveTransactionScope);

    private sealed class MultiAssetPropertyChangeNotifier<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<Func<AssetHost, TArchive>> createArchiveResolver,
        Func<TArchive, IDisposable> beginTransactionScope,
        Action invalidatePlacementCache,
        Action refreshGrid,
        Func<IDisposable> suppressSelfRefresh,
        Func<TArchive, IDisposable> beginPropertyChangeBatch = null,
        Func<IReadOnlyList<TArchive>, IDisposable> beginMultiArchiveTransactionScope = null) : IAssetPropertyChangeNotifier
        where TArchive : class
    {
        public void NotifyPropertyChanged()
        {
            var resolveArchive = createArchiveResolver?.Invoke();
            using (suppressSelfRefresh?.Invoke())
            {
                NotifyAssetsChanged(
                    hosts,
                    resolveArchive,
                    beginTransactionScope,
                    beginPropertyChangeBatch,
                    beginMultiArchiveTransactionScope);
            }

            invalidatePlacementCache?.Invoke();
            refreshGrid?.Invoke();
        }
    }

    private void propertyGridAsset_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
    {
        var resolveArchive = CreatePerCallArchiveEditorResolver();
        using (session.SuppressNotifications())
        {
            NotifyAssetsChanged(
                session.AssetHosts,
                resolveArchive,
                ae => ae.BeginTransactionScope(),
                ae => ae.BeginPropertyChangeBatch(),
                archives => Program.UndoBuffer?.BeginTransactionScope(archives));
        }

        Program.MainForm?.gizmoManager?.InvalidatePlacementCache();
        propertyGridAsset.Refresh();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel)
            session?.DetachAll();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            session?.DetachAll();
            components?.Dispose();
        }
        base.Dispose(disposing);
    }

    public void RefreshPropertyGrid()
    {
        UiThreadMarshaler.Post(this, () =>
        {
            if (IsHandleCreated && propertyGridAsset != null && !propertyGridAsset.IsDisposed && !propertyGridAsset.Disposing)
                propertyGridAsset.Refresh();
        });
    }
}
