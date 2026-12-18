using System;
using System.Collections;
using System.ComponentModel;
using System.Globalization;

namespace IndustrialPark;

public class EvilHopExpandableObjectConverter : ExpandableObjectConverter
{
    public override bool GetPropertiesSupported(ITypeDescriptorContext context) => true;

    public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes)
    {
        if (value == null)
            return PropertyDescriptorCollection.Empty;

        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(value.GetType());
        return TypeDescriptor.GetProperties(value, attributes);
    }

    public override bool GetCreateInstanceSupported(ITypeDescriptorContext context)
    {
        Type targetType = GetTargetType(context);
        return targetType != null && targetType.IsValueType;
    }

    public override object CreateInstance(ITypeDescriptorContext context, IDictionary propertyValues)
    {
        ArgumentNullException.ThrowIfNull(propertyValues);

        Type targetType = GetTargetType(context);
        if (targetType == null || !targetType.IsValueType)
            return base.CreateInstance(context, propertyValues);

        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(targetType);
        object instance = Activator.CreateInstance(targetType);
        PropertyDescriptorCollection props = TypeDescriptor.GetProperties(targetType);
        foreach (DictionaryEntry entry in propertyValues)
        {
            if (entry.Key is string propName)
            {
                PropertyDescriptor prop = props[propName];
                if (prop != null && !prop.IsReadOnly)
                    prop.SetValue(instance, entry.Value);
            }
        }

        return instance;
    }

    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(string) && value == null)
            return "(null)";

        return base.ConvertTo(context, culture, value, destinationType);
    }

    private static Type GetTargetType(ITypeDescriptorContext context)
    {
        Type propType = context?.PropertyDescriptor?.PropertyType;
        return propType != null ? (Nullable.GetUnderlyingType(propType) ?? propType) : null;
    }
}
