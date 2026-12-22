using System;
using System.ComponentModel;
using System.Globalization;

namespace IndustrialPark.Assets
{
    public class AssetSingleTypeConverter : TypeConverter
    {
        public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType)
        {
            return sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);
        }

        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            if (value is string s)
            {
                if (string.IsNullOrWhiteSpace(s))
                    return new AssetSingle(0);
                CultureInfo formatProvider = culture ?? CultureInfo.CurrentCulture;
                if (float.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, formatProvider, out float result))
                    return new AssetSingle(result);
                throw new FormatException($"Cannot convert '{s}' to {nameof(AssetSingle)}.");
            }

            return base.ConvertFrom(context, culture, value);
        }

        public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType)
        {
            return destinationType == typeof(string) || base.CanConvertTo(context, destinationType);
        }

        public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
        {
            if (destinationType == typeof(string))
            {
                if (value == null)
                    return string.Empty;

                CultureInfo formatProvider = culture ?? CultureInfo.CurrentCulture;
                if (value is AssetSingle assetSingle)
                    return ((float)assetSingle).ToString("0.0######", formatProvider);
                if (value is float floatValue)
                    return floatValue.ToString("0.0######", formatProvider);
            }

            return base.ConvertTo(context, culture, value, destinationType);
        }
    }
}