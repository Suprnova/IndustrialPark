using IndustrialPark.Archives;
using IndustrialPark.Assets;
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
            refGrid.LinkContextProvider = CreateLinkContextProvider(this.assetHosts);

        var descriptors = this.assetHosts
            .Select(h => DynamicTypeDescriptor.Create((object)h.EvilHopAsset ?? h.LegacyAsset))
            .ToArray();
        propertyGridAsset.SelectedObjects = descriptors;

        // Using PropertyGrid with multiple objects is broken with "Categorized" sorting after switching to .NET 10
        propertyGridAsset.PropertySort = PropertySort.CategorizedAlphabetical;

        labelAssetName.Text = string.Join(" | ", this.assetHosts.Select(h => h.AssetName));

        InternalEditor.SelectFirstProperty(propertyGridAsset.SelectedGridItem);
    }

    internal static ILinkContextProvider CreateLinkContextProvider(AssetHost[] assetHosts) =>
        new HostLinkContextProvider(assetHosts);

    private readonly AssetHost[] assetHosts;
    public AssetHost[] AssetHosts => assetHosts;
    public uint[] AssetIDs => assetHosts.Select(a => a.AssetID).ToArray();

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

    private void propertyGridAsset_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
    {
        NotifyAssetsChanged(
            assetHosts,
            host => Program.ArchiveManager?.ArchiveEditorContainingAsset(host),
            ae => ae.BeginTransactionScope());

        propertyGridAsset.Refresh();
    }

    public void RefreshPropertyGrid()
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
            return;

        if (InvokeRequired)
            Invoke(propertyGridAsset.Refresh);
        else
            propertyGridAsset.Refresh();
    }
}
