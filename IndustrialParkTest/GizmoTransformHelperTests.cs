using IndustrialPark;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using Xunit;

namespace IndustrialParkTest;

public class GizmoTransformHelperTests
{
    private sealed class StubVolumeAsset : IVolumeAsset
    {
        public AssetSingle MinimumX { get; set; }
        public AssetSingle MinimumY { get; set; }
        public AssetSingle MinimumZ { get; set; }
        public AssetSingle MaximumX { get; set; }
        public AssetSingle MaximumY { get; set; }
        public AssetSingle MaximumZ { get; set; }

        public void ApplyScale(Vector3 scale, float singleFactor) { }
        public BoundingBox GetBoundingBox() => new BoundingBox(
            new Vector3(MinimumX, MinimumY, MinimumZ),
            new Vector3(MaximumX, MaximumY, MaximumZ));
    }

    [Fact]
    public void ComputeScaleAllFactor_HandlesZeroNaNAndClamping()
    {
        Assert.Equal(1f, GizmoScaleTransformHelper.ComputeScaleAllFactor(0f), 4);
        Assert.Equal(1f, GizmoScaleTransformHelper.ComputeScaleAllFactor(float.NaN), 4);
        Assert.Equal(MathF.Exp(1f), GizmoScaleTransformHelper.ComputeScaleAllFactor(10f), 4);
        Assert.Equal(MathF.Exp(-1f), GizmoScaleTransformHelper.ComputeScaleAllFactor(-10f), 4);

        float maxExpected = MathF.Exp(GizmoTransformEngine.MaxScaleAllExponent);
        float minExpected = MathF.Exp(-GizmoTransformEngine.MaxScaleAllExponent);
        Assert.Equal(maxExpected, GizmoScaleTransformHelper.ComputeScaleAllFactor(10000f), 2);
        Assert.Equal(minExpected, GizmoScaleTransformHelper.ComputeScaleAllFactor(-10000f), 6);
    }

    [Fact]
    public void SetNormalizedAxisBounds_NormalizesOrderAcrossAllAxes()
    {
        var box = new StubVolumeAsset
        {
            MinimumX = 0f, MaximumX = 2f,
            MinimumY = 0f, MaximumY = 2f,
            MinimumZ = 0f, MaximumZ = 2f,
        };

        GizmoScaleTransformHelper.SetNormalizedAxisBounds(box, GizmoType.ScaleX, 10f, 5f);
        Assert.Equal(5f, (float)box.MinimumX, 4);
        Assert.Equal(10f, (float)box.MaximumX, 4);

        GizmoScaleTransformHelper.SetNormalizedAxisBounds(box, GizmoType.Y, -3f, -8f);
        Assert.Equal(-8f, (float)box.MinimumY, 4);
        Assert.Equal(-3f, (float)box.MaximumY, 4);

        GizmoScaleTransformHelper.SetNormalizedAxisBounds(box, GizmoType.MinZ, 4f, 1f);
        Assert.Equal(1f, (float)box.MinimumZ, 4);
        Assert.Equal(4f, (float)box.MaximumZ, 4);
    }

    [Fact]
    public void ExtractEulerDegrees_RecoversIdentityAndSingleAxisRotations()
    {
        Vector3 identity = GizmoRotationTransformHelper.ExtractEulerDegrees(Matrix.Identity);
        Assert.Equal(0f, identity.X, 3);
        Assert.Equal(0f, identity.Y, 3);
        Assert.Equal(0f, identity.Z, 3);

        Matrix yawMat = Matrix.RotationYawPitchRoll(MathUtil.DegreesToRadians(45f), 0f, 0f);
        Vector3 yaw = GizmoRotationTransformHelper.ExtractEulerDegrees(yawMat);
        Assert.Equal(45f, yaw.X, 2);
        Assert.Equal(0f, yaw.Y, 2);
        Assert.Equal(0f, yaw.Z, 2);

        Matrix pitchMat = Matrix.RotationYawPitchRoll(0f, MathUtil.DegreesToRadians(30f), 0f);
        Vector3 pitch = GizmoRotationTransformHelper.ExtractEulerDegrees(pitchMat);
        Assert.Equal(0f, pitch.X, 2);
        Assert.Equal(30f, pitch.Y, 2);
        Assert.Equal(0f, pitch.Z, 2);

        Matrix rollMat = Matrix.RotationYawPitchRoll(0f, 0f, MathUtil.DegreesToRadians(-60f));
        Vector3 roll = GizmoRotationTransformHelper.ExtractEulerDegrees(rollMat);
        Assert.Equal(0f, roll.X, 2);
        Assert.Equal(0f, roll.Y, 2);
        Assert.Equal(-60f, roll.Z, 2);
    }

    [Fact]
    public void ExtractEulerDegrees_HandlesGimbalLockAtNinetyDegreesPitch()
    {
        Matrix gimbal = Matrix.RotationYawPitchRoll(MathUtil.DegreesToRadians(25f), MathUtil.DegreesToRadians(90f), 0f);
        Vector3 euler = GizmoRotationTransformHelper.ExtractEulerDegrees(gimbal);

        Assert.Equal(90f, euler.Y, 2);
        Assert.Equal(0f, euler.Z, 2);
        Assert.True(float.IsFinite(euler.X));
    }

    [Fact]
    public void TextureReplacementBatch_ResolvesChainsCyclesNullsAndClear()
    {
        var batch = new TextureReplacementBatch<object>();
        var texA = new object();
        var texB = new object();
        var texC = new object();
        var texUnmapped = new object();

        Assert.False(batch.HasPendingNames);
        Assert.Same(texUnmapped, batch.Resolve(texUnmapped));

        batch.Record("tex1", texA, texB);
        batch.Record("tex2", texB, texC);

        Assert.True(batch.HasPendingNames);
        Assert.True(batch.ContainsPendingName("tex1"));
        Assert.True(batch.ContainsPendingName("tex2"));
        Assert.False(batch.ContainsPendingName("tex3"));
        Assert.False(batch.ContainsPendingName(null));

        Assert.Same(texC, batch.Resolve(texA, out bool cycle1));
        Assert.False(cycle1);
        Assert.Same(texC, batch.Resolve(texB, out bool cycle2));
        Assert.False(cycle2);

        // Introduce a cycle: C -> A
        batch.Record("tex3", texC, texA);
        var resolved = batch.Resolve(texA, out bool cycleDetected);
        Assert.True(cycleDetected);
        Assert.NotNull(resolved);

        // Null replacement
        var texD = new object();
        batch.Record("tex4", texD, null);
        Assert.Null(batch.Resolve(texD));

        // Clear resets state
        batch.Clear();
        Assert.False(batch.HasPendingNames);
        Assert.Same(texA, batch.Resolve(texA));
    }
}
