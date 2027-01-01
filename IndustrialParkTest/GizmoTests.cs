using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest;

public class GizmoTests
{
    [Fact]
    public void PositionGizmo_IntersectsWith_NonUniformScale_ReturnsExactWorldDistance()
    {
        bool previousUseCones = GizmoBase.UseCones;
        try
        {
            GizmoBase.UseCones = true;
            var gizmo = new PositionGizmo(GizmoType.Z);
            // distance = 8 -> internal distance = 2, scale = (0.5, 0.5, 1.0), center = (10, 0, 2)
            // Cone local tip is at (0, 0, 0.5) -> world (10, 0, 2.5)
            // Cone local base rim at +Y is (0, 0.5, -0.5) -> world (10, 0.25, 1.5)
            gizmo.SetPosition(new Vector3(10f, 0f, 0f), 8f, Matrix.Identity);

            var tipRay = new Ray(new Vector3(10f, 0f, 10f), new Vector3(0f, 0f, -1f));
            float? tipHit = gizmo.IntersectsWith(tipRay);
            Assert.NotNull(tipHit);
            Assert.Equal(7.5f, tipHit.Value, 3);

            var sideRay = new Ray(new Vector3(10f, 5f, 1.5f), new Vector3(0f, -1f, 0f));
            float? sideHit = gizmo.IntersectsWith(sideRay);
            Assert.NotNull(sideHit);
            Assert.Equal(4.75f, sideHit.Value, 3);

            var missRay = new Ray(new Vector3(10f, 5f, 10f), new Vector3(0f, 0f, -1f));
            Assert.Null(gizmo.IntersectsWith(missRay));
        }
        finally
        {
            GizmoBase.UseCones = previousUseCones;
        }
    }

    [Fact]
    public void RotationGizmo_IntersectsWith_NonUniformScale_ReturnsExactWorldDistance()
    {
        var gizmo = new RotationGizmo(GizmoType.Yaw);
        // distance = 12 -> scale = (3, 1, 3), center = (4, 2, -3)
        // Torus majorRadius = 1, minorRadius = 0.1 -> world ring at radius 3, y in [1.9, 2.1]
        gizmo.SetPosition(new Vector3(4f, 2f, -3f), 12f, Matrix.Identity);

        var hitRay = new Ray(new Vector3(7f, 7f, -3f), new Vector3(0f, -1f, 0f));
        float? hitDistance = gizmo.IntersectsWith(hitRay);
        Assert.NotNull(hitDistance);
        Assert.Equal(4.9f, hitDistance.Value, 3);

        // Ray passing through the torus center hole should miss triangles even though it hits the bounding box
        var holeRay = new Ray(new Vector3(4f, 7f, -3f), new Vector3(0f, -1f, 0f));
        Assert.Null(gizmo.IntersectsWith(holeRay));
    }

    [Fact]
    public void ScaleGizmo_IntersectsWith_ReturnsWorldDistance()
    {
        var gizmo = new ScaleGizmo(GizmoType.ScaleAll);
        // distance = 20 -> internal distance = 5, scale = (1, 1, 1), cube bounds [-0.5, 0.5]^3 at (2, 3, 4)
        gizmo.SetPosition(new Vector3(2f, 3f, 4f), 20f, Matrix.Identity);

        var hitRay = new Ray(new Vector3(2f, 3f, 10f), new Vector3(0f, 0f, -1f));
        float? hitDistance = gizmo.IntersectsWith(hitRay);
        Assert.NotNull(hitDistance);
        Assert.Equal(5.5f, hitDistance.Value, 3);

        var missRay = new Ray(new Vector3(2f, 10f, 10f), new Vector3(0f, 0f, -1f));
        Assert.Null(gizmo.IntersectsWith(missRay));
    }

    [Fact]
    public void GizmoBase_IntersectsWith_SingularTransform_ReturnsNull()
    {
        var gizmo = new PositionGizmo(GizmoType.X);
        gizmo.SetPosition(Vector3.Zero, 0f, Matrix.Identity);

        var ray = new Ray(new Vector3(0f, 0f, -5f), Vector3.UnitZ);
        Assert.Null(gizmo.IntersectsWith(ray));
    }

    [Fact]
    public void GizmoBase_TogglingUseConesAtRuntime_UpdatesPickingWithoutException()
    {
        bool previousUseCones = GizmoBase.UseCones;
        try
        {
            // Construct while UseCones is false (5-vertex pyramid), then toggle to true (33-vertex cone)
            GizmoBase.UseCones = false;
            var gizmo = new PositionGizmo(GizmoType.Z);
            // distance = 4 -> internal distance = 1, scale = (0.25, 0.25, 0.5), center = (0, 0, 1)
            // Local corner (0.48, 0.48, -0.5) maps to world (0.12, 0.12, 0.75)
            // Inside pyramid square base [-0.5, 0.5]^2, outside cone circular base (r = 0.679 > 0.5)
            gizmo.SetPosition(Vector3.Zero, 4f, Matrix.Identity);

            var cornerRay = new Ray(new Vector3(0.12f, 0.12f, 0f), Vector3.UnitZ);

            float? pyramidHit = gizmo.IntersectsWith(cornerRay);
            Assert.NotNull(pyramidHit);
            Assert.Equal(0.75f, pyramidHit.Value, 3);

            // Toggle to cones at runtime without calling SetPosition again
            GizmoBase.UseCones = true;
            Assert.Null(gizmo.IntersectsWith(cornerRay));

            // Center ray should still hit the cone base at z = 0.75
            var centerRay = new Ray(new Vector3(0f, 0f, 0f), Vector3.UnitZ);
            float? coneHit = gizmo.IntersectsWith(centerRay);
            Assert.NotNull(coneHit);
            Assert.Equal(0.75f, coneHit.Value, 3);

            // Toggle back to pyramid
            GizmoBase.UseCones = false;
            float? pyramidHitAgain = gizmo.IntersectsWith(cornerRay);
            Assert.NotNull(pyramidHitAgain);
            Assert.Equal(0.75f, pyramidHitAgain.Value, 3);
        }
        finally
        {
            GizmoBase.UseCones = previousUseCones;
        }
    }

    [Fact]
    public void GizmoTransformMath_AccumulateAndSnap_HandlesAllAxes()
    {
        var total = Vector3.Zero;
        total = GizmoTransformMath.AccumulateAxisDistance(total, GizmoType.ScaleX, 2f);
        total = GizmoTransformMath.AccumulateAxisDistance(total, GizmoType.ScaleY, 3f);
        total = GizmoTransformMath.AccumulateAxisDistance(total, GizmoType.ScaleZ, 4f);
        Assert.Equal(new Vector3(2f, 3f, 4f), total);

        total = GizmoTransformMath.AccumulateAxisDistance(total, GizmoType.ScaleAll, 1f);
        Assert.Equal(new Vector3(3f, 4f, 5f), total);

        var grid = new Vector3(2f, 0.5f, 4f);
        Assert.Equal(4f, GizmoTransformMath.SnapToGrid(3.6f, GizmoType.ScaleX, grid), 3);
        Assert.Equal(1.5f, GizmoTransformMath.SnapToGrid(1.4f, GizmoType.ScaleY, grid), 3);
        Assert.Equal(8f, GizmoTransformMath.SnapToGrid(6.5f, GizmoType.ScaleZ, grid), 3);
        Assert.Equal(30f, GizmoTransformMath.SnapToIncrement(28f), 3);
    }

    [Fact]
    public void PositionMode_MultiAssetGridSnap_AccumulatesDistanceOncePerMove()
    {
        var asset1 = new AssetSIMP("simp_pos_1", new Vector3(0f, 0f, 0f), AssetTemplate.Null);
        var asset2 = new AssetSIMP("simp_pos_2", new Vector3(10f, 0f, 0f), AssetTemplate.Null);
        var asset3 = new AssetSIMP("simp_pos_3", new Vector3(20f, 0f, 0f), AssetTemplate.Null);
        var selected = new List<AssetHost> { AssetHost.FromLegacy(asset1, Platform.GameCube), AssetHost.FromLegacy(asset2, Platform.GameCube), AssetHost.FromLegacy(asset3, Platform.GameCube) };

        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(10f, 0f, -12f), out _);
        Assert.NotNull(gizmos);

        // Select X gizmo by shooting a ray at its positioned center
        var xGizmo = gizmos[0];
        Assert.Equal(GizmoType.X, xGizmo.Type);
        manager.TrySelectGizmo(new Ray(xGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(manager.IsMovingGizmo);

        // Identity viewProjection maps +X to +screenX; deltaX = 10 * movementScale(0.1) = +1.0
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: true);

        Assert.Equal(1f, (float)asset1.PositionX, 3);
        Assert.Equal(11f, (float)asset2.PositionX, 3);
        Assert.Equal(21f, (float)asset3.PositionX, 3);
    }

    [Fact]
    public void PositionLocalBoxesMode_MultiBoxGridSnap_AccumulatesDistanceOncePerMove()
    {
        var trig1 = new AssetTRIG("trig_local_1", new Vector3(0f, 0f, 0f), AssetTemplate.Box_Trigger)
        {
            MinimumX = -1f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 1f, MaximumY = 1f, MaximumZ = 1f
        };
        var trig2 = new AssetTRIG("trig_local_2", new Vector3(10f, 0f, 0f), AssetTemplate.Box_Trigger)
        {
            MinimumX = 9f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 11f, MaximumY = 1f, MaximumZ = 1f
        };
        var selected = new List<AssetHost> { AssetHost.FromLegacy(trig1, Platform.GameCube) };

        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(gizmos);
        Assert.Equal(6, gizmos.Length);

        // Add second box so SaveOriginalPositionsBoxes captures both boxes
        selected.Add(AssetHost.FromLegacy(trig2, Platform.GameCube));
        manager.RefreshSelectedAssets();

        var xMaxGizmo = gizmos[0];
        Assert.Equal(GizmoType.X, xMaxGizmo.Type);
        manager.TrySelectGizmo(new Ray(xMaxGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(manager.IsMovingGizmo);

        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: true);

        Assert.Equal(2f, (float)trig1.MaximumX, 3);
        Assert.Equal(12f, (float)trig2.MaximumX, 3);
    }

    [Fact]
    public void RotationSingleAxisMode_MultiAssetGridSnap_AccumulatesDistanceOncePerMove()
    {
        var asset1 = new AssetSIMP("simp_rot_1", Vector3.Zero, AssetTemplate.Null) { Yaw = 0f, Pitch = 0f, Roll = 0f };
        var asset2 = new AssetSIMP("simp_rot_2", new Vector3(5f, 0f, 0f), AssetTemplate.Null) { Yaw = 30f, Pitch = 0f, Roll = 0f };
        var asset3 = new AssetSIMP("simp_rot_3", new Vector3(10f, 0f, 0f), AssetTemplate.Null) { Yaw = 60f, Pitch = 0f, Roll = 0f };
        var selected = new List<AssetHost> { AssetHost.FromLegacy(asset1, Platform.GameCube), AssetHost.FromLegacy(asset2, Platform.GameCube), AssetHost.FromLegacy(asset3, Platform.GameCube) };

        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = false
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(gizmos);

        // Yaw torus lies in the XZ plane at radius distance/4 = 3 around origin; pick at 45 deg away from XY/YZ planes
        float diag = 3f / MathF.Sqrt(2f);
        var yawRay = new Ray(new Vector3(diag, 5f, diag), new Vector3(0f, -1f, 0f));
        manager.TrySelectGizmo(yawRay);
        Assert.True(manager.IsMovingGizmo);

        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 15, deltaY: 0, grid: true);

        Assert.Equal(15f, (float)asset1.Yaw, 3);
        Assert.Equal(45f, (float)asset2.Yaw, 3);
        Assert.Equal(75f, (float)asset3.Yaw, 3);
    }

    [Theory]
    [InlineData(GizmoType.ScaleX, 0)]
    [InlineData(GizmoType.ScaleY, 1)]
    [InlineData(GizmoType.ScaleZ, 2)]
    public void ScaleBoxesMode_SingleAxisGridSnap_ResizesTrigAndVoluOncePerMove(GizmoType axis, int gizmoIndex)
    {
        var trig = new AssetTRIG("trig_scale_box", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = -2f, MinimumY = -2f, MinimumZ = -2f,
            MaximumX = 2f, MaximumY = 2f, MaximumZ = 2f
        };
        var volu = new AssetVOLU("volu_scale_box", Vector3.Zero, AssetTemplate.Volume_Box);
        var vbox = (VolumeBox)volu.VolumeShape;
        vbox.MinimumX = -4f; vbox.MinimumY = -4f; vbox.MinimumZ = -4f;
        vbox.MaximumX = 4f; vbox.MaximumY = 4f; vbox.MaximumZ = 4f;

        var selected = new List<AssetHost> { AssetHost.FromLegacy(trig, Platform.GameCube), AssetHost.FromLegacy(volu, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -16f), out _);
        Assert.NotNull(gizmos);

        var targetGizmo = gizmos[gizmoIndex];
        Assert.Equal(axis, targetGizmo.Type);

        // Pick the target scale cube directly from a ray aimed at its center
        var pickOrigin = targetGizmo.Position + new Vector3(0f, 0f, -10f);
        if (axis == GizmoType.ScaleZ)
            pickOrigin = targetGizmo.Position + new Vector3(-10f, 0f, 0f);
        var pickDirection = Vector3.Normalize(targetGizmo.Position - pickOrigin);

        manager.TrySelectGizmo(new Ray(pickOrigin, pickDirection));
        Assert.True(manager.IsMovingGizmo);

        // Choose a viewProjection where the active world axis maps to +screenX
        Matrix viewProjection = axis switch
        {
            GizmoType.ScaleX => Matrix.Identity,
            GizmoType.ScaleY => Matrix.RotationZ(-MathUtil.PiOverTwo),
            GizmoType.ScaleZ => Matrix.RotationY(MathUtil.PiOverTwo),
            _ => Matrix.Identity
        };

        // deltaX = 10 * movementScale(0.1) = +1.0
        manager.MouseMoveGizmos(viewProjection, deltaX: 10, deltaY: 0, grid: true);

        switch (axis)
        {
            case GizmoType.ScaleX:
                Assert.Equal(3f, (float)trig.MaximumX, 3);
                Assert.Equal(-3f, (float)trig.MinimumX, 3);
                Assert.Equal(5f, (float)vbox.MaximumX, 3);
                Assert.Equal(-5f, (float)vbox.MinimumX, 3);
                break;
            case GizmoType.ScaleY:
                Assert.Equal(3f, (float)trig.MaximumY, 3);
                Assert.Equal(-3f, (float)trig.MinimumY, 3);
                Assert.Equal(5f, (float)vbox.MaximumY, 3);
                Assert.Equal(-5f, (float)vbox.MinimumY, 3);
                break;
            case GizmoType.ScaleZ:
                Assert.Equal(3f, (float)trig.MaximumZ, 3);
                Assert.Equal(-3f, (float)trig.MinimumZ, 3);
                Assert.Equal(5f, (float)vbox.MaximumZ, 3);
                Assert.Equal(-5f, (float)vbox.MinimumZ, 3);
                break;
        }
    }

    [Fact]
    public void ScaleMode_VolumeShapeChangedWithoutReselect_UpdatesGizmoImmediately()
    {
        var cameraPos = new Vector3(10f, 0f, -16f);

        // Case 1: Box -> Sphere -> Box without calling RefreshSelectedAssets
        var boxVolu = new AssetVOLU("volu_box_to_sphere", new Vector3(10f, 0f, 0f), AssetTemplate.Volume_Box);
        boxVolu.VolumeShape.boundingBox = new BoundingBox(new Vector3(5f, -5f, -5f), new Vector3(15f, 5f, 5f));

        var selected = new List<AssetHost> { AssetHost.FromLegacy(boxVolu, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var gizmos = manager.UpdateActiveGizmos(cameraPos, out _);
        Assert.NotNull(gizmos);
        Assert.Equal(10f, gizmos[3].Position.X, 3);

        // Box -> Sphere: scale gizmo should disappear immediately
        boxVolu.Shape = VolumeType.Sphere;
        Assert.Null(manager.UpdateActiveGizmos(cameraPos, out _));

        // Sphere -> Box: scale gizmo should reappear at the new VolumeBox center
        boxVolu.Shape = VolumeType.Box;
        boxVolu.VolumeShape.boundingBox = new BoundingBox(new Vector3(20f, -5f, -5f), new Vector3(30f, 5f, 5f));

        gizmos = manager.UpdateActiveGizmos(cameraPos, out _);
        Assert.NotNull(gizmos);
        Assert.Equal(25f, gizmos[3].Position.X, 3);

        // Case 2: Initially selected as Sphere -> changed to Box without calling RefreshSelectedAssets
        var sphereVolu = new AssetVOLU("volu_sphere_to_box", new Vector3(40f, 0f, 0f), AssetTemplate.Volume_Sphere);
        var selectedSphere = new List<AssetHost> { AssetHost.FromLegacy(sphereVolu, Platform.GameCube) };
        var sphereManager = new GizmoManager(() => selectedSphere, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        Assert.Null(sphereManager.UpdateActiveGizmos(cameraPos, out _));

        sphereVolu.Shape = VolumeType.Box;
        sphereVolu.VolumeShape.boundingBox = new BoundingBox(new Vector3(35f, -5f, -5f), new Vector3(45f, 5f, 5f));

        gizmos = sphereManager.UpdateActiveGizmos(cameraPos, out _);
        Assert.NotNull(gizmos);
        Assert.Equal(40f, gizmos[3].Position.X, 3);
    }

    [Theory]
    [InlineData(GizmoType.ScaleX, 0)]
    [InlineData(GizmoType.ScaleY, 1)]
    [InlineData(GizmoType.ScaleZ, 2)]
    public void ScaleMode_SmallIncrementalMoves_GridSnapDoesNotStickOnDefaultGrid(GizmoType axis, int gizmoIndex)
    {
        var simp = new AssetSIMP("simp_scale_snap", Vector3.Zero, AssetTemplate.Null)
        {
            ScaleX = 1f, ScaleY = 1f, ScaleZ = 1f
        };
        var selected = new List<AssetHost> { AssetHost.FromLegacy(simp, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -16f), out _);
        Assert.NotNull(gizmos);
        var targetGizmo = gizmos[gizmoIndex];
        Assert.Equal(axis, targetGizmo.Type);

        var pickOrigin = axis == GizmoType.ScaleZ
            ? targetGizmo.Position + new Vector3(-10f, 0f, 0f)
            : targetGizmo.Position + new Vector3(0f, 0f, -10f);
        var pickDir = Vector3.Normalize(targetGizmo.Position - pickOrigin);
        manager.TrySelectGizmo(new Ray(pickOrigin, pickDir));
        Assert.True(manager.IsMovingGizmo);

        Matrix viewProjection = axis switch
        {
            GizmoType.ScaleX => Matrix.Identity,
            GizmoType.ScaleY => Matrix.RotationZ(-MathUtil.PiOverTwo),
            GizmoType.ScaleZ => Matrix.RotationY(MathUtil.PiOverTwo),
            _ => Matrix.Identity
        };

        // 10 small moves of deltaX = 4 => 4/40 = 0.1 per move => 1.0 total (previously stuck at 1.0 forever)
        for (int i = 0; i < 10; i++)
            manager.MouseMoveGizmos(viewProjection, deltaX: 4, deltaY: 0, grid: true);

        switch (axis)
        {
            case GizmoType.ScaleX:
                Assert.Equal(2f, (float)simp.ScaleX, 3);
                Assert.Equal(1f, (float)simp.ScaleY, 3);
                Assert.Equal(1f, (float)simp.ScaleZ, 3);
                break;
            case GizmoType.ScaleY:
                Assert.Equal(1f, (float)simp.ScaleX, 3);
                Assert.Equal(2f, (float)simp.ScaleY, 3);
                Assert.Equal(1f, (float)simp.ScaleZ, 3);
                break;
            case GizmoType.ScaleZ:
                Assert.Equal(1f, (float)simp.ScaleX, 3);
                Assert.Equal(1f, (float)simp.ScaleY, 3);
                Assert.Equal(2f, (float)simp.ScaleZ, 3);
                break;
        }
    }

    [Fact]
    public void ScaleMode_ScaleAll_FreeAndGridSnapped_AccumulatesFromOriginalScale()
    {
        var simp = new AssetSIMP("simp_scale_all", Vector3.Zero, AssetTemplate.Null)
        {
            ScaleX = 2f, ScaleY = 2f, ScaleZ = 2f
        };
        var selected = new List<AssetHost> { AssetHost.FromLegacy(simp, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -20f), out _);
        Assert.NotNull(gizmos);
        var scaleAllGizmo = gizmos[3];
        Assert.Equal(GizmoType.ScaleAll, scaleAllGizmo.Type);

        manager.TrySelectGizmo(new Ray(scaleAllGizmo.Position + new Vector3(0f, 0f, -10f), Vector3.UnitZ));
        Assert.True(manager.IsMovingGizmo);

        // 4 moves of deltaX = 100 => totalScaleDistanceMoved.X = 400 / 40 = 10 => factor = exp(1)
        for (int i = 0; i < 4; i++)
            manager.MouseMoveGizmos(Matrix.Identity, deltaX: 100, deltaY: 0, grid: false);

        float expectedFree = 2f * MathF.Exp(1f);
        Assert.Equal(expectedFree, (float)simp.ScaleX, 3);
        Assert.Equal(expectedFree, (float)simp.ScaleY, 3);
        Assert.Equal(expectedFree, (float)simp.ScaleZ, 3);

        // Next move with grid: true should snap from originalScale * exp(1) (~5.436) -> 5
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: true);
        Assert.Equal(5f, (float)simp.ScaleX, 3);
        Assert.Equal(5f, (float)simp.ScaleY, 3);
        Assert.Equal(5f, (float)simp.ScaleZ, 3);
    }

    [Fact]
    public void PositionLocalMode_RotatedAsset_SmallMovesWithGridSnap_AdvancesStrictlyAlongLocalAxis()
    {
        var simp = new AssetSIMP("simp_local_rot", new Vector3(1f, 2f, 3f), AssetTemplate.Null)
        {
            Yaw = 45f, Pitch = 0f, Roll = 0f
        };
        var selected = new List<AssetHost> { AssetHost.FromLegacy(simp, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(1f, 2f, -11f), out _);
        Assert.NotNull(gizmos);
        var xGizmo = gizmos[0];
        Assert.Equal(GizmoType.X, xGizmo.Type);

        var pickOrigin = xGizmo.Position + new Vector3(0f, 0f, -10f);
        manager.TrySelectGizmo(new Ray(pickOrigin, Vector3.UnitZ));
        Assert.True(manager.IsMovingGizmo);

        // Local +X rotated by Yaw = 45 deg maps to (cos 45, 0, -sin 45)
        Vector3 expectedAxis = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, xGizmo.Rotation));
        // ViewProjection that maps expectedAxis to +screenX
        Matrix viewProjection = Matrix.RotationY(-MathUtil.DegreesToRadians(45f));

        // 5 small moves of deltaX = 2 => 0.2 per move => 1.0 total (previously stuck at 0 and drifted off-axis)
        for (int i = 0; i < 5; i++)
            manager.MouseMoveGizmos(viewProjection, deltaX: 2, deltaY: 0, grid: true);

        Vector3 displacement = new Vector3(simp.PositionX, simp.PositionY, simp.PositionZ) - new Vector3(1f, 2f, 3f);
        Assert.Equal(expectedAxis.X, displacement.X, 3);
        Assert.Equal(expectedAxis.Y, displacement.Y, 3);
        Assert.Equal(expectedAxis.Z, displacement.Z, 3);

        // Displacement must be strictly parallel to expectedAxis (zero perpendicular component)
        Vector3 cross = Vector3.Cross(displacement, expectedAxis);
        Assert.True(cross.Length() < 1e-4f);
    }

    [Fact]
    public void RotationLocalAxisMode_FreeAndGridSnapped_AppliesExpectedRotation()
    {
        var simp = new AssetSIMP("simp_rot_local", Vector3.Zero, AssetTemplate.Null)
        {
            Yaw = 0f, Pitch = 0f, Roll = 0f
        };
        var selected = new List<AssetHost> { AssetHost.FromLegacy(simp, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = true
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(gizmos);

        float diag = 3f / MathF.Sqrt(2f);
        manager.TrySelectGizmo(new Ray(new Vector3(diag, 5f, diag), new Vector3(0f, -1f, 0f)));
        Assert.True(manager.IsMovingGizmo);

        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: false);
        Assert.Equal(10f, (float)simp.Yaw, 2);
        Assert.Equal(0f, (float)simp.Pitch, 2);
        Assert.Equal(0f, (float)simp.Roll, 2);

        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: true);
        // Accumulated 20 degrees snaps to 15 degrees
        Assert.Equal(15f, (float)simp.Yaw, 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RotationCameraMode_LocalAndWorldAxis_RotatesCameraOrientation(bool localAxis)
    {
        var cam = new AssetCAM("cam_rot_only", Vector3.Zero, AssetTemplate.Null)
        {
            NormalizedForwardX = 0f, NormalizedForwardY = 0f, NormalizedForwardZ = 1f,
            NormalizedUpX = 0f, NormalizedUpY = 1f, NormalizedUpZ = 0f,
            NormalizedLeftX = 1f, NormalizedLeftY = 0f, NormalizedLeftZ = 0f
        };
        var selected = new List<AssetHost> { AssetHost.FromLegacy(cam, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = localAxis
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(gizmos);

        float diag = 3f / MathF.Sqrt(2f);
        manager.TrySelectGizmo(new Ray(new Vector3(diag, 5f, diag), new Vector3(0f, -1f, 0f)));
        Assert.True(manager.IsMovingGizmo);

        // Rotate 90 degrees around +Y (Yaw)
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 45, deltaY: 0, grid: false);
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 45, deltaY: 0, grid: true);

        // Rotating +Z by +90 deg around +Y maps Forward to +X (or -X depending on handedness, matching ApplyRotation)
        var referenceCam = new AssetCAM("cam_ref", Vector3.Zero, AssetTemplate.Null);
        referenceCam.ApplyRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, 90f);

        Assert.Equal((float)referenceCam.NormalizedForwardX, (float)cam.NormalizedForwardX, 3);
        Assert.Equal((float)referenceCam.NormalizedForwardY, (float)cam.NormalizedForwardY, 3);
        Assert.Equal((float)referenceCam.NormalizedForwardZ, (float)cam.NormalizedForwardZ, 3);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RotationMode_MixedRotatableAndCamera_DoesNotDoubleAccumulate(bool localAxis, bool grid)
    {
        var simp = new AssetSIMP("simp_mixed_rot", Vector3.Zero, AssetTemplate.Null)
        {
            Yaw = 0f, Pitch = 0f, Roll = 0f
        };
        var cam = new AssetCAM("cam_mixed_rot", Vector3.Zero, AssetTemplate.Null)
        {
            NormalizedForwardX = 0f, NormalizedForwardY = 0f, NormalizedForwardZ = 1f,
            NormalizedUpX = 0f, NormalizedUpY = 1f, NormalizedUpZ = 0f,
            NormalizedLeftX = 1f, NormalizedLeftY = 0f, NormalizedLeftZ = 0f
        };
        var selected = new List<AssetHost> { AssetHost.FromLegacy(simp, Platform.GameCube), AssetHost.FromLegacy(cam, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = localAxis
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(gizmos);

        float diag = 3f / MathF.Sqrt(2f);
        manager.TrySelectGizmo(new Ray(new Vector3(diag, 5f, diag), new Vector3(0f, -1f, 0f)));
        Assert.True(manager.IsMovingGizmo);

        // Two moves of 15 degrees => expected total is 30 degrees for BOTH simp and cam (previously 45 / 60)
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 15, deltaY: 0, grid: grid);
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 15, deltaY: 0, grid: grid);

        Assert.Equal(30f, (float)simp.Yaw, 2);

        var expectedCam = new AssetCAM("cam_expected", Vector3.Zero, AssetTemplate.Null);
        expectedCam.ApplyRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, 30f);

        Assert.Equal((float)expectedCam.NormalizedForwardX, (float)cam.NormalizedForwardX, 3);
        Assert.Equal((float)expectedCam.NormalizedForwardY, (float)cam.NormalizedForwardY, 3);
        Assert.Equal((float)expectedCam.NormalizedForwardZ, (float)cam.NormalizedForwardZ, 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScaleMode_MixedScalableAndBoxes_IsolatesAccumulators(bool grid)
    {
        var simp = new AssetSIMP("simp_mixed_scale", Vector3.Zero, AssetTemplate.Null)
        {
            ScaleX = 1f, ScaleY = 1f, ScaleZ = 1f
        };
        var trig = new AssetTRIG("trig_mixed_scale", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = -2f, MinimumY = -2f, MinimumZ = -2f,
            MaximumX = 2f, MaximumY = 2f, MaximumZ = 2f
        };
        var volu = new AssetVOLU("volu_mixed_scale", Vector3.Zero, AssetTemplate.Volume_Box);
        var vbox = (VolumeBox)volu.VolumeShape;
        vbox.MinimumX = -4f; vbox.MinimumY = -4f; vbox.MinimumZ = -4f;
        vbox.MaximumX = 4f; vbox.MaximumY = 4f; vbox.MaximumZ = 4f;

        var selected = new List<AssetHost> { AssetHost.FromLegacy(simp, Platform.GameCube), AssetHost.FromLegacy(trig, Platform.GameCube), AssetHost.FromLegacy(volu, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -16f), out _);
        Assert.NotNull(gizmos);

        var scaleXGizmo = gizmos[0];
        Assert.Equal(GizmoType.ScaleX, scaleXGizmo.Type);
        manager.TrySelectGizmo(new Ray(scaleXGizmo.Position + new Vector3(0f, 0f, -10f), Vector3.UnitZ));
        Assert.True(manager.IsMovingGizmo);

        // Two moves of deltaX = 20 => total deltaX = 40
        // SIMP: +40 / 40 = +1.0 => ScaleX = 2.0
        // Boxes: +40 * 0.1 = +4.0 => trig MaxX = 6, MinX = -6; vbox MaxX = 8, MinX = -8
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 20, deltaY: 0, grid: grid);
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 20, deltaY: 0, grid: grid);

        Assert.Equal(2f, (float)simp.ScaleX, 3);
        Assert.Equal(6f, (float)trig.MaximumX, 3);
        Assert.Equal(-6f, (float)trig.MinimumX, 3);
        Assert.Equal(8f, (float)vbox.MaximumX, 3);
        Assert.Equal(-8f, (float)vbox.MinimumX, 3);
    }

    [Fact]
    public void PositionMode_AssetUI_YAxisInversionMatchesBetweenFreeAndGridSnapped()
    {
        var uiFree = new AssetUI("ui_y_free", new Vector3(10f, 100f, 0f));
        var uiSnapped = new AssetUI("ui_y_snapped", new Vector3(10f, 100f, 0f));

        var freeManager = new GizmoManager(() => [AssetHost.FromLegacy(uiFree, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Position
        };
        var snappedManager = new GizmoManager(() => [AssetHost.FromLegacy(uiSnapped, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var freeGizmos = freeManager.UpdateActiveGizmos(new Vector3(10f, 100f, -12f), out _);
        var snappedGizmos = snappedManager.UpdateActiveGizmos(new Vector3(10f, 100f, -12f), out _);
        Assert.NotNull(freeGizmos);
        Assert.NotNull(snappedGizmos);

        var freeYGizmo = freeGizmos[1];
        var snappedYGizmo = snappedGizmos[1];
        Assert.Equal(GizmoType.Y, freeYGizmo.Type);
        Assert.Equal(GizmoType.Y, snappedYGizmo.Type);

        freeManager.TrySelectGizmo(new Ray(freeYGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        snappedManager.TrySelectGizmo(new Ray(snappedYGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(freeManager.IsMovingGizmo);
        Assert.True(snappedManager.IsMovingGizmo);

        // Identity viewProjection maps +Y to +NDC Y => deltaY = -10 gives positive projection (+10 * 0.1 = +1.0)
        // AssetUI inverts Y so both free and snapped must move from 100 -> 99
        freeManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: -10, grid: false);
        snappedManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: -10, grid: true);

        Assert.Equal(99f, (float)uiFree.PositionY, 3);
        Assert.Equal(99f, (float)uiSnapped.PositionY, 3);
    }

    [Fact]
    public void ProjectScreenDeltaOntoAxis_BehindCameraAndDegenerateCases_ReturnsFiniteExpectedSign()
    {
        // Left-handed perspective camera at origin looking along +Z (clip.W == z)
        Matrix viewProjection = Matrix.PerspectiveFovLH(MathUtil.PiOverTwo, 1f, 0.1f, 100f);

        // Origin in front of camera (z = 0.5), worldAxis pointing toward camera (-Z) so endpoint is behind camera (z = -0.5, W < 0)
        // As point moves toward camera at x = 1, screen X increases (+X), so deltaX = +10 must yield +10
        float behindCameraResult = GizmoTransformMath.ProjectScreenDeltaOntoAxis(
            origin: new Vector3(1f, 0f, 0.5f),
            worldAxis: new Vector3(0f, 0f, -1f),
            viewProjection: viewProjection,
            deltaX: 10,
            deltaY: 0);
        Assert.True(float.IsFinite(behindCameraResult));
        Assert.Equal(10f, behindCameraResult, 3);

        // Endpoint exactly on camera plane (z = 0, W == 0)
        float onPlaneResult = GizmoTransformMath.ProjectScreenDeltaOntoAxis(
            origin: new Vector3(1f, 0f, 0.5f),
            worldAxis: new Vector3(0f, 0f, -0.5f),
            viewProjection: viewProjection,
            deltaX: 10,
            deltaY: 0);
        Assert.True(float.IsFinite(onPlaneResult));
        Assert.Equal(10f, onPlaneResult, 3);

        // Both endpoints behind camera (W <= 0) => returns 0
        float bothBehindResult = GizmoTransformMath.ProjectScreenDeltaOntoAxis(
            origin: new Vector3(1f, 0f, -1f),
            worldAxis: new Vector3(0f, 0f, -1f),
            viewProjection: viewProjection,
            deltaX: 10,
            deltaY: 0);
        Assert.Equal(0f, bothBehindResult);

        // Degenerate axis parallel to view ray at center of screen (dx == 0, dy == 0) => returns 0 instead of NaN
        float degenerateResult = GizmoTransformMath.ProjectScreenDeltaOntoAxis(
            origin: new Vector3(0f, 0f, 5f),
            worldAxis: new Vector3(0f, 0f, 1f),
            viewProjection: viewProjection,
            deltaX: 10,
            deltaY: 5);
        Assert.Equal(0f, degenerateResult);
    }

    [Fact]
    public void DragScopedDependentCollection_CapturesAttachedSfxAndMarkerTeleportsOncePerDrag()
    {
        var simp = new AssetSIMP("simp_attach_target", Vector3.Zero, AssetTemplate.Null);
        var marker = new AssetMRKR("mrkr_teleport_target", new Vector3(5f, 0f, 0f));
        var unrelated = new AssetSIMP("simp_unrelated", new Vector3(20f, 0f, 0f), AssetTemplate.Null);

        var attachedSfx = new AssetSFX("sfx_attached", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            UseAttach = true,
            Attach = simp.assetID
        };
        var detachedSfx = new AssetSFX("sfx_detached", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            UseAttach = false,
            Attach = simp.assetID
        };
        var otherAttachedSfx = new AssetSFX("sfx_other", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            UseAttach = true,
            Attach = unrelated.assetID
        };
        var markerTeleport = new DynaGObjectTeleport("tele_marker", marker.assetID);
        var nonMarkerTeleport = new DynaGObjectTeleport("tele_non_marker", simp.assetID);

        var archiveAssets = new List<Asset>
        {
            simp, marker, unrelated, attachedSfx, detachedSfx, otherAttachedSfx, markerTeleport, nonMarkerTeleport
        };

        int collectCalls = 0;
        var selected = new List<AssetHost> { AssetHost.FromLegacy(simp, Platform.GameCube), AssetHost.FromLegacy(marker, Platform.GameCube) };
        var manager = new GizmoManager(
            () => selected,
            Vector3.One,
            (movedIDs, movedMarkerIDs, destination) =>
            {
                collectCalls++;
                var legacyDest = new List<Asset>();
                // Also verify null archive asset sequence is safely ignored
                GizmoTransformMath.CollectReferencedTransformAssets(null, movedIDs, movedMarkerIDs, legacyDest);
                GizmoTransformMath.CollectReferencedTransformAssets(archiveAssets, movedIDs, movedMarkerIDs, legacyDest);
                foreach (var dep in legacyDest)
                    destination.Add(AssetHost.FromLegacy(dep, Platform.GameCube, dep.alignment));
            })
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(gizmos);

        manager.TrySelectGizmo(new Ray(gizmos[0].Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(manager.IsMovingGizmo);
        Assert.Equal(1, collectCalls);
        Assert.Equal(2, manager.DragDependentHosts.Count);
        Assert.Contains(manager.DragDependentHosts, h => ReferenceEquals(h.LegacyAsset, attachedSfx));
        Assert.Contains(manager.DragDependentHosts, h => ReferenceEquals(h.LegacyAsset, markerTeleport));
        Assert.DoesNotContain(manager.DragDependentHosts, h => ReferenceEquals(h.LegacyAsset, detachedSfx));
        Assert.DoesNotContain(manager.DragDependentHosts, h => ReferenceEquals(h.LegacyAsset, otherAttachedSfx));
        Assert.DoesNotContain(manager.DragDependentHosts, h => ReferenceEquals(h.LegacyAsset, nonMarkerTeleport));

        // Multiple mouse moves must not re-scan archive assets
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: false);
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 5, deltaY: 0, grid: false);
        Assert.Equal(1, collectCalls);

        // Finishing drag clears cached dependents without throwing even when Program.ArchiveManager is null
        manager.FinishGizmoMovement();
        Assert.False(manager.IsMovingGizmo);
        Assert.Empty(manager.DragDependentHosts);
    }

    [Fact]
    public void HiddenAndMultiSelectPositionLocal_GetSelectableGizmosEmptyAndTrySelectIgnored()
    {
        var trig = new AssetTRIG("trig_vis_1", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = -1f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 1f, MaximumY = 1f, MaximumZ = 1f
        };
        var simp = new AssetSIMP("simp_vis_2", new Vector3(5f, 0f, 0f), AssetTemplate.Null);
        var selected = new List<AssetHost> { AssetHost.FromLegacy(trig, Platform.GameCube) };

        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var localGizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(localGizmos);
        Assert.Equal(6, localGizmos.Length);
        Assert.Equal(6, manager.GetSelectableGizmos().Length);
        var staleRay = new Ray(localGizmos[0].Position - Vector3.UnitZ * 5f, Vector3.UnitZ);

        // Multi-select PositionLocal returns null and clears selectable gizmos so stale gizmo cannot be picked
        selected.Add(AssetHost.FromLegacy(simp, Platform.GameCube));
        manager.RefreshSelectedAssets();
        Assert.Null(manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _));
        Assert.Empty(manager.GetSelectableGizmos());
        manager.TrySelectGizmo(staleRay);
        Assert.False(manager.IsMovingGizmo);

        // Position mode populates selectable gizmos, then SkipGizmos hides them and blocks picking
        manager.CurrentGizmoMode = GizmoMode.Position;
        var posGizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(posGizmos);
        Assert.Equal(3, manager.GetSelectableGizmos().Length);
        var posRay = new Ray(posGizmos[0].Position - Vector3.UnitZ * 5f, Vector3.UnitZ);

        manager.SkipGizmos = true;
        Assert.Null(manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _));
        Assert.Empty(manager.GetSelectableGizmos());
        manager.TrySelectGizmo(posRay);
        Assert.False(manager.IsMovingGizmo);

        // Switching to GizmoMode.None also clears selectable gizmos
        manager.SkipGizmos = false;
        Assert.NotNull(manager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _));
        manager.CurrentGizmoMode = GizmoMode.None;
        Assert.Empty(manager.GetSelectableGizmos());
        manager.TrySelectGizmo(posRay);
        Assert.False(manager.IsMovingGizmo);
    }

    [Fact]
    public void DistantGizmoPicking_BeyondTenThousandUnits_HitsAndStartsDrag()
    {
        var distantSimp = new AssetSIMP("simp_distant", new Vector3(0f, 0f, 25000f), AssetTemplate.Null);
        var manager = new GizmoManager(() => [AssetHost.FromLegacy(distantSimp, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = manager.UpdateActiveGizmos(Vector3.Zero, out _);
        Assert.NotNull(gizmos);

        var xGizmo = gizmos[0];
        Assert.True(Vector3.Distance(Vector3.Zero, xGizmo.Position) > 10000f);

        var ray = new Ray(Vector3.Zero, Vector3.Normalize(xGizmo.Position));
        var intersected = GizmoPlacementCalculator.GetIntersectedGizmo(gizmos, ray);
        Assert.Same(xGizmo, intersected);

        manager.TrySelectGizmo(ray);
        Assert.True(manager.IsMovingGizmo);
    }

    [Fact]
    public void ScaleAll_MixedEntityAndBoxTrigger_ScalesWithParityAndClampsExtremeDrags()
    {
        var simp = new AssetSIMP("simp_scale_all_parity", Vector3.Zero, AssetTemplate.Null)
        {
            ScaleX = 2f, ScaleY = 2f, ScaleZ = 2f
        };
        var trig = new AssetTRIG("trig_scale_all_parity", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            MinimumX = -2f, MinimumY = -2f, MinimumZ = -2f,
            MaximumX = 2f, MaximumY = 2f, MaximumZ = 2f
        };

        var manager = new GizmoManager(() => [AssetHost.FromLegacy(simp, Platform.GameCube), AssetHost.FromLegacy(trig, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -20f), out _);
        Assert.NotNull(gizmos);
        var scaleAllGizmo = gizmos[3];
        Assert.Equal(GizmoType.ScaleAll, scaleAllGizmo.Type);

        manager.TrySelectGizmo(new Ray(scaleAllGizmo.Position + new Vector3(0f, 0f, -10f), Vector3.UnitZ));
        Assert.True(manager.IsMovingGizmo);

        // deltaX = 400 => 400 / 40 = 10 => exponent = 1.0 => factor = exp(1) for BOTH entity and box trigger
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 400, deltaY: 0, grid: false);

        float expected = 2f * MathF.Exp(1f);
        Assert.Equal(expected, (float)simp.ScaleX, 3);
        Assert.Equal(expected, (float)simp.ScaleY, 3);
        Assert.Equal(expected, (float)simp.ScaleZ, 3);
        Assert.Equal(expected, (float)trig.MaximumX, 3);
        Assert.Equal(-expected, (float)trig.MinimumX, 3);
        Assert.Equal(expected, (float)trig.MaximumY, 3);
        Assert.Equal(-expected, (float)trig.MinimumY, 3);
        Assert.Equal(expected, (float)trig.MaximumZ, 3);
        Assert.Equal(-expected, (float)trig.MinimumZ, 3);

        // Extreme positive drag must remain finite and positive (no Infinity/NaN)
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 10_000_000, deltaY: 0, grid: false);
        Assert.True(float.IsFinite((float)simp.ScaleX) && (float)simp.ScaleX > 0f);
        Assert.True(float.IsFinite((float)trig.MaximumX) && (float)trig.MaximumX > 0f);
        Assert.True(float.IsFinite((float)trig.MinimumX) && (float)trig.MinimumX < 0f);

        // Extreme negative drag must remain finite and strictly positive (no underflow to 0 or NaN)
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: -20_000_000, deltaY: 0, grid: false);
        Assert.True(float.IsFinite((float)simp.ScaleX) && (float)simp.ScaleX > 0f);
        Assert.True(float.IsFinite((float)trig.MaximumX) && (float)trig.MaximumX > (float)trig.MinimumX);

        // Direct ComputeScaleAllFactor NaN guard
        Assert.Equal(1f, GizmoTransformEngine.ComputeScaleAllFactor(float.NaN));
    }

    [Fact]
    public void GridSnappingGuards_ZeroNegativeAndNaN_NeverPropagateNaN()
    {
        var manager = new GizmoManager((Func<IEnumerable<AssetHost>>)null, new Vector3(0f, float.NaN, -5f));
        Assert.Equal(0.0001f, manager.Grid.X);
        Assert.Equal(0.0001f, manager.Grid.Y);
        Assert.Equal(0.0001f, manager.Grid.Z);

        manager.Grid = new Vector3(float.PositiveInfinity, float.NegativeInfinity, 2.5f);
        Assert.Equal(0.0001f, manager.Grid.X);
        Assert.Equal(0.0001f, manager.Grid.Y);
        Assert.Equal(2.5f, manager.Grid.Z);

        Assert.Equal(3.6f, GizmoTransformMath.RoundToNearest(3.6f, 0f), 3);
        Assert.Equal(0f, GizmoTransformMath.RoundToNearest(0f, 0f), 3);
        Assert.Equal(3.6f, GizmoTransformMath.RoundToNearest(3.6f, -1f), 3);
        Assert.Equal(3.6f, GizmoTransformMath.RoundToNearest(3.6f, float.NaN), 3);
        Assert.Equal(3.6f, GizmoTransformMath.RoundToNearest(3.6f, float.PositiveInfinity), 3);
        Assert.Equal(0f, GizmoTransformMath.RoundToNearest(float.NaN, 1f), 3);
        Assert.Equal(0f, GizmoTransformMath.RoundToNearest(float.NaN, 0f), 3);
        Assert.Equal(0f, GizmoTransformMath.RoundToNearest(float.PositiveInfinity, 1f), 3);

        Assert.Equal(28f, GizmoTransformMath.SnapToIncrement(28f, 0f), 3);
        Assert.Equal(28f, GizmoTransformMath.SnapToIncrement(28f, float.NaN), 3);
        Assert.Equal(0f, GizmoTransformMath.SnapToIncrement(float.NaN, 15f), 3);
    }

    [Fact]
    public void DuplicateAssetIDAcrossArchives_DistinctAssetHosts_DoNotCollideDuringDrag()
    {
        const uint sharedId = 0xCAFEBABEu;

        // 1. Position drag on two distinct AssetHosts sharing the same AssetID
        var simpA = new AssetSIMP("dup_simp_a", new Vector3(0f, 0f, 0f), AssetTemplate.Null) { assetID = sharedId };
        var simpB = new AssetSIMP("dup_simp_b", new Vector3(100f, 0f, 0f), AssetTemplate.Null) { assetID = sharedId };
        var hostA = AssetHost.FromLegacy(simpA, Platform.GameCube);
        var hostB = AssetHost.FromLegacy(simpB, Platform.GameCube);

        var posManager = new GizmoManager(() => [hostA, hostB], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Position
        };
        var posGizmos = posManager.UpdateActiveGizmos(new Vector3(50f, 0f, -20f), out _);
        Assert.NotNull(posGizmos);
        posManager.TrySelectGizmo(new Ray(posGizmos[0].Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(posManager.IsMovingGizmo);

        posManager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: false);
        Assert.Equal(1f, (float)simpA.PositionX, 3);
        Assert.Equal(101f, (float)simpB.PositionX, 3);
        posManager.FinishGizmoMovement();

        // 2. Box scale drag on two distinct Box trigger hosts sharing the same AssetID
        var trigA = new AssetTRIG("dup_trig_a", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            assetID = sharedId,
            MinimumX = -1f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 1f, MaximumY = 1f, MaximumZ = 1f
        };
        var trigB = new AssetTRIG("dup_trig_b", new Vector3(100f, 0f, 0f), AssetTemplate.Box_Trigger)
        {
            assetID = sharedId,
            MinimumX = 99f, MinimumY = -1f, MinimumZ = -1f,
            MaximumX = 101f, MaximumY = 1f, MaximumZ = 1f
        };
        var trigHostA = AssetHost.FromLegacy(trigA, Platform.GameCube);
        var trigHostB = AssetHost.FromLegacy(trigB, Platform.GameCube);

        var scaleManager = new GizmoManager(() => [trigHostA, trigHostB], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Scale
        };
        var scaleGizmos = scaleManager.UpdateActiveGizmos(new Vector3(0f, 0f, -20f), out _);
        Assert.NotNull(scaleGizmos);
        scaleManager.TrySelectGizmo(new Ray(scaleGizmos[3].Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(scaleManager.IsMovingGizmo);

        scaleManager.MouseMoveGizmos(Matrix.Identity, deltaX: 400, deltaY: 0, grid: false);
        float expectedHalf = MathF.Exp(1f);
        Assert.Equal(expectedHalf, (float)trigA.MaximumX, 3);
        Assert.Equal(-expectedHalf, (float)trigA.MinimumX, 3);
        Assert.Equal(100f + expectedHalf, (float)trigB.MaximumX, 3);
        Assert.Equal(100f - expectedHalf, (float)trigB.MinimumX, 3);
        scaleManager.FinishGizmoMovement();

        // 3. Camera rotation drag on two distinct Camera hosts sharing the same AssetID
        var camA = new AssetCAM("dup_cam_a", Vector3.Zero, AssetTemplate.Null)
        {
            assetID = sharedId,
            NormalizedForwardX = 0f, NormalizedForwardY = 0f, NormalizedForwardZ = 1f,
            NormalizedUpX = 0f, NormalizedUpY = 1f, NormalizedUpZ = 0f,
            NormalizedLeftX = 1f, NormalizedLeftY = 0f, NormalizedLeftZ = 0f
        };
        var camB = new AssetCAM("dup_cam_b", new Vector3(10f, 0f, 0f), AssetTemplate.Null)
        {
            assetID = sharedId,
            NormalizedForwardX = 1f, NormalizedForwardY = 0f, NormalizedForwardZ = 0f,
            NormalizedUpX = 0f, NormalizedUpY = 1f, NormalizedUpZ = 0f,
            NormalizedLeftX = 0f, NormalizedLeftY = 0f, NormalizedLeftZ = -1f
        };
        var camHostA = AssetHost.FromLegacy(camA, Platform.GameCube);
        var camHostB = AssetHost.FromLegacy(camB, Platform.GameCube);

        var rotManager = new GizmoManager(() => [camHostA, camHostB], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = true
        };
        var rotGizmos = rotManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(rotGizmos);
        float diag = 3f / MathF.Sqrt(2f);
        rotManager.TrySelectGizmo(new Ray(new Vector3(diag, 5f, diag), new Vector3(0f, -1f, 0f)));
        Assert.True(rotManager.IsMovingGizmo);

        rotManager.MouseMoveGizmos(Matrix.Identity, deltaX: 90, deltaY: 0, grid: false);

        var expectedCamA = new AssetCAM("ref_cam_a", Vector3.Zero, AssetTemplate.Null);
        expectedCamA.ApplyRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, 90f);
        var expectedCamB = new AssetCAM("ref_cam_b", Vector3.Zero, AssetTemplate.Null);
        expectedCamB.ApplyRotation(Vector3.UnitX, Vector3.UnitY, Vector3.UnitY, 90f);

        Assert.Equal((float)expectedCamA.NormalizedForwardX, (float)camA.NormalizedForwardX, 3);
        Assert.Equal((float)expectedCamA.NormalizedForwardZ, (float)camA.NormalizedForwardZ, 3);
        Assert.Equal((float)expectedCamB.NormalizedForwardX, (float)camB.NormalizedForwardX, 3);
        Assert.Equal((float)expectedCamB.NormalizedForwardZ, (float)camB.NormalizedForwardZ, 3);
        rotManager.FinishGizmoMovement();
    }

    [Fact]
    public void PositionMode_BoxAssets_GridSnapPreservesThicknessAndMidpointAlignment()
    {
        var trigThin = new AssetTRIG("trig_snap_thin", new Vector3(0.1f, 0f, 0f), AssetTemplate.Box_Trigger)
        {
            MinimumX = -0.1f, MinimumY = -0.2f, MinimumZ = -0.2f,
            MaximumX = 0.3f, MaximumY = 0.2f, MaximumZ = 0.2f
        };
        var trigOffset = new AssetTRIG("trig_snap_offset", new Vector3(0.3f, 0f, 0f), AssetTemplate.Box_Trigger)
        {
            MinimumX = 0f, MinimumY = -0.5f, MinimumZ = -0.5f,
            MaximumX = 1.0f, MaximumY = 0.5f, MaximumZ = 0.5f
        };
        var voluThin = new AssetVOLU("volu_snap_thin", new Vector3(5.2f, 0f, 0f), AssetTemplate.Volume_Box);
        var vbox = (VolumeBox)voluThin.VolumeShape;
        vbox.SetPositions(5.0f, -0.2f, -0.2f, 5.4f, 0.2f, 0.2f);

        const float trigThinWidth = 0.4f;
        const float trigOffsetWidth = 1.0f;
        const float trigOffsetMidpointDelta = 0.2f; // midpoint (0.5) - position (0.3)
        const float voluThinWidth = 0.4f;

        var selected = new List<AssetHost> { AssetHost.FromLegacy(trigThin, Platform.GameCube), AssetHost.FromLegacy(trigOffset, Platform.GameCube), AssetHost.FromLegacy(voluThin, Platform.GameCube) };
        var manager = new GizmoManager(() => selected, new Vector3(2f, 2f, 2f))
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(2f, 0f, -16f), out _);
        Assert.NotNull(gizmos);
        var xGizmo = gizmos[0];
        Assert.Equal(GizmoType.X, xGizmo.Type);

        manager.TrySelectGizmo(new Ray(xGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(manager.IsMovingGizmo);

        // Move 1 (grid: true): deltaX = 10 => +1.0
        // trigThin: 0.1 + 1.0 = 1.1 -> snaps to 2.0 (delta +1.9) => [1.8, 2.2]
        // trigOffset: 0.3 + 1.0 = 1.3 -> snaps to 2.0 (delta +1.7) => [1.7, 2.7]
        // voluThin: 5.2 + 1.0 = 6.2 -> snaps to 6.0 (delta +0.8) => [5.8, 6.2]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: true);

        Assert.Equal(2.0f, (float)trigThin.PositionX, 3);
        Assert.Equal(1.8f, (float)trigThin.MinimumX, 3);
        Assert.Equal(2.2f, (float)trigThin.MaximumX, 3);
        Assert.Equal(trigThinWidth, (float)trigThin.MaximumX - (float)trigThin.MinimumX, 3);
        Assert.Equal((float)trigThin.PositionX, ((float)trigThin.MinimumX + (float)trigThin.MaximumX) * 0.5f, 3);

        Assert.Equal(2.0f, (float)trigOffset.PositionX, 3);
        Assert.Equal(1.7f, (float)trigOffset.MinimumX, 3);
        Assert.Equal(2.7f, (float)trigOffset.MaximumX, 3);
        Assert.Equal(trigOffsetWidth, (float)trigOffset.MaximumX - (float)trigOffset.MinimumX, 3);
        Assert.Equal(trigOffsetMidpointDelta, ((float)trigOffset.MinimumX + (float)trigOffset.MaximumX) * 0.5f - (float)trigOffset.PositionX, 3);

        Assert.Equal(6.0f, (float)voluThin.PositionX, 3);
        Assert.Equal(5.8f, (float)vbox.MinimumX, 3);
        Assert.Equal(6.2f, (float)vbox.MaximumX, 3);
        Assert.Equal(voluThinWidth, (float)vbox.MaximumX - (float)vbox.MinimumX, 3);
        Assert.Equal((float)voluThin.PositionX, ((float)vbox.MinimumX + (float)vbox.MaximumX) * 0.5f, 3);

        // Move 2 (repeated move, grid: true): deltaX = 20 => total +3.0
        // trigThin: 0.1 + 3.0 = 3.1 -> snaps to 4.0 (delta +3.9) => [3.8, 4.2]
        // trigOffset: 0.3 + 3.0 = 3.3 -> snaps to 4.0 (delta +3.7) => [3.7, 4.7]
        // voluThin: 5.2 + 3.0 = 8.2 -> snaps to 8.0 (delta +2.8) => [7.8, 8.2]
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 20, deltaY: 0, grid: true);

        Assert.Equal(4.0f, (float)trigThin.PositionX, 3);
        Assert.Equal(3.8f, (float)trigThin.MinimumX, 3);
        Assert.Equal(4.2f, (float)trigThin.MaximumX, 3);
        Assert.Equal(trigThinWidth, (float)trigThin.MaximumX - (float)trigThin.MinimumX, 3);
        Assert.Equal((float)trigThin.PositionX, ((float)trigThin.MinimumX + (float)trigThin.MaximumX) * 0.5f, 3);

        Assert.Equal(4.0f, (float)trigOffset.PositionX, 3);
        Assert.Equal(3.7f, (float)trigOffset.MinimumX, 3);
        Assert.Equal(4.7f, (float)trigOffset.MaximumX, 3);
        Assert.Equal(trigOffsetWidth, (float)trigOffset.MaximumX - (float)trigOffset.MinimumX, 3);
        Assert.Equal(trigOffsetMidpointDelta, ((float)trigOffset.MinimumX + (float)trigOffset.MaximumX) * 0.5f - (float)trigOffset.PositionX, 3);

        Assert.Equal(8.0f, (float)voluThin.PositionX, 3);
        Assert.Equal(7.8f, (float)vbox.MinimumX, 3);
        Assert.Equal(8.2f, (float)vbox.MaximumX, 3);
        Assert.Equal(voluThinWidth, (float)vbox.MaximumX - (float)vbox.MinimumX, 3);
        Assert.Equal((float)voluThin.PositionX, ((float)vbox.MinimumX + (float)vbox.MaximumX) * 0.5f, 3);

        // Move 3 (mid-drag toggle grid off): evaluates exact unsnapped +3.0 offset from originals
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: false);

        Assert.Equal(3.1f, (float)trigThin.PositionX, 3);
        Assert.Equal(2.9f, (float)trigThin.MinimumX, 3);
        Assert.Equal(3.3f, (float)trigThin.MaximumX, 3);
        Assert.Equal(trigThinWidth, (float)trigThin.MaximumX - (float)trigThin.MinimumX, 3);

        Assert.Equal(3.3f, (float)trigOffset.PositionX, 3);
        Assert.Equal(3.0f, (float)trigOffset.MinimumX, 3);
        Assert.Equal(4.0f, (float)trigOffset.MaximumX, 3);
        Assert.Equal(trigOffsetWidth, (float)trigOffset.MaximumX - (float)trigOffset.MinimumX, 3);
        Assert.Equal(trigOffsetMidpointDelta, ((float)trigOffset.MinimumX + (float)trigOffset.MaximumX) * 0.5f - (float)trigOffset.PositionX, 3);

        Assert.Equal(8.2f, (float)voluThin.PositionX, 3);
        Assert.Equal(8.0f, (float)vbox.MinimumX, 3);
        Assert.Equal(8.4f, (float)vbox.MaximumX, 3);
        Assert.Equal(voluThinWidth, (float)vbox.MaximumX - (float)vbox.MinimumX, 3);

        // Move 4 (mid-drag toggle grid back on): returns to exact snapped bounds without drift
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: true);

        Assert.Equal(4.0f, (float)trigThin.PositionX, 3);
        Assert.Equal(3.8f, (float)trigThin.MinimumX, 3);
        Assert.Equal(4.2f, (float)trigThin.MaximumX, 3);
        Assert.Equal(4.0f, (float)trigOffset.PositionX, 3);
        Assert.Equal(3.7f, (float)trigOffset.MinimumX, 3);
        Assert.Equal(4.7f, (float)trigOffset.MaximumX, 3);
        Assert.Equal(8.0f, (float)voluThin.PositionX, 3);
        Assert.Equal(7.8f, (float)vbox.MinimumX, 3);
        Assert.Equal(8.2f, (float)vbox.MaximumX, 3);

        manager.FinishGizmoMovement();
    }

    [Fact]
    public void PositionLocalMode_AssetUI_InvertsYDisplacementAcrossFreeGridAndRotatedCases()
    {
        // Case 1 & 2: Unrotated AssetUI in PositionLocal mode for both grid: false and grid: true
        var uiFree = new AssetUI("ui_local_y_free", new Vector3(10f, 100f, 0f));
        var uiSnapped = new AssetUI("ui_local_y_snapped", new Vector3(10f, 100f, 0f));

        var freeManager = new GizmoManager(() => [AssetHost.FromLegacy(uiFree, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };
        var snappedManager = new GizmoManager(() => [AssetHost.FromLegacy(uiSnapped, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var freeGizmos = freeManager.UpdateActiveGizmos(new Vector3(10f, 100f, -12f), out _);
        var snappedGizmos = snappedManager.UpdateActiveGizmos(new Vector3(10f, 100f, -12f), out _);
        Assert.NotNull(freeGizmos);
        Assert.NotNull(snappedGizmos);

        var freeYGizmo = freeGizmos[1];
        var snappedYGizmo = snappedGizmos[1];
        Assert.Equal(GizmoType.Y, freeYGizmo.Type);
        Assert.Equal(GizmoType.Y, snappedYGizmo.Type);

        freeManager.TrySelectGizmo(new Ray(freeYGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        snappedManager.TrySelectGizmo(new Ray(snappedYGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(freeManager.IsMovingGizmo);
        Assert.True(snappedManager.IsMovingGizmo);

        // Identity viewProjection maps +Y to +NDC Y => deltaY = -10 gives positive projection (+10 * 0.1 = +1.0)
        // AssetUI inverts Y so both free and snapped must move from 100 -> 99 while X and Z stay unchanged
        freeManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: -10, grid: false);
        snappedManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: -10, grid: true);

        Assert.Equal(10f, (float)uiFree.PositionX, 3);
        Assert.Equal(99f, (float)uiFree.PositionY, 3);
        Assert.Equal(0f, (float)uiFree.PositionZ, 3);
        Assert.Equal(10f, (float)uiSnapped.PositionX, 3);
        Assert.Equal(99f, (float)uiSnapped.PositionY, 3);
        Assert.Equal(0f, (float)uiSnapped.PositionZ, 3);

        freeManager.FinishGizmoMovement();
        snappedManager.FinishGizmoMovement();

        // Case 3: Rotated AssetUI (Roll = 45 deg) so local Y has both X and Y world components
        var uiRotated = new AssetUI("ui_local_y_rotated", new Vector3(10f, 100f, 5f))
        {
            Roll = 45f
        };
        var rotatedManager = new GizmoManager(() => [AssetHost.FromLegacy(uiRotated, Platform.GameCube)], Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var rotatedGizmos = rotatedManager.UpdateActiveGizmos(new Vector3(10f, 100f, -7f), out _);
        Assert.NotNull(rotatedGizmos);
        var rotatedYGizmo = rotatedGizmos[1];
        Assert.Equal(GizmoType.Y, rotatedYGizmo.Type);

        rotatedManager.TrySelectGizmo(new Ray(rotatedYGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(rotatedManager.IsMovingGizmo);

        Vector3 localYAxis = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, rotatedYGizmo.Rotation));
        Assert.True(localYAxis.Y > 0.5f);
        Assert.True(MathF.Abs(localYAxis.X) > 0.5f);

        // Transpose of orthonormal gizmo rotation maps localYAxis directly to +screenY (-deltaY)
        Matrix rotatedViewProjection = Matrix.Transpose(rotatedYGizmo.Rotation);

        // Free move: offset = +1.0 => X and Z follow +localYAxis, Y moves opposite to world +Y (-localYAxis.Y)
        rotatedManager.MouseMoveGizmos(rotatedViewProjection, deltaX: 0, deltaY: -10, grid: false);
        Assert.Equal(10f + localYAxis.X, (float)uiRotated.PositionX, 3);
        Assert.Equal(100f - localYAxis.Y, (float)uiRotated.PositionY, 3);
        Assert.Equal(5f + localYAxis.Z, (float)uiRotated.PositionZ, 3);

        // Snapped move: additional deltaY = -10 => total offset = +2.0 (snapped)
        rotatedManager.MouseMoveGizmos(rotatedViewProjection, deltaX: 0, deltaY: -10, grid: true);
        Assert.Equal(10f + localYAxis.X * 2f, (float)uiRotated.PositionX, 3);
        Assert.Equal(100f - localYAxis.Y * 2f, (float)uiRotated.PositionY, 3);
        Assert.Equal(5f + localYAxis.Z * 2f, (float)uiRotated.PositionZ, 3);

        rotatedManager.FinishGizmoMovement();
    }
}
