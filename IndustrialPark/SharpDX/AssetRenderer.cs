using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IndustrialPark;

public partial class AssetRenderer : IGpuResourceOwner, IModelAdapterLookup, IAssetBoundingBoxProvider, IDisposable
{
    private readonly IRenderContext renderContext;
    private readonly Func<uint, IEnumerable<AssetHost>> findWhoTargets;
    private readonly bool hasCustomFindWhoTargets;
    private readonly IAssetAdapterFactory adapterFactory;
    private readonly IArchiveContext archiveContext;
    private readonly ModelAdapterRegistry modelRegistry;
    private readonly Dictionary<uint, IAssetRenderAdapter> renderAdapters;
    private readonly RenderAdapterModelIndex modelIndex;
    private readonly Dictionary<uint, IAssetPickAdapter> pickAdapters;
    private readonly JspAdapterRegistry jspRegistry;
    private readonly MatrixRecalculationController matrixRecalculation = new();
    private readonly AssetSubscriptionCoordinator subscriptionCoordinator;
    private volatile IAssetRenderAdapter[] renderAdaptersSnapshot;
    private volatile IAssetPickAdapter[] pickAdaptersSnapshot;
    private volatile DerivedSnapshotCache<IAssetRenderAdapter, IRenderableAsset> renderableAssetsCache;
    private int renderAdaptersVersion;
    private int jspNodeInfosVersion;
    private int renderAdapterLookupCount;
    private int jspNodeInfoLookupCount;
    private int disposed;
    private readonly ConcurrentDictionary<uint, xJSPNodeInfo[]> jspInfoNodeInfo;

    public AssetVisibilityState Visibility { get; }
    public SceneStateService SceneState { get; }
    public GpuResourceRegistry GpuResources { get; }
    public int RenderAdaptersVersion => Volatile.Read(ref renderAdaptersVersion);
    public int ModelAdaptersVersion => modelRegistry.Version;
    public int JspNodeInfosVersion => Volatile.Read(ref jspNodeInfosVersion);

    internal int RenderAdapterLookupCount => Volatile.Read(ref renderAdapterLookupCount);
    internal int JspRenderAdapterLookupCount => jspRegistry.LookupCount;
    internal int ModelAdapterLookupCount => modelRegistry.LookupCount;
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

        modelRegistry = new ModelAdapterRegistry(GpuResources);
        renderAdapters = new Dictionary<uint, IAssetRenderAdapter>();
        modelIndex = new RenderAdapterModelIndex();
        pickAdapters = new Dictionary<uint, IAssetPickAdapter>();
        jspRegistry = new JspAdapterRegistry(GpuResources, () => Interlocked.Increment(ref renderAdaptersVersion));
        subscriptionCoordinator = new AssetSubscriptionCoordinator(this);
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
            modelIndex.Update(adapter.AssetID, adapter, this);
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
                modelIndex.Remove(assetID);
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
                modelIndex.Remove(adapter.AssetID);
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
            modelIndex.Update(bridge.AssetID, bridge, this);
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
                modelIndex.Remove(ra.assetID);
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
                modelIndex.Update(adapter.AssetID, adapter, this);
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
        AssetRendererGpuLifecycle.ReleaseAll(this, modelRegistry.Values);

    public void RebuildGpuResources(SharpRenderer renderer) =>
        AssetRendererGpuLifecycle.RebuildAll(this, modelRegistry.Values, renderer);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;

        subscriptionCoordinator.Dispose();
        ReleaseGpuResources();
    }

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
