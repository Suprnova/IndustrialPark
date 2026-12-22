using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using BlendFactorType = IndustrialPark.Assets.BlendFactorType;

namespace IndustrialParkTest;

public class PiptLateLoadAndSetupTests
{
    private sealed class TrackingModelAdapter : IModelResourceAdapter
    {
        public TrackingModelAdapter(uint assetId, string fileNameWithoutExtension = null)
        {
            AssetID = assetId;
            FileNameWithoutExtension = fileNameWithoutExtension;
        }

        public uint AssetID { get; }
        public object TargetAsset => this;
        public string FileNameWithoutExtension { get; }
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
        Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static PipeInfo CreateLegacyPipeInfo(
        uint modelId,
        BlendFactorType srcBlend,
        BlendFactorType dstBlend,
        uint subObjectBits = uint.MaxValue)
    {
        PipeInfo info = PipeInfo.Create(GameVersion.BFBB);
        info.Model = modelId;
        info.SubObjectBits.FlagValueInt = subObjectBits;
        info.SourceBlend = srcBlend;
        info.DestinationBlend = dstBlend;
        return info;
    }

    private static PipeInfoTableAsset.Entry CreateEvilHopPipeEntry(
        uint modelId,
        BlendFactorType srcBlend,
        BlendFactorType dstBlend,
        uint subObjectBits = uint.MaxValue)
    {
        PipeInfo legacy = CreateLegacyPipeInfo(modelId, srcBlend, dstBlend, subObjectBits);
        return new PipeInfoTableAsset.Entry
        {
            ModelId = new AssetId(modelId),
            SubObjectBits = subObjectBits,
            Flags = new PipeInfoTableAsset.RenderBehavior(legacy.PipeFlags)
        };
    }

    private static byte[] SerializeClumpBytes(params AtomicFlags[] flags)
    {
        Atomic_0014[] atomics = flags
            .Select(f => new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, 0, f),
                atomicExtension = new Extension_0003(Array.Empty<RWSection>())
            })
            .ToArray();

        var clump = new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(Array.Empty<Geometry_000F>()),
            atomics,
            new Extension_0003(Array.Empty<RWSection>()));

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    [Fact]
    public void AddModelAdapter_AfterLegacyPiptRegistration_HydratesEffectiveEntriesImmediately()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archive = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archive);

        const uint modelId = 0x2001u;
        var pipt = new AssetPIPT("LATE_PIPT_LEGACY")
        {
            assetID = 0x2101u,
            Entries =
            [
                CreateLegacyPipeInfo(modelId, BlendFactorType.SourceAlpha, BlendFactorType.InverseSourceAlpha),
            ]
        };
        archive.AddNewAssetHost(AssetHost.FromLegacy(pipt, archive.Platform), 0);

        var lateModel = new TrackingModelAdapter(modelId);
        renderer.AddModelAdapter(lateModel);

        Assert.Equal(1, lateModel.SetPipelineCalls);
        Assert.Equal(0, lateModel.ResetPipelineCalls);
        PipeInfo applied = Assert.Single(lateModel.ActivePipeline);
        Assert.Equal(BlendFactorType.SourceAlpha, applied.SourceBlend);
        Assert.Equal(BlendFactorType.InverseSourceAlpha, applied.DestinationBlend);
    }

    [Fact]
    public void AddModelAdapter_AfterEvilHopPiptRegistration_HydratesEffectiveEntriesImmediately()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archive = CreateHeadlessArchive();
        renderer.RegisterSubscriptions(archive);

        const uint modelId = 0x2002u;
        var pipt = new PipeInfoTableAsset { Id = new AssetId(0x2102u), Name = "LATE_PIPT_EVILHOP" };
        pipt.Entries.Add(CreateEvilHopPipeEntry(modelId, BlendFactorType.One, BlendFactorType.One));
        archive.AddNewAssetHost(AssetHost.FromEvilHop(pipt, GameVersion.BFBB, Platform.GameCube), 0);

        var lateModel = new TrackingModelAdapter(modelId);
        renderer.AddModelAdapter(lateModel);

        Assert.Equal(1, lateModel.SetPipelineCalls);
        Assert.Equal(0, lateModel.ResetPipelineCalls);
        PipeInfo applied = Assert.Single(lateModel.ActivePipeline);
        Assert.Equal(BlendFactorType.One, applied.SourceBlend);
        Assert.Equal(BlendFactorType.One, applied.DestinationBlend);
    }

    [Fact]
    public void AddModelAdapter_WithNameAlias_HydratesEntriesTargetingDistinctAliasIdAndPrefersPrimary()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        Archive archive = CreateHeadlessArchive(game: GameVersion.Incredibles);
        renderer.RegisterSubscriptions(archive);

        const uint primaryId = 0x2003u;
        const string aliasName = "hero_alias_model";
        uint distinctAliasId = new AssetID(aliasName);
        Assert.NotEqual(primaryId, distinctAliasId);

        var aliasPipt = new AssetPIPT("ALIAS_PIPT")
        {
            assetID = 0x2103u,
            Entries =
            [
                CreateLegacyPipeInfo(distinctAliasId, BlendFactorType.DestinationColor, BlendFactorType.Zero),
            ]
        };
        archive.AddNewAssetHost(AssetHost.FromLegacy(aliasPipt, archive.Platform), 0);

        var aliasedModel = new TrackingModelAdapter(primaryId, aliasName);
        renderer.AddModelAdapter(aliasedModel, registerNameAlias: true);

        Assert.Equal(1, aliasedModel.SetPipelineCalls);
        Assert.Equal(BlendFactorType.DestinationColor, Assert.Single(aliasedModel.ActivePipeline).SourceBlend);

        // When both primary and alias rules exist, primary AssetID lookup takes precedence.
        var primaryPipt = new AssetPIPT("PRIMARY_PIPT")
        {
            assetID = 0x2104u,
            Entries =
            [
                CreateLegacyPipeInfo(primaryId, BlendFactorType.SourceAlpha, BlendFactorType.One),
            ]
        };
        archive.AddNewAssetHost(AssetHost.FromLegacy(primaryPipt, archive.Platform), 0);

        var replacementModel = new TrackingModelAdapter(primaryId, aliasName);
        renderer.AddModelAdapter(replacementModel, registerNameAlias: true);

        Assert.Equal(1, replacementModel.SetPipelineCalls);
        Assert.Equal(BlendFactorType.SourceAlpha, Assert.Single(replacementModel.ActivePipeline).SourceBlend);
    }

    [Fact]
    public void AddModelAdapter_ReusedAdapterWithoutEffectivePipt_ResetsStalePipelineState()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };

        // 1. Reused ModlModelResourceAdapter with non-blend PIPT entry (e.g. CullMode only).
        var modl = new AssetMODL("reused_model.dff", SerializeClumpBytes(AtomicFlags.Render)) { assetID = 0x2004u };
        var modlAdapter = new ModlModelResourceAdapter(modl);
        PipeInfo cullOnly = CreateLegacyPipeInfo(modl.assetID, BlendFactorType.None, BlendFactorType.None);
        cullOnly.CullMode = PiptCullMode.None;
        modlAdapter.SetPipeline([cullOnly]);
        Assert.NotNull(modlAdapter.PipeEntries);

        renderer.AddModelAdapter(modlAdapter);
        Assert.Null(modlAdapter.PipeEntries);
        Assert.False(modlAdapter.HasPipelineState);

        // 2. Reused custom adapter with stale blend pipeline.
        var customAdapter = new TrackingModelAdapter(0x2005u);
        customAdapter.SetPipeline([CreateLegacyPipeInfo(customAdapter.AssetID, BlendFactorType.One, BlendFactorType.One)]);
        Assert.NotNull(customAdapter.ActivePipeline);

        renderer.AddModelAdapter(customAdapter);
        Assert.Null(customAdapter.ActivePipeline);
        Assert.Equal(1, customAdapter.ResetPipelineCalls);
    }

    [Fact]
    public void ModlAdapter_SetPipelineBeforeSetupWithSubObjectBits_PopulatesPipeEntriesAfterSetup()
    {
        var modl = new AssetMODL("pre_setup.dff", Array.Empty<byte>()) { assetID = 0x2006u };
        Assert.Equal(0, modl.AtomicCount);

        var entry = new PipeInfoMovie(GameVersion.TSSM)
        {
            Model = modl.assetID,
            SourceBlend = BlendFactorType.SourceAlpha,
            DestinationBlend = BlendFactorType.InverseSourceAlpha,
            Layer = PIPTLayerType.PREFX
        };
        entry.SubObjectBits.FlagValueInt = 0b01;

        var rawList = new List<PipeInfo> { entry };
        var adapter = new ModlModelResourceAdapter(modl);
        adapter.SetPipeline(rawList);

        // Mutating the caller's list must not affect retained raw entries.
        rawList.Clear();

        // Before Setup, AtomicCount == 0 so no sub-object entries could be expanded yet.
        Assert.NotNull(adapter.PipeEntries);
        Assert.Empty(adapter.PipeEntries);
        Assert.True(adapter.SpecialBlendMode(null));

        // Populate geometry data (2 atomics) and run headless Setup (renderer.device == null).
        modl.Data = SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.Render);
        var sharpRenderer = new SharpRenderer();
        adapter.Setup(sharpRenderer);

        Assert.Equal(2, modl.AtomicCount);
        Assert.Single(adapter.PipeEntries);
        Assert.Same(entry, adapter.PipeEntries[1u]);

        ulong expectedPasses = (1UL << DrawPasses.Opaque) | (1UL << entry.DrawPass);
        Assert.Equal(expectedPasses, ((IModelResourceAdapter)adapter).GetDrawPasses(sharpRenderer));
    }

    [Fact]
    public void ModlAdapter_RebuildGpuResourcesWithUpdatedAtomicCount_RefreshesSubObjectPipeEntries()
    {
        var modl = new AssetMODL("rebuild_model.dff", SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.Render))
        {
            assetID = 0x2007u
        };
        var adapter = new ModlModelResourceAdapter(modl);
        PipeInfo entry = CreateLegacyPipeInfo(
            modl.assetID,
            BlendFactorType.SourceAlpha,
            BlendFactorType.InverseSourceAlpha,
            subObjectBits: 0b101);

        adapter.SetPipeline([entry]);
        // With 2 atomics (lastAtomicIndex = 1): bit 0 -> index 1, bit 1 -> 0 (off), bit 2 -> out of range.
        Assert.Single(adapter.PipeEntries);
        Assert.True(adapter.PipeEntries.ContainsKey(1u));

        // Update geometry to 3 atomics and rebuild via RebuildGpuResources.
        modl.Data = SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.Render, AtomicFlags.Render);
        adapter.RebuildGpuResources(new SharpRenderer());

        // With 3 atomics (lastAtomicIndex = 2): bit 0 -> index 2, bit 1 -> 1 (off), bit 2 -> index 0.
        Assert.Equal(2, adapter.PipeEntries.Count);
        Assert.Same(entry, adapter.PipeEntries[2u]);
        Assert.Same(entry, adapter.PipeEntries[0u]);
        Assert.False(adapter.PipeEntries.ContainsKey(1u));
        Assert.True(adapter.SpecialBlendMode(null));
    }

    [Fact]
    public void ModlAdapter_ResetPipeline_ClearsRetainedEntriesSoSubsequentSetupDoesNotResurrectThem()
    {
        var modl = new AssetMODL("reset_model.dff", SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.Render))
        {
            assetID = 0x2008u
        };
        var adapter = new ModlModelResourceAdapter(modl);
        PipeInfo entry = CreateLegacyPipeInfo(
            modl.assetID,
            BlendFactorType.One,
            BlendFactorType.One,
            subObjectBits: 0b11);

        adapter.SetPipeline([entry]);
        Assert.Equal(2, adapter.PipeEntries.Count);
        Assert.True(adapter.SpecialBlendMode(null));

        adapter.ResetPipeline();
        Assert.Null(adapter.PipeEntries);
        Assert.False(adapter.SpecialBlendMode(null));
        Assert.False(adapter.HasPipelineState);

        // Subsequent Setup / RebuildGpuResources must not resurrect cleared PIPT rules.
        var sharpRenderer = new SharpRenderer();
        adapter.Setup(sharpRenderer);
        adapter.RebuildGpuResources(sharpRenderer);

        Assert.Null(adapter.PipeEntries);
        Assert.False(adapter.SpecialBlendMode(null));
        Assert.Equal(1UL << DrawPasses.Opaque, ((IModelResourceAdapter)adapter).GetDrawPasses(sharpRenderer));
    }
}
