using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace IndustrialParkTest;

public class DeviceLossRecoveryTests
{
    private sealed class FakeShaderResourceView : ShaderResourceView
    {
        public FakeShaderResourceView(int id) : base(new IntPtr(id))
        {
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            NativePointer = IntPtr.Zero;
        }
    }

    private sealed class FakeBuffer : Buffer
    {
        public FakeBuffer(int id) : base(new IntPtr(id))
        {
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            NativePointer = IntPtr.Zero;
        }
    }

    private sealed class FakeRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public ISet<SharpMesh> TrackedMeshes { get; } = new HashSet<SharpMesh>();
        public SceneFogState? ActiveFogState { get; set; }
        public SharpMesh Cone { get; set; }
        public SharpMesh Pyramid { get; set; }
        public SharpMesh Torus { get; set; }
        public SharpMesh Cube { get; set; }
        public List<Vector3> ConeVertices { get; set; }
        public List<Triangle> ConeTriangles { get; set; }
        public List<Vector3> PyramidVertices { get; set; }
        public List<Triangle> PyramidTriangles { get; set; }
        public List<Vector3> TorusVertices { get; set; }
        public List<Triangle> TorusTriangles { get; set; }
        public List<Vector3> CubeVertices { get; set; }
        public List<Triangle> CubeTriangles { get; set; }
        public void CalculateTransformation(IRenderableAsset asset) { }
        public void SetupAsset(ISetupableAsset asset) { }
    }

    private sealed class RecordingGpuOwner : IGpuResourceOwner
    {
        private readonly string _name;
        private readonly List<string> _log;
        public bool ThrowOnRelease { get; set; }
        public bool ThrowOnRebuild { get; set; }
        public int ReleaseCount { get; private set; }
        public int RebuildCount { get; private set; }

        public RecordingGpuOwner(string name, List<string> log)
        {
            _name = name;
            _log = log;
        }

        public void ReleaseGpuResources()
        {
            ReleaseCount++;
            _log.Add($"release:{_name}");
            if (ThrowOnRelease)
                throw new InvalidOperationException($"release failure in {_name}");
        }

        public void RebuildGpuResources(SharpRenderer renderer)
        {
            RebuildCount++;
            _log.Add($"rebuild:{_name}");
            if (ThrowOnRebuild)
                throw new InvalidOperationException($"rebuild failure in {_name}");
        }
    }

    private sealed class FakeArchiveSession : IArchiveSession
    {
        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath => "test.hip";
        public string LevelName => "TEST";
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public bool AutoLayers => false;
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets => false;
        public int SelectedLayerIndex { get; set; }
        public List<Asset> AssetList { get; } = [];
        public IEnumerable<AssetHost> Hosts => AssetList.Select(a => AssetHost.FromLegacy(a, Platform, a.alignment));
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<AssetHost> SelectedHosts => [];
        public IEnumerable<uint> SelectedAssetIDs => [];

        public bool ContainsAsset(uint assetID) => AssetList.Exists(a => a.assetID == assetID);
        public bool IsSameArchive(Archive other) => false;
        public void BeginTransaction() { }
        public void EndTransaction() { }
        public IDisposable BeginTransactionScope() => null;
        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard) { }
        public void CollectReferencedTransformHosts(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs, ICollection<AssetHost> destination) { }
        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }
    }

    private sealed class FakeLifecycleRenderableAsset : IRenderableAsset, IGpuResourceOwner
    {
        public uint assetID { get; init; }
        public int ReleaseCalls { get; private set; }
        public int RebuildCalls { get; private set; }

        public void CalculateTransformation(SharpRenderer renderer) { }
        public float GetDistanceFrom(Vector3 position) => 0f;
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;

        public void ReleaseGpuResources() => ReleaseCalls++;
        public void RebuildGpuResources(SharpRenderer renderer) => RebuildCalls++;
    }

    private sealed class FakeSetupAndDisposeRenderableAsset : IRenderableAsset, ISetupableAsset, IDisposableAsset
    {
        public uint assetID { get; init; }
        public int SetupCalls { get; private set; }
        public int DisposeCalls { get; private set; }

        public void CalculateTransformation(SharpRenderer renderer) { }
        public float GetDistanceFrom(Vector3 position) => 0f;
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;

        public void Setup(SharpRenderer renderer) => SetupCalls++;
        public void Dispose() => DisposeCalls++;
    }

    private static SharpMesh CreateMeshWithSubSet(SharpSubSet subset)
    {
        var mesh = (SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh));
        typeof(SharpMesh)
            .GetProperty(nameof(SharpMesh.SubSets), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(mesh, new List<SharpSubSet> { subset });
        return mesh;
    }

    private static AssetRWTX CreateStubRwtxAsset(uint assetId, string name)
    {
        var rwtx = (AssetRWTX)RuntimeHelpers.GetUninitializedObject(typeof(AssetRWTX));
        rwtx.assetID = assetId;
        rwtx.assetName = name;
        return rwtx;
    }

    [Fact]
    public void DeviceRecoveryCoordinator_TryRecover_ExecutesExactReleaseRecreateRebuildOrder()
    {
        var log = new List<string>();
        var textureOwner = new RecordingGpuOwner("textures", log);
        var assetOwner = new RecordingGpuOwner("assets", log);
        var extraOwner = new RecordingGpuOwner("extra", log);

        bool result = DeviceRecoveryCoordinator.TryRecover(
            renderer: null,
            releaseOwners: [extraOwner, textureOwner], // duplicate textureOwner should be deduplicated
            releaseShaders: () => log.Add("release:shaders"),
            releaseDefaultTextures: () => log.Add("release:defaultTextures"),
            releaseWidgetMeshes: () => log.Add("release:widgetMeshes"),
            releaseTrackedBuffers: () => log.Add("release:trackedBuffers"),
            recreateDevice: () => log.Add("recreate:device"),
            rebuildDefaultTextures: () => log.Add("rebuild:defaultTextures"),
            rebuildShaders: () => log.Add("rebuild:shaders"),
            rebuildWidgetMeshes: () => log.Add("rebuild:widgetMeshes"),
            textureOwner: textureOwner,
            assetOwner: assetOwner,
            additionalRebuildOwners: [extraOwner]);

        Assert.True(result);
        Assert.Equal(1, textureOwner.ReleaseCount);
        Assert.Equal(1, textureOwner.RebuildCount);
        Assert.Equal(1, assetOwner.ReleaseCount);
        Assert.Equal(1, assetOwner.RebuildCount);
        Assert.Equal(1, extraOwner.ReleaseCount);
        Assert.Equal(1, extraOwner.RebuildCount);

        Assert.Equal(
            [
                "release:extra",
                "release:textures",
                "release:assets",
                "release:shaders",
                "release:defaultTextures",
                "release:widgetMeshes",
                "release:trackedBuffers",
                "recreate:device",
                "rebuild:defaultTextures",
                "rebuild:shaders",
                "rebuild:widgetMeshes",
                "rebuild:textures",
                "rebuild:assets",
                "rebuild:extra",
            ],
            log);
    }

    [Fact]
    public void DeviceRecoveryCoordinator_TryRecover_ReturnsFalseWhenRecreateOrRebuildFails()
    {
        var log = new List<string>();
        var textureOwner = new RecordingGpuOwner("textures", log) { ThrowOnRelease = true };
        var assetOwner = new RecordingGpuOwner("assets", log);

        // Release exceptions are swallowed so device recreation still runs; recreate failure returns false without rebuilding.
        bool recreateFailed = DeviceRecoveryCoordinator.TryRecover(
            renderer: null,
            releaseOwners: null,
            releaseShaders: () => log.Add("release:shaders"),
            releaseDefaultTextures: null,
            releaseWidgetMeshes: null,
            releaseTrackedBuffers: null,
            recreateDevice: () =>
            {
                log.Add("recreate:device");
                throw new InvalidOperationException("device still unavailable");
            },
            rebuildDefaultTextures: () => log.Add("rebuild:defaultTextures"),
            rebuildShaders: () => log.Add("rebuild:shaders"),
            rebuildWidgetMeshes: () => log.Add("rebuild:widgetMeshes"),
            textureOwner: textureOwner,
            assetOwner: assetOwner);

        Assert.False(recreateFailed);
        Assert.Equal(0, textureOwner.RebuildCount);
        Assert.Equal(0, assetOwner.RebuildCount);
        Assert.DoesNotContain("rebuild:defaultTextures", log);

        // Rebuild failure also returns false cleanly.
        log.Clear();
        var failingAssetOwner = new RecordingGpuOwner("assets", log) { ThrowOnRebuild = true };
        bool rebuildFailed = DeviceRecoveryCoordinator.TryRecover(
            renderer: null,
            releaseOwners: null,
            releaseShaders: null,
            releaseDefaultTextures: null,
            releaseWidgetMeshes: null,
            releaseTrackedBuffers: null,
            recreateDevice: () => log.Add("recreate:device"),
            rebuildDefaultTextures: () => log.Add("rebuild:defaultTextures"),
            rebuildShaders: null,
            rebuildWidgetMeshes: null,
            textureOwner: null,
            assetOwner: failingAssetOwner);

        Assert.False(rebuildFailed);
        Assert.Equal(1, failingAssetOwner.RebuildCount);
    }

    [Fact]
    public void SharpRenderer_RecoveryTransitions_SupportManualResetAndOverride()
    {
        var renderer = new SharpRenderer();
        var stateHistory = new List<DeviceRecoverySnapshot>();
        renderer.RecoveryStateChanged += stateHistory.Add;

        Assert.Equal(DeviceRecoveryState.Active, renderer.RecoveryState.State);
        Assert.False(renderer.IsDeviceLost);

        renderer.HandleDeviceLoss(DxgiDeviceLossKind.DeviceReset);
        Assert.Equal(DeviceRecoveryState.Recovering, renderer.RecoveryState.State);
        Assert.Equal(DxgiDeviceLossKind.DeviceReset, renderer.DeviceLossReason);
        Assert.True(renderer.IsDeviceLost);
        Assert.Single(stateHistory);

        int attempts = 0;
        renderer.RecoveryAttemptOverride = () =>
        {
            attempts++;
            return false;
        };
        Assert.False(renderer.TryRecoverDevice());
        Assert.Equal(1, attempts);

        renderer.RecoveryAttemptOverride = () =>
        {
            attempts++;
            return true;
        };
        Assert.True(renderer.TryRecoverDevice());
        Assert.Equal(2, attempts);

        renderer.RequestManualDeviceReset();
        Assert.Equal(DeviceRecoveryState.Recovering, renderer.RecoveryState.State);
        Assert.Equal(0, renderer.RecoveryState.AttemptCount);
        Assert.Equal(0, renderer.RecoveryState.NextRetryDelayMs);
        Assert.Equal(2, stateHistory.Count);
    }

    [Fact]
    public void EvilHopSplnRenderAdapter_ReleaseGpuResources_HandlesNullAndNonNullVertexBuffersIdempotently()
    {
        const uint assetId = 0x3001u;
        var spln = new EvilHop.Assets.SplineAsset { Id = new EvilHop.Common.AssetId(assetId), Name = "TEST_SPLN" };
        var host = AssetHost.FromEvilHop(spln, GameVersion.BFBB, Platform.GameCube);
        using var registry = new GpuResourceRegistry();
        var adapter = new EvilHopSplnRenderAdapter(host, spln, registry);

        // Releasing before any buffer is allocated must not throw.
        adapter.ReleaseGpuResources();

        var fakeBuffer = new FakeBuffer(101);
        registry.SetVertexBuffer(assetId, fakeBuffer, vertexCount: 4);

        Assert.True(registry.TryGetVertexBuffer(assetId, out var stored, out int count));
        Assert.Same(fakeBuffer, stored);
        Assert.Equal(4, count);
        Assert.False(fakeBuffer.IsDisposed);

        adapter.ReleaseGpuResources();
        Assert.True(fakeBuffer.IsDisposed);
        Assert.False(registry.TryGetVertexBuffer(assetId, out _, out _));

        // Second release is idempotent and registry remains usable.
        adapter.ReleaseGpuResources();
        Assert.False(registry.IsDisposed);
    }

    [Fact]
    public void EvilHopWireRenderAdapter_ReleaseGpuResources_HandlesNullAndNonNullVertexBuffersIdempotently()
    {
        const uint assetId = 0x3002u;
        var wire = new EvilHop.Assets.WireframeAsset { Id = new EvilHop.Common.AssetId(assetId), Name = "TEST_WIRE" };
        var host = AssetHost.FromEvilHop(wire, GameVersion.BFBB, Platform.GameCube);
        using var registry = new GpuResourceRegistry();
        var adapter = new EvilHopWireRenderAdapter(host, wire, registry);

        // Releasing before any buffer is allocated must not throw.
        adapter.ReleaseGpuResources();

        var fakeBuffer = new FakeBuffer(102);
        registry.SetVertexBuffer(assetId, fakeBuffer, vertexCount: 6);

        Assert.True(registry.TryGetVertexBuffer(assetId, out var stored, out int count));
        Assert.Same(fakeBuffer, stored);
        Assert.Equal(6, count);
        Assert.False(fakeBuffer.IsDisposed);

        adapter.ReleaseGpuResources();
        Assert.True(fakeBuffer.IsDisposed);
        Assert.False(registry.TryGetVertexBuffer(assetId, out _, out _));

        // Second release is idempotent and registry remains usable.
        adapter.ReleaseGpuResources();
        Assert.False(registry.IsDisposed);
    }

    [Fact]
    public void AssetRenderer_ReleaseAndRebuildGpuResources_InvokesOwnersSetupAndDispose()
    {
        var lifecycleAsset = new FakeLifecycleRenderableAsset { assetID = 0x1001u };
        var setupDisposeAsset = new FakeSetupAndDisposeRenderableAsset { assetID = 0x1002u };

        var renderer = new SharpRenderer();
        var assetRenderer = new AssetRenderer();
        assetRenderer.AddToRenderableAssets(lifecycleAsset);
        assetRenderer.AddToRenderableAssets(setupDisposeAsset);

        var trackedBuffer = new FakeBuffer(103);
        var sharedCamBuffer = new FakeBuffer(104);
        assetRenderer.GpuResources.SetVertexBuffer(0x1003u, trackedBuffer, 2);
        assetRenderer.GpuResources.SetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey, sharedCamBuffer);

        assetRenderer.ReleaseGpuResources();
        Assert.Equal(1, lifecycleAsset.ReleaseCalls);
        Assert.Equal(1, setupDisposeAsset.DisposeCalls);
        Assert.True(trackedBuffer.IsDisposed);
        Assert.True(sharedCamBuffer.IsDisposed);
        Assert.Equal(0, assetRenderer.GpuResources.TrackedAssetResourceCount);
        Assert.Equal(0, assetRenderer.GpuResources.TrackedSharedResourceCount);
        Assert.False(assetRenderer.GpuResources.IsDisposed);

        // Registry remains usable after device reset so rebuilt resources can be registered.
        using var rebuiltCamBuffer = new FakeBuffer(105);
        assetRenderer.GpuResources.SetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey, rebuiltCamBuffer);
        Assert.Same(rebuiltCamBuffer, assetRenderer.GpuResources.GetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey));

        assetRenderer.RebuildGpuResources(renderer);
        Assert.Equal(1, lifecycleAsset.RebuildCalls);
        Assert.Equal(1, setupDisposeAsset.SetupCalls);

        assetRenderer.GpuResources.Dispose();
    }

    [Fact]
    public void AssetGpuResourceOwners_ImplementIGpuResourceOwnerAndReleaseSafely()
    {
        using var registry = new GpuResourceRegistry();

        var ngms = new EvilHop.Assets.NavigationMeshAsset { Id = new EvilHop.Common.AssetId(0x4001u), Name = "TEST_NGMS" };
        var dtrk = new EvilHop.Assets.DashTrackAsset { Id = new EvilHop.Common.AssetId(0x4002u), Name = "TEST_DTRK" };
        var grsm = new EvilHop.Assets.GrassMeshAsset { Id = new EvilHop.Common.AssetId(0x4003u), Name = "TEST_GRSM" };
        var wire = new EvilHop.Assets.WireframeAsset { Id = new EvilHop.Common.AssetId(0x4004u), Name = "TEST_WIRE" };
        var spln = new EvilHop.Assets.SplineAsset { Id = new EvilHop.Common.AssetId(0x4005u), Name = "TEST_SPLN" };
        var jsp = (AssetJSP)RuntimeHelpers.GetUninitializedObject(typeof(AssetJSP));
        jsp.assetID = 0x4006u;
        var modl = (AssetMODL)RuntimeHelpers.GetUninitializedObject(typeof(AssetMODL));
        modl.assetID = 0x4007u;
        var uift = (AssetUIFT)RuntimeHelpers.GetUninitializedObject(typeof(AssetUIFT));

        var ngmsAdapter = new EvilHopNgmsRenderAdapter(AssetHost.FromEvilHop(ngms, GameVersion.Incredibles, Platform.GameCube), ngms, registry);
        var dtrkAdapter = new EvilHopDtrkRenderAdapter(AssetHost.FromEvilHop(dtrk, GameVersion.Incredibles, Platform.GameCube), dtrk, registry);
        var grsmAdapter = new EvilHopGrsmRenderAdapter(AssetHost.FromEvilHop(grsm, GameVersion.BFBB, Platform.GameCube), grsm, registry);
        var wireAdapter = new EvilHopWireRenderAdapter(AssetHost.FromEvilHop(wire, GameVersion.BFBB, Platform.GameCube), wire, registry);
        var splnAdapter = new EvilHopSplnRenderAdapter(AssetHost.FromEvilHop(spln, GameVersion.BFBB, Platform.GameCube), spln, registry);
        var jspAdapter = new JspRenderAdapter(jsp, registry);
        var modlAdapter = new ModlModelResourceAdapter(modl, registry);

        Assert.IsAssignableFrom<IGpuResourceOwner>(ngmsAdapter);
        Assert.IsAssignableFrom<IGpuResourceOwner>(dtrkAdapter);
        Assert.IsAssignableFrom<IGpuResourceOwner>(grsmAdapter);
        Assert.IsAssignableFrom<IGpuResourceOwner>(wireAdapter);
        Assert.IsAssignableFrom<IGpuResourceOwner>(splnAdapter);
        Assert.IsAssignableFrom<IGpuResourceOwner>(jspAdapter);
        Assert.IsAssignableFrom<IGpuResourceOwner>(modlAdapter);
        Assert.IsAssignableFrom<IGpuResourceOwner>(uift);

        // Releasing with null/uninitialized GPU resources must not throw.
        ngmsAdapter.ReleaseGpuResources();
        dtrkAdapter.ReleaseGpuResources();
        grsmAdapter.ReleaseGpuResources();
        wireAdapter.ReleaseGpuResources();
        splnAdapter.ReleaseGpuResources();
        jspAdapter.ReleaseGpuResources();
        modlAdapter.ReleaseGpuResources();
        uift.ReleaseGpuResources();
    }

    [Fact]
    public void TextureManager_ReleaseAndRebuildGpuResources_ReloadsOpenSessionRwtxAndReappliesToTrackedMeshes()
    {
        using var whiteDefault = new FakeShaderResourceView(500);
        using var oldTex = new FakeShaderResourceView(501);
        FakeShaderResourceView rebuiltTex = null;
        var reloadedNames = new List<string>();

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };

        var rwtxAsset = CreateStubRwtxAsset(0x2001u, "crate_diff");
        var nonRwtxAsset = (AssetUIFT)RuntimeHelpers.GetUninitializedObject(typeof(AssetUIFT));
        nonRwtxAsset.assetID = 0x2002u;

        var openSession = new FakeArchiveSession { HasArchive = true };
        openSession.AssetList.Add(rwtxAsset);
        openSession.AssetList.Add(nonRwtxAsset);

        var closedSession = new FakeArchiveSession { HasArchive = false };
        closedSession.AssetList.Add(CreateStubRwtxAsset(0x2003u, "closed_tex"));

        var manager = new TextureManager(
            renderContext,
            () => [openSession, closedSession],
            textureDisplaySetup: (assets, sink, _) =>
            {
                sink.BeginTextureUpdates();
                try
                {
                    foreach (var asset in assets)
                    {
                        reloadedNames.Add(asset.assetName);
                        sink.AddTextureMipmaps(asset.assetName, null, 1, 1, [[255, 255, 255, 255]]);
                    }
                }
                finally
                {
                    sink.EndTextureUpdates();
                }
            })
        {
            TextureFactory = (name, _, _, _, _) =>
            {
                var created = new FakeShaderResourceView(600);
                if (name == "crate_diff")
                    rebuiltTex = created;
                return created;
            }
        };

        var subset = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "crate_diff");
        var mesh = CreateMeshWithSubSet(subset);
        renderContext.TrackedMeshes.Add(mesh);

        // Initial state: old texture bound to mesh subset
        manager.ReplaceTexture("crate_diff", oldTex);
        Assert.Same(oldTex, subset.DiffuseMap);
        Assert.False(oldTex.IsDisposed);

        // ReleaseGpuResources clears and disposes old SRVs and clears subset references
        manager.ReleaseGpuResources();
        Assert.True(oldTex.IsDisposed);
        Assert.False(manager.TryGetTexture("crate_diff", out _));
        Assert.Null(subset.DiffuseMap);

        // RebuildGpuResources reloads AssetRWTX from open sessions and reapplies to tracked meshes
        int reapplyBefore = manager.ReapplyTexturesCallCount;
        manager.RebuildGpuResources(renderer: null);

        Assert.Equal(["crate_diff"], reloadedNames);
        Assert.NotNull(rebuiltTex);
        Assert.False(rebuiltTex.IsDisposed);
        Assert.True(manager.ReapplyTexturesCallCount > reapplyBefore);
        Assert.True(manager.TryGetTexture("crate_diff", out var activeTex));
        Assert.Same(rebuiltTex, activeTex);
        Assert.Same(rebuiltTex, subset.DiffuseMap);
        Assert.False(manager.TryGetTexture("closed_tex", out _));

        rebuiltTex.Dispose();
    }

    private sealed class TrackingDisposableBackBuffer : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    [Fact]
    public void SharpDevice_PrepareAndResizeSwapChain_UnbindsFlushesDisposesBeforeResizeAndDisposesBackBuffer()
    {
        var log = new List<string>();
        var backBuffer = new TrackingDisposableBackBuffer();
        const string expectedView = "new-rtv";

        string view = SharpDevice.PrepareAndResizeSwapChain(
            releaseFont: () => log.Add("font:release"),
            resetRenderTargets: () => log.Add("ctx:resetTargets"),
            clearPipelineState: () => log.Add("ctx:clearState"),
            flushContext: () => log.Add("ctx:flush"),
            invalidateStateCache: () => log.Add("cache:invalidate"),
            disposeViews: () => log.Add("views:dispose"),
            resizeBuffers: () => log.Add("swapchain:resizeBuffers"),
            acquireBackBuffer: () =>
            {
                log.Add("swapchain:getBackBuffer");
                return backBuffer;
            },
            updateBackBufferDependents: bb =>
            {
                Assert.Same(backBuffer, bb);
                Assert.Equal(0, bb.DisposeCount);
                log.Add("font:updateResources");
            },
            createBackBufferView: bb =>
            {
                Assert.Same(backBuffer, bb);
                Assert.Equal(0, bb.DisposeCount);
                log.Add("rtv:create");
                return expectedView;
            });

        Assert.Equal(expectedView, view);
        Assert.Equal(1, backBuffer.DisposeCount);
        Assert.Equal(
            [
                "font:release",
                "ctx:resetTargets",
                "ctx:clearState",
                "ctx:flush",
                "cache:invalidate",
                "views:dispose",
                "swapchain:resizeBuffers",
                "swapchain:getBackBuffer",
                "font:updateResources",
                "rtv:create",
            ],
            log);
    }

    [Fact]
    public void SharpDevice_PrepareAndResizeSwapChain_DisposesBackBufferWhenFontUpdateOrViewCreationThrows()
    {
        // Case 1: updateBackBufferDependents (Font.UpdateResources) throws -> backBuffer is still disposed.
        var backBuffer1 = new TrackingDisposableBackBuffer();
        Assert.Throws<InvalidOperationException>(() =>
            SharpDevice.PrepareAndResizeSwapChain<TrackingDisposableBackBuffer, object>(
                releaseFont: null,
                resetRenderTargets: null,
                clearPipelineState: null,
                flushContext: null,
                invalidateStateCache: null,
                disposeViews: null,
                resizeBuffers: () => { },
                acquireBackBuffer: () => backBuffer1,
                updateBackBufferDependents: _ => throw new InvalidOperationException("font update failed"),
                createBackBufferView: _ => new object()));
        Assert.Equal(1, backBuffer1.DisposeCount);

        // Case 2: createBackBufferView (new RenderTargetView) throws -> backBuffer is still disposed.
        var backBuffer2 = new TrackingDisposableBackBuffer();
        Assert.Throws<InvalidOperationException>(() =>
            SharpDevice.PrepareAndResizeSwapChain<TrackingDisposableBackBuffer, object>(
                releaseFont: null,
                resetRenderTargets: null,
                clearPipelineState: null,
                flushContext: null,
                invalidateStateCache: null,
                disposeViews: null,
                resizeBuffers: () => { },
                acquireBackBuffer: () => backBuffer2,
                updateBackBufferDependents: null,
                createBackBufferView: _ => throw new InvalidOperationException("rtv creation failed")));
        Assert.Equal(1, backBuffer2.DisposeCount);
    }

    [Theory]
    [InlineData("updateBackBufferDependents")]
    [InlineData("createBackBufferView")]
    public void SharpDevice_PrepareAndResizeSwapChain_ReleasesFontOnPartialFailureAndPreservesOriginalException(string failingStage)
    {
        var log = new List<string>();
        var backBuffer = new TrackingDisposableBackBuffer();
        int releaseCalls = 0;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            SharpDevice.PrepareAndResizeSwapChain<TrackingDisposableBackBuffer, object>(
                releaseFont: () =>
                {
                    releaseCalls++;
                    log.Add($"font:release:{releaseCalls}");
                },
                resetRenderTargets: () => log.Add("ctx:resetTargets"),
                clearPipelineState: null,
                flushContext: null,
                invalidateStateCache: null,
                disposeViews: null,
                resizeBuffers: () => log.Add("swapchain:resizeBuffers"),
                acquireBackBuffer: () => backBuffer,
                updateBackBufferDependents: _ =>
                {
                    log.Add("font:updateResources");
                    if (failingStage == "updateBackBufferDependents")
                        throw new InvalidOperationException("font update failed");
                },
                createBackBufferView: _ =>
                {
                    log.Add("rtv:create");
                    if (failingStage == "createBackBufferView")
                        throw new InvalidOperationException("rtv creation failed");
                    return new object();
                }));

        Assert.Equal(failingStage == "updateBackBufferDependents" ? "font update failed" : "rtv creation failed", ex.Message);
        Assert.Equal(2, releaseCalls);
        Assert.Equal(1, backBuffer.DisposeCount);
        Assert.Equal("font:release:2", log[^1]);
    }

    [Fact]
    public void SharpDevice_PrepareAndResizeSwapChain_SuppressesRollbackExceptionFromReleaseFont()
    {
        var backBuffer = new TrackingDisposableBackBuffer();
        int releaseCalls = 0;

        var ex = Assert.Throws<SharpDXException>(() =>
            SharpDevice.PrepareAndResizeSwapChain<TrackingDisposableBackBuffer, object>(
                releaseFont: () =>
                {
                    releaseCalls++;
                    if (releaseCalls == 2)
                        throw new InvalidOperationException("secondary font release error");
                },
                resetRenderTargets: null,
                clearPipelineState: null,
                flushContext: null,
                invalidateStateCache: null,
                disposeViews: null,
                resizeBuffers: () => { },
                acquireBackBuffer: () => backBuffer,
                updateBackBufferDependents: _ => { },
                createBackBufferView: _ => throw new SharpDXException(SharpDX.DXGI.ResultCode.DeviceRemoved)));

        Assert.Equal(SharpDX.DXGI.ResultCode.DeviceRemoved.Result, ex.ResultCode);
        Assert.Equal(2, releaseCalls);
        Assert.Equal(1, backBuffer.DisposeCount);
    }

    [Fact]
    public void SharpRenderer_Dispose_ReleasesAdditionalGpuResourceOwnersAndSurvivesOwnerException()
    {
        var log = new List<string>();
        var renderer = new SharpRenderer();
        var throwingOwner = new RecordingGpuOwner("throwing", log) { ThrowOnRelease = true };
        var healthyOwner = new RecordingGpuOwner("healthy", log);

        renderer.RegisterGpuResourceOwner(throwingOwner);
        renderer.RegisterGpuResourceOwner(healthyOwner);
        // Registering Assets as an additional owner must not double-release it.
        renderer.RegisterGpuResourceOwner(renderer.Assets);

        renderer.Dispose();

        Assert.True(renderer.IsDisposed);
        Assert.Equal(1, throwingOwner.ReleaseCount);
        Assert.Equal(1, healthyOwner.ReleaseCount);
        Assert.Equal(["release:throwing", "release:healthy"], log);

        // Second Dispose is a no-op.
        renderer.Dispose();
        Assert.Equal(1, throwingOwner.ReleaseCount);
        Assert.Equal(1, healthyOwner.ReleaseCount);
    }

    [Fact]
    public void DeviceRecoveryCoordinator_TryRecover_RollsBackCompletedRebuildStagesAndOwnersInReverseOrder()
    {
        var log = new List<string>();
        var textureOwner = new RecordingGpuOwner("textures", log);
        var assetOwner = new RecordingGpuOwner("assets", log) { ThrowOnRebuild = true };
        var extraOwner = new RecordingGpuOwner("extra", log);

        bool result = DeviceRecoveryCoordinator.TryRecover(
            renderer: null,
            releaseOwners: null,
            releaseShaders: () => log.Add("release:shaders"),
            releaseDefaultTextures: () => log.Add("release:defaultTextures"),
            releaseWidgetMeshes: () => log.Add("release:widgetMeshes"),
            releaseTrackedBuffers: () => log.Add("release:trackedBuffers"),
            recreateDevice: () => log.Add("recreate:device"),
            rebuildDefaultTextures: () => log.Add("rebuild:defaultTextures"),
            rebuildShaders: () => log.Add("rebuild:shaders"),
            rebuildWidgetMeshes: () => log.Add("rebuild:widgetMeshes"),
            textureOwner: textureOwner,
            assetOwner: assetOwner,
            additionalRebuildOwners: [extraOwner]);

        Assert.False(result);
        Assert.Equal(2, textureOwner.ReleaseCount);
        Assert.Equal(1, textureOwner.RebuildCount);
        Assert.Equal(2, assetOwner.ReleaseCount);
        Assert.Equal(1, assetOwner.RebuildCount);
        Assert.Equal(1, extraOwner.ReleaseCount);
        Assert.Equal(0, extraOwner.RebuildCount);

        Assert.Equal(
            [
                // Phase 1: initial release
                "release:textures",
                "release:assets",
                "release:extra",
                "release:shaders",
                "release:defaultTextures",
                "release:widgetMeshes",
                "release:trackedBuffers",
                // Phase 2: recreate
                "recreate:device",
                // Phase 3: partial rebuild before assetOwner throws
                "rebuild:defaultTextures",
                "rebuild:shaders",
                "rebuild:widgetMeshes",
                "rebuild:textures",
                "rebuild:assets",
                // Rollback: failing stage first, then completed stages/owners in reverse order
                "release:assets",
                "release:textures",
                "release:widgetMeshes",
                "release:shaders",
                "release:defaultTextures",
            ],
            log);
    }

    [Fact]
    public void DeviceRecoveryCoordinator_TryRecover_EarlyRebuildFailureRollsBackOnlyCompletedStages()
    {
        var log = new List<string>();
        var textureOwner = new RecordingGpuOwner("textures", log);

        bool result = DeviceRecoveryCoordinator.TryRecover(
            renderer: null,
            releaseOwners: null,
            releaseShaders: () => log.Add("release:shaders"),
            releaseDefaultTextures: () => log.Add("release:defaultTextures"),
            releaseWidgetMeshes: () => log.Add("release:widgetMeshes"),
            releaseTrackedBuffers: null,
            recreateDevice: () => log.Add("recreate:device"),
            rebuildDefaultTextures: () => log.Add("rebuild:defaultTextures"),
            rebuildShaders: () =>
            {
                log.Add("rebuild:shaders");
                throw new InvalidOperationException("shader compile failed");
            },
            rebuildWidgetMeshes: () => log.Add("rebuild:widgetMeshes"),
            textureOwner: textureOwner,
            assetOwner: null);

        Assert.False(result);
        Assert.Equal(1, textureOwner.ReleaseCount);
        Assert.Equal(0, textureOwner.RebuildCount);
        Assert.Equal(
            [
                "release:textures",
                "release:shaders",
                "release:defaultTextures",
                "release:widgetMeshes",
                "recreate:device",
                "rebuild:defaultTextures",
                "rebuild:shaders",
                "release:shaders",
                "release:defaultTextures",
            ],
            log);
    }

    [Fact]
    public void DeviceRecoveryCoordinator_TryRecover_RollbackSurvivesReleaseExceptionsAndContinuesInReverseOrder()
    {
        var log = new List<string>();
        var textureOwner = new RecordingGpuOwner("textures", log);
        var assetOwner = new RecordingGpuOwner("assets", log);
        var extra1 = new RecordingGpuOwner("extra1", log);
        var extra2 = new RecordingGpuOwner("extra2", log) { ThrowOnRebuild = true };

        bool result = DeviceRecoveryCoordinator.TryRecover(
            renderer: null,
            releaseOwners: null,
            releaseShaders: () => log.Add("release:shaders"),
            releaseDefaultTextures: () => log.Add("release:defaultTextures"),
            releaseWidgetMeshes: () => log.Add("release:widgetMeshes"),
            releaseTrackedBuffers: null,
            recreateDevice: () =>
            {
                log.Add("recreate:device");
                extra1.ThrowOnRelease = true;
            },
            rebuildDefaultTextures: () => log.Add("rebuild:defaultTextures"),
            rebuildShaders: () => log.Add("rebuild:shaders"),
            rebuildWidgetMeshes: () => log.Add("rebuild:widgetMeshes"),
            textureOwner: textureOwner,
            assetOwner: assetOwner,
            additionalRebuildOwners: [extra1, extra2]);

        Assert.False(result);
        int rollbackStart = log.IndexOf("rebuild:extra2") + 1;
        Assert.Equal(
            [
                "release:extra2",
                "release:extra1",
                "release:assets",
                "release:textures",
                "release:widgetMeshes",
                "release:shaders",
                "release:defaultTextures",
            ],
            log.GetRange(rollbackStart, log.Count - rollbackStart));
    }

    [Theory]
    [InlineData(1280, 720, 1280, 720)]
    [InlineData(1, 1, 1, 1)]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-10, 480, 1, 480)]
    [InlineData(800, -5, 800, 1)]
    [InlineData(0, 600, 1, 600)]
    public void SharpDevice_ResolveClientDimensions_ClampsNonPositiveDimensionsToOne(
        int inputWidth,
        int inputHeight,
        int expectedWidth,
        int expectedHeight)
    {
        var (width, height) = SharpDevice.ResolveClientDimensions(new System.Drawing.Size(inputWidth, inputHeight));

        Assert.Equal(expectedWidth, width);
        Assert.Equal(expectedHeight, height);
    }

    private sealed class TrackingDisposableResource : IDisposable
    {
        private readonly string _name;
        private readonly List<string> _disposeLog;

        public TrackingDisposableResource(string name = null, List<string> disposeLog = null)
        {
            _name = name;
            _disposeLog = disposeLog;
        }

        public int DisposeCount { get; private set; }

        public void Dispose()
        {
            DisposeCount++;
            if (_name != null)
                _disposeLog?.Add(_name);
        }
    }

    [Fact]
    public void SharpDevice_CreateResizeViews_ReturnsAllViewsAndDisposesIntermediateTextures()
    {
        var backBufferView = new TrackingDisposableResource("backBufferView");
        var depthTexture = new TrackingDisposableResource("depthTexture");
        var depthView = new TrackingDisposableResource("depthView");
        var selectionMaskTexture = new TrackingDisposableResource("selectionMaskTexture");
        var selectionMaskView = new TrackingDisposableResource("selectionMaskView");
        var selectionMaskResourceView = new TrackingDisposableResource("selectionMaskResourceView");

        var views = SharpDevice.CreateResizeViews(
            createBackBufferView: () => backBufferView,
            createDepthTexture: () => depthTexture,
            createDepthView: tex =>
            {
                Assert.Same(depthTexture, tex);
                Assert.Equal(0, tex.DisposeCount);
                return depthView;
            },
            createSelectionMaskTexture: () => selectionMaskTexture,
            createSelectionMaskView: tex =>
            {
                Assert.Same(selectionMaskTexture, tex);
                Assert.Equal(0, tex.DisposeCount);
                return selectionMaskView;
            },
            createSelectionMaskResourceView: tex =>
            {
                Assert.Same(selectionMaskTexture, tex);
                Assert.Equal(0, tex.DisposeCount);
                return selectionMaskResourceView;
            });

        Assert.Same(backBufferView, views.BackBufferView);
        Assert.Same(depthView, views.DepthView);
        Assert.Same(selectionMaskView, views.SelectionMaskView);
        Assert.Same(selectionMaskResourceView, views.SelectionMaskResourceView);

        Assert.Equal(0, backBufferView.DisposeCount);
        Assert.Equal(1, depthTexture.DisposeCount);
        Assert.Equal(0, depthView.DisposeCount);
        Assert.Equal(1, selectionMaskTexture.DisposeCount);
        Assert.Equal(0, selectionMaskView.DisposeCount);
        Assert.Equal(0, selectionMaskResourceView.DisposeCount);
    }

    [Theory]
    [InlineData("depthTexture")]
    [InlineData("depthView")]
    [InlineData("selectionMaskTexture")]
    [InlineData("selectionMaskView")]
    [InlineData("selectionMaskResourceView")]
    public void SharpDevice_CreateResizeViews_DisposesAllPreviouslyCreatedViewsOnPartialFailure(string failingStage)
    {
        var disposeLog = new List<string>();
        var backBufferView = new TrackingDisposableResource("backBufferView", disposeLog);
        var depthTexture = new TrackingDisposableResource("depthTexture", disposeLog);
        var depthView = new TrackingDisposableResource("depthView", disposeLog);
        var selectionMaskTexture = new TrackingDisposableResource("selectionMaskTexture", disposeLog);
        var selectionMaskView = new TrackingDisposableResource("selectionMaskView", disposeLog);

        Assert.Throws<InvalidOperationException>((Action)(() =>
            SharpDevice.CreateResizeViews(
                createBackBufferView: () => backBufferView,
                createDepthTexture: () =>
                {
                    if (failingStage == "depthTexture")
                        throw new InvalidOperationException("depth texture allocation failed");
                    return depthTexture;
                },
                createDepthView: _ =>
                {
                    if (failingStage == "depthView")
                        throw new InvalidOperationException("depth view creation failed");
                    return depthView;
                },
                createSelectionMaskTexture: () =>
                {
                    if (failingStage == "selectionMaskTexture")
                        throw new InvalidOperationException("selection mask texture allocation failed");
                    return selectionMaskTexture;
                },
                createSelectionMaskView: _ =>
                {
                    if (failingStage == "selectionMaskView")
                        throw new InvalidOperationException("selection mask RTV creation failed");
                    return selectionMaskView;
                },
                createSelectionMaskResourceView: _ =>
                {
                    if (failingStage == "selectionMaskResourceView")
                        throw new InvalidOperationException("selection mask SRV creation failed");
                    return new TrackingDisposableResource("selectionMaskResourceView", disposeLog);
                })));

        Assert.Equal(1, backBufferView.DisposeCount);

        switch (failingStage)
        {
            case "depthTexture":
                Assert.Equal(0, depthTexture.DisposeCount);
                Assert.Equal(0, depthView.DisposeCount);
                Assert.Equal(["backBufferView"], disposeLog);
                break;
            case "depthView":
                Assert.Equal(1, depthTexture.DisposeCount);
                Assert.Equal(0, depthView.DisposeCount);
                Assert.Equal(["depthTexture", "backBufferView"], disposeLog);
                break;
            case "selectionMaskTexture":
                Assert.Equal(1, depthTexture.DisposeCount);
                Assert.Equal(1, depthView.DisposeCount);
                Assert.Equal(0, selectionMaskTexture.DisposeCount);
                Assert.Equal(["depthTexture", "depthView", "backBufferView"], disposeLog);
                break;
            case "selectionMaskView":
                Assert.Equal(1, depthTexture.DisposeCount);
                Assert.Equal(1, depthView.DisposeCount);
                Assert.Equal(1, selectionMaskTexture.DisposeCount);
                Assert.Equal(0, selectionMaskView.DisposeCount);
                Assert.Equal(["depthTexture", "selectionMaskTexture", "depthView", "backBufferView"], disposeLog);
                break;
            case "selectionMaskResourceView":
                Assert.Equal(1, depthTexture.DisposeCount);
                Assert.Equal(1, depthView.DisposeCount);
                Assert.Equal(1, selectionMaskTexture.DisposeCount);
                Assert.Equal(1, selectionMaskView.DisposeCount);
                Assert.Equal(["depthTexture", "selectionMaskTexture", "selectionMaskView", "depthView", "backBufferView"], disposeLog);
                break;
        }
    }

    [Theory]
    [InlineData("backBufferView")]
    [InlineData("depthTexture")]
    [InlineData("depthView")]
    [InlineData("selectionMaskTexture")]
    [InlineData("selectionMaskView")]
    [InlineData("selectionMaskResourceView")]
    public void SharpDevice_CreateResizeViews_InvokesReleaseBackBufferDependentsOnPartialFailure(string failingStage)
    {
        var disposeLog = new List<string>();
        var backBufferView = new TrackingDisposableResource("backBufferView", disposeLog);
        var depthTexture = new TrackingDisposableResource("depthTexture", disposeLog);
        var depthView = new TrackingDisposableResource("depthView", disposeLog);
        var selectionMaskTexture = new TrackingDisposableResource("selectionMaskTexture", disposeLog);
        var selectionMaskView = new TrackingDisposableResource("selectionMaskView", disposeLog);
        int releaseDependentsCalls = 0;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            SharpDevice.CreateResizeViews(
                createBackBufferView: () =>
                {
                    if (failingStage == "backBufferView")
                        throw new InvalidOperationException("backBufferView failed");
                    return backBufferView;
                },
                createDepthTexture: () =>
                {
                    if (failingStage == "depthTexture")
                        throw new InvalidOperationException("depthTexture failed");
                    return depthTexture;
                },
                createDepthView: _ =>
                {
                    if (failingStage == "depthView")
                        throw new InvalidOperationException("depthView failed");
                    return depthView;
                },
                createSelectionMaskTexture: () =>
                {
                    if (failingStage == "selectionMaskTexture")
                        throw new InvalidOperationException("selectionMaskTexture failed");
                    return selectionMaskTexture;
                },
                createSelectionMaskView: _ =>
                {
                    if (failingStage == "selectionMaskView")
                        throw new InvalidOperationException("selectionMaskView failed");
                    return selectionMaskView;
                },
                createSelectionMaskResourceView: _ =>
                {
                    if (failingStage == "selectionMaskResourceView")
                        throw new InvalidOperationException("selectionMaskResourceView failed");
                    return new TrackingDisposableResource("selectionMaskResourceView", disposeLog);
                },
                releaseBackBufferDependents: () =>
                {
                    releaseDependentsCalls++;
                    disposeLog.Add("backBufferDependents");
                }));

        Assert.Equal($"{failingStage} failed", ex.Message);
        Assert.Equal(1, releaseDependentsCalls);
        Assert.Equal("backBufferDependents", disposeLog[^1]);
    }

    [Fact]
    public void SharpDevice_CreateResizeViews_DoesNotInvokeReleaseBackBufferDependentsOnSuccessAndSuppressesRollbackExceptionOnFailure()
    {
        int successRollbackCalls = 0;
        var views = SharpDevice.CreateResizeViews(
            createBackBufferView: () => new TrackingDisposableResource("backBufferView"),
            createDepthTexture: () => new TrackingDisposableResource("depthTexture"),
            createDepthView: _ => new TrackingDisposableResource("depthView"),
            createSelectionMaskTexture: () => new TrackingDisposableResource("selectionMaskTexture"),
            createSelectionMaskView: _ => new TrackingDisposableResource("selectionMaskView"),
            createSelectionMaskResourceView: _ => new TrackingDisposableResource("selectionMaskResourceView"),
            releaseBackBufferDependents: () => successRollbackCalls++);

        Assert.NotNull(views.BackBufferView);
        Assert.Equal(0, successRollbackCalls);

        var backBufferView = new TrackingDisposableResource("backBufferView");
        int failureRollbackCalls = 0;

        var ex = Assert.Throws<SharpDXException>(() =>
            SharpDevice.CreateResizeViews(
                createBackBufferView: () => backBufferView,
                createDepthTexture: (Func<TrackingDisposableResource>)(() => throw new SharpDXException(SharpDX.DXGI.ResultCode.DeviceReset)),
                createDepthView: _ => new TrackingDisposableResource("depthView"),
                createSelectionMaskTexture: () => new TrackingDisposableResource("selectionMaskTexture"),
                createSelectionMaskView: _ => new TrackingDisposableResource("selectionMaskView"),
                createSelectionMaskResourceView: _ => new TrackingDisposableResource("selectionMaskResourceView"),
                releaseBackBufferDependents: () =>
                {
                    failureRollbackCalls++;
                    throw new InvalidOperationException("secondary rollback error");
                }));

        Assert.Equal(SharpDX.DXGI.ResultCode.DeviceReset.Result, ex.ResultCode);
        Assert.Equal(1, failureRollbackCalls);
        Assert.Equal(1, backBufferView.DisposeCount);
    }

    private sealed class FakeRenderTargetView : RenderTargetView
    {
        public int DisposeCount { get; private set; }

        public FakeRenderTargetView(int id) : base(new IntPtr(id))
        {
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            DisposeCount++;
            NativePointer = IntPtr.Zero;
        }
    }

    private sealed class FakeDepthStencilView : DepthStencilView
    {
        public int DisposeCount { get; private set; }

        public FakeDepthStencilView(int id) : base(new IntPtr(id))
        {
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            DisposeCount++;
            NativePointer = IntPtr.Zero;
        }
    }

    private sealed class HeadlessResizeHost
    {
        public event EventHandler Resize;

        public int ResizeSubscriberCount => Resize?.GetInvocationList().Length ?? 0;

        public void Subscribe(EventHandler handler) => Resize += handler;

        public void Unsubscribe(EventHandler handler) => Resize -= handler;

        public void RaiseResize() => Resize?.Invoke(this, EventArgs.Empty);
    }

    private static SharpDevice CreateHeadlessSharpDevice(
        HeadlessResizeHost resizeHost,
        Action<SharpDevice> initializeDeviceResources = null) =>
        new SharpDevice(
            control: null,
            debug: false,
            initializeDeviceResources: initializeDeviceResources ?? (_ => { }),
            subscribeResize: resizeHost.Subscribe,
            unsubscribeResize: resizeHost.Unsubscribe);

    private static int GetControlResizeSubscriberCount(System.Windows.Forms.Control control)
    {
        var eventKeyField = typeof(System.Windows.Forms.Control).GetField("s_resizeEvent", BindingFlags.Static | BindingFlags.NonPublic)
            ?? typeof(System.Windows.Forms.Control).GetField("EventResize", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(eventKeyField);
        var eventsProperty = typeof(System.ComponentModel.Component).GetProperty("Events", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(eventsProperty);
        var events = (System.ComponentModel.EventHandlerList)eventsProperty.GetValue(control)!;
        var handler = events[eventKeyField.GetValue(null)!];
        return handler == null ? 0 : handler.GetInvocationList().Length;
    }

    private sealed class RecordingTextureProviderOwner : ITextureProvider, IGpuResourceOwner
    {
        public int ReleaseCount { get; private set; }
        public int RebuildCount { get; private set; }
        public int DisposeTexturesCount { get; private set; }

        public ShaderResourceView GetTextureFromDictionary(Material_0007 material) => null;
        public ShaderResourceView GetTextureFromDictionary(string name) => null;
        public ShaderResourceView GetTextureFromDictionary(uint assetID) => null;
        public bool TryGetTexture(string name, out ShaderResourceView texture) { texture = null; return false; }
        public bool TryGetTexture(uint assetID, out ShaderResourceView texture) { texture = null; return false; }
        public bool IsSelected(string texture) => false;
        public void DisposeTextures() => DisposeTexturesCount++;
        public void ClearTextures() { }
        public void ReleaseGpuResources() => ReleaseCount++;
        public void RebuildGpuResources(SharpRenderer renderer) => RebuildCount++;
    }

    [Fact]
    public void SharpDevice_ConstructorFailure_LeavesZeroResizeSubscribersAndReleasesPartialResources()
    {
        var resizeHost = new HeadlessResizeHost();
        var partialBackBuffer = new FakeRenderTargetView(0x101);
        var partialDepthView = new FakeDepthStencilView(0x102);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            CreateHeadlessSharpDevice(resizeHost, device =>
            {
                device.SetTestRenderTargets(partialBackBuffer, partialDepthView);
                throw new InvalidOperationException("simulated D3D11 init failure");
            }));

        Assert.Equal("simulated D3D11 init failure", ex.Message);
        Assert.Equal(0, resizeHost.ResizeSubscriberCount);
        Assert.Equal(1, partialBackBuffer.DisposeCount);
        Assert.Equal(1, partialDepthView.DisposeCount);

        // Raising Resize after failed construction must not invoke any leaked handler.
        resizeHost.RaiseResize();

        if (OperatingSystem.IsWindows())
        {
            using var control = new System.Windows.Forms.Control();
            Assert.Throws<InvalidOperationException>(() =>
                new SharpDevice(control, debug: false, _ => throw new InvalidOperationException("winforms init failure")));
            Assert.Equal(0, GetControlResizeSubscriberCount(control));
        }
    }

    [Fact]
    public void SharpDevice_ConstructorSuccess_SubscribesResizeAndDisposeUnsubscribes()
    {
        var resizeHost = new HeadlessResizeHost();

        using var device = CreateHeadlessSharpDevice(resizeHost);

        Assert.Equal(1, resizeHost.ResizeSubscriberCount);
        Assert.False(device.MustResize);

        resizeHost.RaiseResize();
        Assert.True(device.MustResize);

        device.Dispose();
        Assert.True(device.IsDisposed);
        Assert.Equal(0, resizeHost.ResizeSubscriberCount);

        if (OperatingSystem.IsWindows())
        {
            using var control = new System.Windows.Forms.Control();
            using var winFormsDevice = new SharpDevice(control, debug: false, _ => { });
            Assert.Equal(1, GetControlResizeSubscriberCount(control));
            winFormsDevice.Dispose();
            Assert.Equal(0, GetControlResizeSubscriberCount(control));
        }
    }

    [Theory]
    [InlineData("LoadModels")]
    [InlineData("SetSharpShader")]
    [InlineData("LoadTexture")]
    public void SharpRenderer_InitializePostDeviceResources_DisposesRendererAndDeviceWhenSetupThrows(string failingStage)
    {
        var resizeHost = new HeadlessResizeHost();
        var device = CreateHeadlessSharpDevice(resizeHost);
        var textureOwner = new RecordingTextureProviderOwner();
        var renderer = new SharpRenderer(assets: null, textureProvider: textureOwner);
        renderer.device = device;
        var partialWhite = new FakeShaderResourceView(0x201);
        renderer.whiteDefault = partialWhite;
        device.WhiteDefault = partialWhite;

        Assert.Equal(1, resizeHost.ResizeSubscriberCount);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            renderer.InitializePostDeviceResources(
                clientSizeProvider: () => new System.Drawing.Size(800, 600),
                loadModels: () =>
                {
                    if (failingStage == "LoadModels")
                        throw new InvalidOperationException("LoadModels failed");
                },
                setSharpShader: () =>
                {
                    if (failingStage == "SetSharpShader")
                        throw new InvalidOperationException("SetSharpShader failed");
                },
                loadTexture: () =>
                {
                    if (failingStage == "LoadTexture")
                        throw new InvalidOperationException("LoadTexture failed");
                }));

        Assert.Equal($"{failingStage} failed", ex.Message);
        Assert.True(renderer.IsDisposed);
        Assert.True(device.IsDisposed);
        Assert.Equal(0, resizeHost.ResizeSubscriberCount);
        Assert.Equal(1, textureOwner.ReleaseCount);
        Assert.Null(renderer.whiteDefault);
        Assert.True(partialWhite.IsDisposed);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 600)]
    [InlineData(800, 0)]
    [InlineData(-10, 600)]
    [InlineData(800, -5)]
    public void SharpDevice_Resize_SetsMustResizeTrueWhenClientDimensionsAreNonPositive(int width, int height)
    {
        var resizeHost = new HeadlessResizeHost();
        using var device = CreateHeadlessSharpDevice(resizeHost);
        device.TestClientSizeProvider = () => new System.Drawing.Size(width, height);

        Assert.False(device.MustResize);
        Assert.False(device.HasValidRenderTargets);

        DxgiDeviceLossKind result = device.Resize();

        Assert.Equal(DxgiDeviceLossKind.None, result);
        Assert.True(device.MustResize);
        Assert.False(device.HasValidRenderTargets);
    }

    [Fact]
    public void SharpDevice_HasValidRenderTargets_RequiresBothBackBufferAndZBufferViews()
    {
        var resizeHost = new HeadlessResizeHost();
        using var device = CreateHeadlessSharpDevice(resizeHost);
        var backBuffer = new FakeRenderTargetView(0x301);
        var depthView = new FakeDepthStencilView(0x302);

        Assert.False(device.HasValidRenderTargets);

        device.SetTestRenderTargets(backBuffer, null);
        Assert.False(device.HasValidRenderTargets);

        device.SetTestRenderTargets(null, depthView);
        Assert.False(device.HasValidRenderTargets);

        device.SetTestRenderTargets(backBuffer, depthView);
        Assert.True(device.HasValidRenderTargets);

        device.ReleaseDeviceResources();
        Assert.False(device.HasValidRenderTargets);
    }

    [Fact]
    public void SharpRenderer_MainLoop_TriggersResizeWhenRenderTargetsInvalidAndSkipsClearIfStillInvalid()
    {
        var resizeHost = new HeadlessResizeHost();
        using var device = CreateHeadlessSharpDevice(resizeHost);
        int resizeCalls = 0;
        int clearCalls = 0;

        device.TestClientSizeProvider = () =>
        {
            resizeCalls++;
            return new System.Drawing.Size(0, 0);
        };
        device.TestClearCallback = _ => clearCalls++;

        using var renderer = new SharpRenderer();
        renderer.device = device;

        Assert.False(device.MustResize);
        Assert.False(device.HasValidRenderTargets);

        PresentOutcome outcome = renderer.MainLoop(new System.Drawing.Size(800, 600));

        Assert.Equal(PresentOutcome.Presented, outcome);
        Assert.Equal(1, resizeCalls);
        Assert.True(device.MustResize);
        Assert.False(device.HasValidRenderTargets);
        Assert.Equal(0, clearCalls);
    }

    [Theory]
    [InlineData(DxgiDeviceLossKind.DeviceReset, PresentOutcome.DeviceReset)]
    [InlineData(DxgiDeviceLossKind.DeviceRemoved, PresentOutcome.DeviceRemoved)]
    public void SharpRenderer_MainLoop_HandlesDeviceLossWhenResizeTriggeredByInvalidRenderTargets(
        DxgiDeviceLossKind resizeLoss,
        PresentOutcome expectedOutcome)
    {
        var resizeHost = new HeadlessResizeHost();
        using var device = CreateHeadlessSharpDevice(resizeHost);
        int resizeCalls = 0;
        int clearCalls = 0;

        device.TestResizeOverride = () =>
        {
            resizeCalls++;
            return resizeLoss;
        };
        device.TestClearCallback = _ => clearCalls++;

        using var renderer = new SharpRenderer();
        renderer.device = device;

        PresentOutcome outcome = renderer.MainLoop(new System.Drawing.Size(800, 600));

        Assert.Equal(expectedOutcome, outcome);
        Assert.Equal(1, resizeCalls);
        Assert.Equal(0, clearCalls);
        Assert.True(renderer.IsDeviceLost);
        Assert.Equal(resizeLoss, renderer.DeviceLossReason);
    }

    [Fact]
    public void DeviceRecoveryCoordinator_TryRecover_FirstRebuildStageFailureRollsBackItselfSafely()
    {
        var log = new List<string>();
        bool throwOnReleaseDefaultTextures = false;

        bool result = DeviceRecoveryCoordinator.TryRecover(
            renderer: null,
            releaseOwners: null,
            releaseShaders: () => log.Add("release:shaders"),
            releaseDefaultTextures: () =>
            {
                log.Add("release:defaultTextures");
                if (throwOnReleaseDefaultTextures)
                    throw new InvalidOperationException("release failure during rollback");
            },
            releaseWidgetMeshes: () => log.Add("release:widgetMeshes"),
            releaseTrackedBuffers: null,
            recreateDevice: () =>
            {
                log.Add("recreate:device");
                throwOnReleaseDefaultTextures = true;
            },
            rebuildDefaultTextures: () =>
            {
                log.Add("rebuild:defaultTextures");
                throw new InvalidOperationException("default texture creation failed");
            },
            rebuildShaders: () => log.Add("rebuild:shaders"),
            rebuildWidgetMeshes: () => log.Add("rebuild:widgetMeshes"),
            textureOwner: null,
            assetOwner: null);

        Assert.False(result);
        Assert.Equal(
            [
                "release:shaders",
                "release:defaultTextures",
                "release:widgetMeshes",
                "recreate:device",
                "rebuild:defaultTextures",
                "release:defaultTextures",
            ],
            log);
    }

    [Fact]
    public void SharpRenderer_InitializeDeviceAndResources_DisposesRendererSkipsPostDeviceSetupAndRethrowsWhenDeviceCreationFails()
    {
        var log = new List<string>();
        var textureOwner = new RecordingTextureProviderOwner();
        var additionalOwner = new RecordingGpuOwner("additional", log);
        var renderer = new SharpRenderer(assets: null, textureProvider: textureOwner);
        renderer.RegisterGpuResourceOwner(additionalOwner);

        bool clientSizeCalled = false;
        bool loadModelsCalled = false;
        bool setSharpShaderCalled = false;
        bool loadTextureCalled = false;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            renderer.InitializeDeviceAndResources(
                createDevice: () => throw new InvalidOperationException("DirectX 11 adapter unavailable"),
                clientSizeProvider: () =>
                {
                    clientSizeCalled = true;
                    return new System.Drawing.Size(800, 600);
                },
                loadModels: () => loadModelsCalled = true,
                setSharpShader: () => setSharpShaderCalled = true,
                loadTexture: () => loadTextureCalled = true));

        Assert.Equal("DirectX 11 adapter unavailable", ex.Message);
        Assert.True(renderer.IsDisposed);
        Assert.Null(renderer.device);
        Assert.False(clientSizeCalled);
        Assert.False(loadModelsCalled);
        Assert.False(setSharpShaderCalled);
        Assert.False(loadTextureCalled);
        Assert.Equal(1, textureOwner.ReleaseCount);
        Assert.Equal(1, additionalOwner.ReleaseCount);
    }

    [Fact]
    public void SharpRenderer_InitializeDeviceAndResources_DisposesRendererAndRethrowsWhenDeviceFactoryReturnsNull()
    {
        var textureOwner = new RecordingTextureProviderOwner();
        var renderer = new SharpRenderer(assets: null, textureProvider: textureOwner);
        bool postDeviceSetupCalled = false;

        Assert.Throws<InvalidOperationException>(() =>
            renderer.InitializeDeviceAndResources(
                createDevice: () => null,
                clientSizeProvider: () => new System.Drawing.Size(800, 600),
                loadModels: () => postDeviceSetupCalled = true,
                setSharpShader: () => postDeviceSetupCalled = true,
                loadTexture: () => postDeviceSetupCalled = true));

        Assert.True(renderer.IsDisposed);
        Assert.Null(renderer.device);
        Assert.False(postDeviceSetupCalled);
        Assert.Equal(1, textureOwner.ReleaseCount);
    }

    [Fact]
    public void SharpRenderer_InitializeDeviceAndResources_DisposesCreatedDeviceAndReleasesOwnersWithoutSecondaryExceptionWhenPostDeviceSetupFails()
    {
        var log = new List<string>();
        var resizeHost = new HeadlessResizeHost();
        var device = CreateHeadlessSharpDevice(resizeHost);
        var textureOwner = new RecordingTextureProviderOwner();
        var throwingOwner = new RecordingGpuOwner("throwing", log) { ThrowOnRelease = true };
        var cleanOwner = new RecordingGpuOwner("clean", log);
        var renderer = new SharpRenderer(assets: null, textureProvider: textureOwner);
        renderer.RegisterGpuResourceOwner(throwingOwner);
        renderer.RegisterGpuResourceOwner(cleanOwner);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            renderer.InitializeDeviceAndResources(
                createDevice: () => device,
                clientSizeProvider: () => new System.Drawing.Size(800, 600),
                loadModels: () => throw new InvalidOperationException("Widget mesh load failed"),
                setSharpShader: () => { },
                loadTexture: () => { }));

        Assert.Equal("Widget mesh load failed", ex.Message);
        Assert.Same(textureOwner, device.TextureProvider);
        Assert.Same(renderer.completeMeshList, device.MeshRegistry);
        Assert.True(renderer.IsDisposed);
        Assert.True(device.IsDisposed);
        Assert.Equal(0, resizeHost.ResizeSubscriberCount);
        Assert.Equal(1, textureOwner.ReleaseCount);
        Assert.Equal(1, throwingOwner.ReleaseCount);
        Assert.Equal(1, cleanOwner.ReleaseCount);
    }

    [Fact]
    public void SharpRenderer_SetSharpShaderAndLoadTexture_ThrowOnNullDeviceAndWhenDisposed()
    {
        var renderer = new SharpRenderer();

        Assert.Throws<InvalidOperationException>(() => renderer.SetSharpShader());
        Assert.Throws<InvalidOperationException>(() => renderer.LoadTexture());

        renderer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => renderer.SetSharpShader());
        Assert.Throws<ObjectDisposedException>(() => renderer.LoadTexture());
    }

    [Fact]
    public void SharpRenderer_RequestManualDeviceReset_GuardsNullDeviceUnlessRecoveryOverrideConfigured()
    {
        using var renderer = new SharpRenderer();
        var stateHistory = new List<DeviceRecoverySnapshot>();
        renderer.RecoveryStateChanged += stateHistory.Add;

        // Without a device or RecoveryAttemptOverride, manual reset is a no-op.
        renderer.RequestManualDeviceReset();
        Assert.Equal(DeviceRecoveryState.Active, renderer.RecoveryState.State);
        Assert.False(renderer.IsDeviceLost);
        Assert.Empty(stateHistory);

        // With RecoveryAttemptOverride configured, headless tests can still request manual reset.
        renderer.RecoveryAttemptOverride = () => true;
        renderer.RequestManualDeviceReset();
        Assert.Equal(DeviceRecoveryState.Recovering, renderer.RecoveryState.State);
        Assert.True(renderer.IsDeviceLost);
        Assert.Single(stateHistory);

        // Once disposed, manual reset is a no-op even if RecoveryAttemptOverride is set.
        renderer.Dispose();
        renderer.RequestManualDeviceReset();
        Assert.Single(stateHistory);
    }

    [Fact]
    public void SharpDevice_RecreateDevice_ThrowsObjectDisposedExceptionAfterDispose()
    {
        var resizeHost = new HeadlessResizeHost();
        var device = CreateHeadlessSharpDevice(resizeHost);
        device.Dispose();

        Assert.Throws<ObjectDisposedException>(() => device.RecreateDevice());
    }

    [Fact]
    public void SharpDevice_RecreateDevice_ThrowsInvalidOperationExceptionWhenControlIsNull()
    {
        var resizeHost = new HeadlessResizeHost();
        using var device = CreateHeadlessSharpDevice(resizeHost);

        Assert.Null(device.Control);
        Assert.Throws<InvalidOperationException>(() => device.RecreateDevice());
    }
}
