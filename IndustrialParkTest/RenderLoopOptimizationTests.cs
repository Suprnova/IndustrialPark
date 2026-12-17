using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

public class RenderLoopOptimizationTests
{
    private sealed class DummyRenderableAsset(uint id) : IRenderableAsset
    {
        public uint assetID { get; } = id;

        public void CalculateTransformation(SharpRenderer renderer) { }
        public float GetDistanceFrom(Vector3 position) => 0f;
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
    }

    [Fact]
    public void SortJspNodes_MatchesOrderJspNodesIncludingStability()
    {
        var nodeInfos = new[]
        {
            new xJSPNodeInfo { sortOrder = 2, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 2 },
            new xJSPNodeInfo { sortOrder = 1, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 2, nodeFlags = 2 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 2, nodeFlags = 0 },
        };

        var linqEntries = Enumerable.Range(0, nodeInfos.Length)
            .Select(i => (Asset: (AssetJSP)null, AtomicIndex: i, NodeInfos: nodeInfos))
            .ToList();
        var expectedOrder = SharpRenderer.OrderJspNodes(linqEntries)
            .Select(n => n.AtomicIndex)
            .ToArray();

        var scratch = new List<SharpRenderer.JspRenderNode>();
        for (int i = 0; i < nodeInfos.Length; i++)
            scratch.Add(new SharpRenderer.JspRenderNode(null, i, nodeInfos, i));

        SharpRenderer.SortJspNodes(scratch);

        Assert.Equal(expectedOrder, scratch.Select(n => n.AtomicIndex).ToArray());
    }

    [Fact]
    public void SortTransparentEntries_OrdersByDepthDescendingThenAssetIdAscending()
    {
        var a1 = new DummyRenderableAsset(0x30);
        var a2 = new DummyRenderableAsset(0x10);
        var a3 = new DummyRenderableAsset(0x20);
        var a4 = new DummyRenderableAsset(0x05);

        var entries = new List<SharpRenderer.TransparentRenderEntry>
        {
            new(a1, 10f),
            new(a2, 25f),
            new(a3, 10f),
            new(a4, 10f),
        };

        SharpRenderer.SortTransparentEntries(entries);

        Assert.Equal(new uint[] { 0x10, 0x05, 0x20, 0x30 }, entries.Select(e => e.Asset.assetID).ToArray());
    }

    [Theory]
    [InlineData(FormWindowState.Minimized, true, 800, 600, true)]
    [InlineData(FormWindowState.Normal, false, 800, 600, true)]
    [InlineData(FormWindowState.Normal, true, 0, 600, true)]
    [InlineData(FormWindowState.Normal, true, 800, 0, true)]
    [InlineData(FormWindowState.Normal, true, 0, 0, true)]
    [InlineData(FormWindowState.Normal, true, 800, 600, false)]
    [InlineData(FormWindowState.Maximized, true, 1920, 1080, false)]
    public void ShouldPauseRendering_HandlesWindowVisibilityAndSize(
        FormWindowState windowState,
        bool visible,
        int width,
        int height,
        bool expectedPaused)
    {
        Assert.Equal(expectedPaused, SharpRenderer.ShouldPauseRendering(windowState, visible, new Size(width, height)));
    }

    [Fact]
    public void AssetRenderer_SnapshotsReflectAddAndRemoveWithoutCopyingOnRead()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var a1 = new DummyRenderableAsset(1);
        var a2 = new DummyRenderableAsset(2);

        Assert.Empty(renderer.GetRenderableAssetsSnapshot());

        renderer.AddToRenderableAssets(a1);
        renderer.AddToRenderableAssets(a2);

        var snap1 = renderer.GetRenderableAssetsSnapshot();
        var snap2 = renderer.GetRenderableAssetsSnapshot();
        Assert.Equal(2, snap1.Length);
        Assert.True(snap1.Equals(snap2));

        renderer.RemoveFromRenderableAssets(a1);
        var snap3 = renderer.GetRenderableAssetsSnapshot();
        Assert.Single(snap3);
        Assert.Equal(2u, snap3[0].assetID);
        Assert.Equal(2, snap1.Length);
    }

    [Fact]
    public void ArchiveSoak_ReportsProgressViaIProgress()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ArchiveSoakTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var reports = new List<ArchiveSoakProgress>();
            IProgress<ArchiveSoakProgress> progress = new InlineProgress(reports.Add);

            string report = ArchiveSoak.Run(progress, [tempDir], cancellationToken: TestContext.Current.CancellationToken);

            Assert.Contains("INDUSTRIAL PARK SOAK REPORT", report);
            Assert.Single(reports);
            Assert.Equal(0, reports[0].Completed);
            Assert.Equal(0, reports[0].Total);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void AssetLODT_UnsubscribedLoadDoesNotMutateGlobalDistances()
    {
        const uint existingModelId = 0x11111111u;
        const uint soakModelId = 0x22222222u;

        var activeLodt = new AssetLODT("ACTIVE_LODT")
        {
            Entries = [new EntryLODT(GameVersion.BFBB) { BaseModel = existingModelId, MaxDistance = 123f }]
        };
        activeLodt.RegisterGlobalEntries();
        try
        {
            Assert.Equal(123f, AssetLODT.MaxDistanceTo(existingModelId));

            var soakLodt = new AssetLODT("SOAK_LODT")
            {
                Entries =
                [
                    new EntryLODT(GameVersion.BFBB) { BaseModel = existingModelId, MaxDistance = 999f },
                    new EntryLODT(GameVersion.BFBB) { BaseModel = soakModelId, MaxDistance = 456f }
                ]
            };

            Assert.Equal(123f, AssetLODT.MaxDistanceTo(existingModelId));
            Assert.Equal(SharpRenderer.DefaultLODTDistance, AssetLODT.MaxDistanceTo(soakModelId));

            soakLodt.Dispose();
            Assert.Equal(123f, AssetLODT.MaxDistanceTo(existingModelId));
        }
        finally
        {
            activeLodt.Dispose();
        }

        Assert.Equal(SharpRenderer.DefaultLODTDistance, AssetLODT.MaxDistanceTo(existingModelId));
    }

    [Fact]
    public void AssetPICKAndTPIK_UnsubscribedLoadDoesNotMutateGlobalDictionaries()
    {
        const uint existingHash = 0x33333333u;
        const uint existingModel = 0x44444444u;
        const uint soakHash = 0x55555555u;

        AssetPICK.pickEntries.Clear();
        AssetTPIK.tpikEntries.Clear();

        var activeTpik = new AssetTPIK("ACTIVE_TPIK")
        {
            Entries = [new EntryTPIK { PickupHash = existingHash, Model = existingModel }]
        };
        activeTpik.RegisterGlobalEntries();

        byte[] pickData;
        using (var writer = new EndianBinaryWriter(Endianness.Big))
        {
            writer.WriteMagic("PICK");
            writer.Write(1);
            new EntryPICK { PickupHash = soakHash, Model = 0x66666666u }.Serialize(writer);
            pickData = writer.ToArray();
        }
        var pickRecord = new AssetRecord
        {
            AssetID = 0x100,
            AssetKind = new AssetKind(AssetType.PickupTable),
            Flags = default,
            AssetName = "SOAK_PICK",
            AssetFileName = "",
            Checksum = 0,
            Data = pickData,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            FileSize = pickData.Length
        };

        try
        {
            AssetPICK.pickEntries[existingHash] = existingModel;

            var soakPick = Assert.IsType<AssetPICK>(AssetService.ConvertRecordToAsset(pickRecord, testBuild: false, out var error));
            Assert.Equal(ErrorReason.NoError, error.reason);

            Assert.True(AssetPICK.pickEntries.TryGetValue(existingHash, out uint pickModel));
            Assert.Equal(existingModel, pickModel);
            Assert.False(AssetPICK.pickEntries.ContainsKey(soakHash));

            soakPick.Dispose();
            Assert.True(AssetPICK.pickEntries.ContainsKey(existingHash));

            var soakTpik = new AssetTPIK("SOAK_TPIK")
            {
                Entries = [new EntryTPIK { PickupHash = soakHash, Model = 0x77777777u }]
            };

            Assert.True(AssetTPIK.tpikEntries.TryGetValue(existingHash, out EntryTPIK tpikEntry));
            Assert.Equal(existingModel, (uint)tpikEntry.Model);
            Assert.False(AssetTPIK.tpikEntries.ContainsKey(soakHash));

            soakTpik.Dispose();
            Assert.True(AssetTPIK.tpikEntries.ContainsKey(existingHash));
        }
        finally
        {
            activeTpik.Dispose();
            AssetPICK.pickEntries.Clear();
            AssetTPIK.tpikEntries.Clear();
        }
    }

    private sealed class InlineProgress(Action<ArchiveSoakProgress> callback) : IProgress<ArchiveSoakProgress>
    {
        public void Report(ArchiveSoakProgress value) => callback(value);
    }

    private sealed class DummyModelAdapter(uint id) : IModelResourceAdapter
    {
        public uint AssetID { get; } = id;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix => Matrix.Identity;
        public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    private static SharpRenderer CreateHeadlessSharpRenderer(AssetRenderer assetRenderer, GpuResourceRegistry gpuResources)
    {
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        renderer.Assets = assetRenderer;
        typeof(SharpRenderer)
            .GetField("<GpuResources>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(renderer, gpuResources);
        return renderer;
    }

    [Fact]
    public void JspRenderNode_CarriesResolvedAdapterAndModel_DrawNodeSkipsRegistryLookups()
    {
        var gpuResources = new GpuResourceRegistry();
        var assetRenderer = new AssetRenderer(gpuResources: gpuResources) { PauseMatrixRecalculation = true };
        var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer, gpuResources);

        var jsp = (AssetJSP)RuntimeHelpers.GetUninitializedObject(typeof(AssetJSP));
        jsp.assetID = 0x4001u;
        jsp.assetName = "TEST_JSP";
        jsp.assetType = AssetType.JSP;

        var model = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        gpuResources.SetModel(jsp.assetID, model);

        assetRenderer.AddToRenderableAssets(jsp);
        var jspAdapter = assetRenderer.GetJspRenderAdapter(jsp);
        var resolvedModel = gpuResources.GetModel(jsp.assetID);

        var nodeInfos = new[] { new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 } };
        var node = new SharpRenderer.JspRenderNode(jsp, 0, nodeInfos, 0, jspAdapter, resolvedModel);

        Assert.Same(jspAdapter, node.Adapter);
        Assert.Same(model, node.Model);

        int jspLookupsBefore = assetRenderer.JspRenderAdapterLookupCount;
        int modelLookupsBefore = gpuResources.ModelLookupCount;

        // Passing the resolved model (here null so RenderJsp is a no-op without D3D) must not lock either registry.
        node.Adapter.DrawNode(sharpRenderer, model: null, node.AtomicIndex, node.NodeInfos);

        Assert.Equal(jspLookupsBefore, assetRenderer.JspRenderAdapterLookupCount);
        Assert.Equal(modelLookupsBefore, gpuResources.ModelLookupCount);

        // Contrast: legacy overload without resolved model queries GpuResourceRegistry.GetModel.
        gpuResources.ReleaseModel(jsp.assetID);
        node.Adapter.DrawNode(sharpRenderer, node.AtomicIndex, node.NodeInfos);
        Assert.Equal(modelLookupsBefore + 1, gpuResources.ModelLookupCount);
    }

    [Fact]
    public void RegistryVersionCounters_IncrementOnlyOnMutationsAndRemainStableOnReads()
    {
        var gpuResources = new GpuResourceRegistry();
        var assetRenderer = new AssetRenderer(gpuResources: gpuResources) { PauseMatrixRecalculation = true };

        int renderVer0 = assetRenderer.RenderAdaptersVersion;
        int modelAdapterVer0 = assetRenderer.ModelAdaptersVersion;
        int gpuModelVer0 = gpuResources.ModelVersion;

        // Reads do not bump versions.
        _ = assetRenderer.TryGetRenderAdapter(0x1u, out _);
        _ = assetRenderer.GetModelAdapter(0x1u);
        _ = gpuResources.GetModel(0x1u);

        Assert.Equal(renderVer0, assetRenderer.RenderAdaptersVersion);
        Assert.Equal(modelAdapterVer0, assetRenderer.ModelAdaptersVersion);
        Assert.Equal(gpuModelVer0, gpuResources.ModelVersion);

        // Render adapter add/remove bumps RenderAdaptersVersion.
        var dummyRenderable = new DummyRenderableAsset(0x10u);
        assetRenderer.AddToRenderableAssets(dummyRenderable);
        int renderVer1 = assetRenderer.RenderAdaptersVersion;
        Assert.True(renderVer1 > renderVer0);

        assetRenderer.RemoveFromRenderableAssets(dummyRenderable);
        int renderVer2 = assetRenderer.RenderAdaptersVersion;
        Assert.True(renderVer2 > renderVer1);

        // Model adapter add/remove bumps ModelAdaptersVersion.
        var dummyModel = new DummyModelAdapter(0x20u);
        assetRenderer.AddModelAdapter(dummyModel);
        int modelAdapterVer1 = assetRenderer.ModelAdaptersVersion;
        Assert.True(modelAdapterVer1 > modelAdapterVer0);

        assetRenderer.RemoveModelAdapter(dummyModel);
        int modelAdapterVer2 = assetRenderer.ModelAdaptersVersion;
        Assert.True(modelAdapterVer2 > modelAdapterVer1);

        // GpuResourceRegistry SetModel / ReleaseModel bumps ModelVersion.
        var rwModel = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        gpuResources.SetModel(0x30u, rwModel);
        int gpuModelVer1 = gpuResources.ModelVersion;
        Assert.True(gpuModelVer1 > gpuModelVer0);

        // Setting the exact same reference is a no-op.
        gpuResources.SetModel(0x30u, rwModel);
        Assert.Equal(gpuModelVer1, gpuResources.ModelVersion);

        gpuResources.ReleaseModel(0x30u);
        int gpuModelVer2 = gpuResources.ModelVersion;
        Assert.True(gpuModelVer2 > gpuModelVer1);
    }
}
