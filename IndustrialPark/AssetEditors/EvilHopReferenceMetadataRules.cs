using IndustrialPark.Assets;

namespace IndustrialPark.AssetEditors;

internal static class EvilHopReferenceMetadataRules
{
    internal static void Register(AssetMetadataRegistry registry)
    {
        // Shared interfaces, links, and entity motion
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.IHasModel),
            nameof(EvilHop.Assets.IHasModel.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TriggerAsset),
            nameof(EvilHop.Assets.Physical.IEntity.ModelId),
            isValidReferenceRequired: false,
            ignoreReferenceDisplay: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.FreezableObjectDynamicAsset),
            nameof(EvilHop.Assets.IHasModel.ModelId),
            isValidReferenceRequired: false);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.InteractionSwitchLeverDynamicAsset),
            nameof(EvilHop.Assets.IHasModel.ModelId),
            isValidReferenceRequired: false);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ContextObjectSpringboardDynamicAsset),
            nameof(EvilHop.Assets.IHasModel.ModelId),
            isValidReferenceRequired: false);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.UIModelDynamicAsset),
            nameof(EvilHop.Assets.IHasModel.ModelId),
            isValidReferenceRequired: false);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.Link),
            nameof(EvilHop.Assets.Link.DestinationAssetId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.Link),
            nameof(EvilHop.Assets.Link.Params),
            ignoreVerification: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EntityMotion.MovePoint),
            nameof(EvilHop.Assets.EntityMotion.MovePoint.MovePointId),
            isValidReferenceRequired: true);

        // Top-level EvilHop assets & nested entries (ValidReferenceRequired)
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.AnimationTableAsset),
            nameof(EvilHop.Assets.AnimationTableAsset.Raw),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.AnimationTableAsset.EffectData.Sound),
            nameof(EvilHop.Assets.AnimationTableAsset.EffectData.Sound.SoundId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.AnimationTableAsset.EffectData.SoundGroup),
            nameof(EvilHop.Assets.AnimationTableAsset.EffectData.SoundGroup.SoundGroupId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.CollisionTableAsset.Entry),
            nameof(EvilHop.Assets.CollisionTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.DestructibleAsset),
            nameof(EvilHop.Assets.DestructibleAsset.ModelInfoId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.JawDataTableAsset.Entry),
            nameof(EvilHop.Assets.JawDataTableAsset.Entry.SoundId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.LODTableAsset.Entry),
            nameof(EvilHop.Assets.LODTableAsset.Entry.BaseModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SurfaceMapperAsset.Entry),
            nameof(EvilHop.Assets.SurfaceMapperAsset.Entry.SurfaceId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PickupTableAsset.Entry),
            nameof(EvilHop.Assets.PickupTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PipeInfoTableAsset.Entry),
            nameof(EvilHop.Assets.PipeInfoTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SimpleShadowTableAsset.Entry),
            nameof(EvilHop.Assets.SimpleShadowTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SimpleShadowTableAsset.Entry),
            nameof(EvilHop.Assets.SimpleShadowTableAsset.Entry.ShadowModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundInfoAsset.SoundHeader),
            nameof(EvilHop.Assets.SoundInfoAsset.SoundHeader.SoundAssetId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundInfoAsset.Sound),
            nameof(EvilHop.Assets.SoundInfoAsset.Sound.SoundAssetId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ModelInfoAsset.Instance),
            nameof(EvilHop.Assets.ModelInfoAsset.Instance.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ModelInfoAsset),
            nameof(EvilHop.Assets.ModelInfoAsset.AnimTableId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.CutsceneManagerAsset),
            nameof(EvilHop.Assets.CutsceneManagerAsset.CutsceneId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EnvironmentAsset),
            nameof(EvilHop.Assets.EnvironmentAsset.StartCameraId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.GroupAsset),
            nameof(EvilHop.Assets.GroupAsset.Items),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.GustAsset),
            nameof(EvilHop.Assets.GustAsset.VolumeId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.LobMasterAsset),
            nameof(EvilHop.Assets.LobMasterAsset.ProjectileId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleEmitterShape.Volume),
            nameof(EvilHop.Assets.ParticleEmitterShape.Volume.VolumeId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleEmitterPropertyAsset),
            nameof(EvilHop.Assets.ParticleEmitterPropertyAsset.ParSysId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleSystemAsset),
            nameof(EvilHop.Assets.ParticleSystemAsset.ParentId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleSystemAsset),
            nameof(EvilHop.Assets.ParticleSystemAsset.TextureId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PortalAsset),
            nameof(EvilHop.Assets.PortalAsset.CameraId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PortalAsset),
            nameof(EvilHop.Assets.PortalAsset.MarkerId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ProjectileAsset),
            nameof(EvilHop.Assets.ProjectileAsset.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundGroupAsset.Entry),
            nameof(EvilHop.Assets.SoundGroupAsset.Entry.SoundId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PickupTypesAsset.Entry),
            nameof(EvilHop.Assets.PickupTypesAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ThrowableTableAsset.Entry),
            nameof(EvilHop.Assets.ThrowableTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.MovePointAsset),
            nameof(EvilHop.Assets.MovePointAsset.SiblingIds),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundEffectAsset),
            nameof(EvilHop.Assets.SoundEffectAsset.SoundGroupId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundFXAsset),
            nameof(EvilHop.Assets.SoundFXAsset.SoundId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ZipLineAsset),
            nameof(EvilHop.Assets.ZipLineAsset.SplineId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ZipLineAsset),
            nameof(EvilHop.Assets.ZipLineAsset.BoundEntityId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.UIFontAsset),
            nameof(EvilHop.Assets.UIFontAsset.TextId),
            isValidReferenceRequired: true);

        // Opted-in EvilHop DynamicKind assets (ValidReferenceRequired)
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EnemySBBucketOTronDynamicAsset),
            nameof(EvilHop.Assets.EnemySBBucketOTronDynamicAsset.SpawnGroupId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.BusStopDynamicAsset),
            nameof(EvilHop.Assets.BusStopDynamicAsset.MarkerId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.BusStopDynamicAsset),
            nameof(EvilHop.Assets.BusStopDynamicAsset.CameraId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.BusStopDynamicAsset),
            nameof(EvilHop.Assets.BusStopDynamicAsset.BusId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.FlythroughDynamicAsset),
            nameof(EvilHop.Assets.FlythroughDynamicAsset.FlyId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.Physical.IRingControlDynamicAsset),
            nameof(EvilHop.Assets.Physical.IRingControlDynamicAsset.ModelForRings),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.RingControlDynamicAsset),
            nameof(EvilHop.Assets.RingControlDynamicAsset.Rings),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TaskBoxDynamicAsset),
            nameof(EvilHop.Assets.TaskBoxDynamicAsset.TalkBoxId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TeleportDynamicAsset),
            nameof(EvilHop.Assets.TeleportDynamicAsset.MarkerId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TeleportDynamicAsset),
            nameof(EvilHop.Assets.TeleportDynamicAsset.TargetId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.VentDynamicAsset),
            nameof(EvilHop.Assets.VentDynamicAsset.VentTypeId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.TextureId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EffectRumbleSphericalEmitterDynamicAsset),
            nameof(EvilHop.Assets.EffectRumbleSphericalEmitterDynamicAsset.EffectId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EffectSmokeEmitterDynamicAsset),
            nameof(EvilHop.Assets.EffectSmokeEmitterDynamicAsset.TextureId),
            isValidReferenceRequired: true);

        // EvilHop v0.10.0 DynamicKind assets (ValidReferenceRequired)
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.BoulderGeneratorDynamicAsset),
            nameof(EvilHop.Assets.BoulderGeneratorDynamicAsset.ObjectId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.BungeeDropDynamicAsset),
            nameof(EvilHop.Assets.BungeeDropDynamicAsset.MarkerId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.BungeeHookDynamicAsset),
            nameof(EvilHop.Assets.BungeeHookDynamicAsset.EntityId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.DashCameraSplineDynamicAsset),
            nameof(EvilHop.Assets.DashCameraSplineDynamicAsset.SplineId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EffectGrassDynamicAsset),
            nameof(EvilHop.Assets.EffectGrassDynamicAsset.MeshId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EffectGrassDynamicAsset),
            nameof(EvilHop.Assets.EffectGrassDynamicAsset.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EffectLensFlareElementDynamicAsset),
            nameof(EvilHop.Assets.EffectLensFlareElementDynamicAsset.TextureId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.GrappleDynamicAsset),
            nameof(EvilHop.Assets.GrappleDynamicAsset.ObjectId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.HangableDynamicAsset),
            nameof(EvilHop.Assets.HangableDynamicAsset.ObjectId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.HUDImageDynamicAsset),
            nameof(EvilHop.Assets.HUDImageDynamicAsset.TextureId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.HUDModelDynamicAsset),
            nameof(EvilHop.Assets.HUDModelDynamicAsset.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.HUDTextDynamicAsset),
            nameof(EvilHop.Assets.HUDTextDynamicAsset.TextBoxId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.HUDTextDynamicAsset),
            nameof(EvilHop.Assets.HUDTextDynamicAsset.TextId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.InteractionLaunchDynamicAsset),
            nameof(EvilHop.Assets.InteractionLaunchDynamicAsset.LaunchObjectId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.InteractionLaunchDynamicAsset),
            nameof(EvilHop.Assets.InteractionLaunchDynamicAsset.TargetId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.JSPExtraDataDynamicAsset),
            nameof(EvilHop.Assets.JSPExtraDataDynamicAsset.JSPId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.JSPExtraDataDynamicAsset),
            nameof(EvilHop.Assets.JSPExtraDataDynamicAsset.GroupId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.LogicReferenceDynamicAsset),
            nameof(EvilHop.Assets.LogicReferenceDynamicAsset.InitialId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.RubbleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.RubbleGeneratorDynamicAsset.Models),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TaxiDynamicAsset),
            nameof(EvilHop.Assets.TaxiDynamicAsset.MarkerId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TaxiDynamicAsset),
            nameof(EvilHop.Assets.TaxiDynamicAsset.CameraId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TaxiDynamicAsset),
            nameof(EvilHop.Assets.TaxiDynamicAsset.PortalId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TaxiDynamicAsset),
            nameof(EvilHop.Assets.TaxiDynamicAsset.TalkBoxId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TaxiDynamicAsset),
            nameof(EvilHop.Assets.TaxiDynamicAsset.TextId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TaxiDynamicAsset),
            nameof(EvilHop.Assets.TaxiDynamicAsset.TaxiId),
            isValidReferenceRequired: true);

        // IgnoreVerification rules
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleEmitterAsset),
            nameof(EvilHop.Assets.ParticleEmitterAsset.PropId),
            ignoreVerification: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleEmitterAsset.Properties),
            nameof(EvilHop.Assets.ParticleEmitterAsset.Properties.ParSysId),
            ignoreVerification: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ConditionalAsset),
            nameof(EvilHop.Assets.ConditionalAsset.Variable),
            ignoreVerification: true,
            ignoreReferenceDisplay: true);

        // IgnoreReferenceDisplay rules
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PickupTypesAsset.Entry),
            nameof(EvilHop.Assets.PickupTypesAsset.Entry.TypeHash),
            ignoreReferenceDisplay: true);

        // Opt-in UInt32 archive-reference fields on Wave 3 and Wave 4 dynamic hosts
        var uint32AssetReferenceOverride = new PropertyMetadataOverride
        {
            IsAssetReference = true,
            TypeConverterType = typeof(UInt32AssetIdHexTypeConverter),
            EditorType = typeof(AssetIDEditor)
        };
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset),
            nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.OffIdleAnimation),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset),
            nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.OnIdleAnimation),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset),
            nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.SwitchOffAnimation),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset),
            nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.SwitchOnAnimation),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.NPCPerception),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.INPCNPCCustomAVDynamicAsset),
            nameof(EvilHop.Assets.Physical.INPCNPCCustomAVDynamicAsset.AnimationId),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IUIDynamicAsset),
            nameof(EvilHop.Assets.Physical.IUIDynamicAsset.Custom),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IAnalogDeflectionDynamicAsset),
            nameof(EvilHop.Assets.Physical.IAnalogDeflectionDynamicAsset.Stick),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IAnalogDirectionDynamicAsset),
            nameof(EvilHop.Assets.Physical.IAnalogDirectionDynamicAsset.Stick),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.ICarryingCarryablePropertyDynamicAsset),
            nameof(EvilHop.Assets.Physical.ICarryingCarryablePropertyDynamicAsset.AnimCode),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.ICarryingCarryablePropertyGenericUsePropertyDynamicAsset),
            nameof(EvilHop.Assets.Physical.ICarryingCarryablePropertyGenericUsePropertyDynamicAsset.UseAnimCode),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.ICarryingCarryablePropertyUsePropertySwipeDynamicAsset),
            nameof(EvilHop.Assets.Physical.ICarryingCarryablePropertyUsePropertySwipeDynamicAsset.UseAnimCode),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IEffectWaterBodyDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectWaterBodyDynamicAsset.MotionType),
            uint32AssetReferenceOverride);
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IEffectWaterBodyDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectWaterBodyDynamicAsset.LightDirection),
            uint32AssetReferenceOverride);

        // UInt32 hex-formatted pickup type hash (not an archive asset reference)
        registry.MergeProperty(
            typeof(EvilHop.Assets.Physical.IINPickupDynamicAsset),
            nameof(EvilHop.Assets.Physical.IINPickupDynamicAsset.TypeHash),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(UInt32AssetIdHexTypeConverter),
                IgnoreReferenceDisplay = true
            });
    }
}
