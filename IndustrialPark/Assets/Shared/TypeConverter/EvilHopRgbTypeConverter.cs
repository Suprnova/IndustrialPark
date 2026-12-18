using EvilHop.Primitives;
using System;
using System.Collections;
using System.ComponentModel;
using System.Globalization;

namespace IndustrialPark.Assets.Colors;

public sealed class EvilHopRgbTypeConverter : ExpandableObjectConverter
{
    private static readonly string[] ChannelOrder = [nameof(Rgb.R), nameof(Rgb.G), nameof(Rgb.B)];

    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is string text)
            return Parse(text);

        return base.ConvertFrom(context, culture, value);
    }

    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(string))
        {
            if (value == null)
                return string.Empty;

            if (value is Rgb rgb)
                return string.Create(CultureInfo.InvariantCulture, $"{rgb.R}, {rgb.G}, {rgb.B}");
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }

    public override bool GetPropertiesSupported(ITypeDescriptorContext context) => true;

    public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes) =>
        TypeDescriptor.GetProperties(typeof(Rgb), attributes).Sort(ChannelOrder);

    public override bool GetCreateInstanceSupported(ITypeDescriptorContext context) => true;

    public override object CreateInstance(ITypeDescriptorContext context, IDictionary propertyValues)
    {
        ArgumentNullException.ThrowIfNull(propertyValues);
        return new Rgb(
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Rgb.R)),
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Rgb.G)),
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Rgb.B)));
    }

    private static Rgb Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException("Cannot convert empty text to Rgb. Expected hex RRGGBB or comma-separated floats 'R, G, B'.");

        string trimmed = text.Trim();
        if (trimmed.Contains(','))
        {
            float[] channels = VectorConverterHelpers.ParseComponents(trimmed, 3, nameof(Rgb));
            return new Rgb(channels[0], channels[1], channels[2]);
        }

        string hex = trimmed;
        if (hex.StartsWith('#'))
            hex = hex[1..];
        else if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            hex = hex[2..];

        if (hex.Length == 6 &&
            byte.TryParse(hex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(hex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(hex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return new Rgb(r / 255f, g / 255f, b / 255f);
        }

        throw new FormatException($"Cannot convert '{text}' to Rgb. Expected hex RRGGBB or comma-separated floats 'R, G, B'.");
    }
}
