using IndustrialPark.Assets;
using System.Drawing.Design;

namespace IndustrialPark;

internal static class EvilHopCollectionMetadataRules
{
    internal static void Register(AssetMetadataRegistry registry)
    {
        // EvilHop custom CollectionEditor registrations for shrapnel, UI motion, particle commands, tables, and Wave 2 collections
        static PropertyMetadataOverride CreateCollectionOverride(string category, AssetPropertyCollectionOptionsAttribute options = null, string displayName = null) =>
            new()
            {
                Category = category,
                DisplayName = displayName,
                EditorType = typeof(AssetPropertyCollectionEditor),
                EditorBaseType = typeof(UITypeEditor),
                AdditionalAttributes = options != null ? [options] : null
            };

        registry.RegisterProperty(
            typeof(EvilHop.Assets.ShrapnelAsset),
            nameof(EvilHop.Assets.ShrapnelAsset.Frags),
            CreateCollectionOverride("Shrapnel", new AssetPropertyCollectionOptionsAttribute(allowCopy: false)));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.UIMotionAsset),
            nameof(EvilHop.Assets.UIMotionAsset.Commands),
            CreateCollectionOverride("User Interface Motion", new AssetPropertyCollectionOptionsAttribute(allowCopy: false)));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.ParticleSystemAsset),
            nameof(EvilHop.Assets.ParticleSystemAsset.Physical),
            new PropertyMetadataOverride
            {
                Category = "Particle System",
                IsBrowsable = true,
                TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IParticleSystemAsset),
            nameof(EvilHop.Assets.Physical.IParticleSystemAsset.CommandData),
            CreateCollectionOverride("Particle System", new AssetPropertyCollectionOptionsAttribute(allowCopy: false), displayName: "Commands"));

        // EvilHop table collections
        registry.RegisterProperty(
            typeof(EvilHop.Assets.CollisionTableAsset),
            nameof(EvilHop.Assets.CollisionTableAsset.Entries),
            CreateCollectionOverride("Collision Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.LODTableAsset),
            nameof(EvilHop.Assets.LODTableAsset.Entries),
            CreateCollectionOverride("Level Of Detail Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.PipeInfoTableAsset),
            nameof(EvilHop.Assets.PipeInfoTableAsset.Entries),
            CreateCollectionOverride("Pipe Info Table", new AssetPropertyCollectionOptionsAttribute(allowSearch: true)));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.SimpleShadowTableAsset),
            nameof(EvilHop.Assets.SimpleShadowTableAsset.Entries),
            CreateCollectionOverride("Shadow Map"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.JawDataTableAsset),
            nameof(EvilHop.Assets.JawDataTableAsset.Entries),
            CreateCollectionOverride("Jaw Data", new AssetPropertyCollectionOptionsAttribute(allowAdd: false, allowCopy: false)));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.PickupTableAsset),
            nameof(EvilHop.Assets.PickupTableAsset.Entries),
            CreateCollectionOverride("Pickup Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.PickupTypesAsset),
            nameof(EvilHop.Assets.PickupTypesAsset.Entries),
            CreateCollectionOverride("Pickup Types"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ThrowableTableAsset),
            nameof(EvilHop.Assets.ThrowableTableAsset.Rows),
            CreateCollectionOverride("Throwable Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.CutsceneTableAsset),
            nameof(EvilHop.Assets.CutsceneTableAsset.Cutscenes),
            CreateCollectionOverride("Cutscene Table Of Contents", new AssetPropertyCollectionOptionsAttribute(allowAdd: false, allowRemove: false, allowCopy: false, allowReorder: false)));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset),
            nameof(EvilHop.Assets.AttackTableAsset.Sections),
            CreateCollectionOverride("Attack Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset),
            nameof(EvilHop.Assets.AttackTableAsset.Entries),
            CreateCollectionOverride("Attack Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset),
            nameof(EvilHop.Assets.AttackTableAsset.Transitions),
            CreateCollectionOverride("Attack Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset),
            nameof(EvilHop.Assets.AttackTableAsset.States),
            CreateCollectionOverride("Attack Table"));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationTableAsset),
            nameof(EvilHop.Assets.AnimationTableAsset.Raw),
            CreateCollectionOverride("Animation Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationTableAsset),
            nameof(EvilHop.Assets.AnimationTableAsset.Files),
            CreateCollectionOverride("Animation Table", new AssetPropertyCollectionOptionsAttribute(allowCopy: false)));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationTableAsset),
            nameof(EvilHop.Assets.AnimationTableAsset.States),
            CreateCollectionOverride("Animation Table", new AssetPropertyCollectionOptionsAttribute(allowCopy: false)));

        // Fixed-length EvilHop ImmutableArray<T> properties: disallow add/remove/copy so setters never reject resized arrays
        var fixedLengthArrayOptions = new AssetPropertyCollectionOptionsAttribute(allowAdd: false, allowRemove: false, allowCopy: false);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset.State),
            nameof(EvilHop.Assets.AttackTableAsset.State.HitBones),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset.State),
            nameof(EvilHop.Assets.AttackTableAsset.State.EffectBonesOutside),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset.State),
            nameof(EvilHop.Assets.AttackTableAsset.State.EffectBonesInside),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.TaskBoxDynamicAsset),
            nameof(EvilHop.Assets.TaskBoxDynamicAsset.Stages),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationListAsset),
            nameof(EvilHop.Assets.AnimationListAsset.Ids),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationListAsset),
            nameof(EvilHop.Assets.AnimationListAsset.HasPhysics),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.CutsceneManagerAsset),
            nameof(EvilHop.Assets.CutsceneManagerAsset.EmitterCues),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.PlatformMotion.Springboard),
            nameof(EvilHop.Assets.PlatformMotion.Springboard.JumpHeights),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.SurfaceAsset),
            nameof(EvilHop.Assets.SurfaceAsset.TextureAnims),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.SurfaceAsset),
            nameof(EvilHop.Assets.SurfaceAsset.Uvfxs),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IAnimationListAsset),
            nameof(EvilHop.Assets.Physical.IAnimationListAsset.StateHashes),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IRingControlDynamicAsset),
            nameof(EvilHop.Assets.Physical.IRingControlDynamicAsset.Sounds),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ISurfaceAsset),
            nameof(EvilHop.Assets.Physical.ISurfaceAsset.HitDecals),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Link),
            nameof(EvilHop.Assets.Link.Params),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ScriptAsset.ScriptEvent),
            nameof(EvilHop.Assets.ScriptAsset.ScriptEvent.Param),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ProgressScriptAsset.ProgressEvent),
            nameof(EvilHop.Assets.ProgressScriptAsset.ProgressEvent.Param),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.RawParameter),
            nameof(EvilHop.Assets.RawParameter.Bytes),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnalogDeflectionDynamicAsset),
            nameof(EvilHop.Assets.AnalogDeflectionDynamicAsset.OutputIds),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnalogDirectionDynamicAsset),
            nameof(EvilHop.Assets.AnalogDirectionDynamicAsset.OutputIds),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.LogicMissionDynamicAsset),
            nameof(EvilHop.Assets.LogicMissionDynamicAsset.TaskIds),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ILogicMissionDynamicAsset),
            nameof(EvilHop.Assets.Physical.ILogicMissionDynamicAsset.RequiredMissionIds),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ILogicTaskDynamicAsset),
            nameof(EvilHop.Assets.Physical.ILogicTaskDynamicAsset.RequiredTaskIds),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.UIBoxDynamicAsset),
            nameof(EvilHop.Assets.UIBoxDynamicAsset.Parts),
            CreateCollectionOverride(null, fixedLengthArrayOptions));

        // EvilHop Group and Wave 2 collections
        registry.RegisterProperty(
            typeof(EvilHop.Assets.GroupAsset),
            nameof(EvilHop.Assets.GroupAsset.Items),
            CreateCollectionOverride("Group"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.SoundGroupAsset),
            nameof(EvilHop.Assets.SoundGroupAsset.Entries),
            CreateCollectionOverride("Sound Group"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.MovePointAsset),
            nameof(EvilHop.Assets.MovePointAsset.SiblingIds),
            CreateCollectionOverride("Move Point"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.RingControlDynamicAsset),
            nameof(EvilHop.Assets.RingControlDynamicAsset.Rings),
            CreateCollectionOverride("Dynamic"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.RubbleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.RubbleGeneratorDynamicAsset.Models),
            CreateCollectionOverride("Dynamic"));
    }
}
