using IndustrialPark.Assets;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

using Triangle = RenderWareFile.Triangle;

public class CollisionTreeTests
{
    private static Geometry_000F CreateGeometry(Vertex3[] vertices, Triangle[] triangles, BinMeshPLG_050E binMesh = null)
    {
        var morphTarget = new MorphTarget
        {
            hasVertices = 1,
            vertices = vertices,
        };

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.numVertices = vertices.Length;
        geoStruct.numTriangles = triangles.Length;
        geoStruct.morphTargets = [morphTarget];
        geoStruct.triangles = triangles;

        var materialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        materialList.materialList = Array.Empty<Material_0007>();

        RWSection[] extensions = binMesh != null ? [binMesh] : Array.Empty<RWSection>();
        return new Geometry_000F(materialList, geoStruct, new Extension_0003(extensions));
    }

    private static AtomicSector_0009 CreateAtomicSector(Vertex3[] vertices, Triangle[] triangles)
    {
        var atomicStruct = (AtomicSectorStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSectorStruct_0001));
        atomicStruct.vertexArray = vertices;
        atomicStruct.triangleArray = triangles;

        return new AtomicSector_0009
        {
            atomicSectorStruct = atomicStruct,
            atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>()),
        };
    }

    private static Clump_0010 CreateClump(Geometry_000F[] geometries, AtomicFlags[] atomicFlags)
    {
        var geometryList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geometryList.geometryList = geometries;

        var atomics = new Atomic_0014[geometries.Length];
        for (int i = 0; i < geometries.Length; i++)
        {
            var atomicStruct = (AtomicStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicStruct_0001));
            atomicStruct.frameIndex = i;
            atomicStruct.geometryIndex = i;
            atomicStruct.flags = atomicFlags[i];

            var atomic = (Atomic_0014)RuntimeHelpers.GetUninitializedObject(typeof(Atomic_0014));
            atomic.atomicStruct = atomicStruct;
            atomics[i] = atomic;
        }

        return new Clump_0010(
            frameList: null,
            geometryList: geometryList,
            atomicList: atomics,
            clumpExtension: new Extension_0003(Array.Empty<RWSection>()));
    }

    private static (Vertex3[] vertices, Triangle[] triangles) CreateGridMesh(int triangleCount)
    {
        var vertices = new List<Vertex3>();
        var triangles = new Triangle[triangleCount];

        for (int i = 0; i < triangleCount; i++)
        {
            float x = (i % 4) * 10f;
            float y = ((i / 4) % 4) * 10f;
            float z = (i / 16) * 10f;
            ushort baseIndex = (ushort)vertices.Count;
            vertices.Add(new Vertex3(x, y, z));
            vertices.Add(new Vertex3(x + 2f, y, z));
            vertices.Add(new Vertex3(x, y + 2f, z + 1f));
            triangles[i] = new Triangle((ushort)(i % 3), baseIndex, (ushort)(baseIndex + 1), (ushort)(baseIndex + 2));
        }

        return (vertices.ToArray(), triangles);
    }

    private static (Vertex3[] vertices, Triangle[] triangles) CreateDuplicateTriangleMesh()
    {
        // Build spatially separated clusters with repeated identical Triangle structs
        // interleaved across opposite sides of the mesh so SortPolygons reorders them.
        var vertices = new Vertex3[]
        {
            // Left cluster (x around -50)
            new(-50f, 0f, 0f), new(-48f, 0f, 0f), new(-50f, 2f, 0f),
            new(-45f, 0f, 0f), new(-43f, 0f, 0f), new(-45f, 2f, 0f),
            // Middle cluster (x around 0)
            new(0f, 0f, 0f), new(2f, 0f, 0f), new(0f, 2f, 0f),
            new(5f, 0f, 0f), new(7f, 0f, 0f), new(5f, 2f, 0f),
            // Right cluster (x around +50)
            new(50f, 0f, 0f), new(52f, 0f, 0f), new(50f, 2f, 0f),
            new(55f, 0f, 0f), new(57f, 0f, 0f), new(55f, 2f, 0f),
        };

        Triangle leftA = new(0, 0, 1, 2);
        Triangle leftB = new(0, 3, 4, 5);
        Triangle midA = new(1, 6, 7, 8);
        Triangle midB = new(1, 9, 10, 11);
        Triangle rightA = new(2, 12, 13, 14);
        Triangle rightB = new(2, 15, 16, 17);

        // Interleave right, left, middle, and exact duplicates of each
        var triangles = new[]
        {
            rightA,
            leftA,
            midA,
            rightA, // duplicate of index 0
            leftA,  // duplicate of index 1
            rightB,
            leftB,
            midA,   // duplicate of index 2
            rightB, // duplicate of index 5
            leftB,  // duplicate of index 6
            midB,
            midB,   // duplicate of index 10
        };

        return (vertices, triangles);
    }

    private static ColTreeStruct_0001 GetColTreeStruct(CollisionPLG_011D plg) =>
        (ColTreeStruct_0001)((ColTree_002C)plg.colTree).colTreeStruct;

    private static void AssertBijectiveMap(IEnumerable<int> map, int expectedCount)
    {
        int[] values = map.ToArray();
        Assert.Equal(expectedCount, values.Length);
        Array.Sort(values);
        for (int i = 0; i < expectedCount; i++)
        {
            Assert.Equal(i, values[i]);
        }
    }

    private static void AssertBijectiveMap(IEnumerable<ushort> map, int expectedCount)
    {
        AssertBijectiveMap(map.Select(v => (int)v), expectedCount);
    }

    [Fact]
    public void Collis31_UniqueMesh_ProducesBijectiveTriangleMapForGeometryAndAtomic()
    {
        var (vertices, triangles) = CreateGridMesh(24);

        var geomResult = new Collis_31().RpCollisionGeometryBuildData(CreateGeometry(vertices, triangles));
        Assert.Equal(geomResult.leafNodes.Length - 1, geomResult.branchNodes.Length);
        Assert.True(geomResult.branchNodes.Length > 0);
        Assert.Equal(triangles.Length, geomResult.leafNodes.Sum(l => (int)l.numPolygons));
        AssertBijectiveMap(geomResult.triangleMap, triangles.Length);

        var atomicResult = new Collis_31().RpCollisionAtomicBuildData(CreateAtomicSector(vertices, triangles));
        Assert.Equal(geomResult.branchNodes.Length, atomicResult.branchNodes.Length);
        Assert.Equal(geomResult.leafNodes.Length, atomicResult.leafNodes.Length);
        Assert.Equal(geomResult.triangleMap, atomicResult.triangleMap);
    }

    [Fact]
    public void Collis31_DuplicateTriangles_ProducesBijectiveTriangleMapWithoutDroppingDuplicates()
    {
        var (vertices, triangles) = CreateDuplicateTriangleMesh();

        var geomResult = new Collis_31().RpCollisionGeometryBuildData(CreateGeometry(vertices, triangles));
        Assert.True(geomResult.branchNodes.Length > 0);
        AssertBijectiveMap(geomResult.triangleMap, triangles.Length);

        var atomicResult = new Collis_31().RpCollisionAtomicBuildData(CreateAtomicSector(vertices, triangles));
        Assert.True(atomicResult.branchNodes.Length > 0);
        AssertBijectiveMap(atomicResult.triangleMap, triangles.Length);
        Assert.Equal(geomResult.triangleMap, atomicResult.triangleMap);
    }

    [Fact]
    public void Collis31_SmallSingleLeafMesh_PreservesIdentityMap()
    {
        var (vertices, triangles) = CreateGridMesh(3);

        var geomResult = new Collis_31().RpCollisionGeometryBuildData(CreateGeometry(vertices, triangles));
        Assert.Empty(geomResult.branchNodes);
        Assert.Single(geomResult.leafNodes);
        Assert.Equal((ushort)0, geomResult.leafNodes[0].firstPolygon);
        Assert.Equal((ushort)3, geomResult.leafNodes[0].numPolygons);
        Assert.Equal([0, 1, 2], geomResult.triangleMap);

        var atomicResult = new Collis_31().RpCollisionAtomicBuildData(CreateAtomicSector(vertices, triangles));
        Assert.Empty(atomicResult.branchNodes);
        Assert.Single(atomicResult.leafNodes);
        Assert.Equal([0, 1, 2], atomicResult.triangleMap);
    }

    [Fact]
    public void Collis36_UniqueMesh_SortTrianglesFalseAndTrue_ProduceConsistentResults()
    {
        var (vertices, originalTriangles) = CreateGridMesh(24);

        var geomUnsorted = CreateGeometry(vertices, (Triangle[])originalTriangles.Clone());
        var plgUnsorted = new Collis_36().RpCollisionGeometryBuildData(geomUnsorted, sortTriangles: false);
        var treeUnsorted = GetColTreeStruct(plgUnsorted);

        Assert.Equal(1, treeUnsorted.useMap);
        Assert.True(treeUnsorted.numSplits > 0);
        AssertBijectiveMap(treeUnsorted.triangleArray, originalTriangles.Length);
        Assert.Equal(originalTriangles, geomUnsorted.geometryStruct.triangles);

        var geomSorted = CreateGeometry(vertices, (Triangle[])originalTriangles.Clone());
        var plgSorted = new Collis_36().RpCollisionGeometryBuildData(geomSorted, sortTriangles: true);
        var treeSorted = GetColTreeStruct(plgSorted);

        Assert.Equal(0, treeSorted.useMap);
        Assert.Null(treeSorted.triangleArray);
        Assert.Equal(treeUnsorted.numSplits, treeSorted.numSplits);
        for (int i = 0; i < originalTriangles.Length; i++)
        {
            Assert.Equal(originalTriangles[treeUnsorted.triangleArray[i]], geomSorted.geometryStruct.triangles[i]);
        }

        var atomicUnsorted = CreateAtomicSector(vertices, (Triangle[])originalTriangles.Clone());
        var atomicPlgUnsorted = new Collis_36().RpCollisionAtomicBuildData(atomicUnsorted, sortTriangles: false);
        var atomicTreeUnsorted = GetColTreeStruct(atomicPlgUnsorted);
        Assert.Equal(treeUnsorted.triangleArray, atomicTreeUnsorted.triangleArray);

        var atomicSorted = CreateAtomicSector(vertices, (Triangle[])originalTriangles.Clone());
        var atomicPlgSorted = new Collis_36().RpCollisionAtomicBuildData(atomicSorted, sortTriangles: true);
        var atomicTreeSorted = GetColTreeStruct(atomicPlgSorted);
        Assert.Equal(0, atomicTreeSorted.useMap);
        Assert.Null(atomicTreeSorted.triangleArray);
        Assert.Equal(geomSorted.geometryStruct.triangles, atomicSorted.atomicSectorStruct.triangleArray);
    }

    [Fact]
    public void Collis36_DuplicateTriangles_SortTrianglesFalseAndTrue_PreserveEveryTriangle()
    {
        var (vertices, originalTriangles) = CreateDuplicateTriangleMesh();

        var geomUnsorted = CreateGeometry(vertices, (Triangle[])originalTriangles.Clone());
        var plgUnsorted = new Collis_36().RpCollisionGeometryBuildData(geomUnsorted, sortTriangles: false);
        var treeUnsorted = GetColTreeStruct(plgUnsorted);

        Assert.Equal(1, treeUnsorted.useMap);
        Assert.True(treeUnsorted.numSplits > 0);
        AssertBijectiveMap(treeUnsorted.triangleArray, originalTriangles.Length);

        var geomSorted = CreateGeometry(vertices, (Triangle[])originalTriangles.Clone());
        var plgSorted = new Collis_36().RpCollisionGeometryBuildData(geomSorted, sortTriangles: true);
        var treeSorted = GetColTreeStruct(plgSorted);

        Assert.Equal(0, treeSorted.useMap);
        Assert.Null(treeSorted.triangleArray);
        for (int i = 0; i < originalTriangles.Length; i++)
        {
            Assert.Equal(originalTriangles[treeUnsorted.triangleArray[i]], geomSorted.geometryStruct.triangles[i]);
        }

        var atomicSorted = CreateAtomicSector(vertices, (Triangle[])originalTriangles.Clone());
        var atomicPlgSorted = new Collis_36().RpCollisionAtomicBuildData(atomicSorted, sortTriangles: true);
        var atomicTreeSorted = GetColTreeStruct(atomicPlgSorted);

        Assert.Equal(0, atomicTreeSorted.useMap);
        Assert.Null(atomicTreeSorted.triangleArray);
        Assert.Equal(geomSorted.geometryStruct.triangles, atomicSorted.atomicSectorStruct.triangleArray);
    }

    [Fact]
    public void Collis36_SmallSingleLeafMesh_PreservesIdentityMapAndOrder()
    {
        var (vertices, originalTriangles) = CreateGridMesh(3);

        var geomUnsorted = CreateGeometry(vertices, (Triangle[])originalTriangles.Clone());
        var plgUnsorted = new Collis_36().RpCollisionGeometryBuildData(geomUnsorted, sortTriangles: false);
        var treeUnsorted = GetColTreeStruct(plgUnsorted);

        Assert.Equal((ushort)0, treeUnsorted.numSplits);
        Assert.Equal((ushort)3, treeUnsorted.numTriangles);
        Assert.Equal(new ushort[] { 0, 1, 2 }, treeUnsorted.triangleArray);

        var geomSorted = CreateGeometry(vertices, (Triangle[])originalTriangles.Clone());
        var plgSorted = new Collis_36().RpCollisionGeometryBuildData(geomSorted, sortTriangles: true);
        var treeSorted = GetColTreeStruct(plgSorted);

        Assert.Equal((ushort)0, treeSorted.numSplits);
        Assert.Equal(0, treeSorted.useMap);
        Assert.Null(treeSorted.triangleArray);
        Assert.Equal(originalTriangles, geomSorted.geometryStruct.triangles);
    }

    [Fact]
    public void Collis36_MidpointSplitFallback_PreservesBijectiveMapForOverlappingDuplicates()
    {
        // > 0xef (239) identical triangles force FindDividingPlane to fail and trigger the midpoint split fallback.
        const int count = 260;
        var vertices = new Vertex3[]
        {
            new(0f, 0f, 0f),
            new(1f, 0f, 0f),
            new(0f, 1f, 0f),
        };
        var triangles = Enumerable.Range(0, count).Select(_ => new Triangle(0, 0, 1, 2)).ToArray();

        var plg = new Collis_36().RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()), sortTriangles: false);
        var tree = GetColTreeStruct(plg);

        Assert.True(tree.numSplits > 0);
        AssertBijectiveMap(tree.triangleArray, count);
    }

    [Fact]
    public void CollisJspInfo_UniqueMesh_PreservesAllTriangleMetadataAndLeafChains()
    {
        var (vertices, triangles) = CreateGridMesh(16);
        int[] indices = triangles.SelectMany(t => new int[] { t.vertex1, t.vertex2, t.vertex3 }).ToArray();
        var binMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = indices.Length,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = 0,
                    indexCount = indices.Length,
                    vertexIndices = indices,
                }
            ]
        };

        var geometry = CreateGeometry(vertices, triangles, binMesh);
        var clump = CreateClump([geometry], [AtomicFlags.Render | AtomicFlags.CollisionTest]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        Assert.True(result.branchNodes.Length > 0);
        Assert.Equal(16, result.triangles.Length);
        Assert.Equal(Enumerable.Range(0, 16).Select(i => i * 3).ToArray(), result.triangles.Select(t => t.rawIdx).OrderBy(x => x).ToArray());
        Assert.Equal(Enumerable.Range(0, 16).Select(i => (ushort)(i * 3)).ToArray(), result.triangles.Select(t => t.meshVertIndex).OrderBy(x => x).ToArray());

        // Number of leaf chains (triangles without kCLUMPCOLL_HASNEXT) must equal branchNodes.Length + 1
        int leafChainEnds = result.triangles.Count(t => (t.flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT) == 0);
        Assert.Equal(result.branchNodes.Length + 1, leafChainEnds);
    }

    [Fact]
    public void CollisJspInfo_DuplicateTriangles_PreservesDistinctMetadataEntries()
    {
        var (vertices, triangles) = CreateDuplicateTriangleMesh();
        int[] indices = triangles.SelectMany(t => new int[] { t.vertex1, t.vertex2, t.vertex3 }).ToArray();

        // Split the duplicate triangles across two materials in BinMeshPLG_050E? No, keep identical materialIndex=0
        // so RenderWareFile.Triangle values are strictly equal while rawIdx and meshVertIndex are distinct!
        var binMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = indices.Length,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = 0,
                    indexCount = indices.Length,
                    vertexIndices = indices,
                }
            ]
        };

        var geometry = CreateGeometry(vertices, triangles, binMesh);
        var clump = CreateClump([geometry], [AtomicFlags.Render | AtomicFlags.CollisionTest]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        Assert.True(result.branchNodes.Length > 0);
        Assert.Equal(triangles.Length, result.triangles.Length);

        // Before the fix, Array.IndexOf mapped duplicate triangles to the first matching index,
        // overwriting distinct rawIdx and meshVertIndex entries.
        int[] expectedRawIndices = Enumerable.Range(0, triangles.Length).Select(i => i * 3).ToArray();
        ushort[] expectedMeshVertIndices = Enumerable.Range(0, triangles.Length).Select(i => (ushort)(i * 3)).ToArray();

        Assert.Equal(expectedRawIndices, result.triangles.Select(t => t.rawIdx).OrderBy(x => x).ToArray());
        Assert.Equal(expectedMeshVertIndices, result.triangles.Select(t => t.meshVertIndex).OrderBy(x => x).ToArray());
    }

    [Fact]
    public void CollisJspInfo_SmallSingleLeafMesh_PreservesIdentityOrderAndChainFlag()
    {
        var (vertices, triangles) = CreateGridMesh(3);
        int[] indices = triangles.SelectMany(t => new int[] { t.vertex1, t.vertex2, t.vertex3 }).ToArray();
        var binMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = indices.Length,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = 1,
                    indexCount = indices.Length,
                    vertexIndices = indices,
                }
            ]
        };

        var geometry = CreateGeometry(vertices, triangles, binMesh);
        var clump = CreateClump([geometry], [AtomicFlags.Render | AtomicFlags.CollisionTest]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        Assert.Empty(result.branchNodes);
        Assert.Equal(3, result.triangles.Length);
        Assert.Equal([0, 3, 6], result.triangles.Select(t => t.rawIdx).ToArray());
        Assert.Equal(new ushort[] { 0, 3, 6 }, result.triangles.Select(t => t.meshVertIndex).ToArray());
        Assert.True((result.triangles[0].flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT) != 0);
        Assert.True((result.triangles[1].flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT) != 0);
        Assert.True((result.triangles[2].flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT) == 0);
    }
}
