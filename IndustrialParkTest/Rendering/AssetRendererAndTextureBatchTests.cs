using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

[Collection("Asset reference display")]
public class AssetRendererAndTextureBatchTests
{
    private sealed class FakeShaderResourceView : ShaderResourceView
    {
        public FakeShaderResourceView(int id) : base(new IntPtr(id))
        {
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            NativePointer = IntPtr.Zero;
        }
    }

    private sealed class FakeRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public ISet<SharpMesh> TrackedMeshes { get; } = new HashSet<SharpMesh>();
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

        public List<IAssetRenderAdapter> CalculatedTransformAdapters { get; } = [];
        public int SetupActionCallCount { get; private set; }
        public Action<Action<SharpRenderer>> OnSetupAction { get; set; }

        public void CalculateTransformation(IAssetRenderAdapter adapter)
        {
            CalculatedTransformAdapters.Add(adapter);
        }

        public void SetupAsset(Action<SharpRenderer> setupAction)
        {
            SetupActionCallCount++;
            OnSetupAction?.Invoke(setupAction);
        }
    }

    private sealed class FakeArchiveSession : IArchiveSession
    {
        private readonly HashSet<uint> assetIds = [];

        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath => "test.hip";
        public string LevelName => "TEST";
        public GameVersion Game => GameVersion.BFBB;
        public Platform Platform => Platform.GameCube;
        public bool AutoLayers => false;
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets => false;
        public int SelectedLayerIndex { get; set; }
        public IEnumerable<AssetHost> Hosts => [];
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<AssetHost> SelectedHosts => [];
        public IEnumerable<uint> SelectedAssetIDs => [];
        public Archive OwnedArchive { get; set; }

        public void RegisterAssetId(uint assetId) => assetIds.Add(assetId);
        public bool ContainsAsset(uint assetID) => assetIds.Contains(assetID);
        public bool IsSameArchive(Archive other) => OwnedArchive != null && ReferenceEquals(OwnedArchive, other);
        public void BeginTransaction() { }
        public void EndTransaction() { }
        public IDisposable BeginTransactionScope() => null;
        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard) { }
        public void CollectReferencedTransformHosts(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs, ICollection<AssetHost> destination) { }
        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }
    }

    private sealed class FakeRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
    {
        public uint assetID { get; init; }
        public uint AssetID => assetID;
        public object TargetAsset => this;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public bool IsUIAsset => false;
        public float UiSortZ => 0f;
        public Matrix World => Matrix.Identity;
        public float? HitDistance { get; set; }
        public bool ThrowOnIntersection { get; set; }
        public int CalculateTransformationCalls { get; private set; }

        public void CalculateTransformation(SharpRenderer renderer) => CalculateTransformationCalls++;
        public float GetDistanceFrom(Vector3 position) => HitDistance ?? 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => HitDistance ?? 0f;
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
        {
            if (ThrowOnIntersection)
                throw new InvalidOperationException("Simulated intersection error");
            return HitDistance;
        }
        public BoundingBox GetBoundingBox() => new BoundingBox(Vector3.Zero, Vector3.One);
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
    }

    private sealed class FakeClickableRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter, IPositionableAsset
    {
        public uint assetID { get; init; }
        public uint AssetID => assetID;
        public object TargetAsset => this;
        public AssetSingle PositionX { get; set; }
        public AssetSingle PositionY { get; set; }
        public AssetSingle PositionZ { get; set; }
        public bool isSelected { get; set; }
        public bool IsSelected => isSelected;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public bool IsUIAsset => false;
        public float UiSortZ => 0f;
        public Matrix World => Matrix.Identity;
        public float? HitDistance { get; set; }
        public int CalculateTransformationCalls { get; private set; }

        public void CalculateTransformation(SharpRenderer renderer) => CalculateTransformationCalls++;
        public float GetDistanceFrom(Vector3 position) => HitDistance ?? 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => HitDistance ?? 0f;
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => HitDistance;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public BoundingBox GetBoundingBox() => new BoundingBox(Vector3.Zero, Vector3.One);
    }

    private sealed class FakeModelAdapter : IModelResourceAdapter
    {
        public uint assetID { get; init; }
        public uint AssetID => assetID;
        public object TargetAsset => this;
        public string FileNameWithoutExtension { get; init; } = "fake_model";
        public Matrix TransformMatrix { get; set; } = Matrix.Identity;
        public Func<AssetRenderer, RenderWareModelFile> ModelFactory { get; set; }

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => ModelFactory?.Invoke(rendererA);
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    private sealed class FakeTargetAsset : Asset
    {
        public FakeTargetAsset(uint id) : base("target_" + id, AssetType.Trigger)
        {
            assetID = id;
        }

        public override void Serialize(EvilHop.Primitives.EndianWriter writer) { }
    }

    private static AssetJSP CreateFakeJsp(uint assetId, bool isSelected = false)
    {
        var jsp = (AssetJSP)RuntimeHelpers.GetUninitializedObject(typeof(AssetJSP));
        jsp.assetID = assetId;
        jsp.isSelected = isSelected;
        return jsp;
    }

    private static SharpRenderer CreateHeadlessSharpRenderer(float farPlane = 100f, bool isDrawingUI = false)
    {
        var renderer = new SharpRenderer();
        renderer.Camera = new SharpCamera { FarPlane = farPlane };
        renderer.isDrawingUI = isDrawingUI;
        return renderer;
    }

    private static SharpMesh CreateMeshWithSubSet(SharpSubSet subset)
    {
        var mesh = (SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh));
        typeof(SharpMesh)
            .GetProperty(nameof(SharpMesh.SubSets), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(mesh, new List<SharpSubSet> { subset });
        return mesh;
    }

    [Fact]
    public void AssetRenderer_LazySnapshots_CoalesceBulkAddsAndRemovesUntilRead()
    {
        var renderer = new AssetRenderer();
        var renderables = new FakeRenderAdapter[1000];
        var jsps = new AssetJSP[1000];

        for (int i = 0; i < 1000; i++)
        {
            renderables[i] = new FakeRenderAdapter { assetID = (uint)(i + 1) };
            jsps[i] = CreateFakeJsp((uint)(10000 + i));
            renderer.AddRenderAdapter(renderables[i]);
            renderer.AddToRenderableAssets(jsps[i]);
        }

        // Zero snapshot rebuilds should occur during bulk mutations.
        Assert.Equal(0, renderer.RenderableJSPsSnapshotRebuilds);

        // First read rebuilds each snapshot once.
        var adaptersSnapshot1 = renderer.GetRenderAdaptersSnapshot();
        var jspsSnapshot1 = renderer.GetRenderableJSPsSnapshot();
        Assert.Equal(1000, adaptersSnapshot1.Length);
        Assert.Equal(1000, jspsSnapshot1.Length);
        Assert.Equal(1, renderer.RenderableJSPsSnapshotRebuilds);

        // Subsequent reads without intervening mutations reuse cached snapshots.
        var adaptersSnapshot2 = renderer.GetRenderAdaptersSnapshot();
        var jspsSnapshot2 = renderer.GetRenderableJSPsSnapshot();
        Assert.Equal(1000, adaptersSnapshot2.Length);
        Assert.Equal(1000, jspsSnapshot2.Length);
        Assert.True(adaptersSnapshot1.Equals(adaptersSnapshot2));
        Assert.Equal(1, renderer.RenderableJSPsSnapshotRebuilds);

        // Bulk removals also trigger zero rebuilds until read.
        for (int i = 0; i < 1000; i++)
        {
            renderer.RemoveRenderAdapter(renderables[i]);
            renderer.RemoveFromRenderableAssets(jsps[i]);
        }
        Assert.Equal(1, renderer.RenderableJSPsSnapshotRebuilds);

        Assert.Empty(renderer.GetRenderAdaptersSnapshot());
        Assert.Empty(renderer.GetRenderableJSPsSnapshot());
        Assert.Equal(2, renderer.RenderableJSPsSnapshotRebuilds);
    }

    [Fact]
    public void AssetRenderer_JspInsertion_PreservesMostRecentlyAddedFirstOrder()
    {
        var renderer = new AssetRenderer();
        var jsp1 = CreateFakeJsp(1);
        var jsp2 = CreateFakeJsp(2);
        var jsp3 = CreateFakeJsp(3);

        renderer.AddToRenderableAssets(jsp1);
        renderer.AddToRenderableAssets(jsp2);
        renderer.AddToRenderableAssets(jsp3);

        Assert.Equal([jsp3, jsp2, jsp1], renderer.GetRenderableJSPsSnapshot().ToArray());

        // Re-adding an existing JSP moves it to the front.
        renderer.AddToRenderableAssets(jsp1);
        Assert.Equal([jsp1, jsp3, jsp2], renderer.GetRenderableJSPsSnapshot().ToArray());

        // Removing a middle JSP preserves relative order of the rest.
        renderer.RemoveFromRenderableAssets(jsp3);
        Assert.Equal([jsp1, jsp2], renderer.GetRenderableJSPsSnapshot().ToArray());
        Assert.Equal([jsp1, jsp2], renderer.GetRenderableJSPs());
    }

    [Fact]
    public async Task AssetRenderer_DictionaryAndJspNodeLookups_AcquireNoMonitorLockAndSupportConcurrency()
    {
        var renderer = new AssetRenderer();
        var modelRegistryField = (ModelAdapterRegistry)typeof(AssetRenderer)
            .GetField("modelRegistry", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(renderer)!;
        object primaryAdaptersField = typeof(ModelAdapterRegistry)
            .GetField("_primaryAdapters", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(modelRegistryField)!;
        object jspNodeInfoField = typeof(AssetRenderer)
            .GetField("jspInfoNodeInfo", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(renderer)!;

        bool monitorHeldDuringModelLookup = true;
        var modelAdapter = new FakeModelAdapter
        {
            assetID = 42,
            FileNameWithoutExtension = "crate_modl",
            ModelFactory = _ =>
            {
                monitorHeldDuringModelLookup = Monitor.IsEntered(primaryAdaptersField);
                return null;
            }
        };

        renderer.PauseMatrixRecalculation = true;
        renderer.AddModelAdapter(modelAdapter);
        var nodeInfos = new[] { new xJSPNodeInfo() };
        renderer.AddToJspNodeInfos(42, nodeInfos);

        Assert.Same(modelAdapter, renderer.GetModelAdapter(42));
        Assert.Null(renderer.GetModelFromRenderingDictionary(42));
        Assert.False(monitorHeldDuringModelLookup);
        Assert.Same(nodeInfos, renderer.GetFromJspNodeInfos(42));
        Assert.False(Monitor.IsEntered(primaryAdaptersField));
        Assert.False(Monitor.IsEntered(jspNodeInfoField));

        // Concurrent reads and writes across multiple threads should complete without deadlock or exceptions.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        Task writer = Task.Run(() =>
        {
            for (uint i = 100; i < 600 && !cts.IsCancellationRequested; i++)
            {
                var item = new FakeModelAdapter { assetID = i, FileNameWithoutExtension = "m_" + i };
                renderer.AddModelAdapter(item);
                renderer.AddToJspNodeInfos(i, nodeInfos);
                renderer.RemoveModelAdapter(item);
                renderer.RemoveFromJspNodeInfos(i);
            }
        }, cts.Token);

        Task[] readers = Enumerable.Range(0, 4).Select(readerIndex => Task.Run(() =>
        {
            for (int iter = 0; iter < 500 && !cts.IsCancellationRequested; iter++)
            {
                uint id = (uint)(100 + ((iter + readerIndex) % 500));
                _ = renderer.GetModelAdapter(id);
                _ = renderer.GetModelFromRenderingDictionary(id);
                _ = renderer.GetFromJspNodeInfos(id);
            }
        }, cts.Token)).ToArray();

        await Task.WhenAll([writer, .. readers]);
    }

    [Fact]
    public void AssetRenderer_AddModelAdapter_RunsDependentRecalculationAfterUpdateWithoutHoldingLocks()
    {
        var renderContext = new FakeRenderContext();
        var dependent = new FakeTargetAsset(99);
        var dependentAdapter = new FakeRenderAdapter { assetID = dependent.assetID };
        bool sawModelInDictionaryDuringFind = false;
        bool concurrentUpdateSucceededDuringCallback = false;

        AssetRenderer renderer = null;
        renderer = new AssetRenderer(renderContext, id =>
        {
            if (id != 55)
                return [];

            sawModelInDictionaryDuringFind = renderer.GetModelAdapter(id) != null;

            // Verify another thread can freely read and write modelRegistry during FindWhoTargets.
            var otherModel = new FakeModelAdapter { assetID = 777, FileNameWithoutExtension = "other" };
            var task = Task.Run(() =>
            {
                renderer.AddModelAdapter(otherModel);
                bool found = renderer.GetModelAdapter(777) == otherModel;
                renderer.RemoveModelAdapter(otherModel);
                return found;
            });
            concurrentUpdateSucceededDuringCallback = task.Wait(TimeSpan.FromSeconds(2)) && task.Result;

            return [dependent];
        });
        renderer.AddRenderAdapter(dependentAdapter);

        var model = new FakeModelAdapter { assetID = 55, FileNameWithoutExtension = "hero_modl" };
        renderer.AddModelAdapter(model);

        Assert.True(sawModelInDictionaryDuringFind);
        Assert.True(concurrentUpdateSucceededDuringCallback);
        Assert.Contains(dependentAdapter, renderContext.CalculatedTransformAdapters);
    }

    [Fact]
    public async Task AssetRenderer_GetSelectedJSPs_DoesNotHoldLockAcrossYieldReturn()
    {
        var renderer = new AssetRenderer();
        var jsp1 = CreateFakeJsp(1, isSelected: true);
        var jsp2 = CreateFakeJsp(2, isSelected: false);
        var jsp3 = CreateFakeJsp(3, isSelected: true);
        var jsp4 = CreateFakeJsp(4, isSelected: true);

        renderer.AddToRenderableAssets(jsp1);
        renderer.AddToRenderableAssets(jsp2);
        renderer.AddToRenderableAssets(jsp3);

        using var enumerator = renderer.GetSelectedJSPs().GetEnumerator();
        Assert.True(enumerator.MoveNext());
        Assert.Same(jsp3, enumerator.Current);

        // Mutating renderableJSPs from another thread while paused at yield return must not deadlock.
        var mutationTask = Task.Run(() =>
        {
            renderer.AddToRenderableAssets(jsp4);
            renderer.RemoveFromRenderableAssets(jsp1);
        }, TestContext.Current.CancellationToken);
        await mutationTask.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        // Snapshot enumeration continues safely without throwing InvalidOperationException.
        Assert.True(enumerator.MoveNext());
        Assert.Same(jsp1, enumerator.Current);
        Assert.False(enumerator.MoveNext());

        // A fresh call reflects the updated JSP list.
        Assert.Equal([jsp4, jsp3], renderer.GetSelectedJSPs().ToArray());
    }

    [Fact]
    public void AssetRenderer_PickingAndRecalculateAllMatrices_UseSnapshotsCorrectly()
    {
        var assetRenderer = new AssetRenderer();
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: 50f, isDrawingUI: false);

        var farClickable = new FakeClickableRenderAdapter { assetID = 1, HitDistance = 20f, isSelected = false };
        var nearSelected = new FakeClickableRenderAdapter { assetID = 2, HitDistance = 10f, isSelected = true };
        var beyondFarPlane = new FakeClickableRenderAdapter { assetID = 3, HitDistance = 60f, isSelected = false };
        var throwingAsset = new FakeRenderAdapter { assetID = 4, ThrowOnIntersection = true };
        var jsp = CreateFakeJsp(5);

        assetRenderer.AddRenderAdapter(farClickable, farClickable);
        assetRenderer.AddRenderAdapter(nearSelected, nearSelected);
        assetRenderer.AddRenderAdapter(beyondFarPlane, beyondFarPlane);
        assetRenderer.AddRenderAdapter(throwingAsset, throwingAsset);
        assetRenderer.AddToRenderableAssets(jsp);

        var ray = new Ray(Vector3.Zero, new Vector3(0f, 0f, 2f)); // non-unit direction to verify normalization

        // GetRayIntersectionPosition picks closest non-skipped asset and ignores exceptions.
        Vector3 hitPos = assetRenderer.GetRayIntersectionPosition(sharpRenderer, ray);
        Assert.Equal(new Vector3(0f, 0f, 10f), hitPos);

        // Skipping assetID 2 falls back to next closest hit (20f).
        Vector3 skippedHitPos = assetRenderer.GetRayIntersectionPosition(sharpRenderer, ray, assetIdSkip: 2);
        Assert.Equal(new Vector3(0f, 0f, 20f), skippedHitPos);

        // GetClickedAsset respects selectionFilter and FarPlane cutoff.
        Assert.Same(nearSelected, assetRenderer.GetClickedAsset(sharpRenderer, ray, selectionFilter: null));
        Assert.Same(nearSelected, assetRenderer.GetClickedAsset(sharpRenderer, ray, selectionFilter: true));
        Assert.Same(farClickable, assetRenderer.GetClickedAsset(sharpRenderer, ray, selectionFilter: false));

        // RecalculateAllMatrices invokes CalculateTransformation on snapshot items unless paused.
        assetRenderer.PauseMatrixRecalculation = true;
        assetRenderer.RecalculateAllMatrices(sharpRenderer);
        Assert.Equal(0, farClickable.CalculateTransformationCalls);
        Assert.Equal(0, nearSelected.CalculateTransformationCalls);

        assetRenderer.PauseMatrixRecalculation = false;
        assetRenderer.RecalculateAllMatrices(sharpRenderer);
        Assert.Equal(1, farClickable.CalculateTransformationCalls);
        Assert.Equal(1, nearSelected.CalculateTransformationCalls);
        Assert.Equal(1, throwingAsset.CalculateTransformationCalls);
    }

    [Fact]
    public void TextureManager_BatchedRemoveTexture_DefersSingleMeshReapplyUntilFinalEndTextureUpdates()
    {
        using var whiteDefault = new FakeShaderResourceView(900);
        using var diffuseTex = new FakeShaderResourceView(901);
        using var lightmapTex = new FakeShaderResourceView(902);
        using var dualTex = new FakeShaderResourceView(903);
        using var jspDualTex = new FakeShaderResourceView(904);
        using var sharedTex = new FakeShaderResourceView(905);

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };
        var sessionA = new FakeArchiveSession();
        var sessionB = new FakeArchiveSession();
        sessionB.RegisterAssetId(0x55555555u);

        var manager = new TextureManager(renderContext, () => [sessionA, sessionB]);

        var dualEffect = new MaterialEffectDualTextures();
        dualEffect.Texture.DiffuseTextureName = "batch_dual";
        var jspDualEffect = new MaterialEffectDualTextures();
        jspDualEffect.Texture.DiffuseTextureName = "batch_jsp_dual";

        var subset = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "batch_diffuse")
        {
            LightmapName = "batch_lm",
            DualTextureEffect = dualEffect,
            JspDualTextureEffect = jspDualEffect
        };
        var mesh = CreateMeshWithSubSet(subset);

        renderContext.TrackedMeshes.Add(mesh);
        try
        {
            manager.ReplaceTexture("batch_diffuse", diffuseTex);
            manager.ReplaceTexture("batch_lm", lightmapTex);
            manager.ReplaceTexture("batch_dual", dualTex);
            manager.ReplaceTexture("batch_jsp_dual", jspDualTex);
            manager.ReplaceTexture("shared_tex", sharedTex);

            Assert.Same(diffuseTex, subset.DiffuseMap);
            Assert.Same(lightmapTex, subset.Lightmap);
            Assert.Same(dualTex, subset.DualTextureMap);
            Assert.Same(jspDualTex, subset.JspDualTextureMap);

            int reapplyBefore = manager.ReapplyTexturesCallCount;

            // Nested BeginTextureUpdates defers mesh scan and disposal until the outermost EndTextureUpdates.
            manager.BeginTextureUpdates();
            manager.BeginTextureUpdates();

            manager.RemoveTexture("batch_diffuse", sender: null, assetID: 1u);
            manager.RemoveTexture("batch_lm", sender: null, assetID: 2u);
            manager.RemoveTexture("batch_dual", sender: null, assetID: 3u);
            manager.RemoveTexture("batch_jsp_dual", sender: null, assetID: 4u);
            manager.RemoveTexture("shared_tex", sender: null, assetID: 0x55555555u);

            Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
            Assert.False(diffuseTex.IsDisposed);
            Assert.False(lightmapTex.IsDisposed);
            Assert.False(dualTex.IsDisposed);
            Assert.False(jspDualTex.IsDisposed);
            Assert.Same(diffuseTex, subset.DiffuseMap);

            // Inner EndTextureUpdates does not trigger reapplication yet.
            manager.EndTextureUpdates();
            Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
            Assert.False(diffuseTex.IsDisposed);

            // Outermost EndTextureUpdates runs exactly one ReapplyTextures pass and disposes retired views.
            manager.EndTextureUpdates();
            Assert.Equal(reapplyBefore + 1, manager.ReapplyTexturesCallCount);

            Assert.Same(whiteDefault, subset.DiffuseMap);
            Assert.Same(whiteDefault, subset.Lightmap);
            Assert.Null(subset.DualTextureMap);
            Assert.Null(subset.JspDualTextureMap);

            Assert.True(diffuseTex.IsDisposed);
            Assert.True(lightmapTex.IsDisposed);
            Assert.True(dualTex.IsDisposed);
            Assert.True(jspDualTex.IsDisposed);

            // Shared texture and WhiteDefault must never be disposed.
            Assert.False(sharedTex.IsDisposed);
            Assert.True(manager.TryGetTexture("shared_tex", out var resolvedShared));
            Assert.Same(sharedTex, resolvedShared);
            Assert.False(whiteDefault.IsDisposed);
        }
        finally
        {
            renderContext.TrackedMeshes.Remove(mesh);
        }
    }

    [Fact]
    public void TextureManager_SingleRemoveTextureOutsideBatch_AppliesAndDisposesImmediately()
    {
        using var whiteDefault = new FakeShaderResourceView(910);
        using var singleTex = new FakeShaderResourceView(911);

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var subset = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "single_tex");
        var mesh = CreateMeshWithSubSet(subset);

        renderContext.TrackedMeshes.Add(mesh);
        try
        {
            manager.ReplaceTexture("single_tex", singleTex);
            Assert.Same(singleTex, subset.DiffuseMap);

            int reapplyBefore = manager.ReapplyTexturesCallCount;
            manager.RemoveTexture("single_tex", sender: null, assetID: 123u);

            Assert.Equal(reapplyBefore + 1, manager.ReapplyTexturesCallCount);
            Assert.Same(whiteDefault, subset.DiffuseMap);
            Assert.True(singleTex.IsDisposed);
            Assert.False(whiteDefault.IsDisposed);
        }
        finally
        {
            renderContext.TrackedMeshes.Remove(mesh);
        }
    }

    [Fact]
    public void TextureManager_BatchedMixedReplaceAndRemove_ResolvesFinalStateAndProtectsStillActiveViews()
    {
        using var whiteDefault = new FakeShaderResourceView(920);
        using var sharedView = new FakeShaderResourceView(921);
        using var removedOnlyView = new FakeShaderResourceView(922);
        using var replacementView = new FakeShaderResourceView(923);

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var subset = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "tex_b");
        var mesh = CreateMeshWithSubSet(subset);

        renderContext.TrackedMeshes.Add(mesh);
        try
        {
            // Register sharedView under two names so removing one must not dispose it.
            manager.ReplaceTexture("tex_shared_1", sharedView);
            manager.ReplaceTexture("tex_shared_2", sharedView);
            manager.ReplaceTexture("tex_removed", removedOnlyView);

            int reapplyBefore = manager.ReapplyTexturesCallCount;
            manager.BeginTextureUpdates();
            manager.RemoveTexture("tex_shared_1", sender: null, assetID: 1u);
            manager.RemoveTexture("tex_removed", sender: null, assetID: 2u);
            manager.ReplaceTexture("tex_b", replacementView);
            manager.EndTextureUpdates();

            Assert.Equal(reapplyBefore + 1, manager.ReapplyTexturesCallCount);
            Assert.Same(replacementView, subset.DiffuseMap);
            Assert.True(removedOnlyView.IsDisposed);
            Assert.False(sharedView.IsDisposed);
            Assert.False(replacementView.IsDisposed);
            Assert.False(whiteDefault.IsDisposed);
        }
        finally
        {
            renderContext.TrackedMeshes.Remove(mesh);
        }
    }

    private sealed class CountingStubModelAdapter(uint id, bool specialBlendMode, RenderWareModelFile modelFile = null) : IModelResourceAdapter
    {
        public uint AssetID { get; } = id;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix => Matrix.Identity;
        public bool IsSpecialBlendMode { get; set; } = specialBlendMode;
        public RenderWareModelFile ModelFile { get; set; } = modelFile;

        public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => ModelFile;
        public bool SpecialBlendMode(SharpRenderer renderer) => IsSpecialBlendMode;
        public void ApplyScale(Vector3 factor) { }
    }

    [Fact]
    public void ModlModelResourceAdapter_CachesGpuModelLookupAndInvalidatesOnVersionChange()
    {
        var gpuResources = new GpuResourceRegistry();
        var assetRenderer = new AssetRenderer(gpuResources: gpuResources) { PauseMatrixRecalculation = true };

        var modl = (AssetMODL)RuntimeHelpers.GetUninitializedObject(typeof(AssetMODL));
        modl.assetID = 0x7101u;
        modl.assetName = "CACHED_MODL";

        var adapter = new ModlModelResourceAdapter(modl, gpuResources);

        var model1 = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        var model2 = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        gpuResources.SetModel(modl.assetID, model1);

        int lookups0 = gpuResources.ModelLookupCount;
        Assert.Same(model1, adapter.GetRenderWareModelFile(assetRenderer));
        Assert.Equal(lookups0 + 1, gpuResources.ModelLookupCount);

        // Subsequent calls reuse cached reference with zero GpuResourceRegistry locks.
        for (int i = 0; i < 5; i++)
            Assert.Same(model1, adapter.GetRenderWareModelFile(assetRenderer));
        Assert.Equal(lookups0 + 1, gpuResources.ModelLookupCount);

        // Replacing the model bumps ModelVersion and invalidates the cache.
        gpuResources.SetModel(modl.assetID, model2);
        Assert.Same(model2, adapter.GetRenderWareModelFile(assetRenderer));
        Assert.Equal(lookups0 + 2, gpuResources.ModelLookupCount);

        for (int i = 0; i < 5; i++)
            Assert.Same(model2, adapter.GetRenderWareModelFile(assetRenderer));
        Assert.Equal(lookups0 + 2, gpuResources.ModelLookupCount);

        // Releasing the model bumps ModelVersion and returns null without further lookups.
        gpuResources.ReleaseModel(modl.assetID);
        Assert.Null(adapter.GetRenderWareModelFile(assetRenderer));
        Assert.Equal(lookups0 + 3, gpuResources.ModelLookupCount);

        for (int i = 0; i < 5; i++)
            Assert.Null(adapter.GetRenderWareModelFile(assetRenderer));
        Assert.Equal(lookups0 + 3, gpuResources.ModelLookupCount);
    }

    [Fact]
    public void MinfModelResourceAdapter_CachesModelAdapterLookupsAndInvalidatesOnAddRemove()
    {
        const uint refModelId = 0x7201u;
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        sharpRenderer.Assets = assetRenderer;

        var minfAdapter = SyntheticTableAssetFixtures.CreateMinfAdapter("CACHE_MINF", id: 0x7202u, referencedModelIds: [refModelId]);

        // 1. Negative lookup cached across repeated SpecialBlendMode / GetRenderWareModelFile calls.
        int lookups0 = assetRenderer.ModelAdapterLookupCount;
        for (int i = 0; i < 5; i++)
        {
            Assert.False(minfAdapter.SpecialBlendMode(sharpRenderer));
            Assert.Null(minfAdapter.GetRenderWareModelFile(assetRenderer));
        }
        Assert.Equal(lookups0 + 1, assetRenderer.ModelAdapterLookupCount);

        // 2. Adding referenced model adapter invalidates cache and resolves once.
        var rwModel = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        var opaqueStub = new CountingStubModelAdapter(refModelId, specialBlendMode: false, rwModel);
        assetRenderer.AddModelAdapter(opaqueStub);

        for (int i = 0; i < 5; i++)
        {
            Assert.False(minfAdapter.SpecialBlendMode(sharpRenderer));
            Assert.Same(rwModel, minfAdapter.GetRenderWareModelFile(assetRenderer));
        }
        Assert.Equal(lookups0 + 2, assetRenderer.ModelAdapterLookupCount);

        // 3. Replacing with a transparent model adapter invalidates cache.
        var transparentStub = new CountingStubModelAdapter(refModelId, specialBlendMode: true, rwModel);
        assetRenderer.AddModelAdapter(transparentStub);

        for (int i = 0; i < 5; i++)
            Assert.True(minfAdapter.SpecialBlendMode(sharpRenderer));
        Assert.Equal(lookups0 + 3, assetRenderer.ModelAdapterLookupCount);

        // 4. Removing model adapter invalidates cache and returns false / null.
        assetRenderer.RemoveModelAdapter(transparentStub);
        for (int i = 0; i < 5; i++)
        {
            Assert.False(minfAdapter.SpecialBlendMode(sharpRenderer));
            Assert.Null(minfAdapter.GetRenderWareModelFile(assetRenderer));
        }
        Assert.Equal(lookups0 + 4, assetRenderer.ModelAdapterLookupCount);
    }

    [Fact]
    public void AssetRenderer_RegisterSubscriptions_UnsubscribesPropertyChangedOnRemovalAndAvoidsDuplicateRuns()
    {
        var renderContext = new FakeRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UnixEpoch, "1970-01-01", false, false, false);
        var layer = archive.AddLayer(LayerType.Default);
        assetRenderer.RegisterSubscriptions(archive);

        // 1. Render-only asset (Camera): PropertyChanged recalculates transform once while active, zero after removal.
        var camHost = SceneAssetHostTestFixtures.CreateCameraHost("SUB_CAM", Vector3.Zero, id: 0x8101u);
        archive.AddNewAssetHost(camHost, layer);
        Assert.Single(renderContext.CalculatedTransformAdapters);
        Assert.True(assetRenderer.TryGetRenderAdapter(camHost.AssetID, out _));

        camHost.NotifyAssetChanged(false);
        Assert.Equal(2, renderContext.CalculatedTransformAdapters.Count);

        archive.RemoveAsset(camHost.AssetID);
        Assert.False(assetRenderer.TryGetRenderAdapter(camHost.AssetID, out _));

        // Firing PropertyChanged on the removed asset must be completely silent (no transform run, no zombie re-add).
        camHost.NotifyAssetChanged(false);
        Assert.Equal(2, renderContext.CalculatedTransformAdapters.Count);
        Assert.False(assetRenderer.TryGetRenderAdapter(camHost.AssetID, out _));

        // 2. Setupable render asset (EvilHop WireframeAsset): PropertyChanged must not run duplicate CalculateTransformation calls,
        //    and after removal must neither run Setup nor zombie re-register the adapter.
        var wire = new EvilHop.Assets.WireframeAsset
        {
            Id = new EvilHop.Common.AssetId(0x8102u),
            Name = "SUB_WIRE"
        };
        var wireHost = AssetHost.FromEvilHop(wire, archive.Game, archive.Platform);

        renderContext.CalculatedTransformAdapters.Clear();
        int setupBefore = renderContext.SetupActionCallCount;

        archive.AddNewAssetHost(wireHost, layer);
        Assert.Equal(setupBefore + 1, renderContext.SetupActionCallCount);
        Assert.Single(renderContext.CalculatedTransformAdapters);
        Assert.True(assetRenderer.TryGetRenderAdapter(wireHost.AssetID, out _));

        // Single PropertyChanged should run Setup once and CalculateTransformation once (not twice).
        wireHost.NotifyAssetChanged(true);
        Assert.Equal(setupBefore + 2, renderContext.SetupActionCallCount);
        Assert.Equal(2, renderContext.CalculatedTransformAdapters.Count);

        archive.RemoveAsset(wireHost.AssetID);
        Assert.False(assetRenderer.TryGetRenderAdapter(wireHost.AssetID, out _));

        // Firing PropertyChanged after removal must NOT re-add the removed asset or invoke Setup/CalculateTransformation.
        wireHost.NotifyAssetChanged(true);
        Assert.Equal(setupBefore + 2, renderContext.SetupActionCallCount);
        Assert.Equal(2, renderContext.CalculatedTransformAdapters.Count);
        Assert.False(assetRenderer.TryGetRenderAdapter(wireHost.AssetID, out _));
    }

    [Fact]
    public void TextureReplacementBatch_Resolve_ResolvesByTextureNameAndIsolatesSharedHandles()
    {
        var batch = new TextureReplacementBatch<object>();
        var sharedTex = new object();
        var texA = new object();
        var texB = new object();
        var texC = new object();
        var untouched = new object();

        // Last-write-wins for the same name; unrelated names sharing the same handle stay untouched.
        batch.Record("shared_a", texA);
        batch.Record("shared_a", texB);
        Assert.True(batch.ContainsPendingName("shared_a"));
        Assert.False(batch.ContainsPendingName("shared_b"));
        Assert.Same(texB, batch.Resolve("shared_a", sharedTex));
        Assert.Same(sharedTex, batch.Resolve("shared_b", sharedTex));
        Assert.Same(untouched, batch.Resolve(null, untouched));

        // Swapping handles between two names resolves directly by name with no cycle ambiguity.
        batch.Clear();
        batch.Record("tex_a", texB);
        batch.Record("tex_b", texA);
        Assert.Same(texB, batch.Resolve("tex_a", texA));
        Assert.Same(texA, batch.Resolve("tex_b", texB));

        // Null replacement is recorded and resolves to null for that name only.
        batch.Record("tex_c", null);
        Assert.True(batch.TryResolve("tex_c", out object resolvedNull));
        Assert.Null(resolvedNull);
        Assert.Null(batch.Resolve("tex_c", texC));
    }

    [Fact]
    public void TextureManager_BatchedCyclicReplacements_TerminateAndResolveAuthoritativeTextures()
    {
        using var whiteDefault = new FakeShaderResourceView(950);
        using var texA = new FakeShaderResourceView(951);
        using var texB = new FakeShaderResourceView(952);

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var subsetA = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "tex_a");
        var subsetB = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "tex_b");
        var meshA = CreateMeshWithSubSet(subsetA);
        var meshB = CreateMeshWithSubSet(subsetB);
        renderContext.TrackedMeshes.Add(meshA);
        renderContext.TrackedMeshes.Add(meshB);

        try
        {
            manager.ReplaceTexture("tex_a", texA);
            manager.ReplaceTexture("tex_b", texB);
            Assert.Same(texA, subsetA.DiffuseMap);
            Assert.Same(texB, subsetB.DiffuseMap);

            // Swap A <-> B inside a single batch creates a pendingReplacements cycle (texA -> texB -> texA).
            manager.BeginTextureUpdates();
            manager.ReplaceTexture("tex_a", texB);
            manager.ReplaceTexture("tex_b", texA);
            manager.EndTextureUpdates();

            Assert.Same(texB, subsetA.DiffuseMap);
            Assert.Same(texA, subsetB.DiffuseMap);
            Assert.False(texA.IsDisposed);
            Assert.False(texB.IsDisposed);
        }
        finally
        {
            renderContext.TrackedMeshes.Remove(meshA);
            renderContext.TrackedMeshes.Remove(meshB);
        }
    }

    [Fact]
    public void TextureManager_NonIndexedFallback_SharedSrvReplaceAndDispose_IsolatesSiblingAcrossAllFourSlots()
    {
        using var whiteDefault = new FakeShaderResourceView(953);
        using var sharedSrv = new FakeShaderResourceView(954);
        using var replacementDiff = new FakeShaderResourceView(955);
        using var replacementLm = new FakeShaderResourceView(956);
        using var replacementDual = new FakeShaderResourceView(957);
        using var replacementJspDual = new FakeShaderResourceView(958);

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var dualA = new MaterialEffectDualTextures();
        dualA.Texture.DiffuseTextureName = "fb_dual_a";
        var dualB = new MaterialEffectDualTextures();
        dualB.Texture.DiffuseTextureName = "fb_dual_b";
        var jspDualA = new MaterialEffectDualTextures();
        jspDualA.Texture.DiffuseTextureName = "fb_jsp_dual_a";
        var jspDualB = new MaterialEffectDualTextures();
        jspDualB.Texture.DiffuseTextureName = "fb_jsp_dual_b";

        var subA = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "fb_diff_a")
        {
            LightmapName = "fb_lm_a",
            DualTextureEffect = dualA,
            JspDualTextureEffect = jspDualA
        };
        var subB = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "fb_diff_b")
        {
            LightmapName = "fb_lm_b",
            DualTextureEffect = dualB,
            JspDualTextureEffect = jspDualB
        };

        var mesh = CreateMeshWithSubSets([subA, subB]);
        renderContext.TrackedMeshes.Add(mesh);
        try
        {
            manager.ReplaceTexture("fb_diff_a", sharedSrv);
            manager.ReplaceTexture("fb_diff_b", sharedSrv);
            manager.ReplaceTexture("fb_lm_a", sharedSrv);
            manager.ReplaceTexture("fb_lm_b", sharedSrv);
            manager.ReplaceTexture("fb_dual_a", sharedSrv);
            manager.ReplaceTexture("fb_dual_b", sharedSrv);
            manager.ReplaceTexture("fb_jsp_dual_a", sharedSrv);
            manager.ReplaceTexture("fb_jsp_dual_b", sharedSrv);

            manager.ReplaceTexture("fb_diff_a", replacementDiff);
            manager.ReplaceTexture("fb_lm_a", replacementLm);
            manager.ReplaceTexture("fb_dual_a", replacementDual);
            manager.ReplaceTexture("fb_jsp_dual_a", replacementJspDual);

            Assert.Same(replacementDiff, subA.DiffuseMap);
            Assert.Same(replacementLm, subA.Lightmap);
            Assert.Same(replacementDual, subA.DualTextureMap);
            Assert.Same(replacementJspDual, subA.JspDualTextureMap);

            Assert.Same(sharedSrv, subB.DiffuseMap);
            Assert.Same(sharedSrv, subB.Lightmap);
            Assert.Same(sharedSrv, subB.DualTextureMap);
            Assert.Same(sharedSrv, subB.JspDualTextureMap);
            Assert.False(sharedSrv.IsDisposed);

            manager.DisposeTexture("fb_diff_a");
            manager.DisposeTexture("fb_lm_a");
            manager.DisposeTexture("fb_dual_a");
            manager.DisposeTexture("fb_jsp_dual_a");

            Assert.Same(whiteDefault, subA.DiffuseMap);
            Assert.Same(whiteDefault, subA.Lightmap);
            Assert.Null(subA.DualTextureMap);
            Assert.Null(subA.JspDualTextureMap);
            Assert.True(replacementDiff.IsDisposed);
            Assert.True(replacementLm.IsDisposed);
            Assert.True(replacementDual.IsDisposed);
            Assert.True(replacementJspDual.IsDisposed);

            Assert.Same(sharedSrv, subB.DiffuseMap);
            Assert.Same(sharedSrv, subB.Lightmap);
            Assert.Same(sharedSrv, subB.DualTextureMap);
            Assert.Same(sharedSrv, subB.JspDualTextureMap);
            Assert.False(sharedSrv.IsDisposed);
        }
        finally
        {
            renderContext.TrackedMeshes.Remove(mesh);
        }
    }

    [Fact]
    public void TextureManager_BatchedSharedSrvReplaceAndDispose_IsolatesSiblingAcrossAllFourSlots()
    {
        using var whiteDefault = new FakeShaderResourceView(962);
        using var sharedSrv = new FakeShaderResourceView(963);
        using var replacementDiff = new FakeShaderResourceView(964);
        using var replacementLm = new FakeShaderResourceView(965);
        using var replacementDual = new FakeShaderResourceView(966);
        using var replacementJspDual = new FakeShaderResourceView(967);

        var renderContext = new RegistryBackedRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var dualA = new MaterialEffectDualTextures();
        dualA.Texture.DiffuseTextureName = "b_dual_a";
        var dualB = new MaterialEffectDualTextures();
        dualB.Texture.DiffuseTextureName = "b_dual_b";
        var jspDualA = new MaterialEffectDualTextures();
        jspDualA.Texture.DiffuseTextureName = "b_jsp_dual_a";
        var jspDualB = new MaterialEffectDualTextures();
        jspDualB.Texture.DiffuseTextureName = "b_jsp_dual_b";

        var subA = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "b_diff_a")
        {
            LightmapName = "b_lm_a",
            DualTextureEffect = dualA,
            JspDualTextureEffect = jspDualA
        };
        var subB = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "b_diff_b")
        {
            LightmapName = "b_lm_b",
            DualTextureEffect = dualB,
            JspDualTextureEffect = jspDualB
        };

        renderContext.Registry.Track(CreateMeshWithSubSets([subA, subB]));

        manager.BeginTextureUpdates();
        manager.ReplaceTexture("b_diff_a", sharedSrv);
        manager.ReplaceTexture("b_diff_b", sharedSrv);
        manager.ReplaceTexture("b_lm_a", sharedSrv);
        manager.ReplaceTexture("b_lm_b", sharedSrv);
        manager.ReplaceTexture("b_dual_a", sharedSrv);
        manager.ReplaceTexture("b_dual_b", sharedSrv);
        manager.ReplaceTexture("b_jsp_dual_a", sharedSrv);
        manager.ReplaceTexture("b_jsp_dual_b", sharedSrv);
        manager.EndTextureUpdates();

        Assert.Same(sharedSrv, subA.DiffuseMap);
        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.Same(sharedSrv, subA.Lightmap);
        Assert.Same(sharedSrv, subB.Lightmap);
        Assert.Same(sharedSrv, subA.DualTextureMap);
        Assert.Same(sharedSrv, subB.DualTextureMap);
        Assert.Same(sharedSrv, subA.JspDualTextureMap);
        Assert.Same(sharedSrv, subB.JspDualTextureMap);

        // Batched replacement of *_a only must leave all *_b slots bound to sharedSrv.
        manager.BeginTextureUpdates();
        manager.ReplaceTexture("b_diff_a", replacementDiff);
        manager.ReplaceTexture("b_lm_a", replacementLm);
        manager.ReplaceTexture("b_dual_a", replacementDual);
        manager.ReplaceTexture("b_jsp_dual_a", replacementJspDual);
        manager.EndTextureUpdates();

        Assert.Same(replacementDiff, subA.DiffuseMap);
        Assert.Same(replacementLm, subA.Lightmap);
        Assert.Same(replacementDual, subA.DualTextureMap);
        Assert.Same(replacementJspDual, subA.JspDualTextureMap);

        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.Same(sharedSrv, subB.Lightmap);
        Assert.Same(sharedSrv, subB.DualTextureMap);
        Assert.Same(sharedSrv, subB.JspDualTextureMap);
        Assert.False(sharedSrv.IsDisposed);

        // Batched disposal of *_a disposes replacements while keeping *_b slots bound to live sharedSrv.
        manager.BeginTextureUpdates();
        manager.DisposeTexture("b_diff_a");
        manager.DisposeTexture("b_lm_a");
        manager.DisposeTexture("b_dual_a");
        manager.DisposeTexture("b_jsp_dual_a");
        manager.EndTextureUpdates();

        Assert.Same(whiteDefault, subA.DiffuseMap);
        Assert.Same(whiteDefault, subA.Lightmap);
        Assert.Null(subA.DualTextureMap);
        Assert.Null(subA.JspDualTextureMap);
        Assert.True(replacementDiff.IsDisposed);
        Assert.True(replacementLm.IsDisposed);
        Assert.True(replacementDual.IsDisposed);
        Assert.True(replacementJspDual.IsDisposed);

        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.Same(sharedSrv, subB.Lightmap);
        Assert.Same(sharedSrv, subB.DualTextureMap);
        Assert.Same(sharedSrv, subB.JspDualTextureMap);
        Assert.False(sharedSrv.IsDisposed);
    }

    [Fact]
    public void TextureManager_SetTextureForAnimation_HandlesNullNewMapNameWithoutThrowing()
    {
        using var whiteDefault = new FakeShaderResourceView(960);
        using var initialTex = new FakeShaderResourceView(961);

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var subset = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "anim_base");
        var mesh = CreateMeshWithSubSet(subset);
        renderContext.TrackedMeshes.Add(mesh);

        try
        {
            manager.ReplaceTexture("anim_base", initialTex);
            Assert.Same(initialTex, subset.DiffuseMap);

            // Passing null newMapName must not throw ArgumentNullException and must fall back to WhiteDefault.
            manager.SetTextureForAnimation("anim_base", null);
            Assert.Null(subset.AnimatedTextureName);
            Assert.Same(whiteDefault, subset.DiffuseMap);
        }
        finally
        {
            renderContext.TrackedMeshes.Remove(mesh);
        }
    }

    private sealed class FakeGpuOwningRenderAdapter(uint assetId, object targetAsset = null) : IAssetRenderAdapter, IAssetPickAdapter, IGpuResourceOwner, ISetupableAdapter
    {
        public uint AssetID { get; } = assetId;
        public object TargetAsset { get; } = targetAsset;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public bool IsUIAsset => false;
        public float UiSortZ => 0f;
        public Matrix World => Matrix.Identity;

        public int ReleaseCount { get; private set; }
        public Action OnReleaseGpuResources { get; set; }

        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
        public BoundingBox GetBoundingBox() => new(Vector3.Zero, Vector3.One);

        public void ReleaseGpuResources()
        {
            ReleaseCount++;
            OnReleaseGpuResources?.Invoke();
        }

        public void RebuildGpuResources(SharpRenderer renderer) { }
        public void Setup(SharpRenderer renderer) { }
    }

    private sealed class CallbackShaderResourceView : ShaderResourceView
    {
        private readonly Action onDispose;

        public CallbackShaderResourceView(int id, Action onDispose) : base(new IntPtr(id))
        {
            this.onDispose = onDispose;
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            onDispose?.Invoke();
            NativePointer = IntPtr.Zero;
        }
    }

    [Fact]
    public void AssetRenderer_RemoveRenderAdapter_ReleasesGpuResourceOwnerAdapterOutsideLocks()
    {
        using var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var target = new object();
        const uint assetId = 0x9001u;
        var adapter = new FakeGpuOwningRenderAdapter(assetId, target);
        var probeAdapter = new FakeGpuOwningRenderAdapter(0x9002u);

        Assert.Null(typeof(AssetRenderer).GetField("renderableAssets", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetRenderer).GetField("renderableAssetsDirty", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetRenderer).GetField("renderAdapters", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetRenderer).GetField("pickAdapters", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetRenderer).GetField("modelIndex", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetRenderer).GetField("renderAdaptersSnapshot", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetRenderer).GetField("pickAdaptersSnapshot", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetRenderer).GetField("renderAdapterLookupCount", BindingFlags.Instance | BindingFlags.NonPublic));

        bool crossThreadProbeCompleted = false;
        Exception probeException = null;
        adapter.OnReleaseGpuResources = () =>
        {
            var probeThread = new Thread(() =>
            {
                try
                {
                    renderer.AddRenderAdapter(probeAdapter, probeAdapter);
                    Assert.True(renderer.TryGetRenderAdapter(probeAdapter.AssetID, out var foundRender));
                    Assert.Same(probeAdapter, foundRender);
                    Assert.True(renderer.TryGetPickAdapter(probeAdapter.AssetID, out var foundPick));
                    Assert.Same(probeAdapter, foundPick);
                    Assert.Contains(probeAdapter, renderer.GetRenderAdaptersSnapshot());
                    Assert.Contains(probeAdapter, renderer.GetPickAdaptersSnapshot());
                    renderer.RemoveRenderAdapter(probeAdapter);
                    Assert.False(renderer.TryGetRenderAdapter(probeAdapter.AssetID, out _));
                    Assert.False(renderer.TryGetPickAdapter(probeAdapter.AssetID, out _));
                }
                catch (Exception ex)
                {
                    probeException = ex;
                }
            })
            {
                IsBackground = true
            };

            probeThread.Start();
            crossThreadProbeCompleted = probeThread.Join(TimeSpan.FromSeconds(30));
        };

        renderer.AddRenderAdapter(adapter, adapter);
        Assert.True(renderer.TryGetRenderAdapter(assetId, out var registered));
        Assert.Same(adapter, registered);

        renderer.RemoveRenderAdapter(adapter);

        Assert.Equal(1, adapter.ReleaseCount);
        Assert.True(crossThreadProbeCompleted);
        Assert.Null(probeException);
        Assert.False(renderer.TryGetRenderAdapter(assetId, out _));
        Assert.Empty(renderer.GetRenderAdaptersSnapshot());
        Assert.Empty(renderer.GetPickAdaptersSnapshot());
    }

    [Fact]
    public void AssetRenderer_ReplacingAssetById_EvictsPreviousRenderableFromDerivedSnapshots()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        const uint assetId = 0x9101u;

        // 1. Replace via AddRenderAdapter
        var first = new FakeRenderAdapter { assetID = assetId };
        var second = new FakeRenderAdapter { assetID = assetId };

        renderer.AddRenderAdapter(first);
        Assert.Same(first, Assert.Single(renderer.GetRenderAdaptersSnapshot()));

        renderer.AddRenderAdapter(second);
        Assert.Same(second, Assert.Single(renderer.GetRenderAdaptersSnapshot()));

        // 2. Replace GPU-owning adapters via AddRenderAdapter
        var adapter3 = new FakeGpuOwningRenderAdapter(assetId, new object());
        renderer.AddRenderAdapter(adapter3);
        Assert.Same(adapter3, Assert.Single(renderer.GetRenderAdaptersSnapshot()));

        var adapter4 = new FakeGpuOwningRenderAdapter(assetId, new object());
        renderer.AddRenderAdapter(adapter4);
        Assert.Equal(1, adapter3.ReleaseCount);
        Assert.Same(adapter4, Assert.Single(renderer.GetRenderAdaptersSnapshot()));

        // 3. Replace with an adapter carrying an arbitrary TargetAsset
        var replacementAdapter = new FakeGpuOwningRenderAdapter(assetId, targetAsset: new object());
        renderer.AddRenderAdapter(replacementAdapter);
        Assert.Equal(1, adapter4.ReleaseCount);
        Assert.Same(replacementAdapter, Assert.Single(renderer.GetRenderAdaptersSnapshot()));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ReplacePickableViaAddRenderAdapterAndReturnWeakRef(AssetRenderer renderer, uint assetId)
    {
        var original = new FakeClickableRenderAdapter { assetID = assetId };
        renderer.AddRenderAdapter(original, original);
        // Populate canonical and pick snapshots before replacement.
        Assert.Same(original, Assert.Single(renderer.GetRenderAdaptersSnapshot()));
        Assert.Single(renderer.GetPickAdaptersSnapshot());

        var weakRef = new WeakReference(original);
        var replacement = new FakeClickableRenderAdapter { assetID = assetId };
        renderer.AddRenderAdapter(replacement, replacement);
        return weakRef;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ReplaceViaAddRenderAdapterAndReturnWeakRef(AssetRenderer renderer, uint assetId)
    {
        var original = new object();
        var originalAdapter = new FakeGpuOwningRenderAdapter(assetId, original);
        renderer.AddRenderAdapter(originalAdapter);
        Assert.Contains(originalAdapter, renderer.GetRenderAdaptersSnapshot());

        var weakRef = new WeakReference(original);
        var replacement = new object();
        var replacementAdapter = new FakeGpuOwningRenderAdapter(assetId, replacement);
        renderer.AddRenderAdapter(replacementAdapter);
        return weakRef;
    }

    [Fact]
    public void AssetRenderer_ReplacingAssetById_MakesReplacedRenderableEligibleForGarbageCollection()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };

        WeakReference weakFromPickable = ReplacePickableViaAddRenderAdapterAndReturnWeakRef(renderer, 0x9201u);
        WeakReference weakFromAdapter = ReplaceViaAddRenderAdapterAndReturnWeakRef(renderer, 0x9202u);

        for (int i = 0; i < 5 && (weakFromPickable.IsAlive || weakFromAdapter.IsAlive); i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        }

        Assert.False(weakFromPickable.IsAlive);
        Assert.False(weakFromAdapter.IsAlive);

        var remaining = renderer.GetRenderAdaptersSnapshot();
        Assert.Equal(2, remaining.Length);
        Assert.Contains(remaining, a => a.AssetID == 0x9201u);
        Assert.Contains(remaining, a => a.AssetID == 0x9202u);
        GC.KeepAlive(renderer);
    }

    [Fact]
    public void AssetRenderer_JspSnapshotsAndSceneExport_PreserveAddFirstOrderAndUseCanonicalJspAdapters()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var jsp1 = new AssetJSP("jsp_first", AssetType.JSP, [1, 2, 3, 4]) { assetID = 0x9301u, isSelected = true };
        var jsp2 = new AssetJSP("jsp_second", AssetType.JSP, [5, 6, 7, 8]) { assetID = 0x9302u, isSelected = false };
        var jsp3 = new AssetJSP("jsp_third", AssetType.JSP, [9, 10, 11, 12]) { assetID = 0x9303u, isSelected = true };

        renderer.AddToRenderableAssets(jsp1);
        renderer.AddToRenderableAssets(jsp2);
        renderer.AddToRenderableAssets(jsp3);

        // Re-adding jsp1 moves it to the front: [jsp1, jsp3, jsp2].
        renderer.AddToRenderableAssets(jsp1);

        // SceneExportService reads canonical JSP adapters without rebuilding legacy RenderableJSPsSnapshot.
        Assert.Equal(0, renderer.RenderableJSPsSnapshotRebuilds);
        var selected = renderer.GetSelectedJSPs().ToArray();
        Assert.Equal([jsp1, jsp3], selected);

        SceneExportSnapshot exportSnapshot = renderer.CaptureSceneExportSnapshot();
        Assert.Equal(["jsp_first", "jsp_third", "jsp_second"], exportSnapshot.Items.Select(static i => i.AssetName).ToArray());
        Assert.Equal(0, renderer.RenderableJSPsSnapshotRebuilds);
        Assert.Equal(1, renderer.JspRenderAdaptersSnapshotRebuilds);

        // Derived legacy JSP snapshots match canonical adapter order and reuse the canonical snapshot.
        var adapterJsps = renderer.GetJspRenderAdaptersSnapshot().Select(static a => a.JspAsset).ToArray();
        Assert.Equal([jsp1, jsp3, jsp2], adapterJsps);
        Assert.Equal(adapterJsps, renderer.GetRenderableJSPsSnapshot().ToArray());
        Assert.Equal(adapterJsps, renderer.GetRenderableJSPs());
        Assert.Equal(1, renderer.JspRenderAdaptersSnapshotRebuilds);
        Assert.Equal(1, renderer.RenderableJSPsSnapshotRebuilds);
    }

    [Fact]
    public void AssetRenderer_SetupAssetRollback_ReleasesGpuResourceOwnerAdapter()
    {
        var renderContext = new FakeRenderContext
        {
            OnSetupAction = _ => throw new InvalidOperationException("Simulated setup failure")
        };
        var renderer = new AssetRenderer(renderContext) { PauseMatrixRecalculation = true };
        const uint assetId = 0x9002u;
        var targetAsset = new FakeTargetAsset(assetId);
        var adapter = new FakeGpuOwningRenderAdapter(assetId, targetAsset);

        renderer.AddRenderAdapter(adapter);
        Assert.True(renderer.TryGetRenderAdapter(assetId, out _));

        renderer.SetupAssetById(targetAsset);

        Assert.Equal(1, adapter.ReleaseCount);
        Assert.False(renderer.TryGetRenderAdapter(assetId, out _));
    }

    [Fact]
    public void TextureManager_DisposeTexture_UnbatchedRebindsSubsetsBeforeDisposal_AndGuardsNullOrMissing()
    {
        using var whiteDefault = new FakeShaderResourceView(970);
        using var lightmapTex = new FakeShaderResourceView(972);
        using var dualTex = new FakeShaderResourceView(973);
        using var jspDualTex = new FakeShaderResourceView(974);

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var dualEffect = new MaterialEffectDualTextures();
        dualEffect.Texture.DiffuseTextureName = "direct_dual";
        var jspDualEffect = new MaterialEffectDualTextures();
        jspDualEffect.Texture.DiffuseTextureName = "direct_jsp_dual";

        var subset = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "direct_diffuse")
        {
            LightmapName = "direct_lm",
            DualTextureEffect = dualEffect,
            JspDualTextureEffect = jspDualEffect
        };
        var mesh = CreateMeshWithSubSet(subset);

        bool subsetAlreadyReboundBeforeDispose = false;
        using var diffuseTex = new CallbackShaderResourceView(971, () =>
        {
            subsetAlreadyReboundBeforeDispose = ReferenceEquals(subset.DiffuseMap, whiteDefault);
        });

        renderContext.TrackedMeshes.Add(mesh);
        try
        {
            // Null and missing names must be ignored without throwing or scanning meshes.
            int reapplyInitial = manager.ReapplyTexturesCallCount;
            manager.DisposeTexture(null);
            manager.DisposeTexture("does_not_exist");
            Assert.Equal(reapplyInitial, manager.ReapplyTexturesCallCount);

            manager.ReplaceTexture("direct_diffuse", diffuseTex);
            manager.ReplaceTexture("direct_lm", lightmapTex);
            manager.ReplaceTexture("direct_dual", dualTex);
            manager.ReplaceTexture("direct_jsp_dual", jspDualTex);

            Assert.Same(diffuseTex, subset.DiffuseMap);
            Assert.Same(lightmapTex, subset.Lightmap);
            Assert.Same(dualTex, subset.DualTextureMap);
            Assert.Same(jspDualTex, subset.JspDualTextureMap);

            int reapplyBefore = manager.ReapplyTexturesCallCount;
            manager.DisposeTexture("direct_diffuse");
            Assert.Equal(reapplyBefore + 1, manager.ReapplyTexturesCallCount);
            Assert.True(subsetAlreadyReboundBeforeDispose);
            Assert.Same(whiteDefault, subset.DiffuseMap);
            Assert.True(diffuseTex.IsDisposed);

            manager.DisposeTexture("direct_lm");
            manager.DisposeTexture("direct_dual");
            manager.DisposeTexture("direct_jsp_dual");

            Assert.Equal(reapplyBefore + 4, manager.ReapplyTexturesCallCount);
            Assert.Same(whiteDefault, subset.Lightmap);
            Assert.Null(subset.DualTextureMap);
            Assert.Null(subset.JspDualTextureMap);
            Assert.True(lightmapTex.IsDisposed);
            Assert.True(dualTex.IsDisposed);
            Assert.True(jspDualTex.IsDisposed);
            Assert.False(whiteDefault.IsDisposed);
        }
        finally
        {
            renderContext.TrackedMeshes.Remove(mesh);
        }
    }

    [Fact]
    public void TextureManager_DisposeTexture_BatchedDefersRebindAndDisposalUntilEndTextureUpdates()
    {
        using var whiteDefault = new FakeShaderResourceView(980);
        using var diffuseTex = new FakeShaderResourceView(981);
        using var lightmapTex = new FakeShaderResourceView(982);

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var subset = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "batched_direct_diffuse")
        {
            LightmapName = "batched_direct_lm"
        };
        var mesh = CreateMeshWithSubSet(subset);

        renderContext.TrackedMeshes.Add(mesh);
        try
        {
            manager.ReplaceTexture("batched_direct_diffuse", diffuseTex);
            manager.ReplaceTexture("batched_direct_lm", lightmapTex);

            int reapplyBefore = manager.ReapplyTexturesCallCount;
            manager.BeginTextureUpdates();
            manager.BeginTextureUpdates();

            manager.DisposeTexture("batched_direct_diffuse");
            manager.DisposeTexture("batched_direct_lm");
            manager.DisposeTexture("missing_in_batch");
            manager.DisposeTexture(null);

            Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
            Assert.Same(diffuseTex, subset.DiffuseMap);
            Assert.Same(lightmapTex, subset.Lightmap);
            Assert.False(diffuseTex.IsDisposed);
            Assert.False(lightmapTex.IsDisposed);

            manager.EndTextureUpdates();
            Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
            Assert.False(diffuseTex.IsDisposed);

            manager.EndTextureUpdates();
            Assert.Equal(reapplyBefore + 1, manager.ReapplyTexturesCallCount);
            Assert.Same(whiteDefault, subset.DiffuseMap);
            Assert.Same(whiteDefault, subset.Lightmap);
            Assert.True(diffuseTex.IsDisposed);
            Assert.True(lightmapTex.IsDisposed);
            Assert.False(whiteDefault.IsDisposed);
        }
        finally
        {
            renderContext.TrackedMeshes.Remove(mesh);
        }
    }

    [Fact]
    public void TextureManager_RemoveTexture_RunsSingleReapplyPass_AndSkipsSharedOrMissingTextures()
    {
        using var whiteDefault = new FakeShaderResourceView(990);
        using var removedTex = new FakeShaderResourceView(991);
        using var sharedTex = new FakeShaderResourceView(992);

        var renderContext = new FakeRenderContext { WhiteDefault = whiteDefault };
        var otherSession = new FakeArchiveSession();
        otherSession.RegisterAssetId(0x44444444u);

        var manager = new TextureManager(renderContext, () => [otherSession]);

        var subset = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "single_remove_tex");
        var mesh = CreateMeshWithSubSet(subset);

        renderContext.TrackedMeshes.Add(mesh);
        try
        {
            manager.ReplaceTexture("single_remove_tex", removedTex);
            manager.ReplaceTexture("shared_remove_tex", sharedTex);

            int reapplyBefore = manager.ReapplyTexturesCallCount;

            // Shared texture owned by another session is skipped without running ReapplyTextures.
            manager.RemoveTexture("shared_remove_tex", sender: null, assetID: 0x44444444u);
            Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
            Assert.False(sharedTex.IsDisposed);

            // Missing texture is skipped without running ReapplyTextures.
            manager.RemoveTexture("missing_remove_tex", sender: null, assetID: 0x11111111u);
            Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);

            // Unbatched RemoveTexture runs exactly one ReapplyTextures pass.
            manager.RemoveTexture("single_remove_tex", sender: null, assetID: 0x22222222u);
            Assert.Equal(reapplyBefore + 1, manager.ReapplyTexturesCallCount);
            Assert.Same(whiteDefault, subset.DiffuseMap);
            Assert.True(removedTex.IsDisposed);
        }
        finally
        {
            renderContext.TrackedMeshes.Remove(mesh);
        }
    }

    private sealed class RegistryBackedRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public ModelMeshRegistry Registry { get; } = new();
        public ISet<SharpMesh> TrackedMeshes => Registry;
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
        public void CalculateTransformation(IAssetRenderAdapter adapter) { }
        public void SetupAsset(Action<SharpRenderer> setupAction) { }
    }

    private static SharpMesh CreateMeshWithSubSets(List<SharpSubSet> subsets)
    {
        var mesh = (SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh));
        typeof(SharpMesh)
            .GetProperty(nameof(SharpMesh.SubSets), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(mesh, subsets);
        return mesh;
    }

    [Fact]
    public void TextureManager_BatchedDisposeTextureAndAnimation_WithModelMeshRegistry_CoalescesReapply()
    {
        const int meshCount = 200;
        const int subsetsPerMesh = 4;
        const int textureCount = 100;
        const int removeCount = 25;

        using var whiteDefault = new FakeShaderResourceView(10000);
        var renderContext = new RegistryBackedRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var textureNames = new string[textureCount];
        var textures = new FakeShaderResourceView[textureCount];
        manager.BeginTextureUpdates();
        for (int i = 0; i < textureCount; i++)
        {
            textureNames[i] = $"batch_tex_{i:D4}";
            textures[i] = new FakeShaderResourceView(20000 + i);
            manager.ReplaceTexture(textureNames[i], textures[i]);
        }
        manager.EndTextureUpdates();

        var allSubsets = new List<SharpSubSet>(meshCount * subsetsPerMesh);
        for (int m = 0; m < meshCount; m++)
        {
            var subsets = new List<SharpSubSet>(subsetsPerMesh);
            for (int s = 0; s < subsetsPerMesh; s++)
            {
                int ti = (m * subsetsPerMesh + s) % textureCount;
                var sub = new SharpSubSet(0, 3, textures[ti], Vector4.One, textureNames[ti]);
                subsets.Add(sub);
                allSubsets.Add(sub);
            }
            renderContext.Registry.Track(CreateMeshWithSubSets(subsets));
        }

        // Batched removal of textures dispatches through TextureSubsetIndex without a full ReapplyTextures pass and disposes all removed textures.
        int reapplyBefore = manager.ReapplyTexturesCallCount;
        manager.BeginTextureUpdates();
        for (int k = 0; k < removeCount; k++)
            manager.DisposeTexture(textureNames[k]);

        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
        for (int k = 0; k < removeCount; k++)
            Assert.False(textures[k].IsDisposed);

        manager.EndTextureUpdates();

        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
        for (int k = 0; k < removeCount; k++)
            Assert.True(textures[k].IsDisposed);
        for (int k = removeCount; k < textureCount; k++)
            Assert.False(textures[k].IsDisposed);

        foreach (SharpSubSet sub in allSubsets)
        {
            int idx = int.Parse(sub.DiffuseMapName.AsSpan("batch_tex_".Length));
            if (idx < removeCount)
                Assert.Same(whiteDefault, sub.DiffuseMap);
            else
                Assert.NotSame(whiteDefault, sub.DiffuseMap);
        }

        for (int k = removeCount; k < textureCount; k++)
            textures[k].Dispose();
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void TextureManager_SetTextureForAnimation_WithModelMeshRegistry_AvoidsSnapshotAllocations()
    {
        const int meshCount = 1000;
        const int subsetsPerMesh = 4;
        const int textureCount = 500;
        const int removeCount = 100;

        using var whiteDefault = new FakeShaderResourceView(10000);
        var renderContext = new RegistryBackedRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var textureNames = new string[textureCount];
        var textures = new FakeShaderResourceView[textureCount];
        manager.BeginTextureUpdates();
        for (int i = 0; i < textureCount; i++)
        {
            textureNames[i] = $"batch_tex_{i:D4}";
            textures[i] = new FakeShaderResourceView(20000 + i);
            manager.ReplaceTexture(textureNames[i], textures[i]);
        }
        manager.EndTextureUpdates();

        for (int m = 0; m < meshCount; m++)
        {
            var subsets = new List<SharpSubSet>(subsetsPerMesh);
            for (int s = 0; s < subsetsPerMesh; s++)
            {
                int ti = (m * subsetsPerMesh + s) % textureCount;
                subsets.Add(new SharpSubSet(0, 3, textures[ti], Vector4.One, textureNames[ti]));
            }
            renderContext.Registry.Track(CreateMeshWithSubSets(subsets));
        }

        // Warmup snapshot cache and JIT for SetTextureForAnimation before measuring allocations.
        manager.SetTextureForAnimation(textureNames[removeCount], textureNames[removeCount + 1]);
        manager.SetTextureForAnimation(textureNames[removeCount], textureNames[removeCount]);

        const int animOps = 50;
        long animBytesBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < animOps; i++)
            manager.SetTextureForAnimation(textureNames[removeCount + i], textureNames[removeCount + i + 1]);
        long animAllocated = GC.GetAllocatedBytesForCurrentThread() - animBytesBefore;

        // Without snapshot caching, 50 calls over 1,000 meshes allocate >400 KB; with caching, only ~1.6 KB.
        Assert.True(animAllocated < 8000, $"Expected cached mesh snapshot reuse during SetTextureForAnimation (<8,000 B), but allocated {animAllocated:N0} B.");

        for (int k = 0; k < textureCount; k++)
            textures[k].Dispose();
    }

    [Fact]
    public void TextureManager_BatchedDisposeTexture_MidBatchExceptionStillFlushesAndDoesNotLeakUpdateDepth()
    {
        using var whiteDefault = new FakeShaderResourceView(30000);
        using var tex1 = new FakeShaderResourceView(30001);
        using var tex2 = new FakeShaderResourceView(30002);

        var renderContext = new RegistryBackedRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(renderContext, () => []);

        var subset1 = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "err_tex_1");
        var subset2 = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "err_tex_2");
        renderContext.Registry.Track(CreateMeshWithSubSets([subset1, subset2]));

        manager.ReplaceTexture("err_tex_1", tex1);
        manager.ReplaceTexture("err_tex_2", tex2);

        int reapplyBefore = manager.ReapplyTexturesCallCount;

        // Simulate ArchiveEditor.RemoveAssets try/finally pattern when removal throws mid-batch.
        bool textureUpdatesBegun = false;
        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            try
            {
                manager.BeginTextureUpdates();
                textureUpdatesBegun = true;
                manager.DisposeTexture("err_tex_1");
                throw new InvalidOperationException("Simulated mid-batch removal failure");
            }
            finally
            {
                if (textureUpdatesBegun)
                    manager.EndTextureUpdates();
            }
        }));

        // The finally block must have flushed the pending removal through TextureSubsetIndex and restored updateDepth to 0.
        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
        Assert.Same(whiteDefault, subset1.DiffuseMap);
        Assert.True(tex1.IsDisposed);
        Assert.False(tex2.IsDisposed);

        // Verify updateDepth is back to 0: extra EndTextureUpdates throws and subsequent unbatched DisposeTexture runs immediately
        // via the indexed subset path (without invoking a full ReapplyTextures scan).
        Assert.Throws<InvalidOperationException>((Action)(() => manager.EndTextureUpdates()));
        manager.DisposeTexture("err_tex_2");
        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
        Assert.Same(whiteDefault, subset2.DiffuseMap);
        Assert.True(tex2.IsDisposed);
    }
}
