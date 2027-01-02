using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using LegacyAsset = IndustrialPark.Assets.Asset;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

public sealed class AssetRendererRegistriesAndTeardownTests
{
    private sealed class RecordingRenderContext : IRenderContext
    {
        public SharpDevice Device => null;
        public ShaderResourceView WhiteDefault => null;
        public ITextureProvider TextureProvider => null;
        public SceneFogState? ActiveFogState { get; set; }
        public SharpMesh Cone => null;
        public SharpMesh Pyramid => null;
        public SharpMesh Torus => null;
        public SharpMesh Cube => null;
        public List<Vector3> ConeVertices => [];
        public List<Triangle> ConeTriangles => [];
        public List<Vector3> PyramidVertices => [];
        public List<Triangle> PyramidTriangles => [];
        public List<Vector3> TorusVertices => [];
        public List<Triangle> TorusTriangles => [];
        public List<Vector3> CubeVertices => [];
        public List<Triangle> CubeTriangles => [];

        public List<IAssetRenderAdapter> CalculatedAdapters { get; } = [];
        public List<Action<SharpRenderer>> SetupActions { get; } = [];

        public void CalculateTransformation(IRenderableAsset asset) { }
        public void CalculateTransformation(IAssetRenderAdapter adapter)
        {
            if (adapter != null)
                CalculatedAdapters.Add(adapter);
        }

        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> setupAction)
        {
            if (setupAction != null)
                SetupActions.Add(setupAction);
        }
    }

    private sealed class MultiModelRenderAdapter(uint assetId, Func<IEnumerable<uint>> modelIdsProvider)
        : IAssetRenderAdapter, IModelDependentRenderAdapter
    {
        public uint AssetID => assetId;
        public object TargetAsset => null;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public Matrix World => Matrix.Identity;
        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }

        public void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds)
        {
            foreach (uint id in modelIdsProvider())
                modelIds.Add(id);
        }
    }

    private sealed class StubAssetWithModel(uint id, string fileNameWithoutExtension = null) : IAssetWithModel
    {
        public uint assetID { get; } = id;
        public string fileNameWithoutExtension { get; set; } = fileNameWithoutExtension;
        public Matrix TransformMatrix => Matrix.Identity;
        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    private sealed class TrackingModelAdapter(
        uint assetId,
        string fileNameWithoutExtension = null,
        object targetAsset = null,
        Action onRelease = null,
        Func<AssetRenderer, AssetMODL> exportableModlResolver = null,
        Func<AssetRenderer, RenderWareModelFile> modelFileResolver = null) : IModelResourceAdapter, IGpuResourceOwner
    {
        public uint AssetID { get; } = assetId;
        public object TargetAsset { get; } = targetAsset;
        public string FileNameWithoutExtension { get; set; } = fileNameWithoutExtension;
        public Matrix TransformMatrix => Matrix.Identity;

        public int ReleaseCalls { get; private set; }
        public int RebuildCalls { get; private set; }
        public int ResetPipelineCalls { get; private set; }
        public int ModelLookupCalls { get; private set; }
        public List<IEnumerable<PipeInfo>> AppliedPipelines { get; } = [];

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA)
        {
            ModelLookupCalls++;
            return modelFileResolver?.Invoke(rendererA);
        }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => exportableModlResolver?.Invoke(renderer);
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public void SetPipeline(IEnumerable<PipeInfo> entries) => AppliedPipelines.Add(entries);
        public void ResetPipeline() => ResetPipelineCalls++;
        public void ReleaseGpuResources()
        {
            ReleaseCalls++;
            onRelease?.Invoke();
        }
        public void RebuildGpuResources(SharpRenderer renderer) => RebuildCalls++;
    }

    private sealed class ExportableReferenceRenderAdapter(uint assetId, uint modelAssetId, string assetName, Matrix world) : IAssetRenderAdapter
    {
        public uint AssetID => assetId;
        public object TargetAsset => null;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public Matrix World => world;
        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public bool TryGetExportableModel(AssetRenderer renderer, out uint resolvedModelAssetId, out string resolvedAssetName, out Matrix resolvedWorld)
        {
            resolvedModelAssetId = modelAssetId;
            resolvedAssetName = assetName;
            resolvedWorld = world;
            return true;
        }
    }

    private sealed class RecordingSceneDescriptor(uint assetId, Action<AssetRenderer, bool> onRemovedCallback = null) : ISceneDescriptor
    {
        public uint AssetID { get; } = assetId;
        public int AddedCount { get; private set; }
        public int RemovedCount { get; private set; }
        public List<bool> RemovedIsDisposingFlags { get; } = [];

        public void OnAdded(AssetRenderer renderer, Archive archive) => AddedCount++;

        public void OnRemoved(AssetRenderer renderer, bool isDisposing)
        {
            RemovedCount++;
            RemovedIsDisposingFlags.Add(isDisposing);
            onRemovedCallback?.Invoke(renderer, isDisposing);
        }
    }

    private sealed class DescriptorInjectingAdapterFactory(Func<AssetHost, ISceneDescriptor> descriptorFactory) : IAssetAdapterFactory
    {
        public IAssetRenderAdapter CreateRenderAdapter(LegacyAsset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext) =>
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(asset, assetRenderer, archiveContext);

        public IAssetRenderAdapter CreateRenderAdapter(AssetHost host, AssetRenderer assetRenderer, IArchiveContext archiveContext) =>
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, assetRenderer, archiveContext);

        public IAssetPickAdapter CreatePickAdapter(LegacyAsset asset, IAssetRenderAdapter renderAdapter) =>
            DefaultAssetAdapterFactory.Instance.CreatePickAdapter(asset, renderAdapter);

        public IAssetPickAdapter CreatePickAdapter(AssetHost host, IAssetRenderAdapter renderAdapter) =>
            DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);

        public IModelResourceAdapter CreateModelAdapter(LegacyAsset asset) =>
            DefaultAssetAdapterFactory.Instance.CreateModelAdapter(asset);

        public IModelResourceAdapter CreateModelAdapter(LegacyAsset asset, AssetRenderer assetRenderer) =>
            DefaultAssetAdapterFactory.Instance.CreateModelAdapter(asset, assetRenderer);

        public IModelResourceAdapter CreateModelAdapter(AssetHost host) =>
            DefaultAssetAdapterFactory.Instance.CreateModelAdapter(host);

        public IModelResourceAdapter CreateModelAdapter(AssetHost host, AssetRenderer assetRenderer) =>
            DefaultAssetAdapterFactory.Instance.CreateModelAdapter(host, assetRenderer);

        public Action<SharpRenderer> CreateSetupAction(LegacyAsset asset) =>
            DefaultAssetAdapterFactory.Instance.CreateSetupAction(asset);

        public Action<SharpRenderer> CreateSetupAction(AssetHost host) =>
            DefaultAssetAdapterFactory.Instance.CreateSetupAction(host);

        public ISceneDescriptor CreateSceneDescriptor(LegacyAsset asset) =>
            DefaultAssetAdapterFactory.Instance.CreateSceneDescriptor(asset);

        public ISceneDescriptor CreateSceneDescriptor(AssetHost host) =>
            descriptorFactory(host) ?? DefaultAssetAdapterFactory.Instance.CreateSceneDescriptor(host);
    }

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "REGISTRY_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetHost CreateEvilHopSimpleHost(string name, uint modelId)
    {
        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Scale = new System.Numerics.Vector3(1f, 1f, 1f)
        };
        simp.Physical.ModelId = new AssetId(modelId);
        return AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube);
    }

    private static (AssetHost Host, AssetSIMP Legacy) CreateLegacySimpleHost(string name, uint modelId)
    {
        var simp = new AssetSIMP(name, Vector3.Zero, AssetTemplate.Simple_Object);
        simp.SetGame(GameVersion.BFBB);
        simp.Model = modelId;
        return (AssetHost.FromLegacy(simp, Platform.GameCube), simp);
    }

    [Fact]
    public void RenderAdapterModelIndex_DeduplicatesModelIdsAndHandlesOverflowBeyondTwoIds()
    {
        var index = new RenderAdapterModelIndex();
        var renderer = new AssetRenderer();

        uint[] currentIds = [10u, 10u];
        var adapter1 = new MultiModelRenderAdapter(100u, () => currentIds);
        index.Update(adapter1.AssetID, adapter1, renderer);

        Assert.True(index.TryGetAdapterIds(10u, out var bucket10));
        Assert.Equal([100u], bucket10.ToArray());

        // >2 model IDs with duplicates (overflow path in IndexedModelIds.extra).
        currentIds = [10u, 20u, 30u, 20u, 40u, 10u];
        index.Update(adapter1.AssetID, adapter1, renderer);

        foreach (uint modelId in new[] { 10u, 20u, 30u, 40u })
        {
            Assert.True(index.TryGetAdapterIds(modelId, out var bucket));
            Assert.Equal([100u], bucket.ToArray());
        }

        // Same set in different order matches existing IndexedModelIds without corrupting buckets.
        currentIds = [40u, 30u, 20u, 10u];
        index.Update(adapter1.AssetID, adapter1, renderer);
        foreach (uint modelId in new[] { 10u, 20u, 30u, 40u })
        {
            Assert.True(index.TryGetAdapterIds(modelId, out var bucket));
            Assert.Equal([100u], bucket.ToArray());
        }

        // Replace with a smaller set removes stale buckets (30, 40).
        currentIds = [20u, 50u];
        index.Update(adapter1.AssetID, adapter1, renderer);
        Assert.False(index.TryGetAdapterIds(10u, out _));
        Assert.False(index.TryGetAdapterIds(30u, out _));
        Assert.False(index.TryGetAdapterIds(40u, out _));
        Assert.True(index.TryGetAdapterIds(20u, out var bucket20));
        Assert.Equal([100u], bucket20.ToArray());
        Assert.True(index.TryGetAdapterIds(50u, out var bucket50));
        Assert.Equal([100u], bucket50.ToArray());

        // Removing adapter cleans up all remaining buckets.
        index.Remove(adapter1.AssetID);
        Assert.False(index.TryGetAdapterIds(20u, out _));
        Assert.False(index.TryGetAdapterIds(50u, out _));
    }

    [Fact]
    public void RenderAdapterModelIndex_RentDependentAdapters_DeduplicatesPrimaryAndAliasMatches()
    {
        var index = new RenderAdapterModelIndex();
        var renderer = new AssetRenderer();

        var adapterPrimaryOnly = new MultiModelRenderAdapter(1u, () => [100u]);
        var adapterAliasOnly = new MultiModelRenderAdapter(2u, () => [200u]);
        var adapterBoth = new MultiModelRenderAdapter(3u, () => [100u, 200u]);

        var renderAdapters = new Dictionary<uint, IAssetRenderAdapter>
        {
            [1u] = adapterPrimaryOnly,
            [2u] = adapterAliasOnly,
            [3u] = adapterBoth
        };

        index.Update(1u, adapterPrimaryOnly, renderer);
        index.Update(2u, adapterAliasOnly, renderer);
        index.Update(3u, adapterBoth, renderer);

        int count = index.RentDependentAdapters(100u, 200u, renderAdapters, out var rented);
        try
        {
            Assert.Equal(3, count);
            uint[] matchedIds = rented.Take(count).Select(static a => a.AssetID).Order().ToArray();
            Assert.Equal([1u, 2u, 3u], matchedIds);
        }
        finally
        {
            Array.Clear(rented, 0, count);
            ArrayPool<IAssetRenderAdapter>.Shared.Return(rented);
        }

        int emptyCount = index.RentDependentAdapters(999u, 0u, renderAdapters, out var emptyRented);
        Assert.Equal(0, emptyCount);
        Assert.Null(emptyRented);
    }

    [Fact]
    public void ModelAdapterRegistry_HandlesAliasAddRemoveLookupCountsAndPiptDiffUpdates()
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new ModelAdapterRegistry(gpuResources);

        const uint modelId = 0x51000001u;
        const string aliasName = "registry_test_alias";
        uint aliasId = new AssetID(aliasName);

        var legacyModel = new StubAssetWithModel(modelId, aliasName);
        var adapter1 = new TrackingModelAdapter(modelId, aliasName, legacyModel);
        var adapter2 = new TrackingModelAdapter(modelId, aliasName, legacyModel);

        uint returnedAlias = registry.Add(adapter1, registerNameAlias: true);
        Assert.Equal(aliasId, returnedAlias);
        Assert.Equal(1, registry.Version);

        // TryPeekModelAdapter does not bump LookupCount; TryGetModelAdapter and GetModelAdapter do.
        Assert.True(registry.TryPeekModelAdapter(modelId, out var peeked));
        Assert.Same(adapter1, peeked);
        Assert.Equal(0, registry.LookupCount);

        Assert.True(registry.TryGetModelAdapter(aliasId, out var fetchedAlias));
        Assert.Same(adapter1, fetchedAlias);
        Assert.Same(adapter1, registry.GetModelAdapter(modelId));
        Assert.Equal(2, registry.LookupCount);
        Assert.Same(legacyModel, registry.GetFromRenderingDictionary(modelId));
        Assert.Same(legacyModel, registry.GetFromRenderingDictionary(aliasId));

        // Replacing adapter1 with adapter2 releases adapter1 GPU resources exactly once.
        registry.Add(adapter2, registerNameAlias: true);
        Assert.Equal(1, adapter1.ReleaseCalls);
        Assert.Equal(0, adapter2.ReleaseCalls);
        Assert.Equal(2, registry.Version);

        // PIPT diff updates apply and reset pipelines on matching model adapters.
        var pipeList = new List<PipeInfo> { new PipeInfoBFBB(GameVersion.BFBB) };
        var diff = new PiptStateDiff(
            ApplyModelEntries: new Dictionary<uint, List<PipeInfo>> { [modelId] = pipeList },
            ResetModelIds: [modelId]);
        registry.ApplyPiptDiff(diff);
        Assert.Equal(1, adapter2.ResetPipelineCalls);
        Assert.Same(pipeList, Assert.Single(adapter2.AppliedPipelines));

        // Removing via IAssetWithModel removes both primary and alias entries and releases GPU resources once.
        registry.Remove(legacyModel);
        Assert.Equal(1, adapter2.ReleaseCalls);
        Assert.Equal(3, registry.Version);
        Assert.False(registry.TryPeekModelAdapter(modelId, out _));
        Assert.False(registry.TryPeekModelAdapter(aliasId, out _));
        Assert.Null(registry.GetFromRenderingDictionary(modelId));
        Assert.Null(registry.GetFromRenderingDictionary(aliasId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModelAdapterRegistry_CrossAdapterAliasCollision_PreservesBothPrimaryAdaptersInEitherOrder(bool modlFirst)
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new ModelAdapterRegistry(gpuResources);

        const string sharedStem = "hero_shared_stem";
        uint modlId = new AssetID($"{sharedStem}.dff");
        uint minfId = new AssetID($"{sharedStem}.MINF");
        uint aliasId = new AssetID(sharedStem);

        var modlAsset = new StubAssetWithModel(modlId, sharedStem);
        var minfAsset = new StubAssetWithModel(minfId, sharedStem);
        var modlAdapter = new TrackingModelAdapter(modlId, sharedStem, modlAsset);
        var minfAdapter = new TrackingModelAdapter(minfId, sharedStem, minfAsset);

        TrackingModelAdapter first = modlFirst ? modlAdapter : minfAdapter;
        TrackingModelAdapter second = modlFirst ? minfAdapter : modlAdapter;
        StubAssetWithModel secondAsset = modlFirst ? minfAsset : modlAsset;

        Assert.Equal(aliasId, registry.Add(first, registerNameAlias: true));
        Assert.Equal(aliasId, registry.Add(second, registerNameAlias: true));

        // Alias overwrite must never dispose the displaced primary adapter.
        Assert.Equal(0, first.ReleaseCalls);
        Assert.Equal(0, second.ReleaseCalls);

        // Both primaries stay live under their own AssetIDs; alias resolves to latest writer.
        Assert.True(registry.TryPeekModelAdapter(modlId, out var resolvedModl));
        Assert.Same(modlAdapter, resolvedModl);
        Assert.True(registry.TryPeekModelAdapter(minfId, out var resolvedMinf));
        Assert.Same(minfAdapter, resolvedMinf);
        Assert.True(registry.TryPeekModelAdapter(aliasId, out var resolvedAlias));
        Assert.Same(second, resolvedAlias);
        Assert.Same(modlAsset, registry.GetFromRenderingDictionary(modlId));
        Assert.Same(minfAsset, registry.GetFromRenderingDictionary(minfId));
        Assert.Same(secondAsset, registry.GetFromRenderingDictionary(aliasId));

        // Values contains primary adapters only (visited once each).
        Assert.Equal(2, registry.Values.Count);
        Assert.Contains(modlAdapter, registry.Values);
        Assert.Contains(minfAdapter, registry.Values);

        // Removing the first adapter disposes only the first and does not clobber the second's alias.
        registry.Remove(first);
        Assert.Equal(1, first.ReleaseCalls);
        Assert.Equal(0, second.ReleaseCalls);
        Assert.False(registry.TryPeekModelAdapter(first.AssetID, out _));
        Assert.True(registry.TryPeekModelAdapter(second.AssetID, out var stillLiveSecond));
        Assert.Same(second, stillLiveSecond);
        Assert.True(registry.TryPeekModelAdapter(aliasId, out var stillLiveAlias));
        Assert.Same(second, stillLiveAlias);
        Assert.Same(secondAsset, registry.GetFromRenderingDictionary(aliasId));

        // Removing the second adapter disposes it and clears the alias.
        registry.Remove(second);
        Assert.Equal(1, second.ReleaseCalls);
        Assert.False(registry.TryPeekModelAdapter(second.AssetID, out _));
        Assert.False(registry.TryPeekModelAdapter(aliasId, out _));
        Assert.Null(registry.GetFromRenderingDictionary(aliasId));
        Assert.Empty(registry.Values);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModelAdapterRegistry_PairedModlAndMinfWithSharedStem_PreservesLiveGpuModelInRegistry(bool modlFirst)
    {
        using var renderer = new AssetRenderer { PauseMatrixRecalculation = true };

        const string sharedStem = "incredibles_paired_model";
        var modl = new AssetMODL($"{sharedStem}.dff", []);
        modl.SetGame(GameVersion.Incredibles);
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(BKDRHash.Calculate($"{sharedStem}.MINF")),
            Name = $"{sharedStem}.MINF"
        };
        var minfHost = AssetHost.FromEvilHop(minf, GameVersion.Incredibles, Platform.GameCube);

        var modlAdapter = new ModlModelResourceAdapter(modl, renderer.GpuResources);
        var minfAdapter = new EvilHopMinfModelResourceAdapter(minfHost, minf);

        var gpuModel = (RenderWareModelFile)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        renderer.GpuResources.SetModel(modl.assetID, gpuModel);

        if (modlFirst)
        {
            renderer.AddModelAdapter(modlAdapter, registerNameAlias: true);
            renderer.AddModelAdapter(minfAdapter, registerNameAlias: true);
        }
        else
        {
            renderer.AddModelAdapter(minfAdapter, registerNameAlias: true);
            renderer.AddModelAdapter(modlAdapter, registerNameAlias: true);
        }

        // The MODL's RenderWareModelFile must remain live in GpuResourceRegistry regardless of load order.
        Assert.Same(gpuModel, renderer.GpuResources.PeekModel(modl.assetID));
        Assert.True(renderer.TryGetModelAdapter(modl.assetID, out var resolvedModl));
        Assert.Same(modlAdapter, resolvedModl);
        Assert.True(renderer.TryGetModelAdapter(minfHost.AssetID, out var resolvedMinf));
        Assert.Same(minfAdapter, resolvedMinf);

        // Removing the MINF must not dispose the MODL's GPU model.
        renderer.RemoveModelAdapter(minfAdapter);
        Assert.Same(gpuModel, renderer.GpuResources.PeekModel(modl.assetID));

        // Removing the MODL disposes its owned GPU model.
        renderer.RemoveModelAdapter(modlAdapter);
        Assert.Null(renderer.GpuResources.PeekModel(modl.assetID));
    }

    [Fact]
    public void ModelAdapterRegistry_PrimaryReplacement_WithDifferentStemOrAliasDisabled_EvictsOldAliasAndDisposesOldPrimary()
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new ModelAdapterRegistry(gpuResources);

        const uint modelId = 0x52000001u;
        const string stem1 = "old_primary_stem";
        const string stem2 = "new_primary_stem";
        uint alias1 = new AssetID(stem1);
        uint alias2 = new AssetID(stem2);

        var asset1 = new StubAssetWithModel(modelId, stem1);
        var asset2 = new StubAssetWithModel(modelId, stem2);
        var asset3 = new StubAssetWithModel(modelId, "unused_stem");

        var adapter1 = new TrackingModelAdapter(modelId, stem1, asset1);
        var adapter2 = new TrackingModelAdapter(modelId, stem2, asset2);
        var adapter3 = new TrackingModelAdapter(modelId, "unused_stem", asset3);

        registry.Add(adapter1, registerNameAlias: true);
        Assert.True(registry.TryPeekModelAdapter(alias1, out _));
        Assert.Same(asset1, registry.GetFromRenderingDictionary(alias1));

        // Replace with different stem: old alias evicted, new alias registered, adapter1 disposed once.
        Assert.Equal(alias2, registry.Add(adapter2, registerNameAlias: true));
        Assert.Equal(1, adapter1.ReleaseCalls);
        Assert.Equal(0, adapter2.ReleaseCalls);
        Assert.False(registry.TryPeekModelAdapter(alias1, out _));
        Assert.Null(registry.GetFromRenderingDictionary(alias1));
        Assert.True(registry.TryPeekModelAdapter(alias2, out var resolvedAlias2));
        Assert.Same(adapter2, resolvedAlias2);
        Assert.Same(asset2, registry.GetFromRenderingDictionary(alias2));

        // Replace with registerNameAlias: false: previous alias evicted, adapter2 disposed once.
        Assert.Equal(0u, registry.Add(adapter3, registerNameAlias: false));
        Assert.Equal(1, adapter2.ReleaseCalls);
        Assert.Equal(0, adapter3.ReleaseCalls);
        Assert.False(registry.TryPeekModelAdapter(alias2, out _));
        Assert.Null(registry.GetFromRenderingDictionary(alias2));
        Assert.True(registry.TryPeekModelAdapter(modelId, out var resolvedPrimary));
        Assert.Same(adapter3, resolvedPrimary);
        Assert.Same(asset3, registry.GetFromRenderingDictionary(modelId));
    }

    [Fact]
    public void ModelAdapterRegistry_SameInstanceRenameReRegistration_EvictsOldAliasWithoutDisposing()
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new ModelAdapterRegistry(gpuResources);

        const uint modelId = 0x52000002u;
        const string initialStem = "rename_before";
        const string renamedStem = "rename_after";
        uint initialAlias = new AssetID(initialStem);
        uint renamedAlias = new AssetID(renamedStem);

        var modelAsset = new StubAssetWithModel(modelId, initialStem);
        var adapter = new TrackingModelAdapter(modelId, initialStem, modelAsset);

        Assert.Equal(initialAlias, registry.Add(adapter, registerNameAlias: true));
        Assert.True(registry.TryPeekModelAdapter(initialAlias, out _));
        Assert.Same(modelAsset, registry.GetFromRenderingDictionary(initialAlias));

        // Mutate name on same instance and re-register.
        adapter.FileNameWithoutExtension = renamedStem;
        modelAsset.fileNameWithoutExtension = renamedStem;
        Assert.Equal(renamedAlias, registry.Add(adapter, registerNameAlias: true));

        Assert.Equal(0, adapter.ReleaseCalls);
        Assert.False(registry.TryPeekModelAdapter(initialAlias, out _));
        Assert.Null(registry.GetFromRenderingDictionary(initialAlias));
        Assert.True(registry.TryPeekModelAdapter(renamedAlias, out var resolvedRenamed));
        Assert.Same(adapter, resolvedRenamed);
        Assert.Same(modelAsset, registry.GetFromRenderingDictionary(renamedAlias));

        // Re-registering same instance with registerNameAlias: false evicts the tracked alias without disposing.
        Assert.Equal(0u, registry.Add(adapter, registerNameAlias: false));
        Assert.Equal(0, adapter.ReleaseCalls);
        Assert.False(registry.TryPeekModelAdapter(renamedAlias, out _));
        Assert.Null(registry.GetFromRenderingDictionary(renamedAlias));
        Assert.True(registry.TryPeekModelAdapter(modelId, out var resolvedPrimary));
        Assert.Same(adapter, resolvedPrimary);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModelAdapterRegistry_RemoveAfterRename_EvictsTrackedAliasSymmetrically(bool removeViaAdapter)
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new ModelAdapterRegistry(gpuResources);

        const uint modelId = 0x52000003u;
        const string registeredStem = "registered_before_rename";
        const string mutatedStem = "mutated_after_registration";
        uint registeredAlias = new AssetID(registeredStem);
        uint mutatedAlias = new AssetID(mutatedStem);

        var modelAsset = new StubAssetWithModel(modelId, registeredStem);
        var adapter = new TrackingModelAdapter(modelId, registeredStem, modelAsset);

        // Add another adapter owning mutatedAlias to confirm Remove does not touch unrelated aliases.
        var bystanderAsset = new StubAssetWithModel(0x52000099u, mutatedStem);
        var bystanderAdapter = new TrackingModelAdapter(0x52000099u, mutatedStem, bystanderAsset);

        registry.Add(adapter, registerNameAlias: true);
        registry.Add(bystanderAdapter, registerNameAlias: true);

        // Rename without re-registering, then remove.
        adapter.FileNameWithoutExtension = mutatedStem;
        modelAsset.fileNameWithoutExtension = mutatedStem;

        int versionBeforeRemove = registry.Version;
        if (removeViaAdapter)
            registry.Remove(adapter);
        else
            registry.Remove(modelAsset);

        Assert.Equal(versionBeforeRemove + 1, registry.Version);
        Assert.Equal(1, adapter.ReleaseCalls);
        Assert.Equal(0, bystanderAdapter.ReleaseCalls);

        Assert.False(registry.TryPeekModelAdapter(modelId, out _));
        Assert.False(registry.TryPeekModelAdapter(registeredAlias, out _));
        Assert.Null(registry.GetFromRenderingDictionary(modelId));
        Assert.Null(registry.GetFromRenderingDictionary(registeredAlias));

        // Bystander's alias and primary stay intact.
        Assert.True(registry.TryPeekModelAdapter(mutatedAlias, out var resolvedBystanderAlias));
        Assert.Same(bystanderAdapter, resolvedBystanderAlias);
        Assert.Same(bystanderAsset, registry.GetFromRenderingDictionary(mutatedAlias));

        // Second removal is a safe no-op.
        int versionAfterFirstRemove = registry.Version;
        if (removeViaAdapter)
            registry.Remove(adapter);
        else
            registry.Remove(modelAsset);

        Assert.Equal(versionAfterFirstRemove, registry.Version);
        Assert.Equal(1, adapter.ReleaseCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModelAdapterRegistry_PrimaryTakesPrecedenceOverAlias_AcrossAllLookups(bool primaryFirst)
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new ModelAdapterRegistry(gpuResources);

        const string collidingName = "primary_vs_alias_key";
        uint collidingKey = new AssetID(collidingName);
        const uint otherPrimaryId = 0x52000010u;

        var primaryAsset = new StubAssetWithModel(collidingKey, collidingName);
        var aliasOwnerAsset = new StubAssetWithModel(otherPrimaryId, collidingName);

        var primaryAdapter = new TrackingModelAdapter(collidingKey, collidingName, primaryAsset);
        var aliasOwnerAdapter = new TrackingModelAdapter(otherPrimaryId, collidingName, aliasOwnerAsset);

        if (primaryFirst)
        {
            registry.Add(primaryAdapter, registerNameAlias: true);
            registry.Add(aliasOwnerAdapter, registerNameAlias: true);
        }
        else
        {
            registry.Add(aliasOwnerAdapter, registerNameAlias: true);
            registry.Add(primaryAdapter, registerNameAlias: true);
        }

        Assert.Equal(0, primaryAdapter.ReleaseCalls);
        Assert.Equal(0, aliasOwnerAdapter.ReleaseCalls);

        Assert.True(registry.TryPeekModelAdapter(collidingKey, out var peeked));
        Assert.Same(primaryAdapter, peeked);
        Assert.True(registry.TryGetModelAdapter(collidingKey, out var fetched));
        Assert.Same(primaryAdapter, fetched);
        Assert.Same(primaryAdapter, registry.GetModelAdapter(collidingKey));
        Assert.Same(primaryAsset, registry.GetFromRenderingDictionary(collidingKey));

        _ = registry.GetModelFromRenderingDictionary(collidingKey, renderer: null, visited: null);
        Assert.Equal(1, primaryAdapter.ModelLookupCalls);
        Assert.Equal(0, aliasOwnerAdapter.ModelLookupCalls);

        // Once the primary is removed, lookups fall back to the alias owner.
        registry.Remove(primaryAdapter);
        Assert.Equal(1, primaryAdapter.ReleaseCalls);
        Assert.Equal(0, aliasOwnerAdapter.ReleaseCalls);
        Assert.True(registry.TryPeekModelAdapter(collidingKey, out var fallback));
        Assert.Same(aliasOwnerAdapter, fallback);
        Assert.Same(aliasOwnerAsset, registry.GetFromRenderingDictionary(collidingKey));
    }

    [Fact]
    public void ModelAdapterRegistry_ReleaseGpuResources_IsInvokedOutsideMutationLock()
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new ModelAdapterRegistry(gpuResources);

        const uint modelId = 0x52000020u;
        const uint probeId = 0x52000021u;
        bool crossThreadMutationCompletedOnReplace = false;
        bool crossThreadMutationCompletedOnRemove = false;

        var probeAdapter = new TrackingModelAdapter(probeId, "probe_stem");

        var adapter1 = new TrackingModelAdapter(
            modelId,
            "lock_test_1",
            onRelease: () =>
            {
                var task = Task.Run(() =>
                {
                    registry.Add(probeAdapter, registerNameAlias: true);
                    Assert.True(registry.TryPeekModelAdapter(probeId, out var found));
                    Assert.Same(probeAdapter, found);
                });
                crossThreadMutationCompletedOnReplace = task.Wait(TimeSpan.FromSeconds(5));
            });

        var adapter2 = new TrackingModelAdapter(
            modelId,
            "lock_test_2",
            onRelease: () =>
            {
                var task = Task.Run(() =>
                {
                    registry.Remove(probeAdapter);
                    Assert.False(registry.TryPeekModelAdapter(probeId, out _));
                });
                crossThreadMutationCompletedOnRemove = task.Wait(TimeSpan.FromSeconds(5));
            });

        registry.Add(adapter1, registerNameAlias: true);
        registry.Add(adapter2, registerNameAlias: true);
        Assert.True(crossThreadMutationCompletedOnReplace);

        registry.Remove(adapter2);
        Assert.True(crossThreadMutationCompletedOnRemove);
    }

    [Fact]
    public async Task ModelAdapterRegistry_ConcurrentAliasReadsAndWrites_CompleteWithoutExceptions()
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new ModelAdapterRegistry(gpuResources);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        Task writer = Task.Run(() =>
        {
            for (uint i = 0; i < 400 && !cts.IsCancellationRequested; i++)
            {
                string stem = "concurrent_stem_" + (i % 16);
                uint id = 0x53000000u + (i % 32);
                var asset = new StubAssetWithModel(id, stem);
                var adapter = new TrackingModelAdapter(id, stem, asset);
                registry.Add(adapter, registerNameAlias: (i & 1) == 0);
                if ((i % 3) == 0)
                    registry.Remove(adapter);
            }
        }, cts.Token);

        Task[] readers = Enumerable.Range(0, 4).Select(readerIndex => Task.Run(() =>
        {
            for (uint iter = 0; iter < 500 && !cts.IsCancellationRequested; iter++)
            {
                uint primaryId = 0x53000000u + ((iter + (uint)readerIndex) % 32);
                uint aliasId = new AssetID("concurrent_stem_" + ((iter + (uint)readerIndex) % 16));
                _ = registry.TryPeekModelAdapter(primaryId, out _);
                _ = registry.TryGetModelAdapter(aliasId, out _);
                _ = registry.GetModelAdapter(primaryId);
                _ = registry.GetFromRenderingDictionary(aliasId);
                _ = registry.GetModelFromRenderingDictionary(aliasId, renderer: null, visited: null);
                _ = registry.Values.Count;
            }
        }, cts.Token)).ToArray();

        await Task.WhenAll(readers.Append(writer));
    }

    [Fact]
    public void SceneExportService_ResolvesPrimaryAndAliasModelsWithPrimaryPrecedence()
    {
        using var renderer = new AssetRenderer();

        const string primaryName = "export_primary.dff";
        const string aliasOnlyStem = "export_alias_only";
        const string collidingStem = "export_colliding_stem";
        uint collidingKey = new AssetID(collidingStem);

        var primaryModl = new AssetMODL(primaryName, []);
        var aliasOnlyModl = new AssetMODL($"{aliasOnlyStem}.dff", []);
        var collidingPrimaryModl = new AssetMODL(collidingStem, []);
        var collidingAliasModl = new AssetMODL($"{collidingStem}.dff", []);

        renderer.AddModelAdapter(
            new TrackingModelAdapter(primaryModl.assetID, primaryModl.fileNameWithoutExtension, primaryModl, exportableModlResolver: _ => primaryModl),
            registerNameAlias: true);
        renderer.AddModelAdapter(
            new TrackingModelAdapter(aliasOnlyModl.assetID, aliasOnlyStem, aliasOnlyModl, exportableModlResolver: _ => aliasOnlyModl),
            registerNameAlias: true);
        renderer.AddModelAdapter(
            new TrackingModelAdapter(collidingAliasModl.assetID, collidingStem, collidingAliasModl, exportableModlResolver: _ => collidingAliasModl),
            registerNameAlias: true);
        renderer.AddModelAdapter(
            new TrackingModelAdapter(collidingKey, collidingStem, collidingPrimaryModl, exportableModlResolver: _ => collidingPrimaryModl),
            registerNameAlias: true);

        int lookupCountBefore = renderer.ModelAdapterLookupCount;

        // Primary lookup succeeds.
        var primaryRef = new ExportableReferenceRenderAdapter(1u, primaryModl.assetID, "inst_primary", Matrix.Identity);
        Assert.True(renderer.TryResolveExportableModel(primaryRef, out var resolvedPrimary, out string primaryAssetName, out _, out string primarySkipped));
        Assert.Same(primaryModl, resolvedPrimary);
        Assert.Equal("inst_primary", primaryAssetName);
        Assert.Null(primarySkipped);

        // Name-alias fallback lookup succeeds.
        var aliasRef = new ExportableReferenceRenderAdapter(2u, new AssetID(aliasOnlyStem), "inst_alias", Matrix.Identity);
        Assert.True(renderer.TryResolveExportableModel(aliasRef, out var resolvedAlias, out string aliasAssetName, out _, out string aliasSkipped));
        Assert.Same(aliasOnlyModl, resolvedAlias);
        Assert.Equal("inst_alias", aliasAssetName);
        Assert.Null(aliasSkipped);

        // Primary takes precedence over alias when keys collide.
        var collidingRef = new ExportableReferenceRenderAdapter(3u, collidingKey, "inst_colliding", Matrix.Identity);
        Assert.True(renderer.TryResolveExportableModel(collidingRef, out var resolvedColliding, out _, out _, out string collidingSkipped));
        Assert.Same(collidingPrimaryModl, resolvedColliding);
        Assert.Null(collidingSkipped);

        // Missing model reports skippedAssetName.
        var missingRef = new ExportableReferenceRenderAdapter(4u, 0xDEADBEEFu, "inst_missing", Matrix.Identity);
        Assert.False(renderer.TryResolveExportableModel(missingRef, out var resolvedMissing, out _, out _, out string missingSkipped));
        Assert.Null(resolvedMissing);
        Assert.Equal("inst_missing", missingSkipped);

        // SceneExportService peeks without mutating ModelAdapterLookupCount.
        Assert.Equal(lookupCountBefore, renderer.ModelAdapterLookupCount);
    }

    [Fact]
    public void RegisterSubscriptions_DuplicateRegistration_DoesNotDuplicateHandlers()
    {
        var renderContext = new RecordingRenderContext();
        var descriptors = new List<RecordingSceneDescriptor>();
        var factory = new DescriptorInjectingAdapterFactory(host =>
        {
            var descriptor = new RecordingSceneDescriptor(host.AssetID);
            descriptors.Add(descriptor);
            return descriptor;
        });

        using var renderer = new AssetRenderer(renderContext, findWhoTargets: null, adapterFactory: factory);
        var archive = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive);
            renderer.RegisterSubscriptions(archive);

            var host = CreateEvilHopSimpleHost("DUP_REG_SIMP", 0x61000001u);
            archive.AddNewAssetHost(host, 0);

            Assert.Single(descriptors);
            Assert.Equal(1, descriptors[0].AddedCount);
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(host.AssetID));

            renderContext.CalculatedAdapters.Clear();
            host.NotifyAssetChanged();
            Assert.Single(renderContext.CalculatedAdapters);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void UnregisterSubscriptions_DetachesArchiveAndPropertyHandlersAndInvokesOnRemovedOutsideLock()
    {
        var renderContext = new RecordingRenderContext();
        bool reenteredWithoutDeadlock = false;
        RecordingSceneDescriptor createdDescriptor = null;

        var factory = new DescriptorInjectingAdapterFactory(host =>
        {
            createdDescriptor = new RecordingSceneDescriptor(host.AssetID, (r, _) =>
            {
                // Re-entering on another thread verifies _subscriptionLock is NOT held during OnRemoved.
                var probe = Task.Run(() => r.GetActiveSubscriptionCount(host.AssetID));
                Assert.True(probe.Wait(TimeSpan.FromSeconds(5)));
                reenteredWithoutDeadlock = probe.Result == 0;
            });
            return createdDescriptor;
        });

        using var renderer = new AssetRenderer(renderContext, findWhoTargets: null, adapterFactory: factory);
        var archive = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive);

            var evilHost = CreateEvilHopSimpleHost("UNREG_EVIL_SIMP", 0x62000001u);
            var (legacyHost, legacySimp) = CreateLegacySimpleHost("UNREG_LEGACY_SIMP", 0x62000002u);
            archive.AddNewAssetHost(evilHost, 0);
            archive.AddNewAssetHost(legacyHost, 0);

            Assert.Equal(1, renderer.GetActiveSubscriptionCount(evilHost.AssetID));
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(legacyHost.AssetID));

            renderer.UnregisterSubscriptions(archive);

            Assert.True(reenteredWithoutDeadlock);
            Assert.NotNull(createdDescriptor);
            Assert.Equal(1, createdDescriptor.RemovedCount);
            Assert.Equal([true], createdDescriptor.RemovedIsDisposingFlags);
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(evilHost.AssetID));
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(legacyHost.AssetID));

            // Property changes after UnregisterSubscriptions must no longer trigger recalculation.
            renderContext.CalculatedAdapters.Clear();
            evilHost.NotifyAssetChanged();
            legacySimp.InvokePropertyChanged(false);
            Assert.Empty(renderContext.CalculatedAdapters);

            // Adding new hosts to the unregistered archive must not attach subscriptions or adapters.
            var afterUnregHost = CreateEvilHopSimpleHost("UNREG_AFTER_SIMP", 0x62000003u);
            archive.AddNewAssetHost(afterUnregHost, 0);
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(afterUnregHost.AssetID));
            Assert.False(renderer.TryGetRenderAdapter(afterUnregHost.AssetID, out _));

            // Calling UnregisterSubscriptions again is a safe no-op.
            renderer.UnregisterSubscriptions(archive);
            Assert.Equal(1, createdDescriptor.RemovedCount);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void Dispose_IsIdempotentDetachesSubscriptionsOutsideLockAndReleasesGpuResources()
    {
        var renderContext = new RecordingRenderContext();
        bool crossThreadProbeSucceeded = false;
        RecordingSceneDescriptor descriptor = null;

        var factory = new DescriptorInjectingAdapterFactory(host =>
        {
            descriptor = new RecordingSceneDescriptor(host.AssetID, (r, _) =>
            {
                // Re-entrant Dispose and cross-thread count read must not deadlock.
                r.Dispose();
                var probe = Task.Run(() => r.GetActiveSubscriptionCount(host.AssetID));
                Assert.True(probe.Wait(TimeSpan.FromSeconds(5)));
                crossThreadProbeSucceeded = probe.Result == 0;
            });
            return descriptor;
        });

        var renderer = new AssetRenderer(renderContext, findWhoTargets: null, adapterFactory: factory);
        var modelAdapter = new TrackingModelAdapter(0x63000001u);
        renderer.AddModelAdapter(modelAdapter);

        var archive = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive);
            var host = CreateEvilHopSimpleHost("DISPOSE_TEST_SIMP", 0x63000001u);
            archive.AddNewAssetHost(host, 0);

            renderer.Dispose();
            renderer.Dispose();

            Assert.True(crossThreadProbeSucceeded);
            Assert.NotNull(descriptor);
            Assert.Equal(1, descriptor.RemovedCount);
            Assert.Equal([true], descriptor.RemovedIsDisposingFlags);
            Assert.Equal(1, modelAdapter.ReleaseCalls);
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(host.AssetID));

            // Property changes and new hosts after Dispose must not be processed.
            renderContext.CalculatedAdapters.Clear();
            host.NotifyAssetChanged();
            Assert.Empty(renderContext.CalculatedAdapters);

            var postDisposeHost = CreateEvilHopSimpleHost("POST_DISPOSE_SIMP", 0x63000002u);
            archive.AddNewAssetHost(postDisposeHost, 0);
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(postDisposeHost.AssetID));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ReleaseGpuResources_KeepsArchiveSubscriptionsAttachedForDeviceLossRecovery()
    {
        var renderContext = new RecordingRenderContext();
        using var renderer = new AssetRenderer(renderContext);
        var modelAdapter = new TrackingModelAdapter(0x64000001u);
        renderer.AddModelAdapter(modelAdapter);

        var archive = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive);

            var host1 = CreateEvilHopSimpleHost("RECOVERY_SIMP_1", 0x64000001u);
            archive.AddNewAssetHost(host1, 0);
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(host1.AssetID));

            // Simulate DXGI device loss GPU resource release.
            renderer.ReleaseGpuResources();
            Assert.Equal(1, modelAdapter.ReleaseCalls);

            // Subscriptions must remain attached: property changes and new hosts stay synced.
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(host1.AssetID));
            renderContext.CalculatedAdapters.Clear();
            host1.NotifyAssetChanged();
            Assert.Single(renderContext.CalculatedAdapters);

            var host2 = CreateEvilHopSimpleHost("RECOVERY_SIMP_2", 0x64000001u);
            archive.AddNewAssetHost(host2, 0);
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(host2.AssetID));
            Assert.True(renderer.TryGetRenderAdapter(host2.AssetID, out _));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void SharpRenderer_Dispose_DetachesAssetRendererSubscriptions()
    {
        var sharpRenderer = new SharpRenderer();
        var archive = CreateHeadlessArchive();
        try
        {
            sharpRenderer.Assets.RegisterSubscriptions(archive);
            var host1 = CreateEvilHopSimpleHost("SHARP_DISPOSE_1", 0x65000001u);
            archive.AddNewAssetHost(host1, 0);
            Assert.Equal(1, sharpRenderer.Assets.GetActiveSubscriptionCount(host1.AssetID));

            sharpRenderer.Dispose();

            Assert.Equal(0, sharpRenderer.Assets.GetActiveSubscriptionCount(host1.AssetID));

            var host2 = CreateEvilHopSimpleHost("SHARP_DISPOSE_2", 0x65000002u);
            archive.AddNewAssetHost(host2, 0);
            Assert.Equal(0, sharpRenderer.Assets.GetActiveSubscriptionCount(host2.AssetID));
            Assert.False(sharpRenderer.Assets.TryGetRenderAdapter(host2.AssetID, out _));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void UnregisterSubscriptions_LeavesSiblingArchivesAndSharedAssetIdCountsIntact()
    {
        var renderContext = new RecordingRenderContext();
        var descriptorsByHost = new Dictionary<AssetHost, RecordingSceneDescriptor>(ReferenceEqualityComparer.Instance);
        var factory = new DescriptorInjectingAdapterFactory(host =>
        {
            var descriptor = new RecordingSceneDescriptor(host.AssetID);
            descriptorsByHost[host] = descriptor;
            return descriptor;
        });

        using var renderer = new AssetRenderer(renderContext, findWhoTargets: null, adapterFactory: factory);
        var archiveA = CreateHeadlessArchive();
        var archiveB = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archiveA);
            renderer.RegisterSubscriptions(archiveB);

            var uniqueHostA = CreateEvilHopSimpleHost("SIBLING_UNIQUE_A", 0x66000001u);
            var uniqueHostB = CreateEvilHopSimpleHost("SIBLING_UNIQUE_B", 0x66000002u);
            var sharedHostA = CreateEvilHopSimpleHost("SIBLING_SHARED", 0x66000003u);
            var sharedHostB = CreateEvilHopSimpleHost("SIBLING_SHARED", 0x66000003u);

            archiveA.AddNewAssetHost(uniqueHostA, 0);
            archiveA.AddNewAssetHost(sharedHostA, 0);
            archiveB.AddNewAssetHost(uniqueHostB, 0);
            archiveB.AddNewAssetHost(sharedHostB, 0);

            Assert.Equal(1, renderer.GetActiveSubscriptionCount(uniqueHostA.AssetID));
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(uniqueHostB.AssetID));
            Assert.Equal(2, renderer.GetActiveSubscriptionCount(sharedHostA.AssetID));

            renderer.UnregisterSubscriptions(archiveA);

            Assert.Equal(0, renderer.GetActiveSubscriptionCount(uniqueHostA.AssetID));
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(uniqueHostB.AssetID));
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(sharedHostB.AssetID));

            Assert.Equal(1, descriptorsByHost[uniqueHostA].RemovedCount);
            Assert.Equal(1, descriptorsByHost[sharedHostA].RemovedCount);
            Assert.Equal(0, descriptorsByHost[uniqueHostB].RemovedCount);
            Assert.Equal(0, descriptorsByHost[sharedHostB].RemovedCount);

            renderContext.CalculatedAdapters.Clear();
            uniqueHostA.NotifyAssetChanged();
            sharedHostA.NotifyAssetChanged();
            Assert.Empty(renderContext.CalculatedAdapters);

            uniqueHostB.NotifyAssetChanged();
            sharedHostB.NotifyAssetChanged();
            Assert.Equal(2, renderContext.CalculatedAdapters.Count);

            var newHostB = CreateEvilHopSimpleHost("SIBLING_AFTER_B", 0x66000004u);
            archiveB.AddNewAssetHost(newHostB, 0);
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(newHostB.AssetID));

            // Repeat UnregisterSubscriptions on archiveA is idempotent and leaves archiveB untouched.
            renderer.UnregisterSubscriptions(archiveA);
            Assert.Equal(1, descriptorsByHost[uniqueHostA].RemovedCount);
            Assert.Equal(0, descriptorsByHost[uniqueHostB].RemovedCount);
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(uniqueHostB.AssetID));
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(sharedHostB.AssetID));
        }
        finally
        {
            archiveA.Dispose();
            archiveB.Dispose();
        }
    }

    [Fact]
    public void UnregisterSubscriptions_HandlesHostOnlyDescriptorOnlyCombinedKeysReentrancyAndIdempotency()
    {
        var renderContext = new RecordingRenderContext();
        Archive archive = CreateHeadlessArchive();
        RecordingSceneDescriptor descriptorOnlyRecord = null;
        RecordingSceneDescriptor combinedRecord = null;
        int reentrantCallbacksCompleted = 0;

        var hostOnly = CreateEvilHopSimpleHost("KEY_HOST_ONLY_SIMP", 0x67000001u);
        var fogAsset = new AssetFOG("KEY_DESCRIPTOR_ONLY_FOG");
        fogAsset.SetGame(GameVersion.BFBB);
        var descriptorOnly = AssetHost.FromLegacy(fogAsset, Platform.GameCube);
        var combined = CreateEvilHopSimpleHost("KEY_COMBINED_SIMP", 0x67000002u);

        var factory = new DescriptorInjectingAdapterFactory(host =>
        {
            if (ReferenceEquals(host, hostOnly))
                return null;

            if (ReferenceEquals(host, descriptorOnly))
            {
                descriptorOnlyRecord = new RecordingSceneDescriptor(host.AssetID, (r, _) =>
                {
                    r.UnregisterSubscriptions(archive);
                    var probe = Task.Run(() => r.GetActiveSubscriptionCount(host.AssetID));
                    Assert.True(probe.Wait(TimeSpan.FromSeconds(5)));
                    Assert.Equal(0, probe.Result);
                    Interlocked.Increment(ref reentrantCallbacksCompleted);
                });
                return descriptorOnlyRecord;
            }

            if (ReferenceEquals(host, combined))
            {
                combinedRecord = new RecordingSceneDescriptor(host.AssetID, (r, _) =>
                {
                    r.UnregisterSubscriptions(archive);
                    var probe = Task.Run(() => r.GetActiveSubscriptionCount(host.AssetID));
                    Assert.True(probe.Wait(TimeSpan.FromSeconds(5)));
                    Assert.Equal(0, probe.Result);
                    Interlocked.Increment(ref reentrantCallbacksCompleted);
                });
                return combinedRecord;
            }

            return null;
        });

        using var renderer = new AssetRenderer(renderContext, findWhoTargets: null, adapterFactory: factory);
        try
        {
            renderer.RegisterSubscriptions(archive);

            archive.AddNewAssetHost(hostOnly, 0);
            archive.AddNewAssetHost(descriptorOnly, 0);
            archive.AddNewAssetHost(combined, 0);

            Assert.Equal(1, renderer.GetActiveSubscriptionCount(hostOnly.AssetID));
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(descriptorOnly.AssetID));
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(combined.AssetID));

            renderer.UnregisterSubscriptions(archive);

            Assert.Equal(0, renderer.GetActiveSubscriptionCount(hostOnly.AssetID));
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(descriptorOnly.AssetID));
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(combined.AssetID));

            Assert.NotNull(descriptorOnlyRecord);
            Assert.NotNull(combinedRecord);
            Assert.Equal(1, descriptorOnlyRecord.RemovedCount);
            Assert.Equal([true], descriptorOnlyRecord.RemovedIsDisposingFlags);
            Assert.Equal(1, combinedRecord.RemovedCount);
            Assert.Equal([true], combinedRecord.RemovedIsDisposingFlags);
            Assert.Equal(2, reentrantCallbacksCompleted);

            renderContext.CalculatedAdapters.Clear();
            hostOnly.NotifyAssetChanged();
            combined.NotifyAssetChanged();
            Assert.Empty(renderContext.CalculatedAdapters);

            // Repeat UnregisterSubscriptions is a safe no-op.
            renderer.UnregisterSubscriptions(archive);
            Assert.Equal(1, descriptorOnlyRecord.RemovedCount);
            Assert.Equal(1, combinedRecord.RemovedCount);
            Assert.Equal(2, reentrantCallbacksCompleted);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void UnregisterSubscriptions_AllocationScalesWithTargetArchiveNotUnrelatedOpenArchives()
    {
        static Archive PopulateArchive(AssetRenderer renderer, string prefix, int simpCount, int fogCount)
        {
            var archive = CreateHeadlessArchive();
            renderer.RegisterSubscriptions(archive);
            for (int i = 0; i < simpCount; i++)
            {
                var (host, _) = CreateLegacySimpleHost($"{prefix}_SIMP_{i}", 0x68000001u);
                archive.AddNewAssetHost(host, 0);
            }
            for (int i = 0; i < fogCount; i++)
            {
                var fog = new AssetFOG($"{prefix}_FOG_{i}");
                fog.SetGame(GameVersion.BFBB);
                archive.AddNewAssetHost(AssetHost.FromLegacy(fog, Platform.GameCube), 0);
            }
            return archive;
        }

        static long MeasureUnregisterBytes(int targetSimpCount, int targetFogCount, int siblingArchiveCount, int siblingSimpCount, int siblingFogCount)
        {
            using var renderer = new AssetRenderer();
            var target = PopulateArchive(renderer, "TARGET", targetSimpCount, targetFogCount);
            var siblings = new Archive[siblingArchiveCount];
            try
            {
                for (int s = 0; s < siblingArchiveCount; s++)
                    siblings[s] = PopulateArchive(renderer, $"SIB_{s}", siblingSimpCount, siblingFogCount);

                long before = GC.GetAllocatedBytesForCurrentThread();
                renderer.UnregisterSubscriptions(target);
                long after = GC.GetAllocatedBytesForCurrentThread();
                return after - before;
            }
            finally
            {
                target.Dispose();
                for (int s = 0; s < siblingArchiveCount; s++)
                    siblings[s]?.Dispose();
            }
        }

        // Warm up JIT/type initialization before measuring allocations.
        _ = MeasureUnregisterBytes(10, 2, 1, 10, 2);

        const int targetSimps = 500;
        const int targetFogs = 50;
        long bytesWithoutSiblings = MeasureUnregisterBytes(targetSimps, targetFogs, siblingArchiveCount: 0, siblingSimpCount: 0, siblingFogCount: 0);
        long bytesWithLargeSiblings = MeasureUnregisterBytes(targetSimps, targetFogs, siblingArchiveCount: 2, siblingSimpCount: 1500, siblingFogCount: 150);
        long bytesForEmptyTargetWithLargeSiblings = MeasureUnregisterBytes(0, 0, siblingArchiveCount: 2, siblingSimpCount: 1500, siblingFogCount: 150);

        // With per-archive HashSet indexing, allocation is bounded by the target archive's key count
        // (~550 keys => ~5.6 KB) and does not grow with the 3,300 unrelated sibling hosts.
        Assert.InRange(bytesWithoutSiblings, 1, 16_384);
        Assert.InRange(bytesWithLargeSiblings, 1, 16_384);
        Assert.True(
            Math.Abs(bytesWithLargeSiblings - bytesWithoutSiblings) <= 2_048,
            $"Expected UnregisterSubscriptions allocation to stay independent of sibling archives, but got {bytesWithoutSiblings} B without siblings vs {bytesWithLargeSiblings} B with large siblings.");
        Assert.True(
            bytesForEmptyTargetWithLargeSiblings <= 512,
            $"Expected unregistering an empty archive alongside large siblings to avoid scanning/allocating, but allocated {bytesForEmptyTargetWithLargeSiblings} B.");
    }

    private sealed class TrackingRenderPickAdapter(
        uint assetId,
        Func<IEnumerable<uint>> modelIdsProvider = null,
        Action onRelease = null)
        : IAssetRenderAdapter, IAssetPickAdapter, IModelDependentRenderAdapter, IGpuResourceOwner, ITrackedGpuResourceOwner
    {
        public uint AssetID { get; } = assetId;
        public object TargetAsset => null;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public bool IsUIAsset => false;
        public float UiSortZ => 0f;
        public Matrix World => Matrix.Identity;

        public int TrackCalls { get; private set; }
        public GpuResourceRegistry LastTrackedRegistry { get; private set; }
        public int OwnedReleaseCalls { get; private set; }
        public int GpuReleaseCalls { get; private set; }

        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
        public BoundingBox GetBoundingBox() => new(Vector3.Zero, Vector3.One);

        public void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds)
        {
            if (modelIdsProvider == null)
                return;

            foreach (uint id in modelIdsProvider())
                modelIds.Add(id);
        }

        public void ReleaseGpuResources()
        {
            GpuReleaseCalls++;
            onRelease?.Invoke();
        }

        public void RebuildGpuResources(SharpRenderer renderer) { }

        void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry)
        {
            TrackCalls++;
            LastTrackedRegistry = fallbackRegistry;
        }

        void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources()
        {
            OwnedReleaseCalls++;
            onRelease?.Invoke();
        }
    }

    private sealed class TrackedDirectRenderableAsset(uint id) : IRenderableAsset, ITrackedGpuResourceOwner
    {
        public uint assetID { get; } = id;
        public int TrackCalls { get; private set; }
        public GpuResourceRegistry LastTrackedRegistry { get; private set; }
        public int OwnedReleaseCalls { get; private set; }

        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;

        void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry)
        {
            TrackCalls++;
            LastTrackedRegistry = fallbackRegistry;
        }

        void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources()
        {
            OwnedReleaseCalls++;
        }
    }

    [Fact]
    public void RenderAdapterRegistry_HandlesAddReplacePickRemovalSnapshotsLookupAndVersionCounters()
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new RenderAdapterRegistry(gpuResources);

        Assert.Equal(0, registry.Version);
        Assert.Equal(0, registry.LookupCount);

        IAssetRenderAdapter[] emptyRender1 = registry.GetRenderAdaptersArray();
        IAssetRenderAdapter[] emptyRender2 = registry.GetRenderAdaptersArray();
        Assert.Empty(emptyRender1);
        Assert.Same(emptyRender1, emptyRender2);

        IAssetPickAdapter[] emptyPick1 = registry.GetPickAdaptersArray();
        IAssetPickAdapter[] emptyPick2 = registry.GetPickAdaptersArray();
        Assert.Empty(emptyPick1);
        Assert.Same(emptyPick1, emptyPick2);

        const uint assetId = 0x54000001u;
        var adapter1 = new TrackingRenderPickAdapter(assetId);
        var adapter2 = new TrackingRenderPickAdapter(assetId);

        registry.Add(adapter1, adapter1);
        Assert.Equal(1, registry.Version);
        Assert.Equal(1, adapter1.TrackCalls);
        Assert.Same(gpuResources, adapter1.LastTrackedRegistry);

        Assert.True(registry.TryGetRenderAdapter(assetId, out var foundRender));
        Assert.Same(adapter1, foundRender);
        Assert.Equal(1, registry.LookupCount);

        Assert.True(registry.TryGetPickAdapter(assetId, out var foundPick));
        Assert.Same(adapter1, foundPick);

        IAssetRenderAdapter[] renderSnap1 = registry.GetRenderAdaptersArray();
        Assert.Same(adapter1, Assert.Single(renderSnap1));
        Assert.Same(renderSnap1, registry.GetRenderAdaptersArray());

        IAssetPickAdapter[] pickSnap1 = registry.GetPickAdaptersArray();
        Assert.Same(adapter1, Assert.Single(pickSnap1));
        Assert.Same(pickSnap1, registry.GetPickAdaptersArray());

        // Re-adding the same instance with pickAdapter: null removes the pick entry without releasing GPU resources.
        registry.Add(adapter1, pickAdapter: null);
        Assert.Equal(2, registry.Version);
        Assert.Equal(0, adapter1.OwnedReleaseCalls);
        Assert.False(registry.TryGetPickAdapter(assetId, out _));
        Assert.Empty(registry.GetPickAdaptersArray());

        // Replacing adapter1 with adapter2 releases adapter1 once, tracks adapter2, and invalidates snapshots.
        registry.Add(adapter2, adapter2);
        Assert.Equal(3, registry.Version);
        Assert.Equal(1, adapter1.OwnedReleaseCalls);
        Assert.Equal(0, adapter2.OwnedReleaseCalls);
        Assert.Equal(1, adapter2.TrackCalls);
        Assert.Same(gpuResources, adapter2.LastTrackedRegistry);

        IAssetRenderAdapter[] renderSnap2 = registry.GetRenderAdaptersArray();
        Assert.NotSame(renderSnap1, renderSnap2);
        Assert.Same(adapter2, Assert.Single(renderSnap2));
        Assert.Same(adapter2, Assert.Single(registry.GetPickAdaptersArray()));

        // Identity-checked Remove with stale adapter1 is a no-op.
        registry.Remove(adapter1);
        Assert.Equal(3, registry.Version);
        Assert.Equal(0, adapter2.OwnedReleaseCalls);
        Assert.True(registry.TryGetRenderAdapter(assetId, out var stillAdapter2));
        Assert.Same(adapter2, stillAdapter2);
        Assert.Equal(2, registry.LookupCount);
        Assert.True(registry.TryGetPickAdapter(assetId, out _));

        // Identity-checked Remove with active adapter2 removes render + pick entries and releases once.
        registry.Remove(adapter2);
        Assert.Equal(4, registry.Version);
        Assert.Equal(1, adapter2.OwnedReleaseCalls);
        Assert.False(registry.TryGetRenderAdapter(assetId, out _));
        Assert.Equal(3, registry.LookupCount);
        Assert.False(registry.TryGetPickAdapter(assetId, out _));
        Assert.Empty(registry.GetRenderAdaptersArray());
        Assert.Empty(registry.GetPickAdaptersArray());

        // Remove(uint) removes render + pick entries and releases once.
        var adapter3 = new TrackingRenderPickAdapter(assetId);
        registry.Add(adapter3, adapter3);
        Assert.Equal(5, registry.Version);
        registry.Remove(assetId);
        Assert.Equal(6, registry.Version);
        Assert.Equal(1, adapter3.OwnedReleaseCalls);
        Assert.Empty(registry.GetRenderAdaptersArray());
        Assert.Empty(registry.GetPickAdaptersArray());

        // Shared version increment hook advances Version (used by JspAdapterRegistry).
        registry.IncrementVersion();
        Assert.Equal(7, registry.Version);
    }

    [Fact]
    public void RenderAdapterRegistry_RefreshModelIndexAndRentDependentAdapters_TracksDynamicDependencies()
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new RenderAdapterRegistry(gpuResources);

        uint[] currentIds = [100u];
        var adapter = new TrackingRenderPickAdapter(0x54000010u, () => currentIds);
        registry.Add(adapter);

        int count = registry.RentDependentAdapters(100u, 0u, out var rented);
        try
        {
            Assert.Equal(1, count);
            Assert.Same(adapter, rented[0]);
        }
        finally
        {
            Array.Clear(rented, 0, count);
            ArrayPool<IAssetRenderAdapter>.Shared.Return(rented);
        }

        // Update referenced model IDs and refresh index.
        currentIds = [200u, 300u];
        registry.RefreshModelIndex(adapter);

        Assert.Equal(0, registry.RentDependentAdapters(100u, 0u, out var emptyRented));
        Assert.Null(emptyRented);

        int updatedCount = registry.RentDependentAdapters(200u, 300u, out var updatedRented);
        try
        {
            Assert.Equal(1, updatedCount);
            Assert.Same(adapter, updatedRented[0]);
        }
        finally
        {
            Array.Clear(updatedRented, 0, updatedCount);
            ArrayPool<IAssetRenderAdapter>.Shared.Return(updatedRented);
        }

        // Refreshing a stale/unregistered instance with the same AssetID must not overwrite the active adapter's index.
        var staleAdapter = new TrackingRenderPickAdapter(0x54000010u, () => [999u]);
        registry.RefreshModelIndex(staleAdapter);
        Assert.Equal(0, registry.RentDependentAdapters(999u, 0u, out var staleRented));
        Assert.Null(staleRented);
    }

    [Fact]
    public void RenderAdapterRegistry_ReleaseGpuResources_IsInvokedOutsideRegistryLocks()
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new RenderAdapterRegistry(gpuResources);

        const uint assetId = 0x54000020u;
        const uint probeId = 0x54000021u;
        var probeAdapter = new TrackingRenderPickAdapter(probeId);

        bool RunCrossThreadProbe(out Exception probeException)
        {
            Exception captured = null;
            var probeThread = new Thread(() =>
            {
                try
                {
                    registry.Add(probeAdapter, probeAdapter);
                    Assert.True(registry.TryGetRenderAdapter(probeId, out var foundRender));
                    Assert.Same(probeAdapter, foundRender);
                    Assert.True(registry.TryGetPickAdapter(probeId, out var foundPick));
                    Assert.Same(probeAdapter, foundPick);
                    Assert.Contains(probeAdapter, registry.GetRenderAdaptersArray());
                    Assert.Contains(probeAdapter, registry.GetPickAdaptersArray());
                    registry.Remove(probeAdapter);
                    Assert.False(registry.TryGetRenderAdapter(probeId, out _));
                    Assert.False(registry.TryGetPickAdapter(probeId, out _));
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
            })
            {
                IsBackground = true
            };

            probeThread.Start();
            bool joined = probeThread.Join(TimeSpan.FromSeconds(30));
            probeException = captured;
            return joined;
        }

        bool replaceProbeCompleted = false;
        Exception replaceProbeException = null;
        var adapter1 = new TrackingRenderPickAdapter(
            assetId,
            onRelease: () => replaceProbeCompleted = RunCrossThreadProbe(out replaceProbeException));

        bool removeByAdapterProbeCompleted = false;
        Exception removeByAdapterProbeException = null;
        var adapter2 = new TrackingRenderPickAdapter(
            assetId,
            onRelease: () => removeByAdapterProbeCompleted = RunCrossThreadProbe(out removeByAdapterProbeException));

        bool removeByIdProbeCompleted = false;
        Exception removeByIdProbeException = null;
        var adapter3 = new TrackingRenderPickAdapter(
            assetId,
            onRelease: () => removeByIdProbeCompleted = RunCrossThreadProbe(out removeByIdProbeException));

        registry.Add(adapter1, adapter1);
        registry.Add(adapter2, adapter2);
        Assert.True(replaceProbeCompleted);
        Assert.Null(replaceProbeException);

        registry.Remove(adapter2);
        Assert.True(removeByAdapterProbeCompleted);
        Assert.Null(removeByAdapterProbeException);

        registry.Add(adapter3, adapter3);
        registry.Remove(assetId);
        Assert.True(removeByIdProbeCompleted);
        Assert.Null(removeByIdProbeException);
    }

    [Fact]
    public async Task RenderAdapterRegistry_ConcurrentReadsAndWrites_CompleteWithoutExceptions()
    {
        using var gpuResources = new GpuResourceRegistry();
        var registry = new RenderAdapterRegistry(gpuResources);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(30));

        Task writer = Task.Run(() =>
        {
            for (uint i = 0; i < 400 && !cts.IsCancellationRequested; i++)
            {
                uint id = 0x55000000u + (i % 32);
                uint modelId = 0x56000000u + (i % 8);
                var adapter = new TrackingRenderPickAdapter(id, () => [modelId]);
                registry.Add(adapter, (i & 1) == 0 ? adapter : null);
                registry.RefreshModelIndex(adapter);
                if ((i % 3) == 0)
                    registry.Remove(adapter);
                else if ((i % 5) == 0)
                    registry.Remove(id);
            }
        }, cts.Token);

        Task[] readers = Enumerable.Range(0, 4).Select(readerIndex => Task.Run(() =>
        {
            for (uint iter = 0; iter < 500 && !cts.IsCancellationRequested; iter++)
            {
                uint id = 0x55000000u + ((iter + (uint)readerIndex) % 32);
                uint modelId = 0x56000000u + ((iter + (uint)readerIndex) % 8);
                _ = registry.TryGetRenderAdapter(id, out _);
                _ = registry.TryGetPickAdapter(id, out _);
                _ = registry.GetRenderAdaptersArray();
                _ = registry.GetPickAdaptersArray();
                int count = registry.RentDependentAdapters(modelId, 0u, out var rented);
                if (count > 0)
                {
                    Array.Clear(rented, 0, count);
                    ArrayPool<IAssetRenderAdapter>.Shared.Return(rented);
                }
            }
        }, cts.Token)).ToArray();

        await Task.WhenAll(readers.Append(writer));
        Assert.True(registry.Version > 0);
        Assert.True(registry.LookupCount > 0);
    }

    [Fact]
    public void AssetRenderer_AddToRenderableAssets_TracksAndReleasesTrackedGpuResourceOwnerThroughDirectBridge()
    {
        using var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderable = new TrackedDirectRenderableAsset(0x57000001u);

        int versionBefore = renderer.RenderAdaptersVersion;
        renderer.AddToRenderableAssets(renderable);

        Assert.Equal(versionBefore + 1, renderer.RenderAdaptersVersion);
        Assert.Equal(1, renderable.TrackCalls);
        Assert.Same(renderer.GpuResources, renderable.LastTrackedRegistry);
        Assert.Equal(0, renderable.OwnedReleaseCalls);

        renderer.RemoveFromRenderableAssets(renderable);
        Assert.Equal(versionBefore + 2, renderer.RenderAdaptersVersion);
        Assert.Equal(1, renderable.OwnedReleaseCalls);
        Assert.Empty(renderer.GetRenderAdaptersSnapshot());
    }
}
