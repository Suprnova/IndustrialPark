using IndustrialPark;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class AssetRenderAdapterBaseTests
{
    private sealed class StubRenderAdapter : AssetRenderAdapterBase
    {
        private readonly float distance;

        public StubRenderAdapter(uint assetId, bool isSelected, float distance = 5f, BoundingBox? box = null)
        {
            AssetID = assetId;
            IsSelected = isSelected;
            this.distance = distance;
            if (box.HasValue)
                boundingBox = box.Value;
        }

        public override uint AssetID { get; }
        public override object TargetAsset => this;
        public override bool IsSelected { get; }
        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) { }
        public override float GetDistanceFrom(Vector3 position) => distance;
    }

    [Fact]
    public void BaseDefaults_ReturnExpectedValues()
    {
        var adapter = new StubRenderAdapter(0x1234, isSelected: false);

        Assert.False(adapter.IsJsp);
        Assert.False(adapter.IsWidget);
        Assert.False(adapter.IsUI);
        Assert.Equal(0f, adapter.UiSortZ);
        Assert.False(adapter.IsUIAsset);
        Assert.Equal(Matrix.Identity, adapter.World);
        Assert.False(adapter.SpecialBlendMode(null));
        Assert.False(adapter.TryGetExportableModel(null, out uint modelId, out string name, out Matrix world));
        Assert.Equal(0u, modelId);
        Assert.Null(name);
        Assert.Equal(Matrix.Identity, world);
        Assert.Equal(default(BoundingBox), adapter.GetBoundingBox());
    }

    [Fact]
    public void ComputeBoundingBoxCameraDepth_ComputesDotProductFromBoxCenter()
    {
        var box = new BoundingBox(new Vector3(0, 0, 8), new Vector3(2, 4, 12));
        float depth = AssetRenderAdapterBase.ComputeBoundingBoxCameraDepth(in box, Vector3.Zero, Vector3.UnitZ);

        Assert.Equal(10f, depth, 4);
    }

    [Fact]
    public void GetCameraDepth_UsesBoundingBoxCenterWhenNonEmpty_AndFallsBackWhenEmpty()
    {
        var nonEmpty = new StubRenderAdapter(1, false, distance: 99f, box: new BoundingBox(new Vector3(-1, -1, 4), new Vector3(1, 1, 6)));
        Assert.Equal(5f, nonEmpty.GetCameraDepth(Vector3.Zero, Vector3.UnitZ), 4);

        var empty = new StubRenderAdapter(2, false, distance: 42f, box: default(BoundingBox));
        Assert.Equal(42f, empty.GetCameraDepth(Vector3.Zero, Vector3.UnitZ), 4);
    }

    [Fact]
    public void ShouldDrawHelpers_HonorSelectionHiddenInvisibleAndMovementPreview()
    {
        var box = new BoundingBox(Vector3.Zero, Vector3.One);
        var sphere = new BoundingSphere(Vector3.Zero, 1f);
        static float Distance(Vector3 _) => 10f;

        Assert.True(AssetRenderAdapterBase.ShouldDrawWithFrustum(null, isSelected: true, isInvisible: true, isHidden: true, ref box));
        Assert.False(AssetRenderAdapterBase.ShouldDrawWithFrustum(null, isSelected: false, isInvisible: false, isHidden: true, ref box));
        Assert.False(AssetRenderAdapterBase.ShouldDrawWithFrustum(null, isSelected: false, isInvisible: true, isHidden: false, ref box));

        Assert.True(AssetRenderAdapterBase.ShouldDrawWidget(null, isSelected: true, isInvisible: true, isHidden: true, Distance, ref box));
        Assert.False(AssetRenderAdapterBase.ShouldDrawWidget(null, isSelected: false, isInvisible: false, isHidden: true, Distance, ref box));
        Assert.False(AssetRenderAdapterBase.ShouldDrawWidget(null, isSelected: false, isInvisible: true, isHidden: false, Distance, ref box));

        Assert.True(AssetRenderAdapterBase.ShouldDrawSphereWidget(null, isSelected: true, isInvisible: true, isHidden: true, Distance, ref sphere));
        Assert.False(AssetRenderAdapterBase.ShouldDrawSphereWidget(null, isSelected: false, isInvisible: false, isHidden: true, Distance, ref sphere));
        Assert.False(AssetRenderAdapterBase.ShouldDrawSphereWidget(null, isSelected: false, isInvisible: true, isHidden: false, Distance, ref sphere));

        Assert.True(AssetRenderAdapterBase.ShouldDrawEntity(null, isSelected: true, isInvisible: true, isHidden: true, movementPreview: false, modelId: 0, Distance, ref box));
        Assert.False(AssetRenderAdapterBase.ShouldDrawEntity(null, isSelected: false, isInvisible: false, isHidden: true, movementPreview: true, modelId: 0, Distance, ref box));
        Assert.False(AssetRenderAdapterBase.ShouldDrawEntity(null, isSelected: false, isInvisible: true, isHidden: false, movementPreview: true, modelId: 0, Distance, ref box));
        Assert.True(AssetRenderAdapterBase.ShouldDrawEntity(null, isSelected: false, isInvisible: false, isHidden: false, movementPreview: true, modelId: 0, Distance, ref box));

        Assert.True(AssetRenderAdapterBase.ShouldDrawUi(null, isSelected: true, isInvisible: true, isHidden: true, ref box));
        Assert.False(AssetRenderAdapterBase.ShouldDrawUi(null, isSelected: false, isInvisible: false, isHidden: true, ref box));
        Assert.False(AssetRenderAdapterBase.ShouldDrawUi(null, isSelected: false, isInvisible: true, isHidden: false, ref box));
    }

    [Fact]
    public void EntityRenderAdapterHelpers_EnsureOpaqueAlpha_ReplacesZeroAlphaOnly()
    {
        var transparent = EntityRenderAdapterHelpers.EnsureOpaqueAlpha(new Vector4(0.2f, 0.4f, 0.6f, 0f));
        Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 1f), transparent);

        var translucent = EntityRenderAdapterHelpers.EnsureOpaqueAlpha(new Vector4(0.2f, 0.4f, 0.6f, 0.5f));
        Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 0.5f), translucent);
    }

    [Fact]
    public void EntityRenderAdapterHelpers_ComputeEntityWorld_ComposesScaleRotationTranslation()
    {
        var scale = new Vector3(2f, 3f, 4f);
        var position = new Vector3(10f, 20f, 30f);
        float yaw = MathUtil.DegreesToRadians(90f);

        Matrix actual = EntityRenderAdapterHelpers.ComputeEntityWorld(null, 0, scale, yaw, 0f, 0f, position);
        Matrix expected = Matrix.Scaling(scale) * Matrix.RotationYawPitchRoll(yaw, 0f, 0f) * Matrix.Translation(position);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EntityRenderAdapterHelpers_CreateEntityBoundingBox_UsesFallbackVertices()
    {
        var vertices = new List<Vector3>
        {
            new Vector3(-1f, -2f, -3f),
            new Vector3(1f, 2f, 3f),
        };
        Matrix world = Matrix.Translation(5f, 0f, 0f);

        BoundingBox box = EntityRenderAdapterHelpers.CreateEntityBoundingBox(null, 0, world, vertices, fallbackScale: 0.5f);

        Assert.Equal(new Vector3(4.5f, -1f, -1.5f), box.Minimum);
        Assert.Equal(new Vector3(5.5f, 1f, 1.5f), box.Maximum);
    }

    [Fact]
    public void EntityRenderAdapterHelpers_HasSpecialBlendMode_DefaultsTrueWhenNoModelAdapter()
    {
        Assert.True(EntityRenderAdapterHelpers.HasSpecialBlendMode(null, 0));
    }

    [Fact]
    public void EntityRenderAdapterHelpers_TryComputeNpcDetectionVolume_ValidatesAndClampsFov()
    {
        Assert.True(EntityRenderAdapterHelpers.TryComputeNpcDetectionVolume(
            new Vector3(1f, 2f, 3f), 0f, 450f, 5f, 2f, 0.5f, out Matrix world, out float fov));
        Assert.Equal(360f, fov);
        Assert.NotEqual(Matrix.Identity, world);

        Assert.False(EntityRenderAdapterHelpers.TryComputeNpcDetectionVolume(
            Vector3.Zero, 0f, 0f, 5f, 2f, 0f, out Matrix invalidWorld, out float invalidFov));
        Assert.Equal(0f, invalidFov);
        Assert.Equal(Matrix.Identity, invalidWorld);

        Assert.False(EntityRenderAdapterHelpers.TryComputeNpcDetectionVolume(
            new Vector3(float.NaN, 0f, 0f), 0f, 90f, 5f, 2f, 0f, out _, out _));
    }

    [Fact]
    public void EntityRenderAdapterHelpers_ComputeTriggerWorld_HandlesBoxSphereAndCylinder()
    {
        var min = new Vector3(-2f, -3f, -4f);
        var max = new Vector3(2f, 3f, 4f);
        var pos = Vector3.Zero;

        Matrix boxWorld = EntityRenderAdapterHelpers.ComputeTriggerWorld(TriggerShape.Box, min, max, 5f, 6f, pos, 0f, 0f, 0f);
        Assert.Equal(new Vector3(4f, 6f, 8f), new Vector3(boxWorld.M11, boxWorld.M22, boxWorld.M33));

        Matrix sphereWorld = EntityRenderAdapterHelpers.ComputeTriggerWorld(TriggerShape.Sphere, pos, max, 5f, 6f, pos, 0f, 0f, 0f);
        Assert.Equal(new Vector3(10f, 10f, 10f), new Vector3(sphereWorld.M11, sphereWorld.M22, sphereWorld.M33));

        Matrix cylWorld = EntityRenderAdapterHelpers.ComputeTriggerWorld(TriggerShape.Cylinder, pos, max, 5f, 6f, pos, 0f, 0f, 0f);
        Assert.Equal(new Vector3(10f, 12f, 10f), new Vector3(cylWorld.M11, cylWorld.M22, cylWorld.M33));
    }

    [Fact]
    public void EntityRenderAdapterHelpers_ComputeUiWorld_NegatesYAndZTranslation()
    {
        Matrix planeWorld = EntityRenderAdapterHelpers.ComputeUiWorld(
            null, 0, isModelUi: false, Vector3.One, width: 100f, height: 50f, 0f, 0f, 0f, new Vector3(10f, 20f, 30f));

        Assert.Equal(100f, planeWorld.M11, 4);
        Assert.Equal(50f, planeWorld.M22, 4);
        Assert.Equal(10f, planeWorld.M41, 4);
        Assert.Equal(-20f, planeWorld.M42, 4);
        Assert.Equal(-30f, planeWorld.M43, 4);
    }

    [Fact]
    public void EntityRenderAdapterHelpers_ComputeCameraWidgetWorld_SetsPositionAndBasis()
    {
        Matrix camWorld = EntityRenderAdapterHelpers.ComputeCameraWidgetWorld(
            new Vector3(2f, 0f, 0f),
            new Vector3(0f, 2f, 0f),
            new Vector3(0f, 0f, 2f),
            new Vector3(10f, 20f, 30f));

        Assert.Equal(0.5f, camWorld.M11, 4);
        Assert.Equal(0.375f, camWorld.M22, 4);
        Assert.Equal(0.375f, camWorld.M33, 4);
        Assert.Equal(10f, camWorld.M41, 4);
        Assert.Equal(20f, camWorld.M42, 4);
        Assert.Equal(30f - 0.1875f, camWorld.M43, 4);
    }
}
