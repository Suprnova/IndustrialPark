using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public sealed class DrawPassTests
{
    /// <summary>An asset split over a set of draw passes, which records the pass of each draw.</summary>
    private sealed class PassRecordingAdapter(ulong passes, bool blended = true) : AssetRenderAdapterBase
    {
        public List<int?> Drawn { get; } = [];

        public override uint AssetID => 0x1234;
        public override object TargetAsset => null;
        public override bool IsSelected => false;
        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) => Drawn.Add(renderer.ActiveDrawPass);
        public override bool SpecialBlendMode(SharpRenderer renderer) => blended;
        internal override ulong GetDrawPasses(SharpRenderer renderer) => passes;
        public override float GetDistanceFrom(Vector3 position) => 0f;
        public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 5f;
    }

    private static PipeInfoMovie MakeBlended(PIPTLayerType layer, bool sortDisabled = false) => new(GameVersion.TSSM)
    {
        SourceBlend = BlendFactorType.SourceAlpha,
        DestinationBlend = BlendFactorType.InverseSourceAlpha,
        Layer = layer,
        AlphaSortDisable = sortDisabled
    };

    [Fact]
    public void DrawPass_FollowsTheGamesDrawOrder()
    {
        PipeInfo[] entries =
        [
            new PipeInfoMovie(GameVersion.TSSM) { Layer = PIPTLayerType.LAST },
            MakeBlended(PIPTLayerType.FIRST),
            MakeBlended(PIPTLayerType.PREFX, sortDisabled: true),
            MakeBlended(PIPTLayerType.PREFX),
            MakeBlended(PIPTLayerType.PREPTANK),
            MakeBlended(PIPTLayerType.LAST)
        ];

        var passes = entries.Select(entry => entry.DrawPass).ToArray();

        Assert.Equal(DrawPasses.Opaque, passes[0]);
        Assert.Equal(passes.Distinct().Order(), passes);
        Assert.InRange(passes[^1], 0, 63);
    }

    [Theory]
    [InlineData(17)]
    [InlineData(19)]
    public void DrawPass_OfABfbbEntry_ReadsTheLayerFromItsFlags(int layer)
    {
        var entry = new PipeInfoBFBB(GameVersion.BFBB) { PipeFlags = ((uint)layer << 19) | 0x6500 };

        Assert.Equal(DrawPasses.ForLayer(layer, sortDisabled: false), entry.DrawPass);
    }

    [Fact]
    public void SortTransparentAdapterEntries_DrawsLowerPassesFirstThenFartherAssets()
    {
        var adapter = new PassRecordingAdapter(0);
        var entries = new List<SharpRenderer.TransparentAdapterEntry>
        {
            new(adapter, Depth: 9f, Pass: 50),
            new(adapter, Depth: 1f, Pass: 30),
            new(adapter, Depth: 2f),
            new(adapter, Depth: 3f, DrawPasses.Default),
            new(adapter, Depth: 4f, Pass: 30)
        };

        RenderPassSorting.SortTransparentAdapterEntries(entries);

        Assert.Equal([4f, 1f, 3f, 2f, 9f], entries.Select(entry => entry.Depth));
    }

    private sealed class BoxWidget(BoundingBox box) : AssetRenderAdapterBase, IAssetPickAdapter
    {
        public override uint AssetID => 0x4321;
        public override object TargetAsset => null;
        public override bool IsSelected => false;
        public override bool IsWidget => true;
        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) { }
        public override float GetDistanceFrom(Vector3 position) => 7f;
        public override BoundingBox GetBoundingBox() => box;
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
    }

    [Fact]
    public void GetWidgetDistance_OfABox_MeasuresToItsCenter()
    {
        var widget = new BoxWidget(new BoundingBox(new Vector3(2f, 3f, -1f), new Vector3(4f, 5f, 1f)));

        Assert.Equal(5f, RenderPassSorting.GetWidgetDistance(widget, Vector3.Zero));
    }

    [Fact]
    public void GetWidgetDistance_WithoutABox_UsesTheWidgetsOwnDistance()
    {
        Assert.Equal(7f, RenderPassSorting.GetWidgetDistance(new BoxWidget(default), Vector3.Zero));
    }

    [Fact]
    public void DrawOpaqueParts_OfASplitAsset_DrawsTheOpaquePassAndQueuesTheOthers()
    {
        var renderer = new SharpRenderer();
        var adapter = new PassRecordingAdapter(1UL << DrawPasses.Opaque | 1UL << 22 | 1UL << 58);
        var blended = new List<SharpRenderer.TransparentAdapterEntry>();

        renderer.DrawOpaqueParts(adapter, blended);

        Assert.Equal([DrawPasses.Opaque], adapter.Drawn);
        Assert.Equal([new(adapter, 5f, 22), new(adapter, 5f, 58)], blended);
        Assert.Null(renderer.ActiveDrawPass);
    }

    [Theory]
    [InlineData(0UL, false, 1, 0)]
    [InlineData(0UL, true, 0, 1)]
    [InlineData(1UL, true, 1, 0)]
    public void DrawOpaqueParts_OfAnUnsplitAsset_DrawsOrQueuesItWhole(ulong passes, bool isBlended, int expectedDraws, int expectedQueued)
    {
        var renderer = new SharpRenderer();
        var adapter = new PassRecordingAdapter(passes, isBlended);
        var blended = new List<SharpRenderer.TransparentAdapterEntry>();

        renderer.DrawOpaqueParts(adapter, blended);

        Assert.Equal(Enumerable.Repeat<int?>(null, expectedDraws), adapter.Drawn);
        Assert.Equal(expectedQueued, blended.Count);
        Assert.All(blended, entry => Assert.Null(entry.Pass));
    }
}
