using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class GizmoDragSessionLifecycleTests
{
    private sealed class FaultingArchiveSession : IArchiveSession
    {
        private readonly HashSet<uint> assetIds = [];

        public List<AssetHost> SelectedHostList { get; } = [];
        public List<AssetHost> DependentHostsToReturn { get; } = [];
        public int BeginTransactionCount { get; private set; }
        public int EndTransactionCount { get; private set; }
        public int CommitCount { get; private set; }
        public Exception BeginTransactionException { get; set; }
        public Exception CommitException { get; set; }
        public Exception EndTransactionException { get; set; }

        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath { get; set; } = "fault.hip";
        public string LevelName { get; set; } = "FAULT";
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public bool AutoLayers { get; set; }
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets => SelectedHostList.Count > 0;
        public int SelectedLayerIndex { get; set; }
        public IEnumerable<Asset> Assets => [];
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<Asset> SelectedAssets => [];
        public IEnumerable<AssetHost> SelectedHosts => SelectedHostList;
        public IEnumerable<uint> SelectedAssetIDs => SelectedHostList.Select(h => h.AssetID);
        public Archive OwnedArchive { get; set; }

        public void RegisterAssetId(uint assetId) => assetIds.Add(assetId);
        public bool ContainsAsset(uint assetID) => assetIds.Contains(assetID);
        public bool ContainsAsset(Asset asset) => asset != null && assetIds.Contains(asset.assetID);
        public bool IsSameArchive(Archive other) => OwnedArchive != null && ReferenceEquals(OwnedArchive, other);

        public void BeginTransaction()
        {
            BeginTransactionCount++;
            if (BeginTransactionException != null)
                throw BeginTransactionException;
        }

        public void EndTransaction()
        {
            EndTransactionCount++;
            if (EndTransactionException != null)
                throw EndTransactionException;
        }

        public IDisposable BeginTransactionScope() => new DummyDisposable();

        public void CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard)
        {
            CommitCount++;
            if (CommitException != null)
                throw CommitException;
        }

        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard)
        {
            CommitCount++;
            if (CommitException != null)
                throw CommitException;
        }

        public void CollectReferencedTransformAssets(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<Asset> destination)
        {
        }

        public void CollectReferencedTransformHosts(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<AssetHost> destination)
        {
            foreach (var dep in DependentHostsToReturn)
                destination.Add(dep);
        }

        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }

        private sealed class DummyDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }

    private static (GizmoPlacementCalculator Placement, AssetSIMP Simp, AssetHost Host) CreateSingleSimpPlacement(
        string name,
        Vector3 position,
        Vector3 rotationEuler = default,
        Vector3? scale = null)
    {
        var simp = new AssetSIMP(name, position, AssetTemplate.Null)
        {
            Yaw = rotationEuler.X,
            Pitch = rotationEuler.Y,
            Roll = rotationEuler.Z,
            ScaleX = scale?.X ?? 1f,
            ScaleY = scale?.Y ?? 1f,
            ScaleZ = scale?.Z ?? 1f
        };

        var placement = new GizmoPlacementCalculator();
        placement.RefreshSelectedAssets([simp]);
        return (placement, simp, placement.SelectedHosts[0]);
    }

    [Fact]
    public void Begin_ReentrantCall_DeselectsPreviousGizmoResetsStateAndReplacesSnapshots()
    {
        var (placement, _, host) = CreateSingleSimpPlacement(
            "reentrant_simp",
            new Vector3(1f, 2f, 3f),
            new Vector3(15f, 30f, 45f));

        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(1f, 2f, -10f), out _);
        Assert.NotNull(posGizmos);
        var firstGizmo = posGizmos[0];

        var session = new GizmoDragSession();
        session.Begin(GizmoMode.Position, firstGizmo, placement);
        session.TotalDistanceMoved = new Vector3(5f, 0f, 0f);
        session.TotalScaleDistanceMoved = new Vector3(2f, 0f, 0f);
        session.TotalBoxScaleDistanceMoved = new Vector3(3f, 0f, 0f);
        session.MarkMovementApplied();

        Assert.True(session.IsActive);
        Assert.True(firstGizmo.isSelected);
        Assert.True(session.HasAppliedMovement);
        Assert.True(session.HasAccumulatedDelta);
        Assert.Single(session.OriginalPositions);

        var rotGizmos = placement.UpdateActiveGizmos(GizmoMode.Rotation, new Vector3(1f, 2f, -10f), out _);
        Assert.NotNull(rotGizmos);
        var secondGizmo = rotGizmos[0];

        // Re-entrant Begin without calling Finish first
        session.Begin(GizmoMode.Rotation, secondGizmo, placement);

        Assert.False(firstGizmo.isSelected);
        Assert.True(secondGizmo.isSelected);
        Assert.True(session.IsActive);
        Assert.Same(secondGizmo, session.ActiveGizmo);
        Assert.Equal(GizmoMode.Rotation, session.ActiveMode);
        Assert.False(session.HasAppliedMovement);
        Assert.False(session.HasAccumulatedDelta);
        Assert.Equal(Vector3.Zero, session.TotalDistanceMoved);
        Assert.Equal(Vector3.Zero, session.TotalScaleDistanceMoved);
        Assert.Equal(Vector3.Zero, session.TotalBoxScaleDistanceMoved);
        Assert.Empty(session.OriginalPositions);
        Assert.Empty(session.CurrentlyMoving);
        Assert.Single(session.CurrentlyRotating);
        Assert.Equal(new Vector3(15f, 30f, 45f), session.OriginalRotationEulers[host]);
    }

    [Theory]
    [InlineData(GizmoMode.None)]
    [InlineData(GizmoMode.Cycle)]
    [InlineData((GizmoMode)999)]
    public void Begin_UnsupportedModeWhileActive_PreservesActiveSessionAndCaches(GizmoMode invalidMode)
    {
        var (placement, _, host) = CreateSingleSimpPlacement("invalid_mode_simp", new Vector3(4f, 5f, 6f));
        var depHost = AssetHost.FromLegacy(new AssetSFX("invalid_mode_dep", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null), Platform.GameCube);

        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(4f, 5f, -10f), out _);
        Assert.NotNull(posGizmos);
        var activeGizmo = posGizmos[0];
        var otherGizmo = posGizmos[1];

        var session = new GizmoDragSession();
        session.Begin(
            GizmoMode.Position,
            activeGizmo,
            placement,
            collectDependentHosts: (_, _, dest) => dest.Add(depHost));
        session.TotalDistanceMoved = new Vector3(2f, 0f, 0f);
        session.MarkMovementApplied();

        // Attempt Begin with unsupported mode
        session.Begin(invalidMode, otherGizmo, placement);

        Assert.True(session.IsActive);
        Assert.Same(activeGizmo, session.ActiveGizmo);
        Assert.True(activeGizmo.isSelected);
        Assert.False(otherGizmo.isSelected);
        Assert.Equal(GizmoMode.Position, session.ActiveMode);
        Assert.True(session.HasAppliedMovement);
        Assert.True(session.HasAccumulatedDelta);
        Assert.Equal(new Vector3(2f, 0f, 0f), session.TotalDistanceMoved);
        Assert.Single(session.CurrentlyMoving);
        Assert.Equal(new Vector3(4f, 5f, 6f), session.OriginalPositions[host]);
        Assert.Single(session.DragDependentHosts);
        Assert.Same(depHost, session.DragDependentHosts[0]);
    }

    [Fact]
    public void Begin_NullInputsWhileActive_PreservesActiveSessionAndCaches()
    {
        var (placement, _, host) = CreateSingleSimpPlacement("null_input_simp", new Vector3(7f, 8f, 9f));
        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(7f, 8f, -10f), out _);
        Assert.NotNull(posGizmos);
        var activeGizmo = posGizmos[0];

        var session = new GizmoDragSession();
        session.Begin(GizmoMode.Position, activeGizmo, placement);
        session.MarkMovementApplied();

        session.Begin(GizmoMode.Position, gizmo: null, placement);
        session.Begin(GizmoMode.Position, activeGizmo, placement: null);

        Assert.True(session.IsActive);
        Assert.Same(activeGizmo, session.ActiveGizmo);
        Assert.True(activeGizmo.isSelected);
        Assert.True(session.HasAppliedMovement);
        Assert.Equal(new Vector3(7f, 8f, 9f), session.OriginalPositions[host]);
    }

    [Theory]
    [InlineData(GizmoMode.None)]
    [InlineData(GizmoMode.Cycle)]
    public void Begin_UnsupportedModeWhenInactive_LeavesSessionInactiveAndGizmoUnselected(GizmoMode invalidMode)
    {
        var (placement, _, _) = CreateSingleSimpPlacement("inactive_invalid_simp", Vector3.Zero);
        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(posGizmos);
        var gizmo = posGizmos[0];

        var session = new GizmoDragSession();
        session.Begin(invalidMode, gizmo, placement);

        Assert.False(session.IsActive);
        Assert.Null(session.ActiveGizmo);
        Assert.Equal(GizmoMode.None, session.ActiveMode);
        Assert.False(gizmo.isSelected);
        Assert.Empty(session.OriginalPositions);
        Assert.Empty(session.CurrentlyMoving);
    }

    [Fact]
    public void Finish_BeginTransactionFailsOnMiddleArchive_EndsOnlyOpenedArchivesClearsCachesAndRethrows()
    {
        var (placement, _, host) = CreateSingleSimpPlacement("begin_fail_simp", new Vector3(1f, 2f, 3f));
        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(1f, 2f, -10f), out _);
        Assert.NotNull(posGizmos);

        var beginFailure = new InvalidOperationException("archive1 begin failed");
        var archive0 = new FaultingArchiveSession { CurrentFilePath = "a0.hip" };
        archive0.SelectedHostList.Add(host);
        var archive1 = new FaultingArchiveSession { CurrentFilePath = "a1.hip", BeginTransactionException = beginFailure };
        archive1.SelectedHostList.Add(host);
        var archive2 = new FaultingArchiveSession { CurrentFilePath = "a2.hip" };
        archive2.SelectedHostList.Add(host);

        var session = new GizmoDragSession();
        session.Begin(GizmoMode.Position, posGizmos[0], placement);
        session.MarkMovementApplied();

        var thrown = Assert.Throws<InvalidOperationException>(
            (Action)(() => session.Finish(renderContext: null, () => [archive0, archive1, archive2])));

        Assert.Same(beginFailure, thrown);
        Assert.Equal(1, archive0.BeginTransactionCount);
        Assert.Equal(1, archive0.EndTransactionCount);
        Assert.Equal(0, archive0.CommitCount);

        Assert.Equal(1, archive1.BeginTransactionCount);
        Assert.Equal(0, archive1.EndTransactionCount);
        Assert.Equal(0, archive1.CommitCount);

        Assert.Equal(0, archive2.BeginTransactionCount);
        Assert.Equal(0, archive2.EndTransactionCount);
        Assert.Equal(0, archive2.CommitCount);

        Assert.False(session.IsActive);
        Assert.False(posGizmos[0].isSelected);
        Assert.Empty(session.CurrentlyMoving);
        Assert.Empty(session.OriginalPositions);
        Assert.Empty(session.DragDependentHosts);
    }

    [Fact]
    public void Finish_SingleEndTransactionFailure_ClosesAllOpenedArchivesAndPreservesSingleException()
    {
        var (placement, _, host) = CreateSingleSimpPlacement("single_end_fail_simp", Vector3.Zero);
        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(posGizmos);

        var endFailure = new InvalidOperationException("archive0 end failed");
        var archive0 = new FaultingArchiveSession { CurrentFilePath = "a0.hip", EndTransactionException = endFailure };
        archive0.SelectedHostList.Add(host);
        var archive1 = new FaultingArchiveSession { CurrentFilePath = "a1.hip" };
        archive1.SelectedHostList.Add(host);
        var archive2 = new FaultingArchiveSession { CurrentFilePath = "a2.hip" };
        archive2.SelectedHostList.Add(host);

        var session = new GizmoDragSession();
        session.Begin(GizmoMode.Position, posGizmos[0], placement);
        session.MarkMovementApplied();

        var thrown = Assert.Throws<InvalidOperationException>(
            (Action)(() => session.Finish(renderContext: null, () => [archive0, archive1, archive2])));

        Assert.Same(endFailure, thrown);
        Assert.Equal(1, archive0.EndTransactionCount);
        Assert.Equal(1, archive1.EndTransactionCount);
        Assert.Equal(1, archive2.EndTransactionCount);
        Assert.Empty(session.CurrentlyMoving);
        Assert.Empty(session.OriginalPositions);
    }

    [Fact]
    public void Finish_MultipleEndTransactionFailures_ClosesAllOpenedArchivesAndThrowsAggregateException()
    {
        var (placement, _, host) = CreateSingleSimpPlacement("multi_end_fail_simp", Vector3.Zero);
        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(posGizmos);

        var endFailure0 = new InvalidOperationException("archive0 end failed");
        var endFailure2 = new InvalidOperationException("archive2 end failed");
        var archive0 = new FaultingArchiveSession { CurrentFilePath = "a0.hip", EndTransactionException = endFailure0 };
        archive0.SelectedHostList.Add(host);
        var archive1 = new FaultingArchiveSession { CurrentFilePath = "a1.hip" };
        archive1.SelectedHostList.Add(host);
        var archive2 = new FaultingArchiveSession { CurrentFilePath = "a2.hip", EndTransactionException = endFailure2 };
        archive2.SelectedHostList.Add(host);

        var session = new GizmoDragSession();
        session.Begin(GizmoMode.Position, posGizmos[0], placement);
        session.MarkMovementApplied();

        var aggregate = Assert.Throws<AggregateException>(
            (Action)(() => session.Finish(renderContext: null, () => [archive0, archive1, archive2])));

        Assert.Equal(2, aggregate.InnerExceptions.Count);
        Assert.Same(endFailure0, aggregate.InnerExceptions[0]);
        Assert.Same(endFailure2, aggregate.InnerExceptions[1]);
        Assert.Equal(1, archive0.EndTransactionCount);
        Assert.Equal(1, archive1.EndTransactionCount);
        Assert.Equal(1, archive2.EndTransactionCount);
        Assert.Empty(session.CurrentlyMoving);
        Assert.Empty(session.OriginalPositions);
    }

    [Fact]
    public void Finish_CommitAndEndTransactionBothFail_ClosesAllOpenedArchivesAndThrowsAggregateException()
    {
        var (placement, _, host) = CreateSingleSimpPlacement("commit_and_end_fail_simp", Vector3.Zero);
        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(posGizmos);

        var commitFailure = new InvalidOperationException("archive1 commit failed");
        var endFailure0 = new InvalidOperationException("archive0 end failed");
        var archive0 = new FaultingArchiveSession { CurrentFilePath = "a0.hip", EndTransactionException = endFailure0 };
        archive0.SelectedHostList.Add(host);
        var archive1 = new FaultingArchiveSession { CurrentFilePath = "a1.hip", CommitException = commitFailure };
        archive1.SelectedHostList.Add(host);
        var archive2 = new FaultingArchiveSession { CurrentFilePath = "a2.hip" };
        archive2.SelectedHostList.Add(host);

        var session = new GizmoDragSession();
        session.Begin(GizmoMode.Position, posGizmos[0], placement);
        session.MarkMovementApplied();

        var aggregate = Assert.Throws<AggregateException>(
            (Action)(() => session.Finish(renderContext: null, () => [archive0, archive1, archive2])));

        Assert.Equal(2, aggregate.InnerExceptions.Count);
        Assert.Same(commitFailure, aggregate.InnerExceptions[0]);
        Assert.Same(endFailure0, aggregate.InnerExceptions[1]);
        Assert.Equal(1, archive0.EndTransactionCount);
        Assert.Equal(1, archive1.EndTransactionCount);
        Assert.Equal(1, archive2.EndTransactionCount);
        Assert.Empty(session.CurrentlyMoving);
        Assert.Empty(session.OriginalPositions);
    }

    [Fact]
    public void Finish_BeginTransactionAndEarlierEndTransactionBothFail_EndsOnlyOpenedArchivesAndThrowsAggregateException()
    {
        var (placement, _, host) = CreateSingleSimpPlacement("begin_and_end_fail_simp", Vector3.Zero);
        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(posGizmos);

        var beginFailure2 = new InvalidOperationException("archive2 begin failed");
        var endFailure0 = new InvalidOperationException("archive0 end failed");
        var archive0 = new FaultingArchiveSession { CurrentFilePath = "a0.hip", EndTransactionException = endFailure0 };
        archive0.SelectedHostList.Add(host);
        var archive1 = new FaultingArchiveSession { CurrentFilePath = "a1.hip" };
        archive1.SelectedHostList.Add(host);
        var archive2 = new FaultingArchiveSession { CurrentFilePath = "a2.hip", BeginTransactionException = beginFailure2 };
        archive2.SelectedHostList.Add(host);

        var session = new GizmoDragSession();
        session.Begin(GizmoMode.Position, posGizmos[0], placement);
        session.MarkMovementApplied();

        var aggregate = Assert.Throws<AggregateException>(
            (Action)(() => session.Finish(renderContext: null, () => [archive0, archive1, archive2])));

        Assert.Equal(2, aggregate.InnerExceptions.Count);
        Assert.Same(beginFailure2, aggregate.InnerExceptions[0]);
        Assert.Same(endFailure0, aggregate.InnerExceptions[1]);
        Assert.Equal(1, archive0.EndTransactionCount);
        Assert.Equal(1, archive1.EndTransactionCount);
        Assert.Equal(0, archive2.EndTransactionCount);
        Assert.Empty(session.CurrentlyMoving);
        Assert.Empty(session.OriginalPositions);
    }

    [Fact]
    public void Begin_PopulatesSeparatedSnapshotMapsPerModeAndDrivesTransformEngine()
    {
        var initialPos = new Vector3(3f, 4f, 5f);
        var initialRot = new Vector3(10f, 20f, 30f);
        var initialScale = new Vector3(2f, 3f, 4f);
        var (placement, simp, host) = CreateSingleSimpPlacement("snapshot_maps_simp", initialPos, initialRot, initialScale);
        var engine = new GizmoTransformEngine();
        var session = new GizmoDragSession();

        // 1. Position mode -> OriginalPositions only
        var posGizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(3f, 4f, -10f), out _);
        Assert.NotNull(posGizmos);
        session.Begin(GizmoMode.Position, posGizmos[0], placement);
        Assert.Equal(initialPos, session.OriginalPositions[host]);
        Assert.Empty(session.OriginalRotationEulers);
        Assert.Empty(session.OriginalScales);
        session.Finish(renderContext: null, getArchiveSessions: null);

        // 2. Rotation mode -> OriginalRotationEulers + OriginalRotationMatrices only (and single-axis rotation works)
        var rotGizmos = placement.UpdateActiveGizmos(GizmoMode.Rotation, new Vector3(3f, 4f, -10f), out _);
        Assert.NotNull(rotGizmos);
        session.Begin(GizmoMode.Rotation, rotGizmos[0], placement);
        Assert.Empty(session.OriginalPositions);
        Assert.Equal(initialRot, session.OriginalRotationEulers[host]);
        Assert.True(session.OriginalRotationMatrices.ContainsKey(host));
        Assert.Empty(session.OriginalScales);

        Assert.True(engine.ApplyMouseMove(
            session,
            Matrix.Identity,
            deltaX: 15,
            deltaY: 0,
            grid: false,
            Vector3.One,
            rotationLocalAxis: false,
            renderContext: null));
        Assert.Equal(25f, (float)simp.Yaw, 3);
        session.Finish(renderContext: null, getArchiveSessions: null);

        // 3. Scale mode -> OriginalScales only (and scale transform works)
        var scaleGizmos = placement.UpdateActiveGizmos(GizmoMode.Scale, new Vector3(3f, 4f, -10f), out _);
        Assert.NotNull(scaleGizmos);
        session.Begin(GizmoMode.Scale, scaleGizmos[0], placement);
        Assert.Empty(session.OriginalPositions);
        Assert.Empty(session.OriginalRotationEulers);
        Assert.Equal(initialScale, session.OriginalScales[host]);

        Assert.True(engine.ApplyMouseMove(
            session,
            Matrix.Identity,
            deltaX: 40,
            deltaY: 0,
            grid: false,
            Vector3.One,
            rotationLocalAxis: false,
            renderContext: null));
        Assert.NotEqual(initialScale.X, (float)simp.ScaleX);
        session.Finish(renderContext: null, getArchiveSessions: null);
    }
}
