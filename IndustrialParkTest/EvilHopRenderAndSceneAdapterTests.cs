using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;
using EvilAsset = EvilHop.Assets.Asset;
using EvilLink = EvilHop.Assets.Link;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class EvilHopRenderAndSceneAdapterTests
{
    private sealed class HeadlessRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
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

        public List<IRenderableAsset> CalculatedTransformAssets { get; } = [];
        public List<IAssetRenderAdapter> CalculatedTransformAdapters { get; } = [];
        public List<Asset> CalculatedAssets { get; } = [];
        public List<ISetupableAsset> SetupAssets { get; } = [];
        public List<Action<SharpRenderer>> SetupActions { get; } = [];

        public void CalculateTransformation(IRenderableAsset asset) => CalculatedTransformAssets.Add(asset);

        public void CalculateTransformation(IAssetRenderAdapter adapter)
        {
            CalculatedTransformAdapters.Add(adapter);
            adapter.CalculateTransformation(null);
        }

        public void CalculateTransformation(Asset asset) => CalculatedAssets.Add(asset);

        public void SetupAsset(ISetupableAsset asset) => SetupAssets.Add(asset);

        public void SetupAsset(Action<SharpRenderer> action) => SetupActions.Add(action);
    }

    private sealed class StubPickAdapter : IAssetRenderAdapter, IAssetPickAdapter
    {
        private readonly float? hitDistance;

        public StubPickAdapter(AssetHost host, float? hitDistance)
        {
            Host = host;
            this.hitDistance = hitDistance;
        }

        public AssetHost Host { get; }
        public uint AssetID => Host.AssetID;
        public object TargetAsset => Host;
        public bool IsSelected => Host.IsSelected;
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
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => hitDistance;
        public BoundingBox GetBoundingBox() => new(Vector3.Zero, Vector3.One);
    }

    private sealed class StubPickAdapterFactory : IAssetAdapterFactory
    {
        private readonly Dictionary<uint, float?> hitDistances;

        public StubPickAdapterFactory(Dictionary<uint, float?> hitDistances)
        {
            this.hitDistances = hitDistances;
        }

        public IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext) =>
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(asset, assetRenderer, archiveContext);

        public IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter) =>
            DefaultAssetAdapterFactory.Instance.CreatePickAdapter(asset, renderAdapter);

        public IModelResourceAdapter CreateModelAdapter(Asset asset) =>
            DefaultAssetAdapterFactory.Instance.CreateModelAdapter(asset);

        public Action<SharpRenderer> CreateSetupAction(Asset asset) =>
            DefaultAssetAdapterFactory.Instance.CreateSetupAction(asset);

        public ISceneDescriptor CreateSceneDescriptor(Asset asset) =>
            DefaultAssetAdapterFactory.Instance.CreateSceneDescriptor(asset);

        public IAssetRenderAdapter CreateRenderAdapter(AssetHost host, AssetRenderer assetRenderer, IArchiveContext archiveContext) =>
            hitDistances.TryGetValue(host.AssetID, out float? d)
                ? new StubPickAdapter(host, d)
                : DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, assetRenderer, archiveContext);

        public IAssetPickAdapter CreatePickAdapter(AssetHost host, IAssetRenderAdapter renderAdapter) =>
            renderAdapter as IAssetPickAdapter ?? DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);

        public IModelResourceAdapter CreateModelAdapter(AssetHost host) =>
            DefaultAssetAdapterFactory.Instance.CreateModelAdapter(host);

        public Action<SharpRenderer> CreateSetupAction(AssetHost host) =>
            DefaultAssetAdapterFactory.Instance.CreateSetupAction(host);

        public ISceneDescriptor CreateSceneDescriptor(AssetHost host) =>
            DefaultAssetAdapterFactory.Instance.CreateSceneDescriptor(host);
    }

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: true,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetHost CreateEvilHopHost(AssetType assetType, GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        EvilAsset asset = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    private static AssetHost CreateEvilHopDynaHost(DynamicKind kind, GameVersion game = GameVersion.BFBB, short version = 1, Platform platform = Platform.GameCube)
    {
        DynamicAsset asset = EvilHopCodecParityFixtures.CreateDynamicAsset(kind, game, version, platform);
        return AssetHost.FromEvilHop(asset, game, platform);
    }

    [Theory]
    [InlineData(AssetType.Boulder, typeof(EvilHopBoulderEntityRenderAdapter))]
    [InlineData(AssetType.Button, typeof(EvilHopMotionEntityRenderAdapter))]
    [InlineData(AssetType.DestructibleObject, typeof(EvilHopEntityRenderAdapter))]
    [InlineData(AssetType.ElectricArcGenerator, typeof(EvilHopEntityRenderAdapter))]
    [InlineData(AssetType.Hangable, typeof(EvilHopEntityRenderAdapter))]
    [InlineData(AssetType.NPC, typeof(EvilHopNpcEntityRenderAdapter))]
    [InlineData(AssetType.Pendulum, typeof(EvilHopMotionEntityRenderAdapter))]
    [InlineData(AssetType.Pickup, typeof(EvilHopPickupEntityRenderAdapter))]
    [InlineData(AssetType.Platform, typeof(EvilHopPlatEntityRenderAdapter))]
    [InlineData(AssetType.Player, typeof(EvilHopPlayerEntityRenderAdapter))]
    [InlineData(AssetType.SimpleObject, typeof(EvilHopEntityRenderAdapter))]
    [InlineData(AssetType.Trigger, typeof(EvilHopTriggerEntityRenderAdapter))]
    [InlineData(AssetType.UI, typeof(EvilHopUiEntityRenderAdapter))]
    [InlineData(AssetType.UIFont, typeof(EvilHopUiEntityRenderAdapter))]
    [InlineData(AssetType.Villain, typeof(EvilHopVillainEntityRenderAdapter))]
    public void DefaultAssetAdapterFactory_All15EntityAssetTypes_CreateNativeEvilHopAdapters(AssetType assetType, Type expectedAdapterType)
    {
        GameVersion game = assetType is AssetType.Hangable or AssetType.Pendulum or AssetType.Villain
            ? GameVersion.N100F
            : GameVersion.BFBB;

        AssetHost host = CreateEvilHopHost(assetType, game);

        IAssetRenderAdapter renderAdapter = DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, null, null);
        IAssetPickAdapter pickAdapter = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);

        Assert.NotNull(renderAdapter);
        Assert.IsType(expectedAdapterType, renderAdapter);
        Assert.Same(host, renderAdapter.TargetAsset);
        Assert.Equal(host.AssetID, renderAdapter.AssetID);

        Assert.NotNull(pickAdapter);
        Assert.Same(host, pickAdapter.TargetAsset);

        // CalculateTransformation must succeed headlessly without a D3D device.
        renderAdapter.CalculateTransformation(null);
        Assert.NotEqual(Matrix.Zero, renderAdapter.World);
    }

    [Theory]
    [InlineData(AssetType.Camera, typeof(EvilHopCamRenderAdapter), true, false)]
    [InlineData(AssetType.DashTrack, typeof(EvilHopDtrkRenderAdapter), true, false)]
    [InlineData(AssetType.Duplicator, typeof(EvilHopDupcRenderAdapter), true, false)]
    [InlineData(AssetType.GrassMesh, typeof(EvilHopGrsmRenderAdapter), true, false)]
    [InlineData(AssetType.Light, typeof(EvilHopLiteRenderAdapter), true, false)]
    [InlineData(AssetType.Marker, typeof(EvilHopMrkrRenderAdapter), true, false)]
    [InlineData(AssetType.MovePoint, typeof(EvilHopMvptRenderAdapter), true, false)]
    [InlineData(AssetType.NavigationMesh, typeof(EvilHopNgmsRenderAdapter), true, false)]
    [InlineData(AssetType.SoundEffect, typeof(EvilHopSdfxRenderAdapter), true, false)]
    [InlineData(AssetType.SoundFX, typeof(EvilHopSfxRenderAdapter), true, false)]
    [InlineData(AssetType.Spline, typeof(EvilHopSplnRenderAdapter), false, true)]
    [InlineData(AssetType.Volume, typeof(EvilHopVoluRenderAdapter), true, false)]
    [InlineData(AssetType.Wireframe, typeof(EvilHopWireRenderAdapter), false, true)]
    [InlineData(AssetType.ZipLine, typeof(EvilHopZlinRenderAdapter), true, false)]
    public void DefaultAssetAdapterFactory_All14NonEntityAssetTypes_CreateNativeEvilHopAdapters(
        AssetType assetType,
        Type expectedAdapterType,
        bool expectsPickAdapter,
        bool expectsSetupAction)
    {
        GameVersion game = assetType is AssetType.DashTrack or AssetType.GrassMesh or AssetType.NavigationMesh or AssetType.SoundEffect or AssetType.Spline or AssetType.Volume or AssetType.Wireframe or AssetType.ZipLine
            ? GameVersion.Incredibles
            : GameVersion.BFBB;

        AssetHost host = CreateEvilHopHost(assetType, game);

        IAssetRenderAdapter renderAdapter = DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, null, null);
        IAssetPickAdapter pickAdapter = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);
        Action<SharpRenderer> setupAction = DefaultAssetAdapterFactory.Instance.CreateSetupAction(host);

        Assert.NotNull(renderAdapter);
        Assert.IsType(expectedAdapterType, renderAdapter);
        Assert.Same(host, renderAdapter.TargetAsset);
        Assert.Equal(host.AssetID, renderAdapter.AssetID);

        if (expectsPickAdapter)
            Assert.NotNull(pickAdapter);
        else
            Assert.Null(pickAdapter);

        if (expectsSetupAction)
            Assert.NotNull(setupAction);
        else
            Assert.Null(setupAction);

        renderAdapter.CalculateTransformation(null);
    }

    [Theory]
    [InlineData(DynamicKind.EnemySBBucketOTron, (short)1)]
    [InlineData(DynamicKind.EnemySBCastNCrew, (short)1)]
    [InlineData(DynamicKind.EnemySBCritter, (short)1)]
    [InlineData(DynamicKind.EnemySBDennis, (short)1)]
    [InlineData(DynamicKind.EnemySBFrogFish, (short)1)]
    [InlineData(DynamicKind.EnemySBMindy, (short)1)]
    [InlineData(DynamicKind.EnemySBNeptune, (short)1)]
    [InlineData(DynamicKind.EnemySBStandard, (short)1)]
    [InlineData(DynamicKind.EnemySBSupplyCrate, (short)1)]
    [InlineData(DynamicKind.EnemySBTurret, (short)1)]
    public void DefaultAssetAdapterFactory_All10EnemySbDynamicKinds_CreateNativeEnemyAdapter(DynamicKind kind, short version)
    {
        AssetHost host = CreateEvilHopDynaHost(kind, GameVersion.Incredibles, version);
        IAssetRenderAdapter renderAdapter = DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, null, null);
        IAssetPickAdapter pickAdapter = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);

        Assert.NotNull(renderAdapter);
        Assert.IsType<EvilHopEnemySbRenderAdapter>(renderAdapter);
        Assert.Same(host, renderAdapter.TargetAsset);
        Assert.NotNull(pickAdapter);

        renderAdapter.CalculateTransformation(null);
        Assert.NotEqual(Matrix.Zero, renderAdapter.World);
    }

    [Theory]
    [InlineData(DynamicKind.Pointer, GameVersion.BFBB, (short)1, typeof(EvilHopPointerDynaRenderAdapter))]
    [InlineData(DynamicKind.Ring, GameVersion.Incredibles, (short)2, typeof(EvilHopRingDynaRenderAdapter))]
    [InlineData(DynamicKind.Teleport, GameVersion.BFBB, (short)2, typeof(EvilHopTeleportDynaRenderAdapter))]
    public void DefaultAssetAdapterFactory_RenderableDynamicKinds_CreateNativeAdapters(
        DynamicKind kind,
        GameVersion game,
        short version,
        Type expectedAdapterType)
    {
        AssetHost host = CreateEvilHopDynaHost(kind, game, version);
        IAssetRenderAdapter renderAdapter = DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, null, null);
        IAssetPickAdapter pickAdapter = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);

        Assert.NotNull(renderAdapter);
        Assert.IsType(expectedAdapterType, renderAdapter);
        Assert.Same(host, renderAdapter.TargetAsset);
        Assert.NotNull(pickAdapter);

        renderAdapter.CalculateTransformation(null);
    }

    [Fact]
    public void DefaultAssetAdapterFactory_EvilHopModelInfo_SupportsScaleAndExportableModlChaining()
    {
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(0x20000001u),
            Name = "HERO_ACTOR.MINF"
        };
        minf.ModelInstances.Add(new ModelInfoAsset.Instance
        {
            ModelId = new AssetId(0x20000002u)
        });
        minf.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{ 2.0, 3.0, 4.0 }"
        });
        var minfHost = AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube);

        IModelResourceAdapter adapter = DefaultAssetAdapterFactory.Instance.CreateModelAdapter(minfHost);
        Assert.NotNull(adapter);
        var evilAdapter = Assert.IsType<EvilHopMinfModelResourceAdapter>(adapter);
        Assert.Equal("HERO_ACTOR", evilAdapter.FileNameWithoutExtension);
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), evilAdapter.TransformMatrix);

        evilAdapter.ApplyScale(new Vector3(0.5f, 2f, 0.25f));
        Assert.Equal(Matrix.Scaling(1f, 6f, 1f), evilAdapter.TransformMatrix);

        // Chain MINF -> AssetMODL through AssetRenderer.
        var renderContext = new HeadlessRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);
        var modl = (AssetMODL)RuntimeHelpers.GetUninitializedObject(typeof(AssetMODL));
        modl.assetID = 0x20000002u;
        modl.assetName = "HERO_MESH.MODL";

        assetRenderer.AddToRenderingDictionary(modl);
        assetRenderer.AddModelAdapter(evilAdapter, true);

        Assert.Same(modl, evilAdapter.ResolveExportableModl(assetRenderer));
        Assert.Same(evilAdapter, assetRenderer.GetModelAdapter(minfHost.AssetID));
        Assert.Same(evilAdapter, assetRenderer.GetModelAdapter(new AssetID("HERO_ACTOR")));
    }

    private sealed class CountingDrawModelAdapter(
        uint assetId,
        bool specialBlendMode = false,
        RenderWareModelFile modelFile = null,
        AssetMODL modl = null) : IModelResourceAdapter
    {
        public int DrawCalls { get; private set; }
        public uint AssetID { get; } = assetId;
        public object TargetAsset => modl;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix => Matrix.Identity;

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) =>
            DrawCalls++;

        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => modelFile;
        public bool SpecialBlendMode(SharpRenderer renderer) => specialBlendMode;
        public void ApplyScale(Vector3 factor) { }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => modl;
    }

    private sealed class IndirectDictionaryModelAdapter(uint assetId, uint targetId) : IModelResourceAdapter
    {
        public uint AssetID { get; } = assetId;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix => Matrix.Identity;

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
            rendererA?.GetModelFromRenderingDictionary(targetId);

        RenderWareModelFile IModelResourceAdapter.GetRenderWareModelFile(AssetRenderer rendererA, HashSet<uint> visited)
        {
            visited ??= new HashSet<uint>();
            if (!visited.Add(AssetID))
                return null;
            try
            {
                return rendererA?.GetModelFromRenderingDictionary(targetId, visited);
            }
            finally
            {
                visited.Remove(AssetID);
            }
        }

        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    private static EvilHopMinfModelResourceAdapter CreateEvilHopMinfAdapter(uint id, params uint[] referencedModelIds)
    {
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(id),
            Name = $"MINF_{id:X8}.MINF"
        };
        foreach (uint modelId in referencedModelIds)
            minf.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(modelId) });
        var host = AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube);
        return new EvilHopMinfModelResourceAdapter(host, minf);
    }

    [Fact]
    public void MinfModelResourceAdapters_SelfReferencingCycles_DoNotOverflow()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = new SharpRenderer(assetRenderer);

        var evilSelf = CreateEvilHopMinfAdapter(0x21000002u, 0x21000002u);
        assetRenderer.AddModelAdapter(evilSelf);

        evilSelf.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
        Assert.Null(evilSelf.GetRenderWareModelFile(assetRenderer));
        Assert.Null(assetRenderer.GetModelFromRenderingDictionary(evilSelf.AssetID));
        Assert.True(evilSelf.SpecialBlendMode(sharpRenderer));
        Assert.Null(evilSelf.ResolveExportableModl(assetRenderer));
    }

    [Fact]
    public void MinfModelResourceAdapters_MultiNodeAndIndirectCycles_DoNotOverflow()
    {
        var assetRenderer = new AssetRenderer(sceneState: new SceneStateService()) { PauseMatrixRecalculation = true };
        var sharpRenderer = new SharpRenderer(assetRenderer);

        // EvilHop 2-node cycle: E1 -> E2 -> E1
        var evilA = CreateEvilHopMinfAdapter(0x22000003u, 0x22000004u);
        var evilB = CreateEvilHopMinfAdapter(0x22000004u, 0x22000003u);

        // Indirect cycle through AssetRenderer.GetModelFromRenderingDictionary
        var indirectMinf = CreateEvilHopMinfAdapter(0x22000007u, 0x22000008u);
        var indirectBridge = new IndirectDictionaryModelAdapter(0x22000008u, 0x22000007u);

        assetRenderer.AddModelAdapter(evilA);
        assetRenderer.AddModelAdapter(evilB);
        assetRenderer.AddModelAdapter(indirectMinf);
        assetRenderer.AddModelAdapter(indirectBridge);

        foreach (bool drawOnlyFirst in new[] { true, false })
        {
            sharpRenderer.SceneState.DrawOnlyFirstMinf = drawOnlyFirst;
            evilA.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
            Assert.Null(evilA.GetRenderWareModelFile(assetRenderer));
            Assert.Null(assetRenderer.GetModelFromRenderingDictionary(evilA.AssetID));
            Assert.True(evilA.SpecialBlendMode(sharpRenderer));
            Assert.Null(evilA.ResolveExportableModl(assetRenderer));
        }

        Assert.Null(indirectMinf.GetRenderWareModelFile(assetRenderer));
        Assert.Null(assetRenderer.GetModelFromRenderingDictionary(indirectMinf.AssetID));
        Assert.Null(assetRenderer.GetModelFromRenderingDictionary(indirectBridge.AssetID));
    }

    [Fact]
    public void MinfModelResourceAdapters_SharedNonCyclicDiamondAndPartialCycle_DrawAndResolveNormally()
    {
        var assetRenderer = new AssetRenderer(sceneState: new SceneStateService()) { PauseMatrixRecalculation = true };
        var sharpRenderer = new SharpRenderer(assetRenderer);

        var rwModel = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        var modl = (AssetMODL)RuntimeHelpers.GetUninitializedObject(typeof(AssetMODL));
        modl.assetID = 0x23000001u;
        var leaf = new CountingDrawModelAdapter(0x23000001u, specialBlendMode: false, modelFile: rwModel, modl: modl);

        // Diamond: root -> [branchA, branchB], both -> leaf
        var evilBranchA = CreateEvilHopMinfAdapter(0x23000007u, leaf.AssetID);
        var evilBranchB = CreateEvilHopMinfAdapter(0x23000008u, leaf.AssetID);
        var evilDiamond = CreateEvilHopMinfAdapter(0x23000009u, evilBranchA.AssetID, evilBranchB.AssetID);
        var evilDuplicateBranch = CreateEvilHopMinfAdapter(0x2300000Bu, evilBranchA.AssetID, evilBranchA.AssetID);
        var evilPartialCycle = CreateEvilHopMinfAdapter(0x2300000Au, 0x2300000Au, leaf.AssetID);

        assetRenderer.AddModelAdapter(leaf);
        assetRenderer.AddModelAdapter(evilBranchA);
        assetRenderer.AddModelAdapter(evilBranchB);
        assetRenderer.AddModelAdapter(evilDiamond);
        assetRenderer.AddModelAdapter(evilDuplicateBranch);
        assetRenderer.AddModelAdapter(evilPartialCycle);

        sharpRenderer.SceneState.DrawOnlyFirstMinf = false;

        evilDiamond.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
        Assert.Equal(2, leaf.DrawCalls);

        evilDuplicateBranch.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
        Assert.Equal(4, leaf.DrawCalls);

        evilPartialCycle.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
        Assert.Equal(5, leaf.DrawCalls);

        Assert.Same(rwModel, assetRenderer.GetModelFromRenderingDictionary(evilDiamond.AssetID));
        Assert.Same(modl, evilDiamond.ResolveExportableModl(assetRenderer));
        Assert.False(evilDiamond.SpecialBlendMode(sharpRenderer));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a vector")]
    [InlineData("{ 1.0, 2.0 }")]
    [InlineData("{ abc, 2.0, 3.0 }")]
    [InlineData("{ NaN, 1.0, 1.0 }")]
    [InlineData("{ 1.0, Infinity, 1.0 }")]
    [InlineData("{ 1.0, 1.0, -Infinity }")]
    [InlineData("{ 1e40, 1.0, 1.0 }")]
    [InlineData("{ 1.0, -1e40, 1.0 }")]
    public void EvilHopMinfModelResourceAdapter_MalformedOrNonFiniteScaleModel_FallsBackToOne(string invalidScaleValue)
    {
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(0x24000001u),
            Name = "BAD_SCALE.MINF"
        };
        minf.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = invalidScaleValue
        });
        var host = AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopMinfModelResourceAdapter(host, minf);

        Assert.Equal(Matrix.Scaling(Vector3.One), adapter.TransformMatrix);

        adapter.ApplyScale(new Vector3(2f, 3f, 4f));
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), adapter.TransformMatrix);
    }

    [Fact]
    public void EvilHopMinfModelResourceAdapter_NullParametersAndNullEntries_HandledSafely()
    {
        // Null minf.Parameters list (e.g., uninitialized object)
        var uninitializedMinf = (ModelInfoAsset)RuntimeHelpers.GetUninitializedObject(typeof(ModelInfoAsset));
        var uninitializedHost = AssetHost.FromEvilHop(uninitializedMinf, GameVersion.BFBB, Platform.GameCube);
        var nullListAdapter = new EvilHopMinfModelResourceAdapter(uninitializedHost, uninitializedMinf);

        Assert.Equal(Matrix.Scaling(Vector3.One), nullListAdapter.TransformMatrix);
        nullListAdapter.ApplyScale(new Vector3(2f, 2f, 2f));
        Assert.Equal(Matrix.Scaling(Vector3.One), nullListAdapter.TransformMatrix);

        // Null parameter entry before valid ScaleModel entry
        var minfWithNullEntry = new ModelInfoAsset
        {
            Id = new AssetId(0x24000002u),
            Name = "NULL_ENTRY.MINF"
        };
        minfWithNullEntry.Parameters.Add(null);
        minfWithNullEntry.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{ 2.0, 3.0, 4.0 }"
        });
        var hostWithNullEntry = AssetHost.FromEvilHop(minfWithNullEntry, GameVersion.BFBB, Platform.GameCube);
        var nullEntryAdapter = new EvilHopMinfModelResourceAdapter(hostWithNullEntry, minfWithNullEntry);

        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), nullEntryAdapter.TransformMatrix);
        nullEntryAdapter.ApplyScale(new Vector3(0.5f, 2f, 0.25f));
        Assert.Equal(Matrix.Scaling(1f, 6f, 1f), nullEntryAdapter.TransformMatrix);

        // Null parameter entry with no existing ScaleModel entry -> appends new ScaleModel parameter
        var minfOnlyNullEntry = new ModelInfoAsset
        {
            Id = new AssetId(0x24000003u),
            Name = "ONLY_NULL_ENTRY.MINF"
        };
        minfOnlyNullEntry.Parameters.Add(null);
        var hostOnlyNullEntry = AssetHost.FromEvilHop(minfOnlyNullEntry, GameVersion.BFBB, Platform.GameCube);
        var onlyNullEntryAdapter = new EvilHopMinfModelResourceAdapter(hostOnlyNullEntry, minfOnlyNullEntry);

        Assert.Equal(Matrix.Scaling(Vector3.One), onlyNullEntryAdapter.TransformMatrix);
        onlyNullEntryAdapter.ApplyScale(new Vector3(3f, 4f, 5f));
        Assert.Equal(Matrix.Scaling(3f, 4f, 5f), onlyNullEntryAdapter.TransformMatrix);
    }

    [Fact]
    public void EvilHopMinfModelResourceAdapter_TransformMatrix_InvalidatesOnAllParameterMutations()
    {
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(0x24000004u),
            Name = "MUTATE_SCALE.MINF"
        };
        var host = AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopMinfModelResourceAdapter(host, minf);

        // 1. No ScaleModel parameter -> identity scale (warm cache with null value)
        Assert.Equal(Matrix.Scaling(Vector3.One), adapter.TransformMatrix);
        Assert.Equal(Matrix.Scaling(Vector3.One), adapter.TransformMatrix);

        // 2. Parameter addition -> immediately reflected
        var scaleParam = new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{ 1.25, 1.5, 2.0 }"
        };
        minf.Parameters.Add(scaleParam);
        Assert.Equal(Matrix.Scaling(1.25f, 1.5f, 2.0f), adapter.TransformMatrix);

        // 3. Direct param.Value mutation -> immediately reflected
        scaleParam.Value = "{ 2.0, 3.0, 4.0 }";
        Assert.Equal(Matrix.Scaling(2.0f, 3.0f, 4.0f), adapter.TransformMatrix);

        // 4. Direct param.Value replaced with a distinct equal string instance -> stays coherent
        scaleParam.Value = new string("{ 2.0, 3.0, 4.0 }".ToCharArray());
        Assert.Equal(Matrix.Scaling(2.0f, 3.0f, 4.0f), adapter.TransformMatrix);

        // 5. ApplyScale updates existing parameter and cache coherently
        adapter.ApplyScale(new Vector3(0.5f, 2.0f, 0.25f));
        Assert.Equal(Matrix.Scaling(1.0f, 6.0f, 1.0f), adapter.TransformMatrix);

        // 6. Parameter reordering -> always uses the first ScaleModel entry
        var leadingScaleParam = new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{ 5.0, 6.0, 7.0 }"
        };
        minf.Parameters.Insert(0, leadingScaleParam);
        Assert.Equal(Matrix.Scaling(5.0f, 6.0f, 7.0f), adapter.TransformMatrix);

        // Swap order back so scaleParam is first
        minf.Parameters.RemoveAt(0);
        minf.Parameters.Add(leadingScaleParam);
        Assert.Equal(Matrix.Scaling(1.0f, 6.0f, 1.0f), adapter.TransformMatrix);

        // 7. HashId change -> invalidates first entry and falls through to second, then to Vector3.One
        scaleParam.HashId = 0xDEADBEEFu;
        Assert.Equal(Matrix.Scaling(5.0f, 6.0f, 7.0f), adapter.TransformMatrix);

        leadingScaleParam.HashId = 0xCAFEBABEu;
        Assert.Equal(Matrix.Scaling(Vector3.One), adapter.TransformMatrix);

        // Restoring HashId restores scale
        scaleParam.HashId = (uint)EMinfParamType.ScaleModel;
        Assert.Equal(Matrix.Scaling(1.0f, 6.0f, 1.0f), adapter.TransformMatrix);

        // 8. Malformed fallback after valid cached value, and recovery
        scaleParam.Value = "{ NaN, 2.0, 3.0 }";
        Assert.Equal(Matrix.Scaling(Vector3.One), adapter.TransformMatrix);

        scaleParam.Value = "{ 3.0, 4.0, 5.0 }";
        Assert.Equal(Matrix.Scaling(3.0f, 4.0f, 5.0f), adapter.TransformMatrix);

        // 9. Null entry inserted before valid ScaleModel entry
        minf.Parameters.Insert(0, null);
        Assert.Equal(Matrix.Scaling(3.0f, 4.0f, 5.0f), adapter.TransformMatrix);

        // 10. Parameter removal -> falls back to Vector3.One
        minf.Parameters.Remove(scaleParam);
        Assert.Equal(Matrix.Scaling(Vector3.One), adapter.TransformMatrix);

        // 11. ApplyScale when no ScaleModel exists -> appends parameter and updates cache
        adapter.ApplyScale(new Vector3(2.0f, 2.5f, 3.0f));
        Assert.Equal(Matrix.Scaling(2.0f, 2.5f, 3.0f), adapter.TransformMatrix);
    }

    [Theory]
    [InlineData(AssetType.PipeInfoTable, GameVersion.BFBB)]
    [InlineData(AssetType.Environment, GameVersion.BFBB)]
    [InlineData(AssetType.Fog, GameVersion.BFBB)]
    [InlineData(AssetType.LightKit, GameVersion.BFBB)]
    [InlineData(AssetType.PickupTable, GameVersion.BFBB)]
    [InlineData(AssetType.LODTable, GameVersion.BFBB)]
    public void SceneDescriptorFactory_All6EvilHopSceneDescriptorKinds_CreateNativeDescriptors(AssetType assetType, GameVersion game)
    {
        AssetHost host = CreateEvilHopHost(assetType, game);
        ISceneDescriptor descriptor = SceneDescriptorFactory.Create(host);

        Assert.NotNull(descriptor);
        Assert.Equal(host.AssetID, descriptor.AssetID);
    }

    [Fact]
    public void SceneStateService_AndFrameLightingData_EvilHopFogAndLightKitPopulateLightingSnapshot()
    {
        // EvilHop FOG
        const uint fogId = 0x30000000u;
        var evilFog = new FogAsset
        {
            Id = new AssetId(fogId),
            Name = "PARITY_FOG",
            Color = new Rgba(64 / 255f, 128 / 255f, 192 / 255f, 1f),
            BackgroundColor = new Rgba(10 / 255f, 20 / 255f, 30 / 255f, 1f),
            StartDistance = 25f,
            StopDistance = 250f
        };

        SceneFogState evilFogState = EvilHopFogSceneDescriptor.CreateState(fogId, evilFog);
        Assert.Equal(fogId, evilFogState.AssetID);
        Assert.Equal(25f, evilFogState.StartDistance);
        Assert.Equal(250f, evilFogState.EndDistance);

        // EvilHop LKIT
        var evilLkit = new LightKitAsset
        {
            Id = new AssetId(0x30000001u),
            Name = "PARITY_LKIT"
        };
        evilLkit.Lights.Add(new LightKitAsset.Light
        {
            Type = LightKitAsset.Light.Shape.Ambient,
            Color = new Rgba(0.25f, 0.5f, 0.75f, 1f),
            At = System.Numerics.Vector3.Zero
        });
        evilLkit.Lights.Add(new LightKitAsset.Light
        {
            Type = LightKitAsset.Light.Shape.Directional,
            Color = new Rgba(1.0f, 0.8f, 0.6f, 1f),
            At = new System.Numerics.Vector3(0f, -1f, 0.5f)
        });

        var evilStateService = new SceneStateService();
        evilStateService.AddFog(evilFogState);
        evilStateService.AddLightKit(EvilHopLkitSceneDescriptor.CreateState(0x30000001u, evilLkit));

        FrameLightingData evilLighting = FrameLightingData.Create(
            evilStateService.ActiveFogState,
            fogDontRender: false,
            evilStateService.ActiveLightKitState,
            lightKitDontRender: false);

        Assert.True(evilLighting.FogEnable);
        Assert.Equal(25f, evilLighting.FogStart);
        Assert.Equal(250f, evilLighting.FogEnd);
        Assert.True(evilLighting.HasSceneLightKit);
        Assert.Equal(1, evilLighting.DirectionalLightCount);
        Assert.Equal(0.25f, evilLighting.AmbientColor.X, 4);
        Assert.Equal(0.5f, evilLighting.AmbientColor.Y, 4);
        Assert.Equal(0.75f, evilLighting.AmbientColor.Z, 4);
    }

    [Fact]
    public void EvilHopLkitSceneDescriptor_CreateState_NullEmptyAndAllNullLights_ReturnEmptyEntries()
    {
        const uint assetId = 0x30000010u;

        // Null LightKitAsset
        SceneLightKitState nullAssetState = EvilHopLkitSceneDescriptor.CreateState(assetId, null);
        Assert.Equal(assetId, nullAssetState.AssetID);
        Assert.Empty(nullAssetState.Lights);

        // Null Lights collection (e.g., uninitialized / malformed asset)
        var nullLightsAsset = (LightKitAsset)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(LightKitAsset));
        Assert.Null(nullLightsAsset.Lights);
        SceneLightKitState nullLightsState = EvilHopLkitSceneDescriptor.CreateState(assetId, nullLightsAsset);
        Assert.Equal(assetId, nullLightsState.AssetID);
        Assert.Empty(nullLightsState.Lights);

        // Empty Lights collection
        var emptyLightsAsset = new LightKitAsset
        {
            Id = new AssetId(assetId),
            Name = "EMPTY_LIGHTS_LKIT"
        };
        SceneLightKitState emptyLightsState = EvilHopLkitSceneDescriptor.CreateState(assetId, emptyLightsAsset);
        Assert.Equal(assetId, emptyLightsState.AssetID);
        Assert.Empty(emptyLightsState.Lights);

        // All-null Lights collection
        var allNullAsset = new LightKitAsset
        {
            Id = new AssetId(assetId),
            Name = "ALL_NULL_LIGHTS_LKIT"
        };
        allNullAsset.Lights.Add(null);
        allNullAsset.Lights.Add(null);
        allNullAsset.Lights.Add(null);

        SceneLightKitState allNullState = EvilHopLkitSceneDescriptor.CreateState(assetId, allNullAsset);
        Assert.Equal(assetId, allNullState.AssetID);
        Assert.Empty(allNullState.Lights);
        // Source collection must not be mutated
        Assert.Equal(3, allNullAsset.Lights.Count);
        Assert.All(allNullAsset.Lights, light => Assert.Null(light));

        FrameLightingData lighting = FrameLightingData.Create(null, fogDontRender: true, allNullState, lightKitDontRender: false);
        Assert.True(lighting.HasSceneLightKit);
        Assert.True(lighting.LightingAllowed);
        Assert.Equal(0, lighting.DirectionalLightCount);
        Assert.Equal(new Vector4(0f, 0f, 0f, 1f), lighting.AmbientColor);
    }

    [Fact]
    public void EvilHopLkitSceneDescriptor_CreateState_MixedNullLights_CompactsOrderWithoutMutatingAndMatchesCleanFrameLighting()
    {
        const uint assetId = 0x30000011u;

        var ambientLight = new LightKitAsset.Light
        {
            Type = LightKitAsset.Light.Shape.Ambient,
            Color = new Rgba(0.25f, 0.5f, 0.75f, 1f),
            At = System.Numerics.Vector3.Zero
        };
        var dirLight1 = new LightKitAsset.Light
        {
            Type = LightKitAsset.Light.Shape.Directional,
            Color = new Rgba(2.0f, 1.0f, 0.5f, 1f),
            At = new System.Numerics.Vector3(3f, 4f, 0f)
        };
        var dirLight2 = new LightKitAsset.Light
        {
            Type = LightKitAsset.Light.Shape.Directional,
            Color = new Rgba(0.2f, 0.4f, 0.6f, 0.8f),
            At = new System.Numerics.Vector3(0f, -1f, 0f)
        };

        var mixedLkit = new LightKitAsset
        {
            Id = new AssetId(assetId),
            Name = "MIXED_NULL_LKIT"
        };
        mixedLkit.Lights.Add(null);         // start
        mixedLkit.Lights.Add(ambientLight);
        mixedLkit.Lights.Add(null);         // middle
        mixedLkit.Lights.Add(dirLight1);
        mixedLkit.Lights.Add(null);         // middle
        mixedLkit.Lights.Add(dirLight2);
        mixedLkit.Lights.Add(null);         // end

        var cleanLkit = new LightKitAsset
        {
            Id = new AssetId(assetId),
            Name = "CLEAN_LKIT"
        };
        cleanLkit.Lights.Add(ambientLight);
        cleanLkit.Lights.Add(dirLight1);
        cleanLkit.Lights.Add(dirLight2);

        SceneLightKitState mixedState = EvilHopLkitSceneDescriptor.CreateState(assetId, mixedLkit);
        SceneLightKitState cleanState = EvilHopLkitSceneDescriptor.CreateState(assetId, cleanLkit);

        // Compacted entries match clean state in exact order
        Assert.Equal(3, mixedState.Lights.Length);
        Assert.Equal(cleanState.Lights, mixedState.Lights);

        // Source collection and its entries must not be mutated
        Assert.Equal(7, mixedLkit.Lights.Count);
        Assert.Null(mixedLkit.Lights[0]);
        Assert.Same(ambientLight, mixedLkit.Lights[1]);
        Assert.Null(mixedLkit.Lights[2]);
        Assert.Same(dirLight1, mixedLkit.Lights[3]);
        Assert.Null(mixedLkit.Lights[4]);
        Assert.Same(dirLight2, mixedLkit.Lights[5]);
        Assert.Null(mixedLkit.Lights[6]);
        Assert.Equal(2.0f, dirLight1.Color.R, precision: 5);
        Assert.Equal(new System.Numerics.Vector3(3f, 4f, 0f), dirLight1.At);

        // SceneStateService + FrameLightingData.Create produce identical output
        var mixedService = new SceneStateService();
        var cleanService = new SceneStateService();
        mixedService.AddLightKit(mixedState);
        cleanService.AddLightKit(cleanState);

        FrameLightingData mixedLighting = FrameLightingData.Create(null, fogDontRender: true, mixedService.ActiveLightKitState, lightKitDontRender: false);
        FrameLightingData cleanLighting = FrameLightingData.Create(null, fogDontRender: true, cleanService.ActiveLightKitState, lightKitDontRender: false);

        Assert.Equal(cleanLighting.HasSceneLightKit, mixedLighting.HasSceneLightKit);
        Assert.Equal(cleanLighting.LightingAllowed, mixedLighting.LightingAllowed);
        Assert.Equal(cleanLighting.AmbientColor, mixedLighting.AmbientColor);
        Assert.Equal(cleanLighting.DirectionalLightCount, mixedLighting.DirectionalLightCount);
        Assert.Equal(2, mixedLighting.DirectionalLightCount);
        for (int i = 0; i < cleanLighting.DirectionalLightCount; i++)
        {
            Assert.Equal(cleanLighting.DirectionalLights[i].Direction, mixedLighting.DirectionalLights[i].Direction);
            Assert.Equal(cleanLighting.DirectionalLights[i].Color, mixedLighting.DirectionalLights[i].Color);
        }
    }

    [Fact]
    public void EvilHopLkitSceneDescriptor_RegistrationAndPropertyEdits_WithNullLightEntries_DoNotThrow()
    {
        const uint assetId = 0x30000012u;
        var lkit = new LightKitAsset
        {
            Id = new AssetId(assetId),
            Name = "LIVE_NULL_LKIT"
        };
        lkit.Lights.Add(null);
        lkit.Lights.Add(new LightKitAsset.Light
        {
            Type = LightKitAsset.Light.Shape.Directional,
            Color = new Rgba(0.8f, 0.6f, 0.4f, 1f),
            At = new System.Numerics.Vector3(0f, 3f, 4f)
        });

        var host = AssetHost.FromEvilHop(lkit, GameVersion.BFBB, Platform.GameCube);
        var descriptor = new EvilHopLkitSceneDescriptor(host, lkit);
        var renderer = new AssetRenderer();

        descriptor.OnAdded(renderer, archive: null);
        Assert.NotNull(renderer.SceneState.ActiveLightKitState);
        Assert.Single(renderer.SceneState.ActiveLightKitState.Lights);
        Assert.Equal(new Vector3(0f, 0.6f, 0.8f), renderer.SceneState.ActiveLightKitState.Lights[0].Direction);

        // Simulate property edit replacing the remaining light with null (all-null)
        lkit.Lights[1] = null;
        host.NotifyAssetChanged(hard: false);
        Assert.NotNull(renderer.SceneState.ActiveLightKitState);
        Assert.Empty(renderer.SceneState.ActiveLightKitState.Lights);

        descriptor.OnRemoved(renderer, isDisposing: false);
        Assert.Null(renderer.SceneState.ActiveLightKitState);
    }

    [Fact]
    public void ArchiveSubscriber_PreAssetSubscriptions_WireEvilHopLookupsAndGlobalTables()
    {
        Archive archive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube);

        // 1. SoundFX attach entity lookup
        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(0x41000001u),
            Name = "ATTACH_TARGET",
            Position = new System.Numerics.Vector3(10f, 20f, 30f)
        };
        var simpHost = AssetHost.FromEvilHop(simp, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(simpHost, 0);

        var sfx = new SoundFXAsset
        {
            Id = new AssetId(0x41000002u),
            Name = "ATTACHED_SFX",
            PlayFromEntity = true,
            Positional = true,
            AttachId = new AssetId(simpHost.AssetID),
            InnerRadius = 5f,
            OuterRadius = 15f
        };
        var sfxHost = AssetHost.FromEvilHop(sfx, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(sfxHost, 0);

        Assert.True(EvilHopHostLookups.TryGetAttachPosition(sfxHost, simpHost.AssetID, out var attachPos));
        Assert.Equal(new System.Numerics.Vector3(10f, 20f, 30f), attachPos);

        var sfxAdapter = Assert.IsType<EvilHopSfxRenderAdapter>(DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(sfxHost, null, null));
        sfxAdapter.CalculateTransformation(null);
        Assert.Equal(new Vector3(10f, 20f, 30f), sfxAdapter.World.TranslationVector);

        // 2. SoundEffect sound group radii lookup
        var sgrp = new SoundGroupAsset
        {
            Id = new AssetId(0x41000003u),
            Name = "TEST_SGRP",
            InnerRadius = 7.5f,
            OuterRadius = 22.5f
        };
        var sgrpHost = AssetHost.FromEvilHop(sgrp, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(sgrpHost, 0);

        var sdfx = new SoundEffectAsset
        {
            Id = new AssetId(0x41000004u),
            Name = "TEST_SDFX",
            SoundGroupId = new AssetId(sgrpHost.AssetID),
            Position = new System.Numerics.Vector3(1f, 2f, 3f)
        };
        var sdfxHost = AssetHost.FromEvilHop(sdfx, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(sdfxHost, 0);

        Assert.True(EvilHopHostLookups.TryGetSoundGroupRadii(sdfxHost, sgrpHost.AssetID, out float inner, out float outer));
        Assert.Equal(7.5f, inner);
        Assert.Equal(22.5f, outer);

        // 3. Teleport marker position lookup
        var mrkr = new MarkerAsset
        {
            Id = new AssetId(0x41000005u),
            Name = "WARP_MRKR",
            Position = new System.Numerics.Vector3(-4f, 8f, 12f)
        };
        var mrkrHost = AssetHost.FromEvilHop(mrkr, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(mrkrHost, 0);

        var tele = new TeleportDynamicAsset
        {
            Id = new AssetId(0x41000006u),
            Name = "WARP_TELE",
            MarkerId = new AssetId(mrkrHost.AssetID)
        };
        var teleHost = AssetHost.FromEvilHop(tele, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(teleHost, 0);

        Assert.True(EvilHopHostLookups.TryGetMarkerPosition(teleHost, mrkrHost.AssetID, out var markerPos));
        Assert.Equal(new System.Numerics.Vector3(-4f, 8f, 12f), markerPos);

        // 4. Global PickupTable, PickupTypes, LODTable hooks
        const uint testPickupHash = 0x55AA1122u;
        const uint testPickupModel = 0x55AA1123u;
        const uint testTpikHash = 0x55AA1124u;
        const uint testLodModel = 0x55AA1125u;

        var pick = new PickupTableAsset
        {
            Id = new AssetId(0x41000007u),
            Name = "GLOBAL_PICK"
        };
        pick.Entries.Add(new PickupTableAsset.Entry { PickupHash = testPickupHash, ModelId = new AssetId(testPickupModel) });
        var pickHost = AssetHost.FromEvilHop(pick, GameVersion.Incredibles, Platform.GameCube);

        var tpik = new PickupTypesAsset
        {
            Id = new AssetId(0x41000008u),
            Name = "GLOBAL_TPIK"
        };
        tpik.Entries.Add(new PickupTypesAsset.Entry { TypeHash = new AssetId(testTpikHash), ModelId = new AssetId(testPickupModel) });
        var tpikHost = AssetHost.FromEvilHop(tpik, GameVersion.Incredibles, Platform.GameCube);

        var lodt = new LODTableAsset
        {
            Id = new AssetId(0x41000009u),
            Name = "GLOBAL_LODT"
        };
        lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(testLodModel), NoRenderDistance = 123.5f });
        var lodtHost = AssetHost.FromEvilHop(lodt, GameVersion.Incredibles, Platform.GameCube);

        try
        {
            archive.AddNewAssetHost(pickHost, 0);
            archive.AddNewAssetHost(tpikHost, 0);
            archive.AddNewAssetHost(lodtHost, 0);

            Assert.True(SceneStateService.Default.TryGetPickupModel(testPickupHash, out uint resolvedPickupModel));
            Assert.Equal(testPickupModel, resolvedPickupModel);
            Assert.True(SceneStateService.Default.TryGetPickupType(testTpikHash, out PickupTypeRenderEntry resolvedTpik));
            Assert.Equal(testPickupModel, resolvedTpik.ModelAssetId);
            Assert.Equal(123.5f, SceneStateService.Default.GetMaxDistance(testLodModel));

            // Property change updates global table
            lodt.Entries[0].NoRenderDistance = 456.0f;
            lodtHost.NotifyAssetChanged(hard: false);
            Assert.Equal(456.0f, SceneStateService.Default.GetMaxDistance(testLodModel));
        }
        finally
        {
            archive.RemoveAsset(sfxHost.AssetID);
            archive.RemoveAsset(sdfxHost.AssetID);
            archive.RemoveAsset(teleHost.AssetID);
            archive.RemoveAsset(pickHost.AssetID);
            archive.RemoveAsset(tpikHost.AssetID);
            archive.RemoveAsset(lodtHost.AssetID);
        }

        Assert.False(EvilHopHostLookups.TryGetAttachPosition(sfxHost, simpHost.AssetID, out _));
        Assert.False(EvilHopHostLookups.TryGetSoundGroupRadii(sdfxHost, sgrpHost.AssetID, out _, out _));
        Assert.False(EvilHopHostLookups.TryGetMarkerPosition(teleHost, mrkrHost.AssetID, out _));
        Assert.False(SceneStateService.Default.TryGetPickupModel(testPickupHash, out _));
        Assert.False(SceneStateService.Default.TryGetPickupType(testTpikHash, out _));
        Assert.Equal(SharpRenderer.DefaultLODTDistance, SceneStateService.Default.GetMaxDistance(testLodModel));
    }

    [Fact]
    public void AssetVisibilityState_IsHidden_RespectsEvilHopAssetTypeAndDynamicKind()
    {
        var visibility = new AssetVisibilityState();

        AssetHost fogHost = CreateEvilHopHost(AssetType.Fog);
        AssetHost lkitHost = CreateEvilHopHost(AssetType.LightKit);
        AssetHost simpHost = CreateEvilHopHost(AssetType.SimpleObject);
        AssetHost pointerHost = CreateEvilHopDynaHost(DynamicKind.Pointer);

        visibility.FogHidden = true;
        Assert.True(visibility.IsHidden(fogHost));
        visibility.FogHidden = false;
        Assert.False(visibility.IsHidden(fogHost));

        visibility.LightKitHidden = true;
        Assert.True(visibility.IsHidden(lkitHost));
        visibility.LightKitHidden = false;
        Assert.False(visibility.IsHidden(lkitHost));

        visibility.SetHidden(AssetType.SimpleObject, true);
        Assert.True(visibility.IsHidden(simpHost));
        visibility.SetHidden(AssetType.SimpleObject, false);
        Assert.False(visibility.IsHidden(simpHost));

        visibility.SetHidden(DynamicKind.Pointer, true);
        Assert.True(visibility.IsHidden(pointerHost));
        visibility.SetHidden(DynamicKind.Pointer, false);
        Assert.False(visibility.IsHidden(pointerHost));
    }

    [Fact]
    public void AssetRenderer_RegisterSubscriptions_ReactsToEvilHopHostsPropertyChangesAndDescriptors()
    {
        Archive archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        var renderContext = new HeadlessRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);
        assetRenderer.RegisterSubscriptions(archive);

        // 1. Entity host added, updated via AssetPropertyChanged, then removed
        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(0x50000001u),
            Name = "LIVE_SIMP",
            Position = new System.Numerics.Vector3(3f, 4f, 5f)
        };
        var simpHost = AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(simpHost, 0);

        Assert.Contains(assetRenderer.GetRenderAdaptersSnapshot(), a => ReferenceEquals(a.TargetAsset, simpHost));
        int initialCalcs = renderContext.CalculatedTransformAdapters.Count(a => ReferenceEquals(a.TargetAsset, simpHost));
        Assert.Equal(1, initialCalcs);

        simp.Position = new System.Numerics.Vector3(30f, 40f, 50f);
        simpHost.NotifyAssetChanged(hard: false);
        int afterChangeCalcs = renderContext.CalculatedTransformAdapters.Count(a => ReferenceEquals(a.TargetAsset, simpHost));
        Assert.Equal(2, afterChangeCalcs);

        // 2. Wireframe host triggers SetupAction
        AssetHost wireframeHost = CreateEvilHopHost(AssetType.Wireframe, GameVersion.Incredibles);
        archive.AddNewAssetHost(wireframeHost, 0);
        Assert.Single(renderContext.SetupActions);

        // 3. Fog host with BFBBEvent.On link activates ActiveFogState and clears legacy Fog
        var fog = new FogAsset
        {
            Id = new AssetId(0x50000002u),
            Name = "LIVE_FOG",
            Color = new Rgba(10 / 255f, 20 / 255f, 30 / 255f, 1f),
            BackgroundColor = new Rgba(40 / 255f, 50 / 255f, 60 / 255f, 1f),
            StartDistance = 10f,
            StopDistance = 100f
        };
        fog.Links.Add(new EvilLink { DestinationEvent = (short)BFBBEvent.On });
        var fogHost = AssetHost.FromEvilHop(fog, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(fogHost, 0);

        Assert.True(renderContext.ActiveFogState.HasValue);
        Assert.Equal(fogHost.AssetID, renderContext.ActiveFogState.Value.AssetID);

        // 4. Environment host activates EvilHop LightKit host
        var lkit = new LightKitAsset
        {
            Id = new AssetId(0x50000003u),
            Name = "LIVE_LKIT"
        };
        lkit.Lights.Add(new LightKitAsset.Light
        {
            Type = LightKitAsset.Light.Shape.Ambient,
            Color = new Rgba(0.4f, 0.5f, 0.6f, 1f)
        });
        var lkitHost = AssetHost.FromEvilHop(lkit, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(lkitHost, 0);

        var env = new EnvironmentAsset
        {
            Id = new AssetId(0x50000004u),
            Name = "LIVE_ENV",
            ObjectLightKitId = new AssetId(lkitHost.AssetID)
        };
        var envHost = AssetHost.FromEvilHop(env, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(envHost, 0);

        Assert.NotNull(assetRenderer.SceneState.ActiveLightKitState);
        Assert.Equal(lkitHost.AssetID, assetRenderer.SceneState.ActiveLightKitState.AssetID);

        // 5. Removing hosts cleans up adapters, descriptors, and unsubscribes property change handlers
        archive.RemoveAsset(simpHost.AssetID);
        Assert.DoesNotContain(assetRenderer.GetRenderAdaptersSnapshot(), a => ReferenceEquals(a.TargetAsset, simpHost));

        simpHost.NotifyAssetChanged(hard: false);
        Assert.Equal(2, renderContext.CalculatedTransformAdapters.Count(a => ReferenceEquals(a.TargetAsset, simpHost)));

        archive.RemoveAsset(fogHost.AssetID);
        Assert.Null(renderContext.ActiveFogState);

        archive.RemoveAsset(envHost.AssetID);
        archive.RemoveAsset(lkitHost.AssetID);
        Assert.Null(assetRenderer.SceneState.ActiveLightKitState);
    }

    [Fact]
    public void AssetRenderer_TryGetClickedHost_PicksNearestEvilHopHostWithoutLegacyAsset()
    {
        var farHost = AssetHost.FromEvilHop(new SimpleObjectAsset { Id = new AssetId(0x60000001u), Name = "FAR_SIMP" }, GameVersion.BFBB, Platform.GameCube);
        var nearHost = AssetHost.FromEvilHop(new SimpleObjectAsset { Id = new AssetId(0x60000002u), Name = "NEAR_SIMP" }, GameVersion.BFBB, Platform.GameCube);
        var missHost = AssetHost.FromEvilHop(new SimpleObjectAsset { Id = new AssetId(0x60000003u), Name = "MISS_SIMP" }, GameVersion.BFBB, Platform.GameCube);

        var factory = new StubPickAdapterFactory(new Dictionary<uint, float?>
        {
            [farHost.AssetID] = 12.5f,
            [nearHost.AssetID] = 3.25f,
            [missHost.AssetID] = null
        });

        var assetRenderer = new AssetRenderer(new HeadlessRenderContext(), findWhoTargets: null, adapterFactory: factory);
        assetRenderer.AddHostToRenderable(farHost);
        assetRenderer.AddHostToRenderable(nearHost);
        assetRenderer.AddHostToRenderable(missHost);

        bool hit = assetRenderer.TryGetClickedHost(null, new Ray(Vector3.Zero, Vector3.UnitZ), selectionFilter: null, out uint assetId, out AssetHost clicked);

        Assert.True(hit);
        Assert.Equal(nearHost.AssetID, assetId);
        Assert.Same(nearHost, clicked);
    }

    [Fact]
    public void AssetRenderer_TryResolveExportableModel_ResolvesEvilHopEntitiesPickupsEnemiesRingsAndMinfChain()
    {
        Archive archive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube);
        var renderContext = new HeadlessRenderContext();
        var assetRenderer = new AssetRenderer(renderContext, visibility: new AssetVisibilityState());
        assetRenderer.RegisterSubscriptions(archive);

        // Register a legacy MODL in the rendering dictionary.
        var modl = (AssetMODL)RuntimeHelpers.GetUninitializedObject(typeof(AssetMODL));
        modl.assetID = 0x70000001u;
        modl.assetName = "SHARED_MESH.MODL";
        assetRenderer.AddToRenderingDictionary(modl);

        // Register an EvilHop MINF pointing to that MODL.
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(0x70000002u),
            Name = "SHARED_ACTOR.MINF"
        };
        minf.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(modl.assetID) });
        var minfHost = AssetHost.FromEvilHop(minf, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(minfHost, 0);

        // 1. EvilHop entity referencing MINF -> MODL
        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(0x70000003u),
            Name = "EXPORT_SIMP",
            Position = new System.Numerics.Vector3(1f, 2f, 3f),
            Scale = System.Numerics.Vector3.One
        };
        simp.Physical.ModelId = new AssetId(minfHost.AssetID);
        var simpHost = AssetHost.FromEvilHop(simp, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(simpHost, 0);

        Assert.True(assetRenderer.TryResolveExportableModel(simpHost, out AssetMODL simpModl, out string simpName, out _, out _));
        Assert.Same(modl, simpModl);
        Assert.Equal("EXPORT_SIMP", simpName);

        // 2. EvilHop Pickup referencing EvilHop PickupTable -> MODL
        const uint pickupHash = 0x70000099u;
        var pick = new PickupTableAsset
        {
            Id = new AssetId(0x70000004u),
            Name = "EXPORT_PICK"
        };
        pick.Entries.Add(new PickupTableAsset.Entry { PickupHash = pickupHash, ModelId = new AssetId(modl.assetID) });
        var pickHost = AssetHost.FromEvilHop(pick, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(pickHost, 0);

        var pkup = new PickupAsset
        {
            Id = new AssetId(0x70000005u),
            Name = "EXPORT_PKUP",
            PickupHash = pickupHash,
            Scale = System.Numerics.Vector3.One
        };
        var pkupHost = AssetHost.FromEvilHop(pkup, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(pkupHost, 0);

        Assert.True(assetRenderer.TryResolveExportableModel(pkupHost, out AssetMODL pkupModl, out string pkupName, out _, out _));
        Assert.Same(modl, pkupModl);
        Assert.Equal("EXPORT_PKUP", pkupName);

        // 3. EvilHop EnemySBDynamicAsset referencing MODL
        var enemy = new EnemySBStandardDynamicAsset
        {
            Id = new AssetId(0x70000006u),
            Name = "EXPORT_ENEMY",
            Scale = System.Numerics.Vector3.One
        };
        enemy.Physical.ModelId = new AssetId(modl.assetID);
        var enemyHost = AssetHost.FromEvilHop(enemy, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(enemyHost, 0);

        Assert.True(assetRenderer.TryResolveExportableModel(enemyHost, out AssetMODL enemyModl, out string enemyName, out _, out _));
        Assert.Same(modl, enemyModl);
        Assert.Equal("EXPORT_ENEMY", enemyName);

        // 4. EvilHop RingDynamicAsset referencing per-renderer ring model state
        const uint ringModelId = 0x70000008u;
        assetRenderer.SceneState.RingModelAssetId = ringModelId;
        var ringModl = (AssetMODL)RuntimeHelpers.GetUninitializedObject(typeof(AssetMODL));
        ringModl.assetID = ringModelId;
        ringModl.assetName = "RING_MESH.MODL";
        assetRenderer.AddToRenderingDictionary(ringModl);

        var ring = new RingDynamicAsset
        {
            Id = new AssetId(0x70000007u),
            Name = "EXPORT_RING"
        };
        var ringHost = AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(ringHost, 0);

        Assert.True(assetRenderer.TryResolveExportableModel(ringHost, out AssetMODL resolvedRingModl, out string ringName, out _, out _));
        Assert.Same(ringModl, resolvedRingModl);
        Assert.Equal("EXPORT_RING", ringName);
    }

    [Fact]
    public void EvilHopPiptSceneDescriptor_BuildsMatchingPipeInfoEntriesForBfbbAndIncredibles()
    {
        var pipt = (PipeInfoTableAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.PipeInfoTable, GameVersion.Incredibles, Platform.GameCube);
        PipeInfoTableAsset.Entry firstEntry = pipt.Entries[0];

        var bfbbDict = EvilHopPiptSceneDescriptor.BuildEntryDictionary(pipt, GameVersion.BFBB);
        Assert.True(bfbbDict.TryGetValue(firstEntry.ModelId.Value, out var bfbbList));
        PipeInfo bfbbInfo = Assert.Single(bfbbList);
        Assert.Equal((BlendFactorType)(int)firstEntry.Flags.SourceBlend, bfbbInfo.SourceBlend);
        Assert.Equal((BlendFactorType)(int)firstEntry.Flags.DestinationBlend, bfbbInfo.DestinationBlend);
        Assert.Equal((PiptCullMode)(int)firstEntry.Flags.CullMode, bfbbInfo.CullMode);
        Assert.Equal(firstEntry.Flags.IgnoreFog, bfbbInfo.IgnoreFog);
        Assert.Equal(firstEntry.Flags.AlphaCompare, bfbbInfo.AlphaDiscard);

        var incDict = EvilHopPiptSceneDescriptor.BuildEntryDictionary(pipt, GameVersion.Incredibles);
        PipeInfo incInfo = Assert.Single(incDict[firstEntry.ModelId.Value]);
        Assert.Equal(firstEntry.AlphaDiscard, incInfo.AlphaDiscard);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, 0x00000004u, ZWriteMode.Disabled, false)]
    [InlineData(GameVersion.BFBB, 0x00010008u, ZWriteMode.ZFirst, true)]
    [InlineData(GameVersion.TSSM, 0x00000004u, ZWriteMode.Enabled, false)]
    [InlineData(GameVersion.TSSM, 0x00010008u, ZWriteMode.Disabled, true)]
    [InlineData(GameVersion.TSSM, 0x00020000u, ZWriteMode.ZFirst, false)]
    public void BuildEntryDictionary_ReadsFlagsFromTheGamesOwnLayout(
        GameVersion game, uint flags, ZWriteMode expectedZWriteMode, bool expectedIgnoreFog)
    {
        var modelId = new AssetId(0x1234);
        var pipt = new PipeInfoTableAsset();
        pipt.Entries.Add(new PipeInfoTableAsset.Entry
        {
            ModelId = modelId,
            SubObjectBits = uint.MaxValue,
            Flags = new PipeInfoTableAsset.RenderBehavior(flags)
        });

        PipeInfo info = Assert.Single(EvilHopPiptSceneDescriptor.BuildEntryDictionary(pipt, game)[modelId.Value]);

        Assert.Equal(expectedZWriteMode, info.ZWriteMode);
        Assert.Equal(expectedIgnoreFog, info.IgnoreFog);
    }

    private sealed class StubBinaryEvilAsset(AssetType type) : EvilAsset(type);

    [Theory]
    [InlineData(AssetType.Model)]
    [InlineData(AssetType.JSP)]
    [InlineData(AssetType.BSP)]
    [InlineData(AssetType.Texture)]
    [InlineData(AssetType.StreamingTexture)]
    public void DefaultAssetAdapterFactory_RenderWareBinaryAssets_DoNotHaveEvilHopAdapters(AssetType assetType)
    {
        var rawAsset = new StubBinaryEvilAsset(assetType)
        {
            Id = new AssetId(0x90000000u + (uint)assetType),
            Name = $"RW_{assetType}"
        };
        var host = AssetHost.FromEvilHop(rawAsset, GameVersion.BFBB, Platform.GameCube);

        Assert.Null(DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, null, null));
        Assert.Null(DefaultAssetAdapterFactory.Instance.CreateModelAdapter(host));
        Assert.Null(DefaultAssetAdapterFactory.Instance.CreateSetupAction(host));
        Assert.Null(SceneDescriptorFactory.Create(host));
    }

    [Fact]
    public void EvilHopHostLookups_TryExtractWorldPositionAndAttachLookup_SupportsVolumeZipLineAndTeleport()
    {
        Archive archive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube);

        var boxVolu = new VolumeAsset
        {
            Id = new AssetId(0x91000001u),
            Name = "BOX_VOLU",
            Shape = new VolumeAsset.Bound.Box
            {
                Lower = new System.Numerics.Vector3(2f, 4f, 6f),
                Upper = new System.Numerics.Vector3(6f, 10f, 14f)
            }
        };
        var boxVoluHost = AssetHost.FromEvilHop(boxVolu, GameVersion.Incredibles, Platform.GameCube);

        var sphereVolu = new VolumeAsset
        {
            Id = new AssetId(0x91000002u),
            Name = "SPHERE_VOLU",
            Shape = new VolumeAsset.Bound.Sphere
            {
                Center = new System.Numerics.Vector3(-3f, 7f, 11f),
                Radius = 5f
            }
        };
        var sphereVoluHost = AssetHost.FromEvilHop(sphereVolu, GameVersion.Incredibles, Platform.GameCube);

        var cylinderVolu = new VolumeAsset
        {
            Id = new AssetId(0x91000003u),
            Name = "CYL_VOLU",
            Shape = new VolumeAsset.Bound.Cylinder
            {
                Center = new System.Numerics.Vector3(9f, -2f, 4f),
                Radius = 3f,
                Height = 8f
            }
        };
        var cylinderVoluHost = AssetHost.FromEvilHop(cylinderVolu, GameVersion.Incredibles, Platform.GameCube);

        var unsupportedVolu = new VolumeAsset
        {
            Id = new AssetId(0x91000004u),
            Name = "NULL_SHAPE_VOLU",
            Shape = null
        };
        var unsupportedVoluHost = AssetHost.FromEvilHop(unsupportedVolu, GameVersion.Incredibles, Platform.GameCube);

        var zipLine = new ZipLineAsset
        {
            Id = new AssetId(0x91000005u),
            Name = "TEST_ZLIN",
            Position = new System.Numerics.Vector3(15f, 25f, 35f)
        };
        var zipLineHost = AssetHost.FromEvilHop(zipLine, GameVersion.Incredibles, Platform.GameCube);

        var marker = new MarkerAsset
        {
            Id = new AssetId(0x91000006u),
            Name = "TP_TARGET_MRKR",
            Position = new System.Numerics.Vector3(-8f, 16f, -24f)
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.Incredibles, Platform.GameCube);

        var validTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x91000007u),
            Name = "VALID_TP",
            MarkerId = new AssetId(markerHost.AssetID)
        };
        var validTeleportHost = AssetHost.FromEvilHop(validTeleport, GameVersion.Incredibles, Platform.GameCube);

        var zeroTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x91000008u),
            Name = "ZERO_TP",
            MarkerId = new AssetId(0u)
        };
        var zeroTeleportHost = AssetHost.FromEvilHop(zeroTeleport, GameVersion.Incredibles, Platform.GameCube);

        var missingMarkerTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x91000009u),
            Name = "MISSING_TP",
            MarkerId = new AssetId(0x99999998u)
        };
        var missingMarkerTeleportHost = AssetHost.FromEvilHop(missingMarkerTeleport, GameVersion.Incredibles, Platform.GameCube);

        var sfx = new SoundFXAsset
        {
            Id = new AssetId(0x9100000Au),
            Name = "ATTACH_TEST_SFX",
            PlayFromEntity = true,
            Positional = true,
            AttachId = new AssetId(boxVoluHost.AssetID),
            InnerRadius = 2f,
            OuterRadius = 6f
        };
        var sfxHost = AssetHost.FromEvilHop(sfx, GameVersion.Incredibles, Platform.GameCube);

        archive.AddNewAssetHost(boxVoluHost, 0);
        archive.AddNewAssetHost(sphereVoluHost, 0);
        archive.AddNewAssetHost(cylinderVoluHost, 0);
        archive.AddNewAssetHost(unsupportedVoluHost, 0);
        archive.AddNewAssetHost(zipLineHost, 0);
        archive.AddNewAssetHost(markerHost, 0);
        archive.AddNewAssetHost(validTeleportHost, 0);
        archive.AddNewAssetHost(zeroTeleportHost, 0);
        archive.AddNewAssetHost(missingMarkerTeleportHost, 0);
        archive.AddNewAssetHost(sfxHost, 0);

        Assert.True(EvilHopHostLookups.TryGetAttachPosition(sfxHost, boxVoluHost.AssetID, out var boxPos));
        Assert.Equal(new System.Numerics.Vector3(4f, 7f, 10f), boxPos);

        Assert.True(EvilHopHostLookups.TryGetAttachPosition(sfxHost, sphereVoluHost.AssetID, out var spherePos));
        Assert.Equal(new System.Numerics.Vector3(-3f, 7f, 11f), spherePos);

        Assert.True(EvilHopHostLookups.TryGetAttachPosition(sfxHost, cylinderVoluHost.AssetID, out var cylPos));
        Assert.Equal(new System.Numerics.Vector3(9f, -2f, 4f), cylPos);

        Assert.False(EvilHopHostLookups.TryGetAttachPosition(sfxHost, unsupportedVoluHost.AssetID, out _));

        Assert.True(EvilHopHostLookups.TryGetAttachPosition(sfxHost, zipLineHost.AssetID, out var zlinPos));
        Assert.Equal(new System.Numerics.Vector3(15f, 25f, 35f), zlinPos);

        Assert.True(EvilHopHostLookups.TryGetAttachPosition(sfxHost, validTeleportHost.AssetID, out var tpPos));
        Assert.Equal(new System.Numerics.Vector3(-8f, 16f, -24f), tpPos);

        Assert.False(EvilHopHostLookups.TryGetAttachPosition(sfxHost, zeroTeleportHost.AssetID, out _));
        Assert.False(EvilHopHostLookups.TryGetAttachPosition(sfxHost, missingMarkerTeleportHost.AssetID, out _));
    }

    [Fact]
    public void EvilHopFogSceneDescriptor_LivePreviewUpdates_PreservesUnrelatedPreviewsAndClearsOnRemoval()
    {
        Archive archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        var renderContext = new HeadlessRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);
        assetRenderer.RegisterSubscriptions(archive);

        // Two non-On-linked EvilHop FogAssets
        var previewedFog = new FogAsset
        {
            Id = new AssetId(0x92000001u),
            Name = "PREVIEWED_FOG",
            Color = new Rgba(0.1f, 0.2f, 0.3f, 1f),
            BackgroundColor = new Rgba(0.4f, 0.5f, 0.6f, 1f),
            StartDistance = 10f,
            StopDistance = 100f
        };
        var previewedFogHost = AssetHost.FromEvilHop(previewedFog, GameVersion.BFBB, Platform.GameCube);

        var unrelatedFog = new FogAsset
        {
            Id = new AssetId(0x92000002u),
            Name = "UNRELATED_FOG",
            Color = new Rgba(0.9f, 0.8f, 0.7f, 1f),
            BackgroundColor = new Rgba(0.2f, 0.2f, 0.2f, 1f),
            StartDistance = 5f,
            StopDistance = 50f
        };
        var unrelatedFogHost = AssetHost.FromEvilHop(unrelatedFog, GameVersion.BFBB, Platform.GameCube);

        archive.AddNewAssetHost(previewedFogHost, 0);
        Assert.Null(renderContext.ActiveFogState);

        // Activate preview for previewedFog (mimicking "Preview Fog" button in InternalAssetEditor)
        renderContext.ActiveFogState = EvilHopFogSceneDescriptor.CreateState(previewedFogHost.AssetID, previewedFog);
        Assert.True(renderContext.ActiveFogState.HasValue);
        Assert.Equal(previewedFogHost.AssetID, renderContext.ActiveFogState.Value.AssetID);

        // 1. Editing previewedFog refreshes ActiveFogState live
        previewedFog.Color = new Rgba(0.25f, 0.5f, 0.75f, 1f);
        previewedFog.BackgroundColor = new Rgba(0.15f, 0.35f, 0.55f, 1f);
        previewedFog.StartDistance = 20f;
        previewedFog.StopDistance = 220f;
        previewedFogHost.NotifyAssetChanged(hard: false);

        Assert.True(renderContext.ActiveFogState.HasValue);
        Assert.Equal(previewedFogHost.AssetID, renderContext.ActiveFogState.Value.AssetID);
        Assert.Equal(new Vector4(0.25f, 0.5f, 0.75f, 1f), renderContext.ActiveFogState.Value.FogColor);
        Assert.Equal(new Vector4(0.15f, 0.35f, 0.55f, 1f), renderContext.ActiveFogState.Value.BackgroundColor);
        Assert.Equal(20f, renderContext.ActiveFogState.Value.StartDistance);
        Assert.Equal(220f, renderContext.ActiveFogState.Value.EndDistance);

        // 2. Adding, editing, and removing an unrelated non-linked FogAsset preserves previewedFog's preview
        archive.AddNewAssetHost(unrelatedFogHost, 0);
        unrelatedFog.StartDistance = 15f;
        unrelatedFogHost.NotifyAssetChanged(hard: false);
        archive.RemoveAsset(unrelatedFogHost.AssetID);

        Assert.True(renderContext.ActiveFogState.HasValue);
        Assert.Equal(previewedFogHost.AssetID, renderContext.ActiveFogState.Value.AssetID);
        Assert.Equal(20f, renderContext.ActiveFogState.Value.StartDistance);

        // 3. Removing the currently previewed FogAsset clears ActiveFogState
        archive.RemoveAsset(previewedFogHost.AssetID);
        Assert.Null(renderContext.ActiveFogState);
    }

    private sealed class StubArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, AssetHost> hosts = [];

        public StubArchiveContext(params AssetHost[] initialHosts)
        {
            foreach (var host in initialHosts)
                hosts[host.AssetID] = host;
        }

        public int TryGetHostCalls { get; private set; }

        public bool AssetExists(uint assetID) => hosts.ContainsKey(assetID);
        public bool ContainsAssetInOpenArchives(uint assetID) => hosts.ContainsKey(assetID);
        public string GetAssetName(uint assetID) => hosts.TryGetValue(assetID, out var host) ? host.AssetName : $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host)
        {
            TryGetHostCalls++;
            return hosts.TryGetValue(assetID, out host);
        }
        public bool TryGetAsset(uint assetID, out Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset { asset = null; return false; }
    }

    [Fact]
    public void EvilHopDupcRenderAdapter_RefreshesTemplateProxyOnCalculateTransformationAndResetMovementPreview()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = new SharpRenderer(assetRenderer);

        const uint opaqueModelId = 0x93000001u;
        const uint blendModelId = 0x93000002u;
        const uint mvpt1Id = 0x93000003u;
        const uint mvpt2Id = 0x93000004u;
        const uint surf1Id = 0x93000005u;
        const uint surf2Id = 0x93000006u;

        assetRenderer.AddModelAdapter(new CountingDrawModelAdapter(opaqueModelId, specialBlendMode: false));
        assetRenderer.AddModelAdapter(new CountingDrawModelAdapter(blendModelId, specialBlendMode: true));

        var mvpt1 = new MovePointAsset
        {
            Id = new AssetId(mvpt1Id),
            Name = "DUPC_MVPT_1",
            Position = new System.Numerics.Vector3(10f, 0f, 0f),
            ZoneRadius = 2f
        };
        var mvpt2 = new MovePointAsset
        {
            Id = new AssetId(mvpt2Id),
            Name = "DUPC_MVPT_2",
            Position = new System.Numerics.Vector3(100f, 5f, -20f),
            ZoneRadius = 4f
        };
        var surf1 = new SurfaceAsset
        {
            Id = new AssetId(surf1Id),
            Name = "DUPC_SURF_1"
        };
        surf1.Uvfxs[0].TranslationSpeed = new System.Numerics.Vector3(1f, 0f, 0f);
        var surf2 = new SurfaceAsset
        {
            Id = new AssetId(surf2Id),
            Name = "DUPC_SURF_2"
        };
        surf2.Uvfxs[0].TranslationSpeed = new System.Numerics.Vector3(0f, 3f, -2f);

        var archiveContext = new StubArchiveContext(
            AssetHost.FromEvilHop(mvpt1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(mvpt2, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(surf1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(surf2, GameVersion.BFBB, Platform.GameCube));

        var dupc = new DuplicatorAsset
        {
            Id = new AssetId(0x93000010u),
            Name = "TEST_DUPC"
        };
        dupc.Template.Position = new System.Numerics.Vector3(1f, 2f, 3f);
        dupc.Template.Scale = System.Numerics.Vector3.One;
        dupc.Template.Physical.ModelId = new AssetId(opaqueModelId);
        dupc.Template.Physical.SurfaceId = new AssetId(surf1Id);
        dupc.Template.MovePointId = new AssetId(mvpt1Id);

        var dupcHost = AssetHost.FromEvilHop(dupc, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopDupcRenderAdapter(dupcHost, dupc, assetRenderer, archiveContext);

        adapter.CalculateTransformation(sharpRenderer);
        Assert.Equal(new Vector3(1f, 2f, 3f), adapter.World.TranslationVector);
        Assert.Equal(new Vector3(1f, 2f, 3f), adapter.LocalWorld(sharpRenderer).TranslationVector);
        Assert.False(adapter.SpecialBlendMode(sharpRenderer));

        // Mutate template without calling CalculateTransformation or ResetMovementPreview:
        // hot-path methods must not resync templateProxy.
        dupc.Template.Position = new System.Numerics.Vector3(11f, 22f, 33f);
        dupc.Template.Physical.ModelId = new AssetId(blendModelId);
        Assert.Equal(new Vector3(1f, 2f, 3f), adapter.LocalWorld(sharpRenderer).TranslationVector);
        Assert.False(adapter.SpecialBlendMode(sharpRenderer));
        _ = adapter.ShouldDraw(sharpRenderer);
        _ = adapter.GetIntersectionPosition(sharpRenderer, new Ray(Vector3.Zero, Vector3.UnitZ));
        Assert.False(adapter.SpecialBlendMode(sharpRenderer));

        // CalculateTransformation refreshes templateProxy.
        adapter.CalculateTransformation(sharpRenderer);
        Assert.Equal(new Vector3(11f, 22f, 33f), adapter.World.TranslationVector);
        Assert.Equal(new Vector3(11f, 22f, 33f), adapter.LocalWorld(sharpRenderer).TranslationVector);
        Assert.True(adapter.SpecialBlendMode(sharpRenderer));

        // ResetMovementPreview refreshes templateProxy for Villain MovePointId and SurfaceId UV preview.
        bool previousMovementPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            adapter.UpdateMovementPreview(61.0); // localFrameCounter: -1 + 61 = 60
            Assert.Equal(new Vector3(1f, 0f, 0f), adapter.UvAnimOffset);

            dupc.Template.MovePointId = new AssetId(mvpt2Id);
            dupc.Template.Physical.SurfaceId = new AssetId(surf2Id);
            adapter.ResetMovementPreview();
            adapter.UpdateMovementPreview(61.0); // localFrameCounter: -1 + 61 = 60

            Assert.Equal(new Vector3(0f, 3f, -2f), adapter.UvAnimOffset);
            Vector3 previewPos = adapter.LocalWorld(sharpRenderer).TranslationVector;
            float expectedX = 100f + (float)(4f * Math.Cos(60.0 * Math.PI / 180.0));
            float expectedZ = -20f + (float)(4f * Math.Sin(60.0 * Math.PI / 180.0));
            Assert.Equal(expectedX, previewPos.X, precision: 3);
            Assert.Equal(5f, previewPos.Y, precision: 3);
            Assert.Equal(expectedZ, previewPos.Z, precision: 3);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousMovementPreview;
        }
    }

    [Fact]
    public void EvilHopTeleportDynaRenderAdapter_GetDistanceFrom_ResolvesBeforeFirstTransformAndReusesCachedPositionAfter()
    {
        Archive archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);

        var marker = new MarkerAsset
        {
            Id = new AssetId(0x94000001u),
            Name = "CACHED_TP_MRKR",
            Position = new System.Numerics.Vector3(10f, 0f, 0f)
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x94000002u),
            Name = "CACHED_TP_DYNA",
            MarkerId = new AssetId(markerHost.AssetID)
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        archive.AddNewAssetHost(markerHost, 0);
        archive.AddNewAssetHost(teleportHost, 0);

        var adapter = new EvilHopTeleportDynaRenderAdapter(teleportHost, teleport);

        // Before the first CalculateTransformation, GetDistanceFrom resolves live via ResolvePosition().
        Assert.Equal(10f, adapter.GetDistanceFrom(Vector3.Zero), precision: 4);
        marker.Position = new System.Numerics.Vector3(20f, 0f, 0f);
        Assert.Equal(20f, adapter.GetDistanceFrom(Vector3.Zero), precision: 4);

        // CalculateTransformation caches the resolved marker position.
        adapter.CalculateTransformation(null);
        Assert.Equal(20f, adapter.GetDistanceFrom(Vector3.Zero), precision: 4);

        // Mutating or removing the marker without re-running CalculateTransformation must reuse the cached position.
        marker.Position = new System.Numerics.Vector3(50f, 0f, 0f);
        Assert.Equal(20f, adapter.GetDistanceFrom(Vector3.Zero), precision: 4);

        archive.RemoveAsset(markerHost.AssetID);
        Assert.Equal(20f, adapter.GetDistanceFrom(Vector3.Zero), precision: 4);

        // Re-running CalculateTransformation refreshes the cache (now missing marker -> origin).
        adapter.CalculateTransformation(null);
        Assert.Equal(0f, adapter.GetDistanceFrom(Vector3.Zero), precision: 4);

        // Re-adding marker at a new position updates the cached position on next CalculateTransformation.
        marker.Position = new System.Numerics.Vector3(30f, 40f, 0f);
        archive.AddNewAssetHost(markerHost, 0);
        Assert.Equal(0f, adapter.GetDistanceFrom(Vector3.Zero), precision: 4);
        adapter.CalculateTransformation(null);
        Assert.Equal(50f, adapter.GetDistanceFrom(Vector3.Zero), precision: 4);
    }

    private sealed class StubRingDriverAdapter : AssetRenderAdapterBase, IDriverEntityRenderAdapter
    {
        private readonly Matrix localRotation;
        private readonly Func<SharpRenderer, HashSet<uint>, Matrix> localWorldFunc;

        public StubRingDriverAdapter(
            uint assetId,
            Matrix localRotation,
            Func<SharpRenderer, HashSet<uint>, Matrix> localWorldFunc)
        {
            AssetID = assetId;
            this.localRotation = localRotation;
            this.localWorldFunc = localWorldFunc;
        }

        public override uint AssetID { get; }
        public int TransformGeneration { get; set; }
        public override object TargetAsset => null;
        public override bool IsSelected => false;

        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) { }
        public override float GetDistanceFrom(Vector3 position) => 0f;

        public Matrix PlatLocalRotation() => localRotation;
        public Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited) => localWorldFunc(renderer, visited);
    }

    private static void AssertMatricesEqual(Matrix expected, Matrix actual, int precision = 4)
    {
        Assert.Equal(expected.M11, actual.M11, precision);
        Assert.Equal(expected.M12, actual.M12, precision);
        Assert.Equal(expected.M13, actual.M13, precision);
        Assert.Equal(expected.M14, actual.M14, precision);
        Assert.Equal(expected.M21, actual.M21, precision);
        Assert.Equal(expected.M22, actual.M22, precision);
        Assert.Equal(expected.M23, actual.M23, precision);
        Assert.Equal(expected.M24, actual.M24, precision);
        Assert.Equal(expected.M31, actual.M31, precision);
        Assert.Equal(expected.M32, actual.M32, precision);
        Assert.Equal(expected.M33, actual.M33, precision);
        Assert.Equal(expected.M34, actual.M34, precision);
        Assert.Equal(expected.M41, actual.M41, precision);
        Assert.Equal(expected.M42, actual.M42, precision);
        Assert.Equal(expected.M43, actual.M43, precision);
        Assert.Equal(expected.M44, actual.M44, precision);
    }

    [Theory]
    [InlineData(0.75f, -0.45f, 1.15f)]
    [InlineData(-1.2f, 0.85f, -0.6f)]
    [InlineData(MathUtil.PiOverTwo, MathUtil.PiOverFour, -MathUtil.PiOverFour)]
    public void EvilHopRingDynaRenderAdapter_World_MatchesExpectedMatrixForRadianRotations(
        float yawRadians,
        float pitchRadians,
        float rollRadians)
    {
        var position = new Vector3(4f, -2.5f, 9f);
        var expectedWorld =
            Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians) *
            Matrix.Translation(position);

        var ring = new RingDynamicAsset
        {
            Id = new AssetId(0x95000001u),
            Name = "EVILHOP_RING"
        };
        ring.Physical.Location = new System.Numerics.Vector3(position.X, position.Y, position.Z);
        ring.Physical.Direction = new System.Numerics.Vector3(yawRadians, pitchRadians, rollRadians);
        ring.Physical.Scale = System.Numerics.Vector3.One;

        var ringHost = AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube);
        var ringAdapter = new EvilHopRingDynaRenderAdapter(ringHost, ring);
        ringAdapter.CalculateTransformation(null);

        AssertMatricesEqual(expectedWorld, ringAdapter.World);
    }

    [Theory]
    [InlineData(0.75f, -0.45f, 1.15f)]
    [InlineData(-1.2f, 0.85f, -0.6f)]
    public void EvilHopRingDynaRenderAdapter_DrivenLocalWorld_MatchesLegacyDynaGObjectRingRotationForRadianAngles(
        float yawRadians,
        float pitchRadians,
        float rollRadians)
    {
        bool previousMovementPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
            var sharpRenderer = new SharpRenderer(assetRenderer);

            const uint driverId = 0x95000010u;
            var driverOrigin = new Vector3(2f, -1f, 3f);
            var driverPlat = new PlatformAsset
            {
                Id = new AssetId(driverId),
                Name = "RING_DRIVER_PLAT",
                Position = new System.Numerics.Vector3(driverOrigin.X, driverOrigin.Y, driverOrigin.Z),
                Scale = System.Numerics.Vector3.One
            };
            var archiveContext = new StubArchiveContext(
                AssetHost.FromEvilHop(driverPlat, GameVersion.Incredibles, Platform.GameCube));

            var ringPos = new Vector3(6f, 2f, -1f);
            var ring = new RingDynamicAsset
            {
                Id = new AssetId(0x95000011u),
                Name = "DRIVEN_ROTATED_RING"
            };
            ring.Physical.Location = new System.Numerics.Vector3(ringPos.X, ringPos.Y, ringPos.Z);
            ring.Physical.Direction = new System.Numerics.Vector3(yawRadians, pitchRadians, rollRadians);
            ring.Physical.Scale = System.Numerics.Vector3.One;
            ring.Physical.DrivenById = new AssetId(driverId);

            Matrix expectedOriginRotation = Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians);

            Matrix driverRotation = Matrix.RotationYawPitchRoll(0.4f, -0.25f, 0.3f);
            var driverMovedPos = new Vector3(15f, 5f, -4f);
            assetRenderer.AddRenderAdapter(new StubRingDriverAdapter(
                driverId,
                driverRotation,
                (_, _) => Matrix.Translation(driverMovedPos)));

            var ringHost = AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube);
            var ringAdapter = new EvilHopRingDynaRenderAdapter(ringHost, ring, archiveContext);
            ringAdapter.CalculateTransformation(sharpRenderer);

            EntityRenderAdapter.MovementPreview = true;
            Matrix drivenWorld = ringAdapter.LocalWorld(sharpRenderer);

            Matrix expectedDrivenWorld = expectedOriginRotation
                * Matrix.Translation(ringPos - driverOrigin)
                * driverRotation
                * Matrix.Translation(driverMovedPos);

            AssertMatricesEqual(expectedDrivenWorld, drivenWorld);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousMovementPreview;
        }
    }

    [Fact]
    public void EvilHopVillainEntityRenderAdapter_CachesMovePointParametersAcrossFramesWithoutContextChurn()
    {
        const uint childMvptId = 0x96000001u;
        const uint rootMvptId = 0x96000002u;

        var childMvpt = new MovePointAsset
        {
            Id = new AssetId(childMvptId),
            Name = "EVIL_CHILD_MVPT",
            Position = new System.Numerics.Vector3(10f, 2f, 3f),
            ZoneRadius = 5f
        };
        var rootMvpt = new MovePointAsset
        {
            Id = new AssetId(rootMvptId),
            Name = "EVIL_ROOT_MVPT",
            Position = System.Numerics.Vector3.Zero,
            ZoneRadius = -1f
        };
        rootMvpt.SiblingIds.Add(childMvpt.Id);

        var context = new StubArchiveContext(
            AssetHost.FromEvilHop(rootMvpt, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(childMvpt, GameVersion.BFBB, Platform.GameCube));

        var villain = new VillainAsset
        {
            Id = new AssetId(0x96000003u),
            Name = "EVIL_CACHED_VIL",
            Position = new System.Numerics.Vector3(1f, 2f, 3f),
            Scale = System.Numerics.Vector3.One,
            MovePointId = new AssetId(rootMvptId)
        };
        var villainHost = AssetHost.FromEvilHop(villain, GameVersion.N100F, Platform.GameCube);
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = new SharpRenderer(assetRenderer);

        var adapter = Assert.IsType<EvilHopVillainEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(villainHost, villain, assetRenderer, context));

        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            adapter.CalculateTransformation(sharpRenderer);

            Assert.Equal(rootMvptId, adapter.CachedMovePointId);
            Assert.True(adapter.HasCachedMovePoint);
            int callsAfterReset = context.TryGetHostCalls;
            Assert.True(callsAfterReset > 0);

            for (int frame = 0; frame < 10; frame++)
            {
                adapter.UpdateMovementPreview(1.0);
                Matrix previewWorld = adapter.LocalWorld(sharpRenderer);
                Assert.Equal(2f, previewWorld.M42, precision: 3);
                Assert.True(adapter.IsTransformCacheValid(sharpRenderer));
            }

            Assert.Equal(callsAfterReset, context.TryGetHostCalls);

            childMvpt.ZoneRadius = 10f;
            adapter.ResetMovementPreview();
            Assert.True(context.TryGetHostCalls > callsAfterReset);

            adapter.UpdateMovementPreview(1.0); // localFrameCounter == 0 => cos(0)=1, sin(0)=0
            Matrix updatedWorld = adapter.LocalWorld(sharpRenderer);
            Assert.Equal(20f, updatedWorld.TranslationVector.X, precision: 3);
            Assert.Equal(2f, updatedWorld.TranslationVector.Y, precision: 3);
            Assert.Equal(3f, updatedWorld.TranslationVector.Z, precision: 3);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void EvilHopVillainEntityRenderAdapter_InvalidatesOnMovePointIdMutationAndFallsBackToStaticWorldWhenCleared()
    {
        const uint mvpt1Id = 0x96000011u;
        const uint mvpt2Id = 0x96000012u;

        var mvpt1 = new MovePointAsset
        {
            Id = new AssetId(mvpt1Id),
            Name = "EVIL_VIL_MVPT_1",
            Position = new System.Numerics.Vector3(10f, 1f, 2f),
            ZoneRadius = 3f
        };
        var mvpt2 = new MovePointAsset
        {
            Id = new AssetId(mvpt2Id),
            Name = "EVIL_VIL_MVPT_2",
            Position = new System.Numerics.Vector3(40f, 5f, -6f),
            ZoneRadius = 7f
        };

        var context = new StubArchiveContext(
            AssetHost.FromEvilHop(mvpt1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(mvpt2, GameVersion.BFBB, Platform.GameCube));

        var villain = new VillainAsset
        {
            Id = new AssetId(0x96000013u),
            Name = "EVIL_MUTATING_VIL",
            Position = new System.Numerics.Vector3(-4f, 8f, 12f),
            Scale = System.Numerics.Vector3.One,
            MovePointId = new AssetId(mvpt1Id)
        };
        var villainHost = AssetHost.FromEvilHop(villain, GameVersion.N100F, Platform.GameCube);
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = new SharpRenderer(assetRenderer);

        var adapter = Assert.IsType<EvilHopVillainEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(villainHost, villain, assetRenderer, context));

        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            adapter.CalculateTransformation(sharpRenderer);
            adapter.UpdateMovementPreview(1.0); // localFrameCounter == 0

            Matrix firstWorld = adapter.LocalWorld(sharpRenderer);
            Assert.Equal(13f, firstWorld.TranslationVector.X, precision: 3);
            Assert.Equal(1f, firstWorld.TranslationVector.Y, precision: 3);
            Assert.Equal(2f, firstWorld.TranslationVector.Z, precision: 3);
            Assert.True(adapter.IsTransformCacheValid(sharpRenderer));

            // Mutating MovePointId invalidates transform cache and recomputes from mvpt2.
            villain.MovePointId = new AssetId(mvpt2Id);
            Assert.False(adapter.IsTransformCacheValid(sharpRenderer));

            Matrix secondWorld = adapter.LocalWorld(sharpRenderer);
            Assert.Equal(mvpt2Id, adapter.CachedMovePointId);
            Assert.True(adapter.HasCachedMovePoint);
            Assert.Equal(47f, secondWorld.TranslationVector.X, precision: 3);
            Assert.Equal(5f, secondWorld.TranslationVector.Y, precision: 3);
            Assert.Equal(-6f, secondWorld.TranslationVector.Z, precision: 3);
            Assert.True(adapter.IsTransformCacheValid(sharpRenderer));

            // Clearing MovePointId invalidates cache and falls back to static World.
            villain.MovePointId = new AssetId(0);
            Assert.False(adapter.IsTransformCacheValid(sharpRenderer));

            Matrix clearedWorld = adapter.LocalWorld(sharpRenderer);
            Assert.Equal(adapter.World, clearedWorld);
            Assert.Equal(0u, adapter.CachedMovePointId);
            Assert.False(adapter.HasCachedMovePoint);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void EvilHopVillainEntityRenderAdapter_LocalWorld_WhenMovementPreviewIsFalse_PreservesCachedMovePointState()
    {
        const uint mvptId = 0x96000021u;

        var mvpt = new MovePointAsset
        {
            Id = new AssetId(mvptId),
            Name = "EVIL_VIL_PRESERVE_MVPT",
            Position = new System.Numerics.Vector3(12f, 3f, 4f),
            ZoneRadius = 5f
        };
        var context = new StubArchiveContext(
            AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube));

        var villain = new VillainAsset
        {
            Id = new AssetId(0x96000022u),
            Name = "EVIL_PRESERVE_VIL",
            Position = new System.Numerics.Vector3(1f, 2f, 3f),
            Scale = System.Numerics.Vector3.One,
            MovePointId = new AssetId(mvptId)
        };
        var villainHost = AssetHost.FromEvilHop(villain, GameVersion.N100F, Platform.GameCube);
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = new SharpRenderer(assetRenderer);

        var adapter = Assert.IsType<EvilHopVillainEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(villainHost, villain, assetRenderer, context));

        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            adapter.CalculateTransformation(sharpRenderer);

            Assert.Equal(mvptId, adapter.CachedMovePointId);
            Assert.True(adapter.HasCachedMovePoint);
            int generationBefore = adapter.TransformGeneration;

            EntityRenderAdapter.MovementPreview = false;
            for (int i = 0; i < 3; i++)
            {
                Matrix nonPreviewWorld = adapter.LocalWorld(sharpRenderer);
                Assert.Equal(adapter.World, nonPreviewWorld);
                Assert.Equal(mvptId, adapter.CachedMovePointId);
                Assert.True(adapter.HasCachedMovePoint);
                Assert.Equal(generationBefore, adapter.TransformGeneration);
            }

            EntityRenderAdapter.MovementPreview = true;
            villain.MovePointId = new AssetId(0);
            Matrix previewClearedWorld = adapter.LocalWorld(sharpRenderer);
            Assert.Equal(adapter.World, previewClearedWorld);
            Assert.Equal(0u, adapter.CachedMovePointId);
            Assert.False(adapter.HasCachedMovePoint);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void EvilHopDupcRenderAdapter_DelegatesToEvilHopVillainEntityRenderAdapterForMovePointPreview()
    {
        const uint mvptId = 0x96000031u;

        var mvpt = new MovePointAsset
        {
            Id = new AssetId(mvptId),
            Name = "DUPC_DELEGATION_MVPT",
            Position = new System.Numerics.Vector3(25f, 4f, -8f),
            ZoneRadius = 6f
        };
        var context = new StubArchiveContext(
            AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube));

        var dupc = new DuplicatorAsset
        {
            Id = new AssetId(0x96000032u),
            Name = "DUPC_DELEGATION"
        };
        dupc.Template.Position = new System.Numerics.Vector3(2f, 3f, 4f);
        dupc.Template.Scale = System.Numerics.Vector3.One;
        dupc.Template.MovePointId = new AssetId(mvptId);

        var dupcHost = AssetHost.FromEvilHop(dupc, GameVersion.BFBB, Platform.GameCube);
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = new SharpRenderer(assetRenderer);

        var adapter = new EvilHopDupcRenderAdapter(dupcHost, dupc, assetRenderer, context);
        var inner = Assert.IsType<EvilHopVillainEntityRenderAdapter>(adapter.InnerAdapter);

        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            adapter.CalculateTransformation(sharpRenderer);
            Assert.Equal(mvptId, inner.CachedMovePointId);
            Assert.True(inner.HasCachedMovePoint);

            EntityRenderAdapter.MovementPreview = true;
            adapter.UpdateMovementPreview(1.0); // localFrameCounter == 0 => cos(0)=1, sin(0)=0
            Vector3 previewPos = adapter.LocalWorld(sharpRenderer).TranslationVector;
            Assert.Equal(31f, previewPos.X, precision: 3);
            Assert.Equal(4f, previewPos.Y, precision: 3);
            Assert.Equal(-8f, previewPos.Z, precision: 3);

            // Clearing template MovePointId and resetting falls back to static World.
            dupc.Template.MovePointId = new AssetId(0);
            adapter.ResetMovementPreview();
            Assert.Equal(0u, inner.CachedMovePointId);
            Assert.False(inner.HasCachedMovePoint);
            Assert.Equal(adapter.World, adapter.LocalWorld(sharpRenderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }
}
