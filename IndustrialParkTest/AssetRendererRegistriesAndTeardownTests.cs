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
        public AssetFOG Fog { get; set; }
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
        public string fileNameWithoutExtension { get; } = fileNameWithoutExtension;
        public Matrix TransformMatrix => Matrix.Identity;
        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    private sealed class TrackingModelAdapter(
        uint assetId,
        string fileNameWithoutExtension = null,
        object targetAsset = null) : IModelResourceAdapter, IGpuResourceOwner
    {
        public uint AssetID { get; } = assetId;
        public object TargetAsset { get; } = targetAsset;
        public string FileNameWithoutExtension { get; } = fileNameWithoutExtension;
        public Matrix TransformMatrix => Matrix.Identity;

        public int ReleaseCalls { get; private set; }
        public int RebuildCalls { get; private set; }
        public int ResetPipelineCalls { get; private set; }
        public List<IEnumerable<PipeInfo>> AppliedPipelines { get; } = [];

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public void SetPipeline(IEnumerable<PipeInfo> entries) => AppliedPipelines.Add(entries);
        public void ResetPipeline() => ResetPipelineCalls++;
        public void ReleaseGpuResources() => ReleaseCalls++;
        public void RebuildGpuResources(SharpRenderer renderer) => RebuildCalls++;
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
}
