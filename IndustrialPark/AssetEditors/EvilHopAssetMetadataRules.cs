using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.ComponentModel;
using System.Drawing.Design;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialPark.AssetEditors;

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

        // Hide IDynamicAsset-only Physical headers by default; subclasses with exposed Physical properties are auto-exposed by AssetTypeDescriptionProvider under the Dynamic category
        registry.RegisterProperty(typeof(EvilHop.Assets.DynamicAsset), nameof(EvilHop.Assets.DynamicAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });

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

        static void SyncAnimationTableEffectKindFromData(object component, object _, FormatProfile profile)
        {
            if (component is EvilHop.Assets.AnimationTableAsset.Effect effect)
                EvilHopEffectDynamicSync.SyncAnimationTableEffectKindFromData(effect, profile?.Game);
        }

        static void SyncAnimationTableEffectDataFromKind(object component, object _, FormatProfile profile)
        {
            if (component is EvilHop.Assets.AnimationTableAsset.Effect effect)
                EvilHopEffectDynamicSync.SyncAnimationTableEffectDataFromKind(effect, profile?.Game);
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
        registry.RegisterType(typeof(EvilHop.Assets.AnimationTableAsset.EffectData), typeof(EvilHopAnimationTableEffectDataConverter));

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
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationTableAsset.Effect),
            nameof(EvilHop.Assets.AnimationTableAsset.Effect.Data),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopAnimationTableEffectDataConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValueWithProfile = SyncAnimationTableEffectKindFromData
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationTableAsset.Effect),
            nameof(EvilHop.Assets.AnimationTableAsset.Effect.Kind),
            new PropertyMetadataOverride
            {
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValueWithProfile = SyncAnimationTableEffectDataFromKind
            });

        // Guard ParticleSystemAsset.Flags so N100F/BFBB single-byte flag constraints are enforced in PropertyGrid
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ParticleSystemAsset),
            nameof(EvilHop.Assets.ParticleSystemAsset.Flags),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(ParticleSystemBehaviorFlagsConverter)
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
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IAnimationTableFile),
            nameof(EvilHop.Assets.Physical.IAnimationTableFile.RawDataOffset),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IAnimationTableState),
            nameof(EvilHop.Assets.Physical.IAnimationTableState.EffectOffset),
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

        // Shrapnel fragment payload byte length is fixed per (GameVersion, FragmentKind);
        // lock Kind in the PropertyGrid so users cannot desync Data length after creation.
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ShrapnelAsset.Fragment),
            nameof(EvilHop.Assets.ShrapnelAsset.Fragment.Kind),
            new PropertyMetadataOverride { IsReadOnly = true });
    }
}
