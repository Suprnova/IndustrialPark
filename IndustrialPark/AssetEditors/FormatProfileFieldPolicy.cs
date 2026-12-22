using EvilHop.Assets;
using EvilHop.Serialization;
using System;
using System.Collections.Frozen;
using System.Linq;
using System.Reflection;

namespace IndustrialPark;

/// <summary>
/// Determines which asset and entry properties are absent from a given <see cref="FormatProfile"/>
/// and should be hidden from property grids.
/// </summary>
internal static class FormatProfileFieldPolicy
{
    private sealed record Rule(
        Func<FormatProfile, bool> IsPresent,
        Type OwnerType,
        FrozenSet<string> HiddenProperties)
    {
        public bool AppliesTo(Type ownerType, FormatProfile profile) =>
            !IsPresent(profile) && OwnerType.IsAssignableFrom(ownerType);
    }

    private static readonly Rule[] Rules =
    [
        new(
            static p => p.TimerHasRandomRange,
            typeof(TimerAsset),
            CreateSet(nameof(TimerAsset.RandomRange))),
        new(
            static p => p.SurfaceHasDamageFields,
            typeof(SurfaceAsset),
            CreateSet(nameof(SurfaceAsset.DamageTimer), nameof(SurfaceAsset.DamageBounce))),
        new(
            static p => p.VillainHasTaskWidgetSecondId,
            typeof(VillainAsset),
            CreateSet(nameof(VillainAsset.TaskWidgetSecondId))),
        new(
            static p => p.DestructibleObjectHasSwapEffects,
            typeof(DestructibleObjectAsset),
            CreateSet(
                nameof(DestructibleObjectAsset.HitSfxId),
                nameof(DestructibleObjectAsset.HitModelId),
                nameof(DestructibleObjectAsset.DestroyModelId))),
        new(
            static p => p.BoulderHasSoundFalloff,
            typeof(BoulderAsset),
            CreateSet(
                nameof(BoulderAsset.MaxSoundVelocity),
                nameof(BoulderAsset.InnerRadius),
                nameof(BoulderAsset.OuterRadius))),
        new(
            static p => p.EntityHasExtendedFields,
            typeof(EntityAsset),
            CreateSet(nameof(EntityAsset.ColorMultiplier))),
        new(
            static p => p.EntityHasExtendedFields,
            typeof(Physical.IEntity),
            CreateSet(
                nameof(Physical.IEntity.SurfaceId),
                nameof(Physical.IEntity.SeeThroughSpeed),
                nameof(Physical.IEntity.AnimListId))),
        new(
            static p => p.TriggerHasDirectionAndFlags,
            typeof(TriggerAsset),
            CreateSet(nameof(TriggerAsset.Direction), nameof(TriggerAsset.Flags))),
        new(
            static p => p.CameraHasExtendedFields,
            typeof(CameraAsset),
            CreateSet(
                nameof(CameraAsset.ViewOffset),
                nameof(CameraAsset.OffsetStartFrames),
                nameof(CameraAsset.OffsetEndFrames),
                nameof(CameraAsset.MarkerId1),
                nameof(CameraAsset.MarkerId2))),
        new(
            static p => p.EnvironmentHasExtendedFields,
            typeof(EnvironmentAsset),
            GetDeclaredPropertyNames(
                typeof(EnvironmentAsset),
                nameof(EnvironmentAsset.BspId),
                nameof(EnvironmentAsset.StartCameraId),
                nameof(EnvironmentAsset.Physical))),
        new(
            static p => p.PickupTypesHasPulseFields,
            typeof(PickupTypesAsset.Entry),
            CreateSet(
                nameof(PickupTypesAsset.Entry.PulseModelId),
                nameof(PickupTypesAsset.Entry.PulseTime),
                nameof(PickupTypesAsset.Entry.PulseAddScale),
                nameof(PickupTypesAsset.Entry.PulseMoveDown),
                nameof(PickupTypesAsset.Entry.ColorMultiplier))),
        new(
            static p => p.UIHasForceAlphaWrite,
            typeof(Physical.IUIBoxDynamicAsset),
            CreateSet(nameof(Physical.IUIBoxDynamicAsset.ForceAlphaWrite))),
        new(
            static p => p.UIHasForceAlphaWrite,
            typeof(Physical.IUIImageDynamicAsset),
            CreateSet(nameof(Physical.IUIImageDynamicAsset.ForceAlphaWrite))),
        new(
            static p => p.FlameEmitterHasSound,
            typeof(FlameEmitterDynamicAsset),
            CreateSet(nameof(FlameEmitterDynamicAsset.SoundId))),
        new(
            static p => p.AnimationTableHasStateSpeed,
            typeof(AnimationTableAsset.State),
            CreateSet(nameof(AnimationTableAsset.State.Speed))),
        new(
            static p => p.NPCHasExtendedFields,
            typeof(NPCAsset),
            GetDeclaredPropertyNames(typeof(NPCAsset), nameof(NPCAsset.Physical))),
        new(
            static p => p.NPCHasExtendedFields,
            typeof(Physical.INPCAsset),
            CreateSet(nameof(Physical.INPCAsset.VillFlags), nameof(Physical.INPCAsset.PathAssetId)))
    ];

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> lacks <paramref name="propertyName"/>
    /// on <paramref name="ownerType"/>. A <see langword="null"/> profile hides nothing.
    /// </summary>
    internal static bool IsHidden(Type ownerType, string propertyName, FormatProfile profile) =>
        profile != null &&
        Rules.Any(rule => rule.HiddenProperties.Contains(propertyName) && rule.AppliesTo(ownerType, profile));

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> hides at least one property
    /// on <paramref name="ownerType"/>.
    /// </summary>
    internal static bool HidesAnyProperty(Type ownerType, FormatProfile profile) =>
        profile != null && Rules.Any(rule => rule.AppliesTo(ownerType, profile));

    private static FrozenSet<string> CreateSet(params string[] names) =>
        names.ToFrozenSet(StringComparer.Ordinal);

    private static FrozenSet<string> GetDeclaredPropertyNames(Type type, params string[] excludedNames) =>
        CreateSet([.. type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(property => property.Name)
            .Except(excludedNames)]);
}
