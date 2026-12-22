using EvilHop.Assets;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class FormatProfileFieldPolicyTests
{
    private static readonly FormatProfile BaseProfile =
        Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;

    private static readonly FormatProfile IncrediblesProfile =
        Serializer.Create(GameVersion.Incredibles, Platform.GameCube).Profile;

    private sealed class TestTypeDescriptorContext(object instance, PropertyDescriptor propertyDescriptor) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance { get; } = instance;
        public PropertyDescriptor PropertyDescriptor { get; } = propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public bool OnComponentChanging() => true;
        public void OnComponentChanged() { }
    }

    public static TheoryData<string, Func<FormatProfile, FormatProfile>, Func<FormatProfile, FormatProfile>, Func<object>, bool, string[]> PolicyTableRows()
    {
        string[] environmentHidden = typeof(EnvironmentAsset)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(p => p.Name)
            .Where(name => name != nameof(EnvironmentAsset.BspId) &&
                           name != nameof(EnvironmentAsset.StartCameraId) &&
                           name != nameof(EnvironmentAsset.Physical))
            .ToArray();

        string[] npcHidden = typeof(NPCAsset)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(p => p.Name)
            .Where(name => name != nameof(NPCAsset.Physical))
            .ToArray();

        return new TheoryData<string, Func<FormatProfile, FormatProfile>, Func<FormatProfile, FormatProfile>, Func<object>, bool, string[]>
        {
            {
                nameof(FormatProfile.TimerHasRandomRange),
                static p => p with { TimerHasRandomRange = false },
                static p => p with { TimerHasRandomRange = true },
                static () => new TimerAsset(),
                false,
                [nameof(TimerAsset.RandomRange)]
            },
            {
                nameof(FormatProfile.SurfaceHasDamageFields),
                static p => p with { SurfaceHasDamageFields = false },
                static p => p with { SurfaceHasDamageFields = true },
                static () => new SurfaceAsset(),
                false,
                [nameof(SurfaceAsset.DamageTimer), nameof(SurfaceAsset.DamageBounce)]
            },
            {
                nameof(FormatProfile.VillainHasTaskWidgetSecondId),
                static p => p with { VillainHasTaskWidgetSecondId = false },
                static p => p with { VillainHasTaskWidgetSecondId = true },
                static () => new VillainAsset(),
                false,
                [nameof(VillainAsset.TaskWidgetSecondId)]
            },
            {
                nameof(FormatProfile.DestructibleObjectHasSwapEffects),
                static p => p with { DestructibleObjectHasSwapEffects = false },
                static p => p with { DestructibleObjectHasSwapEffects = true },
                static () => new DestructibleObjectAsset(),
                false,
                [
                    nameof(DestructibleObjectAsset.HitSfxId),
                    nameof(DestructibleObjectAsset.HitModelId),
                    nameof(DestructibleObjectAsset.DestroyModelId)
                ]
            },
            {
                nameof(FormatProfile.BoulderHasSoundFalloff),
                static p => p with { BoulderHasSoundFalloff = false },
                static p => p with { BoulderHasSoundFalloff = true },
                static () => new BoulderAsset(),
                false,
                [
                    nameof(BoulderAsset.MaxSoundVelocity),
                    nameof(BoulderAsset.InnerRadius),
                    nameof(BoulderAsset.OuterRadius)
                ]
            },
            {
                $"{nameof(FormatProfile.EntityHasExtendedFields)}.EntityAsset",
                static p => p with { EntityHasExtendedFields = false },
                static p => p with { EntityHasExtendedFields = true },
                static () => new SimpleObjectAsset(),
                false,
                [nameof(EntityAsset.ColorMultiplier)]
            },
            {
                $"{nameof(FormatProfile.EntityHasExtendedFields)}.Physical",
                static p => p with { EntityHasExtendedFields = false },
                static p => p with { EntityHasExtendedFields = true },
                static () => new SimpleObjectAsset(),
                true,
                [
                    nameof(Physical.IEntity.SurfaceId),
                    nameof(Physical.IEntity.SeeThroughSpeed),
                    nameof(Physical.IEntity.AnimListId)
                ]
            },
            {
                nameof(FormatProfile.TriggerHasDirectionAndFlags),
                static p => p with { TriggerHasDirectionAndFlags = false },
                static p => p with { TriggerHasDirectionAndFlags = true },
                static () => new TriggerAsset(),
                false,
                [nameof(TriggerAsset.Direction), nameof(TriggerAsset.Flags)]
            },
            {
                nameof(FormatProfile.CameraHasExtendedFields),
                static p => p with { CameraHasExtendedFields = false },
                static p => p with { CameraHasExtendedFields = true },
                static () => new StaticCameraAsset(),
                false,
                [
                    nameof(CameraAsset.ViewOffset),
                    nameof(CameraAsset.OffsetStartFrames),
                    nameof(CameraAsset.OffsetEndFrames),
                    nameof(CameraAsset.MarkerId1),
                    nameof(CameraAsset.MarkerId2)
                ]
            },
            {
                nameof(FormatProfile.EnvironmentHasExtendedFields),
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                false,
                environmentHidden
            },
            {
                nameof(FormatProfile.PickupTypesHasPulseFields),
                static p => p with { PickupTypesHasPulseFields = false },
                static p => p with { PickupTypesHasPulseFields = true },
                static () => new PickupTypesAsset.Entry(),
                false,
                [
                    nameof(PickupTypesAsset.Entry.PulseModelId),
                    nameof(PickupTypesAsset.Entry.PulseTime),
                    nameof(PickupTypesAsset.Entry.PulseAddScale),
                    nameof(PickupTypesAsset.Entry.PulseMoveDown),
                    nameof(PickupTypesAsset.Entry.ColorMultiplier)
                ]
            },
            {
                $"{nameof(FormatProfile.UIHasForceAlphaWrite)}.UIBox",
                static p => p with { UIHasForceAlphaWrite = false },
                static p => p with { UIHasForceAlphaWrite = true },
                static () => new UIBoxDynamicAsset(),
                true,
                [nameof(Physical.IUIBoxDynamicAsset.ForceAlphaWrite)]
            },
            {
                $"{nameof(FormatProfile.UIHasForceAlphaWrite)}.UIImage",
                static p => p with { UIHasForceAlphaWrite = false },
                static p => p with { UIHasForceAlphaWrite = true },
                static () => new UIImageDynamicAsset(),
                true,
                [nameof(Physical.IUIImageDynamicAsset.ForceAlphaWrite)]
            },
            {
                nameof(FormatProfile.FlameEmitterHasSound),
                static p => p with { FlameEmitterHasSound = false },
                static p => p with { FlameEmitterHasSound = true },
                static () => new FlameEmitterDynamicAsset(),
                false,
                [nameof(FlameEmitterDynamicAsset.SoundId)]
            },
            {
                nameof(FormatProfile.AnimationTableHasStateSpeed),
                static p => p with { AnimationTableHasStateSpeed = false },
                static p => p with { AnimationTableHasStateSpeed = true },
                static () => new AnimationTableAsset.State(),
                false,
                [nameof(AnimationTableAsset.State.Speed)]
            },
            {
                nameof(FormatProfile.NPCHasExtendedFields),
                static p => p with { NPCHasExtendedFields = false },
                static p => p with { NPCHasExtendedFields = true },
                static () => new NPCAsset(),
                false,
                npcHidden
            },
            {
                $"{nameof(FormatProfile.NPCHasExtendedFields)}.Physical",
                static p => p with { NPCHasExtendedFields = false },
                static p => p with { NPCHasExtendedFields = true },
                static () => new NPCAsset(),
                true,
                [nameof(Physical.INPCAsset.VillFlags), nameof(Physical.INPCAsset.PathAssetId)]
            }
        };
    }

    [Theory]
    [MemberData(nameof(PolicyTableRows))]
    public void PolicyTable_FlagOffHidesAndFlagOnShows_EveryRow(
        string _,
        Func<FormatProfile, FormatProfile> disableFlag,
        Func<FormatProfile, FormatProfile> enableFlag,
        Func<object> createTarget,
        bool isPhysical,
        string[] expectedProperties)
    {
        // Arrange
        object target = createTarget();
        FormatProfile offProfile = disableFlag(BaseProfile);
        FormatProfile onProfile = enableFlag(BaseProfile);

        // Act
        PropertyDescriptorCollection offProps = GetTargetProperties(target, offProfile, isPhysical);
        PropertyDescriptorCollection onProps = GetTargetProperties(target, onProfile, isPhysical);

        // Assert
        Assert.NotEmpty(expectedProperties);
        foreach (string propertyName in expectedProperties)
        {
            Assert.Null(offProps[propertyName]);
            Assert.NotNull(onProps[propertyName]);
        }

        if (target is NPCAsset && !isPhysical)
            Assert.NotNull(offProps[nameof(NPCAsset.Physical)]);

        if (target is EnvironmentAsset)
        {
            Assert.NotNull(offProps[nameof(EnvironmentAsset.BspId)]);
            Assert.NotNull(offProps[nameof(EnvironmentAsset.StartCameraId)]);
            Assert.NotNull(offProps[nameof(EnvironmentAsset.Physical)]);
        }
    }

    public static TheoryData<string, Func<FormatProfile>, Func<FormatProfile, FormatProfile>, Func<FormatProfile, FormatProfile>, Func<EvilAsset>, Action<EvilAsset>> TopLevelCodecCases()
    {
        var data = new TheoryData<string, Func<FormatProfile>, Func<FormatProfile, FormatProfile>, Func<FormatProfile, FormatProfile>, Func<EvilAsset>, Action<EvilAsset>>
        {
            {
                nameof(TimerAsset.RandomRange),
                static () => BaseProfile,
                static p => p with { TimerHasRandomRange = false },
                static p => p with { TimerHasRandomRange = true },
                static () => new TimerAsset(),
                static a => ((TimerAsset)a).RandomRange = 3.5f
            },
            {
                nameof(SurfaceAsset.DamageTimer),
                static () => BaseProfile,
                static p => p with { SurfaceHasDamageFields = false },
                static p => p with { SurfaceHasDamageFields = true },
                static () => new SurfaceAsset(),
                static a => ((SurfaceAsset)a).DamageTimer = 2.5f
            },
            {
                nameof(SurfaceAsset.DamageBounce),
                static () => BaseProfile,
                static p => p with { SurfaceHasDamageFields = false },
                static p => p with { SurfaceHasDamageFields = true },
                static () => new SurfaceAsset(),
                static a => ((SurfaceAsset)a).DamageBounce = 4.5f
            },
            {
                nameof(VillainAsset.TaskWidgetSecondId),
                static () => BaseProfile,
                static p => p with { VillainHasTaskWidgetSecondId = false },
                static p => p with { VillainHasTaskWidgetSecondId = true },
                static () => new VillainAsset(),
                static a => ((VillainAsset)a).TaskWidgetSecondId = new AssetId(0x12345678)
            },
            {
                nameof(DestructibleObjectAsset.HitSfxId),
                static () => BaseProfile,
                static p => p with { DestructibleObjectHasSwapEffects = false },
                static p => p with { DestructibleObjectHasSwapEffects = true },
                static () => new DestructibleObjectAsset(),
                static a => ((DestructibleObjectAsset)a).HitSfxId = new AssetId(0x11223344)
            },
            {
                nameof(DestructibleObjectAsset.HitModelId),
                static () => BaseProfile,
                static p => p with { DestructibleObjectHasSwapEffects = false },
                static p => p with { DestructibleObjectHasSwapEffects = true },
                static () => new DestructibleObjectAsset(),
                static a => ((DestructibleObjectAsset)a).HitModelId = new AssetId(0x22334455)
            },
            {
                nameof(DestructibleObjectAsset.DestroyModelId),
                static () => BaseProfile,
                static p => p with { DestructibleObjectHasSwapEffects = false },
                static p => p with { DestructibleObjectHasSwapEffects = true },
                static () => new DestructibleObjectAsset(),
                static a => ((DestructibleObjectAsset)a).DestroyModelId = new AssetId(0x33445566)
            },
            {
                nameof(BoulderAsset.MaxSoundVelocity),
                static () => BaseProfile,
                static p => p with { BoulderHasSoundFalloff = false },
                static p => p with { BoulderHasSoundFalloff = true },
                static () => new BoulderAsset(),
                static a => ((BoulderAsset)a).MaxSoundVelocity = 15.5f
            },
            {
                nameof(BoulderAsset.InnerRadius),
                static () => BaseProfile,
                static p => p with { BoulderHasSoundFalloff = false },
                static p => p with { BoulderHasSoundFalloff = true },
                static () => new BoulderAsset(),
                static a => ((BoulderAsset)a).InnerRadius = 7.5f
            },
            {
                nameof(BoulderAsset.OuterRadius),
                static () => BaseProfile,
                static p => p with { BoulderHasSoundFalloff = false },
                static p => p with { BoulderHasSoundFalloff = true },
                static () => new BoulderAsset(),
                static a => ((BoulderAsset)a).OuterRadius = 21.5f
            },
            {
                nameof(EntityAsset.ColorMultiplier),
                static () => BaseProfile,
                static p => p with { EntityHasExtendedFields = false },
                static p => p with { EntityHasExtendedFields = true },
                static () => new SimpleObjectAsset(),
                static a => ((EntityAsset)a).ColorMultiplier = new Rgba(128, 64, 32, 255)
            },
            {
                nameof(TriggerAsset.Direction),
                static () => BaseProfile,
                static p => p with { TriggerHasDirectionAndFlags = false },
                static p => p with { TriggerHasDirectionAndFlags = true },
                static () => new TriggerAsset(),
                static a => ((TriggerAsset)a).Direction = new Vector3(1f, 2f, 3f)
            },
            {
                nameof(TriggerAsset.Flags),
                static () => BaseProfile,
                static p => p with { TriggerHasDirectionAndFlags = false },
                static p => p with { TriggerHasDirectionAndFlags = true },
                static () => new TriggerAsset(),
                static a => ((TriggerAsset)a).Flags = (TriggerAsset.Behavior)7
            },
            {
                nameof(CameraAsset.ViewOffset),
                static () => BaseProfile,
                static p => p with { CameraHasExtendedFields = false },
                static p => p with { CameraHasExtendedFields = true },
                static () => new StaticCameraAsset(),
                static a => ((CameraAsset)a).ViewOffset = new Vector3(0.5f, 1.5f, 2.5f)
            },
            {
                nameof(CameraAsset.OffsetStartFrames),
                static () => BaseProfile,
                static p => p with { CameraHasExtendedFields = false },
                static p => p with { CameraHasExtendedFields = true },
                static () => new StaticCameraAsset(),
                static a => ((CameraAsset)a).OffsetStartFrames = 12
            },
            {
                nameof(CameraAsset.OffsetEndFrames),
                static () => BaseProfile,
                static p => p with { CameraHasExtendedFields = false },
                static p => p with { CameraHasExtendedFields = true },
                static () => new StaticCameraAsset(),
                static a => ((CameraAsset)a).OffsetEndFrames = 18
            },
            {
                nameof(CameraAsset.MarkerId1),
                static () => BaseProfile,
                static p => p with { CameraHasExtendedFields = false },
                static p => p with { CameraHasExtendedFields = true },
                static () => new StaticCameraAsset(),
                static a => ((CameraAsset)a).MarkerId1 = new AssetId(0x44556677)
            },
            {
                nameof(CameraAsset.MarkerId2),
                static () => BaseProfile,
                static p => p with { CameraHasExtendedFields = false },
                static p => p with { CameraHasExtendedFields = true },
                static () => new StaticCameraAsset(),
                static a => ((CameraAsset)a).MarkerId2 = new AssetId(0x55667788)
            },
            {
                nameof(FlameEmitterDynamicAsset.SoundId),
                static () => IncrediblesProfile,
                static p => p with { FlameEmitterHasSound = false },
                static p => p with { FlameEmitterHasSound = true },
                static () => new FlameEmitterDynamicAsset(),
                static a => ((FlameEmitterDynamicAsset)a).SoundId = new AssetId(0x66778899)
            },
            {
                nameof(EnvironmentAsset.Climate),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).Climate = (EnvironmentAsset.Weather)3
            },
            {
                nameof(EnvironmentAsset.ClimateStrengthMin),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).ClimateStrengthMin = 0.25f
            },
            {
                nameof(EnvironmentAsset.ClimateStrengthMax),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).ClimateStrengthMax = 0.75f
            },
            {
                nameof(EnvironmentAsset.BspLightKitId),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).BspLightKitId = new AssetId(0x10203040)
            },
            {
                nameof(EnvironmentAsset.ObjectLightKitId),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).ObjectLightKitId = new AssetId(0x10203041)
            },
            {
                nameof(EnvironmentAsset.BspCollisionId),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).BspCollisionId = new AssetId(0x10203043)
            },
            {
                nameof(EnvironmentAsset.BspFxId),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).BspFxId = new AssetId(0x10203044)
            },
            {
                nameof(EnvironmentAsset.BspCameraId),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).BspCameraId = new AssetId(0x10203045)
            },
            {
                nameof(EnvironmentAsset.BspMapperId),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).BspMapperId = new AssetId(0x10203046)
            },
            {
                nameof(EnvironmentAsset.BspMapperCollisionId),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).BspMapperCollisionId = new AssetId(0x10203047)
            },
            {
                nameof(EnvironmentAsset.BspMapperFxId),
                static () => BaseProfile,
                static p => p with { EnvironmentHasExtendedFields = false },
                static p => p with { EnvironmentHasExtendedFields = true },
                static () => new EnvironmentAsset(),
                static a => ((EnvironmentAsset)a).BspMapperFxId = new AssetId(0x10203048)
            },
            {
                nameof(NPCAsset.ActivateRadius),
                static () => BaseProfile,
                static p => p with { NPCHasExtendedFields = false },
                static p => p with { NPCHasExtendedFields = true },
                static () => new NPCAsset(),
                static a => ((NPCAsset)a).ActivateRadius = 11.5f
            },
            {
                nameof(Physical.INPCAsset.PathAssetId),
                static () => BaseProfile,
                static p => p with { NPCHasExtendedFields = false },
                static p => p with { NPCHasExtendedFields = true },
                static () => new NPCAsset(),
                static a => ((NPCAsset)a).Physical.PathAssetId = new AssetId(0x778899AA)
            }
        };

        return data;
    }

    [Theory]
    [MemberData(nameof(TopLevelCodecCases))]
    public void AssetCodec_Write_IgnoresHiddenPropertyWhenFlagOffAndWritesWhenFlagOn(
        string _,
        Func<FormatProfile> getBaseProfile,
        Func<FormatProfile, FormatProfile> disableFlag,
        Func<FormatProfile, FormatProfile> enableFlag,
        Func<EvilAsset> createAsset,
        Action<EvilAsset> mutate)
    {
        // Arrange
        EvilAsset asset = createAsset();
        FormatProfile baseProfile = getBaseProfile();
        FormatProfile offProfile = disableFlag(baseProfile);
        FormatProfile onProfile = enableFlag(baseProfile);

        byte[] offBefore = AssetCodec.Write(asset, offProfile);
        byte[] onBefore = AssetCodec.Write(asset, onProfile);

        // Act
        mutate(asset);
        byte[] offAfter = AssetCodec.Write(asset, offProfile);
        byte[] onAfter = AssetCodec.Write(asset, onProfile);

        // Assert
        Assert.Equal(offBefore, offAfter);
        Assert.NotEqual(onBefore, onAfter);
    }

    [Fact]
    public void EvilHopPhysicalTypeConverter_AlternatingProfiles_DoesNotLeakCache()
    {
        // Arrange
        var entity = new SimpleObjectAsset();
        FormatProfile offProfile = BaseProfile with { EntityHasExtendedFields = false };
        FormatProfile onProfile = BaseProfile with { EntityHasExtendedFields = true };

        DynamicTypeDescriptor onDescriptor = DynamicTypeDescriptor.Create(entity, onProfile);
        DynamicTypeDescriptor offDescriptor = DynamicTypeDescriptor.Create(entity, offProfile);
        DynamicTypeDescriptor nullDescriptor = DynamicTypeDescriptor.Create(entity, null);

        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(typeof(SimpleObjectAsset))[nameof(EvilAsset.Physical)]!;
        var converter = new EvilHopPhysicalTypeConverter();

        // Act
        PropertyDescriptorCollection nullProps = converter.GetProperties(
            new TestTypeDescriptorContext(nullDescriptor, physicalProp),
            entity.Physical,
            [BrowsableAttribute.Yes]);
        PropertyDescriptorCollection onPropsFirst = converter.GetProperties(
            new TestTypeDescriptorContext(onDescriptor, physicalProp),
            entity.Physical,
            [BrowsableAttribute.Yes]);
        PropertyDescriptorCollection offProps = converter.GetProperties(
            new TestTypeDescriptorContext(offDescriptor, physicalProp),
            entity.Physical,
            [BrowsableAttribute.Yes]);
        PropertyDescriptorCollection onPropsSecond = converter.GetProperties(
            new TestTypeDescriptorContext(onDescriptor, physicalProp),
            entity.Physical,
            [BrowsableAttribute.Yes]);

        // Assert
        Assert.NotNull(onPropsFirst[nameof(Physical.IEntity.SurfaceId)]);
        Assert.NotNull(onPropsFirst[nameof(Physical.IEntity.SeeThroughSpeed)]);
        Assert.NotNull(onPropsFirst[nameof(Physical.IEntity.AnimListId)]);

        Assert.Null(offProps[nameof(Physical.IEntity.SurfaceId)]);
        Assert.Null(offProps[nameof(Physical.IEntity.SeeThroughSpeed)]);
        Assert.Null(offProps[nameof(Physical.IEntity.AnimListId)]);

        Assert.Same(nullProps, onPropsFirst);
        Assert.Same(onPropsFirst, onPropsSecond);
    }

    [Fact]
    public void EvilHopPhysicalTypeConverter_MultiSelectionWithMixedProfiles_HidesFieldLackedByAnyAsset()
    {
        // Arrange
        FormatProfile fullProfile = BaseProfile with { EntityHasExtendedFields = true };
        FormatProfile legacyProfile = BaseProfile with { EntityHasExtendedFields = false };

        var hostWithFields = AssetHost.FromEvilHop(
            new SimpleObjectAsset(),
            game: GameVersion.BFBB,
            platform: Platform.GameCube,
            formatProfile: fullProfile);

        var hostWithoutFields = AssetHost.FromEvilHop(
            new SimpleObjectAsset(),
            game: GameVersion.BFBB,
            platform: Platform.GameCube,
            formatProfile: legacyProfile);

        object[] descriptors = InternalMultiAssetEditor.CreateDescriptors([hostWithFields, hostWithoutFields]);
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(typeof(SimpleObjectAsset))[nameof(EvilAsset.Physical)]!;
        var converter = new EvilHopPhysicalTypeConverter();
        var context = new TestTypeDescriptorContext(descriptors, physicalProp);

        // Act
        PropertyDescriptorCollection props = converter.GetProperties(
            context,
            hostWithFields.EvilHopAsset.Physical,
            [BrowsableAttribute.Yes]);

        // Assert
        Assert.Null(props[nameof(Physical.IEntity.SurfaceId)]);
        Assert.Null(props[nameof(Physical.IEntity.SeeThroughSpeed)]);
        Assert.Null(props[nameof(Physical.IEntity.AnimListId)]);
    }

    [Fact]
    public void CollectionEditorCoordinator_WrappedPickupEntry_RoundTripsAndPreservesHiddenValues()
    {
        // Arrange
        var entry = new PickupTypesAsset.Entry
        {
            TypeHash = new AssetId(0x12345678),
            PulseTime = 2.25f,
            PulseAddScale = 0.5f
        };
        FormatProfile offProfile = BaseProfile with { PickupTypesHasPulseFields = false };
        FormatProfile onProfile = BaseProfile with { PickupTypesHasPulseFields = true };

        // Act
        object wrappedOff = CollectionEditorCoordinator.WrapItemIfNeeded(entry, isGenericAssetData: false, offProfile);
        object unwrappedOn = CollectionEditorCoordinator.WrapItemIfNeeded(entry, isGenericAssetData: false, onProfile);

        var offDescriptor = Assert.IsType<DynamicTypeDescriptor>(wrappedOff);
        PropertyDescriptorCollection offProps = ((ICustomTypeDescriptor)offDescriptor).GetProperties();

        string clipboard = CollectionEditorCoordinator.SerializeItemsForClipboard(typeof(PickupTypesAsset.Entry), [wrappedOff]);
        List<object> pasted = CollectionEditorCoordinator.DeserializeItemsFromClipboard(
            typeof(PickupTypesAsset.Entry),
            GameVersion.BFBB,
            clipboard,
            offProfile);
        Array result = CollectionEditorCoordinator.BuildResultArray(typeof(PickupTypesAsset.Entry), pasted);

        // Assert
        Assert.Same(entry, unwrappedOn);
        Assert.Null(offProps[nameof(PickupTypesAsset.Entry.PulseTime)]);
        Assert.Null(offProps[nameof(PickupTypesAsset.Entry.PulseAddScale)]);
        Assert.NotNull(offProps[nameof(PickupTypesAsset.Entry.TypeHash)]);

        Assert.Single(pasted);
        var pastedDescriptor = Assert.IsType<DynamicTypeDescriptor>(pasted[0]);
        Assert.Null(((ICustomTypeDescriptor)pastedDescriptor).GetProperties()[nameof(PickupTypesAsset.Entry.PulseTime)]);

        PickupTypesAsset.Entry[] typedResult = Assert.IsType<PickupTypesAsset.Entry[]>(result);
        Assert.Single(typedResult);
        Assert.Equal(2.25f, typedResult[0].PulseTime);
        Assert.Equal(0.5f, typedResult[0].PulseAddScale);
    }

    [Fact]
    public void FormatProfileFieldPolicy_BitmaskHelpers_MatchPolicyAndHandleNullInputs()
    {
        Assert.InRange(FormatProfileFieldPolicy.RuleCount, 1, FormatProfileFieldPolicy.MaxRulesForBitmask);

        Assert.False(FormatProfileFieldPolicy.HidesAnyProperty(null, BaseProfile));
        Assert.False(FormatProfileFieldPolicy.HidesAnyProperty(typeof(SimpleObjectAsset), null));
        Assert.False(FormatProfileFieldPolicy.IsHidden(null, nameof(EntityAsset.ColorMultiplier), BaseProfile));
        Assert.False(FormatProfileFieldPolicy.IsHidden(typeof(SimpleObjectAsset), nameof(EntityAsset.ColorMultiplier), null));
        Assert.Equal(0u, FormatProfileFieldPolicy.GetHiddenRuleMask(null, BaseProfile));
        Assert.Equal(0u, FormatProfileFieldPolicy.GetHiddenRuleMask(typeof(SimpleObjectAsset), null));
        Assert.False(FormatProfileFieldPolicy.IsHiddenByMask(null, nameof(EntityAsset.ColorMultiplier), 1u));
        Assert.False(FormatProfileFieldPolicy.IsHiddenByMask(typeof(SimpleObjectAsset), nameof(EntityAsset.ColorMultiplier), 0u));

        foreach (var row in PolicyTableRows())
        {
            Func<FormatProfile, FormatProfile> disableFlag = row.Data.Item2;
            Func<FormatProfile, FormatProfile> enableFlag = row.Data.Item3;
            object target = row.Data.Item4();
            bool isPhysical = row.Data.Item5;
            string[] expectedProperties = row.Data.Item6;

            Type ownerType = isPhysical
                ? TypeDescriptor.GetProperties(target.GetType())[nameof(EvilAsset.Physical)]!.PropertyType
                : target.GetType();
            FormatProfile offProfile = disableFlag(BaseProfile);
            FormatProfile onProfile = enableFlag(BaseProfile);

            uint offMask = FormatProfileFieldPolicy.GetHiddenRuleMask(ownerType, offProfile);
            uint onMask = FormatProfileFieldPolicy.GetHiddenRuleMask(ownerType, onProfile);

            Assert.NotEqual(0u, offMask);
            Assert.True(FormatProfileFieldPolicy.HidesAnyProperty(ownerType, offProfile));
            Assert.Equal(FormatProfileFieldPolicy.HidesAnyProperty(ownerType, onProfile), onMask != 0u);

            foreach (string propertyName in expectedProperties)
            {
                Assert.True(FormatProfileFieldPolicy.IsHidden(ownerType, propertyName, offProfile));
                Assert.True(FormatProfileFieldPolicy.IsHiddenByMask(ownerType, propertyName, offMask));
                Assert.False(FormatProfileFieldPolicy.IsHidden(ownerType, propertyName, onProfile));
                Assert.False(FormatProfileFieldPolicy.IsHiddenByMask(ownerType, propertyName, onMask));
            }
        }
    }

    [Fact]
    public void EvilHopPhysicalTypeConverter_FilteredCache_ReusesInstanceAndInvalidatesOnClearAndRegistryVersionBump()
    {
        // Arrange
        AssetMetadataRegistration.EnsureRegistered();
        EvilHopPhysicalTypeConverter.ClearCache();

        FormatProfile fullProfile = BaseProfile with { EntityHasExtendedFields = true };
        FormatProfile legacyProfile = BaseProfile with { EntityHasExtendedFields = false };

        var entity = new SimpleObjectAsset();
        DynamicTypeDescriptor offDescriptor = DynamicTypeDescriptor.Create(entity, legacyProfile);
        object[] mixedDescriptors =
        [
            DynamicTypeDescriptor.Create(new SimpleObjectAsset(), fullProfile),
            DynamicTypeDescriptor.Create(new SimpleObjectAsset(), legacyProfile)
        ];

        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(typeof(SimpleObjectAsset))[nameof(EvilAsset.Physical)]!;
        var converter = new EvilHopPhysicalTypeConverter();
        Attribute[] browsable = [BrowsableAttribute.Yes];
        var singleOffContext = new TestTypeDescriptorContext(offDescriptor, physicalProp);
        var mixedContext = new TestTypeDescriptorContext(mixedDescriptors, physicalProp);

        // Act & Assert: filtered collection is cached and shared for equivalent hidden rule masks
        PropertyDescriptorCollection filtered1 = converter.GetProperties(singleOffContext, entity.Physical, browsable);
        PropertyDescriptorCollection filtered2 = converter.GetProperties(singleOffContext, entity.Physical, browsable);
        PropertyDescriptorCollection filteredMixed = converter.GetProperties(mixedContext, entity.Physical, browsable);

        Assert.Same(filtered1, filtered2);
        Assert.Same(filtered1, filteredMixed);
        Assert.Null(filtered1[nameof(Physical.IEntity.SurfaceId)]);
        Assert.Null(filtered1[nameof(Physical.IEntity.SeeThroughSpeed)]);
        Assert.Null(filtered1[nameof(Physical.IEntity.AnimListId)]);
        string[] expectedNames = filtered1.Cast<PropertyDescriptor>().Select(static p => p.Name).ToArray();

        // ClearCache invalidates both base and filtered caches
        EvilHopPhysicalTypeConverter.ClearCache();
        PropertyDescriptorCollection afterClear = converter.GetProperties(singleOffContext, entity.Physical, browsable);
        Assert.NotSame(filtered1, afterClear);
        Assert.Same(afterClear, converter.GetProperties(singleOffContext, entity.Physical, browsable));
        Assert.Equal(expectedNames, afterClear.Cast<PropertyDescriptor>().Select(static p => p.Name).ToArray());

        // Bumping AssetMetadataRegistry.Default.Version invalidates both base and filtered caches
        long versionBefore = AssetMetadataRegistry.Default.Version;
        AssetMetadataRegistry.Default.RegisterProperty(
            typeof(FilteredCacheInvalidationMarker),
            nameof(FilteredCacheInvalidationMarker.Marker),
            new PropertyMetadataOverride { Category = "FilteredCacheInvalidation" });
        Assert.True(AssetMetadataRegistry.Default.Version > versionBefore);

        PropertyDescriptorCollection afterVersionBump = converter.GetProperties(singleOffContext, entity.Physical, browsable);
        Assert.NotSame(afterClear, afterVersionBump);
        Assert.Same(afterVersionBump, converter.GetProperties(singleOffContext, entity.Physical, browsable));
        Assert.Equal(expectedNames, afterVersionBump.Cast<PropertyDescriptor>().Select(static p => p.Name).ToArray());
    }

    [Fact]
    public void FormatProfileFieldPolicyAndConverter_SteadyState_AllocateZeroManagedBytes()
    {
        // Arrange
        AssetMetadataRegistration.EnsureRegistered();
        FormatProfile fullProfile = BaseProfile with { EntityHasExtendedFields = true };
        FormatProfile legacyProfile = BaseProfile with { EntityHasExtendedFields = false };

        var entity = new SimpleObjectAsset();
        DynamicTypeDescriptor onDescriptor = DynamicTypeDescriptor.Create(entity, fullProfile);
        DynamicTypeDescriptor offDescriptor = DynamicTypeDescriptor.Create(entity, legacyProfile);

        var multi50Descriptors = new object[50];
        for (int i = 0; i < 49; i++)
            multi50Descriptors[i] = DynamicTypeDescriptor.Create(new SimpleObjectAsset(), fullProfile);
        multi50Descriptors[49] = DynamicTypeDescriptor.Create(new SimpleObjectAsset(), legacyProfile);

        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(typeof(SimpleObjectAsset))[nameof(EvilAsset.Physical)]!;
        var converter = new EvilHopPhysicalTypeConverter();
        Attribute[] browsable = [BrowsableAttribute.Yes];
        object physicalValue = entity.Physical;

        var singleNoHiddenContext = new TestTypeDescriptorContext(onDescriptor, physicalProp);
        var singleHiddenContext = new TestTypeDescriptorContext(offDescriptor, physicalProp);
        var multi50HiddenContext = new TestTypeDescriptorContext(multi50Descriptors, physicalProp);

        // Act & Assert
        AllocationAssert.ZeroBytes(() =>
        {
            Assert.True(FormatProfileFieldPolicy.HidesAnyProperty(typeof(Physical.IEntity), legacyProfile));
            Assert.False(FormatProfileFieldPolicy.HidesAnyProperty(typeof(Physical.IEntity), fullProfile));
        });

        AllocationAssert.ZeroBytes(() =>
        {
            Assert.True(FormatProfileFieldPolicy.IsHidden(typeof(Physical.IEntity), nameof(Physical.IEntity.SurfaceId), legacyProfile));
            Assert.False(FormatProfileFieldPolicy.IsHidden(typeof(Physical.IEntity), nameof(Physical.IEntity.SurfaceId), fullProfile));
        });

        AllocationAssert.ZeroBytes(() =>
        {
            PropertyDescriptorCollection props = converter.GetProperties(singleNoHiddenContext, physicalValue, browsable);
            Assert.NotNull(props[nameof(Physical.IEntity.SurfaceId)]);
        });

        AllocationAssert.ZeroBytes(() =>
        {
            PropertyDescriptorCollection props = converter.GetProperties(singleHiddenContext, physicalValue, browsable);
            Assert.Null(props[nameof(Physical.IEntity.SurfaceId)]);
        });

        AllocationAssert.ZeroBytes(() =>
        {
            PropertyDescriptorCollection props = converter.GetProperties(multi50HiddenContext, physicalValue, browsable);
            Assert.Null(props[nameof(Physical.IEntity.SurfaceId)]);
        });
    }

    private sealed class FilteredCacheInvalidationMarker
    {
        public int Marker { get; set; }
    }

    private static PropertyDescriptorCollection GetTargetProperties(object target, FormatProfile profile, bool isPhysical)
    {
        DynamicTypeDescriptor descriptor = DynamicTypeDescriptor.Create(target, profile);
        if (!isPhysical)
            return ((ICustomTypeDescriptor)descriptor).GetProperties();

        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(target.GetType())[nameof(EvilAsset.Physical)]!;
        object physicalValue = physicalProp.GetValue(target);
        var converter = new EvilHopPhysicalTypeConverter();
        return converter.GetProperties(
            new TestTypeDescriptorContext(descriptor, physicalProp),
            physicalValue,
            [BrowsableAttribute.Yes]);
    }
}
