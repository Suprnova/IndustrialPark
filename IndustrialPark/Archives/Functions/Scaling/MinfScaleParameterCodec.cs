using SharpDX;
using System;
using System.Globalization;

namespace IndustrialPark.Archives;

internal static class MinfScaleParameterCodec
{
    internal static Vector3 ParseScaleVector(string paramValue)
    {
        if (string.IsNullOrWhiteSpace(paramValue))
            return Vector3.One;

        ReadOnlySpan<char> span = paramValue.AsSpan().Trim().Trim("{}");
        int firstComma = span.IndexOf(',');
        if (firstComma < 0)
            return Vector3.One;

        ReadOnlySpan<char> firstToken = span.Slice(0, firstComma);
        ReadOnlySpan<char> rest = span.Slice(firstComma + 1);
        int secondComma = rest.IndexOf(',');
        if (secondComma < 0)
            return Vector3.One;

        ReadOnlySpan<char> secondToken = rest.Slice(0, secondComma);
        ReadOnlySpan<char> afterSecond = rest.Slice(secondComma + 1);
        int thirdComma = afterSecond.IndexOf(',');
        ReadOnlySpan<char> thirdToken = thirdComma >= 0 ? afterSecond.Slice(0, thirdComma) : afterSecond;

        if (!TryParseFiniteFloat(firstToken, out float x) ||
            !TryParseFiniteFloat(secondToken, out float y) ||
            !TryParseFiniteFloat(thirdToken, out float z))
        {
            return Vector3.One;
        }

        return new Vector3(x, y, z);
    }

    internal static string FormatScaleVector(Vector3 value) =>
        string.Format(CultureInfo.InvariantCulture, "{{ {0:.0###########}, {1:.0###########}, {2:.0###########} }}", value.X, value.Y, value.Z);

    internal static bool IsFiniteVector(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool TryParseFiniteFloat(ReadOnlySpan<char> token, out float value) =>
        float.TryParse(token.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        float.IsFinite(value);
}
