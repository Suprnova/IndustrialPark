using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace IndustrialPark.AssetEditors;

public sealed record EvilHopPolymorphicSubtypeOption(
    string DisplayName,
    Type Subtype,
    Func<object> Factory);

internal interface IEvilHopPolymorphicSubtypeConverter
{
    object ResolveValueForSet(object existingValue, object incomingValue);
}

public abstract class EvilHopPolymorphicSubtypeConverter<TBase> : EvilHopExpandableObjectConverter, IEvilHopPolymorphicSubtypeConverter
    where TBase : class
{
    public const string NullDisplayLabel = "(None)";

    private static readonly ConditionalWeakTable<object, EvilHopPolymorphicSubtypeOption> ConvertedSelections = new();

    private readonly EvilHopPolymorphicSubtypeOption[] options;
    private readonly StandardValuesCollection standardValues;

    protected EvilHopPolymorphicSubtypeConverter(params EvilHopPolymorphicSubtypeOption[] options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        var names = new string[this.options.Length];
        for (int i = 0; i < this.options.Length; i++)
            names[i] = this.options[i].DisplayName;
        standardValues = new StandardValuesCollection(names);
    }

    public IReadOnlyList<EvilHopPolymorphicSubtypeOption> Options => options;

    public override bool GetStandardValuesSupported(ITypeDescriptorContext context) => true;

    public override bool GetStandardValuesExclusive(ITypeDescriptorContext context) => true;

    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) => standardValues;

    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is TBase typed)
            return typed;

        if (value is string text)
        {
            string trimmed = text.Trim();
            for (int i = 0; i < options.Length; i++)
            {
                if (string.Equals(options[i].DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    object created = options[i].Factory();
                    if (created != null)
                        ConvertedSelections.AddOrUpdate(created, options[i]);
                    return created;
                }
            }

            throw new FormatException($"Unknown {typeof(TBase).Name} subtype '{text}'.");
        }

        return base.ConvertFrom(context, culture, value);
    }

    object IEvilHopPolymorphicSubtypeConverter.ResolveValueForSet(object existingValue, object incomingValue)
    {
        if (incomingValue == null || !ConvertedSelections.TryGetValue(incomingValue, out EvilHopPolymorphicSubtypeOption option))
            return incomingValue;

        if (existingValue != null && existingValue.GetType() == option.Subtype)
            return existingValue;

        return option.Factory();
    }

    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(string))
        {
            if (value == null)
                return NullDisplayLabel;

            if (value is string text)
                return text;

            Type valueType = value.GetType();
            for (int i = 0; i < options.Length; i++)
            {
                if (options[i].Subtype == valueType)
                    return options[i].DisplayName;
            }

            return valueType.Name;
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }
}

public sealed class EvilHopParticleAttachDataConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData>
{
    public EvilHopParticleAttachDataConverter()
        : base(
            new("Fixed", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.Fixed), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.Fixed()),
            new("Entity", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.Entity), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.Entity()),
            new("EntityTag", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.EntityTag), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.EntityTag()))
    {
    }
}

public sealed class EvilHopParticleMotionDataConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData>
{
    public EvilHopParticleMotionDataConverter()
        : base(
            new("None", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData.None), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData.None()),
            new("Spiral", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData.Spiral), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData.Spiral()))
    {
    }
}

public sealed class EvilHopParticleVolumeDataConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData>
{
    public EvilHopParticleVolumeDataConverter()
        : base(
            new("Point", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Point), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Point()),
            new("Sphere", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Sphere), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Sphere()),
            new("Circle", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Circle), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Circle()),
            new("Line", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Line), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Line()),
            new("Model", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Model), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Model()),
            new("Box", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Box), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Box()))
    {
    }
}

public sealed class EvilHopParticleSystemSettingsConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings>
{
    public EvilHopParticleSystemSettingsConverter()
        : base(
            new("Dummy", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Dummy), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Dummy()),
            new("Waterfall", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Waterfall), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Waterfall()),
            new("WaterfallMist", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallMist), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallMist()),
            new("WaterfallSplash", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallSplash), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallSplash()),
            new("Snow", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Snow), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Snow()),
            new("Rain", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Rain), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Rain()),
            new("EarthDust", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.EarthDust), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.EarthDust()),
            new("Pop", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Pop), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Pop()),
            new("BurrowKickup", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.BurrowKickup), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.BurrowKickup()),
            new("Puffer", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Puffer), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Puffer()))
    {
    }
}

public sealed class EvilHopPlatformMotionConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.Motion>
{
    public EvilHopPlatformMotionConverter()
        : base(
            new("ExtendRetract", typeof(EvilHop.Assets.EntityMotion.ExtendRetract), static () => new EvilHop.Assets.EntityMotion.ExtendRetract()),
            new("Orbit", typeof(EvilHop.Assets.EntityMotion.Orbit), static () => new EvilHop.Assets.EntityMotion.Orbit()),
            new("Spline", typeof(EvilHop.Assets.EntityMotion.Spline), static () => new EvilHop.Assets.EntityMotion.Spline()),
            new("MovePoint", typeof(EvilHop.Assets.EntityMotion.MovePoint), static () => new EvilHop.Assets.EntityMotion.MovePoint()),
            new("Mechanism", typeof(EvilHop.Assets.EntityMotion.Mechanism), static () => new EvilHop.Assets.EntityMotion.Mechanism()),
            new("Pendulum", typeof(EvilHop.Assets.EntityMotion.Pendulum), static () => new EvilHop.Assets.EntityMotion.Pendulum()),
            new("ConveyorBelt", typeof(EvilHop.Assets.PlatformMotion.ConveyorBelt), static () => new EvilHop.Assets.PlatformMotion.ConveyorBelt()),
            new("Falling", typeof(EvilHop.Assets.PlatformMotion.Falling), static () => new EvilHop.Assets.PlatformMotion.Falling()),
            new("ForwardReturn", typeof(EvilHop.Assets.PlatformMotion.ForwardReturn), static () => new EvilHop.Assets.PlatformMotion.ForwardReturn()),
            new("Breakaway", typeof(EvilHop.Assets.PlatformMotion.Breakaway), static () => new EvilHop.Assets.PlatformMotion.Breakaway()),
            new("Springboard", typeof(EvilHop.Assets.PlatformMotion.Springboard), static () => new EvilHop.Assets.PlatformMotion.Springboard()),
            new("TeeterTotter", typeof(EvilHop.Assets.PlatformMotion.TeeterTotter), static () => new EvilHop.Assets.PlatformMotion.TeeterTotter()),
            new("Paddle", typeof(EvilHop.Assets.PlatformMotion.Paddle), static () => new EvilHop.Assets.PlatformMotion.Paddle()),
            new("FullyManipulable", typeof(EvilHop.Assets.PlatformMotion.FullyManipulable), static () => new EvilHop.Assets.PlatformMotion.FullyManipulable()))
    {
    }
}

public sealed class EvilHopParticleEmitterShapeConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.ParticleEmitterShape>
{
    public EvilHopParticleEmitterShapeConverter()
        : base(
            new("Point", typeof(EvilHop.Assets.ParticleEmitterShape.Point), static () => new EvilHop.Assets.ParticleEmitterShape.Point()),
            new("Circle", typeof(EvilHop.Assets.ParticleEmitterShape.Circle), static () => new EvilHop.Assets.ParticleEmitterShape.Circle()),
            new("Rectangle", typeof(EvilHop.Assets.ParticleEmitterShape.Rectangle), static () => new EvilHop.Assets.ParticleEmitterShape.Rectangle()),
            new("Line", typeof(EvilHop.Assets.ParticleEmitterShape.Line), static () => new EvilHop.Assets.ParticleEmitterShape.Line()),
            new("Volume", typeof(EvilHop.Assets.ParticleEmitterShape.Volume), static () => new EvilHop.Assets.ParticleEmitterShape.Volume()),
            new("Sphere", typeof(EvilHop.Assets.ParticleEmitterShape.Sphere), static () => new EvilHop.Assets.ParticleEmitterShape.Sphere()),
            new("OffsetPoint", typeof(EvilHop.Assets.ParticleEmitterShape.OffsetPoint), static () => new EvilHop.Assets.ParticleEmitterShape.OffsetPoint()),
            new("Cylinder", typeof(EvilHop.Assets.ParticleEmitterShape.Cylinder), static () => new EvilHop.Assets.ParticleEmitterShape.Cylinder()),
            new("EntityBone", typeof(EvilHop.Assets.ParticleEmitterShape.EntityBone), static () => new EvilHop.Assets.ParticleEmitterShape.EntityBone()),
            new("EntityBound", typeof(EvilHop.Assets.ParticleEmitterShape.EntityBound), static () => new EvilHop.Assets.ParticleEmitterShape.EntityBound()))
    {
    }
}

public sealed class EvilHopVolumeBoundConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.VolumeAsset.Bound>
{
    public EvilHopVolumeBoundConverter()
        : base(
            new("Box", typeof(EvilHop.Assets.VolumeAsset.Bound.Box), static () => new EvilHop.Assets.VolumeAsset.Bound.Box()),
            new("Sphere", typeof(EvilHop.Assets.VolumeAsset.Bound.Sphere), static () => new EvilHop.Assets.VolumeAsset.Bound.Sphere()),
            new("Cylinder", typeof(EvilHop.Assets.VolumeAsset.Bound.Cylinder), static () => new EvilHop.Assets.VolumeAsset.Bound.Cylinder()))
    {
    }
}

public sealed class EvilHopLaserBeamColorAnimationConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.LaserBeamDynamicAsset.ColorAnimationData>
{
    public EvilHopLaserBeamColorAnimationConverter()
        : base(
            new("None", typeof(EvilHop.Assets.LaserBeamDynamicAsset.ColorAnimationData.None), static () => new EvilHop.Assets.LaserBeamDynamicAsset.ColorAnimationData.None()),
            new("Pulse", typeof(EvilHop.Assets.LaserBeamDynamicAsset.ColorAnimationData.Pulse), static () => new EvilHop.Assets.LaserBeamDynamicAsset.ColorAnimationData.Pulse()),
            new("Flicker", typeof(EvilHop.Assets.LaserBeamDynamicAsset.ColorAnimationData.Flicker), static () => new EvilHop.Assets.LaserBeamDynamicAsset.ColorAnimationData.Flicker()))
    {
    }
}

public sealed class EvilHopAnimationTableEffectDataConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.AnimationTableAsset.EffectData>
{
    private enum EffectDataSubtypeScope
    {
        Unscoped,
        LegacySound,
        SoundGroup,
        RawOnly
    }

    private static readonly StandardValuesCollection LegacySoundStandardValues = new(new[] { "Sound", "Raw" });
    private static readonly StandardValuesCollection SoundGroupStandardValues = new(new[] { "SoundGroup", "Raw" });
    private static readonly StandardValuesCollection RawOnlyStandardValues = new(new[] { "Raw" });

    public EvilHopAnimationTableEffectDataConverter()
        : base(
            new("Sound", typeof(EvilHop.Assets.AnimationTableAsset.EffectData.Sound), static () => new EvilHop.Assets.AnimationTableAsset.EffectData.Sound()),
            new("SoundGroup", typeof(EvilHop.Assets.AnimationTableAsset.EffectData.SoundGroup), static () => new EvilHop.Assets.AnimationTableAsset.EffectData.SoundGroup()),
            new("Raw", typeof(EvilHop.Assets.AnimationTableAsset.EffectData.Raw), static () => new EvilHop.Assets.AnimationTableAsset.EffectData.Raw()))
    {
    }

    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) =>
        ResolveScope(context, out _) switch
        {
            EffectDataSubtypeScope.LegacySound => LegacySoundStandardValues,
            EffectDataSubtypeScope.SoundGroup => SoundGroupStandardValues,
            EffectDataSubtypeScope.RawOnly => RawOnlyStandardValues,
            _ => base.GetStandardValues(context)
        };

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is string text)
        {
            string trimmed = text.Trim();
            EffectDataSubtypeScope scope = ResolveScope(context, out GameVersion? resolvedGame);
            if (scope == EffectDataSubtypeScope.LegacySound &&
                string.Equals(trimmed, "SoundGroup", StringComparison.OrdinalIgnoreCase))
            {
                throw new FormatException($"EffectData subtype '{trimmed}' is not supported for {resolvedGame}.");
            }

            if (scope == EffectDataSubtypeScope.SoundGroup &&
                string.Equals(trimmed, "Sound", StringComparison.OrdinalIgnoreCase))
            {
                throw new FormatException($"EffectData subtype '{trimmed}' is not supported for {resolvedGame}.");
            }

            if (scope == EffectDataSubtypeScope.RawOnly &&
                (string.Equals(trimmed, "Sound", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(trimmed, "SoundGroup", StringComparison.OrdinalIgnoreCase)))
            {
                throw new FormatException($"EffectData subtype '{trimmed}' is not supported for the selected games.");
            }
        }

        return base.ConvertFrom(context, culture, value);
    }

    private static EffectDataSubtypeScope ResolveScope(ITypeDescriptorContext context, out GameVersion? resolvedGame)
    {
        resolvedGame = null;
        if (context == null)
            return EffectDataSubtypeScope.Unscoped;

        object instance = context.Instance;
        if (instance is object[] array)
        {
            bool hasLegacy = false;
            bool hasSoundGroup = false;
            GameVersion? firstGame = null;

            for (int i = 0; i < array.Length; i++)
            {
                if (TryResolveGameFromItem(array[i], out GameVersion itemGame))
                {
                    firstGame ??= itemGame;
                    if (EvilHopEffectDynamicSync.UsesLegacyAnimationTableSoundEffect(itemGame))
                        hasLegacy = true;
                    else
                        hasSoundGroup = true;
                }
            }

            if (hasLegacy && hasSoundGroup)
                return EffectDataSubtypeScope.RawOnly;

            if (hasLegacy)
            {
                resolvedGame = firstGame;
                return EffectDataSubtypeScope.LegacySound;
            }

            if (hasSoundGroup)
            {
                resolvedGame = firstGame;
                return EffectDataSubtypeScope.SoundGroup;
            }
        }
        else if (TryResolveGameFromItem(instance, out GameVersion itemGame))
        {
            resolvedGame = itemGame;
            return EvilHopEffectDynamicSync.UsesLegacyAnimationTableSoundEffect(itemGame)
                ? EffectDataSubtypeScope.LegacySound
                : EffectDataSubtypeScope.SoundGroup;
        }

        if (HasFallbackGameSource(instance, context))
        {
            GameVersion fallbackGame = CollectionEditorContextResolver.ResolveGameVersion(instance, context);
            resolvedGame = fallbackGame;
            return EvilHopEffectDynamicSync.UsesLegacyAnimationTableSoundEffect(fallbackGame)
                ? EffectDataSubtypeScope.LegacySound
                : EffectDataSubtypeScope.SoundGroup;
        }

        return EffectDataSubtypeScope.Unscoped;
    }

    private static bool TryResolveGameFromItem(object item, out GameVersion game)
    {
        if (item is DynamicTypeDescriptor dtd && dtd.FormatProfile != null)
        {
            game = dtd.FormatProfile.Game;
            return true;
        }

        object target = MultiTargetEditorHelper.UnwrapSingle(item);
        if (target is AssetHost host)
        {
            game = host.Game;
            return true;
        }

        if (target is GenericAssetDataContainer container)
        {
            game = container.game;
            return true;
        }

        if (target is ILinkContextProvider instanceContextProvider)
        {
            game = instanceContextProvider.GetLinkEditContext(null).Game;
            return true;
        }

        game = default;
        return false;
    }

    private static bool HasFallbackGameSource(object instance, IServiceProvider provider)
    {
        object target = MultiTargetEditorHelper.UnwrapTarget(instance);
        if (target is AssetHost or GenericAssetDataContainer or ILinkContextProvider)
            return true;

        return provider?.GetService(typeof(ILinkContextProvider)) is ILinkContextProvider;
    }
}
