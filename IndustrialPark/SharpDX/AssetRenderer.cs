using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace IndustrialPark;

public partial class AssetRenderer : IGpuResourceOwner, IModelAdapterLookup, IAssetBoundingBoxProvider
{
    private readonly struct HostSubscriptionKey : IEquatable<HostSubscriptionKey>
    {
        public Archive Archive { get; }
        public AssetHost Host { get; }

        public HostSubscriptionKey(Archive archive, AssetHost host)
        {
            Archive = archive;
            Host = host;
        }

        public bool Equals(HostSubscriptionKey other) =>
            ReferenceEquals(Archive, other.Archive) && ReferenceEquals(Host, other.Host);

        public override bool Equals(object obj) => obj is HostSubscriptionKey other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(Archive), RuntimeHelpers.GetHashCode(Host));
    }

    private readonly IRenderContext renderContext;
    private readonly Func<uint, IEnumerable<AssetHost>> findWhoTargets;
    private readonly IAssetAdapterFactory adapterFactory;
    private readonly IArchiveContext archiveContext;
    private readonly ConcurrentDictionary<uint, IModelResourceAdapter> modelAdapters;
    private readonly ConcurrentDictionary<uint, IAssetWithModel> renderingDictionary;
    private readonly Dictionary<uint, IAssetRenderAdapter> renderAdapters;
    private readonly Dictionary<uint, IAssetPickAdapter> pickAdapters;
    private readonly ConcurrentDictionary<uint, JspRenderAdapter> jspRenderAdapters;
    private readonly object subscriptionLock = new();
    private readonly Dictionary<HostSubscriptionKey, ISceneDescriptor> sceneDescriptors;
    private readonly Dictionary<HostSubscriptionKey, Action> propertyUnsubscribers;
    private readonly Dictionary<HostSubscriptionKey, uint> activeSubscriptionAssetIds;
    private readonly Dictionary<uint, int> activeSubscriptionCountsByAssetId;
    private readonly HashSet<IRenderableAsset> renderableAssets;
    private readonly LinkedList<AssetJSP> renderableJSPs;
    private readonly Dictionary<AssetJSP, LinkedListNode<AssetJSP>> renderableJspNodes;
    private volatile IAssetRenderAdapter[] renderAdaptersSnapshot;
    private volatile IAssetPickAdapter[] pickAdaptersSnapshot;
    private volatile IRenderableAsset[] renderableAssetsSnapshot;
    private volatile AssetJSP[] renderableJSPsSnapshot;
    private volatile JspRenderAdapter[] jspRenderAdaptersSnapshot;
    private volatile bool renderAdaptersDirty;
    private volatile bool pickAdaptersDirty;
    private volatile bool renderableAssetsDirty;
    private volatile bool renderableJSPsDirty;
    private volatile bool jspRenderAdaptersDirty;
    private int renderAdaptersVersion;
    private int modelAdaptersVersion;
    private int jspNodeInfosVersion;
    private int renderAdapterLookupCount;
    private int jspRenderAdapterLookupCount;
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
    internal int JspRenderAdapterLookupCount => Volatile.Read(ref jspRenderAdapterLookupCount);
    internal int ModelAdapterLookupCount => Volatile.Read(ref modelAdapterLookupCount);
    internal int JspNodeInfoLookupCount => Volatile.Read(ref jspNodeInfoLookupCount);

    internal int RenderableAssetsSnapshotRebuilds { get; private set; }
    internal int RenderableJSPsSnapshotRebuilds { get; private set; }
    internal int JspRenderAdaptersSnapshotRebuilds { get; private set; }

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
        this.findWhoTargets = findWhoTargets ?? (static id => AssetService.FindWhoTargetsHosts(id));
        this.adapterFactory = adapterFactory ?? DefaultAssetAdapterFactory.Instance;
        this.archiveContext = archiveContext;
        Visibility = visibility ?? AssetVisibilityState.Default;
        SceneState = sceneState ?? new SceneStateService();
        GpuResources = gpuResources ?? new GpuResourceRegistry();

        modelAdapters = new ConcurrentDictionary<uint, IModelResourceAdapter>();
        renderingDictionary = new ConcurrentDictionary<uint, IAssetWithModel>();
        renderAdapters = new Dictionary<uint, IAssetRenderAdapter>();
        pickAdapters = new Dictionary<uint, IAssetPickAdapter>();
        jspRenderAdapters = new ConcurrentDictionary<uint, JspRenderAdapter>();
        sceneDescriptors = new Dictionary<HostSubscriptionKey, ISceneDescriptor>();
        propertyUnsubscribers = new Dictionary<HostSubscriptionKey, Action>();
        activeSubscriptionAssetIds = new Dictionary<HostSubscriptionKey, uint>();
        activeSubscriptionCountsByAssetId = new Dictionary<uint, int>();
        renderableAssets = new HashSet<IRenderableAsset>();
        renderableJSPs = new LinkedList<AssetJSP>();
        renderableJspNodes = new Dictionary<AssetJSP, LinkedListNode<AssetJSP>>();
        renderAdaptersSnapshot = Array.Empty<IAssetRenderAdapter>();
        pickAdaptersSnapshot = Array.Empty<IAssetPickAdapter>();
        renderableAssetsSnapshot = Array.Empty<IRenderableAsset>();
        renderableJSPsSnapshot = Array.Empty<AssetJSP>();
        jspRenderAdaptersSnapshot = Array.Empty<JspRenderAdapter>();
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
            renderAdaptersDirty = true;
            Interlocked.Increment(ref renderAdaptersVersion);
        }

        lock (pickAdapters)
        {
            if (pickAdapter != null)
            {
                pickAdapters[pickAdapter.AssetID] = pickAdapter;
                pickAdaptersDirty = true;
            }
            else if (pickAdapters.Remove(adapter.AssetID))
            {
                pickAdaptersDirty = true;
            }
        }

        if (adapter.TargetAsset is IRenderableAsset legacyRenderable)
        {
            lock (renderableAssets)
            {
                renderableAssets.Remove(legacyRenderable);
                renderableAssets.Add(legacyRenderable);
                renderableAssetsDirty = true;
            }
        }

        if (replaced is ITrackedGpuResourceOwner replacedTrackedOwner)
            replacedTrackedOwner.ReleaseOwnedGpuResources();
        else if (replaced is IGpuResourceOwner replacedGpuOwner)
            replacedGpuOwner.ReleaseGpuResources();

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
                renderAdaptersDirty = true;
                Interlocked.Increment(ref renderAdaptersVersion);
            }
        }

        lock (pickAdapters)
        {
            if (pickAdapters.Remove(assetID))
                pickAdaptersDirty = true;
        }

        if (removed?.TargetAsset is IRenderableAsset legacyRenderable)
        {
            lock (renderableAssets)
            {
                if (renderableAssets.Remove(legacyRenderable))
                    renderableAssetsDirty = true;
            }
        }

        if (removed is ITrackedGpuResourceOwner removedTrackedOwner)
            removedTrackedOwner.ReleaseOwnedGpuResources();
        else if (removed is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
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
                removed = current;
                renderAdaptersDirty = true;
                Interlocked.Increment(ref renderAdaptersVersion);
            }
        }

        if (removed == null)
            return;

        lock (pickAdapters)
        {
            if (pickAdapters.Remove(adapter.AssetID))
                pickAdaptersDirty = true;
        }

        if (removed.TargetAsset is IRenderableAsset legacyRenderable)
        {
            lock (renderableAssets)
            {
                if (renderableAssets.Remove(legacyRenderable))
                    renderableAssetsDirty = true;
            }
        }

        if (removed is ITrackedGpuResourceOwner removedTrackedOwner)
            removedTrackedOwner.ReleaseOwnedGpuResources();
        else if (removed is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
    }

    public bool TryGetRenderAdapter(uint assetID, out IAssetRenderAdapter adapter)
    {
        lock (renderAdapters)
        {
            renderAdapterLookupCount++;
            if (renderAdapters.TryGetValue(assetID, out adapter))
                return true;
        }

        if (jspRenderAdapters.TryGetValue(assetID, out var jspAdapter))
        {
            adapter = jspAdapter;
            return true;
        }

        adapter = null;
        return false;
    }

    public JspRenderAdapter GetJspRenderAdapter(AssetJSP jsp)
    {
        if (jsp == null)
            return null;

        Interlocked.Increment(ref jspRenderAdapterLookupCount);
        if (jspRenderAdapters.TryGetValue(jsp.assetID, out var adapter))
            return adapter;

        var created = new JspRenderAdapter(jsp, GpuResources);
        if (jspRenderAdapters.TryAdd(jsp.assetID, created))
        {
            created.TrackCurrentModelIfUnset(GpuResources);
            lock (renderableJSPs)
                jspRenderAdaptersDirty = true;
            Interlocked.Increment(ref renderAdaptersVersion);
            return created;
        }

        return jspRenderAdapters.TryGetValue(jsp.assetID, out adapter) ? adapter : created;
    }

    private JspRenderAdapter GetOrCreateJspRenderAdapterForSnapshotLocked(AssetJSP jsp)
    {
        if (jspRenderAdapters.TryGetValue(jsp.assetID, out var adapter))
            return adapter;

        var created = new JspRenderAdapter(jsp, GpuResources);
        if (jspRenderAdapters.TryAdd(jsp.assetID, created))
        {
            created.TrackCurrentModelIfUnset(GpuResources);
            Interlocked.Increment(ref renderAdaptersVersion);
            return created;
        }

        return jspRenderAdapters.TryGetValue(jsp.assetID, out adapter) ? adapter : created;
    }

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

        if (jspRenderAdapters.TryGetValue(assetID, out var jspAdapter))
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
            renderAdaptersDirty = true;
            Interlocked.Increment(ref renderAdaptersVersion);
        }

        lock (pickAdapters)
        {
            if (bridge.IsClickable)
            {
                pickAdapters[bridge.AssetID] = bridge;
                pickAdaptersDirty = true;
            }
            else if (pickAdapters.Remove(bridge.AssetID))
            {
                pickAdaptersDirty = true;
            }
        }

        lock (renderableAssets)
        {
            renderableAssets.Remove(renderable);
            renderableAssets.Add(renderable);
            renderableAssetsDirty = true;
        }

        if (replaced is ITrackedGpuResourceOwner replacedTrackedOwner)
            replacedTrackedOwner.ReleaseOwnedGpuResources();
        else if (replaced is IGpuResourceOwner replacedGpuOwner)
            replacedGpuOwner.ReleaseGpuResources();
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
                renderAdaptersDirty = true;
                Interlocked.Increment(ref renderAdaptersVersion);
            }
        }

        lock (pickAdapters)
        {
            if (pickAdapters.Remove(ra.assetID))
                pickAdaptersDirty = true;
        }

        lock (renderableAssets)
            if (renderableAssets.Remove(ra))
                renderableAssetsDirty = true;

        if (removed is ITrackedGpuResourceOwner removedTrackedOwner)
            removedTrackedOwner.ReleaseOwnedGpuResources();
        else if (removed is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
    }

    private void AddJsp(AssetJSP jsp, JspRenderAdapter adapter)
    {
        JspRenderAdapter replaced = null;
        jspRenderAdapters.AddOrUpdate(
            jsp.assetID,
            _ =>
            {
                replaced = null;
                return adapter;
            },
            (_, existing) =>
            {
                replaced = ReferenceEquals(existing, adapter) ? null : existing;
                return adapter;
            });
        Interlocked.Increment(ref renderAdaptersVersion);

        var replacedJsp = replaced?.JspAsset;
        lock (renderableJSPs)
        {
            if (replacedJsp != null &&
                !ReferenceEquals(replacedJsp, jsp) &&
                renderableJspNodes.Remove(replacedJsp, out LinkedListNode<AssetJSP> replacedNode))
            {
                renderableJSPs.Remove(replacedNode);
            }

            if (renderableJspNodes.TryGetValue(jsp, out LinkedListNode<AssetJSP> existingNode))
                renderableJSPs.Remove(existingNode);
            renderableJspNodes[jsp] = renderableJSPs.AddFirst(jsp);
            renderableJSPsDirty = true;
            jspRenderAdaptersDirty = true;
        }

        replaced?.ReleaseOwnedGpuResources();
        adapter.TrackCurrentModelIfUnset(GpuResources);
    }

    private void RemoveJsp(AssetJSP jsp)
    {
        JspRenderAdapter removedJspAdapter = null;
        if (jspRenderAdapters.TryGetValue(jsp.assetID, out var currentAdapter) &&
            ReferenceEquals(currentAdapter.JspAsset, jsp) &&
            jspRenderAdapters.TryRemove(new KeyValuePair<uint, JspRenderAdapter>(jsp.assetID, currentAdapter)))
        {
            removedJspAdapter = currentAdapter;
            Interlocked.Increment(ref renderAdaptersVersion);
        }

        lock (renderableJSPs)
        {
            if (renderableJspNodes.Remove(jsp, out LinkedListNode<AssetJSP> existingNode))
            {
                renderableJSPs.Remove(existingNode);
                renderableJSPsDirty = true;
                jspRenderAdaptersDirty = true;
            }
            else if (removedJspAdapter != null)
            {
                jspRenderAdaptersDirty = true;
            }
        }

        removedJspAdapter?.ReleaseOwnedGpuResources();
    }

    private int matrixRecalculationPauseCount;
    private bool manualPauseMatrixRecalculation;

    public bool PauseMatrixRecalculation
    {
        get => manualPauseMatrixRecalculation || Volatile.Read(ref matrixRecalculationPauseCount) > 0;
        set => manualPauseMatrixRecalculation = value;
    }

    public IDisposable BeginPauseMatrixRecalculation()
    {
        Interlocked.Increment(ref matrixRecalculationPauseCount);
        return new MatrixRecalculationPauseScope(this);
    }

    private void EndPauseMatrixRecalculation()
    {
        int remaining = Interlocked.Decrement(ref matrixRecalculationPauseCount);
        if (remaining < 0)
            Interlocked.CompareExchange(ref matrixRecalculationPauseCount, 0, remaining);
    }

    private sealed class MatrixRecalculationPauseScope(AssetRenderer owner) : IDisposable
    {
        private AssetRenderer owner = owner;

        public void Dispose()
        {
            Interlocked.Exchange(ref owner, null)?.EndPauseMatrixRecalculation();
        }
    }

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
