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
                int vertexCount = tokens.Length - 1;
                for (int i = 1; i < tokens.Length - 1; i++)
                    edges.Add(new WireframeEdge(ParseVertexIndex(tokens[i]), ParseVertexIndex(tokens[i + 1])));

                if (vertexCount >= 3)
                    edges.Add(new WireframeEdge(ParseVertexIndex(tokens[^1]), ParseVertexIndex(tokens[1])));
            }
            else if (keyword == "l" && tokens.Length >= 3)
            {
                for (int i = 1; i < tokens.Length - 1; i++)
                    edges.Add(new WireframeEdge(ParseVertexIndex(tokens[i]), ParseVertexIndex(tokens[i + 1])));
            }
        }

        return new WireframeObjData(vertices, edges);
    }

    public static WireframeExportSnapshot CaptureExportSnapshot(AssetHost host)
    {
        if (host?.LegacyAsset is AssetWIRE legacyWire)
        {
            var sourcePoints = legacyWire.Points ?? Array.Empty<WireVector>();
            var vertices = new Vector3[sourcePoints.Length];
            for (int i = 0; i < sourcePoints.Length; i++)
                vertices[i] = new Vector3(sourcePoints[i].X, sourcePoints[i].Y, sourcePoints[i].Z);

            var sourceLines = legacyWire.Lines ?? Array.Empty<Line>();
            var edges = new WireframeEdge[sourceLines.Length];
            for (int i = 0; i < sourceLines.Length; i++)
                edges[i] = new WireframeEdge(sourceLines[i].Vertex0, sourceLines[i].Vertex1);

            return new WireframeExportSnapshot(vertices, edges);
        }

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

        if (host.LegacyAsset is AssetWIRE legacyWire)
        {
            var points = new WireVector[parsed.Vertices.Count];
            for (int i = 0; i < parsed.Vertices.Count; i++)
            {
                var v = parsed.Vertices[i];
                points[i] = new WireVector(v.X, v.Y, v.Z);
            }

            var lines = new Line[parsed.Edges.Count];
            for (int i = 0; i < parsed.Edges.Count; i++)
            {
                var e = parsed.Edges[i];
                lines[i] = new Line(e.Start, e.End);
            }

            legacyWire.Points = points;
            legacyWire.Lines = lines;
            return;
        }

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
        if (host?.LegacyAsset is not AssetWIRE && host?.EvilHopAsset is not EvilWireframeAsset)
            return;

        ApplyParsed(host, ParseFromFile(filePath));
    }

    private static ushort ParseVertexIndex(string token)
    {
        int slashIndex = token.IndexOf('/');
        ReadOnlySpan<char> indexSpan = slashIndex >= 0 ? token.AsSpan(0, slashIndex) : token.AsSpan();
        return (ushort)(ushort.Parse(indexSpan, CultureInfo.InvariantCulture) - 1);
    }
}
