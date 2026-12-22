using System;
using System.ComponentModel;
using System.Globalization;

namespace IndustrialPark.Assets
{
    public class HexByteTypeConverter : TypeConverter
    {
        public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType)
        {
            return sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);
        }

        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            if (value is string s)
            {
                string hex = s.Trim();
                if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    hex = hex[2..];

                if (byte.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte result))
                    return new AssetByte(result);

                throw new FormatException($"Cannot convert '{s}' to {nameof(AssetByte)}. Expected a two-digit hex byte.");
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

                if (value is AssetByte valueAssetByte)
                    return ((byte)valueAssetByte).ToString("X2", CultureInfo.InvariantCulture);
                if (value is byte valueByte)
                    return valueByte.ToString("X2", CultureInfo.InvariantCulture);
                if (value is ushort valueUshort)
                    return valueUshort.ToString("X2", CultureInfo.InvariantCulture);
                if (value is uint valueUint)
                    return valueUint.ToString("X2", CultureInfo.InvariantCulture);
            }

            return base.ConvertTo(context, culture, value, destinationType);
        }
    }
}