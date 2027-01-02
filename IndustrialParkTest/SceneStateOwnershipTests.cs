using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

public class SceneStateOwnershipTests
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
        public List<RenderWareFile.Triangle> ConeTriangles { get; set; }
        public List<Vector3> PyramidVertices { get; set; }
        public List<RenderWareFile.Triangle> PyramidTriangles { get; set; }
        public List<Vector3> TorusVertices { get; set; }
        public List<RenderWareFile.Triangle> TorusTriangles { get; set; }
        public List<Vector3> CubeVertices { get; set; }
        public List<RenderWareFile.Triangle> CubeTriangles { get; set; }

        public List<IAssetRenderAdapter> CalculatedTransformAdapters { get; } = [];

        public void CalculateTransformation(IRenderableAsset asset) { }

        public void CalculateTransformation(IAssetRenderAdapter adapter)
        {
            CalculatedTransformAdapters.Add(adapter);
        }

        public void CalculateTransformation(Asset asset) { }
        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> action) { }
    }

    private sealed class TrackingModelAdapter : IModelResourceAdapter
    {
        public TrackingModelAdapter(uint assetId)
        {
            AssetID = assetId;
        }

        public uint AssetID { get; }
        public object TargetAsset => this;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix => Matrix.Identity;

        public List<PipeInfo> ActivePipeline { get; private set; }
        public int SetPipelineCalls { get; private set; }
        public int ResetPipelineCalls { get; private set; }

        public void SetPipeline(IEnumerable<PipeInfo> piptEntries)
        {
            SetPipelineCalls++;
            ActivePipeline = piptEntries != null ? new List<PipeInfo>(piptEntries) : [];
        }

        public void ResetPipeline()
        {
            ResetPipelineCalls++;
            ActivePipeline = null;
        }

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => ActivePipeline != null && ActivePipeline.Count > 0;
        public void ApplyScale(Vector3 factor) { }
    }

    private static Archive CreateHeadlessArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        bool subscriptions = false)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: subscriptions,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static T Uninitialized<T>(uint assetId, AssetType assetType) where T : Asset
    {
        var asset = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        asset.assetID = assetId;
        asset.assetType = assetType;
        asset.assetName = $"TEST_{assetId:X8}";
        return asset;
    }

    private static PipeInfo CreateLegacyPipeInfo(uint modelId, BlendFactorType srcBlend, BlendFactorType dstBlend)
    {
        PipeInfo info = PipeInfo.Create(GameVersion.BFBB);
        info.Model = modelId;
        info.SourceBlend = srcBlend;
        info.DestinationBlend = dstBlend;
        return info;
    }

    private static PipeInfoTableAsset.Entry CreateEvilHopPipeEntry(
        uint modelId,
        BlendFactorType srcBlend,
        BlendFactorType dstBlend)
    {
        PipeInfo legacy = CreateLegacyPipeInfo(modelId, srcBlend, dstBlend);
        return new PipeInfoTableAsset.Entry
        {
            ModelId = new AssetId(modelId),
            SubObjectBits = uint.MaxValue,
            Flags = new PipeInfoTableAsset.RenderBehavior(legacy.PipeFlags)
        };
    }

    // -------------------------------------------------------------------------
    // 1. PIPT edit & delete resets + cross-archive restore (Legacy & EvilHop)
    // -------------------------------------------------------------------------

    [Fact]
    public void LegacyPiptDescriptor_EditAndNonDisposingDelete_ResetsRemovedModelsAndRestoresOtherArchive()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var model1 = new TrackingModelAdapter(0x1001u);
        var model2 = new TrackingModelAdapter(0x1002u);
        renderer.AddModelAdapter(model1);
        renderer.AddModelAdapter(model2);

        Archive archiveA = CreateHeadlessArchive();
        Archive archiveB = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var piptA = new PipeInfoTableAsset { Id = new AssetId(0x1101u), Name = "PIPT_A" };
        piptA.Entries.Add(CreateEvilHopPipeEntry(model1.AssetID, BlendFactorType.SourceAlpha, BlendFactorType.InverseSourceAlpha));
        piptA.Entries.Add(CreateEvilHopPipeEntry(model2.AssetID, BlendFactorType.One, BlendFactorType.One));
        var piptAHost = AssetHost.FromEvilHop(piptA, GameVersion.BFBB, archiveA.Platform);

        var piptB = new PipeInfoTableAsset { Id = new AssetId(0x1102u), Name = "PIPT_B" };
        piptB.Entries.Add(CreateEvilHopPipeEntry(model2.AssetID, BlendFactorType.DestinationColor, BlendFactorType.Zero));
        var piptBHost = AssetHost.FromEvilHop(piptB, GameVersion.BFBB, archiveB.Platform);

        archiveA.AddNewAssetHost(piptAHost, 0);
        Assert.NotNull(model1.ActivePipeline);
        Assert.Equal(BlendFactorType.SourceAlpha, Assert.Single(model1.ActivePipeline).SourceBlend);
        Assert.NotNull(model2.ActivePipeline);
        Assert.Equal(BlendFactorType.One, Assert.Single(model2.ActivePipeline).SourceBlend);

        archiveB.AddNewAssetHost(piptBHost, 0);
        Assert.Equal(BlendFactorType.DestinationColor, Assert.Single(model2.ActivePipeline).SourceBlend);

        // Edit piptA to remove model1 -> model1 must be reset, while model2 retains piptB's override.
        piptA.Entries.Clear();
        piptA.Entries.Add(CreateEvilHopPipeEntry(model2.AssetID, BlendFactorType.One, BlendFactorType.One));
        piptAHost.NotifyAssetChanged(false);
        Assert.Null(model1.ActivePipeline);
        Assert.Equal(1, model1.ResetPipelineCalls);
        Assert.Equal(BlendFactorType.DestinationColor, Assert.Single(model2.ActivePipeline).SourceBlend);

        // Delete piptB with isDisposing == false -> model2 must fall back to piptA's active entry.
        archiveB.RemoveAsset(piptBHost.AssetID);
        Assert.NotNull(model2.ActivePipeline);
        Assert.Equal(BlendFactorType.One, Assert.Single(model2.ActivePipeline).SourceBlend);

        // Delete piptA with isDisposing == false -> model2 must now be reset completely.
        archiveA.RemoveAsset(piptAHost.AssetID);
        Assert.Null(model2.ActivePipeline);
        Assert.Equal(1, model2.ResetPipelineCalls);
    }

    [Fact]
    public void EvilHopPiptDescriptor_EditAndNonDisposingDelete_ResetsRemovedModelsAndRestoresOtherArchive()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var model1 = new TrackingModelAdapter(0x1201u);
        var model2 = new TrackingModelAdapter(0x1202u);
        renderer.AddModelAdapter(model1);
        renderer.AddModelAdapter(model2);

        Archive archiveA = CreateHeadlessArchive();
        Archive archiveB = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var piptA = new PipeInfoTableAsset { Id = new AssetId(0x1301u), Name = "EH_PIPT_A" };
        piptA.Entries.Add(CreateEvilHopPipeEntry(model1.AssetID, BlendFactorType.SourceAlpha, BlendFactorType.InverseSourceAlpha));
        piptA.Entries.Add(CreateEvilHopPipeEntry(model2.AssetID, BlendFactorType.One, BlendFactorType.One));
        var hostA = AssetHost.FromEvilHop(piptA, GameVersion.BFBB, Platform.GameCube);

        var piptB = new PipeInfoTableAsset { Id = new AssetId(0x1302u), Name = "EH_PIPT_B" };
        piptB.Entries.Add(CreateEvilHopPipeEntry(model2.AssetID, BlendFactorType.DestinationColor, BlendFactorType.Zero));
        var hostB = AssetHost.FromEvilHop(piptB, GameVersion.BFBB, Platform.GameCube);

        archiveA.AddNewAssetHost(hostA, 0);
        Assert.Equal(BlendFactorType.SourceAlpha, Assert.Single(model1.ActivePipeline).SourceBlend);
        Assert.Equal(BlendFactorType.One, Assert.Single(model2.ActivePipeline).SourceBlend);

        archiveB.AddNewAssetHost(hostB, 0);
        Assert.Equal(BlendFactorType.DestinationColor, Assert.Single(model2.ActivePipeline).SourceBlend);

        // Edit piptA to remove model1 -> model1 is reset; model2 stays on piptB.
        piptA.Entries.RemoveAt(0);
        hostA.NotifyAssetChanged(hard: false);
        Assert.Null(model1.ActivePipeline);
        Assert.Equal(1, model1.ResetPipelineCalls);
        Assert.Equal(BlendFactorType.DestinationColor, Assert.Single(model2.ActivePipeline).SourceBlend);

        // Remove piptB with isDisposing == false -> model2 restores piptA's blend mode.
        archiveB.RemoveAsset(hostB.AssetID);
        Assert.NotNull(model2.ActivePipeline);
        Assert.Equal(BlendFactorType.One, Assert.Single(model2.ActivePipeline).SourceBlend);

        // Remove piptA with isDisposing == false -> model2 resets.
        archiveA.RemoveAsset(hostA.AssetID);
        Assert.Null(model2.ActivePipeline);
        Assert.Equal(1, model2.ResetPipelineCalls);
    }

    // -------------------------------------------------------------------------
    // 2. PICK multi-archive isolation & restore (Legacy, EvilHop, ArchiveSubscriber)
    // -------------------------------------------------------------------------

    [Fact]
    public void LegacyPickDescriptor_MultiArchiveEditAndRemove_PreservesAndRestoresEntries()
    {
        const uint sharedHash = 0x2001u;
        const uint onlyAHash = 0x2002u;
        const uint onlyBHash = 0x2003u;
        const uint addedBHash = 0x2004u;

        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archiveA = CreateHeadlessArchive();
        Archive archiveB = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var pickA = new EvilHop.Assets.PickupTableAsset { Id = new EvilHop.Common.AssetId(0x2101u), Name = "PICK_A" };
        pickA.Entries.Add(new EvilHop.Assets.PickupTableAsset.Entry { PickupHash = sharedHash, ModelId = new EvilHop.Common.AssetId(0xA001u) });
        pickA.Entries.Add(new EvilHop.Assets.PickupTableAsset.Entry { PickupHash = onlyAHash, ModelId = new EvilHop.Common.AssetId(0xA002u) });
        var pickB = new EvilHop.Assets.PickupTableAsset { Id = new EvilHop.Common.AssetId(0x2102u), Name = "PICK_B" };
        pickB.Entries.Add(new EvilHop.Assets.PickupTableAsset.Entry { PickupHash = sharedHash, ModelId = new EvilHop.Common.AssetId(0xB001u) });
        pickB.Entries.Add(new EvilHop.Assets.PickupTableAsset.Entry { PickupHash = onlyBHash, ModelId = new EvilHop.Common.AssetId(0xB002u) });

        var hostA = AssetHost.FromEvilHop(pickA, archiveA.Game, archiveA.Platform);
        var hostB = AssetHost.FromEvilHop(pickB, archiveB.Game, archiveB.Platform);
        archiveA.AddNewAssetHost(hostA, 0);
        archiveB.AddNewAssetHost(hostB, 0);

        // Loading Archive B must NOT wipe Archive A's unique entries.
        Assert.True(renderer.SceneState.TryGetPickupModel(onlyAHash, out uint modelA));
        Assert.Equal(0xA002u, modelA);
        Assert.True(renderer.SceneState.TryGetPickupModel(sharedHash, out uint sharedModel));
        Assert.Equal(0xB001u, sharedModel);
        Assert.True(renderer.SceneState.TryGetPickupModel(onlyBHash, out uint modelB));
        Assert.Equal(0xB002u, modelB);

        // Editing Archive B to drop sharedHash & onlyBHash and add addedBHash restores sharedHash from A.
        pickB.Entries.Clear();
        pickB.Entries.Add(new EvilHop.Assets.PickupTableAsset.Entry { PickupHash = addedBHash, ModelId = new EvilHop.Common.AssetId(0xB003u) });
        hostB.NotifyAssetChanged(hard: false);

        Assert.False(renderer.SceneState.TryGetPickupModel(onlyBHash, out _));
        Assert.True(renderer.SceneState.TryGetPickupModel(addedBHash, out uint newModelB));
        Assert.Equal(0xB003u, newModelB);
        Assert.True(renderer.SceneState.TryGetPickupModel(sharedHash, out uint restoredShared));
        Assert.Equal(0xA001u, restoredShared);
        Assert.True(renderer.SceneState.TryGetPickupModel(onlyAHash, out uint preservedA));
        Assert.Equal(0xA002u, preservedA);

        // Removing Archive B removes only B's entries.
        archiveB.RemoveAsset(hostB.AssetID);
        Assert.False(renderer.SceneState.TryGetPickupModel(addedBHash, out _));
        Assert.True(renderer.SceneState.TryGetPickupModel(sharedHash, out uint stillA));
        Assert.Equal(0xA001u, stillA);

        archiveA.RemoveAsset(hostA.AssetID);
        Assert.False(renderer.SceneState.TryGetPickupModel(sharedHash, out _));
        Assert.False(renderer.SceneState.TryGetPickupModel(onlyAHash, out _));
    }

    [Fact]
    public void EvilHopPickDescriptorAndArchiveSubscriber_MultiArchiveIsolationAndRestore()
    {
        const uint sharedHash = 0x2201u;
        const uint onlyAHash = 0x2202u;
        const uint onlyBHash = 0x2203u;

        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archiveA = CreateHeadlessArchive(subscriptions: true);
        Archive archiveB = CreateHeadlessArchive(subscriptions: true);
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var pickA = new PickupTableAsset { Id = new AssetId(0x2301u), Name = "EH_PICK_A" };
        pickA.Entries.Add(new PickupTableAsset.Entry { PickupHash = sharedHash, ModelId = new AssetId(0xAA01u) });
        pickA.Entries.Add(new PickupTableAsset.Entry { PickupHash = onlyAHash, ModelId = new AssetId(0xAA02u) });
        var hostA = AssetHost.FromEvilHop(pickA, GameVersion.BFBB, Platform.GameCube);

        var pickB = new PickupTableAsset { Id = new AssetId(0x2302u), Name = "EH_PICK_B" };
        pickB.Entries.Add(new PickupTableAsset.Entry { PickupHash = sharedHash, ModelId = new AssetId(0xBB01u) });
        pickB.Entries.Add(new PickupTableAsset.Entry { PickupHash = onlyBHash, ModelId = new AssetId(0xBB02u) });
        var hostB = AssetHost.FromEvilHop(pickB, GameVersion.BFBB, Platform.GameCube);

        try
        {
            archiveA.AddNewAssetHost(hostA, 0);
            archiveB.AddNewAssetHost(hostB, 0);

            // Both renderer.SceneState and SceneStateService.Default preserve A's entries and override sharedHash with B.
            foreach (SceneStateService state in new[] { renderer.SceneState, SceneStateService.Default })
            {
                Assert.True(state.TryGetPickupModel(onlyAHash, out uint aModel));
                Assert.Equal(0xAA02u, aModel);
                Assert.True(state.TryGetPickupModel(sharedHash, out uint bShared));
                Assert.Equal(0xBB01u, bShared);
                Assert.True(state.TryGetPickupModel(onlyBHash, out uint bModel));
                Assert.Equal(0xBB02u, bModel);
            }

            // Closing Archive B restores Archive A's sharedHash on both renderer and default state.
            archiveB.RemoveAsset(hostB.AssetID);
            foreach (SceneStateService state in new[] { renderer.SceneState, SceneStateService.Default })
            {
                Assert.False(state.TryGetPickupModel(onlyBHash, out _));
                Assert.True(state.TryGetPickupModel(sharedHash, out uint restoredA));
                Assert.Equal(0xAA01u, restoredA);
                Assert.True(state.TryGetPickupModel(onlyAHash, out uint keptA));
                Assert.Equal(0xAA02u, keptA);
            }
        }
        finally
        {
            archiveB.RemoveAsset(hostB.AssetID);
            archiveA.RemoveAsset(hostA.AssetID);
        }

        Assert.False(renderer.SceneState.TryGetPickupModel(sharedHash, out _));
        Assert.False(SceneStateService.Default.TryGetPickupModel(sharedHash, out _));
    }

    // -------------------------------------------------------------------------
    // 3. LODT edit (deleted/renamed BaseModel) & cross-archive restore
    // -------------------------------------------------------------------------

    [Fact]
    public void LegacyLodtDescriptor_EditRenameAndRemove_CleansStaleDistancesAndRestoresOtherArchive()
    {
        const uint sharedModel = 0x3001u;
        const uint onlyAModel = 0x3002u;
        const uint renamedOldModel = 0x3003u;
        const uint renamedNewModel = 0x3004u;

        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archiveA = CreateHeadlessArchive();
        Archive archiveB = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var lodtA = new LODTableAsset { Id = new AssetId(0x3101u), Name = "LODT_A" };
        lodtA.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(sharedModel), NoRenderDistance = 110f });
        lodtA.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(onlyAModel), NoRenderDistance = 220f });
        var lodtAHost = AssetHost.FromEvilHop(lodtA, GameVersion.BFBB, archiveA.Platform);

        var lodtB = new LODTableAsset { Id = new AssetId(0x3102u), Name = "LODT_B" };
        lodtB.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(sharedModel), NoRenderDistance = 330f });
        lodtB.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(renamedOldModel), NoRenderDistance = 440f });
        var lodtBHost = AssetHost.FromEvilHop(lodtB, GameVersion.BFBB, archiveB.Platform);

        archiveA.AddNewAssetHost(lodtAHost, 0);
        archiveB.AddNewAssetHost(lodtBHost, 0);

        Assert.Equal(330f, renderer.SceneState.GetMaxDistance(sharedModel));
        Assert.Equal(220f, renderer.SceneState.GetMaxDistance(onlyAModel));
        Assert.Equal(440f, renderer.SceneState.GetMaxDistance(renamedOldModel));

        // Edit lodtB: remove sharedModel and rename renamedOldModel -> renamedNewModel.
        lodtB.Entries.Clear();
        lodtB.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(renamedNewModel), NoRenderDistance = 550f });
        lodtBHost.NotifyAssetChanged(false);

        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(renamedOldModel));
        Assert.Equal(550f, renderer.SceneState.GetMaxDistance(renamedNewModel));
        Assert.Equal(110f, renderer.SceneState.GetMaxDistance(sharedModel));
        Assert.Equal(220f, renderer.SceneState.GetMaxDistance(onlyAModel));

        // Remove lodtB -> renamedNewModel clears, A's entries remain.
        archiveB.RemoveAsset(lodtBHost.AssetID);
        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(renamedNewModel));
        Assert.Equal(110f, renderer.SceneState.GetMaxDistance(sharedModel));

        // Remove lodtA -> all clear.
        archiveA.RemoveAsset(lodtAHost.AssetID);
        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(sharedModel));
        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(onlyAModel));
    }

    [Fact]
    public void EvilHopLodtDescriptorAndArchiveSubscriber_EditRenameAndRemove_CleansAndRestores()
    {
        const uint sharedModel = 0x3201u;
        const uint renamedOldModel = 0x3202u;
        const uint renamedNewModel = 0x3203u;

        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archiveA = CreateHeadlessArchive(subscriptions: true);
        Archive archiveB = CreateHeadlessArchive(subscriptions: true);
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var lodtA = new LODTableAsset { Id = new AssetId(0x3301u), Name = "EH_LODT_A" };
        lodtA.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(sharedModel), NoRenderDistance = 125f });
        var hostA = AssetHost.FromEvilHop(lodtA, GameVersion.BFBB, Platform.GameCube);

        var lodtB = new LODTableAsset { Id = new AssetId(0x3302u), Name = "EH_LODT_B" };
        lodtB.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(sharedModel), NoRenderDistance = 325f });
        lodtB.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(renamedOldModel), NoRenderDistance = 425f });
        var hostB = AssetHost.FromEvilHop(lodtB, GameVersion.BFBB, Platform.GameCube);

        try
        {
            archiveA.AddNewAssetHost(hostA, 0);
            archiveB.AddNewAssetHost(hostB, 0);

            foreach (SceneStateService state in new[] { renderer.SceneState, SceneStateService.Default })
            {
                Assert.Equal(325f, state.GetMaxDistance(sharedModel));
                Assert.Equal(425f, state.GetMaxDistance(renamedOldModel));
            }

            // Edit hostB: remove sharedModel and rename renamedOldModel -> renamedNewModel.
            lodtB.Entries.Clear();
            lodtB.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(renamedNewModel), NoRenderDistance = 525f });
            hostB.NotifyAssetChanged(hard: false);

            foreach (SceneStateService state in new[] { renderer.SceneState, SceneStateService.Default })
            {
                Assert.Equal(SharpRenderer.DefaultLODTDistance, state.GetMaxDistance(renamedOldModel));
                Assert.Equal(525f, state.GetMaxDistance(renamedNewModel));
                Assert.Equal(125f, state.GetMaxDistance(sharedModel));
            }

            archiveB.RemoveAsset(hostB.AssetID);
            foreach (SceneStateService state in new[] { renderer.SceneState, SceneStateService.Default })
            {
                Assert.Equal(SharpRenderer.DefaultLODTDistance, state.GetMaxDistance(renamedNewModel));
                Assert.Equal(125f, state.GetMaxDistance(sharedModel));
            }
        }
        finally
        {
            archiveB.RemoveAsset(hostB.AssetID);
            archiveA.RemoveAsset(hostA.AssetID);
        }

        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(sharedModel));
        Assert.Equal(SharpRenderer.DefaultLODTDistance, SceneStateService.Default.GetMaxDistance(sharedModel));
    }

    // -------------------------------------------------------------------------
    // 4. ENV removal light-kit cleanup & fallback/re-evaluation (Legacy & EvilHop)
    // -------------------------------------------------------------------------

    [Fact]
    public void LegacyEnvDescriptor_RemovalClearsClaimAndFallsBackToRemainingEnvOrLkit()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archiveA = CreateHeadlessArchive();
        Archive archiveB = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var lkitA = Uninitialized<AssetLKIT>(0x4001u, AssetType.LightKit);
        var lkitB = Uninitialized<AssetLKIT>(0x4002u, AssetType.LightKit);
        var envA = new EnvironmentAsset { Id = new AssetId(0x4011u), Name = "ENV_A", ObjectLightKitId = new AssetId(lkitA.assetID) };
        var envB = new EnvironmentAsset { Id = new AssetId(0x4012u), Name = "ENV_B", ObjectLightKitId = new AssetId(lkitB.assetID) };
        var envNone = new EnvironmentAsset { Id = new AssetId(0x4013u), Name = "ENV_NONE", ObjectLightKitId = new AssetId(0) };

        archiveA.AddNewAssetHost(AssetHost.FromLegacy(lkitA, archiveA.Platform), 0);
        archiveB.AddNewAssetHost(AssetHost.FromLegacy(lkitB, archiveB.Platform), 0);
        archiveA.AddNewAssetHost(AssetHost.FromEvilHop(envA, GameVersion.BFBB, archiveA.Platform), 0);
        Assert.Same(lkitA, renderer.SceneState.SceneLightKit);

        archiveB.AddNewAssetHost(AssetHost.FromEvilHop(envB, GameVersion.BFBB, archiveB.Platform), 0);
        Assert.Same(lkitB, renderer.SceneState.SceneLightKit);

        // An ENV with Object_LightKit = 0 clears active light kit while present, then restores envB on removal.
        archiveB.AddNewAssetHost(AssetHost.FromEvilHop(envNone, GameVersion.BFBB, archiveB.Platform), 0);
        Assert.Null(renderer.SceneState.SceneLightKit);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        archiveB.RemoveAsset(envNone.Id.Value);
        Assert.Same(lkitB, renderer.SceneState.SceneLightKit);

        // Removing envB falls back to remaining active envA (lkitA).
        archiveB.RemoveAsset(envB.Id.Value);
        Assert.Same(lkitA, renderer.SceneState.SceneLightKit);

        // Removing envA falls back to remaining active LKIT stack (lkitB was added after lkitA).
        archiveA.RemoveAsset(envA.Id.Value);
        Assert.Same(lkitB, renderer.SceneState.SceneLightKit);

        // Removing both LKITs clears active light kit completely.
        archiveB.RemoveAsset(lkitB.assetID);
        Assert.Same(lkitA, renderer.SceneState.SceneLightKit);
        archiveA.RemoveAsset(lkitA.assetID);
        Assert.Null(renderer.SceneState.SceneLightKit);
        Assert.Null(renderer.SceneState.ActiveLightKitState);
    }

    [Fact]
    public void EvilHopEnvDescriptor_RemovalClearsClaimAndFallsBackToRemainingEnvOrLkit()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archiveA = CreateHeadlessArchive();
        Archive archiveB = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var lkitA = new LightKitAsset { Id = new AssetId(0x4101u), Name = "EH_LKIT_A" };
        lkitA.Lights.Add(new LightKitAsset.Light { Type = LightKitAsset.Light.Shape.Ambient, Color = new Rgba(0.2f, 0.3f, 0.4f, 1f) });
        var lkitHostA = AssetHost.FromEvilHop(lkitA, GameVersion.BFBB, Platform.GameCube);

        var lkitB = new LightKitAsset { Id = new AssetId(0x4102u), Name = "EH_LKIT_B" };
        lkitB.Lights.Add(new LightKitAsset.Light { Type = LightKitAsset.Light.Shape.Ambient, Color = new Rgba(0.5f, 0.6f, 0.7f, 1f) });
        var lkitHostB = AssetHost.FromEvilHop(lkitB, GameVersion.BFBB, Platform.GameCube);

        var envA = new EnvironmentAsset { Id = new AssetId(0x4111u), Name = "EH_ENV_A", ObjectLightKitId = new AssetId(lkitHostA.AssetID) };
        var envHostA = AssetHost.FromEvilHop(envA, GameVersion.BFBB, Platform.GameCube);

        var envB = new EnvironmentAsset { Id = new AssetId(0x4112u), Name = "EH_ENV_B", ObjectLightKitId = new AssetId(lkitHostB.AssetID) };
        var envHostB = AssetHost.FromEvilHop(envB, GameVersion.BFBB, Platform.GameCube);

        var envNone = new EnvironmentAsset { Id = new AssetId(0x4113u), Name = "EH_ENV_NONE", ObjectLightKitId = new AssetId(0) };
        var envHostNone = AssetHost.FromEvilHop(envNone, GameVersion.BFBB, Platform.GameCube);

        archiveA.AddNewAssetHost(lkitHostA, 0);
        archiveB.AddNewAssetHost(lkitHostB, 0);
        archiveA.AddNewAssetHost(envHostA, 0);
        Assert.Equal(lkitHostA.AssetID, renderer.SceneState.ActiveLightKitState?.AssetID);

        archiveB.AddNewAssetHost(envHostB, 0);
        Assert.Equal(lkitHostB.AssetID, renderer.SceneState.ActiveLightKitState?.AssetID);

        // ENV with ObjectLightKitId == 0 clears active light kit, and removing it restores envHostB.
        archiveB.AddNewAssetHost(envHostNone, 0);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        archiveB.RemoveAsset(envHostNone.AssetID);
        Assert.Equal(lkitHostB.AssetID, renderer.SceneState.ActiveLightKitState?.AssetID);

        // Removing envHostB falls back to envHostA.
        archiveB.RemoveAsset(envHostB.AssetID);
        Assert.Equal(lkitHostA.AssetID, renderer.SceneState.ActiveLightKitState?.AssetID);

        // Removing envHostA falls back to remaining LKIT stack (lkitHostB).
        archiveA.RemoveAsset(envHostA.AssetID);
        Assert.Equal(lkitHostB.AssetID, renderer.SceneState.ActiveLightKitState?.AssetID);

        archiveB.RemoveAsset(lkitHostB.AssetID);
        Assert.Equal(lkitHostA.AssetID, renderer.SceneState.ActiveLightKitState?.AssetID);

        archiveA.RemoveAsset(lkitHostA.AssetID);
        Assert.Null(renderer.SceneState.ActiveLightKitState);
    }

    [Fact]
    public void LegacyEnvDescriptor_ResolvesLateLoadedAndCrossArchiveLightKit_AndRestoresOnReAdd()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archiveEnv = CreateHeadlessArchive();
        Archive archiveLkit = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveEnv);
        renderer.RegisterSubscriptions(archiveLkit);

        var targetLkit = Uninitialized<AssetLKIT>(0x4201u, AssetType.LightKit);
        var unrelatedLkit = Uninitialized<AssetLKIT>(0x4202u, AssetType.LightKit);
        var env = new EnvironmentAsset { Id = new AssetId(0x4211u), Name = "ENV_CROSS", ObjectLightKitId = new AssetId(targetLkit.assetID) };
        var envZero = new EnvironmentAsset { Id = new AssetId(0x4212u), Name = "ENV_ZERO", ObjectLightKitId = new AssetId(0) };

        // Add ENV in archiveEnv before target LKIT exists in archiveLkit.
        archiveEnv.AddNewAssetHost(AssetHost.FromEvilHop(env, GameVersion.BFBB, archiveEnv.Platform), 0);
        Assert.Null(renderer.SceneState.SceneLightKit);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        // Adding an unrelated LKIT does not override the active ENV claim.
        archiveLkit.AddNewAssetHost(AssetHost.FromLegacy(unrelatedLkit, archiveLkit.Platform), 0);
        Assert.Null(renderer.SceneState.SceneLightKit);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        // Late-loading target LKIT in a separate archive activates ENV lighting automatically.
        archiveLkit.AddNewAssetHost(AssetHost.FromLegacy(targetLkit, archiveLkit.Platform), 0);
        Assert.Same(targetLkit, renderer.SceneState.SceneLightKit);
        Assert.Equal(targetLkit.assetID, renderer.SceneState.ActiveLightKitState?.AssetID);

        // Removing target LKIT clears active lighting while ENV remains registered.
        archiveLkit.RemoveAsset(targetLkit.assetID);
        Assert.Null(renderer.SceneState.SceneLightKit);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        // Re-adding target LKIT automatically restores ENV lighting.
        archiveLkit.AddNewAssetHost(AssetHost.FromLegacy(targetLkit, archiveLkit.Platform), 0);
        Assert.Same(targetLkit, renderer.SceneState.SceneLightKit);
        Assert.Equal(targetLkit.assetID, renderer.SceneState.ActiveLightKitState?.AssetID);

        // Object_LightKit == 0 suppresses lighting even when another LKIT loads afterward.
        archiveEnv.AddNewAssetHost(AssetHost.FromEvilHop(envZero, GameVersion.BFBB, archiveEnv.Platform), 0);
        Assert.Null(renderer.SceneState.SceneLightKit);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        var laterLkit = Uninitialized<AssetLKIT>(0x4203u, AssetType.LightKit);
        archiveLkit.AddNewAssetHost(AssetHost.FromLegacy(laterLkit, archiveLkit.Platform), 0);
        Assert.Null(renderer.SceneState.SceneLightKit);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        // Removing envZero restores env's target light kit.
        archiveEnv.RemoveAsset(envZero.Id.Value);
        Assert.Same(targetLkit, renderer.SceneState.SceneLightKit);
    }

    [Fact]
    public void EvilHopEnvDescriptor_ResolvesCrossArchiveLateLoadedAndInPlaceEditedLightKit()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archiveEnv = CreateHeadlessArchive();
        Archive archiveLkit = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveEnv);
        renderer.RegisterSubscriptions(archiveLkit);

        const uint targetLkitId = 0x4301u;
        var targetLkit = new LightKitAsset { Id = new AssetId(targetLkitId), Name = "EH_TARGET_LKIT" };
        targetLkit.Lights.Add(new LightKitAsset.Light
        {
            Type = LightKitAsset.Light.Shape.Directional,
            Color = new Rgba(0.2f, 0.4f, 0.6f, 1f),
            At = new System.Numerics.Vector3(3f, 4f, 0f)
        });
        var targetLkitHost = AssetHost.FromEvilHop(targetLkit, GameVersion.BFBB, Platform.GameCube);

        var unrelatedLkit = new LightKitAsset { Id = new AssetId(0x4302u), Name = "EH_UNRELATED_LKIT" };
        unrelatedLkit.Lights.Add(new LightKitAsset.Light
        {
            Type = LightKitAsset.Light.Shape.Ambient,
            Color = new Rgba(0.9f, 0.1f, 0.1f, 1f)
        });
        var unrelatedLkitHost = AssetHost.FromEvilHop(unrelatedLkit, GameVersion.BFBB, Platform.GameCube);

        var env = new EnvironmentAsset { Id = new AssetId(0x4311u), Name = "EH_ENV_CROSS", ObjectLightKitId = new AssetId(targetLkitId) };
        var envHost = AssetHost.FromEvilHop(env, GameVersion.BFBB, Platform.GameCube);

        // Register ENV in archiveEnv before target LKIT is added to archiveLkit.
        archiveEnv.AddNewAssetHost(envHost, 0);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        // Adding unrelated LKIT in archiveLkit does not override ENV claim.
        archiveLkit.AddNewAssetHost(unrelatedLkitHost, 0);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        // Late-loading target LKIT in archiveLkit resolves cross-archive ENV claim live.
        archiveLkit.AddNewAssetHost(targetLkitHost, 0);
        Assert.NotNull(renderer.SceneState.ActiveLightKitState);
        Assert.Equal(targetLkitId, renderer.SceneState.ActiveLightKitState.AssetID);
        Assert.Equal(0.2f, renderer.SceneState.ActiveLightKitState.Lights[0].ColorRed);
        Assert.Equal(new Vector3(0.6f, 0.8f, 0f), renderer.SceneState.ActiveLightKitState.Lights[0].Direction);

        // Editing target LKIT in place updates ActiveLightKitState immediately while keeping ENV precedence.
        targetLkit.Lights[0].Color = new Rgba(0.75f, 0.5f, 0.25f, 1f);
        targetLkit.Lights[0].At = new System.Numerics.Vector3(0f, 3f, 4f);
        targetLkitHost.NotifyAssetChanged(hard: false);

        Assert.NotNull(renderer.SceneState.ActiveLightKitState);
        Assert.Equal(targetLkitId, renderer.SceneState.ActiveLightKitState.AssetID);
        Assert.Equal(0.75f, renderer.SceneState.ActiveLightKitState.Lights[0].ColorRed);
        Assert.Equal(new Vector3(0f, 0.6f, 0.8f), renderer.SceneState.ActiveLightKitState.Lights[0].Direction);

        // Editing unrelated LKIT does not override active ENV claim.
        unrelatedLkit.Lights[0].Color = new Rgba(1f, 1f, 0f, 1f);
        unrelatedLkitHost.NotifyAssetChanged(hard: false);
        Assert.Equal(targetLkitId, renderer.SceneState.ActiveLightKitState.AssetID);
        Assert.Equal(0.75f, renderer.SceneState.ActiveLightKitState.Lights[0].ColorRed);

        // Removing and re-adding target LKIT clears and restores ENV lighting automatically.
        archiveLkit.RemoveAsset(targetLkitId);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        archiveLkit.AddNewAssetHost(targetLkitHost, 0);
        Assert.NotNull(renderer.SceneState.ActiveLightKitState);
        Assert.Equal(targetLkitId, renderer.SceneState.ActiveLightKitState.AssetID);
        Assert.Equal(0.75f, renderer.SceneState.ActiveLightKitState.Lights[0].ColorRed);

        // Setting ENV ObjectLightKitId to 0 suppresses lighting even when another LKIT is added.
        env.ObjectLightKitId = new AssetId(0);
        envHost.NotifyAssetChanged(hard: false);
        Assert.Null(renderer.SceneState.ActiveLightKitState);

        var laterLkit = new LightKitAsset { Id = new AssetId(0x4303u), Name = "EH_LATER_LKIT" };
        var laterLkitHost = AssetHost.FromEvilHop(laterLkit, GameVersion.BFBB, Platform.GameCube);
        archiveLkit.AddNewAssetHost(laterLkitHost, 0);
        Assert.Null(renderer.SceneState.ActiveLightKitState);
    }

    // -------------------------------------------------------------------------
    // 5. Duplicate AssetID lifecycle isolation across two archives (Legacy & EvilHop)
    // -------------------------------------------------------------------------

    [Fact]
    public void AssetRenderer_DuplicateAssetIdAcrossArchives_LegacyHandlersAndDescriptorsRemainIsolated()
    {
        const uint duplicateCamId = 0x5001u;
        const uint duplicateLodtId = 0x5002u;
        const uint modelA = 0x5101u;
        const uint modelB = 0x5102u;

        var renderContext = new HeadlessRenderContext();
        var renderer = new AssetRenderer(renderContext);
        Archive archiveA = CreateHeadlessArchive();
        Archive archiveB = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var camA = new AssetCAM("DUP_CAM_A", Vector3.Zero, AssetTemplate.Camera) { assetID = duplicateCamId };
        var camB = new AssetCAM("DUP_CAM_B", Vector3.One, AssetTemplate.Camera) { assetID = duplicateCamId };
        var lodtA = new LODTableAsset { Id = new AssetId(duplicateLodtId), Name = "DUP_LODT_A" };
        lodtA.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(modelA), NoRenderDistance = 150f });
        var lodtB = new LODTableAsset { Id = new AssetId(duplicateLodtId), Name = "DUP_LODT_B" };
        lodtB.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(modelB), NoRenderDistance = 250f });

        archiveA.AddNewAssetHost(AssetHost.FromLegacy(camA, archiveA.Platform), 0);
        archiveB.AddNewAssetHost(AssetHost.FromLegacy(camB, archiveB.Platform), 0);
        archiveA.AddNewAssetHost(AssetHost.FromEvilHop(lodtA, GameVersion.BFBB, archiveA.Platform), 0);
        var lodtHostB = AssetHost.FromEvilHop(lodtB, GameVersion.BFBB, archiveB.Platform);
        archiveB.AddNewAssetHost(lodtHostB, 0);

        Assert.Equal(150f, renderer.SceneState.GetMaxDistance(modelA));
        Assert.Equal(250f, renderer.SceneState.GetMaxDistance(modelB));

        // Both property handlers are active while both archives are open.
        int calcsBefore = renderContext.CalculatedTransformAdapters.Count;
        camA.InvokePropertyChanged(false);
        camB.InvokePropertyChanged(false);
        Assert.Equal(calcsBefore + 2, renderContext.CalculatedTransformAdapters.Count);

        // Removing Archive A's hosts tears down only Archive A's handlers and descriptors.
        archiveA.RemoveAsset(duplicateCamId);
        archiveA.RemoveAsset(duplicateLodtId);

        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(modelA));
        Assert.Equal(250f, renderer.SceneState.GetMaxDistance(modelB));

        int calcsAfterRemoveA = renderContext.CalculatedTransformAdapters.Count;
        camA.InvokePropertyChanged(false);
        Assert.Equal(calcsAfterRemoveA, renderContext.CalculatedTransformAdapters.Count);

        camB.InvokePropertyChanged(false);
        Assert.Equal(calcsAfterRemoveA + 1, renderContext.CalculatedTransformAdapters.Count);

        // Archive B's descriptor still reacts to property edits.
        lodtB.Entries.Clear();
        lodtB.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(modelB), NoRenderDistance = 275f });
        lodtHostB.NotifyAssetChanged(false);
        Assert.Equal(275f, renderer.SceneState.GetMaxDistance(modelB));

        // Removing Archive B cleans up B's handler and descriptor.
        archiveB.RemoveAsset(duplicateCamId);
        archiveB.RemoveAsset(duplicateLodtId);
        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(modelB));

        int calcsAfterRemoveB = renderContext.CalculatedTransformAdapters.Count;
        camB.InvokePropertyChanged(false);
        Assert.Equal(calcsAfterRemoveB, renderContext.CalculatedTransformAdapters.Count);
    }

    [Fact]
    public void AssetRenderer_DuplicateAssetIdAcrossArchives_EvilHopHandlersAndDescriptorsRemainIsolated()
    {
        const uint duplicateSimpId = 0x5201u;
        const uint duplicateLodtId = 0x5202u;
        const uint modelA = 0x5301u;
        const uint modelB = 0x5302u;

        var renderContext = new HeadlessRenderContext();
        var renderer = new AssetRenderer(renderContext);
        Archive archiveA = CreateHeadlessArchive();
        Archive archiveB = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archiveA);
        renderer.RegisterSubscriptions(archiveB);

        var simpHostA = AssetHost.FromEvilHop(
            new SimpleObjectAsset { Id = new AssetId(duplicateSimpId), Name = "DUP_SIMP_A" },
            GameVersion.BFBB,
            Platform.GameCube);
        var simpHostB = AssetHost.FromEvilHop(
            new SimpleObjectAsset { Id = new AssetId(duplicateSimpId), Name = "DUP_SIMP_B" },
            GameVersion.BFBB,
            Platform.GameCube);

        var lodtA = new LODTableAsset { Id = new AssetId(duplicateLodtId), Name = "DUP_EH_LODT_A" };
        lodtA.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(modelA), NoRenderDistance = 160f });
        var lodtHostA = AssetHost.FromEvilHop(lodtA, GameVersion.BFBB, Platform.GameCube);

        var lodtB = new LODTableAsset { Id = new AssetId(duplicateLodtId), Name = "DUP_EH_LODT_B" };
        lodtB.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(modelB), NoRenderDistance = 260f });
        var lodtHostB = AssetHost.FromEvilHop(lodtB, GameVersion.BFBB, Platform.GameCube);

        archiveA.AddNewAssetHost(simpHostA, 0);
        archiveB.AddNewAssetHost(simpHostB, 0);
        archiveA.AddNewAssetHost(lodtHostA, 0);
        archiveB.AddNewAssetHost(lodtHostB, 0);

        Assert.Equal(160f, renderer.SceneState.GetMaxDistance(modelA));
        Assert.Equal(260f, renderer.SceneState.GetMaxDistance(modelB));

        int calcsBefore = renderContext.CalculatedTransformAdapters.Count;
        simpHostA.NotifyAssetChanged(hard: false);
        simpHostB.NotifyAssetChanged(hard: false);
        Assert.Equal(calcsBefore + 2, renderContext.CalculatedTransformAdapters.Count);

        // Removing Archive A tears down only Archive A's hosts; Archive B stays active.
        archiveA.RemoveAsset(duplicateSimpId);
        archiveA.RemoveAsset(duplicateLodtId);

        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(modelA));
        Assert.Equal(260f, renderer.SceneState.GetMaxDistance(modelB));
        Assert.True(renderer.TryGetRenderAdapter(duplicateSimpId, out IAssetRenderAdapter remainingAdapter));
        Assert.Same(simpHostB, remainingAdapter.TargetAsset);

        int calcsAfterRemoveA = renderContext.CalculatedTransformAdapters.Count;
        simpHostA.NotifyAssetChanged(hard: false);
        Assert.Equal(calcsAfterRemoveA, renderContext.CalculatedTransformAdapters.Count);

        simpHostB.NotifyAssetChanged(hard: false);
        Assert.Equal(calcsAfterRemoveA + 1, renderContext.CalculatedTransformAdapters.Count);

        lodtB.Entries[0].NoRenderDistance = 295f;
        lodtHostB.NotifyAssetChanged(hard: false);
        Assert.Equal(295f, renderer.SceneState.GetMaxDistance(modelB));

        // Removing Archive B tears down Archive B cleanly.
        archiveB.RemoveAsset(duplicateSimpId);
        archiveB.RemoveAsset(duplicateLodtId);

        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(modelB));
        Assert.False(renderer.TryGetRenderAdapter(duplicateSimpId, out _));

        int calcsAfterRemoveB = renderContext.CalculatedTransformAdapters.Count;
        simpHostB.NotifyAssetChanged(hard: false);
        Assert.Equal(calcsAfterRemoveB, renderContext.CalculatedTransformAdapters.Count);
    }
}
