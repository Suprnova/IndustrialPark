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
using EvilCameraAsset = EvilHop.Assets.FollowCameraAsset;
using EvilMarkerAsset = EvilHop.Assets.MarkerAsset;
using EvilSfxAsset = EvilHop.Assets.SoundFXAsset;
using EvilTeleportDynamicAsset = EvilHop.Assets.TeleportDynamicAsset;
using EvilTriggerAsset = EvilHop.Assets.TriggerAsset;
using EvilVolumeAsset = EvilHop.Assets.VolumeAsset;
using EvilAssetId = EvilHop.Common.AssetId;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public class GizmoDecompositionTests
{
    private sealed class FakeRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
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
        public List<AssetHost> SelectedHostList { get; } = [];
        public int BeginTransactionCount { get; private set; }
        public int EndTransactionCount { get; private set; }
        public List<(IReadOnlyList<Asset> Assets, bool Hard)> Commits { get; } = [];
        public List<(IReadOnlyList<AssetHost> Hosts, bool Hard)> HostCommits { get; } = [];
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
        public bool HasSelectedAssets => SelectedAssetList.Count > 0 || SelectedHostList.Count > 0;
        public int SelectedLayerIndex { get; set; }
        public IEnumerable<AssetHost> Hosts => SelectedHosts;
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<AssetHost> SelectedHosts => SelectedHostList.Count > 0
            ? SelectedHostList
            : SelectedAssetList.Where(a => a != null).Select(a => AssetHost.FromLegacy(a, Platform, a.alignment));
        public IEnumerable<uint> SelectedAssetIDs => SelectedHostList.Count > 0
            ? SelectedHostList.Select(h => h.AssetID)
            : SelectedAssetList.Select(a => a.assetID);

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

        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard)
        {
            if (hosts == null)
                return;

            var hostList = hosts.ToList();
            HostCommits.Add((hostList, hard));

            var legacyAssets = hostList
                .Where(h => h?.LegacyAsset != null)
                .Select(h => h.LegacyAsset)
                .ToList();

            if (legacyAssets.Count > 0)
                CommitAssetPropertyChanges(legacyAssets, hard);
            else if (hostList.Count > 0)
                UnsavedChanges = true;
        }

        public void CollectReferencedTransformHosts(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<AssetHost> destination)
        {
            CollectReferencedTransformCount++;
            foreach (var dep in DependentAssetsToReturn)
                destination.Add(AssetHost.FromLegacy(dep, Platform, dep.alignment));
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
        var dependentSfx = new AssetSIMP("noop_dep_sfx", Vector3.Zero, AssetTemplate.Null);
        session.SelectedAssetList.Add(simp);
        session.RegisterAssetId(simp.assetID);
        session.DependentAssetsToReturn.Add(dependentSfx);

        var manager = new GizmoManager(
            getSelectedHosts: () => session.SelectedHosts,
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
        Assert.Empty(manager.DragDependentHosts);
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
            getSelectedHosts: () => session.SelectedHosts,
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
        var volu = new EvilVolumeAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("volu_primary")),
            Name = "volu_primary",
            Shape = new EvilVolumeAsset.Bound.Box { Lower = new NumVector3(18f, 3f, -12f), Upper = new NumVector3(22f, 7f, -8f) }
        };

        var rotatedSimp = new AssetSIMP("simp_rotated", new Vector3(-50f, 10f, 30f), AssetTemplate.Null)
        {
            Yaw = 45f,
            Pitch = 20f,
            Roll = 35f
        };

        var selected = new List<AssetHost> { AssetHost.FromEvilHop(volu, GameVersion.BFBB, Platform.GameCube), AssetHost.FromLegacy(rotatedSimp, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(20f, 5f, -30f), out _);
        Assert.NotNull(gizmos);

        var scaleAll = gizmos[3];
        Assert.Equal(GizmoType.ScaleAll, scaleAll.Type);
        Assert.Equal(new Vector3(20f, 5f, -10f), scaleAll.Position);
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

        var volu = new EvilVolumeAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("volu_secondary")),
            Name = "volu_secondary",
            Shape = new EvilVolumeAsset.Bound.Box { Lower = new NumVector3(18f, 3f, -12f), Upper = new NumVector3(22f, 7f, -8f) }
        };

        var selected = new List<AssetHost> { AssetHost.FromLegacy(rotatedSimp, Platform.GameCube), AssetHost.FromEvilHop(volu, GameVersion.BFBB, Platform.GameCube) };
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
        var trig = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("trig_cross_max")),
            Name = "trig_cross_max",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = NumVector3.Zero,
            TriggerPosition0 = new NumVector3(0f, -1f, -1f),
            TriggerPosition1 = new NumVector3(4f, 1f, 1f)
        };
        var trigHost = AssetHost.FromEvilHop(trig, GameVersion.BFBB, Platform.GameCube);
        var manager = new GizmoManager(() => [trigHost], Vector3.One)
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
        Assert.Equal(-1f, trig.TriggerPosition0.X, 3);
        Assert.Equal(0f, trig.TriggerPosition1.X, 3);

        // Step 2: continue dragging by -2 (total -7) -> dragged face at -3, anchor STILL at 0 -> [-3, 0]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: -20, deltaY: 0, grid: false);
        Assert.Equal(-3f, trig.TriggerPosition0.X, 3);
        Assert.Equal(0f, trig.TriggerPosition1.X, 3);

        // Step 3: drag back by +10 (total +3) -> dragged face at +7, anchor STILL at 0 -> [0, 7]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 100, deltaY: 0, grid: false);
        Assert.Equal(0f, trig.TriggerPosition0.X, 3);
        Assert.Equal(7f, trig.TriggerPosition1.X, 3);
    }

    [Fact]
    public void PositionLocalBox_DraggingMinFacePastMaxFace_TracksDraggedFaceContinuouslyOnVolumeBox()
    {
        var vbox = new EvilVolumeAsset.Bound.Box { Lower = new NumVector3(-2f, -1f, -1f), Upper = new NumVector3(2f, 1f, 1f) };
        var volu = new EvilVolumeAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("volu_cross_min")),
            Name = "volu_cross_min",
            Shape = vbox
        };
        var voluHost = AssetHost.FromEvilHop(volu, GameVersion.BFBB, Platform.GameCube);

        var manager = new GizmoManager(() => [voluHost], Vector3.One)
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
        Assert.Equal(2f, vbox.Lower.X, 3);
        Assert.Equal(4f, vbox.Upper.X, 3);

        // Continue dragging by +3 -> dragged face at +7, stationary anchor stays at +2 -> [2, 7]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 30, deltaY: 0, grid: false);
        Assert.Equal(2f, vbox.Lower.X, 3);
        Assert.Equal(7f, vbox.Upper.X, 3);
    }

    // -------------------------------------------------------------------------
    // 4. Mid-drag grid-snap toggle drift tests across all affected modes (Bug #4)
    // -------------------------------------------------------------------------

    [Fact]
    public void PositionMode_MidDragGridToggle_ProducesDriftFreeResultsForEntitiesAndBoxes()
    {
        var simpToggle = new AssetSIMP("simp_pos_toggle", new Vector3(0.2f, 0f, 0f), AssetTemplate.Null);
        var trigToggle = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("trig_pos_toggle")),
            Name = "trig_pos_toggle",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = new NumVector3(0.2f, 0f, 0f),
            TriggerPosition0 = new NumVector3(-0.8f, -1f, -1f),
            TriggerPosition1 = new NumVector3(1.2f, 1f, 1f)
        };
        var vboxToggle = new EvilVolumeAsset.Bound.Box { Lower = new NumVector3(-0.8f, -1f, -1f), Upper = new NumVector3(1.2f, 1f, 1f) };
        var voluToggle = new EvilVolumeAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("volu_pos_toggle")),
            Name = "volu_pos_toggle",
            Shape = vboxToggle
        };

        var simpRef = new AssetSIMP("simp_pos_ref", new Vector3(0.2f, 0f, 0f), AssetTemplate.Null);
        var trigRef = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("trig_pos_ref")),
            Name = "trig_pos_ref",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = new NumVector3(0.2f, 0f, 0f),
            TriggerPosition0 = new NumVector3(-0.8f, -1f, -1f),
            TriggerPosition1 = new NumVector3(1.2f, 1f, 1f)
        };
        var vboxRef = new EvilVolumeAsset.Bound.Box { Lower = new NumVector3(-0.8f, -1f, -1f), Upper = new NumVector3(1.2f, 1f, 1f) };
        var voluRef = new EvilVolumeAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("volu_pos_ref")),
            Name = "volu_pos_ref",
            Shape = vboxRef
        };

        var toggleHosts = new List<AssetHost>
        {
            AssetHost.FromLegacy(simpToggle, Platform.GameCube),
            AssetHost.FromEvilHop(trigToggle, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(voluToggle, GameVersion.BFBB, Platform.GameCube)
        };
        var refHosts = new List<AssetHost>
        {
            AssetHost.FromLegacy(simpRef, Platform.GameCube),
            AssetHost.FromEvilHop(trigRef, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(voluRef, GameVersion.BFBB, Platform.GameCube)
        };

        var toggleManager = new GizmoManager(() => toggleHosts, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Position
        };
        var refManager = new GizmoManager(() => refHosts, Vector3.One)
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
        Assert.Equal(trigRef.Position.X, trigToggle.Position.X, 3);
        Assert.Equal(trigRef.TriggerPosition0.X, trigToggle.TriggerPosition0.X, 3);
        Assert.Equal(trigRef.TriggerPosition1.X, trigToggle.TriggerPosition1.X, 3);
        Assert.Equal((vboxRef.Lower.X + vboxRef.Upper.X) * 0.5f, (vboxToggle.Lower.X + vboxToggle.Upper.X) * 0.5f, 3);
        Assert.Equal(vboxRef.Lower.X, vboxToggle.Lower.X, 3);
        Assert.Equal(vboxRef.Upper.X, vboxToggle.Upper.X, 3);
    }

    [Fact]
    public void PositionLocalBoxMode_MidDragGridToggle_ProducesDriftFreeResults()
    {
        var trigToggle = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("trig_local_toggle")),
            Name = "trig_local_toggle",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = NumVector3.Zero,
            TriggerPosition0 = new NumVector3(-1f, -1f, -1f),
            TriggerPosition1 = new NumVector3(1.2f, 1f, 1f)
        };
        var trigRef = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("trig_local_ref")),
            Name = "trig_local_ref",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = NumVector3.Zero,
            TriggerPosition0 = new NumVector3(-1f, -1f, -1f),
            TriggerPosition1 = new NumVector3(1.2f, 1f, 1f)
        };

        var trigToggleHost = AssetHost.FromEvilHop(trigToggle, GameVersion.BFBB, Platform.GameCube);
        var trigRefHost = AssetHost.FromEvilHop(trigRef, GameVersion.BFBB, Platform.GameCube);
        var toggleManager = new GizmoManager(() => [trigToggleHost], Vector3.One) { CurrentGizmoMode = GizmoMode.PositionLocal };
        var refManager = new GizmoManager(() => [trigRefHost], Vector3.One) { CurrentGizmoMode = GizmoMode.PositionLocal };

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

        Assert.Equal(trigRef.TriggerPosition0.X, trigToggle.TriggerPosition0.X, 3);
        Assert.Equal(trigRef.TriggerPosition1.X, trigToggle.TriggerPosition1.X, 3);
        Assert.Equal(2.9f, trigToggle.TriggerPosition1.X, 3);

        // Toggling grid back on at zero delta snaps cleanly to 3.0
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: true);
        Assert.Equal(3f, trigToggle.TriggerPosition1.X, 3);
    }

    [Fact]
    public void RotationSingleAxisMode_MidDragGridToggle_ProducesDriftFreeResults()
    {
        var simpToggle = new AssetSIMP("simp_rot_toggle", Vector3.Zero, AssetTemplate.Null) { Yaw = 5f };
        var simpRef = new AssetSIMP("simp_rot_ref", Vector3.Zero, AssetTemplate.Null) { Yaw = 5f };

        var toggleManager = new GizmoManager(() => [AssetHost.FromLegacy(simpToggle, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = false
        };
        var refManager = new GizmoManager(() => [AssetHost.FromLegacy(simpRef, Platform.GameCube)], Vector3.One)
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
        var trigToggle = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("trig_scale_toggle")),
            Name = "trig_scale_toggle",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = NumVector3.Zero,
            TriggerPosition0 = new NumVector3(-2.2f, -2f, -2f),
            TriggerPosition1 = new NumVector3(2.2f, 2f, 2f)
        };
        var trigRef = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("trig_scale_ref")),
            Name = "trig_scale_ref",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = NumVector3.Zero,
            TriggerPosition0 = new NumVector3(-2.2f, -2f, -2f),
            TriggerPosition1 = new NumVector3(2.2f, 2f, 2f)
        };

        var trigToggleHost = AssetHost.FromEvilHop(trigToggle, GameVersion.BFBB, Platform.GameCube);
        var trigRefHost = AssetHost.FromEvilHop(trigRef, GameVersion.BFBB, Platform.GameCube);
        var toggleManager = new GizmoManager(() => [trigToggleHost], Vector3.One) { CurrentGizmoMode = GizmoMode.Scale };
        var refManager = new GizmoManager(() => [trigRefHost], Vector3.One) { CurrentGizmoMode = GizmoMode.Scale };

        var toggleGizmos = toggleManager.UpdateActiveGizmos(new Vector3(0f, 0f, -16f), out _);
        var refGizmos = refManager.UpdateActiveGizmos(new Vector3(0f, 0f, -16f), out _);

        toggleManager.TrySelectGizmo(CreatePickRay(toggleGizmos[0]));
        refManager.TrySelectGizmo(CreatePickRay(refGizmos[0]));

        // Toggle grid mid-drag: false -> true -> false (total deltaX = 14 => +1.4)
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 4, deltaY: 0, grid: false);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: true);
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: false);

        refManager.MouseMoveGizmos(Matrix.Identity, deltaX: 14, deltaY: 0, grid: false);

        Assert.Equal(trigRef.TriggerPosition1.X, trigToggle.TriggerPosition1.X, 3);
        Assert.Equal(trigRef.TriggerPosition0.X, trigToggle.TriggerPosition0.X, 3);
        Assert.Equal(3.6f, trigToggle.TriggerPosition1.X, 3);
        Assert.Equal(-3.6f, trigToggle.TriggerPosition0.X, 3);

        // Toggling grid back on snaps 3.6 -> 4.0 and -3.6 -> -4.0
        toggleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: true);
        Assert.Equal(4f, trigToggle.TriggerPosition1.X, 3);
        Assert.Equal(-4f, trigToggle.TriggerPosition0.X, 3);
    }

    // -------------------------------------------------------------------------
    // 5. Direct headless unit tests for extracted units
    // -------------------------------------------------------------------------

    [Fact]
    public void GizmoPlacementCalculator_CategorizesSelectionAndPlacesAllModesHeadlessly()
    {
        var calculator = new GizmoPlacementCalculator();
        var simp = new AssetSIMP("calc_simp", new Vector3(10f, 2f, 3f), AssetTemplate.Null) { Yaw = 90f };
        var simpHost = AssetHost.FromLegacy(simp, Platform.GameCube);
        var camHost = WaveCTestFixtures.CreateCameraHost("calc_cam", new Vector3(1f, 2f, 3f));
        var volu = new EvilVolumeAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("calc_volu")),
            Name = "calc_volu",
            Shape = new EvilVolumeAsset.Bound.Box { Lower = new NumVector3(4f, -1f, -1f), Upper = new NumVector3(6f, 1f, 1f) }
        };
        var voluHost = AssetHost.FromEvilHop(volu, GameVersion.BFBB, Platform.GameCube);

        calculator.RefreshSelectedHosts([simpHost, camHost, voluHost]);

        Assert.Equal(3, calculator.SelectedHosts.Count);
        Assert.Contains(calculator.SelectedMovableTargets, t => t.AssetID == simp.assetID);
        Assert.Contains(calculator.SelectedRotatableTargets, t => t.AssetID == simp.assetID);
        Assert.Contains(calculator.SelectedScalableTargets, t => t.AssetID == simp.assetID);
        Assert.Single(calculator.SelectedCameraTargets);
        Assert.Single(calculator.SelectedBoxBoundTargets);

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

        calculator.RefreshSelectedHosts([voluHost]);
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
        var depSfx = new AssetSIMP("session_dep_sfx", Vector3.Zero, AssetTemplate.Null);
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
        Assert.Single(dragSession.DragDependentHosts);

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

        var trig = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("engine_bounds_trig")),
            Name = "engine_bounds_trig",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = NumVector3.Zero,
            TriggerPosition0 = new NumVector3(0f, 0f, 0f),
            TriggerPosition1 = new NumVector3(2f, 2f, 2f)
        };
        var trigHost = AssetHost.FromEvilHop(trig, GameVersion.BFBB, Platform.GameCube);
        var trigAdapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(trigHost);
        Assert.NotNull(trigAdapter);

        // Shift right completely past previous maximum (0..2 -> 5..7) without swap corruption
        trigAdapter.SetBoxAxisBounds(GizmoType.X, 5f, 7f);
        Assert.Equal(5f, trig.TriggerPosition0.X, 3);
        Assert.Equal(7f, trig.TriggerPosition1.X, 3);

        // Shift left completely past previous minimum (5..7 -> -4..-1) with reversed arguments
        trigAdapter.SetBoxAxisBounds(GizmoType.X, -1f, -4f);
        Assert.Equal(-4f, trig.TriggerPosition0.X, 3);
        Assert.Equal(-1f, trig.TriggerPosition1.X, 3);

        // Direct ApplyMouseMove returns false on zero-delta before movement and true on non-zero delta
        var placement = new GizmoPlacementCalculator();
        placement.RefreshSelectedHosts([trigHost]);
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
        var trigHost = WaveCTestFixtures.CreateTriggerHost("calc_local_trig", EvilTriggerAsset.Shape.Box, Vector3.Zero);
        var simpHost = AssetHost.FromLegacy(new AssetSIMP("calc_local_simp", new Vector3(5f, 0f, 0f), AssetTemplate.Null), Platform.GameCube);

        calculator.RefreshSelectedHosts([trigHost]);
        var active = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(active);
        Assert.True(calculator.IsTriggerGizmo);
        Assert.Equal(6, calculator.GetSelectableGizmos(GizmoMode.PositionLocal).Length);

        calculator.RefreshSelectedHosts([trigHost, simpHost]);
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
        var depSfx = new AssetSIMP("rot_cache_dep_sfx", Vector3.Zero, AssetTemplate.Null);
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
        var depSfx = new AssetSIMP("skip_zero_dep_sfx", Vector3.Zero, AssetTemplate.Null);
        archiveSession.SelectedAssetList.Add(simp);
        archiveSession.DependentAssetsToReturn.Add(depSfx);

        var manager = new GizmoManager(
            getSelectedHosts: () => archiveSession.SelectedHosts,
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

        // Camera position changed -> reuses cached placement without recomputing bounds
        var camPos2 = new Vector3(5f, 0f, -25f);
        var gizmosMovedCamera = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos2, out _);
        Assert.Same(gizmos1, gizmosMovedCamera);
        Assert.Equal(2, factory.FallbackBoundingBoxCalls);

        // Selection changed -> invalidates cache and recomputes
        calculator.RefreshSelectedHosts([host1, host2]);
        Assert.NotNull(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos2, out _));
        Assert.Equal(4, factory.FallbackBoundingBoxCalls);

        // Explicit invalidation (e.g. after drag movement) -> recomputes
        calculator.InvalidatePlacementCache();
        Assert.NotNull(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos2, out _));
        Assert.Equal(6, factory.FallbackBoundingBoxCalls);
    }

    private sealed class MutableTransformAdapter : IAssetTransformAdapter
    {
        public AssetHost Host { get; init; }
        public uint AssetID { get; init; }
        public bool IsPositionable { get; set; } = true;
        public bool CanMove { get; set; } = true;
        public bool CanRotate { get; set; }
        public bool CanScale { get; set; }
        public bool HasBoxBounds { get; set; }
        public bool IsCamera { get; set; }
        public bool IsUiAsset { get; set; }
        public bool IsMarker { get; set; }
        public bool SyncTriggerMinimumWithPosition { get; set; }

        public Vector3 Position { get; set; }
        public Vector3 ScaleGizmoPosition { get; set; }
        public bool UseCustomScaleGizmoPosition { get; set; }
        public Vector3 RotationEulerDegrees { get; set; }
        public Vector3 Scale { get; set; } = Vector3.One;
        public (Vector3 Minimum, Vector3 Maximum) BoxBounds { get; set; }
        public BoundingBox FallbackBoundingBox { get; set; }
        public int FallbackBoundingBoxCalls { get; private set; }
        public uint LinkedMarkerAssetId { get; set; }
        public AssetHost LinkedMarkerHost { get; set; }

        public bool TryGetLinkedMarkerHost(out AssetHost markerHost)
        {
            markerHost = LinkedMarkerHost;
            return markerHost != null;
        }

        public Vector3 GetScaleGizmoPosition() => UseCustomScaleGizmoPosition ? ScaleGizmoPosition : Position;
        public Matrix GetRotationMatrix() => CanRotate
            ? GizmoPlacementCalculator.GetRotationMatrix(RotationEulerDegrees.X, RotationEulerDegrees.Y, RotationEulerDegrees.Z)
            : Matrix.Identity;
        public (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation() => (Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX);
        public void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees) { }
        public void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB) { }
        public void SetTriggerMinimumAxis(GizmoType axis, float value) { }
        public void SetTriggerMinimum(Vector3 value) { }
        public BoundingBox GetFallbackBoundingBox()
        {
            FallbackBoundingBoxCalls++;
            return FallbackBoundingBox;
        }
    }

    private sealed class DictionaryTransformAdapterFactory(Dictionary<AssetHost, IAssetTransformAdapter> adapters) : IAssetTransformAdapterFactory
    {
        public IAssetTransformAdapter CreateTransformAdapter(AssetHost host) =>
            host != null && adapters.TryGetValue(host, out var adapter) ? adapter : null;
    }

    private static Vector3 ExpectedPositionAxisGizmoPosition(Vector3 center, Vector3 cameraPosition, Matrix rotation)
    {
        float distance = Vector3.Distance(cameraPosition, center);
        return center + Vector3.TransformNormal(Vector3.UnitX, rotation) * (distance / 4f);
    }

    [Fact]
    public void PositionMode_ExternalPositionEdit_InvalidatesCacheAndUpdatesRayPicking()
    {
        var simp = new AssetSIMP("ext_pos_simp", new Vector3(0f, 0f, 0f), AssetTemplate.Null);
        var manager = new GizmoManager(() => [AssetHost.FromLegacy(simp, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var camPos = new Vector3(0f, 0f, -15f);
        var initialGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(initialGizmos);
        Assert.Equal(ExpectedPositionAxisGizmoPosition(new Vector3(0f, 0f, 0f), camPos, Matrix.Identity), initialGizmos[0].Position);

        Ray oldRay = CreatePickRay(initialGizmos[0]);
        Assert.NotNull(GizmoPlacementCalculator.GetIntersectedGizmo(manager.GetSelectableGizmos(), oldRay));

        // Simulate external edit (e.g. Undo/Redo, DropSelectedAssets, or PropertyGrid) with unchanged camera
        simp.PositionX = 25f;
        simp.PositionY = 4f;
        simp.PositionZ = -3f;

        var updatedGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(updatedGizmos);
        Assert.Equal(ExpectedPositionAxisGizmoPosition(new Vector3(25f, 4f, -3f), camPos, Matrix.Identity), updatedGizmos[0].Position);

        var selectable = manager.GetSelectableGizmos();
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(selectable, oldRay));
        Assert.Same(updatedGizmos[0], GizmoPlacementCalculator.GetIntersectedGizmo(selectable, CreatePickRay(updatedGizmos[0])));
    }

    [Fact]
    public void RotationMode_ExternalEntityAndCameraEdits_InvalidateCacheAndUpdateRayPicking()
    {
        var simp = new AssetSIMP("ext_rot_simp", new Vector3(1f, 2f, 3f), AssetTemplate.Null)
        {
            Yaw = 10f,
            Pitch = 0f,
            Roll = 0f
        };
        var manager = new GizmoManager(() => [AssetHost.FromLegacy(simp, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation
        };

        var camPos = new Vector3(1f, 2f, -10f);
        var initialGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(initialGizmos);
        Assert.Equal(new Vector3(1f, 2f, 3f), initialGizmos[0].Position);
        AssertMatrixEqual(GizmoPlacementCalculator.GetRotationMatrix(10f, 0f, 0f), initialGizmos[0].Rotation);

        Ray oldRay = CreatePickRay(initialGizmos[0]);
        Assert.NotNull(GizmoPlacementCalculator.GetIntersectedGizmo(manager.GetSelectableGizmos(), oldRay));

        // External position and rotation edit with unchanged camera
        simp.PositionX = 18f;
        simp.PositionY = 6f;
        simp.Yaw = 75f;
        simp.Pitch = 20f;
        simp.Roll = 15f;

        var updatedGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(updatedGizmos);
        Assert.Equal(new Vector3(18f, 6f, 3f), updatedGizmos[0].Position);
        AssertMatrixEqual(GizmoPlacementCalculator.GetRotationMatrix(75f, 20f, 15f), updatedGizmos[0].Rotation);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(manager.GetSelectableGizmos(), oldRay));

        // Camera target external position and orientation edits
        var camAsset = new EvilCameraAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("ext_rot_cam")),
            Name = "ext_rot_cam",
            Position = new NumVector3(0f, 5f, 0f),
            Forward = NumVector3.UnitZ,
            Up = NumVector3.UnitY,
            Left = NumVector3.UnitX
        };
        var camHost = AssetHost.FromEvilHop(camAsset, GameVersion.BFBB, Platform.GameCube);
        var camManager = new GizmoManager(() => [camHost], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation
        };

        var initialCamGizmos = camManager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(initialCamGizmos);
        Matrix initialCamRot = initialCamGizmos[0].Rotation;

        camAsset.Position = new NumVector3(12f, 8f, -4f);
        camAsset.Forward = new NumVector3(1f, 0f, 0f);
        camAsset.Up = new NumVector3(0f, 1f, 0f);
        camAsset.Left = new NumVector3(0f, 0f, -1f);

        var updatedCamGizmos = camManager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(updatedCamGizmos);
        Assert.Equal(new Vector3(12f, 8f, -4f), updatedCamGizmos[0].Position);
        Assert.NotEqual(initialCamRot, updatedCamGizmos[0].Rotation);
        var camAdapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(camHost);
        AssertMatrixEqual(camAdapter.GetRotationMatrix(), updatedCamGizmos[0].Rotation);
    }

    [Fact]
    public void PositionLocalMode_ExternalEntityBoxAndCanMoveEdits_InvalidateCacheWithoutIdleBoundsCalls()
    {
        // 1. Single entity external position & rotation edit
        var simp = new AssetSIMP("ext_local_simp", new Vector3(2f, 0f, 0f), AssetTemplate.Null) { Yaw = 0f };
        var entityManager = new GizmoManager(() => [AssetHost.FromLegacy(simp, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var camPos = new Vector3(2f, 0f, -12f);
        var initialEntityGizmos = entityManager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(initialEntityGizmos);
        Assert.Equal(ExpectedPositionAxisGizmoPosition(new Vector3(2f, 0f, 0f), camPos, Matrix.Identity), initialEntityGizmos[0].Position);
        AssertMatrixEqual(Matrix.Identity, initialEntityGizmos[0].Rotation);

        simp.PositionX = 14f;
        simp.Yaw = 45f;

        var updatedEntityGizmos = entityManager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(updatedEntityGizmos);
        Matrix expectedRot = GizmoPlacementCalculator.GetRotationMatrix(45f, 0f, 0f);
        Assert.Equal(ExpectedPositionAxisGizmoPosition(new Vector3(14f, 0f, 0f), camPos, expectedRot), updatedEntityGizmos[0].Position);
        AssertMatrixEqual(expectedRot, updatedEntityGizmos[0].Rotation);

        // 2. Box trigger external bounds edit + idle caching preserves zero extra GetFallbackBoundingBox calls
        var factory = new CountingTransformAdapterFactory();
        var trig = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("ext_local_trig")),
            Name = "ext_local_trig",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = NumVector3.Zero,
            TriggerPosition0 = new NumVector3(-2f, -1f, -1f),
            TriggerPosition1 = new NumVector3(2f, 1f, 1f)
        };
        var trigHost = AssetHost.FromEvilHop(trig, GameVersion.BFBB, Platform.GameCube);
        var boxManager = new GizmoManager(
            getSelectedHosts: () => [trigHost],
            grid: Vector3.One,
            transformAdapterFactory: factory)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var initialBoxGizmos = boxManager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(initialBoxGizmos);
        Assert.Equal(6, initialBoxGizmos.Length);
        Assert.Equal(1, factory.FallbackBoundingBoxCalls);
        Vector3 initialMaxXPos = initialBoxGizmos[0].Position;
        Ray oldMaxXRay = CreatePickRay(initialBoxGizmos[0]);
        Assert.Same(initialBoxGizmos[0], GizmoPlacementCalculator.GetIntersectedGizmo(boxManager.GetSelectableGizmos(), oldMaxXRay));

        // Unchanged idle call must not invoke GetFallbackBoundingBox again
        Assert.Same(initialBoxGizmos, boxManager.UpdateActiveGizmos(camPos, out _));
        Assert.Equal(1, factory.FallbackBoundingBoxCalls);

        // External box bounds edit
        trig.TriggerPosition1 = new NumVector3(20f, 1f, 1f);
        trig.TriggerPosition0 = new NumVector3(10f, -1f, -1f);

        var updatedBoxGizmos = boxManager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(updatedBoxGizmos);
        Assert.Equal(2, factory.FallbackBoundingBoxCalls);
        Assert.NotEqual(initialMaxXPos, updatedBoxGizmos[0].Position);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(boxManager.GetSelectableGizmos(), oldMaxXRay));
        Assert.Same(updatedBoxGizmos[0], GizmoPlacementCalculator.GetIntersectedGizmo(boxManager.GetSelectableGizmos(), CreatePickRay(updatedBoxGizmos[0])));

        // 3. CanMove transition from 2 movable targets to 1 movable target
        var sfx = new EvilSfxAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("ext_local_sfx")),
            Name = "ext_local_sfx",
            Position = NumVector3.Zero,
            Positional = true
        };
        var sfxHost = AssetHost.FromEvilHop(sfx, GameVersion.BFBB, Platform.GameCube);
        var simpHost = AssetHost.FromLegacy(simp, Platform.GameCube);
        var canMoveManager = new GizmoManager(() => [sfxHost, simpHost], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        Assert.Null(canMoveManager.UpdateActiveGizmos(camPos, out _));

        sfx.Positional = false;
        var singleMovableGizmos = canMoveManager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(singleMovableGizmos);
        Assert.Equal(ExpectedPositionAxisGizmoPosition(new Vector3(14f, 0f, 0f), camPos, expectedRot), singleMovableGizmos[0].Position);
    }

    [Fact]
    public void ScaleMode_ExternalTransformAndBoxBoundsEdits_InvalidateCacheWithoutIdleBoundsCalls()
    {
        var simp = new AssetSIMP("ext_scale_simp", new Vector3(3f, 4f, 5f), AssetTemplate.Null)
        {
            Yaw = 15f,
            ScaleX = 1f,
            ScaleY = 1f,
            ScaleZ = 1f
        };
        var manager = new GizmoManager(() => [AssetHost.FromLegacy(simp, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var camPos = new Vector3(3f, 4f, -15f);
        var initialGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(initialGizmos);
        Assert.Equal(new Vector3(3f, 4f, 5f), initialGizmos[3].Position);

        simp.PositionX = 20f;
        simp.Yaw = 60f;
        simp.ScaleX = 3f;

        var updatedGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(updatedGizmos);
        Assert.Equal(new Vector3(20f, 4f, 5f), updatedGizmos[3].Position);
        AssertMatrixEqual(GizmoPlacementCalculator.GetRotationMatrix(60f, 0f, 0f), updatedGizmos[3].Rotation);

        // Box trigger in Scale mode: idle cache skips GetFallbackBoundingBox, bounds edit invalidates
        var factory = new CountingTransformAdapterFactory();
        var trig = new EvilTriggerAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("ext_scale_trig")),
            Name = "ext_scale_trig",
            Kind = EvilTriggerAsset.Shape.Box,
            Position = NumVector3.Zero,
            TriggerPosition0 = new NumVector3(-2f, -2f, -2f),
            TriggerPosition1 = new NumVector3(2f, 2f, 2f)
        };
        var trigHost = AssetHost.FromEvilHop(trig, GameVersion.BFBB, Platform.GameCube);
        var boxScaleManager = new GizmoManager(
            getSelectedHosts: () => [trigHost],
            grid: Vector3.One,
            transformAdapterFactory: factory)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var initialBoxScale = boxScaleManager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(initialBoxScale);
        Assert.Equal(new Vector3(0f, 0f, 0f), initialBoxScale[3].Position);
        Assert.Equal(1, factory.FallbackBoundingBoxCalls);

        Assert.Same(initialBoxScale, boxScaleManager.UpdateActiveGizmos(camPos, out _));
        Assert.Equal(1, factory.FallbackBoundingBoxCalls);

        trig.TriggerPosition1 = new NumVector3(12f, 2f, 2f);
        trig.TriggerPosition0 = new NumVector3(8f, -2f, -2f);

        var updatedBoxScale = boxScaleManager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(updatedBoxScale);
        Assert.Equal(2, factory.FallbackBoundingBoxCalls);
        Assert.Equal(new Vector3(10f, 0f, 0f), updatedBoxScale[3].Position);
    }

    [Fact]
    public void ScaleMode_EarlierTargetBecomesEligible_InvalidatesCacheAndSwitchesPrecedence()
    {
        // Case 1: Earlier SoundFXAsset gains CanScale (Positional: false -> true)
        var sfx = new EvilSfxAsset
        {
            Id = new EvilAssetId(BKDRHash.Calculate("prec_sfx")),
            Name = "prec_sfx",
            Position = new NumVector3(-20f, 2f, 5f),
            Positional = false
        };
        var sfxHost = AssetHost.FromEvilHop(sfx, GameVersion.BFBB, Platform.GameCube);
        var simp = new AssetSIMP("prec_simp", new Vector3(30f, 0f, 0f), AssetTemplate.Null);
        var simpHost = AssetHost.FromLegacy(simp, Platform.GameCube);

        var manager = new GizmoManager(() => [sfxHost, simpHost], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var camPos = new Vector3(0f, 0f, -25f);
        var initialGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(initialGizmos);
        Assert.Equal(new Vector3(30f, 0f, 0f), initialGizmos[3].Position);

        sfx.Positional = true;

        var switchedGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(switchedGizmos);
        Assert.Equal(new Vector3(-20f, 2f, 5f), switchedGizmos[3].Position);

        // Case 2: Earlier target gains HasBoxBounds (false -> true)
        var host0 = AssetHost.FromLegacy(new AssetSIMP("prec_box_0", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var host1 = AssetHost.FromLegacy(new AssetSIMP("prec_box_1", new Vector3(40f, 0f, 0f), AssetTemplate.Null), Platform.GameCube);

        var adapter0 = new MutableTransformAdapter
        {
            Host = host0,
            AssetID = host0.AssetID,
            HasBoxBounds = false,
            CanScale = false,
            Position = new Vector3(-15f, 3f, 0f),
            BoxBounds = (new Vector3(-17f, 1f, -2f), new Vector3(-13f, 5f, 2f)),
            FallbackBoundingBox = new BoundingBox(new Vector3(-17f, 1f, -2f), new Vector3(-13f, 5f, 2f))
        };
        var adapter1 = new MutableTransformAdapter
        {
            Host = host1,
            AssetID = host1.AssetID,
            HasBoxBounds = false,
            CanScale = true,
            Position = new Vector3(40f, 0f, 0f),
            FallbackBoundingBox = new BoundingBox(new Vector3(39.5f, -0.5f, -0.5f), new Vector3(40.5f, 0.5f, 0.5f))
        };

        var factory = new DictionaryTransformAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter>
        {
            [host0] = adapter0,
            [host1] = adapter1
        });
        var calculator = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        calculator.RefreshSelectedHosts([host0, host1]);

        var gizmosBefore = calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(gizmosBefore);
        Assert.False(calculator.IsTriggerGizmo);
        Assert.Equal(new Vector3(40f, 0f, 0f), gizmosBefore[3].Position);

        adapter0.HasBoxBounds = true;

        var gizmosAfter = calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(gizmosAfter);
        Assert.True(calculator.IsTriggerGizmo);
        Assert.Equal(new Vector3(-15f, 3f, 0f), gizmosAfter[3].Position);
    }

    [Fact]
    public void GizmoManager_InvalidatePlacementCache_RecomputesMultiAssetBoundsWithFixedPositionsAndUpdatesRayPicking()
    {
        var host1 = AssetHost.FromLegacy(new AssetSIMP("inv_multi_1", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var host2 = AssetHost.FromLegacy(new AssetSIMP("inv_multi_2", new Vector3(10f, 0f, 0f), AssetTemplate.Null), Platform.GameCube);

        var adapter1 = new MutableTransformAdapter
        {
            Host = host1,
            AssetID = host1.AssetID,
            CanMove = true,
            Position = new Vector3(0f, 0f, 0f),
            FallbackBoundingBox = new BoundingBox(new Vector3(-1f, -1f, -1f), new Vector3(1f, 1f, 1f))
        };
        var adapter2 = new MutableTransformAdapter
        {
            Host = host2,
            AssetID = host2.AssetID,
            CanMove = true,
            Position = new Vector3(10f, 0f, 0f),
            FallbackBoundingBox = new BoundingBox(new Vector3(9f, -1f, -1f), new Vector3(11f, 1f, 1f))
        };

        var factory = new DictionaryTransformAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter>
        {
            [host1] = adapter1,
            [host2] = adapter2
        });

        var manager = new GizmoManager(
            getSelectedHosts: () => [host1, host2],
            grid: Vector3.One,
            transformAdapterFactory: factory)
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var camPos = new Vector3(5f, 0f, -20f);
        var initialGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(initialGizmos);
        Assert.Equal(ExpectedPositionAxisGizmoPosition(new Vector3(5f, 0f, 0f), camPos, Matrix.Identity), initialGizmos[0].Position);
        Assert.Equal(1, adapter1.FallbackBoundingBoxCalls);
        Assert.Equal(1, adapter2.FallbackBoundingBoxCalls);

        Ray oldRay = CreatePickRay(initialGizmos[0]);
        Assert.Same(initialGizmos[0], GizmoPlacementCalculator.GetIntersectedGizmo(manager.GetSelectableGizmos(), oldRay));

        // Mutate renderer/fallback bounding box while keeping Position fixed
        adapter2.FallbackBoundingBox = new BoundingBox(new Vector3(49f, -1f, -1f), new Vector3(51f, 1f, 1f));

        // Idle frame without explicit invalidation stays cached with zero extra bounding-box calls
        var cachedGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.Same(initialGizmos, cachedGizmos);
        Assert.Equal(1, adapter1.FallbackBoundingBoxCalls);
        Assert.Equal(1, adapter2.FallbackBoundingBoxCalls);

        // Explicit invalidation (e.g. ArchiveEditor.ChangesMade, PropertyGrid, Undo/Redo) forces recomputation
        manager.InvalidatePlacementCache();
        var refreshedGizmos = manager.UpdateActiveGizmos(camPos, out _);
        Assert.NotNull(refreshedGizmos);
        Assert.Equal(2, adapter1.FallbackBoundingBoxCalls);
        Assert.Equal(2, adapter2.FallbackBoundingBoxCalls);
        Assert.Equal(ExpectedPositionAxisGizmoPosition(new Vector3(25f, 0f, 0f), camPos, Matrix.Identity), refreshedGizmos[0].Position);

        var selectable = manager.GetSelectableGizmos();
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(selectable, oldRay));
        Assert.Same(refreshedGizmos[0], GizmoPlacementCalculator.GetIntersectedGizmo(selectable, CreatePickRay(refreshedGizmos[0])));
    }

    private sealed class HostTrackingArchiveSession : IArchiveSession
    {
        public bool HasArchive => true;
        public string CurrentFilePath => "host_tracking.hip";
        public string LevelName => "TEST";
        public GameVersion Game => GameVersion.BFBB;
        public Platform Platform => Platform.GameCube;
        public bool AutoLayers => false;
        public bool UnsavedChanges { get; set; }
        public bool Targeted => true;
        public bool HasSelectedAssets { get; set; } = true;
        public int SelectedLayerIndex { get; set; }
        public IEnumerable<AssetHost> Hosts => [];
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<AssetHost> SelectedHosts => [];
        public IEnumerable<uint> SelectedAssetIDs => [];

        public List<AssetHost> DependentHostsToReturn { get; } = [];
        public List<IEnumerable<AssetHost>> RetainedHostCommits { get; } = [];

        public bool ContainsAsset(uint assetID) => false;
        public bool IsSameArchive(Archive other) => false;
        public void BeginTransaction() { }
        public void EndTransaction() { }
        public IDisposable BeginTransactionScope() => new NoOpDisposable();

        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard)
        {
            RetainedHostCommits.Add(hosts);
            UnsavedChanges = true;
        }

        public void CollectReferencedTransformHosts(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<AssetHost> destination)
        {
            for (int i = 0; i < DependentHostsToReturn.Count; i++)
                destination.Add(DependentHostsToReturn[i]);
        }

        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }

        private sealed class NoOpDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }

    [Fact]
    public void GizmoDragSession_CollectMovedHosts_PreservesInsertionOrderAndDeduplicatesAcrossAllModes()
    {
        var camPos = new Vector3(0f, 0f, -15f);

        // 1. GizmoMode.Position with duplicate target host, shared linked marker, and selected marker
        var posHost1 = AssetHost.FromLegacy(new AssetSIMP("order_pos_1", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var posHost2 = AssetHost.FromLegacy(new AssetSIMP("order_pos_2", new Vector3(2f, 0f, 0f), AssetTemplate.Null), Platform.GameCube);
        var sharedMarker = WaveCTestFixtures.CreateMarkerHost("order_shared_mrkr", new Vector3(4f, 0f, 0f));
        var marker2 = WaveCTestFixtures.CreateMarkerHost("order_mrkr_2", new Vector3(6f, 0f, 0f));

        var posAdapters = new Dictionary<AssetHost, IAssetTransformAdapter>(ReferenceEqualityComparer.Instance)
        {
            [posHost1] = new MutableTransformAdapter
            {
                Host = posHost1, AssetID = posHost1.AssetID, CanMove = true,
                LinkedMarkerAssetId = sharedMarker.AssetID, LinkedMarkerHost = sharedMarker
            },
            [posHost2] = new MutableTransformAdapter
            {
                Host = posHost2, AssetID = posHost2.AssetID, CanMove = true,
                LinkedMarkerAssetId = sharedMarker.AssetID, LinkedMarkerHost = sharedMarker
            },
            [sharedMarker] = new MutableTransformAdapter
            {
                Host = sharedMarker, AssetID = sharedMarker.AssetID, CanMove = true, IsMarker = true,
                LinkedMarkerAssetId = marker2.AssetID, LinkedMarkerHost = marker2
            }
        };

        var posPlacement = new GizmoPlacementCalculator(transformAdapterFactory: new DictionaryTransformAdapterFactory(posAdapters));
        posPlacement.RefreshSelectedHosts([posHost1, posHost2, posHost1, sharedMarker]);
        var posGizmos = posPlacement.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
        Assert.NotNull(posGizmos);

        var posArchive = new HostTrackingArchiveSession();
        var dragSession = new GizmoDragSession();
        dragSession.Begin(GizmoMode.Position, posGizmos[0], posPlacement, null, () => [posArchive]);
        dragSession.MarkMovementApplied();
        dragSession.Finish(renderContext: null, () => [posArchive]);

        // Retained enumerable must remain intact even after ClearCaches() runs in Finish's finally block
        Assert.Single(posArchive.RetainedHostCommits);
        var posCommitted = posArchive.RetainedHostCommits[0].ToList();
        Assert.Equal([posHost1, sharedMarker, posHost2, marker2], posCommitted);

        // 2. GizmoMode.PositionLocal (entity with linked marker)
        var localEntityPlacement = new GizmoPlacementCalculator(transformAdapterFactory: new DictionaryTransformAdapterFactory(posAdapters));
        localEntityPlacement.RefreshSelectedHosts([posHost1]);
        var localEntityGizmos = localEntityPlacement.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(localEntityGizmos);

        var localEntityArchive = new HostTrackingArchiveSession();
        dragSession.Begin(GizmoMode.PositionLocal, localEntityGizmos[0], localEntityPlacement, null, () => [localEntityArchive]);
        dragSession.MarkMovementApplied();
        dragSession.Finish(renderContext: null, () => [localEntityArchive]);
        Assert.Equal([posHost1, sharedMarker], localEntityArchive.RetainedHostCommits[0].ToList());

        // 3. GizmoMode.PositionLocal (BoxTrigPositionGizmo)
        var boxHost = WaveCTestFixtures.CreateTriggerHost("order_local_box", EvilTriggerAsset.Shape.Box, Vector3.Zero);
        var boxAdapter = new MutableTransformAdapter
        {
            Host = boxHost, AssetID = boxHost.AssetID, CanMove = true, HasBoxBounds = true,
            BoxBounds = (new Vector3(-1f, -1f, -1f), new Vector3(1f, 1f, 1f)),
            FallbackBoundingBox = new BoundingBox(new Vector3(-1f, -1f, -1f), new Vector3(1f, 1f, 1f)),
            LinkedMarkerAssetId = sharedMarker.AssetID, LinkedMarkerHost = sharedMarker
        };
        var localBoxPlacement = new GizmoPlacementCalculator(transformAdapterFactory: new DictionaryTransformAdapterFactory(
            new Dictionary<AssetHost, IAssetTransformAdapter>(ReferenceEqualityComparer.Instance) { [boxHost] = boxAdapter }));
        localBoxPlacement.RefreshSelectedHosts([boxHost]);
        var localBoxGizmos = localBoxPlacement.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(localBoxGizmos);
        Assert.IsType<BoxTrigPositionGizmo>(localBoxGizmos[0]);

        var localBoxArchive = new HostTrackingArchiveSession();
        dragSession.Begin(GizmoMode.PositionLocal, localBoxGizmos[0], localBoxPlacement, null, () => [localBoxArchive]);
        dragSession.MarkMovementApplied();
        dragSession.Finish(renderContext: null, () => [localBoxArchive]);
        Assert.Equal([boxHost], localBoxArchive.RetainedHostCommits[0].ToList());

        // 4. GizmoMode.Rotation (rotatable entities followed by cameras, deduplicated)
        var rotHost = AssetHost.FromLegacy(new AssetSIMP("order_rot_1", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var camHost = WaveCTestFixtures.CreateCameraHost("order_rot_cam", Vector3.Zero);
        var rotAdapters = new Dictionary<AssetHost, IAssetTransformAdapter>(ReferenceEqualityComparer.Instance)
        {
            [rotHost] = new MutableTransformAdapter { Host = rotHost, AssetID = rotHost.AssetID, CanRotate = true },
            [camHost] = new MutableTransformAdapter { Host = camHost, AssetID = camHost.AssetID, IsCamera = true }
        };
        var rotPlacement = new GizmoPlacementCalculator(transformAdapterFactory: new DictionaryTransformAdapterFactory(rotAdapters));
        rotPlacement.RefreshSelectedHosts([camHost, rotHost, camHost, rotHost]);
        var rotGizmos = rotPlacement.UpdateActiveGizmos(GizmoMode.Rotation, camPos, out _);
        Assert.NotNull(rotGizmos);

        var rotArchive = new HostTrackingArchiveSession();
        dragSession.Begin(GizmoMode.Rotation, rotGizmos[0], rotPlacement, null, () => [rotArchive]);
        dragSession.MarkMovementApplied();
        dragSession.Finish(renderContext: null, () => [rotArchive]);
        Assert.Equal([rotHost, camHost], rotArchive.RetainedHostCommits[0].ToList());

        // 5. GizmoMode.Scale (scalable entities followed by box targets, deduplicated)
        var scaleHost = AssetHost.FromLegacy(new AssetSIMP("order_scale_1", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var scaleAdapters = new Dictionary<AssetHost, IAssetTransformAdapter>(ReferenceEqualityComparer.Instance)
        {
            [scaleHost] = new MutableTransformAdapter { Host = scaleHost, AssetID = scaleHost.AssetID, CanScale = true },
            [boxHost] = boxAdapter
        };
        var scalePlacement = new GizmoPlacementCalculator(transformAdapterFactory: new DictionaryTransformAdapterFactory(scaleAdapters));
        scalePlacement.RefreshSelectedHosts([boxHost, scaleHost, boxHost, scaleHost]);
        var scaleGizmos = scalePlacement.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(scaleGizmos);

        var scaleArchive = new HostTrackingArchiveSession();
        dragSession.Begin(GizmoMode.Scale, scaleGizmos[0], scalePlacement, null, () => [scaleArchive]);
        dragSession.MarkMovementApplied();
        dragSession.Finish(renderContext: null, () => [scaleArchive]);
        Assert.Equal([scaleHost, boxHost], scaleArchive.RetainedHostCommits[0].ToList());
    }

    [Fact]
    public void GizmoDragSession_CaptureDragDependentHosts_DeduplicatesSharedLinkedMarkersCallbackAndMultiSessionHosts()
    {
        var camPos = new Vector3(0f, 0f, -15f);
        var target1 = AssetHost.FromLegacy(new AssetSIMP("dep_target_1", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var target2 = AssetHost.FromLegacy(new AssetSIMP("dep_target_2", new Vector3(2f, 0f, 0f), AssetTemplate.Null), Platform.GameCube);
        var sharedMarker = AssetHost.FromLegacy(new AssetSIMP("dep_shared_mrkr", new Vector3(4f, 0f, 0f), AssetTemplate.Null), Platform.GameCube);
        var depSfx1 = AssetHost.FromLegacy(new AssetSIMP("dep_sfx_1", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var depSfx2 = AssetHost.FromLegacy(new AssetSIMP("dep_sfx_2", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var depSfx3 = AssetHost.FromLegacy(new AssetSIMP("dep_sfx_3", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);

        var adapters = new Dictionary<AssetHost, IAssetTransformAdapter>(ReferenceEqualityComparer.Instance)
        {
            [target1] = new MutableTransformAdapter
            {
                Host = target1, AssetID = target1.AssetID, CanMove = true,
                LinkedMarkerAssetId = sharedMarker.AssetID, LinkedMarkerHost = sharedMarker
            },
            [target2] = new MutableTransformAdapter
            {
                Host = target2, AssetID = target2.AssetID, CanMove = true,
                LinkedMarkerAssetId = sharedMarker.AssetID, LinkedMarkerHost = sharedMarker
            }
        };

        var placement = new GizmoPlacementCalculator(transformAdapterFactory: new DictionaryTransformAdapterFactory(adapters));
        placement.RefreshSelectedHosts([target1, target2]);
        var gizmos = placement.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
        Assert.NotNull(gizmos);

        // Case A: collectDependentHosts callback emits duplicates, overlap with sharedMarker, and null
        var dragSession = new GizmoDragSession();
        dragSession.Begin(
            GizmoMode.Position,
            gizmos[0],
            placement,
            collectDependentHosts: (_, _, destination) =>
            {
                destination.Add(sharedMarker);
                destination.Add(depSfx1);
                destination.Add(depSfx2);
                destination.Add(depSfx1);
                destination.Add(null);
                destination.Add(sharedMarker);
            });

        Assert.Equal([sharedMarker, depSfx1, depSfx2], dragSession.DragDependentHosts);

        var renderContext = new FakeRenderContext();
        dragSession.RefreshDependentTransforms(renderContext);
        Assert.Equal(3, renderContext.CalculatedTransformAssets.Count);
        Assert.Same(sharedMarker.LegacyAsset, renderContext.CalculatedTransformAssets[0]);
        Assert.Same(depSfx1.LegacyAsset, renderContext.CalculatedTransformAssets[1]);
        Assert.Same(depSfx2.LegacyAsset, renderContext.CalculatedTransformAssets[2]);

        // Case B: multi-session CollectReferencedTransformHosts returns overlapping duplicates across sessions
        var sessionA = new HostTrackingArchiveSession();
        sessionA.DependentHostsToReturn.AddRange([sharedMarker, depSfx1, depSfx2, depSfx1]);
        var sessionB = new HostTrackingArchiveSession();
        sessionB.DependentHostsToReturn.AddRange([depSfx2, depSfx3, sharedMarker, depSfx1]);

        dragSession.Begin(GizmoMode.Position, gizmos[0], placement, null, () => [sessionA, sessionB]);
        Assert.Equal([sharedMarker, depSfx1, depSfx2, depSfx3], dragSession.DragDependentHosts);
    }

    [Fact]
    public void GizmoDragSession_LargeSelectionWithLinkedMarkers_DeduplicatesHostsAndMarkersInOrder()
    {
        const int targetCount = 2000;
        const int uniqueMarkerCount = targetCount / 2;

        var markers = new AssetHost[uniqueMarkerCount];
        for (int i = 0; i < uniqueMarkerCount; i++)
        {
            markers[i] = WaveCTestFixtures.CreateMarkerHost($"large_mrkr_{i}", new Vector3(i, 0f, 0f));
        }

        var targets = new AssetHost[targetCount];
        var adapters = new Dictionary<AssetHost, IAssetTransformAdapter>(targetCount, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < targetCount; i++)
        {
            var host = AssetHost.FromLegacy(
                new AssetSIMP($"large_simp_{i}", new Vector3(i, 1f, 0f), AssetTemplate.Null),
                Platform.GameCube);
            var marker = markers[i / 2];
            targets[i] = host;
            adapters[host] = new MutableTransformAdapter
            {
                Host = host,
                AssetID = host.AssetID,
                CanMove = true,
                Position = new Vector3(i, 1f, 0f),
                FallbackBoundingBox = new BoundingBox(new Vector3(i - 0.5f, 0.5f, -0.5f), new Vector3(i + 0.5f, 1.5f, 0.5f)),
                LinkedMarkerAssetId = marker.AssetID,
                LinkedMarkerHost = marker
            };
        }

        var extraDep = WaveCTestFixtures.CreateSoundFxHost("large_extra_dep", Vector3.Zero);
        var archiveSession = new HostTrackingArchiveSession();
        archiveSession.DependentHostsToReturn.Add(markers[0]);
        archiveSession.DependentHostsToReturn.Add(extraDep);
        archiveSession.DependentHostsToReturn.Add(markers[uniqueMarkerCount - 1]);
        archiveSession.DependentHostsToReturn.Add(extraDep);

        var placement = new GizmoPlacementCalculator(transformAdapterFactory: new DictionaryTransformAdapterFactory(adapters));
        placement.RefreshSelectedHosts(targets);
        var gizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -20f), out _);
        Assert.NotNull(gizmos);

        var dragSession = new GizmoDragSession();
        dragSession.Begin(GizmoMode.Position, gizmos[0], placement, null, () => [archiveSession]);

        Assert.Equal(uniqueMarkerCount + 1, dragSession.DragDependentHosts.Count);
        for (int i = 0; i < uniqueMarkerCount; i++)
            Assert.Same(markers[i], dragSession.DragDependentHosts[i]);
        Assert.Same(extraDep, dragSession.DragDependentHosts[uniqueMarkerCount]);

        dragSession.MarkMovementApplied();
        dragSession.Finish(renderContext: null, () => [archiveSession]);

        Assert.Single(archiveSession.RetainedHostCommits);
        var committed = archiveSession.RetainedHostCommits[0].ToList();
        Assert.Equal(targetCount + uniqueMarkerCount, committed.Count);
        Assert.Equal(committed.Count, new HashSet<AssetHost>(committed, ReferenceEqualityComparer.Instance).Count);

        // Verify deterministic first-seen insertion order: target[0], marker[0], target[1], target[2], marker[1], target[3], ...
        int idx = 0;
        for (int pair = 0; pair < uniqueMarkerCount; pair++)
        {
            Assert.Same(targets[pair * 2], committed[idx++]);
            Assert.Same(markers[pair], committed[idx++]);
            Assert.Same(targets[pair * 2 + 1], committed[idx++]);
        }
    }

    // -------------------------------------------------------------------------
    // 6. Cross-archive linked marker commits in GizmoDragSession.Finish
    // -------------------------------------------------------------------------

    private static (AssetHost TeleportHost, AssetHost MarkerHost, EvilMarkerAsset Marker) CreateLinkedTeleportAndMarkerHosts(
        uint teleportId,
        uint markerId,
        NumVector3 initialPosition)
    {
        var marker = new EvilMarkerAsset
        {
            Id = new AssetId(markerId),
            Name = $"CROSS_MRKR_{markerId:X}",
            Position = initialPosition
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        var teleport = new EvilTeleportDynamicAsset
        {
            Id = new AssetId(teleportId),
            Name = $"CROSS_TP_{teleportId:X}",
            MarkerId = new AssetId(markerId)
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        EvilHopHostLookups.SetMarkerHostLookup(teleportHost, id => id == markerId ? markerHost : null);
        return (teleportHost, markerHost, marker);
    }

    [Theory]
    [InlineData(GizmoMode.Position)]
    [InlineData(GizmoMode.PositionLocal)]
    public void TeleportDynamicAsset_CrossArchiveLinkedMarkerDrag_CommitsBothOwningSessionsAndSkipsUnrelatedSession(GizmoMode mode)
    {
        var (teleportHost, markerHost, marker) = CreateLinkedTeleportAndMarkerHosts(
            teleportId: 0x71000001u,
            markerId: 0x71000002u,
            initialPosition: new NumVector3(1f, 2f, 3f));

        var teleportSession = new FakeArchiveSession { CurrentFilePath = "level.hip" };
        teleportSession.SelectedHostList.Add(teleportHost);
        teleportSession.RegisterAssetId(teleportHost.AssetID);

        var markerSession = new FakeArchiveSession { CurrentFilePath = "level.hop" };
        markerSession.RegisterAssetId(markerHost.AssetID);
        Assert.False(markerSession.HasSelectedAssets);

        var unrelatedSession = new FakeArchiveSession { CurrentFilePath = "boot.hip" };
        unrelatedSession.RegisterAssetId(0x71009999u);
        Assert.False(unrelatedSession.HasSelectedAssets);

        var renderContext = new FakeRenderContext();
        IArchiveSession[] sessions = [teleportSession, markerSession, unrelatedSession];

        var manager = new GizmoManager(
            getSelectedHosts: () => teleportSession.SelectedHosts,
            grid: Vector3.One,
            renderContext: renderContext,
            getArchiveSessions: () => sessions)
        {
            CurrentGizmoMode = mode
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(1f, 2f, -10f), out _);
        Assert.NotNull(gizmos);
        Assert.Equal(3, gizmos.Length);
        Assert.DoesNotContain(gizmos, g => g is BoxTrigPositionGizmo);

        manager.TrySelectGizmo(CreatePickRay(gizmos[0]));
        Assert.True(manager.IsMovingGizmo);

        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 25, deltaY: 0, grid: false);
        Assert.Equal(3.5f, marker.Position.X, 3);
        Assert.Equal(2f, marker.Position.Y, 3);
        Assert.Equal(3f, marker.Position.Z, 3);

        manager.FinishGizmoMovement();
        Assert.False(manager.IsMovingGizmo);

        // Teleport owner (has selected asset) receives one transaction and one commit
        Assert.Equal(1, teleportSession.BeginTransactionCount);
        Assert.Equal(1, teleportSession.EndTransactionCount);
        Assert.Single(teleportSession.HostCommits);
        Assert.False(teleportSession.HostCommits[0].Hard);
        Assert.Contains(teleportHost, teleportSession.HostCommits[0].Hosts);
        Assert.Contains(markerHost, teleportSession.HostCommits[0].Hosts);
        Assert.True(teleportSession.UnsavedChanges);

        // Marker owner (no selected assets, owns moved linked MRKR) also receives one transaction and one commit
        Assert.Equal(1, markerSession.BeginTransactionCount);
        Assert.Equal(1, markerSession.EndTransactionCount);
        Assert.Single(markerSession.HostCommits);
        Assert.False(markerSession.HostCommits[0].Hard);
        Assert.Contains(teleportHost, markerSession.HostCommits[0].Hosts);
        Assert.Contains(markerHost, markerSession.HostCommits[0].Hosts);
        Assert.True(markerSession.UnsavedChanges);

        // Unrelated archive is skipped completely
        Assert.Equal(0, unrelatedSession.BeginTransactionCount);
        Assert.Equal(0, unrelatedSession.EndTransactionCount);
        Assert.Empty(unrelatedSession.HostCommits);
        Assert.False(unrelatedSession.UnsavedChanges);
    }

    [Fact]
    public void TeleportDynamicAsset_SingleArchiveDuplicateAndNullSessions_NeverDoubleCommitsAndSkipsNoOpDrag()
    {
        var (teleportHost, markerHost, _) = CreateLinkedTeleportAndMarkerHosts(
            teleportId: 0x71000011u,
            markerId: 0x71000012u,
            initialPosition: new NumVector3(4f, 5f, 6f));

        // Same archive both has selected assets AND contains the moved linked marker
        var sharedSession = new FakeArchiveSession { CurrentFilePath = "shared.hip" };
        sharedSession.SelectedHostList.Add(teleportHost);
        sharedSession.RegisterAssetId(teleportHost.AssetID);
        sharedSession.RegisterAssetId(markerHost.AssetID);

        var unrelatedSession = new FakeArchiveSession { CurrentFilePath = "unrelated.hip" };
        unrelatedSession.RegisterAssetId(0x71008888u);

        var renderContext = new FakeRenderContext();
        IArchiveSession[] sessionsWithDuplicatesAndNulls = [null, sharedSession, sharedSession, null, unrelatedSession, unrelatedSession];

        var manager = new GizmoManager(
            getSelectedHosts: () => sharedSession.SelectedHosts,
            grid: Vector3.One,
            renderContext: renderContext,
            getArchiveSessions: () => sessionsWithDuplicatesAndNulls)
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(4f, 5f, -10f), out _);
        Assert.NotNull(gizmos);

        // 1. No-op drag without mouse move must still skip transactions and commits
        manager.TrySelectGizmo(CreatePickRay(gizmos[0]));
        Assert.True(manager.IsMovingGizmo);
        manager.FinishGizmoMovement();

        Assert.Equal(0, sharedSession.BeginTransactionCount);
        Assert.Equal(0, sharedSession.EndTransactionCount);
        Assert.Empty(sharedSession.HostCommits);
        Assert.False(sharedSession.UnsavedChanges);

        // 2. Actual drag must commit sharedSession exactly once despite owning both hosts and appearing twice in sessions
        manager.TrySelectGizmo(CreatePickRay(gizmos[0]));
        Assert.True(manager.IsMovingGizmo);
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 15, deltaY: 0, grid: false);
        manager.FinishGizmoMovement();

        Assert.Equal(1, sharedSession.BeginTransactionCount);
        Assert.Equal(1, sharedSession.EndTransactionCount);
        Assert.Single(sharedSession.HostCommits);
        Assert.Contains(teleportHost, sharedSession.HostCommits[0].Hosts);
        Assert.Contains(markerHost, sharedSession.HostCommits[0].Hosts);
        Assert.True(sharedSession.UnsavedChanges);

        Assert.Equal(0, unrelatedSession.BeginTransactionCount);
        Assert.Equal(0, unrelatedSession.EndTransactionCount);
        Assert.Empty(unrelatedSession.HostCommits);
        Assert.False(unrelatedSession.UnsavedChanges);
    }
}
