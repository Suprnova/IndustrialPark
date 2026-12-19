using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Models;

/// <summary>
/// Low-allocation Span&lt;char&gt; OBJ and MTL text formatting helpers.
/// </summary>
internal static class ObjTextFormatter
{
    private const int DefaultBufferLength = 128;

    internal static void WriteVector3Line(TextWriter objWriter, ReadOnlySpan<char> prefix, Vertex3 v)
    {
        Span<char> buffer = stackalloc char[DefaultBufferLength];
        WriteVector3Line(objWriter, prefix, v, buffer);
    }

    internal static void WriteVector3Line(TextWriter objWriter, ReadOnlySpan<char> prefix, Vertex3 v, Span<char> buffer)
    {
        if (TryFormatVector3Line(buffer, prefix, v, out int pos))
        {
            objWriter.WriteLine(buffer.Slice(0, pos));
            return;
        }

        objWriter.WriteLine(
            prefix.ToString()
            + v.X.ToString(CultureInfo.InvariantCulture) + " "
            + v.Y.ToString(CultureInfo.InvariantCulture) + " "
            + v.Z.ToString(CultureInfo.InvariantCulture));
    }

    internal static void WriteUvLine(TextWriter objWriter, float u, float v)
    {
        Span<char> buffer = stackalloc char[DefaultBufferLength];
        WriteUvLine(objWriter, u, v, buffer);
    }

    internal static void WriteUvLine(TextWriter objWriter, Vertex2 uv, bool flipUVs) =>
        WriteUvLine(objWriter, uv.X, flipUVs ? -uv.Y : uv.Y);

    internal static void WriteUvLine(TextWriter objWriter, float u, float v, Span<char> buffer)
    {
        if (TryFormatUvLine(buffer, u, v, out int pos))
        {
            objWriter.WriteLine(buffer.Slice(0, pos));
            return;
        }

        objWriter.WriteLine(
            "vt "
            + u.ToString(CultureInfo.InvariantCulture) + " "
            + v.ToString(CultureInfo.InvariantCulture));
    }

    internal static void WriteColorLine(TextWriter objWriter, Color c)
    {
        Span<char> buffer = stackalloc char[DefaultBufferLength];
        WriteColorLine(objWriter, c, buffer);
    }

    internal static void WriteColorLine(TextWriter objWriter, Color c, Span<char> buffer)
    {
        if (TryFormatColorLine(buffer, c, out int pos))
        {
            objWriter.WriteLine(buffer.Slice(0, pos));
            return;
        }

        objWriter.WriteLine(
            "vc "
            + c.R.ToString(CultureInfo.InvariantCulture) + " "
            + c.G.ToString(CultureInfo.InvariantCulture) + " "
            + c.B.ToString(CultureInfo.InvariantCulture) + " "
            + c.A.ToString(CultureInfo.InvariantCulture));
    }

    internal static void WriteFaceLine(TextWriter objWriter, int vertex1, int vertex2, int vertex3)
    {
        Span<char> buffer = stackalloc char[DefaultBufferLength];
        WriteFaceLine(objWriter, vertex1, vertex2, vertex3, buffer);
    }

    internal static void WriteFaceLine(TextWriter objWriter, int vertex1, int vertex2, int vertex3, Span<char> buffer)
    {
        if (TryFormatFaceLine(buffer, vertex1, vertex2, vertex3, out int pos))
        {
            objWriter.WriteLine(buffer.Slice(0, pos));
            return;
        }

        string v1 = vertex1.ToString(CultureInfo.InvariantCulture);
        string v2 = vertex2.ToString(CultureInfo.InvariantCulture);
        string v3 = vertex3.ToString(CultureInfo.InvariantCulture);
        objWriter.WriteLine("f "
            + v1 + "/" + v1 + "/" + v1 + " "
            + v2 + "/" + v2 + "/" + v2 + " "
            + v3 + "/" + v3 + "/" + v3);
    }

    internal static bool TryFormatVector3Line(Span<char> buffer, ReadOnlySpan<char> prefix, Vertex3 v, out int written)
    {
        int pos = 0;
        if (TryAppendSpan(buffer, ref pos, prefix)
            && TryAppendFormatted(buffer, ref pos, v.X)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, v.Y)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, v.Z))
        {
            written = pos;
            return true;
        }

        written = 0;
        return false;
    }

    internal static bool TryFormatUvLine(Span<char> buffer, float u, float v, out int written)
    {
        int pos = 0;
        if (TryAppendSpan(buffer, ref pos, "vt ")
            && TryAppendFormatted(buffer, ref pos, u)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, v))
        {
            written = pos;
            return true;
        }

        written = 0;
        return false;
    }

    internal static bool TryFormatColorLine(Span<char> buffer, Color c, out int written)
    {
        int pos = 0;
        if (TryAppendSpan(buffer, ref pos, "vc ")
            && TryAppendFormatted(buffer, ref pos, c.R)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, c.G)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, c.B)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, c.A))
        {
            written = pos;
            return true;
        }

        written = 0;
        return false;
    }

    internal static bool TryFormatFaceLine(Span<char> buffer, int vertex1, int vertex2, int vertex3, out int written)
    {
        int pos = 0;
        if (TryAppendSpan(buffer, ref pos, "f ")
            && TryAppendFaceTriplet(buffer, ref pos, vertex1)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFaceTriplet(buffer, ref pos, vertex2)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFaceTriplet(buffer, ref pos, vertex3))
        {
            written = pos;
            return true;
        }

        written = 0;
        return false;
    }

    internal static void WriteMaterialLib(MaterialList_0008 materialList, TextWriter mtlWriter)
    {
        mtlWriter.WriteLine("# Exported by Industrial Park");

        Material_0007[] materials = materialList?.materialList;
        if (materials == null)
            return;

        for (int i = 0; i < materials.Length; i++)
        {
            string materialName = AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(materials[i], out string diffuseTextureName)
                ? diffuseTextureName
                : "default";

            mtlWriter.WriteLine("newmtl " + materialName + "_m");
            mtlWriter.WriteLine("Ka 0.2 0.2 0.2");
            mtlWriter.WriteLine("Kd 0.8 0.8 0.8");
            mtlWriter.WriteLine("Ks 0 0 0");
            mtlWriter.WriteLine("Ns 10");
            mtlWriter.WriteLine("d 1.0");
            mtlWriter.WriteLine("illum 4");
            mtlWriter.WriteLine("map_Kd " + materialName + ".png");
            mtlWriter.WriteLine();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAppendSpan(Span<char> buffer, ref int pos, ReadOnlySpan<char> text)
    {
        if (pos + text.Length > buffer.Length)
            return false;

        text.CopyTo(buffer.Slice(pos));
        pos += text.Length;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAppendChar(Span<char> buffer, ref int pos, char value)
    {
        if (pos >= buffer.Length)
            return false;

        buffer[pos++] = value;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAppendFormatted<T>(Span<char> buffer, ref int pos, T value)
        where T : ISpanFormattable
    {
        if (!value.TryFormat(buffer.Slice(pos), out int written, default, CultureInfo.InvariantCulture))
            return false;

        pos += written;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAppendFaceTriplet(Span<char> buffer, ref int pos, int vertexIndex)
    {
        Span<char> num = stackalloc char[16];
        if (!vertexIndex.TryFormat(num, out int len, default, CultureInfo.InvariantCulture))
            return false;

        int required = (len * 3) + 2;
        if (pos + required > buffer.Length)
            return false;

        ReadOnlySpan<char> formatted = num.Slice(0, len);
        formatted.CopyTo(buffer.Slice(pos));
        pos += len;
        buffer[pos++] = '/';
        formatted.CopyTo(buffer.Slice(pos));
        pos += len;
        buffer[pos++] = '/';
        formatted.CopyTo(buffer.Slice(pos));
        pos += len;
        return true;
    }
}
