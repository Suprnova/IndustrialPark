using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Threading;
using NumericsVector4 = System.Numerics.Vector4;

namespace IndustrialPark.Assets;

public static class RenderWareVertexColorService
{
    private static Func<NumericsVector4, NumericsVector4> AdaptColorTransform(Func<Vector4, Vector4> getColor) =>
        oldColor =>
        {
            Vector4 result = getColor(new Vector4(oldColor.X, oldColor.Y, oldColor.Z, oldColor.W));
            return new NumericsVector4(result.X, result.Y, result.Z, result.W);
        };

    public static (byte[] Data, RWVersion RenderWareVersion) ApplyVertexColorsData(
        byte[] data,
        Func<Vector4, Vector4> getColor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(getColor);
        return RenderWareModelSectionUtility.ApplyVertexColors(data, AdaptColorTransform(getColor), cancellationToken);
    }

    public static void ApplyVertexColors(NativeDataGC nativeData, Func<Vector4, Vector4> getColor)
    {
        if (nativeData?.attr == null || getColor == null)
            return;

        RenderWareModelSectionUtility.ApplyVertexColors(nativeData, AdaptColorTransform(getColor));
    }

    public static void ApplyVertexColors(NativeDataPS2 nativeData, Func<Vector4, Vector4> getColor)
    {
        if (nativeData?.Batches == null || getColor == null)
            return;

        RenderWareModelSectionUtility.ApplyVertexColors(nativeData, AdaptColorTransform(getColor));
    }

    public static void ApplyVertexColors(Geometry_000F geometry, Func<Vector4, Vector4> getColor)
    {
        if (geometry?.geometryStruct?.vertexColors == null || getColor == null)
            return;

        RenderWareModelSectionUtility.ApplyVertexColors(geometry, AdaptColorTransform(getColor));
    }
}
