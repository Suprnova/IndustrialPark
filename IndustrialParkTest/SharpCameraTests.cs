using IndustrialPark;
using IndustrialPark.Assets;
using SharpDX;
using Xunit;

namespace IndustrialParkTest;

public class SharpCameraTests
{
    [Fact]
    public void IdleUpdate_DoesNotChangeBasisOrRaiseEvent()
    {
        var camera = new SharpCamera();
        int eventCount = 0;
        camera.CameraChangedEvent += _ => eventCount++;

        Vector3 initialForward = camera.Forward;
        Vector3 initialRight = camera.Right;
        Vector3 initialUp = camera.Up;

        camera.Update();

        Assert.Equal(0, eventCount);
        Assert.Equal(initialForward, camera.Forward);
        Assert.Equal(initialRight, camera.Right);
        Assert.Equal(initialUp, camera.Up);
    }

    [Fact]
    public void PropertySetters_GuardEqualAssignments_AndRaiseEventOnChange()
    {
        var camera = new SharpCamera();
        int eventCount = 0;
        camera.CameraChangedEvent += _ => eventCount++;

        // Equal assignments are no-ops
        camera.Yaw = 0f;
        camera.Pitch = 0f;
        camera.Roll = 0f;
        camera.Speed = SharpCamera.DEFAULT_SPEED;
        camera.SpeedRot = SharpCamera.DEFAULT_SPEED_ROT;
        camera.SetPosition(Vector3.Zero);
        Assert.Equal(0, eventCount);

        // Distinct assignments raise event once each
        camera.Yaw = 45f;
        Assert.Equal(1, eventCount);
        camera.Yaw = 45f;
        Assert.Equal(1, eventCount);

        camera.Pitch = 15f;
        Assert.Equal(2, eventCount);
        camera.Pitch = 15f;
        Assert.Equal(2, eventCount);

        camera.Roll = 10f;
        Assert.Equal(3, eventCount);
        camera.Roll = 10f;
        Assert.Equal(3, eventCount);

        camera.Speed = 50f;
        Assert.Equal(4, eventCount);
        camera.Speed = 50f;
        Assert.Equal(4, eventCount);

        // Clamped Speed below minimum fires once, then stays a no-op
        camera.Speed = -5f;
        Assert.Equal(0.0001f, camera.Speed);
        Assert.Equal(5, eventCount);
        camera.Speed = -10f;
        Assert.Equal(5, eventCount);

        camera.SpeedRot = 40f;
        Assert.Equal(6, eventCount);
        camera.SpeedRot = 40f;
        Assert.Equal(6, eventCount);

        camera.SpeedRot = 0f;
        Assert.Equal(0.0001f, camera.SpeedRot);
        Assert.Equal(7, eventCount);
        camera.SpeedRot = -1f;
        Assert.Equal(7, eventCount);

        var targetPos = new Vector3(1f, 2f, 3f);
        camera.SetPosition(targetPos);
        Assert.Equal(targetPos, camera.Position);
        Assert.Equal(8, eventCount);
        camera.SetPosition(targetPos);
        Assert.Equal(8, eventCount);
    }

    [Fact]
    public void AddPitch_ClampsToMaxPitchBounds_AndSkipsEventAtBoundary()
    {
        var camera = new SharpCamera();
        int eventCount = 0;
        camera.CameraChangedEvent += _ => eventCount++;

        // Push past +MAX_PITCH (negative factor increases pitch)
        camera.AddPitch(-1000f);
        Assert.Equal(SharpCamera.MAX_PITCH, camera.Pitch);
        Assert.Equal(1, eventCount);

        // Further upward pitch at the upper bound is a no-op
        camera.AddPitch(-100f);
        Assert.Equal(SharpCamera.MAX_PITCH, camera.Pitch);
        Assert.Equal(1, eventCount);

        // Push past -MAX_PITCH (positive factor decreases pitch)
        camera.AddPitch(2000f);
        Assert.Equal(-SharpCamera.MAX_PITCH, camera.Pitch);
        Assert.Equal(2, eventCount);

        // Further downward pitch at the lower bound is a no-op
        camera.AddPitch(100f);
        Assert.Equal(-SharpCamera.MAX_PITCH, camera.Pitch);
        Assert.Equal(2, eventCount);
    }

    [Fact]
    public void Mutators_RaiseCameraChangedEventOnChange_AndSkipOnNoOp()
    {
        var camera = new SharpCamera();
        int eventCount = 0;
        camera.CameraChangedEvent += _ => eventCount++;

        // Zero-factor / no-op calls should not raise events
        camera.AddPositionForward(0f);
        camera.AddPositionSideways(0f);
        camera.AddPositionUp(0f);
        camera.AddYaw(0f);
        camera.AddPitch(0f);
        camera.AddRoll(0f);
        camera.ResetRoll();
        camera.IncreaseCameraSpeed(0f);
        camera.IncreaseCameraRotationSpeed(0f);
        Assert.Equal(0, eventCount);

        // Non-zero mutators should each raise an event
        camera.AddPositionForward(1f);
        Assert.Equal(1, eventCount);

        camera.AddPositionSideways(1f);
        Assert.Equal(2, eventCount);

        camera.AddPositionUp(1f);
        Assert.Equal(3, eventCount);

        camera.AddYaw(1f);
        Assert.Equal(4, eventCount);

        camera.AddPitch(1f);
        Assert.Equal(5, eventCount);

        camera.AddRoll(1f);
        Assert.Equal(6, eventCount);

        camera.ResetRoll();
        Assert.Equal(0f, camera.Roll);
        Assert.Equal(7, eventCount);

        camera.ResetRoll();
        Assert.Equal(7, eventCount);

        camera.IncreaseCameraSpeed(5f);
        Assert.Equal(8, eventCount);

        camera.IncreaseCameraRotationSpeed(5f);
        Assert.Equal(9, eventCount);

        camera.Reset();
        Assert.Equal(10, eventCount);
        Assert.Equal(Vector3.Zero, camera.Position);
        Assert.Equal(Vector3.ForwardRH, camera.Forward);
        Assert.Equal(Vector3.Right, camera.Right);
        Assert.Equal(Vector3.Up, camera.Up);
        Assert.Equal(0f, camera.Yaw);
        Assert.Equal(0f, camera.Pitch);
        Assert.Equal(0f, camera.Roll);
    }

    [Fact]
    public void DirtyRotation_UpdateRecomputesBasisVectors()
    {
        var camera = new SharpCamera();

        // AddYaw marks rotation dirty without immediately recomputing Forward
        camera.AddYaw(180f); // -30 * 180 / 60 = -90 degrees
        Assert.Equal(Vector3.ForwardRH, camera.Forward);

        camera.Update();

        // Rotating ForwardRH (0, 0, -1) by -90 degrees around Y gives (1, 0, 0)
        Assert.Equal(1f, camera.Forward.X, precision: 4);
        Assert.Equal(0f, camera.Forward.Y, precision: 4);
        Assert.Equal(0f, camera.Forward.Z, precision: 4);
    }

    [Fact]
    public void SetPositionFlyEntry_ClearsRotationDirty_SoUpdatePreservesExactBasis()
    {
        var camera = new SharpCamera();
        int eventCount = 0;
        camera.CameraChangedEvent += _ => eventCount++;

        // Mark rotation dirty first
        camera.AddYaw(30f);
        Assert.Equal(1, eventCount);

        var frame = new FlyFrame
        {
            CameraPosition = new WireVector(10f, 20f, 30f),
            CameraNormalizedBackward = new WireVector(0f, -1f, 0f),
            CameraNormalizedUp = new WireVector(0f, 0f, 1f),
            CameraNormalizedRight = new WireVector(-1f, 0f, 0f),
        };

        camera.SetPositionFlyEntry(frame);
        Assert.Equal(2, eventCount);

        Vector3 expectedForward = camera.Forward;
        Vector3 expectedUp = camera.Up;
        Vector3 expectedRight = camera.Right;

        // Subsequent Update() on the next MainLoop tick must not overwrite the fly frame basis
        camera.Update();

        Assert.Equal(new Vector3(10f, 20f, 30f), camera.Position);
        Assert.Equal(expectedForward, camera.Forward);
        Assert.Equal(expectedUp, camera.Up);
        Assert.Equal(expectedRight, camera.Right);
    }

    [Fact]
    public void SetPositionCamera_ZeroLengthVectors_ProducesFiniteOrthonormalBasis()
    {
        var camera = new SharpCamera();
        var cam = new AssetCAM("ZERO_CAM", new Vector3(1f, 2f, 3f), IndustrialPark.Archives.AssetTemplate.Null)
        {
            NormalizedForwardX = 0f,
            NormalizedForwardY = 0f,
            NormalizedForwardZ = 0f,
            NormalizedUpX = 0f,
            NormalizedUpY = 0f,
            NormalizedUpZ = 0f,
        };

        camera.SetPositionCamera(cam);

        AssertFiniteOrthonormalCamera(camera);
        Assert.Equal(new Vector3(1f, 2f, 3f), camera.Position);
    }

    [Theory]
    [InlineData(0f, 1f, 0f, 0f, 1f, 0f)]
    [InlineData(0f, -1f, 0f, 0f, 1f, 0f)]
    [InlineData(0f, 0f, -1f, 0f, 0f, 1f)]
    [InlineData(1f, 0f, 0f, -2f, 0f, 0f)]
    public void SetPositionCamera_CollinearVectors_ProducesFiniteOrthonormalBasis(
        float fx, float fy, float fz,
        float ux, float uy, float uz)
    {
        var camera = new SharpCamera();
        var cam = new AssetCAM("COLLINEAR_CAM", new Vector3(4f, 5f, 6f), IndustrialPark.Archives.AssetTemplate.Null)
        {
            NormalizedForwardX = fx,
            NormalizedForwardY = fy,
            NormalizedForwardZ = fz,
            NormalizedUpX = ux,
            NormalizedUpY = uy,
            NormalizedUpZ = uz,
        };

        camera.SetPositionCamera(cam);

        AssertFiniteOrthonormalCamera(camera);
    }

    [Fact]
    public void SetPositionCamera_NonFiniteVectors_ProducesFiniteOrthonormalBasis()
    {
        var camera = new SharpCamera();
        var cam = new AssetCAM("NAN_CAM", new Vector3(float.NaN, float.PositiveInfinity, float.NegativeInfinity), IndustrialPark.Archives.AssetTemplate.Null)
        {
            NormalizedForwardX = float.NaN,
            NormalizedForwardY = float.PositiveInfinity,
            NormalizedForwardZ = 0f,
            NormalizedUpX = float.NegativeInfinity,
            NormalizedUpY = float.NaN,
            NormalizedUpZ = 1f,
        };

        camera.SetPositionCamera(cam);

        AssertFiniteOrthonormalCamera(camera);
        Assert.Equal(Vector3.Zero, camera.Position);
    }

    private static void AssertFiniteOrthonormalCamera(SharpCamera camera)
    {
        Assert.True(float.IsFinite(camera.Position.X) && float.IsFinite(camera.Position.Y) && float.IsFinite(camera.Position.Z));
        Assert.True(float.IsFinite(camera.Forward.X) && float.IsFinite(camera.Forward.Y) && float.IsFinite(camera.Forward.Z));
        Assert.True(float.IsFinite(camera.Right.X) && float.IsFinite(camera.Right.Y) && float.IsFinite(camera.Right.Z));
        Assert.True(float.IsFinite(camera.Up.X) && float.IsFinite(camera.Up.Y) && float.IsFinite(camera.Up.Z));
        Assert.True(float.IsFinite(camera.Yaw));
        Assert.True(float.IsFinite(camera.Pitch));
        Assert.True(float.IsFinite(camera.Roll));

        Assert.Equal(1f, camera.Forward.Length(), precision: 4);
        Assert.Equal(1f, camera.Right.Length(), precision: 4);
        Assert.Equal(1f, camera.Up.Length(), precision: 4);

        Assert.Equal(0f, Vector3.Dot(camera.Forward, camera.Right), precision: 4);
        Assert.Equal(0f, Vector3.Dot(camera.Forward, camera.Up), precision: 4);
        Assert.Equal(0f, Vector3.Dot(camera.Right, camera.Up), precision: 4);
    }
}
