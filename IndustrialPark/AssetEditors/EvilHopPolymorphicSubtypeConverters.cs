using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace IndustrialPark;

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
