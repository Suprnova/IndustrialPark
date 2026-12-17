using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Models;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace IndustrialPark;

public sealed record SceneExportResult(
    string[] TextureNames,
    IReadOnlyList<string> FailedAssets,
    IReadOnlyList<string> SkippedAssets,
    IReadOnlyList<string> Warnings);

public class AssetRenderer : IGpuResourceOwner
{
    private readonly IRenderContext renderContext;
    private readonly Func<uint, IEnumerable<Asset>> findWhoTargets;
    private readonly IAssetAdapterFactory adapterFactory;
    private readonly IArchiveContext archiveContext;
    private readonly ConcurrentDictionary<uint, IModelResourceAdapter> modelAdapters;
    private readonly ConcurrentDictionary<uint, IAssetWithModel> renderingDictionary;
    private readonly Dictionary<uint, IAssetRenderAdapter> renderAdapters;
    private readonly Dictionary<uint, IAssetPickAdapter> pickAdapters;
    private readonly Dictionary<uint, JspRenderAdapter> jspRenderAdapters;
    private readonly Dictionary<uint, ISceneDescriptor> sceneDescriptors;
    private readonly Dictionary<uint, Action> propertyUnsubscribers;
    private readonly HashSet<IRenderableAsset> renderableAssets;
    private readonly LinkedList<AssetJSP> renderableJSPs;
    private readonly Dictionary<AssetJSP, LinkedListNode<AssetJSP>> renderableJspNodes;
    private volatile IAssetRenderAdapter[] renderAdaptersSnapshot;
    private volatile IAssetPickAdapter[] pickAdaptersSnapshot;
    private volatile IRenderableAsset[] renderableAssetsSnapshot;
    private volatile AssetJSP[] renderableJSPsSnapshot;
    private volatile bool renderAdaptersDirty;
    private volatile bool pickAdaptersDirty;
    private volatile bool renderableAssetsDirty;
    private volatile bool renderableJSPsDirty;
    private int renderAdaptersVersion;
    private int modelAdaptersVersion;
    private int renderAdapterLookupCount;
    private int jspRenderAdapterLookupCount;
    private int modelAdapterLookupCount;
    private readonly ConcurrentDictionary<uint, xJSPNodeInfo[]> jspInfoNodeInfo;

    public AssetVisibilityState Visibility { get; }
    public SceneStateService SceneState { get; }
    public GpuResourceRegistry GpuResources { get; }
    public int RenderAdaptersVersion => Volatile.Read(ref renderAdaptersVersion);
    public int ModelAdaptersVersion => Volatile.Read(ref modelAdaptersVersion);

    internal int RenderAdapterLookupCount => Volatile.Read(ref renderAdapterLookupCount);
    internal int JspRenderAdapterLookupCount => Volatile.Read(ref jspRenderAdapterLookupCount);
    internal int ModelAdapterLookupCount => Volatile.Read(ref modelAdapterLookupCount);

    internal int RenderableAssetsSnapshotRebuilds { get; private set; }
    internal int RenderableJSPsSnapshotRebuilds { get; private set; }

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
        Func<uint, IEnumerable<Asset>> findWhoTargets,
        IAssetAdapterFactory adapterFactory = null,
        IArchiveContext archiveContext = null,
        AssetVisibilityState visibility = null,
        SceneStateService sceneState = null,
        GpuResourceRegistry gpuResources = null)
    {
        this.renderContext = renderContext;
        this.findWhoTargets = findWhoTargets ?? (static id => AssetService.FindWhoTargets(id));
        this.adapterFactory = adapterFactory ?? DefaultAssetAdapterFactory.Instance;
        this.archiveContext = archiveContext;
        Visibility = visibility ?? AssetVisibilityState.Default;
        SceneState = sceneState ?? new SceneStateService();
        GpuResources = gpuResources ?? new GpuResourceRegistry();

        modelAdapters = new ConcurrentDictionary<uint, IModelResourceAdapter>();
        renderingDictionary = new ConcurrentDictionary<uint, IAssetWithModel>();
        renderAdapters = new Dictionary<uint, IAssetRenderAdapter>();
        pickAdapters = new Dictionary<uint, IAssetPickAdapter>();
        jspRenderAdapters = new Dictionary<uint, JspRenderAdapter>();
        sceneDescriptors = new Dictionary<uint, ISceneDescriptor>();
        propertyUnsubscribers = new Dictionary<uint, Action>();
        renderableAssets = new HashSet<IRenderableAsset>();
        renderableJSPs = new LinkedList<AssetJSP>();
        renderableJspNodes = new Dictionary<AssetJSP, LinkedListNode<AssetJSP>>();
        renderAdaptersSnapshot = Array.Empty<IAssetRenderAdapter>();
        pickAdaptersSnapshot = Array.Empty<IAssetPickAdapter>();
        renderableAssetsSnapshot = Array.Empty<IRenderableAsset>();
        renderableJSPsSnapshot = Array.Empty<AssetJSP>();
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
            var jspAdapter = adapter as JspRenderAdapter ?? new JspRenderAdapter(jsp);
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

        if (pickAdapter != null)
        {
            lock (pickAdapters)
            {
                pickAdapters[pickAdapter.AssetID] = pickAdapter;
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

        if (replaced is IGpuResourceOwner replacedGpuOwner)
            replacedGpuOwner.ReleaseGpuResources();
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

        if (removed is IGpuResourceOwner gpuOwner)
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

        lock (jspRenderAdapters)
        {
            if (jspRenderAdapters.TryGetValue(assetID, out var jspAdapter))
            {
                adapter = jspAdapter;
                return true;
            }
        }

        adapter = null;
        return false;
    }

    public JspRenderAdapter GetJspRenderAdapter(AssetJSP jsp)
    {
        if (jsp == null)
            return null;

        lock (jspRenderAdapters)
        {
            jspRenderAdapterLookupCount++;
            if (!jspRenderAdapters.TryGetValue(jsp.assetID, out var adapter))
            {
                adapter = new JspRenderAdapter(jsp);
                jspRenderAdapters[jsp.assetID] = adapter;
                Interlocked.Increment(ref renderAdaptersVersion);
            }
            return adapter;
        }
    }

    public bool TryGetPickAdapter(uint assetID, out IAssetPickAdapter adapter)
    {
        lock (pickAdapters)
            return pickAdapters.TryGetValue(assetID, out adapter);
    }

    public bool TryGetModelAdapter(uint assetID, out IModelResourceAdapter adapter)
    {
        Interlocked.Increment(ref modelAdapterLookupCount);
        return modelAdapters.TryGetValue(assetID, out adapter);
    }

    public IModelResourceAdapter GetModelAdapter(uint assetID)
    {
        Interlocked.Increment(ref modelAdapterLookupCount);
        return modelAdapters.TryGetValue(assetID, out var adapter) ? adapter : null;
    }

    public void SetupAssetById(Asset asset)
    {
        if (asset == null)
            return;

        var setupAction = adapterFactory.CreateSetupAction(asset);
        if (setupAction == null)
            return;

        var effectiveContext = archiveContext ?? AssetServices.ArchiveContext;
        var renderAdapter = TryGetRenderAdapter(asset.assetID, out var existingRender)
            ? existingRender
            : adapterFactory.CreateRenderAdapter(asset, this, effectiveContext);
        var pickAdapter = TryGetPickAdapter(asset.assetID, out var existingPick)
            ? existingPick
            : (renderAdapter != null ? adapterFactory.CreatePickAdapter(asset, renderAdapter) : null);
        var modelAdapter = TryGetModelAdapter(asset.assetID, out var existingModel)
            ? existingModel
            : adapterFactory.CreateModelAdapter(asset);

        SetupAssetAdapter(asset, setupAction, renderAdapter, pickAdapter, modelAdapter);
    }

    public bool TryGetBoundingBox(uint assetID, out SharpDX.BoundingBox box)
    {
        if (TryGetPickAdapter(assetID, out var pickAdapter))
        {
            box = pickAdapter.GetBoundingBox();
            return true;
        }

        lock (jspRenderAdapters)
        {
            if (jspRenderAdapters.TryGetValue(assetID, out var jspAdapter))
            {
                box = jspAdapter.GetBoundingBox();
                return true;
            }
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

        var jspAdapter = new JspRenderAdapter(jsp);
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
            AddJsp(jsp, new JspRenderAdapter(jsp));
            return;
        }

        var bridge = new DirectRenderableBridge(renderable);
        lock (renderAdapters)
        {
            renderAdapters[bridge.AssetID] = bridge;
            renderAdaptersDirty = true;
            Interlocked.Increment(ref renderAdaptersVersion);
        }

        if (bridge.IsClickable)
        {
            lock (pickAdapters)
            {
                pickAdapters[bridge.AssetID] = bridge;
                pickAdaptersDirty = true;
            }
        }

        lock (renderableAssets)
        {
            renderableAssets.Remove(renderable);
            renderableAssets.Add(renderable);
            renderableAssetsDirty = true;
        }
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

        lock (renderAdapters)
        {
            if (renderAdapters.Remove(ra.assetID))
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
    }

    private void AddJsp(AssetJSP jsp, JspRenderAdapter adapter)
    {
        lock (jspRenderAdapters)
        {
            jspRenderAdapters[jsp.assetID] = adapter;
            Interlocked.Increment(ref renderAdaptersVersion);
        }

        lock (renderableJSPs)
        {
            if (renderableJspNodes.TryGetValue(jsp, out LinkedListNode<AssetJSP> existingNode))
                renderableJSPs.Remove(existingNode);
            renderableJspNodes[jsp] = renderableJSPs.AddFirst(jsp);
            renderableJSPsDirty = true;
        }
    }

    private void RemoveJsp(AssetJSP jsp)
    {
        JspRenderAdapter removedJspAdapter = null;
        lock (jspRenderAdapters)
        {
            if (jspRenderAdapters.Remove(jsp.assetID, out removedJspAdapter))
                Interlocked.Increment(ref renderAdaptersVersion);
        }

        lock (renderableJSPs)
        {
            if (renderableJspNodes.Remove(jsp, out LinkedListNode<AssetJSP> existingNode))
            {
                renderableJSPs.Remove(existingNode);
                renderableJSPsDirty = true;
            }
        }

        if (removedJspAdapter is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
    }

    private IAssetRenderAdapter[] GetRenderAdaptersArray()
    {
        if (renderAdaptersDirty)
        {
            lock (renderAdapters)
            {
                if (renderAdaptersDirty)
                {
                    renderAdaptersSnapshot = renderAdapters.Count == 0
                        ? Array.Empty<IAssetRenderAdapter>()
                        : renderAdapters.Values.ToArray();
                    renderAdaptersDirty = false;
                }
            }
        }
        return renderAdaptersSnapshot;
    }

    private IAssetPickAdapter[] GetPickAdaptersArray()
    {
        if (pickAdaptersDirty)
        {
            lock (pickAdapters)
            {
                if (pickAdaptersDirty)
                {
                    pickAdaptersSnapshot = pickAdapters.Count == 0
                        ? Array.Empty<IAssetPickAdapter>()
                        : pickAdapters.Values.ToArray();
                    pickAdaptersDirty = false;
                }
            }
        }
        return pickAdaptersSnapshot;
    }

    private IRenderableAsset[] GetRenderableAssetsArray()
    {
        if (renderableAssetsDirty)
        {
            lock (renderableAssets)
            {
                if (renderableAssetsDirty)
                {
                    renderableAssetsSnapshot = renderableAssets.Count == 0
                        ? Array.Empty<IRenderableAsset>()
                        : renderableAssets.ToArray();
                    renderableAssetsDirty = false;
                    RenderableAssetsSnapshotRebuilds++;
                }
            }
        }
        return renderableAssetsSnapshot;
    }

    private AssetJSP[] GetRenderableJSPsArray()
    {
        if (renderableJSPsDirty)
        {
            lock (renderableJSPs)
            {
                if (renderableJSPsDirty)
                {
                    if (renderableJSPs.Count == 0)
                        renderableJSPsSnapshot = Array.Empty<AssetJSP>();
                    else
                    {
                        var snapshot = new AssetJSP[renderableJSPs.Count];
                        renderableJSPs.CopyTo(snapshot, 0);
                        renderableJSPsSnapshot = snapshot;
                    }
                    renderableJSPsDirty = false;
                    RenderableJSPsSnapshotRebuilds++;
                }
            }
        }
        return renderableJSPsSnapshot;
    }

    public ImmutableArray<IAssetRenderAdapter> GetRenderAdaptersSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderAdaptersArray());

    public ImmutableArray<IAssetPickAdapter> GetPickAdaptersSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetPickAdaptersArray());

    public ImmutableArray<IRenderableAsset> GetRenderableAssetsSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderableAssetsArray());

    public ImmutableArray<AssetJSP> GetRenderableJSPsSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderableJSPsArray());

    public List<IRenderableAsset> GetRenderableAssets() =>
        new List<IRenderableAsset>(GetRenderableAssetsArray());

    public List<AssetJSP> GetRenderableJSPs() =>
        new List<AssetJSP>(GetRenderableJSPsArray());

    public bool PauseMatrixRecalculation = false;

    public void RecalculateAllMatrices(SharpRenderer renderer)
    {
        if (PauseMatrixRecalculation)
            return;

        foreach (var adapter in GetRenderAdaptersSnapshot())
            adapter.CalculateTransformation(renderer);
        foreach (var jsp in GetRenderableJSPsSnapshot())
            GetJspRenderAdapter(jsp).CalculateTransformation(renderer);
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

    public void ReleaseGpuResources()
    {
        var released = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach (var adapter in GetRenderAdaptersSnapshot())
            ReleaseTarget(adapter, released);

        foreach (var jsp in GetRenderableJSPsSnapshot())
            ReleaseTarget(GetJspRenderAdapter(jsp), released);

        foreach (var modelAdapter in modelAdapters.Values)
            ReleaseTarget(modelAdapter, released);

        GpuResources.DisposeAll();
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        if (renderer == null)
            return;

        var rebuilt = new HashSet<object>(ReferenceEqualityComparer.Instance);

        // Rebuild model assets and JSPs first so entities referencing them see rebuilt meshes.
        foreach (var modelAdapter in modelAdapters.Values)
            RebuildTarget(modelAdapter, renderer, rebuilt);

        foreach (var jsp in GetRenderableJSPsSnapshot())
            RebuildTarget(GetJspRenderAdapter(jsp), renderer, rebuilt);

        foreach (var adapter in GetRenderAdaptersSnapshot())
            RebuildTarget(adapter, renderer, rebuilt);
    }

    private static void ReleaseTarget(IAssetRenderAdapter adapter, HashSet<object> released)
    {
        if (adapter == null)
            return;

        if (adapter is IGpuResourceOwner adapterOwner && released.Add(adapter))
            SafeRelease(adapterOwner.ReleaseGpuResources);

        ReleaseObject(adapter.TargetAsset, released);
    }

    private static void ReleaseTarget(IModelResourceAdapter adapter, HashSet<object> released)
    {
        if (adapter == null)
            return;

        if (adapter is IGpuResourceOwner adapterOwner && released.Add(adapter))
            SafeRelease(adapterOwner.ReleaseGpuResources);

        ReleaseObject(adapter.TargetAsset, released);
    }

    private static void ReleaseObject(object target, HashSet<object> released)
    {
        if (target == null || !released.Add(target))
            return;

        if (target is IGpuResourceOwner owner)
            SafeRelease(owner.ReleaseGpuResources);
        else if (target is IDisposableAsset disposable)
            SafeRelease(disposable.Dispose);
    }

    private static void SafeRelease(Action releaseAction)
    {
        try
        {
            releaseAction();
        }
        catch
        {
        }
    }

    private static void RebuildTarget(IAssetRenderAdapter adapter, SharpRenderer renderer, HashSet<object> rebuilt)
    {
        if (adapter == null)
            return;

        if (adapter is IGpuResourceOwner adapterOwner && rebuilt.Add(adapter))
            InvokeRebuild(() => adapterOwner.RebuildGpuResources(renderer));

        RebuildObject(adapter.TargetAsset, renderer, rebuilt);
    }

    private static void RebuildTarget(IModelResourceAdapter adapter, SharpRenderer renderer, HashSet<object> rebuilt)
    {
        if (adapter == null)
            return;

        if (adapter is IGpuResourceOwner adapterOwner && rebuilt.Add(adapter))
            InvokeRebuild(() => adapterOwner.RebuildGpuResources(renderer));

        RebuildObject(adapter.TargetAsset, renderer, rebuilt);
    }

    private static void RebuildObject(object target, SharpRenderer renderer, HashSet<object> rebuilt)
    {
        if (target == null || !rebuilt.Add(target))
            return;

        if (target is IGpuResourceOwner owner)
            InvokeRebuild(() => owner.RebuildGpuResources(renderer));
        else if (target is ISetupableAsset setupable)
            InvokeRebuild(() => setupable.Setup(renderer));
    }

    private static void InvokeRebuild(Action rebuildAction)
    {
        try
        {
            rebuildAction();
        }
        catch (SharpDXException ex) when (RenderLoopPolicy.IsDeviceLost(ex))
        {
            throw;
        }
        catch
        {
        }
    }

    public void AddModelAdapter(IModelResourceAdapter modelAdapter, bool registerNameAlias = false)
    {
        if (modelAdapter == null)
            return;

        modelAdapters[modelAdapter.AssetID] = modelAdapter;
        if (registerNameAlias && modelAdapter.FileNameWithoutExtension != null)
            modelAdapters[new AssetID(modelAdapter.FileNameWithoutExtension)] = modelAdapter;
        Interlocked.Increment(ref modelAdaptersVersion);

        if (modelAdapter.TargetAsset is IAssetWithModel withModel)
        {
            renderingDictionary[withModel.assetID] = withModel;
            if (registerNameAlias && withModel.fileNameWithoutExtension != null)
                renderingDictionary[new AssetID(withModel.fileNameWithoutExtension)] = withModel;
        }

        // recalculate matrices of assets which use me
        if (!PauseMatrixRecalculation)
            foreach (var user in findWhoTargets(modelAdapter.AssetID))
            {
                if (TryGetRenderAdapter(user.assetID, out var userAdapter))
                    renderContext?.CalculateTransformation(userAdapter);
                else if (user is IRenderableAsset ra)
                    renderContext?.CalculateTransformation(ra);
            }
    }

    public void RemoveModelAdapter(IModelResourceAdapter modelAdapter)
    {
        if (modelAdapter == null)
            return;

        bool removed = modelAdapters.TryRemove(modelAdapter.AssetID, out _);
        if (modelAdapter.FileNameWithoutExtension != null)
            removed |= modelAdapters.TryRemove(new AssetID(modelAdapter.FileNameWithoutExtension), out _);
        if (removed)
            Interlocked.Increment(ref modelAdaptersVersion);

        renderingDictionary.TryRemove(modelAdapter.AssetID, out _);
        if (modelAdapter.FileNameWithoutExtension != null)
            renderingDictionary.TryRemove(new AssetID(modelAdapter.FileNameWithoutExtension), out _);
    }

    public void AddToRenderingDictionary(object asset)
    {
        if (asset == null)
            return;

        if (asset is Asset concreteAsset)
        {
            var modelAdapter = adapterFactory.CreateModelAdapter(concreteAsset);
            if (modelAdapter != null)
                AddModelAdapter(modelAdapter, concreteAsset.game >= GameVersion.Incredibles);
            return;
        }

        if (asset is IAssetWithModel withModel)
            AddModelAdapter(new DirectModelResourceBridge(withModel), false);
    }

    public void RemoveFromRenderingDictionary(IAssetWithModel withModel)
    {
        if (withModel == null)
            return;

        bool removed = modelAdapters.TryRemove(withModel.assetID, out _);
        renderingDictionary.TryRemove(withModel.assetID, out _);
        if (withModel.fileNameWithoutExtension != null)
        {
            var alias = new AssetID(withModel.fileNameWithoutExtension);
            removed |= modelAdapters.TryRemove(alias, out _);
            renderingDictionary.TryRemove(alias, out _);
        }
        if (removed)
            Interlocked.Increment(ref modelAdaptersVersion);
    }

    public IAssetWithModel GetFromRenderingDictionary(uint assetID) =>
        renderingDictionary.TryGetValue(assetID, out IAssetWithModel value) ? value : null;

    public RenderWareModelFile GetModelFromRenderingDictionary(uint assetID) =>
        modelAdapters.TryGetValue(assetID, out IModelResourceAdapter adapter)
            ? adapter.GetRenderWareModelFile(this)
            : renderingDictionary.TryGetValue(assetID, out IAssetWithModel value)
                ? value.GetRenderWareModelFile(this)
                : null;

    public void AddToRenderableLightKits(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        SceneState.AddLightKit(lkit);
    }

    public void AddToRenderableLightKits(SceneLightKitState lightKit)
    {
        if (lightKit == null)
            return;

        SceneState.AddLightKit(lightKit);
    }

    public void RemoveFromRenderableLightKits(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        SceneState.RemoveLightKit(lkit);
    }

    public void RemoveFromRenderableLightKits(uint assetId)
    {
        SceneState.RemoveLightKit(assetId);
    }

    internal IReadOnlyList<LightKitLight> GetNormalizedLights(AssetLKIT lkit) =>
        SceneState.GetNormalizedLights(lkit);

    internal static LightKitLight[] NormalizeLightKitLights(LightKitLight[] lights)
    {
        if (lights == null || lights.Length == 0)
            return Array.Empty<LightKitLight>();

        var copy = new LightKitLight[lights.Length];
        for (int i = 0; i < lights.Length; i++)
        {
            LightKitLight source = lights[i];
            if (source == null)
                continue;

            var (r, g, b) = RenderData.FrameLightingData.NormalizeLightColor(
                source.ColorRed,
                source.ColorGreen,
                source.ColorBlue);

            copy[i] = new LightKitLight
            {
                Type = source.Type,
                ColorRed = r,
                ColorGreen = g,
                ColorBlue = b,
                ColorAlpha = source.ColorAlpha,
                Unknown02_X = source.Unknown02_X,
                Unknown02_Y = source.Unknown02_Y,
                Unknown02_Z = source.Unknown02_Z,
                Unknown02_W = source.Unknown02_W,
                Unknown03_X = source.Unknown03_X,
                Unknown03_Y = source.Unknown03_Y,
                Unknown03_Z = source.Unknown03_Z,
                Unknown03_W = source.Unknown03_W,
                Direction_X = source.Direction_X,
                Direction_Y = source.Direction_Y,
                Direction_Z = source.Direction_Z,
                Direction_W = source.Direction_W,
                Unknown05_X = source.Unknown05_X,
                Unknown05_Y = source.Unknown05_Y,
                Unknown05_Z = source.Unknown05_Z,
                Unknown05_W = source.Unknown05_W,
                Radius = source.Radius,
                Angle = source.Angle,
                PlatLight = source.PlatLight,
            };
        }

        return copy;
    }

    public void AddToRenderableFOGs(AssetFOG fog)
    {
        if (fog == null)
            return;

        SceneState.AddFog(fog);
        SyncRenderContextFog();
    }

    public void AddToRenderableFOGs(SceneFogState fog)
    {
        SceneState.AddFog(fog);
        SyncRenderContextFog();
    }

    public void RemoveFromRenderableFOGs(AssetFOG fog)
    {
        if (fog == null)
            return;

        SceneState.RemoveFog(fog);
        SyncRenderContextFog();
    }

    public void RemoveFromRenderableFOGs(uint assetId)
    {
        SceneState.RemoveFog(assetId);
        SyncRenderContextFog();
    }

    private void SyncRenderContextFog()
    {
        if (renderContext == null)
            return;

        if (SceneState.ActiveFog != null)
        {
            renderContext.Fog = SceneState.ActiveFog;
        }
        else
        {
            renderContext.Fog = null;
            renderContext.ActiveFogState = SceneState.ActiveFogState;
        }
    }

    public void AddToJspNodeInfos(uint id, xJSPNodeInfo[] info) =>
        jspInfoNodeInfo[id] = info;

    public void RemoveFromJspNodeInfos(uint id) =>
        jspInfoNodeInfo.TryRemove(id, out _);

    public xJSPNodeInfo[] GetFromJspNodeInfos(uint id) =>
        jspInfoNodeInfo.TryGetValue(id, out xJSPNodeInfo[] info) ? info : null;

    internal void UpdateModelBlendModes(Dictionary<uint, List<PipeInfo>> blendModes)
    {
        if (blendModes == null)
            return;

        foreach (var pair in blendModes)
            if (modelAdapters.TryGetValue(pair.Key, out var modelAdapter))
                modelAdapter.SetPipeline(pair.Value);
    }

    internal void ResetModelBlendModes(IEnumerable<uint> assetIDs)
    {
        if (assetIDs == null)
            return;

        foreach (uint assetID in assetIDs)
            if (modelAdapters.TryGetValue(assetID, out var modelAdapter))
                modelAdapter.ResetPipeline();
    }

    public void SetupAsset(ISetupableAsset setupable)
    {
        try
        {
            renderContext?.SetupAsset(setupable);
            if (setupable is IRenderableAsset renderable)
                AddToRenderableAssets(renderable);
            if (setupable is IAssetWithModel withModel)
                AddToRenderingDictionary(withModel);
        }
        catch
        {
            if (setupable is IRenderableAsset renderable)
                RemoveFromRenderableAssets(renderable);
            if (setupable is IAssetWithModel withModel)
                RemoveFromRenderingDictionary(withModel);
        }
    }

    private void SetupAssetAdapter(
        Asset asset,
        Action<SharpRenderer> setupAction,
        IAssetRenderAdapter renderAdapter,
        IAssetPickAdapter pickAdapter,
        IModelResourceAdapter modelAdapter)
    {
        try
        {
            renderContext?.SetupAsset(setupAction);
            if (renderAdapter != null)
                AddRenderAdapter(renderAdapter, pickAdapter);
            if (modelAdapter != null)
                AddModelAdapter(modelAdapter, asset.game >= GameVersion.Incredibles);
        }
        catch
        {
            if (asset is AssetJSP jsp)
                RemoveJsp(jsp);
            else if (renderAdapter != null)
                RemoveRenderAdapter(renderAdapter.AssetID);
            if (modelAdapter != null)
                RemoveModelAdapter(modelAdapter);
        }
    }

    private void SetupHostAdapter(
        AssetHost host,
        Action<SharpRenderer> setupAction,
        IAssetRenderAdapter renderAdapter,
        IAssetPickAdapter pickAdapter,
        IModelResourceAdapter modelAdapter)
    {
        try
        {
            renderContext?.SetupAsset(setupAction);
            if (renderAdapter != null)
                AddRenderAdapter(renderAdapter, pickAdapter);
            if (modelAdapter != null)
                AddModelAdapter(modelAdapter, host.Game >= GameVersion.Incredibles);
        }
        catch
        {
            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetJSP jsp)
                RemoveJsp(jsp);
            else if (renderAdapter != null)
                RemoveRenderAdapter(renderAdapter.AssetID);
            if (modelAdapter != null)
                RemoveModelAdapter(modelAdapter);
        }
    }

    public void RegisterSubscriptions(Archive archive)
    {
        archive.Subscriber.SubscribeToHostAdded((host) =>
        {
            if (host == null)
                return;

            var effectiveContext = archiveContext ?? AssetServices.ArchiveContext;
            var renderAdapter = adapterFactory.CreateRenderAdapter(host, this, effectiveContext);
            var pickAdapter = renderAdapter != null ? adapterFactory.CreatePickAdapter(host, renderAdapter) : null;
            var modelAdapter = adapterFactory.CreateModelAdapter(host);
            var setupAction = adapterFactory.CreateSetupAction(host);
            var sceneDescriptor = adapterFactory.CreateSceneDescriptor(host);

            Action previousUnsubscribe = null;
            lock (propertyUnsubscribers)
                propertyUnsubscribers.Remove(host.AssetID, out previousUnsubscribe);
            previousUnsubscribe?.Invoke();

            Action<bool> propertyChangedHandler = null;
            if (renderAdapter != null || setupAction != null)
            {
                propertyChangedHandler = _ =>
                {
                    if (setupAction != null)
                    {
                        SetupHostAdapter(host, setupAction, renderAdapter, pickAdapter, modelAdapter);
                    }
                    else if (renderAdapter != null)
                    {
                        renderContext?.CalculateTransformation(renderAdapter);
                    }
                };

                if (host.IsEvilHopBacked)
                {
                    host.AssetPropertyChanged += propertyChangedHandler;
                    lock (propertyUnsubscribers)
                        propertyUnsubscribers[host.AssetID] = () => host.AssetPropertyChanged -= propertyChangedHandler;
                }
                else if (host.LegacyAsset != null)
                {
                    Asset legacyAsset = host.LegacyAsset;
                    legacyAsset.PropertyChanged += propertyChangedHandler;
                    lock (propertyUnsubscribers)
                        propertyUnsubscribers[host.AssetID] = () => legacyAsset.PropertyChanged -= propertyChangedHandler;
                }
            }

            if (setupAction != null)
            {
                SetupHostAdapter(host, setupAction, renderAdapter, pickAdapter, modelAdapter);
            }
            else
            {
                if (modelAdapter != null)
                    AddModelAdapter(modelAdapter, host.Game >= GameVersion.Incredibles);
                if (renderAdapter != null)
                    AddRenderAdapter(renderAdapter, pickAdapter);
            }

            if (sceneDescriptor != null)
            {
                lock (sceneDescriptors)
                    sceneDescriptors[host.AssetID] = sceneDescriptor;
                sceneDescriptor.OnAdded(this, archive);
            }
        });

        archive.Subscriber.SubscribeToHostRemoved((host, isDisposing) =>
        {
            if (host == null)
                return;

            Action unsubscribe = null;
            lock (propertyUnsubscribers)
                propertyUnsubscribers.Remove(host.AssetID, out unsubscribe);
            unsubscribe?.Invoke();

            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetJSP jsp)
                RemoveJsp(jsp);
            else
                RemoveRenderAdapter(host.AssetID);

            if (modelAdapters.TryGetValue(host.AssetID, out var modelAdapter))
                RemoveModelAdapter(modelAdapter);

            ISceneDescriptor descriptor = null;
            lock (sceneDescriptors)
                sceneDescriptors.Remove(host.AssetID, out descriptor);
            descriptor?.OnRemoved(this, isDisposing);

            GpuResources.ReleaseAsset(host.AssetID);
        });
    }

    public Vector3 GetRayIntersectionPosition(SharpRenderer renderer, SharpDX.Ray ray, uint assetIdSkip = 0)
    {
        if (!PickingMath.TryNormalizeRay(ray, out SharpDX.Ray normalizedRay))
            return ray.Position + Vector3.Normalize(ray.Direction) * 3f;

        float? smallestDistance = null;

        foreach (IAssetPickAdapter pickAdapter in GetPickAdaptersSnapshot())
            CheckRayIntersection(pickAdapter, renderer, normalizedRay, assetIdSkip, ref smallestDistance);

        foreach (AssetJSP jsp in GetRenderableJSPsSnapshot())
            CheckRayIntersection(GetJspRenderAdapter(jsp), renderer, normalizedRay, assetIdSkip, ref smallestDistance);

        return normalizedRay.Position + normalizedRay.Direction * (smallestDistance ?? 3f);
    }

    private static void CheckRayIntersection(IAssetPickAdapter adapter, SharpRenderer renderer, SharpDX.Ray normalizedRay, uint assetIdSkip, ref float? smallestDistance)
    {
        if (adapter.AssetID == assetIdSkip)
            return;

        SharpDX.BoundingBox box = adapter.GetBoundingBox();
        if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
            return;

        try
        {
            float? distance = adapter.GetIntersectionPosition(renderer, normalizedRay);
            if (distance != null && (smallestDistance == null || distance < smallestDistance))
                smallestDistance = distance;
        }
        catch { }
    }

    public IPositionableAsset GetClickedAsset(SharpRenderer renderer, SharpDX.Ray ray, bool? selectionFilter)
    {
        if (!PickingMath.TryNormalizeRay(ray, out SharpDX.Ray normalizedRay))
            return null;

        bool isDrawingUI = renderer.isDrawingUI;
        float smallestDistance = PickingMath.GetMaxPickDistance(isDrawingUI, renderer.Camera.FarPlane);
        IPositionableAsset resultAsset = null;

        foreach (IAssetPickAdapter pickAdapter in GetPickAdaptersSnapshot())
        {
            if (pickAdapter.TargetAsset is not IPositionableAsset asset)
                continue;
            if (isDrawingUI && !pickAdapter.IsUIAsset)
                continue;
            if (selectionFilter.HasValue && selectionFilter.Value != pickAdapter.IsSelected)
                continue;

            SharpDX.BoundingBox box = pickAdapter.GetBoundingBox();
            if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
                continue;

            if (pickAdapter.GetIntersectionPosition(renderer, normalizedRay) is float distance && distance < smallestDistance)
            {
                smallestDistance = distance;
                resultAsset = asset;
            }
        }

        return resultAsset;
    }

    public uint? GetClickedAssetID(SharpRenderer renderer, SharpDX.Ray ray, bool? selectionFilter)
    {
        if (!PickingMath.TryNormalizeRay(ray, out SharpDX.Ray normalizedRay))
            return null;

        bool isDrawingUI = renderer?.isDrawingUI ?? false;
        float smallestDistance = PickingMath.GetMaxPickDistance(isDrawingUI, renderer?.Camera?.FarPlane ?? 10000f);
        uint? resultAssetID = null;

        foreach (IAssetPickAdapter pickAdapter in GetPickAdaptersSnapshot())
        {
            if (isDrawingUI && !pickAdapter.IsUIAsset)
                continue;
            if (selectionFilter.HasValue && selectionFilter.Value != pickAdapter.IsSelected)
                continue;

            SharpDX.BoundingBox box = pickAdapter.GetBoundingBox();
            if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
                continue;

            if (pickAdapter.GetIntersectionPosition(renderer, normalizedRay) is float distance && distance < smallestDistance)
            {
                smallestDistance = distance;
                resultAssetID = pickAdapter.AssetID;
            }
        }

        return resultAssetID;
    }

    public bool TryGetClickedHost(SharpRenderer renderer, SharpDX.Ray ray, bool? selectionFilter, out uint assetId, out AssetHost host)
    {
        assetId = 0;
        host = null;

        if (!PickingMath.TryNormalizeRay(ray, out SharpDX.Ray normalizedRay))
            return false;

        bool isDrawingUI = renderer?.isDrawingUI ?? false;
        float smallestDistance = PickingMath.GetMaxPickDistance(isDrawingUI, renderer?.Camera?.FarPlane ?? 10000f);
        bool found = false;

        foreach (IAssetPickAdapter pickAdapter in GetPickAdaptersSnapshot())
        {
            if (pickAdapter.TargetAsset is not AssetHost && pickAdapter.TargetAsset is not IPositionableAsset)
                continue;
            if (isDrawingUI && !pickAdapter.IsUIAsset)
                continue;
            if (selectionFilter.HasValue && selectionFilter.Value != pickAdapter.IsSelected)
                continue;

            SharpDX.BoundingBox box = pickAdapter.GetBoundingBox();
            if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
                continue;

            if (pickAdapter.GetIntersectionPosition(renderer, normalizedRay) is float distance && distance < smallestDistance)
            {
                smallestDistance = distance;
                assetId = pickAdapter.AssetID;
                host = pickAdapter.TargetAsset as AssetHost;
                found = true;
            }
        }

        return found;
    }

    internal bool TryResolveExportableModel(IAssetRenderAdapter renderAdapter, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName)
    {
        modl = null;
        assetName = null;
        world = Matrix.Identity;
        skippedAssetName = null;

        if (renderAdapter == null || !renderAdapter.TryGetExportableModel(this, out uint modelAssetId, out assetName, out world))
            return false;

        string fallbackName = !string.IsNullOrEmpty(assetName)
            ? assetName
            : GetAdapterDisplayName(renderAdapter);

        if (!modelAdapters.TryGetValue(modelAssetId, out var modelAdapter))
        {
            skippedAssetName = fallbackName;
            return false;
        }

        modl = modelAdapter.ResolveExportableModl(this);
        if (modl == null)
        {
            skippedAssetName = fallbackName;
            return false;
        }

        return true;
    }

    internal bool TryResolveExportableModel(AssetHost host, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName)
    {
        modl = null;
        assetName = null;
        world = Matrix.Identity;
        skippedAssetName = null;

        if (host == null)
            return false;

        if (!TryGetRenderAdapter(host.AssetID, out var renderAdapter))
            renderAdapter = adapterFactory.CreateRenderAdapter(host, this, archiveContext ?? AssetServices.ArchiveContext);

        return TryResolveExportableModel(renderAdapter, out modl, out assetName, out world, out skippedAssetName);
    }

    internal bool TryResolveExportableModel(Asset v, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName)
    {
        modl = null;
        assetName = null;
        world = Matrix.Identity;
        skippedAssetName = null;

        if (v == null)
            return false;

        if (!TryGetRenderAdapter(v.assetID, out var renderAdapter))
            renderAdapter = adapterFactory.CreateRenderAdapter(v, this, archiveContext ?? AssetServices.ArchiveContext);

        return TryResolveExportableModel(renderAdapter, out modl, out assetName, out world, out skippedAssetName);
    }

    private static string GetAdapterDisplayName(IAssetRenderAdapter adapter) =>
        adapter?.TargetAsset switch
        {
            AssetHost host => !string.IsNullOrEmpty(host.AssetName) ? host.AssetName : host.AssetID.ToString("X8"),
            Asset asset => !string.IsNullOrEmpty(asset.assetName) ? asset.assetName : asset.ToString(),
            _ => adapter != null ? adapter.AssetID.ToString("X8") : string.Empty
        };

    public SceneExportResult ExportScene(string folderName, ExportFormatDescription format, string textureExtension, out string[] textureNames)
    {
        SceneExportResult result = ExportScene(folderName, format, textureExtension, progress: null, cancellationToken: default);
        textureNames = result.TextureNames;
        return result;
    }

    public SceneExportResult ExportScene(
        string folderName,
        ExportFormatDescription format,
        string textureExtension,
        IProgress<IndustrialPark.Async.OperationProgress> progress,
        System.Threading.CancellationToken cancellationToken)
    {
        List<string> textureNamesList = new List<string>();
        List<string> failedAssets = new List<string>();
        List<string> skippedAssets = new List<string>();
        List<string> warnings = new List<string>();

        var jsps = GetRenderableJSPsSnapshot().ToList();
        var adapters = GetRenderAdaptersSnapshot().ToList();
        int total = jsps.Count + adapters.Count;
        int completed = 0;

        foreach (var v in jsps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, v.assetName));
            try
            {
                textureNamesList.AddRange(v.Textures);
                Assimp_IO.ExportAssimp(
                    Path.Combine(folderName, v.assetName + "." + format.FileExtension),
                    ReadFileMethods.ReadRenderWareFile(v.Data), true, format, textureExtension, Matrix.Identity);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                failedAssets.Add(v.ToString());
                warnings.Add($"Unable to export asset {v}: {e.Message}");
            }

            completed++;
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, v.assetName));
        }

        foreach (var adapter in adapters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string displayName = GetAdapterDisplayName(adapter);
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, displayName));
            try
            {
                if (!TryResolveExportableModel(adapter, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName))
                {
                    if (skippedAssetName != null)
                        skippedAssets.Add(skippedAssetName);
                    completed++;
                    progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, displayName));
                    continue;
                }

                textureNamesList.AddRange(modl.Textures);

                Assimp_IO.ExportAssimp(
                    Path.Combine(folderName, assetName + "." + format.FileExtension),
                    ReadFileMethods.ReadRenderWareFile(modl.Data), true, format, textureExtension, world);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                failedAssets.Add(displayName);
                warnings.Add($"Unable to export asset {displayName}: {e.Message}");
            }

            completed++;
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, displayName));
        }

        if (skippedAssets.Count > 0)
            warnings.Add("Unable to export the following assets due to missing models:\n" + string.Join("\n", skippedAssets));

        return new SceneExportResult(textureNamesList.ToArray(), failedAssets, skippedAssets, warnings);
    }

    internal IEnumerable<AssetJSP> GetSelectedJSPs()
    {
        foreach (var jsp in GetRenderableJSPsSnapshot())
            if (jsp.isSelected)
                yield return jsp;
    }

    private sealed class DirectRenderableBridge : IAssetRenderAdapter, IAssetPickAdapter
    {
        private readonly IRenderableAsset renderable;
        private readonly IClickableAsset clickable;
        private readonly Asset asset;

        public DirectRenderableBridge(IRenderableAsset renderable)
        {
            this.renderable = renderable;
            clickable = renderable as IClickableAsset;
            asset = renderable as Asset;
        }

        public uint AssetID => renderable.assetID;
        public object TargetAsset => renderable;
        public bool IsSelected => asset?.isSelected ?? clickable?.isSelected ?? false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public bool IsUIAsset => asset != null && asset.assetType is AssetType.UI or AssetType.UIFont;
        public Matrix World => Matrix.Identity;
        public bool IsClickable => clickable != null;

        public void CalculateTransformation(SharpRenderer renderer) => renderable.CalculateTransformation(renderer);
        public bool ShouldDraw(SharpRenderer renderer) => renderable.ShouldDraw(renderer);
        public void Draw(SharpRenderer renderer) => renderable.Draw(renderer);
        public bool SpecialBlendMode(SharpRenderer renderer) => renderable.SpecialBlendMode(renderer);
        public float GetDistanceFrom(Vector3 position) => renderable.GetDistanceFrom(position);
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => renderable.GetDistanceFrom(cameraPosition);
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public float? GetIntersectionPosition(SharpRenderer renderer, SharpDX.Ray ray) => renderable.GetIntersectionPosition(renderer, ray);
        public SharpDX.BoundingBox GetBoundingBox() => clickable != null ? clickable.GetBoundingBox() : default;
    }

    private sealed class DirectModelResourceBridge : IModelResourceAdapter
    {
        private readonly IAssetWithModel modelAsset;

        public DirectModelResourceBridge(IAssetWithModel modelAsset)
        {
            this.modelAsset = modelAsset;
        }

        public uint AssetID => modelAsset.assetID;
        public object TargetAsset => modelAsset;
        public string FileNameWithoutExtension => modelAsset.fileNameWithoutExtension;
        public Matrix TransformMatrix => modelAsset.TransformMatrix;

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) =>
            modelAsset.Draw(renderer, worldViewProjection, color, uvAnimOffset, isSelected);

        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
            modelAsset.GetRenderWareModelFile(rendererA);

        public bool SpecialBlendMode(SharpRenderer renderer) =>
            modelAsset.SpecialBlendMode(renderer);

        public void ApplyScale(Vector3 factor) =>
            modelAsset.ApplyScale(factor);
    }
}
