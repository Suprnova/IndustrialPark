using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using LegacyAsset = IndustrialPark.Assets.Asset;
using LegacyLink = IndustrialPark.Assets.Link;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class AssetHostAndRendererUnificationTests
{
    private sealed class StubArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, AssetHost> hosts = [];

        public StubArchiveContext(params AssetHost[] initialHosts)
        {
            foreach (var host in initialHosts)
                hosts[host.AssetID] = host;
        }

        public bool AssetExists(uint assetID) => hosts.ContainsKey(assetID);

        public string GetAssetName(uint assetID) =>
            hosts.TryGetValue(assetID, out var host) ? host.AssetName : $"0x{assetID:X8}";

        public bool TryGetHost(uint assetID, out AssetHost host) => hosts.TryGetValue(assetID, out host);

        public bool TryGetAsset(uint assetID, out LegacyAsset asset)
        {
            if (hosts.TryGetValue(assetID, out var host) && host.LegacyAsset != null)
            {
                asset = host.LegacyAsset;
                return true;
            }

            asset = null;
            return false;
        }

        public bool TryGetAsset<T>(uint assetID, out T asset) where T : LegacyAsset
        {
            if (TryGetAsset(assetID, out var resolved) && resolved is T typed)
            {
                asset = typed;
                return true;
            }

            asset = null;
            return false;
        }

        public bool ContainsAssetInOpenArchives(uint assetID) => hosts.ContainsKey(assetID);
    }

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

        public void CalculateTransformation(IAssetRenderAdapter adapter) => RecalculatedAdapters.Add(adapter);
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

    private sealed class FakeDeleteArchive
    {
        public HashSet<uint> AssetIds { get; }
        public List<uint> RemovedAssetIds { get; } = [];

        public FakeDeleteArchive(params uint[] assetIds)
        {
            AssetIds = [.. assetIds];
        }
    }

    private static IDisposable UseMovementPreview(bool enabled)
    {
        bool previous = EntityRenderAdapter.MovementPreview;
        EntityRenderAdapter.MovementPreview = enabled;
        return new ActionDisposable(() => EntityRenderAdapter.MovementPreview = previous);
    }

    private sealed class ActionDisposable(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UtcNow,
            "TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    #region 1. AssetHost Physical Traversal & Reference Replacement

    [Fact]
    public void AssetHost_PhysicalTraversal_FindsAndReplacesRingControlAndRingReferences()
    {
        const uint oldModelId = 0x11110001u;
        const uint newModelId = 0x22220001u;
        const uint oldSoundId = 0x11110002u;
        const uint newSoundId = 0x22220002u;
        const uint oldDriverId = 0x11110003u;
        const uint newDriverId = 0x22220003u;

        var ringControl = new RingControlDynamicAsset
        {
            Id = new AssetId(BKDRHash.Calculate("TEST_RING_CTRL")),
            Name = "TEST_RING_CTRL"
        };
        ringControl.Physical.ModelForRings = new AssetId(oldModelId);
        ringControl.Physical.Sounds = System.Collections.Immutable.ImmutableArray.Create(
            new AssetId(oldSoundId), default, default, default);
        ringControl.Physical.Flags = AssetFlags.SourceVirtual;
        ringControl.Physical.Checksum = 0xDEADBEEFu;

        var ring = new RingDynamicAsset
        {
            Id = new AssetId(BKDRHash.Calculate("TEST_RING")),
            Name = "TEST_RING"
        };
        ring.Physical.DrivenById = new AssetId(oldDriverId);

        var ringControlHost = AssetHost.FromEvilHop(ringControl, GameVersion.TSSM, Platform.GameCube);
        var ringHost = AssetHost.FromEvilHop(ring, GameVersion.TSSM, Platform.GameCube);

        Assert.True(ringControlHost.HasReference(oldModelId));
        Assert.True(ringControlHost.HasReference(oldSoundId));
        Assert.False(ringControlHost.HasReference(ringControlHost.AssetID));
        Assert.False(ringControlHost.HasReference(0xDEADBEEFu));

        Assert.True(ringHost.HasReference(oldDriverId));
        Assert.False(ringHost.HasReference(ringHost.AssetID));

        Assert.True(ringControlHost.ReplaceReferences(oldModelId, newModelId));
        Assert.True(ringControlHost.ReplaceReferences(oldSoundId, newSoundId));
        Assert.True(ringHost.ReplaceReferences(oldDriverId, newDriverId));

        Assert.Equal(newModelId, ringControl.Physical.ModelForRings.Value);
        Assert.Equal(newSoundId, ringControl.Physical.Sounds[0].Value);
        Assert.Equal(newDriverId, ring.Physical.DrivenById.Value);

        Assert.True(ringControlHost.HasReference(newModelId));
        Assert.False(ringControlHost.HasReference(oldModelId));
        Assert.True(ringHost.HasReference(newDriverId));
        Assert.False(ringHost.HasReference(oldDriverId));
    }

    [Fact]
    public void AssetHost_PhysicalTraversal_FindsEntityAndNpcPhysicalReferences_AndSkipsSelfAndMetadata()
    {
        const uint modelId = 0x33330001u;
        const uint surfId = 0x33330002u;
        const uint animListId = 0x33330003u;
        const uint pathId = 0x33330004u;

        var npc = new NPCAsset
        {
            Id = new AssetId(BKDRHash.Calculate("TEST_NPC_PHYSICAL")),
            Name = "TEST_NPC_PHYSICAL"
        };
        npc.Physical.BaseId = npc.Id;
        npc.Physical.Checksum = 0xCAFEBABEu;
        npc.Physical.ModelId = new AssetId(modelId);
        npc.Physical.SurfaceId = new AssetId(surfId);
        npc.Physical.AnimListId = new AssetId(animListId);
        npc.Physical.PathAssetId = new AssetId(pathId);

        var host = AssetHost.FromEvilHop(npc, GameVersion.BFBB, Platform.GameCube);

        Assert.True(host.HasReference(modelId));
        Assert.True(host.HasReference(surfId));
        Assert.True(host.HasReference(animListId));
        Assert.True(host.HasReference(pathId));
        Assert.False(host.HasReference(npc.Id.Value));
        Assert.False(host.HasReference(0xCAFEBABEu));
    }

    #endregion

    #region 2. IArchiveContext.TryGetHost & Render Adapter Cross-Asset Lookups

    [Fact]
    public void HeadlessArchiveContext_AndArchiveTryGetHost_ExposeHostContract()
    {
        Assert.False(HeadlessArchiveContext.Instance.TryGetHost(0x12345678u, out var missingHost));
        Assert.Null(missingHost);

        var archive = CreateHeadlessArchive();

        var evilTimer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("CTX_EVIL_TIMR")),
            Name = "CTX_EVIL_TIMR"
        };
        var evilHost = AssetHost.FromEvilHop(evilTimer, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(evilHost, 0);

        var legacyMrkr = new AssetMRKR("CTX_LEGACY_MRKR", Vector3.Zero);
        legacyMrkr.SetGame(GameVersion.BFBB);
        var legacyHost = AssetHost.FromLegacy(legacyMrkr, Platform.GameCube);
        archive.AddNewAssetHost(legacyHost, 0);

        Assert.True(archive.TryGetHost(evilHost.AssetID, out var resolvedEvil));
        Assert.Same(evilHost, resolvedEvil);
        Assert.False(archive.TryGetAsset<LegacyAsset>(evilHost.AssetID, out _));

        Assert.True(archive.TryGetHost(legacyHost.AssetID, out var resolvedLegacy));
        Assert.Same(legacyHost, resolvedLegacy);
        Assert.True(archive.TryGetAsset<LegacyAsset>(legacyHost.AssetID, out var resolvedLegacyAsset));
        Assert.Same(legacyMrkr, resolvedLegacyAsset);
    }

    [Fact]
    public void LegacyEntityRenderAdapter_ResolvesEvilHopDriverPlatformAndSurfaceUvSpeed()
    {
        var plat = new PlatformAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EVIL_DRIVER_PLAT")),
            Name = "EVIL_DRIVER_PLAT",
            Position = new System.Numerics.Vector3(10f, 20f, 30f),
            Scale = new System.Numerics.Vector3(1f, 1f, 1f)
        };
        var platHost = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);

        var surf = new SurfaceAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EVIL_SCROLL_SURF")),
            Name = "EVIL_SCROLL_SURF"
        };
        surf.Uvfxs[0].TranslationSpeed = new System.Numerics.Vector3(1.5f, -2.5f, 0.5f);
        var surfHost = AssetHost.FromEvilHop(surf, GameVersion.BFBB, Platform.GameCube);

        var simp = new AssetSIMP("LEGACY_DRIVEN_SIMP", Vector3.Zero, 0u);
        simp.SetGame(GameVersion.BFBB);
        simp.PositionX = 12f;
        simp.PositionY = 20f;
        simp.PositionZ = 30f;
        simp.Surface = surfHost.AssetID;
        simp.Links =
        [
            new LegacyLink(GameVersion.BFBB)
            {
                TargetAsset = platHost.AssetID,
                EventSendID = (ushort)BFBBEvent.Drivenby
            }
        ];

        var context = new StubArchiveContext(platHost, surfHost);
        var simpAdapter = new EntityRenderAdapter(simp, archiveContext: context);

        using var _ = UseMovementPreview(true);
        simpAdapter.CalculateTransformation(null);
        simpAdapter.UpdateMovementPreview(60.0);

        // LocalFrameCounter starts at -1, +60 => 59 frames -> speed * (59 / 60).
        Assert.Equal(1.5f * (59f / 60f), simpAdapter.UvAnimOffset.X, precision: 3);
        Assert.Equal(-2.5f * (59f / 60f), simpAdapter.UvAnimOffset.Y, precision: 3);

        var localWorld = simpAdapter.LocalWorld();
        Assert.Equal(12f, localWorld.TranslationVector.X, precision: 3);
        Assert.Equal(20f, localWorld.TranslationVector.Y, precision: 3);
        Assert.Equal(30f, localWorld.TranslationVector.Z, precision: 3);
    }

    [Fact]
    public void VilEntityRenderAdapter_AndEvilHopVillainAdapter_ResolveEvilHopMovePointPatrolRadius()
    {
        var mvptWithRadius = new MovePointAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EVIL_MVPT_RADIUS")),
            Name = "EVIL_MVPT_RADIUS",
            Position = new System.Numerics.Vector3(100f, 5f, 200f),
            ZoneRadius = 10f
        };
        var mvptRadiusHost = AssetHost.FromEvilHop(mvptWithRadius, GameVersion.BFBB, Platform.GameCube);

        var mvptEntry = new MovePointAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EVIL_MVPT_ENTRY")),
            Name = "EVIL_MVPT_ENTRY",
            Position = new System.Numerics.Vector3(0f, 0f, 0f),
            ZoneRadius = -1f
        };
        mvptEntry.SiblingIds.Add(mvptWithRadius.Id);
        var mvptEntryHost = AssetHost.FromEvilHop(mvptEntry, GameVersion.BFBB, Platform.GameCube);

        var context = new StubArchiveContext(mvptEntryHost, mvptRadiusHost);

        var legacyVil = new AssetVIL("LEGACY_VIL", Vector3.Zero, 0u, mvptEntryHost.AssetID);
        legacyVil.SetGame(GameVersion.BFBB);
        var legacyVilAdapter = new VilEntityRenderAdapter(legacyVil, archiveContext: context);

        var evilVil = new VillainAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EVIL_VIL")),
            Name = "EVIL_VIL",
            Scale = new System.Numerics.Vector3(1f, 1f, 1f),
            MovePointId = mvptEntry.Id
        };
        var evilVilHost = AssetHost.FromEvilHop(evilVil, GameVersion.N100F, Platform.GameCube);
        var evilVilAdapter = EvilHopEntityRenderAdapter.Create(evilVilHost, evilVil, archiveContext: context);

        using var _ = UseMovementPreview(true);
        legacyVilAdapter.CalculateTransformation(null);
        legacyVilAdapter.UpdateMovementPreview(1.0); // frame counter -> 0 => cos(0)=1, sin(0)=0
        var legacyPos = legacyVilAdapter.LocalWorld().TranslationVector;
        Assert.Equal(110f, legacyPos.X, precision: 3);
        Assert.Equal(5f, legacyPos.Y, precision: 3);
        Assert.Equal(200f, legacyPos.Z, precision: 3);

        evilVilAdapter.CalculateTransformation(null);
        evilVilAdapter.UpdateMovementPreview(1.0);
        var evilPos = evilVilAdapter.LocalWorld().TranslationVector;
        Assert.Equal(110f, evilPos.X, precision: 3);
        Assert.Equal(5f, evilPos.Y, precision: 3);
        Assert.Equal(200f, evilPos.Z, precision: 3);
    }

    [Fact]
    public void TryResolveText_ResolvesBothEvilHopTextAssetAndLegacyAssetTEXT()
    {
        var evilText = new TextAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EVIL_TEXT")),
            Name = "EVIL_TEXT",
            Text = "Hello from EvilHop"
        };
        var evilTextHost = AssetHost.FromEvilHop(evilText, GameVersion.BFBB, Platform.GameCube);

        var legacyText = new AssetTEXT("LEGACY_TEXT") { Text = "Hello from Legacy" };
        legacyText.SetGame(GameVersion.BFBB);
        var legacyTextHost = AssetHost.FromLegacy(legacyText, Platform.GameCube);

        var context = new StubArchiveContext(evilTextHost, legacyTextHost);

        Assert.True(EntityRenderAdapterHelpers.TryResolveText(context, evilTextHost.AssetID, out var resolvedEvil));
        Assert.Equal("Hello from EvilHop", resolvedEvil);

        Assert.True(EntityRenderAdapterHelpers.TryResolveText(context, legacyTextHost.AssetID, out var resolvedLegacy));
        Assert.Equal("Hello from Legacy", resolvedLegacy);
    }

    [Fact]
    public void RingAdapters_ResolveEvilHopDriverPlatformViaTryGetHost()
    {
        var plat = new PlatformAsset
        {
            Id = new AssetId(BKDRHash.Calculate("RING_DRIVER_PLAT")),
            Name = "RING_DRIVER_PLAT",
            Position = new System.Numerics.Vector3(5f, 6f, 7f),
            Scale = new System.Numerics.Vector3(1f, 1f, 1f)
        };
        var platHost = AssetHost.FromEvilHop(plat, GameVersion.TSSM, Platform.GameCube);
        var context = new StubArchiveContext(platHost);

        var evilRing = new RingDynamicAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EVIL_RING_DRIVEN")),
            Name = "EVIL_RING_DRIVEN"
        };
        evilRing.Physical.Location = new System.Numerics.Vector3(8f, 6f, 7f);
        evilRing.Physical.Scale = new System.Numerics.Vector3(1f, 1f, 1f);
        evilRing.Physical.DrivenById = plat.Id;
        var evilRingHost = AssetHost.FromEvilHop(evilRing, GameVersion.TSSM, Platform.GameCube);

        var ringAdapter = new EvilHopRingDynaRenderAdapter(evilRingHost, evilRing, archiveContext: context);
        using var _ = UseMovementPreview(true);
        ringAdapter.CalculateTransformation(null);

        var world = ringAdapter.LocalWorld(null);
        Assert.Equal(8f, world.TranslationVector.X, precision: 3);
        Assert.Equal(6f, world.TranslationVector.Y, precision: 3);
        Assert.Equal(7f, world.TranslationVector.Z, precision: 3);
    }

    #endregion

    #region 3. AssetRenderer Host-Based Model Refresh

    [Fact]
    public void AssetRenderer_AddModelAdapter_RefreshesEvilHopRenderAdapterAndFallsBackToLegacy()
    {
        const uint modelId = 0x55550001u;

        var evilSimp = new SimpleObjectAsset
        {
            Id = new AssetId(BKDRHash.Calculate("RENDER_EVIL_SIMP")),
            Name = "RENDER_EVIL_SIMP",
            Scale = new System.Numerics.Vector3(1f, 1f, 1f)
        };
        evilSimp.Physical.ModelId = new AssetId(modelId);
        var evilHost = AssetHost.FromEvilHop(evilSimp, GameVersion.BFBB, Platform.GameCube);

        var legacyFallback = new LegacyRenderableStub("RENDER_LEGACY_FALLBACK");
        var legacyHost = AssetHost.FromLegacy(legacyFallback, Platform.GameCube);

        var renderContext = new RecordingRenderContext();
        var renderer = new AssetRenderer(
            renderContext,
            findWhoTargets: id => id == modelId ? [evilHost, legacyHost] : []);

        var evilAdapter = EvilHopEntityRenderAdapter.Create(evilHost, evilSimp, renderer);
        renderer.AddRenderAdapter(evilAdapter);

        renderer.AddModelAdapter(new StubModelResourceAdapter(modelId));

        Assert.Contains(evilAdapter, renderContext.RecalculatedAdapters);
        Assert.Contains(legacyFallback, renderContext.RecalculatedLegacyAssets);
    }

    #endregion

    #region 4. Referenced Transform Matrices (EvilHop + Legacy)

    [Fact]
    public void CollectReferencedTransformHosts_FindsEvilHopSdfxAndTeleportWhenMarkerMoves()
    {
        var marker = new MarkerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("MOVED_EVIL_MRKR")),
            Name = "MOVED_EVIL_MRKR",
            Position = new System.Numerics.Vector3(1f, 2f, 3f)
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        var sdfx = new SoundFXAsset
        {
            Id = new AssetId(BKDRHash.Calculate("DEPENDENT_EVIL_SDFX")),
            Name = "DEPENDENT_EVIL_SDFX",
            Positional = true,
            PlayFromEntity = true,
            AttachId = marker.Id
        };
        var sdfxHost = AssetHost.FromEvilHop(sdfx, GameVersion.BFBB, Platform.GameCube);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(BKDRHash.Calculate("DEPENDENT_EVIL_TP")),
            Name = "DEPENDENT_EVIL_TP",
            MarkerId = marker.Id
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        var dependentHosts = new List<AssetHost>();
        GizmoTransformMath.CollectReferencedTransformHosts(
            [markerHost, sdfxHost, teleportHost],
            new HashSet<uint> { markerHost.AssetID },
            new HashSet<uint> { markerHost.AssetID },
            dependentHosts);

        Assert.Contains(sdfxHost, dependentHosts);
        Assert.Contains(teleportHost, dependentHosts);
        Assert.DoesNotContain(markerHost, dependentHosts);
    }

    #endregion

    #region 5. ConnectMarkers & DeleteHosts with EvilHop Markers

    [Fact]
    public void ConnectMarkers_SelectsAndExtractsEndpoints_ForEvilHopAndMixedMarkerHosts()
    {
        var evilMarkerB = new MarkerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("MRKR_B")),
            Name = "MRKR_B",
            Position = new System.Numerics.Vector3(10f, 20f, 30f)
        };
        var evilHostB = AssetHost.FromEvilHop(evilMarkerB, GameVersion.BFBB, Platform.GameCube);

        var legacyMarkerA = new AssetMRKR("MRKR_A", new Vector3(1f, 2f, 3f));
        legacyMarkerA.SetGame(GameVersion.BFBB);
        var legacyHostA = AssetHost.FromLegacy(legacyMarkerA, Platform.GameCube);

        var nonMarker = AssetHost.FromEvilHop(
            new TimerAsset { Id = new AssetId(BKDRHash.Calculate("NOT_A_MARKER")), Name = "NOT_A_MARKER" },
            GameVersion.BFBB,
            Platform.GameCube);

        Assert.True(ConnectMarkers.TrySelectMarkerPair([evilHostB, nonMarker, legacyHostA], out var first, out var second));
        Assert.Same(legacyHostA, first);
        Assert.Same(evilHostB, second);

        Assert.True(ConnectMarkers.TryExtractMarkerEndpoints(first, second, out var startPos, out var endPos));
        Assert.Equal(new Vector3(1f, 2f, 3f), startPos);
        Assert.Equal(new Vector3(10f, 20f, 30f), endPos);

        Assert.False(ConnectMarkers.TrySelectMarkerPair([evilHostB], out _, out _));
    }

    [Fact]
    public void ArchiveEditorManager_DeleteHosts_RemovesEvilHopAndLegacyHostsFromOwningArchives()
    {
        var evilMarker = AssetHost.FromEvilHop(
            new MarkerAsset { Id = new AssetId(BKDRHash.Calculate("DEL_EVIL_MRKR")), Name = "DEL_EVIL_MRKR" },
            GameVersion.BFBB,
            Platform.GameCube);
        var legacyMarker = new AssetMRKR("DEL_LEGACY_MRKR", Vector3.Zero);
        legacyMarker.SetGame(GameVersion.BFBB);
        var legacyHost = AssetHost.FromLegacy(legacyMarker, Platform.GameCube);

        var archiveA = new FakeDeleteArchive(evilMarker.AssetID);
        var archiveB = new FakeDeleteArchive(legacyHost.AssetID);
        FakeDeleteArchive[] archives = [archiveA, archiveB];

        ArchiveEditorManager.DeleteHosts(
            [evilMarker, legacyHost],
            host => archives.FirstOrDefault(a => a.AssetIds.Contains(host.AssetID)),
            _ => null,
            (archive, ids) =>
            {
                foreach (var id in ids)
                {
                    if (archive.AssetIds.Remove(id))
                        archive.RemovedAssetIds.Add(id);
                }
            });

        Assert.Equal([evilMarker.AssetID], archiveA.RemovedAssetIds);
        Assert.Equal([legacyHost.AssetID], archiveB.RemovedAssetIds);
    }

    #endregion

    #region 6. ArchiveSoak Host Accounting

    [Fact]
    public void ArchiveSoak_CountsEvilHopBackedHostsAndTypesAccurately()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ip-soak-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string hipPath = Path.Combine(tempDir, "evilhop_soak.hip");

        try
        {
            var archive = CreateHeadlessArchive();

            archive.AddNewAssetHost(AssetHost.FromEvilHop(
                new TimerAsset { Id = new AssetId(BKDRHash.Calculate("SOAK_TIMR")), Name = "SOAK_TIMR", Seconds = 2.5f },
                GameVersion.BFBB,
                Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(
                new MarkerAsset { Id = new AssetId(BKDRHash.Calculate("SOAK_MRKR")), Name = "SOAK_MRKR" },
                GameVersion.BFBB,
                Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(
                new SimpleObjectAsset { Id = new AssetId(BKDRHash.Calculate("SOAK_SIMP")), Name = "SOAK_SIMP" },
                GameVersion.BFBB,
                Platform.GameCube), 0);

            archive.Save(hipPath);

            string report = ArchiveSoak.Run(
                progress: null,
                paths: [hipPath],
                selectGame: _ => GameVersion.BFBB,
                selectPlatform: () => Platform.GameCube,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Matches(@"Total assets\s+3\b", report);
            Assert.Contains(AssetTypeContainer.AssetTypeToString(AssetType.Timer), report);
            Assert.Contains(AssetTypeContainer.AssetTypeToString(AssetType.Marker), report);
            Assert.Contains(AssetTypeContainer.AssetTypeToString(AssetType.SimpleObject), report);
            Assert.Matches(@"Total asset errors\s+0\b", report);
            Assert.Contains("No asset errors.", report);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    #endregion
}
