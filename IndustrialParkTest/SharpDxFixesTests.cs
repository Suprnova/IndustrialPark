using HipHopFile;
using IndustrialPark;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class SharpDxFixesTests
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

    private sealed class DummyModelAsset : Asset, IAssetWithModel
    {
        public DummyModelAsset(uint id, string name) : base()
        {
            assetID = id;
            assetName = name;
            fileNameWithoutExtension = name;
        }

        public string fileNameWithoutExtension { get; }
        public Matrix TransformMatrix => Matrix.Identity;

        public override void Serialize(EndianBinaryWriter writer) { }
        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(1, 1, 1)]
    [InlineData(2, 1, 1)]
    [InlineData(2, 2, 1)]
    [InlineData(4, 4, 2)]
    [InlineData(16, 16, 4)]
    [InlineData(128, 128, 7)]
    [InlineData(256, 128, 8)]
    [InlineData(1, 64, 6)]
    public void CalculateMipLevels_ReturnsValidCountFor1x1AndPowerOfTwoDimensions(int width, int height, int expectedMipLevels)
    {
        Assert.Equal(expectedMipLevels, TextureRenderer.CalculateMipLevels(width, height));
    }

    [Fact]
    public void ApplyMaterialTint_MultipliesRedChannelByTintRedNotGreen()
    {
        var diffuse = new Vector4(0.8f, 0.5f, 0.25f, 1.0f);
        var tint = new Vector4(0.2f, 0.9f, 0.4f, 0.75f);

        Vector4 result = RenderWareModelFile.ApplyMaterialTint(diffuse, tint);

        Assert.Equal(0.8f * 0.2f, result.X, precision: 5);
        Assert.Equal(0.5f * 0.9f, result.Y, precision: 5);
        Assert.Equal(0.25f * 0.4f, result.Z, precision: 5);
        Assert.Equal(0.75f, result.W, precision: 5);
    }

    [Fact]
    public async Task AssetRenderer_JspNodeInfos_SupportsConcurrentAddGetAndRemove()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sampleInfo = new[] { new xJSPNodeInfo { sortOrder = 1, nodeFlags = 0 } };
        var ct = TestContext.Current.CancellationToken;

        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                uint id = (uint)((worker * 32) + (i % 32));
                renderer.AddToJspNodeInfos(id, sampleInfo);
                _ = renderer.GetFromJspNodeInfos(id);
                renderer.RemoveFromJspNodeInfos(id);
            }
        }, ct)).ToArray();

        await Task.WhenAll(tasks);

        for (uint id = 0; id < 256; id++)
            Assert.Null(renderer.GetFromJspNodeInfos(id));
    }

    [Fact]
    public async Task AssetRenderer_RenderableAssets_SupportsConcurrentMutationAndSnapshotEnumeration()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var assets = Enumerable.Range(1, 64).Select(i => new DummyRenderableAsset((uint)i)).ToArray();
        var ct = TestContext.Current.CancellationToken;

        var writers = Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 400; i++)
            {
                var asset = assets[(worker * 16 + i) % assets.Length];
                renderer.AddToRenderableAssets(asset);
                if ((i & 1) == 0)
                    renderer.RemoveFromRenderableAssets(asset);
            }
        }, ct));

        var readers = Enumerable.Range(0, 4).Select(readerIndex => Task.Run(() =>
        {
            uint checksum = (uint)readerIndex;
            for (int i = 0; i < 400; i++)
            {
                foreach (var a in renderer.GetRenderableAssets())
                    checksum ^= a.assetID;
                foreach (var a in renderer.GetRenderableAssetsSnapshot())
                    checksum ^= a.assetID;
            }
            return checksum;
        }, ct));

        await Task.WhenAll(writers.Concat(readers));
    }

    [Fact]
    public async Task AssetRenderer_RenderingDictionary_SupportsConcurrentAddGetAndRemove()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var models = Enumerable.Range(1, 64)
            .Select(i => new DummyModelAsset((uint)i, $"model_{i}"))
            .ToArray();
        var ct = TestContext.Current.CancellationToken;

        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                var model = models[(worker * 8 + i) % models.Length];
                renderer.AddToRenderingDictionary(model);
                _ = renderer.GetFromRenderingDictionary(model.assetID);
                renderer.RemoveFromRenderingDictionary(model);
            }
        }, ct)).ToArray();

        await Task.WhenAll(tasks);

        foreach (var model in models)
            Assert.Null(renderer.GetFromRenderingDictionary(model.assetID));
    }
}
