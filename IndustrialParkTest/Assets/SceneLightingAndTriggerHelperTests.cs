using IndustrialPark;
using IndustrialPark.Assets;
using IndustrialPark.Rendering.RenderData;
using SharpDX;
using System;
using System.Linq;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Assets;

public class SceneLightingAndTriggerHelperTests
{
    [Fact]
    public void FogLightRenderData_MaxDirectionalLights_IsEightAndCapsFrameLightingData()
    {
        Assert.Equal(8, FogLightRenderData.MAX_DIRECTIONAL_LIGHTS);

        var lights = Enumerable.Range(0, 12)
            .Select(i => new SceneLightEntry(2, 1f, 1f, 1f, 1f, new Vector3(0f, 0f, i + 1f)))
            .ToArray();

        var snapshot = FrameLightingData.Create(null, false, new SceneLightKitState(0x1234u, lights), false);

        Assert.Equal(FogLightRenderData.MAX_DIRECTIONAL_LIGHTS, snapshot.DirectionalLightCount);
    }

    [Fact]
    public void SceneStateService_CameraWidgetDrawMinDistance_DefaultsToHalfUnitAndIsMutable()
    {
        var state = new SceneStateService();
        Assert.Equal(0.5f, state.CameraWidgetDrawMinDistance);

        state.CameraWidgetDrawMinDistance = 2.5f;
        Assert.Equal(2.5f, state.CameraWidgetDrawMinDistance);
    }

    [Fact]
    public void EntityRenderAdapterHelpers_ComputeTriggerWorld_HandlesBoxSphereAndCylinderShapes()
    {
        Vector3 min = new(-1f, -2f, -3f);
        Vector3 max = new(3f, 4f, 5f);
        Vector3 pos = new(1f, 1f, 1f);

        Matrix boxWorld = EntityRenderAdapterHelpers.ComputeTriggerWorld(TriggerShape.Box, min, max, 2f, 5f, pos, 0f, 0f, 0f);
        Assert.Equal(new Vector3(4f, 6f, 8f), new Vector3(boxWorld.M11, boxWorld.M22, boxWorld.M33));
        Assert.Equal(new Vector3(1f, 1f, 1f), boxWorld.TranslationVector);

        Matrix sphereWorld = EntityRenderAdapterHelpers.ComputeTriggerWorld(TriggerShape.Sphere, min, max, 2.5f, 5f, pos, 0f, 0f, 0f);
        Assert.Equal(new Vector3(5f, 5f, 5f), new Vector3(sphereWorld.M11, sphereWorld.M22, sphereWorld.M33));
        Assert.Equal(min, sphereWorld.TranslationVector);

        Matrix cylinderWorld = EntityRenderAdapterHelpers.ComputeTriggerWorld(TriggerShape.Cylinder, min, max, 2.5f, 4f, pos, 0f, 0f, 0f);
        Assert.Equal(new Vector3(5f, 8f, 5f), new Vector3(cylinderWorld.M11, cylinderWorld.M22, cylinderWorld.M33));
        Assert.Equal(min, cylinderWorld.TranslationVector);
    }

    [Fact]
    public void EntityRenderAdapterHelpers_TryComputeNpcDetectionVolume_ValidatesAndComputesWorld()
    {
        bool valid = EntityRenderAdapterHelpers.TryComputeNpcDetectionVolume(
            new Vector3(10f, 20f, 30f),
            yawRadians: 0f,
            fov: 400f,
            radius: -3f,
            height: 4f,
            offset: 1.5f,
            out Matrix world,
            out float clampedFov);

        Assert.True(valid);
        Assert.Equal(360f, clampedFov);
        Assert.Equal(new Vector3(3f, 4f, 3f), new Vector3(world.M11, world.M22, world.M33));
        Assert.Equal(new Vector3(10f, 21.5f, 30f), world.TranslationVector);

        bool invalid = EntityRenderAdapterHelpers.TryComputeNpcDetectionVolume(
            Vector3.Zero, 0f, fov: 0f, radius: 5f, height: 2f, offset: 0f, out _, out _);
        Assert.False(invalid);
    }

    [Fact]
    public void VillainType_AndNpcTypeBfbb_RemainAccessibleInSharedEnums()
    {
        Assert.Equal((byte)0x2E, (byte)VillainType.Caveman);
        Assert.Equal((byte)0x11, (byte)VillainType.Witch);
        Assert.True(Enum.IsDefined(typeof(NpcType_BFBB), NpcType_BFBB.barnacle_boy_bind));
    }
}
