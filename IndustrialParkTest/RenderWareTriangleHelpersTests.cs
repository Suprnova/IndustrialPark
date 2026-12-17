using IndustrialPark;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace IndustrialParkTest;

public class RenderWareTriangleHelpersTests
{
    [Fact]
    public void ApplyMaterialTint_MultipliesRgbAndUsesTintAlpha()
    {
        var result = RenderWareTriangleHelpers.ApplyMaterialTint(
            new Vector4(0.5f, 0.25f, 1.0f, 0.2f),
            new Vector4(0.8f, 0.5f, 0.4f, 0.75f));

        Assert.Equal(0.4f, result.X, 4);
        Assert.Equal(0.125f, result.Y, 4);
        Assert.Equal(0.4f, result.Z, 4);
        Assert.Equal(0.75f, result.W, 4);
    }

    [Fact]
    public void IsDegenerate_DetectsDuplicateIndices()
    {
        Assert.True(RenderWareTriangleHelpers.IsDegenerate(1, 1, 2));
        Assert.True(RenderWareTriangleHelpers.IsDegenerate(1, 2, 2));
        Assert.True(RenderWareTriangleHelpers.IsDegenerate(1, 2, 1));
        Assert.False(RenderWareTriangleHelpers.IsDegenerate(1, 2, 3));
    }

    [Fact]
    public void FilterTriangleList_AppliesMaterialIndexAndOffset()
    {
        var triangles = RenderWareTriangleHelpers.FilterTriangleList(new[] { 0, 1, 2, 3, 4, 5 }, materialIndex: 2, offset: 10);

        Assert.Equal(2, triangles.Count);
        Assert.Equal((ushort)2, triangles[0].materialIndex);
        Assert.Equal((ushort)10, triangles[0].vertex1);
        Assert.Equal((ushort)11, triangles[0].vertex2);
        Assert.Equal((ushort)12, triangles[0].vertex3);
        Assert.Equal((ushort)13, triangles[1].vertex1);
        Assert.Equal((ushort)14, triangles[1].vertex2);
        Assert.Equal((ushort)15, triangles[1].vertex3);
    }

    [Fact]
    public void FilterTriangleStrip_SkipsDegeneratesAndAlternatesWinding()
    {
        var triangles = RenderWareTriangleHelpers.FilterTriangleStrip(new[] { 0, 1, 2, 2, 3, 4 }, materialIndex: 1, offset: 5);

        Assert.Equal(2, triangles.Count);
        // i = 2 (even): (0, 1, 2) + 5
        Assert.Equal((ushort)5, triangles[0].vertex1);
        Assert.Equal((ushort)6, triangles[0].vertex2);
        Assert.Equal((ushort)7, triangles[0].vertex3);
        // i = 5 (odd): (3, 2, 4) + 5
        Assert.Equal((ushort)8, triangles[1].vertex1);
        Assert.Equal((ushort)7, triangles[1].vertex2);
        Assert.Equal((ushort)9, triangles[1].vertex3);
    }

    [Fact]
    public void AppendGameCubeTriangleStrip_StitchesStripsWithParityPreservation()
    {
        var target = new List<int>();
        RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(target, 0, new[] { 1, 2, 3 });
        Assert.Equal(new[] { 1, 2, 3 }, target);

        // localCount = 3 (odd) -> repeats last twice, then adds first of next strip
        RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(target, 0, new[] { 4, 5, 6 });
        Assert.Equal(new[] { 1, 2, 3, 3, 3, 4, 4, 5, 6 }, target);

        // localCount = 9 (odd); reset subsetStartIndex to 1 so localCount = 8 (even) -> repeats last once, then adds first
        RenderWareTriangleHelpers.AppendGameCubeTriangleStrip(target, 1, new[] { 7, 8 });
        Assert.Equal(new[] { 1, 2, 3, 3, 3, 4, 4, 5, 6, 6, 7, 7, 8 }, target);
    }

    [Fact]
    public void AppendNonDegenerateStripTriangles_SkipsDuplicatePositionsAndAlternatesWinding()
    {
        var positions = new List<Vector3>
        {
            new Vector3(0, 0, 0),
            new Vector3(1, 0, 0),
            new Vector3(0, 1, 0),
            new Vector3(0, 1, 0), // duplicate of index 2
            new Vector3(1, 1, 0),
        };
        var triangles = new List<Triangle>();

        RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(triangles, positions, startIndex: 0, vertexCount: 5, indexOffset: 10, materialIndex: 3);

        Assert.Single(triangles);
        Assert.Equal((ushort)3, triangles[0].materialIndex);
        Assert.Equal((ushort)10, triangles[0].vertex1);
        Assert.Equal((ushort)11, triangles[0].vertex2);
        Assert.Equal((ushort)12, triangles[0].vertex3);
    }

    [Fact]
    public void GroupTrianglesByMaterial_GroupsValidAndSkipsOutOfRange()
    {
        var tris = new[]
        {
            new Triangle(0, 0, 1, 2),
            new Triangle(2, 3, 4, 5),
            new Triangle(0, 6, 7, 8),
            new Triangle(5, 9, 10, 11),
        };

        var grouped = RenderWareTriangleHelpers.GroupTrianglesByMaterial(tris, materialCount: 3);

        Assert.Equal(3, grouped.Length);
        Assert.Equal(2, grouped[0].Count);
        Assert.Null(grouped[1]);
        Assert.Single(grouped[2]);
        Assert.Empty(RenderWareTriangleHelpers.GroupTrianglesByMaterial(tris, materialCount: 0));
    }

    [Fact]
    public void GroupBinMeshesByMaterial_GroupsValidAndSkipsOutOfRange()
    {
        var meshes = new[]
        {
            new BinMesh { materialIndex = 1, vertexIndices = new[] { 0, 1, 2 } },
            new BinMesh { materialIndex = 9, vertexIndices = new[] { 3, 4, 5 } },
            new BinMesh { materialIndex = 1, vertexIndices = new[] { 6, 7, 8 } },
        };

        var grouped = RenderWareTriangleHelpers.GroupBinMeshesByMaterial(meshes, materialCount: 2);

        Assert.Equal(2, grouped.Length);
        Assert.Null(grouped[0]);
        Assert.Equal(2, grouped[1].Count);
        Assert.Empty(RenderWareTriangleHelpers.GroupBinMeshesByMaterial(meshes, materialCount: 0));
    }

    [Fact]
    public void GetIndicesFromTriangles_FlattensVerticesAndHandlesEmpty()
    {
        Assert.Empty(RenderWareTriangleHelpers.GetIndicesFromTriangles(null));
        Assert.Empty(RenderWareTriangleHelpers.GetIndicesFromTriangles(new List<Triangle>()));

        var tris = new List<Triangle>
        {
            new Triangle(0, 1, 2, 3),
            new Triangle(0, 4, 5, 6),
        };

        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, RenderWareTriangleHelpers.GetIndicesFromTriangles(tris));
    }

    [Fact]
    public void GetMaterialAt_ReturnsMaterialOrThrowsInvalidDataException()
    {
        var mat0 = new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(System.Array.Empty<RWSection>()));
        var list = new List<Material_0007> { mat0 };

        Assert.Same(mat0, RenderWareTriangleHelpers.GetMaterialAt(list, 0, "test"));
        Assert.Throws<InvalidDataException>(() => RenderWareTriangleHelpers.GetMaterialAt(null, 0, "test"));
        Assert.Throws<InvalidDataException>(() => RenderWareTriangleHelpers.GetMaterialAt(new List<Material_0007>(), 0, "test"));
        Assert.Throws<InvalidDataException>(() => RenderWareTriangleHelpers.GetMaterialAt(list, -1, "test"));
        Assert.Throws<InvalidDataException>(() => RenderWareTriangleHelpers.GetMaterialAt(list, 1, "test"));
    }
}
