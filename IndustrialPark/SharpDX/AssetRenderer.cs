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
    private readonly HashSet<AssetLKIT> renderableLightKits;
    private readonly Dictionary<AssetLKIT, LightKitLight[]> normalizedLightKits;
    private readonly HashSet<AssetFOG> renderableFOGs;
    private readonly ConcurrentDictionary<uint, xJSPNodeInfo[]> jspInfoNodeInfo;

    internal int RenderableAssetsSnapshotRebuilds { get; private set; }
    internal int RenderableJSPsSnapshotRebuilds { get; private set; }

    public AssetRenderer(IRenderContext renderContext = null)
        : this(renderContext, null, null, null)
    {
    }

    internal AssetRenderer(
        IRenderContext renderContext,
        Func<uint, IEnumerable<Asset>> findWhoTargets,
        IAssetAdapterFactory adapterFactory = null,
        IArchiveContext archiveContext = null)
    {
        this.renderContext = renderContext;
        this.findWhoTargets = findWhoTargets ?? (static id => AssetService.FindWhoTargets(id));
        this.adapterFactory = adapterFactory ?? DefaultAssetAdapterFactory.Instance;
        this.archiveContext = archiveContext;
        modelAdapters = new ConcurrentDictionary<uint, IModelResourceAdapter>();
        renderingDictionary = new ConcurrentDictionary<uint, IAssetWithModel>();
        renderAdapters = new Dictionary<uint, IAssetRenderAdapter>();
        pickAdapters = new Dictionary<uint, IAssetPickAdapter>();
        renderableAssets = new HashSet<IRenderableAsset>();
        renderableJSPs = new LinkedList<AssetJSP>();
        renderableJspNodes = new Dictionary<AssetJSP, LinkedListNode<AssetJSP>>();
        renderAdaptersSnapshot = Array.Empty<IAssetRenderAdapter>();
        pickAdaptersSnapshot = Array.Empty<IAssetPickAdapter>();
        renderableAssetsSnapshot = Array.Empty<IRenderableAsset>();
        renderableJSPsSnapshot = Array.Empty<AssetJSP>();
        renderableLightKits = new HashSet<AssetLKIT>();
        normalizedLightKits = new Dictionary<AssetLKIT, LightKitLight[]>();
        renderableFOGs = new HashSet<AssetFOG>();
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
            AddJsp(jsp);
            return;
        }

        lock (renderAdapters)
        {
            renderAdapters[adapter.AssetID] = adapter;
            renderAdaptersDirty = true;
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
    }

    public void RemoveRenderAdapter(uint assetID)
    {
        IAssetRenderAdapter removed = null;
        lock (renderAdapters)
        {
            if (renderAdapters.Remove(assetID, out removed))
                renderAdaptersDirty = true;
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
    }

    public bool TryGetRenderAdapter(uint assetID, out IAssetRenderAdapter adapter)
    {
        lock (renderAdapters)
            return renderAdapters.TryGetValue(assetID, out adapter);
    }

    public bool TryGetPickAdapter(uint assetID, out IAssetPickAdapter adapter)
    {
        lock (pickAdapters)
            return pickAdapters.TryGetValue(assetID, out adapter);
    }

    public bool TryGetModelAdapter(uint assetID, out IModelResourceAdapter adapter) =>
        modelAdapters.TryGetValue(assetID, out adapter);

    public IModelResourceAdapter GetModelAdapter(uint assetID) =>
        modelAdapters.TryGetValue(assetID, out var adapter) ? adapter : null;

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

        box = default;
        return false;
    }

    public void AddAssetToRenderable(Asset asset)
    {
        if (asset == null)
            return;

        if (asset is AssetJSP jsp)
        {
            if (!PauseMatrixRecalculation)
                renderContext?.CalculateTransformation((IRenderableAsset)jsp);
            AddJsp(jsp);
            return;
        }

        var renderAdapter = adapterFactory.CreateRenderAdapter(asset, this, archiveContext ?? AssetServices.ArchiveContext);
        if (renderAdapter == null)
            return;

        var pickAdapter = adapterFactory.CreatePickAdapter(asset, renderAdapter);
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

    public void AddToRenderableAssets(IRenderableAsset renderable)
    {
        if (renderable == null)
            return;

        if (!PauseMatrixRecalculation)
            renderContext?.CalculateTransformation(renderable);

        if (renderable is AssetJSP jsp)
        {
            AddJsp(jsp);
            return;
        }

        var legacyAdapter = new LegacyRenderableAssetAdapter(renderable);
        lock (renderAdapters)
        {
            renderAdapters[legacyAdapter.AssetID] = legacyAdapter;
            renderAdaptersDirty = true;
        }

        if (legacyAdapter.IsClickable)
        {
            lock (pickAdapters)
            {
                pickAdapters[legacyAdapter.AssetID] = legacyAdapter;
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
                renderAdaptersDirty = true;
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

    private void AddJsp(AssetJSP jsp)
    {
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
        lock (renderableJSPs)
        {
            if (renderableJspNodes.Remove(jsp, out LinkedListNode<AssetJSP> existingNode))
            {
                renderableJSPs.Remove(existingNode);
                renderableJSPsDirty = true;
            }
        }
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
            jsp.CalculateTransformation(renderer);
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
            ReleaseObject(jsp, released);

        foreach (var modelAdapter in modelAdapters.Values)
            ReleaseTarget(modelAdapter, released);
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
        {
            if (jsp == null || !rebuilt.Add(jsp))
                continue;

            try
            {
                jsp.Setup(renderer);
                jsp.CalculateTransformation(renderer);
            }
            catch (SharpDXException ex) when (RenderLoopPolicy.IsDeviceLost(ex))
            {
                throw;
            }
            catch
            {
            }
        }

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

        modelAdapters.TryRemove(modelAdapter.AssetID, out _);
        if (modelAdapter.FileNameWithoutExtension != null)
            modelAdapters.TryRemove(new AssetID(modelAdapter.FileNameWithoutExtension), out _);

        renderingDictionary.TryRemove(modelAdapter.AssetID, out _);
        if (modelAdapter.FileNameWithoutExtension != null)
            renderingDictionary.TryRemove(new AssetID(modelAdapter.FileNameWithoutExtension), out _);
    }

    public void AddToRenderingDictionary(IAssetWithModel withModel)
    {
        if (withModel == null)
            return;

        bool registerAlias = withModel is Asset asset && asset.game >= GameVersion.Incredibles;
        AddModelAdapter(new LegacyModelResourceAdapter(withModel), registerAlias);
    }

    public void RemoveFromRenderingDictionary(IAssetWithModel withModel)
    {
        if (withModel == null)
            return;

        modelAdapters.TryRemove(withModel.assetID, out _);
        renderingDictionary.TryRemove(withModel.assetID, out _);
        if (withModel.fileNameWithoutExtension != null)
        {
            var alias = new AssetID(withModel.fileNameWithoutExtension);
            modelAdapters.TryRemove(alias, out _);
            renderingDictionary.TryRemove(alias, out _);
        }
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

        LightKitLight[] normalizedLights = NormalizeLightKitLights(lkit.Lights);
        lock (renderableLightKits)
        {
            renderableLightKits.Add(lkit);
            normalizedLightKits[lkit] = normalizedLights;
        }
        AssetLKIT.SceneLightKit = lkit;
    }

    public void RemoveFromRenderableLightKits(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        lock (renderableLightKits)
        {
            renderableLightKits.Remove(lkit);
            normalizedLightKits.Remove(lkit);
            AssetLKIT.SceneLightKit = renderableLightKits.LastOrDefault();
        }
    }

    internal IReadOnlyList<LightKitLight> GetNormalizedLights(AssetLKIT lkit)
    {
        if (lkit == null)
            return Array.Empty<LightKitLight>();

        lock (renderableLightKits)
            return normalizedLightKits.TryGetValue(lkit, out LightKitLight[] lights)
                ? lights
                : Array.Empty<LightKitLight>();
    }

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
        lock (renderableFOGs)
            renderableFOGs.Add(fog);
        if (renderContext != null)
            renderContext.Fog = fog;
    }

    public void RemoveFromRenderableFOGs(AssetFOG fog)
    {
        lock (renderableFOGs)
        {
            renderableFOGs.Remove(fog);
            if (renderContext != null)
                renderContext.Fog = renderableFOGs.LastOrDefault();
        }
    }

    public void AddToJspNodeInfos(uint id, xJSPNodeInfo[] info) =>
        jspInfoNodeInfo[id] = info;

    public void RemoveFromJspNodeInfos(uint id) =>
        jspInfoNodeInfo.TryRemove(id, out _);

    public xJSPNodeInfo[] GetFromJspNodeInfos(uint id) =>
        jspInfoNodeInfo.TryGetValue(id, out xJSPNodeInfo[] info) ? info : null;

    private void PipeInfoUpdate(AssetPIPT PIPT, bool isDisposing)
    {
        if (isDisposing)
            ResetModelBlendModes(PIPT.Entries.Select(e => (uint)e.Model));
        else
            UpdateModelBlendModes(PIPT.GetEntryDictionary());
    }

    private void UpdateModelBlendModes(Dictionary<uint, List<PipeInfo>> blendModes)
    {
        foreach (var k in blendModes.Keys)
            if (GetFromRenderingDictionary(k) is AssetMODL MODL)
                MODL.SetPipeline(blendModes[k]);
    }

    private void ResetModelBlendModes(IEnumerable<uint> assetIDs)
    {
        var models = assetIDs.Select(GetFromRenderingDictionary).OfType<AssetMODL>().ToList();
        foreach (var MODL in models)
            MODL.ResetPipeline();
    }

    private void LightKitUpdate(Archive archive, uint lkitID)
    {
        AssetLKIT.SceneLightKit = null;
        if (archive.TryGetAsset(lkitID, out AssetLKIT lkit))
            AddToRenderableLightKits(lkit);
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

    public void RegisterSubscriptions(Archive archive)
    {
        archive.Subscriber.SubscribeToAssetAdded((asset) =>
        {
            var effectiveContext = archiveContext ?? AssetServices.ArchiveContext;
            var renderAdapter = adapterFactory.CreateRenderAdapter(asset, this, effectiveContext);
            var pickAdapter = renderAdapter != null ? adapterFactory.CreatePickAdapter(asset, renderAdapter) : null;
            var modelAdapter = adapterFactory.CreateModelAdapter(asset);
            var setupAction = adapterFactory.CreateSetupAction(asset);

            if (renderAdapter != null)
                asset.PropertyChanged += _ => renderContext?.CalculateTransformation(renderAdapter);

            if (setupAction != null)
            {
                asset.PropertyChanged += _ => SetupAssetAdapter(asset, setupAction, renderAdapter, pickAdapter, modelAdapter);
                SetupAssetAdapter(asset, setupAction, renderAdapter, pickAdapter, modelAdapter);
            }
            else
            {
                if (modelAdapter != null)
                    AddModelAdapter(modelAdapter, asset.game >= GameVersion.Incredibles);
                if (renderAdapter != null)
                    AddRenderAdapter(renderAdapter, pickAdapter);
            }

            switch (asset)
            {
                case AssetPIPT PIPT:
                    PIPT.PipeInfoUpdate += isDisposing => PipeInfoUpdate(PIPT, isDisposing);
                    PipeInfoUpdate(PIPT, false);
                    break;
                case AssetENV ENV:
                    ENV.UpdateLightKit += lkitID => LightKitUpdate(archive, lkitID);
                    LightKitUpdate(archive, ENV.Object_LightKit);
                    break;
                case AssetFOG FOG:
                    if (FOG.Links.Any(l => l.EventSendBFBB == EventBFBB.On))
                        AddToRenderableFOGs(FOG);
                    break;
                case AssetLKIT LKIT:
                    AddToRenderableLightKits(LKIT);
                    break;
            }
        });

        archive.Subscriber.SubscribeToAssetRemoved((asset, isDisposing) =>
        {
            if (asset is AssetJSP jsp)
                RemoveJsp(jsp);
            else
                RemoveRenderAdapter(asset.assetID);

            if (modelAdapters.TryGetValue(asset.assetID, out var modelAdapter))
                RemoveModelAdapter(modelAdapter);

            switch (asset)
            {
                case AssetJSP_INFO jspinfo:
                    RemoveFromJspNodeInfos(jspinfo.assetID);
                    break;
                case AssetFOG fog:
                    RemoveFromRenderableFOGs(fog);
                    break;
                case AssetLKIT lkit:
                    RemoveFromRenderableLightKits(lkit);
                    break;
            }
        });
    }

    public Vector3 GetRayIntersectionPosition(SharpRenderer renderer, SharpDX.Ray ray, uint assetIdSkip = 0)
    {
        if (!PickingMath.TryNormalizeRay(ray, out SharpDX.Ray normalizedRay))
            return ray.Position + Vector3.Normalize(ray.Direction) * 3f;

        float? smallestDistance = null;

        foreach (IAssetPickAdapter pickAdapter in GetPickAdaptersSnapshot())
            CheckRayIntersection(pickAdapter, renderer, normalizedRay, assetIdSkip, ref smallestDistance);

        foreach (IAssetRenderAdapter renderAdapter in GetRenderAdaptersSnapshot())
        {
            if (renderAdapter is IAssetPickAdapter)
                continue;
            if (renderAdapter is LegacyRenderableAssetAdapter legacy)
                CheckRayIntersection(legacy, renderer, normalizedRay, assetIdSkip, ref smallestDistance);
        }

        foreach (AssetJSP jsp in GetRenderableJSPsSnapshot())
            CheckRayIntersection(jsp, renderer, normalizedRay, assetIdSkip, ref smallestDistance);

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

    private static void CheckRayIntersection(AssetJSP jsp, SharpRenderer renderer, SharpDX.Ray normalizedRay, uint assetIdSkip, ref float? smallestDistance)
    {
        if (jsp.assetID == assetIdSkip)
            return;

        SharpDX.BoundingBox box = jsp.GetBoundingBox();
        if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
            return;

        try
        {
            float? distance = jsp.GetIntersectionPosition(renderer, normalizedRay);
            if (distance != null && (smallestDistance == null || distance < smallestDistance))
                smallestDistance = distance;
        }
        catch { }
    }

    private static void CheckRayIntersection(IRenderableAsset ra, SharpRenderer renderer, SharpDX.Ray normalizedRay, uint assetIdSkip, ref float? smallestDistance)
    {
        if (ra.assetID == assetIdSkip)
            return;

        if (ra is IClickableAsset clickable)
        {
            SharpDX.BoundingBox box = clickable.GetBoundingBox();
            if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
                return;
        }

        try
        {
            float? distance = ra.GetIntersectionPosition(renderer, normalizedRay);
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

    internal bool TryResolveExportableModel(Asset v, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName)
    {
        modl = null;
        assetName = null;
        world = Matrix.Identity;
        skippedAssetName = null;

        Asset modelAsset;

        if (v is EntityAsset entity)
        {
            if (entity.isInvisible || entity.DontRender || entity is AssetTRIG)
                return false;

            if (entity is AssetPKUP pkup)
            {
                if (AssetPICK.pickEntries.ContainsKey(pkup.PickReferenceID))
                    modelAsset = (Asset)GetFromRenderingDictionary(pkup.PickReferenceID);
                else
                    return false;
            }
            else
                modelAsset = (Asset)GetFromRenderingDictionary(entity.Model);

            assetName = entity.assetName;
            world = TryGetRenderAdapter(entity.assetID, out var adapter) ? adapter.World : Matrix.Identity;
        }
        else if (v is DynaGObjectRing ring)
        {
            if (ring.isInvisible || DynaGObjectRing.dontRender)
                return false;

            modelAsset = (Asset)GetFromRenderingDictionary(DynaGObjectRingControl.RingModelAssetID);
            world = ring.world;
            assetName = ring.assetName;
        }
        else if (v is DynaEnemy enemySb)
        {
            if (enemySb.isInvisible || enemySb.DontRender)
                return false;

            modelAsset = (Asset)GetFromRenderingDictionary(enemySb.Model);
            world = enemySb.world;
            assetName = enemySb.assetName;
        }
        else
            return false;

        if (modelAsset == null)
        {
            skippedAssetName = string.IsNullOrEmpty(assetName) ? v.ToString() : assetName;
            return false;
        }

        if (modelAsset is AssetMINF minf)
        {
            if (minf.References == null || minf.References.Length == 0)
            {
                skippedAssetName = string.IsNullOrEmpty(assetName) ? v.ToString() : assetName;
                return false;
            }

            modelAsset = (Asset)GetFromRenderingDictionary(minf.References[0].Model);
            if (modelAsset == null)
            {
                skippedAssetName = string.IsNullOrEmpty(assetName) ? v.ToString() : assetName;
                return false;
            }
        }

        if (modelAsset is AssetMODL resolvedModel)
        {
            modl = resolvedModel;
            return true;
        }

        return false;
    }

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
            if (adapter.TargetAsset is not Asset v)
            {
                completed++;
                progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, string.Empty));
                continue;
            }

            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, v.assetName));
            try
            {
                if (!TryResolveExportableModel(v, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName))
                {
                    if (skippedAssetName != null)
                        skippedAssets.Add(skippedAssetName);
                    completed++;
                    progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, v.assetName));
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
                failedAssets.Add(v.ToString());
                warnings.Add($"Unable to export asset {v}: {e.Message}");
            }

            completed++;
            progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, v.assetName));
        }

        if (skippedAssets.Count > 0)
            warnings.Add("Unable to export the following assets due to missing models:\n" + string.Join("\n", skippedAssets));

        return new SceneExportResult(textureNamesList.ToArray(), failedAssets, skippedAssets, warnings);
    }

    internal IEnumerable<IRenderableAsset> GetSelectedJSPs()
    {
        foreach (var jsp in GetRenderableJSPsSnapshot())
            if (jsp.isSelected)
                yield return jsp;
    }
}
