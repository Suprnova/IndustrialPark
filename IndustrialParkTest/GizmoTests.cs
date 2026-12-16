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
        var selected = new List<Asset> { asset1, asset2, asset3 };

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
        var selected = new List<Asset> { trig1 };

        var manager = new GizmoManager(() => selected, Vector3.One)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(gizmos);
        Assert.Equal(6, gizmos.Length);

        // Add second box so SaveOriginalPositionsBoxes captures both boxes
        selected.Add(trig2);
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
        var selected = new List<Asset> { asset1, asset2, asset3 };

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

        var selected = new List<Asset> { trig, volu };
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

        var selected = new List<Asset> { boxVolu };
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
        var selectedSphere = new List<Asset> { sphereVolu };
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
}
