using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System.Collections.Generic;

namespace IndustrialPark.Gizmos;

internal sealed class GizmoSelectionState
{
    private readonly IAssetTransformAdapterFactory transformAdapterFactory;

    private readonly List<AssetHost> selectedHosts = [];
    private readonly List<IAssetTransformAdapter> selectedTargets = [];
    private readonly List<IAssetTransformAdapter> selectedMovableTargets = [];
    private readonly List<IAssetTransformAdapter> selectedRotatableTargets = [];
    private readonly List<IAssetTransformAdapter> selectedScalableTargets = [];
    private readonly List<IAssetTransformAdapter> selectedCameraTargets = [];
    private readonly List<IAssetTransformAdapter> selectedBoxBoundTargets = [];

    private int selectionVersion;

    private List<Asset> cachedSelectedAssets;
    private List<IPositionableAsset> cachedSelectedClickableAssets;
    private List<IRotatableAsset> cachedSelectedRotatableAssets;
    private List<IScalableAsset> cachedSelectedScalableAssets;
    private List<AssetCAM> cachedSelectedCameras;
    private List<AssetVOLU> cachedSelectedVolumes;

    public GizmoSelectionState(IAssetTransformAdapterFactory transformAdapterFactory = null)
    {
        this.transformAdapterFactory = transformAdapterFactory ?? DefaultAssetTransformAdapterFactory.Instance;
    }

    public int SelectionVersion => selectionVersion;

    public IReadOnlyList<AssetHost> SelectedHosts => selectedHosts;
    public IReadOnlyList<IAssetTransformAdapter> SelectedTargets => selectedTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedMovableTargets => selectedMovableTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedRotatableTargets => selectedRotatableTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedScalableTargets => selectedScalableTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedCameraTargets => selectedCameraTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedBoxBoundTargets => selectedBoxBoundTargets;

    public IReadOnlyList<Asset> SelectedAssets =>
        cachedSelectedAssets ??= BuildLegacyAssets();

    public IReadOnlyList<IPositionableAsset> SelectedClickableAssets =>
        cachedSelectedClickableAssets ??= BuildLegacyProjection<IPositionableAsset>();

    public IReadOnlyList<IRotatableAsset> SelectedRotatableAssets =>
        cachedSelectedRotatableAssets ??= BuildLegacyProjection<IRotatableAsset>();

    public IReadOnlyList<IScalableAsset> SelectedScalableAssets =>
        cachedSelectedScalableAssets ??= BuildLegacyProjection<IScalableAsset>();

    public IReadOnlyList<AssetCAM> SelectedCameras =>
        cachedSelectedCameras ??= BuildLegacyProjection<AssetCAM>();

    public IReadOnlyList<AssetVOLU> SelectedVolumes =>
        cachedSelectedVolumes ??= BuildLegacyProjection<AssetVOLU>();

    public void RefreshSelectedHosts(IEnumerable<AssetHost> hosts)
    {
        selectedHosts.Clear();
        selectedTargets.Clear();
        selectedMovableTargets.Clear();
        selectedRotatableTargets.Clear();
        selectedScalableTargets.Clear();
        selectedCameraTargets.Clear();
        selectedBoxBoundTargets.Clear();
        selectionVersion++;
        ClearLegacyProjectionCaches();

        if (hosts == null)
            return;

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            selectedHosts.Add(host);

            var adapter = transformAdapterFactory.CreateTransformAdapter(host);
            if (adapter == null)
                continue;

            adapter.RefreshAttachmentState();
            selectedTargets.Add(adapter);
            AddTargetToCapabilityBuckets(adapter);
        }
    }

    public void RefreshTargetCapabilities()
    {
        selectedMovableTargets.Clear();
        selectedRotatableTargets.Clear();
        selectedScalableTargets.Clear();
        selectedCameraTargets.Clear();
        selectedBoxBoundTargets.Clear();

        for (int i = 0; i < selectedTargets.Count; i++)
        {
            var adapter = selectedTargets[i];
            adapter.RefreshAttachmentState();
            AddTargetToCapabilityBuckets(adapter);
        }
    }

    public void RefreshAttachmentStates()
    {
        for (int i = 0; i < selectedTargets.Count; i++)
            selectedTargets[i].RefreshAttachmentState();
    }

    private void AddTargetToCapabilityBuckets(IAssetTransformAdapter adapter)
    {
        if (adapter.CanMove)
            selectedMovableTargets.Add(adapter);
        if (adapter.CanRotate)
            selectedRotatableTargets.Add(adapter);
        if (adapter.CanScale)
            selectedScalableTargets.Add(adapter);
        if (adapter.IsCamera)
            selectedCameraTargets.Add(adapter);
        if (adapter.HasBoxBounds)
            selectedBoxBoundTargets.Add(adapter);
    }

    private void ClearLegacyProjectionCaches()
    {
        cachedSelectedAssets = null;
        cachedSelectedClickableAssets = null;
        cachedSelectedRotatableAssets = null;
        cachedSelectedScalableAssets = null;
        cachedSelectedCameras = null;
        cachedSelectedVolumes = null;
    }

    private List<Asset> BuildLegacyAssets()
    {
        var result = new List<Asset>(selectedHosts.Count);
        for (int i = 0; i < selectedHosts.Count; i++)
        {
            var legacy = selectedHosts[i].LegacyAsset;
            if (legacy != null)
                result.Add(legacy);
        }
        return result;
    }

    private List<T> BuildLegacyProjection<T>() where T : class
    {
        var result = new List<T>();
        for (int i = 0; i < selectedHosts.Count; i++)
        {
            if (selectedHosts[i].LegacyAsset is T typed)
                result.Add(typed);
        }
        return result;
    }
}
