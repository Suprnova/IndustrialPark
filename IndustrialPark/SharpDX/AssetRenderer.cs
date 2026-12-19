using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IndustrialPark;

public partial class AssetRenderer : IGpuResourceOwner, IModelAdapterLookup, IAssetBoundingBoxProvider
{
    private readonly IRenderContext renderContext;
    private readonly Func<uint, IEnumerable<AssetHost>> findWhoTargets;
    private readonly bool hasCustomFindWhoTargets;
    private readonly IAssetAdapterFactory adapterFactory;
    private readonly IArchiveContext archiveContext;
    private readonly ConcurrentDictionary<uint, IModelResourceAdapter> modelAdapters;
    private readonly ConcurrentDictionary<uint, IAssetWithModel> renderingDictionary;
    private readonly Dictionary<uint, IAssetRenderAdapter> renderAdapters;
    private readonly Dictionary<uint, HashSet<uint>> renderAdapterIdsByModelId;
    private readonly Dictionary<uint, IndexedModelIds> indexedModelIdsByAdapterId;
    private readonly List<uint> scratchModelIds;
    private readonly Dictionary<uint, IAssetPickAdapter> pickAdapters;
    private readonly JspAdapterRegistry jspRegistry;
    private readonly MatrixRecalculationController matrixRecalculation = new();
    private readonly object subscriptionLock = new();
    private readonly Dictionary<HostSubscriptionKey, ISceneDescriptor> sceneDescriptors;
    private readonly Dictionary<HostSubscriptionKey, Action> propertyUnsubscribers;
    private readonly Dictionary<HostSubscriptionKey, uint> activeSubscriptionAssetIds;
    private readonly Dictionary<uint, int> activeSubscriptionCountsByAssetId;
    private volatile IAssetRenderAdapter[] renderAdaptersSnapshot;
    private volatile IAssetPickAdapter[] pickAdaptersSnapshot;
    private volatile DerivedSnapshotCache<IAssetRenderAdapter, IRenderableAsset> renderableAssetsCache;
    private int renderAdaptersVersion;
    private int modelAdaptersVersion;
    private int jspNodeInfosVersion;
    private int renderAdapterLookupCount;
    private int modelAdapterLookupCount;
    private int jspNodeInfoLookupCount;
    private readonly ConcurrentDictionary<uint, xJSPNodeInfo[]> jspInfoNodeInfo;

    public AssetVisibilityState Visibility { get; }
    public SceneStateService SceneState { get; }
    public GpuResourceRegistry GpuResources { get; }
    public int RenderAdaptersVersion => Volatile.Read(ref renderAdaptersVersion);
    public int ModelAdaptersVersion => Volatile.Read(ref modelAdaptersVersion);
    public int JspNodeInfosVersion => Volatile.Read(ref jspNodeInfosVersion);

    internal int RenderAdapterLookupCount => Volatile.Read(ref renderAdapterLookupCount);
    internal int JspRenderAdapterLookupCount => jspRegistry.LookupCount;
    internal int ModelAdapterLookupCount => Volatile.Read(ref modelAdapterLookupCount);
    internal int JspNodeInfoLookupCount => Volatile.Read(ref jspNodeInfoLookupCount);

    internal int RenderableAssetsSnapshotRebuilds { get; private set; }
    internal int RenderableJSPsSnapshotRebuilds => jspRegistry.RenderableJspsSnapshotRebuilds;
    internal int JspRenderAdaptersSnapshotRebuilds => jspRegistry.AdaptersSnapshotRebuilds;

    public AssetRenderer(
        IRenderContext renderContext = null,
        AssetVisibilityState visibility = null,
        SceneStateService sceneState = null,
        GpuResourceRegistry gpuResources = null)
        : this(renderContext, null, null, null, visibility, sceneState, gpuResources)
    {
    }

    internal AssetRenderer(
        IRenderContext renderContext,
        Func<uint, IEnumerable<Asset>> findWhoTargets)
        : this(
            renderContext,
            findWhoTargets != null
                ? (Func<uint, IEnumerable<AssetHost>>)(id => findWhoTargets(id)?.Select(static a => a != null ? AssetHost.FromLegacy(a, Platform.GameCube) : null) ?? [])
                : null,
            adapterFactory: null,
            archiveContext: null)
    {
    }

    internal AssetRenderer(
        IRenderContext renderContext,
        Func<uint, IEnumerable<AssetHost>> findWhoTargets,
        IAssetAdapterFactory adapterFactory = null,
        IArchiveContext archiveContext = null,
        AssetVisibilityState visibility = null,
        SceneStateService sceneState = null,
        GpuResourceRegistry gpuResources = null)
    {
        this.renderContext = renderContext;
        hasCustomFindWhoTargets = findWhoTargets != null;
        this.findWhoTargets = findWhoTargets ?? (static id => AssetService.FindWhoTargetsHosts(id));
        this.adapterFactory = adapterFactory ?? DefaultAssetAdapterFactory.Instance;
        this.archiveContext = archiveContext;
        Visibility = visibility ?? AssetVisibilityState.Default;
        SceneState = sceneState ?? new SceneStateService();
        GpuResources = gpuResources ?? new GpuResourceRegistry();

        modelAdapters = new ConcurrentDictionary<uint, IModelResourceAdapter>();
        renderingDictionary = new ConcurrentDictionary<uint, IAssetWithModel>();
        renderAdapters = new Dictionary<uint, IAssetRenderAdapter>();
        renderAdapterIdsByModelId = new Dictionary<uint, HashSet<uint>>();
        indexedModelIdsByAdapterId = new Dictionary<uint, IndexedModelIds>();
        scratchModelIds = new List<uint>(4);
        pickAdapters = new Dictionary<uint, IAssetPickAdapter>();
        jspRegistry = new JspAdapterRegistry(GpuResources, () => Interlocked.Increment(ref renderAdaptersVersion));
        sceneDescriptors = new Dictionary<HostSubscriptionKey, ISceneDescriptor>();
        propertyUnsubscribers = new Dictionary<HostSubscriptionKey, Action>();
        activeSubscriptionAssetIds = new Dictionary<HostSubscriptionKey, uint>();
        activeSubscriptionCountsByAssetId = new Dictionary<uint, int>();
        renderAdaptersSnapshot = Array.Empty<IAssetRenderAdapter>();
        pickAdaptersSnapshot = Array.Empty<IAssetPickAdapter>();
        renderableAssetsCache = new DerivedSnapshotCache<IAssetRenderAdapter, IRenderableAsset>(
            renderAdaptersSnapshot,
            Array.Empty<IRenderableAsset>());
        jspInfoNodeInfo = new ConcurrentDictionary<uint, xJSPNodeInfo[]>();
    }

    public void AddRenderAdapter(IAssetRenderAdapter adapter, IAssetPickAdapter pickAdapter = null)
    {
        if (adapter == null)
            return;

        if (!PauseMatrixRecalculation)
            renderContext?.CalculateTransformation(adapter);

        if (adapter.IsJsp && adapter.TargetAsset is AssetJSP jsp)
        {
            var jspAdapter = adapter as JspRenderAdapter ?? new JspRenderAdapter(jsp, GpuResources);
            AddJsp(jsp, jspAdapter);
            return;
        }

        IAssetRenderAdapter replaced = null;
        lock (renderAdapters)
        {
            if (renderAdapters.TryGetValue(adapter.AssetID, out var existing) && !ReferenceEquals(existing, adapter))
                replaced = existing;
            renderAdapters[adapter.AssetID] = adapter;
            UpdateRenderAdapterModelIndexLocked(adapter.AssetID, adapter);
            renderAdaptersSnapshot = null;
            renderableAssetsCache = null;
            Interlocked.Increment(ref renderAdaptersVersion);
        }

        lock (pickAdapters)
        {
            if (pickAdapter != null)
            {
                pickAdapters[pickAdapter.AssetID] = pickAdapter;
                pickAdaptersSnapshot = null;
            }
            else if (pickAdapters.Remove(adapter.AssetID))
            {
                pickAdaptersSnapshot = null;
            }
        }

        ReleaseAdapterGpuResources(replaced);

        if (adapter is ITrackedGpuResourceOwner trackedGpuOwner)
            trackedGpuOwner.TrackCurrentGpuResourceIfUnset(GpuResources);
    }

    public void RemoveRenderAdapter(uint assetID)
    {
        IAssetRenderAdapter removed = null;
        lock (renderAdapters)
        {
            if (renderAdapters.Remove(assetID, out removed))
            {
                RemoveRenderAdapterModelIndexLocked(assetID);
                renderAdaptersSnapshot = null;
                renderableAssetsCache = null;
                Interlocked.Increment(ref renderAdaptersVersion);
            }
        }

        lock (pickAdapters)
        {
            if (pickAdapters.Remove(assetID))
                pickAdaptersSnapshot = null;
        }

        ReleaseAdapterGpuResources(removed);
    }

    public void RemoveRenderAdapter(IAssetRenderAdapter adapter)
    {
        if (adapter == null)
            return;

        if (adapter.IsJsp && adapter.TargetAsset is AssetJSP jsp)
        {
            RemoveJsp(jsp);
            return;
        }

        IAssetRenderAdapter removed = null;
        lock (renderAdapters)
        {
            if (renderAdapters.TryGetValue(adapter.AssetID, out var current) && ReferenceEquals(current, adapter))
            {
                renderAdapters.Remove(adapter.AssetID);
                RemoveRenderAdapterModelIndexLocked(adapter.AssetID);
                removed = current;
                renderAdaptersSnapshot = null;
                renderableAssetsCache = null;
                Interlocked.Increment(ref renderAdaptersVersion);
            }
        }

        if (removed == null)
            return;

        lock (pickAdapters)
        {
            if (pickAdapters.Remove(adapter.AssetID))
                pickAdaptersSnapshot = null;
        }

        ReleaseAdapterGpuResources(removed);
    }

    public bool TryGetRenderAdapter(uint assetID, out IAssetRenderAdapter adapter)
    {
        lock (renderAdapters)
        {
            renderAdapterLookupCount++;
            if (renderAdapters.TryGetValue(assetID, out adapter))
                return true;
        }

        if (jspRegistry.TryGetAdapter(assetID, out var jspAdapter))
        {
            adapter = jspAdapter;
            return true;
        }

        adapter = null;
        return false;
    }

    public JspRenderAdapter GetJspRenderAdapter(AssetJSP jsp) =>
        jspRegistry.GetOrCreateAdapter(jsp);

    public bool TryGetPickAdapter(uint assetID, out IAssetPickAdapter adapter)
    {
        lock (pickAdapters)
            return pickAdapters.TryGetValue(assetID, out adapter);
    }

    public bool TryGetBoundingBox(uint assetID, out BoundingBox box)
    {
        if (TryGetPickAdapter(assetID, out var pickAdapter))
        {
            box = pickAdapter.GetBoundingBox();
            return true;
        }

        if (jspRegistry.TryGetAdapter(assetID, out var jspAdapter))
        {
            box = jspAdapter.GetBoundingBox();
            return true;
        }

        box = default;
        return false;
    }

    public void AddAssetToRenderable(Asset asset)
    {
        if (asset == null)
            return;

        var renderAdapter = adapterFactory.CreateRenderAdapter(asset, this, archiveContext ?? AssetServices.ArchiveContext);
        if (renderAdapter == null)
            return;

        var pickAdapter = adapterFactory.CreatePickAdapter(asset, renderAdapter);
        AddRenderAdapter(renderAdapter, pickAdapter);
    }

    public void AddHostToRenderable(AssetHost host)
    {
        if (host == null)
            return;

        var renderAdapter = adapterFactory.CreateRenderAdapter(host, this, archiveContext ?? AssetServices.ArchiveContext);
        if (renderAdapter == null)
            return;

        var pickAdapter = adapterFactory.CreatePickAdapter(host, renderAdapter);
        AddRenderAdapter(renderAdapter, pickAdapter);
    }

    public void RemoveAssetFromRenderable(Asset asset)
    {
        if (asset == null)
            return;

        if (asset is AssetJSP jsp)
        {
            RemoveJsp(jsp);
            return;
        }

        RemoveRenderAdapter(asset.assetID);
    }

    public void RemoveHostFromRenderable(AssetHost host)
    {
        if (host == null)
            return;

        if (!host.IsEvilHopBacked && host.LegacyAsset is AssetJSP jsp)
        {
            RemoveJsp(jsp);
            return;
        }

        RemoveRenderAdapter(host.AssetID);
    }

    public void AddToRenderableAssets(AssetJSP jsp)
    {
        if (jsp == null)
            return;

        var jspAdapter = new JspRenderAdapter(jsp, GpuResources);
        if (!PauseMatrixRecalculation)
            renderContext?.CalculateTransformation(jspAdapter);

        AddJsp(jsp, jspAdapter);
    }

    public void RemoveFromRenderableAssets(AssetJSP jsp)
    {
        if (jsp == null)
            return;

        RemoveJsp(jsp);
    }

    public void AddToRenderableAssets(IRenderableAsset renderable)
    {
        if (renderable == null)
            return;

        if (!PauseMatrixRecalculation)
            renderContext?.CalculateTransformation(renderable);

        if (renderable is AssetJSP jsp)
        {
            AddJsp(jsp, new JspRenderAdapter(jsp, GpuResources));
            return;
        }

        var bridge = new DirectRenderableBridge(renderable);
        IAssetRenderAdapter replaced = null;
        lock (renderAdapters)
        {
            if (renderAdapters.TryGetValue(bridge.AssetID, out var existing) && !ReferenceEquals(existing, bridge))
                replaced = existing;
            renderAdapters[bridge.AssetID] = bridge;
            UpdateRenderAdapterModelIndexLocked(bridge.AssetID, bridge);
            renderAdaptersSnapshot = null;
            renderableAssetsCache = null;
            Interlocked.Increment(ref renderAdaptersVersion);
        }

        lock (pickAdapters)
        {
            if (bridge.IsClickable)
            {
                pickAdapters[bridge.AssetID] = bridge;
                pickAdaptersSnapshot = null;
            }
            else if (pickAdapters.Remove(bridge.AssetID))
            {
                pickAdaptersSnapshot = null;
            }
        }

        ReleaseAdapterGpuResources(replaced);
    }

    public void RemoveFromRenderableAssets(IRenderableAsset ra)
    {
        if (ra == null)
            return;

        if (ra is AssetJSP jsp)
        {
            RemoveJsp(jsp);
            return;
        }

        IAssetRenderAdapter removed = null;
        lock (renderAdapters)
        {
            if (renderAdapters.Remove(ra.assetID, out removed))
            {
                RemoveRenderAdapterModelIndexLocked(ra.assetID);
                renderAdaptersSnapshot = null;
                renderableAssetsCache = null;
                Interlocked.Increment(ref renderAdaptersVersion);
            }
        }

        lock (pickAdapters)
        {
            if (pickAdapters.Remove(ra.assetID))
                pickAdaptersSnapshot = null;
        }

        ReleaseAdapterGpuResources(removed);
    }

    private static void ReleaseAdapterGpuResources(IAssetRenderAdapter adapter)
    {
        if (adapter is ITrackedGpuResourceOwner trackedOwner)
            trackedOwner.ReleaseOwnedGpuResources();
        else if (adapter is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
    }

    internal void RefreshRenderAdapterModelIndex(IAssetRenderAdapter adapter)
    {
        if (adapter == null)
            return;

        lock (renderAdapters)
        {
            if (renderAdapters.TryGetValue(adapter.AssetID, out var current) && ReferenceEquals(current, adapter))
                UpdateRenderAdapterModelIndexLocked(adapter.AssetID, adapter);
        }
    }

    private void UpdateRenderAdapterModelIndexLocked(uint adapterId, IAssetRenderAdapter adapter)
    {
        scratchModelIds.Clear();
        if (adapter is IModelDependentRenderAdapter modelDependent)
            modelDependent.CollectReferencedModelIds(this, scratchModelIds);

        DeduplicateModelIdsLocked(scratchModelIds);

        bool hadExisting = indexedModelIdsByAdapterId.TryGetValue(adapterId, out var existing);
        if (scratchModelIds.Count == 0)
        {
            if (hadExisting)
            {
                RemoveAdapterFromModelBucketsLocked(adapterId, in existing);
                indexedModelIdsByAdapterId.Remove(adapterId);
            }
            return;
        }

        if (hadExisting && existing.Matches(scratchModelIds))
            return;

        if (hadExisting)
            RemoveAdapterFromModelBucketsLocked(adapterId, in existing);

        for (int i = 0; i < scratchModelIds.Count; i++)
        {
            uint modelId = scratchModelIds[i];
            if (!renderAdapterIdsByModelId.TryGetValue(modelId, out var adapterIds))
            {
                adapterIds = new HashSet<uint>();
                renderAdapterIdsByModelId[modelId] = adapterIds;
            }
            adapterIds.Add(adapterId);
        }

        indexedModelIdsByAdapterId[adapterId] = IndexedModelIds.FromList(scratchModelIds);
    }

    private void RemoveRenderAdapterModelIndexLocked(uint adapterId)
    {
        if (indexedModelIdsByAdapterId.Remove(adapterId, out var existing))
            RemoveAdapterFromModelBucketsLocked(adapterId, in existing);
    }

    private void RemoveAdapterFromModelBucketsLocked(uint adapterId, in IndexedModelIds modelIds)
    {
        for (int i = 0; i < modelIds.Count; i++)
        {
            uint modelId = modelIds.GetAt(i);
            if (!renderAdapterIdsByModelId.TryGetValue(modelId, out var adapterIds))
                continue;

            adapterIds.Remove(adapterId);
            if (adapterIds.Count == 0)
                renderAdapterIdsByModelId.Remove(modelId);
        }
    }

    private static void DeduplicateModelIdsLocked(List<uint> modelIds)
    {
        int count = modelIds.Count;
        if (count <= 1)
            return;

        if (count == 2)
        {
            if (modelIds[0] == modelIds[1])
                modelIds.RemoveAt(1);
            return;
        }

        int write = 0;
        for (int read = 0; read < count; read++)
        {
            uint id = modelIds[read];
            bool duplicate = false;
            for (int j = 0; j < write; j++)
            {
                if (modelIds[j] == id)
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                modelIds[write++] = id;
        }

        if (write < count)
            modelIds.RemoveRange(write, count - write);
    }

    private readonly struct IndexedModelIds
    {
        public readonly int Count;
        private readonly uint first;
        private readonly uint second;
        private readonly uint[] extra;

        private IndexedModelIds(int count, uint first, uint second, uint[] extra)
        {
            Count = count;
            this.first = first;
            this.second = second;
            this.extra = extra;
        }

        public static IndexedModelIds FromList(List<uint> modelIds)
        {
            int count = modelIds.Count;
            if (count == 1)
                return new IndexedModelIds(1, modelIds[0], 0, null);
            if (count == 2)
                return new IndexedModelIds(2, modelIds[0], modelIds[1], null);

            var extra = new uint[count - 2];
            for (int i = 2; i < count; i++)
                extra[i - 2] = modelIds[i];

            return new IndexedModelIds(count, modelIds[0], modelIds[1], extra);
        }

        public uint GetAt(int index) =>
            index == 0 ? first : index == 1 ? second : extra[index - 2];

        public bool Matches(List<uint> modelIds)
        {
            if (Count != modelIds.Count)
                return false;

            if (Count == 1)
                return first == modelIds[0];

            if (Count == 2)
            {
                uint a = modelIds[0];
                uint b = modelIds[1];
                return (first == a && second == b) || (first == b && second == a);
            }

            for (int i = 0; i < Count; i++)
            {
                uint expected = GetAt(i);
                bool found = false;
                for (int j = 0; j < Count; j++)
                {
                    if (modelIds[j] == expected)
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                    return false;
            }

            return true;
        }
    }

    private void AddJsp(AssetJSP jsp, JspRenderAdapter adapter) =>
        jspRegistry.Add(jsp, adapter);

    private void RemoveJsp(AssetJSP jsp) =>
        jspRegistry.Remove(jsp);

    public bool PauseMatrixRecalculation
    {
        get => matrixRecalculation.IsPaused;
        set => matrixRecalculation.IsPaused = value;
    }

    public IDisposable BeginPauseMatrixRecalculation() =>
        matrixRecalculation.BeginPause();

    public void RecalculateAllMatrices(SharpRenderer renderer)
    {
        if (PauseMatrixRecalculation)
            return;

        foreach (var adapter in GetRenderAdaptersSnapshot())
            adapter.CalculateTransformation(renderer);
        foreach (var jspAdapter in GetJspRenderAdaptersSnapshot())
            jspAdapter.CalculateTransformation(renderer);
    }

    public void RecalculateTransformation(uint assetID)
    {
        if (PauseMatrixRecalculation)
            return;

        if (TryGetRenderAdapter(assetID, out var adapter))
            renderContext?.CalculateTransformation(adapter);
    }

    public void ResetMovementPreviews()
    {
        foreach (var adapter in GetRenderAdaptersSnapshot())
            adapter.ResetMovementPreview();
    }

    public void ReleaseGpuResources() =>
        AssetRendererGpuLifecycle.ReleaseAll(this, modelAdapters.Values);

    public void RebuildGpuResources(SharpRenderer renderer) =>
        AssetRendererGpuLifecycle.RebuildAll(this, modelAdapters.Values, renderer);

    public Vector3 GetRayIntersectionPosition(SharpRenderer renderer, Ray ray, uint assetIdSkip = 0) =>
        ScenePickingService.GetRayIntersectionPosition(this, renderer, ray, assetIdSkip);

    public IPositionableAsset GetClickedAsset(SharpRenderer renderer, Ray ray, bool? selectionFilter) =>
        ScenePickingService.GetClickedAsset(this, renderer, ray, selectionFilter);

    public uint? GetClickedAssetID(SharpRenderer renderer, Ray ray, bool? selectionFilter) =>
        ScenePickingService.GetClickedAssetID(this, renderer, ray, selectionFilter);

    public bool TryGetClickedHost(SharpRenderer renderer, Ray ray, bool? selectionFilter, out uint assetId, out AssetHost host) =>
        ScenePickingService.TryGetClickedHost(this, renderer, ray, selectionFilter, out assetId, out host);

    public bool TryGetClickedHost(SharpRenderer renderer, Ray ray, bool? selectionFilter, out uint assetId, out AssetHost host, out Asset legacyAsset) =>
        ScenePickingService.TryGetClickedHost(this, renderer, ray, selectionFilter, out assetId, out host, out legacyAsset);
}
