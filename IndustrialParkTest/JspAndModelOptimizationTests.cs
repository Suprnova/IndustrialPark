using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using BlendFactorType = IndustrialPark.Assets.BlendFactorType;
using Buffer11 = SharpDX.Direct3D11.Buffer;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class JspAndModelOptimizationTests
{
    private sealed class RecordingPixelResourceBinder : IPipelineStateBinder
    {
        public List<(int Slot, ShaderResourceView Resource)> PixelShaderResources { get; } = new();

        public void SetRasterizerState(RasterizerState state) { }
        public void SetBlendState(BlendState state) { }
        public void SetDepthStencilState(DepthStencilState state) { }
        public void SetPixelSampler(int slot, SamplerState sampler) { }
        public void SetInputLayout(InputLayout layout) { }
        public void SetVertexShader(VertexShader shader) { }
        public void SetPixelShader(PixelShader shader) { }
        public void SetGeometryShader(GeometryShader shader) { }
        public void SetDomainShader(DomainShader shader) { }
        public void SetHullShader(HullShader shader) { }
        public void SetVertexConstantBuffer(int slot, Buffer11 buffer) { }
        public void SetPixelConstantBuffer(int slot, Buffer11 buffer) { }
        public void SetPixelShaderResource(int slot, ShaderResourceView resource) => PixelShaderResources.Add((slot, resource));
        public void SetPrimitiveTopology(PrimitiveTopology topology) { }
        public void SetVertexBuffer(Buffer11 buffer, int stride, int offset) { }
        public void SetIndexBuffer(Buffer11 buffer, Format format, int offset) { }
    }

    private static T CreateStub<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static Clump_0010 CreateClumpWithAtomicFlags(params AtomicFlags[] flags)
    {
        var atomics = flags
            .Select(f => new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, 0, f),
                atomicExtension = new Extension_0003(Array.Empty<RWSection>())
            })
            .ToArray();

        return new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(Array.Empty<Geometry_000F>()),
            atomics,
            new Extension_0003(Array.Empty<RWSection>()));
    }

    private static byte[] SerializeClumpBytes(params AtomicFlags[] flags)
    {
        var clump = CreateClumpWithAtomicFlags(flags);
        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private sealed class CountingAssetMODL : AssetMODL
    {
        public int ParseCount { get; private set; }
        public bool[] DontDrawMeshNumber => _dontDrawMeshNumber;

        public CountingAssetMODL(string assetName, byte[] data) : base(assetName, data) { }

        protected override RWSection[] ReadModelSections(bool treatStuffAsByteArray)
        {
            ParseCount++;
            return base.ReadModelSections(treatStuffAsByteArray);
        }
    }

    private sealed class CountingAssetJSP : AssetJSP
    {
        public int ParseCount { get; private set; }

        public CountingAssetJSP(string assetName, byte[] data) : base(assetName, AssetType.JSP, data) { }

        protected override RWSection[] ReadModelSections(bool treatStuffAsByteArray)
        {
            ParseCount++;
            return base.ReadModelSections(treatStuffAsByteArray);
        }
    }

    [Fact]
    public void JspObjectRenderData_EqualityAndSharpRendererDeduplication_SkipIdenticalUploads()
    {
        Matrix m1 = Matrix.Translation(1f, 2f, 3f);
        Matrix m2 = Matrix.Translation(4f, 5f, 6f);

        var data1 = new JspObjectRenderData { worldViewProjection = m1 };
        var data1Copy = new JspObjectRenderData { worldViewProjection = m1 };
        var data2 = new JspObjectRenderData { worldViewProjection = m2 };

        Assert.True(data1.Equals(data1Copy));
        Assert.True(data1.Equals((object)data1Copy));
        Assert.Equal(data1.GetHashCode(), data1Copy.GetHashCode());
        Assert.False(data1.Equals(data2));
        Assert.False(data1.Equals((object)data2));
        Assert.False(data1.Equals((object)null));

        var renderer = new SharpRenderer();
        var uploads = new List<JspObjectRenderData>();

        Assert.True(renderer.TryUpdateJspObjectBuffer(in data1, uploads.Add));
        Assert.False(renderer.TryUpdateJspObjectBuffer(in data1Copy, uploads.Add));
        Assert.Single(uploads);

        Assert.True(renderer.TryUpdateJspObjectBuffer(in data2, uploads.Add));
        Assert.Equal(2, uploads.Count);

        renderer.ResetJspObjectBufferCache();
        Assert.True(renderer.TryUpdateJspObjectBuffer(in data2, uploads.Add));
        Assert.Equal(3, uploads.Count);
    }

    [Fact]
    public void ResolveSamplerSettings_HandlesValidTagNullTagWrongTagAndNullTexture()
    {
        var defaultWrap = new SharpDevice.SamplerSettings(
            SharpDX.Direct3D11.TextureAddressMode.Wrap,
            SharpDX.Direct3D11.TextureAddressMode.Wrap);
        var clampMirror = new SharpDevice.SamplerSettings(
            SharpDX.Direct3D11.TextureAddressMode.Clamp,
            SharpDX.Direct3D11.TextureAddressMode.Mirror);

        Assert.Equal(defaultWrap, RenderWareModelFile.ResolveSamplerSettings(null));

        var untaggedTexture = CreateStub<ShaderResourceView>();
        untaggedTexture.Tag = null;
        Assert.Equal(defaultWrap, RenderWareModelFile.ResolveSamplerSettings(untaggedTexture));

        var otherTagTexture = CreateStub<ShaderResourceView>();
        otherTagTexture.Tag = "not-sampler-settings";
        Assert.Equal(defaultWrap, RenderWareModelFile.ResolveSamplerSettings(otherTagTexture));

        var taggedTexture = CreateStub<ShaderResourceView>();
        taggedTexture.Tag = clampMirror;
        Assert.Equal(clampMirror, RenderWareModelFile.ResolveSamplerSettings(taggedTexture));
    }

    [Fact]
    public void PipelineStateCache_RetainsSlot1LightmapAcrossDrawsUntilPassEndClear()
    {
        var binder = new RecordingPixelResourceBinder();
        var device = new SharpDevice(
            binder,
            CreateStub<BlendState>(),
            CreateStub<BlendState>(),
            CreateStub<BlendState>(),
            CreateStub<BlendState>(),
            CreateStub<BlendState>(),
            CreateStub<BlendState>(),
            CreateStub<DepthStencilState>(),
            CreateStub<DepthStencilState>(),
            CreateStub<DepthStencilState>(),
            CreateStub<DepthStencilState>());

        var lightmapA = CreateStub<ShaderResourceView>();
        var lightmapB = CreateStub<ShaderResourceView>();

        // Three consecutive lightmapped atomics sharing lightmapA without per-atomic null clears
        device.SetPixelShaderResource(1, lightmapA);
        device.SetPixelShaderResource(1, lightmapA);
        device.SetPixelShaderResource(1, lightmapA);
        Assert.Single(binder.PixelShaderResources);
        Assert.Equal((1, lightmapA), binder.PixelShaderResources[0]);

        // Switching directly to lightmapB binds once without an intervening null transition
        device.SetPixelShaderResource(1, lightmapB);
        device.SetPixelShaderResource(1, lightmapB);
        Assert.Equal(2, binder.PixelShaderResources.Count);
        Assert.Equal((1, lightmapB), binder.PixelShaderResources[1]);

        // End-of-pass clear unbinds slot 1 once and deduplicates subsequent clears
        device.SetPixelShaderResource(1, null);
        device.SetPixelShaderResource(1, null);
        Assert.Equal(3, binder.PixelShaderResources.Count);
        Assert.Equal((1, (ShaderResourceView)null), binder.PixelShaderResources[2]);
    }

    [Fact]
    public void ExtractAtomicFlags_HandlesNullEmptyNonClumpAndMultipleClumps()
    {
        Assert.Empty(AssetRenderWareModel.ExtractAtomicFlags(null));
        Assert.Empty(AssetRenderWareModel.ExtractAtomicFlags(Array.Empty<RWSection>()));
        Assert.Empty(AssetRenderWareModel.ExtractAtomicFlags(new RWSection[] { new Extension_0003(Array.Empty<RWSection>()) }));

        var clump1 = CreateClumpWithAtomicFlags(AtomicFlags.Render, AtomicFlags.CollisionTest);
        var clump2 = CreateClumpWithAtomicFlags(AtomicFlags.None, AtomicFlags.CollisionTest | AtomicFlags.Render);

        var extracted = AssetRenderWareModel.ExtractAtomicFlags(new RWSection[] { clump1, clump2 });
        Assert.Equal(
            new[]
            {
                AtomicFlags.Render,
                AtomicFlags.CollisionTest,
                AtomicFlags.None,
                AtomicFlags.CollisionTest | AtomicFlags.Render
            },
            extracted);
    }

    [Fact]
    public void BuildDontDrawMeshFlags_HandlesEmptyShortExactAndHiddenFlags()
    {
        // Empty / null flags pad to meshCount with false
        Assert.Equal(new[] { false, false, false }, AssetRenderWareModel.BuildDontDrawMeshFlags(Array.Empty<AtomicFlags>(), 3));
        Assert.Equal(new[] { false, false }, AssetRenderWareModel.BuildDontDrawMeshFlags(null, 2));
        Assert.Empty(AssetRenderWareModel.BuildDontDrawMeshFlags(Array.Empty<AtomicFlags>(), 0));
        Assert.Empty(AssetRenderWareModel.BuildDontDrawMeshFlags(Array.Empty<AtomicFlags>(), -1));

        // Short flags array pads trailing meshes with false (visible)
        var shortFlags = new[] { AtomicFlags.None, AtomicFlags.Render };
        Assert.Equal(
            new[] { true, false, false, false },
            AssetRenderWareModel.BuildDontDrawMeshFlags(shortFlags, 4));

        // Exact length maps Render bit to false (draw) and missing Render bit to true (don't draw)
        var exactFlags = new[]
        {
            AtomicFlags.Render,
            AtomicFlags.None,
            AtomicFlags.CollisionTest,
            AtomicFlags.CollisionTest | AtomicFlags.Render
        };
        Assert.Equal(
            new[] { false, true, true, false },
            AssetRenderWareModel.BuildDontDrawMeshFlags(exactFlags, 4));
    }

    [Fact]
    public void AssetRenderWareModel_CachesAtomicFlagsByDataReferenceAndReturnsDefensiveCopy()
    {
        byte[] data1 = SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.None);
        var model = new CountingAssetMODL("cached_model.dff", data1);

        var first = model.AtomicFlags;
        var second = model.AtomicFlags;
        Assert.Equal(1, model.ParseCount);
        Assert.Equal(new[] { AtomicFlags.Render, AtomicFlags.None }, first);
        Assert.Equal(first, second);
        Assert.NotSame(first, second);

        // Mutating the returned array must not corrupt the cached array
        first[0] = AtomicFlags.None;
        Assert.Equal(AtomicFlags.Render, model.AtomicFlags[0]);
        Assert.Equal(1, model.ParseCount);

        // Replacing Data invalidates the cache and triggers a fresh parse
        byte[] data2 = SerializeClumpBytes(AtomicFlags.CollisionTest, AtomicFlags.Render, AtomicFlags.Render);
        model.Data = data2;
        Assert.Equal(new[] { AtomicFlags.CollisionTest, AtomicFlags.Render, AtomicFlags.Render }, model.AtomicFlags);
        Assert.Equal(2, model.ParseCount);
        Assert.Equal(3, model.AtomicCount);
        Assert.Equal(2, model.ParseCount);

        // Setting AtomicFlags updates Data, refreshes cache, and updates _dontDrawMeshNumber without re-parsing on read
        model.AtomicFlags = new[] { AtomicFlags.None, AtomicFlags.Render, AtomicFlags.None };
        int parsesAfterSet = model.ParseCount;
        Assert.Equal(new[] { AtomicFlags.None, AtomicFlags.Render, AtomicFlags.None }, model.AtomicFlags);
        Assert.Equal(parsesAfterSet, model.ParseCount);
        Assert.Equal(new[] { true, false, true }, model.DontDrawMeshNumber);
    }

    [Fact]
    public void AssetRenderWareModel_SetupAtomicFlagsForRender_PopulatesCacheFromParsedSections()
    {
        byte[] data = SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.None);
        var model = new CountingAssetMODL("setup_once.dff", data);

        RWSection[] sections = model.ModelAsRWSections;
        Assert.Equal(1, model.ParseCount);

        model.SetupAtomicFlagsForRender(sections, model.Data);
        Assert.Equal(new[] { AtomicFlags.Render, AtomicFlags.None }, model.AtomicFlags);
        Assert.Equal(2, model.AtomicCount);
        Assert.Equal(new[] { false, true }, model.DontDrawMeshNumber);
        Assert.Equal(1, model.ParseCount);
    }

    [Fact]
    public void AssetMODL_SetPipeline_ReadsCachedAtomicCountOnceAcrossMultiplePiptEntries()
    {
        byte[] data = SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.Render, AtomicFlags.Render);
        var model = new CountingAssetMODL("pipt_model.dff", data);

        var entry1 = new PipeInfoBFBB(GameVersion.BFBB);
        entry1.SubObjectBits.FlagValueInt = 0b001;
        entry1.SourceBlend = BlendFactorType.SourceAlpha;
        entry1.DestinationBlend = BlendFactorType.InverseSourceAlpha;

        var entry2 = new PipeInfoBFBB(GameVersion.BFBB);
        entry2.SubObjectBits.FlagValueInt = 0b010;

        var entry3 = new PipeInfoBFBB(GameVersion.BFBB);
        entry3.SubObjectBits.FlagValueInt = 0b100;

        var adapter = new ModlModelResourceAdapter(model);
        adapter.SetPipeline(new PipeInfo[] { entry1, entry2, entry3 });

        Assert.Equal(1, model.ParseCount);
        Assert.True(adapter.SpecialBlendMode(null));

        // Second SetPipeline with unchanged Data must reuse the cached count with zero additional parses
        adapter.SetPipeline(new PipeInfo[] { entry1, entry2, entry3 });
        Assert.Equal(1, model.ParseCount);
    }

    [Fact]
    public void GetDrawPasses_OfAModelInfo_CombinesThePassesOfItsModelsParts()
    {
        var mixed = new CountingAssetMODL("mixed.dff", SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.Render)) { assetID = 0x7101u };
        var plain = new CountingAssetMODL("plain.dff", SerializeClumpBytes(AtomicFlags.Render)) { assetID = 0x7102u };
        var minf = new AssetMINF("MIXED_AND_PLAIN") { assetID = 0x7103u };
        minf.References = [new MinfReference { Model = plain.assetID }, new MinfReference { Model = mixed.assetID }];
        var entry = new PipeInfoMovie(GameVersion.TSSM) { SourceBlend = BlendFactorType.SourceAlpha, Layer = PIPTLayerType.PREFX };
        entry.SubObjectBits.FlagValueInt = 0b01;
        IModelResourceAdapter mixedAdapter = new ModlModelResourceAdapter(mixed);
        IModelResourceAdapter plainAdapter = new ModlModelResourceAdapter(plain);
        IModelResourceAdapter minfAdapter = new MinfModelResourceAdapter(minf);
        var assets = new AssetRenderer { PauseMatrixRecalculation = true };
        assets.AddModelAdapter(mixedAdapter);
        assets.AddModelAdapter(plainAdapter);
        var renderer = new SharpRenderer { Assets = assets };

        mixedAdapter.SetPipeline([entry]);

        const ulong opaque = 1UL << DrawPasses.Opaque;
        Assert.Equal(opaque, plainAdapter.GetDrawPasses(renderer));
        Assert.Equal(opaque | 1UL << entry.DrawPass, mixedAdapter.GetDrawPasses(renderer));
        Assert.Equal(opaque | 1UL << entry.DrawPass, minfAdapter.GetDrawPasses(renderer));
    }

    [Fact]
    public void GetDrawPasses_AfterAnEntryIsEditedInPlace_FollowsTheEdit()
    {
        var entry = new PipeInfoMovie(GameVersion.TSSM) { SourceBlend = BlendFactorType.SourceAlpha, Layer = PIPTLayerType.PREFX };
        entry.SubObjectBits.FlagValueInt = uint.MaxValue;
        IModelResourceAdapter adapter = new ModlModelResourceAdapter(new CountingAssetMODL("edited.dff", SerializeClumpBytes(AtomicFlags.Render)));
        adapter.SetPipeline([entry]);

        entry.Layer = PIPTLayerType.POSTFX;

        Assert.Equal(1UL << DrawPasses.ForLayer((int)PIPTLayerType.POSTFX, sortDisabled: false), adapter.GetDrawPasses(null));
    }

    [Fact]
    public void AssetJSP_INFO_SetJspAssets_ReusesCachedAtomicCountsAndSlicesNodes()
    {
        var jsp1 = new CountingAssetJSP("jsp_one", SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.Render));
        var jsp2 = new CountingAssetJSP("jsp_two", SerializeClumpBytes(AtomicFlags.Render, AtomicFlags.Render, AtomicFlags.Render));

        var jspInfo = new AssetJSP_INFO("jsp_info", GameVersion.BFBB, Platform.GameCube);
        jspInfo.Section2.jspNodeList = new[]
        {
            new xJSPNodeInfo { nodeFlags = 1 },
            new xJSPNodeInfo { nodeFlags = 2 },
            new xJSPNodeInfo { nodeFlags = 3 },
            new xJSPNodeInfo { nodeFlags = 4 },
            new xJSPNodeInfo { nodeFlags = 5 }
        };

        var results = jspInfo.SetJspAssets(new AssetJSP[] { jsp1, jsp2 }).ToList();

        Assert.Equal(1, jsp1.ParseCount);
        Assert.Equal(1, jsp2.ParseCount);

        Assert.Equal(2, results.Count);
        // SetJspAssets iterates jspAssets in reverse (jsp2 first, then jsp1), reversing each slice
        Assert.Equal(jsp2.assetID, results[0].jspAssetID);
        Assert.Equal(new ushort[] { 3, 2, 1 }, results[0].nodeInfo.Select(n => n.nodeFlags).ToArray());
        Assert.Equal(jsp1.assetID, results[1].jspAssetID);
        Assert.Equal(new ushort[] { 5, 4 }, results[1].nodeInfo.Select(n => n.nodeFlags).ToArray());
    }
}
