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

public class GizmoDecompositionTests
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

        public List<Asset> CalculatedTransformAssets { get; } = [];
        public List<ISetupableAsset> SetupAssets { get; } = [];

        public void CalculateTransformation(IRenderableAsset asset)
        {
            if (asset is Asset a)
                CalculatedTransformAssets.Add(a);
        }
        public void CalculateTransformation(Asset asset) => CalculatedTransformAssets.Add(asset);
        public void SetupAsset(ISetupableAsset asset) => SetupAssets.Add(asset);
    }

    private sealed class FakeArchiveSession : IArchiveSession
    {
        private readonly HashSet<uint> assetIds = [];
        public List<Asset> SelectedAssetList { get; } = [];
        public int BeginTransactionCount { get; private set; }
        public int EndTransactionCount { get; private set; }
        public List<(IReadOnlyList<Asset> Assets, bool Hard)> Commits { get; } = [];
        public int CollectReferencedTransformCount { get; private set; }
        public List<Asset> DependentAssetsToReturn { get; } = [];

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
            UnsavedChanges = true;
        }

        public void CollectReferencedTransformAssets(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<Asset> destination)
        {
            CollectReferencedTransformCount++;
            foreach (var dep in DependentAssetsToReturn)
                destination.Add(dep);
        }

        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }

        private sealed class DummyDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }

    private static void AssertMatrixEqual(Matrix expected, Matrix actual, float tolerance = 1e-4f)
    {
        for (int row = 0; row < 4; row++)
        {
            for (int col = 0; col < 4; col++)
                Assert.InRange(MathF.Abs(expected[row, col] - actual[row, col]), 0f, tolerance);
        }
    }

    private static Ray CreatePickRay(GizmoBase gizmo)
    {
        if (gizmo is RotationGizmo)
        {
            // Yaw torus lies in XZ plane at radius distance / 4 around gizmo.Position
            float diag = 3f / MathF.Sqrt(2f);
            return new Ray(gizmo.Position + new Vector3(diag, 5f, diag), new Vector3(0f, -1f, 0f));
        }

        Vector3 offset = gizmo.Type is GizmoType.Z or GizmoType.MinZ or GizmoType.ScaleZ
            ? new Vector3(-10f, 0f, 0f)
            : new Vector3(0f, 0f, -10f);
        Vector3 origin = gizmo.Position + offset;
        return new Ray(origin, Vector3.Normalize(gizmo.Position - origin));
    }

    // -------------------------------------------------------------------------
    // 1. No-op gizmo clicks (Bug #1)
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(GizmoMode.Position)]
    [InlineData(GizmoMode.Rotation)]
    [InlineData(GizmoMode.Scale)]
    [InlineData(GizmoMode.PositionLocal)]
    public void NoOpGizmoClick_WithoutMouseMove_SkipsTransactionsCommitsAndDependentRefreshes(GizmoMode mode)
    {
        var renderContext = new FakeRenderContext();
        var session = new FakeArchiveSession();
        var simp = new AssetSIMP("noop_simp", new Vector3(1.25f, 2.5f, 3.75f), AssetTemplate.Null);
        var dependentSfx = new AssetSFX("noop_dep_sfx", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null);
        session.SelectedAssetList.Add(simp);
        session.RegisterAssetId(simp.assetID);
        session.DependentAssetsToReturn.Add(dependentSfx);

        var manager = new GizmoManager(
            getSelectedAssets: () => session.SelectedAssets,
            grid: Vector3.One,
            renderContext: renderContext,
            getArchiveSessions: () => [session])
        {
            CurrentGizmoMode = mode
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(1.25f, 2.5f, -8.25f), out _);
        Assert.NotNull(gizmos);

        manager.TrySelectGizmo(CreatePickRay(gizmos[0]));
        Assert.True(manager.IsMovingGizmo);

        manager.FinishGizmoMovement();

        Assert.False(manager.IsMovingGizmo);
        Assert.Equal(0, session.BeginTransactionCount);
        Assert.Equal(0, session.EndTransactionCount);
        Assert.Empty(session.Commits);
        Assert.False(session.UnsavedChanges);
        Assert.Empty(renderContext.CalculatedTransformAssets);
        Assert.Empty(manager.DragDependentAssets);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoOpGizmoClick_WithZeroDeltaMouseMoves_SkipsTransactionsAndPreservesPosition(bool grid)
    {
        var renderContext = new FakeRenderContext();
        var session = new FakeArchiveSession();
        var simp = new AssetSIMP("noop_zero_delta_simp", new Vector3(1.3f, 2.7f, 3.1f), AssetTemplate.Null);
        session.SelectedAssetList.Add(simp);
        session.RegisterAssetId(simp.assetID);

        var manager = new GizmoManager(
            getSelectedAssets: () => session.SelectedAssets,
            grid: Vector3.One,
            renderContext: renderContext,
            getArchiveSessions: () => [session])
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(1.3f, 2.7f, -9f), out _);
        Assert.NotNull(gizmos);

        manager.TrySelectGizmo(CreatePickRay(gizmos[0]));
        Assert.True(manager.IsMovingGizmo);

        // Zero-delta mouse moves (even with grid: true) must not modify the asset or mark movement applied
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: grid);
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: !grid);

        manager.FinishGizmoMovement();

        Assert.False(manager.IsMovingGizmo);
        Assert.Equal(0, session.BeginTransactionCount);
        Assert.Equal(0, session.EndTransactionCount);
        Assert.Empty(session.Commits);
        Assert.False(session.UnsavedChanges);
        Assert.Empty(renderContext.CalculatedTransformAssets);
        Assert.Equal(1.3f, (float)simp.PositionX, 3);
        Assert.Equal(2.7f, (float)simp.PositionY, 3);
        Assert.Equal(3.1f, (float)simp.PositionZ, 3);
    }

    // -------------------------------------------------------------------------
    // 2. Mixed-selection scale gizmo placement (Bug #2)
    // -------------------------------------------------------------------------

    [Fact]
    public void ScaleMode_MixedVolumeBoxFirstAndRotatedScalable_AlignsCenterAndRotationToVolumeBox()
    {
        var volu = new AssetVOLU("volu_primary", new Vector3(20f, 5f, -10f), AssetTemplate.Volume_Box);
        volu.VolumeShape.boundingBox = new BoundingBox(new Vector3(18f, 3f, -12f), new Vector3(22f, 7f, -8f));

        var rotatedSimp = new AssetSIMP("simp_rotated", new Vector3(-50f, 10f, 30f), AssetTemplate.Null)
        {
            Yaw = 45f,
            Pitch = 20f,
            Roll = 35f
        };

        var selected = new List<Asset> { volu, rotatedSimp };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(20f, 5f, -30f), out _);
        Assert.NotNull(gizmos);

        var scaleAll = gizmos[3];
        Assert.Equal(GizmoType.ScaleAll, scaleAll.Type);
        Assert.Equal(volu.VolumeShape.GetBoundingBox().Center, scaleAll.Position);
        AssertMatrixEqual(Matrix.Identity, scaleAll.Rotation);
    }

    [Fact]
    public void ScaleMode_MixedRotatedScalableFirstAndVolumeBox_AlignsCenterAndRotationToScalable()
    {
        var rotatedSimp = new AssetSIMP("simp_primary_rot", new Vector3(-50f, 10f, 30f), AssetTemplate.Null)
        {
            Yaw = 45f,
            Pitch = 20f,
            Roll = 35f
        };

        var volu = new AssetVOLU("volu_secondary", new Vector3(20f, 5f, -10f), AssetTemplate.Volume_Box);
        volu.VolumeShape.boundingBox = new BoundingBox(new Vector3(18f, 3f, -12f), new Vector3(22f, 7f, -8f));

        var selected = new List<Asset> { rotatedSimp, volu };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(-50f, 10f, 10f), out _);
        Assert.NotNull(gizmos);

        var scaleAll = gizmos[3];
        Assert.Equal(GizmoType.ScaleAll, scaleAll.Type);
        Assert.Equal(new Vector3(-50f, 10f, 30f), scaleAll.Position);
        AssertMatrixEqual(GizmoPlacementCalculator.GetRotationMatrix(45f, 20f, 35f), scaleAll.Rotation);
    }

    // -------------------------------------------------------------------------
    // 3. Box-face crossing in GizmoMode.PositionLocal (Bug #3)
    // -------------------------------------------------------------------------

    [Fact]
    public void PositionLocalBox_DraggingMaxFacePastMinFaceAndBack_TracksDraggedFaceContinuously()
    {
        var trig = new AssetTRIG("trig_cross_max", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = 0f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 4f, MaximumY = 1f, MaximumZ = 1f
        };
        var manager = new GizmoManager(() => [trig], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(2f, 0f, -12f), out _);
        Assert.NotNull(gizmos);
        Assert.Equal(6, gizmos.Length);

        var maxXGizmo = gizmos[0];
        Assert.Equal(GizmoType.X, maxXGizmo.Type);
        manager.TrySelectGizmo(CreatePickRay(maxXGizmo));
        Assert.True(manager.IsMovingGizmo);

        // Step 1: drag MaxX from 4 by -5 (deltaX = -50 * 0.1 = -5) -> dragged face at -1, anchor stays at 0 -> [-1, 0]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: -50, deltaY: 0, grid: false);
        Assert.Equal(-1f, (float)trig.MinimumX, 3);
        Assert.Equal(0f, (float)trig.MaximumX, 3);

        // Step 2: continue dragging by -2 (total -7) -> dragged face at -3, anchor STILL at 0 -> [-3, 0]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: -20, deltaY: 0, grid: false);
        Assert.Equal(-3f, (float)trig.MinimumX, 3);
        Assert.Equal(0f, (float)trig.MaximumX, 3);

        // Step 3: drag back by +10 (total +3) -> dragged face at +7, anchor STILL at 0 -> [0, 7]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 100, deltaY: 0, grid: false);
        Assert.Equal(0f, (float)trig.MinimumX, 3);
        Assert.Equal(7f, (float)trig.MaximumX, 3);
    }

    [Fact]
    public void PositionLocalBox_DraggingMinFacePastMaxFace_TracksDraggedFaceContinuouslyOnVolumeBox()
    {
        var volu = new AssetVOLU("volu_cross_min", Vector3.Zero, AssetTemplate.Volume_Box);
        var vbox = (VolumeBox)volu.VolumeShape;
        vbox.SetPositions(-2f, -1f, -1f, 2f, 1f, 1f);
        vbox.boundingBox = new BoundingBox(new Vector3(-2f, -1f, -1f), new Vector3(2f, 1f, 1f));

        var manager = new GizmoManager(() => [volu], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(gizmos);
        var minXGizmo = gizmos[3];
        Assert.Equal(GizmoType.MinX, minXGizmo.Type);

        manager.TrySelectGizmo(CreatePickRay(minXGizmo));
        Assert.True(manager.IsMovingGizmo);

        // Drag MinX from -2 by +6 -> dragged face at +4, stationary anchor stays at +2 -> [2, 4]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 60, deltaY: 0, grid: false);
        Assert.Equal(2f, (float)vbox.MinimumX, 3);
        Assert.Equal(4f, (float)vbox.MaximumX, 3);

        // Continue dragging by +3 -> dragged face at +7, stationary anchor stays at +2 -> [2, 7]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 30, deltaY: 0, grid: false);
        Assert.Equal(2f, (float)vbox.MinimumX, 3);
        Assert.Equal(7f, (float)vbox.MaximumX, 3);
    }

    // -------------------------------------------------------------------------
    // 4. Mid-drag grid-snap toggle drift tests across all affected modes (Bug #4)
    // -------------------------------------------------------------------------

    [Fact]
    public void PositionMode_MidDragGridToggle_ProducesDriftFreeResultsForEntitiesAndBoxes()
    {
        var simpToggle = new AssetSIMP("simp_pos_toggle", new Vector3(0.2f, 0f, 0f), AssetTemplate.Null);
        var trigToggle = new AssetTRIG("trig_pos_toggle", new Vector3(0.2f, 0f, 0f), AssetTemplate.Box_Trigger)
        {
            MinimumX = -0.8f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 1.2f, MaximumY = 1f, MaximumZ = 1f
        };
        var voluToggle = new AssetVOLU("volu_pos_toggle", new Vector3(0.2f, 0f, 0f), AssetTemplate.Volume_Box);
        var vboxToggle = (VolumeBox)voluToggle.VolumeShape;
        vboxToggle.SetPositions(-0.8f, -1f, -1f, 1.2f, 1f, 1f);
        vboxToggle.CenterX = 0.2f;

        var simpRef = new AssetSIMP("simp_pos_ref", new Vector3(0.2f, 0f, 0f), AssetTemplate.Null);
        var trigRef = new AssetTRIG("trig_pos_ref", new Vector3(0.2f, 0f, 0f), AssetTemplate.Box_Trigger)
        {
            MinimumX = -0.8f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 1.2f, MaximumY = 1f, MaximumZ = 1f
        };
        var voluRef = new AssetVOLU("volu_pos_ref", new Vector3(0.2f, 0f, 0f), AssetTemplate.Volume_Box);
        var vboxRef = (VolumeBox)voluRef.VolumeShape;
        vboxRef.SetPositions(-0.8f, -1f, -1f, 1.2f, 1f, 1f);
        vboxRef.CenterX = 0.2f;

        var toggleManager = new GizmoManager(() => [simpToggle, trigToggle, voluToggle], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Position
        };
        var refManager = new GizmoManager(() => [simpRef, trigRef, voluRef], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var toggleGizmos = toggleManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        var refGizmos = refManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);

        toggleManager.TrySelectGizmo(CreatePickRay(toggleGizmos[0]));
        refManager.TrySelectGizmo(CreatePickRay(refGizmos[0]));

        // Toggle grid mid-drag: false -> true -> false -> true -> false (total deltaX = 23 => +2.3)
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 4, deltaY: 0, grid: false);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: true);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 6, deltaY: 0, grid: false);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 3, deltaY: 0, grid: true);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: false);

        refManager.MouseMoveGizmos(Matrix.Identity, deltaX: 23, deltaY: 0, grid: false);

        Assert.Equal((float)simpRef.PositionX, (float)simpToggle.PositionX, 3);
        Assert.Equal((float)trigRef.PositionX, (float)trigToggle.PositionX, 3);
        Assert.Equal((float)trigRef.MinimumX, (float)trigToggle.MinimumX, 3);
        Assert.Equal((float)trigRef.MaximumX, (float)trigToggle.MaximumX, 3);
        Assert.Equal((float)vboxRef.CenterX, (float)vboxToggle.CenterX, 3);
        Assert.Equal((float)vboxRef.MinimumX, (float)vboxToggle.MinimumX, 3);
        Assert.Equal((float)vboxRef.MaximumX, (float)vboxToggle.MaximumX, 3);
    }

    [Fact]
    public void PositionLocalBoxMode_MidDragGridToggle_ProducesDriftFreeResults()
    {
        var trigToggle = new AssetTRIG("trig_local_toggle", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = -1f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 1.2f, MaximumY = 1f, MaximumZ = 1f
        };
        var trigRef = new AssetTRIG("trig_local_ref", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = -1f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 1.2f, MaximumY = 1f, MaximumZ = 1f
        };

        var toggleManager = new GizmoManager(() => [trigToggle], Vector3.One) { CurrentGizmoMode = GizmoMode.PositionLocal };
        var refManager = new GizmoManager(() => [trigRef], Vector3.One) { CurrentGizmoMode = GizmoMode.PositionLocal };

        var toggleGizmos = toggleManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        var refGizmos = refManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);

        toggleManager.TrySelectGizmo(CreatePickRay(toggleGizmos[0]));
        refManager.TrySelectGizmo(CreatePickRay(refGizmos[0]));

        // Toggle grid mid-drag: true -> false -> true -> false (total deltaX = 17 => +1.7, final MaxX = 2.9)
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 4, deltaY: 0, grid: true);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: false);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 4, deltaY: 0, grid: true);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 4, deltaY: 0, grid: false);

        refManager.MouseMoveGizmos(Matrix.Identity, deltaX: 17, deltaY: 0, grid: false);

        Assert.Equal((float)trigRef.MinimumX, (float)trigToggle.MinimumX, 3);
        Assert.Equal((float)trigRef.MaximumX, (float)trigToggle.MaximumX, 3);
        Assert.Equal(2.9f, (float)trigToggle.MaximumX, 3);

        // Toggling grid back on at zero delta snaps cleanly to 3.0
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: true);
        Assert.Equal(3f, (float)trigToggle.MaximumX, 3);
    }

    [Fact]
    public void RotationSingleAxisMode_MidDragGridToggle_ProducesDriftFreeResults()
    {
        var simpToggle = new AssetSIMP("simp_rot_toggle", Vector3.Zero, AssetTemplate.Null) { Yaw = 5f };
        var simpRef = new AssetSIMP("simp_rot_ref", Vector3.Zero, AssetTemplate.Null) { Yaw = 5f };

        var toggleManager = new GizmoManager(() => [simpToggle], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = false
        };
        var refManager = new GizmoManager(() => [simpRef], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = false
        };

        var toggleGizmos = toggleManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        var refGizmos = refManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);

        toggleManager.TrySelectGizmo(CreatePickRay(toggleGizmos[0]));
        refManager.TrySelectGizmo(CreatePickRay(refGizmos[0]));

        // Toggle grid mid-drag: false -> true -> false (total deltaX = 22 => 5 + 22 = 27 deg)
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 7, deltaY: 0, grid: false);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 8, deltaY: 0, grid: true);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 7, deltaY: 0, grid: false);

        refManager.MouseMoveGizmos(Matrix.Identity, deltaX: 22, deltaY: 0, grid: false);

        Assert.Equal((float)simpRef.Yaw, (float)simpToggle.Yaw, 3);
        Assert.Equal(27f, (float)simpToggle.Yaw, 3);

        // Toggling grid back on snaps 27 -> 30
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: true);
        Assert.Equal(30f, (float)simpToggle.Yaw, 3);
    }

    [Fact]
    public void ScaleBoxesMode_MidDragGridToggle_ProducesDriftFreeResults()
    {
        var trigToggle = new AssetTRIG("trig_scale_toggle", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = -2.2f, MinimumY = -2f, MinimumZ = -2f,
            MaximumX = 2.2f, MaximumY = 2f, MaximumZ = 2f
        };
        var trigRef = new AssetTRIG("trig_scale_ref", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = -2.2f, MinimumY = -2f, MinimumZ = -2f,
            MaximumX = 2.2f, MaximumY = 2f, MaximumZ = 2f
        };

        var toggleManager = new GizmoManager(() => [trigToggle], Vector3.One) { CurrentGizmoMode = GizmoMode.Scale };
        var refManager = new GizmoManager(() => [trigRef], Vector3.One) { CurrentGizmoMode = GizmoMode.Scale };

        var toggleGizmos = toggleManager.UpdateActiveGizmos(new Vector3(0f, 0f, -16f), out _);
        var refGizmos = refManager.UpdateActiveGizmos(new Vector3(0f, 0f, -16f), out _);

        toggleManager.TrySelectGizmo(CreatePickRay(toggleGizmos[0]));
        refManager.TrySelectGizmo(CreatePickRay(refGizmos[0]));

        // Toggle grid mid-drag: false -> true -> false (total deltaX = 14 => +1.4)
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 4, deltaY: 0, grid: false);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: true);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: false);

        refManager.MouseMoveGizmos(Matrix.Identity, deltaX: 14, deltaY: 0, grid: false);

        Assert.Equal((float)trigRef.MaximumX, (float)trigToggle.MaximumX, 3);
        Assert.Equal((float)trigRef.MinimumX, (float)trigToggle.MinimumX, 3);
        Assert.Equal(3.6f, (float)trigToggle.MaximumX, 3);
        Assert.Equal(-3.6f, (float)trigToggle.MinimumX, 3);

        // Toggling grid back on snaps 3.6 -> 4.0 and -3.6 -> -4.0
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: true);
        Assert.Equal(4f, (float)trigToggle.MaximumX, 3);
        Assert.Equal(-4f, (float)trigToggle.MinimumX, 3);
    }

    // -------------------------------------------------------------------------
    // 5. Direct headless unit tests for extracted units
    // -------------------------------------------------------------------------

    [Fact]
    public void GizmoPlacementCalculator_CategorizesSelectionAndPlacesAllModesHeadlessly()
    {
        var calculator = new GizmoPlacementCalculator();
        var simp = new AssetSIMP("calc_simp", new Vector3(10f, 2f, 3f), AssetTemplate.Null) { Yaw = 90f };
        var cam = new AssetCAM("calc_cam", new Vector3(1f, 2f, 3f), AssetTemplate.Null);
        var volu = new AssetVOLU("calc_volu", new Vector3(5f, 0f, 0f), AssetTemplate.Volume_Box);

        calculator.RefreshSelectedAssets([simp, cam, volu]);

        Assert.Equal(3, calculator.SelectedAssets.Count);
        Assert.Contains(simp, calculator.SelectedClickableAssets);
        Assert.Contains(simp, calculator.SelectedRotatableAssets);
        Assert.Contains(simp, calculator.SelectedScalableAssets);
        Assert.Single(calculator.SelectedCameras);
        Assert.Single(calculator.SelectedVolumes);

        Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.None, Vector3.Zero, out _));

        var posGizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -10f), out bool sortPos);
        Assert.NotNull(posGizmos);
        Assert.True(sortPos);
        Assert.Equal(3, posGizmos.Length);

        var rotGizmos = calculator.UpdateActiveGizmos(GizmoMode.Rotation, new Vector3(0f, 0f, -10f), out bool sortRot);
        Assert.NotNull(rotGizmos);
        Assert.False(sortRot);
        Assert.Equal(3, rotGizmos.Length);

        // PositionLocal requires a single positionable asset
        Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, new Vector3(0f, 0f, -10f), out _));

        calculator.RefreshSelectedAssets([volu]);
        var localBoxGizmos = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, new Vector3(5f, 0f, -10f), out _);
        Assert.NotNull(localBoxGizmos);
        Assert.Equal(6, localBoxGizmos.Length);
        Assert.True(calculator.IsTriggerGizmo);
    }

    [Fact]
    public void GizmoDragSession_TracksMovementFlagAndGatesArchiveTransactions()
    {
        var placement = new GizmoPlacementCalculator();
        var renderContext = new FakeRenderContext();
        var archiveSession = new FakeArchiveSession();
        var simp = new AssetSIMP("session_simp", new Vector3(3f, 4f, 5f), AssetTemplate.Null);
        var depSfx = new AssetSFX("session_dep_sfx", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null);
        archiveSession.SelectedAssetList.Add(simp);
        archiveSession.DependentAssetsToReturn.Add(depSfx);

        placement.RefreshSelectedAssets([simp]);
        var gizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(3f, 4f, -10f), out _);

        var dragSession = new GizmoDragSession();
        dragSession.Begin(GizmoMode.Position, gizmos[0], placement, null, () => [archiveSession]);

        Assert.True(dragSession.IsActive);
        Assert.False(dragSession.HasAppliedMovement);
        Assert.True(gizmos[0].isSelected);
        Assert.Equal(new Vector3(3f, 4f, 5f), dragSession.OriginalPositions[placement.SelectedHosts[0]]);
        Assert.Single(dragSession.DragDependentAssets);

        // Finish without marking movement -> skips transaction and commit
        dragSession.Finish(renderContext, () => [archiveSession]);
        Assert.False(dragSession.IsActive);
        Assert.False(gizmos[0].isSelected);
        Assert.Equal(0, archiveSession.BeginTransactionCount);
        Assert.Empty(archiveSession.Commits);
        Assert.Empty(renderContext.CalculatedTransformAssets);

        // Begin again, mark movement applied, and finish -> commits once and refreshes dependents
        dragSession.Begin(GizmoMode.Position, gizmos[0], placement, null, () => [archiveSession]);
        dragSession.MarkMovementApplied();
        Assert.True(dragSession.HasAppliedMovement);

        dragSession.Finish(renderContext, () => [archiveSession]);
        Assert.Equal(1, archiveSession.BeginTransactionCount);
        Assert.Equal(1, archiveSession.EndTransactionCount);
        Assert.Single(archiveSession.Commits);
        Assert.Contains(simp, archiveSession.Commits[0].Assets);
        Assert.Contains(depSfx, renderContext.CalculatedTransformAssets);
    }

    [Fact]
    public void GizmoTransformEngine_EvaluateAxisValueAndSetNormalizedAxisBounds_HandleAllEdgeCases()
    {
        var grid = new Vector3(2f, 0.5f, 4f);
        Assert.Equal(3.3f, GizmoTransformEngine.EvaluateAxisValue(1.1f, 2.2f, GizmoType.X, grid: false, grid), 3);
        Assert.Equal(4f, GizmoTransformEngine.EvaluateAxisValue(1.1f, 2.2f, GizmoType.X, grid: true, grid), 3);

        var trig = new AssetTRIG("engine_bounds_trig", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = 0f, MinimumY = 0f, MinimumZ = 0f,
            MaximumX = 2f, MaximumY = 2f, MaximumZ = 2f
        };

        // Shift right completely past previous maximum (0..2 -> 5..7) without FixPosition swap corruption
        GizmoTransformEngine.SetNormalizedAxisBounds(trig, GizmoType.X, 5f, 7f);
        Assert.Equal(5f, (float)trig.MinimumX, 3);
        Assert.Equal(7f, (float)trig.MaximumX, 3);

        // Shift left completely past previous minimum (5..7 -> -4..-1) with reversed arguments
        GizmoTransformEngine.SetNormalizedAxisBounds(trig, GizmoType.X, -1f, -4f);
        Assert.Equal(-4f, (float)trig.MinimumX, 3);
        Assert.Equal(-1f, (float)trig.MaximumX, 3);

        // Direct ApplyMouseMove returns false on zero-delta before movement and true on non-zero delta
        var placement = new GizmoPlacementCalculator();
        placement.RefreshSelectedAssets([trig]);
        var gizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -12f), out _);
        var session = new GizmoDragSession();
        session.Begin(GizmoMode.Position, gizmos[0], placement);
        var engine = new GizmoTransformEngine();

        Assert.False(engine.ApplyMouseMove(session, Matrix.Identity, 0, 0, grid: false, Vector3.One, rotationLocalAxis: true, renderContext: null));
        Assert.False(session.HasAppliedMovement);

        Assert.True(engine.ApplyMouseMove(session, Matrix.Identity, 10, 0, grid: false, Vector3.One, rotationLocalAxis: true, renderContext: null));
        Assert.True(session.HasAppliedMovement);
    }

    [Fact]
    public void GizmoPlacementCalculator_MultiSelectPositionLocal_ClearsActiveGizmosAndResetsIsTriggerGizmo()
    {
        var calculator = new GizmoPlacementCalculator();
        var trig = new AssetTRIG("calc_local_trig", Vector3.Zero, AssetTemplate.Box_Trigger);
        var simp = new AssetSIMP("calc_local_simp", new Vector3(5f, 0f, 0f), AssetTemplate.Null);

        calculator.RefreshSelectedAssets([trig]);
        var active = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(active);
        Assert.True(calculator.IsTriggerGizmo);
        Assert.Equal(6, calculator.GetSelectableGizmos(GizmoMode.PositionLocal).Length);

        calculator.RefreshSelectedAssets([trig, simp]);
        Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, new Vector3(0f, 0f, -10f), out _));
        Assert.False(calculator.IsTriggerGizmo);
        Assert.Empty(calculator.GetSelectableGizmos(GizmoMode.PositionLocal));
    }

    [Fact]
    public void GizmoDragSession_CachesRotationMatricesAndAvoidsDoubleDependentRefreshOnFinish()
    {
        var renderContext = new FakeRenderContext();
        var archiveSession = new FakeArchiveSession();
        var simp = new AssetSIMP("rot_cache_simp", Vector3.Zero, AssetTemplate.Null)
        {
            Yaw = 30f, Pitch = 15f, Roll = 45f
        };
        var depSfx = new AssetSFX("rot_cache_dep_sfx", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null);
        archiveSession.SelectedAssetList.Add(simp);
        archiveSession.DependentAssetsToReturn.Add(depSfx);

        var placement = new GizmoPlacementCalculator();
        placement.RefreshSelectedAssets([simp]);
        var gizmos = placement.UpdateActiveGizmos(GizmoMode.Rotation, new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(gizmos);

        var dragSession = new GizmoDragSession();
        dragSession.Begin(GizmoMode.Rotation, gizmos[0], placement, null, () => [archiveSession]);

        var host = placement.SelectedHosts[0];
        Assert.True(dragSession.OriginalRotationMatrices.ContainsKey(host));
        AssertMatrixEqual(
            GizmoPlacementCalculator.GetRotationMatrix(30f, 15f, 45f),
            dragSession.OriginalRotationMatrices[host]);

        var engine = new GizmoTransformEngine();
        Assert.True(engine.ApplyMouseMove(dragSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: true, renderContext));
        Assert.Equal(1, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, depSfx)));

        // Finish must NOT refresh dependents a second time when they were already refreshed during the drag
        dragSession.Finish(renderContext, () => [archiveSession]);
        Assert.Equal(1, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, depSfx)));
    }

    [Fact]
    public void GizmoTransformEngine_SkipsZeroDeltaAndUnchangedGridSnapPasses()
    {
        var renderContext = new FakeRenderContext();
        var archiveSession = new FakeArchiveSession();
        var simp = new AssetSIMP("skip_zero_simp", Vector3.Zero, AssetTemplate.Null);
        var depSfx = new AssetSFX("skip_zero_dep_sfx", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null);
        archiveSession.SelectedAssetList.Add(simp);
        archiveSession.DependentAssetsToReturn.Add(depSfx);

        var manager = new GizmoManager(
            getSelectedAssets: () => archiveSession.SelectedAssets,
            grid: Vector3.One,
            renderContext: renderContext,
            getArchiveSessions: () => [archiveSession])
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(gizmos);
        manager.TrySelectGizmo(CreatePickRay(gizmos[0]));
        Assert.True(manager.IsMovingGizmo);

        // Move 1: +0.1 with grid=1 snaps to 0 (unchanged) -> skips CalculateTransformation and dependent refresh
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 1, deltaY: 0, grid: true);
        Assert.Empty(renderContext.CalculatedTransformAssets);

        // Move 2: +0.5 more (total +0.6) snaps to 1 (changed) -> refreshes asset and dependent once each
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: true);
        Assert.Equal(1f, (float)simp.PositionX, 3);
        Assert.Equal(1, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, simp)));
        Assert.Equal(1, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, depSfx)));

        // Move 3: zero delta with unchanged grid -> skips completely
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: true);
        Assert.Equal(1, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, simp)));
        Assert.Equal(1, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, depSfx)));

        // Move 4: +0.2 more (total +0.8) still snaps to 1 (unchanged) -> skips completely
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 2, deltaY: 0, grid: true);
        Assert.Equal(1, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, simp)));
        Assert.Equal(1, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, depSfx)));

        // Move 5: zero delta with grid toggled OFF -> moves from 1.0 to 0.8 and refreshes
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: false);
        Assert.Equal(0.8f, (float)simp.PositionX, 3);
        Assert.Equal(2, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, simp)));
        Assert.Equal(2, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, depSfx)));

        manager.FinishGizmoMovement();
        // Finish must not double-refresh dependents
        Assert.Equal(2, renderContext.CalculatedTransformAssets.Count(a => ReferenceEquals(a, depSfx)));
    }

    private sealed class CountingTransformAdapterFactory : IAssetTransformAdapterFactory
    {
        public int FallbackBoundingBoxCalls { get; private set; }

        public IAssetTransformAdapter CreateTransformAdapter(AssetHost host)
        {
            var inner = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
            return inner == null ? null : new CountingAdapter(inner, () => FallbackBoundingBoxCalls++);
        }

        private sealed class CountingAdapter(IAssetTransformAdapter inner, Action onBounds) : IAssetTransformAdapter
        {
            public AssetHost Host => inner.Host;
            public uint AssetID => inner.AssetID;
            public bool IsPositionable => inner.IsPositionable;
            public bool CanMove => inner.CanMove;
            public bool CanRotate => inner.CanRotate;
            public bool CanScale => inner.CanScale;
            public bool HasBoxBounds => inner.HasBoxBounds;
            public bool IsCamera => inner.IsCamera;
            public bool IsUiAsset => inner.IsUiAsset;
            public bool IsMarker => inner.IsMarker;
            public bool SyncTriggerMinimumWithPosition => inner.SyncTriggerMinimumWithPosition;
            public Vector3 Position { get => inner.Position; set => inner.Position = value; }
            public Vector3 GetScaleGizmoPosition() => inner.GetScaleGizmoPosition();
            public Vector3 RotationEulerDegrees { get => inner.RotationEulerDegrees; set => inner.RotationEulerDegrees = value; }
            public Matrix GetRotationMatrix() => inner.GetRotationMatrix();
            public (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation() => inner.GetCameraOrientation();
            public void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees) => inner.ApplyCameraRotation(forward, up, axis, angleDegrees);
            public Vector3 Scale { get => inner.Scale; set => inner.Scale = value; }
            public (Vector3 Minimum, Vector3 Maximum) BoxBounds => inner.BoxBounds;
            public void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB) => inner.SetBoxAxisBounds(axis, boundA, boundB);
            public void SetTriggerMinimumAxis(GizmoType axis, float value) => inner.SetTriggerMinimumAxis(axis, value);
            public void SetTriggerMinimum(Vector3 value) => inner.SetTriggerMinimum(value);
            public BoundingBox GetFallbackBoundingBox()
            {
                onBounds();
                return inner.GetFallbackBoundingBox();
            }
        }
    }

    [Fact]
    public void GizmoPlacementCalculator_IdlePlacementCache_SkipsRepeatedBoundsMergeAndInvalidatesOnChange()
    {
        var factory = new CountingTransformAdapterFactory();
        var calculator = new GizmoPlacementCalculator(transformAdapterFactory: factory);

        var host1 = AssetHost.FromLegacy(new AssetSIMP("idle_1", new Vector3(0f, 0f, 0f), AssetTemplate.Null), Platform.GameCube);
        var host2 = AssetHost.FromLegacy(new AssetSIMP("idle_2", new Vector3(10f, 0f, 0f), AssetTemplate.Null), Platform.GameCube);

        calculator.RefreshSelectedHosts([host1, host2]);

        var camPos1 = new Vector3(5f, 0f, -15f);
        var gizmos1 = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos1, out _);
        Assert.NotNull(gizmos1);
        Assert.Equal(2, factory.FallbackBoundingBoxCalls);

        // Idle call with unchanged selection & camera -> cache hit, zero extra bounding-box evaluations
        var gizmosCached = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos1, out _);
        Assert.Same(gizmos1, gizmosCached);
        Assert.Equal(2, factory.FallbackBoundingBoxCalls);

        // Camera position changed -> invalidates cache and recomputes
        var camPos2 = new Vector3(5f, 0f, -25f);
        Assert.NotNull(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos2, out _));
        Assert.Equal(4, factory.FallbackBoundingBoxCalls);

        // Selection changed -> invalidates cache and recomputes
        calculator.RefreshSelectedHosts([host1, host2]);
        Assert.NotNull(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos2, out _));
        Assert.Equal(6, factory.FallbackBoundingBoxCalls);

        // Explicit invalidation (e.g. after drag movement) -> recomputes
        calculator.InvalidatePlacementCache();
        Assert.NotNull(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos2, out _));
        Assert.Equal(8, factory.FallbackBoundingBoxCalls);
    }
}
