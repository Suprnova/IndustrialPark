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
using System.Threading;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;
using Buffer = SharpDX.Direct3D11.Buffer;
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

    private sealed class StubAssetWithModel(uint assetId, string fileNameWithoutExtension = null) : IAssetWithModel
    {
        public uint assetID { get; } = assetId;
        public string fileNameWithoutExtension { get; } = fileNameWithoutExtension;
        public Matrix TransformMatrix => Matrix.Identity;
        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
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

    private static readonly FieldInfo SharpMeshVertexBufferField =
        typeof(SharpMesh).GetField("VertexBuffer", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private sealed class TrackingFakeBuffer : Buffer
    {
        private int disposeCount;

        public TrackingFakeBuffer(int id) : base(new IntPtr(id))
        {
            GC.SuppressFinalize(this);
        }

        public int DisposeCount => Volatile.Read(ref disposeCount);

        protected override void Dispose(bool disposing)
        {
            Interlocked.Increment(ref disposeCount);
            NativePointer = IntPtr.Zero;
        }
    }

    private sealed class ThrowingSetupRenderContext(Func<Action<SharpRenderer>, bool> shouldThrow) : IRenderContext
    {
        public int SetupCalls { get; private set; }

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
            SetupCalls++;
            if (shouldThrow(setupAction))
                throw new InvalidOperationException("Simulated GPU setup failure");
        }
        public void CalculateTransformation(IRenderableAsset asset) { }
        public void CalculateTransformation(IAssetRenderAdapter adapter) { }
    }

    private static (SharpMesh Mesh, TrackingFakeBuffer Buffer) CreateTrackedTestMesh(int id)
    {
        var mesh = (SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh));
        var buffer = new TrackingFakeBuffer(id);
        SharpMeshVertexBufferField.SetValue(mesh, buffer);
        return (mesh, buffer);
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

        // Production setup-before-register order: upload modelFile2 before registering modlAdapter2.
        // Replacing modlAdapter1 must release only modlAdapter1's tracked model and preserve modelFile2.
        var host2 = AssetHost.FromLegacy(modl2, Platform.GameCube);
        var adapterFromHost = DefaultAssetAdapterFactory.Instance.CreateModelAdapter(host2, renderer);
        var modlAdapter2 = Assert.IsType<ModlModelResourceAdapter>(adapterFromHost);

        var modelFile2 = CreateUninitializedModelFile();
        renderer.GpuResources.SetModel(modlId, modelFile2);
        Assert.Same(modelFile2, renderer.GpuResources.GetModel(modlId));

        renderer.AddModelAdapter(modlAdapter2);
        Assert.Same(modelFile2, renderer.GpuResources.GetModel(modlId));

        // Removing the stale superseded adapter must leave modlAdapter2 and modelFile2 intact.
        renderer.RemoveModelAdapter(modlAdapter1);
        Assert.True(renderer.TryGetModelAdapter(modlId, out var activeAfterStaleRemove));
        Assert.Same(modlAdapter2, activeAfterStaleRemove);
        Assert.Same(modelFile2, renderer.GpuResources.GetModel(modlId));

        // Removing active modlAdapter2 must release modelFile2 from GpuResourceRegistry.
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

    [Fact]
    public void GpuResourceRegistry_ReleaseVertexBufferIfMatches_OnlyDisposesMatchingInstance()
    {
        const uint assetId = 0xDD100001u;
        using var registry = new GpuResourceRegistry();
        var buffer1 = new TrackingFakeBuffer(101);
        var buffer2 = new TrackingFakeBuffer(102);

        registry.SetVertexBuffer(assetId, buffer1, 4);
        Assert.Same(buffer1, registry.PeekVertexBuffer(assetId));

        Assert.False(registry.ReleaseVertexBufferIfMatches(assetId, null));
        Assert.False(registry.ReleaseVertexBufferIfMatches(assetId, buffer2));
        Assert.Equal(0, buffer1.DisposeCount);
        Assert.Equal(0, buffer2.DisposeCount);
        Assert.True(registry.TryGetVertexBuffer(assetId, out var current, out int vertexCount));
        Assert.Same(buffer1, current);
        Assert.Equal(4, vertexCount);

        Assert.True(registry.ReleaseVertexBufferIfMatches(assetId, buffer1));
        Assert.Equal(1, buffer1.DisposeCount);
        Assert.False(registry.TryGetVertexBuffer(assetId, out _, out _));

        // Releasing again is a no-op.
        Assert.False(registry.ReleaseVertexBufferIfMatches(assetId, buffer1));
        Assert.Equal(1, buffer1.DisposeCount);
    }

    [Fact]
    public void GpuResourceRegistry_ReleaseMeshIfMatches_OnlyDisposesMatchingInstance()
    {
        const uint assetId = 0xDD100002u;
        using var registry = new GpuResourceRegistry();
        var (mesh1, buf1) = CreateTrackedTestMesh(201);
        var (mesh2, buf2) = CreateTrackedTestMesh(202);

        registry.SetMesh(assetId, mesh1);
        Assert.Same(mesh1, registry.PeekMesh(assetId));

        Assert.False(registry.ReleaseMeshIfMatches(assetId, null));
        Assert.False(registry.ReleaseMeshIfMatches(assetId, mesh2));
        Assert.Equal(0, buf1.DisposeCount);
        Assert.Equal(0, buf2.DisposeCount);
        Assert.Same(mesh1, registry.GetMesh(assetId));

        Assert.True(registry.ReleaseMeshIfMatches(assetId, mesh1));
        Assert.Equal(1, buf1.DisposeCount);
        Assert.Null(registry.GetMesh(assetId));

        // Releasing again is a no-op.
        Assert.False(registry.ReleaseMeshIfMatches(assetId, mesh1));
        Assert.Equal(1, buf1.DisposeCount);
    }

    [Fact]
    public void VertexBufferAdapters_SameIdReplacement_PreservesNewlyUploadedBufferAndReleasesOnRemoval()
    {
        const uint baseId = 0xDD200000u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };

        static (IAssetRenderAdapter First, IAssetRenderAdapter Second)[] CreateAdapterPairs(AssetRenderer assetRenderer)
        {
            uint wireId = baseId + 1;
            uint splnId = baseId + 2;
            uint evilWireId = baseId + 3;
            uint evilSplnId = baseId + 4;

            var wire1 = Uninitialized<AssetWIRE>(wireId, GameVersion.BFBB, "wire_1");
            var wire2 = Uninitialized<AssetWIRE>(wireId, GameVersion.BFBB, "wire_2");

            var spln1 = Uninitialized<AssetSPLN>(splnId, GameVersion.BFBB, "spln_1");
            var spln2 = Uninitialized<AssetSPLN>(splnId, GameVersion.BFBB, "spln_2");

            var evilWireAsset1 = (WireframeAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.Wireframe, GameVersion.Incredibles, Platform.GameCube);
            evilWireAsset1.Id = new AssetId(evilWireId);
            var evilWireAsset2 = (WireframeAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.Wireframe, GameVersion.Incredibles, Platform.GameCube);
            evilWireAsset2.Id = new AssetId(evilWireId);

            var evilSplnAsset1 = (SplineAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.Spline, GameVersion.Incredibles, Platform.GameCube);
            evilSplnAsset1.Id = new AssetId(evilSplnId);
            var evilSplnAsset2 = (SplineAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.Spline, GameVersion.Incredibles, Platform.GameCube);
            evilSplnAsset2.Id = new AssetId(evilSplnId);

            return
            [
                (new WireRenderAdapter(wire1, assetRenderer.GpuResources), new WireRenderAdapter(wire2, assetRenderer.GpuResources)),
                (new SplnRenderAdapter(spln1, assetRenderer.GpuResources), new SplnRenderAdapter(spln2, assetRenderer.GpuResources)),
                (new EvilHopWireRenderAdapter(AssetHost.FromEvilHop(evilWireAsset1, GameVersion.Incredibles, Platform.GameCube), evilWireAsset1, assetRenderer.GpuResources),
                 new EvilHopWireRenderAdapter(AssetHost.FromEvilHop(evilWireAsset2, GameVersion.Incredibles, Platform.GameCube), evilWireAsset2, assetRenderer.GpuResources)),
                (new EvilHopSplnRenderAdapter(AssetHost.FromEvilHop(evilSplnAsset1, GameVersion.Incredibles, Platform.GameCube), evilSplnAsset1, assetRenderer.GpuResources),
                 new EvilHopSplnRenderAdapter(AssetHost.FromEvilHop(evilSplnAsset2, GameVersion.Incredibles, Platform.GameCube), evilSplnAsset2, assetRenderer.GpuResources))
            ];
        }

        int bufferSeed = 300;
        foreach (var (adapter1, adapter2) in CreateAdapterPairs(renderer))
        {
            uint id = adapter1.AssetID;
            var buf1 = new TrackingFakeBuffer(++bufferSeed);
            var buf2 = new TrackingFakeBuffer(++bufferSeed);

            renderer.GpuResources.SetVertexBuffer(id, buf1, 4);
            renderer.AddRenderAdapter(adapter1);

            // Production setup-before-register order: upload buf2 before adding adapter2.
            renderer.GpuResources.SetVertexBuffer(id, buf2, 6);
            Assert.Equal(1, buf1.DisposeCount);

            renderer.AddRenderAdapter(adapter2);
            Assert.Equal(0, buf2.DisposeCount);
            Assert.True(renderer.GpuResources.TryGetVertexBuffer(id, out var stored, out int vertexCount));
            Assert.Same(buf2, stored);
            Assert.Equal(6, vertexCount);

            // Removing stale adapter1 must leave adapter2 and buf2 intact.
            renderer.RemoveRenderAdapter(adapter1);
            Assert.True(renderer.TryGetRenderAdapter(id, out var active));
            Assert.Same(adapter2, active);
            Assert.Equal(0, buf2.DisposeCount);

            // Removing active adapter2 releases buf2.
            renderer.RemoveRenderAdapter(adapter2);
            Assert.False(renderer.TryGetRenderAdapter(id, out _));
            Assert.False(renderer.GpuResources.TryGetVertexBuffer(id, out _, out _));
            Assert.Equal(1, buf2.DisposeCount);
        }
    }

    [Fact]
    public void MeshAdapters_SameIdReplacement_PreservesNewlyUploadedMeshAndReleasesOnRemoval()
    {
        const uint baseId = 0xDD300000u;
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };

        static (IAssetRenderAdapter First, IAssetRenderAdapter Second)[] CreateAdapterPairs(AssetRenderer assetRenderer)
        {
            uint ngmsId = baseId + 1;
            uint grsmId = baseId + 2;
            uint dtrkId = baseId + 3;
            uint evilNgmsId = baseId + 4;
            uint evilGrsmId = baseId + 5;
            uint evilDtrkId = baseId + 6;

            var evilNgms1 = (NavigationMeshAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.NavigationMesh, GameVersion.Incredibles, Platform.GameCube);
            evilNgms1.Id = new AssetId(evilNgmsId);
            var evilNgms2 = (NavigationMeshAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.NavigationMesh, GameVersion.Incredibles, Platform.GameCube);
            evilNgms2.Id = new AssetId(evilNgmsId);

            var evilGrsm1 = (GrassMeshAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.GrassMesh, GameVersion.Incredibles, Platform.GameCube);
            evilGrsm1.Id = new AssetId(evilGrsmId);
            var evilGrsm2 = (GrassMeshAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.GrassMesh, GameVersion.Incredibles, Platform.GameCube);
            evilGrsm2.Id = new AssetId(evilGrsmId);

            var evilDtrk1 = (DashTrackAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.DashTrack, GameVersion.Incredibles, Platform.GameCube);
            evilDtrk1.Id = new AssetId(evilDtrkId);
            var evilDtrk2 = (DashTrackAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.DashTrack, GameVersion.Incredibles, Platform.GameCube);
            evilDtrk2.Id = new AssetId(evilDtrkId);

            return
            [
                (new NgmsRenderAdapter(Uninitialized<AssetNGMS>(ngmsId), assetRenderer.GpuResources),
                 new NgmsRenderAdapter(Uninitialized<AssetNGMS>(ngmsId), assetRenderer.GpuResources)),
                (new GrsmRenderAdapter(Uninitialized<AssetGRSM>(grsmId), assetRenderer.GpuResources),
                 new GrsmRenderAdapter(Uninitialized<AssetGRSM>(grsmId), assetRenderer.GpuResources)),
                (new DtrkRenderAdapter(Uninitialized<AssetDTRK>(dtrkId), assetRenderer.GpuResources),
                 new DtrkRenderAdapter(Uninitialized<AssetDTRK>(dtrkId), assetRenderer.GpuResources)),
                (new EvilHopNgmsRenderAdapter(AssetHost.FromEvilHop(evilNgms1, GameVersion.Incredibles, Platform.GameCube), evilNgms1, assetRenderer.GpuResources),
                 new EvilHopNgmsRenderAdapter(AssetHost.FromEvilHop(evilNgms2, GameVersion.Incredibles, Platform.GameCube), evilNgms2, assetRenderer.GpuResources)),
                (new EvilHopGrsmRenderAdapter(AssetHost.FromEvilHop(evilGrsm1, GameVersion.Incredibles, Platform.GameCube), evilGrsm1, assetRenderer.GpuResources),
                 new EvilHopGrsmRenderAdapter(AssetHost.FromEvilHop(evilGrsm2, GameVersion.Incredibles, Platform.GameCube), evilGrsm2, assetRenderer.GpuResources)),
                (new EvilHopDtrkRenderAdapter(AssetHost.FromEvilHop(evilDtrk1, GameVersion.Incredibles, Platform.GameCube), evilDtrk1, assetRenderer.GpuResources),
                 new EvilHopDtrkRenderAdapter(AssetHost.FromEvilHop(evilDtrk2, GameVersion.Incredibles, Platform.GameCube), evilDtrk2, assetRenderer.GpuResources))
            ];
        }

        int meshSeed = 400;
        foreach (var (adapter1, adapter2) in CreateAdapterPairs(renderer))
        {
            uint id = adapter1.AssetID;
            var (mesh1, buf1) = CreateTrackedTestMesh(++meshSeed);
            var (mesh2, buf2) = CreateTrackedTestMesh(++meshSeed);

            renderer.GpuResources.SetMesh(id, mesh1);
            renderer.AddRenderAdapter(adapter1);

            // Production order: CalculateTransformation uploads mesh2 before AddRenderAdapter releases adapter1.
            renderer.GpuResources.SetMesh(id, mesh2);
            Assert.Equal(1, buf1.DisposeCount);

            renderer.AddRenderAdapter(adapter2);
            Assert.Equal(0, buf2.DisposeCount);
            Assert.Same(mesh2, renderer.GpuResources.GetMesh(id));

            // Removing stale adapter1 must leave adapter2 and mesh2 intact.
            renderer.RemoveRenderAdapter(adapter1);
            Assert.True(renderer.TryGetRenderAdapter(id, out var active));
            Assert.Same(adapter2, active);
            Assert.Equal(0, buf2.DisposeCount);

            // Removing active adapter2 releases mesh2.
            renderer.RemoveRenderAdapter(adapter2);
            Assert.False(renderer.TryGetRenderAdapter(id, out _));
            Assert.Null(renderer.GpuResources.GetMesh(id));
            Assert.Equal(1, buf2.DisposeCount);
        }
    }

    [Fact]
    public void RemoveModelAdapter_AndRemoveFromRenderingDictionary_PreserveActiveReplacementAndSharedAlias()
    {
        const uint sharedId = 0xDD400001u;
        const string sharedAliasName = "shared_alias_mesh";
        uint sharedAliasId = new AssetID(sharedAliasName);
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };

        // 1. Same-ID replacement with alias: removing stale ModlModelResourceAdapter leaves active replacement intact.
        var modl1 = Uninitialized<AssetMODL>(sharedId, GameVersion.Incredibles, $"{sharedAliasName}.dff");
        var modl2 = Uninitialized<AssetMODL>(sharedId, GameVersion.Incredibles, $"{sharedAliasName}.dff");
        var modlAdapter1 = new ModlModelResourceAdapter(modl1, renderer.GpuResources);
        var modlAdapter2 = new ModlModelResourceAdapter(modl2, renderer.GpuResources);
        var modelFile1 = CreateUninitializedModelFile();
        var modelFile2 = CreateUninitializedModelFile();

        renderer.GpuResources.SetModel(sharedId, modelFile1);
        renderer.AddModelAdapter(modlAdapter1, registerNameAlias: true);

        renderer.GpuResources.SetModel(sharedId, modelFile2);
        renderer.AddModelAdapter(modlAdapter2, registerNameAlias: true);

        int versionBefore = renderer.ModelAdaptersVersion;

        renderer.RemoveModelAdapter(modlAdapter1);
        Assert.Equal(versionBefore, renderer.ModelAdaptersVersion);
        Assert.Same(modlAdapter2, renderer.GetModelAdapter(sharedId));
        Assert.Same(modlAdapter2, renderer.GetModelAdapter(sharedAliasId));
        Assert.Same(modelFile2, renderer.GpuResources.GetModel(sharedId));

        // 2. IAssetWithModel direct rendering dictionary path: removing stale withModel leaves active replacement intact.
        const uint directId = 0xDD400004u;
        const string directAliasName = "direct_with_model_alias";
        var withModel1 = new StubAssetWithModel(directId, directAliasName);
        var withModel2 = new StubAssetWithModel(directId, directAliasName);

        renderer.AddToRenderingDictionary(withModel1);
        renderer.AddToRenderingDictionary(withModel2);

        int versionBeforeDirect = renderer.ModelAdaptersVersion;
        renderer.RemoveFromRenderingDictionary(withModel1);
        Assert.Equal(versionBeforeDirect, renderer.ModelAdaptersVersion);
        Assert.Same(withModel2, renderer.GetFromRenderingDictionary(directId));
        Assert.True(renderer.TryGetModelAdapter(directId, out var activeDirectAdapter));
        Assert.Same(withModel2, activeDirectAdapter.TargetAsset);

        // Removing active withModel2 removes it cleanly.
        renderer.RemoveFromRenderingDictionary(withModel2);
        Assert.Null(renderer.GetFromRenderingDictionary(directId));
        Assert.False(renderer.TryGetModelAdapter(directId, out _));

        // 3. Distinct primary IDs sharing the same alias: removing older owner must not evict newer owner's alias.
        const uint idA = 0xDD400002u;
        const uint idB = 0xDD400003u;
        const string crossAliasName = "cross_primary_alias";
        uint crossAliasId = new AssetID(crossAliasName);

        var ownerA = new TrackingGpuModelAdapter(idA, crossAliasName);
        var ownerB = new TrackingGpuModelAdapter(idB, crossAliasName);

        renderer.AddModelAdapter(ownerA, registerNameAlias: true);
        renderer.AddModelAdapter(ownerB, registerNameAlias: true);
        Assert.Same(ownerA, renderer.GetModelAdapter(idA));
        Assert.Same(ownerB, renderer.GetModelAdapter(idB));
        Assert.Same(ownerB, renderer.GetModelAdapter(crossAliasId));

        renderer.RemoveModelAdapter(ownerA);
        Assert.Null(renderer.GetModelAdapter(idA));
        Assert.Same(ownerB, renderer.GetModelAdapter(idB));
        Assert.Same(ownerB, renderer.GetModelAdapter(crossAliasId));
        Assert.Equal(0, ownerB.ReleaseCalls);
    }

    [Fact]
    public void FailedReplacementSetup_PreservesActiveRenderAndModelAdaptersAndGpuResources()
    {
        const uint wireId = 0xDD500001u;
        const uint modlId = 0xDD500002u;

        var wire1 = Uninitialized<AssetWIRE>(wireId, GameVersion.BFBB, "active_wire");
        var wire2 = Uninitialized<AssetWIRE>(wireId, GameVersion.BFBB, "failing_wire");
        var modl1 = Uninitialized<AssetMODL>(modlId, GameVersion.Incredibles, "active_modl.dff");
        var modl2 = Uninitialized<AssetMODL>(modlId, GameVersion.Incredibles, "active_modl.dff");

        bool failNextSetup = false;
        var renderContext = new ThrowingSetupRenderContext(_ => failNextSetup);
        var renderer = new AssetRenderer(renderContext, findWhoTargets: null)
        {
            PauseMatrixRecalculation = true
        };
        var archive1 = CreateHeadlessArchive(GameVersion.Incredibles);
        var archive2 = CreateHeadlessArchive(GameVersion.Incredibles);
        try
        {
            renderer.RegisterSubscriptions(archive1);
            renderer.RegisterSubscriptions(archive2);

            var activeBuffer = new TrackingFakeBuffer(501);
            var activeModel = CreateUninitializedModelFile();

            renderer.GpuResources.SetVertexBuffer(wireId, activeBuffer, 4);
            archive1.AddNewAssetHost(AssetHost.FromLegacy(wire1, Platform.GameCube), 0);

            renderer.GpuResources.SetModel(modlId, activeModel);
            archive1.AddNewAssetHost(AssetHost.FromLegacy(modl1, Platform.GameCube), 0);

            Assert.True(renderer.TryGetRenderAdapter(wireId, out var activeWireAdapter));
            Assert.True(renderer.TryGetModelAdapter(modlId, out var activeModlAdapter));

            // Simulate failing GPU setup when loading replacement hosts with the same AssetIDs.
            failNextSetup = true;
            archive2.AddNewAssetHost(AssetHost.FromLegacy(wire2, Platform.GameCube), 0);
            archive2.AddNewAssetHost(AssetHost.FromLegacy(modl2, Platform.GameCube), 0);

            // Active render adapter, model adapter, alias, and GPU resources must all remain intact.
            Assert.True(renderer.TryGetRenderAdapter(wireId, out var remainingWireAdapter));
            Assert.Same(activeWireAdapter, remainingWireAdapter);
            Assert.True(renderer.GpuResources.TryGetVertexBuffer(wireId, out var remainingBuffer, out _));
            Assert.Same(activeBuffer, remainingBuffer);
            Assert.Equal(0, activeBuffer.DisposeCount);

            Assert.True(renderer.TryGetModelAdapter(modlId, out var remainingModlAdapter));
            Assert.Same(activeModlAdapter, remainingModlAdapter);
            Assert.Same(activeModlAdapter, renderer.GetModelAdapter(new AssetID(modl1.fileNameWithoutExtension)));
            Assert.Same(activeModel, renderer.GpuResources.GetModel(modlId));
        }
        finally
        {
            archive1.Dispose();
            archive2.Dispose();
        }
    }
}
