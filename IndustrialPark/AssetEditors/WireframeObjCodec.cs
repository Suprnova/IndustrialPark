using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using System.Threading;
using EvilWireframeAsset = EvilHop.Assets.WireframeAsset;

namespace IndustrialPark.ArchiveEditors;

public readonly record struct WireframeEdge(ushort Start, ushort End);

public readonly record struct WireframeObjData(
    IReadOnlyList<Vector3> Vertices,
    IReadOnlyList<WireframeEdge> Edges);

public sealed record ParsedWireframeObj(
    IReadOnlyList<Vector3> Vertices,
    IReadOnlyList<WireframeEdge> Edges);

public sealed record WireframeExportSnapshot(
    IReadOnlyList<Vector3> Vertices,
    IReadOnlyList<WireframeEdge> Edges);

public static class WireframeObjCodec
{
    private const int ExportStreamBufferSize = 16384;
    private const int CancellationCheckMask = 0x3FF;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public static string Serialize(IReadOnlyList<Vector3> vertices, IReadOnlyList<WireframeEdge> edges)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(edges);

        long estimatedCapacity = 64L + (long)vertices.Count * 36L + (long)edges.Count * 16L;
        var sb = new StringBuilder((int)Math.Min(estimatedCapacity, int.MaxValue));
        Span<char> lineBuffer = stackalloc char[128];

        sb.AppendLine("# Created by Industrial Park");
        sb.AppendLine();
        for (int i = 0; i < vertices.Count; i++)
        {
            int written = FormatVertexLine(vertices[i], lineBuffer);
            sb.Append(lineBuffer[..written]);
            sb.AppendLine();
        }
        sb.AppendLine();
        sb.AppendLine("o wireframe_01");
        for (int i = 0; i < edges.Count; i++)
        {
            int written = FormatEdgeLine(edges[i], lineBuffer);
            sb.Append(lineBuffer[..written]);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    internal static void WriteTo(
        TextWriter writer,
        IReadOnlyList<Vector3> vertices,
        IReadOnlyList<WireframeEdge> edges,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(edges);
        cancellationToken.ThrowIfCancellationRequested();

        Span<char> lineBuffer = stackalloc char[128];

        writer.WriteLine("# Created by Industrial Park");
        writer.WriteLine();
        for (int i = 0; i < vertices.Count; i++)
        {
            if ((i & CancellationCheckMask) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            int written = FormatVertexLine(vertices[i], lineBuffer);
            writer.WriteLine(lineBuffer[..written]);
        }
        writer.WriteLine();
        writer.WriteLine("o wireframe_01");
        for (int i = 0; i < edges.Count; i++)
        {
            if ((i & CancellationCheckMask) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            int written = FormatEdgeLine(edges[i], lineBuffer);
            writer.WriteLine(lineBuffer[..written]);
        }
    }

    public static WireframeObjData Parse(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var vertices = new List<Vector3>();
        var edges = new List<WireframeEdge>();

        foreach (string rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                continue;

            ReadOnlySpan<char> line = rawLine.AsSpan();
            int pos = 0;
            if (!TryReadNextToken(line, ref pos, out ReadOnlySpan<char> keyword))
                continue;

            if (keyword.SequenceEqual("v"))
            {
                if (TryReadNextToken(line, ref pos, out ReadOnlySpan<char> xToken) &&
                    TryReadNextToken(line, ref pos, out ReadOnlySpan<char> yToken) &&
                    TryReadNextToken(line, ref pos, out ReadOnlySpan<char> zToken))
                {
                    float x = float.Parse(xToken, CultureInfo.InvariantCulture);
                    float y = float.Parse(yToken, CultureInfo.InvariantCulture);
                    float z = float.Parse(zToken, CultureInfo.InvariantCulture);
                    vertices.Add(new Vector3(x, y, z));
                }
            }
            else if (keyword.SequenceEqual("f"))
            {
                if (TryReadNextToken(line, ref pos, out ReadOnlySpan<char> firstToken) &&
                    TryReadNextToken(line, ref pos, out ReadOnlySpan<char> secondToken))
                {
                    ushort firstIndex = ParseVertexIndex(firstToken, vertices.Count);
                    ushort prevIndex = ParseVertexIndex(secondToken, vertices.Count);
                    edges.Add(new WireframeEdge(firstIndex, prevIndex));

                    int faceVertexCount = 2;
                    while (TryReadNextToken(line, ref pos, out ReadOnlySpan<char> nextToken))
                    {
                        ushort nextIndex = ParseVertexIndex(nextToken, vertices.Count);
                        edges.Add(new WireframeEdge(prevIndex, nextIndex));
                        prevIndex = nextIndex;
                        faceVertexCount++;
                    }

                    if (faceVertexCount >= 3)
                        edges.Add(new WireframeEdge(prevIndex, firstIndex));
                }
            }
            else if (keyword.SequenceEqual("l"))
            {
                if (TryReadNextToken(line, ref pos, out ReadOnlySpan<char> firstToken) &&
                    TryReadNextToken(line, ref pos, out ReadOnlySpan<char> secondToken))
                {
                    ushort prevIndex = ParseVertexIndex(firstToken, vertices.Count);
                    ushort nextIndex = ParseVertexIndex(secondToken, vertices.Count);
                    edges.Add(new WireframeEdge(prevIndex, nextIndex));
                    prevIndex = nextIndex;

                    while (TryReadNextToken(line, ref pos, out ReadOnlySpan<char> token))
                    {
                        nextIndex = ParseVertexIndex(token, vertices.Count);
                        edges.Add(new WireframeEdge(prevIndex, nextIndex));
                        prevIndex = nextIndex;
                    }
                }
            }
        }

        return new WireframeObjData(vertices, edges);
    }

    public static WireframeExportSnapshot CaptureExportSnapshot(AssetHost host)
    {
        if (host?.EvilHopAsset is EvilWireframeAsset evilWire)
        {
            var vertices = new Vector3[evilWire.Vertices.Count];
            for (int i = 0; i < evilWire.Vertices.Count; i++)
                vertices[i] = evilWire.Vertices[i];

            var edges = new WireframeEdge[evilWire.Lines.Count];
            for (int i = 0; i < evilWire.Lines.Count; i++)
                edges[i] = new WireframeEdge(evilWire.Lines[i].Start, evilWire.Lines[i].End);

            return new WireframeExportSnapshot(vertices, edges);
        }

        return null;
    }

    public static void ExportToFile(WireframeExportSnapshot snapshot, string filePath, CancellationToken cancellationToken = default)
    {
        if (snapshot == null)
            return;

        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        cancellationToken.ThrowIfCancellationRequested();

        using var writer = new StreamWriter(filePath, append: false, encoding: Utf8NoBom, bufferSize: ExportStreamBufferSize);
        WriteTo(writer, snapshot.Vertices, snapshot.Edges, cancellationToken);
    }

    public static void ExportToFile(AssetHost host, string filePath)
    {
        var snapshot = CaptureExportSnapshot(host);
        if (snapshot == null)
            return;

        ExportToFile(snapshot, filePath);
    }

    public static ParsedWireframeObj ParseFromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        WireframeObjData parsed = Parse(File.ReadLines(filePath));
        return new ParsedWireframeObj(parsed.Vertices, parsed.Edges);
    }

    public static void ApplyParsed(AssetHost host, ParsedWireframeObj parsed)
    {
        if (host == null || parsed == null)
            return;

        if (host.EvilHopAsset is not EvilWireframeAsset evilWire)
            return;

        evilWire.Vertices.Clear();
        foreach (var vertex in parsed.Vertices)
            evilWire.Vertices.Add(vertex);

        evilWire.Lines.Clear();
        foreach (var edge in parsed.Edges)
            evilWire.Lines.Add(new EvilWireframeAsset.Line(edge.Start, edge.End));
    }

    public static void ImportFromFile(AssetHost host, string filePath)
    {
        if (host?.EvilHopAsset is not EvilWireframeAsset)
            return;

        ApplyParsed(host, ParseFromFile(filePath));
    }

    private static int FormatVertexLine(Vector3 v, Span<char> buffer)
    {
        int pos = 0;
        buffer[pos++] = 'v';
        buffer[pos++] = ' ';
        v.X.TryFormat(buffer[pos..], out int written, default, CultureInfo.InvariantCulture);
        pos += written;
        buffer[pos++] = ' ';
        v.Y.TryFormat(buffer[pos..], out written, default, CultureInfo.InvariantCulture);
        pos += written;
        buffer[pos++] = ' ';
        v.Z.TryFormat(buffer[pos..], out written, default, CultureInfo.InvariantCulture);
        pos += written;
        return pos;
    }

    private static int FormatEdgeLine(WireframeEdge e, Span<char> buffer)
    {
        int pos = 0;
        buffer[pos++] = 'l';
        buffer[pos++] = ' ';
        (e.Start + 1).TryFormat(buffer[pos..], out int written, default, CultureInfo.InvariantCulture);
        pos += written;
        buffer[pos++] = ' ';
        (e.End + 1).TryFormat(buffer[pos..], out written, default, CultureInfo.InvariantCulture);
        pos += written;
        return pos;
    }

    private static bool TryReadNextToken(ReadOnlySpan<char> line, ref int index, out ReadOnlySpan<char> token)
    {
        int length = line.Length;
        while (index < length && char.IsWhiteSpace(line[index]))
            index++;

        if (index >= length)
        {
            token = default;
            return false;
        }

        int start = index;
        while (index < length && !char.IsWhiteSpace(line[index]))
            index++;

        token = line[start..index];
        return true;
    }

    private static ushort ParseVertexIndex(ReadOnlySpan<char> token, int vertexCount)
    {
        int slashIndex = token.IndexOf('/');
        ReadOnlySpan<char> indexSpan = slashIndex >= 0 ? token[..slashIndex] : token;
        if (!int.TryParse(indexSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rawIndex))
        {
            throw new InvalidDataException(
                $"Invalid OBJ vertex index '{token}' (vertex count: {vertexCount}).");
        }

        if (rawIndex == 0)
        {
            throw new InvalidDataException(
                $"OBJ vertex index '{token}' cannot be 0 (vertex count: {vertexCount}).");
        }

        long resolvedIndex = rawIndex > 0
            ? (long)rawIndex - 1
            : (long)vertexCount + rawIndex;

        if (resolvedIndex < 0 || resolvedIndex >= vertexCount || resolvedIndex > ushort.MaxValue)
        {
            throw new InvalidDataException(
                $"OBJ vertex index '{token}' resolves to {resolvedIndex}, which is out of range for vertex count {vertexCount} (max supported index: {ushort.MaxValue}).");
        }

        return (ushort)resolvedIndex;
    }
}
