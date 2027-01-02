using SharpDX;
using System;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow.Other;

internal static class ViewConfigValueMapper
{
    public const decimal MinDrawDistance = (decimal)SharpCamera.MIN_FAR_PLANE;
    public const decimal MaxDrawDistance = (decimal)SharpCamera.MAX_FAR_PLANE;
    public const decimal MinFieldOfViewDegrees = 0.0001m;
    public const decimal MaxFieldOfViewDegrees = 179.9999m;
    public const decimal MinGridSize = 0.0001m;
    public const decimal MinSpeed = 0.0001m;

    public static decimal ToClampedDecimal(float value, decimal min, decimal max, float fallback = 0f)
    {
        if (min > max)
            (min, max) = (max, min);

        float effective = float.IsFinite(value)
            ? value
            : (float.IsFinite(fallback) ? fallback : 0f);

        double asDouble = effective;
        if (asDouble <= (double)min)
            return min;
        if (asDouble >= (double)max)
            return max;

        decimal converted;
        try
        {
            converted = (decimal)effective;
        }
        catch (OverflowException)
        {
            return effective < 0f ? min : max;
        }

        if (converted < min)
            return min;
        if (converted > max)
            return max;
        return converted;
    }

    public static decimal MapFieldOfViewDegrees(
        float fovRadians,
        decimal min = MinFieldOfViewDegrees,
        decimal max = MaxFieldOfViewDegrees)
    {
        float fovDegrees = float.IsFinite(fovRadians)
            ? MathUtil.RadiansToDegrees(fovRadians)
            : SharpCamera.DEFAULT_FOV;

        return ToClampedDecimal(fovDegrees, min, max, SharpCamera.DEFAULT_FOV);
    }

    public static decimal MapDrawDistance(
        float farPlane,
        decimal min = MinDrawDistance,
        decimal max = MaxDrawDistance)
    {
        return ToClampedDecimal(farPlane, min, max, SharpCamera.DEFAULT_FAR_PLANE);
    }

    public static decimal MapGridSize(
        float gridSize,
        decimal min = MinGridSize,
        decimal max = decimal.MaxValue)
    {
        return ToClampedDecimal(gridSize, min, max, 1f);
    }
}
