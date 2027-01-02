using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Rendering;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.Rendering;

[CollectionDefinition("SceneStateDefault", DisableParallelization = true)]
public class SceneStateDefaultCollection;

[Collection("SceneStateDefault")]
public class EvilHopAdapterSceneStateIsolationTests
{
    private sealed class RecordingModelAdapter : IModelResourceAdapter
    {
        private readonly RenderWareModelFile modelFile;
        private readonly bool specialBlend;
        private readonly ulong drawPasses;

        public RecordingModelAdapter(
            uint assetId,
            RenderWareModelFile modelFile = null,
            bool specialBlend = false,
            ulong drawPasses = 0)
        {
            AssetID = assetId;
            this.modelFile = modelFile;
            this.specialBlend = specialBlend;
            this.drawPasses = drawPasses;
        }

        public uint AssetID { get; }
        public object TargetAsset => this;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix => Matrix.Identity;

        public int DrawCount { get; private set; }
        public Vector4 LastDrawColor { get; private set; }

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected)
        {
            DrawCount++;
            LastDrawColor = color;
        }

        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => modelFile;
        public bool SpecialBlendMode(SharpRenderer renderer) => specialBlend;
        public void ApplyScale(Vector3 factor) { }
        ulong IModelResourceAdapter.GetDrawPasses(SharpRenderer renderer, HashSet<uint> visited) => drawPasses;
    }

    private static T CreateStub<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void SetField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static void SetAutoPropertyBackingField(object target, string propertyName, object value) =>
        SetField(target, $"<{propertyName}>k__BackingField", value);

    private static SharpRenderer CreateHeadlessRenderer(
        SceneStateService sceneState,
        AssetRenderer assetRenderer = null,
        AssetVisibilityState visibility = null,
        Vector3? cameraPosition = null)
    {
        var renderer = CreateStub<SharpRenderer>();

        var widgetRenderer = new WidgetMeshRenderer();
        var cube = WidgetShapes.Box();
        widgetRenderer.CubeVertices = cube.Vertices;
        widgetRenderer.CubeTriangles = cube.Triangles;

        var pyramid = WidgetShapes.Pyramid();
        widgetRenderer.PyramidVertices = pyramid.Vertices;
        widgetRenderer.PyramidTriangles = pyramid.Triangles;

        var sphere = WidgetShapes.Sphere(0.5f, 32, 16);
        widgetRenderer.SphereVertices = sphere.Vertices;
        widgetRenderer.SphereTriangles = sphere.Triangles;

        SetField(renderer, "_widgetRenderer", widgetRenderer);
        var resolvedVisibility = visibility ?? new AssetVisibilityState();
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.Visibility), resolvedVisibility);
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.SceneState), sceneState);
        renderer.Assets = assetRenderer ?? new AssetRenderer(renderer, resolvedVisibility, sceneState) { PauseMatrixRecalculation = true };
        renderer.Camera = new SharpCamera();
        if (cameraPosition.HasValue)
            renderer.Camera.SetPosition(cameraPosition.Value);
        renderer.frustum = new BoundingFrustum(Matrix.OrthoLH(2000f, 2000f, -2000f, 2000f));
        return renderer;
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

    private static (AssetHost host, INPickupDynamicAsset pickup) CreateInPickupHost(uint assetId, uint typeHash, Vector3 position)
    {
        var pickup = new INPickupDynamicAsset
        {
            Id = new AssetId(assetId),
            Name = $"IN_PICKUP_{assetId:X8}"
        };
        pickup.Physical.TypeHash = typeHash;
        pickup.Physical.Position = new NumVector3(position.X, position.Y, position.Z);
        var host = AssetHost.FromEvilHop(pickup, GameVersion.Incredibles, Platform.GameCube);
        return (host, pickup);
    }

    private static (AssetHost host, MovePointAsset mvpt) CreateMovePointHost(uint assetId, float arenaRadius = 5f)
    {
        var mvpt = new MovePointAsset
        {
            Id = new AssetId(assetId),
            Name = $"MVPT_{assetId:X8}",
            Position = NumVector3.Zero,
            ArenaRadius = arenaRadius
        };
        var host = AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube);
        return (host, mvpt);
    }

    [Fact]
    public void EvilHopInPickupDynaRenderAdapter_HonorsInjectedAndRendererSceneState_IsolatedFromDefault()
    {
        const uint typeHash = 0x7F100001u;
        const uint customPrimaryId = 0x7F100002u;
        const uint customPulseId = 0x7F100003u;
        const uint defaultPrimaryId = 0x7F100004u;
        const uint defaultPulseId = 0x7F100005u;

        var customPrimaryFile = CreateQuadModelFile(10f, 12f, -1f, 1f, 0f);
        var customPulseFile = CreateQuadModelFile(10f, 14f, -2f, 2f, 3f);
        var defaultPrimaryFile = CreateQuadModelFile(-12f, -10f, -1f, 1f, 0f);
        var defaultPulseFile = CreateQuadModelFile(-14f, -10f, -2f, 2f, 5f);

        var customPrimaryAdapter = new RecordingModelAdapter(customPrimaryId, customPrimaryFile, specialBlend: false, drawPasses: 0b0010UL);
        var customPulseAdapter = new RecordingModelAdapter(customPulseId, customPulseFile, specialBlend: false, drawPasses: 0b0100UL);
        var defaultPrimaryAdapter = new RecordingModelAdapter(defaultPrimaryId, defaultPrimaryFile, specialBlend: true, drawPasses: 0b1000UL);
        var defaultPulseAdapter = new RecordingModelAdapter(defaultPulseId, defaultPulseFile, specialBlend: true, drawPasses: 0b10000UL);

        var customSceneState = new SceneStateService { RenderBasedOnLodt = true };
        customSceneState.SetLodMaxDistance(customPrimaryId, 40f);
        customSceneState.SetLodMaxDistance(customPulseId, 80f);

        var customSource = new object();
        var defaultSource = new object();

        customSceneState.RegisterPickupTypeEntries(
            customSource,
            [new PickupTypeRenderEntry(typeHash, customPrimaryId, customPulseId, 0.2f, 0.4f, 0.6f)]);

        SceneStateService.Default.RegisterPickupTypeEntries(
            defaultSource,
            [new PickupTypeRenderEntry(typeHash, defaultPrimaryId, defaultPulseId, 0.9f, 0.8f, 0.7f)]);

        try
        {
            var customAssetRenderer = new AssetRenderer(sceneState: customSceneState) { PauseMatrixRecalculation = true };
            customAssetRenderer.AddModelAdapter(customPrimaryAdapter);
            customAssetRenderer.AddModelAdapter(customPulseAdapter);
            customAssetRenderer.AddModelAdapter(defaultPrimaryAdapter);
            customAssetRenderer.AddModelAdapter(defaultPulseAdapter);

            var customRenderer = CreateHeadlessRenderer(customSceneState, customAssetRenderer, cameraPosition: new Vector3(0f, 0f, 60f));

            var (host, pickup) = CreateInPickupHost(0x7F100010u, typeHash, Vector3.Zero);

            // 1. Factory wires assetRenderer.SceneState into EvilHopInPickupDynaRenderAdapter
            var factoryAdapter = Assert.IsType<EvilHopInPickupDynaRenderAdapter>(
                DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, customAssetRenderer, archiveContext: null));

            // 2. CollectReferencedModelIds resolves from customSceneState (even when renderer param is null)
            var collectedIds = new List<uint>();
            factoryAdapter.CollectReferencedModelIds(null, collectedIds);
            Assert.Equal([customPrimaryId, customPulseId], collectedIds);

            // 3. CalculateTransformation uses customSceneState models, ignoring SceneStateService.Default
            factoryAdapter.CalculateTransformation(customRenderer);
            var box = factoryAdapter.GetBoundingBox();
            Assert.Equal(10f, box.Minimum.X, 4);
            Assert.Equal(14f, box.Maximum.X, 4);
            Assert.Equal(3f, box.Maximum.Z, 4);

            // 4. ShouldDraw honors customSceneState LOD (max(40, 80) = 80; distance 60 <= 80 -> true, 90 > 80 -> false)
            Assert.True(factoryAdapter.ShouldDraw(customRenderer));
            customRenderer.Camera.SetPosition(new Vector3(0f, 0f, 90f));
            Assert.False(factoryAdapter.ShouldDraw(customRenderer));
            customRenderer.Camera.SetPosition(new Vector3(0f, 0f, 60f));

            // 5. GetDrawPasses resolves from customSceneState
            Assert.Equal(0b0110UL, factoryAdapter.GetDrawPasses(customRenderer));

            // 6. SpecialBlendMode resolves from customSceneState (false vs Default's true)
            Assert.False(factoryAdapter.SpecialBlendMode(customRenderer));

            // 7. Draw invokes custom primary + pulse models (not default models)
            factoryAdapter.Draw(customRenderer);
            Assert.Equal(1, customPrimaryAdapter.DrawCount);
            Assert.Equal(1, customPulseAdapter.DrawCount);
            Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 1f), customPulseAdapter.LastDrawColor);
            Assert.Equal(0, defaultPrimaryAdapter.DrawCount);
            Assert.Equal(0, defaultPulseAdapter.DrawCount);

            // 8. GetIntersectionPosition raycasts custom models and misses default models
            float? customHit = factoryAdapter.GetIntersectionPosition(
                customRenderer,
                new Ray(new Vector3(11f, 0f, 20f), new Vector3(0f, 0f, -1f)));
            Assert.NotNull(customHit);
            Assert.Equal(17f, customHit.Value, 4);
            Assert.Null(factoryAdapter.GetIntersectionPosition(
                customRenderer,
                new Ray(new Vector3(-11f, 0f, 20f), new Vector3(0f, 0f, -1f))));

            // 9. Adapter constructed without explicit sceneState still resolves via renderer.SceneState
            var rendererFallbackAdapter = new EvilHopInPickupDynaRenderAdapter(host, pickup);
            var fallbackIds = new List<uint>();
            rendererFallbackAdapter.CollectReferencedModelIds(customAssetRenderer, fallbackIds);
            Assert.Equal([customPrimaryId, customPulseId], fallbackIds);
            rendererFallbackAdapter.CalculateTransformation(customRenderer);
            Assert.Equal(10f, rendererFallbackAdapter.GetBoundingBox().Minimum.X, 4);
            Assert.False(rendererFallbackAdapter.SpecialBlendMode(customRenderer));
            Assert.Equal(0b0110UL, rendererFallbackAdapter.GetDrawPasses(customRenderer));

            // 10. Mutating SceneStateService.Default does not alter the isolated adapter,
            //     and default-bound adapter remains unaffected by customSceneState.
            SceneStateService.Default.UnregisterPickupTypeEntries(defaultSource);
            collectedIds.Clear();
            factoryAdapter.CollectReferencedModelIds(null, collectedIds);
            Assert.Equal([customPrimaryId, customPulseId], collectedIds);

            var defaultAdapter = new EvilHopInPickupDynaRenderAdapter(host, pickup);
            var defaultCollected = new List<uint>();
            defaultAdapter.CollectReferencedModelIds(null, defaultCollected);
            Assert.Empty(defaultCollected);
        }
        finally
        {
            customSceneState.UnregisterPickupTypeEntries(customSource);
            SceneStateService.Default.UnregisterPickupTypeEntries(defaultSource);
        }
    }

    [Fact]
    public void EvilHopMvptRenderAdapter_HonorsInjectedAndRendererSceneState_IsolatedFromDefault()
    {
        bool previousDefault = SceneStateService.Default.DrawMovePointsAsPoints;
        try
        {
            SceneStateService.Default.DrawMovePointsAsPoints = false;
            var customSceneState = new SceneStateService { DrawMovePointsAsPoints = true };

            var customAssetRenderer = new AssetRenderer(sceneState: customSceneState) { PauseMatrixRecalculation = true };
            var customRenderer = CreateHeadlessRenderer(customSceneState, customAssetRenderer);
            var defaultRenderer = CreateHeadlessRenderer(SceneStateService.Default);

            var (host, mvpt) = CreateMovePointHost(0x7F200001u, arenaRadius: 5f);

            // Factory passes assetRenderer.SceneState (DrawMovePointsAsPoints == true -> point/pyramid mode)
            var customAdapter = Assert.IsType<EvilHopMvptRenderAdapter>(
                DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, customAssetRenderer, archiveContext: null));
            // Default adapter (no injected sceneState) uses SceneStateService.Default (DrawMovePointsAsPoints == false -> sphere mode)
            var defaultAdapter = new EvilHopMvptRenderAdapter(host, mvpt);

            // IsWidget reflects respective SceneStateService
            Assert.False(customAdapter.IsWidget);
            Assert.True(defaultAdapter.IsWidget);

            // CalculateTransformation: custom uses pyramid bounds (~[-0.5, 0.5] in X), default uses sphere bounds ([-5, 5])
            customAdapter.CalculateTransformation(customRenderer);
            defaultAdapter.CalculateTransformation(defaultRenderer);

            Assert.True(customAdapter.GetBoundingBox().Maximum.X < 1f);
            Assert.Equal(5f, defaultAdapter.GetBoundingBox().Maximum.X, 4);

            // GetIntersectionPosition: ray at X = 3 hits 5-radius sphere (default) but misses pyramid (custom)
            var sphereOnlyRay = new Ray(new Vector3(3f, 0f, 10f), new Vector3(0f, 0f, -1f));
            Assert.Null(customAdapter.GetIntersectionPosition(customRenderer, sphereOnlyRay));
            Assert.NotNull(defaultAdapter.GetIntersectionPosition(defaultRenderer, sphereOnlyRay));

            // Adapter without explicit sceneState still respects renderer.SceneState during transform & raycast
            var rendererFallbackAdapter = new EvilHopMvptRenderAdapter(host, mvpt);
            rendererFallbackAdapter.CalculateTransformation(customRenderer);
            Assert.True(rendererFallbackAdapter.GetBoundingBox().Maximum.X < 1f);
            Assert.Null(rendererFallbackAdapter.GetIntersectionPosition(customRenderer, sphereOnlyRay));

            // Flip both flags to opposite states and verify isolation in reverse direction
            SceneStateService.Default.DrawMovePointsAsPoints = true;
            customSceneState.DrawMovePointsAsPoints = false;

            Assert.True(customAdapter.IsWidget);
            Assert.False(defaultAdapter.IsWidget);

            customAdapter.CalculateTransformation(customRenderer);
            defaultAdapter.CalculateTransformation(defaultRenderer);

            Assert.Equal(5f, customAdapter.GetBoundingBox().Maximum.X, 4);
            Assert.True(defaultAdapter.GetBoundingBox().Maximum.X < 1f);

            Assert.NotNull(customAdapter.GetIntersectionPosition(customRenderer, sphereOnlyRay));
            Assert.Null(defaultAdapter.GetIntersectionPosition(defaultRenderer, sphereOnlyRay));
        }
        finally
        {
            SceneStateService.Default.DrawMovePointsAsPoints = previousDefault;
        }
    }

    [Fact]
    public void EvilHopMovePointTransformAdapter_DirectFactoryAndGizmoManager_HonorPerInstanceSceneState()
    {
        bool previousDefault = SceneStateService.Default.DrawMovePointsAsPoints;
        try
        {
            SceneStateService.Default.DrawMovePointsAsPoints = false;
            var customSceneState = new SceneStateService { DrawMovePointsAsPoints = true };

            var (host, mvpt) = CreateMovePointHost(0x7F300001u, arenaRadius: 5f);

            // 1. Direct construction
            var directCustom = new EvilHopMovePointTransformAdapter(host, mvpt, customSceneState);
            var directDefault = new EvilHopMovePointTransformAdapter(host, mvpt);

            Assert.False(directCustom.CanScale);
            Assert.Equal(Vector3.One, directCustom.Scale);
            directCustom.Scale = new Vector3(10f);
            Assert.Equal(5f, mvpt.ArenaRadius, 4); // No-op when customSceneState.DrawMovePointsAsPoints == true

            Assert.True(directDefault.CanScale);
            Assert.Equal(new Vector3(5f), directDefault.Scale);

            // 2. DefaultAssetTransformAdapterFactory(customSceneState) vs DefaultAssetTransformAdapterFactory.Instance
            var customFactory = new DefaultAssetTransformAdapterFactory(customSceneState);
            var factoryCustom = customFactory.CreateTransformAdapter(host);
            var factoryDefault = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);

            Assert.False(factoryCustom.CanScale);
            Assert.True(factoryDefault.CanScale);

            // Flip both flags: customSceneState now allows scaling while Default blocks scaling
            SceneStateService.Default.DrawMovePointsAsPoints = true;
            customSceneState.DrawMovePointsAsPoints = false;

            Assert.True(directCustom.CanScale);
            Assert.True(factoryCustom.CanScale);
            Assert.False(directDefault.CanScale);
            Assert.False(factoryDefault.CanScale);

            factoryCustom.Scale = new Vector3(8f, 5f, 5f);
            Assert.Equal(8f, mvpt.ArenaRadius, 4);

            // 3. GizmoManager wired with a headless SharpRenderer automatically uses renderContext.SceneState
            var customRenderer = CreateHeadlessRenderer(customSceneState);
            Assert.Same(customSceneState, ((IRenderContext)customRenderer).SceneState);

            var gizmoManager = new GizmoManager(
                getSelectedHosts: () => [host],
                grid: Vector3.One,
                renderContext: customRenderer)
            {
                CurrentGizmoMode = GizmoMode.Scale
            };

            // Default is true (point mode), custom is false (sphere/scalable mode) -> Scale gizmos active
            var activeScaleGizmos = gizmoManager.UpdateActiveGizmos(new Vector3(0f, 0f, 20f), out _);
            Assert.NotNull(activeScaleGizmos);
            Assert.NotEmpty(activeScaleGizmos);

            // Flip custom to true (point mode) and Default to false -> Scale gizmos suppressed
            SceneStateService.Default.DrawMovePointsAsPoints = false;
            customSceneState.DrawMovePointsAsPoints = true;
            gizmoManager.InvalidatePlacementCache();

            var suppressedScaleGizmos = gizmoManager.UpdateActiveGizmos(new Vector3(0f, 0f, 20f), out _);
            Assert.Null(suppressedScaleGizmos);
        }
        finally
        {
            SceneStateService.Default.DrawMovePointsAsPoints = previousDefault;
        }
    }
}
