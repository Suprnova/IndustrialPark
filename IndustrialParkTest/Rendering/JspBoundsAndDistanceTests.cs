using IndustrialPark;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class JspBoundsAndDistanceTests
{
    private static BoundingFrustum CreateTestFrustum()
    {
        Matrix view = Matrix.LookAtRH(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, -10f), Vector3.UnitY);
        Matrix proj = Matrix.PerspectiveFovRH(MathUtil.PiOverTwo, 1f, 1f, 100f);
        return new BoundingFrustum(view * proj);
    }

    private static float? BruteForceRaycast(Ray ray, IReadOnlyList<Vector3> vertices, IReadOnlyList<PickingTriangle> triangles)
    {
        float? smallest = null;
        for (int i = 0; i < triangles.Count; i++)
        {
            PickingTriangle t = triangles[i];
            Vector3 v1 = vertices[t.Vertex1];
            Vector3 v2 = vertices[t.Vertex2];
            Vector3 v3 = vertices[t.Vertex3];
            if (ray.Intersects(ref v1, ref v2, ref v3, out float distance))
                if (!smallest.HasValue || distance < smallest.Value)
                    smallest = distance;
        }
        return smallest;
    }

    [Fact]
    public void ComputeBoundingBox_EmptyAndNull_ReturnsDefaultAndNoGeometry()
    {
        BoundingBox nullBox = BoundingBoxMath.ComputeBoundingBox(null, 0, 0, out bool nullHasGeometry);
        Assert.False(nullHasGeometry);
        Assert.Equal(default, nullBox);

        var empty = new List<Vector3>();
        BoundingBox emptyBox = BoundingBoxMath.ComputeBoundingBox(empty, 0, 0, out bool emptyHasGeometry);
        Assert.False(emptyHasGeometry);
        Assert.Equal(default, emptyBox);

        BoundingBox wholeEmpty = BoundingBoxMath.ComputeBoundingBox(empty);
        Assert.Equal(default, wholeEmpty);
    }

    [Fact]
    public void ComputeBoundingBox_MatchesFromPoints()
    {
        var vertices = new List<Vector3>
        {
            new(-12.5f, 3f, 8f),
            new(4f, -7.25f, -2f),
            new(9.5f, 11f, 0.5f),
            new(0f, 0f, -15f),
        };

        BoundingBox expected = BoundingBox.FromPoints(vertices.ToArray());

        BoundingBox actual = BoundingBoxMath.ComputeBoundingBox(vertices);
        Assert.Equal(expected.Minimum, actual.Minimum);
        Assert.Equal(expected.Maximum, actual.Maximum);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ComputeBoundingBox_AllocatesZeroBytes()
    {
        var vertices = new List<Vector3>
        {
            new(-12.5f, 3f, 8f),
            new(4f, -7.25f, -2f),
            new(9.5f, 11f, 0.5f),
            new(0f, 0f, -15f),
        };

        BoundingBox expected = BoundingBox.FromPoints(vertices.ToArray());
        BoundingBox actual = default;

        AllocationAssert.ZeroBytes(
            () =>
            {
                for (int i = 0; i < 100; i++)
                    actual = BoundingBoxMath.ComputeBoundingBox(vertices);
            },
            warmupIterations: 2);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ComputeAtomicBounds_MultiAtomicSlices_ProduceTightBoundsAndExactTriangleRanges()
    {
        var vertices = new List<Vector3>
        {
            // Atomic 0: 3 vertices
            new(-2f, 0f, -5f),
            new(2f, 0f, -5f),
            new(0f, 4f, -3f),
            // Atomic 1: single degenerate vertex
            new(10f, 20f, 30f),
            // Atomic 2: 4 vertices
            new(-10f, -5f, -40f),
            new(-8f, -1f, -35f),
            new(-9f, 2f, -38f),
            new(-7f, -4f, -36f),
        };

        var atomic0 = RenderWareModelFile.ComputeAtomicBounds(vertices, 0, 3, 0, 1);
        var atomic1 = RenderWareModelFile.ComputeAtomicBounds(vertices, 3, 1, 1, 0);
        var atomicEmpty = RenderWareModelFile.ComputeAtomicBounds(vertices, 4, 0, 1, 0);
        var atomic2 = RenderWareModelFile.ComputeAtomicBounds(vertices, 4, 4, 1, 2);

        Assert.True(atomic0.HasGeometry);
        Assert.Equal(new Vector3(-2f, 0f, -5f), atomic0.BoundingBox.Minimum);
        Assert.Equal(new Vector3(2f, 4f, -3f), atomic0.BoundingBox.Maximum);
        Assert.Equal(0, atomic0.TriangleStart);
        Assert.Equal(1, atomic0.TriangleCount);

        Assert.True(atomic1.HasGeometry);
        Assert.Equal(new Vector3(10f, 20f, 30f), atomic1.BoundingBox.Minimum);
        Assert.Equal(new Vector3(10f, 20f, 30f), atomic1.BoundingBox.Maximum);
        Assert.Equal(1, atomic1.TriangleStart);
        Assert.Equal(0, atomic1.TriangleCount);

        Assert.False(atomicEmpty.HasGeometry);
        Assert.Equal(default, atomicEmpty.BoundingBox);
        Assert.Equal(1, atomicEmpty.TriangleStart);
        Assert.Equal(0, atomicEmpty.TriangleCount);

        Assert.True(atomic2.HasGeometry);
        Assert.Equal(new Vector3(-10f, -5f, -40f), atomic2.BoundingBox.Minimum);
        Assert.Equal(new Vector3(-7f, 2f, -35f), atomic2.BoundingBox.Maximum);
        Assert.Equal(1, atomic2.TriangleStart);
        Assert.Equal(2, atomic2.TriangleCount);
    }

    [Fact]
    public void ShouldDrawAtomic_FrustumCullingAndSelectionOverride()
    {
        BoundingFrustum frustum = CreateTestFrustum();
        var bounds = new List<RenderWareModelFile.AtomicBounds>
        {
            // 0: Inside frustum (z in [-20, -10])
            new(new BoundingBox(new Vector3(-2f, -2f, -20f), new Vector3(2f, 2f, -10f)), 0, 2, true),
            // 1: Partially intersecting right plane
            new(new BoundingBox(new Vector3(5f, -1f, -12f), new Vector3(25f, 1f, -10f)), 2, 2, true),
            // 2: Behind camera (z > 0)
            new(new BoundingBox(new Vector3(-2f, -2f, 5f), new Vector3(2f, 2f, 15f)), 4, 2, true),
            // 3: Far to the left outside frustum
            new(new BoundingBox(new Vector3(-200f, -2f, -15f), new Vector3(-150f, 2f, -10f)), 6, 2, true),
            // 4: Beyond far plane (z < -100)
            new(new BoundingBox(new Vector3(-2f, -2f, -200f), new Vector3(2f, 2f, -150f)), 8, 2, true),
            // 5: Empty atomic (no geometry)
            new(default, 10, 0, false),
        };

        Assert.True(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 0, isSelected: false));
        Assert.True(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 1, isSelected: false));
        Assert.False(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 2, isSelected: false));
        Assert.False(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 3, isSelected: false));
        Assert.False(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 4, isSelected: false));
        Assert.False(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 5, isSelected: false));

        // Selection override keeps off-screen atomics visible
        Assert.True(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 2, isSelected: true));
        Assert.True(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 3, isSelected: true));
        Assert.True(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 4, isSelected: true));

        // Null or out-of-range bounds fall back to drawing
        Assert.True(SharpRenderer.ShouldDrawAtomic(ref frustum, null, 0, isSelected: false));
        Assert.True(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, -1, isSelected: false));
        Assert.True(SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, 99, isSelected: false));
    }

    [Fact]
    public void ShouldDrawAtomic_PreFilteringPreservesSortJspNodesOrderAndTieBreaking()
    {
        BoundingFrustum frustum = CreateTestFrustum();
        var visibleBox = new BoundingBox(new Vector3(-1f, -1f, -15f), new Vector3(1f, 1f, -10f));
        var hiddenBox = new BoundingBox(new Vector3(-1f, -1f, 10f), new Vector3(1f, 1f, 20f));

        var bounds = new List<RenderWareModelFile.AtomicBounds>
        {
            new(visibleBox, 0, 1, true),
            new(hiddenBox, 1, 1, true),
            new(visibleBox, 2, 1, true),
            new(hiddenBox, 3, 1, true),
            new(visibleBox, 4, 1, true),
            new(visibleBox, 5, 1, true),
        };

        var nodeInfos = new[]
        {
            new xJSPNodeInfo { sortOrder = 2, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 2 },
            new xJSPNodeInfo { sortOrder = 2, nodeFlags = 2 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 2, nodeFlags = 0 },
        };

        // Baseline: enqueue all in reverse atomic order, sort, then filter visible
        var allNodes = new List<SharpRenderer.JspRenderNode>();
        for (int i = bounds.Count - 1; i >= 0; i--)
            allNodes.Add(new SharpRenderer.JspRenderNode(null, i, nodeInfos, allNodes.Count));
        SharpRenderer.SortJspNodes(allNodes);
        int[] expectedVisibleOrder = allNodes
            .Where(n => SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, n.AtomicIndex, isSelected: false))
            .Select(n => n.AtomicIndex)
            .ToArray();

        // Optimized: filter before enqueueing, then sort
        var culledNodes = new List<SharpRenderer.JspRenderNode>();
        for (int i = bounds.Count - 1; i >= 0; i--)
        {
            if (!SharpRenderer.ShouldDrawAtomic(ref frustum, bounds, i, isSelected: false))
                continue;
            culledNodes.Add(new SharpRenderer.JspRenderNode(null, i, nodeInfos, culledNodes.Count));
        }
        SharpRenderer.SortJspNodes(culledNodes);
        int[] actualVisibleOrder = culledNodes.Select(n => n.AtomicIndex).ToArray();

        Assert.Equal(expectedVisibleOrder, actualVisibleOrder);
        Assert.Equal(4, actualVisibleOrder.Length);
    }

    [Fact]
    public void RaycastAtomics_WholeBoxMiss_ReturnsNullImmediately()
    {
        var vertices = new List<Vector3>
        {
            new(-1f, -1f, -10f),
            new(1f, -1f, -10f),
            new(0f, 1f, -10f),
        };
        var triangles = new List<PickingTriangle> { new(0, 0, 1, 2) };
        var atomics = new List<RenderWareModelFile.AtomicBounds>
        {
            RenderWareModelFile.ComputeAtomicBounds(vertices, 0, 3, 0, 1)
        };
        BoundingBox wholeBounds = BoundingBoxMath.ComputeBoundingBox(vertices);

        var missRay = new Ray(new Vector3(50f, 50f, 0f), new Vector3(0f, 0f, -1f));
        Assert.Null(AssetJSP.RaycastAtomics(missRay, ref wholeBounds, vertices, triangles, atomics));
    }

    [Fact]
    public void RaycastAtomics_MultiAtomicMesh_MatchesBruteForceAcrossRayGrid()
    {
        var vertices = new List<Vector3>
        {
            // Atomic 0: near triangle at z = -10 covering x in [-2, 2], y in [-2, 2]
            new(-2f, -2f, -10f),
            new(2f, -2f, -10f),
            new(0f, 2f, -10f),

            // Atomic 1: far quad at z = -30 covering x in [-4, 4], y in [-4, 4]
            new(-4f, -4f, -30f),
            new(4f, -4f, -30f),
            new(4f, 4f, -30f),
            new(-4f, 4f, -30f),

            // Atomic 2: flat zero-thickness horizontal floor at y = -3, z in [-25, -5]
            new(-5f, -3f, -5f),
            new(5f, -3f, -5f),
            new(5f, -3f, -25f),
            new(-5f, -3f, -25f),

            // Atomic 3: slanted triangle closer than atomic 0 on the right side
            new(1f, -1f, -6f),
            new(3f, -1f, -8f),
            new(2f, 2f, -7f),
        };

        var triangles = new List<PickingTriangle>
        {
            // Atomic 0 (start 0, count 1)
            new(0, 0, 1, 2),
            // Atomic 1 (start 1, count 2)
            new(0, 3, 4, 5),
            new(0, 3, 5, 6),
            // Atomic 2 (start 3, count 2)
            new(0, 7, 8, 9),
            new(0, 7, 9, 10),
            // Atomic 3 (start 5, count 1)
            new(0, 11, 12, 13),
        };

        var atomics = new List<RenderWareModelFile.AtomicBounds>
        {
            RenderWareModelFile.ComputeAtomicBounds(vertices, 0, 3, 0, 1),
            new(default, 1, 0, false), // Empty atomic interleaved
            RenderWareModelFile.ComputeAtomicBounds(vertices, 3, 4, 1, 2),
            RenderWareModelFile.ComputeAtomicBounds(vertices, 7, 4, 3, 2),
            RenderWareModelFile.ComputeAtomicBounds(vertices, 11, 3, 5, 1),
        };

        BoundingBox wholeBounds = BoundingBoxMath.ComputeBoundingBox(vertices);

        // Sweep a grid of forward and angled rays (including rays hitting near AABB but missing near triangle,
        // rays hitting flat floor, rays starting inside the whole bounding box, and rays missing everything)
        var origins = new[]
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(0f, 0f, -15f), // inside whole bounding box
            new Vector3(2f, 0f, 0f),
        };

        foreach (Vector3 origin in origins)
        {
            for (int ix = -5; ix <= 5; ix++)
            {
                for (int iy = -5; iy <= 5; iy++)
                {
                    Vector3 target = new(ix * 1.1f, iy * 1.1f, -20f);
                    Vector3 dir = Vector3.Normalize(target - origin);
                    var ray = new Ray(origin, dir);

                    float? expected = BruteForceRaycast(ray, vertices, triangles);
                    float? actual = AssetJSP.RaycastAtomics(ray, ref wholeBounds, vertices, triangles, atomics);

                    Assert.Equal(expected, actual);
                }
            }
        }

        // Direct downward ray onto the flat zero-thickness floor at y = -3
        var floorRay = new Ray(new Vector3(0f, 5f, -15f), new Vector3(0f, -1f, 0f));
        float? floorHit = AssetJSP.RaycastAtomics(floorRay, ref wholeBounds, vertices, triangles, atomics);
        Assert.NotNull(floorHit);
        Assert.Equal(8f, floorHit.Value, precision: 5);

        // Fallback when atomicBounds is null matches brute-force
        var centerRay = new Ray(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, -1f));
        Assert.Equal(
            BruteForceRaycast(centerRay, vertices, triangles),
            AssetJSP.RaycastAtomics(centerRay, ref wholeBounds, vertices, triangles, null));
    }

    [Fact]
    public void DistanceToBoundingBox_HandlesInsideFaceEdgeCornerDegenerateAndInvertedBoxes()
    {
        var box = new BoundingBox(new Vector3(-2f, -3f, -4f), new Vector3(2f, 3f, 4f));

        // Inside box
        Assert.Equal(0f, BoundingBoxMath.DistanceToBoundingBox(new Vector3(0f, 0f, 0f), in box));
        Assert.Equal(0f, BoundingBoxMath.DistanceToBoundingBox(new Vector3(1.5f, -2.5f, 3.5f), in box));

        // On boundary/face
        Assert.Equal(0f, BoundingBoxMath.DistanceToBoundingBox(new Vector3(2f, 0f, 0f), in box));

        // Nearest to face (+X face)
        Assert.Equal(5f, BoundingBoxMath.DistanceToBoundingBox(new Vector3(7f, 1f, -2f), in box), precision: 5);

        // Nearest to edge (+X, +Y edge)
        Assert.Equal(5f, BoundingBoxMath.DistanceToBoundingBox(new Vector3(5f, 7f, 0f), in box), precision: 5);

        // Nearest to corner (+X, +Y, +Z corner: dx=2, dy=3, dz=6 => sqrt(4+9+36) = 7)
        Assert.Equal(7f, BoundingBoxMath.DistanceToBoundingBox(new Vector3(4f, 6f, 10f), in box), precision: 5);

        // Degenerate point box
        var pointBox = new BoundingBox(new Vector3(1f, 2f, 3f), new Vector3(1f, 2f, 3f));
        Assert.Equal(5f, BoundingBoxMath.DistanceToBoundingBox(new Vector3(4f, 6f, 3f), in pointBox), precision: 5);

        // Degenerate flat plane box (Y = 0)
        var planeBox = new BoundingBox(new Vector3(-5f, 0f, -5f), new Vector3(5f, 0f, 5f));
        Assert.Equal(4f, BoundingBoxMath.DistanceToBoundingBox(new Vector3(1f, 4f, -2f), in planeBox), precision: 5);

        // Inverted box (min > max)
        var invertedBox = new BoundingBox(new Vector3(2f, 3f, 4f), new Vector3(-2f, -3f, -4f));
        Assert.Equal(0f, BoundingBoxMath.DistanceToBoundingBox(Vector3.Zero, in invertedBox));
        Assert.Equal(5f, BoundingBoxMath.DistanceToBoundingBox(new Vector3(7f, 1f, -2f), in invertedBox), precision: 5);
    }

    [Fact]
    public void DistanceToBoundingBoxOrOrigin_ChoosesCloserOfBoxAndOrigin()
    {
        var box = new BoundingBox(new Vector3(10f, 0f, 0f), new Vector3(20f, 10f, 10f));
        Vector3 originOutsideBox = new(2f, 0f, 0f);

        // Query point at (0, 0, 0): origin is at distance 2, box is at distance 10 -> returns 2
        Assert.Equal(2f, BoundingBoxMath.DistanceToBoundingBoxOrOrigin(Vector3.Zero, in box, originOutsideBox), precision: 5);

        // Query point at (12, 5, 5): inside box -> returns 0
        Assert.Equal(0f, BoundingBoxMath.DistanceToBoundingBoxOrOrigin(new Vector3(12f, 5f, 5f), in box, originOutsideBox), precision: 5);

        // Query point at (23, 5, 5): box face is at distance 3, origin is at distance > 21 -> returns 3
        Assert.Equal(3f, BoundingBoxMath.DistanceToBoundingBoxOrOrigin(new Vector3(23f, 5f, 5f), in box, originOutsideBox), precision: 5);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void DistanceHelpers_AllocateZeroBytesPerCall()
    {
        var box = new BoundingBox(new Vector3(-5f, -5f, -5f), new Vector3(5f, 5f, 5f));
        var origin = new Vector3(0f, 0f, 0f);
        var query = new Vector3(8f, 9f, 5f);

        float d1 = BoundingBoxMath.DistanceToBoundingBox(query, in box);
        float d2 = BoundingBoxMath.DistanceToBoundingBoxOrOrigin(query, in box, origin);
        Assert.Equal(5f, d1, precision: 5);
        Assert.Equal(5f, d2, precision: 5);

        float acc = 0f;
        AllocationAssert.ZeroBytes(
            () =>
            {
                float localAcc = 0f;
                for (int i = 0; i < 1000; i++)
                {
                    localAcc += BoundingBoxMath.DistanceToBoundingBox(query, in box);
                    localAcc += BoundingBoxMath.DistanceToBoundingBoxOrOrigin(query, in box, origin);
                }
                acc = localAcc;
            },
            warmupIterations: 2);

        Assert.True(acc > 0f);
    }

    private sealed class CountingTriangleList : IReadOnlyList<PickingTriangle>
    {
        private readonly PickingTriangle[] items;
        private readonly int[] accessCounts;

        public CountingTriangleList(PickingTriangle[] items)
        {
            this.items = items;
            accessCounts = new int[items.Length];
        }

        public int Count => items.Length;
        public int GetAccessCount(int index) => accessCounts[index];

        public PickingTriangle this[int index]
        {
            get
            {
                accessCounts[index]++;
                return items[index];
            }
        }

        public IEnumerator<PickingTriangle> GetEnumerator()
        {
            for (int i = 0; i < items.Length; i++)
                yield return this[i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void RaycastAtomics_BackToFrontAtomics_SkipsOccludedTrianglesAndMatchesListVsReadOnlyList()
    {
        const int atomicCount = 70; // > 64 to also exercise ArrayPool fallback
        var vertices = new List<Vector3>(atomicCount * 3);
        var triangles = new List<PickingTriangle>(atomicCount);
        var atomics = new List<RenderWareModelFile.AtomicBounds>(atomicCount);

        // Register back-to-front along -Z: atomic 0 at z = -140, atomic 69 at z = -2
        for (int a = 0; a < atomicCount; a++)
        {
            float z = -2f * (atomicCount - a);
            int vStart = vertices.Count;
            vertices.Add(new Vector3(-1f, -1f, z));
            vertices.Add(new Vector3( 1f, -1f, z));
            vertices.Add(new Vector3( 0f,  1f, z));
            triangles.Add(new PickingTriangle(0, vStart, vStart + 1, vStart + 2));
            atomics.Add(RenderWareModelFile.ComputeAtomicBounds(vertices, vStart, 3, a, 1));
        }

        BoundingBox wholeBounds = BoundingBoxMath.ComputeBoundingBox(vertices);
        var countingTriangles = new CountingTriangleList(triangles.ToArray());
        IReadOnlyList<Vector3> readOnlyVertices = vertices.AsReadOnly();
        IReadOnlyList<RenderWareModelFile.AtomicBounds> readOnlyAtomics = atomics.AsReadOnly();

        var ray = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));
        float? listHit = AssetJSP.RaycastAtomics(ray, ref wholeBounds, vertices, triangles, atomics);
        float? readOnlyHit = AssetJSP.RaycastAtomics(ray, ref wholeBounds, readOnlyVertices, countingTriangles, readOnlyAtomics);
        float? flatListHit = AssetJSP.RaycastAtomics(ray, ref wholeBounds, vertices, triangles, atomicBounds: null);
        float? flatReadOnlyHit = AssetJSP.RaycastAtomics(ray, ref wholeBounds, readOnlyVertices, new CountingTriangleList(triangles.ToArray()), atomicBounds: null);

        Assert.NotNull(listHit);
        Assert.Equal(12f, listHit.Value, precision: 4);
        Assert.Equal(listHit, readOnlyHit);
        Assert.Equal(listHit, flatListHit);
        Assert.Equal(listHit, flatReadOnlyHit);

        // Only the nearest atomic (last index) should have its triangle accessed
        Assert.Equal(1, countingTriangles.GetAccessCount(atomicCount - 1));
        for (int i = 0; i < atomicCount - 1; i++)
            Assert.Equal(0, countingTriangles.GetAccessCount(i));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void RaycastAtomics_AllocatesZeroBytesAfterWarmup()
    {
        static (List<Vector3> Vertices, List<PickingTriangle> Triangles, List<RenderWareModelFile.AtomicBounds> Atomics, BoundingBox WholeBounds) BuildJspMesh(int count)
        {
            var verts = new List<Vector3>(count * 3);
            var tris = new List<PickingTriangle>(count);
            var bounds = new List<RenderWareModelFile.AtomicBounds>(count);
            for (int a = 0; a < count; a++)
            {
                float z = -2f * (count - a);
                int v = verts.Count;
                verts.Add(new Vector3(-1f, -1f, z));
                verts.Add(new Vector3( 1f, -1f, z));
                verts.Add(new Vector3( 0f,  1f, z));
                tris.Add(new PickingTriangle(0, v, v + 1, v + 2));
                bounds.Add(RenderWareModelFile.ComputeAtomicBounds(verts, v, 3, a, 1));
            }
            return (verts, tris, bounds, BoundingBoxMath.ComputeBoundingBox(verts));
        }

        var mesh32 = BuildJspMesh(32);
        var mesh70 = BuildJspMesh(70);
        BoundingBox whole32 = mesh32.WholeBounds;
        BoundingBox whole70 = mesh70.WholeBounds;
        var ray = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));

        // Warm up JIT and ArrayPool
        Assert.NotNull(AssetJSP.RaycastAtomics(ray, ref whole32, mesh32.Vertices, mesh32.Triangles, mesh32.Atomics));
        Assert.NotNull(AssetJSP.RaycastAtomics(ray, ref whole70, mesh70.Vertices, mesh70.Triangles, mesh70.Atomics));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = AssetJSP.RaycastAtomics(ray, ref whole32, mesh32.Vertices, mesh32.Triangles, mesh32.Atomics);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);

        // Verify ArrayPool (> 64 atomics) also allocates 0 bytes when no concurrent Gen2 GC trims ArrayPool.Shared
        long poolAllocated = -1;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            _ = AssetJSP.RaycastAtomics(ray, ref whole70, mesh70.Vertices, mesh70.Triangles, mesh70.Atomics);
            int gen2Before = GC.CollectionCount(2);
            long poolBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++)
                _ = AssetJSP.RaycastAtomics(ray, ref whole70, mesh70.Vertices, mesh70.Triangles, mesh70.Atomics);
            long poolAfter = GC.GetAllocatedBytesForCurrentThread();
            if (GC.CollectionCount(2) == gen2Before)
            {
                poolAllocated = poolAfter - poolBefore;
                break;
            }
        }
        Assert.Equal(0, poolAllocated);
    }
}
