using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.ComponentModel;
using System.Drawing.Design;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialPark;

internal static class EvilHopAssetMetadataRules
{
    internal static void Register(AssetMetadataRegistry registry)
    {
        // EvilHop.Assets.Asset
        const string evilAssetCategory = "\t\t\t\t\t\tAsset";
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Id), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Type), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Name), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.FileName), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Support), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Layer), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });

        // EvilHop.Assets.BaseAsset
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.IsEnabled), new PropertyMetadataOverride
        {
            Category = LegacyAssetMetadataRules.BaseCategory,
            DisplayName = "Enabled On Start",
            Description = "If true, asset is enabled on start. If false, it starts disabled. Enabled assets can send and receive events. Disabled assets cannot. Use the Enable and Disable events to control this at runtime."
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.IsPersistent), new PropertyMetadataOverride
        {
            Category = LegacyAssetMetadataRules.BaseCategory,
            DisplayName = "Persistent",
            Description = "Asset state, such as Enabled/Disabled and certain other fields for specific types, is saved to the save file and persists after deaths and reloads. All non persistent assets are reset on loads and player respawns."
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.VisibleDuringCutscenes), new PropertyMetadataOverride
        {
            Category = LegacyAssetMetadataRules.BaseCategory,
            DisplayName = "Visible During Cutscenes",
            Description = "Applies to visible assets."
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.ReceivesShadows), new PropertyMetadataOverride
        {
            Category = LegacyAssetMetadataRules.BaseCategory,
            DisplayName = "Receive Shadows",
            Description = "Applies to visible assets."
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.Links), new PropertyMetadataOverride
        {
            Category = LegacyAssetMetadataRules.BaseCategory,
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });

        // EvilHop.Assets.EntityAsset
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.EntityFlags), new PropertyMetadataOverride { Category = LegacyAssetMetadataRules.EntityFlagsCategory });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Position), new PropertyMetadataOverride { Category = LegacyAssetMetadataRules.EntityPlacementCategory });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Angle), new PropertyMetadataOverride { Category = LegacyAssetMetadataRules.EntityPlacementCategory });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Scale), new PropertyMetadataOverride { Category = LegacyAssetMetadataRules.EntityPlacementCategory, Description = LegacyAssetMetadataRules.ScaleDescription });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.ColorMultiplier), new PropertyMetadataOverride { Category = LegacyAssetMetadataRules.EntityColorCategory });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Physical), new PropertyMetadataOverride
        {
            Category = LegacyAssetMetadataRules.EntityReferencesCategory,
            IsBrowsable = true,
            TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
        });

        // EvilHop ScriptAsset & ProgressScriptAsset
        registry.RegisterProperty(typeof(EvilHop.Assets.ScriptAsset), nameof(EvilHop.Assets.ScriptAsset.Events), new PropertyMetadataOverride
        {
            Category = "Timed Script",
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });
        registry.RegisterProperty(typeof(EvilHop.Assets.ProgressScriptAsset), nameof(EvilHop.Assets.ProgressScriptAsset.Events), new PropertyMetadataOverride
        {
            Category = "Progress Script",
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });

        // Hide IDynamicAsset-only Physical headers by default; subclasses with typed Physical interfaces opt in below
        registry.RegisterProperty(typeof(EvilHop.Assets.DynamicAsset), nameof(EvilHop.Assets.DynamicAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });

        // Concrete EvilHop DynamicAsset subclasses with typed Physical fields
        var dynamicPhysicalOverride = new PropertyMetadataOverride
        {
            Category = "Dynamic",
            IsBrowsable = true,
            TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
        };
        registry.RegisterProperty(typeof(EvilHop.Assets.BusStopDynamicAsset), nameof(EvilHop.Assets.BusStopDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.RaceTimerDynamicAsset), nameof(EvilHop.Assets.RaceTimerDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.RingControlDynamicAsset), nameof(EvilHop.Assets.RingControlDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.RingDynamicAsset), nameof(EvilHop.Assets.RingDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.TalkBoxDynamicAsset), nameof(EvilHop.Assets.TalkBoxDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.TeleportDynamicAsset), nameof(EvilHop.Assets.TeleportDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemySBDynamicAsset), nameof(EvilHop.Assets.EnemySBDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemyIN2DynamicAsset), nameof(EvilHop.Assets.EnemyIN2DynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemyRATSDynamicAsset), nameof(EvilHop.Assets.EnemyRATSDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemyNPCGateDynamicAsset), nameof(EvilHop.Assets.EnemyNPCGateDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemyNPCWallsDynamicAsset), nameof(EvilHop.Assets.EnemyNPCWallsDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.CameraPresetDynamicAsset), nameof(EvilHop.Assets.CameraPresetDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.ContextObjectSpringboardDynamicAsset), nameof(EvilHop.Assets.ContextObjectSpringboardDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.FreezableObjectDynamicAsset), nameof(EvilHop.Assets.FreezableObjectDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.INPickupDynamicAsset), nameof(EvilHop.Assets.INPickupDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.InteractionSwitchLeverDynamicAsset), nameof(EvilHop.Assets.InteractionSwitchLeverDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.InterestPointerDynamicAsset), nameof(EvilHop.Assets.InterestPointerDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.VentDynamicAsset), nameof(EvilHop.Assets.VentDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectFlamethrowerDynamicAsset), nameof(EvilHop.Assets.EffectFlamethrowerDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectLightDynamicAsset), nameof(EvilHop.Assets.EffectLightDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectLightningDynamicAsset), nameof(EvilHop.Assets.EffectLightningDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset), nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectRumbleSphericalEmitterDynamicAsset), nameof(EvilHop.Assets.EffectRumbleSphericalEmitterDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectScreenWarpDynamicAsset), nameof(EvilHop.Assets.EffectScreenWarpDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectSmokeEmitterDynamicAsset), nameof(EvilHop.Assets.EffectSmokeEmitterDynamicAsset.Physical), dynamicPhysicalOverride);

        // EvilHop v0.10.0 DynamicAsset subclasses with typed Physical interfaces
        // Shared base registrations cover derived UI, HUD, and CarryingCarryableProperty subclasses (15 classes)
        registry.RegisterProperty(typeof(EvilHop.Assets.UIDynamicAsset), nameof(EvilHop.Assets.UIDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.HUDDynamicAsset), nameof(EvilHop.Assets.HUDDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.CarryingCarryablePropertyDynamicAsset), nameof(EvilHop.Assets.CarryingCarryablePropertyDynamicAsset.Physical), dynamicPhysicalOverride);

        // Direct v0.10.0 DynamicAsset subclasses with custom Physical interfaces (51 classes)
        registry.RegisterProperty(typeof(EvilHop.Assets.AnalogDeflectionDynamicAsset), nameof(EvilHop.Assets.AnalogDeflectionDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.AnalogDirectionDynamicAsset), nameof(EvilHop.Assets.AnalogDirectionDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.BoulderGeneratorDynamicAsset), nameof(EvilHop.Assets.BoulderGeneratorDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.BulletMarkDynamicAsset), nameof(EvilHop.Assets.BulletMarkDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.BulletTimeDynamicAsset), nameof(EvilHop.Assets.BulletTimeDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.BungeeDropDynamicAsset), nameof(EvilHop.Assets.BungeeDropDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.BungeeHookDynamicAsset), nameof(EvilHop.Assets.BungeeHookDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.CameraBinaryPOIDynamicAsset), nameof(EvilHop.Assets.CameraBinaryPOIDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.CameraParamAssetDynamicAsset), nameof(EvilHop.Assets.CameraParamAssetDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.CameraTransitionTimeDynamicAsset), nameof(EvilHop.Assets.CameraTransitionTimeDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.CameraTweakDynamicAsset), nameof(EvilHop.Assets.CameraTweakDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.CarryingCarryableObjectDynamicAsset), nameof(EvilHop.Assets.CarryingCarryableObjectDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.CheckpointDynamicAsset), nameof(EvilHop.Assets.CheckpointDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.ContextObjectPoleSwingDynamicAsset), nameof(EvilHop.Assets.ContextObjectPoleSwingDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.ContextObjectTightropeDynamicAsset), nameof(EvilHop.Assets.ContextObjectTightropeDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectGrassDynamicAsset), nameof(EvilHop.Assets.EffectGrassDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectLensFlareElementDynamicAsset), nameof(EvilHop.Assets.EffectLensFlareElementDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectLensFlareSourceDynamicAsset), nameof(EvilHop.Assets.EffectLensFlareSourceDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectLightEffectFlickerDynamicAsset), nameof(EvilHop.Assets.EffectLightEffectFlickerDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectLightEffectStrobeDynamicAsset), nameof(EvilHop.Assets.EffectLightEffectStrobeDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectRumbleDynamicAsset), nameof(EvilHop.Assets.EffectRumbleDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectScreenFadeDynamicAsset), nameof(EvilHop.Assets.EffectScreenFadeDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectSparkEmitterDynamicAsset), nameof(EvilHop.Assets.EffectSparkEmitterDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectSplashDynamicAsset), nameof(EvilHop.Assets.EffectSplashDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectSpotlightDynamicAsset), nameof(EvilHop.Assets.EffectSpotlightDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectUberLaserDynamicAsset), nameof(EvilHop.Assets.EffectUberLaserDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectWaterBodyDynamicAsset), nameof(EvilHop.Assets.EffectWaterBodyDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.FlameEmitterDynamicAsset), nameof(EvilHop.Assets.FlameEmitterDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.GrappleDynamicAsset), nameof(EvilHop.Assets.GrappleDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.HangableDynamicAsset), nameof(EvilHop.Assets.HangableDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.HUDCompassObjectDynamicAsset), nameof(EvilHop.Assets.HUDCompassObjectDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.HUDCompassSystemDynamicAsset), nameof(EvilHop.Assets.HUDCompassSystemDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.IncrediblesIconDynamicAsset), nameof(EvilHop.Assets.IncrediblesIconDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.InteractionLaunchDynamicAsset), nameof(EvilHop.Assets.InteractionLaunchDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.InteractionTurnDynamicAsset), nameof(EvilHop.Assets.InteractionTurnDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.LaserBeamDynamicAsset), nameof(EvilHop.Assets.LaserBeamDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.LogicFunctionGeneratorDynamicAsset), nameof(EvilHop.Assets.LogicFunctionGeneratorDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.LogicMissionDynamicAsset), nameof(EvilHop.Assets.LogicMissionDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.LogicTaskDynamicAsset), nameof(EvilHop.Assets.LogicTaskDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.NPCCoverPointDynamicAsset), nameof(EvilHop.Assets.NPCCoverPointDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.NPCGroupDynamicAsset), nameof(EvilHop.Assets.NPCGroupDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.NPCNPCCustomAVDynamicAsset), nameof(EvilHop.Assets.NPCNPCCustomAVDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.NPCSettingsDynamicAsset), nameof(EvilHop.Assets.NPCSettingsDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.PourWidgetDynamicAsset), nameof(EvilHop.Assets.PourWidgetDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.RbandCameraAssetDynamicAsset), nameof(EvilHop.Assets.RbandCameraAssetDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.RubbleGeneratorDynamicAsset), nameof(EvilHop.Assets.RubbleGeneratorDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.TextBoxDynamicAsset), nameof(EvilHop.Assets.TextBoxDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.TrainCarDynamicAsset), nameof(EvilHop.Assets.TrainCarDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.TrainJunctionDynamicAsset), nameof(EvilHop.Assets.TrainJunctionDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.TurretDynamicAsset), nameof(EvilHop.Assets.TurretDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.TwiddlerDynamicAsset), nameof(EvilHop.Assets.TwiddlerDynamicAsset.Physical), dynamicPhysicalOverride);

        // Polymorphic subtype converters for EffectParticleGeneratorDynamicAsset, PlatformAsset,
        // ParticleEmitterAsset, and VolumeAsset with RefreshProperties.All and discriminator sync
        static void SyncPolymorphicDiscriminators(object component, object _)
        {
            if (component is EvilAsset evilAsset)
                EvilHopEffectDynamicSync.SyncPolymorphicDiscriminators(evilAsset);
        }

        static void SyncParticleEmitterShapeFromKind(object component, object _)
        {
            if (component is EvilHop.Assets.ParticleEmitterAsset emitter)
                EvilHopEffectDynamicSync.SyncParticleEmitterShapeFromKind(emitter);
        }

        var refreshAllAttributes = new Attribute[] { new RefreshPropertiesAttribute(RefreshProperties.All) };
        registry.RegisterType(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData), typeof(EvilHopParticleAttachDataConverter));
        registry.RegisterType(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData), typeof(EvilHopParticleMotionDataConverter));
        registry.RegisterType(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData), typeof(EvilHopParticleVolumeDataConverter));
        registry.RegisterType(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings), typeof(EvilHopParticleSystemSettingsConverter));
        registry.RegisterType(typeof(EvilHop.Assets.Motion), typeof(EvilHopPlatformMotionConverter));
        registry.RegisterType(typeof(EvilHop.Assets.ParticleEmitterShape), typeof(EvilHopParticleEmitterShapeConverter));
        registry.RegisterType(typeof(EvilHop.Assets.VolumeAsset.Bound), typeof(EvilHopVolumeBoundConverter));
        registry.RegisterType(typeof(EvilHop.Assets.LaserBeamDynamicAsset.ColorAnimationData), typeof(EvilHopLaserBeamColorAnimationConverter));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Attach),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopParticleAttachDataConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncPolymorphicDiscriminators
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Motion),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopParticleMotionDataConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncPolymorphicDiscriminators
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Volume),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopParticleVolumeDataConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncPolymorphicDiscriminators
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Settings),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopParticleSystemSettingsConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncPolymorphicDiscriminators
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.PlatformAsset),
            nameof(EvilHop.Assets.PlatformAsset.Motion),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopPlatformMotionConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncPolymorphicDiscriminators
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ParticleEmitterAsset),
            nameof(EvilHop.Assets.ParticleEmitterAsset.Shape),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopParticleEmitterShapeConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncPolymorphicDiscriminators
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ParticleEmitterAsset),
            nameof(EvilHop.Assets.ParticleEmitterAsset.Kind),
            new PropertyMetadataOverride
            {
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncParticleEmitterShapeFromKind
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.VolumeAsset),
            nameof(EvilHop.Assets.VolumeAsset.Shape),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopVolumeBoundConverter),
                AdditionalAttributes = refreshAllAttributes
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.LaserBeamDynamicAsset),
            nameof(EvilHop.Assets.LaserBeamDynamicAsset.ColorAnimation),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopLaserBeamColorAnimationConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncPolymorphicDiscriminators
            });

        RegisterPhysicalVisibilityOverrides(registry);
    }

    private static void RegisterPhysicalVisibilityOverrides(AssetMetadataRegistry registry)
    {
        // Explicit per-interface Physical overrides for structural field classification edge cases
        var explicitPhysicalVisible = new PropertyMetadataOverride { IsBrowsable = true };
        var explicitPhysicalHidden = new PropertyMetadataOverride { IsBrowsable = false };

        // Gameplay/configuration properties whose names match structural count/num heuristics
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ISoundFXAsset),
            nameof(EvilHop.Assets.Physical.ISoundFXAsset.LoopCount),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IRingControlDynamicAsset),
            nameof(EvilHop.Assets.Physical.IRingControlDynamicAsset.NumNextRingsToShow),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IContextObjectSpringboardDynamicAsset),
            nameof(EvilHop.Assets.Physical.IContextObjectSpringboardDynamicAsset.Size),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset.MemberCount),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IBulletMarkDynamicAsset),
            nameof(EvilHop.Assets.Physical.IBulletMarkDynamicAsset.Size),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IContextObjectPoleSwingDynamicAsset),
            nameof(EvilHop.Assets.Physical.IContextObjectPoleSwingDynamicAsset.Length),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectLensFlareSourceDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectLensFlareSourceDynamicAsset.ElementCount),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectLensFlareSourceDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectLensFlareSourceDynamicAsset.Size),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectSparkEmitterDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectSparkEmitterDynamicAsset.SparkCount),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IHUDCompassSystemDynamicAsset),
            nameof(EvilHop.Assets.Physical.IHUDCompassSystemDynamicAsset.MaxBeadSize),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IHUDCompassSystemDynamicAsset),
            nameof(EvilHop.Assets.Physical.IHUDCompassSystemDynamicAsset.MinBeadSize),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IHUDDynamicAsset),
            nameof(EvilHop.Assets.Physical.IHUDDynamicAsset.Size),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IHUDMeterUnitDynamicAsset),
            nameof(EvilHop.Assets.Physical.IHUDMeterUnitDynamicAsset.Model0Size),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IHUDMeterUnitDynamicAsset),
            nameof(EvilHop.Assets.Physical.IHUDMeterUnitDynamicAsset.Model1Size),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IRubbleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IRubbleGeneratorDynamicAsset.MaxRotationCount),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IRubbleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IRubbleGeneratorDynamicAsset.MinRotationCount),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ITextBoxDynamicAsset),
            nameof(EvilHop.Assets.Physical.ITextBoxDynamicAsset.BoundsSize),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ITextBoxDynamicAsset),
            nameof(EvilHop.Assets.Physical.ITextBoxDynamicAsset.Size),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ITurretDynamicAsset),
            nameof(EvilHop.Assets.Physical.ITurretDynamicAsset.TargetTextureSize),
            explicitPhysicalVisible);

        // Embedded self-ID header fields managed automatically by EvilHopSelfIdSync
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IShrapnelAsset),
            nameof(EvilHop.Assets.Physical.IShrapnelAsset.ShrapnelId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ISoundInfoAsset),
            nameof(EvilHop.Assets.Physical.ISoundInfoAsset.SoundInfoId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ISurfaceMapperAsset),
            nameof(EvilHop.Assets.Physical.ISurfaceMapperAsset.SelfId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ICreditsAsset),
            nameof(EvilHop.Assets.Physical.ICreditsAsset.CreditsId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IDuplicatorAsset),
            nameof(EvilHop.Assets.Physical.IDuplicatorAsset.TemplateBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEnemySBDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEnemySBDynamicAsset.EntityBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEnemyIN2DynamicAsset),
            nameof(EvilHop.Assets.Physical.IEnemyIN2DynamicAsset.EntityBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.EntityBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ICutsceneHeader),
            nameof(EvilHop.Assets.Physical.ICutsceneHeader.AssetId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ICarryingCarryableObjectDynamicAsset),
            nameof(EvilHop.Assets.Physical.ICarryingCarryableObjectDynamicAsset.EntityBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ITrainCarDynamicAsset),
            nameof(EvilHop.Assets.Physical.ITrainCarDynamicAsset.EntityBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IRubbleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IRubbleGeneratorDynamicAsset.ModelOffset),
            explicitPhysicalHidden);

        // Polymorphic subtype discriminator bytes managed automatically by EvilHopEffectDynamicSync
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.AttachType),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.MotionType),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.VolumeType),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.SystemType),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IPlatformAsset),
            nameof(EvilHop.Assets.Physical.IPlatformAsset.PlatformType),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ILaserBeamDynamicAsset),
            nameof(EvilHop.Assets.Physical.ILaserBeamDynamicAsset.ColorAnimType),
            explicitPhysicalHidden);
    }
}
