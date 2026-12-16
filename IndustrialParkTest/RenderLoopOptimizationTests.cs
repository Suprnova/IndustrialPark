using IndustrialPark;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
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

    private sealed class InlineProgress(Action<ArchiveSoakProgress> callback) : IProgress<ArchiveSoakProgress>
    {
        public void Report(ArchiveSoakProgress value) => callback(value);
    }
}
