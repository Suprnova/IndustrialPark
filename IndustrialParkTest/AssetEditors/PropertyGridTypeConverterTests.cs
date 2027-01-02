using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System;
using System.ComponentModel;
using System.Globalization;
using Xunit;

namespace IndustrialParkTest.AssetEditors;

public sealed class PropertyGridTypeConverterTests
{
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");
    private static readonly CultureInfo UsCulture = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void AssetSingleTypeConverter_ContractsNullSafetyCultureAndParsing()
    {
        var converter = new AssetSingleTypeConverter();

        Assert.True(converter.CanConvertFrom(typeof(string)));
        Assert.False(converter.CanConvertFrom(typeof(int)));
        Assert.True(converter.CanConvertTo(typeof(string)));
        Assert.False(converter.CanConvertTo(typeof(AssetSingle)));

        Assert.Equal(string.Empty, converter.ConvertTo(null, UsCulture, null, typeof(string)));
        Assert.Equal(string.Empty, converter.ConvertTo(null, null, null, typeof(string)));

        // Non-matching value types should delegate to base without throwing
        Assert.Equal("42", converter.ConvertTo(null, UsCulture, 42, typeof(string)));

        // AssetSingle and float formatting with explicit CultureInfo
        Assert.Equal("1.5", converter.ConvertTo(null, UsCulture, new AssetSingle(1.5f), typeof(string)));
        Assert.Equal("1,5", converter.ConvertTo(null, GermanCulture, new AssetSingle(1.5f), typeof(string)));
        Assert.Equal("2,25", converter.ConvertTo(null, GermanCulture, 2.25f, typeof(string)));
        Assert.Equal("0.0", converter.ConvertTo(null, UsCulture, new AssetSingle(0f), typeof(string)));

        // Culture-aware round-trips
        var parsedDe = Assert.IsType<AssetSingle>(converter.ConvertFrom(null, GermanCulture, "12,75"));
        Assert.Equal(12.75f, (float)parsedDe);
        Assert.Equal("12,75", converter.ConvertTo(null, GermanCulture, parsedDe, typeof(string)));

        var parsedUs = Assert.IsType<AssetSingle>(converter.ConvertFrom(null, UsCulture, "1,234.5"));
        Assert.Equal(1234.5f, (float)parsedUs);

        // Null culture falls back to CurrentCulture
        string expectedCurrent = 3.5f.ToString("0.0######", CultureInfo.CurrentCulture);
        Assert.Equal(expectedCurrent, converter.ConvertTo(null, null, new AssetSingle(3.5f), typeof(string)));
        Assert.Equal(new AssetSingle(3.5f), Assert.IsType<AssetSingle>(converter.ConvertFrom(null, null, expectedCurrent)));

        // Whitespace falls back to AssetSingle(0)
        Assert.Equal(new AssetSingle(0f), Assert.IsType<AssetSingle>(converter.ConvertFrom(null, UsCulture, "")));
        Assert.Equal(new AssetSingle(0f), Assert.IsType<AssetSingle>(converter.ConvertFrom(null, UsCulture, "   ")));

        // Invalid text throws FormatException
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "not-a-float"));
        Assert.Throws<NotSupportedException>(() => converter.ConvertFrom(null, UsCulture, 123));
    }

    [Fact]
    public void SingleTypeConverter_ContractsNullSafetyCultureAndParsing()
    {
        var converter = new SingleTypeConverter();

        Assert.True(converter.CanConvertFrom(typeof(string)));
        Assert.False(converter.CanConvertFrom(typeof(int)));
        Assert.True(converter.CanConvertTo(typeof(string)));
        Assert.False(converter.CanConvertTo(typeof(float)));

        Assert.Equal(string.Empty, converter.ConvertTo(null, UsCulture, null, typeof(string)));
        Assert.Equal(string.Empty, converter.ConvertTo(null, null, null, typeof(string)));

        // Non-matching value types should delegate to base instead of throwing InvalidCastException
        Assert.Equal("42", converter.ConvertTo(null, UsCulture, 42, typeof(string)));
        Assert.Equal("already-string", converter.ConvertTo(null, UsCulture, "already-string", typeof(string)));

        // Formatting with CultureInfo and 0.0##### precision
        Assert.Equal("1.123457", converter.ConvertTo(null, UsCulture, 1.1234567f, typeof(string)));
        Assert.Equal("1,5", converter.ConvertTo(null, GermanCulture, 1.5f, typeof(string)));
        Assert.Equal("0.0", converter.ConvertTo(null, UsCulture, 0f, typeof(string)));

        // Culture-aware round-trips
        float parsedDe = Assert.IsType<float>(converter.ConvertFrom(null, GermanCulture, "12,75"));
        Assert.Equal(12.75f, parsedDe);
        Assert.Equal("12,75", converter.ConvertTo(null, GermanCulture, parsedDe, typeof(string)));

        float parsedUs = Assert.IsType<float>(converter.ConvertFrom(null, UsCulture, "1,234.5"));
        Assert.Equal(1234.5f, parsedUs);

        // Null culture falls back to CurrentCulture
        string expectedCurrent = 3.5f.ToString("0.0#####", CultureInfo.CurrentCulture);
        Assert.Equal(expectedCurrent, converter.ConvertTo(null, null, 3.5f, typeof(string)));
        Assert.Equal(3.5f, Assert.IsType<float>(converter.ConvertFrom(null, null, expectedCurrent)));

        // Invalid text throws FormatException
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "not-a-float"));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, ""));
        Assert.Throws<NotSupportedException>(() => converter.ConvertFrom(null, UsCulture, 123));
    }

    [Fact]
    public void HexByteTypeConverter_ContractsNullSafetyAssetByteAndHexParsing()
    {
        var converter = new HexByteTypeConverter();

        Assert.True(converter.CanConvertFrom(typeof(string)));
        Assert.False(converter.CanConvertFrom(typeof(int)));
        Assert.True(converter.CanConvertTo(typeof(string)));
        Assert.False(converter.CanConvertTo(typeof(byte)));

        Assert.Equal(string.Empty, converter.ConvertTo(null, GermanCulture, null, typeof(string)));
        Assert.Equal(string.Empty, converter.ConvertTo(null, null, null, typeof(string)));

        // Formats AssetByte, byte, ushort, and uint as uppercase two-digit hex
        Assert.Equal("0A", converter.ConvertTo(null, GermanCulture, new AssetByte(0x0A), typeof(string)));
        Assert.Equal("FF", converter.ConvertTo(null, null, new AssetByte(0xFF), typeof(string)));
        Assert.Equal("05", converter.ConvertTo(null, GermanCulture, (byte)0x05, typeof(string)));
        Assert.Equal("0F", converter.ConvertTo(null, GermanCulture, (ushort)0x0F, typeof(string)));
        Assert.Equal("AB", converter.ConvertTo(null, GermanCulture, (uint)0xAB, typeof(string)));

        // Non-matching value types delegate to base
        Assert.Equal("other", converter.ConvertTo(null, UsCulture, "other", typeof(string)));

        // ConvertFrom trims whitespace and strips optional 0x/0X prefix
        Assert.Equal(new AssetByte(0x0A), Assert.IsType<AssetByte>(converter.ConvertFrom(null, GermanCulture, "0A")));
        Assert.Equal(new AssetByte(0x0A), Assert.IsType<AssetByte>(converter.ConvertFrom(null, null, "  0x0a  ")));
        Assert.Equal(new AssetByte(0xFF), Assert.IsType<AssetByte>(converter.ConvertFrom(null, UsCulture, "0XFF")));
        Assert.Equal(new AssetByte(0x00), Assert.IsType<AssetByte>(converter.ConvertFrom(null, UsCulture, "0")));

        // Invalid hex inputs throw FormatException
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, ""));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "   "));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "0x"));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "GG"));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "100"));
        Assert.Throws<NotSupportedException>(() => converter.ConvertFrom(null, UsCulture, 123));
    }

    [Fact]
    public void AssetColorAndConverter_ContractsNullSafetyAndStrictHexValidation()
    {
        var converter = new AssetColorTypeConverter();

        Assert.True(converter.CanConvertFrom(typeof(string)));
        Assert.False(converter.CanConvertFrom(typeof(int)));
        Assert.True(converter.CanConvertTo(typeof(string)));
        Assert.False(converter.CanConvertTo(typeof(AssetColor)));

        Assert.Equal(string.Empty, converter.ConvertTo(null, UsCulture, null, typeof(string)));
        Assert.Equal(string.Empty, converter.ConvertTo(null, null, null, typeof(string)));

        // Non-matching value types delegate to base
        Assert.Equal("42", converter.ConvertTo(null, UsCulture, 42, typeof(string)));

        // Valid RRGGBBAA with optional whitespace, #, or 0x prefix
        var plain = Assert.IsType<AssetColor>(converter.ConvertFrom(null, UsCulture, "12345678"));
        Assert.Equal((0x12, 0x34, 0x56, 0x78), (plain.R, plain.G, plain.B, plain.A));
        Assert.Equal("12345678", converter.ConvertTo(null, UsCulture, plain, typeof(string)));

        var hashPrefixed = Assert.IsType<AssetColor>(converter.ConvertFrom(null, GermanCulture, "  #aabbccdd  "));
        Assert.Equal((0xAA, 0xBB, 0xCC, 0xDD), (hashPrefixed.R, hashPrefixed.G, hashPrefixed.B, hashPrefixed.A));
        Assert.Equal("AABBCCDD", converter.ConvertTo(null, GermanCulture, hashPrefixed, typeof(string)));

        var hexPrefixed = new AssetColor(" 0X01020304 ");
        Assert.Equal((0x01, 0x02, 0x03, 0x04), (hexPrefixed.R, hexPrefixed.G, hexPrefixed.B, hexPrefixed.A));
        Assert.Equal("01020304", hexPrefixed.ToString());

        // Short, empty, too-long, and invalid hex strings throw FormatException (never ArgumentOutOfRangeException)
        Assert.Throws<FormatException>(() => new AssetColor((string)null));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, ""));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "   "));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "FF"));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "123456"));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "#123456"));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "0x123456"));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "123456789"));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "ZZZZZZZZ"));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, UsCulture, "1 234567"));
        Assert.Throws<NotSupportedException>(() => converter.ConvertFrom(null, UsCulture, 123));
    }
}
