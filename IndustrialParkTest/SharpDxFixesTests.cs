using IndustrialPark;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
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

        public override void Serialize(EvilHop.Primitives.EndianWriter writer) { }
        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(1, 1, 1)]
    [InlineData(2, 1, 2)]
    [InlineData(2, 2, 2)]
    [InlineData(3, 3, 2)]
    [InlineData(4, 4, 3)]
    [InlineData(5, 3, 3)]
    [InlineData(16, 16, 5)]
    [InlineData(100, 50, 7)]
    [InlineData(128, 128, 8)]
    [InlineData(256, 128, 9)]
    [InlineData(1, 64, 7)]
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

    private sealed class DummyEntityAsset : EntityAsset
    {
        public DummyEntityAsset(string name, uint modelId)
            : base(name, AssetType.SimpleObject, BaseAssetType.Static, Vector3.Zero)
        {
            Model = modelId;
        }

        public override bool DontRender => false;
    }

    [Fact]
    public void TryResolveExportableModel_ReportsSkippedAssetNameWhenModelIsMissing()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var entity = new DummyEntityAsset("MISSING_MODEL_OBJ", 0x12345678);

        bool resolved = renderer.TryResolveExportableModel(entity, out var modl, out _, out _, out var skippedAssetName);

        Assert.False(resolved);
        Assert.Null(modl);
        Assert.Equal("MISSING_MODEL_OBJ", skippedAssetName);
    }

    [Fact]
    public void TryResolveExportableModel_ReportsSkippedAssetNameWhenMinfHasNoOrMissingModel()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };

        var emptyMinf = new AssetMINF("EMPTY_MINF") { assetID = 0x1000 };
        renderer.AddToRenderingDictionary(emptyMinf);
        var entityWithEmptyMinf = new DummyEntityAsset("OBJ_EMPTY_MINF", emptyMinf.assetID);

        Assert.False(renderer.TryResolveExportableModel(entityWithEmptyMinf, out _, out _, out _, out var skippedEmpty));
        Assert.Equal("OBJ_EMPTY_MINF", skippedEmpty);

        var danglingMinf = new AssetMINF("DANGLING_MINF")
        {
            assetID = 0x1001,
            References = new[] { new MinfReference { Model = 0x9999 } }
        };
        renderer.AddToRenderingDictionary(danglingMinf);
        var entityWithDanglingMinf = new DummyEntityAsset("OBJ_DANGLING_MINF", danglingMinf.assetID);

        Assert.False(renderer.TryResolveExportableModel(entityWithDanglingMinf, out _, out _, out _, out var skippedDangling));
        Assert.Equal("OBJ_DANGLING_MINF", skippedDangling);
    }

    [Fact]
    public void TryResolveExportableModel_DoesNotReportInvisibleEntityAsSkipped()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var entity = new DummyEntityAsset("INVISIBLE_OBJ", 0x12345678) { isInvisible = true };

        bool resolved = renderer.TryResolveExportableModel(entity, out var modl, out _, out _, out var skippedAssetName);

        Assert.False(resolved);
        Assert.Null(modl);
        Assert.Null(skippedAssetName);
    }

    [Fact]
    public void TryResolveExportableModel_ResolvesValidModelDirectlyAndThroughMinf()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var modl = new AssetMODL("TEST_MODL", Array.Empty<byte>()) { assetID = 0x2000 };
        renderer.AddToRenderingDictionary(modl);

        var directEntity = new DummyEntityAsset("DIRECT_OBJ", modl.assetID);
        Assert.True(renderer.TryResolveExportableModel(directEntity, out var directModl, out var directName, out _, out var directSkipped));
        Assert.Same(modl, directModl);
        Assert.Equal("DIRECT_OBJ", directName);
        Assert.Null(directSkipped);

        var minf = new AssetMINF("VALID_MINF")
        {
            assetID = 0x2001,
            References = new[] { new MinfReference { Model = modl.assetID } }
        };
        renderer.AddToRenderingDictionary(minf);

        var minfEntity = new DummyEntityAsset("MINF_OBJ", minf.assetID);
        Assert.True(renderer.TryResolveExportableModel(minfEntity, out var minfModl, out var minfName, out _, out var minfSkipped));
        Assert.Same(modl, minfModl);
        Assert.Equal("MINF_OBJ", minfName);
        Assert.Null(minfSkipped);
    }

    [Theory]
    [InlineData(0, 0, 1.0f)]
    [InlineData(800, 0, 1.0f)]
    [InlineData(0, 600, 1.0f)]
    [InlineData(-800, 600, 1.0f)]
    [InlineData(800, -600, 1.0f)]
    [InlineData(-10, -20, 1.0f)]
    [InlineData(1920, 1080, 1920f / 1080f)]
    [InlineData(800, 600, 800f / 600f)]
    public void ComputeSafeAspectRatio_HandlesZeroNegativeAndNormalSizes(int width, int height, float expected)
    {
        float actual = SharpRenderer.ComputeSafeAspectRatio(width, height);

        Assert.False(float.IsNaN(actual));
        Assert.False(float.IsInfinity(actual));
        Assert.Equal(expected, actual, precision: 5);
    }

    [Fact]
    public void ComputeSafeAspectRatio_ReturnsCustomFallbackForNonPositiveDimensions()
    {
        Assert.Equal(1.5f, SharpRenderer.ComputeSafeAspectRatio(0, 0, 1.5f), precision: 5);
        Assert.Equal(1.5f, SharpRenderer.ComputeSafeAspectRatio(100, -5, 1.5f), precision: 5);
    }

    [Theory]
    [InlineData(10, 800f, 0, 10f)]
    [InlineData(25, 0f, 0, 25f)]
    [InlineData(10, 800f, -100, 10f)]
    [InlineData(10, 0f, 800, 10f)]
    [InlineData(10, -200f, 800, 10f)]
    [InlineData(10, 1600f, 800, 20f)]
    [InlineData(10, 800f, 800, 10f)]
    [InlineData(25, 400f, 800, 12.5f)]
    public void ScaleOverlayCoordinate_HandlesZeroNegativeAndNormalSizes(int coordinate, float targetExtent, int referenceExtent, float expected)
    {
        float actual = Sharp2D.ScaleOverlayCoordinate(coordinate, targetExtent, referenceExtent);

        Assert.False(float.IsNaN(actual));
        Assert.False(float.IsInfinity(actual));
        Assert.Equal(expected, actual, precision: 5);
    }

    [Fact]
    public void Sharp2D_UpdateResourcesCore_ReleasesBeforeInitializingAndDoesNotRollBackOnSuccess()
    {
        var log = new List<string>();

        Sharp2D.UpdateResourcesCore(
            releaseResources: () => log.Add("release"),
            createRenderTarget: () => log.Add("createRenderTarget"),
            initializeFont: () => log.Add("initFont"));

        Assert.Equal(["release", "createRenderTarget", "initFont"], log);
    }

    [Theory]
    [InlineData("createRenderTarget")]
    [InlineData("initFont")]
    public void Sharp2D_UpdateResourcesCore_RollsBackResourcesWhenInitializationThrows(string failingStage)
    {
        var log = new List<string>();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            Sharp2D.UpdateResourcesCore(
                releaseResources: () => log.Add("release"),
                createRenderTarget: () =>
                {
                    log.Add("createRenderTarget");
                    if (failingStage == "createRenderTarget")
                        throw new InvalidOperationException("render target creation failed");
                },
                initializeFont: () =>
                {
                    log.Add("initFont");
                    if (failingStage == "initFont")
                        throw new InvalidOperationException("font init failed");
                }));

        if (failingStage == "createRenderTarget")
        {
            Assert.Equal("render target creation failed", ex.Message);
            Assert.Equal(["release", "createRenderTarget", "release"], log);
        }
        else
        {
            Assert.Equal("font init failed", ex.Message);
            Assert.Equal(["release", "createRenderTarget", "initFont", "release"], log);
        }
    }

    [Fact]
    public void Sharp2D_UpdateResourcesCore_SuppressesRollbackExceptionAndPreservesOriginalException()
    {
        int releaseCalls = 0;

        var ex = Assert.Throws<SharpDXException>(() =>
            Sharp2D.UpdateResourcesCore(
                releaseResources: () =>
                {
                    releaseCalls++;
                    if (releaseCalls == 2)
                        throw new InvalidOperationException("secondary release failure");
                },
                createRenderTarget: () => { },
                initializeFont: () => throw new SharpDXException(SharpDX.DXGI.ResultCode.DeviceRemoved)));

        Assert.Equal(SharpDX.DXGI.ResultCode.DeviceRemoved.Result, ex.ResultCode);
        Assert.Equal(2, releaseCalls);
    }

    [Theory]
    [InlineData(false, false, false, null, false)]
    [InlineData(false, true, true, "fps", false)]
    [InlineData(true, false, true, "fps", false)]
    [InlineData(true, true, false, "fps", false)]
    [InlineData(true, true, true, null, false)]
    [InlineData(true, false, false, "fps", false)]
    [InlineData(true, true, true, "", true)]
    [InlineData(true, true, true, "Draw Calls: 1", true)]
    public void Sharp2D_CanDrawText_RequiresAllResourcesAndNonNullText(
        bool hasRenderTarget,
        bool hasTextFormat,
        bool hasFontColor,
        string text,
        bool expected)
    {
        object renderTarget = hasRenderTarget ? new object() : null;
        object textFormat = hasTextFormat ? new object() : null;
        object fontColor = hasFontColor ? new object() : null;

        Assert.Equal(expected, Sharp2D.CanDrawText(renderTarget, textFormat, fontColor, text));
    }

    [Fact]
    public void Sharp2D_DrawString_DoesNotThrowWhenResourcesAreNull()
    {
        var sharp2D = (Sharp2D)RuntimeHelpers.GetUninitializedObject(typeof(Sharp2D));

        sharp2D.DrawString("Draw Calls: 0", 0, 0);
        sharp2D.DrawString(null, 0, 0);
    }

    [Fact]
    public void RenderWareModelFile_ImplementsIDisposableAndDisposeIsIdempotent()
    {
        var model = new RenderWareModelFile(null, Array.Empty<RWSection>());

        Assert.IsAssignableFrom<IDisposable>(model);

        model.Dispose();
        model.Dispose();

        Assert.Empty(model.meshList);
    }

    [Fact]
    public void RenderWareModelFile_AddToMeshListNull_PreservesMeshListSlotsWithoutPollutingCompleteMeshList()
    {
        var meshRegistry = new HashSet<SharpMesh>();

        using var model = new RenderWareModelFile(null, Array.Empty<RWSection>(), meshRegistry: meshRegistry);
        model.AddToMeshList(null);
        model.AddToMeshList(null);

        Assert.Equal(2, model.meshList.Count);
        Assert.Null(model.meshList[0]);
        Assert.Null(model.meshList[1]);
        Assert.DoesNotContain(null, meshRegistry);

        model.Dispose();
        model.Dispose();

        Assert.Empty(model.meshList);
        Assert.DoesNotContain(null, meshRegistry);
    }

    private sealed class TrackingGpuRenderPickAdapter(uint assetId) : IAssetRenderAdapter, IAssetPickAdapter, IGpuResourceOwner
    {
        public uint AssetID { get; } = assetId;
        public object TargetAsset => null;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public bool IsUIAsset => false;
        public Matrix World => Matrix.Identity;

        public int ReleaseCalls { get; private set; }
        public int RebuildCalls { get; private set; }

        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
        public BoundingBox GetBoundingBox() => default;
        public void ReleaseGpuResources() => ReleaseCalls++;
        public void RebuildGpuResources(SharpRenderer renderer) => RebuildCalls++;
    }

    private static AssetJSP CreateUninitializedJsp(uint assetId)
    {
        var jsp = (AssetJSP)RuntimeHelpers.GetUninitializedObject(typeof(AssetJSP));
        jsp.assetID = assetId;
        return jsp;
    }

    [Fact]
    public void AssetRenderer_AddRenderAdapter_NullPickRemovesExistingPickEntryAndPreservesSameInstanceGpuResources()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var adapter1 = new TrackingGpuRenderPickAdapter(0x9001u);

        renderer.AddRenderAdapter(adapter1, adapter1);
        Assert.True(renderer.TryGetPickAdapter(adapter1.AssetID, out var initialPick));
        Assert.Same(adapter1, initialPick);
        Assert.Contains(adapter1, renderer.GetPickAdaptersSnapshot());

        // Re-registering the exact same adapter with pickAdapter == null must remove the pick entry
        // without calling ReleaseGpuResources() on the same instance.
        renderer.AddRenderAdapter(adapter1, pickAdapter: null);
        Assert.False(renderer.TryGetPickAdapter(adapter1.AssetID, out _));
        Assert.DoesNotContain(adapter1, renderer.GetPickAdaptersSnapshot());
        Assert.Equal(0, adapter1.ReleaseCalls);

        // Replacing a clickable adapter with a different non-clickable adapter removes the pick entry
        // and releases the replaced adapter's GPU resources.
        renderer.AddRenderAdapter(adapter1, adapter1);
        Assert.Contains(adapter1, renderer.GetPickAdaptersSnapshot());

        var adapter2 = new TrackingGpuRenderPickAdapter(0x9001u);
        renderer.AddRenderAdapter(adapter2, pickAdapter: null);
        Assert.False(renderer.TryGetPickAdapter(adapter2.AssetID, out _));
        Assert.Empty(renderer.GetPickAdaptersSnapshot());
        Assert.Equal(1, adapter1.ReleaseCalls);
        Assert.Equal(0, adapter2.ReleaseCalls);
    }

    [Fact]
    public void AssetRenderer_AddToRenderableAssets_OverwriteReleasesReplacedGpuOwnerAndRemovesStalePickEntry()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        const uint assetId = 0x9002u;

        var existingAdapter = new TrackingGpuRenderPickAdapter(assetId);
        renderer.AddRenderAdapter(existingAdapter, existingAdapter);
        Assert.True(renderer.TryGetPickAdapter(assetId, out _));
        Assert.Contains(existingAdapter, renderer.GetPickAdaptersSnapshot());

        // DummyRenderableAsset implements IRenderableAsset but not IClickableAsset, so bridge.IsClickable is false.
        var replacementRenderable = new DummyRenderableAsset(assetId);
        renderer.AddToRenderableAssets(replacementRenderable);

        Assert.Equal(1, existingAdapter.ReleaseCalls);
        Assert.False(renderer.TryGetPickAdapter(assetId, out _));
        Assert.Empty(renderer.GetPickAdaptersSnapshot());
        Assert.True(renderer.TryGetRenderAdapter(assetId, out var activeAdapter));
        Assert.Same(replacementRenderable, activeAdapter.TargetAsset);
    }

    [Fact]
    public void AssetRenderer_AddJsp_OverwriteWithoutReplacementModelReleasesPreviousModelAndRemovesStaleJsp()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        const uint jspId = 0x9003u;

        var jsp1 = CreateUninitializedJsp(jspId);
        var jsp2 = CreateUninitializedJsp(jspId);
        var model1 = new RenderWareModelFile(null, Array.Empty<RWSection>());

        renderer.GpuResources.SetModel(jspId, model1);
        renderer.AddToRenderableAssets(jsp1);
        Assert.Same(model1, renderer.GpuResources.GetModel(jspId));
        Assert.Equal(new[] { jsp1 }, renderer.GetRenderableJSPsSnapshot());

        // Overwriting jsp1 with jsp2 without pre-registering a replacement model must release model1
        // and remove the stale jsp1 reference from renderableJSPs.
        renderer.AddToRenderableAssets(jsp2);

        Assert.Null(renderer.GpuResources.GetModel(jspId));
        Assert.Equal(new[] { jsp2 }, renderer.GetRenderableJSPsSnapshot());
    }

    [Fact]
    public void AssetRenderer_AddJsp_OverwriteWithPreRegisteredReplacementModelPreservesNewerModelAndRemoveJspReleasesIt()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        const uint jspId = 0x9004u;

        var jsp1 = CreateUninitializedJsp(jspId);
        var jsp2 = CreateUninitializedJsp(jspId);
        var model1 = new RenderWareModelFile(null, Array.Empty<RWSection>());
        var model2 = new RenderWareModelFile(null, Array.Empty<RWSection>());

        renderer.GpuResources.SetModel(jspId, model1);
        renderer.AddToRenderableAssets(jsp1);
        Assert.Same(model1, renderer.GpuResources.GetModel(jspId));

        // Simulate SetupAssetAdapter / SetupHostAdapter storing the new model before AddJsp runs.
        renderer.GpuResources.SetModel(jspId, model2);
        renderer.AddToRenderableAssets(jsp2);

        Assert.Same(model2, renderer.GpuResources.GetModel(jspId));
        Assert.Equal(new[] { jsp2 }, renderer.GetRenderableJSPsSnapshot());

        // Removing the active JSP must still release the active model.
        renderer.RemoveFromRenderableAssets(jsp2);
        Assert.Null(renderer.GpuResources.GetModel(jspId));
        Assert.Empty(renderer.GetRenderableJSPsSnapshot());
    }

    [Fact]
    public void AssetRenderer_AddJsp_ReRegisteringSameAdapterInstanceDoesNotReleaseGpuResources()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        const uint jspId = 0x9005u;

        var jsp = CreateUninitializedJsp(jspId);
        var adapter = new JspRenderAdapter(jsp, renderer.GpuResources);
        var model = new RenderWareModelFile(null, Array.Empty<RWSection>());

        renderer.GpuResources.SetModel(jspId, model);
        renderer.AddRenderAdapter(adapter);
        Assert.Same(model, renderer.GpuResources.GetModel(jspId));

        // Re-registering the exact same JspRenderAdapter instance must not release its model.
        renderer.AddRenderAdapter(adapter);
        Assert.Same(model, renderer.GpuResources.GetModel(jspId));
        Assert.Equal(new[] { jsp }, renderer.GetRenderableJSPsSnapshot());

        renderer.RemoveAssetFromRenderable(jsp);
        Assert.Null(renderer.GpuResources.GetModel(jspId));
    }
}
