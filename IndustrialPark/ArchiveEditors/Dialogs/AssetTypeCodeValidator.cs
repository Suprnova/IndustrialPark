using System;
using System.Collections.Generic;
using System.Globalization;

namespace IndustrialPark.ArchiveEditors.Dialogs;

public static class AssetTypeCodeValidator
{
    private static readonly HashSet<string> KnownTypeCodes = CreateKnownTypeCodes();

    private static HashSet<string> CreateKnownTypeCodes()
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (AssetType assetType in Enum.GetValues<AssetType>())
            codes.Add(assetType.GetCode().Trim());
        return codes;
    }

    public static bool IsValidCustomTypeCode(string code, string originalCode = null)
    {
        if (code == null || code.Length < 1 || code.Length > 4)
            return false;

        foreach (char c in code)
        {
            if (c > byte.MaxValue)
                return false;
        }

        if (originalCode != null && code == originalCode)
            return true;

        if (string.IsNullOrWhiteSpace(code) || KnownTypeCodes.Contains(code.Trim()))
            return false;

        foreach (char c in code)
        {
            if (c < 32 || c > 126)
                return false;
        }

        return true;
    }

    public static bool TryParseHexUInt32(string text, out uint value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return false;
        }

        ReadOnlySpan<char> span = text.AsSpan().Trim();
        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            span = span[2..];

        if (span.IsEmpty)
        {
            value = 0;
            return false;
        }

        return uint.TryParse(span, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    public static bool TryParseHexInt32(string text, out int value)
    {
        if (TryParseHexUInt32(text, out uint parsed))
        {
            value = unchecked((int)parsed);
            return true;
        }

        value = 0;
        return false;
    }
}
