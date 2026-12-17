using IndustrialPark.Archives;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

namespace IndustrialPark.Assets
{
    public class HexUIntTypeConverter : TypeConverter
    {
        public static bool Legacy;

        public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType)
        {
            return sourceType == typeof(string);
        }

        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            if (value is string s)
            {
                AssetID parsed = Legacy ? new AssetID(Convert.ToUInt32(s, 16)) : AssetIDFromString(s);
                if (context?.PropertyDescriptor?.PropertyType == typeof(AssetId))
                    return new AssetId((uint)parsed);
                return parsed;
            }

            return base.ConvertFrom(context, culture, value);
        }

        public static AssetID AssetIDFromString(string s)
        {
            if (s.StartsWith("0x", StringComparison.CurrentCultureIgnoreCase))
                return Convert.ToUInt32(s, 16);

            if (s.StartsWith("[") && s.EndsWith("]"))
            {
                try
                {
                    var assets = JsonConvert.DeserializeObject<List<AssetClipboard>>(s);
                    return assets[0].AHDR.assetID;
                }
                catch { }
            }

            return new AssetID(s);
        }

        public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType)
        {
            return destinationType == typeof(AssetID) || destinationType == typeof(AssetId) || destinationType == typeof(string);
        }

        public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
        {
            if (destinationType == typeof(string) && value != null)
            {
                if (value is AssetID assetID)
                    return StringFromAssetID(assetID);
                if (value is AssetId evilHopAssetId)
                    return StringFromAssetID(new AssetID(evilHopAssetId.Value));
            }

            return base.ConvertTo(context, culture, value, destinationType);
        }

        public static string StringFromAssetID(AssetID value, IArchiveContext archiveContext = null)
        {
            if (Legacy)
                return value.ToString("X8");

            var context = archiveContext ?? AssetServices.ArchiveContext;
            return context != null ? context.GetAssetName(value) : $"0x{(uint)value:X8}";
        }
    }

    public class AssetIdHexUIntTypeConverter : HexUIntTypeConverter
    {
        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            object converted = base.ConvertFrom(context, culture, value);
            if (converted is AssetID assetID)
                return new AssetId((uint)assetID);
            return converted;
        }
    }
}