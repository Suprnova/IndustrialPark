using HipHopFile;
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
        public AssetFOG Fog { get; set; }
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
        public IEnumerable<Asset> Assets => AssetList;
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<Asset> SelectedAssets => [];
        public IEnumerable<uint> SelectedAssetIDs => [];

        public bool ContainsAsset(uint assetID) => AssetList.Exists(a => a.assetID == assetID);
        public bool ContainsAsset(Asset asset) => asset != null && AssetList.Contains(asset);
        public bool IsSameArchive(Archive other) => false;
        public void BeginTransaction() { }
        public void EndTransaction() { }
        public IDisposable BeginTransactionScope() => null;
        public void CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard) { }
        public void CollectReferencedTransformAssets(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs, ICollection<IRenderableAsset> destination) { }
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
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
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
    public void AssetSPLN_Dispose_HandlesNullAndNonNullVertexBuffersIdempotently()
    {
        var spln = (AssetSPLN)RuntimeHelpers.GetUninitializedObject(typeof(AssetSPLN));

        // Disposing before any buffer is allocated must not throw.
        spln.Dispose();

        var bufferList = new List<Buffer>();
        var fakeBuffer = new FakeBuffer(101);
        spln.AttachVertexBufferForTest(fakeBuffer, bufferList, count: 4);

        Assert.Contains(fakeBuffer, bufferList);
        Assert.False(fakeBuffer.IsDisposed);

        spln.Dispose();
        Assert.True(fakeBuffer.IsDisposed);
        Assert.DoesNotContain(fakeBuffer, bufferList);

        // Second dispose is idempotent.
        spln.Dispose();
        Assert.Empty(bufferList);
    }

    [Fact]
    public void AssetWIRE_Dispose_HandlesNullAndNonNullVertexBuffersIdempotently()
    {
        var wire = (AssetWIRE)RuntimeHelpers.GetUninitializedObject(typeof(AssetWIRE));

        // Disposing before any buffer is allocated must not throw.
        wire.Dispose();

        var bufferList = new List<Buffer>();
        var fakeBuffer = new FakeBuffer(102);
        wire.AttachVertexBufferForTest(fakeBuffer, bufferList, count: 6);

        Assert.Contains(fakeBuffer, bufferList);
        Assert.False(fakeBuffer.IsDisposed);

        wire.Dispose();
        Assert.True(fakeBuffer.IsDisposed);
        Assert.DoesNotContain(fakeBuffer, bufferList);

        // Second dispose is idempotent.
        wire.Dispose();
        Assert.Empty(bufferList);
    }

    [Fact]
    public void AssetRenderer_ReleaseAndRebuildGpuResources_InvokesOwnersSetupAndDispose()
    {
        var lifecycleAsset = new FakeLifecycleRenderableAsset { assetID = 0x1001u };
        var setupDisposeAsset = new FakeSetupAndDisposeRenderableAsset { assetID = 0x1002u };

        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        var assetRenderer = new AssetRenderer();
        assetRenderer.AddToRenderableAssets(lifecycleAsset);
        assetRenderer.AddToRenderableAssets(setupDisposeAsset);

        assetRenderer.ReleaseGpuResources();
        Assert.Equal(1, lifecycleAsset.ReleaseCalls);
        Assert.Equal(1, setupDisposeAsset.DisposeCalls);

        assetRenderer.RebuildGpuResources(renderer);
        Assert.Equal(1, lifecycleAsset.RebuildCalls);
        Assert.Equal(1, setupDisposeAsset.SetupCalls);
    }

    [Fact]
    public void AssetGpuResourceOwners_ImplementIGpuResourceOwnerAndReleaseSafely()
    {
        var ngms = (AssetNGMS)RuntimeHelpers.GetUninitializedObject(typeof(AssetNGMS));
        var dtrk = (AssetDTRK)RuntimeHelpers.GetUninitializedObject(typeof(AssetDTRK));
        var grsm = (AssetGRSM)RuntimeHelpers.GetUninitializedObject(typeof(AssetGRSM));
        var uift = (AssetUIFT)RuntimeHelpers.GetUninitializedObject(typeof(AssetUIFT));

        Assert.IsAssignableFrom<IGpuResourceOwner>(ngms);
        Assert.IsAssignableFrom<IGpuResourceOwner>(dtrk);
        Assert.IsAssignableFrom<IGpuResourceOwner>(grsm);
        Assert.IsAssignableFrom<IGpuResourceOwner>(uift);

        // Releasing with null/uninitialized GPU resources must not throw.
        ngms.ReleaseGpuResources();
        dtrk.ReleaseGpuResources();
        grsm.ReleaseGpuResources();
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
}
