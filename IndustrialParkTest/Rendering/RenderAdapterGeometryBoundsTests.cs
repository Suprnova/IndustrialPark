using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Rendering;
using Asset = IndustrialPark.Assets.Asset;
using Link = IndustrialPark.Assets.Link;

namespace IndustrialParkTest.Rendering;

[Collection("MovementPreviewTests")]
public class RenderAdapterGeometryBoundsTests
{
    private sealed class DictionaryArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, Asset> assets = new();
        private readonly Dictionary<uint, IndustrialPark.Archives.AssetHost> hosts = new();

        public void Add(Asset asset) => assets[asset.assetID] = asset;
        public void Add(IndustrialPark.Archives.AssetHost host) => hosts[host.AssetID] = host;

        public bool AssetExists(uint assetID) => hosts.ContainsKey(assetID) || assets.ContainsKey(assetID);

        public string GetAssetName(uint assetID) =>
            hosts.TryGetValue(assetID, out var host) ? host.AssetName :
            assets.TryGetValue(assetID, out var asset) ? asset.assetName : $"0x{assetID:X8}";

        public bool TryGetHost(uint assetID, out IndustrialPark.Archives.AssetHost host) =>
            hosts.TryGetValue(assetID, out host);

        public bool TryGetAsset(uint assetID, out Asset asset) => assets.TryGetValue(assetID, out asset);

        public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset
        {
            if (assets.TryGetValue(assetID, out var found) && found is T typed)
            {
                asset = typed;
                return true;
            }
            asset = null;
            return false;
        }

        public bool ContainsAssetInOpenArchives(uint assetID) => assets.ContainsKey(assetID);
    }

    private sealed class DummyRenderAdapter(uint id) : IAssetRenderAdapter
    {
        public uint AssetID => id;
        public object TargetAsset => null;
        public bool IsSelected => true;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public bool IsUIAsset => false;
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

    private sealed class RecordingOutlineBackend : SelectionOutlinePass.IOutlineBackend
    {
        public FillMode NormalFillMode { get; set; } = FillMode.Wireframe;
        public FillMode CurrentFillMode { get; private set; } = FillMode.Wireframe;
        public FillMode AppliedFillMode { get; private set; } = FillMode.Wireframe;
        public bool SelectionMaskMode { get; set; }
        public FillMode? FillModeDuringOutlineDraw { get; private set; }
        public FillMode? AppliedFillModeDuringOutlineDraw { get; private set; }
        public int DrawFullscreenOutlineCalls { get; private set; }
        public bool ThrowOnOutlineDraw { get; set; }
        public List<string> Events { get; } = new();

        public void SetSelectionMaskTarget() => Events.Add(nameof(SetSelectionMaskTarget));
        public void SetDefaultTargets() => Events.Add(nameof(SetDefaultTargets));

        public void SetFillModeSolid()
        {
            CurrentFillMode = FillMode.Solid;
            Events.Add(nameof(SetFillModeSolid));
        }

        public void SetFillModeDefault()
        {
            CurrentFillMode = NormalFillMode;
            Events.Add(nameof(SetFillModeDefault));
        }

        public void SetCullModeDefault() => Events.Add(nameof(SetCullModeDefault));
        public void SetCullModeNone() => Events.Add(nameof(SetCullModeNone));

        public void ApplyRasterState()
        {
            AppliedFillMode = CurrentFillMode;
            Events.Add($"{nameof(ApplyRasterState)}({AppliedFillMode})");
        }

        public void SetDefaultDepthState() => Events.Add(nameof(SetDefaultDepthState));
        public void SetDepthStateNone() => Events.Add(nameof(SetDepthStateNone));
        public void SetBlendStateAlphaBlend() => Events.Add(nameof(SetBlendStateAlphaBlend));
        public void UpdateAllStates() => Events.Add(nameof(UpdateAllStates));
        public void ClearOutlineShaderResource() => Events.Add(nameof(ClearOutlineShaderResource));

        public void DrawFullscreenOutline(int thickness)
        {
            DrawFullscreenOutlineCalls++;
            FillModeDuringOutlineDraw = CurrentFillMode;
            AppliedFillModeDuringOutlineDraw = AppliedFillMode;
            Events.Add($"{nameof(DrawFullscreenOutline)}({AppliedFillMode})");
            if (ThrowOnOutlineDraw)
                throw new InvalidOperationException("Simulated outline draw failure.");
        }
    }

    private static T CreateStub<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static SharpRenderer CreateHeadlessRenderer(AssetVisibilityState visibility = null, BoundingFrustum? frustum = null)
    {
        var renderer = CreateStub<SharpRenderer>();

        var widgetRenderer = new WidgetMeshRenderer();
        var cube = WidgetShapes.Box();
        widgetRenderer.CubeVertices = cube.Vertices;
        widgetRenderer.CubeTriangles = cube.Triangles;

        var pyramid = WidgetShapes.Pyramid();
        widgetRenderer.PyramidVertices = pyramid.Vertices;
        widgetRenderer.PyramidTriangles = pyramid.Triangles;

        SetField(renderer, "_widgetRenderer", widgetRenderer);
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.Visibility), visibility ?? new AssetVisibilityState());
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.SceneState), new SceneStateService());
        renderer.Assets = new AssetRenderer { PauseMatrixRecalculation = true };
        renderer.frustum = frustum ?? new BoundingFrustum(Matrix.OrthoLH(100f, 100f, -100f, 100f));
        return renderer;
    }

    private static void SetField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static void SetAutoPropertyBackingField(object target, string propertyName, object value) =>
        SetField(target, $"<{propertyName}>k__BackingField", value);

    private static Link CreateDrivenByLink(uint targetAssetId) =>
        new(GameVersion.BFBB)
        {
            EventSendBFBB = BFBBEvent.Drivenby,
            TargetAsset = targetAssetId
        };

    // 1. DTRK UV seam splitting tests

    [Fact]
    public void DtrkBuildGeometry_DuplicatesSharedVerticesWhenUVsDifferAcrossAllCorners()
    {
        System.Numerics.Vector3[] sourceVertices =
        [
            new(0f, 0f, 0f),
            new(1f, 0f, 0f),
            new(0f, 1f, 0f),
            new(1f, 1f, 0f),
        ];

        EvilHop.Assets.DashTrackAsset.Triangle[] sourceTriangles =
        [
            new EvilHop.Assets.DashTrackAsset.Triangle
            {
                VertexA = 0, VertexB = 1, VertexC = 2,
                U = new System.Numerics.Vector3(0.0f, 0.5f, 0.0f),
                V = new System.Numerics.Vector3(0.0f, 0.0f, 0.5f),
            },
            // Shares vertex 1 (different U), vertex 2 (different V), and vertex 0 (different U & V)
            new EvilHop.Assets.DashTrackAsset.Triangle
            {
                VertexA = 1, VertexB = 2, VertexC = 0,
                U = new System.Numerics.Vector3(1.0f, 0.0f, 0.25f),
                V = new System.Numerics.Vector3(0.0f, 1.0f, 0.75f),
            },
        ];

        var (vertices, triangles, bbox) = EvilHopDtrkRenderAdapter.BuildGeometry(sourceVertices, sourceTriangles);

        Assert.Equal(7, vertices.Count); // 4 original + 3 seam splits
        Assert.Equal(2, triangles.Count);

        // First triangle uses original indices 0, 1, 2
        Assert.Equal(0, triangles[0].MaterialIndex);
        Assert.Equal(0, triangles[0].Vertex1);
        Assert.Equal(1, triangles[0].Vertex2);
        Assert.Equal(2, triangles[0].Vertex3);

        // Second triangle uses duplicated indices 4, 5, 6 with updated UVs and matching positions
        Assert.Equal(0, triangles[1].MaterialIndex);
        Assert.Equal(4, triangles[1].Vertex1);
        Assert.Equal(5, triangles[1].Vertex2);
        Assert.Equal(6, triangles[1].Vertex3);

        Assert.Equal(new Vector2(1.0f, 0.0f), vertices[4].TextureCoordinate);
        Assert.Equal((Vector3)vertices[1].Position, (Vector3)vertices[4].Position);
        Assert.Equal(255, vertices[4].Color.A);

        Assert.Equal(new Vector2(0.0f, 1.0f), vertices[5].TextureCoordinate);
        Assert.Equal((Vector3)vertices[2].Position, (Vector3)vertices[5].Position);
        Assert.Equal(255, vertices[5].Color.A);

        Assert.Equal(new Vector2(0.25f, 0.75f), vertices[6].TextureCoordinate);
        Assert.Equal((Vector3)vertices[0].Position, (Vector3)vertices[6].Position);
        Assert.Equal(255, vertices[6].Color.A);

        Assert.Equal(new Vector3(0f, 0f, 0f), bbox.Minimum);
        Assert.Equal(new Vector3(1f, 1f, 0f), bbox.Maximum);
    }

    [Fact]
    public void DtrkBuildGeometry_ReusesSharedVerticesWhenUVsMatch()
    {
        System.Numerics.Vector3[] sourceVertices =
        [
            new(0f, 0f, 0f),
            new(1f, 0f, 0f),
            new(0f, 1f, 0f),
            new(1f, 1f, 0f),
        ];

        EvilHop.Assets.DashTrackAsset.Triangle[] sourceTriangles =
        [
            new EvilHop.Assets.DashTrackAsset.Triangle
            {
                VertexA = 0, VertexB = 1, VertexC = 2,
                U = new System.Numerics.Vector3(0f, 1f, 0f),
                V = new System.Numerics.Vector3(0f, 0f, 1f),
            },
            new EvilHop.Assets.DashTrackAsset.Triangle
            {
                VertexA = 1, VertexB = 3, VertexC = 2,
                U = new System.Numerics.Vector3(1f, 1f, 0f),
                V = new System.Numerics.Vector3(0f, 1f, 1f),
            },
        ];

        var (vertices, triangles, _) = EvilHopDtrkRenderAdapter.BuildGeometry(sourceVertices, sourceTriangles);

        Assert.Equal(4, vertices.Count);
        Assert.Equal(0, triangles[1].MaterialIndex);
        Assert.Equal(1, triangles[1].Vertex1);
        Assert.Equal(3, triangles[1].Vertex2);
        Assert.Equal(2, triangles[1].Vertex3);
    }

    // 2. Cyclic Drivenby chains in LocalWorld

    [Fact]
    public void LocalWorld_DirectSelfCycle_TerminatesSafelyAcrossEntityPlatSimpAndPickupAdapters()
    {
        bool previousPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;
            var context = new DictionaryArchiveContext();

            var entity = new EvilHop.Assets.SimpleObjectAsset
            {
                Id = new EvilHop.Common.AssetId(0x1001u),
                Name = "SELF_ENTITY",
                Position = new System.Numerics.Vector3(1f, 2f, 3f),
                Scale = System.Numerics.Vector3.One
            };
            entity.Links.Add(new EvilHop.Assets.Link { DestinationEvent = (short)BFBBEvent.Drivenby, DestinationAssetId = entity.Id });
            var entityHost = AssetHost.FromEvilHop(entity, GameVersion.BFBB, Platform.GameCube);
            context.Add(entityHost);

            var plat = new EvilHop.Assets.PlatformAsset
            {
                Id = new EvilHop.Common.AssetId(0x1002u),
                Name = "SELF_PLAT",
                Position = new System.Numerics.Vector3(4f, 5f, 6f),
                Scale = System.Numerics.Vector3.One
            };
            plat.Links.Add(new EvilHop.Assets.Link { DestinationEvent = (short)BFBBEvent.Drivenby, DestinationAssetId = plat.Id });
            var platHost = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);
            context.Add(platHost);

            var entityAdapter = EvilHopEntityRenderAdapter.Create(entityHost, entity, archiveContext: context);
            var platAdapter = EvilHopEntityRenderAdapter.Create(platHost, plat, archiveContext: context);

            entityAdapter.CalculateTransformation(null);
            platAdapter.CalculateTransformation(null);

            Assert.True(float.IsFinite(entityAdapter.LocalWorld().M41));
            Assert.True(float.IsFinite(platAdapter.LocalWorld().M41));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void LocalWorld_MultiNodeCycleAcrossEntityAndSimps_TerminatesSafely()
    {
        bool previousPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;
            var context = new DictionaryArchiveContext();

            var entity = new EvilHop.Assets.SimpleObjectAsset { Id = new EvilHop.Common.AssetId(0x2001u), Name = "CYCLE_ENTITY", Position = new System.Numerics.Vector3(1f, 0f, 0f), Scale = System.Numerics.Vector3.One };
            var simpA = new EvilHop.Assets.SimpleObjectAsset { Id = new EvilHop.Common.AssetId(0x2002u), Name = "CYCLE_SIMP_A", Position = new System.Numerics.Vector3(2f, 0f, 0f), Scale = System.Numerics.Vector3.One };
            var simpB = new EvilHop.Assets.SimpleObjectAsset { Id = new EvilHop.Common.AssetId(0x2003u), Name = "CYCLE_SIMP_B", Position = new System.Numerics.Vector3(3f, 0f, 0f), Scale = System.Numerics.Vector3.One };

            // Cycle: entity -> simpA -> simpB -> entity
            entity.Links.Add(new EvilHop.Assets.Link { DestinationEvent = (short)BFBBEvent.Drivenby, DestinationAssetId = simpA.Id });
            simpA.Links.Add(new EvilHop.Assets.Link { DestinationEvent = (short)BFBBEvent.Drivenby, DestinationAssetId = simpB.Id });
            simpB.Links.Add(new EvilHop.Assets.Link { DestinationEvent = (short)BFBBEvent.Drivenby, DestinationAssetId = entity.Id });

            var entityHost = AssetHost.FromEvilHop(entity, GameVersion.BFBB, Platform.GameCube);
            var simpAHost = AssetHost.FromEvilHop(simpA, GameVersion.BFBB, Platform.GameCube);
            var simpBHost = AssetHost.FromEvilHop(simpB, GameVersion.BFBB, Platform.GameCube);
            context.Add(entityHost);
            context.Add(simpAHost);
            context.Add(simpBHost);

            var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
            var entityAdapter = EvilHopEntityRenderAdapter.Create(entityHost, entity, assetRenderer, context);
            var simpAAdapter = EvilHopEntityRenderAdapter.Create(simpAHost, simpA, assetRenderer, context);
            var simpBAdapter = EvilHopEntityRenderAdapter.Create(simpBHost, simpB, assetRenderer, context);

            entityAdapter.CalculateTransformation(null);
            simpAAdapter.CalculateTransformation(null);
            simpBAdapter.CalculateTransformation(null);

            Matrix entityWorld = entityAdapter.LocalWorld();
            Matrix simpAWorld = simpAAdapter.LocalWorld();
            Matrix simpBWorld = simpBAdapter.LocalWorld();

            Assert.True(float.IsFinite(entityWorld.M41) && float.IsFinite(entityWorld.M42) && float.IsFinite(entityWorld.M43));
            Assert.True(float.IsFinite(simpAWorld.M41) && float.IsFinite(simpAWorld.M42) && float.IsFinite(simpAWorld.M43));
            Assert.True(float.IsFinite(simpBWorld.M41) && float.IsFinite(simpBWorld.M42) && float.IsFinite(simpBWorld.M43));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previousPreview;
        }
    }

    // 3. EntityRenderAdapterHelpers.TryResolveMovePointWithRadius backtracking

    [Fact]
    public void TryResolveMovePointWithRadius_BacktracksToLaterSiblingWhenFirstBranchMisses()
    {
        var context = new DictionaryArchiveContext();

        var root = new EvilHop.Assets.MovePointAsset
        {
            Id = new EvilHop.Common.AssetId(0x3001),
            Name = "MVPT_ROOT",
            Position = System.Numerics.Vector3.Zero,
            ZoneRadius = -1f
        };
        root.SiblingIds.Add(new EvilHop.Common.AssetId(0x3002));
        root.SiblingIds.Add(new EvilHop.Common.AssetId(0x3003));

        var deadEndBranch = new EvilHop.Assets.MovePointAsset
        {
            Id = new EvilHop.Common.AssetId(0x3002),
            Name = "MVPT_DEADEND",
            Position = new System.Numerics.Vector3(1f, 0f, 0f),
            ZoneRadius = -1f
        };
        deadEndBranch.SiblingIds.Add(new EvilHop.Common.AssetId(0x3004));

        var deadEndLeaf = new EvilHop.Assets.MovePointAsset
        {
            Id = new EvilHop.Common.AssetId(0x3004),
            Name = "MVPT_DEADEND_LEAF",
            Position = new System.Numerics.Vector3(2f, 0f, 0f),
            ZoneRadius = -1f
        };
        deadEndLeaf.SiblingIds.Add(new EvilHop.Common.AssetId(0x3001)); // back-edge cycle to root

        var matchingSibling = new EvilHop.Assets.MovePointAsset
        {
            Id = new EvilHop.Common.AssetId(0x3003),
            Name = "MVPT_MATCH",
            Position = new System.Numerics.Vector3(5f, 0f, 0f),
            ZoneRadius = 4.5f
        };

        context.Add(AssetHost.FromEvilHop(root, GameVersion.BFBB, Platform.GameCube));
        context.Add(AssetHost.FromEvilHop(deadEndBranch, GameVersion.BFBB, Platform.GameCube));
        context.Add(AssetHost.FromEvilHop(deadEndLeaf, GameVersion.BFBB, Platform.GameCube));
        context.Add(AssetHost.FromEvilHop(matchingSibling, GameVersion.BFBB, Platform.GameCube));

        bool found = EntityRenderAdapterHelpers.TryResolveMovePointWithRadius(
            context,
            root.Id.Value,
            out Vector3 position,
            out float zoneRadius);

        Assert.True(found);
        Assert.Equal(new Vector3(5f, 0f, 0f), position);
        Assert.Equal(4.5f, zoneRadius);
    }

    [Fact]
    public void TryResolveMovePointWithRadius_ReturnsNotFoundWhenNoBranchHasValidRadius()
    {
        var context = new DictionaryArchiveContext();

        var root = new EvilHop.Assets.MovePointAsset
        {
            Id = new EvilHop.Common.AssetId(0x3101),
            Name = "MVPT_A",
            Position = System.Numerics.Vector3.Zero,
            ZoneRadius = -1f
        };
        root.SiblingIds.Add(new EvilHop.Common.AssetId(0x3102));

        var child = new EvilHop.Assets.MovePointAsset
        {
            Id = new EvilHop.Common.AssetId(0x3102),
            Name = "MVPT_B",
            Position = System.Numerics.Vector3.Zero,
            ZoneRadius = -1f
        };
        child.SiblingIds.Add(new EvilHop.Common.AssetId(0x3101));

        context.Add(AssetHost.FromEvilHop(root, GameVersion.BFBB, Platform.GameCube));
        context.Add(AssetHost.FromEvilHop(child, GameVersion.BFBB, Platform.GameCube));

        bool found = EntityRenderAdapterHelpers.TryResolveMovePointWithRadius(
            context,
            root.Id.Value,
            out Vector3 position,
            out float zoneRadius);

        Assert.False(found);
        Assert.Equal(Vector3.Zero, position);
        Assert.Equal(0f, zoneRadius);
    }

    // 4. EvilHopInPickupDynaRenderAdapter.ShouldDraw visibility & selection combinations

    private static (AssetHost host, EvilHop.Assets.INPickupDynamicAsset pickup) CreateEvilHopInPickup(
        string name,
        Vector3 position,
        uint typeHash = 0,
        bool isSelected = false,
        bool isInvisible = false)
    {
        var pickup = new EvilHop.Assets.INPickupDynamicAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name,
        };
        pickup.Physical.Position = new System.Numerics.Vector3(position.X, position.Y, position.Z);
        pickup.Physical.TypeHash = typeHash;
        var host = AssetHost.FromEvilHop(pickup, GameVersion.Incredibles, Platform.GameCube);
        host.IsSelected = isSelected;
        host.IsInvisible = isInvisible;
        return (host, pickup);
    }

    [Theory]
    [InlineData(true, true, true, true)]    // selected overrides invisible & hidden
    [InlineData(true, false, true, true)]   // selected overrides hidden
    [InlineData(true, true, false, true)]   // selected overrides invisible
    [InlineData(false, true, false, false)] // invisible hides unselected
    [InlineData(false, false, true, false)] // Visibility.IsHidden hides unselected
    [InlineData(false, true, true, false)]  // both invisible & hidden hide unselected
    [InlineData(false, false, false, true)] // visible, not hidden, inside frustum -> draws
    public void EvilHopInPickup_ShouldDraw_HonorsSelectionInvisibilityAndVisibilityState(
        bool isSelected,
        bool isInvisible,
        bool isTypeHidden,
        bool expected)
    {
        var visibility = new AssetVisibilityState();
        visibility.SetHidden(DynamicKind.INPickup, isTypeHidden);

        var renderer = CreateHeadlessRenderer(visibility);
        var (host, pickup) = CreateEvilHopInPickup("IN_PICKUP", Vector3.Zero, isSelected: isSelected, isInvisible: isInvisible);

        var adapter = new EvilHopInPickupDynaRenderAdapter(host, pickup);
        adapter.CalculateTransformation(renderer);

        Assert.Equal(expected, adapter.ShouldDraw(renderer));
    }

    private sealed class StubModelResourceAdapter(uint assetId, RenderWareModelFile modelFile) : IModelResourceAdapter
    {
        public uint AssetID => assetId;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix => Matrix.Identity;
        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => modelFile;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => null;
    }

    private static RenderWareModelFile CreateQuadModelFile(float xMin, float xMax, float yMin, float yMax, float z)
    {
        var model = CreateStub<RenderWareModelFile>();
        var vertices = new List<Vector3>
        {
            new(xMin, yMin, z),
            new(xMax, yMin, z),
            new(xMax, yMax, z),
            new(xMin, yMax, z),
        };
        var triangles = new List<PickingTriangle>
        {
            new(0, 0, 1, 2),
            new(0, 0, 2, 3),
        };
        model.vertexListG = vertices;
        model.triangleList = triangles;
        model.atomicBounds =
        [
            RenderWareModelFile.ComputeAtomicBounds(vertices, 0, vertices.Count, 0, triangles.Count)
        ];
        return model;
    }

    private static void AssertBoundingBoxClose(BoundingBox expected, BoundingBox actual, int precision = 4)
    {
        Assert.Equal(expected.Minimum.X, actual.Minimum.X, precision);
        Assert.Equal(expected.Minimum.Y, actual.Minimum.Y, precision);
        Assert.Equal(expected.Minimum.Z, actual.Minimum.Z, precision);
        Assert.Equal(expected.Maximum.X, actual.Maximum.X, precision);
        Assert.Equal(expected.Maximum.Y, actual.Maximum.Y, precision);
        Assert.Equal(expected.Maximum.Z, actual.Maximum.Z, precision);
    }

    [Fact]
    public void EvilHopInPickup_PrimaryOnlyModel_UsesModelBoundsAndPickingWithoutCubeFallback()
    {
        const uint tpikHash = 0x7A010001u;
        const uint primaryModelId = 0x7A010002u;

        var renderer = CreateHeadlessRenderer();
        // Quad offset to X in [2, 4], Y in [-1, 1], Z = 0 (disjoint from the 0.5x cube at [-0.25, 0.25])
        var primaryModel = CreateQuadModelFile(2f, 4f, -1f, 1f, 0f);
        renderer.Assets.AddModelAdapter(new StubModelResourceAdapter(primaryModelId, primaryModel));

        var tpikSource = new object();
        renderer.SceneState.RegisterPickupTypeEntries(
            tpikSource,
            [new PickupTypeRenderEntry(tpikHash, primaryModelId, 0u, 0f, 0f, 0f)]);

        try
        {
            var (host, pickup) = CreateEvilHopInPickup("IN_PICKUP_PRIMARY", new Vector3(1f, 0f, 0f), typeHash: tpikHash);
            var adapter = new EvilHopInPickupDynaRenderAdapter(host, pickup);
            adapter.CalculateTransformation(renderer);

            AssertBoundingBoxClose(
                new BoundingBox(new Vector3(3f, -1f, 0f), new Vector3(5f, 1f, 0f)),
                adapter.GetBoundingBox());

            // Hit primary model at world (4, 0, 0) from Z = 10 -> distance 10
            var primaryHitRay = new Ray(new Vector3(4f, 0f, 10f), new Vector3(0f, 0f, -1f));
            float? hit = adapter.GetIntersectionPosition(renderer, primaryHitRay);
            Assert.NotNull(hit);
            Assert.Equal(10f, hit.Value, precision: 4);

            // Miss primary model while passing directly through the 0.5x cube center at world (1, 0, 0) -> must NOT fall back to cube
            var cubeCenterRay = new Ray(new Vector3(1f, 0f, 10f), new Vector3(0f, 0f, -1f));
            Assert.Null(adapter.GetIntersectionPosition(renderer, cubeCenterRay));

            // Invisible pickup cannot be picked
            host.IsInvisible = true;
            Assert.Null(adapter.GetIntersectionPosition(renderer, primaryHitRay));
        }
        finally
        {
            renderer.SceneState.UnregisterPickupTypeEntries(tpikSource);
        }
    }

    [Fact]
    public void EvilHopInPickup_PulseOnlyModel_UsesPulseBoundsAndPickingWithoutCubeFallback()
    {
        const uint tpikHash = 0x7A010011u;
        const uint unresolvedPrimaryId = 0x7A010012u;
        const uint pulseModelId = 0x7A010013u;

        var renderer = CreateHeadlessRenderer();
        var pulseModel = CreateQuadModelFile(-5f, -3f, -2f, 2f, 1f);
        renderer.Assets.AddModelAdapter(new StubModelResourceAdapter(pulseModelId, pulseModel));

        var tpikSource = new object();
        renderer.SceneState.RegisterPickupTypeEntries(
            tpikSource,
            [new PickupTypeRenderEntry(tpikHash, unresolvedPrimaryId, pulseModelId, 0f, 0f, 0f)]);

        try
        {
            var (host, pickup) = CreateEvilHopInPickup("IN_PICKUP_PULSE_ONLY", Vector3.Zero, typeHash: tpikHash);
            var adapter = new EvilHopInPickupDynaRenderAdapter(host, pickup);
            adapter.CalculateTransformation(renderer);

            AssertBoundingBoxClose(
                new BoundingBox(new Vector3(-5f, -2f, 1f), new Vector3(-3f, 2f, 1f)),
                adapter.GetBoundingBox());

            // Hit pulse model at (-4, 0, 1) from Z = 10 -> distance 9
            var pulseHitRay = new Ray(new Vector3(-4f, 0f, 10f), new Vector3(0f, 0f, -1f));
            float? hit = adapter.GetIntersectionPosition(renderer, pulseHitRay);
            Assert.NotNull(hit);
            Assert.Equal(9f, hit.Value, precision: 4);

            // Miss pulse model (passing through 0.5x cube center at origin) -> must NOT fall back to cube
            var cubeCenterRay = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));
            Assert.Null(adapter.GetIntersectionPosition(renderer, cubeCenterRay));
        }
        finally
        {
            renderer.SceneState.UnregisterPickupTypeEntries(tpikSource);
        }
    }

    [Fact]
    public void EvilHopInPickup_DualModels_MergesBoundsAndReturnsClosestIntersection()
    {
        const uint tpikHash = 0x7A010021u;
        const uint primaryModelId = 0x7A010022u;
        const uint pulseModelId = 0x7A010023u;

        var renderer = CreateHeadlessRenderer();
        // Primary quad: X in [-1, 1], Y in [-1, 1], Z = 0
        var primaryModel = CreateQuadModelFile(-1f, 1f, -1f, 1f, 0f);
        // Pulse quad: wider X in [-1, 4], Y in [-2, 2], Z = 3 (closer to +Z camera)
        var pulseModel = CreateQuadModelFile(-1f, 4f, -2f, 2f, 3f);

        renderer.Assets.AddModelAdapter(new StubModelResourceAdapter(primaryModelId, primaryModel));
        renderer.Assets.AddModelAdapter(new StubModelResourceAdapter(pulseModelId, pulseModel));

        var tpikSource = new object();
        renderer.SceneState.RegisterPickupTypeEntries(
            tpikSource,
            [new PickupTypeRenderEntry(tpikHash, primaryModelId, pulseModelId, 0f, 0f, 0f)]);

        try
        {
            var (host, pickup) = CreateEvilHopInPickup("IN_PICKUP_DUAL", Vector3.Zero, typeHash: tpikHash);
            var adapter = new EvilHopInPickupDynaRenderAdapter(host, pickup);
            adapter.CalculateTransformation(renderer);

            // Merged bounds must expand to include PulseModel
            AssertBoundingBoxClose(
                new BoundingBox(new Vector3(-1f, -2f, 0f), new Vector3(4f, 2f, 3f)),
                adapter.GetBoundingBox());

            // Ray hitting only PulseModel at X = 3 -> distance from Z = 10 to Z = 3 is 7
            var pulseOnlyRay = new Ray(new Vector3(3f, 0f, 10f), new Vector3(0f, 0f, -1f));
            float? pulseOnlyHit = adapter.GetIntersectionPosition(renderer, pulseOnlyRay);
            Assert.NotNull(pulseOnlyHit);
            Assert.Equal(7f, pulseOnlyHit.Value, precision: 4);

            // Ray from +Z hitting both models at (0, 0): PulseModel (Z=3, dist=7) is closer than Primary (Z=0, dist=10)
            var bothFromPosZ = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));
            float? closerPulseHit = adapter.GetIntersectionPosition(renderer, bothFromPosZ);
            Assert.NotNull(closerPulseHit);
            Assert.Equal(7f, closerPulseHit.Value, precision: 4);

            // Ray from -Z hitting both models at (0, 0): Primary (Z=0, dist=10) is closer than PulseModel (Z=3, dist=13)
            var bothFromNegZ = new Ray(new Vector3(0f, 0f, -10f), new Vector3(0f, 0f, 1f));
            float? closerPrimaryHit = adapter.GetIntersectionPosition(renderer, bothFromNegZ);
            Assert.NotNull(closerPrimaryHit);
            Assert.Equal(10f, closerPrimaryHit.Value, precision: 4);

            // Ray inside merged bounds? Outside both quads -> null
            var missRay = new Ray(new Vector3(10f, 0f, 10f), new Vector3(0f, 0f, -1f));
            Assert.Null(adapter.GetIntersectionPosition(renderer, missRay));
        }
        finally
        {
            renderer.SceneState.UnregisterPickupTypeEntries(tpikSource);
        }
    }

    [Fact]
    public void EvilHopInPickup_NeitherModelResolves_FallsBackToHalfScaleCubeForBoundsAndPicking()
    {
        const uint tpikHash = 0x7A010031u;

        var renderer = CreateHeadlessRenderer();
        var tpikSource = new object();
        renderer.SceneState.RegisterPickupTypeEntries(
            tpikSource,
            [new PickupTypeRenderEntry(tpikHash, 0x7A010032u, 0x7A010033u, 0f, 0f, 0f)]);

        try
        {
            var (host, pickup) = CreateEvilHopInPickup("IN_PICKUP_FALLBACK", Vector3.Zero, typeHash: tpikHash);
            var adapter = new EvilHopInPickupDynaRenderAdapter(host, pickup);
            adapter.CalculateTransformation(renderer);

            // 0.5x unit cube spans [-0.25, 0.25]^3
            AssertBoundingBoxClose(
                new BoundingBox(new Vector3(-0.25f, -0.25f, -0.25f), new Vector3(0.25f, 0.25f, 0.25f)),
                adapter.GetBoundingBox());

            // Ray along -Z from (0, 0, 5) hits front face at Z = 0.25 -> distance 4.75
            var hitRay = new Ray(new Vector3(0f, 0f, 5f), new Vector3(0f, 0f, -1f));
            float? hit = adapter.GetIntersectionPosition(renderer, hitRay);
            Assert.NotNull(hit);
            Assert.Equal(4.75f, hit.Value, precision: 4);

            // Ray outside 0.5x cube (at X = 0.4, inside a 1.0x cube) misses
            var missRay = new Ray(new Vector3(0.4f, 0f, 5f), new Vector3(0f, 0f, -1f));
            Assert.Null(adapter.GetIntersectionPosition(renderer, missRay));
        }
        finally
        {
            renderer.SceneState.UnregisterPickupTypeEntries(tpikSource);
        }
    }

    [Fact]
    public void EvilHopInPickup_ResolvedModelWithEmptyOrNullVertices_DoesNotPolluteBoundsOrFallBackToCube()
    {
        const uint tpikHash = 0x7A010041u;
        const uint emptyPrimaryId = 0x7A010042u;
        const uint pulseModelId = 0x7A010043u;

        var renderer = CreateHeadlessRenderer();
        var emptyModel = CreateStub<RenderWareModelFile>();
        emptyModel.vertexListG = [];
        var pulseModel = CreateQuadModelFile(5f, 7f, 5f, 7f, 2f);

        renderer.Assets.AddModelAdapter(new StubModelResourceAdapter(emptyPrimaryId, emptyModel));
        renderer.Assets.AddModelAdapter(new StubModelResourceAdapter(pulseModelId, pulseModel));

        var tpikSource = new object();
        renderer.SceneState.RegisterPickupTypeEntries(
            tpikSource,
            [new PickupTypeRenderEntry(tpikHash, emptyPrimaryId, pulseModelId, 0f, 0f, 0f)]);

        try
        {
            var (host, pickup) = CreateEvilHopInPickup("IN_PICKUP_EMPTY_VERT", Vector3.Zero, typeHash: tpikHash);
            var adapter = new EvilHopInPickupDynaRenderAdapter(host, pickup);
            adapter.CalculateTransformation(renderer);

            // Bounds must equal pulseModel alone, NOT merged with (0,0,0)
            AssertBoundingBoxClose(
                new BoundingBox(new Vector3(5f, 5f, 2f), new Vector3(7f, 7f, 2f)),
                adapter.GetBoundingBox());

            // When only the empty-vertex model resolves, do not fall back to the 0.5x cube
            renderer.SceneState.RegisterPickupTypeEntries(
                tpikSource,
                [new PickupTypeRenderEntry(tpikHash, emptyPrimaryId, 0u, 0f, 0f, 0f)]);
            adapter.CalculateTransformation(renderer);
            AssertBoundingBoxClose(new BoundingBox(), adapter.GetBoundingBox());
            var cubeCenterRay = new Ray(new Vector3(0f, 0f, 5f), new Vector3(0f, 0f, -1f));
            Assert.Null(adapter.GetIntersectionPosition(renderer, cubeCenterRay));
        }
        finally
        {
            renderer.SceneState.UnregisterPickupTypeEntries(tpikSource);
        }
    }

    [Fact]
    public void EvilHopInPickup_ShouldDraw_LodUsesMaxDistanceAcrossResolvedModelsAndGuardsZeroOrUnresolvedPulse()
    {
        const uint tpikHash = 0x7A010051u;
        const uint primaryModelId = 0x7A010052u;
        const uint pulseModelId = 0x7A010053u;
        const uint unresolvedPulseId = 0x7A010054u;

        var renderer = CreateHeadlessRenderer(frustum: new BoundingFrustum(Matrix.OrthoLH(2000f, 2000f, -2000f, 2000f)));
        renderer.Camera = new SharpCamera();
        renderer.SceneState.RenderBasedOnLodt = true;

        var primaryModel = CreateQuadModelFile(-1f, 1f, -1f, 1f, 0f);
        var pulseModel = CreateQuadModelFile(-1f, 1f, -1f, 1f, 0f);
        renderer.Assets.AddModelAdapter(new StubModelResourceAdapter(primaryModelId, primaryModel));
        renderer.Assets.AddModelAdapter(new StubModelResourceAdapter(pulseModelId, pulseModel));

        renderer.SceneState.SetLodMaxDistance(primaryModelId, 50f);
        renderer.SceneState.SetLodMaxDistance(pulseModelId, 120f);

        var (host, pickup) = CreateEvilHopInPickup("IN_PICKUP_LOD", Vector3.Zero, typeHash: tpikHash);
        var adapter = new EvilHopInPickupDynaRenderAdapter(host, pickup);

        var tpikSource = new object();
        try
        {
            // 1. Primary resolved (50f), PulseModel == 0 -> must NOT inflate to DefaultLODTDistance (500f)
            renderer.SceneState.RegisterPickupTypeEntries(
                tpikSource,
                [new PickupTypeRenderEntry(tpikHash, primaryModelId, 0u, 0f, 0f, 0f)]);
            adapter.CalculateTransformation(renderer);

            renderer.Camera.SetPosition(new Vector3(0f, 0f, 40f));
            Assert.True(adapter.ShouldDraw(renderer));
            renderer.Camera.SetPosition(new Vector3(0f, 0f, 60f));
            Assert.False(adapter.ShouldDraw(renderer));

            // 2. Primary resolved (50f), PulseModel non-zero but unresolved -> must NOT inflate to DefaultLODTDistance
            renderer.SceneState.RegisterPickupTypeEntries(
                tpikSource,
                [new PickupTypeRenderEntry(tpikHash, primaryModelId, unresolvedPulseId, 0f, 0f, 0f)]);
            adapter.CalculateTransformation(renderer);

            renderer.Camera.SetPosition(new Vector3(0f, 0f, 60f));
            Assert.False(adapter.ShouldDraw(renderer));

            // 3. Both resolved (primary=50f, pulse=120f) -> max is 120f
            renderer.SceneState.RegisterPickupTypeEntries(
                tpikSource,
                [new PickupTypeRenderEntry(tpikHash, primaryModelId, pulseModelId, 0f, 0f, 0f)]);
            adapter.CalculateTransformation(renderer);

            renderer.Camera.SetPosition(new Vector3(0f, 0f, 100f));
            Assert.True(adapter.ShouldDraw(renderer));
            renderer.Camera.SetPosition(new Vector3(0f, 0f, 130f));
            Assert.False(adapter.ShouldDraw(renderer));

            // 4. Primary unresolved, Pulse resolved (120f) -> uses pulse distance (120f)
            renderer.SceneState.RegisterPickupTypeEntries(
                tpikSource,
                [new PickupTypeRenderEntry(tpikHash, unresolvedPulseId, pulseModelId, 0f, 0f, 0f)]);
            adapter.CalculateTransformation(renderer);

            renderer.Camera.SetPosition(new Vector3(0f, 0f, 110f));
            Assert.True(adapter.ShouldDraw(renderer));
            renderer.Camera.SetPosition(new Vector3(0f, 0f, 130f));
            Assert.False(adapter.ShouldDraw(renderer));

            // 5. Neither resolved -> falls back to DefaultLODTDistance
            renderer.SceneState.RegisterPickupTypeEntries(
                tpikSource,
                [new PickupTypeRenderEntry(tpikHash, unresolvedPulseId, 0u, 0f, 0f, 0f)]);
            adapter.CalculateTransformation(renderer);

            renderer.Camera.SetPosition(new Vector3(0f, 0f, SharpRenderer.DefaultLODTDistance - 10f));
            Assert.True(adapter.ShouldDraw(renderer));
            renderer.Camera.SetPosition(new Vector3(0f, 0f, SharpRenderer.DefaultLODTDistance + 10f));
            Assert.False(adapter.ShouldDraw(renderer));
        }
        finally
        {
            renderer.SceneState.UnregisterPickupTypeEntries(tpikSource);
        }
    }

    // 5. EvilHopPointer & EvilHopSpringBoard shape parity + WidgetMeshRenderer selection-color precedence

    [Fact]
    public void EvilHopPointerAndSpringBoard_UsePyramidGeometryForPickingAndBoundsParity()
    {
        var renderer = CreateHeadlessRenderer();

        var pointer = new EvilHop.Assets.PointerDynamicAsset
        {
            Id = new AssetId(BKDRHash.Calculate("TEST_POINTER")),
            Name = "TEST_POINTER",
            Position = System.Numerics.Vector3.Zero,
        };
        var pointerHost = AssetHost.FromEvilHop(pointer, GameVersion.BFBB, Platform.GameCube);
        var pointerAdapter = new EvilHopPointerDynaRenderAdapter(pointerHost, pointer);
        pointerAdapter.CalculateTransformation(renderer);

        // Pyramid base is at Z=-0.5 and apex is at (0, 0, +0.5).
        // A ray along +X at (Y=0.4, Z=0.4) hits a unit cube (X in [-0.5, 0.5]) but misses the pyramid (width 0.1 at Z=0.4).
        var cubeOnlyCornerRay = new Ray(new Vector3(-5f, 0.4f, 0.4f), Vector3.UnitX);
        // A ray along +X through (Y=0, Z=0) hits the pyramid side at X=-0.25 (distance 4.75), vs cube at X=-0.5 (distance 4.5).
        var centerRay = new Ray(new Vector3(-5f, 0f, 0f), Vector3.UnitX);

        Assert.Null(pointerAdapter.GetIntersectionPosition(renderer, cubeOnlyCornerRay));
        float? pointerHit = pointerAdapter.GetIntersectionPosition(renderer, centerRay);
        Assert.NotNull(pointerHit);
        Assert.Equal(4.75f, pointerHit.Value, precision: 4);

        var springBoardHost = CreateStub<AssetHost>();
        var springBoardAdapter = new EvilHopModelFallbackDynaRenderAdapter(
            springBoardHost,
            () => 0u,
            () => Vector3.Zero,
            () => (0f, 0f, 0f),
            usePyramidFallback: true);
        springBoardAdapter.CalculateTransformation(renderer);

        Assert.Null(springBoardAdapter.GetIntersectionPosition(renderer, cubeOnlyCornerRay));
        // SpringBoard draws its fallback pyramid at 0.5f scale, so the pyramid side at (Y=0, Z=0) is at X=-0.125 (distance 4.875).
        float? springBoardHit = springBoardAdapter.GetIntersectionPosition(renderer, centerRay);
        Assert.NotNull(springBoardHit);
        Assert.Equal(4.875f, springBoardHit.Value, precision: 4);
    }

    [Fact]
    public void WidgetMeshRenderer_ResolveWidgetColor_GivesSelectedColorPrecedenceOverCustomColor()
    {
        var selectedColor = new Vector4(1f, 0f, 0f, 1f);
        var normalColor = new Vector4(0f, 0f, 1f, 1f);
        var customColor = new Vector4(0f, 1f, 0f, 1f);
        const float alpha = 0.6f;

        // Selected + custom color -> selectedColor wins (with alpha - 0.1)
        var selectedWithCustom = WidgetMeshRenderer.ResolveWidgetColor(selectedColor, normalColor, alpha, isSelected: true, color: customColor);
        Assert.Equal(selectedColor.X, selectedWithCustom.X);
        Assert.Equal(selectedColor.Y, selectedWithCustom.Y);
        Assert.Equal(selectedColor.Z, selectedWithCustom.Z);
        Assert.Equal(alpha - 0.1f, selectedWithCustom.W, precision: 5);

        // Selected + null color -> selectedColor wins
        var selectedNoCustom = WidgetMeshRenderer.ResolveWidgetColor(selectedColor, normalColor, alpha, isSelected: true, color: null);
        Assert.Equal(selectedWithCustom, selectedNoCustom);

        // Unselected + custom color -> customColor used
        var unselectedWithCustom = WidgetMeshRenderer.ResolveWidgetColor(selectedColor, normalColor, alpha, isSelected: false, color: customColor);
        Assert.Equal(customColor.X, unselectedWithCustom.X);
        Assert.Equal(customColor.Y, unselectedWithCustom.Y);
        Assert.Equal(customColor.Z, unselectedWithCustom.Z);
        Assert.Equal(alpha, unselectedWithCustom.W, precision: 5);

        // Unselected + null color -> normalColor used
        var unselectedNoCustom = WidgetMeshRenderer.ResolveWidgetColor(selectedColor, normalColor, alpha, isSelected: false, color: null);
        Assert.Equal(normalColor.X, unselectedNoCustom.X);
        Assert.Equal(normalColor.Y, unselectedNoCustom.Y);
        Assert.Equal(normalColor.Z, unselectedNoCustom.Z);
        Assert.Equal(alpha, unselectedNoCustom.W, precision: 5);
    }

    // 6. SelectionOutlinePass fill mode switching

    [Fact]
    public void SelectionOutlinePass_UsesSolidFillForFullscreenOutlineAndRestoresDefaultInFinally()
    {
        var pass = new SelectionOutlinePass { SelectionOutlineThickness = 3 };
        var backend = new RecordingOutlineBackend { NormalFillMode = FillMode.Wireframe };
        var assets = new IAssetRenderAdapter[] { new DummyRenderAdapter(1) };
        bool sawMaskFlagDuringAssetDraw = false;

        pass.Draw(backend, assets, _ => sawMaskFlagDuringAssetDraw = pass.IsDrawingSelectionMask);

        Assert.True(sawMaskFlagDuringAssetDraw);
        Assert.False(pass.IsDrawingSelectionMask);
        Assert.False(backend.SelectionMaskMode);
        Assert.Equal(1, backend.DrawFullscreenOutlineCalls);
        Assert.Equal(FillMode.Solid, backend.FillModeDuringOutlineDraw);
        Assert.Equal(FillMode.Solid, backend.AppliedFillModeDuringOutlineDraw);
        Assert.Equal(FillMode.Wireframe, backend.CurrentFillMode);
        Assert.Equal(FillMode.Wireframe, backend.AppliedFillMode);
    }

    [Fact]
    public void SelectionOutlinePass_RestoresDefaultFillModeInFinallyWhenOutlineDrawThrows()
    {
        var pass = new SelectionOutlinePass();
        var backend = new RecordingOutlineBackend
        {
            NormalFillMode = FillMode.Wireframe,
            ThrowOnOutlineDraw = true
        };
        var assets = new IAssetRenderAdapter[] { new DummyRenderAdapter(1) };

        Assert.Throws<InvalidOperationException>((Action)(() => pass.Draw(backend, assets, _ => { })));

        Assert.False(pass.IsDrawingSelectionMask);
        Assert.False(backend.SelectionMaskMode);
        Assert.Equal(FillMode.Solid, backend.FillModeDuringOutlineDraw);
        Assert.Equal(FillMode.Wireframe, backend.CurrentFillMode);
        Assert.Equal(FillMode.Wireframe, backend.AppliedFillMode);
    }

    // 7. Malformed RenderWare inputs & atomicFlags guards

    [Fact]
    public void RenderWareModelFile_ShouldSkipInvisibleAtomic_GuardsNullAndShortAtomicFlags()
    {
        bool previousDontDrawInvisible = RenderWareModelFile.dontDrawInvisible;
        try
        {
            RenderWareModelFile.dontDrawInvisible = true;

            Assert.False(RenderWareModelFile.ShouldSkipInvisibleAtomic(null, 0));
            Assert.False(RenderWareModelFile.ShouldSkipInvisibleAtomic(Array.Empty<bool>(), 0));
            Assert.False(RenderWareModelFile.ShouldSkipInvisibleAtomic([true], -1));
            Assert.False(RenderWareModelFile.ShouldSkipInvisibleAtomic([true], 1));
            Assert.True(RenderWareModelFile.ShouldSkipInvisibleAtomic([true, false], 0));
            Assert.False(RenderWareModelFile.ShouldSkipInvisibleAtomic([true, false], 1));

            RenderWareModelFile.dontDrawInvisible = false;
            Assert.False(RenderWareModelFile.ShouldSkipInvisibleAtomic([true], 0));
        }
        finally
        {
            RenderWareModelFile.dontDrawInvisible = previousDontDrawInvisible;
        }
    }

    [Fact]
    public void RenderWareGeometryBuilder_InvalidPlaneSectorChildren_ThrowsDescriptiveInvalidDataException()
    {
        var materialList = CreateStub<MaterialList_0008>();
        materialList.materialList = Array.Empty<Material_0007>();
        var planeSector = CreateStub<PlaneSector_000A>();
        planeSector.leftSection = null;
        planeSector.rightSection = null;

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = materialList,
            firstWorldChunk = planeSector
        };

        var ex = Assert.Throws<InvalidDataException>((Action)(() => _ = new RenderWareModelFile(null, [world])));
        Assert.Contains("left child", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RenderWareGeometryBuilder_MissingNativeDataSection_ThrowsDescriptiveInvalidDataException()
    {
        var materialList = CreateStub<MaterialList_0008>();
        materialList.materialList = Array.Empty<Material_0007>();

        var geometry = CreateStub<Geometry_000F>();
        geometry.geometryStruct = new GeometryStruct_0001 { geometryFlags = GeometryFlags.rpGEOMETRYNATIVE };
        geometry.materialList = materialList;
        geometry.geometryExtension = new Extension_0003 { extensionSectionList = Array.Empty<RWSection>() };

        var frameListStruct = CreateStub<FrameListStruct_0001>();
        frameListStruct.frames = Array.Empty<Frame>();
        var frameList = CreateStub<FrameList_000E>();
        SetAutoPropertyBackingField(frameList, nameof(FrameList_000E.frameListStruct), frameListStruct);

        var geometryList = CreateStub<GeometryList_001A>();
        geometryList.geometryList = [geometry];

        var atomicStruct = CreateStub<AtomicStruct_0001>();
        atomicStruct.frameIndex = 0;

        var clump = CreateStub<Clump_0010>();
        clump.frameList = frameList;
        clump.geometryList = geometryList;
        clump.atomicList = [new Atomic_0014 { atomicStruct = atomicStruct }];

        var ex = Assert.Throws<InvalidDataException>((Action)(() => _ = new RenderWareModelFile(null, [clump])));
        Assert.Contains("native data", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RenderWareGeometryBuilder_MaterialStreamValidation_ThrowsDescriptiveInvalidDataException()
    {
        var exNull = Assert.Throws<InvalidDataException>((Action)(() =>
            RenderWareGeometryBuilder.GetMaterialAt(null, 0, "PS2 native data")));
        Assert.Contains("PS2 native data", exNull.Message);

        var exEmpty = Assert.Throws<InvalidDataException>((Action)(() =>
            RenderWareGeometryBuilder.GetMaterialAt(new List<Material_0007>(), 0, "PS2 native data")));
        Assert.Contains("empty", exEmpty.Message, StringComparison.OrdinalIgnoreCase);

        var singleMaterial = new List<Material_0007> { CreateStub<Material_0007>() };
        var exNeg = Assert.Throws<InvalidDataException>((Action)(() =>
            RenderWareGeometryBuilder.GetMaterialAt(singleMaterial, -1, "GameCube native data")));
        Assert.Contains("-1", exNeg.Message);

        var exOob = Assert.Throws<InvalidDataException>((Action)(() =>
            RenderWareGeometryBuilder.GetMaterialAt(singleMaterial, 3, "GameCube native data")));
        Assert.Contains("3", exOob.Message);

        Assert.Same(singleMaterial[0], RenderWareGeometryBuilder.GetMaterialAt(singleMaterial, 0, "GameCube native data"));

        using var model = new RenderWareModelFile(null, Array.Empty<RWSection>());
        var ps2Ex = Assert.Throws<InvalidDataException>((Action)(() =>
            model.AddPS2NativeData(null, new Extension_0003(), new List<Material_0007>(), Matrix.Identity, CreateStub<NativeDataPS2>(), CreateStub<Geometry_000F>())));
        Assert.Contains("PS2 native data", ps2Ex.Message);
    }

    private static NativeDataPS2 CreatePs2FlaggedNativeData(
        List<Vertex4> vertices,
        List<Vertex2> texCoords = null,
        List<RenderWareFile.Color> colors = null,
        List<Vertex3> normals = null)
    {
        var nativePs2 = CreateStub<NativeDataPS2>();
        var clusters = new List<Cluster>();
        if (vertices != null)
        {
            clusters.Add(new Cluster
            {
                VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 }
            }.CreateDataCluster(vertices));
        }
        if (texCoords != null)
        {
            clusters.Add(new Cluster
            {
                VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V2_32 }
            }.CreateDataCluster(texCoords));
        }
        if (colors != null)
        {
            clusters.Add(new Cluster
            {
                VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_8 }
            }.CreateDataCluster(colors));
        }
        if (normals != null)
        {
            clusters.Add(new Cluster
            {
                VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V3_8 }
            }.CreateDataCluster(normals));
        }

        nativePs2.Batches = [new Batch { Clusters = clusters }];
        return nativePs2;
    }

    private static NativeDataPS2 CreatePs2UnflaggedNativeData(
        List<Vertex3> vertices,
        List<Vertex2> texCoords,
        List<RenderWareFile.Color> colors)
    {
        var nativePs2 = CreateStub<NativeDataPS2>();
        nativePs2.Batches =
        [
            new Batch
            {
                Clusters =
                [
                    new Cluster
                    {
                        VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V3_32 }
                    }.CreateDataCluster(vertices),
                    new Cluster
                    {
                        VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V2_32 }
                    }.CreateDataCluster(texCoords),
                    new Cluster
                    {
                        VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_8 }
                    }.CreateDataCluster(colors),
                ]
            }
        ];
        return nativePs2;
    }

    [Fact]
    public void RenderWareNativeDataDecoder_DecodePS2NativeGeometry_EmptyStream_ProducesNoGeometryAndPreservesOffset()
    {
        var emptyPs2 = CreateStub<NativeDataPS2>();
        emptyPs2.Batches = [];

        var vertexListG = new List<Vector3>();
        var triangleList = new List<PickingTriangle>();
        int triangleListOffset = 7;

        var decoded = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(
            emptyPs2,
            Matrix.Identity,
            vertexListG,
            triangleList,
            ref triangleListOffset);

        Assert.Empty(decoded);
        Assert.Empty(vertexListG);
        Assert.Empty(triangleList);
        Assert.Equal(7, triangleListOffset);
    }

    [Fact]
    public void RenderWareNativeDataDecoder_DecodePS2NativeGeometry_StripRestartsSyncVerticesFilterDegeneratesAndAlternateWinding()
    {
        // Strip 1: quad at z = 0 (4 vertices -> 2 triangles with alternating winding)
        // Strip 2: separate triangle at z = 5 with consecutive 0x8000 ADC restart flags on its first two vertices
        var vec4Vertices = new List<Vertex4>
        {
            new(-1f, -1f, 0f, 0),
            new( 1f, -1f, 0f, 0),
            new(-1f,  1f, 0f, 0),
            new( 1f,  1f, 0f, 0),
            new(-1f, -1f, 5f, 0x8000),
            new( 1f, -1f, 5f, 0x8000),
            new( 0f,  1f, 5f, 0),
        };
        var texCoords = new List<Vertex2>
        {
            new(0f, 0f), new(1f, 0f), new(0f, 1f), new(1f, 1f),
            new(0f, 0f), new(1f, 0f), new(0.5f, 1f),
        };

        NativeDataPS2 nativePs2 = CreatePs2FlaggedNativeData(vec4Vertices, texCoords);
        var vertexListG = new List<Vector3>();
        var triangleList = new List<PickingTriangle>();
        int triangleListOffset = 0;

        var decoded = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(
            nativePs2,
            Matrix.Identity,
            vertexListG,
            triangleList,
            ref triangleListOffset);

        // 4 vertices (even strip 1) + 2 parity-preserving bridge vertices + 3 vertices (strip 2) = 9 vertices
        Assert.Equal(9, decoded.Count);
        Assert.Equal(decoded.Count, vertexListG.Count);
        Assert.Equal(9, triangleListOffset);

        // All degenerate bridge triangles from the strip restart are filtered out,
        // leaving 2 triangles from strip 1 + 1 triangle from strip 2 with even-start winding.
        Assert.Equal(3, triangleList.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), triangleList[0]); // localIndex 2 (even): (0, 1, 2)
        Assert.Equal(new PickingTriangle(0, 2, 1, 3), triangleList[1]); // localIndex 3 (odd):  (2, 1, 3)
        Assert.Equal(new PickingTriangle(0, 6, 7, 8), triangleList[2]); // localIndex 8 (even): (6, 7, 8)

        foreach (PickingTriangle t in triangleList)
        {
            Assert.InRange(t.Vertex1, 0, vertexListG.Count - 1);
            Assert.InRange(t.Vertex2, 0, vertexListG.Count - 1);
            Assert.InRange(t.Vertex3, 0, vertexListG.Count - 1);
            Assert.NotEqual(vertexListG[t.Vertex1], vertexListG[t.Vertex2]);
            Assert.NotEqual(vertexListG[t.Vertex2], vertexListG[t.Vertex3]);
            Assert.NotEqual(vertexListG[t.Vertex1], vertexListG[t.Vertex3]);
        }
    }

    [Fact]
    public void RenderWareNativeDataDecoder_DecodePS2NativeGeometry_FirstVertexAndConsecutive0x8000Flags_DoNotThrowAndStayAligned()
    {
        // Leading 0x8000 on vertex 0 and consecutive 0x8000 on vertex 1 start the first strip
        // cleanly without throwing or emitting extra leading vertices.
        var vec4Vertices = new List<Vertex4>
        {
            new(0f, 0f, 0f, 0x8000),
            new(2f, 0f, 0f, 0x8000),
            new(1f, 2f, 0f, 0),
        };
        var texCoords = new List<Vertex2> { new(0f, 0f), new(1f, 0f), new(0.5f, 1f) };

        NativeDataPS2 nativePs2 = CreatePs2FlaggedNativeData(vec4Vertices, texCoords);
        var vertexListG = new List<Vector3>();
        var triangleList = new List<PickingTriangle>();
        int triangleListOffset = 0;

        var decoded = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(
            nativePs2,
            Matrix.Identity,
            vertexListG,
            triangleList,
            ref triangleListOffset);

        // [V0, V1, V2]
        Assert.Equal(3, decoded.Count);
        Assert.Equal(3, vertexListG.Count);
        Assert.Equal(3, triangleListOffset);

        PickingTriangle tri = Assert.Single(triangleList);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), tri);
        Assert.Equal(new Vector3(0f, 0f, 0f), vertexListG[tri.Vertex1]);
        Assert.Equal(new Vector3(2f, 0f, 0f), vertexListG[tri.Vertex2]);
        Assert.Equal(new Vector3(1f, 2f, 0f), vertexListG[tri.Vertex3]);
    }

    [Fact]
    public void RenderWareNativeDataDecoder_DecodePS2NativeGeometry_UnflaggedVerticesAndMultiAtomicOffsets_StayAligned()
    {
        // Atomic 0: flagged PS2 data with a 0x8000 strip restart at z = 2
        NativeDataPS2 atomic0 = CreatePs2FlaggedNativeData(
            [
                new Vertex4(-1f, -1f, 2f, 0),
                new Vertex4( 1f, -1f, 2f, 0),
                new Vertex4( 0f,  1f, 2f, 0),
                new Vertex4( 4f, -1f, 2f, 0x8000),
                new Vertex4( 6f, -1f, 2f, 0x8000),
                new Vertex4( 5f,  1f, 2f, 0),
            ],
            [
                new Vertex2(0f, 0f), new Vertex2(1f, 0f), new Vertex2(0.5f, 1f),
                new Vertex2(0f, 0f), new Vertex2(1f, 0f), new Vertex2(0.5f, 1f),
            ]);

        // Atomic 1: unflagged PS2 data translated to z = -4
        NativeDataPS2 atomic1 = CreatePs2UnflaggedNativeData(
            [
                new Vertex3(-2f, -2f, 0f),
                new Vertex3( 2f, -2f, 0f),
                new Vertex3( 0f,  2f, 0f),
            ],
            [new Vertex2(0f, 0f), new Vertex2(1f, 0f), new Vertex2(0.5f, 1f)],
            [new RenderWareFile.Color(255, 255, 255, 255), new RenderWareFile.Color(255, 255, 255, 255), new RenderWareFile.Color(255, 255, 255, 255)]);

        var vertexListG = new List<Vector3>();
        var triangleList = new List<PickingTriangle>();
        var atomicBounds = new List<RenderWareModelFile.AtomicBounds>();
        int triangleListOffset = 0;

        int vStart0 = vertexListG.Count;
        int tStart0 = triangleList.Count;
        var decoded0 = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(atomic0, Matrix.Identity, vertexListG, triangleList, ref triangleListOffset);
        atomicBounds.Add(RenderWareModelFile.ComputeAtomicBounds(vertexListG, vStart0, vertexListG.Count - vStart0, tStart0, triangleList.Count - tStart0));

        int vStart1 = vertexListG.Count;
        int tStart1 = triangleList.Count;
        var decoded1 = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(atomic1, Matrix.Translation(0f, 0f, -4f), vertexListG, triangleList, ref triangleListOffset);
        atomicBounds.Add(RenderWareModelFile.ComputeAtomicBounds(vertexListG, vStart1, vertexListG.Count - vStart1, tStart1, triangleList.Count - tStart1));

        // Atomic 0: 3 (odd strip 1) + 3 (odd parity bridge) + 3 (strip 2) = 9 vertices
        Assert.Equal(9, decoded0.Count);
        Assert.Equal(3, decoded1.Count);
        Assert.Equal(12, vertexListG.Count);
        Assert.Equal(12, triangleListOffset);
        Assert.Equal(3, triangleList.Count);

        // Atomic 1's single triangle must index directly into [9, 10, 11]
        PickingTriangle atomic1Tri = triangleList[2];
        Assert.Equal(new PickingTriangle(0, 9, 10, 11), atomic1Tri);
        Assert.Equal(new Vector3(-2f, -2f, -4f), vertexListG[atomic1Tri.Vertex1]);
        Assert.Equal(new Vector3( 2f, -2f, -4f), vertexListG[atomic1Tri.Vertex2]);
        Assert.Equal(new Vector3( 0f,  2f, -4f), vertexListG[atomic1Tri.Vertex3]);

        // Ray aimed at atomic 0's second strip (x = 5, z = 2)
        float? hitAtomic0 = PickingMath.RaycastTransformedAtomics(
            new Ray(new Vector3(5f, 0f, 10f), new Vector3(0f, 0f, -1f)),
            Matrix.Identity,
            vertexListG,
            triangleList,
            atomicBounds);
        Assert.NotNull(hitAtomic0);
        Assert.Equal(8f, hitAtomic0.Value, precision: 3);

        // Ray aimed at atomic 1 (x = -1.5, y = -1.5, z = -4, missing atomic 0's strips)
        float? hitAtomic1 = PickingMath.RaycastTransformedAtomics(
            new Ray(new Vector3(-1.5f, -1.5f, 10f), new Vector3(0f, 0f, -1f)),
            Matrix.Identity,
            vertexListG,
            triangleList,
            atomicBounds);
        Assert.NotNull(hitAtomic1);
        Assert.Equal(14f, hitAtomic1.Value, precision: 3);
    }

    [Fact]
    public void RenderWarePs2NativeDecoder_HeadlessVsGpuParity_FlaggedRestartsUnflaggedMismatchedAndMultiAtomic()
    {
        // Atomic 0: Flagged V4_32 across multiple batches with leading & consecutive 0x8000 restarts,
        // mismatched attribute counts (fewer colors/UVs/normals than positions), and null/empty cluster guards.
        var atomic0 = CreateStub<NativeDataPS2>();
        atomic0.Batches =
        [
            new Batch { Clusters = null },
            new Batch
            {
                Clusters =
                [
                    null,
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 } }
                        .CreateDataCluster<Vertex4>(null),
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 } }
                        .CreateDataCluster(
                        [
                            new Vertex4(0f, 0f, 0f, 0x8000),   // leading 0x8000 (no stitch)
                            new Vertex4(2f, 0f, 0f, 0x8000),   // consecutive 0x8000 (2 stitches)
                            new Vertex4(1f, 2f, 0f, 0),
                        ]),
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_8 } }
                        .CreateDataCluster([new RenderWareFile.Color(10, 20, 30, 40)]), // only 1 color for 6 verts
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V2_32 } }
                        .CreateDataCluster([new Vertex2(0.25f, 0.75f)]),                // only 1 UV
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V3_8 } }
                        .CreateDataCluster([new Vertex3(0f, 0f, 1f)]),                  // only 1 normal
                ]
            },
            new Batch
            {
                Clusters =
                [
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 } }
                        .CreateDataCluster(
                        [
                            new Vertex4(4f, 0f, 3f, 0x8000),   // cross-batch restart (2 stitches)
                            new Vertex4(6f, 0f, 3f, 0),
                            new Vertex4(5f, 2f, 3f, 0),
                        ]),
                ]
            }
        ];

        // Atomic 1: Unflagged V3_32 with transform and mismatched color count (verifies unscaled color vs V4_32)
        var atomic1 = CreatePs2UnflaggedNativeData(
            [
                new Vertex3(-2f, -2f, 0f),
                new Vertex3( 2f, -2f, 0f),
                new Vertex3( 0f,  2f, 0f),
            ],
            [new Vertex2(0.1f, 0.2f), new Vertex2(0.3f, 0.4f)],
            [new RenderWareFile.Color(10, 20, 30, 40)]);

        // Atomic 2: Empty batch
        var atomic2 = CreateStub<NativeDataPS2>();
        atomic2.Batches = [];

        Matrix transform0 = Matrix.Translation(1f, -2f, 3f);
        Matrix transform1 = Matrix.Translation(0f, 0f, -5f);

        // GPU decode path
        var gpuVertices = new List<Vector3>();
        var gpuTriangles = new List<PickingTriangle>();
        var gpuBounds = new List<RenderWareModelFile.AtomicBounds>();
        int gpuOffset = 0;

        int vStart = gpuVertices.Count;
        int tStart = gpuTriangles.Count;
        List<VertexColoredTexturedNormalized> decoded0 = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(atomic0, transform0, gpuVertices, gpuTriangles, ref gpuOffset);
        gpuBounds.Add(RenderWareModelFile.ComputeAtomicBounds(gpuVertices, vStart, gpuVertices.Count - vStart, tStart, gpuTriangles.Count - tStart));

        vStart = gpuVertices.Count;
        tStart = gpuTriangles.Count;
        List<VertexColoredTexturedNormalized> decoded1 = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(atomic1, transform1, gpuVertices, gpuTriangles, ref gpuOffset);
        gpuBounds.Add(RenderWareModelFile.ComputeAtomicBounds(gpuVertices, vStart, gpuVertices.Count - vStart, tStart, gpuTriangles.Count - tStart));

        vStart = gpuVertices.Count;
        tStart = gpuTriangles.Count;
        List<VertexColoredTexturedNormalized> decoded2 = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(atomic2, Matrix.Identity, gpuVertices, gpuTriangles, ref gpuOffset);
        gpuBounds.Add(RenderWareModelFile.ComputeAtomicBounds(gpuVertices, vStart, gpuVertices.Count - vStart, tStart, gpuTriangles.Count - tStart));

        // Verify V4_32 color*2 scaling vs V3_32 unscaled color and default fallbacks on mismatched attributes
        Assert.Equal(new SharpDX.Color(20, 40, 60, 80), decoded0[0].Color);
        Assert.Equal(new SharpDX.Color(255, 255, 255, 255), decoded0[3].Color);
        Assert.Equal(new Vector2(0.25f, 0.75f), decoded0[0].TextureCoordinate);
        Assert.Equal(Vector2.Zero, decoded0[3].TextureCoordinate);
        Assert.Equal(new Vector3(0f, 0f, 1f), decoded0[0].Normal);
        Assert.Equal(Vector3.Zero, decoded0[3].Normal);

        Assert.Equal(new SharpDX.Color(10, 20, 30, 40), decoded1[0].Color);
        Assert.Equal(new SharpDX.Color(255, 255, 255, 255), decoded1[1].Color);
        Assert.Empty(decoded2);

        // Headless fast path (device == null)
        var materials = new List<Material_0007> { CreateStub<Material_0007>() };
        var geo = CreateStub<Geometry_000F>();
        var ext = new Extension_0003();

        using var headlessModel = new RenderWareModelFile(null, Array.Empty<RWSection>());
        headlessModel.AddPS2NativeData(null, ext, materials, transform0, atomic0, geo);
        headlessModel.AddPS2NativeData(null, ext, materials, transform1, atomic1, geo);
        headlessModel.AddPS2NativeData(null, ext, materials, Matrix.Identity, atomic2, geo);

        Assert.Equal(gpuVertices, headlessModel.vertexListG);
        Assert.Equal(gpuTriangles, headlessModel.triangleList);
        Assert.Equal(gpuBounds.Count, headlessModel.atomicBounds.Count);
        for (int i = 0; i < gpuBounds.Count; i++)
            Assert.Equal(gpuBounds[i], headlessModel.atomicBounds[i]);
        Assert.Equal(3, headlessModel.meshList.Count);
        Assert.All(headlessModel.meshList, mesh => Assert.Null(mesh));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void RenderWarePs2NativeDecoder_AllocationRegression_StreamsClustersWithoutIntermediateFlattening()
    {
        const int batchCount = 64;
        const int vertsPerBatch = 64;
        var ps2 = CreateStub<NativeDataPS2>();
        ps2.Batches = new List<Batch>(batchCount);

        for (int b = 0; b < batchCount; b++)
        {
            var verts = new List<Vertex4>(vertsPerBatch);
            var uvs = new List<Vertex2>(vertsPerBatch);
            var colors = new List<RenderWareFile.Color>(vertsPerBatch);
            var normals = new List<Vertex3>(vertsPerBatch);

            for (int i = 0; i < vertsPerBatch; i++)
            {
                int flag = (i > 0 && (i % 16 == 0)) ? 0x8000 : 0;
                verts.Add(new Vertex4(b * 10f + (i % 8), i / 8, (i & 1) * 0.5f, flag));
                uvs.Add(new Vertex2((i % 8) / 8f, (i / 8) / 8f));
                colors.Add(new RenderWareFile.Color((byte)(i & 127), (byte)((i * 3) & 127), (byte)((i * 5) & 127), 127));
                normals.Add(new Vertex3(0f, 0f, 1f));
            }

            ps2.Batches.Add(new Batch
            {
                Clusters =
                [
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 } }.CreateDataCluster(verts),
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V2_32 } }.CreateDataCluster(uvs),
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_8 } }.CreateDataCluster(colors),
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V3_8 } }.CreateDataCluster(normals),
                ]
            });
        }

        var materials = new List<Material_0007> { CreateStub<Material_0007>() };
        var geo = CreateStub<Geometry_000F>();
        var ext = new Extension_0003();
        Matrix transform = Matrix.Translation(1f, 2f, 3f);

        // Warmup both paths so JIT / static initialization does not affect allocation measurement
        using (var warmupModel = new RenderWareModelFile(null, Array.Empty<RWSection>()))
            warmupModel.AddPS2NativeData(null, ext, materials, transform, ps2, geo);
        {
            var warmV = new List<Vector3>();
            var warmT = new List<PickingTriangle>();
            int warmOffset = 0;
            _ = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(ps2, transform, warmV, warmT, ref warmOffset);
        }

        // Measure headless fast path (expected ~126 KB vs ~1.32 MB before optimization)
        long headlessBefore = GC.GetAllocatedBytesForCurrentThread();
        int headlessVertCount;
        int headlessTriCount;
        using (var headlessModel = new RenderWareModelFile(null, Array.Empty<RWSection>()))
        {
            headlessModel.AddPS2NativeData(null, ext, materials, transform, ps2, geo);
            headlessVertCount = headlessModel.vertexListG.Count;
            headlessTriCount = headlessModel.triangleList.Count;
        }
        long headlessAllocated = GC.GetAllocatedBytesForCurrentThread() - headlessBefore;

        Assert.Equal(4480, headlessVertCount);
        Assert.Equal(3710, headlessTriCount);
        Assert.True(
            headlessAllocated < 300_000,
            $"Expected headless PS2 decode to allocate < 300,000 bytes (streaming without LINQ flattening), but allocated {headlessAllocated:N0} bytes.");

        // Measure GPU decode path (expected ~341 KB vs ~1.32 MB before optimization)
        long gpuBefore = GC.GetAllocatedBytesForCurrentThread();
        var gpuV = new List<Vector3>();
        var gpuT = new List<PickingTriangle>();
        int gpuOffset = 0;
        List<VertexColoredTexturedNormalized> gpuDecoded = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(ps2, transform, gpuV, gpuT, ref gpuOffset);
        long gpuAllocated = GC.GetAllocatedBytesForCurrentThread() - gpuBefore;

        Assert.Equal(4480, gpuDecoded.Count);
        Assert.Equal(4480, gpuV.Count);
        Assert.Equal(3710, gpuT.Count);
        Assert.Equal(4480, gpuOffset);
        Assert.True(
            gpuAllocated < 600_000,
            $"Expected GPU PS2 decode to allocate < 600,000 bytes (streaming without LINQ flattening), but allocated {gpuAllocated:N0} bytes.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RenderWarePs2NativeDecoder_OddStripRestart_SingleAndDoubleFlag_EliminatesBridgesAndPreservesWinding(bool doubleRestartFlag)
    {
        // Odd-length strip 1: [A, B, C] (CCW in XY plane -> +Z normal)
        // Disconnected strip 2: [D, E, F] (CCW in XY plane -> +Z normal) separated by gap in X
        var vec4Vertices = new List<Vertex4>
        {
            new(0f, 0f, 0f, 0),
            new(2f, 0f, 0f, 0),
            new(1f, 2f, 0f, 0),
            new(10f, 0f, 0f, 0x8000),
            new(12f, 0f, 0f, doubleRestartFlag ? 0x8000 : 0),
            new(11f, 2f, 0f, 0),
        };
        var texCoords = new List<Vertex2>
        {
            new(0f, 0f), new(1f, 0f), new(0.5f, 1f),
            new(0f, 0f), new(1f, 0f), new(0.5f, 1f),
        };

        NativeDataPS2 nativePs2 = CreatePs2FlaggedNativeData(vec4Vertices, texCoords);

        // GPU decode path
        var gpuVertices = new List<Vector3>();
        var gpuTriangles = new List<PickingTriangle>();
        int gpuOffset = 0;
        List<VertexColoredTexturedNormalized> decoded = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(
            nativePs2,
            Matrix.Identity,
            gpuVertices,
            gpuTriangles,
            ref gpuOffset);
        RenderWareModelFile.AtomicBounds gpuBounds = RenderWareModelFile.ComputeAtomicBounds(
            gpuVertices,
            0,
            gpuVertices.Count,
            0,
            gpuTriangles.Count);

        // Odd strip (3) + odd parity bridge (C, C, D = 3) + strip 2 (D, E, F = 3) = 9 vertices
        Assert.Equal(9, decoded.Count);
        Assert.Equal(9, gpuVertices.Count);
        Assert.Equal(9, gpuOffset);

        // Exactly 2 triangles (zero bridge triangles spanning the x in [2, 10] gap)
        Assert.Equal(2, gpuTriangles.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), gpuTriangles[0]);
        Assert.Equal(new PickingTriangle(0, 6, 7, 8), gpuTriangles[1]);

        // Verify both triangles keep identical front-facing (+Z) winding
        foreach (PickingTriangle tri in gpuTriangles)
        {
            Vector3 p0 = gpuVertices[tri.Vertex1];
            Vector3 p1 = gpuVertices[tri.Vertex2];
            Vector3 p2 = gpuVertices[tri.Vertex3];
            Vector3 cross = Vector3.Cross(p1 - p0, p2 - p0);
            Assert.True(cross.Z > 0f, $"Expected +Z front-facing winding, got cross={cross} for ({p0}, {p1}, {p2}).");
        }

        // Raycast in the gap between strips (x = 5, y = 0.5) must miss (no phantom bridge polygon)
        float? gapHit = PickingMath.RaycastTransformedAtomics(
            new Ray(new Vector3(5f, 0.5f, 5f), new Vector3(0f, 0f, -1f)),
            Matrix.Identity,
            gpuVertices,
            gpuTriangles,
            [gpuBounds]);
        Assert.Null(gapHit);

        // Headless decode path must match GPU path identically
        var materials = new List<Material_0007> { CreateStub<Material_0007>() };
        var geo = CreateStub<Geometry_000F>();
        var ext = new Extension_0003();
        using var headlessModel = new RenderWareModelFile(null, Array.Empty<RWSection>());
        headlessModel.AddPS2NativeData(null, ext, materials, Matrix.Identity, nativePs2, geo);

        Assert.Equal(gpuVertices, headlessModel.vertexListG);
        Assert.Equal(gpuTriangles, headlessModel.triangleList);
        Assert.Single(headlessModel.atomicBounds);
        Assert.Equal(gpuBounds, headlessModel.atomicBounds[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RenderWarePs2NativeDecoder_EvenStripRestart_SingleAndDoubleFlag_EliminatesBridgesAndPreservesWinding(bool doubleRestartFlag)
    {
        // Even-length strip 1: quad [A, B, C, D] at x in [0, 2] (both triangles have +Z normal under strip winding)
        // Disconnected strip 2: [E, F, G] at x in [10, 12] (+Z normal)
        var vec4Vertices = new List<Vertex4>
        {
            new(0f, 0f, 0f, 0),
            new(2f, 0f, 0f, 0),
            new(0f, 2f, 0f, 0),
            new(2f, 2f, 0f, 0),
            new(10f, 0f, 0f, 0x8000),
            new(12f, 0f, 0f, doubleRestartFlag ? 0x8000 : 0),
            new(11f, 2f, 0f, 0),
        };
        var texCoords = new List<Vertex2>
        {
            new(0f, 0f), new(1f, 0f), new(0f, 1f), new(1f, 1f),
            new(0f, 0f), new(1f, 0f), new(0.5f, 1f),
        };

        NativeDataPS2 nativePs2 = CreatePs2FlaggedNativeData(vec4Vertices, texCoords);

        // GPU decode path
        var gpuVertices = new List<Vector3>();
        var gpuTriangles = new List<PickingTriangle>();
        int gpuOffset = 0;
        List<VertexColoredTexturedNormalized> decoded = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(
            nativePs2,
            Matrix.Identity,
            gpuVertices,
            gpuTriangles,
            ref gpuOffset);
        RenderWareModelFile.AtomicBounds gpuBounds = RenderWareModelFile.ComputeAtomicBounds(
            gpuVertices,
            0,
            gpuVertices.Count,
            0,
            gpuTriangles.Count);

        // Even strip (4) + even parity bridge (D, E = 2) + strip 2 (E, F, G = 3) = 9 vertices
        Assert.Equal(9, decoded.Count);
        Assert.Equal(9, gpuVertices.Count);
        Assert.Equal(9, gpuOffset);

        // Exactly 3 triangles (2 from quad + 1 from strip 2, zero bridge triangles)
        Assert.Equal(3, gpuTriangles.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), gpuTriangles[0]);
        Assert.Equal(new PickingTriangle(0, 2, 1, 3), gpuTriangles[1]);
        Assert.Equal(new PickingTriangle(0, 6, 7, 8), gpuTriangles[2]);

        // Verify strip 1 triangle 0 and restarted strip 2 triangle both keep +Z front-facing winding
        Vector3 strip1Cross = Vector3.Cross(
            gpuVertices[gpuTriangles[0].Vertex2] - gpuVertices[gpuTriangles[0].Vertex1],
            gpuVertices[gpuTriangles[0].Vertex3] - gpuVertices[gpuTriangles[0].Vertex1]);
        Vector3 strip2Cross = Vector3.Cross(
            gpuVertices[gpuTriangles[2].Vertex2] - gpuVertices[gpuTriangles[2].Vertex1],
            gpuVertices[gpuTriangles[2].Vertex3] - gpuVertices[gpuTriangles[2].Vertex1]);
        Assert.True(strip1Cross.Z > 0f, $"Expected +Z winding on strip 1, got {strip1Cross}.");
        Assert.True(strip2Cross.Z > 0f, $"Expected +Z winding on strip 2, got {strip2Cross}.");

        // Headless decode path must match GPU path identically
        var materials = new List<Material_0007> { CreateStub<Material_0007>() };
        var geo = CreateStub<Geometry_000F>();
        var ext = new Extension_0003();
        using var headlessModel = new RenderWareModelFile(null, Array.Empty<RWSection>());
        headlessModel.AddPS2NativeData(null, ext, materials, Matrix.Identity, nativePs2, geo);

        Assert.Equal(gpuVertices, headlessModel.vertexListG);
        Assert.Equal(gpuTriangles, headlessModel.triangleList);
        Assert.Single(headlessModel.atomicBounds);
        Assert.Equal(gpuBounds, headlessModel.atomicBounds[0]);
    }

    [Fact]
    public void RenderWarePs2NativeDecoder_MultiBatchMixedParityRestarts_GpuAndHeadlessStayAlignedWithZeroBridges()
    {
        // Multi-batch stream mixing leading double-0x8000, odd->even single-flag restart across batches,
        // and even->odd double-flag restart across batches.
        var nativePs2 = CreateStub<NativeDataPS2>();
        nativePs2.Batches =
        [
            new Batch
            {
                Clusters =
                [
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 } }
                        .CreateDataCluster(
                        [
                            // Strip 1 (odd, 3 verts) with leading double 0x8000
                            new Vertex4(0f, 0f, 0f, 0x8000),
                            new Vertex4(2f, 0f, 0f, 0x8000),
                            new Vertex4(1f, 2f, 0f, 0),
                        ]),
                ]
            },
            new Batch
            {
                Clusters =
                [
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 } }
                        .CreateDataCluster(
                        [
                            // Strip 2 (even, 4 verts) with single-flag 0x8000 restart
                            new Vertex4(10f, 0f, 0f, 0x8000),
                            new Vertex4(12f, 0f, 0f, 0),
                            new Vertex4(10f, 2f, 0f, 0),
                            new Vertex4(12f, 2f, 0f, 0),
                            // First vertex of Strip 3 (0x8000) split across batch boundary
                            new Vertex4(20f, 0f, 0f, 0x8000),
                        ]),
                ]
            },
            new Batch
            {
                Clusters =
                [
                    new Cluster { VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 } }
                        .CreateDataCluster(
                        [
                            // Second vertex of Strip 3 (consecutive 0x8000 across batch boundary) + third vertex
                            new Vertex4(22f, 0f, 0f, 0x8000),
                            new Vertex4(21f, 2f, 0f, 0),
                        ]),
                ]
            }
        ];

        Matrix transform = Matrix.Translation(0f, 0f, 4f);
        var gpuVertices = new List<Vector3>();
        var gpuTriangles = new List<PickingTriangle>();
        int gpuOffset = 0;
        List<VertexColoredTexturedNormalized> decoded = RenderWareNativeDataDecoder.DecodePS2NativeGeometry(
            nativePs2,
            transform,
            gpuVertices,
            gpuTriangles,
            ref gpuOffset);
        RenderWareModelFile.AtomicBounds gpuBounds = RenderWareModelFile.ComputeAtomicBounds(
            gpuVertices,
            0,
            gpuVertices.Count,
            0,
            gpuTriangles.Count);

        // Strip 1 (3) + odd bridge (3) + Strip 2 (4) + even bridge (2) + Strip 3 (3) = 15 vertices
        Assert.Equal(15, decoded.Count);
        Assert.Equal(15, gpuVertices.Count);
        Assert.Equal(15, gpuOffset);

        // 1 (Strip 1) + 2 (Strip 2) + 1 (Strip 3) = 4 triangles, zero bridge triangles
        Assert.Equal(4, gpuTriangles.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), gpuTriangles[0]);
        Assert.Equal(new PickingTriangle(0, 6, 7, 8), gpuTriangles[1]);
        Assert.Equal(new PickingTriangle(0, 8, 7, 9), gpuTriangles[2]);
        Assert.Equal(new PickingTriangle(0, 12, 13, 14), gpuTriangles[3]);

        // Verify Strip 1, Strip 2 first triangle, and Strip 3 all keep +Z winding
        foreach (int triIdx in new[] { 0, 1, 3 })
        {
            PickingTriangle tri = gpuTriangles[triIdx];
            Vector3 cross = Vector3.Cross(
                gpuVertices[tri.Vertex2] - gpuVertices[tri.Vertex1],
                gpuVertices[tri.Vertex3] - gpuVertices[tri.Vertex1]);
            Assert.True(cross.Z > 0f, $"Expected +Z winding for triangle {triIdx}, got {cross}.");
        }

        // Headless decode path must match GPU path identically
        var materials = new List<Material_0007> { CreateStub<Material_0007>() };
        var geo = CreateStub<Geometry_000F>();
        var ext = new Extension_0003();
        using var headlessModel = new RenderWareModelFile(null, Array.Empty<RWSection>());
        headlessModel.AddPS2NativeData(null, ext, materials, transform, nativePs2, geo);

        Assert.Equal(gpuVertices, headlessModel.vertexListG);
        Assert.Equal(gpuTriangles, headlessModel.triangleList);
        Assert.Single(headlessModel.atomicBounds);
        Assert.Equal(gpuBounds, headlessModel.atomicBounds[0]);
    }

    private static Frame CreateRwTranslationFrame(float x, float y, float z) => new()
    {
        rotationMatrix = new RenderWareFile.Sections.Matrix3x3
        {
            M11 = 1f,
            M22 = 1f,
            M33 = 1f
        },
        position = new Vertex3(x, y, z),
        parentFrame = -1
    };

    private static Geometry_000F CreateSimpleTriangleGeometry(
        Vertex3 v0,
        Vertex3 v1,
        Vertex3 v2,
        GeometryFlags flags = GeometryFlags.rpGEOMETRYPOSITIONS,
        int hasNormals = 0,
        Vertex3[] normals = null,
        RenderWareFile.Color[] vertexColors = null,
        Vertex2[] textCoords = null,
        Vertex2[] textCoords2 = null,
        Extension_0003 geometryExtension = null,
        bool includeExtension = true)
    {
        var material = CreateStub<Material_0007>();
        material.materialStruct = new MaterialStruct_0001
        {
            color = new RenderWareFile.Color(255, 255, 255, 255),
            ambient = 1f,
            diffuse = 1f,
            specular = 1f
        };

        var materialList = CreateStub<MaterialList_0008>();
        materialList.materialList = [material];

        var geometry = CreateStub<Geometry_000F>();
        geometry.materialList = materialList;
        geometry.geometryStruct = new GeometryStruct_0001
        {
            geometryFlags = flags,
            numTriangles = 1,
            numVertices = 3,
            numMorphTargets = 1,
            triangles = [new Triangle(0, 0, 1, 2)],
            vertexColors = vertexColors,
            textCoords = textCoords,
            textCoords2 = textCoords2,
            morphTargets =
            [
                new MorphTarget
                {
                    hasVertices = 1,
                    hasNormals = hasNormals,
                    vertices = [v0, v1, v2],
                    normals = normals
                }
            ]
        };
        geometry.geometryExtension = includeExtension
            ? (geometryExtension ?? new Extension_0003 { extensionSectionList = Array.Empty<RWSection>() })
            : null;
        return geometry;
    }

    [Fact]
    public void RenderWareGeometryBuilder_ClumpAtomics_ResolvesByGeometryIndexSupportsSharedAndSkipsInvalidEntries()
    {
        Geometry_000F geo0 = CreateSimpleTriangleGeometry(
            new Vertex3(1f, 0f, 0f),
            new Vertex3(2f, 0f, 0f),
            new Vertex3(1f, 1f, 0f));
        Geometry_000F geo1 = CreateSimpleTriangleGeometry(
            new Vertex3(0f, 2f, 0f),
            new Vertex3(1f, 2f, 0f),
            new Vertex3(0f, 3f, 0f));

        var frameListStruct = CreateStub<FrameListStruct_0001>();
        frameListStruct.frames =
        [
            CreateRwTranslationFrame(10f, 0f, 0f),
            CreateRwTranslationFrame(0f, 20f, 0f),
            CreateRwTranslationFrame(0f, 0f, 30f)
        ];
        var frameList = CreateStub<FrameList_000E>();
        SetAutoPropertyBackingField(frameList, nameof(FrameList_000E.frameListStruct), frameListStruct);

        var geometryList = CreateStub<GeometryList_001A>();
        geometryList.geometryList = [geo0, geo1, null];

        var clump = CreateStub<Clump_0010>();
        clump.frameList = frameList;
        clump.geometryList = geometryList;
        clump.atomicList =
        [
            // Out-of-order: atomic 0 -> geo 1 at frame 0 (+10, 0, 0)
            new Atomic_0014 { atomicStruct = new AtomicStruct_0001(frameIndex: 0, geometryIndex: 1, AtomicFlags.CollisionTestAndRender) },
            // Out-of-order: atomic 1 -> geo 0 at frame 1 (0, +20, 0)
            new Atomic_0014 { atomicStruct = new AtomicStruct_0001(frameIndex: 1, geometryIndex: 0, AtomicFlags.CollisionTestAndRender) },
            // Shared geometry: atomic 2 -> geo 0 at frame 2 (0, 0, +30)
            new Atomic_0014 { atomicStruct = new AtomicStruct_0001(frameIndex: 2, geometryIndex: 0, AtomicFlags.CollisionTestAndRender) },
            // Invalid entries that must be skipped safely
            null,
            new Atomic_0014 { atomicStruct = null },
            new Atomic_0014 { atomicStruct = new AtomicStruct_0001(frameIndex: 0, geometryIndex: -1, AtomicFlags.CollisionTestAndRender) },
            new Atomic_0014 { atomicStruct = new AtomicStruct_0001(frameIndex: 0, geometryIndex: 99, AtomicFlags.CollisionTestAndRender) },
            new Atomic_0014 { atomicStruct = new AtomicStruct_0001(frameIndex: 0, geometryIndex: 2, AtomicFlags.CollisionTestAndRender) }
        ];

        using var model = new RenderWareModelFile(null, [clump]);

        Assert.Equal(3, model.meshList.Count);
        Assert.Equal(3, model.atomicBounds.Count);
        Assert.Equal(9, model.vertexListG.Count);
        Assert.Equal(3, model.triangleList.Count);

        // Atomic 0 -> geo 1 (+10 X)
        Assert.Equal(new Vector3(10f, 2f, 0f), model.vertexListG[0]);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), model.triangleList[0]);
        Assert.True(model.atomicBounds[0].HasGeometry);
        Assert.Equal(0, model.atomicBounds[0].TriangleStart);
        Assert.Equal(1, model.atomicBounds[0].TriangleCount);
        Assert.Equal(new Vector3(10f, 2f, 0f), model.atomicBounds[0].BoundingBox.Minimum);
        Assert.Equal(new Vector3(11f, 3f, 0f), model.atomicBounds[0].BoundingBox.Maximum);

        // Atomic 1 -> geo 0 (+20 Y)
        Assert.Equal(new Vector3(1f, 20f, 0f), model.vertexListG[3]);
        Assert.Equal(new PickingTriangle(0, 3, 4, 5), model.triangleList[1]);
        Assert.True(model.atomicBounds[1].HasGeometry);
        Assert.Equal(1, model.atomicBounds[1].TriangleStart);
        Assert.Equal(1, model.atomicBounds[1].TriangleCount);
        Assert.Equal(new Vector3(1f, 20f, 0f), model.atomicBounds[1].BoundingBox.Minimum);
        Assert.Equal(new Vector3(2f, 21f, 0f), model.atomicBounds[1].BoundingBox.Maximum);

        // Atomic 2 -> shared geo 0 (+30 Z)
        Assert.Equal(new Vector3(1f, 0f, 30f), model.vertexListG[6]);
        Assert.Equal(new PickingTriangle(0, 6, 7, 8), model.triangleList[2]);
        Assert.True(model.atomicBounds[2].HasGeometry);
        Assert.Equal(2, model.atomicBounds[2].TriangleStart);
        Assert.Equal(1, model.atomicBounds[2].TriangleCount);
        Assert.Equal(new Vector3(1f, 0f, 30f), model.atomicBounds[2].BoundingBox.Minimum);
        Assert.Equal(new Vector3(2f, 1f, 30f), model.atomicBounds[2].BoundingBox.Maximum);
    }

    [Fact]
    public void RenderWareGeometryBuilder_ClumpWithMissingOrEmptyAtomics_FallsBackToIdentityAndSkipsNullGeometries()
    {
        var frameListStruct = CreateStub<FrameListStruct_0001>();
        frameListStruct.frames = [CreateRwTranslationFrame(100f, 200f, 300f)];
        var frameList = CreateStub<FrameList_000E>();
        SetAutoPropertyBackingField(frameList, nameof(FrameList_000E.frameListStruct), frameListStruct);

        Geometry_000F geo = CreateSimpleTriangleGeometry(
            new Vertex3(1f, 2f, 3f),
            new Vertex3(4f, 2f, 3f),
            new Vertex3(1f, 5f, 3f));

        var geometryList = CreateStub<GeometryList_001A>();
        geometryList.geometryList = [null, geo];

        // Null atomicList -> identity transform fallback
        var clumpNullAtomics = CreateStub<Clump_0010>();
        clumpNullAtomics.frameList = frameList;
        clumpNullAtomics.geometryList = geometryList;
        clumpNullAtomics.atomicList = null;

        using (var model = new RenderWareModelFile(null, [clumpNullAtomics]))
        {
            Assert.Single(model.meshList);
            Assert.Single(model.atomicBounds);
            Assert.Equal(3, model.vertexListG.Count);
            Assert.Equal(new Vector3(1f, 2f, 3f), model.vertexListG[0]);
            Assert.Single(model.triangleList);
        }

        // Empty atomicList -> identity transform fallback
        var clumpEmptyAtomics = CreateStub<Clump_0010>();
        clumpEmptyAtomics.frameList = frameList;
        clumpEmptyAtomics.geometryList = geometryList;
        clumpEmptyAtomics.atomicList = Array.Empty<Atomic_0014>();

        using (var model = new RenderWareModelFile(null, [clumpEmptyAtomics]))
        {
            Assert.Single(model.meshList);
            Assert.Single(model.atomicBounds);
            Assert.Equal(3, model.vertexListG.Count);
            Assert.Equal(new Vector3(1f, 2f, 3f), model.vertexListG[0]);
        }

        // Null geometryList -> produces empty model without crashing
        var clumpNullGeometries = CreateStub<Clump_0010>();
        clumpNullGeometries.frameList = frameList;
        clumpNullGeometries.geometryList = null;
        clumpNullGeometries.atomicList = null;

        using (var model = new RenderWareModelFile(null, [clumpNullGeometries]))
        {
            Assert.Empty(model.meshList);
            Assert.Empty(model.atomicBounds);
            Assert.Empty(model.vertexListG);
            Assert.Empty(model.triangleList);
        }
    }

    [Fact]
    public void RenderWareGeometryBuilder_WorldAtomicSector_GuardsNullAndShortAttributeArrays()
    {
        static World_000B CreateWorldWithSector(AtomicSectorStruct_0001 sectorStruct)
        {
            var material = CreateStub<Material_0007>();
            material.materialStruct = new MaterialStruct_0001
            {
                color = new RenderWareFile.Color(255, 255, 255, 255)
            };
            var materialList = CreateStub<MaterialList_0008>();
            materialList.materialList = [material];

            var sector = CreateStub<AtomicSector_0009>();
            sector.atomicSectorStruct = sectorStruct;

            return new World_000B
            {
                worldStruct = new WorldStruct_0001
                {
                    numVertices = (uint)(sectorStruct.vertexArray?.Length ?? 0),
                    numTriangles = (uint)(sectorStruct.triangleArray?.Length ?? 0),
                    worldFlags = WorldFlags.HasVertexColors | WorldFlags.HasOneSetOfTextCoords
                },
                materialList = materialList,
                firstWorldChunk = sector
            };
        }

        Vertex3[] vertices = [new Vertex3(0f, 0f, 0f), new Vertex3(2f, 0f, 0f), new Vertex3(0f, 3f, 0f)];
        Triangle[] triangles = [new Triangle(0, 0, 1, 2)];

        // Null colorArray and uvArray
        World_000B worldNullAttrs = CreateWorldWithSector(new AtomicSectorStruct_0001
        {
            vertexArray = vertices,
            colorArray = null,
            uvArray = null,
            triangleArray = triangles
        });

        using (var model = new RenderWareModelFile(null, [worldNullAttrs]))
        {
            Assert.Single(model.meshList);
            Assert.Single(model.atomicBounds);
            Assert.Equal(3, model.vertexListG.Count);
            Assert.Single(model.triangleList);
            Assert.Equal(new PickingTriangle(0, 0, 1, 2), model.triangleList[0]);
            Assert.True(model.atomicBounds[0].HasGeometry);
        }

        // Short colorArray (1) and uvArray (2) for 3 vertices
        World_000B worldShortAttrs = CreateWorldWithSector(new AtomicSectorStruct_0001
        {
            vertexArray = vertices,
            colorArray = [new RenderWareFile.Color(128, 64, 32, 255)],
            uvArray = [new Vertex2(0.1f, 0.2f), new Vertex2(0.3f, 0.4f)],
            triangleArray = triangles
        });

        using (var model = new RenderWareModelFile(null, [worldShortAttrs]))
        {
            Assert.Single(model.meshList);
            Assert.Single(model.atomicBounds);
            Assert.Equal(3, model.vertexListG.Count);
            Assert.Single(model.triangleList);
        }

        // Null vertexArray, colorArray, uvArray, triangleArray
        World_000B worldNullVertices = CreateWorldWithSector(new AtomicSectorStruct_0001
        {
            vertexArray = null,
            colorArray = null,
            uvArray = null,
            triangleArray = null
        });

        using (var model = new RenderWareModelFile(null, [worldNullVertices]))
        {
            Assert.Single(model.meshList);
            Assert.Single(model.atomicBounds);
            Assert.Empty(model.vertexListG);
            Assert.Empty(model.triangleList);
            Assert.False(model.atomicBounds[0].HasGeometry);
        }
    }

    [Fact]
    public void RenderWareGeometryBuilder_Geometry_GuardsMissingOrShortAttributeArraysAndExtensions()
    {
        GeometryFlags allAttrFlags =
            GeometryFlags.rpGEOMETRYPOSITIONS |
            GeometryFlags.rpGEOMETRYNORMALS |
            GeometryFlags.rpGEOMETRYPRELIT |
            GeometryFlags.rpGEOMETRYTEXTURED |
            GeometryFlags.rpGEOMETRYTEXTURED2;

        // 1. All attribute flags set, all arrays null, and geometryExtension is null
        Geometry_000F geoNullArraysAndExt = CreateSimpleTriangleGeometry(
            new Vertex3(0f, 0f, 0f),
            new Vertex3(1f, 0f, 0f),
            new Vertex3(0f, 1f, 0f),
            flags: allAttrFlags,
            hasNormals: 1,
            normals: null,
            vertexColors: null,
            textCoords: null,
            textCoords2: null,
            includeExtension: false);

        // 2. All attribute flags set, truncated attribute arrays (length 1 < 3 vertices), and null extensionSectionList
        Geometry_000F geoShortArraysNullExtSections = CreateSimpleTriangleGeometry(
            new Vertex3(2f, 0f, 0f),
            new Vertex3(3f, 0f, 0f),
            new Vertex3(2f, 1f, 0f),
            flags: allAttrFlags,
            hasNormals: 1,
            normals: [new Vertex3(0f, 1f, 0f)],
            vertexColors: [new RenderWareFile.Color(10, 20, 30, 255)],
            textCoords: [new Vertex2(0.5f, 0.5f)],
            textCoords2: [new Vertex2(0.25f, 0.75f)],
            geometryExtension: new Extension_0003 { extensionSectionList = null });

        // 3. BinMeshPLG_050E with null binMeshList and null entry in extensionSectionList -> falls back to triangles
        var nullBinMeshSection = new BinMeshPLG_050E { binMeshList = null };
        typeof(RWSection).GetProperty(nameof(RWSection.sectionIdentifier))!.SetValue(nullBinMeshSection, Section.BinMeshPLG);
        Geometry_000F geoNullBinMeshList = CreateSimpleTriangleGeometry(
            new Vertex3(4f, 0f, 0f),
            new Vertex3(5f, 0f, 0f),
            new Vertex3(4f, 1f, 0f),
            geometryExtension: new Extension_0003 { extensionSectionList = [null, nullBinMeshSection] });

        // 4. Null geometryStruct -> skipped cleanly without emitting a mesh/bounds entry
        var geoNullStruct = CreateStub<Geometry_000F>();
        geoNullStruct.geometryStruct = null;

        // 5. Null materialList and null morphTargets[0].vertices -> handled safely with 0 vertices
        var geoNullVerticesAndMaterials = CreateStub<Geometry_000F>();
        geoNullVerticesAndMaterials.materialList = null;
        geoNullVerticesAndMaterials.geometryStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
            numVertices = 3,
            numTriangles = 0,
            morphTargets = [new MorphTarget { hasVertices = 1, vertices = null }]
        };
        geoNullVerticesAndMaterials.geometryExtension = null;

        var geometryList = CreateStub<GeometryList_001A>();
        geometryList.geometryList =
        [
            geoNullArraysAndExt,
            geoShortArraysNullExtSections,
            geoNullBinMeshList,
            geoNullStruct,
            geoNullVerticesAndMaterials
        ];

        var clump = CreateStub<Clump_0010>();
        clump.geometryList = geometryList;
        clump.atomicList = null;

        using var model = new RenderWareModelFile(null, [clump]);

        // 4 valid geometries emitted (geoNullStruct returns early)
        Assert.Equal(4, model.meshList.Count);
        Assert.Equal(4, model.atomicBounds.Count);
        Assert.Equal(9, model.vertexListG.Count);
        Assert.Equal(3, model.triangleList.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), model.triangleList[0]);
        Assert.Equal(new PickingTriangle(0, 3, 4, 5), model.triangleList[1]);
        Assert.Equal(new PickingTriangle(0, 6, 7, 8), model.triangleList[2]);
        Assert.False(model.atomicBounds[3].HasGeometry);
    }
}
