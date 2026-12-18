using IndustrialPark;
using IndustrialPark.Assets;
using SharpDX;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class SharpDxCoreCollaboratorsTests
{
    private sealed class TrackingDisposable : IDisposable
    {
        private readonly object _lockToVerifyNotHeld;
        private int _disposeCount;

        public TrackingDisposable(object lockToVerifyNotHeld = null)
        {
            _lockToVerifyNotHeld = lockToVerifyNotHeld;
        }

        public int DisposeCount => Volatile.Read(ref _disposeCount);
        public bool WasLockHeldDuringDispose { get; private set; }

        public void Dispose()
        {
            if (_lockToVerifyNotHeld != null && Monitor.IsEntered(_lockToVerifyNotHeld))
                WasLockHeldDuringDispose = true;
            Interlocked.Increment(ref _disposeCount);
        }
    }

    private static RenderWareModelFile CreateDisposableModel()
    {
        var model = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        model.meshList = [null];
        return model;
    }

    private sealed class StubRenderAdapter : IAssetRenderAdapter
    {
        public uint AssetID { get; init; }
        public AssetType AssetType => default;
        public object TargetAsset => null;
        public bool IsSelected => false;
        public bool IsUI => false;
        public bool IsWidget => false;
        public bool IsJsp => false;
        public float UiSortZ => 0f;
        public Matrix World => Matrix.Identity;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public void CalculateTransformation(SharpRenderer renderer) { }
        public float GetDistanceFrom(Vector3 cameraPosition) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double deltaFrames) { }
        public void ResetMovementPreview() { }
    }

    private sealed class StubRenderableAsset : IRenderableAsset
    {
        public uint assetID { get; init; }
        public bool isSelected { get; set; }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public void CalculateTransformation(SharpRenderer renderer) { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
        public float GetDistanceFrom(Vector3 cameraPosition) => 0f;
    }

    private static AssetJSP CreateStubJsp(uint assetId)
    {
        var jsp = (AssetJSP)RuntimeHelpers.GetUninitializedObject(typeof(AssetJSP));
        jsp.assetID = assetId;
        jsp.assetType = AssetType.JSP;
        return jsp;
    }

    [Fact]
    public void MatrixRecalculationController_SupportsNestedScopesAndIdempotentDispose()
    {
        var controller = new MatrixRecalculationController();
        Assert.False(controller.IsPaused);

        IDisposable outer = controller.BeginPause();
        Assert.True(controller.IsPaused);

        IDisposable inner = controller.BeginPause();
        Assert.True(controller.IsPaused);

        // Disposing inner twice must not decrement the outer scope.
        inner.Dispose();
        inner.Dispose();
        Assert.True(controller.IsPaused);

        outer.Dispose();
        outer.Dispose();
        Assert.False(controller.IsPaused);

        // Manual pause remains active even after a nested scope ends.
        controller.IsPaused = true;
        using (controller.BeginPause())
            Assert.True(controller.IsPaused);
        Assert.True(controller.IsPaused);

        controller.IsPaused = false;
        Assert.False(controller.IsPaused);
    }

    [Fact]
    public void MatrixRecalculationController_HandlesConcurrentNestedScopes()
    {
        var controller = new MatrixRecalculationController();

        Parallel.For(0, 64, _ =>
        {
            using var scope1 = controller.BeginPause();
            Assert.True(controller.IsPaused);
            using var scope2 = controller.BeginPause();
            Assert.True(controller.IsPaused);
        });

        Assert.False(controller.IsPaused);
    }

    [Fact]
    public void JspAdapterRegistry_MaintainsFrontOrderingSnapshotCachingAndDisposesReplacedModel()
    {
        using var gpuResources = new GpuResourceRegistry();
        int versionChanges = 0;
        var registry = new JspAdapterRegistry(gpuResources, () => Interlocked.Increment(ref versionChanges));

        var model1 = CreateDisposableModel();
        var model1Replacement = CreateDisposableModel();
        var jsp1 = CreateStubJsp(0x1001);
        var jsp2 = CreateStubJsp(0x1002);
        var jsp1Replacement = CreateStubJsp(0x1001);

        gpuResources.SetModel(0x1001, model1);
        var adapter1 = new JspRenderAdapter(jsp1, gpuResources);
        var adapter2 = new JspRenderAdapter(jsp2, gpuResources);
        registry.Add(jsp1, adapter1);
        registry.Add(jsp2, adapter2);
        Assert.Same(model1, gpuResources.PeekModel(0x1001));

        // Most recently added JSP appears first.
        var snapshot1 = registry.GetAdaptersArray();
        Assert.Equal(2, snapshot1.Length);
        Assert.Same(adapter2, snapshot1[0]);
        Assert.Same(adapter1, snapshot1[1]);
        Assert.Equal(1, registry.AdaptersSnapshotRebuilds);

        // Repeated calls reuse cached snapshots.
        Assert.Same(snapshot1, registry.GetAdaptersArray());
        var jsps1 = registry.GetRenderableJspsArray();
        Assert.Same(jsps1, registry.GetRenderableJspsArray());
        Assert.Equal(1, registry.AdaptersSnapshotRebuilds);
        Assert.Equal(1, registry.RenderableJspsSnapshotRebuilds);
        Assert.Same(jsp2, jsps1[0]);
        Assert.Same(jsp1, jsps1[1]);

        // Replacing JSP with same assetID disposes the old adapter's model and updates linked list.
        var replacementAdapter = new JspRenderAdapter(jsp1Replacement, gpuResources);
        registry.Add(jsp1Replacement, replacementAdapter);

        Assert.Empty(model1.meshList);
        Assert.Null(gpuResources.PeekModel(0x1001));
        Assert.True(registry.TryGetAdapter(0x1001, out var current));
        Assert.Same(replacementAdapter, current);

        // Track a replacement model on the new adapter, then remove it to verify disposal on removal.
        gpuResources.SetModel(0x1001, model1Replacement);
        replacementAdapter.TrackCurrentModelIfUnset(gpuResources);
        Assert.Single(model1Replacement.meshList);
        Assert.Same(model1Replacement, gpuResources.PeekModel(0x1001));

        var snapshot2 = registry.GetAdaptersArray();
        Assert.Equal(2, snapshot2.Length);
        Assert.Same(replacementAdapter, snapshot2[0]);
        Assert.Same(adapter2, snapshot2[1]);
        Assert.Equal(2, registry.AdaptersSnapshotRebuilds);

        // GetOrCreateAdapter increments LookupCount and returns existing adapter.
        Assert.Same(replacementAdapter, registry.GetOrCreateAdapter(jsp1Replacement));
        Assert.Equal(1, registry.LookupCount);

        // Removal disposes owned GPU resources and invalidates snapshots.
        registry.Remove(jsp1Replacement);
        Assert.Empty(model1Replacement.meshList);
        Assert.Null(gpuResources.PeekModel(0x1001));
        Assert.False(registry.TryGetAdapter(0x1001, out _));
        var snapshot3 = registry.GetAdaptersArray();
        Assert.Single(snapshot3);
        Assert.Same(adapter2, snapshot3[0]);
        Assert.True(versionChanges >= 4);
    }

    [Fact]
    public void CameraProjectionCache_TracksDirtyInvalidationAndBitExactOverrides()
    {
        var cache = new CameraProjectionCache();
        Vector3 pos = Vector3.Zero;
        Vector3 fwd = Vector3.ForwardRH;
        Vector3 up = Vector3.Up;
        float fov = MathUtil.Pi / 3f;
        float aspect = 16f / 9f;
        float near = 0.1f;
        float far = 1000f;

        Matrix view1 = cache.GetViewMatrix(pos, fwd, up);
        Matrix view2 = cache.GetViewMatrix(pos, fwd, up);
        Assert.Equal(view1, view2);
        Assert.Equal(1, cache.ViewMatrixComputeCount);

        Matrix proj1 = cache.GetProjectionMatrix(fov, aspect, near, far, far);
        Assert.Equal(1, cache.ProjectionMatrixComputeCount);
        Assert.Equal(0, cache.OverrideProjectionMatrixComputeCount);

        Matrix overrideProj1 = cache.GetProjectionMatrix(fov, aspect, near, far, 250f);
        Matrix overrideProj2 = cache.GetProjectionMatrix(fov, aspect, near, far, 250f);
        Assert.Equal(overrideProj1, overrideProj2);
        Assert.Equal(1, cache.OverrideProjectionMatrixComputeCount);

        Matrix vp1 = cache.GetViewProjectionMatrix(pos, fwd, up, fov, aspect, near, far, 250f);
        BoundingFrustum frustum1 = cache.GetFrustum(pos, fwd, up, fov, aspect, near, far, 250f);
        Assert.Equal(view1 * overrideProj1, vp1);
        Assert.Equal(1, cache.ViewProjectionComputeCount);
        Assert.Equal(1, cache.FrustumComputeCount);
        Assert.Equal(1, cache.OverrideBiggerFovProjectionMatrixComputeCount);

        // View invalidation recomputes view, VP, and frustum but not projections.
        cache.InvalidateView();
        _ = cache.GetViewProjectionMatrix(new Vector3(1f, 2f, 3f), fwd, up, fov, aspect, near, far, 250f);
        _ = cache.GetFrustum(new Vector3(1f, 2f, 3f), fwd, up, fov, aspect, near, far, 250f);
        Assert.Equal(2, cache.ViewMatrixComputeCount);
        Assert.Equal(1, cache.ProjectionMatrixComputeCount);
        Assert.Equal(1, cache.OverrideProjectionMatrixComputeCount);
        Assert.Equal(1, cache.OverrideBiggerFovProjectionMatrixComputeCount);
        Assert.Equal(2, cache.ViewProjectionComputeCount);
        Assert.Equal(2, cache.FrustumComputeCount);

        // Far-plane-only invalidation preserves override caches.
        cache.InvalidateProjection(includeOverrides: false);
        _ = cache.GetProjectionMatrix(fov, aspect, near, 2000f, 250f);
        Assert.Equal(1, cache.OverrideProjectionMatrixComputeCount);

        // Full projection invalidation recomputes override caches.
        cache.InvalidateProjection(includeOverrides: true);
        _ = cache.GetProjectionMatrix(fov, aspect, near, 2000f, 250f);
        Assert.Equal(2, cache.OverrideProjectionMatrixComputeCount);

        // Non-finite projection parameters sanitize to finite matrices.
        Matrix safeProj = cache.GetProjectionMatrix(float.NaN, -1f, float.NegativeInfinity, float.PositiveInfinity);
        Assert.True(float.IsFinite(safeProj.M11) && float.IsFinite(safeProj.M22) && float.IsFinite(safeProj.M33));
        Assert.NotEqual(default, frustum1);
    }

    [Fact]
    public void CameraBasisMath_SanitizesOrthonormalizesAndComputesEulerAngles()
    {
        Assert.True(CameraBasisMath.IsFinite(new Vector3(1f, -2f, 3f)));
        Assert.False(CameraBasisMath.IsFinite(new Vector3(float.NaN, 0f, 0f)));
        Assert.False(CameraBasisMath.IsFinite(new Vector3(0f, float.PositiveInfinity, 0f)));

        Vector3 sanitized = CameraBasisMath.SanitizeFinite(new Vector3(float.NaN, 5f, float.NegativeInfinity));
        Assert.Equal(new Vector3(0f, 5f, 0f), sanitized);

        // Non-unit and non-orthogonal inputs become a right-handed orthonormal basis.
        var (fwd, right, up) = CameraBasisMath.BuildOrthonormalBasis(new Vector3(0f, 0f, -10f), new Vector3(0f, 4f, -1f));
        Assert.Equal(1f, fwd.Length(), precision: 4);
        Assert.Equal(1f, right.Length(), precision: 4);
        Assert.Equal(1f, up.Length(), precision: 4);
        Assert.Equal(0f, Vector3.Dot(fwd, right), precision: 4);
        Assert.Equal(0f, Vector3.Dot(fwd, up), precision: 4);
        Assert.Equal(0f, Vector3.Dot(right, up), precision: 4);

        // Collinear vertical forward + up falls back cleanly without NaN.
        var (upFwd, upRight, upUp) = CameraBasisMath.BuildOrthonormalBasis(Vector3.Up, Vector3.Up);
        Assert.True(CameraBasisMath.IsFinite(upFwd));
        Assert.True(CameraBasisMath.IsFinite(upRight));
        Assert.True(CameraBasisMath.IsFinite(upUp));
        Assert.Equal(1f, upRight.Length(), precision: 4);
        Assert.Equal(1f, upUp.Length(), precision: 4);

        // Non-finite inputs fall back to default ForwardRH / Right / Up.
        var (fallbackFwd, fallbackRight, fallbackUp) = CameraBasisMath.BuildOrthonormalBasis(new Vector3(float.NaN, 0f, 0f), Vector3.Zero);
        Assert.Equal(Vector3.ForwardRH, fallbackFwd);
        Assert.Equal(Vector3.Right, fallbackRight);
        Assert.Equal(Vector3.Up, fallbackUp);

        // ComputeEulerAngles round-trips default ForwardRH / Up to (0, 0, 0).
        var (yaw, pitch, roll) = CameraBasisMath.ComputeEulerAngles(Vector3.ForwardRH, Vector3.Up);
        Assert.Equal(0f, yaw, precision: 4);
        Assert.Equal(0f, pitch, precision: 4);
        Assert.Equal(0f, roll, precision: 4);
    }

    [Fact]
    public void RenderPassSorting_SortsJspTransparentUiAndCullsAtomics()
    {
        var jsp = CreateStubJsp(0x2001);
        var infos = new[]
        {
            new xJSPNodeInfo { sortOrder = 2, DisableZBufferWrite = false },
            new xJSPNodeInfo { sortOrder = 1, DisableZBufferWrite = true },
            new xJSPNodeInfo { sortOrder = 1, DisableZBufferWrite = false },
            new xJSPNodeInfo { sortOrder = 1, DisableZBufferWrite = false },
        };

        var nodes = new List<SharpRenderer.JspRenderNode>
        {
            new(jsp, 0, infos, Sequence: 0),
            new(jsp, 1, infos, Sequence: 1),
            new(jsp, 3, infos, Sequence: 3),
            new(jsp, 2, infos, Sequence: 2),
        };

        RenderPassSorting.SortJspNodes(nodes);
        Assert.Equal(new[] { 2, 3, 1, 0 }, new[] { nodes[0].AtomicIndex, nodes[1].AtomicIndex, nodes[2].AtomicIndex, nodes[3].AtomicIndex });

        var transparentEntries = new List<SharpRenderer.TransparentRenderEntry>
        {
            new(new StubRenderableAsset { assetID = 20 }, Depth: 5f),
            new(new StubRenderableAsset { assetID = 10 }, Depth: 10f),
            new(new StubRenderableAsset { assetID = 5 }, Depth: 10f),
        };
        RenderPassSorting.SortTransparentEntries(transparentEntries);
        Assert.Equal(new uint[] { 5, 10, 20 }, new[] { transparentEntries[0].Asset.assetID, transparentEntries[1].Asset.assetID, transparentEntries[2].Asset.assetID });

        var transparentAdapters = new List<SharpRenderer.TransparentAdapterEntry>
        {
            new(new StubRenderAdapter { AssetID = 3 }, Depth: 1f),
            new(new StubRenderAdapter { AssetID = 2 }, Depth: 4f),
            new(new StubRenderAdapter { AssetID = 1 }, Depth: 4f),
        };
        RenderPassSorting.SortTransparentAdapterEntries(transparentAdapters);
        Assert.Equal(new uint[] { 1, 2, 3 }, new[] { transparentAdapters[0].Adapter.AssetID, transparentAdapters[1].Adapter.AssetID, transparentAdapters[2].Adapter.AssetID });

        var uiEntries = new List<UiRenderEntry>
        {
            new(new StubRenderAdapter { AssetID = 1 }, PositionZ: 1f, Sequence: 0),
            new(new StubRenderAdapter { AssetID = 2 }, PositionZ: 5f, Sequence: 2),
            new(new StubRenderAdapter { AssetID = 3 }, PositionZ: 5f, Sequence: 1),
        };
        RenderPassSorting.SortUiEntries(uiEntries);
        Assert.Equal(new uint[] { 3, 2, 1 }, new[] { uiEntries[0].Adapter.AssetID, uiEntries[1].Adapter.AssetID, uiEntries[2].Adapter.AssetID });

        // Frustum culling checks.
        var camera = new SharpCamera();
        camera.Reset();
        camera.AspectRatio = 1f;
        BoundingFrustum frustum = camera.GetFrustum(100f);
        var atomicBounds = new[]
        {
            new RenderWareModelFile.AtomicBounds(new BoundingBox(new Vector3(-1f, -1f, -10f), new Vector3(1f, 1f, -8f)), 0, 1, HasGeometry: true),
            new RenderWareModelFile.AtomicBounds(new BoundingBox(new Vector3(-1f, -1f, 10f), new Vector3(1f, 1f, 12f)), 0, 1, HasGeometry: true),
            new RenderWareModelFile.AtomicBounds(default, 0, 0, HasGeometry: false),
        };

        Assert.True(RenderPassSorting.ShouldDrawAtomic(ref frustum, atomicBounds, 0, isSelected: false));
        Assert.False(RenderPassSorting.ShouldDrawAtomic(ref frustum, atomicBounds, 1, isSelected: false));
        Assert.True(RenderPassSorting.ShouldDrawAtomic(ref frustum, atomicBounds, 1, isSelected: true));
        Assert.False(RenderPassSorting.ShouldDrawAtomic(ref frustum, atomicBounds, 2, isSelected: false));
        Assert.True(RenderPassSorting.ShouldDrawAtomic(ref frustum, atomicBounds, 99, isSelected: false));
    }

    [Fact]
    public void FrameStepCoordinator_HandlesPauseOcclusionRecoveryAndDeviceLossTransitions()
    {
        long nowMs = 1000;
        var coordinator = new FrameStepCoordinator(
            getTimestamp: () => nowMs,
            getElapsedMilliseconds: (start, end) => end - start);

        var recoveryState = DeviceRecoverySnapshot.Active;
        bool isOccluded = false;
        long lastRecoveryTs = 0;
        long lastOcclusionTs = 0;
        int stopwatchResets = 0;
        int renderCalls = 0;
        int testPresentCalls = 0;
        var recoveryEvents = new List<DeviceRecoverySnapshot>();

        void HandleDeviceLoss(DxgiDeviceLossKind kind)
        {
            recoveryState = RenderLoopPolicy.BeginDeviceRecovery(recoveryState, kind, maxAttempts: 2, initialDelayMs: 250);
            lastRecoveryTs = nowMs;
            isOccluded = false;
            stopwatchResets++;
        }

        // Disposed returns null and resets stopwatch.
        int? disposedDelay = coordinator.Step(
            isDisposed: true,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: false,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            () => stopwatchResets++,
            () => false,
            recoveryEvents.Add,
            () => PresentOutcome.Presented,
            () => PresentOutcome.Presented,
            HandleDeviceLoss);
        Assert.Null(disposedDelay);
        Assert.Equal(1, stopwatchResets);

        // Paused window returns PausedPollIntervalMs without rendering.
        int? pausedDelay = coordinator.Step(
            isDisposed: false,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: true,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            () => stopwatchResets++,
            () => false,
            recoveryEvents.Add,
            () => PresentOutcome.Presented,
            () => { renderCalls++; return PresentOutcome.Presented; },
            HandleDeviceLoss);
        Assert.Equal(RenderLoopPolicy.PausedPollIntervalMs, pausedDelay);
        Assert.Equal(0, renderCalls);

        // Render returning Occluded enters occlusion state and returns OcclusionProbeIntervalMs.
        int? occludedDelay = coordinator.Step(
            isDisposed: false,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: false,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            () => stopwatchResets++,
            () => false,
            recoveryEvents.Add,
            () => PresentOutcome.Presented,
            () => { renderCalls++; return PresentOutcome.Occluded; },
            HandleDeviceLoss);
        Assert.Equal(RenderLoopPolicy.OcclusionProbeIntervalMs, occludedDelay);
        Assert.True(isOccluded);
        Assert.Equal(1, renderCalls);

        // Before probe interval elapses, coordinator waits without probing.
        nowMs += 100;
        int? remainingOcclusionWait = coordinator.Step(
            isDisposed: false,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: false,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            () => stopwatchResets++,
            () => false,
            recoveryEvents.Add,
            () => { testPresentCalls++; return PresentOutcome.Presented; },
            () => { renderCalls++; return PresentOutcome.Presented; },
            HandleDeviceLoss);
        Assert.Equal(RenderLoopPolicy.OcclusionProbeIntervalMs - 100, remainingOcclusionWait);
        Assert.Equal(0, testPresentCalls);

        // Once probe interval elapses and probe succeeds, occlusion clears and frame renders.
        nowMs += 200;
        int? unoccludedDelay = coordinator.Step(
            isDisposed: false,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: false,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            () => stopwatchResets++,
            () => false,
            recoveryEvents.Add,
            () => { testPresentCalls++; return PresentOutcome.Presented; },
            () => { renderCalls++; return PresentOutcome.Presented; },
            HandleDeviceLoss);
        Assert.Equal(0, unoccludedDelay);
        Assert.False(isOccluded);
        Assert.Equal(1, testPresentCalls);
        Assert.Equal(2, renderCalls);

        // SharpDXException DeviceReset transitions to Recovering.
        int? deviceLossDelay = coordinator.Step(
            isDisposed: false,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: false,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            () => stopwatchResets++,
            () => false,
            recoveryEvents.Add,
            () => PresentOutcome.Presented,
            () => throw new SharpDXException(ResultCode.DeviceReset),
            HandleDeviceLoss);
        Assert.Equal(250, deviceLossDelay);
        Assert.Equal(DeviceRecoveryState.Recovering, recoveryState.State);

        // Before backoff elapses, recovery is deferred.
        nowMs += 100;
        int? waitRecovery = coordinator.Step(
            isDisposed: false,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: false,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            () => stopwatchResets++,
            () => true,
            recoveryEvents.Add,
            () => PresentOutcome.Presented,
            () => PresentOutcome.Presented,
            HandleDeviceLoss);
        Assert.Equal(150, waitRecovery);
        Assert.Empty(recoveryEvents);

        // First recovery attempt fails -> exponential backoff.
        nowMs += 200;
        int? failedAttemptDelay = coordinator.Step(
            isDisposed: false,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: false,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            () => stopwatchResets++,
            () => false,
            recoveryEvents.Add,
            () => PresentOutcome.Presented,
            () => PresentOutcome.Presented,
            HandleDeviceLoss);
        Assert.Equal(500, failedAttemptDelay);
        Assert.Equal(DeviceRecoveryState.Recovering, recoveryState.State);
        Assert.Equal(1, recoveryState.AttemptCount);

        // Second recovery attempt succeeds -> Active and returns 0.
        nowMs += 500;
        int? recoveredDelay = coordinator.Step(
            isDisposed: false,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: false,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            () => stopwatchResets++,
            () => true,
            recoveryEvents.Add,
            () => PresentOutcome.Presented,
            () => PresentOutcome.Presented,
            HandleDeviceLoss);
        Assert.Equal(0, recoveredDelay);
        Assert.Equal(DeviceRecoveryState.Active, recoveryState.State);
        Assert.Equal(2, recoveryEvents.Count);
    }

    [Fact]
    public void FrameStepCoordinator_ClearsIsOccludedWhenOcclusionProbeDetectsDeviceLoss()
    {
        long nowMs = 1000;
        var coordinator = new FrameStepCoordinator(
            getTimestamp: () => nowMs,
            getElapsedMilliseconds: (start, end) => end - start);

        var recoveryState = DeviceRecoverySnapshot.Active;
        bool isOccluded = true;
        long lastRecoveryTs = 0;
        long lastOcclusionTs = 0;
        int renderCalls = 0;
        DxgiDeviceLossKind observedLoss = DxgiDeviceLossKind.None;

        // Intentionally do NOT mutate isOccluded inside handleDeviceLoss (mirroring SharpRenderer.StepFrame's ref local).
        void HandleDeviceLossWithoutMutatingOccluded(DxgiDeviceLossKind kind)
        {
            observedLoss = kind;
            recoveryState = RenderLoopPolicy.BeginDeviceRecovery(recoveryState, kind, maxAttempts: 2, initialDelayMs: 250);
            lastRecoveryTs = nowMs;
        }

        int? delay = coordinator.Step(
            isDisposed: false,
            hasDeviceOrRecoveryOverride: true,
            isWindowPaused: false,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryTs,
            ref lastOcclusionTs,
            resetStopwatch: () => { },
            tryRecoverDevice: () => false,
            onRecoveryStateChanged: _ => { },
            testPresent: () => PresentOutcome.DeviceRemoved,
            renderFrame: () => { renderCalls++; return PresentOutcome.Presented; },
            handleDeviceLoss: HandleDeviceLossWithoutMutatingOccluded);

        Assert.False(isOccluded);
        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, observedLoss);
        Assert.Equal(DeviceRecoveryState.Recovering, recoveryState.State);
        Assert.Equal(250, delay);
        Assert.Equal(0, renderCalls);
    }

    [Fact]
    public void SynchronizedGpuStore_DisposesStrictlyOutsideLockAndIsThreadSafe()
    {
        var syncLock = new object();
        bool disposed = false;
        int mutations = 0;
        var store = new SynchronizedGpuStore<uint, TrackingDisposable>(
            syncLock,
            () => disposed,
            nameof(GpuResourceRegistry),
            static item => item,
            onMutated: () => Interlocked.Increment(ref mutations));

        var first = new TrackingDisposable(syncLock);
        var second = new TrackingDisposable(syncLock);
        var other = new TrackingDisposable(syncLock);

        store.Set(1u, first);
        Assert.Equal(1, store.Count);
        Assert.Equal(1, mutations);

        // Setting the same reference is a no-op.
        store.Set(1u, first);
        Assert.Equal(0, first.DisposeCount);
        Assert.Equal(1, mutations);

        // Replacing disposes the old resource strictly outside the lock.
        store.Set(1u, second);
        Assert.Equal(1, first.DisposeCount);
        Assert.False(first.WasLockHeldDuringDispose);
        Assert.Equal(2, mutations);

        // Conditional release ignores mismatched instance and disposes matching instance outside lock.
        Assert.False(store.ReleaseIfMatches(1u, other));
        Assert.Equal(0, second.DisposeCount);
        Assert.True(store.ReleaseIfMatches(1u, second));
        Assert.Equal(1, second.DisposeCount);
        Assert.False(second.WasLockHeldDuringDispose);
        Assert.Equal(0, store.Count);

        // Concurrent Set/Release stress test disposes every replaced/removed resource once outside lock.
        var created = new TrackingDisposable[64];
        for (int i = 0; i < created.Length; i++)
            created[i] = new TrackingDisposable(syncLock);

        Parallel.For(0, created.Length, i =>
        {
            uint key = (uint)(i % 8);
            store.Set(key, created[i]);
            if (i % 5 == 0)
                store.Release(key);
        });

        var remaining = new List<IDisposable>();
        lock (syncLock)
            store.CollectAndClearLocked(remaining);
        foreach (var item in remaining)
            item.Dispose();

        Assert.Equal(0, store.Count);
        Assert.All(created, item =>
        {
            Assert.Equal(1, item.DisposeCount);
            Assert.False(item.WasLockHeldDuringDispose);
        });

        // Setting after disposal disposes incoming resource outside lock and throws ObjectDisposedException.
        disposed = true;
        var rejected = new TrackingDisposable(syncLock);
        Assert.Throws<ObjectDisposedException>((Action)(() => store.Set(42u, rejected)));
        Assert.Equal(1, rejected.DisposeCount);
        Assert.False(rejected.WasLockHeldDuringDispose);
    }
}
