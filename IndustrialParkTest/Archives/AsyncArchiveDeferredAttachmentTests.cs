using EvilHop.Assets;
using IndustrialPark;
using Asset = IndustrialPark.Assets.Asset;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Enums;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Archives;

[Collection("Asset reference display")]
public class AsyncArchiveDeferredAttachmentTests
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

    private sealed class ThreadTrackingDisplaySink : IArchiveDisplaySink
    {
        private readonly TextureManager textureManager;
        private readonly AssetRenderer assetRenderer;

        public ThreadTrackingDisplaySink(TextureManager textureManager = null, AssetRenderer assetRenderer = null)
        {
            this.textureManager = textureManager;
            this.assetRenderer = assetRenderer;
        }

        public ConcurrentQueue<(string Method, int ThreadId)> Calls { get; } = new();
        public List<string> AddedTextures { get; } = [];
        public List<(uint JspAssetID, xJSPNodeInfo[] NodeInfo)> AddedJspNodeInfos { get; } = [];
        public int BeginCount { get; private set; }
        public int EndCount { get; private set; }
        public int RegisterArchiveSubscriptionsCount { get; private set; }
        public int CurrentDepth { get; private set; }
        public bool AllTexturesAddedInsideBatch { get; private set; } = true;

        public void BeginTextureUpdates()
        {
            Calls.Enqueue((nameof(BeginTextureUpdates), Environment.CurrentManagedThreadId));
            BeginCount++;
            CurrentDepth++;
            textureManager?.BeginTextureUpdates();
        }

        public void EndTextureUpdates()
        {
            Calls.Enqueue((nameof(EndTextureUpdates), Environment.CurrentManagedThreadId));
            EndCount++;
            CurrentDepth--;
            textureManager?.EndTextureUpdates();
        }

        public void AddTextureMipmaps(
            string textureName,
            TextureNativeStruct_0001 textureNativeStruct,
            int width,
            int height,
            byte[][] mipmaps)
        {
            Calls.Enqueue((nameof(AddTextureMipmaps), Environment.CurrentManagedThreadId));
            if (CurrentDepth <= 0)
                AllTexturesAddedInsideBatch = false;
            AddedTextures.Add(textureName);
            textureManager?.AddTextureMipmaps(textureName, textureNativeStruct, width, height, mipmaps);
        }

        public void AddToJspNodeInfos(uint jspAssetID, xJSPNodeInfo[] nodeInfo)
        {
            Calls.Enqueue((nameof(AddToJspNodeInfos), Environment.CurrentManagedThreadId));
            AddedJspNodeInfos.Add((jspAssetID, nodeInfo));
            assetRenderer?.AddToJspNodeInfos(jspAssetID, nodeInfo);
        }

        public void RegisterArchiveSubscriptions(Archive archive)
        {
            Calls.Enqueue((nameof(RegisterArchiveSubscriptions), Environment.CurrentManagedThreadId));
            RegisterArchiveSubscriptionsCount++;
            assetRenderer?.RegisterSubscriptions(archive);
        }
    }

    private sealed class ThreadTrackingWorkspaceHost : IArchiveWorkspaceHost
    {
        private readonly NameRepository nameRepository;

        public ThreadTrackingWorkspaceHost(NameRepository nameRepository = null)
        {
            this.nameRepository = nameRepository;
        }

        public ConcurrentQueue<(string Method, int ThreadId)> Calls { get; } = new();
        public IEnumerable<Archive> OpenArchives => [];
        public Archive FindArchiveContainingAsset(uint assetID) => null;
        public Archive FindArchiveContainingAsset(Asset asset) => null;
        public void CloseAssetEditor(Asset asset) { }

        public void RegisterArchiveSubscriptions(Archive archive)
        {
            Calls.Enqueue((nameof(RegisterArchiveSubscriptions), Environment.CurrentManagedThreadId));
            nameRepository?.RegisterSubscriptions(archive);
        }
    }

    private sealed class ThreadTrackingPromptService : IArchivePromptService
    {
        public ConcurrentQueue<(string Message, string Title, ArchivePromptIcon Icon, int ThreadId)> Messages { get; } = new();

        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None) =>
            Messages.Enqueue((message, title, icon, Environment.CurrentManagedThreadId));

        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => false;

        public ArchiveHeaderEditResult? PromptEditArchiveHeader(
            Platform currentPlatform,
            GameVersion currentGame,
            int currentCreatedDate,
            string currentCreatedDateString) => null;

        public byte[] PromptChangeRenderWareVersion(
            string assetName,
            byte[] data,
            ref RWVersion? targetVersion,
            ref bool rememberForAll) => data;
    }

    private sealed class RefCountedProjectTarget : IProjectWorkspaceTarget
    {
        private readonly AssetRenderer assetRenderer;

        public RefCountedProjectTarget(AssetRenderer assetRenderer)
        {
            this.assetRenderer = assetRenderer;
        }

        public IEnumerable<IArchiveSession> OpenSessions => [];
        public IAssetVisibilityRegistry VisibilityRegistry => null;
        public bool IsDisposed { get; set; }
        public int RecalculateAllMatricesCalls { get; private set; }
        public bool? PauseStateDuringRecalculate { get; private set; }
        public Func<string, Platform?, bool, CancellationToken, Task> OnOpenArchiveAsync { get; set; }

        public void ClearTextures() { }

        public bool PauseMatrixRecalculation
        {
            get => assetRenderer.PauseMatrixRecalculation;
            set => assetRenderer.PauseMatrixRecalculation = value;
        }

        public IDisposable BeginPauseMatrixRecalculation() => assetRenderer.BeginPauseMatrixRecalculation();

        public void RecalculateAllMatrices()
        {
            RecalculateAllMatricesCalls++;
            PauseStateDuringRecalculate = assetRenderer.PauseMatrixRecalculation;
        }

        public Task OpenArchiveAsync(string path, Platform? scoobyPlatform, bool showEditors, CancellationToken cancellationToken) =>
            OnOpenArchiveAsync?.Invoke(path, scoobyPlatform, showEditors, cancellationToken) ?? Task.CompletedTask;

        public void OnProjectVersionMismatch(int projectVersion, int currentVersion) { }
        public void OnArchiveFileNotFound(string path) { }
        public Vector3 CameraPosition { get; set; }
        public float CameraYaw { get; set; }
        public float CameraPitch { get; set; }
        public float CameraFieldOfView { get; set; }
        public float CameraFarPlane { get; set; }
        public Color4 BackgroundColor { get; set; }
        public RendererColors Colors { get; set; } = new();
        public Vector3 Grid { get; set; }
        public bool IsDrawingUI { get; set; }
        public void SyncVisibilityUi() { }
    }

    private static byte[] CreateValidRwtxBytes(string textureName) =>
        ReadFileMethods.ExportRenderWareFile(
            new TextureDictionary_0016(new TextureNative_0015
            {
                textureNativeStruct = new TextureNativeStruct_0001
                {
                    platformType = TexturePlatformID.PCD3D8,
                    textureName = textureName,
                    alphaName = "",
                    width = 2,
                    height = 2,
                    bitDepth = 32,
                    mipMapCount = 1,
                    type = 4,
                    rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                    mipMaps = [new MipMapEntry(16, new byte[16])]
                },
                textureNativeExtension = new Extension_0003()
            }),
            new RWVersion(3, 5, 0, 0));

    private static byte[] CreateCorruptRwtxBytes(string textureName) =>
        ReadFileMethods.ExportRenderWareFile(
            new TextureDictionary_0016(new TextureNative_0015
            {
                textureNativeStruct = new TextureNativeStruct_0001
                {
                    platformType = TexturePlatformID.PCD3D8,
                    textureName = textureName,
                    alphaName = "",
                    width = 16,
                    height = 16,
                    bitDepth = 32,
                    mipMapCount = 1,
                    type = 4,
                    rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                    mipMaps = [new MipMapEntry(1, [0])]
                },
                textureNativeExtension = new Extension_0003()
            }),
            new RWVersion(3, 5, 0, 0));

    private static byte[] CreateSingleAtomicClumpBytes()
    {
        var clump = new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(Array.Empty<Geometry_000F>()),
            [
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render),
                    atomicExtension = new Extension_0003(Array.Empty<RWSection>())
                }
            ],
            new Extension_0003(Array.Empty<RWSection>()));
        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static string SaveTestArchive(
        bool includeCorruptTexture = false,
        bool includeJspInfo = false,
        bool includeEvilHopAssets = false)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"ip_async_deferred_{Guid.NewGuid():N}.hip");
        var source = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "1970-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        var texLayer = source.AddLayer(LayerType.Texture);
        source.AddNewAsset(new AssetRWTX("GOOD_TEX.RW3", CreateValidRwtxBytes("GOOD_TEX")), texLayer);

        if (includeCorruptTexture)
            source.AddNewAsset(new AssetRWTX("CORRUPT_TEX.RW3", CreateCorruptRwtxBytes("CORRUPT_TEX")), texLayer);

        if (includeEvilHopAssets)
        {
            var defaultLayer = source.AddLayer(LayerType.Default);
            var marker = SceneAssetHostTestFixtures.CreateMarkerHost("ATTACH_MARKER", new Vector3(12f, 34f, 56f));
            var sfx = SceneAssetHostTestFixtures.CreateSoundFxHost("TEST_SFX", new Vector3(1f, 2f, 3f), attachId: marker.AssetID);
            var lodt = new LODTableAsset
            {
                Id = new AssetId(BKDRHash.Calculate("TEST_LODT")),
                Name = "TEST_LODT"
            };
            lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(0x99AABBCC), NoRenderDistance = 250f });
            source.AddNewAssetHost(marker, defaultLayer);
            source.AddNewAssetHost(sfx, defaultLayer);
            source.AddNewAssetHost(AssetHost.FromEvilHop(lodt, GameVersion.BFBB, Platform.GameCube), defaultLayer);
        }

        if (includeJspInfo)
        {
            var bspLayer = source.AddLayer(LayerType.BSP);
            var jsp = new AssetJSP("TEST_JSP", AssetType.JSP, CreateSingleAtomicClumpBytes());
            source.AddNewAsset(jsp, bspLayer);

            var jspInfoLayer = source.AddLayer(LayerType.JSPInfo);
            var jspInfo = new AssetJSP_INFO("TEST_JSP_INFO", GameVersion.BFBB, Platform.GameCube)
            {
                JSP_AssetIDs = [jsp.assetID]
            };
            jspInfo.Section2.Version = 3;
            jspInfo.Section2.jspNodeList = [new xJSPNodeInfo { originalMatIndex = 7, nodeFlags = 1 }];
            source.AddNewAsset(jspInfo, jspInfoLayer);
        }

        source.Save(tempFile);
        return tempFile;
    }

    [Fact]
    public void DeferredOpen_RunsZeroDisplayCallsOffThread_AndAttachesLegacyAndEvilHopHostsOnUiThread()
    {
        var tempFile = SaveTestArchive(includeCorruptTexture: false, includeJspInfo: true, includeEvilHopAssets: true);
        Archive openedArchive = null;
        try
        {
            int nextSrvId = 100;
            var textureFactoryThreadIds = new ConcurrentQueue<int>();
            var textureManager = new TextureManager
            {
                TextureFactory = (_, _, _, _, _) =>
                {
                    textureFactoryThreadIds.Enqueue(Environment.CurrentManagedThreadId);
                    return new FakeShaderResourceView(Interlocked.Increment(ref nextSrvId));
                }
            };
            var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
            var nameRepository = new NameRepository { Persistent = false };

            var displaySink = new ThreadTrackingDisplaySink(textureManager, assetRenderer);
            var workspaceHost = new ThreadTrackingWorkspaceHost(nameRepository);
            var prompts = new ThreadTrackingPromptService();
            var host = new HeadlessArchiveHost(prompts: prompts, workspace: workspaceHost, display: displaySink);

            int uiThreadId = Environment.CurrentManagedThreadId;
            int workerThreadId = -1;
            ArchiveOpenResult openResult = null;
            Exception workerError = null;
            var worker = new Thread(() =>
            {
                try
                {
                    workerThreadId = Environment.CurrentManagedThreadId;
                    openResult = Archive.Open(tempFile, new ArchiveOpenOptions
                    {
                        Subscriptions = false,
                        PreDecodeTextures = true,
                        KnownPlatform = Platform.GameCube,
                        ResolveUnknownGame = _ => GameVersion.BFBB,
                        Host = host
                    });
                }
                catch (Exception ex)
                {
                    workerError = ex;
                }
            }) { IsBackground = true };
            worker.Start();
            worker.Join();
            Assert.Null(workerError);

            openedArchive = openResult.Archive;
            Assert.NotEqual(uiThreadId, workerThreadId);

            // Zero display, workspace, TextureManager, AssetRenderer, or prompt calls happened on the worker thread.
            Assert.Empty(displaySink.Calls);
            Assert.Empty(workspaceHost.Calls);
            Assert.Empty(prompts.Messages);
            Assert.Empty(textureFactoryThreadIds);
            Assert.False(textureManager.TryGetTexture("GOOD_TEX", out _));
            Assert.Empty(assetRenderer.GetRenderAdaptersSnapshot());

            // Pre-decoded CPU mipmap buffers are ready before UI-thread attachment.
            Assert.NotNull(openResult.PreDecodedTextures);
            Assert.Empty(openResult.PreDecodedTextures.Errors);
            var preDecoded = Assert.Single(openResult.PreDecodedTextures.Textures);
            Assert.Equal("GOOD_TEX", preDecoded.TextureName);
            Assert.NotNull(preDecoded.Mipmaps);

            // Verify both legacy (RWTX/SFX/JSP_INFO) and EvilHop-backed (LODT) hosts exist in the archive.
            var rwtxHost = openedArchive.Hosts.Single(h => h.AssetType == AssetType.Texture);
            var markerHost = openedArchive.Hosts.Single(h => h.AssetName == "ATTACH_MARKER");
            var sfxHost = openedArchive.Hosts.Single(h => h.AssetName == "TEST_SFX");
            var lodtHost = openedArchive.Hosts.Single(h => h.AssetName == "TEST_LODT");
            var jspHost = openedArchive.Hosts.Single(h => h.AssetName == "TEST_JSP");
            var jspInfoAsset = Assert.Single(openedArchive.Assets.OfType<AssetJSP_INFO>());
            Assert.False(rwtxHost.IsEvilHopBacked);
            Assert.True(sfxHost.IsEvilHopBacked);
            Assert.True(markerHost.IsEvilHopBacked);
            Assert.True(lodtHost.IsEvilHopBacked);
            Assert.Null(jspInfoAsset.JSP_AssetIDs);

            // Attach subscriptions and upload pre-decoded textures on the UI thread.
            openedArchive.AttachSubscriptionsAndDisplay(openResult.PreDecodedTextures);

            // Every display sink, workspace host, and TextureManager factory call ran on the UI thread.
            Assert.NotEmpty(displaySink.Calls);
            Assert.All(displaySink.Calls, call => Assert.Equal(uiThreadId, call.ThreadId));
            Assert.NotEmpty(workspaceHost.Calls);
            Assert.All(workspaceHost.Calls, call => Assert.Equal(uiThreadId, call.ThreadId));
            Assert.NotEmpty(textureFactoryThreadIds);
            Assert.All(textureFactoryThreadIds, tid => Assert.Equal(uiThreadId, tid));

            // Single BeginTextureUpdates / EndTextureUpdates batch around texture uploads.
            Assert.Equal(1, displaySink.BeginCount);
            Assert.Equal(1, displaySink.EndCount);
            Assert.Equal(0, displaySink.CurrentDepth);
            Assert.True(displaySink.AllTexturesAddedInsideBatch);
            Assert.Equal(["GOOD_TEX"], displaySink.AddedTextures);
            Assert.True(textureManager.TryGetTexture("GOOD_TEX", out _));

            // Pre-decoded CPU mipmap buffers were immediately released after upload.
            Assert.Null(preDecoded.Mipmaps);
            Assert.Empty(openResult.PreDecodedTextures.Textures);

            // AssetJSP_INFO node infos were replayed on the UI thread.
            Assert.Single(displaySink.AddedJspNodeInfos);
            Assert.Equal([(AssetID)jspHost.AssetID], jspInfoAsset.JSP_AssetIDs);

            // Legacy and EvilHop-backed hosts were attached to SceneStateService, AssetRenderer, and NameRepository.
            Assert.True(sfxHost.IsEvilHopBacked);
            Assert.Equal(250f, SceneStateService.Default.GetMaxDistance(0x99AABBCCu));
            Assert.Equal("TEST_SFX", nameRepository.Get(sfxHost.AssetID));
            Assert.Equal("TEST_LODT", nameRepository.Get(lodtHost.AssetID));
            Assert.True(assetRenderer.TryGetRenderAdapter(sfxHost.AssetID, out _));

            // Idempotent: second call does not double-register or double-upload.
            openedArchive.AttachSubscriptionsAndDisplay(openResult.PreDecodedTextures);
            Assert.Equal(1, displaySink.BeginCount);
            Assert.Equal(1, displaySink.EndCount);
            Assert.Equal(1, displaySink.RegisterArchiveSubscriptionsCount);
            Assert.Single(displaySink.AddedJspNodeInfos);
        }
        finally
        {
            openedArchive?.Dispose();
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task DeferredOpen_CollectsStructuredTextureDecodeErrors_WithoutOffThreadPrompts()
    {
        var tempFile = SaveTestArchive(includeCorruptTexture: true);
        Archive openedArchive = null;
        try
        {
            var displaySink = new ThreadTrackingDisplaySink();
            var prompts = new ThreadTrackingPromptService();
            var host = new HeadlessArchiveHost(prompts: prompts, display: displaySink);

            ArchiveOpenResult openResult = await Task.Run(() =>
                Archive.Open(tempFile, new ArchiveOpenOptions
                {
                    Subscriptions = false,
                    PreDecodeTextures = true,
                    KnownPlatform = Platform.GameCube,
                    ResolveUnknownGame = _ => GameVersion.BFBB,
                    Host = host
                }), TestContext.Current.CancellationToken);

            openedArchive = openResult.Archive;

            // Zero off-thread prompts or display calls.
            Assert.Empty(prompts.Messages);
            Assert.Empty(displaySink.Calls);

            // Valid texture decoded; corrupt texture captured as a structured TextureDecodeError.
            Assert.NotNull(openResult.PreDecodedTextures);
            var validTex = Assert.Single(openResult.PreDecodedTextures.Textures);
            Assert.Equal("GOOD_TEX", validTex.TextureName);

            var decodeError = Assert.Single(openResult.PreDecodedTextures.Errors);
            Assert.Equal("CORRUPT_TEX.RW3", decodeError.AssetName);
            Assert.Contains("Unable to add CORRUPT_TEX.RW3 to texture display", decodeError.Message);
            Assert.NotNull(decodeError.Exception);

            // Attaching on the UI thread uploads GOOD_TEX, does not re-decode CORRUPT_TEX, and preserves Errors for UI display.
            openedArchive.AttachSubscriptionsAndDisplay(openResult.PreDecodedTextures);

            Assert.Equal(["GOOD_TEX"], displaySink.AddedTextures);
            Assert.Empty(prompts.Messages);
            Assert.Single(openResult.PreDecodedTextures.Errors);
            Assert.Empty(openResult.PreDecodedTextures.Textures);
            Assert.Null(validTex.Mipmaps);
        }
        finally
        {
            openedArchive?.Dispose();
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task DisposalBeforeAttach_ReleasesBuffersAndDisposesArchive_WithoutTouchingRendererOrTextureManager()
    {
        var tempFile = SaveTestArchive(includeCorruptTexture: false, includeJspInfo: true, includeEvilHopAssets: true);
        try
        {
            var textureManager = new TextureManager
            {
                TextureFactory = (_, _, _, _, _) => throw new InvalidOperationException("TextureFactory must not be called when disposed before attach.")
            };
            var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
            var nameRepository = new NameRepository { Persistent = false };

            var displaySink = new ThreadTrackingDisplaySink(textureManager, assetRenderer);
            var workspaceHost = new ThreadTrackingWorkspaceHost(nameRepository);
            var prompts = new ThreadTrackingPromptService();
            var host = new HeadlessArchiveHost(prompts: prompts, workspace: workspaceHost, display: displaySink);

            ArchiveOpenResult openResult = await Task.Run(() =>
                Archive.Open(tempFile, new ArchiveOpenOptions
                {
                    Subscriptions = false,
                    PreDecodeTextures = true,
                    KnownPlatform = Platform.GameCube,
                    ResolveUnknownGame = _ => GameVersion.BFBB,
                    Host = host
                }), TestContext.Current.CancellationToken);

            var preDecoded = Assert.Single(openResult.PreDecodedTextures.Textures);
            Assert.NotNull(preDecoded.Mipmaps);

            // Simulate ArchiveEditor disposal while OpenFileAsync was in flight.
            openResult.PreDecodedTextures.ReleaseBuffers();
            openResult.Archive.Dispose();

            Assert.Null(preDecoded.Mipmaps);
            Assert.Empty(openResult.PreDecodedTextures.Textures);
            Assert.Empty(displaySink.Calls);
            Assert.Empty(workspaceHost.Calls);
            Assert.Empty(prompts.Messages);
            Assert.False(textureManager.TryGetTexture("GOOD_TEX", out _));
            Assert.Empty(assetRenderer.GetRenderAdaptersSnapshot());
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public void SynchronousOpenWithSubscriptionsTrue_PreservesEagerAttachmentBehavior()
    {
        var tempFile = SaveTestArchive(includeCorruptTexture: false, includeJspInfo: true, includeEvilHopAssets: true);
        Archive openedArchive = null;
        try
        {
            var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
            var displaySink = new ThreadTrackingDisplaySink(assetRenderer: assetRenderer);
            var workspaceHost = new ThreadTrackingWorkspaceHost();
            var host = new HeadlessArchiveHost(workspace: workspaceHost, display: displaySink);

            var openResult = Archive.Open(tempFile, new ArchiveOpenOptions
            {
                Subscriptions = true,
                KnownPlatform = Platform.GameCube,
                ResolveUnknownGame = _ => GameVersion.BFBB,
                Host = host
            });
            openedArchive = openResult.Archive;

            Assert.Null(openResult.PreDecodedTextures);
            Assert.Equal(1, displaySink.RegisterArchiveSubscriptionsCount);
            Assert.Equal(1, displaySink.BeginCount);
            Assert.Equal(1, displaySink.EndCount);
            Assert.Equal(["GOOD_TEX"], displaySink.AddedTextures);
            Assert.Single(displaySink.AddedJspNodeInfos);

            // Calling AttachSubscriptionsAndDisplay after eager open is a safe no-op.
            openedArchive.AttachSubscriptionsAndDisplay(openResult.PreDecodedTextures);
            Assert.Equal(1, displaySink.BeginCount);
            Assert.Equal(1, displaySink.EndCount);
            Assert.Single(displaySink.AddedJspNodeInfos);
        }
        finally
        {
            openedArchive?.Dispose();
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public void BeginPauseMatrixRecalculation_SupportsNestedInterleavedDoubleDisposeAndFaultedScopes()
    {
        var renderer = new AssetRenderer();
        Assert.False(renderer.PauseMatrixRecalculation);

        var scopeA = renderer.BeginPauseMatrixRecalculation();
        Assert.True(renderer.PauseMatrixRecalculation);

        var scopeB = renderer.BeginPauseMatrixRecalculation();
        Assert.True(renderer.PauseMatrixRecalculation);

        // Interleaved disposal: disposing A first must keep recalculation paused for B.
        scopeA.Dispose();
        Assert.True(renderer.PauseMatrixRecalculation);

        // Double-disposing A must not decrement B's reference count.
        scopeA.Dispose();
        Assert.True(renderer.PauseMatrixRecalculation);

        // Faulted nested scope still decrements cleanly in finally.
        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using (renderer.BeginPauseMatrixRecalculation())
            {
                Assert.True(renderer.PauseMatrixRecalculation);
                throw new InvalidOperationException("Simulated load failure");
            }
        }));
        Assert.True(renderer.PauseMatrixRecalculation);

        // Disposing final active scope B restores PauseMatrixRecalculation to false.
        scopeB.Dispose();
        Assert.False(renderer.PauseMatrixRecalculation);
    }

    [Fact]
    public async Task SettingsAndProjectCoordinator_ApplyProjectAsync_UsesRefCountedPauseScopeAcrossOverlapAndFault()
    {
        var renderer = new AssetRenderer();
        var target = new RefCountedProjectTarget(renderer);
        var coordinator = new SettingsAndProjectCoordinator();

        var project = new ProjectJson
        {
            version = ProjectJson.getCurrentVersion,
            hipPaths = ["a.hip", "b.hip"],
            scoobyPlatforms = [null, null],
            hiddenAssets = [],
            dontRender = new Dictionary<string, bool>()
        };

        // Hold an external overlapping pause scope while ApplyProjectAsync throws on the second archive.
        using (var externalScope = renderer.BeginPauseMatrixRecalculation())
        {
            target.OnOpenArchiveAsync = (path, _, _, _) =>
            {
                Assert.True(renderer.PauseMatrixRecalculation);
                if (path == "b.hip")
                    throw new IOException("Simulated failure");
                return Task.CompletedTask;
            };

            await Assert.ThrowsAsync<IOException>(() =>
                coordinator.ApplyProjectAsync(project, target, fileExists: _ => true, cancellationToken: TestContext.Current.CancellationToken));

            // External scope is still active, so PauseMatrixRecalculation remains true.
            Assert.True(renderer.PauseMatrixRecalculation);
            Assert.Equal(1, target.RecalculateAllMatricesCalls);
            Assert.True(target.PauseStateDuringRecalculate);
        }

        // Once external scope disposes, PauseMatrixRecalculation returns to false.
        Assert.False(renderer.PauseMatrixRecalculation);

        // Clean run without external scope: pause is released BEFORE RecalculateAllMatrices runs.
        target.OnOpenArchiveAsync = (_, _, _, _) =>
        {
            Assert.True(renderer.PauseMatrixRecalculation);
            return Task.CompletedTask;
        };

        await coordinator.ApplyProjectAsync(project, target, fileExists: _ => true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(renderer.PauseMatrixRecalculation);
        Assert.Equal(2, target.RecalculateAllMatricesCalls);
        Assert.False(target.PauseStateDuringRecalculate);
    }
}
