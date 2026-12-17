using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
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

        var descriptors = this.assetHosts
            .Select(h => DynamicTypeDescriptor.Create((object)h.EvilHopAsset ?? h.LegacyAsset))
            .ToArray();
        propertyGridAsset.SelectedObjects = descriptors;

        // Using PropertyGrid with multiple objects is broken with "Categorized" sorting after switching to .NET 10
        propertyGridAsset.PropertySort = PropertySort.CategorizedAlphabetical;

        labelAssetName.Text = string.Join(" | ", this.assetHosts.Select(h => h.AssetName));

        InternalEditor.SelectFirstProperty(propertyGridAsset.SelectedGridItem);
    }

    private readonly AssetHost[] assetHosts;
    public AssetHost[] AssetHosts => assetHosts;
    public uint[] AssetIDs => assetHosts.Select(a => a.AssetID).ToArray();

    private void propertyGridAsset_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
    {
        foreach (var host in assetHosts)
        {
            if (host.LegacyAsset != null)
                host.LegacyAsset.InvokePropertyChanged(true);
            else
                host.NotifyAssetChanged(true);
        }

        propertyGridAsset.Refresh();
    }

    public void RefreshPropertyGrid()
    {
        Invoke(propertyGridAsset.Refresh);
    }
}
