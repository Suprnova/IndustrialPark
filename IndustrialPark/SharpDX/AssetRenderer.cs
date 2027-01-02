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
    private readonly RenderAdapterRegistry renderRegistry;
    private readonly JspAdapterRegistry jspRegistry;
    private readonly MatrixRecalculationController matrixRecalculation = new();
    private readonly AssetSubscriptionCoordinator subscriptionCoordinator;
    private int jspNodeInfosVersion;
    private int jspNodeInfoLookupCount;
    private int disposed;
    private readonly ConcurrentDictionary<uint, xJSPNodeInfo[]> jspInfoNodeInfo;

    public AssetVisibilityState Visibility { get; }
    public SceneStateService SceneState { get; }
    public GpuResourceRegistry GpuResources { get; }
    public int RenderAdaptersVersion => renderRegistry.Version;
    public int ModelAdaptersVersion => modelRegistry.Version;
    public int JspNodeInfosVersion => Volatile.Read(ref jspNodeInfosVersion);

    internal int RenderAdapterLookupCount => renderRegistry.LookupCount;
    internal int JspRenderAdapterLookupCount => jspRegistry.LookupCount;
    internal int ModelAdapterLookupCount => modelRegistry.LookupCount;
    internal int JspNodeInfoLookupCount => Volatile.Read(ref jspNodeInfoLookupCount);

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
        renderRegistry = new RenderAdapterRegistry(GpuResources);
        jspRegistry = new JspAdapterRegistry(GpuResources, renderRegistry.IncrementVersion);
        subscriptionCoordinator = new AssetSubscriptionCoordinator(this);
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

        renderRegistry.Add(adapter, pickAdapter, this);
    }

    public void RemoveRenderAdapter(uint assetID) =>
        renderRegistry.Remove(assetID);

    public void RemoveRenderAdapter(IAssetRenderAdapter adapter)
    {
        if (adapter == null)
            return;

        if (adapter.IsJsp && adapter.TargetAsset is AssetJSP jsp)
        {
            RemoveJsp(jsp);
            return;
        }

        renderRegistry.Remove(adapter);
    }

    public bool TryGetRenderAdapter(uint assetID, out IAssetRenderAdapter adapter)
    {
        if (renderRegistry.TryGetRenderAdapter(assetID, out adapter))
            return true;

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

    public bool TryGetPickAdapter(uint assetID, out IAssetPickAdapter adapter) =>
        renderRegistry.TryGetPickAdapter(assetID, out adapter);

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
        renderRegistry.Add(bridge, bridge.IsClickable ? bridge : null, this);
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

        renderRegistry.Remove(ra.assetID);
    }

    internal void RefreshRenderAdapterModelIndex(IAssetRenderAdapter adapter) =>
        renderRegistry.RefreshModelIndex(adapter, this);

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
