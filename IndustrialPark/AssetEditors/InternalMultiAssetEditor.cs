using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class InternalMultiAssetEditor : OwnerFocusForm
{
    public InternalMultiAssetEditor(Asset[] assets)
        : this((assets ?? throw new ArgumentNullException(nameof(assets)))
            .Select(a => AssetHost.FromLegacy(a, Platform.GameCube, a.alignment))
            .ToArray())
    {
    }

    public InternalMultiAssetEditor(AssetHost[] assetHosts)
    {
        InitializeComponent();

        this.assetHosts = assetHosts ?? throw new ArgumentNullException(nameof(assetHosts));

        if (propertyGridAsset is AssetReferencePropertyGrid refGrid)
        {
            refGrid.LinkContextProvider = CreateLinkContextProvider(this.assetHosts);
            refGrid.PropertyChangeNotifier = CreatePropertyChangeNotifierForGrid();
        }

        propertyGridAsset.SelectedObjects = CreateDescriptors(this.assetHosts);

        // Using PropertyGrid with multiple objects is broken with "Categorized" sorting after switching to .NET 10
        propertyGridAsset.PropertySort = PropertySort.CategorizedAlphabetical;

        labelAssetName.Text = FormatTitleLabel(this.assetHosts);

        InternalEditor.SelectFirstProperty(propertyGridAsset.SelectedGridItem);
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

    internal static object[] CreateDescriptors(AssetHost[] hosts) =>
        (hosts ?? Array.Empty<AssetHost>())
            .Select(h => DynamicTypeDescriptor.Create((object)h.EvilHopAsset ?? h.LegacyAsset))
            .ToArray();

    internal static string FormatTitleLabel(AssetHost[] hosts) =>
        string.Join(" | ", (hosts ?? Array.Empty<AssetHost>()).Select(h => h.AssetName));

    private readonly AssetHost[] assetHosts;
    public AssetHost[] AssetHosts => assetHosts;
    public uint[] AssetIDs => assetHosts.Select(a => a.AssetID).ToArray();

    public bool TryRebindAsset(AssetHost newHost)
    {
        if (!ReplaceMatchingHosts(assetHosts, newHost))
            return false;

        if (IsDisposed || Disposing)
            return true;

        if (propertyGridAsset is AssetReferencePropertyGrid refGrid)
        {
            refGrid.LinkContextProvider = CreateLinkContextProvider(assetHosts);
            refGrid.PropertyChangeNotifier = CreatePropertyChangeNotifierForGrid();
        }

        propertyGridAsset.SelectedObjects = CreateDescriptors(assetHosts);
        labelAssetName.Text = FormatTitleLabel(assetHosts);
        RefreshPropertyGrid();
        return true;
    }

    internal static void NotifyAssetsChanged<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope)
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

        foreach (var archive in archiveOrder)
        {
            using (beginTransactionScope(archive))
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

        foreach (var host in unownedHosts)
        {
            if (host.LegacyAsset != null)
                host.LegacyAsset.InvokePropertyChanged(true);
            else
                host.NotifyAssetChanged(true);
        }
    }

    private IAssetPropertyChangeNotifier CreatePropertyChangeNotifierForGrid() =>
        CreatePropertyChangeNotifier(
            assetHosts,
            host => Program.ArchiveManager?.ArchiveEditorContainingAsset(host),
            ae => ae.BeginTransactionScope(),
            () => Program.MainForm?.gizmoManager?.InvalidatePlacementCache(),
            () =>
            {
                if (!IsDisposed && !Disposing && propertyGridAsset != null && !propertyGridAsset.IsDisposed && !propertyGridAsset.Disposing)
                    propertyGridAsset.Refresh();
            });

    internal static IAssetPropertyChangeNotifier CreatePropertyChangeNotifier<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope,
        Action invalidatePlacementCache = null,
        Action refreshGrid = null)
        where TArchive : class =>
        new MultiAssetPropertyChangeNotifier<TArchive>(
            hosts,
            resolveArchive,
            beginTransactionScope,
            invalidatePlacementCache,
            refreshGrid);

    private sealed class MultiAssetPropertyChangeNotifier<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope,
        Action invalidatePlacementCache,
        Action refreshGrid) : IAssetPropertyChangeNotifier
        where TArchive : class
    {
        public void NotifyPropertyChanged()
        {
            NotifyAssetsChanged(hosts, resolveArchive, beginTransactionScope);
            invalidatePlacementCache?.Invoke();
            refreshGrid?.Invoke();
        }
    }

    private void propertyGridAsset_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
    {
        NotifyAssetsChanged(
            assetHosts,
            host => Program.ArchiveManager?.ArchiveEditorContainingAsset(host),
            ae => ae.BeginTransactionScope());

        Program.MainForm?.gizmoManager?.InvalidatePlacementCache();
        propertyGridAsset.Refresh();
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
