using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using LegacyAsset = IndustrialPark.Assets.Asset;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class AssetRendererModelIndexTests
{
    private sealed class RecordingRenderContext : IRenderContext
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

        public List<IAssetRenderAdapter> RecalculatedAdapters { get; } = [];
        public List<IRenderableAsset> RecalculatedLegacyAssets { get; } = [];
        public Action<IAssetRenderAdapter> OnCalculateTransformation { get; set; }

        public void CalculateTransformation(IAssetRenderAdapter adapter)
        {
            RecalculatedAdapters.Add(adapter);
            OnCalculateTransformation?.Invoke(adapter);
        }

        public void CalculateTransformation(IRenderableAsset asset) => RecalculatedLegacyAssets.Add(asset);
        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> setupAction) { }
    }

    private sealed class StubModelResourceAdapter(uint assetID, string fileNameWithoutExtension = null) : IModelResourceAdapter
    {
        public uint AssetID => assetID;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => fileNameWithoutExtension;
        public Matrix TransformMatrix => Matrix.Identity;
        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    private sealed class CountingWorkspaceHost(IArchiveWorkspaceHost inner, IReadOnlyList<Archive> openArchives) : IArchiveWorkspaceHost
    {
        public int OpenArchivesAccessCount { get; private set; }

        public IEnumerable<Archive> OpenArchives
        {
            get
            {
                OpenArchivesAccessCount++;
                return openArchives;
            }
        }

        public Archive FindArchiveContainingAsset(uint assetID) => inner.FindArchiveContainingAsset(assetID);
        public Archive FindArchiveContainingAsset(LegacyAsset asset) => inner.FindArchiveContainingAsset(asset);
        public void CloseAssetEditor(LegacyAsset asset) => inner.CloseAssetEditor(asset);
        public void RegisterArchiveSubscriptions(Archive archive) => inner.RegisterArchiveSubscriptions(archive);
    }

    private sealed class CountingArchiveHost(IArchiveHost inner, IArchiveWorkspaceHost workspace) : IArchiveHost
    {
        public IArchivePromptService Prompts => inner.Prompts;
        public IArchiveWorkspaceHost Workspace => workspace;
        public IArchiveDisplaySink Display => inner.Display;
        public IRaycastProvider Raycast => inner.Raycast;
        public IUndoTransactionHost Undo => inner.Undo;
        public IResourcePathProvider Resources => inner.Resources;
    }

    private sealed class LegacyRenderableStub : LegacyAsset, IRenderableAsset
    {
        public LegacyRenderableStub(string name) : base(name, AssetType.SimpleObject) { }
        public override bool HasReference(uint assetID) => false;
        public override void Verify(ref List<string> result) { }
        public override void Serialize(EvilHop.Primitives.EndianWriter writer) { }
        public void CalculateTransformation(SharpRenderer renderer) { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
        public float GetDistanceFrom(Vector3 cameraPosition) => 0f;
        public bool ShouldDraw(SharpRenderer renderer) => false;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void Draw(SharpRenderer renderer) { }
    }

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UtcNow,
            "MODEL_INDEX_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static SimpleObjectAsset CreateEvilHopSimpleObject(string name, uint modelId)
    {
        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Scale = new System.Numerics.Vector3(1f, 1f, 1f)
        };
        simp.Physical.ModelId = new AssetId(modelId);
        return simp;
    }

    private static PlatformAsset CreateEvilHopPlatform(string name, uint modelId)
    {
        var plat = new PlatformAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Scale = new System.Numerics.Vector3(1f, 1f, 1f)
        };
        plat.Physical.ModelId = new AssetId(modelId);
        return plat;
    }

    private static AssetSIMP CreateLegacySimpleObject(string name, uint modelId)
    {
        var simp = new AssetSIMP(name, Vector3.Zero, AssetTemplate.Simple_Object);
        simp.SetGame(GameVersion.BFBB);
        simp.Model = modelId;
        return simp;
    }

    [Fact]
    public void AddModelAdapter_DefaultIndex_MatchesBaselineReferenceScanAcrossEvilHopAndLegacyHosts()
    {
        const uint modelA = 0x71000001u;
        const uint modelB = 0x71000002u;
        const uint modelUnused = 0x71000003u;

        var archive = CreateHeadlessArchive();

        var hosts = new List<AssetHost>
        {
            AssetHost.FromEvilHop(CreateEvilHopSimpleObject("IDX_EVIL_SIMP_A1", modelA), GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(CreateEvilHopSimpleObject("IDX_EVIL_SIMP_A2", modelA), GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(CreateEvilHopPlatform("IDX_EVIL_PLAT_A1", modelA), GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(CreateEvilHopPlatform("IDX_EVIL_PLAT_B1", modelB), GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromLegacy(CreateLegacySimpleObject("IDX_LEG_SIMP_A1", modelA), Platform.GameCube),
            AssetHost.FromLegacy(CreateLegacySimpleObject("IDX_LEG_SIMP_B1", modelB), Platform.GameCube),
            AssetHost.FromEvilHop(CreateEvilHopSimpleObject("IDX_EVIL_SIMP_NONE", 0u), GameVersion.BFBB, Platform.GameCube)
        };

        foreach (var host in hosts)
            archive.AddNewAssetHost(host, 0);

        var indexedContext = new RecordingRenderContext();
        var indexedRenderer = new AssetRenderer(indexedContext);

        var baselineContext = new RecordingRenderContext();
        var baselineRenderer = new AssetRenderer(
            baselineContext,
            findWhoTargets: id => archive.FindWhoTargetsHosts(id));

        foreach (var host in hosts)
        {
            indexedRenderer.AddHostToRenderable(host);
            baselineRenderer.AddHostToRenderable(host);
        }

        indexedContext.RecalculatedAdapters.Clear();
        baselineContext.RecalculatedAdapters.Clear();

        foreach (uint modelId in new[] { modelA, modelB, modelUnused })
        {
            indexedRenderer.AddModelAdapter(new StubModelResourceAdapter(modelId));
            baselineRenderer.AddModelAdapter(new StubModelResourceAdapter(modelId));

            uint[] indexedIds = indexedContext.RecalculatedAdapters.Select(static a => a.AssetID).Order().ToArray();
            uint[] baselineIds = baselineContext.RecalculatedAdapters.Select(static a => a.AssetID).Order().ToArray();

            Assert.Equal(baselineIds, indexedIds);

            indexedContext.RecalculatedAdapters.Clear();
            baselineContext.RecalculatedAdapters.Clear();
        }
    }

    [Fact]
    public void AddModelAdapter_DefaultConstructor_DoesNotInvokeFindWhoTargetsHostsAndHasBoundedAllocations()
    {
        const uint usedModelId = 0x72000001u;
        const uint unusedModelId1 = 0x72000002u;
        const uint unusedModelId2 = 0x72000003u;

        var archive = CreateHeadlessArchive();
        var simp = CreateEvilHopSimpleObject("NO_SCAN_SIMP", usedModelId);
        var host = AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(host, 0);

        for (int i = 0; i < 500; i++)
        {
            var unrelated = CreateEvilHopSimpleObject($"NO_SCAN_UNRELATED_{i}", 0x72100000u + (uint)i);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(unrelated, GameVersion.BFBB, Platform.GameCube), 0);
        }

        var previousHost = ArchiveHostDefaults.Current;
        var countingWorkspace = new CountingWorkspaceHost(previousHost.Workspace, [archive]);
        ArchiveHostDefaults.Current = new CountingArchiveHost(previousHost, countingWorkspace);

        try
        {
            var renderContext = new RecordingRenderContext();
            var renderer = new AssetRenderer(renderContext);
            renderer.AddHostToRenderable(host);
            renderContext.RecalculatedAdapters.Clear();

            // Warm up pools/dictionaries before measuring allocations.
            renderer.AddModelAdapter(new StubModelResourceAdapter(usedModelId));
            Assert.Single(renderContext.RecalculatedAdapters);
            Assert.Equal(host.AssetID, renderContext.RecalculatedAdapters[0].AssetID);

            var unusedAdapter1 = new StubModelResourceAdapter(unusedModelId1);
            var unusedAdapter2 = new StubModelResourceAdapter(unusedModelId2);
            renderer.AddModelAdapter(unusedAdapter1);
            renderer.AddModelAdapter(unusedAdapter2);

            renderContext.RecalculatedAdapters.Clear();

            // Re-adding models with zero dependent render adapters must not scan open archives
            // and must stay strictly bounded in allocations regardless of archive host count.
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            renderer.AddModelAdapter(unusedAdapter1);
            renderer.AddModelAdapter(unusedAdapter2);
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();

            Assert.Equal(0, countingWorkspace.OpenArchivesAccessCount);
            Assert.Empty(renderContext.RecalculatedAdapters);
            Assert.True(allocAfter - allocBefore < 1024L, $"Expected bounded O(1) allocations (<1024 bytes), observed {allocAfter - allocBefore} bytes.");
        }
        finally
        {
            ArchiveHostDefaults.Current = previousHost;
        }
    }

    [Fact]
    public void AddModelAdapter_NameAlias_RefreshesAdaptersReferencingAliasIdWithoutDuplicates()
    {
        const uint primaryModelId = 0x73000001u;
        const string modelAliasName = "alias_model_mesh";
        uint aliasModelId = new AssetID(modelAliasName);

        var primaryHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("ALIAS_TEST_PRIMARY", primaryModelId),
            GameVersion.Incredibles,
            Platform.GameCube);
        var aliasHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("ALIAS_TEST_ALIAS", aliasModelId),
            GameVersion.Incredibles,
            Platform.GameCube);

        var renderContext = new RecordingRenderContext();
        var renderer = new AssetRenderer(renderContext);
        renderer.AddHostToRenderable(primaryHost);
        renderer.AddHostToRenderable(aliasHost);
        renderContext.RecalculatedAdapters.Clear();

        renderer.AddModelAdapter(
            new StubModelResourceAdapter(primaryModelId, modelAliasName),
            registerNameAlias: true);

        uint[] refreshed = renderContext.RecalculatedAdapters.Select(static a => a.AssetID).Order().ToArray();
        uint[] expected = new[] { primaryHost.AssetID, aliasHost.AssetID }.Order().ToArray();
        Assert.Equal(expected, refreshed);
    }

    [Fact]
    public void ReverseIndex_SynchronizesAcrossAddReplaceRemoveAndDirectRenderableBridge()
    {
        const uint modelOld = 0x74000001u;
        const uint modelNew = 0x74000002u;

        var renderContext = new RecordingRenderContext();
        var renderer = new AssetRenderer(renderContext);

        // 1. Add and replace an EvilHop adapter with the same AssetID pointing to a different model.
        var simpOld = CreateEvilHopSimpleObject("SYNC_ENTITY", modelOld);
        var hostOld = AssetHost.FromEvilHop(simpOld, GameVersion.BFBB, Platform.GameCube);
        var adapterOld = EvilHopEntityRenderAdapter.Create(hostOld, simpOld, renderer);

        var simpNew = CreateEvilHopSimpleObject("SYNC_ENTITY", modelNew);
        var hostNew = AssetHost.FromEvilHop(simpNew, GameVersion.BFBB, Platform.GameCube);
        var adapterNew = EvilHopEntityRenderAdapter.Create(hostNew, simpNew, renderer);

        renderer.AddRenderAdapter(adapterOld);
        renderer.AddRenderAdapter(adapterNew);
        renderContext.RecalculatedAdapters.Clear();

        renderer.AddModelAdapter(new StubModelResourceAdapter(modelOld));
        Assert.Empty(renderContext.RecalculatedAdapters);

        renderer.AddModelAdapter(new StubModelResourceAdapter(modelNew));
        Assert.Single(renderContext.RecalculatedAdapters);
        Assert.Same(adapterNew, renderContext.RecalculatedAdapters[0]);

        // 2. Removing the stale replaced instance must NOT remove adapterNew from the index.
        renderer.RemoveRenderAdapter(adapterOld);
        renderContext.RecalculatedAdapters.Clear();
        renderer.AddModelAdapter(new StubModelResourceAdapter(modelNew));
        Assert.Single(renderContext.RecalculatedAdapters);
        Assert.Same(adapterNew, renderContext.RecalculatedAdapters[0]);

        // 3. Removing the active instance clears the index.
        renderer.RemoveRenderAdapter(adapterNew);
        renderContext.RecalculatedAdapters.Clear();
        renderer.AddModelAdapter(new StubModelResourceAdapter(modelNew));
        Assert.Empty(renderContext.RecalculatedAdapters);

        // 4. DirectRenderableBridge with a non-model IRenderableAsset stub does not throw or corrupt index.
        var nonModelStub = new LegacyRenderableStub("DIRECT_BRIDGE_STUB");
        renderer.AddToRenderableAssets(nonModelStub);
        renderContext.RecalculatedAdapters.Clear();

        renderer.AddModelAdapter(new StubModelResourceAdapter(modelOld));
        Assert.Empty(renderContext.RecalculatedAdapters);

        renderer.RemoveFromRenderableAssets(nonModelStub);
        renderContext.RecalculatedAdapters.Clear();

        renderer.AddModelAdapter(new StubModelResourceAdapter(modelOld));
        Assert.Empty(renderContext.RecalculatedAdapters);
    }

    [Fact]
    public void ReverseIndex_SynchronizesWhenEvilHopAndLegacyModelIdPropertiesMutate()
    {
        const uint modelOld = 0x75000001u;
        const uint modelNew = 0x75000002u;

        var archive = CreateHeadlessArchive();
        var renderContext = new RecordingRenderContext();
        var renderer = new AssetRenderer(renderContext);
        renderer.RegisterSubscriptions(archive);

        var evilSimp = CreateEvilHopSimpleObject("MUTATE_EVIL_SIMP", modelOld);
        var evilHost = AssetHost.FromEvilHop(evilSimp, GameVersion.BFBB, Platform.GameCube);
        var legacySimp = CreateLegacySimpleObject("MUTATE_LEGACY_SIMP", modelOld);
        var legacyHost = AssetHost.FromLegacy(legacySimp, Platform.GameCube);

        archive.AddNewAssetHost(evilHost, 0);
        archive.AddNewAssetHost(legacyHost, 0);
        renderContext.RecalculatedAdapters.Clear();

        // Both hosts start indexed under modelOld.
        renderer.AddModelAdapter(new StubModelResourceAdapter(modelOld));
        Assert.Equal(
            new[] { evilHost.AssetID, legacyHost.AssetID }.Order().ToArray(),
            renderContext.RecalculatedAdapters.Select(static a => a.AssetID).Order().ToArray());

        // Mutate ModelId on both hosts and fire their respective property-changed notifications.
        evilSimp.Physical.ModelId = new AssetId(modelNew);
        evilHost.NotifyAssetChanged();
        legacySimp.Model = modelNew;
        legacySimp.InvokePropertyChanged(false);
        renderContext.RecalculatedAdapters.Clear();

        // modelOld must no longer refresh either host.
        renderer.AddModelAdapter(new StubModelResourceAdapter(modelOld));
        Assert.Empty(renderContext.RecalculatedAdapters);

        // modelNew must refresh both hosts.
        renderer.AddModelAdapter(new StubModelResourceAdapter(modelNew));
        Assert.Equal(
            new[] { evilHost.AssetID, legacyHost.AssetID }.Order().ToArray(),
            renderContext.RecalculatedAdapters.Select(static a => a.AssetID).Order().ToArray());
    }

    [Fact]
    public void AddModelAdapter_InvokesCalculateTransformationOutsideRenderAdaptersLock()
    {
        const uint modelId = 0x76000001u;

        var simp = CreateEvilHopSimpleObject("REENTRANT_SIMP", modelId);
        var host = AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube);

        var renderContext = new RecordingRenderContext();
        var renderer = new AssetRenderer(renderContext);
        renderer.AddHostToRenderable(host);
        renderContext.RecalculatedAdapters.Clear();

        bool reenteredSuccessfully = false;
        renderContext.OnCalculateTransformation = adapter =>
        {
            // Verify another thread can acquire the renderAdapters lock while CalculateTransformation is executing.
            var probe = System.Threading.Tasks.Task.Run(() => renderer.TryGetRenderAdapter(adapter.AssetID, out _));
            Assert.True(probe.Wait(TimeSpan.FromSeconds(5)));
            reenteredSuccessfully = probe.Result;
        };

        renderer.AddModelAdapter(new StubModelResourceAdapter(modelId));

        Assert.True(reenteredSuccessfully);
    }

    [Fact]
    public void AddModelAdapter_RefreshesSpecializedEvilHopDynaAndDupcAdapters()
    {
        const uint enemyModelId = 0x77000001u;
        const uint fallbackModelId = 0x77000002u;
        const uint dupcModelId = 0x77000003u;
        uint teleportModelId = new AssetID("teleportation_box_bind");

        var renderContext = new RecordingRenderContext();
        var renderer = new AssetRenderer(renderContext);

        var enemy = new EnemySBStandardDynamicAsset
        {
            Id = new AssetId(BKDRHash.Calculate("IDX_ENEMY_SB")),
            Name = "IDX_ENEMY_SB"
        };
        enemy.Physical.ModelId = new AssetId(enemyModelId);
        var enemyHost = AssetHost.FromEvilHop(enemy, GameVersion.BFBB, Platform.GameCube);
        var enemyAdapter = new EvilHopEnemySbRenderAdapter(enemyHost, enemy);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(BKDRHash.Calculate("IDX_TELEPORT")),
            Name = "IDX_TELEPORT"
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);
        var teleportAdapter = new EvilHopTeleportDynaRenderAdapter(teleportHost, teleport);

        var fallbackHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("IDX_FALLBACK_HOST", 0u),
            GameVersion.BFBB,
            Platform.GameCube);
        var fallbackAdapter = new EvilHopModelFallbackDynaRenderAdapter(
            fallbackHost,
            () => fallbackModelId,
            () => Vector3.Zero);

        var dupc = new DuplicatorAsset
        {
            Id = new AssetId(BKDRHash.Calculate("IDX_DUPC")),
            Name = "IDX_DUPC",
            Template = new DuplicatorAsset.Villain()
        };
        dupc.Template.Physical.ModelId = new AssetId(dupcModelId);
        var dupcHost = AssetHost.FromEvilHop(dupc, GameVersion.BFBB, Platform.GameCube);
        var dupcAdapter = new EvilHopDupcRenderAdapter(dupcHost, dupc, renderer);

        renderer.AddRenderAdapter(enemyAdapter);
        renderer.AddRenderAdapter(teleportAdapter);
        renderer.AddRenderAdapter(fallbackAdapter);
        renderer.AddRenderAdapter(dupcAdapter);
        renderContext.RecalculatedAdapters.Clear();

        renderer.AddModelAdapter(new StubModelResourceAdapter(enemyModelId));
        Assert.Same(enemyAdapter, Assert.Single(renderContext.RecalculatedAdapters));
        renderContext.RecalculatedAdapters.Clear();

        renderer.AddModelAdapter(new StubModelResourceAdapter(teleportModelId));
        Assert.Same(teleportAdapter, Assert.Single(renderContext.RecalculatedAdapters));
        renderContext.RecalculatedAdapters.Clear();

        renderer.AddModelAdapter(new StubModelResourceAdapter(fallbackModelId));
        Assert.Same(fallbackAdapter, Assert.Single(renderContext.RecalculatedAdapters));
        renderContext.RecalculatedAdapters.Clear();

        renderer.AddModelAdapter(new StubModelResourceAdapter(dupcModelId));
        Assert.Same(dupcAdapter, Assert.Single(renderContext.RecalculatedAdapters));
    }
}
