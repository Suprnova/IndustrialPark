using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class RendererAndGizmoBoundaryTests
{
    private sealed class FakeRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public AssetFOG Fog { get; set; }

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

        public void CalculateTransformation(IRenderableAsset asset)
        {
            CalculatedTransformAssets.Add(asset);
        }

        public void CalculateTransformation(IAssetRenderAdapter adapter)
        {
            CalculatedTransformAdapters.Add(adapter);
        }

        public void CalculateTransformation(Asset asset)
        {
            CalculatedAssets.Add(asset);
        }

        public void SetupAsset(ISetupableAsset asset)
        {
            SetupAssets.Add(asset);
        }
    }

    private sealed class FakeArchiveSession : IArchiveSession
    {
        private readonly HashSet<uint> assetIds = [];
        public List<Asset> SelectedAssetList { get; } = [];
        public int BeginTransactionCount { get; private set; }
        public int EndTransactionCount { get; private set; }
        public List<(IReadOnlyList<Asset> Assets, bool Hard)> Commits { get; } = [];
        public int CollectReferencedTransformCount { get; private set; }

        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath { get; set; } = "test.hip";
        public string LevelName { get; set; } = "TEST";
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public bool AutoLayers { get; set; }
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets => SelectedAssetList.Count > 0;
        public int SelectedLayerIndex { get; set; }
        public IEnumerable<Asset> Assets => SelectedAssetList;
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<Asset> SelectedAssets => SelectedAssetList;
        public IEnumerable<uint> SelectedAssetIDs => SelectedAssetList.Select(a => a.assetID);

        public Archive OwnedArchive { get; set; }

        public void RegisterAssetId(uint assetId) => assetIds.Add(assetId);

        public bool ContainsAsset(uint assetID) => assetIds.Contains(assetID);
        public bool ContainsAsset(Asset asset) => asset != null && assetIds.Contains(asset.assetID);
        public bool IsSameArchive(Archive other) => OwnedArchive != null && ReferenceEquals(OwnedArchive, other);

        public void BeginTransaction() => BeginTransactionCount++;
        public void EndTransaction() => EndTransactionCount++;
        public IDisposable BeginTransactionScope() => new DummyDisposable();

        public void CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard)
        {
            Commits.Add((assets.ToList(), hard));
        }

        public void CollectReferencedTransformAssets(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<IRenderableAsset> destination)
        {
            CollectReferencedTransformCount++;
        }

        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }

        private sealed class DummyDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }

    [Fact]
    public void GizmoManager_WithInjectedRenderContextAndArchiveSession_CommitsChangesWithoutProgramGlobals()
    {
        var renderContext = new FakeRenderContext();
        var session = new FakeArchiveSession();
        var trigger = new AssetTRIG("gizmo_boundary_trig", Vector3.Zero, AssetTemplate.Box_Trigger);
        session.SelectedAssetList.Add(trigger);
        session.RegisterAssetId(trigger.assetID);

        var gizmoManager = new GizmoManager(
            getSelectedAssets: () => session.SelectedAssets,
            grid: Vector3.One,
            renderContext: renderContext,
            getArchiveSessions: () => [session]);

        gizmoManager.CurrentGizmoMode = GizmoMode.Position;
        var gizmos = gizmoManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(gizmos);

        var xGizmo = gizmos[0];
        Assert.Equal(GizmoType.X, xGizmo.Type);
        gizmoManager.TrySelectGizmo(new Ray(xGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(gizmoManager.IsMovingGizmo);

        gizmoManager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: true);
        Assert.Equal(1f, (float)trigger.PositionX, 3);
        Assert.True(session.CollectReferencedTransformCount > 0);
        Assert.Contains(trigger, renderContext.CalculatedAssets);

        gizmoManager.FinishGizmoMovement();

        Assert.False(gizmoManager.IsMovingGizmo);
        Assert.Equal(1, session.BeginTransactionCount);
        Assert.Equal(1, session.EndTransactionCount);
        Assert.Single(session.Commits);
        Assert.Contains(trigger, session.Commits[0].Assets);
    }

    [Fact]
    public void PositionGizmo_WithInjectedRenderContext_UsesInjectedGeometryWithoutProgramRenderer()
    {
        bool previousUseCones = GizmoBase.UseCones;
        try
        {
            GizmoBase.UseCones = true;
            var renderContext = new FakeRenderContext();
            var gizmo = new PositionGizmo(GizmoType.Z, renderContext);
            gizmo.SetPosition(new Vector3(10f, 0f, 0f), 8f, Matrix.Identity);

            var tipRay = new Ray(new Vector3(10f, 0f, 10f), new Vector3(0f, 0f, -1f));
            float? tipHit = gizmo.IntersectsWith(tipRay);
            Assert.NotNull(tipHit);
            Assert.Equal(7.5f, tipHit.Value, 3);
        }
        finally
        {
            GizmoBase.UseCones = previousUseCones;
        }
    }

    [Fact]
    public void TextureManager_WithInjectedDependencies_TracksSelectionAndArchiveOwnershipWithoutProgramGlobals()
    {
        var renderContext = new FakeRenderContext();
        var sessionA = new FakeArchiveSession();
        var sessionB = new FakeArchiveSession();
        var manager = new TextureManager(renderContext, () => [sessionA, sessionB]);

        // Empty lookup returns false and falls back to renderContext.WhiteDefault (null here) without throwing.
        Assert.False(manager.TryGetTexture("missing_tex", out _));
        Assert.False(manager.TryGetTexture(0x12345678u, out _));
        Assert.Null(manager.GetTextureFromDictionary("missing_tex"));
        Assert.False(manager.IsSelected("missing_tex"));

        // Removing a texture still referenced by another session returns cleanly without throwing.
        sessionB.RegisterAssetId(0xAABBCCDDu);
        manager.RemoveTexture("shared_tex", sender: null, assetID: 0xAABBCCDDu);

        // AddTextureMipmaps without an attached SharpDevice throws a clear InvalidOperationException.
        Assert.Throws<InvalidOperationException>(() =>
            manager.AddTextureMipmaps("test_tex", default, 4, 4, [new byte[4 * 4 * 4]]));
    }

    [Fact]
    public void AssetRenderer_WithInjectedRenderContext_DelegatesTransformsAndFogWithoutProgramGlobals()
    {
        var renderContext = new FakeRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);

        var trigger = new AssetTRIG("renderer_boundary_trig", new Vector3(1f, 2f, 3f), AssetTemplate.Box_Trigger);
        assetRenderer.AddAssetToRenderable(trigger);

        Assert.Contains(renderContext.CalculatedTransformAdapters, a => ReferenceEquals(a.TargetAsset, trigger));
        Assert.Contains(assetRenderer.GetRenderAdaptersSnapshot(), a => ReferenceEquals(a.TargetAsset, trigger));

        assetRenderer.RemoveAssetFromRenderable(trigger);
        Assert.DoesNotContain(assetRenderer.GetRenderAdaptersSnapshot(), a => ReferenceEquals(a.TargetAsset, trigger));

        var fog = new AssetFOG("boundary_fog");
        assetRenderer.AddToRenderableFOGs(fog);
        Assert.Same(fog, renderContext.Fog);

        assetRenderer.RemoveFromRenderableFOGs(fog);
        Assert.Null(renderContext.Fog);
    }
}
