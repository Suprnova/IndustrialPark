using System;
using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using System.Reflection;

namespace IndustrialPark;

internal sealed class VectorFieldPropertyDescriptor<TVector> : PropertyDescriptor
    where TVector : struct
{
    private readonly FieldInfo fieldInfo;
    private readonly Func<TVector, float> getter;

    public VectorFieldPropertyDescriptor(string fieldName, Func<TVector, float> getter)
        : base(fieldName, null)
    {
        fieldInfo = typeof(TVector).GetField(fieldName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new ArgumentException($"Field '{fieldName}' not found on {typeof(TVector).FullName}.", nameof(fieldName));
        this.getter = getter ?? throw new ArgumentNullException(nameof(getter));
    }

    public override Type ComponentType => typeof(TVector);
    public override bool IsReadOnly => false;
    public override Type PropertyType => typeof(float);

    public override bool CanResetValue(object component) => false;

    public override object GetValue(object component) =>
        component is TVector vector ? getter(vector) : 0f;

    public override void ResetValue(object component)
    {
    }

    public override void SetValue(object component, object value)
    {
        if (component == null)
            return;

        float floatValue = Convert.ToSingle(value, CultureInfo.InvariantCulture);
        fieldInfo.SetValue(component, floatValue);
    }

    public override bool ShouldSerializeValue(object component) => true;
}

internal static class VectorConverterHelpers
{
    public static float[] ParseComponents(string text, int expectedCount, string typeName)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException($"Cannot convert empty text to {typeName}. Expected {expectedCount} comma-separated float values.");

        string trimmed = text.Trim();
        if (trimmed.Length >= 2 &&
            ((trimmed[0] == '(' && trimmed[^1] == ')') ||
             (trimmed[0] == '<' && trimmed[^1] == '>')))
        {
            trimmed = trimmed[1..^1].Trim();
        }

        string[] parts = trimmed.Split(',');
        if (parts.Length != expectedCount)
            throw new FormatException($"Cannot convert '{text}' to {typeName}. Expected {expectedCount} comma-separated float values.");

        var values = new float[expectedCount];
        for (int i = 0; i < expectedCount; i++)
        {
            if (!float.TryParse(parts[i].Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out values[i]))
                throw new FormatException($"Cannot convert '{text}' to {typeName}. '{parts[i].Trim()}' is not a valid float.");
        }

        return values;
    }

    public static float GetFloatProperty(IDictionary propertyValues, string key, float fallback = 0f)
    {
        if (propertyValues == null || !propertyValues.Contains(key))
            return fallback;

        object raw = propertyValues[key];
        if (raw == null)
            return fallback;

        if (raw is float f)
            return f;

        return Convert.ToSingle(raw, CultureInfo.InvariantCulture);
    }

    public static PropertyDescriptorCollection FilterProperties(PropertyDescriptorCollection properties, Attribute[] attributes)
    {
        if (attributes == null || attributes.Length == 0)
            return properties;

        for (int i = 0; i < attributes.Length; i++)
        {
            if (attributes[i] is BrowsableAttribute browsable && !browsable.Browsable)
                return PropertyDescriptorCollection.Empty;
            if (attributes[i] is ReadOnlyAttribute readOnly && readOnly.IsReadOnly)
                return PropertyDescriptorCollection.Empty;
        }

        return properties;
    }
}

public sealed class Vector2TypeConverter : ExpandableObjectConverter
{
    private static readonly PropertyDescriptorCollection CachedProperties = new(
        [
            new VectorFieldPropertyDescriptor<Vector2>(nameof(Vector2.X), static v => v.X),
            new VectorFieldPropertyDescriptor<Vector2>(nameof(Vector2.Y), static v => v.Y)
        ],
        readOnly: true);

    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is string text)
        {
            float[] c = VectorConverterHelpers.ParseComponents(text, 2, nameof(Vector2));
            return new Vector2(c[0], c[1]);
        }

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

            if (value is Vector2 v)
                return string.Create(CultureInfo.InvariantCulture, $"{v.X}, {v.Y}");
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }

    public override bool GetPropertiesSupported(ITypeDescriptorContext context) => true;

    public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes) =>
        VectorConverterHelpers.FilterProperties(CachedProperties, attributes);

    public override bool GetCreateInstanceSupported(ITypeDescriptorContext context) => true;

    public override object CreateInstance(ITypeDescriptorContext context, IDictionary propertyValues)
    {
        ArgumentNullException.ThrowIfNull(propertyValues);
        return new Vector2(
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Vector2.X)),
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Vector2.Y)));
    }
}

public sealed class Vector3TypeConverter : ExpandableObjectConverter
{
    private static readonly PropertyDescriptorCollection CachedProperties = new(
        [
            new VectorFieldPropertyDescriptor<Vector3>(nameof(Vector3.X), static v => v.X),
            new VectorFieldPropertyDescriptor<Vector3>(nameof(Vector3.Y), static v => v.Y),
            new VectorFieldPropertyDescriptor<Vector3>(nameof(Vector3.Z), static v => v.Z)
        ],
        readOnly: true);

    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is string text)
        {
            float[] c = VectorConverterHelpers.ParseComponents(text, 3, nameof(Vector3));
            return new Vector3(c[0], c[1], c[2]);
        }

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

            if (value is Vector3 v)
                return string.Create(CultureInfo.InvariantCulture, $"{v.X}, {v.Y}, {v.Z}");
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }

    public override bool GetPropertiesSupported(ITypeDescriptorContext context) => true;

    public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes) =>
        VectorConverterHelpers.FilterProperties(CachedProperties, attributes);

    public override bool GetCreateInstanceSupported(ITypeDescriptorContext context) => true;

    public override object CreateInstance(ITypeDescriptorContext context, IDictionary propertyValues)
    {
        ArgumentNullException.ThrowIfNull(propertyValues);
        return new Vector3(
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Vector3.X)),
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Vector3.Y)),
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Vector3.Z)));
    }
}

public sealed class Vector4TypeConverter : ExpandableObjectConverter
{
    private static readonly PropertyDescriptorCollection CachedProperties = new(
        [
            new VectorFieldPropertyDescriptor<Vector4>(nameof(Vector4.X), static v => v.X),
            new VectorFieldPropertyDescriptor<Vector4>(nameof(Vector4.Y), static v => v.Y),
            new VectorFieldPropertyDescriptor<Vector4>(nameof(Vector4.Z), static v => v.Z),
            new VectorFieldPropertyDescriptor<Vector4>(nameof(Vector4.W), static v => v.W)
        ],
        readOnly: true);

    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is string text)
        {
            float[] c = VectorConverterHelpers.ParseComponents(text, 4, nameof(Vector4));
            return new Vector4(c[0], c[1], c[2], c[3]);
        }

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

            if (value is Vector4 v)
                return string.Create(CultureInfo.InvariantCulture, $"{v.X}, {v.Y}, {v.Z}, {v.W}");
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }

    public override bool GetPropertiesSupported(ITypeDescriptorContext context) => true;

    public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes) =>
        VectorConverterHelpers.FilterProperties(CachedProperties, attributes);

    public override bool GetCreateInstanceSupported(ITypeDescriptorContext context) => true;

    public override object CreateInstance(ITypeDescriptorContext context, IDictionary propertyValues)
    {
        ArgumentNullException.ThrowIfNull(propertyValues);
        return new Vector4(
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Vector4.X)),
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Vector4.Y)),
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Vector4.Z)),
            VectorConverterHelpers.GetFloatProperty(propertyValues, nameof(Vector4.W)));
    }
}
