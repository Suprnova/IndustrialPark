using IndustrialPark;
using IndustrialPark.Assets;
using SharpDX;
using System;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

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

        camera.SetCameraBasis(new Vector3(1f, 2f, 3f), Vector3.Zero, Vector3.Zero);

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

        camera.SetCameraBasis(new Vector3(4f, 5f, 6f), new Vector3(fx, fy, fz), new Vector3(ux, uy, uz));

        AssertFiniteOrthonormalCamera(camera);
    }

    [Fact]
    public void SetPositionCamera_NonFiniteVectors_ProducesFiniteOrthonormalBasis()
    {
        var camera = new SharpCamera();

        camera.SetCameraBasis(
            new Vector3(float.NaN, float.PositiveInfinity, float.NegativeInfinity),
            new Vector3(float.NaN, float.PositiveInfinity, 0f),
            new Vector3(float.NegativeInfinity, float.NaN, 1f));

        AssertFiniteOrthonormalCamera(camera);
        Assert.Equal(Vector3.Zero, camera.Position);
    }

    [Theory]
    [InlineData(140f)]
    [InlineData(160f)]
    [InlineData(179f)]
    [InlineData(200f)]
    public void BiggerFovProjectionMatrix_HighFov_ClampsBelowPiWithoutInvertingFrustum(float fovDegrees)
    {
        var camera = new SharpCamera
        {
            FieldOfView = MathUtil.DegreesToRadians(fovDegrees),
            AspectRatio = 16f / 9f,
            NearPlane = 0.1f,
            FarPlane = 10000f,
        };

        Matrix proj = camera.BiggerFovProjectionMatrix;

        AssertFiniteMatrix(proj);
        Assert.True(proj.M11 > 0f, $"Expected positive M11 for non-inverted frustum, got {proj.M11}");
        Assert.True(proj.M22 > 0f, $"Expected positive M22 for non-inverted frustum, got {proj.M22}");
    }

    [Theory]
    [InlineData(0f, 0.1f, 1000f)]
    [InlineData(-1.5f, 0.1f, 1000f)]
    [InlineData(float.NaN, 0.1f, 1000f)]
    [InlineData(1.6f, 100f, 100f)]
    [InlineData(1.6f, 500f, 100f)]
    [InlineData(1.6f, -1f, 100f)]
    [InlineData(1.6f, float.NaN, float.PositiveInfinity)]
    public void ProjectionMatrices_GuardInvalidAspectAndPlanes(float aspect, float nearPlane, float farPlane)
    {
        var camera = new SharpCamera
        {
            FieldOfView = MathUtil.DegreesToRadians(60f),
            AspectRatio = aspect,
            NearPlane = nearPlane,
            FarPlane = farPlane,
        };

        Matrix proj = camera.ProjectionMatrix;
        Matrix bigger = camera.BiggerFovProjectionMatrix;

        AssertFiniteMatrix(proj);
        AssertFiniteMatrix(bigger);
        Assert.True(proj.M11 > 0f && proj.M22 > 0f);
        Assert.True(bigger.M11 > 0f && bigger.M22 > 0f);
    }

    private sealed class CountingPickAdapter(uint id, BoundingBox box) : IAssetRenderAdapter, IAssetPickAdapter
    {
        public int BoundingBoxCallCount { get; private set; }
        public uint AssetID => id;
        public object TargetAsset => null;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public bool IsUIAsset => false;
        public Matrix World => Matrix.Identity;

        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;

        public BoundingBox GetBoundingBox()
        {
            BoundingBoxCallCount++;
            return box;
        }
    }

    private sealed class StubPositionableAsset(uint id) : IPositionableAsset
    {
        public AssetSingle PositionX { get; set; }
        public AssetSingle PositionY { get; set; }
        public AssetSingle PositionZ { get; set; }
        public uint assetID => id;
        public bool isSelected => false;
    }

    [Fact]
    public void ShowAssetOnViewport_NonCubicBox_FramesAlongForwardAndCallsGetBoundingBoxOnce()
    {
        var camera = new SharpCamera();
        camera.Yaw = 35f;
        camera.Pitch = -20f;

        var box = new BoundingBox(new Vector3(-50f, -1f, -1f), new Vector3(50f, 1f, 1f));
        var pickAdapter = new CountingPickAdapter(1, box);
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        assetRenderer.AddRenderAdapter(pickAdapter, pickAdapter);
        var positionable = new StubPositionableAsset(1);

        camera.ShowAssetOnViewport(positionable, assetRenderer);

        Assert.Equal(1, pickAdapter.BoundingBoxCallCount);

        Vector3 toCenter = box.Center - camera.Position;
        float expectedDistance = 10f + 0.5f * box.Size.Length();
        Assert.Equal(expectedDistance, toCenter.Length(), precision: 3);

        Vector3 dirToCenter = Vector3.Normalize(toCenter);
        Assert.Equal(camera.Forward.X, dirToCenter.X, precision: 4);
        Assert.Equal(camera.Forward.Y, dirToCenter.Y, precision: 4);
        Assert.Equal(camera.Forward.Z, dirToCenter.Z, precision: 4);
    }

    [Fact]
    public void SetPositionFlyEntry_NonFiniteZeroAndCollinearVectors_ProducesFiniteOrthonormalBasis()
    {
        var camera = new SharpCamera();

        // Non-finite
        camera.SetPositionFlyEntry(new FlyFrame
        {
            CameraPosition = new WireVector(float.NaN, float.PositiveInfinity, 5f),
            CameraNormalizedBackward = new WireVector(float.NaN, 0f, 0f),
            CameraNormalizedUp = new WireVector(0f, float.NegativeInfinity, 0f),
            CameraNormalizedRight = new WireVector(0f, 0f, float.NaN),
        });
        AssertFiniteOrthonormalCamera(camera);
        Assert.Equal(new Vector3(0f, 0f, 5f), camera.Position);

        // Zero-length
        camera.SetPositionFlyEntry(new FlyFrame
        {
            CameraPosition = new WireVector(1f, 2f, 3f),
            CameraNormalizedBackward = new WireVector(0f, 0f, 0f),
            CameraNormalizedUp = new WireVector(0f, 0f, 0f),
            CameraNormalizedRight = new WireVector(0f, 0f, 0f),
        });
        AssertFiniteOrthonormalCamera(camera);

        // Collinear forward and up
        camera.SetPositionFlyEntry(new FlyFrame
        {
            CameraPosition = new WireVector(4f, 5f, 6f),
            CameraNormalizedBackward = new WireVector(0f, -1f, 0f),
            CameraNormalizedUp = new WireVector(0f, 1f, 0f),
            CameraNormalizedRight = new WireVector(0f, 0f, 0f),
        });
        AssertFiniteOrthonormalCamera(camera);
    }

    [Fact]
    public void PitchSetter_ClampsToMaxPitch_AndIgnoresNonFinite()
    {
        var camera = new SharpCamera();
        int eventCount = 0;
        camera.CameraChangedEvent += _ => eventCount++;

        camera.Pitch = 120f;
        Assert.Equal(SharpCamera.MAX_PITCH, camera.Pitch);
        Assert.Equal(1, eventCount);

        // Setting another value above MAX_PITCH clamps to same bound and is a no-op
        camera.Pitch = 200f;
        Assert.Equal(SharpCamera.MAX_PITCH, camera.Pitch);
        Assert.Equal(1, eventCount);

        camera.Pitch = -150f;
        Assert.Equal(-SharpCamera.MAX_PITCH, camera.Pitch);
        Assert.Equal(2, eventCount);

        // Non-finite values are ignored
        camera.Pitch = float.NaN;
        camera.Pitch = float.PositiveInfinity;
        camera.Pitch = float.NegativeInfinity;
        Assert.Equal(-SharpCamera.MAX_PITCH, camera.Pitch);
        Assert.Equal(2, eventCount);
    }

    [Fact]
    public void SpeedAndSpeedRot_IgnoreNaNAndInfinity_PreservingPreviousValues()
    {
        var camera = new SharpCamera();
        int eventCount = 0;
        camera.CameraChangedEvent += _ => eventCount++;

        camera.Speed = float.NaN;
        camera.Speed = float.PositiveInfinity;
        camera.Speed = float.NegativeInfinity;
        Assert.Equal(SharpCamera.DEFAULT_SPEED, camera.Speed);

        camera.SpeedRot = float.NaN;
        camera.SpeedRot = float.PositiveInfinity;
        camera.SpeedRot = float.NegativeInfinity;
        Assert.Equal(SharpCamera.DEFAULT_SPEED_ROT, camera.SpeedRot);

        Assert.Equal(0, eventCount);
    }

    private static SceneFogState CreateFog(float endDistance) =>
        new(AssetID: 1u, FogColor: Vector4.One, BackgroundColor: Vector4.Zero, StartDistance: 0f, EndDistance: endDistance);

    [Fact]
    public void ResolveEffectiveFarPlane_ActiveVisibleFogShorterThanCamera_UsesFogEndDistance()
    {
        SceneFogState fog = CreateFog(750f);

        float effective = SharpCamera.ResolveEffectiveFarPlane(10000f, fog, fogHidden: false);

        Assert.Equal(750f, effective);
    }

    [Fact]
    public void ResolveEffectiveFarPlane_HiddenOrNullFog_UsesClampedCameraFarPlane()
    {
        SceneFogState fog = CreateFog(500f);

        Assert.Equal(25000f, SharpCamera.ResolveEffectiveFarPlane(25000f, fog, fogHidden: true));
        Assert.Equal(25000f, SharpCamera.ResolveEffectiveFarPlane(25000f, activeFog: null, fogHidden: false));
        Assert.Equal(SharpCamera.DEFAULT_FAR_PLANE, SharpCamera.ResolveEffectiveFarPlane(float.NaN, activeFog: null, fogHidden: false));
        Assert.Equal(SharpCamera.MAX_FAR_PLANE, SharpCamera.ResolveEffectiveFarPlane(SharpCamera.MAX_FAR_PLANE * 2f, fog, fogHidden: true));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void ResolveEffectiveFarPlane_NonFiniteFogEndDistance_FallsBackToClampedCameraFarPlane(float fogEndDistance)
    {
        SceneFogState fog = CreateFog(fogEndDistance);

        // Must preserve custom user draw distance larger than DEFAULT_FAR_PLANE
        Assert.Equal(50000f, SharpCamera.ResolveEffectiveFarPlane(50000f, fog, fogHidden: false));
        Assert.Equal(1500f, SharpCamera.ResolveEffectiveFarPlane(1500f, fog, fogHidden: false));
    }

    [Theory]
    [InlineData(0f, SharpCamera.MIN_FAR_PLANE)]
    [InlineData(-250f, SharpCamera.MIN_FAR_PLANE)]
    [InlineData(0.25f, SharpCamera.MIN_FAR_PLANE)]
    [InlineData(2000000f, 15000f)]
    public void ResolveEffectiveFarPlane_OutOfRangeOrNonPositiveFogEndDistance_ClampsSafely(float fogEndDistance, float expected)
    {
        SceneFogState fog = CreateFog(fogEndDistance);

        Assert.Equal(expected, SharpCamera.ResolveEffectiveFarPlane(15000f, fog, fogHidden: false));
    }

    [Fact]
    public void ResolveEffectiveFarPlane_FogLargerThanCameraFarPlane_DoesNotExceedCameraFarPlane()
    {
        SceneFogState fog = CreateFog(5000f);

        Assert.Equal(1200f, SharpCamera.ResolveEffectiveFarPlane(1200f, fog, fogHidden: false));
        Assert.Equal(SharpCamera.MAX_FAR_PLANE, SharpCamera.ResolveEffectiveFarPlane(2000000f, CreateFog(3000000f), fogHidden: false));
    }

    [Fact]
    public void GetProjectionMatrices_UseProvidedFarPlane_WithoutMutatingCameraFarPlane()
    {
        float fov = MathUtil.DegreesToRadians(60f);
        float aspect = 16f / 9f;
        float nearPlane = 0.5f;
        float cameraFarPlane = 12000f;
        float effectiveFarPlane = 800f;

        var camera = new SharpCamera
        {
            FieldOfView = fov,
            AspectRatio = aspect,
            NearPlane = nearPlane,
            FarPlane = cameraFarPlane,
        };

        Matrix cachedProj = camera.ProjectionMatrix;
        Matrix cachedBiggerProj = camera.BiggerFovProjectionMatrix;

        Matrix expectedEffectiveProj = Matrix.PerspectiveFovRH(fov, aspect, nearPlane, effectiveFarPlane);
        Matrix expectedEffectiveBiggerProj = Matrix.PerspectiveFovRH(1.3f * fov, aspect, nearPlane, effectiveFarPlane);

        Matrix actualEffectiveProj = camera.GetProjectionMatrix(effectiveFarPlane);
        Matrix actualEffectiveBiggerProj = camera.GetBiggerFovProjectionMatrix(effectiveFarPlane);

        Assert.Equal(expectedEffectiveProj, actualEffectiveProj);
        Assert.Equal(expectedEffectiveBiggerProj, actualEffectiveBiggerProj);
        Assert.NotEqual(cachedProj, actualEffectiveProj);
        Assert.NotEqual(cachedBiggerProj, actualEffectiveBiggerProj);

        // Camera.FarPlane and cached camera-far-plane matrices remain unchanged
        Assert.Equal(cameraFarPlane, camera.FarPlane);
        Assert.Equal(cachedProj, camera.ProjectionMatrix);
        Assert.Equal(cachedBiggerProj, camera.BiggerFovProjectionMatrix);
        Assert.Equal(cachedProj, camera.GetProjectionMatrix(cameraFarPlane));
        Assert.Equal(cachedBiggerProj, camera.GetBiggerFovProjectionMatrix(cameraFarPlane));
    }

    [Theory]
    [InlineData(10f, 10f)]
    [InlineData(10f, 5f)]
    [InlineData(10f, 0f)]
    [InlineData(10f, -100f)]
    [InlineData(10f, float.NaN)]
    [InlineData(10f, float.PositiveInfinity)]
    [InlineData(20000f, 1000f)]
    public void GetProjectionMatrices_FarPlaneAtOrBelowNearPlaneOrNonFinite_UsesSafeFallbackWithoutMutatingFarPlane(
        float nearPlane, float requestedFarPlane)
    {
        float fov = MathUtil.DegreesToRadians(60f);
        float aspect = 16f / 9f;
        float cameraFarPlane = 50000f;

        var camera = new SharpCamera
        {
            FieldOfView = fov,
            AspectRatio = aspect,
            NearPlane = nearPlane,
            FarPlane = cameraFarPlane,
        };

        float expectedSafeFar = MathF.Max(SharpCamera.DEFAULT_FAR_PLANE, nearPlane + 1f);
        Matrix expectedProj = Matrix.PerspectiveFovRH(fov, aspect, nearPlane, expectedSafeFar);
        Matrix expectedBiggerProj = Matrix.PerspectiveFovRH(1.3f * fov, aspect, nearPlane, expectedSafeFar);

        Matrix proj = camera.GetProjectionMatrix(requestedFarPlane);
        Matrix biggerProj = camera.GetBiggerFovProjectionMatrix(requestedFarPlane);

        AssertFiniteMatrix(proj);
        AssertFiniteMatrix(biggerProj);
        Assert.Equal(expectedProj, proj);
        Assert.Equal(expectedBiggerProj, biggerProj);
        Assert.Equal(cameraFarPlane, camera.FarPlane);
    }

    [Fact]
    public void GetProjectionMatrices_CachesConstantFogEffectiveFarPlane_AndInvalidatesOnLensOrFarPlaneChanges()
    {
        float fov = MathUtil.DegreesToRadians(60f);
        float aspect = 16f / 9f;
        float nearPlane = 0.5f;
        float cameraFarPlane = 10000f;
        float fogFarPlane = 750f;

        var camera = new SharpCamera
        {
            FieldOfView = fov,
            AspectRatio = aspect,
            NearPlane = nearPlane,
            FarPlane = cameraFarPlane,
        };

        // Repeated calls with the same fog-clamped effectiveFarPlane compute once and do not touch default caches or FarPlane.
        Matrix fogProj1 = camera.GetProjectionMatrix(fogFarPlane);
        Matrix fogBigger1 = camera.GetBiggerFovProjectionMatrix(fogFarPlane);
        Assert.Equal(1, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(1, camera.OverrideBiggerFovProjectionMatrixComputeCount);
        Assert.Equal(0, camera.ProjectionMatrixComputeCount);
        Assert.Equal(0, camera.BiggerFovProjectionMatrixComputeCount);
        Assert.Equal(cameraFarPlane, camera.FarPlane);

        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(fogProj1, camera.GetProjectionMatrix(fogFarPlane));
            Assert.Equal(fogBigger1, camera.GetBiggerFovProjectionMatrix(fogFarPlane));
        }
        Assert.Equal(1, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(1, camera.OverrideBiggerFovProjectionMatrixComputeCount);

        // Matching Camera.FarPlane delegates to default cached matrices without recomputing overrides.
        Matrix defaultProj = camera.GetProjectionMatrix(cameraFarPlane);
        Matrix defaultBigger = camera.GetBiggerFovProjectionMatrix(cameraFarPlane);
        Assert.Equal(1, camera.ProjectionMatrixComputeCount);
        Assert.Equal(1, camera.BiggerFovProjectionMatrixComputeCount);
        Assert.Equal(1, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(1, camera.OverrideBiggerFovProjectionMatrixComputeCount);
        Assert.Equal(defaultProj, camera.ProjectionMatrix);
        Assert.Equal(defaultBigger, camera.BiggerFovProjectionMatrix);

        // Unrelated Camera.FarPlane change does not invalidate override caches when fogFarPlane still differs.
        camera.FarPlane = 12000f;
        Assert.Equal(fogProj1, camera.GetProjectionMatrix(fogFarPlane));
        Assert.Equal(fogBigger1, camera.GetBiggerFovProjectionMatrix(fogFarPlane));
        Assert.Equal(1, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(1, camera.OverrideBiggerFovProjectionMatrixComputeCount);

        // Equal lens assignments do not invalidate override caches.
        camera.FieldOfView = fov;
        camera.AspectRatio = aspect;
        camera.NearPlane = nearPlane;
        Assert.Equal(fogProj1, camera.GetProjectionMatrix(fogFarPlane));
        Assert.Equal(fogBigger1, camera.GetBiggerFovProjectionMatrix(fogFarPlane));
        Assert.Equal(1, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(1, camera.OverrideBiggerFovProjectionMatrixComputeCount);

        // Changing effectiveFarPlane recomputes once and caches the new far plane.
        float fogFarPlane2 = 400f;
        Matrix fogProj2 = camera.GetProjectionMatrix(fogFarPlane2);
        Matrix fogBigger2 = camera.GetBiggerFovProjectionMatrix(fogFarPlane2);
        Assert.NotEqual(fogProj1, fogProj2);
        Assert.NotEqual(fogBigger1, fogBigger2);
        Assert.Equal(2, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(2, camera.OverrideBiggerFovProjectionMatrixComputeCount);
        Assert.Equal(fogProj2, camera.GetProjectionMatrix(fogFarPlane2));
        Assert.Equal(fogBigger2, camera.GetBiggerFovProjectionMatrix(fogFarPlane2));
        Assert.Equal(2, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(2, camera.OverrideBiggerFovProjectionMatrixComputeCount);

        // FieldOfView change invalidates both override caches.
        camera.FieldOfView = MathUtil.DegreesToRadians(75f);
        Matrix fogProjFov = camera.GetProjectionMatrix(fogFarPlane2);
        Matrix fogBiggerFov = camera.GetBiggerFovProjectionMatrix(fogFarPlane2);
        Assert.NotEqual(fogProj2, fogProjFov);
        Assert.NotEqual(fogBigger2, fogBiggerFov);
        Assert.Equal(3, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(3, camera.OverrideBiggerFovProjectionMatrixComputeCount);

        // AspectRatio change invalidates both override caches.
        camera.AspectRatio = 4f / 3f;
        Matrix fogProjAspect = camera.GetProjectionMatrix(fogFarPlane2);
        Matrix fogBiggerAspect = camera.GetBiggerFovProjectionMatrix(fogFarPlane2);
        Assert.NotEqual(fogProjFov, fogProjAspect);
        Assert.NotEqual(fogBiggerFov, fogBiggerAspect);
        Assert.Equal(4, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(4, camera.OverrideBiggerFovProjectionMatrixComputeCount);

        // NearPlane change invalidates both override caches.
        camera.NearPlane = 1.0f;
        Matrix fogProjNear = camera.GetProjectionMatrix(fogFarPlane2);
        Matrix fogBiggerNear = camera.GetBiggerFovProjectionMatrix(fogFarPlane2);
        Assert.NotEqual(fogProjAspect, fogProjNear);
        Assert.NotEqual(fogBiggerAspect, fogBiggerNear);
        Assert.Equal(5, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(5, camera.OverrideBiggerFovProjectionMatrixComputeCount);
        Assert.Equal(12000f, camera.FarPlane);
    }

    [Theory]
    [InlineData(10f, 10f)]
    [InlineData(10f, 0f)]
    [InlineData(10f, -50f)]
    [InlineData(10f, float.NaN)]
    [InlineData(10f, float.PositiveInfinity)]
    [InlineData(10f, float.NegativeInfinity)]
    public void GetProjectionMatrices_InvalidOverrideFarPlane_CachesFiniteFallbackWithoutMutatingFarPlane(
        float nearPlane, float invalidFarPlane)
    {
        float fov = MathUtil.DegreesToRadians(60f);
        float aspect = 16f / 9f;
        float cameraFarPlane = 50000f;

        var camera = new SharpCamera
        {
            FieldOfView = fov,
            AspectRatio = aspect,
            NearPlane = nearPlane,
            FarPlane = cameraFarPlane,
        };

        float expectedSafeFar = MathF.Max(SharpCamera.DEFAULT_FAR_PLANE, nearPlane + 1f);
        Matrix expectedProj = Matrix.PerspectiveFovRH(fov, aspect, nearPlane, expectedSafeFar);
        Matrix expectedBiggerProj = Matrix.PerspectiveFovRH(1.3f * fov, aspect, nearPlane, expectedSafeFar);

        Matrix proj1 = camera.GetProjectionMatrix(invalidFarPlane);
        Matrix bigger1 = camera.GetBiggerFovProjectionMatrix(invalidFarPlane);
        Matrix proj2 = camera.GetProjectionMatrix(invalidFarPlane);
        Matrix bigger2 = camera.GetBiggerFovProjectionMatrix(invalidFarPlane);

        AssertFiniteMatrix(proj1);
        AssertFiniteMatrix(bigger1);
        Assert.Equal(expectedProj, proj1);
        Assert.Equal(expectedBiggerProj, bigger1);
        Assert.Equal(proj1, proj2);
        Assert.Equal(bigger1, bigger2);
        Assert.Equal(1, camera.OverrideProjectionMatrixComputeCount);
        Assert.Equal(1, camera.OverrideBiggerFovProjectionMatrixComputeCount);
        Assert.Equal(cameraFarPlane, camera.FarPlane);
    }

    private static void AssertFiniteMatrix(Matrix m)
    {
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
                Assert.True(float.IsFinite(m[r, c]), $"Matrix element [{r},{c}] = {m[r, c]} is not finite");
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
