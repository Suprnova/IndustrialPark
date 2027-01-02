using IndustrialPark;
using RenderWareFile;
using SharpDX;
using System;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Gizmos;

public class WidgetShapesTests
{
    private static void AssertValidGeometry(ShapeGeometry shape, bool expectWireframe)
    {
        Assert.NotNull(shape);
        Assert.NotEmpty(shape.Vertices);
        Assert.NotEmpty(shape.Triangles);

        foreach (Vector3 v in shape.Vertices)
        {
            Assert.True(float.IsFinite(v.X));
            Assert.True(float.IsFinite(v.Y));
            Assert.True(float.IsFinite(v.Z));
        }

        foreach (Triangle tri in shape.Triangles)
        {
            Assert.InRange(tri.vertex1, 0, shape.Vertices.Count - 1);
            Assert.InRange(tri.vertex2, 0, shape.Vertices.Count - 1);
            Assert.InRange(tri.vertex3, 0, shape.Vertices.Count - 1);
            Assert.False(RenderWareGeometryBuilder.IsDegenerate(tri.vertex1, tri.vertex2, tri.vertex3));
        }

        if (expectWireframe)
        {
            Assert.NotEmpty(shape.WireframeIndices);
            Assert.Equal(0, shape.WireframeIndices.Count % 2);
            foreach (int idx in shape.WireframeIndices)
                Assert.InRange(idx, 0, shape.Vertices.Count - 1);
        }
    }

    [Fact]
    public void Box_ProducesExpectedTopologyAndBounds()
    {
        ShapeGeometry box = WidgetShapes.Box(2f, 4f, 6f);

        AssertValidGeometry(box, expectWireframe: true);
        Assert.Equal(8, box.Vertices.Count);
        Assert.Equal(12, box.Triangles.Count);
        Assert.Equal(24, box.WireframeIndices.Count);

        foreach (Vector3 v in box.Vertices)
        {
            Assert.Equal(1f, MathF.Abs(v.X), precision: 5);
            Assert.Equal(2f, MathF.Abs(v.Y), precision: 5);
            Assert.Equal(3f, MathF.Abs(v.Z), precision: 5);
        }
    }

    [Fact]
    public void Pyramid_ProducesExpectedTopology()
    {
        ShapeGeometry pyramid = WidgetShapes.Pyramid(2f, 2f, 4f);

        AssertValidGeometry(pyramid, expectWireframe: false);
        Assert.Equal(5, pyramid.Vertices.Count);
        Assert.Equal(6, pyramid.Triangles.Count);
        Assert.Empty(pyramid.WireframeIndices);
    }

    [Fact]
    public void Sphere_ProducesExpectedTopologyAndRadius()
    {
        const float radius = 2.5f;
        const int segments = 12;
        const int stacks = 6;
        ShapeGeometry sphere = WidgetShapes.Sphere(radius, segments, stacks);

        AssertValidGeometry(sphere, expectWireframe: true);
        Assert.Equal((stacks - 1) * segments + 2, sphere.Vertices.Count);
        Assert.Equal(2 * segments + (stacks - 2) * segments * 2, sphere.Triangles.Count);

        foreach (Vector3 v in sphere.Vertices)
            Assert.Equal(radius, v.Length(), precision: 4);
    }

    [Fact]
    public void Cylinder_ProducesExpectedTopologyAndExtents()
    {
        const float radius = 1.5f;
        const float height = 3f;
        const int segments = 10;
        ShapeGeometry cylinder = WidgetShapes.Cylinder(radius, height, segments);

        AssertValidGeometry(cylinder, expectWireframe: true);
        Assert.Equal(segments * 2 + 2, cylinder.Vertices.Count);
        Assert.Equal(segments * 4, cylinder.Triangles.Count);
        Assert.Equal(segments * 10, cylinder.WireframeIndices.Count);
    }

    [Theory]
    [InlineData(45f, false)]
    [InlineData(180f, false)]
    [InlineData(360f, true)]
    public void CylindricalSector_HandlesPartialAndFullAngles(float angleDegrees, bool fullCircle)
    {
        ShapeGeometry sector = WidgetShapes.CylindricalSector(angleDegrees);
        int expectedSegments = Math.Max(1, (int)Math.Ceiling(angleDegrees / 7.5f));
        int expectedArcVertices = fullCircle ? expectedSegments : expectedSegments + 1;

        AssertValidGeometry(sector, expectWireframe: true);
        Assert.Equal(2 + expectedArcVertices * 2, sector.Vertices.Count);
        Assert.Equal(expectedSegments * 4 + (fullCircle ? 0 : 4), sector.Triangles.Count);
    }

    [Fact]
    public void Torus_ProducesExpectedTopology()
    {
        const int segments = 16;
        const int sides = 6;
        ShapeGeometry torus = WidgetShapes.Torus(2f, 0.25f, segments, sides);

        AssertValidGeometry(torus, expectWireframe: false);
        Assert.Equal(segments * sides, torus.Vertices.Count);
        Assert.Equal(segments * sides * 2, torus.Triangles.Count);
    }

    [Fact]
    public void Cone_ProducesExpectedTopology()
    {
        const int segments = 16;
        ShapeGeometry cone = WidgetShapes.Cone(0.5f, 2f, segments);

        AssertValidGeometry(cone, expectWireframe: false);
        Assert.Equal(segments + 1, cone.Vertices.Count);
        // Side triangles (segments) + base fan (segments - 2)
        Assert.Equal(segments + (segments - 2), cone.Triangles.Count);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void InvalidDimensions_ThrowArgumentOutOfRange(float invalid)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Box(width: invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Box(height: invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Box(depth: invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Pyramid(width: invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Sphere(invalid, 8, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Cylinder(radius: invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Torus(majorRadius: invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Cone(radius: invalid));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-4)]
    public void InvalidSegmentsOrStacks_ThrowArgumentOutOfRange(int invalidSegments)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Sphere(1f, invalidSegments, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Cylinder(1f, 1f, invalidSegments));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Torus(1f, 0.1f, invalidSegments, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Torus(1f, 0.1f, 8, invalidSegments));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Cone(1f, 1f, invalidSegments));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-10f)]
    [InlineData(360.1f)]
    [InlineData(float.NaN)]
    public void CylindricalSector_InvalidAngle_ThrowsArgumentOutOfRange(float angleDegrees)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.CylindricalSector(angleDegrees));
    }

    [Fact]
    public void Sphere_InvalidStacks_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Sphere(1f, 8, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => WidgetShapes.Sphere(1f, 1000, 100));
    }
}
