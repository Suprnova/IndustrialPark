using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class MinfPropertyPropagationTests
{
    private static readonly List<Vector3> UnitCubeVertices =
    [
        new(-0.5f, -0.5f, -0.5f),
        new(0.5f, -0.5f, -0.5f),
        new(-0.5f, 0.5f, -0.5f),
        new(0.5f, 0.5f, -0.5f),
        new(-0.5f, -0.5f, 0.5f),
        new(0.5f, -0.5f, 0.5f),
        new(-0.5f, 0.5f, 0.5f),
        new(0.5f, 0.5f, 0.5f)
    ];

    private sealed class RecordingRenderContext : IRenderContext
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
        public List<Vector3> CubeVertices => UnitCubeVertices;
        public List<Triangle> CubeTriangles => [];

        public List<IAssetRenderAdapter> RecalculatedAdapters { get; } = [];
        public Action<IAssetRenderAdapter> OnCalculateTransformation { get; set; }

        public void CalculateTransformation(IAssetRenderAdapter adapter)
        {
            if (adapter == null)
                return;

            RecalculatedAdapters.Add(adapter);
            OnCalculateTransformation?.Invoke(adapter);
        }

        public void CalculateTransformation(IRenderableAsset asset) { }
        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> setupAction) { }
    }

    private static (Archive Archive, AssetRenderer Renderer, RecordingRenderContext Context, SharpRenderer SharpRenderer) CreateHarness(
        GameVersion game = GameVersion.BFBB,
        Func<uint, IEnumerable<AssetHost>> findWhoTargets = null)
    {
        var archive = new Archive(
            Platform.GameCube,
            game,
            DateTime.UtcNow,
            "MINF_PROPAGATION_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        archive.AddLayer(LayerType.Default);

        var context = new RecordingRenderContext();
        var renderer = new AssetRenderer(context, findWhoTargets: findWhoTargets);
        var sharpRenderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        sharpRenderer.Assets = renderer;
        typeof(SharpRenderer)
            .GetField("_widgetRenderer", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(sharpRenderer, new WidgetMeshRenderer { CubeVertices = UnitCubeVertices });
        context.OnCalculateTransformation = adapter => adapter.CalculateTransformation(sharpRenderer);

        renderer.RegisterSubscriptions(archive);
        return (archive, renderer, context, sharpRenderer);
    }

    private static AssetMINF CreateLegacyMinf(string name, GameVersion game, string scaleValue)
    {
        var minf = new AssetMINF(name);
        minf.SetGame(game);
        minf.Parameters =
        [
            new MinfParam
            {
                Type_Enum = EMinfParamType.ScaleModel,
                Value = scaleValue
            }
        ];
        return minf;
    }

    private static ModelInfoAsset CreateEvilHopMinf(string name, string scaleValue)
    {
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name
        };
        minf.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = scaleValue
        });
        return minf;
    }

    private static AssetSIMP CreateLegacySimpleObject(string name, uint modelId, GameVersion game = GameVersion.BFBB)
    {
        var simp = new AssetSIMP(name, Vector3.Zero, AssetTemplate.Simple_Object);
        simp.SetGame(game);
        simp.Model = modelId;
        return simp;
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

    [Fact]
    public void LegacyMinf_PropertyEdit_RecalculatesDependentEntityTransformAndBoundingBox()
    {
        var (archive, renderer, context, _) = CreateHarness(GameVersion.BFBB);
        using var _r = renderer;
        using var _a = archive;

        var legacyMinf = CreateLegacyMinf("HERO_LEGACY.MINF", GameVersion.BFBB, "{ 1.0, 1.0, 1.0 }");
        var minfHost = AssetHost.FromLegacy(legacyMinf, Platform.GameCube);
        var legacyEntity = CreateLegacySimpleObject("HERO_LEGACY_SIMP", minfHost.AssetID);
        var legacyEntityHost = AssetHost.FromLegacy(legacyEntity, Platform.GameCube);
        var evilEntityHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("HERO_EVIL_SIMP", minfHost.AssetID),
            GameVersion.BFBB,
            Platform.GameCube);

        archive.AddNewAssetHost(minfHost, 0);
        archive.AddNewAssetHost(legacyEntityHost, 0);
        archive.AddNewAssetHost(evilEntityHost, 0);

        Assert.Equal(1, renderer.GetActiveSubscriptionCount(minfHost.AssetID));
        Assert.True(renderer.TryGetRenderAdapter(legacyEntityHost.AssetID, out var legacyAdapter));
        Assert.True(renderer.TryGetPickAdapter(legacyEntityHost.AssetID, out var legacyPick));
        Assert.True(renderer.TryGetRenderAdapter(evilEntityHost.AssetID, out var evilAdapter));
        Assert.True(renderer.TryGetPickAdapter(evilEntityHost.AssetID, out var evilPick));

        Assert.Equal(1f, legacyAdapter.World.M11, 4);
        Assert.Equal(1f, evilAdapter.World.M11, 4);
        BoundingBox initialLegacyBox = legacyPick.GetBoundingBox();
        BoundingBox initialEvilBox = evilPick.GetBoundingBox();
        Assert.Equal(0.25f, initialLegacyBox.Maximum.X, 4);
        Assert.Equal(0.25f, initialEvilBox.Maximum.X, 4);

        context.RecalculatedAdapters.Clear();

        legacyMinf.Parameters =
        [
            new MinfParam
            {
                Type_Enum = EMinfParamType.ScaleModel,
                Value = "{ 3.0, 2.0, 4.0 }"
            }
        ];
        legacyMinf.InvokePropertyChanged(false);

        Assert.Contains(legacyAdapter, context.RecalculatedAdapters);
        Assert.Contains(evilAdapter, context.RecalculatedAdapters);

        Assert.Equal(3f, legacyAdapter.World.M11, 4);
        Assert.Equal(2f, legacyAdapter.World.M22, 4);
        Assert.Equal(4f, legacyAdapter.World.M33, 4);
        Assert.Equal(3f, evilAdapter.World.M11, 4);
        Assert.Equal(2f, evilAdapter.World.M22, 4);
        Assert.Equal(4f, evilAdapter.World.M33, 4);

        BoundingBox updatedLegacyBox = legacyPick.GetBoundingBox();
        BoundingBox updatedEvilBox = evilPick.GetBoundingBox();
        Assert.Equal(0.75f, updatedLegacyBox.Maximum.X, 4);
        Assert.Equal(0.50f, updatedLegacyBox.Maximum.Y, 4);
        Assert.Equal(1.00f, updatedLegacyBox.Maximum.Z, 4);
        Assert.Equal(0.75f, updatedEvilBox.Maximum.X, 4);
        Assert.Equal(0.50f, updatedEvilBox.Maximum.Y, 4);
        Assert.Equal(1.00f, updatedEvilBox.Maximum.Z, 4);
    }

    [Fact]
    public void EvilHopMinf_PropertyEdit_RecalculatesDependentEntityTransformAndBoundingBox()
    {
        var (archive, renderer, context, _) = CreateHarness(GameVersion.BFBB);
        using var _r = renderer;
        using var _a = archive;

        var evilMinf = CreateEvilHopMinf("HERO_EVIL.MINF", "{ 1.0, 1.0, 1.0 }");
        var minfHost = AssetHost.FromEvilHop(evilMinf, GameVersion.BFBB, Platform.GameCube);
        var evilEntityHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("EVIL_DEP_SIMP", minfHost.AssetID),
            GameVersion.BFBB,
            Platform.GameCube);
        var legacyEntityHost = AssetHost.FromLegacy(
            CreateLegacySimpleObject("LEG_DEP_SIMP", minfHost.AssetID),
            Platform.GameCube);

        archive.AddNewAssetHost(minfHost, 0);
        archive.AddNewAssetHost(evilEntityHost, 0);
        archive.AddNewAssetHost(legacyEntityHost, 0);

        Assert.Equal(1, renderer.GetActiveSubscriptionCount(minfHost.AssetID));
        Assert.True(renderer.TryGetRenderAdapter(evilEntityHost.AssetID, out var evilAdapter));
        Assert.True(renderer.TryGetPickAdapter(evilEntityHost.AssetID, out var evilPick));
        Assert.True(renderer.TryGetRenderAdapter(legacyEntityHost.AssetID, out var legacyAdapter));
        Assert.True(renderer.TryGetPickAdapter(legacyEntityHost.AssetID, out var legacyPick));

        Assert.Equal(1f, evilAdapter.World.M11, 4);
        Assert.Equal(0.25f, evilPick.GetBoundingBox().Maximum.X, 4);

        context.RecalculatedAdapters.Clear();

        evilMinf.Parameters[0].Value = "{ 2.0, 5.0, 3.0 }";
        minfHost.NotifyAssetChanged();

        Assert.Contains(evilAdapter, context.RecalculatedAdapters);
        Assert.Contains(legacyAdapter, context.RecalculatedAdapters);

        Assert.Equal(2f, evilAdapter.World.M11, 4);
        Assert.Equal(5f, evilAdapter.World.M22, 4);
        Assert.Equal(3f, evilAdapter.World.M33, 4);
        Assert.Equal(2f, legacyAdapter.World.M11, 4);
        Assert.Equal(5f, legacyAdapter.World.M22, 4);
        Assert.Equal(3f, legacyAdapter.World.M33, 4);

        BoundingBox updatedEvilBox = evilPick.GetBoundingBox();
        BoundingBox updatedLegacyBox = legacyPick.GetBoundingBox();
        Assert.Equal(0.50f, updatedEvilBox.Maximum.X, 4);
        Assert.Equal(1.25f, updatedEvilBox.Maximum.Y, 4);
        Assert.Equal(0.75f, updatedEvilBox.Maximum.Z, 4);
        Assert.Equal(0.50f, updatedLegacyBox.Maximum.X, 4);
        Assert.Equal(1.25f, updatedLegacyBox.Maximum.Y, 4);
        Assert.Equal(0.75f, updatedLegacyBox.Maximum.Z, 4);
    }

    [Theory]
    [InlineData(GameVersion.Incredibles, true)]
    [InlineData(GameVersion.ROTU, true)]
    [InlineData(GameVersion.BFBB, false)]
    public void Minf_NameAliasMatching_RespectsGameVersion(GameVersion game, bool expectAliasMatch)
    {
        var (archive, renderer, context, _) = CreateHarness(game);
        using var _r = renderer;
        using var _a = archive;

        const string minfName = "ALIAS_HERO.MINF";
        uint aliasId = new AssetID("ALIAS_HERO");

        var evilMinf = CreateEvilHopMinf(minfName, "{ 1.0, 1.0, 1.0 }");
        var minfHost = AssetHost.FromEvilHop(evilMinf, game, Platform.GameCube);
        Assert.NotEqual(minfHost.AssetID, aliasId);

        var aliasDependentHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("ALIAS_DEP_SIMP", aliasId),
            game,
            Platform.GameCube);

        archive.AddNewAssetHost(minfHost, 0);
        archive.AddNewAssetHost(aliasDependentHost, 0);

        Assert.True(renderer.TryGetRenderAdapter(aliasDependentHost.AssetID, out var dependentAdapter));
        context.RecalculatedAdapters.Clear();

        evilMinf.Parameters[0].Value = "{ 4.0, 4.0, 4.0 }";
        minfHost.NotifyAssetChanged();

        if (expectAliasMatch)
        {
            Assert.Contains(dependentAdapter, context.RecalculatedAdapters);
            Assert.Equal(4f, dependentAdapter.World.M11, 4);
        }
        else
        {
            Assert.Empty(context.RecalculatedAdapters);
            Assert.Equal(1f, dependentAdapter.World.M11, 4);
        }
    }

    [Fact]
    public void Minf_PauseMatrixRecalculation_SuppressesRecalculationDuringBulkLoads()
    {
        var (archive, renderer, context, _) = CreateHarness(GameVersion.BFBB);
        using var _r = renderer;
        using var _a = archive;

        var evilMinf = CreateEvilHopMinf("PAUSE_TEST.MINF", "{ 1.0, 1.0, 1.0 }");
        var minfHost = AssetHost.FromEvilHop(evilMinf, GameVersion.BFBB, Platform.GameCube);
        var entityHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("PAUSE_DEP_SIMP", minfHost.AssetID),
            GameVersion.BFBB,
            Platform.GameCube);

        archive.AddNewAssetHost(minfHost, 0);
        archive.AddNewAssetHost(entityHost, 0);

        Assert.True(renderer.TryGetRenderAdapter(entityHost.AssetID, out var adapter));
        context.RecalculatedAdapters.Clear();

        renderer.PauseMatrixRecalculation = true;
        evilMinf.Parameters[0].Value = "{ 5.0, 5.0, 5.0 }";
        minfHost.NotifyAssetChanged();

        Assert.Empty(context.RecalculatedAdapters);
        Assert.Equal(1f, adapter.World.M11, 4);

        renderer.PauseMatrixRecalculation = false;
        minfHost.NotifyAssetChanged();

        Assert.Single(context.RecalculatedAdapters, a => ReferenceEquals(a, adapter));
        Assert.Equal(5f, adapter.World.M11, 4);
    }

    [Fact]
    public void Minf_CustomFindWhoTargets_InvokedOnPropertyEdit()
    {
        AssetHost targetHost = null;
        var queriedIds = new List<uint>();

        var (archive, renderer, context, _) = CreateHarness(
            GameVersion.BFBB,
            findWhoTargets: id =>
            {
                queriedIds.Add(id);
                return targetHost != null ? [targetHost] : [];
            });
        using var _r = renderer;
        using var _a = archive;

        var evilMinf = CreateEvilHopMinf("CUSTOM_FIND.MINF", "{ 1.0, 1.0, 1.0 }");
        var minfHost = AssetHost.FromEvilHop(evilMinf, GameVersion.BFBB, Platform.GameCube);
        targetHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("CUSTOM_FIND_SIMP", minfHost.AssetID),
            GameVersion.BFBB,
            Platform.GameCube);

        archive.AddNewAssetHost(minfHost, 0);
        archive.AddNewAssetHost(targetHost, 0);

        Assert.True(renderer.TryGetRenderAdapter(targetHost.AssetID, out var adapter));
        queriedIds.Clear();
        context.RecalculatedAdapters.Clear();

        evilMinf.Parameters[0].Value = "{ 2.5, 2.5, 2.5 }";
        minfHost.NotifyAssetChanged();

        Assert.Single(queriedIds, id => id == minfHost.AssetID);
        Assert.Single(context.RecalculatedAdapters, a => ReferenceEquals(a, adapter));
        Assert.Equal(2.5f, adapter.World.M11, 4);
    }

    [Fact]
    public void Minf_HostRemoval_UnsubscribesPropertyListenersForLegacyAndEvilHop()
    {
        var (archive, renderer, context, _) = CreateHarness(GameVersion.BFBB);
        using var _r = renderer;
        using var _a = archive;

        var legacyMinf = CreateLegacyMinf("REMOVE_LEG.MINF", GameVersion.BFBB, "{ 1.0, 1.0, 1.0 }");
        var legacyMinfHost = AssetHost.FromLegacy(legacyMinf, Platform.GameCube);
        var legacyDepHost = AssetHost.FromLegacy(
            CreateLegacySimpleObject("REMOVE_LEG_SIMP", legacyMinfHost.AssetID),
            Platform.GameCube);

        var evilMinf = CreateEvilHopMinf("REMOVE_EVIL.MINF", "{ 1.0, 1.0, 1.0 }");
        var evilMinfHost = AssetHost.FromEvilHop(evilMinf, GameVersion.BFBB, Platform.GameCube);
        var evilDepHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("REMOVE_EVIL_SIMP", evilMinfHost.AssetID),
            GameVersion.BFBB,
            Platform.GameCube);

        archive.AddNewAssetHost(legacyMinfHost, 0);
        archive.AddNewAssetHost(legacyDepHost, 0);
        archive.AddNewAssetHost(evilMinfHost, 0);
        archive.AddNewAssetHost(evilDepHost, 0);

        Assert.Equal(1, renderer.GetActiveSubscriptionCount(legacyMinfHost.AssetID));
        Assert.Equal(1, renderer.GetActiveSubscriptionCount(evilMinfHost.AssetID));

        archive.RemoveAsset(legacyMinfHost.AssetID);
        archive.RemoveAsset(evilMinfHost.AssetID);

        Assert.Equal(0, renderer.GetActiveSubscriptionCount(legacyMinfHost.AssetID));
        Assert.Equal(0, renderer.GetActiveSubscriptionCount(evilMinfHost.AssetID));

        context.RecalculatedAdapters.Clear();

        legacyMinf.Parameters = [new MinfParam { Type_Enum = EMinfParamType.ScaleModel, Value = "{ 9.0, 9.0, 9.0 }" }];
        legacyMinf.InvokePropertyChanged(false);
        evilMinf.Parameters[0].Value = "{ 9.0, 9.0, 9.0 }";
        evilMinfHost.NotifyAssetChanged();

        Assert.Empty(context.RecalculatedAdapters);
    }

    [Fact]
    public void Minf_ArchiveUnregisterAndRendererDispose_DetachPropertyListeners()
    {
        var (archive, renderer, context, _) = CreateHarness(GameVersion.BFBB);
        using var _a = archive;

        var legacyMinf = CreateLegacyMinf("UNREG_LEG.MINF", GameVersion.BFBB, "{ 1.0, 1.0, 1.0 }");
        var legacyMinfHost = AssetHost.FromLegacy(legacyMinf, Platform.GameCube);
        var evilMinf = CreateEvilHopMinf("UNREG_EVIL.MINF", "{ 1.0, 1.0, 1.0 }");
        var evilMinfHost = AssetHost.FromEvilHop(evilMinf, GameVersion.BFBB, Platform.GameCube);
        var depHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("UNREG_DEP_SIMP", evilMinfHost.AssetID),
            GameVersion.BFBB,
            Platform.GameCube);

        archive.AddNewAssetHost(legacyMinfHost, 0);
        archive.AddNewAssetHost(evilMinfHost, 0);
        archive.AddNewAssetHost(depHost, 0);

        Assert.Equal(1, renderer.GetActiveSubscriptionCount(legacyMinfHost.AssetID));
        Assert.Equal(1, renderer.GetActiveSubscriptionCount(evilMinfHost.AssetID));

        renderer.UnregisterSubscriptions(archive);

        Assert.Equal(0, renderer.GetActiveSubscriptionCount(legacyMinfHost.AssetID));
        Assert.Equal(0, renderer.GetActiveSubscriptionCount(evilMinfHost.AssetID));

        context.RecalculatedAdapters.Clear();
        legacyMinf.InvokePropertyChanged(false);
        evilMinfHost.NotifyAssetChanged();
        Assert.Empty(context.RecalculatedAdapters);

        // Re-register, add another MINF, and verify Dispose also detaches cleanly.
        renderer.RegisterSubscriptions(archive);
        var disposeMinf = CreateEvilHopMinf("DISPOSE_EVIL.MINF", "{ 1.0, 1.0, 1.0 }");
        var disposeMinfHost = AssetHost.FromEvilHop(disposeMinf, GameVersion.BFBB, Platform.GameCube);
        var disposeDepHost = AssetHost.FromEvilHop(
            CreateEvilHopSimpleObject("DISPOSE_DEP_SIMP", disposeMinfHost.AssetID),
            GameVersion.BFBB,
            Platform.GameCube);

        archive.AddNewAssetHost(disposeMinfHost, 0);
        archive.AddNewAssetHost(disposeDepHost, 0);
        Assert.Equal(1, renderer.GetActiveSubscriptionCount(disposeMinfHost.AssetID));

        renderer.Dispose();
        Assert.Equal(0, renderer.GetActiveSubscriptionCount(disposeMinfHost.AssetID));

        context.RecalculatedAdapters.Clear();
        disposeMinf.Parameters[0].Value = "{ 7.0, 7.0, 7.0 }";
        disposeMinfHost.NotifyAssetChanged();
        Assert.Empty(context.RecalculatedAdapters);
    }
}
