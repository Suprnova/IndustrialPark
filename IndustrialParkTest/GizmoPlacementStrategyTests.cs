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
        var clickable1 = calculator.SelectedClickableAssets;
        var rotatable1 = calculator.SelectedRotatableAssets;
        var scalable1 = calculator.SelectedScalableAssets;
        var cameras1 = calculator.SelectedCameras;
        var volumes1 = calculator.SelectedVolumes;

        // Repeated reads return exact same cached list instances (zero allocations)
        Assert.Same(assets1, calculator.SelectedAssets);
        Assert.Same(clickable1, calculator.SelectedClickableAssets);
        Assert.Same(rotatable1, calculator.SelectedRotatableAssets);
        Assert.Same(scalable1, calculator.SelectedScalableAssets);
        Assert.Same(cameras1, calculator.SelectedCameras);
        Assert.Same(volumes1, calculator.SelectedVolumes);

        Assert.Equal(3, assets1.Count);
        Assert.Single(cameras1);
        Assert.Single(volumes1);

        // RefreshSelectedHosts rebuilds projections on next read
        calculator.RefreshSelectedAssets([simp]);

        var assets2 = calculator.SelectedAssets;
        var clickable2 = calculator.SelectedClickableAssets;
        var rotatable2 = calculator.SelectedRotatableAssets;
        var scalable2 = calculator.SelectedScalableAssets;
        var cameras2 = calculator.SelectedCameras;
        var volumes2 = calculator.SelectedVolumes;

        Assert.NotSame(assets1, assets2);
        Assert.NotSame(clickable1, clickable2);
        Assert.NotSame(rotatable1, rotatable2);
        Assert.NotSame(scalable1, scalable2);
        Assert.NotSame(cameras1, cameras2);
        Assert.NotSame(volumes1, volumes2);

        Assert.Single(assets2);
        Assert.Empty(cameras2);
        Assert.Empty(volumes2);

        // Subsequent reads after refresh are cached again
        Assert.Same(assets2, calculator.SelectedAssets);
        Assert.Same(cameras2, calculator.SelectedCameras);
        Assert.Same(volumes2, calculator.SelectedVolumes);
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
        var cachedClickable = legacyCalculator.SelectedClickableAssets;
        var cachedVolumes = legacyCalculator.SelectedVolumes;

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

        // InvalidatePlacementCache refreshes capability buckets while keeping legacy projection caches intact
        legacyCalculator.InvalidatePlacementCache();
        Assert.Single(legacyCalculator.SelectedBoxBoundTargets);
        Assert.Same(cachedAssets, legacyCalculator.SelectedAssets);
        Assert.Same(cachedClickable, legacyCalculator.SelectedClickableAssets);
        Assert.Same(cachedVolumes, legacyCalculator.SelectedVolumes);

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
        legacyScaleSession.Begin(GizmoMode.Scale, legacyScaleGizmos[0], legacyCalc);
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
        evilScaleSession.Begin(GizmoMode.Scale, evilScaleGizmos[0], evilCalc);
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
            mvptScaleSession.Begin(GizmoMode.Scale, mvptScaleGizmos[0], mvptCalc);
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
}
