using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

public sealed class ArchiveSubscriptionUnregisterTests
{
    private sealed class MinimalDisplaySink : IArchiveDisplaySink
    {
        public void BeginTextureUpdates() { }
        public void EndTextureUpdates() { }
        public void AddTextureMipmaps(string textureName, TextureNativeStruct_0001 textureNativeStruct, int width, int height, byte[][] mipmaps) { }
        public void AddToJspNodeInfos(uint jspAssetID, xJSPNodeInfo[] nodeInfo) { }
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private sealed class MinimalWorkspaceHost : IArchiveWorkspaceHost
    {
        public IEnumerable<Archive> OpenArchives => Array.Empty<Archive>();
        public Archive FindArchiveContainingAsset(uint assetID) => null;
        public Archive FindArchiveContainingAsset(IndustrialPark.Assets.Asset asset) => null;
        public void CloseAssetEditor(IndustrialPark.Assets.Asset asset) { }
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private sealed class TrackingDisplaySink(AssetRenderer renderer, Action<Archive> onUnregister = null) : IArchiveDisplaySink
    {
        public int RegisterCount { get; private set; }
        public int UnregisterCount { get; private set; }

        public void BeginTextureUpdates() { }
        public void EndTextureUpdates() { }
        public void AddTextureMipmaps(string textureName, TextureNativeStruct_0001 textureNativeStruct, int width, int height, byte[][] mipmaps) { }
        public void AddToJspNodeInfos(uint jspAssetID, xJSPNodeInfo[] nodeInfo) { }

        public void RegisterArchiveSubscriptions(Archive archive)
        {
            RegisterCount++;
            renderer.RegisterSubscriptions(archive);
        }

        public void UnregisterArchiveSubscriptions(Archive archive)
        {
            UnregisterCount++;
            onUnregister?.Invoke(archive);
            renderer.UnregisterSubscriptions(archive);
        }
    }

    private sealed class TrackingWorkspaceHost(NameRepository nameRepository, Action<Archive> onUnregister = null) : IArchiveWorkspaceHost
    {
        public int RegisterCount { get; private set; }
        public int UnregisterCount { get; private set; }

        public IEnumerable<Archive> OpenArchives => Array.Empty<Archive>();
        public Archive FindArchiveContainingAsset(uint assetID) => null;
        public Archive FindArchiveContainingAsset(IndustrialPark.Assets.Asset asset) => null;
        public void CloseAssetEditor(IndustrialPark.Assets.Asset asset) { }

        public void RegisterArchiveSubscriptions(Archive archive)
        {
            RegisterCount++;
            nameRepository.RegisterSubscriptions(archive);
        }

        public void UnregisterArchiveSubscriptions(Archive archive)
        {
            UnregisterCount++;
            onUnregister?.Invoke(archive);
            nameRepository.UnregisterSubscriptions(archive);
        }
    }

    private sealed class TrackingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private sealed class MinimalRenderContext : IRenderContext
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
        public void CalculateTransformation(IRenderableAsset asset) { }
        public void CalculateTransformation(IAssetRenderAdapter adapter) { }
        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> setupAction) { }
    }

    private static Archive CreateArchive(IArchiveHost host, bool subscriptions = true)
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "UNREG_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: subscriptions,
            host: host);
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

    [Fact]
    public void HostInterfaces_AndNoOpSinks_SupportSafeIdempotentUnregister()
    {
        Archive archive = CreateArchive(HeadlessArchiveHost.Instance, subscriptions: false);
        try
        {
            IArchiveDisplaySink defaultDisplay = new MinimalDisplaySink();
            IArchiveWorkspaceHost defaultWorkspace = new MinimalWorkspaceHost();

            defaultDisplay.UnregisterArchiveSubscriptions(archive);
            defaultDisplay.UnregisterArchiveSubscriptions(null);
            defaultWorkspace.UnregisterArchiveSubscriptions(archive);
            defaultWorkspace.UnregisterArchiveSubscriptions(null);

            HeadlessArchiveDisplaySink.Instance.UnregisterArchiveSubscriptions(archive);
            HeadlessArchiveDisplaySink.Instance.UnregisterArchiveSubscriptions(null);
            HeadlessArchiveWorkspaceHost.Instance.UnregisterArchiveSubscriptions(archive);
            HeadlessArchiveWorkspaceHost.Instance.UnregisterArchiveSubscriptions(null);

            var rebuildSink = new TextureRebuildDisplaySink(null);
            rebuildSink.UnregisterArchiveSubscriptions(archive);
            rebuildSink.UnregisterArchiveSubscriptions(null);

            ArchiveDisposalCoordinator.UnregisterArchiveSubscriptions(null);
            ArchiveDisposalCoordinator.UnregisterArchiveSubscriptions(archive);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void NameRepository_UnregisterSubscriptions_IsIdempotentDetachesDelegatesAndPreservesPersistentNames()
    {
        var names = new NameRepository { Persistent = true };
        Archive archive = CreateArchive(HeadlessArchiveHost.Instance, subscriptions: false);
        Archive unregisteredArchive = CreateArchive(HeadlessArchiveHost.Instance, subscriptions: false);

        try
        {
            names.UnregisterSubscriptions(null);
            names.UnregisterSubscriptions(unregisteredArchive);
            Assert.Equal(0, names.RegisteredArchiveCount);

            names.RegisterSubscriptions(archive);
            names.RegisterSubscriptions(archive); // idempotent duplicate registration
            Assert.Equal(1, names.RegisteredArchiveCount);
            Assert.True(names.IsArchiveRegistered(archive));

            AssetHost host1 = CreateEvilHopSimpleHost("PERSIST_SIMP_1", 0x71000001u);
            archive.AddNewAssetHost(host1, 0);
            Assert.Equal("PERSIST_SIMP_1", names.Get(host1.AssetID));

            archive.Dispose();
            names.UnregisterSubscriptions(archive);
            names.UnregisterSubscriptions(archive); // idempotent repeated unregister

            Assert.Equal(0, names.RegisteredArchiveCount);
            Assert.False(names.IsArchiveRegistered(archive));
            // Persistent names remain cached after dispose and unregister.
            Assert.Equal("PERSIST_SIMP_1", names.Get(host1.AssetID));

            // Subsequent additions to the unregistered archive must not mutate NameRepository.
            AssetHost postUnregHost = CreateEvilHopSimpleHost("POST_UNREG_SIMP", 0x71000002u);
            archive.AddNewAssetHost(postUnregHost, 0);
            Assert.Equal($"0x{postUnregHost.AssetID:X8}", names.Get(postUnregHost.AssetID));
        }
        finally
        {
            archive.Dispose();
            unregisteredArchive.Dispose();
        }
    }

    [Fact]
    public void DisposeThenUnregister_PreservesHostRemovedIsDisposingOrderingAndGpuAdapterCleanup()
    {
        using var renderer = new AssetRenderer(new MinimalRenderContext());
        var names = new NameRepository { Persistent = false };
        var events = new List<string>();

        var display = new TrackingDisplaySink(renderer, _ => events.Add("UnregisterDisplay"));
        var workspace = new TrackingWorkspaceHost(names, _ => events.Add("UnregisterWorkspace"));
        var host = new HeadlessArchiveHost(workspace: workspace, display: display);

        Archive archive = CreateArchive(host, subscriptions: true);
        AssetHost simpHost = CreateEvilHopSimpleHost("CLEANUP_ORDER_SIMP", 0x72000001u);
        var gpuResource = new TrackingDisposable();

        archive.Subscriber.SubscribeToHostRemoved((_, isDisposing) =>
            events.Add($"HostRemoved(isDisposing={isDisposing})"));

        archive.AddNewAssetHost(simpHost, 0);
        renderer.GpuResources.SetResource(simpHost.AssetID, gpuResource);

        Assert.Equal(1, display.RegisterCount);
        Assert.Equal(1, workspace.RegisterCount);
        Assert.Equal(1, renderer.RegisteredArchiveSubscriptionCount);
        Assert.True(renderer.IsArchiveRegistered(archive));
        Assert.Equal(1, names.RegisteredArchiveCount);
        Assert.True(renderer.TryGetRenderAdapter(simpHost.AssetID, out _));
        Assert.Equal(1, renderer.GetActiveSubscriptionCount(simpHost.AssetID));
        Assert.Equal("CLEANUP_ORDER_SIMP", names.Get(simpHost.AssetID));

        ArchiveDisposalCoordinator.Instance.Dispose(new ArchiveDisposalContext
        {
            DisposeArchive = () => archive.Dispose(),
            UnregisterSubscriptions = () => ArchiveDisposalCoordinator.UnregisterArchiveSubscriptions(archive)
        });

        Assert.Equal(
            ["HostRemoved(isDisposing=True)", "UnregisterDisplay", "UnregisterWorkspace"],
            events);
        Assert.Equal(1, display.UnregisterCount);
        Assert.Equal(1, workspace.UnregisterCount);
        Assert.Equal(0, renderer.RegisteredArchiveSubscriptionCount);
        Assert.False(renderer.IsArchiveRegistered(archive));
        Assert.Equal(0, names.RegisteredArchiveCount);
        Assert.False(names.IsArchiveRegistered(archive));
        Assert.False(renderer.TryGetRenderAdapter(simpHost.AssetID, out _));
        Assert.Equal(0, renderer.GetActiveSubscriptionCount(simpHost.AssetID));
        Assert.Equal(1, gpuResource.DisposeCount);
        // Non-persistent NameRepository observed HostRemoved(isDisposing: true) before unregister.
        Assert.Equal($"0x{simpHost.AssetID:X8}", names.Get(simpHost.AssetID));
    }

    [Fact]
    public void ArchiveDisposalCoordinator_UnregistersSubscriptionsInFinallyEvenWhenDisposeOrDisplayThrows()
    {
        var events = new List<string>();
        Assert.Throws<InvalidOperationException>((Action)(() =>
            ArchiveDisposalCoordinator.Instance.Dispose(new ArchiveDisposalContext
            {
                BeginTextureUpdates = () => events.Add("BeginTextureUpdates"),
                DisposeArchive = () =>
                {
                    events.Add("DisposeArchive");
                    throw new InvalidOperationException("dispose boom");
                },
                UnregisterSubscriptions = () => events.Add("UnregisterSubscriptions"),
                EndTextureUpdates = () => events.Add("EndTextureUpdates"),
                AfterDisposeCleanup = () => events.Add("AfterDisposeCleanup")
            })));

        Assert.Equal(
            ["BeginTextureUpdates", "DisposeArchive", "UnregisterSubscriptions", "EndTextureUpdates", "AfterDisposeCleanup"],
            events);

        // If Display.UnregisterArchiveSubscriptions throws, Workspace.UnregisterArchiveSubscriptions still runs.
        using var renderer = new AssetRenderer(new MinimalRenderContext());
        var names = new NameRepository();
        var display = new TrackingDisplaySink(renderer, _ => throw new InvalidOperationException("display unregister boom"));
        var workspace = new TrackingWorkspaceHost(names);
        var host = new HeadlessArchiveHost(workspace: workspace, display: display);

        Archive archive = CreateArchive(host, subscriptions: true);
        try
        {
            archive.Dispose();
            Assert.Throws<InvalidOperationException>((Action)(() =>
                ArchiveDisposalCoordinator.UnregisterArchiveSubscriptions(archive)));

            Assert.Equal(1, display.UnregisterCount);
            Assert.Equal(1, workspace.UnregisterCount);
            Assert.Equal(0, names.RegisteredArchiveCount);
        }
        finally
        {
            renderer.UnregisterSubscriptions(archive);
        }
    }

    [Fact]
    public async Task ArchiveEditorTeardownCoordinator_InvokesUnregisterInFinallyAcrossSyncAsyncDeferredAndErrorPaths()
    {
        // 1. Async close path
        var asyncEvents = new List<string>();
        var asyncTeardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => false,
            cancelOperations: () => { },
            cancelAndDrainAsync: _ => Task.CompletedTask,
            disposeUiResources: () => asyncEvents.Add("ui"),
            disposeArchiveAndSubscriptions: _ => asyncEvents.Add("dispose"),
            disposeCoordinators: () => asyncEvents.Add("coordinators"),
            unregisterArchiveSubscriptions: () => asyncEvents.Add("unregister"));

        await asyncTeardown.CloseAsync(showProgressBar: false, TestContext.Current.CancellationToken);
        await asyncTeardown.CloseAsync(showProgressBar: false, TestContext.Current.CancellationToken);
        Assert.Equal(["ui", "dispose", "unregister", "coordinators"], asyncEvents);

        // 2. Sync close with throwing archive disposal still unregisters and disposes coordinators
        var errorEvents = new List<string>();
        var errorTeardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => false,
            cancelOperations: () => { },
            cancelAndDrainAsync: _ => Task.CompletedTask,
            disposeUiResources: () => errorEvents.Add("ui"),
            disposeArchiveAndSubscriptions: _ =>
            {
                errorEvents.Add("dispose");
                throw new InvalidOperationException("teardown boom");
            },
            disposeCoordinators: () => errorEvents.Add("coordinators"),
            unregisterArchiveSubscriptions: () => errorEvents.Add("unregister"));

        Assert.Throws<InvalidOperationException>((Action)(() =>
            errorTeardown.CompleteCloseSynchronously(showProgressBar: false)));
        Assert.Equal(["ui", "dispose", "unregister", "coordinators"], errorEvents);

        // 3. Deferred teardown path while an async operation drains
        using var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var archivePosted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinatorsDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deferredEventsGate = new object();
        var deferredEvents = new List<string>();

        void RecordDeferredEvent(string name)
        {
            lock (deferredEventsGate)
                deferredEvents.Add(name);
        }

        var deferredTeardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: runner.CancelAndDrainAsync,
            disposeUiResources: () => RecordDeferredEvent("ui"),
            disposeArchiveAndSubscriptions: _ => RecordDeferredEvent("dispose"),
            disposeCoordinators: () =>
            {
                RecordDeferredEvent("coordinators");
                coordinatorsDisposed.TrySetResult();
            },
            tryPostToUiThread: action =>
            {
                action();
                archivePosted.TrySetResult();
                return true;
            },
            unregisterArchiveSubscriptions: () => RecordDeferredEvent("unregister"));

        Task activeOp = runner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await release.Task;
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;
        deferredTeardown.DisposeSynchronously();
        release.TrySetResult();
        await activeOp;
        await Task.WhenAll(archivePosted.Task, coordinatorsDisposed.Task)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        string[] deferredSnapshot;
        lock (deferredEventsGate)
            deferredSnapshot = [.. deferredEvents];

        Assert.Equal(["ui", "dispose", "unregister", "coordinators"], deferredSnapshot);
    }

    [Fact]
    public void ClosedArchive_IsCollectedWithZeroRetainedReferencesInRendererAndNameRepository()
    {
        using var renderer = new AssetRenderer(new MinimalRenderContext());
        var names = new NameRepository { Persistent = true };
        var display = new TrackingDisplaySink(renderer);
        var workspace = new TrackingWorkspaceHost(names);
        var host = new HeadlessArchiveHost(workspace: workspace, display: display);

        WeakReference weakArchive = CreateAndDisposeSubscribedArchive(host, renderer, names);

        for (int i = 0; i < 6 && weakArchive.IsAlive; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        }

        Assert.False(weakArchive.IsAlive);
        Assert.Equal(0, renderer.RegisteredArchiveSubscriptionCount);
        Assert.Equal(0, names.RegisteredArchiveCount);
        GC.KeepAlive(renderer);
        GC.KeepAlive(names);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndDisposeSubscribedArchive(
        IArchiveHost host,
        AssetRenderer renderer,
        NameRepository names)
    {
        Archive archive = CreateArchive(host, subscriptions: true);
        AssetHost simpHost = CreateEvilHopSimpleHost("GC_RELEASE_SIMP", 0x73000001u);
        archive.AddNewAssetHost(simpHost, 0);

        Assert.Equal(1, renderer.RegisteredArchiveSubscriptionCount);
        Assert.Equal(1, names.RegisteredArchiveCount);

        ArchiveDisposalCoordinator.Instance.Dispose(new ArchiveDisposalContext
        {
            DisposeArchive = () => archive.Dispose(),
            UnregisterSubscriptions = () => ArchiveDisposalCoordinator.UnregisterArchiveSubscriptions(archive)
        });

        Assert.Equal(0, renderer.RegisteredArchiveSubscriptionCount);
        Assert.Equal(0, names.RegisteredArchiveCount);
        return new WeakReference(archive);
    }
}
