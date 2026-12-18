using IndustrialPark;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest;

public class RenderWareTriangleFilterTests
{
    [Theory]
    [InlineData(0, 0, 1, true)]
    [InlineData(0, 1, 1, true)]
    [InlineData(2, 1, 2, true)]
    [InlineData(3, 3, 3, true)]
    [InlineData(0, 1, 2, false)]
    [InlineData(4, 2, 7, false)]
    public void IsDegenerate_DetectsRepeatedIndices(int a, int b, int c, bool expected)
    {
        Assert.Equal(expected, RenderWareGeometryBuilder.IsDegenerate(a, b, c));
        Assert.Equal(expected, RenderWareModelFile.IsDegenerate(a, b, c));
    }

    [Fact]
    public void FilterTriangleList_AppliesMaterialAndVertexOffset()
    {
        int[] indices = [0, 1, 2, 2, 3, 0];

        List<Triangle> tris = RenderWareGeometryBuilder.FilterTriangleList(indices, materialIndex: 3, offset: 10);

        Assert.Equal(2, tris.Count);
        Assert.Equal((ushort)3, tris[0].materialIndex);
        Assert.Equal((ushort)10, tris[0].vertex1);
        Assert.Equal((ushort)11, tris[0].vertex2);
        Assert.Equal((ushort)12, tris[0].vertex3);

        Assert.Equal((ushort)3, tris[1].materialIndex);
        Assert.Equal((ushort)12, tris[1].vertex1);
        Assert.Equal((ushort)13, tris[1].vertex2);
        Assert.Equal((ushort)10, tris[1].vertex3);
    }

    [Fact]
    public void FilterTriangleStrip_AlternatesWindingAndSkipsDegenerates()
    {
        // Strip: [0, 1, 2, 3, 3, 4, 5]
        // i=2 (even): (0, 1, 2) -> valid
        // i=3 (odd):  (2, 1, 3) -> valid (swapped winding)
        // i=4 (even): (2, 3, 3) -> degenerate, skipped
        // i=5 (odd):  (3, 3, 4) -> degenerate, skipped
        // i=6 (even): (3, 4, 5) -> valid
        int[] strip = [0, 1, 2, 3, 3, 4, 5];

        List<Triangle> tris = RenderWareGeometryBuilder.FilterTriangleStrip(strip, materialIndex: 2, offset: 5);

        Assert.Equal(3, tris.Count);

        Assert.Equal((ushort)2, tris[0].materialIndex);
        Assert.Equal((ushort)5, tris[0].vertex1);
        Assert.Equal((ushort)6, tris[0].vertex2);
        Assert.Equal((ushort)7, tris[0].vertex3);

        Assert.Equal((ushort)2, tris[1].materialIndex);
        Assert.Equal((ushort)7, tris[1].vertex1);
        Assert.Equal((ushort)6, tris[1].vertex2);
        Assert.Equal((ushort)8, tris[1].vertex3);

        Assert.Equal((ushort)2, tris[2].materialIndex);
        Assert.Equal((ushort)8, tris[2].vertex1);
        Assert.Equal((ushort)9, tris[2].vertex2);
        Assert.Equal((ushort)10, tris[2].vertex3);
    }

    [Fact]
    public void ApplyMaterialTint_MultipliesRgbAndUsesTintAlpha()
    {
        var diffuse = new Vector4(0.5f, 0.4f, 0.8f, 0.2f);
        var tint = new Vector4(0.5f, 0.5f, 0.25f, 0.9f);

        Vector4 result = RenderWareGeometryBuilder.ApplyMaterialTint(diffuse, tint);

        Assert.Equal(0.25f, result.X, precision: 5);
        Assert.Equal(0.20f, result.Y, precision: 5);
        Assert.Equal(0.20f, result.Z, precision: 5);
        Assert.Equal(0.90f, result.W, precision: 5);
    }

    [Fact]
    public void GroupTrianglesByMaterial_PartitionsValidAndIgnoresOutOfRange()
    {
        Triangle[] triangles =
        [
            new Triangle(0, 0, 1, 2),
            new Triangle(2, 1, 2, 3),
            new Triangle(0, 2, 3, 4),
            new Triangle(9, 4, 5, 6), // out of range
        ];

        List<Triangle>[] grouped = RenderWareGeometryBuilder.GroupTrianglesByMaterial(triangles, materialCount: 3);

        Assert.Equal(3, grouped.Length);
        Assert.Equal(2, grouped[0].Count);
        Assert.Null(grouped[1]);
        Assert.Single(grouped[2]);
        Assert.Empty(RenderWareGeometryBuilder.GroupTrianglesByMaterial(triangles, materialCount: 0));
    }

    [Fact]
    public void GroupBinMeshesByMaterial_PartitionsValidAndIgnoresOutOfRange()
    {
        BinMesh[] binMeshes =
        [
            new BinMesh { materialIndex = 1, vertexIndices = [0, 1, 2] },
            new BinMesh { materialIndex = -1, vertexIndices = [0, 1, 2] },
            new BinMesh { materialIndex = 1, vertexIndices = [2, 3, 4] },
            new BinMesh { materialIndex = 5, vertexIndices = [4, 5, 6] },
        ];

        List<BinMesh>[] grouped = RenderWareGeometryBuilder.GroupBinMeshesByMaterial(binMeshes, materialCount: 2);

        Assert.Equal(2, grouped.Length);
        Assert.Null(grouped[0]);
        Assert.Equal(2, grouped[1].Count);
        Assert.Empty(RenderWareGeometryBuilder.GroupBinMeshesByMaterial(binMeshes, materialCount: 0));
    }

    [Fact]
    public void GetIndicesFromTriangles_FlattensInOrderAndHandlesEmpty()
    {
        Assert.Empty(RenderWareGeometryBuilder.GetIndicesFromTriangles(null));
        Assert.Empty(RenderWareGeometryBuilder.GetIndicesFromTriangles(new List<Triangle>()));

        var tris = new List<Triangle>
        {
            new Triangle(0, 1, 2, 3),
            new Triangle(1, 4, 5, 6),
        };

        int[] flat = RenderWareGeometryBuilder.GetIndicesFromTriangles(tris);
        Assert.Equal([1, 2, 3, 4, 5, 6], flat);
    }

    [Theory]
    [InlineData(new int[0], 0)]
    [InlineData(new[] { 0 }, 0)]
    [InlineData(new[] { 0, 1 }, 0)]
    [InlineData(new[] { 0, 1, 2, 3 }, 1)]
    [InlineData(new[] { 0, 1, 2, 3, 4 }, 1)]
    public void FilterTriangleList_IgnoresTrailingIncompleteTriples(int[] indices, int expectedCount)
    {
        List<Triangle> tris = RenderWareGeometryBuilder.FilterTriangleList(indices, materialIndex: 1, offset: 0);

        Assert.Equal(expectedCount, tris.Count);
        if (expectedCount == 1)
            Assert.Equal(new Triangle(1, 0, 1, 2), tris[0]);
    }

    [Fact]
    public void FilterTriangleList_SkipsOutOfRangeUInt16Indices()
    {
        int[] indices =
        [
            -1, 0, 1,              // negative index
            0, 1, 2,               // valid
            0, 1, ushort.MaxValue + 1, // exceeds ushort.MaxValue
            10, 11, 12,            // valid
        ];

        List<Triangle> tris = RenderWareGeometryBuilder.FilterTriangleList(indices, materialIndex: 2, offset: 0);

        Assert.Equal(2, tris.Count);
        Assert.Equal(new Triangle(2, 0, 1, 2), tris[0]);
        Assert.Equal(new Triangle(2, 10, 11, 12), tris[1]);

        // Offset pushing indices below 0 or above ushort.MaxValue skips overflowing triangles
        Assert.Empty(RenderWareGeometryBuilder.FilterTriangleList([0, 1, 2], offset: -1));
        Assert.Empty(RenderWareGeometryBuilder.FilterTriangleList([10, 11, 12], offset: ushort.MaxValue - 5));
        List<Triangle> maxValid = RenderWareGeometryBuilder.FilterTriangleList([0, 1, 2], offset: ushort.MaxValue - 2);
        Assert.Single(maxValid);
        Assert.Equal(new Triangle(0, 65533, 65534, 65535), maxValid[0]);
    }

    [Fact]
    public void FilterTriangleStrip_SkipsOutOfRangeUInt16Indices()
    {
        // Strip: [-1, 0, 1, 2, 65536]
        // i=2: (-1, 0, 1) -> negative, skipped
        // i=3 (odd): (1, 0, 2) -> valid
        // i=4: (1, 2, 65536) -> > ushort.MaxValue, skipped
        List<Triangle> tris = RenderWareGeometryBuilder.FilterTriangleStrip([-1, 0, 1, 2, ushort.MaxValue + 1], materialIndex: 3, offset: 0);

        Assert.Single(tris);
        Assert.Equal(new Triangle(3, 1, 0, 2), tris[0]);

        // Offset overflow: strip [0, 1, 2, 3] with offset = 65533 -> index 3 becomes 65536 (skipped), triangle (0,1,2) -> (65533,65534,65535) valid
        List<Triangle> offsetTris = RenderWareGeometryBuilder.FilterTriangleStrip([0, 1, 2, 3], materialIndex: 1, offset: ushort.MaxValue - 2);
        Assert.Single(offsetTris);
        Assert.Equal(new Triangle(1, 65533, 65534, 65535), offsetTris[0]);
    }

    [Fact]
    public void FilterTriangleStrip_PerStripFilteringAvoidsCrossBoundaryPhantomTriangles()
    {
        int[] stripA = [0, 1, 2];
        int[] stripB = [3, 4, 5];

        var perStripTriangles = new List<Triangle>();
        perStripTriangles.AddRange(RenderWareGeometryBuilder.FilterTriangleStrip(stripA, materialIndex: 0, offset: 10));
        perStripTriangles.AddRange(RenderWareGeometryBuilder.FilterTriangleStrip(stripB, materialIndex: 0, offset: 10));

        Assert.Equal(2, perStripTriangles.Count);
        Assert.Equal(new Triangle(0, 10, 11, 12), perStripTriangles[0]);
        Assert.Equal(new Triangle(0, 13, 14, 15), perStripTriangles[1]);
    }
}
