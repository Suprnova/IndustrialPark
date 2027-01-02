using IndustrialPark.ArchiveEditors;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using System.Threading;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.Rendering;

public sealed class WireframeObjCodecTests
{
    [Fact]
    public void Serialize_ExportToFile_AndWriteTo_AreByteForByteIdentical_WithUtf8NoBomAndEnvironmentNewLine()
    {
        Vector3[] vertices =
        [
            new(-1.25f, 0.5f, 3.75f),
            new(0f, -0f, 1.25e-5f),
            new(float.MaxValue, float.MinValue, 123456.5f)
        ];
        WireframeEdge[] edges =
        [
            new(0, 1),
            new(1, 2),
            new(2, ushort.MaxValue)
        ];

        string expected = string.Join(
            Environment.NewLine,
            "# Created by Industrial Park",
            "",
            string.Create(CultureInfo.InvariantCulture, $"v {vertices[0].X} {vertices[0].Y} {vertices[0].Z}"),
            string.Create(CultureInfo.InvariantCulture, $"v {vertices[1].X} {vertices[1].Y} {vertices[1].Z}"),
            string.Create(CultureInfo.InvariantCulture, $"v {vertices[2].X} {vertices[2].Y} {vertices[2].Z}"),
            "",
            "o wireframe_01",
            "l 1 2",
            "l 2 3",
            "l 3 65536") + Environment.NewLine;

        string serialized = WireframeObjCodec.Serialize(vertices, edges);
        Assert.Equal(expected, serialized);

        using var stringWriter = new StringWriter(CultureInfo.InvariantCulture);
        WireframeObjCodec.WriteTo(stringWriter, vertices, edges, TestContext.Current.CancellationToken);
        Assert.Equal(expected, stringWriter.ToString());

        string tempPath = Path.Combine(Path.GetTempPath(), $"wire_parity_{Guid.NewGuid():N}.obj");
        try
        {
            var snapshot = new WireframeExportSnapshot(vertices, edges);
            WireframeObjCodec.ExportToFile(snapshot, tempPath, TestContext.Current.CancellationToken);

            byte[] actualBytes = File.ReadAllBytes(tempPath);
            byte[] expectedBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(expected);

            Assert.Equal(expectedBytes, actualBytes);
            // Verify UTF-8 without BOM
            Assert.False(
                actualBytes.Length >= 3 && actualBytes[0] == 0xEF && actualBytes[1] == 0xBB && actualBytes[2] == 0xBF,
                "ExportToFile should write UTF-8 without BOM to match File.WriteAllText.");
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void Serialize_AndExportToFile_EmptyGeometry_ProduceIdenticalHeaderOnlyOutput()
    {
        string expected = string.Join(
            Environment.NewLine,
            "# Created by Industrial Park",
            "",
            "",
            "o wireframe_01") + Environment.NewLine;

        string serialized = WireframeObjCodec.Serialize([], []);
        Assert.Equal(expected, serialized);

        string tempPath = Path.Combine(Path.GetTempPath(), $"wire_empty_{Guid.NewGuid():N}.obj");
        try
        {
            var snapshot = new WireframeExportSnapshot([], []);
            WireframeObjCodec.ExportToFile(snapshot, tempPath, TestContext.Current.CancellationToken);

            byte[] actualBytes = File.ReadAllBytes(tempPath);
            byte[] expectedBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(expected);
            Assert.Equal(expectedBytes, actualBytes);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void Parse_SupportsVerticesFacesLinesSlashIndicesNegativeIndicesUnicodeWhitespaceAndShortLines()
    {
        string[] lines =
        [
            null,
            "",
            "   \t\u00A0\u2003\u3000  ",
            "# comment",
            "o test_object",
            "v",
            "v 1",
            "v 1 2",
            "f",
            "f 1",
            "f invalid_single_token",
            "l",
            "l 1",
            "l invalid_single_token",
            "\u00A0v\u20031.5\t-2.25\u30003.0\u00A01.0",
            "v 4 5 6",
            "v 7 8 9",
            "v 10 11 12",
            // 2-vertex face emits single edge without closing edge
            "f\t1/1/1\u00A02//2",
            // 3-vertex triangle face with slash and negative indices
            "f 1/10/20 -2//30 4/40",
            // 4-vertex quad face
            "f 1 2 3 4",
            // 2-vertex line and multi-vertex polyline with negative indices
            "l -4 -3",
            "\u3000l\u20031/1\t2/2\u00A0-1/4"
        ];

        WireframeObjData parsed = WireframeObjCodec.Parse(lines);

        Assert.Equal(
            [
                new Vector3(1.5f, -2.25f, 3.0f),
                new Vector3(4f, 5f, 6f),
                new Vector3(7f, 8f, 9f),
                new Vector3(10f, 11f, 12f)
            ],
            parsed.Vertices);

        Assert.Equal(
            [
                // f 1/1/1 2//2
                new WireframeEdge(0, 1),
                // f 1/10/20 -2//30 4/40 -> indices 0, 2, 3
                new WireframeEdge(0, 2),
                new WireframeEdge(2, 3),
                new WireframeEdge(3, 0),
                // f 1 2 3 4
                new WireframeEdge(0, 1),
                new WireframeEdge(1, 2),
                new WireframeEdge(2, 3),
                new WireframeEdge(3, 0),
                // l -4 -3
                new WireframeEdge(0, 1),
                // l 1/1 2/2 -1/4
                new WireframeEdge(0, 1),
                new WireframeEdge(1, 3)
            ],
            parsed.Edges);
    }

    [Theory]
    [InlineData("l abc/1 1", "Invalid OBJ vertex index 'abc/1' (vertex count: 2).")]
    [InlineData("f 0/1/1 1 2", "OBJ vertex index '0/1/1' cannot be 0 (vertex count: 2).")]
    [InlineData("l 1 5/1", "OBJ vertex index '5/1' resolves to 4, which is out of range for vertex count 2 (max supported index: 65535).")]
    [InlineData("f 1 2 -3//1", "OBJ vertex index '-3//1' resolves to -1, which is out of range for vertex count 2 (max supported index: 65535).")]
    public void Parse_InvalidVertexIndices_PreservesExactInvalidDataExceptionMessages(string recordLine, string expectedMessage)
    {
        string[] lines =
        [
            "v 0 0 0",
            "v 1 0 0",
            recordLine
        ];

        var ex = Assert.Throws<InvalidDataException>(() => WireframeObjCodec.Parse(lines));
        Assert.Equal(expectedMessage, ex.Message);
    }

    [Fact]
    public void ExportToFile_HonorsCancellationDuringStreaming_WithoutLeakingFileHandle()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"wire_cancel_{Guid.NewGuid():N}.obj");
        try
        {
            using var preCanceled = new CancellationTokenSource();
            preCanceled.Cancel();
            var smallSnapshot = new WireframeExportSnapshot([new Vector3(1, 2, 3)], [new WireframeEdge(0, 0)]);

            Assert.Throws<OperationCanceledException>(
                () => WireframeObjCodec.ExportToFile(smallSnapshot, tempPath, preCanceled.Token));
            Assert.False(File.Exists(tempPath));

            using var midExportCts = new CancellationTokenSource();
            var cancelingVertices = new CancelingVertexList(count: 4096, cancelAtIndex: 500, midExportCts);
            var cancelingSnapshot = new WireframeExportSnapshot(cancelingVertices, [new WireframeEdge(0, 1)]);

            Assert.Throws<OperationCanceledException>(
                () => WireframeObjCodec.ExportToFile(cancelingSnapshot, tempPath, midExportCts.Token));

            // Confirm no open file handle was leaked by opening exclusively and deleting
            using (var exclusiveStream = new FileStream(tempPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.True(exclusiveStream.CanWrite);
            }

            File.Delete(tempPath);
            Assert.False(File.Exists(tempPath));
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ExportToFile_AndParse_MaintainLowPerLineAllocationsOn50kVertexFixture()
    {
        const int vertexCount = 50_000;
        const int edgeCount = 100_000;

        var vertices = new Vector3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
            vertices[i] = new Vector3((i % 251) * 0.125f - 15.5f, (i / 251) * 0.25f, ((i * 7) % 1009) * 0.5f);

        var edges = new WireframeEdge[edgeCount];
        for (int i = 0; i < edgeCount; i++)
            edges[i] = new WireframeEdge((ushort)(i % vertexCount), (ushort)((i * 3 + 1) % vertexCount));

        var snapshot = new WireframeExportSnapshot(vertices, edges);
        string tempPath = Path.Combine(Path.GetTempPath(), $"wire_alloc_{Guid.NewGuid():N}.obj");

        try
        {
            // Warmup JIT and I/O paths
            WireframeObjCodec.ExportToFile(snapshot, tempPath, TestContext.Current.CancellationToken);
            string[] lines = File.ReadAllLines(tempPath);
            WireframeObjData warmupParsed = WireframeObjCodec.Parse(lines);
            Assert.Equal(vertexCount, warmupParsed.Vertices.Count);
            Assert.Equal(edgeCount, warmupParsed.Edges.Count);

            long minExportAlloc = MeasureMinAllocatedBytes(
                () => WireframeObjCodec.ExportToFile(snapshot, tempPath, TestContext.Current.CancellationToken));

            // Streaming export allocates only constant-size StreamWriter buffers (~82 KiB),
            // whereas materializing full OBJ text + per-line strings allocated ~16.6 MiB.
            Assert.True(
                minExportAlloc < 512 * 1024,
                $"Expected streaming ExportToFile to allocate < 512 KiB on 50k vertices / 100k edges, but allocated {minExportAlloc:N0} bytes.");

            long minParseAlloc = MeasureMinAllocatedBytes(() =>
            {
                WireframeObjData parsed = WireframeObjCodec.Parse(lines);
                Assert.Equal(vertexCount, parsed.Vertices.Count);
            });

            // Span-based parsing allocates only the output List<Vector3> and List<WireframeEdge> backing arrays (~1.6 MiB),
            // whereas per-line string.Split allocated ~25.1 MiB.
            Assert.True(
                minParseAlloc < 4 * 1024 * 1024,
                $"Expected span-based Parse to allocate < 4 MiB on 150k OBJ lines, but allocated {minParseAlloc:N0} bytes.");
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private static long MeasureMinAllocatedBytes(Action action, int trials = 4)
    {
        long minAllocated = long.MaxValue;
        for (int i = 0; i < trials; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated < minAllocated)
                minAllocated = allocated;
        }
        return minAllocated;
    }

    private sealed class CancelingVertexList(int count, int cancelAtIndex, CancellationTokenSource cts) : IReadOnlyList<Vector3>
    {
        public int Count => count;

        public Vector3 this[int index]
        {
            get
            {
                if (index == cancelAtIndex)
                    cts.Cancel();
                return new Vector3(index, 0f, 0f);
            }
        }

        public IEnumerator<Vector3> GetEnumerator()
        {
            for (int i = 0; i < count; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
