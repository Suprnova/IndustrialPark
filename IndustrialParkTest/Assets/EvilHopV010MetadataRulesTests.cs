using EvilHop.Assets;
using IndustrialPark;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Numerics;
using Xunit;
using IndustrialPark.AssetEditors;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest.Assets;

public sealed class EvilHopV010MetadataRulesTests
{
    private static readonly Type[] Expected66ExposedV010DynamicTypes =
    [
        // UIDynamicAsset hierarchy (6)
        typeof(UIBoxDynamicAsset),
        typeof(UIControllerDynamicAsset),
        typeof(UIImageDynamicAsset),
        typeof(UIModelDynamicAsset),
        typeof(UITextDynamicAsset),
        typeof(UITextUserStringDynamicAsset),

        // HUDDynamicAsset hierarchy (5)
        typeof(HUDImageDynamicAsset),
        typeof(HUDMeterFontDynamicAsset),
        typeof(HUDMeterUnitDynamicAsset),
        typeof(HUDModelDynamicAsset),
        typeof(HUDTextDynamicAsset),

        // CarryingCarryablePropertyDynamicAsset hierarchy (4)
        typeof(CarryingCarryablePropertyGenericUsePropertyDynamicAsset),
        typeof(CarryingCarryablePropertyUsePropertyAttractDynamicAsset),
        typeof(CarryingCarryablePropertyUsePropertyRepelDynamicAsset),
        typeof(CarryingCarryablePropertyUsePropertySwipeDynamicAsset),

        // Direct v0.10.0 DynamicAsset subclasses (51)
        typeof(AnalogDeflectionDynamicAsset),
        typeof(AnalogDirectionDynamicAsset),
        typeof(BoulderGeneratorDynamicAsset),
        typeof(BulletMarkDynamicAsset),
        typeof(BulletTimeDynamicAsset),
        typeof(BungeeDropDynamicAsset),
        typeof(BungeeHookDynamicAsset),
        typeof(CameraBinaryPOIDynamicAsset),
        typeof(CameraParamAssetDynamicAsset),
        typeof(CameraTransitionTimeDynamicAsset),
        typeof(CameraTweakDynamicAsset),
        typeof(CarryingCarryableObjectDynamicAsset),
        typeof(CheckpointDynamicAsset),
        typeof(ContextObjectPoleSwingDynamicAsset),
        typeof(ContextObjectTightropeDynamicAsset),
        typeof(EffectGrassDynamicAsset),
        typeof(EffectLensFlareElementDynamicAsset),
        typeof(EffectLensFlareSourceDynamicAsset),
        typeof(EffectLightEffectFlickerDynamicAsset),
        typeof(EffectLightEffectStrobeDynamicAsset),
        typeof(EffectRumbleDynamicAsset),
        typeof(EffectScreenFadeDynamicAsset),
        typeof(EffectSparkEmitterDynamicAsset),
        typeof(EffectSplashDynamicAsset),
        typeof(EffectSpotlightDynamicAsset),
        typeof(EffectUberLaserDynamicAsset),
        typeof(EffectWaterBodyDynamicAsset),
        typeof(FlameEmitterDynamicAsset),
        typeof(GrappleDynamicAsset),
        typeof(HangableDynamicAsset),
        typeof(HUDCompassObjectDynamicAsset),
        typeof(HUDCompassSystemDynamicAsset),
        typeof(IncrediblesIconDynamicAsset),
        typeof(InteractionLaunchDynamicAsset),
        typeof(InteractionTurnDynamicAsset),
        typeof(LaserBeamDynamicAsset),
        typeof(LogicFunctionGeneratorDynamicAsset),
        typeof(LogicMissionDynamicAsset),
        typeof(LogicTaskDynamicAsset),
        typeof(NPCCoverPointDynamicAsset),
        typeof(NPCGroupDynamicAsset),
        typeof(NPCNPCCustomAVDynamicAsset),
        typeof(NPCSettingsDynamicAsset),
        typeof(PourWidgetDynamicAsset),
        typeof(RbandCameraAssetDynamicAsset),
        typeof(RubbleGeneratorDynamicAsset),
        typeof(TextBoxDynamicAsset),
        typeof(TrainCarDynamicAsset),
        typeof(TrainJunctionDynamicAsset),
        typeof(TurretDynamicAsset),
        typeof(TwiddlerDynamicAsset),
    ];

    private static readonly Type[] Expected7ExcludedV010DynamicTypes =
    [
        typeof(AudioConversationDynamicAsset),
        typeof(DashCameraSplineDynamicAsset),
        typeof(InteractionLiftDynamicAsset),
        typeof(JSPExtraDataDynamicAsset),
        typeof(LogicReferenceDynamicAsset),
        typeof(TaxiDynamicAsset),
        typeof(VentTypeDynamicAsset),
    ];

    [Fact]
    public void V010DynamicAssets_66CustomPhysicalTypesExposeDynamicPhysical_And7NoExtraPhysicalTypesStayHidden()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Assert.Equal(66, Expected66ExposedV010DynamicTypes.Length);
        Assert.Equal(7, Expected7ExcludedV010DynamicTypes.Length);

        foreach (Type dynamicType in Expected66ExposedV010DynamicTypes)
        {
            var instance = (EvilAsset)Activator.CreateInstance(dynamicType);
            Assert.NotNull(instance);

            PropertyDescriptor typeLevelPhysical = TypeDescriptor.GetProperties(dynamicType)[nameof(EvilAsset.Physical)];
            Assert.NotNull(typeLevelPhysical);
            Assert.True(typeLevelPhysical.IsBrowsable, $"{dynamicType.Name}.Physical should be browsable.");
            Assert.Equal("Dynamic", typeLevelPhysical.Category);
            Assert.IsType<EvilHopPhysicalTypeConverter>(typeLevelPhysical.Converter);

            DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(instance);
            PropertyDescriptor wrappedPhysical = TypeDescriptor.GetProperties(wrapped)[nameof(EvilAsset.Physical)];
            Assert.NotNull(wrappedPhysical);
            Assert.True(wrappedPhysical.IsBrowsable, $"{dynamicType.Name} wrapped Physical should be browsable.");
            Assert.Equal("Dynamic", wrappedPhysical.Category);
            Assert.IsType<EvilHopPhysicalTypeConverter>(wrappedPhysical.Converter);
        }

        foreach (Type excludedType in Expected7ExcludedV010DynamicTypes)
        {
            var instance = (EvilAsset)Activator.CreateInstance(excludedType);
            Assert.NotNull(instance);

            PropertyDescriptor typeLevelPhysical = TypeDescriptor.GetProperties(excludedType)[nameof(EvilAsset.Physical)];
            Assert.NotNull(typeLevelPhysical);
            Assert.False(typeLevelPhysical.IsBrowsable, $"{excludedType.Name}.Physical should remain hidden.");

            DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(instance);
            PropertyDescriptor wrappedPhysical = TypeDescriptor.GetProperties(wrapped)[nameof(EvilAsset.Physical)];
            Assert.Null(wrappedPhysical);
        }
    }

    [Fact]
    public void V010PhysicalVisibilityOverrides_ExposeAll15CollidingGameplayPropertiesAsWritable()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. IBulletMarkDynamicAsset.Size
        var bulletMark = new BulletMarkDynamicAsset();
        PropertyDescriptorCollection bulletMarkProps = GetPhysicalSubProperties(bulletMark, out object bulletMarkPhys);
        SetAndVerify(bulletMarkProps, bulletMarkPhys, nameof(Physical.IBulletMarkDynamicAsset.Size), 3.25f);
        Assert.Equal(3.25f, bulletMark.Physical.Size);

        // 2. IContextObjectPoleSwingDynamicAsset.Length
        var poleSwing = new ContextObjectPoleSwingDynamicAsset();
        PropertyDescriptorCollection poleSwingProps = GetPhysicalSubProperties(poleSwing, out object poleSwingPhys);
        SetAndVerify(poleSwingProps, poleSwingPhys, nameof(Physical.IContextObjectPoleSwingDynamicAsset.Length), 7.5f);
        Assert.Equal(7.5f, poleSwing.Physical.Length);

        // 3 & 4. IEffectLensFlareSourceDynamicAsset.ElementCount & Size
        var lensFlare = new EffectLensFlareSourceDynamicAsset();
        PropertyDescriptorCollection lensFlareProps = GetPhysicalSubProperties(lensFlare, out object lensFlarePhys);
        SetAndVerify(lensFlareProps, lensFlarePhys, nameof(Physical.IEffectLensFlareSourceDynamicAsset.ElementCount), 8u);
        SetAndVerify(lensFlareProps, lensFlarePhys, nameof(Physical.IEffectLensFlareSourceDynamicAsset.Size), 1.75f);
        Assert.Equal(8u, lensFlare.Physical.ElementCount);
        Assert.Equal(1.75f, lensFlare.Physical.Size);

        // 5. IEffectSparkEmitterDynamicAsset.SparkCount
        var sparkEmitter = new EffectSparkEmitterDynamicAsset();
        PropertyDescriptorCollection sparkProps = GetPhysicalSubProperties(sparkEmitter, out object sparkPhys);
        SetAndVerify(sparkProps, sparkPhys, nameof(Physical.IEffectSparkEmitterDynamicAsset.SparkCount), 24);
        Assert.Equal(24, sparkEmitter.Physical.SparkCount);

        // 6 & 7. IHUDCompassSystemDynamicAsset.MaxBeadSize & MinBeadSize
        var compass = new HUDCompassSystemDynamicAsset();
        PropertyDescriptorCollection compassProps = GetPhysicalSubProperties(compass, out object compassPhys);
        SetAndVerify(compassProps, compassPhys, nameof(Physical.IHUDCompassSystemDynamicAsset.MaxBeadSize), 2.5f);
        SetAndVerify(compassProps, compassPhys, nameof(Physical.IHUDCompassSystemDynamicAsset.MinBeadSize), 0.5f);
        Assert.Equal(2.5f, compass.Physical.MaxBeadSize);
        Assert.Equal(0.5f, compass.Physical.MinBeadSize);

        // 8. IHUDDynamicAsset.Size (verified across all 5 HUDDynamicAsset subclasses)
        HUDDynamicAsset[] hudAssets =
        [
            new HUDImageDynamicAsset(),
            new HUDModelDynamicAsset(),
            new HUDTextDynamicAsset(),
            new HUDMeterFontDynamicAsset(),
            new HUDMeterUnitDynamicAsset(),
        ];
        foreach (HUDDynamicAsset hud in hudAssets)
        {
            PropertyDescriptorCollection hudProps = GetPhysicalSubProperties(hud, out object hudPhys);
            var expectedSize = new Vector3(1.5f, 2.5f, 3.5f);
            SetAndVerify(hudProps, hudPhys, nameof(Physical.IHUDDynamicAsset.Size), expectedSize);
            Assert.Equal(expectedSize, hud.Physical.Size);
        }

        // 9 & 10. IHUDMeterUnitDynamicAsset.Model0Size & Model1Size
        var hudMeterUnit = new HUDMeterUnitDynamicAsset();
        PropertyDescriptorCollection hudMeterUnitProps = GetPhysicalSubProperties(hudMeterUnit, out object hudMeterUnitPhys);
        var model0Size = new Vector3(0.5f, 1.0f, 1.5f);
        var model1Size = new Vector3(2.0f, 2.5f, 3.0f);
        SetAndVerify(hudMeterUnitProps, hudMeterUnitPhys, nameof(Physical.IHUDMeterUnitDynamicAsset.Model0Size), model0Size);
        SetAndVerify(hudMeterUnitProps, hudMeterUnitPhys, nameof(Physical.IHUDMeterUnitDynamicAsset.Model1Size), model1Size);
        Assert.Equal(model0Size, hudMeterUnit.Physical.Model0Size);
        Assert.Equal(model1Size, hudMeterUnit.Physical.Model1Size);

        // 11 & 12. IRubbleGeneratorDynamicAsset.MaxRotationCount & MinRotationCount
        var rubble = new RubbleGeneratorDynamicAsset();
        PropertyDescriptorCollection rubbleProps = GetPhysicalSubProperties(rubble, out object rubblePhys);
        SetAndVerify(rubbleProps, rubblePhys, nameof(Physical.IRubbleGeneratorDynamicAsset.MaxRotationCount), 6u);
        SetAndVerify(rubbleProps, rubblePhys, nameof(Physical.IRubbleGeneratorDynamicAsset.MinRotationCount), 2u);
        Assert.Equal(6u, rubble.Physical.MaxRotationCount);
        Assert.Equal(2u, rubble.Physical.MinRotationCount);

        // 13 & 14. ITextBoxDynamicAsset.BoundsSize & Size
        var textBox = new TextBoxDynamicAsset();
        PropertyDescriptorCollection textBoxProps = GetPhysicalSubProperties(textBox, out object textBoxPhys);
        var boundsSize = new Vector2(320f, 240f);
        var fontSize = new Vector2(16f, 20f);
        SetAndVerify(textBoxProps, textBoxPhys, nameof(Physical.ITextBoxDynamicAsset.BoundsSize), boundsSize);
        SetAndVerify(textBoxProps, textBoxPhys, nameof(Physical.ITextBoxDynamicAsset.Size), fontSize);
        Assert.Equal(boundsSize, textBox.Physical.BoundsSize);
        Assert.Equal(fontSize, textBox.Physical.Size);

        // 15. ITurretDynamicAsset.TargetTextureSize
        var turret = new TurretDynamicAsset();
        PropertyDescriptorCollection turretProps = GetPhysicalSubProperties(turret, out object turretPhys);
        var targetTextureSize = new Vector2(64f, 64f);
        SetAndVerify(turretProps, turretPhys, nameof(Physical.ITurretDynamicAsset.TargetTextureSize), targetTextureSize);
        Assert.Equal(targetTextureSize, turret.Physical.TargetTextureSize);
    }

    [Fact]
    public void V010PhysicalVisibilityOverrides_HideInternalAndStructuralFields()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. ICarryingCarryableObjectDynamicAsset.EntityBaseId
        PropertyDescriptorCollection carryableProps = GetPhysicalSubProperties(new CarryingCarryableObjectDynamicAsset(), out _);
        Assert.Null(carryableProps[nameof(Physical.ICarryingCarryableObjectDynamicAsset.EntityBaseId)]);

        // 2. ITrainCarDynamicAsset.EntityBaseId
        PropertyDescriptorCollection trainCarProps = GetPhysicalSubProperties(new TrainCarDynamicAsset(), out _);
        Assert.Null(trainCarProps[nameof(Physical.ITrainCarDynamicAsset.EntityBaseId)]);

        // 3. ILaserBeamDynamicAsset.ColorAnimType
        PropertyDescriptorCollection laserBeamProps = GetPhysicalSubProperties(new LaserBeamDynamicAsset(), out _);
        Assert.Null(laserBeamProps[nameof(Physical.ILaserBeamDynamicAsset.ColorAnimType)]);

        // 4 & 5. IRubbleGeneratorDynamicAsset.ModelOffset (explicitly hidden) and ModelCount (structural policy)
        PropertyDescriptorCollection rubbleProps = GetPhysicalSubProperties(new RubbleGeneratorDynamicAsset(), out _);
        Assert.Null(rubbleProps[nameof(Physical.IRubbleGeneratorDynamicAsset.ModelOffset)]);
        Assert.Null(rubbleProps[nameof(Physical.IRubbleGeneratorDynamicAsset.ModelCount)]);
        Assert.True(EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName(nameof(Physical.IRubbleGeneratorDynamicAsset.ModelCount)));
    }

    private static PropertyDescriptorCollection GetPhysicalSubProperties(EvilAsset asset, out object physicalValue)
    {
        DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(asset);
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(wrapped)[nameof(EvilAsset.Physical)];
        Assert.NotNull(physicalProp);
        Assert.True(physicalProp.IsBrowsable);
        Assert.Equal("Dynamic", physicalProp.Category);
        Assert.IsType<EvilHopPhysicalTypeConverter>(physicalProp.Converter);
        physicalValue = physicalProp.GetValue(asset);
        Assert.NotNull(physicalValue);
        return physicalProp.Converter.GetProperties(new SimpleContext(wrapped, physicalProp), physicalValue, [BrowsableAttribute.Yes]);
    }

    private static void SetAndVerify<T>(PropertyDescriptorCollection props, object target, string propName, T newValue)
    {
        PropertyDescriptor prop = props[propName];
        Assert.NotNull(prop);
        Assert.True(prop.IsBrowsable);
        Assert.False(prop.IsReadOnly);
        prop.SetValue(target, newValue);
        Assert.Equal(newValue, prop.GetValue(target));
    }

    private sealed class SimpleContext(object instance, PropertyDescriptor propertyDescriptor) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }
}
