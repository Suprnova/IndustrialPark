using EvilHop;
using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

[Collection("SceneStateDefault")]
public class GizmoPlacementStrategyTests
{
    private sealed class CountingFakeTransformAdapter : IAssetTransformAdapter
    {
        private Vector3 position;
        private Vector3 rotationEulerDegrees;
        private Vector3 scale = Vector3.One;
        private (Vector3 Minimum, Vector3 Maximum) boxBounds;
        private (Vector3 Forward, Vector3 Up, Vector3 Left) cameraOrientation = (Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX);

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
        public BoundingBox FallbackBoundingBox { get; set; } = new(new Vector3(-1f), new Vector3(1f));

        public int GetRotationMatrixCalls { get; private set; }
        public int RotationEulerReads { get; private set; }
        public int ScaleReads { get; private set; }
        public int BoxBoundsReads { get; private set; }
        public int CameraOrientationReads { get; private set; }
        public int FallbackBoundingBoxCalls { get; private set; }
        public int RefreshAttachmentStateCalls { get; private set; }

        public void ResetCounts()
        {
            GetRotationMatrixCalls = 0;
            RotationEulerReads = 0;
            ScaleReads = 0;
            BoxBoundsReads = 0;
            CameraOrientationReads = 0;
            FallbackBoundingBoxCalls = 0;
            RefreshAttachmentStateCalls = 0;
        }

        public Vector3 Position
        {
            get => position;
            set => position = value;
        }

        public Vector3 RotationEulerDegrees
        {
            get
            {
                RotationEulerReads++;
                return rotationEulerDegrees;
            }
            set => rotationEulerDegrees = value;
        }

        public Vector3 Scale
        {
            get
            {
                ScaleReads++;
                return scale;
            }
            set => scale = value;
        }

        public (Vector3 Minimum, Vector3 Maximum) BoxBounds
        {
            get
            {
                BoxBoundsReads++;
                return boxBounds;
            }
            set => boxBounds = value;
        }

        public void SetCameraOrientation(Vector3 forward, Vector3 up, Vector3 left)
        {
            cameraOrientation = (forward, up, left);
        }

        public Vector3 GetScaleGizmoPosition() => position;

        public Matrix GetRotationMatrix()
        {
            GetRotationMatrixCalls++;
            if (IsCamera)
                return CameraOrientationMath.GetRotationMatrix(cameraOrientation.Forward, cameraOrientation.Up);
            if (CanRotate)
                return GizmoPlacementCalculator.GetRotationMatrix(rotationEulerDegrees.X, rotationEulerDegrees.Y, rotationEulerDegrees.Z);
            return Matrix.Identity;
        }

        public (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation()
        {
            CameraOrientationReads++;
            return cameraOrientation;
        }

        public void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees) { }
        public void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB) { }
        public void SetTriggerMinimumAxis(GizmoType axis, float value) { }
        public void SetTriggerMinimum(Vector3 value) { }

        public BoundingBox GetFallbackBoundingBox()
        {
            FallbackBoundingBoxCalls++;
            return FallbackBoundingBox;
        }

        public void RefreshAttachmentState()
        {
            RefreshAttachmentStateCalls++;
        }
    }

    private sealed class DictionaryAdapterFactory(Dictionary<AssetHost, IAssetTransformAdapter> map) : IAssetTransformAdapterFactory
    {
        public IAssetTransformAdapter CreateTransformAdapter(AssetHost host) =>
            host != null && map.TryGetValue(host, out var adapter) ? adapter : null;
    }

    private static Ray CreatePickRay(GizmoBase gizmo)
    {
        if (gizmo is RotationGizmo)
        {
            float diag = 3f / MathF.Sqrt(2f);
            return new Ray(gizmo.Position + new Vector3(diag, 5f, diag), new Vector3(0f, -1f, 0f));
        }

        Vector3 offset = gizmo.Type is GizmoType.Z or GizmoType.MinZ or GizmoType.ScaleZ
            ? new Vector3(-10f, 0f, 0f)
            : new Vector3(0f, 0f, -10f);
        Vector3 origin = gizmo.Position + offset;
        return new Ray(origin, Vector3.Normalize(gizmo.Position - origin));
    }

    private static AssetHost CreateEvilHopSfxHost(uint id, string name, bool positional, bool playFromEntity, uint attachId, NumVector3 position)
    {
        var sfx = new SoundFXAsset
        {
            Id = new AssetId(id),
            Name = name,
            Positional = positional,
            PlayFromEntity = playFromEntity,
            AttachId = new AssetId(attachId),
            Position = position,
            InnerRadius = 5f,
            OuterRadius = 10f
        };
        return AssetHost.FromEvilHop(sfx, GameVersion.BFBB, Platform.GameCube);
    }

    [Fact]
    public void IdleFrames_InRotationScaleAndPositionLocalModes_ExecuteZeroGetRotationMatrixCalls()
    {
        var host = AssetHost.FromLegacy(new AssetSIMP("idle_rot_simp", new Vector3(2f, 3f, 4f), AssetTemplate.Null), Platform.GameCube);
        var adapter = new CountingFakeTransformAdapter
        {
            Host = host,
            AssetID = host.AssetID,
            CanMove = true,
            CanRotate = true,
            CanScale = true,
            Position = new Vector3(2f, 3f, 4f),
            RotationEulerDegrees = new Vector3(15f, 30f, 45f),
            Scale = new Vector3(1f, 2f, 3f)
        };

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter> { [host] = adapter });
        var calculator = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        calculator.RefreshSelectedHosts([host]);

        var camPos = new Vector3(2f, 3f, -15f);

        // 1. Rotation mode (entity)
        adapter.ResetCounts();
        var rotGizmos = calculator.UpdateActiveGizmos(GizmoMode.Rotation, camPos, out bool sortRot);
        Assert.NotNull(rotGizmos);
        Assert.False(sortRot);
        Assert.Equal(1, adapter.GetRotationMatrixCalls);

        adapter.ResetCounts();
        for (int i = 0; i < 5; i++)
            Assert.Same(rotGizmos, calculator.UpdateActiveGizmos(GizmoMode.Rotation, camPos, out _));
        Assert.Equal(0, adapter.GetRotationMatrixCalls);

        // External Euler rotation edit invalidates cache and calls GetRotationMatrix once
        adapter.RotationEulerDegrees = new Vector3(90f, 10f, 5f);
        var updatedRot = calculator.UpdateActiveGizmos(GizmoMode.Rotation, camPos, out _);
        Assert.NotNull(updatedRot);
        Assert.Equal(1, adapter.GetRotationMatrixCalls);

        // 2. Scale mode (rotatable scalable)
        adapter.ResetCounts();
        var scaleGizmos = calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(scaleGizmos);
        Assert.Equal(1, adapter.GetRotationMatrixCalls);

        adapter.ResetCounts();
        for (int i = 0; i < 5; i++)
            Assert.Same(scaleGizmos, calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _));
        Assert.Equal(0, adapter.GetRotationMatrixCalls);

        // External Euler rotation edit invalidates Scale cache and recomputes once
        adapter.RotationEulerDegrees = new Vector3(120f, 0f, 0f);
        Assert.NotNull(calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _));
        Assert.Equal(1, adapter.GetRotationMatrixCalls);

        // 3. PositionLocal mode (entity)
        adapter.ResetCounts();
        var localGizmos = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(localGizmos);
        Assert.Equal(1, adapter.GetRotationMatrixCalls);

        adapter.ResetCounts();
        for (int i = 0; i < 5; i++)
            Assert.Same(localGizmos, calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
        Assert.Equal(0, adapter.GetRotationMatrixCalls);

        // External Euler rotation edit invalidates PositionLocal cache and recomputes once
        adapter.RotationEulerDegrees = new Vector3(180f, 25f, 0f);
        Assert.NotNull(calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
        Assert.Equal(1, adapter.GetRotationMatrixCalls);
    }

    [Fact]
    public void IdleFrames_CameraInRotationAndPositionLocalModes_ZeroGetRotationMatrixAndInvalidatesOnOrientationEdit()
    {
        var camHost = AssetHost.FromLegacy(new AssetCAM("idle_cam", new Vector3(0f, 5f, 0f), AssetTemplate.Null), Platform.GameCube);
        var camAdapter = new CountingFakeTransformAdapter
        {
            Host = camHost,
            AssetID = camHost.AssetID,
            CanMove = true,
            IsCamera = true,
            CanRotate = false,
            Position = new Vector3(0f, 5f, 0f)
        };
        camAdapter.SetCameraOrientation(new Vector3(0f, 0f, 1f), new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f));

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter> { [camHost] = camAdapter });
        var calculator = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        calculator.RefreshSelectedHosts([camHost]);

        var camPos = new Vector3(0f, 5f, -15f);

        // Rotation mode
        camAdapter.ResetCounts();
        var rotGizmos = calculator.UpdateActiveGizmos(GizmoMode.Rotation, camPos, out _);
        Assert.NotNull(rotGizmos);
        Assert.Equal(1, camAdapter.GetRotationMatrixCalls);
        Matrix initialMatrix = rotGizmos[0].Rotation;

        camAdapter.ResetCounts();
        for (int i = 0; i < 4; i++)
            Assert.Same(rotGizmos, calculator.UpdateActiveGizmos(GizmoMode.Rotation, camPos, out _));
        Assert.Equal(0, camAdapter.GetRotationMatrixCalls);
        Assert.True(camAdapter.CameraOrientationReads > 0);

        // External camera orientation edit invalidates cache and updates rotation matrix
        camAdapter.SetCameraOrientation(new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, -1f));
        var updatedRot = calculator.UpdateActiveGizmos(GizmoMode.Rotation, camPos, out _);
        Assert.NotNull(updatedRot);
        Assert.Equal(1, camAdapter.GetRotationMatrixCalls);
        Assert.NotEqual(initialMatrix, updatedRot[0].Rotation);

        // PositionLocal mode with camera
        camAdapter.ResetCounts();
        var localGizmos = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(localGizmos);
        Assert.Equal(1, camAdapter.GetRotationMatrixCalls);

        camAdapter.ResetCounts();
        Assert.Same(localGizmos, calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
        Assert.Equal(0, camAdapter.GetRotationMatrixCalls);
    }

    [Fact]
    public void SingleTargetPositionMode_IdleFrames_SkipRotationScaleAndBoxBoundsReads()
    {
        var host = AssetHost.FromLegacy(new AssetSIMP("single_pos_fast", new Vector3(4f, 5f, 6f), AssetTemplate.Null), Platform.GameCube);
        var adapter = new CountingFakeTransformAdapter
        {
            Host = host,
            AssetID = host.AssetID,
            CanMove = true,
            CanRotate = true,
            CanScale = true,
            HasBoxBounds = true,
            Position = new Vector3(4f, 5f, 6f),
            RotationEulerDegrees = new Vector3(10f, 20f, 30f),
            Scale = new Vector3(2f, 2f, 2f),
            BoxBounds = (new Vector3(3f, 4f, 5f), new Vector3(5f, 6f, 7f))
        };

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter> { [host] = adapter });
        var calculator = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        calculator.RefreshSelectedHosts([host]);

        var camPos = new Vector3(4f, 5f, -10f);

        adapter.ResetCounts();
        var initialGizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
        Assert.NotNull(initialGizmos);
        Assert.Equal(0, adapter.RotationEulerReads);
        Assert.Equal(0, adapter.ScaleReads);
        Assert.Equal(0, adapter.BoxBoundsReads);
        Assert.Equal(0, adapter.GetRotationMatrixCalls);
        Assert.Equal(0, adapter.FallbackBoundingBoxCalls);

        Ray oldRay = CreatePickRay(initialGizmos[0]);
        Assert.Same(initialGizmos[0], GizmoPlacementCalculator.GetIntersectedGizmo(calculator.GetSelectableGizmos(GizmoMode.Position), oldRay));

        // Idle frames must not read RotationEulerDegrees, Scale, or BoxBounds
        adapter.ResetCounts();
        for (int i = 0; i < 5; i++)
            Assert.Same(initialGizmos, calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
        Assert.Equal(0, adapter.RotationEulerReads);
        Assert.Equal(0, adapter.ScaleReads);
        Assert.Equal(0, adapter.BoxBoundsReads);
        Assert.Equal(0, adapter.GetRotationMatrixCalls);
        Assert.Equal(0, adapter.FallbackBoundingBoxCalls);

        // External position edit invalidates single-target cache and updates ray picking
        adapter.Position = new Vector3(40f, 5f, 6f);
        var updatedGizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
        Assert.NotNull(updatedGizmos);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(calculator.GetSelectableGizmos(GizmoMode.Position), oldRay));
        Assert.Same(updatedGizmos[0], GizmoPlacementCalculator.GetIntersectedGizmo(calculator.GetSelectableGizmos(GizmoMode.Position), CreatePickRay(updatedGizmos[0])));
    }

    [Fact]
    public void EvilHopSoundFXAsset_IdleValidation_AvoidsAttachLookupsAndInvalidatesOnFlagEditsAndExplicitRefresh()
    {
        const uint attachTargetId = 0x55550001u;
        var sfxHost = CreateEvilHopSfxHost(
            id: 0x55550002u,
            name: "EVIL_SFX_ATTACH",
            positional: true,
            playFromEntity: true,
            attachId: attachTargetId,
            position: new NumVector3(10f, 0f, 0f));
        var sfx = (SoundFXAsset)sfxHost.EvilHopAsset;

        int attachLookupCalls = 0;
        NumVector3? resolvedAttachPosition = null; // initially unresolved -> CanMove is true
        EvilHopHostLookups.SetAttachPositionLookup(sfxHost, id =>
        {
            attachLookupCalls++;
            return id == attachTargetId ? resolvedAttachPosition : null;
        });

        try
        {
            var calculator = new GizmoPlacementCalculator();
            calculator.RefreshSelectedHosts([sfxHost]);
            Assert.Single(calculator.SelectedMovableTargets);
            Assert.Equal(1, attachLookupCalls); // resolved once during selection categorization

            var camPos = new Vector3(10f, 0f, -15f);
            var gizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
            Assert.NotNull(gizmos);
            Assert.Equal(1, attachLookupCalls); // reused cached attachment resolution

            // Idle frames must execute ZERO EvilHopHostLookups.TryGetAttachPosition calls
            for (int i = 0; i < 5; i++)
                Assert.Same(gizmos, calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(1, attachLookupCalls);

            // External edit: Positional true -> false invalidates cache and hides gizmo
            sfx.Positional = false;
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(1, attachLookupCalls);

            // External edit: Positional false -> true, PlayFromEntity true -> false restores gizmo without attach lookup
            sfx.Positional = true;
            sfx.PlayFromEntity = false;
            var restoredGizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
            Assert.NotNull(restoredGizmos);
            Assert.Equal(1, attachLookupCalls);

            // Register an actual attached entity position and enable PlayFromEntity with a new AttachId
            resolvedAttachPosition = new NumVector3(50f, 2f, 0f);
            sfx.PlayFromEntity = true;
            // AttachId unchanged, still cached as unresolved until InvalidatePlacementCache or AttachId edit
            Assert.NotNull(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(1, attachLookupCalls);

            // Explicit InvalidatePlacementCache refreshes attachment resolution -> now attached -> CanMove becomes false
            calculator.InvalidatePlacementCache();
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(2, attachLookupCalls);

            // Scale mode on attached SoundFXAsset uses attached position and performs zero idle attach lookups
            var scaleGizmos = calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
            Assert.NotNull(scaleGizmos);
            Assert.Equal(new Vector3(50f, 2f, 0f), scaleGizmos[3].Position);
            int lookupsAfterScaleMiss = attachLookupCalls;

            for (int i = 0; i < 4; i++)
                Assert.Same(scaleGizmos, calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _));
            Assert.Equal(lookupsAfterScaleMiss, attachLookupCalls);

            // External AttachId edit to an unresolved ID invalidates Position cache and re-resolves
            sfx.AttachId = new AssetId(0x99999999u);
            var detachedGizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
            Assert.NotNull(detachedGizmos);
            Assert.True(attachLookupCalls > lookupsAfterScaleMiss);

            // RefreshSelectedHosts also refreshes attachment resolution
            int lookupsBeforeRefresh = attachLookupCalls;
            sfx.AttachId = new AssetId(attachTargetId);
            calculator.RefreshSelectedHosts([sfxHost]);
            Assert.True(attachLookupCalls > lookupsBeforeRefresh);
            Assert.Empty(calculator.SelectedMovableTargets);
        }
        finally
        {
            EvilHopHostLookups.Clear(sfxHost);
        }
    }

    [Fact]
    public void LegacySelectionProjections_ReturnCachedInstancesUntilRefreshSelectedHosts()
    {
        var simp = new AssetSIMP("proj_simp", new Vector3(1f, 2f, 3f), AssetTemplate.Null);
        var cam = new AssetCAM("proj_cam", new Vector3(4f, 5f, 6f), AssetTemplate.Null);
        var volu = new AssetVOLU("proj_volu", new Vector3(7f, 8f, 9f), AssetTemplate.Volume_Box);

        var calculator = new GizmoPlacementCalculator();
        calculator.RefreshSelectedAssets([simp, cam, volu]);

        var assets1 = calculator.SelectedAssets;
        var movable1 = calculator.SelectedMovableTargets;
        var rotatable1 = calculator.SelectedRotatableTargets;
        var scalable1 = calculator.SelectedScalableTargets;
        var cameras1 = calculator.SelectedCameraTargets;
        var boxBounds1 = calculator.SelectedBoxBoundTargets;

        // Repeated reads return exact same cached list instances (zero allocations)
        Assert.Same(assets1, calculator.SelectedAssets);
        Assert.Same(movable1, calculator.SelectedMovableTargets);
        Assert.Same(rotatable1, calculator.SelectedRotatableTargets);
        Assert.Same(scalable1, calculator.SelectedScalableTargets);
        Assert.Same(cameras1, calculator.SelectedCameraTargets);
        Assert.Same(boxBounds1, calculator.SelectedBoxBoundTargets);

        Assert.Equal(3, assets1.Count);
        Assert.Equal(3, movable1.Count);
        Assert.Single(rotatable1);
        Assert.Single(scalable1);
        Assert.Single(cameras1);
        Assert.Single(boxBounds1);

        // RefreshSelectedHosts rebuilds SelectedAssets and updates target buckets in place
        calculator.RefreshSelectedAssets([simp]);

        var assets2 = calculator.SelectedAssets;
        var movable2 = calculator.SelectedMovableTargets;
        var rotatable2 = calculator.SelectedRotatableTargets;
        var scalable2 = calculator.SelectedScalableTargets;
        var cameras2 = calculator.SelectedCameraTargets;
        var boxBounds2 = calculator.SelectedBoxBoundTargets;

        Assert.NotSame(assets1, assets2);
        Assert.Same(movable1, movable2);
        Assert.Same(rotatable1, rotatable2);
        Assert.Same(scalable1, scalable2);
        Assert.Same(cameras1, cameras2);
        Assert.Same(boxBounds1, boxBounds2);

        Assert.Single(assets2);
        Assert.Single(movable2);
        Assert.Single(rotatable2);
        Assert.Single(scalable2);
        Assert.Empty(cameras2);
        Assert.Empty(boxBounds2);

        // Subsequent reads after refresh are cached again
        Assert.Same(assets2, calculator.SelectedAssets);
        Assert.Same(cameras2, calculator.SelectedCameraTargets);
        Assert.Same(boxBounds2, calculator.SelectedBoxBoundTargets);
    }

    [Fact]
    public void ExternalEdits_TriggerBoundsHasBoxBoundsAndCanScale_InvalidateCacheAndUpdateRayPicking()
    {
        var host = AssetHost.FromLegacy(new AssetSIMP("ext_caps_target", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var adapter = new CountingFakeTransformAdapter
        {
            Host = host,
            AssetID = host.AssetID,
            CanMove = true,
            CanRotate = true,
            CanScale = false,
            HasBoxBounds = false,
            Position = new Vector3(0f, 0f, 0f),
            BoxBounds = (new Vector3(-2f, -2f, -2f), new Vector3(2f, 2f, 2f)),
            FallbackBoundingBox = new BoundingBox(new Vector3(-2f, -2f, -2f), new Vector3(2f, 2f, 2f))
        };

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter> { [host] = adapter });
        var calculator = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        calculator.RefreshSelectedHosts([host]);

        var camPos = new Vector3(0f, 0f, -15f);

        // Scale mode: initially neither HasBoxBounds nor CanScale -> null
        Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _));

        // Flip CanScale -> true: invalidates cache and shows scale gizmos
        adapter.CanScale = true;
        var scaleGizmos = calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(scaleGizmos);
        Assert.False(calculator.IsTriggerGizmo);
        Assert.Equal(Vector3.Zero, scaleGizmos[3].Position);

        // Flip HasBoxBounds -> true: switches to trigger box scale gizmo
        adapter.HasBoxBounds = true;
        adapter.BoxBounds = (new Vector3(8f, -2f, -2f), new Vector3(12f, 2f, 2f));
        adapter.FallbackBoundingBox = new BoundingBox(new Vector3(8f, -2f, -2f), new Vector3(12f, 2f, 2f));
        var boxScaleGizmos = calculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(boxScaleGizmos);
        Assert.True(calculator.IsTriggerGizmo);
        Assert.Equal(new Vector3(10f, 0f, 0f), boxScaleGizmos[3].Position);

        // PositionLocal mode with HasBoxBounds: idle skips GetRotationMatrix, bounds edit invalidates & updates ray picking
        adapter.ResetCounts();
        var localBoxGizmos = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(localBoxGizmos);
        Assert.Equal(6, localBoxGizmos.Length);
        Assert.True(calculator.IsTriggerGizmo);
        Assert.Equal(1, adapter.GetRotationMatrixCalls);

        Ray oldMaxXRay = CreatePickRay(localBoxGizmos[0]);
        Assert.Same(localBoxGizmos[0], GizmoPlacementCalculator.GetIntersectedGizmo(calculator.GetSelectableGizmos(GizmoMode.PositionLocal), oldMaxXRay));

        adapter.ResetCounts();
        Assert.Same(localBoxGizmos, calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
        Assert.Equal(0, adapter.GetRotationMatrixCalls);

        // External trigger bounds edit invalidates cache and updates ray picking
        adapter.BoxBounds = (new Vector3(28f, -2f, -2f), new Vector3(32f, 2f, 2f));
        adapter.FallbackBoundingBox = new BoundingBox(new Vector3(28f, -2f, -2f), new Vector3(32f, 2f, 2f));
        var updatedLocalBoxGizmos = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(updatedLocalBoxGizmos);
        Assert.Equal(1, adapter.GetRotationMatrixCalls);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(calculator.GetSelectableGizmos(GizmoMode.PositionLocal), oldMaxXRay));
        Assert.Same(updatedLocalBoxGizmos[0], GizmoPlacementCalculator.GetIntersectedGizmo(calculator.GetSelectableGizmos(GizmoMode.PositionLocal), CreatePickRay(updatedLocalBoxGizmos[0])));
    }

    [Fact]
    public void InPlaceShapeChangeToBox_PositionScaleAndPositionLocalDrags_SucceedAndRefreshBucketsWithoutClearingLegacyProjections()
    {
        var camPos = new Vector3(0f, 0f, -15f);
        var engine = new GizmoTransformEngine();

        // 1. Legacy AssetTRIG: Sphere -> Box in place
        var legacyTrig = new AssetTRIG("inplace_legacy_trig", Vector3.Zero, AssetTemplate.Sphere_Trigger);
        var legacyCalculator = new GizmoPlacementCalculator();
        legacyCalculator.RefreshSelectedAssets([legacyTrig]);
        Assert.Empty(legacyCalculator.SelectedBoxBoundTargets);

        var cachedAssets = legacyCalculator.SelectedAssets;

        // Mutate shape to Box in place without reselection or InvalidatePlacementCache
        legacyTrig.Shape = TriggerShape.Box;
        legacyTrig.MinimumX = -2f;
        legacyTrig.MinimumY = -2f;
        legacyTrig.MinimumZ = -2f;
        legacyTrig.MaximumX = 2f;
        legacyTrig.MaximumY = 2f;
        legacyTrig.MaximumZ = 2f;

        // Position drag must not throw KeyNotFoundException and must shift box bounds
        var posGizmos = legacyCalculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
        Assert.NotNull(posGizmos);
        var posSession = new GizmoDragSession();
        posSession.Begin(GizmoMode.Position, posGizmos[0], legacyCalculator);
        Assert.Single(posSession.CurrentlyMoving);
        Assert.Single(posSession.CurrentlyMovingBoxes);
        Assert.True(engine.ApplyMouseMove(posSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.Equal(1f, (float)legacyTrig.PositionX, 3);
        Assert.Equal(-1f, (float)legacyTrig.MinimumX, 3);
        Assert.Equal(3f, (float)legacyTrig.MaximumX, 3);

        // Scale drag on newly boxed trigger must resize box bounds
        var scaleGizmos = legacyCalculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(scaleGizmos);
        Assert.True(legacyCalculator.IsTriggerGizmo);
        var scaleSession = new GizmoDragSession();
        scaleSession.Begin(GizmoMode.Scale, scaleGizmos[0], legacyCalculator);
        Assert.Single(scaleSession.CurrentlyMovingBoxes);
        Assert.True(engine.ApplyMouseMove(scaleSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.NotEqual(3f, (float)legacyTrig.MaximumX);

        // PositionLocal drag on newly boxed trigger must move MaxX handle
        float maxBeforeLocal = legacyTrig.MaximumX;
        var localGizmos = legacyCalculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(localGizmos);
        Assert.Equal(6, localGizmos.Length);
        Assert.True(legacyCalculator.IsTriggerGizmo);
        var localSession = new GizmoDragSession();
        localSession.Begin(GizmoMode.PositionLocal, localGizmos[0], legacyCalculator);
        Assert.Single(localSession.CurrentlyMovingBoxes);
        Assert.True(engine.ApplyMouseMove(localSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.Equal(maxBeforeLocal + 1f, (float)legacyTrig.MaximumX, 3);

        // InvalidatePlacementCache refreshes capability buckets while keeping SelectedAssets cache intact
        legacyCalculator.InvalidatePlacementCache();
        Assert.Single(legacyCalculator.SelectedBoxBoundTargets);
        Assert.Same(cachedAssets, legacyCalculator.SelectedAssets);

        // 2. EvilHop TriggerAsset: Sphere -> Box in place
        var evilTrig = new TriggerAsset
        {
            Id = new AssetId(0x61000001u),
            Name = "INPLACE_EVIL_TRIG",
            Kind = TriggerAsset.Shape.Sphere,
            Position = NumVector3.Zero
        };
        var evilTrigHost = AssetHost.FromEvilHop(evilTrig, GameVersion.BFBB, Platform.GameCube);
        var evilCalculator = new GizmoPlacementCalculator();
        evilCalculator.RefreshSelectedHosts([evilTrigHost]);
        Assert.Empty(evilCalculator.SelectedBoxBoundTargets);

        evilTrig.Kind = TriggerAsset.Shape.Box;
        evilTrig.TriggerPosition0 = new NumVector3(-2f, -2f, -2f);
        evilTrig.TriggerPosition1 = new NumVector3(2f, 2f, 2f);

        var evilPosGizmos = evilCalculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
        Assert.NotNull(evilPosGizmos);
        var evilPosSession = new GizmoDragSession();
        evilPosSession.Begin(GizmoMode.Position, evilPosGizmos[0], evilCalculator);
        Assert.True(engine.ApplyMouseMove(evilPosSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.Equal(1f, evilTrig.Position.X, 3);
        Assert.Equal(-1f, evilTrig.TriggerPosition0.X, 3);
        Assert.Equal(3f, evilTrig.TriggerPosition1.X, 3);

        var evilScaleGizmos = evilCalculator.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(evilScaleGizmos);
        Assert.True(evilCalculator.IsTriggerGizmo);
        var evilScaleSession = new GizmoDragSession();
        evilScaleSession.Begin(GizmoMode.Scale, evilScaleGizmos[0], evilCalculator);
        Assert.True(engine.ApplyMouseMove(evilScaleSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.NotEqual(3f, evilTrig.TriggerPosition1.X);

        float evilMaxBeforeLocal = evilTrig.TriggerPosition1.X;
        var evilLocalGizmos = evilCalculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(evilLocalGizmos);
        Assert.Equal(6, evilLocalGizmos.Length);
        var evilLocalSession = new GizmoDragSession();
        evilLocalSession.Begin(GizmoMode.PositionLocal, evilLocalGizmos[0], evilCalculator);
        Assert.True(engine.ApplyMouseMove(evilLocalSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.Equal(evilMaxBeforeLocal + 1f, evilTrig.TriggerPosition1.X, 3);

        evilCalculator.InvalidatePlacementCache();
        Assert.Single(evilCalculator.SelectedBoxBoundTargets);
    }

    [Fact]
    public void InPlaceCanMoveAndCanScaleFlips_LegacyAndEvilHopAdapters_ShowGizmosAndDragWithoutReselection()
    {
        var camPos = new Vector3(0f, 0f, -15f);
        var engine = new GizmoTransformEngine();

        // 1. Legacy AssetSFX: PlayIn3D false -> true flips both CanMove and CanScale
        var legacySfx = new AssetSFX("inplace_legacy_sfx", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            PlayIn3D = false,
            UseAttach = false,
            InnerRadius = 5f,
            OuterRadius = 10f
        };
        var legacyCalc = new GizmoPlacementCalculator();
        legacyCalc.RefreshSelectedAssets([legacySfx]);
        Assert.Empty(legacyCalc.SelectedMovableTargets);
        Assert.Empty(legacyCalc.SelectedScalableTargets);
        Assert.Null(legacyCalc.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
        Assert.Null(legacyCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
        Assert.Null(legacyCalc.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _));

        legacySfx.PlayIn3D = true;

        var legacyPosGizmos = legacyCalc.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
        Assert.NotNull(legacyPosGizmos);
        var legacyPosSession = new GizmoDragSession();
        legacyPosSession.Begin(GizmoMode.Position, legacyPosGizmos[0], legacyCalc);
        Assert.True(engine.ApplyMouseMove(legacyPosSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.Equal(1f, (float)legacySfx.PositionX, 3);

        var legacyLocalGizmos = legacyCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(legacyLocalGizmos);
        var legacyLocalSession = new GizmoDragSession();
        legacyLocalSession.Begin(GizmoMode.PositionLocal, legacyLocalGizmos[0], legacyCalc);
        Assert.True(engine.ApplyMouseMove(legacyLocalSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.Equal(2f, (float)legacySfx.PositionX, 3);

        var legacyScaleGizmos = legacyCalc.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(legacyScaleGizmos);
        var legacyScaleSession = new GizmoDragSession();
        legacyScaleSession.Begin(GizmoMode.Scale, legacyScaleGizmos[3], legacyCalc);
        Assert.True(engine.ApplyMouseMove(legacyScaleSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.True(legacySfx.InnerRadius > 5f);

        legacyCalc.InvalidatePlacementCache();
        Assert.Single(legacyCalc.SelectedMovableTargets);
        Assert.Single(legacyCalc.SelectedScalableTargets);

        // 2. EvilHop SoundFXAsset: Positional false -> true flips both CanMove and CanScale
        var evilSfxHost = CreateEvilHopSfxHost(
            id: 0x62000001u,
            name: "INPLACE_EVIL_SFX",
            positional: false,
            playFromEntity: false,
            attachId: 0u,
            position: NumVector3.Zero);
        var evilSfx = (SoundFXAsset)evilSfxHost.EvilHopAsset;

        var evilCalc = new GizmoPlacementCalculator();
        evilCalc.RefreshSelectedHosts([evilSfxHost]);
        Assert.Empty(evilCalc.SelectedMovableTargets);
        Assert.Empty(evilCalc.SelectedScalableTargets);
        Assert.Null(evilCalc.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
        Assert.Null(evilCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
        Assert.Null(evilCalc.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _));

        evilSfx.Positional = true;

        var evilPosGizmos = evilCalc.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
        Assert.NotNull(evilPosGizmos);
        var evilPosSession = new GizmoDragSession();
        evilPosSession.Begin(GizmoMode.Position, evilPosGizmos[0], evilCalc);
        Assert.True(engine.ApplyMouseMove(evilPosSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.Equal(1f, evilSfx.Position.X, 3);

        var evilLocalGizmos = evilCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
        Assert.NotNull(evilLocalGizmos);
        var evilLocalSession = new GizmoDragSession();
        evilLocalSession.Begin(GizmoMode.PositionLocal, evilLocalGizmos[0], evilCalc);
        Assert.True(engine.ApplyMouseMove(evilLocalSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.Equal(2f, evilSfx.Position.X, 3);

        var evilScaleGizmos = evilCalc.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
        Assert.NotNull(evilScaleGizmos);
        var evilScaleSession = new GizmoDragSession();
        evilScaleSession.Begin(GizmoMode.Scale, evilScaleGizmos[3], evilCalc);
        Assert.True(engine.ApplyMouseMove(evilScaleSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
        Assert.True(evilSfx.InnerRadius > 5f);

        evilCalc.InvalidatePlacementCache();
        Assert.Single(evilCalc.SelectedMovableTargets);
        Assert.Single(evilCalc.SelectedScalableTargets);

        // 3. EvilHop MovePointAsset: ArenaRadius 0 -> 5 flips CanScale from false to true
        bool previousDrawAllAsPoints = AssetMVPT.DrawAllAsPoints;
        try
        {
            AssetMVPT.DrawAllAsPoints = false;
            var mvpt = new MovePointAsset
            {
                Id = new AssetId(0x62000002u),
                Name = "INPLACE_EVIL_MVPT",
                Position = NumVector3.Zero,
                ArenaRadius = 0f
            };
            var mvptHost = AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube);
            var mvptCalc = new GizmoPlacementCalculator();
            mvptCalc.RefreshSelectedHosts([mvptHost]);
            Assert.Empty(mvptCalc.SelectedScalableTargets);
            Assert.Null(mvptCalc.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _));

            mvpt.ArenaRadius = 5f;
            var mvptScaleGizmos = mvptCalc.UpdateActiveGizmos(GizmoMode.Scale, camPos, out _);
            Assert.NotNull(mvptScaleGizmos);
            var mvptScaleSession = new GizmoDragSession();
            mvptScaleSession.Begin(GizmoMode.Scale, mvptScaleGizmos[3], mvptCalc);
            Assert.True(engine.ApplyMouseMove(mvptScaleSession, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
            Assert.True(mvpt.ArenaRadius > 5f);
        }
        finally
        {
            AssetMVPT.DrawAllAsPoints = previousDrawAllAsPoints;
        }
    }

    [Fact]
    public void EvilHopSoundFXAsset_InitiallyAttachedInPositionAndPositionLocalModes_ZeroIdleAttachLookupsAndDetachesOnEdit()
    {
        const uint attachTargetId = 0x63000001u;
        var sfxHost = CreateEvilHopSfxHost(
            id: 0x63000002u,
            name: "EVIL_SFX_INIT_ATTACHED",
            positional: true,
            playFromEntity: true,
            attachId: attachTargetId,
            position: new NumVector3(10f, 0f, 0f));
        var sfx = (SoundFXAsset)sfxHost.EvilHopAsset;

        int attachLookupCalls = 0;
        EvilHopHostLookups.SetAttachPositionLookup(sfxHost, id =>
        {
            attachLookupCalls++;
            return id == attachTargetId ? new NumVector3(25f, 0f, 0f) : null;
        });

        try
        {
            var calculator = new GizmoPlacementCalculator();
            calculator.RefreshSelectedHosts([sfxHost]);
            Assert.Empty(calculator.SelectedMovableTargets);
            Assert.Equal(1, attachLookupCalls);

            var camPos = new Vector3(10f, 0f, -15f);

            // Position mode: initially attached -> null and zero idle attach lookups
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(1, attachLookupCalls);
            for (int i = 0; i < 5; i++)
                Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(1, attachLookupCalls);

            // PositionLocal mode: initially attached -> null and zero idle attach lookups
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
            Assert.Equal(1, attachLookupCalls);
            for (int i = 0; i < 5; i++)
                Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
            Assert.Equal(1, attachLookupCalls);

            // External AttachId edit to unresolved target -> becomes movable without reselection
            sfx.AttachId = new AssetId(0x99999999u);
            var posGizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
            Assert.NotNull(posGizmos);
            Assert.Equal(2, attachLookupCalls);

            for (int i = 0; i < 5; i++)
                Assert.Same(posGizmos, calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(2, attachLookupCalls);

            var localGizmos = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
            Assert.NotNull(localGizmos);
            Assert.Equal(2, attachLookupCalls);

            for (int i = 0; i < 5; i++)
                Assert.Same(localGizmos, calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
            Assert.Equal(2, attachLookupCalls);

            // Drag works immediately after detaching
            var engine = new GizmoTransformEngine();
            var session = new GizmoDragSession();
            session.Begin(GizmoMode.Position, posGizmos[0], calculator);
            Assert.True(engine.ApplyMouseMove(session, Matrix.Identity, deltaX: 10, deltaY: 0, grid: false, Vector3.One, rotationLocalAxis: false, renderContext: null));
            Assert.Equal(11f, sfx.Position.X, 3);
        }
        finally
        {
            EvilHopHostLookups.Clear(sfxHost);
        }
    }

    [Fact]
    public void ApplyPositionMove_MissingOriginalBoxBounds_FallsBackToPositionUpdateWithoutThrowing()
    {
        var host = AssetHost.FromLegacy(new AssetSIMP("missing_box_fallback", new Vector3(1f, 2f, 3f), AssetTemplate.Null), Platform.GameCube);
        var adapter = new CountingFakeTransformAdapter
        {
            Host = host,
            AssetID = host.AssetID,
            CanMove = true,
            HasBoxBounds = false,
            Position = new Vector3(1f, 2f, 3f),
            BoxBounds = (new Vector3(0f, 1f, 2f), new Vector3(2f, 3f, 4f))
        };

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter> { [host] = adapter });
        var calculator = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        calculator.RefreshSelectedHosts([host]);

        var gizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, new Vector3(1f, 2f, -15f), out _);
        Assert.NotNull(gizmos);

        var session = new GizmoDragSession();
        session.Begin(GizmoMode.Position, gizmos[0], calculator);
        Assert.Single(session.CurrentlyMoving);
        Assert.Empty(session.OriginalBoxBounds);

        // Simulate HasBoxBounds flipping to true after drag start (no entry in OriginalBoxBounds)
        adapter.HasBoxBounds = true;

        var engine = new GizmoTransformEngine();
        bool changed = engine.ApplyMouseMove(
            session,
            Matrix.Identity,
            deltaX: 10,
            deltaY: 0,
            grid: false,
            Vector3.One,
            rotationLocalAxis: false,
            renderContext: null);

        Assert.True(changed);
        Assert.Equal(2f, adapter.Position.X, 3);
    }

    private static Ray CreateRotationRingPickRay(RotationGizmo yawGizmo, Vector3 cameraPosition)
    {
        float radius = Vector3.Distance(cameraPosition, yawGizmo.Position) / 4f;
        Vector3 ringPoint = Vector3.TransformCoordinate(new Vector3(radius, 0f, 0f), yawGizmo.Rotation) + yawGizmo.Position;
        Vector3 ringNormal = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, yawGizmo.Rotation));
        return new Ray(ringPoint + ringNormal * 10f, -ringNormal);
    }

    private static void AssertGizmoParity(
        GizmoBase[] actual,
        bool actualSort,
        bool actualIsTrigger,
        GizmoBase[] expected,
        bool expectedSort,
        bool expectedIsTrigger,
        Vector3 cameraPosition)
    {
        Assert.NotNull(actual);
        Assert.NotNull(expected);
        Assert.Equal(expectedSort, actualSort);
        Assert.Equal(expectedIsTrigger, actualIsTrigger);
        Assert.Equal(expected.Length, actual.Length);

        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Type, actual[i].Type);
            Assert.Equal(expected[i].Position, actual[i].Position);
            Assert.Equal(expected[i].Rotation, actual[i].Rotation);

            Ray probeRay = actual[i] is RotationGizmo rotGizmo && rotGizmo.Type == GizmoType.Yaw
                ? CreateRotationRingPickRay(rotGizmo, cameraPosition)
                : CreatePickRay(actual[i]);

            float? actualHit = actual[i].IntersectsWith(probeRay);
            float? expectedHit = expected[i].IntersectsWith(probeRay);
            Assert.Equal(expectedHit, actualHit);
        }
    }

    [Fact]
    public void CameraMove_PositionMode_SingleAndMultiTarget_ReusesCacheRescalesAndMatchesFreshRecompute()
    {
        var host1 = AssetHost.FromLegacy(new AssetSIMP("cam_pos_1", new Vector3(2f, 3f, 4f), AssetTemplate.Null), Platform.GameCube);
        var host2 = AssetHost.FromLegacy(new AssetSIMP("cam_pos_2", new Vector3(12f, 3f, 4f), AssetTemplate.Null), Platform.GameCube);

        var adapter1 = new CountingFakeTransformAdapter
        {
            Host = host1,
            AssetID = host1.AssetID,
            CanMove = true,
            Position = new Vector3(2f, 3f, 4f),
            FallbackBoundingBox = new BoundingBox(new Vector3(0f, 1f, 2f), new Vector3(4f, 5f, 6f))
        };
        var adapter2 = new CountingFakeTransformAdapter
        {
            Host = host2,
            AssetID = host2.AssetID,
            CanMove = true,
            Position = new Vector3(12f, 3f, 4f),
            FallbackBoundingBox = new BoundingBox(new Vector3(10f, 1f, 2f), new Vector3(14f, 5f, 6f))
        };

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter>
        {
            [host1] = adapter1,
            [host2] = adapter2
        });

        // 1. Single-target Position mode
        var singleCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        singleCalc.RefreshSelectedHosts([host1]);

        var camPos1 = new Vector3(2f, 3f, -8f);
        var camPos2 = new Vector3(2f, 3f, -44f);

        adapter1.ResetCounts();
        var singleInitial = singleCalc.UpdateActiveGizmos(GizmoMode.Position, camPos1, out _);
        Assert.NotNull(singleInitial);
        Ray oldSingleRay = CreatePickRay(singleInitial[0]);
        Assert.Same(singleInitial[0], GizmoPlacementCalculator.GetIntersectedGizmo(singleCalc.GetSelectableGizmos(GizmoMode.Position), oldSingleRay));

        adapter1.ResetCounts();
        var singleMoved = singleCalc.UpdateActiveGizmos(GizmoMode.Position, camPos2, out bool singleSort);
        Assert.Same(singleInitial, singleMoved);
        Assert.Equal(0, adapter1.FallbackBoundingBoxCalls);
        Assert.Equal(0, adapter1.GetRotationMatrixCalls);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(singleCalc.GetSelectableGizmos(GizmoMode.Position), oldSingleRay));
        Assert.Same(singleMoved[0], GizmoPlacementCalculator.GetIntersectedGizmo(singleCalc.GetSelectableGizmos(GizmoMode.Position), CreatePickRay(singleMoved[0])));

        var freshSingleCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        freshSingleCalc.RefreshSelectedHosts([host1]);
        var freshSingle = freshSingleCalc.UpdateActiveGizmos(GizmoMode.Position, camPos2, out bool freshSingleSort);
        AssertGizmoParity(singleMoved, singleSort, singleCalc.IsTriggerGizmo, freshSingle, freshSingleSort, freshSingleCalc.IsTriggerGizmo, camPos2);

        // 2. Multi-target Position mode
        var multiCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        multiCalc.RefreshSelectedHosts([host1, host2]);

        var multiCam1 = new Vector3(7f, 3f, -8f);
        var multiCam2 = new Vector3(7f, 3f, -44f);

        adapter1.ResetCounts();
        adapter2.ResetCounts();
        var multiInitial = multiCalc.UpdateActiveGizmos(GizmoMode.Position, multiCam1, out _);
        Assert.NotNull(multiInitial);
        Assert.Equal(1, adapter1.FallbackBoundingBoxCalls);
        Assert.Equal(1, adapter2.FallbackBoundingBoxCalls);
        Ray oldMultiRay = CreatePickRay(multiInitial[0]);
        Assert.Same(multiInitial[0], GizmoPlacementCalculator.GetIntersectedGizmo(multiCalc.GetSelectableGizmos(GizmoMode.Position), oldMultiRay));

        adapter1.ResetCounts();
        adapter2.ResetCounts();
        var multiMoved = multiCalc.UpdateActiveGizmos(GizmoMode.Position, multiCam2, out bool multiSort);
        Assert.Same(multiInitial, multiMoved);
        Assert.Equal(0, adapter1.FallbackBoundingBoxCalls);
        Assert.Equal(0, adapter2.FallbackBoundingBoxCalls);
        Assert.Equal(0, adapter1.GetRotationMatrixCalls);
        Assert.Equal(0, adapter2.GetRotationMatrixCalls);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(multiCalc.GetSelectableGizmos(GizmoMode.Position), oldMultiRay));
        Assert.Same(multiMoved[0], GizmoPlacementCalculator.GetIntersectedGizmo(multiCalc.GetSelectableGizmos(GizmoMode.Position), CreatePickRay(multiMoved[0])));

        var freshMultiCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        freshMultiCalc.RefreshSelectedHosts([host1, host2]);
        var freshMulti = freshMultiCalc.UpdateActiveGizmos(GizmoMode.Position, multiCam2, out bool freshMultiSort);
        AssertGizmoParity(multiMoved, multiSort, multiCalc.IsTriggerGizmo, freshMulti, freshMultiSort, freshMultiCalc.IsTriggerGizmo, multiCam2);
    }

    [Fact]
    public void CameraMove_RotationMode_EntityAndCamera_SkipsGetRotationMatrixRescalesAndMatchesFreshRecompute()
    {
        var entityHost = AssetHost.FromLegacy(new AssetSIMP("cam_rot_entity", new Vector3(3f, 4f, 5f), AssetTemplate.Null), Platform.GameCube);
        var entityAdapter = new CountingFakeTransformAdapter
        {
            Host = entityHost,
            AssetID = entityHost.AssetID,
            CanMove = true,
            CanRotate = true,
            Position = new Vector3(3f, 4f, 5f),
            RotationEulerDegrees = new Vector3(20f, 35f, 15f)
        };

        var camHost = AssetHost.FromLegacy(new AssetCAM("cam_rot_cam", new Vector3(-2f, 6f, 1f), AssetTemplate.Null), Platform.GameCube);
        var camAdapter = new CountingFakeTransformAdapter
        {
            Host = camHost,
            AssetID = camHost.AssetID,
            CanMove = true,
            IsCamera = true,
            CanRotate = false,
            Position = new Vector3(-2f, 6f, 1f)
        };
        camAdapter.SetCameraOrientation(new Vector3(0.6f, 0f, 0.8f), Vector3.UnitY, new Vector3(-0.8f, 0f, 0.6f));

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter>
        {
            [entityHost] = entityAdapter,
            [camHost] = camAdapter
        });

        // 1. Entity target
        var entityCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        entityCalc.RefreshSelectedHosts([entityHost]);

        var camPos1 = new Vector3(3f, 4f, -7f);  // distance = 12 -> torus radius = 3
        var camPos2 = new Vector3(3f, 4f, -35f); // distance = 40 -> torus radius = 10

        entityAdapter.ResetCounts();
        var rotInitial = entityCalc.UpdateActiveGizmos(GizmoMode.Rotation, camPos1, out bool initSort);
        Assert.NotNull(rotInitial);
        Assert.False(initSort);
        Assert.Equal(1, entityAdapter.GetRotationMatrixCalls);

        Ray oldRingRay = CreateRotationRingPickRay((RotationGizmo)rotInitial[0], camPos1);
        Assert.NotNull(rotInitial[0].IntersectsWith(oldRingRay));

        entityAdapter.ResetCounts();
        var rotMoved = entityCalc.UpdateActiveGizmos(GizmoMode.Rotation, camPos2, out bool movedSort);
        Assert.Same(rotInitial, rotMoved);
        Assert.Equal(0, entityAdapter.GetRotationMatrixCalls);
        Assert.Equal(0, entityAdapter.FallbackBoundingBoxCalls);
        Assert.Null(rotMoved[0].IntersectsWith(oldRingRay));

        Ray newRingRay = CreateRotationRingPickRay((RotationGizmo)rotMoved[0], camPos2);
        Assert.NotNull(rotMoved[0].IntersectsWith(newRingRay));

        var freshEntityCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        freshEntityCalc.RefreshSelectedHosts([entityHost]);
        var freshRot = freshEntityCalc.UpdateActiveGizmos(GizmoMode.Rotation, camPos2, out bool freshSort);
        AssertGizmoParity(rotMoved, movedSort, entityCalc.IsTriggerGizmo, freshRot, freshSort, freshEntityCalc.IsTriggerGizmo, camPos2);

        // 2. Camera target
        var camCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        camCalc.RefreshSelectedHosts([camHost]);

        var camView1 = new Vector3(-2f, 6f, -11f);
        var camView2 = new Vector3(-2f, 6f, -39f);

        camAdapter.ResetCounts();
        var camRotInitial = camCalc.UpdateActiveGizmos(GizmoMode.Rotation, camView1, out _);
        Assert.NotNull(camRotInitial);
        Assert.Equal(1, camAdapter.GetRotationMatrixCalls);

        Ray oldCamRingRay = CreateRotationRingPickRay((RotationGizmo)camRotInitial[0], camView1);
        Assert.NotNull(camRotInitial[0].IntersectsWith(oldCamRingRay));

        camAdapter.ResetCounts();
        var camRotMoved = camCalc.UpdateActiveGizmos(GizmoMode.Rotation, camView2, out bool camMovedSort);
        Assert.Same(camRotInitial, camRotMoved);
        Assert.Equal(0, camAdapter.GetRotationMatrixCalls);
        Assert.Equal(0, camAdapter.FallbackBoundingBoxCalls);
        Assert.Null(camRotMoved[0].IntersectsWith(oldCamRingRay));
        Assert.NotNull(camRotMoved[0].IntersectsWith(CreateRotationRingPickRay((RotationGizmo)camRotMoved[0], camView2)));

        var freshCamCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        freshCamCalc.RefreshSelectedHosts([camHost]);
        var freshCamRot = freshCamCalc.UpdateActiveGizmos(GizmoMode.Rotation, camView2, out bool freshCamSort);
        AssertGizmoParity(camRotMoved, camMovedSort, camCalc.IsTriggerGizmo, freshCamRot, freshCamSort, freshCamCalc.IsTriggerGizmo, camView2);
    }

    [Fact]
    public void CameraMove_ScaleMode_ScalableAndBoxBoundTargets_PreservesBoxCenterSkipsBoundsAndMatchesFreshRecompute()
    {
        var scalableHost = AssetHost.FromLegacy(new AssetSIMP("cam_scale_std", new Vector3(1f, 2f, 3f), AssetTemplate.Null), Platform.GameCube);
        var scalableAdapter = new CountingFakeTransformAdapter
        {
            Host = scalableHost,
            AssetID = scalableHost.AssetID,
            CanMove = true,
            CanRotate = true,
            CanScale = true,
            Position = new Vector3(1f, 2f, 3f),
            RotationEulerDegrees = new Vector3(25f, 15f, 10f),
            Scale = new Vector3(2f, 3f, 4f)
        };

        // Box-bound target whose bounding box center (10, 20, 30) deliberately differs from Position (1, 2, 3)
        var boxHost = AssetHost.FromLegacy(new AssetTRIG("cam_scale_box", new Vector3(1f, 2f, 3f), AssetTemplate.Box_Trigger), Platform.GameCube);
        var boxAdapter = new CountingFakeTransformAdapter
        {
            Host = boxHost,
            AssetID = boxHost.AssetID,
            CanMove = true,
            CanRotate = true,
            HasBoxBounds = true,
            Position = new Vector3(1f, 2f, 3f),
            RotationEulerDegrees = new Vector3(30f, 0f, 15f),
            BoxBounds = (new Vector3(7f, 16f, 25f), new Vector3(13f, 24f, 35f)),
            FallbackBoundingBox = new BoundingBox(new Vector3(7f, 16f, 25f), new Vector3(13f, 24f, 35f))
        };

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter>
        {
            [scalableHost] = scalableAdapter,
            [boxHost] = boxAdapter
        });

        // 1. Standard scalable target
        var stdCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        stdCalc.RefreshSelectedHosts([scalableHost]);

        var stdCam1 = new Vector3(1f, 2f, -9f);
        var stdCam2 = new Vector3(1f, 2f, -45f);

        scalableAdapter.ResetCounts();
        var stdInitial = stdCalc.UpdateActiveGizmos(GizmoMode.Scale, stdCam1, out _);
        Assert.NotNull(stdInitial);
        Assert.Equal(1, scalableAdapter.GetRotationMatrixCalls);
        Assert.Equal(0, scalableAdapter.FallbackBoundingBoxCalls);
        Ray oldStdRay = CreatePickRay(stdInitial[0]);
        Assert.Same(stdInitial[0], GizmoPlacementCalculator.GetIntersectedGizmo(stdCalc.GetSelectableGizmos(GizmoMode.Scale), oldStdRay));

        scalableAdapter.ResetCounts();
        var stdMoved = stdCalc.UpdateActiveGizmos(GizmoMode.Scale, stdCam2, out bool stdSort);
        Assert.Same(stdInitial, stdMoved);
        Assert.Equal(0, scalableAdapter.GetRotationMatrixCalls);
        Assert.Equal(0, scalableAdapter.FallbackBoundingBoxCalls);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(stdCalc.GetSelectableGizmos(GizmoMode.Scale), oldStdRay));
        Assert.Same(stdMoved[0], GizmoPlacementCalculator.GetIntersectedGizmo(stdCalc.GetSelectableGizmos(GizmoMode.Scale), CreatePickRay(stdMoved[0])));

        var freshStdCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        freshStdCalc.RefreshSelectedHosts([scalableHost]);
        var freshStd = freshStdCalc.UpdateActiveGizmos(GizmoMode.Scale, stdCam2, out bool freshStdSort);
        AssertGizmoParity(stdMoved, stdSort, stdCalc.IsTriggerGizmo, freshStd, freshStdSort, freshStdCalc.IsTriggerGizmo, stdCam2);

        // 2. Box-bound target with distinct box center
        var boxCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        boxCalc.RefreshSelectedHosts([boxHost]);

        var boxCam1 = new Vector3(10f, 20f, 18f);
        var boxCam2 = new Vector3(10f, 20f, -18f);

        boxAdapter.ResetCounts();
        var boxInitial = boxCalc.UpdateActiveGizmos(GizmoMode.Scale, boxCam1, out _);
        Assert.NotNull(boxInitial);
        Assert.True(boxCalc.IsTriggerGizmo);
        Assert.Equal(1, boxAdapter.GetRotationMatrixCalls);
        Assert.Equal(1, boxAdapter.FallbackBoundingBoxCalls);
        Assert.Equal(new Vector3(10f, 20f, 30f), boxInitial[3].Position);
        Ray oldBoxRay = CreatePickRay(boxInitial[0]);
        Assert.Same(boxInitial[0], GizmoPlacementCalculator.GetIntersectedGizmo(boxCalc.GetSelectableGizmos(GizmoMode.Scale), oldBoxRay));

        boxAdapter.ResetCounts();
        var boxMoved = boxCalc.UpdateActiveGizmos(GizmoMode.Scale, boxCam2, out bool boxSort);
        Assert.Same(boxInitial, boxMoved);
        Assert.Equal(0, boxAdapter.GetRotationMatrixCalls);
        Assert.Equal(0, boxAdapter.FallbackBoundingBoxCalls);
        // ScaleAll anchor must remain at box center (10, 20, 30), not entity Position (1, 2, 3)
        Assert.Equal(new Vector3(10f, 20f, 30f), boxMoved[3].Position);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(boxCalc.GetSelectableGizmos(GizmoMode.Scale), oldBoxRay));
        Assert.Same(boxMoved[0], GizmoPlacementCalculator.GetIntersectedGizmo(boxCalc.GetSelectableGizmos(GizmoMode.Scale), CreatePickRay(boxMoved[0])));

        var freshBoxCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        freshBoxCalc.RefreshSelectedHosts([boxHost]);
        var freshBox = freshBoxCalc.UpdateActiveGizmos(GizmoMode.Scale, boxCam2, out bool freshBoxSort);
        AssertGizmoParity(boxMoved, boxSort, boxCalc.IsTriggerGizmo, freshBox, freshBoxSort, freshBoxCalc.IsTriggerGizmo, boxCam2);
    }

    [Fact]
    public void CameraMove_PositionLocalMode_StandardAndBoxBoundTargets_PreservesBoxCenterAndExtentsAndMatchesFreshRecompute()
    {
        var stdHost = AssetHost.FromLegacy(new AssetSIMP("cam_local_std", new Vector3(4f, 5f, 6f), AssetTemplate.Null), Platform.GameCube);
        var stdAdapter = new CountingFakeTransformAdapter
        {
            Host = stdHost,
            AssetID = stdHost.AssetID,
            CanMove = true,
            CanRotate = true,
            Position = new Vector3(4f, 5f, 6f),
            RotationEulerDegrees = new Vector3(40f, 15f, 20f)
        };

        // Box-bound trigger whose bounding box center (15, -5, 8) deliberately differs from Position (0, 0, 0)
        var boxHost = AssetHost.FromLegacy(new AssetTRIG("cam_local_box", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);
        var boxAdapter = new CountingFakeTransformAdapter
        {
            Host = boxHost,
            AssetID = boxHost.AssetID,
            CanMove = true,
            CanRotate = true,
            HasBoxBounds = true,
            Position = Vector3.Zero,
            RotationEulerDegrees = new Vector3(20f, 10f, 5f),
            BoxBounds = (new Vector3(12f, -9f, 3f), new Vector3(18f, -1f, 13f)),
            FallbackBoundingBox = new BoundingBox(new Vector3(12f, -9f, 3f), new Vector3(18f, -1f, 13f))
        };

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter>
        {
            [stdHost] = stdAdapter,
            [boxHost] = boxAdapter
        });

        // 1. Standard local-position target
        var stdCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        stdCalc.RefreshSelectedHosts([stdHost]);

        var stdCam1 = new Vector3(4f, 5f, -6f);
        var stdCam2 = new Vector3(4f, 5f, -42f);

        stdAdapter.ResetCounts();
        var stdInitial = stdCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, stdCam1, out _);
        Assert.NotNull(stdInitial);
        Assert.False(stdCalc.IsTriggerGizmo);
        Assert.Equal(1, stdAdapter.GetRotationMatrixCalls);
        Assert.Equal(0, stdAdapter.FallbackBoundingBoxCalls);
        Ray oldStdRay = CreatePickRay(stdInitial[0]);
        Assert.Same(stdInitial[0], GizmoPlacementCalculator.GetIntersectedGizmo(stdCalc.GetSelectableGizmos(GizmoMode.PositionLocal), oldStdRay));

        stdAdapter.ResetCounts();
        var stdMoved = stdCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, stdCam2, out bool stdSort);
        Assert.Same(stdInitial, stdMoved);
        Assert.Equal(0, stdAdapter.GetRotationMatrixCalls);
        Assert.Equal(0, stdAdapter.FallbackBoundingBoxCalls);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(stdCalc.GetSelectableGizmos(GizmoMode.PositionLocal), oldStdRay));
        Assert.Same(stdMoved[0], GizmoPlacementCalculator.GetIntersectedGizmo(stdCalc.GetSelectableGizmos(GizmoMode.PositionLocal), CreatePickRay(stdMoved[0])));

        var freshStdCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        freshStdCalc.RefreshSelectedHosts([stdHost]);
        var freshStd = freshStdCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, stdCam2, out bool freshStdSort);
        AssertGizmoParity(stdMoved, stdSort, stdCalc.IsTriggerGizmo, freshStd, freshStdSort, freshStdCalc.IsTriggerGizmo, stdCam2);

        // 2. Box-bound trigger target with distinct box center and half-extents
        var boxCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        boxCalc.RefreshSelectedHosts([boxHost]);

        var boxCam1 = new Vector3(15f, -5f, -4f);
        var boxCam2 = new Vector3(15f, -5f, -44f);

        boxAdapter.ResetCounts();
        var boxInitial = boxCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, boxCam1, out _);
        Assert.NotNull(boxInitial);
        Assert.Equal(6, boxInitial.Length);
        Assert.True(boxCalc.IsTriggerGizmo);
        Assert.Equal(1, boxAdapter.GetRotationMatrixCalls);
        Assert.Equal(1, boxAdapter.FallbackBoundingBoxCalls);
        Ray oldBoxRay = CreatePickRay(boxInitial[0]);
        Assert.Same(boxInitial[0], GizmoPlacementCalculator.GetIntersectedGizmo(boxCalc.GetSelectableGizmos(GizmoMode.PositionLocal), oldBoxRay));

        boxAdapter.ResetCounts();
        var boxMoved = boxCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, boxCam2, out bool boxSort);
        Assert.Same(boxInitial, boxMoved);
        Assert.Equal(0, boxAdapter.GetRotationMatrixCalls);
        Assert.Equal(0, boxAdapter.FallbackBoundingBoxCalls);
        Assert.Null(GizmoPlacementCalculator.GetIntersectedGizmo(boxCalc.GetSelectableGizmos(GizmoMode.PositionLocal), oldBoxRay));
        Assert.Same(boxMoved[0], GizmoPlacementCalculator.GetIntersectedGizmo(boxCalc.GetSelectableGizmos(GizmoMode.PositionLocal), CreatePickRay(boxMoved[0])));

        var freshBoxCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        freshBoxCalc.RefreshSelectedHosts([boxHost]);
        var freshBox = freshBoxCalc.UpdateActiveGizmos(GizmoMode.PositionLocal, boxCam2, out bool freshBoxSort);
        AssertGizmoParity(boxMoved, boxSort, boxCalc.IsTriggerGizmo, freshBox, freshBoxSort, freshBoxCalc.IsTriggerGizmo, boxCam2);
    }

    [Fact]
    public void CameraMove_NullEmptyNoneAndUnmovableSelections_ReturnsNullWithoutRecomputingAndUpdatesCachedCamera()
    {
        var host = AssetHost.FromLegacy(new AssetSIMP("cam_null_target", new Vector3(5f, 0f, 0f), AssetTemplate.Null), Platform.GameCube);
        var adapter = new CountingFakeTransformAdapter
        {
            Host = host,
            AssetID = host.AssetID,
            CanMove = false,
            CanRotate = false,
            CanScale = false,
            HasBoxBounds = false,
            Position = new Vector3(5f, 0f, 0f)
        };

        var factory = new DictionaryAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter> { [host] = adapter });
        var calculator = new GizmoPlacementCalculator(transformAdapterFactory: factory);

        var camPos1 = new Vector3(5f, 0f, -10f);
        var camPos2 = new Vector3(5f, 0f, -35f);

        // 1. Empty selection across all modes
        calculator.RefreshSelectedHosts([]);
        foreach (var mode in new[] { GizmoMode.None, GizmoMode.Position, GizmoMode.Rotation, GizmoMode.Scale, GizmoMode.PositionLocal })
        {
            Assert.Null(calculator.UpdateActiveGizmos(mode, camPos1, out bool sort1));
            Assert.True(sort1);
            Assert.Null(calculator.UpdateActiveGizmos(mode, camPos2, out bool sort2));
            Assert.True(sort2);
        }

        // 2. Unmovable/unrotatable/unscalable target across all modes including GizmoMode.None
        calculator.RefreshSelectedHosts([host]);
        foreach (var mode in new[] { GizmoMode.None, GizmoMode.Position, GizmoMode.Rotation, GizmoMode.Scale, GizmoMode.PositionLocal })
        {
            adapter.ResetCounts();
            Assert.Null(calculator.UpdateActiveGizmos(mode, camPos1, out _));
            Assert.Equal(0, adapter.GetRotationMatrixCalls);
            Assert.Equal(0, adapter.FallbackBoundingBoxCalls);

            adapter.ResetCounts();
            Assert.Null(calculator.UpdateActiveGizmos(mode, camPos2, out _));
            Assert.Equal(0, adapter.GetRotationMatrixCalls);
            Assert.Equal(0, adapter.FallbackBoundingBoxCalls);
        }

        // 3. Flipping CanMove -> true after a null-gizmo camera move invalidates cache and places at camPos2
        adapter.CanMove = true;
        var activated = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos2, out bool activatedSort);
        Assert.NotNull(activated);

        var freshCalc = new GizmoPlacementCalculator(transformAdapterFactory: factory);
        freshCalc.RefreshSelectedHosts([host]);
        var freshActivated = freshCalc.UpdateActiveGizmos(GizmoMode.Position, camPos2, out bool freshActivatedSort);
        AssertGizmoParity(activated, activatedSort, calculator.IsTriggerGizmo, freshActivated, freshActivatedSort, freshCalc.IsTriggerGizmo, camPos2);
    }

    [Fact]
    public void EvilHopTeleportDynamicAsset_IdleValidation_CachesMarkerLookupAndInvalidatesOnMarkerIdEditsAndExplicitRefresh()
    {
        const uint markerAId = 0x65550001u;
        const uint markerBId = 0x65550002u;
        const uint missingMarkerId = 0x99990001u;

        var markerA = new MarkerAsset
        {
            Id = new AssetId(markerAId),
            Name = "TELE_CACHE_MRKR_A",
            Position = new NumVector3(10f, 2f, 3f)
        };
        var markerAHost = AssetHost.FromEvilHop(markerA, GameVersion.BFBB, Platform.GameCube);

        var markerB = new MarkerAsset
        {
            Id = new AssetId(markerBId),
            Name = "TELE_CACHE_MRKR_B",
            Position = new NumVector3(40f, 5f, 6f)
        };
        var markerBHost = AssetHost.FromEvilHop(markerB, GameVersion.BFBB, Platform.GameCube);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x65550010u),
            Name = "TELE_CACHE_DYNA",
            MarkerId = new AssetId(0u)
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        int markerHostLookupCalls = 0;
        bool markerAAvailable = true;
        EvilHopHostLookups.SetMarkerHostLookup(teleportHost, id =>
        {
            markerHostLookupCalls++;
            if (id == markerAId && markerAAvailable)
                return markerAHost;
            if (id == markerBId)
                return markerBHost;
            return null;
        });
        EvilHopHostLookups.SetMarkerPositionLookup(teleportHost, id =>
        {
            if (id == markerAId && markerAAvailable)
                return markerA.Position;
            if (id == markerBId)
                return markerB.Position;
            return null;
        });

        try
        {
            var calculator = new GizmoPlacementCalculator();
            var camPos = new Vector3(10f, 2f, -15f);

            // Initially MarkerId == 0 -> unmovable, no gizmos in Position or PositionLocal
            calculator.RefreshSelectedHosts([teleportHost]);
            Assert.Empty(calculator.SelectedMovableTargets);
            Assert.Equal(0, markerHostLookupCalls);

            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
            Assert.Equal(0, markerHostLookupCalls);

            // External edit: MarkerId 0 -> markerAId invalidates Position and PositionLocal caches
            teleport.MarkerId = new AssetId(markerAId);
            var posGizmosA = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
            Assert.NotNull(posGizmosA);
            Assert.Equal(new Vector3(10f, 2f, 3f), new Vector3(posGizmosA[1].Position.X, posGizmosA[0].Position.Y, posGizmosA[0].Position.Z));
            Assert.Equal(1, markerHostLookupCalls);

            // Idle frames must execute zero additional TryGetMarkerHost calls
            for (int i = 0; i < 5; i++)
                Assert.Same(posGizmosA, calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(1, markerHostLookupCalls);

            var localGizmosA = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
            Assert.NotNull(localGizmosA);
            Assert.Equal(new Vector3(10f, 2f, 3f), new Vector3(localGizmosA[1].Position.X, localGizmosA[0].Position.Y, localGizmosA[0].Position.Z));
            Assert.Equal(1, markerHostLookupCalls);

            for (int i = 0; i < 5; i++)
                Assert.Same(localGizmosA, calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
            Assert.Equal(1, markerHostLookupCalls);

            // External edit: MarkerId markerAId -> markerBId invalidates both Position and PositionLocal caches
            teleport.MarkerId = new AssetId(markerBId);
            var posGizmosB = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
            Assert.NotNull(posGizmosB);
            Assert.Equal(new Vector3(40f, 5f, 6f), new Vector3(posGizmosB[1].Position.X, posGizmosB[0].Position.Y, posGizmosB[0].Position.Z));
            Assert.Equal(2, markerHostLookupCalls);

            var localGizmosB = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
            Assert.NotNull(localGizmosB);
            Assert.Equal(new Vector3(40f, 5f, 6f), new Vector3(localGizmosB[1].Position.X, localGizmosB[0].Position.Y, localGizmosB[0].Position.Z));
            Assert.Equal(2, markerHostLookupCalls);

            // External edit: MarkerId -> unresolved ID hides gizmos
            teleport.MarkerId = new AssetId(missingMarkerId);
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
            Assert.Equal(3, markerHostLookupCalls);

            // External edit: MarkerId -> 0 hides gizmos without extra host lookup
            teleport.MarkerId = new AssetId(0u);
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));
            Assert.Equal(3, markerHostLookupCalls);

            // Explicit InvalidatePlacementCache clears cached marker resolution when target marker appears later
            markerAAvailable = false;
            teleport.MarkerId = new AssetId(markerAId);
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(4, markerHostLookupCalls);

            markerAAvailable = true;
            // Still cached as unresolved until explicit InvalidatePlacementCache
            Assert.Null(calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));
            Assert.Equal(4, markerHostLookupCalls);

            calculator.InvalidatePlacementCache();
            Assert.Single(calculator.SelectedMovableTargets);
            Assert.Equal(5, markerHostLookupCalls);

            var restoredGizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
            Assert.NotNull(restoredGizmos);
            Assert.Equal(new Vector3(10f, 2f, 3f), new Vector3(restoredGizmos[1].Position.X, restoredGizmos[0].Position.Y, restoredGizmos[0].Position.Z));
            Assert.Equal(5, markerHostLookupCalls);
        }
        finally
        {
            EvilHopHostLookups.Clear(teleportHost);
        }
    }
}
