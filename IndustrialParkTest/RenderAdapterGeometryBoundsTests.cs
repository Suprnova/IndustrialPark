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
using Asset = IndustrialPark.Assets.Asset;
using Link = IndustrialPark.Assets.Link;

namespace IndustrialParkTest;

[Collection("MovementPreviewTests")]
public class RenderAdapterGeometryBoundsTests
{
    private sealed class DictionaryArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, Asset> assets = new();

        public void Add(Asset asset) => assets[asset.assetID] = asset;

        public bool AssetExists(uint assetID) => assets.ContainsKey(assetID);

        public string GetAssetName(uint assetID) =>
            assets.TryGetValue(assetID, out var asset) ? asset.assetName : $"0x{assetID:X8}";

        public bool TryGetHost(uint assetID, out IndustrialPark.Archives.AssetHost host)
        {
            host = null;
            return false;
        }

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

    private sealed class DummyEntityAsset : EntityAsset
    {
        public DummyEntityAsset(string name, uint id, Vector3 position)
            : base(name, AssetType.SimpleObject, BaseAssetType.Static, position)
        {
            assetID = id;
        }

        public override bool DontRender => false;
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
        public void InvalidatePipelineStateCache() => Events.Add(nameof(InvalidatePipelineStateCache));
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
            EventSendBFBB = EventBFBB.Drivenby,
            TargetAsset = targetAssetId
        };

    // 1. DTRK UV seam splitting tests

    [Fact]
    public void DtrkBuildGeometry_DuplicatesSharedVerticesWhenUVsDifferAcrossAllCorners()
    {
        WireVector[] sourceVertices =
        [
            new WireVector { X = 0f, Y = 0f, Z = 0f },
            new WireVector { X = 1f, Y = 0f, Z = 0f },
            new WireVector { X = 0f, Y = 1f, Z = 0f },
            new WireVector { X = 1f, Y = 1f, Z = 0f },
        ];

        DashTrackTriangle[] sourceTriangles =
        [
            new DashTrackTriangle
            {
                Vertex1 = 0, U1 = 0.0f, V1 = 0.0f,
                Vertex2 = 1, U2 = 0.5f, V2 = 0.0f,
                Vertex3 = 2, U3 = 0.0f, V3 = 0.5f,
            },
            // Shares vertex 1 (different U), vertex 2 (different V), and vertex 0 (different U & V)
            new DashTrackTriangle
            {
                Vertex1 = 1, U1 = 1.0f, V1 = 0.0f,
                Vertex2 = 2, U2 = 0.0f, V2 = 1.0f,
                Vertex3 = 0, U3 = 0.25f, V3 = 0.75f,
            },
        ];

        var (vertices, triangles, bbox) = DtrkRenderAdapter.BuildGeometry(sourceVertices, sourceTriangles);

        Assert.Equal(7, vertices.Count); // 4 original + 3 seam splits
        Assert.Equal(2, triangles.Count);

        // First triangle uses original indices 0, 1, 2
        Assert.Equal((ushort)0, triangles[0].vertex1);
        Assert.Equal((ushort)1, triangles[0].vertex2);
        Assert.Equal((ushort)2, triangles[0].vertex3);

        // Second triangle uses duplicated indices 4, 5, 6 with updated UVs and matching positions
        Assert.Equal((ushort)4, triangles[1].vertex1);
        Assert.Equal((ushort)5, triangles[1].vertex2);
        Assert.Equal((ushort)6, triangles[1].vertex3);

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
        WireVector[] sourceVertices =
        [
            new WireVector { X = 0f, Y = 0f, Z = 0f },
            new WireVector { X = 1f, Y = 0f, Z = 0f },
            new WireVector { X = 0f, Y = 1f, Z = 0f },
            new WireVector { X = 1f, Y = 1f, Z = 0f },
        ];

        DashTrackTriangle[] sourceTriangles =
        [
            new DashTrackTriangle
            {
                Vertex1 = 0, U1 = 0f, V1 = 0f,
                Vertex2 = 1, U2 = 1f, V2 = 0f,
                Vertex3 = 2, U3 = 0f, V3 = 1f,
            },
            new DashTrackTriangle
            {
                Vertex1 = 1, U1 = 1f, V1 = 0f,
                Vertex2 = 3, U2 = 1f, V2 = 1f,
                Vertex3 = 2, U3 = 0f, V3 = 1f,
            },
        ];

        var (vertices, triangles, _) = DtrkRenderAdapter.BuildGeometry(sourceVertices, sourceTriangles);

        Assert.Equal(4, vertices.Count);
        Assert.Equal((ushort)1, triangles[1].vertex1);
        Assert.Equal((ushort)3, triangles[1].vertex2);
        Assert.Equal((ushort)2, triangles[1].vertex3);
    }

    // 2. Cyclic Drivenby chains in LocalWorld

    [Fact]
    public void LocalWorld_DirectSelfCycle_TerminatesSafelyAcrossEntityPlatSimpAndPickupAdapters()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            var context = new DictionaryArchiveContext();

            var entity = new DummyEntityAsset("SELF_ENTITY", 0x1001, new Vector3(1f, 2f, 3f));
            entity.Links = [CreateDrivenByLink(entity.assetID)];
            context.Add(entity);

            var simp = new AssetSIMP("SELF_SIMP", new Vector3(4f, 5f, 6f), AssetTemplate.Null) { assetID = 0x1002 };
            simp.Links = [CreateDrivenByLink(simp.assetID)];
            context.Add(simp);

            var plat = new AssetPLAT("SELF_PLAT", new Vector3(7f, 8f, 9f), AssetTemplate.Null) { assetID = 0x1003 };
            plat.Links = [CreateDrivenByLink(plat.assetID)];
            context.Add(plat);

            var pkup = new AssetPKUP("SELF_PKUP", GameVersion.BFBB, new Vector3(10f, 11f, 12f), AssetTemplate.Null) { assetID = 0x1004 };
            pkup.Links = [CreateDrivenByLink(pkup.assetID)];
            context.Add(pkup);

            var entityAdapter = EntityRenderAdapter.Create(entity, archiveContext: context);
            var simpAdapter = EntityRenderAdapter.Create(simp, archiveContext: context);
            var platAdapter = EntityRenderAdapter.Create(plat, archiveContext: context);
            var pkupAdapter = EntityRenderAdapter.Create(pkup, archiveContext: context);

            entityAdapter.CalculateTransformation(null);
            simpAdapter.CalculateTransformation(null);
            platAdapter.CalculateTransformation(null);
            pkupAdapter.CalculateTransformation(null);

            Assert.True(float.IsFinite(entityAdapter.LocalWorld().M41));
            Assert.True(float.IsFinite(simpAdapter.LocalWorld().M41));
            Assert.True(float.IsFinite(platAdapter.LocalWorld().M41));
            Assert.True(float.IsFinite(pkupAdapter.LocalWorld().M41));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void LocalWorld_MultiNodeCycleAcrossEntityPlatAndSimp_TerminatesSafely()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            var context = new DictionaryArchiveContext();

            var entity = new DummyEntityAsset("CYCLE_ENTITY", 0x2001, new Vector3(1f, 0f, 0f));
            var plat = new AssetPLAT("CYCLE_PLAT", new Vector3(2f, 0f, 0f), AssetTemplate.Null) { assetID = 0x2002 };
            var simp = new AssetSIMP("CYCLE_SIMP", new Vector3(3f, 0f, 0f), AssetTemplate.Null) { assetID = 0x2003 };

            // Cycle: entity -> plat -> simp -> entity
            entity.Links = [CreateDrivenByLink(plat.assetID)];
            plat.Links = [CreateDrivenByLink(simp.assetID)];
            simp.Links = [CreateDrivenByLink(entity.assetID)];

            context.Add(entity);
            context.Add(plat);
            context.Add(simp);

            var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
            var entityAdapter = EntityRenderAdapter.Create(entity, assetRenderer, context);
            var platAdapter = EntityRenderAdapter.Create(plat, assetRenderer, context);
            var simpAdapter = EntityRenderAdapter.Create(simp, assetRenderer, context);

            entityAdapter.CalculateTransformation(null);
            platAdapter.CalculateTransformation(null);
            simpAdapter.CalculateTransformation(null);

            Matrix entityWorld = entityAdapter.LocalWorld();
            Matrix platWorld = platAdapter.LocalWorld();
            Matrix simpWorld = simpAdapter.LocalWorld();

            Assert.True(float.IsFinite(entityWorld.M41) && float.IsFinite(entityWorld.M42) && float.IsFinite(entityWorld.M43));
            Assert.True(float.IsFinite(platWorld.M41) && float.IsFinite(platWorld.M42) && float.IsFinite(platWorld.M43));
            Assert.True(float.IsFinite(simpWorld.M41) && float.IsFinite(simpWorld.M42) && float.IsFinite(simpWorld.M43));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    // 3. EntityRenderAdapterHelpers.TryResolveMovePointWithRadius backtracking

    [Fact]
    public void TryResolveMovePointWithRadius_BacktracksToLaterSiblingWhenFirstBranchMisses()
    {
        var context = new DictionaryArchiveContext();

        var root = new AssetMVPT("MVPT_ROOT", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            assetID = 0x3001,
            ZoneRadius = -1f,
            NextMovePoints = [new AssetID(0x3002), new AssetID(0x3003)]
        };
        var deadEndBranch = new AssetMVPT("MVPT_DEADEND", new Vector3(1f, 0f, 0f), GameVersion.BFBB, AssetTemplate.Null)
        {
            assetID = 0x3002,
            ZoneRadius = -1f,
            NextMovePoints = [new AssetID(0x3004)]
        };
        var deadEndLeaf = new AssetMVPT("MVPT_DEADEND_LEAF", new Vector3(2f, 0f, 0f), GameVersion.BFBB, AssetTemplate.Null)
        {
            assetID = 0x3004,
            ZoneRadius = -1f,
            NextMovePoints = [new AssetID(0x3001)] // back-edge cycle to root
        };
        var matchingSibling = new AssetMVPT("MVPT_MATCH", new Vector3(5f, 0f, 0f), GameVersion.BFBB, AssetTemplate.Null)
        {
            assetID = 0x3003,
            ZoneRadius = 4.5f,
            NextMovePoints = []
        };

        context.Add(root);
        context.Add(deadEndBranch);
        context.Add(deadEndLeaf);
        context.Add(matchingSibling);

        bool found = EntityRenderAdapterHelpers.TryResolveMovePointWithRadius(
            context,
            root.assetID,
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

        var root = new AssetMVPT("MVPT_A", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            assetID = 0x3101,
            ZoneRadius = -1f,
            NextMovePoints = [new AssetID(0x3102)]
        };
        var child = new AssetMVPT("MVPT_B", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            assetID = 0x3102,
            ZoneRadius = -1f,
            NextMovePoints = [new AssetID(0x3101)]
        };

        context.Add(root);
        context.Add(child);

        bool found = EntityRenderAdapterHelpers.TryResolveMovePointWithRadius(
            context,
            root.assetID,
            out Vector3 position,
            out float zoneRadius);

        Assert.False(found);
        Assert.Equal(Vector3.Zero, position);
        Assert.Equal(0f, zoneRadius);
    }

    // 4. DynaInPickupRenderAdapter.ShouldDraw visibility & selection combinations

    [Theory]
    [InlineData(true, true, true, true)]    // selected overrides invisible & hidden
    [InlineData(true, false, true, true)]   // selected overrides hidden
    [InlineData(true, true, false, true)]   // selected overrides invisible
    [InlineData(false, true, false, false)] // invisible hides unselected
    [InlineData(false, false, true, false)] // Visibility.IsHidden hides unselected
    [InlineData(false, true, true, false)]  // both invisible & hidden hide unselected
    [InlineData(false, false, false, true)] // visible, not hidden, inside frustum -> draws
    public void DynaInPickup_ShouldDraw_HonorsSelectionInvisibilityAndVisibilityState(
        bool isSelected,
        bool isInvisible,
        bool isTypeHidden,
        bool expected)
    {
        var visibility = new AssetVisibilityState();
        visibility.SetHidden(DynamicKind.INPickup, isTypeHidden);

        var renderer = CreateHeadlessRenderer(visibility);
        var pickup = new DynaGObjectInPickup("IN_PICKUP", Vector3.Zero, AssetTemplate.Null)
        {
            isSelected = isSelected,
            isInvisible = isInvisible
        };

        var adapter = new DynaInPickupRenderAdapter(pickup);
        adapter.CalculateTransformation(renderer);

        Assert.Equal(expected, adapter.ShouldDraw(renderer));
    }

    // 5. DynaPointer & DynaSpringBoard shape parity + WidgetMeshRenderer selection-color precedence

    [Fact]
    public void DynaPointerAndDynaSpringBoard_UsePyramidGeometryForPickingAndBoundsParity()
    {
        var renderer = CreateHeadlessRenderer();

        var pointer = new DynaPointer("TEST_POINTER", Vector3.Zero);
        var pointerAdapter = new DynaPointerRenderAdapter(pointer);
        pointerAdapter.CalculateTransformation(renderer);

        Assert.Same(renderer.pyramidVertices, pointerAdapter.GetVertexSource(renderer));
        Assert.Same(renderer.pyramidTriangles, pointerAdapter.GetTriangleSource(renderer));

        // Pyramid base is at Z=-0.5 and apex is at (0, 0, +0.5).
        // A ray along +X at (Y=0.4, Z=0.4) hits a unit cube (X in [-0.5, 0.5]) but misses the pyramid (width 0.1 at Z=0.4).
        var cubeOnlyCornerRay = new Ray(new Vector3(-5f, 0.4f, 0.4f), Vector3.UnitX);
        // A ray along +X through (Y=0, Z=0) hits the pyramid side at X=-0.25 (distance 4.75), vs cube at X=-0.5 (distance 4.5).
        var centerRay = new Ray(new Vector3(-5f, 0f, 0f), Vector3.UnitX);

        Assert.Null(pointerAdapter.GetIntersectionPosition(renderer, cubeOnlyCornerRay));
        float? pointerHit = pointerAdapter.GetIntersectionPosition(renderer, centerRay);
        Assert.NotNull(pointerHit);
        Assert.Equal(4.75f, pointerHit.Value, precision: 4);

        var springBoard = new DynaCObjectSpringBoard("TEST_SPRINGBOARD", Vector3.Zero);
        var springBoardAdapter = new DynaSpringBoardRenderAdapter(springBoard);
        springBoardAdapter.CalculateTransformation(renderer);

        Assert.Same(renderer.pyramidVertices, springBoardAdapter.GetVertexSource(renderer));
        Assert.Same(renderer.pyramidTriangles, springBoardAdapter.GetTriangleSource(renderer));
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

        // 7 input vertices + 2*2 stitch vertices = 11 vertices
        Assert.Equal(11, decoded.Count);
        Assert.Equal(decoded.Count, vertexListG.Count);
        Assert.Equal(11, triangleListOffset);

        // All degenerate bridge triangles from the two 0x8000 restarts are filtered out,
        // leaving 2 triangles from strip 1 + 1 triangle from strip 2.
        Assert.Equal(3, triangleList.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), triangleList[0]); // localIndex 2 (even): (0, 1, 2)
        Assert.Equal(new PickingTriangle(0, 2, 1, 3), triangleList[1]); // localIndex 3 (odd):  (2, 1, 3)
        Assert.Equal(new PickingTriangle(0, 8, 9, 10), triangleList[2]); // localIndex 10 (even): (8, 9, 10)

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
        // Leading 0x8000 on vertex 0 (when vertexList.Count == 0) must not throw,
        // and consecutive 0x8000 on vertex 1 inserts 2 stitch copies of vertex 0.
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

        // [V0, V0, V0, V1, V2]
        Assert.Equal(5, decoded.Count);
        Assert.Equal(5, vertexListG.Count);
        Assert.Equal(5, triangleListOffset);

        PickingTriangle tri = Assert.Single(triangleList);
        Assert.Equal(new PickingTriangle(0, 2, 3, 4), tri);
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

        Assert.Equal(10, decoded0.Count);
        Assert.Equal(3, decoded1.Count);
        Assert.Equal(13, vertexListG.Count);
        Assert.Equal(13, triangleListOffset);
        Assert.Equal(3, triangleList.Count);

        // Atomic 1's single triangle must index directly into [10, 11, 12]
        PickingTriangle atomic1Tri = triangleList[2];
        Assert.Equal(new PickingTriangle(0, 10, 11, 12), atomic1Tri);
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
}
