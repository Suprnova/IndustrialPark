using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest;

public sealed class RendererSubscriptionAndGpuSetupTests
{
    private sealed class DisposableTracker : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private sealed class RecordingRenderContext : IRenderContext
    {
        public List<Action<SharpRenderer>> SetupActions { get; } = [];
        public List<IAssetRenderAdapter> CalculatedAdapters { get; } = [];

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

        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> setupAction)
        {
            if (setupAction != null)
                SetupActions.Add(setupAction);
        }
        public void CalculateTransformation(IRenderableAsset asset) { }
        public void CalculateTransformation(IAssetRenderAdapter adapter)
        {
            if (adapter != null)
                CalculatedAdapters.Add(adapter);
        }
    }

    private sealed class TrackingAdapterFactory : IAssetAdapterFactory
    {
        public int CreateSetupActionAssetCalls { get; private set; }
        public int CreateSetupActionHostCalls { get; private set; }
        public int CreateModelAdapterWithRendererCalls { get; private set; }
        public List<IAssetRenderAdapter> CreatedRenderAdapters { get; } = [];
        public List<IModelResourceAdapter> CreatedModelAdapters { get; } = [];

        public IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext)
        {
            var adapter = DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(asset, assetRenderer, archiveContext);
            if (adapter != null)
                CreatedRenderAdapters.Add(adapter);
            return adapter;
        }

        public IAssetRenderAdapter CreateRenderAdapter(AssetHost host, AssetRenderer assetRenderer, IArchiveContext archiveContext)
        {
            var adapter = DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, assetRenderer, archiveContext);
            if (adapter != null)
                CreatedRenderAdapters.Add(adapter);
            return adapter;
        }

        public IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter) =>
            DefaultAssetAdapterFactory.Instance.CreatePickAdapter(asset, renderAdapter);

        public IAssetPickAdapter CreatePickAdapter(AssetHost host, IAssetRenderAdapter renderAdapter) =>
            DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);

        public IModelResourceAdapter CreateModelAdapter(Asset asset) =>
            DefaultAssetAdapterFactory.Instance.CreateModelAdapter(asset);

        public IModelResourceAdapter CreateModelAdapter(Asset asset, AssetRenderer assetRenderer)
        {
            CreateModelAdapterWithRendererCalls++;
            var adapter = DefaultAssetAdapterFactory.Instance.CreateModelAdapter(asset, assetRenderer);
            if (adapter != null)
                CreatedModelAdapters.Add(adapter);
            return adapter;
        }

        public IModelResourceAdapter CreateModelAdapter(AssetHost host) =>
            DefaultAssetAdapterFactory.Instance.CreateModelAdapter(host);

        public IModelResourceAdapter CreateModelAdapter(AssetHost host, AssetRenderer assetRenderer)
        {
            CreateModelAdapterWithRendererCalls++;
            var adapter = DefaultAssetAdapterFactory.Instance.CreateModelAdapter(host, assetRenderer);
            if (adapter != null)
                CreatedModelAdapters.Add(adapter);
            return adapter;
        }

        public Action<SharpRenderer> CreateSetupAction(Asset asset)
        {
            CreateSetupActionAssetCalls++;
            return DefaultAssetAdapterFactory.Instance.CreateSetupAction(asset);
        }

        public Action<SharpRenderer> CreateSetupAction(AssetHost host)
        {
            CreateSetupActionHostCalls++;
            return DefaultAssetAdapterFactory.Instance.CreateSetupAction(host);
        }

        public ISceneDescriptor CreateSceneDescriptor(Asset asset) =>
            DefaultAssetAdapterFactory.Instance.CreateSceneDescriptor(asset);

        public ISceneDescriptor CreateSceneDescriptor(AssetHost host) =>
            DefaultAssetAdapterFactory.Instance.CreateSceneDescriptor(host);
    }

    private sealed class FallbackSetupAdapterFactory(Action<SharpRenderer> customSetup) : IAssetAdapterFactory
    {
        public int FallbackSetupCalls { get; private set; }

        public IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext) => null;
        public IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter) => null;
        public IModelResourceAdapter CreateModelAdapter(Asset asset) => null;

        public Action<SharpRenderer> CreateSetupAction(Asset asset)
        {
            FallbackSetupCalls++;
            return customSetup;
        }
    }

    private sealed class NonJspWrapperRenderAdapter(AssetJSP jsp) : IAssetRenderAdapter
    {
        public uint AssetID => jsp.assetID;
        public object TargetAsset => jsp;
        public bool IsSelected => jsp.isSelected;
        public bool IsJsp => true;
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
    }

    private sealed class TrackingGpuModelAdapter(uint assetId, string fileNameWithoutExtension = null)
        : IModelResourceAdapter, IGpuResourceOwner
    {
        public uint AssetID { get; } = assetId;
        public object TargetAsset => null;
        public string FileNameWithoutExtension { get; } = fileNameWithoutExtension;
        public Matrix TransformMatrix => Matrix.Identity;
        public int ReleaseCalls { get; private set; }
        public int RebuildCalls { get; private set; }

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public void ReleaseGpuResources() => ReleaseCalls++;
        public void RebuildGpuResources(SharpRenderer renderer) => RebuildCalls++;
    }

    private sealed class StubBinaryEvilAsset(AssetType type) : EvilAsset(type);

    private static T Uninitialized<T>(uint assetId, GameVersion game = GameVersion.BFBB, string assetName = null) where T : Asset
    {
        var asset = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        asset.assetID = assetId;
        asset.SetGame(game);
        asset.assetName = assetName ?? $"ASSET_{assetId:X8}";
        return asset;
    }

    private static void ReplayExistingHosts(Archive archive)
    {
        var repoField = typeof(Archive).GetField("assetRepository", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var repo = (AssetRepository)repoField.GetValue(archive)!;
        repo.ReplayExisting();
    }

    private static RenderWareModelFile CreateUninitializedModelFile() =>
        (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: true,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    [Fact]
    public void SubscriptionRefcounting_DuplicateHostAdded_DoesNotDoubleIncrementAndReleasesOnSingleRemove()
    {
        const uint sharedId = 0xAA000001u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var archive = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive);

            var cam = Uninitialized<AssetCAM>(sharedId);
            var host = AssetHost.FromLegacy(cam, Platform.GameCube);
            archive.AddNewAssetHost(host, 0);

            Assert.Equal(1, renderer.GetActiveSubscriptionCount(sharedId));

            // Replaying existing hosts fires SubscribeToHostAdded again for the same (archive, host) key.
            ReplayExistingHosts(archive);
            ReplayExistingHosts(archive);
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(sharedId));

            var gpuResource = new DisposableTracker();
            renderer.GpuResources.SetResource(sharedId, gpuResource);
            Assert.Same(gpuResource, renderer.GpuResources.GetResource<DisposableTracker>(sharedId));

            // A single removal must drop the refcount from 1 -> 0 and release the GPU resource.
            archive.RemoveAsset(sharedId);
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.Null(renderer.GpuResources.GetResource<DisposableTracker>(sharedId));
            Assert.Equal(1, gpuResource.DisposeCount);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void SubscriptionRefcounting_CrossArchiveSharedAssetId_KeepsGpuResourceAliveUntilLastArchiveUnloads()
    {
        const uint sharedId = 0xAA000002u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var archive1 = CreateHeadlessArchive();
        var archive2 = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive1);
            renderer.RegisterSubscriptions(archive2);

            var host1 = AssetHost.FromLegacy(Uninitialized<AssetCAM>(sharedId), Platform.GameCube);
            var host2 = AssetHost.FromLegacy(Uninitialized<AssetCAM>(sharedId), Platform.GameCube);
            archive1.AddNewAssetHost(host1, 0);
            archive2.AddNewAssetHost(host2, 0);

            Assert.Equal(2, renderer.GetActiveSubscriptionCount(sharedId));

            var gpuResource = new DisposableTracker();
            renderer.GpuResources.SetResource(sharedId, gpuResource);

            // Unloading the first archive decrements refcount 2 -> 1 and must keep the GPU resource alive.
            archive1.Dispose();
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.Same(gpuResource, renderer.GpuResources.GetResource<DisposableTracker>(sharedId));
            Assert.Equal(0, gpuResource.DisposeCount);

            // Unloading the second archive decrements refcount 1 -> 0 and releases the GPU resource.
            archive2.Dispose();
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.Null(renderer.GpuResources.GetResource<DisposableTracker>(sharedId));
            Assert.Equal(1, gpuResource.DisposeCount);
        }
        finally
        {
            archive1.Dispose();
            archive2.Dispose();
        }
    }

    [Fact]
    public void SubscriptionRefcounting_SceneDescriptorOnlyHosts_TrackRefcountAcrossArchives()
    {
        const uint sharedId = 0xAA000003u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var archive1 = CreateHeadlessArchive();
        var archive2 = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive1);
            renderer.RegisterSubscriptions(archive2);

            var pipt1 = (PipeInfoTableAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.PipeInfoTable, GameVersion.BFBB, Platform.GameCube);
            pipt1.Id = new AssetId(sharedId);
            var pipt2 = (PipeInfoTableAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.PipeInfoTable, GameVersion.BFBB, Platform.GameCube);
            pipt2.Id = new AssetId(sharedId);

            archive1.AddNewAssetHost(AssetHost.FromEvilHop(pipt1, GameVersion.BFBB, Platform.GameCube), 0);
            archive2.AddNewAssetHost(AssetHost.FromEvilHop(pipt2, GameVersion.BFBB, Platform.GameCube), 0);

            Assert.Equal(2, renderer.GetActiveSubscriptionCount(sharedId));

            // Duplicate replay on archive1 must not inflate refcount beyond 2.
            ReplayExistingHosts(archive1);
            Assert.Equal(2, renderer.GetActiveSubscriptionCount(sharedId));

            var gpuResource = new DisposableTracker();
            renderer.GpuResources.SetResource(sharedId, gpuResource);

            archive1.Dispose();
            Assert.Equal(1, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.Same(gpuResource, renderer.GpuResources.GetResource<DisposableTracker>(sharedId));
            Assert.Equal(0, gpuResource.DisposeCount);

            archive2.Dispose();
            Assert.Equal(0, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.Null(renderer.GpuResources.GetResource<DisposableTracker>(sharedId));
            Assert.Equal(1, gpuResource.DisposeCount);
        }
        finally
        {
            archive1.Dispose();
            archive2.Dispose();
        }
    }

    [Fact]
    public void ModlModelResourceAdapter_CreatedViaFactoryWithRenderer_ReleasesGpuModelOnRemovalAndReplacement()
    {
        const uint modlId = 0xBB000001u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var modl1 = Uninitialized<AssetMODL>(modlId, GameVersion.BFBB, "test_modl_1.dff");
        var modl2 = Uninitialized<AssetMODL>(modlId, GameVersion.BFBB, "test_modl_2.dff");

        var adapterFromAsset = DefaultAssetAdapterFactory.Instance.CreateModelAdapter(modl1, renderer);
        var modlAdapter1 = Assert.IsType<ModlModelResourceAdapter>(adapterFromAsset);

        var modelFile1 = CreateUninitializedModelFile();
        renderer.GpuResources.SetModel(modlId, modelFile1);
        Assert.Same(modelFile1, renderer.GpuResources.GetModel(modlId));

        renderer.AddModelAdapter(modlAdapter1);

        // Re-adding the same adapter instance must not release its GPU resource.
        renderer.AddModelAdapter(modlAdapter1);
        Assert.Same(modelFile1, renderer.GpuResources.GetModel(modlId));

        // Replacing with a different adapter releases the previous adapter's GPU resource.
        var host2 = AssetHost.FromLegacy(modl2, Platform.GameCube);
        var adapterFromHost = DefaultAssetAdapterFactory.Instance.CreateModelAdapter(host2, renderer);
        var modlAdapter2 = Assert.IsType<ModlModelResourceAdapter>(adapterFromHost);

        renderer.AddModelAdapter(modlAdapter2);
        Assert.Null(renderer.GpuResources.GetModel(modlId));

        // Register a model under modlAdapter2 and verify RemoveModelAdapter releases it from GpuResourceRegistry.
        var modelFile2 = CreateUninitializedModelFile();
        renderer.GpuResources.SetModel(modlId, modelFile2);
        Assert.Same(modelFile2, renderer.GpuResources.GetModel(modlId));

        renderer.RemoveModelAdapter(modlAdapter2);
        Assert.Null(renderer.GpuResources.GetModel(modlId));
        Assert.False(renderer.TryGetModelAdapter(modlId, out _));
    }

    [Fact]
    public void ModelAdapterLifecycle_AddAndRemoveModelAdapter_ReleasesReplacedAndRemovedGpuOwnersOnce()
    {
        const uint id = 0xBB000002u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var owner1 = new TrackingGpuModelAdapter(id, "shared_alias_model");
        var owner2 = new TrackingGpuModelAdapter(id, "shared_alias_model");

        renderer.AddModelAdapter(owner1, registerNameAlias: true);
        Assert.Equal(0, owner1.ReleaseCalls);

        // Re-adding the same instance must not release it.
        renderer.AddModelAdapter(owner1, registerNameAlias: true);
        Assert.Equal(0, owner1.ReleaseCalls);

        // Replacing primary + alias must release owner1 exactly once.
        renderer.AddModelAdapter(owner2, registerNameAlias: true);
        Assert.Equal(1, owner1.ReleaseCalls);
        Assert.Equal(0, owner2.ReleaseCalls);

        // Removing owner2 (registered under both primary ID and alias) must release owner2 exactly once.
        renderer.RemoveModelAdapter(owner2);
        Assert.Equal(1, owner2.ReleaseCalls);

        // Removing again when already removed is a no-op.
        renderer.RemoveModelAdapter(owner2);
        Assert.Equal(1, owner2.ReleaseCalls);
    }

    [Fact]
    public void FallbackJspRenderAdapters_WireGpuResourcesAndReleaseModelOnRemoval()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };

        // 1. AddRenderAdapter fallback when adapter.IsJsp is true but adapter is not JspRenderAdapter.
        var jsp1 = Uninitialized<AssetJSP>(0xCC000001u);
        renderer.GpuResources.SetModel(jsp1.assetID, CreateUninitializedModelFile());
        renderer.AddRenderAdapter(new NonJspWrapperRenderAdapter(jsp1));
        Assert.NotNull(renderer.GpuResources.GetModel(jsp1.assetID));
        renderer.RemoveAssetFromRenderable(jsp1);
        Assert.Null(renderer.GpuResources.GetModel(jsp1.assetID));

        // 2. GetJspRenderAdapter fallback.
        var jsp2 = Uninitialized<AssetJSP>(0xCC000002u);
        renderer.GpuResources.SetModel(jsp2.assetID, CreateUninitializedModelFile());
        var jspAdapter2 = renderer.GetJspRenderAdapter(jsp2);
        Assert.NotNull(jspAdapter2);
        renderer.RemoveFromRenderableAssets(jsp2);
        Assert.Null(renderer.GpuResources.GetModel(jsp2.assetID));

        // 3. AddToRenderableAssets(AssetJSP) fallback.
        var jsp3 = Uninitialized<AssetJSP>(0xCC000003u);
        renderer.GpuResources.SetModel(jsp3.assetID, CreateUninitializedModelFile());
        renderer.AddToRenderableAssets(jsp3);
        Assert.NotNull(renderer.GpuResources.GetModel(jsp3.assetID));
        renderer.RemoveFromRenderableAssets(jsp3);
        Assert.Null(renderer.GpuResources.GetModel(jsp3.assetID));
    }

    [Fact]
    public void SetupableAdapters_AllSixTargetAdaptersImplementISetupableAdapter()
    {
        Assert.True(typeof(ISetupableAdapter).IsAssignableFrom(typeof(ModlModelResourceAdapter)));
        Assert.True(typeof(ISetupableAdapter).IsAssignableFrom(typeof(JspRenderAdapter)));
        Assert.True(typeof(ISetupableAdapter).IsAssignableFrom(typeof(WireRenderAdapter)));
        Assert.True(typeof(ISetupableAdapter).IsAssignableFrom(typeof(SplnRenderAdapter)));
        Assert.True(typeof(ISetupableAdapter).IsAssignableFrom(typeof(EvilHopWireRenderAdapter)));
        Assert.True(typeof(ISetupableAdapter).IsAssignableFrom(typeof(EvilHopSplnRenderAdapter)));
    }

    [Theory]
    [InlineData(AssetType.Wireframe, typeof(EvilHopWireRenderAdapter))]
    [InlineData(AssetType.Spline, typeof(EvilHopSplnRenderAdapter))]
    public void EvilHopWireAndSpline_SubscribeToHostAddedAndPropertyChanged_ReuseRegisteredAdapterWithoutThrowawaySetup(
        AssetType assetType,
        Type expectedAdapterType)
    {
        var renderContext = new RecordingRenderContext();
        var factory = new TrackingAdapterFactory();
        var renderer = new AssetRenderer(renderContext, findWhoTargets: null, adapterFactory: factory)
        {
            PauseMatrixRecalculation = true
        };
        var archive = CreateHeadlessArchive(GameVersion.Incredibles);
        try
        {
            renderer.RegisterSubscriptions(archive);

            EvilAsset evilAsset = EvilHopCodecParityFixtures.CreateAsset(assetType, GameVersion.Incredibles, Platform.GameCube);
            var host = AssetHost.FromEvilHop(evilAsset, GameVersion.Incredibles, Platform.GameCube);
            archive.AddNewAssetHost(host, 0);

            Assert.Equal(0, factory.CreateSetupActionHostCalls);
            Assert.Equal(0, factory.CreateSetupActionAssetCalls);
            Assert.True(renderer.TryGetRenderAdapter(host.AssetID, out var registeredAdapter));
            Assert.IsType(expectedAdapterType, registeredAdapter);

            Action<SharpRenderer> initialSetup = Assert.Single(renderContext.SetupActions);
            Assert.Same(registeredAdapter, initialSetup.Target);

            // Triggering property change must re-run Setup on the exact same registered adapter instance.
            host.NotifyAssetChanged(hard: true);
            Assert.Equal(2, renderContext.SetupActions.Count);
            Assert.Same(registeredAdapter, renderContext.SetupActions[1].Target);
            Assert.Equal(0, factory.CreateSetupActionHostCalls);
            Assert.Equal(0, factory.CreateSetupActionAssetCalls);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void LegacySetupableAssets_SubscribeToHostAddedAndSetupAssetById_ReuseRegisteredAdaptersWithoutThrowawaySetup()
    {
        var renderContext = new RecordingRenderContext();
        var factory = new TrackingAdapterFactory();
        var renderer = new AssetRenderer(renderContext, findWhoTargets: null, adapterFactory: factory)
        {
            PauseMatrixRecalculation = true
        };
        var archive = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive);

            var modl = Uninitialized<AssetMODL>(0xDD000001u);
            var jsp = Uninitialized<AssetJSP>(0xDD000002u);
            var wire = Uninitialized<AssetWIRE>(0xDD000003u);
            var spln = Uninitialized<AssetSPLN>(0xDD000004u);

            archive.AddNewAssetHost(AssetHost.FromLegacy(modl, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromLegacy(jsp, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromLegacy(wire, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromLegacy(spln, Platform.GameCube), 0);

            Assert.Equal(0, factory.CreateSetupActionHostCalls);
            Assert.Equal(0, factory.CreateSetupActionAssetCalls);
            Assert.Equal(4, renderContext.SetupActions.Count);

            Assert.True(renderer.TryGetModelAdapter(modl.assetID, out var registeredModl));
            Assert.True(renderer.TryGetRenderAdapter(jsp.assetID, out var registeredJsp));
            Assert.True(renderer.TryGetRenderAdapter(wire.assetID, out var registeredWire));
            Assert.True(renderer.TryGetRenderAdapter(spln.assetID, out var registeredSpln));

            Assert.Same(registeredModl, renderContext.SetupActions[0].Target);
            Assert.Same(registeredJsp, renderContext.SetupActions[1].Target);
            Assert.Same(registeredWire, renderContext.SetupActions[2].Target);
            Assert.Same(registeredSpln, renderContext.SetupActions[3].Target);

            // SetupAssetById must reuse the already-registered adapters with zero CreateSetupAction calls.
            renderContext.SetupActions.Clear();
            renderer.SetupAssetById(modl);
            renderer.SetupAssetById(jsp);
            renderer.SetupAssetById(wire);
            renderer.SetupAssetById(spln);

            Assert.Equal(0, factory.CreateSetupActionHostCalls);
            Assert.Equal(0, factory.CreateSetupActionAssetCalls);
            Assert.Equal(4, renderContext.SetupActions.Count);
            Assert.Same(registeredModl, renderContext.SetupActions[0].Target);
            Assert.Same(registeredJsp, renderContext.SetupActions[1].Target);
            Assert.Same(registeredWire, renderContext.SetupActions[2].Target);
            Assert.Same(registeredSpln, renderContext.SetupActions[3].Target);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void SetupFallback_CustomFactoryWithoutISetupableAdapter_StillInvokesCreateSetupAction()
    {
        Action<SharpRenderer> customSetup = _ => { };
        var renderContext = new RecordingRenderContext();
        var factory = new FallbackSetupAdapterFactory(customSetup);
        var renderer = new AssetRenderer(renderContext, findWhoTargets: null, adapterFactory: factory)
        {
            PauseMatrixRecalculation = true
        };

        var asset = Uninitialized<AssetTIMR>(0xEE000001u);
        renderer.SetupAssetById(asset);

        Assert.Equal(1, factory.FallbackSetupCalls);
        Assert.Same(customSetup, Assert.Single(renderContext.SetupActions));
    }

    [Theory]
    [InlineData(AssetType.Model)]
    [InlineData(AssetType.JSP)]
    [InlineData(AssetType.BSP)]
    [InlineData(AssetType.Texture)]
    [InlineData(AssetType.StreamingTexture)]
    public void EvilHopRenderWareBinaryBoundary_CreateModelAdapterWithRenderer_RemainsLegacyOnly(AssetType assetType)
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var rawAsset = new StubBinaryEvilAsset(assetType)
        {
            Id = new AssetId(0x91000000u + (uint)assetType),
            Name = $"RW_BOUNDARY_{assetType}"
        };
        var host = AssetHost.FromEvilHop(rawAsset, GameVersion.BFBB, Platform.GameCube);

        Assert.Null(DefaultAssetAdapterFactory.Instance.CreateModelAdapter(host, renderer));
    }

    [Fact]
    public void MultiArchiveJsp_ClosingOlderArchive_PreservesNewerAdapterRenderableAndGpuModel()
    {
        const uint sharedId = 0xCC000010u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var archive1 = CreateHeadlessArchive();
        var archive2 = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive1);
            renderer.RegisterSubscriptions(archive2);

            var jsp1 = Uninitialized<AssetJSP>(sharedId, GameVersion.BFBB, "shared_jsp_1");
            var jsp2 = Uninitialized<AssetJSP>(sharedId, GameVersion.BFBB, "shared_jsp_2");
            var model1 = CreateUninitializedModelFile();
            var model2 = CreateUninitializedModelFile();

            renderer.GpuResources.SetModel(sharedId, model1);
            archive1.AddNewAssetHost(AssetHost.FromLegacy(jsp1, Platform.GameCube), 0);

            Assert.Equal(1, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.True(renderer.TryGetRenderAdapter(sharedId, out var adapter1));
            Assert.Same(jsp1, adapter1.TargetAsset);
            Assert.Same(jsp1, Assert.Single(renderer.GetRenderableJSPsSnapshot()));
            Assert.Same(model1, renderer.GpuResources.GetModel(sharedId));

            renderer.GpuResources.SetModel(sharedId, model2);
            archive2.AddNewAssetHost(AssetHost.FromLegacy(jsp2, Platform.GameCube), 0);

            Assert.Equal(2, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.True(renderer.TryGetRenderAdapter(sharedId, out var adapter2));
            Assert.IsType<JspRenderAdapter>(adapter2);
            Assert.NotSame(adapter1, adapter2);
            Assert.Same(jsp2, adapter2.TargetAsset);
            Assert.Same(jsp2, Assert.Single(renderer.GetRenderableJSPsSnapshot()));
            Assert.Same(model2, renderer.GpuResources.GetModel(sharedId));

            // Closing the older archive must preserve the newer archive's JSP adapter, renderable entry, and GPU model.
            archive1.Dispose();

            Assert.Equal(1, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.True(renderer.TryGetRenderAdapter(sharedId, out var remainingAdapter));
            Assert.Same(adapter2, remainingAdapter);
            Assert.Same(jsp2, Assert.Single(renderer.GetRenderableJSPsSnapshot()));
            Assert.Same(model2, renderer.GpuResources.GetModel(sharedId));

            // Closing the newer archive must release its JSP adapter, renderable entry, and GPU model.
            archive2.Dispose();

            Assert.Equal(0, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.False(renderer.TryGetRenderAdapter(sharedId, out _));
            Assert.Empty(renderer.GetRenderableJSPsSnapshot());
            Assert.Null(renderer.GpuResources.GetModel(sharedId));
        }
        finally
        {
            archive1.Dispose();
            archive2.Dispose();
        }
    }

    [Fact]
    public void MultiArchiveJsp_RemovingOlderArchiveAsset_PreservesNewerAdapterRenderableAndGpuModel()
    {
        const uint sharedId = 0xCC000011u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var archive1 = CreateHeadlessArchive();
        var archive2 = CreateHeadlessArchive();
        try
        {
            renderer.RegisterSubscriptions(archive1);
            renderer.RegisterSubscriptions(archive2);

            var jsp1 = Uninitialized<AssetJSP>(sharedId, GameVersion.BFBB, "shared_jsp_remove_1");
            var jsp2 = Uninitialized<AssetJSP>(sharedId, GameVersion.BFBB, "shared_jsp_remove_2");
            var model1 = CreateUninitializedModelFile();
            var model2 = CreateUninitializedModelFile();

            renderer.GpuResources.SetModel(sharedId, model1);
            archive1.AddNewAssetHost(AssetHost.FromLegacy(jsp1, Platform.GameCube), 0);

            renderer.GpuResources.SetModel(sharedId, model2);
            archive2.AddNewAssetHost(AssetHost.FromLegacy(jsp2, Platform.GameCube), 0);

            Assert.True(renderer.TryGetRenderAdapter(sharedId, out var adapter2));
            Assert.Same(jsp2, adapter2.TargetAsset);

            // Removing the superseded JSP from archive1 must not disturb archive2's active JSP or GPU model.
            archive1.RemoveAsset(sharedId);

            Assert.Equal(1, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.True(renderer.TryGetRenderAdapter(sharedId, out var remainingAdapter));
            Assert.Same(adapter2, remainingAdapter);
            Assert.Same(jsp2, Assert.Single(renderer.GetRenderableJSPsSnapshot()));
            Assert.Same(model2, renderer.GpuResources.GetModel(sharedId));

            // Removing the active JSP from archive2 must release its adapter and GPU model.
            archive2.RemoveAsset(sharedId);

            Assert.Equal(0, renderer.GetActiveSubscriptionCount(sharedId));
            Assert.False(renderer.TryGetRenderAdapter(sharedId, out _));
            Assert.Empty(renderer.GetRenderableJSPsSnapshot());
            Assert.Null(renderer.GpuResources.GetModel(sharedId));
        }
        finally
        {
            archive1.Dispose();
            archive2.Dispose();
        }
    }

    [Fact]
    public void RemoveJspDirectPaths_SupersededJsp_PreservesActiveAdapterRenderableAndGpuModel()
    {
        const uint sharedId = 0xCC000012u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var jsp1 = Uninitialized<AssetJSP>(sharedId, GameVersion.BFBB, "superseded_jsp");
        var jsp2 = Uninitialized<AssetJSP>(sharedId, GameVersion.BFBB, "active_jsp");
        var model1 = CreateUninitializedModelFile();
        var model2 = CreateUninitializedModelFile();

        renderer.GpuResources.SetModel(sharedId, model1);
        renderer.AddToRenderableAssets(jsp1);

        renderer.GpuResources.SetModel(sharedId, model2);
        renderer.AddToRenderableAssets(jsp2);

        Assert.True(renderer.TryGetRenderAdapter(sharedId, out var activeAdapter));
        Assert.Same(jsp2, activeAdapter.TargetAsset);
        Assert.Same(jsp2, Assert.Single(renderer.GetRenderableJSPsSnapshot()));
        Assert.Same(model2, renderer.GpuResources.GetModel(sharedId));

        int versionBefore = renderer.RenderAdaptersVersion;

        renderer.RemoveFromRenderableAssets(jsp1);
        Assert.Equal(versionBefore, renderer.RenderAdaptersVersion);
        Assert.True(renderer.TryGetRenderAdapter(sharedId, out var afterTypedRemove));
        Assert.Same(activeAdapter, afterTypedRemove);
        Assert.Same(jsp2, Assert.Single(renderer.GetRenderableJSPsSnapshot()));
        Assert.Same(model2, renderer.GpuResources.GetModel(sharedId));

        renderer.RemoveAssetFromRenderable(jsp1);
        Assert.Equal(versionBefore, renderer.RenderAdaptersVersion);
        Assert.True(renderer.TryGetRenderAdapter(sharedId, out var afterAssetRemove));
        Assert.Same(activeAdapter, afterAssetRemove);
        Assert.Same(jsp2, Assert.Single(renderer.GetRenderableJSPsSnapshot()));
        Assert.Same(model2, renderer.GpuResources.GetModel(sharedId));

        renderer.RemoveFromRenderableAssets((IRenderableAsset)jsp1);
        Assert.Equal(versionBefore, renderer.RenderAdaptersVersion);
        Assert.True(renderer.TryGetRenderAdapter(sharedId, out var afterInterfaceRemove));
        Assert.Same(activeAdapter, afterInterfaceRemove);
        Assert.Same(jsp2, Assert.Single(renderer.GetRenderableJSPsSnapshot()));
        Assert.Same(model2, renderer.GpuResources.GetModel(sharedId));

        renderer.RemoveHostFromRenderable(AssetHost.FromLegacy(jsp1, Platform.GameCube));
        Assert.Equal(versionBefore, renderer.RenderAdaptersVersion);
        Assert.True(renderer.TryGetRenderAdapter(sharedId, out var afterHostRemove));
        Assert.Same(activeAdapter, afterHostRemove);
        Assert.Same(jsp2, Assert.Single(renderer.GetRenderableJSPsSnapshot()));
        Assert.Same(model2, renderer.GpuResources.GetModel(sharedId));

        // Removing the active JSP must release its adapter, renderable entry, and GPU model.
        renderer.RemoveFromRenderableAssets(jsp2);
        Assert.False(renderer.TryGetRenderAdapter(sharedId, out _));
        Assert.Empty(renderer.GetRenderableJSPsSnapshot());
        Assert.Null(renderer.GpuResources.GetModel(sharedId));
    }

    [Fact]
    public void RemoveJsp_OwnedGpuResourceRelease_DoesNotDisposeUnrelatedModel()
    {
        const uint assetId = 0xCC000013u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var jsp = Uninitialized<AssetJSP>(assetId, GameVersion.BFBB, "owned_gpu_jsp");
        var ownedModel = CreateUninitializedModelFile();
        var unrelatedModel = CreateUninitializedModelFile();

        renderer.GpuResources.SetModel(assetId, ownedModel);
        renderer.AddToRenderableAssets(jsp);

        // Replace the model in GpuResources without replacing the adapter.
        renderer.GpuResources.SetModel(assetId, unrelatedModel);

        // Removing the adapter must only release its tracked model and leave the unrelated model intact.
        renderer.RemoveFromRenderableAssets(jsp);
        Assert.False(renderer.TryGetRenderAdapter(assetId, out _));
        Assert.Empty(renderer.GetRenderableJSPsSnapshot());
        Assert.Same(unrelatedModel, renderer.GpuResources.GetModel(assetId));
    }
}
