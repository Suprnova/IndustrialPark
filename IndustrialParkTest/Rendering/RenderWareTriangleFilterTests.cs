using IndustrialPark;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System.Collections.Generic;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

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

        List<PickingTriangle> tris = RenderWareGeometryBuilder.FilterTriangleList(indices, materialIndex: 3, offset: 10);

        Assert.Equal(2, tris.Count);
        Assert.Equal(3, tris[0].MaterialIndex);
        Assert.Equal(10, tris[0].Vertex1);
        Assert.Equal(11, tris[0].Vertex2);
        Assert.Equal(12, tris[0].Vertex3);

        Assert.Equal(3, tris[1].MaterialIndex);
        Assert.Equal(12, tris[1].Vertex1);
        Assert.Equal(13, tris[1].Vertex2);
        Assert.Equal(10, tris[1].Vertex3);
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

        List<PickingTriangle> tris = RenderWareGeometryBuilder.FilterTriangleStrip(strip, materialIndex: 2, offset: 5);

        Assert.Equal(3, tris.Count);

        Assert.Equal(2, tris[0].MaterialIndex);
        Assert.Equal(5, tris[0].Vertex1);
        Assert.Equal(6, tris[0].Vertex2);
        Assert.Equal(7, tris[0].Vertex3);

        Assert.Equal(2, tris[1].MaterialIndex);
        Assert.Equal(7, tris[1].Vertex1);
        Assert.Equal(6, tris[1].Vertex2);
        Assert.Equal(8, tris[1].Vertex3);

        Assert.Equal(2, tris[2].MaterialIndex);
        Assert.Equal(8, tris[2].Vertex1);
        Assert.Equal(9, tris[2].Vertex2);
        Assert.Equal(10, tris[2].Vertex3);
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
        List<PickingTriangle> tris = RenderWareGeometryBuilder.FilterTriangleList(indices, materialIndex: 1, offset: 0);

        Assert.Equal(expectedCount, tris.Count);
        if (expectedCount == 1)
            Assert.Equal(new PickingTriangle(1, 0, 1, 2), tris[0]);
    }

    [Fact]
    public void FilterTriangleList_Retains32BitIndicesAndSkipsOutOfRangeInt32Indices()
    {
        int[] indices =
        [
            -1, 0, 1,                  // negative index (skipped)
            0, 1, 2,                   // valid
            0, 1, ushort.MaxValue + 1, // > 65,535 (retained in 32-bit)
            10, 11, 12,                // valid
        ];

        List<PickingTriangle> tris = RenderWareGeometryBuilder.FilterTriangleList(indices, materialIndex: 2, offset: 0);

        Assert.Equal(3, tris.Count);
        Assert.Equal(new PickingTriangle(2, 0, 1, 2), tris[0]);
        Assert.Equal(new PickingTriangle(2, 0, 1, 65536), tris[1]);
        Assert.Equal(new PickingTriangle(2, 10, 11, 12), tris[2]);

        // Offset past 65,535 is retained without wrapping
        List<PickingTriangle> highOffset = RenderWareGeometryBuilder.FilterTriangleList([10, 11, 12], materialIndex: 1, offset: ushort.MaxValue - 5);
        Assert.Single(highOffset);
        Assert.Equal(new PickingTriangle(1, 65540, 65541, 65542), highOffset[0]);

        // Offset pushing indices below 0 or above int.MaxValue skips overflowing triangles
        Assert.Empty(RenderWareGeometryBuilder.FilterTriangleList([0, 1, 2], offset: -1));
        Assert.Empty(RenderWareGeometryBuilder.FilterTriangleList([10, 11, 12], offset: int.MaxValue - 5));
        List<PickingTriangle> maxValid = RenderWareGeometryBuilder.FilterTriangleList([0, 1, 2], offset: int.MaxValue - 2);
        Assert.Single(maxValid);
        Assert.Equal(new PickingTriangle(0, int.MaxValue - 2, int.MaxValue - 1, int.MaxValue), maxValid[0]);
    }

    [Fact]
    public void FilterTriangleStrip_Retains32BitIndicesAndSkipsOutOfRangeInt32Indices()
    {
        // Strip: [-1, 0, 1, 2, 65536]
        // i=2: (-1, 0, 1) -> negative, skipped
        // i=3 (odd): (1, 0, 2) -> valid
        // i=4 (even): (1, 2, 65536) -> > ushort.MaxValue, retained in 32-bit
        List<PickingTriangle> tris = RenderWareGeometryBuilder.FilterTriangleStrip([-1, 0, 1, 2, ushort.MaxValue + 1], materialIndex: 3, offset: 0);

        Assert.Equal(2, tris.Count);
        Assert.Equal(new PickingTriangle(3, 1, 0, 2), tris[0]);
        Assert.Equal(new PickingTriangle(3, 1, 2, 65536), tris[1]);

        // Offset past 65,535 retains both triangles without wrapping
        List<PickingTriangle> highOffsetTris = RenderWareGeometryBuilder.FilterTriangleStrip([0, 1, 2, 3], materialIndex: 1, offset: ushort.MaxValue - 2);
        Assert.Equal(2, highOffsetTris.Count);
        Assert.Equal(new PickingTriangle(1, 65533, 65534, 65535), highOffsetTris[0]);
        Assert.Equal(new PickingTriangle(1, 65535, 65534, 65536), highOffsetTris[1]);

        // Offset overflow past int.MaxValue: strip [0, 1, 2, 3] with offset = int.MaxValue - 2 -> index 3 overflows (skipped), first triangle valid
        List<PickingTriangle> overflowTris = RenderWareGeometryBuilder.FilterTriangleStrip([0, 1, 2, 3], materialIndex: 1, offset: int.MaxValue - 2);
        Assert.Single(overflowTris);
        Assert.Equal(new PickingTriangle(1, int.MaxValue - 2, int.MaxValue - 1, int.MaxValue), overflowTris[0]);
    }

    [Fact]
    public void FilterTriangleStrip_PerStripFilteringAvoidsCrossBoundaryPhantomTriangles()
    {
        int[] stripA = [0, 1, 2];
        int[] stripB = [3, 4, 5];

        var perStripTriangles = new List<PickingTriangle>();
        perStripTriangles.AddRange(RenderWareGeometryBuilder.FilterTriangleStrip(stripA, materialIndex: 0, offset: 10));
        perStripTriangles.AddRange(RenderWareGeometryBuilder.FilterTriangleStrip(stripB, materialIndex: 0, offset: 10));

        Assert.Equal(2, perStripTriangles.Count);
        Assert.Equal(new PickingTriangle(0, 10, 11, 12), perStripTriangles[0]);
        Assert.Equal(new PickingTriangle(0, 13, 14, 15), perStripTriangles[1]);
    }
}
