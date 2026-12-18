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
    public static string Serialize(IReadOnlyList<Vector3> vertices, IReadOnlyList<WireframeEdge> edges)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(edges);

        var sb = new StringBuilder();
        sb.AppendLine("# Created by Industrial Park");
        sb.AppendLine();
        foreach (var v in vertices)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"v {v.X} {v.Y} {v.Z}"));
        sb.AppendLine();
        sb.AppendLine("o wireframe_01");
        foreach (var e in edges)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"l {e.Start + 1} {e.End + 1}"));

        return sb.ToString();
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

            string[] tokens = rawLine.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
                continue;

            string keyword = tokens[0];
            if (keyword == "v" && tokens.Length >= 4)
            {
                float x = float.Parse(tokens[1], CultureInfo.InvariantCulture);
                float y = float.Parse(tokens[2], CultureInfo.InvariantCulture);
                float z = float.Parse(tokens[3], CultureInfo.InvariantCulture);
                vertices.Add(new Vector3(x, y, z));
            }
            else if (keyword == "f" && tokens.Length >= 3)
            {
                int faceVertexCount = tokens.Length - 1;
                for (int i = 1; i < tokens.Length - 1; i++)
                    edges.Add(new WireframeEdge(
                        ParseVertexIndex(tokens[i], vertices.Count),
                        ParseVertexIndex(tokens[i + 1], vertices.Count)));

                if (faceVertexCount >= 3)
                    edges.Add(new WireframeEdge(
                        ParseVertexIndex(tokens[^1], vertices.Count),
                        ParseVertexIndex(tokens[1], vertices.Count)));
            }
            else if (keyword == "l" && tokens.Length >= 3)
            {
                for (int i = 1; i < tokens.Length - 1; i++)
                    edges.Add(new WireframeEdge(
                        ParseVertexIndex(tokens[i], vertices.Count),
                        ParseVertexIndex(tokens[i + 1], vertices.Count)));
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

        string objText = Serialize(snapshot.Vertices, snapshot.Edges);
        cancellationToken.ThrowIfCancellationRequested();
        File.WriteAllText(filePath, objText);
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

    private static ushort ParseVertexIndex(string token, int vertexCount)
    {
        int slashIndex = token.IndexOf('/');
        ReadOnlySpan<char> indexSpan = slashIndex >= 0 ? token.AsSpan(0, slashIndex) : token.AsSpan();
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
