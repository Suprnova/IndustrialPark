using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;

namespace IndustrialPark.ArchiveEditors;

internal sealed class SingleAssetPropertyChangeNotifier(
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
