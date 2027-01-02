using IndustrialPark.Assets;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Models.CollisionTree;

namespace IndustrialParkTest.Assets;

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

    private static (Vertex3[] vertices, Triangle[] triangles) CreateRegularGridMesh(int cellsPerSide)
    {
        int vertsPerSide = cellsPerSide + 1;
        var vertices = new Vertex3[vertsPerSide * vertsPerSide];
        for (int z = 0; z < vertsPerSide; z++)
        {
            for (int x = 0; x < vertsPerSide; x++)
            {
                float y = (float)(Math.Sin(x * 0.25) * Math.Cos(z * 0.25) * 2.0);
                vertices[z * vertsPerSide + x] = new Vertex3(x * 2f, y, z * 2f);
            }
        }

        var triangles = new Triangle[cellsPerSide * cellsPerSide * 2];
        int t = 0;
        for (int z = 0; z < cellsPerSide; z++)
        {
            for (int x = 0; x < cellsPerSide; x++)
            {
                ushort v00 = (ushort)(z * vertsPerSide + x);
                ushort v10 = (ushort)(v00 + 1);
                ushort v01 = (ushort)(v00 + vertsPerSide);
                ushort v11 = (ushort)(v01 + 1);
                triangles[t++] = new Triangle(0, v00, v10, v01);
                triangles[t++] = new Triangle(0, v10, v11, v01);
            }
        }

        return (vertices, triangles);
    }

    private static Clump_0010 CreateJspClump(Vertex3[] vertices, Triangle[] triangles)
    {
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
        return CreateClump([geometry], [AtomicFlags.Render | AtomicFlags.CollisionTest]);
    }

    private static (Vertex3[] vertices, Triangle[] triangles) CreateMidpointSplitFallbackMesh(int count = 260)
    {
        var vertices = new Vertex3[]
        {
            new(0f, 0f, 0f),
            new(1f, 0f, 0f),
            new(0f, 1f, 0f),
        };
        var triangles = Enumerable.Range(0, count).Select(_ => new Triangle(0, 0, 1, 2)).ToArray();
        return (vertices, triangles);
    }

    private sealed class ReferenceFullScanCollis31 : Collis_Shared
    {
        private RpCollBSPBranchNode[] branchNodes;
        private RpCollBSPLeafNode[] leafNodes;

        private static void FullScanSetSortVertices(BuildData data)
        {
            for (int iVert = 0; iVert < data.numVertices; iVert++)
                data.vertices[iVert].flags = 0;

            for (int iPoly = 0; iPoly < data.numPolygons; iPoly++)
            {
                Triangle poly = data.polygons[data.polygonOffset + iPoly].poly;
                data.vertices[poly.vertex2].flags++;
                data.vertices[poly.vertex1].flags++;
                data.vertices[poly.vertex3].flags++;
            }

            int iSort = 0;
            for (int iVert = 0; iVert < data.numVertices; iVert++)
            {
                if (data.vertices[iVert].flags != 0)
                    data.sortVertIndices[iSort++] = iVert;
            }
            data.numSortVerts = iSort;
        }

        protected override BuildSector BuildTreeGenerate(BuildData data)
        {
            int plane = 0;
            float value = 0;

            FullScanSetSortVertices(data);

            if (data.bspDepth >= rpCOLLTREE_MAXDEPTH || data.numPolygons < rpCOLLTREE_MIN_POLYGONS_FOR_SPLIT || !FindDividingPlane(data, ref plane, ref value))
            {
                return new BuildPolySector((ushort)data.numPolygons, (ushort)data.polygonOffset);
            }

            data.bspDepth++;
            SetClipCodes(data, plane, value);
            GetClipStats(data, plane, value, out ClipStats stats);
            SortPolygons(data);

            BuildPlaneSector planeSector = new BuildPlaneSector(plane, stats.leftValue, stats.rightValue);

            BuildData subdata = data.Clone();
            subdata.numPolygons = stats.nLeft;
            SETCOORD(ref subdata.bbox.Maximum, plane, stats.leftValue);
            planeSector.leftSubTree = BuildTreeGenerate(subdata);

            subdata = data.Clone();
            subdata.numPolygons = stats.nRight;
            subdata.polygonOffset = data.polygonOffset + stats.nLeft;
            SETCOORD(ref subdata.bbox.Minimum, plane, stats.rightValue);
            planeSector.rightSubTree = BuildTreeGenerate(subdata);

            return planeSector;
        }

        public CollisionPLG_011D_Pre36001 Build(Vertex3[] vertices, Triangle[] triangles)
        {
            BuildData data = new BuildData(vertices.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray(), triangles);
            BuildSector tree = BuildTreeGenerate(data);

            leafNodes = new RpCollBSPLeafNode[BuildTreeCountLeafNodes(tree)];
            branchNodes = new RpCollBSPBranchNode[leafNodes.Length - 1];

            int iBranch = 0;
            int iLeaf = 0;
            int numTotalPolygons = 0;
            ConvertNode(tree, ref iBranch, ref iLeaf, ref numTotalPolygons);

            int[] triangleMap = new int[triangles.Length];
            for (int iTri = 0; iTri < triangles.Length; iTri++)
                triangleMap[iTri] = data.polygons[iTri].origIndex;

            return new CollisionPLG_011D_Pre36001(branchNodes, leafNodes, triangleMap);
        }

        private ushort ConvertNode(BuildSector sector, ref int iBranch, ref int iLeaf, ref int numTotalPolygons)
        {
            if (sector.type < 0)
            {
                BuildPolySector polySector = (BuildPolySector)sector;
                ref RpCollBSPLeafNode node = ref leafNodes[iLeaf];
                node.numPolygons = polySector.numPolygons;
                node.firstPolygon = polySector.iFirstPolygon;
                numTotalPolygons += node.numPolygons;
                return (ushort)iLeaf++;
            }

            BuildPlaneSector planeSector = (BuildPlaneSector)sector;
            ref RpCollBSPBranchNode branch = ref branchNodes[iBranch];
            branch.type = (SectorAxis)planeSector.type;
            branch.leftValue = planeSector.leftValue;
            branch.rightValue = planeSector.rightValue;
            branch.leftType = (planeSector.leftSubTree.type < 0) ? SectorType.rpCOLLBSP_LEAF_NODE : SectorType.rpCOLLBSP_BRANCH_NODE;
            branch.rightType = (planeSector.rightSubTree.type < 0) ? SectorType.rpCOLLBSP_LEAF_NODE : SectorType.rpCOLLBSP_BRANCH_NODE;

            ushort currentIndex = (ushort)iBranch++;
            branch.leftNode = ConvertNode(planeSector.leftSubTree, ref iBranch, ref iLeaf, ref numTotalPolygons);
            branch.rightNode = ConvertNode(planeSector.rightSubTree, ref iBranch, ref iLeaf, ref numTotalPolygons);
            return currentIndex;
        }
    }

    private sealed class ReferenceFullScanCollis36 : Collis_Shared
    {
        private const int rpCOLLSECTOR_CONTENTS_MAXCOUNT = 0xef;
        private const int rpCOLLSECTOR_CONTENTS_SPLIT = 0xff;
        private const int rpCOLLSECTOR_TYPE_NEG = 0x1;

        private static void FullScanSetSortVertices(BuildData data)
        {
            for (int iVert = 0; iVert < data.numVertices; iVert++)
                data.vertices[iVert].flags = 0;

            for (int iPoly = 0; iPoly < data.numPolygons; iPoly++)
            {
                Triangle poly = data.polygons[data.polygonOffset + iPoly].poly;
                data.vertices[poly.vertex2].flags++;
                data.vertices[poly.vertex1].flags++;
                data.vertices[poly.vertex3].flags++;
            }

            int iSort = 0;
            for (int iVert = 0; iVert < data.numVertices; iVert++)
            {
                if (data.vertices[iVert].flags != 0)
                    data.sortVertIndices[iSort++] = iVert;
            }
            data.numSortVerts = iSort;
        }

        protected override BuildSector BuildTreeGenerate(BuildData data)
        {
            int plane = 0;
            float value = 0;
            ClipStats stats;

            if (data.numPolygons < rpCOLLTREE_MIN_POLYGONS_FOR_SPLIT)
            {
                return new BuildPolySector((ushort)data.numPolygons, (ushort)data.polygonOffset);
            }
            else if (data.bspDepth < rpCOLLTREE_MAXDEPTH)
            {
                FullScanSetSortVertices(data);

                if (FindDividingPlane(data, ref plane, ref value))
                {
                    SetClipCodes(data, plane, value);
                    GetClipStats(data, plane, value, out stats);
                    SortPolygons(data);
                }
                else if (data.numPolygons <= rpCOLLSECTOR_CONTENTS_MAXCOUNT)
                {
                    return new BuildPolySector((ushort)data.numPolygons, (ushort)data.polygonOffset);
                }
                else
                {
                    plane = 0;
                    stats = new ClipStats
                    {
                        leftValue = data.bbox.Maximum.X,
                        rightValue = data.bbox.Minimum.X,
                        nLeft = data.numPolygons >> 1,
                        nRight = data.numPolygons - (data.numPolygons >> 1),
                    };
                }
            }
            else if (data.numPolygons <= rpCOLLSECTOR_CONTENTS_MAXCOUNT)
            {
                return new BuildPolySector((ushort)data.numPolygons, (ushort)data.polygonOffset);
            }
            else
            {
                throw new Exception("Max tree depth reached with too many triangles remaining for a leaf node.");
            }

            data.bspDepth++;
            BuildPlaneSector planeSector = new BuildPlaneSector(plane, stats.leftValue, stats.rightValue);

            BuildData subdata = data.Clone();
            subdata.numPolygons = stats.nLeft;
            SETCOORD(ref subdata.bbox.Maximum, plane, stats.leftValue);
            planeSector.leftSubTree = BuildTreeGenerate(subdata);

            subdata = data.Clone();
            subdata.numPolygons = stats.nRight;
            subdata.polygonOffset = data.polygonOffset + stats.nLeft;
            SETCOORD(ref subdata.bbox.Minimum, plane, stats.rightValue);
            planeSector.rightSubTree = BuildTreeGenerate(subdata);

            return planeSector;
        }

        public ColTreeStruct_0001 Build(Vertex3[] vertices, Triangle[] triangles)
        {
            BuildData buildData = new BuildData(vertices.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray(), (Triangle[])triangles.Clone());
            BuildSector rootSector = BuildTreeGenerate(buildData);

            int numSplits = BuildTreeCountLeafNodes(rootSector) - 1;
            ushort[] map = new ushort[buildData.numPolygons];
            for (int iTri = 0; iTri < buildData.numPolygons; iTri++)
                map[iTri] = (ushort)buildData.polygons[iTri].origIndex;

            Split[] splits = new Split[numSplits];
            for (int i = 0; i < numSplits; i++)
                splits[i] = new Split { negativeSector = new Sector(), positiveSector = new Sector() };

            if (rootSector.type >= 0)
            {
                int iSplit = 0;
                void ProcessSector(BuildSector sector, Sector reff = null)
                {
                    Split split = splits[iSplit];
                    BuildPlaneSector planeSector = (BuildPlaneSector)sector;
                    if (reff != null)
                        reff.referenceIndex = (ushort)iSplit;
                    iSplit++;

                    split.positiveSector.type = (SectorAxis)(byte)planeSector.type;
                    split.negativeSector.type = (SectorAxis)(byte)(planeSector.type | rpCOLLSECTOR_TYPE_NEG);
                    split.negativeSector.splitPosition = planeSector.leftValue;
                    split.positiveSector.splitPosition = planeSector.rightValue;

                    if (planeSector.rightSubTree.type < 0)
                    {
                        BuildPolySector polySector = (BuildPolySector)planeSector.rightSubTree;
                        split.positiveSector.triangleAmount = (byte)polySector.numPolygons;
                        split.positiveSector.referenceIndex = polySector.iFirstPolygon;
                    }
                    else
                    {
                        split.positiveSector.triangleAmount = rpCOLLSECTOR_CONTENTS_SPLIT;
                        ProcessSector(planeSector.rightSubTree, split.positiveSector);
                    }

                    if (planeSector.leftSubTree.type < 0)
                    {
                        BuildPolySector polySector = (BuildPolySector)planeSector.leftSubTree;
                        split.negativeSector.triangleAmount = (byte)polySector.numPolygons;
                        split.negativeSector.referenceIndex = polySector.iFirstPolygon;
                    }
                    else
                    {
                        split.negativeSector.triangleAmount = rpCOLLSECTOR_CONTENTS_SPLIT;
                        ProcessSector(planeSector.leftSubTree, split.negativeSector);
                    }
                }
                ProcessSector(rootSector);
            }

            return new ColTreeStruct_0001
            {
                useMap = 1,
                boxMaximum = new Vertex3(buildData.bbox.Maximum.X, buildData.bbox.Maximum.Y, buildData.bbox.Maximum.Z),
                boxMinimum = new Vertex3(buildData.bbox.Minimum.X, buildData.bbox.Minimum.Y, buildData.bbox.Minimum.Z),
                numTriangles = (ushort)buildData.numPolygons,
                numSplits = (ushort)numSplits,
                splitArray = splits,
                triangleArray = map,
            };
        }
    }

    private sealed class ReferenceFullScanJspBuilder : Collis_Shared
    {
        public ReferenceFullScanJspBuilder() : base(minPolygonsForSplit: 5) { }

        private static void FullScanSetSortVertices(BuildData data)
        {
            for (int iVert = 0; iVert < data.numVertices; iVert++)
                data.vertices[iVert].flags = 0;

            for (int iPoly = 0; iPoly < data.numPolygons; iPoly++)
            {
                Triangle poly = data.polygons[data.polygonOffset + iPoly].poly;
                data.vertices[poly.vertex2].flags++;
                data.vertices[poly.vertex1].flags++;
                data.vertices[poly.vertex3].flags++;
            }

            int iSort = 0;
            for (int iVert = 0; iVert < data.numVertices; iVert++)
            {
                if (data.vertices[iVert].flags != 0)
                    data.sortVertIndices[iSort++] = iVert;
            }
            data.numSortVerts = iSort;
        }

        protected override BuildSector BuildTreeGenerate(BuildData data)
        {
            int plane = 0;
            float value = 0;

            FullScanSetSortVertices(data);

            if (data.bspDepth >= rpCOLLTREE_MAXDEPTH || data.numPolygons < rpCOLLTREE_MIN_POLYGONS_FOR_SPLIT || !FindDividingPlane(data, ref plane, ref value))
            {
                return new BuildPolySector((ushort)data.numPolygons, (ushort)data.polygonOffset);
            }

            data.bspDepth++;
            SetClipCodes(data, plane, value);
            GetClipStats(data, plane, value, out ClipStats stats);
            SortPolygons(data);

            BuildPlaneSector planeSector = new BuildPlaneSector(plane, stats.leftValue, stats.rightValue);

            BuildData subdata = data.Clone();
            subdata.numPolygons = stats.nLeft;
            SETCOORD(ref subdata.bbox.Maximum, plane, stats.leftValue);
            planeSector.leftSubTree = BuildTreeGenerate(subdata);

            subdata = data.Clone();
            subdata.numPolygons = stats.nRight;
            subdata.polygonOffset = data.polygonOffset + stats.nLeft;
            SETCOORD(ref subdata.bbox.Minimum, plane, stats.rightValue);
            planeSector.rightSubTree = BuildTreeGenerate(subdata);

            return planeSector;
        }

        public (xClumpCollBSPBranchNode[] branchNodes, xClumpCollBSPTriangle[] triangles) Build(Vertex3[] vertices, Triangle[] triangles)
        {
            BuildData data = new BuildData(vertices.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray(), triangles);
            BuildSector tree = BuildTreeGenerate(data);

            var branchNodes = new xClumpCollBSPBranchNode[BuildTreeCountLeafNodes(tree) - 1];
            var outTris = new xClumpCollBSPTriangle[triangles.Length];
            var srcTris = new xClumpCollBSPTriangle[triangles.Length];
            for (int i = 0; i < triangles.Length; i++)
            {
                srcTris[i] = new xClumpCollBSPTriangle
                {
                    atomIndex = 0,
                    matIndex = 0,
                    meshVertIndex = (ushort)(i * 3),
                    rawIdx = i * 3,
                    flags = ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT | ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISVISIBLE | ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISSOLID,
                };
            }

            ushort[] triangleMap = new ushort[triangles.Length];
            for (int i = 0; i < triangles.Length; i++)
                triangleMap[i] = (ushort)data.polygons[i].origIndex;

            int iBranch = 0;
            int numTotalPolygons = 0;
            ushort ConvertNode(BuildSector sector)
            {
                if (sector.type < 0)
                {
                    BuildPolySector polySector = (BuildPolySector)sector;
                    int last = polySector.iFirstPolygon + polySector.numPolygons;
                    for (int i = polySector.iFirstPolygon; i < last; i++)
                    {
                        outTris[i] = srcTris[triangleMap[i]];
                        if (i == last - 1)
                            outTris[i].flags &= ~ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT;
                    }
                    int triIndex = numTotalPolygons;
                    numTotalPolygons += polySector.numPolygons;
                    return (ushort)triIndex;
                }

                BuildPlaneSector planeSector = (BuildPlaneSector)sector;
                ref xClumpCollBSPBranchNode branch = ref branchNodes[iBranch];
                branch.LeftAxis = planeSector.type switch { 0 => ClumpAxis.X, 4 => ClumpAxis.Y, 8 => ClumpAxis.Z, _ => ClumpAxis.Unknown };
                branch.RightAxis = branch.LeftAxis;
                branch.LeftValue = planeSector.leftValue;
                branch.RightValue = planeSector.rightValue;
                branch.LeftType = (planeSector.leftSubTree.type < 0) ? ClumpCollType.Leaf : ClumpCollType.Branch;
                branch.RightType = (planeSector.rightSubTree.type < 0) ? ClumpCollType.Leaf : ClumpCollType.Branch;
                ushort currentIndex = (ushort)iBranch++;
                branch.LeftIndex = ConvertNode(planeSector.leftSubTree);
                branch.RightIndex = ConvertNode(planeSector.rightSubTree);
                return currentIndex;
            }

            ConvertNode(tree);
            return (branchNodes, outTris);
        }
    }

    private sealed class VisitStampTestHarness : Collis_Shared
    {
        public (int[] leftSortVerts, int[] rightSortVerts, int stampAfter) TestSiblingCloneStampIsolation()
        {
            var vertices = new[]
            {
                new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0),
                new Vector3(10, 0, 0), new Vector3(11, 0, 0), new Vector3(10, 1, 0),
            };
            var triangles = new[]
            {
                new Triangle(0, 0, 1, 2),
                new Triangle(0, 3, 4, 5),
            };

            var root = new BuildData(vertices, triangles);
            SetSortVertices(root);

            var left = root.Clone();
            left.polygonOffset = 0;
            left.numPolygons = 1;
            SetSortVertices(left);
            int[] leftIndices = left.sortVertIndices.Take(left.numSortVerts).OrderBy(i => i).ToArray();

            var right = root.Clone();
            right.polygonOffset = 1;
            right.numPolygons = 1;
            SetSortVertices(right);
            int[] rightIndices = right.sortVertIndices.Take(right.numSortVerts).OrderBy(i => i).ToArray();

            return (leftIndices, rightIndices, root.visitStampCounter.value);
        }

        public (int numSortVerts, int counterValue, int[] vertexStamps) TestStampWraparoundReset()
        {
            var vertices = new[]
            {
                new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0),
                new Vector3(5, 0, 0), new Vector3(6, 0, 0),
            };
            var triangles = new[]
            {
                new Triangle(0, 0, 1, 2),
            };

            var data = new BuildData(vertices, triangles);
            data.visitStampCounter.value = int.MaxValue;
            for (int i = 0; i < data.numVertices; i++)
                data.vertices[i].visitStamp = int.MaxValue;

            SetSortVertices(data);

            return (data.numSortVerts, data.visitStampCounter.value, data.vertices.Select(v => v.visitStamp).ToArray());
        }
    }

    private static void AssertCollis31ExactParity(CollisionPLG_011D_Pre36001 expected, CollisionPLG_011D_Pre36001 actual)
    {
        Assert.Equal(expected.branchNodes.Length, actual.branchNodes.Length);
        for (int i = 0; i < expected.branchNodes.Length; i++)
        {
            Assert.Equal(expected.branchNodes[i].type, actual.branchNodes[i].type);
            Assert.Equal(expected.branchNodes[i].leftType, actual.branchNodes[i].leftType);
            Assert.Equal(expected.branchNodes[i].rightType, actual.branchNodes[i].rightType);
            Assert.Equal(expected.branchNodes[i].leftNode, actual.branchNodes[i].leftNode);
            Assert.Equal(expected.branchNodes[i].rightNode, actual.branchNodes[i].rightNode);
            Assert.Equal(expected.branchNodes[i].leftValue, actual.branchNodes[i].leftValue);
            Assert.Equal(expected.branchNodes[i].rightValue, actual.branchNodes[i].rightValue);
        }

        Assert.Equal(expected.leafNodes.Length, actual.leafNodes.Length);
        for (int i = 0; i < expected.leafNodes.Length; i++)
        {
            Assert.Equal(expected.leafNodes[i].firstPolygon, actual.leafNodes[i].firstPolygon);
            Assert.Equal(expected.leafNodes[i].numPolygons, actual.leafNodes[i].numPolygons);
        }

        Assert.Equal(expected.triangleMap, actual.triangleMap);
    }

    private static void AssertCollis36ExactParity(ColTreeStruct_0001 expected, ColTreeStruct_0001 actual)
    {
        Assert.Equal(expected.useMap, actual.useMap);
        Assert.Equal(expected.numTriangles, actual.numTriangles);
        Assert.Equal(expected.numSplits, actual.numSplits);
        Assert.Equal(expected.boxMinimum.X, actual.boxMinimum.X);
        Assert.Equal(expected.boxMinimum.Y, actual.boxMinimum.Y);
        Assert.Equal(expected.boxMinimum.Z, actual.boxMinimum.Z);
        Assert.Equal(expected.boxMaximum.X, actual.boxMaximum.X);
        Assert.Equal(expected.boxMaximum.Y, actual.boxMaximum.Y);
        Assert.Equal(expected.boxMaximum.Z, actual.boxMaximum.Z);
        Assert.Equal(expected.splitArray.Length, actual.splitArray.Length);

        for (int i = 0; i < expected.splitArray.Length; i++)
        {
            Assert.Equal(expected.splitArray[i].negativeSector.type, actual.splitArray[i].negativeSector.type);
            Assert.Equal(expected.splitArray[i].negativeSector.triangleAmount, actual.splitArray[i].negativeSector.triangleAmount);
            Assert.Equal(expected.splitArray[i].negativeSector.referenceIndex, actual.splitArray[i].negativeSector.referenceIndex);
            Assert.Equal(expected.splitArray[i].negativeSector.splitPosition, actual.splitArray[i].negativeSector.splitPosition);

            Assert.Equal(expected.splitArray[i].positiveSector.type, actual.splitArray[i].positiveSector.type);
            Assert.Equal(expected.splitArray[i].positiveSector.triangleAmount, actual.splitArray[i].positiveSector.triangleAmount);
            Assert.Equal(expected.splitArray[i].positiveSector.referenceIndex, actual.splitArray[i].positiveSector.referenceIndex);
            Assert.Equal(expected.splitArray[i].positiveSector.splitPosition, actual.splitArray[i].positiveSector.splitPosition);
        }

        Assert.Equal(expected.triangleArray, actual.triangleArray);
    }

    private static void AssertJspExactParity(
        xClumpCollBSPBranchNode[] expectedBranches,
        xClumpCollBSPTriangle[] expectedTriangles,
        HI_Tags_BEEF01 actual)
    {
        Assert.Equal(expectedBranches.Length, actual.branchNodes.Length);
        for (int i = 0; i < expectedBranches.Length; i++)
        {
            Assert.Equal(expectedBranches[i].LeftAxis, actual.branchNodes[i].LeftAxis);
            Assert.Equal(expectedBranches[i].RightAxis, actual.branchNodes[i].RightAxis);
            Assert.Equal(expectedBranches[i].LeftType, actual.branchNodes[i].LeftType);
            Assert.Equal(expectedBranches[i].RightType, actual.branchNodes[i].RightType);
            Assert.Equal(expectedBranches[i].LeftIndex, actual.branchNodes[i].LeftIndex);
            Assert.Equal(expectedBranches[i].RightIndex, actual.branchNodes[i].RightIndex);
            Assert.Equal(expectedBranches[i].LeftValue, actual.branchNodes[i].LeftValue);
            Assert.Equal(expectedBranches[i].RightValue, actual.branchNodes[i].RightValue);
        }

        Assert.Equal(expectedTriangles.Length, actual.triangles.Length);
        for (int i = 0; i < expectedTriangles.Length; i++)
        {
            Assert.Equal(expectedTriangles[i].rawIdx, actual.triangles[i].rawIdx);
            Assert.Equal(expectedTriangles[i].meshVertIndex, actual.triangles[i].meshVertIndex);
            Assert.Equal(expectedTriangles[i].matIndex, actual.triangles[i].matIndex);
            Assert.Equal(expectedTriangles[i].atomIndex, actual.triangles[i].atomIndex);
            Assert.Equal(expectedTriangles[i].flags, actual.triangles[i].flags);
        }
    }

    [Fact]
    public void CollisAllBuilders_ExactParity_MatchesFullScanAcrossGridSingleLeafDuplicatesAndFallback()
    {
        var cases = new (string name, Vertex3[] vertices, Triangle[] triangles)[]
        {
            ("RegularGrid16x16", CreateRegularGridMesh(16).vertices, CreateRegularGridMesh(16).triangles),
            ("Grid24", CreateGridMesh(24).vertices, CreateGridMesh(24).triangles),
            ("SingleLeaf3", CreateGridMesh(3).vertices, CreateGridMesh(3).triangles),
            ("DuplicateTriangles", CreateDuplicateTriangleMesh().vertices, CreateDuplicateTriangleMesh().triangles),
        };

        foreach (var (_, vertices, triangles) in cases)
        {
            var expected31 = new ReferenceFullScanCollis31().Build(vertices, triangles);
            var actual31 = new Collis_31().RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()));
            AssertCollis31ExactParity(expected31, actual31);

            var expected36 = new ReferenceFullScanCollis36().Build(vertices, triangles);
            var actual36 = GetColTreeStruct(new Collis_36().RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()), sortTriangles: false));
            AssertCollis36ExactParity(expected36, actual36);

            var (expectedJspBranches, expectedJspTris) = new ReferenceFullScanJspBuilder().Build(vertices, triangles);
            var actualJsp = new Collis_JSPINFO().HIJSPCollisionBuild(CreateJspClump(vertices, triangles));
            AssertJspExactParity(expectedJspBranches, expectedJspTris, actualJsp);
        }

        // Collis_36 midpoint-split fallback (> 239 identical overlapping triangles)
        var (fallbackVerts, fallbackTris) = CreateMidpointSplitFallbackMesh(260);
        var expectedFallback36 = new ReferenceFullScanCollis36().Build(fallbackVerts, fallbackTris);
        var actualFallback36 = GetColTreeStruct(new Collis_36().RpCollisionGeometryBuildData(CreateGeometry(fallbackVerts, (Triangle[])fallbackTris.Clone()), sortTriangles: false));
        AssertCollis36ExactParity(expectedFallback36, actualFallback36);
    }

    [Fact]
    public void CollisShared_VisitStamp_IsolatesSiblingClonesAndHandlesWraparound()
    {
        var harness = new VisitStampTestHarness();

        var (leftSortVerts, rightSortVerts, stampAfter) = harness.TestSiblingCloneStampIsolation();
        Assert.Equal([0, 1, 2], leftSortVerts);
        Assert.Equal([3, 4, 5], rightSortVerts);
        Assert.Equal(3, stampAfter);

        var (numSortVerts, counterValue, vertexStamps) = harness.TestStampWraparoundReset();
        Assert.Equal(3, numSortVerts);
        Assert.Equal(1, counterValue);
        Assert.Equal([1, 1, 1, 0, 0], vertexStamps);
    }

    [Fact]
    public void CollisShared_LeafOnlyMeshes_SkipSetSortVertices()
    {
        var (vertices, triangles) = CreateGridMesh(3);

        var c31 = new Collis_31();
        c31.RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()));
        Assert.Equal(0, c31.SetSortVerticesCallCount);
        Assert.Equal(0L, c31.SetSortVerticesVertexVisits);

        var c36 = new Collis_36();
        c36.RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()));
        Assert.Equal(0, c36.SetSortVerticesCallCount);
        Assert.Equal(0L, c36.SetSortVerticesVertexVisits);

        var cJsp = new Collis_JSPINFO();
        cJsp.HIJSPCollisionBuild(CreateJspClump(vertices, triangles));
        Assert.Equal(0, cJsp.SetSortVerticesCallCount);
        Assert.Equal(0L, cJsp.SetSortVerticesVertexVisits);
    }

    [Fact]
    public void CollisShared_SyntheticGrid_BoundsVertexVisitsBelowQuadratic()
    {
        var (vertices, triangles) = CreateRegularGridMesh(64);
        long v = vertices.Length;
        long p = triangles.Length;
        long quadraticWork = p * v; // 34,611,200

        var c31 = new Collis_31();
        var r31 = c31.RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()));
        Assert.Equal(r31.branchNodes.Length, c31.SetSortVerticesCallCount);
        Assert.True(c31.SetSortVerticesVertexVisits < quadraticWork / 20,
            $"Expected Collis_31 vertex visits ({c31.SetSortVerticesVertexVisits}) to be well below O(P*V) ({quadraticWork}).");
        Assert.True(c31.SetSortVerticesVertexVisits < c31.SetSortVerticesCallCount * v / 10,
            $"Expected Collis_31 average visits per node ({c31.SetSortVerticesVertexVisits / Math.Max(1, c31.SetSortVerticesCallCount)}) to be well below V ({v}).");

        var c36 = new Collis_36();
        var r36 = GetColTreeStruct(c36.RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()), sortTriangles: false));
        Assert.Equal(r36.numSplits, c36.SetSortVerticesCallCount);
        Assert.True(c36.SetSortVerticesVertexVisits < quadraticWork / 20,
            $"Expected Collis_36 vertex visits ({c36.SetSortVerticesVertexVisits}) to be well below O(P*V) ({quadraticWork}).");
        Assert.True(c36.SetSortVerticesVertexVisits < c36.SetSortVerticesCallCount * v / 10,
            $"Expected Collis_36 average visits per node ({c36.SetSortVerticesVertexVisits / Math.Max(1, c36.SetSortVerticesCallCount)}) to be well below V ({v}).");

        var cJsp = new Collis_JSPINFO();
        var rJsp = cJsp.HIJSPCollisionBuild(CreateJspClump(vertices, triangles));
        Assert.Equal(rJsp.branchNodes.Length, cJsp.SetSortVerticesCallCount);
        Assert.True(cJsp.SetSortVerticesVertexVisits < quadraticWork / 20,
            $"Expected Collis_JSPINFO vertex visits ({cJsp.SetSortVerticesVertexVisits}) to be well below O(P*V) ({quadraticWork}).");
        Assert.True(cJsp.SetSortVerticesVertexVisits < cJsp.SetSortVerticesCallCount * v / 10,
            $"Expected Collis_JSPINFO average visits per node ({cJsp.SetSortVerticesVertexVisits / Math.Max(1, cJsp.SetSortVerticesCallCount)}) to be well below V ({v}).");
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void CollisShared_64x64Grid_HeadlessMicrobenchmark()
    {
        var (vertices, triangles) = CreateRegularGridMesh(64);
        var geometry = CreateGeometry(vertices, triangles);
        var clump = CreateJspClump(vertices, triangles);

        static (double medianMs, long medianAllocBytes) Measure(Action action)
        {
            // 1 warmup + 5 measured runs
            action();

            double[] elapsedMs = new double[5];
            long[] allocatedBytes = new long[5];

            for (int i = 0; i < 5; i++)
            {
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                action();
                long elapsed = Stopwatch.GetTimestamp() - start;
                long allocAfter = GC.GetAllocatedBytesForCurrentThread();

                elapsedMs[i] = elapsed * 1000.0 / Stopwatch.Frequency;
                allocatedBytes[i] = allocAfter - allocBefore;
            }

            Array.Sort(elapsedMs);
            Array.Sort(allocatedBytes);
            return (elapsedMs[2], allocatedBytes[2]);
        }

        var (c31Ms, c31Alloc) = Measure(() => new Collis_31().RpCollisionGeometryBuildData(geometry));
        var (c36Ms, c36Alloc) = Measure(() => new Collis_36().RpCollisionGeometryBuildData(geometry, sortTriangles: false));
        var (jspMs, jspAlloc) = Measure(() => new Collis_JSPINFO().HIJSPCollisionBuild(clump));

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"64x64 Grid (V={vertices.Length}, P={triangles.Length}, 1 warmup + 5 runs):");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"  Collis_31:      median={c31Ms:F2} ms, alloc={c31Alloc:N0} B");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"  Collis_36:      median={c36Ms:F2} ms, alloc={c36Alloc:N0} B");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"  Collis_JSPINFO: median={jspMs:F2} ms, alloc={jspAlloc:N0} B");

        Assert.True(c31Ms >= 0 && c36Ms >= 0 && jspMs >= 0);
        Assert.True(c31Alloc > 0 && c36Alloc > 0 && jspAlloc > 0);
    }

    private sealed class SweepParityTestHarness : Collis_Shared
    {
        public SweepParityTestHarness(int maxClosestCheck = 50, float rangeEps = 0.0001f)
            : base(minPolygonsForSplit: 4, maxDepth: 32, maxClosestCheck: maxClosestCheck, rangeEps: rangeEps)
        {
        }

        public void AssertSweepMatchesGetClipStatsBitForBit(Vector3[] vertices, Triangle[] triangles, int plane, float[] sortedCandidates)
        {
            var data = new BuildData(vertices, triangles);
            SetSortVertices(data);

            int k = sortedCandidates.Length;
            int[] leftCount = new int[k];
            float[] leftMax = new float[k];
            float[] rightMin = new float[k];

            EvaluateCandidatesSweep(data, plane, sortedCandidates, leftCount, leftMax, rightMin);

            var sweepStats = new ClipStats[k];
            float runningMin = float.PositiveInfinity;
            for (int j = k - 1; j >= 0; j--)
            {
                if (rightMin[j] < runningMin)
                    runningMin = rightMin[j];

                float c = sortedCandidates[j];
                float overlapLeft = leftMax[j] > c ? leftMax[j] - c : 0f;
                float overlapRight = runningMin < c ? -(runningMin - c) : 0f;
                sweepStats[j] = new ClipStats
                {
                    nLeft = leftCount[j],
                    nRight = data.numPolygons - leftCount[j],
                    leftValue = c + overlapLeft,
                    rightValue = c - overlapRight,
                };
            }

            for (int j = 0; j < k; j++)
            {
                float c = sortedCandidates[j];
                SetClipCodes(data, plane, c);
                GetClipStats(data, plane, c, out ClipStats expected);

                Xunit.Assert.Equal(expected.nLeft, sweepStats[j].nLeft);
                Xunit.Assert.Equal(expected.nRight, sweepStats[j].nRight);
                Xunit.Assert.Equal(
                    BitConverter.SingleToInt32Bits(expected.leftValue),
                    BitConverter.SingleToInt32Bits(sweepStats[j].leftValue));
                Xunit.Assert.Equal(
                    BitConverter.SingleToInt32Bits(expected.rightValue),
                    BitConverter.SingleToInt32Bits(sweepStats[j].rightValue));
            }
        }

        public bool RunFindDividingPlane(Vector3[] vertices, Triangle[] triangles, out int plane, out float value)
        {
            var data = new BuildData(vertices, triangles);
            SetSortVertices(data);
            plane = 0;
            value = 0f;
            return FindDividingPlane(data, ref plane, ref value);
        }
    }

    [Fact]
    public void CollisShared_PrefixSuffixSweep_MatchesGetClipStatsBitForBitAcrossEdgeCases()
    {
        var harness = new SweepParityTestHarness();

        // 1. Regular 16x16 grid across all 3 axes with 60 sorted candidates
        var (gridVerts, gridTris) = CreateRegularGridMesh(16);
        Vector3[] gridVecs = gridVerts.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray();
        for (int plane = 0; plane < 12; plane += 4)
        {
            float[] uniqueCoords = gridVecs
                .Select(v => plane == 0 ? v.X : (plane == 4 ? v.Y : v.Z))
                .Distinct()
                .OrderBy(x => x)
                .ToArray();
            harness.AssertSweepMatchesGetClipStatsBitForBit(gridVecs, gridTris, plane, uniqueCoords);
        }

        // 2. Coplanar triangles (pMin == pMax == candidate) and straddling triangles including midpoint ties
        Vector3[] edgeVerts =
        [
            // Coplanar at X = 5.0
            new Vector3(5f, 0f, 0f), new Vector3(5f, 2f, 0f), new Vector3(5f, 0f, 2f),
            // Straddling [2.0, 8.0] (midpoint exactly 5.0 -> distRight == distLeft -> LEFT)
            new Vector3(2f, 0f, 0f), new Vector3(8f, 0f, 0f), new Vector3(5f, 3f, 0f),
            // Straddling [1.5, 9.25] (non-symmetric overlap)
            new Vector3(1.5f, 1f, 0f), new Vector3(9.25f, 1f, 0f), new Vector3(4.25f, 4f, 0f),
            // Strictly left [-3.0, 0.0]
            new Vector3(-3f, 0f, 0f), new Vector3(0f, 0f, 0f), new Vector3(-1f, 2f, 0f),
            // Strictly right [10.0, 14.0]
            new Vector3(10f, 0f, 0f), new Vector3(14f, 0f, 0f), new Vector3(12f, 2f, 0f),
        ];
        Triangle[] edgeTris =
        [
            new Triangle(0, 0, 1, 2),
            new Triangle(0, 3, 4, 5),
            new Triangle(0, 6, 7, 8),
            new Triangle(0, 9, 10, 11),
            new Triangle(0, 12, 13, 14),
        ];
        float[] edgeCandidates = [-4f, -3f, 0f, 1.5f, 2f, 4.9999f, 5f, 5.0001f, 5.375f, 8f, 9.25f, 10f, 14f, 15f];
        harness.AssertSweepMatchesGetClipStatsBitForBit(edgeVerts, edgeTris, plane: 0, edgeCandidates);

        // 3. Degenerate / tiny interquartile range: all triangles identical -> returns false (no valid split)
        var (degVerts, degTris) = CreateMidpointSplitFallbackMesh(16);
        Vector3[] degVecs = degVerts.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray();
        Assert.False(harness.RunFindDividingPlane(degVecs, degTris, out _, out _));

        // 4. Custom large maxClosestCheck (> 128 stackalloc cap) exercises ArrayPool fallback
        var largeCapHarness = new SweepParityTestHarness(maxClosestCheck: 256);
        Assert.True(largeCapHarness.RunFindDividingPlane(gridVecs, gridTris, out int largePlane, out float largeValue));
        Assert.True(largePlane is 0 or 4 or 8);
        Assert.True(float.IsFinite(largeValue));
        Assert.Equal(0, largeCapHarness.SetClipCodesCallCount);
    }

    [Fact]
    public void CollisAllBuilders_SpatialBoundingPlaneInvariants_ContainAllLeafTriangles()
    {
        var (vertices, triangles) = CreateRegularGridMesh(16);
        Vector3[] vecs = vertices.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray();

        static void AssertTriangleInBounds(Vector3[] verts, Triangle tri, Vector3 min, Vector3 max)
        {
            Vector3[] triVerts = [verts[tri.vertex1], verts[tri.vertex2], verts[tri.vertex3]];
            foreach (Vector3 v in triVerts)
            {
                Assert.True(v.X >= min.X && v.X <= max.X, $"Vertex X={v.X} outside [{min.X}, {max.X}]");
                Assert.True(v.Y >= min.Y && v.Y <= max.Y, $"Vertex Y={v.Y} outside [{min.Y}, {max.Y}]");
                Assert.True(v.Z >= min.Z && v.Z <= max.Z, $"Vertex Z={v.Z} outside [{min.Z}, {max.Z}]");
            }
        }

        Vector3 rootMin = new Vector3(float.NegativeInfinity);
        Vector3 rootMax = new Vector3(float.PositiveInfinity);

        // Collis_31
        var r31 = new Collis_31().RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()));
        void Check31(SectorType type, ushort nodeIndex, Vector3 min, Vector3 max)
        {
            if (type == SectorType.rpCOLLBSP_LEAF_NODE)
            {
                var leaf = r31.leafNodes[nodeIndex];
                for (int i = 0; i < leaf.numPolygons; i++)
                    AssertTriangleInBounds(vecs, triangles[r31.triangleMap[leaf.firstPolygon + i]], min, max);
                return;
            }

            var branch = r31.branchNodes[nodeIndex];
            int axis = ((int)branch.type) / 4;
            Vector3 leftMax = max;
            leftMax[axis] = Math.Min(leftMax[axis], branch.leftValue);
            Check31(branch.leftType, branch.leftNode, min, leftMax);

            Vector3 rightMin = min;
            rightMin[axis] = Math.Max(rightMin[axis], branch.rightValue);
            Check31(branch.rightType, branch.rightNode, rightMin, max);
        }
        Check31(r31.branchNodes.Length > 0 ? SectorType.rpCOLLBSP_BRANCH_NODE : SectorType.rpCOLLBSP_LEAF_NODE, 0, rootMin, rootMax);

        // Collis_36 (both sortTriangles: false and true)
        foreach (bool sortTriangles in new[] { false, true })
        {
            var geom = CreateGeometry(vertices, (Triangle[])triangles.Clone());
            var r36 = GetColTreeStruct(new Collis_36().RpCollisionGeometryBuildData(geom, sortTriangles: sortTriangles));
            Triangle[] activeTris = geom.geometryStruct.triangles;

            void Check36Split(int splitIdx, Vector3 min, Vector3 max)
            {
                var split = r36.splitArray[splitIdx];
                int axis = ((int)split.positiveSector.type & ~1) / 4;

                Vector3 leftMax = max;
                leftMax[axis] = Math.Min(leftMax[axis], split.negativeSector.splitPosition);
                if (split.negativeSector.triangleAmount == 0xff)
                {
                    Check36Split(split.negativeSector.referenceIndex, min, leftMax);
                }
                else
                {
                    for (int i = 0; i < split.negativeSector.triangleAmount; i++)
                    {
                        int idx = split.negativeSector.referenceIndex + i;
                        Triangle tri = sortTriangles ? activeTris[idx] : activeTris[r36.triangleArray[idx]];
                        AssertTriangleInBounds(vecs, tri, min, leftMax);
                    }
                }

                Vector3 rightMin = min;
                rightMin[axis] = Math.Max(rightMin[axis], split.positiveSector.splitPosition);
                if (split.positiveSector.triangleAmount == 0xff)
                {
                    Check36Split(split.positiveSector.referenceIndex, rightMin, max);
                }
                else
                {
                    for (int i = 0; i < split.positiveSector.triangleAmount; i++)
                    {
                        int idx = split.positiveSector.referenceIndex + i;
                        Triangle tri = sortTriangles ? activeTris[idx] : activeTris[r36.triangleArray[idx]];
                        AssertTriangleInBounds(vecs, tri, rightMin, max);
                    }
                }
            }
            Check36Split(0, rootMin, rootMax);
        }

        // Collis_JSPINFO
        var rJsp = new Collis_JSPINFO().HIJSPCollisionBuild(CreateJspClump(vertices, triangles));
        void CheckJsp(ClumpCollType type, int idx, Vector3 min, Vector3 max)
        {
            if (type == ClumpCollType.Leaf)
            {
                int i = idx;
                while (true)
                {
                    int origTriIdx = rJsp.triangles[i].rawIdx / 3;
                    AssertTriangleInBounds(vecs, triangles[origTriIdx], min, max);
                    if ((rJsp.triangles[i].flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT) == 0)
                        break;
                    i++;
                }
                return;
            }

            var branch = rJsp.branchNodes[idx];
            int axis = branch.LeftAxis switch { ClumpAxis.X => 0, ClumpAxis.Y => 1, _ => 2 };
            Vector3 leftMax = max;
            leftMax[axis] = Math.Min(leftMax[axis], branch.LeftValue);
            CheckJsp(branch.LeftType, branch.LeftIndex, min, leftMax);

            Vector3 rightMin = min;
            rightMin[axis] = Math.Max(rightMin[axis], branch.RightValue);
            CheckJsp(branch.RightType, branch.RightIndex, rightMin, max);
        }
        CheckJsp(ClumpCollType.Branch, 0, rootMin, rootMax);
    }

    [Fact]
    public void CollisShared_SetClipCodes_CalledAtMostOncePerInternalNode()
    {
        var (vertices, triangles) = CreateRegularGridMesh(64);

        var c31 = new Collis_31();
        var r31 = c31.RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()));
        Assert.True(r31.branchNodes.Length > 0);
        Assert.True(c31.SetClipCodesCallCount <= r31.branchNodes.Length,
            $"Expected Collis_31 SetClipCodes calls ({c31.SetClipCodesCallCount}) <= internal nodes ({r31.branchNodes.Length}).");
        Assert.Equal(r31.branchNodes.Length, c31.SetClipCodesCallCount);

        var c36 = new Collis_36();
        var r36 = GetColTreeStruct(c36.RpCollisionGeometryBuildData(CreateGeometry(vertices, (Triangle[])triangles.Clone()), sortTriangles: false));
        Assert.True(r36.numSplits > 0);
        Assert.True(c36.SetClipCodesCallCount <= r36.numSplits,
            $"Expected Collis_36 SetClipCodes calls ({c36.SetClipCodesCallCount}) <= internal nodes ({r36.numSplits}).");
        Assert.Equal(r36.numSplits, c36.SetClipCodesCallCount);

        var cJsp = new Collis_JSPINFO();
        var rJsp = cJsp.HIJSPCollisionBuild(CreateJspClump(vertices, triangles));
        Assert.True(rJsp.branchNodes.Length > 0);
        Assert.True(cJsp.SetClipCodesCallCount <= rJsp.branchNodes.Length,
            $"Expected Collis_JSPINFO SetClipCodes calls ({cJsp.SetClipCodesCallCount}) <= internal nodes ({rJsp.branchNodes.Length}).");
        Assert.Equal(rJsp.branchNodes.Length, cJsp.SetClipCodesCallCount);

        // Leaf-only mesh calls SetClipCodes 0 times
        var (smallVerts, smallTris) = CreateGridMesh(3);
        var c31Small = new Collis_31();
        c31Small.RpCollisionGeometryBuildData(CreateGeometry(smallVerts, smallTris));
        Assert.Equal(0, c31Small.SetClipCodesCallCount);

        // Midpoint-split fallback mesh never finds a dividing plane so calls SetClipCodes 0 times
        var (fallbackVerts, fallbackTris) = CreateMidpointSplitFallbackMesh(260);
        var c36Fallback = new Collis_36();
        var r36Fallback = GetColTreeStruct(c36Fallback.RpCollisionGeometryBuildData(CreateGeometry(fallbackVerts, fallbackTris), sortTriangles: false));
        Assert.True(r36Fallback.numSplits > 0);
        Assert.Equal(0, c36Fallback.SetClipCodesCallCount);
    }

    private sealed class ExposedCollisShared : Collis_Shared
    {
        public ExposedCollisShared(int minPolygonsForSplit = 4, int maxDepth = 32)
            : base(minPolygonsForSplit: minPolygonsForSplit, maxDepth: maxDepth) { }

        public static ushort ConvertToUInt16(int value, string name) => ToUInt16Checked(value, name);

        public void BuildLeafWithCounts(int numPolygons, int polygonOffset)
        {
            var data = new BuildData
            {
                bspDepth = rpCOLLTREE_MAXDEPTH,
                numPolygons = numPolygons,
                polygonOffset = polygonOffset,
            };
            _ = BuildTreeGenerate(data);
        }

        public static BuildData CreateBuildData(Vector3[] vertices, Triangle[] triangles) =>
            new(vertices, triangles);

        public static BuildData CreateBuildDataFromVertex3(Vertex3[] vertices, Triangle[] triangles) =>
            new(vertices, triangles);

        public void InvokeAssert(bool condition, string message) =>
            Assert(condition, message);
    }

    [Fact]
    public void CollisJspInfo_MissingBinMeshPlg_ThrowsInvalidDataException()
    {
        var (vertices, triangles) = CreateGridMesh(3);

        // Case 1: Empty extensionSectionList (no BinMeshPLG_050E)
        var geomEmptyExt = CreateGeometry(vertices, triangles, binMesh: null);
        var clumpEmptyExt = CreateClump([geomEmptyExt], [AtomicFlags.Render | AtomicFlags.CollisionTest]);
        Assert.Throws<InvalidDataException>(() => new Collis_JSPINFO().HIJSPCollisionBuild(clumpEmptyExt));

        // Case 2: Null extensionSectionList
        var geomNullList = CreateGeometry(vertices, triangles, binMesh: null);
        geomNullList.geometryExtension.extensionSectionList = null;
        var clumpNullList = CreateClump([geomNullList], [AtomicFlags.Render | AtomicFlags.CollisionTest]);
        Assert.Throws<InvalidDataException>(() => new Collis_JSPINFO().HIJSPCollisionBuild(clumpNullList));

        // Case 3: Null geometryExtension
        var geomNullExt = CreateGeometry(vertices, triangles, binMesh: null);
        geomNullExt.geometryExtension = null;
        var clumpNullExt = CreateClump([geomNullExt], [AtomicFlags.Render | AtomicFlags.CollisionTest]);
        Assert.Throws<InvalidDataException>(() => new Collis_JSPINFO().HIJSPCollisionBuild(clumpNullExt));
    }

    [Fact]
    public void CollisJspInfo_NullBinMeshList_ReturnsEmptyCollisionTree()
    {
        var (vertices, triangles) = CreateGridMesh(1);
        var binMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = 0,
            binMeshList = null,
        };
        var geometry = CreateGeometry(vertices, triangles, binMesh);
        var clump = CreateClump([geometry], [AtomicFlags.Render | AtomicFlags.CollisionTest]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        Assert.Empty(result.branchNodes);
        Assert.Empty(result.triangles);
    }

    [Fact]
    public void CollisJspInfo_NonTristripNonMultipleOfThreeIndices_IgnoresTrailingIndicesAndPreservesOffsets()
    {
        var (vertices, triangles) = CreateGridMesh(2);
        var binMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 2,
            totalIndexCount = 9,
            binMeshList =
            [
                // 5 indices -> 1 complete triangle (0,1,2) + 2 leftover indices (3,4)
                new BinMesh
                {
                    materialIndex = 0,
                    indexCount = 5,
                    vertexIndices = [0, 1, 2, 3, 4],
                },
                // 4 indices -> 1 complete triangle (3,4,5) + 1 leftover index (0)
                new BinMesh
                {
                    materialIndex = 1,
                    indexCount = 4,
                    vertexIndices = [3, 4, 5, 0],
                },
            ]
        };

        var geometry = CreateGeometry(vertices, triangles, binMesh);
        var clump = CreateClump([geometry], [AtomicFlags.Render | AtomicFlags.CollisionTest]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        Assert.Equal(2, result.triangles.Length);
        Assert.Equal([0, 5], result.triangles.Select(t => t.rawIdx).OrderBy(x => x).ToArray());
        Assert.Equal(new ushort[] { 0, 5 }, result.triangles.Select(t => t.meshVertIndex).OrderBy(x => x).ToArray());
    }

    [Fact]
    public void CollisJspInfo_OversizedIndexCountExceedingArrayLength_BoundsSafely()
    {
        var (vertices, triangles) = CreateGridMesh(2);
        var binMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = 99,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = 0,
                    indexCount = 99,
                    vertexIndices = [0, 1, 2, 3, 4],
                },
            ]
        };

        var geometry = CreateGeometry(vertices, triangles, binMesh);
        var clump = CreateClump([geometry], [AtomicFlags.Render | AtomicFlags.CollisionTest]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        Assert.Single(result.triangles);
        Assert.Equal(0, result.triangles[0].rawIdx);
        Assert.Equal((ushort)0, result.triangles[0].meshVertIndex);
    }

    [Fact]
    public void CollisShared_ToUInt16CheckedAndBuildTreeGenerate_RejectOutOfRangeValues()
    {
        Assert.Equal((ushort)0, ExposedCollisShared.ConvertToUInt16(0, "zero"));
        Assert.Equal(ushort.MaxValue, ExposedCollisShared.ConvertToUInt16(ushort.MaxValue, "max"));
        Assert.Throws<OverflowException>(() => ExposedCollisShared.ConvertToUInt16(-1, "negative"));
        Assert.Throws<OverflowException>(() => ExposedCollisShared.ConvertToUInt16(ushort.MaxValue + 1, "overflow"));

        var shared = new ExposedCollisShared();
        Assert.Throws<OverflowException>(() => shared.BuildLeafWithCounts(ushort.MaxValue + 1, 0));
        Assert.Throws<OverflowException>(() => shared.BuildLeafWithCounts(1, ushort.MaxValue + 1));
        Assert.Throws<OverflowException>(() => shared.BuildLeafWithCounts(-1, 0));
        Assert.Throws<OverflowException>(() => shared.BuildLeafWithCounts(1, -1));
    }

    [Fact]
    public void Collis31_ExceedingUInt16Limits_ThrowsOverflowException()
    {
        var smallVerts = new Vertex3[] { new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f) };
        var oversizedTris = new Triangle[ushort.MaxValue + 1];
        for (int i = 0; i < oversizedTris.Length; i++)
            oversizedTris[i] = new Triangle(0, 0, 1, 2);

        Assert.Throws<OverflowException>(() =>
            new Collis_31().RpCollisionGeometryBuildData(CreateGeometry(smallVerts, oversizedTris)));
        Assert.Throws<OverflowException>(() =>
            new Collis_31().RpCollisionAtomicBuildData(CreateAtomicSector(smallVerts, oversizedTris)));

        var oversizedVerts = new Vertex3[ushort.MaxValue + 1];
        var smallTris = new[] { new Triangle(0, 0, 1, 2) };

        Assert.Throws<OverflowException>(() =>
            new Collis_31().RpCollisionGeometryBuildData(CreateGeometry(oversizedVerts, smallTris)));
        Assert.Throws<OverflowException>(() =>
            new Collis_31().RpCollisionAtomicBuildData(CreateAtomicSector(oversizedVerts, smallTris)));
    }

    [Fact]
    public void CollisJspInfo_ExceedingUInt16Limits_ThrowsOverflowException()
    {
        // Case 1: > 65,535 vertices
        var oversizedVerts = new Vertex3[ushort.MaxValue + 1];
        var smallTris = new[] { new Triangle(0, 0, 1, 2) };
        var clumpOversizedVerts = CreateJspClump(oversizedVerts, smallTris);
        Assert.Throws<OverflowException>(() => new Collis_JSPINFO().HIJSPCollisionBuild(clumpOversizedVerts));

        // Case 2: > 65,535 triangles
        var smallVerts = new Vertex3[] { new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f) };
        var oversizedTris = new Triangle[ushort.MaxValue + 1];
        for (int i = 0; i < oversizedTris.Length; i++)
            oversizedTris[i] = new Triangle(0, 0, 1, 2);
        var clumpOversizedTris = CreateJspClump(smallVerts, oversizedTris);
        Assert.Throws<OverflowException>(() => new Collis_JSPINFO().HIJSPCollisionBuild(clumpOversizedTris));

        // Case 3: Vertex index exceeding ushort.MaxValue
        var binMeshOobVert = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = 3,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = 0,
                    indexCount = 3,
                    vertexIndices = [0, 1, ushort.MaxValue + 1],
                }
            ]
        };
        var geomOobVert = CreateGeometry(smallVerts, smallTris, binMeshOobVert);
        var clumpOobVert = CreateClump([geomOobVert], [AtomicFlags.Render | AtomicFlags.CollisionTest]);
        Assert.Throws<OverflowException>(() => new Collis_JSPINFO().HIJSPCollisionBuild(clumpOobVert));
    }

    [Fact]
    public void CollisShared_BuildData_RejectsNullEmptyVerticesAndOutOfRangeIndices()
    {
        var validVerts = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f) };

        Assert.Throws<ArgumentNullException>(() => ExposedCollisShared.CreateBuildData(null, []));
        Assert.Throws<ArgumentNullException>(() => ExposedCollisShared.CreateBuildData(validVerts, null));

        var emptyVertsEx = Assert.Throws<InvalidDataException>(() => ExposedCollisShared.CreateBuildData([], []));
        Assert.False(string.IsNullOrWhiteSpace(emptyVertsEx.Message));

        var oobV1 = Assert.Throws<InvalidDataException>(() =>
            ExposedCollisShared.CreateBuildData(validVerts, [new Triangle(0, 3, 1, 2)]));
        Assert.False(string.IsNullOrWhiteSpace(oobV1.Message));

        var oobV2 = Assert.Throws<InvalidDataException>(() =>
            ExposedCollisShared.CreateBuildData(validVerts, [new Triangle(0, 0, 5, 2)]));
        Assert.False(string.IsNullOrWhiteSpace(oobV2.Message));

        var oobV3 = Assert.Throws<InvalidDataException>(() =>
            ExposedCollisShared.CreateBuildData(validVerts, [new Triangle(0, 0, 1, 99)]));
        Assert.False(string.IsNullOrWhiteSpace(oobV3.Message));

        // Empty triangles with valid vertices must remain allowed (used by Collis_JSPINFO).
        var emptyTriData = ExposedCollisShared.CreateBuildData(validVerts, []);
        Assert.Equal(3, emptyTriData.numVertices);
        Assert.Equal(0, emptyTriData.numPolygons);
    }

    [Fact]
    public void CollisShared_Assert_ThrowsInvalidOperationExceptionWithMessage()
    {
        var shared = new ExposedCollisShared();
        shared.InvokeAssert(true, "should not throw");

        var ex = Assert.Throws<InvalidOperationException>(() => shared.InvokeAssert(false, "custom invariant failure"));
        Assert.Equal("custom invariant failure", ex.Message);

        var fallbackEx = Assert.Throws<InvalidOperationException>(() => shared.InvokeAssert(false, "   "));
        Assert.False(string.IsNullOrWhiteSpace(fallbackEx.Message));
    }

    [Fact]
    public void Collis31_And_Collis36_MalformedGeometry_ThrowDescriptiveExceptions()
    {
        var validVerts = new Vertex3[] { new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f) };
        var validTris = new[] { new Triangle(0, 0, 1, 2) };

        Assert.Throws<ArgumentNullException>(() => new Collis_31().RpCollisionGeometryBuildData(null));
        Assert.Throws<ArgumentNullException>(() => new Collis_36().RpCollisionGeometryBuildData(null));

        void AssertBothRejectInvalidData(Geometry_000F geom)
        {
            var ex31 = Assert.Throws<InvalidDataException>(() => new Collis_31().RpCollisionGeometryBuildData(geom));
            var ex36 = Assert.Throws<InvalidDataException>(() => new Collis_36().RpCollisionGeometryBuildData(geom));
            Assert.False(string.IsNullOrWhiteSpace(ex31.Message));
            Assert.False(string.IsNullOrWhiteSpace(ex36.Message));
        }

        // Null geometryStruct
        var nullStruct = CreateGeometry(validVerts, validTris);
        nullStruct.geometryStruct = null;
        AssertBothRejectInvalidData(nullStruct);

        // Null morphTargets
        var nullMorphTargets = CreateGeometry(validVerts, validTris);
        nullMorphTargets.geometryStruct.morphTargets = null;
        AssertBothRejectInvalidData(nullMorphTargets);

        // Empty morphTargets
        var emptyMorphTargets = CreateGeometry(validVerts, validTris);
        emptyMorphTargets.geometryStruct.morphTargets = [];
        AssertBothRejectInvalidData(emptyMorphTargets);

        // Null vertices
        var nullVerts = CreateGeometry(validVerts, validTris);
        nullVerts.geometryStruct.morphTargets[0].vertices = null;
        AssertBothRejectInvalidData(nullVerts);

        // Empty vertices
        var emptyVerts = CreateGeometry([], validTris);
        AssertBothRejectInvalidData(emptyVerts);

        // Null triangles
        var nullTris = CreateGeometry(validVerts, validTris);
        nullTris.geometryStruct.triangles = null;
        AssertBothRejectInvalidData(nullTris);

        // Out-of-range triangle vertex index
        var oobTris = CreateGeometry(validVerts, [new Triangle(0, 0, 1, 7)]);
        AssertBothRejectInvalidData(oobTris);
    }

    [Fact]
    public void Collis31_And_Collis36_MalformedAtomicSector_ThrowDescriptiveExceptions()
    {
        var validVerts = new Vertex3[] { new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f) };
        var validTris = new[] { new Triangle(0, 0, 1, 2) };

        Assert.Throws<ArgumentNullException>(() => new Collis_31().RpCollisionAtomicBuildData(null));
        Assert.Throws<ArgumentNullException>(() => new Collis_36().RpCollisionAtomicBuildData(null));

        void AssertBothRejectInvalidData(AtomicSector_0009 atomic)
        {
            var ex31 = Assert.Throws<InvalidDataException>(() => new Collis_31().RpCollisionAtomicBuildData(atomic));
            var ex36 = Assert.Throws<InvalidDataException>(() => new Collis_36().RpCollisionAtomicBuildData(atomic));
            Assert.False(string.IsNullOrWhiteSpace(ex31.Message));
            Assert.False(string.IsNullOrWhiteSpace(ex36.Message));
        }

        // Null atomicSectorStruct
        var nullStruct = CreateAtomicSector(validVerts, validTris);
        nullStruct.atomicSectorStruct = null;
        AssertBothRejectInvalidData(nullStruct);

        // Null vertexArray
        var nullVerts = CreateAtomicSector(null, validTris);
        AssertBothRejectInvalidData(nullVerts);

        // Empty vertexArray
        var emptyVerts = CreateAtomicSector([], validTris);
        AssertBothRejectInvalidData(emptyVerts);

        // Null triangleArray
        var nullTris = CreateAtomicSector(validVerts, null);
        AssertBothRejectInvalidData(nullTris);

        // Out-of-range triangle vertex index
        var oobTris = CreateAtomicSector(validVerts, [new Triangle(0, 0, 9, 2)]);
        AssertBothRejectInvalidData(oobTris);
    }

    [Fact]
    public void Collis36_ExceedingUInt16LimitsAndEmptyTriangles_ThrowExpectedExceptions()
    {
        var smallVerts = new Vertex3[] { new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f) };
        var oversizedTris = new Triangle[ushort.MaxValue + 1];
        for (int i = 0; i < oversizedTris.Length; i++)
            oversizedTris[i] = new Triangle(0, 0, 1, 2);

        Assert.Throws<OverflowException>(() =>
            new Collis_36().RpCollisionGeometryBuildData(CreateGeometry(smallVerts, oversizedTris)));
        Assert.Throws<OverflowException>(() =>
            new Collis_36().RpCollisionAtomicBuildData(CreateAtomicSector(smallVerts, oversizedTris)));

        var oversizedVerts = new Vertex3[ushort.MaxValue + 1];
        var smallTris = new[] { new Triangle(0, 0, 1, 2) };

        Assert.Throws<OverflowException>(() =>
            new Collis_36().RpCollisionGeometryBuildData(CreateGeometry(oversizedVerts, smallTris)));
        Assert.Throws<OverflowException>(() =>
            new Collis_36().RpCollisionAtomicBuildData(CreateAtomicSector(oversizedVerts, smallTris)));

        // Empty triangles hit internal invariant check with descriptive InvalidOperationException.
        var emptyGeomEx = Assert.Throws<InvalidOperationException>(() =>
            new Collis_36().RpCollisionGeometryBuildData(CreateGeometry(smallVerts, [])));
        Assert.False(string.IsNullOrWhiteSpace(emptyGeomEx.Message));

        var emptyAtomicEx = Assert.Throws<InvalidOperationException>(() =>
            new Collis_36().RpCollisionAtomicBuildData(CreateAtomicSector(smallVerts, [])));
        Assert.False(string.IsNullOrWhiteSpace(emptyAtomicEx.Message));
    }

    [Fact]
    public void CollisJspInfo_MalformedClumpsAndBinMesh_ThrowDescriptiveExceptions()
    {
        var (vertices, triangles) = CreateGridMesh(1);

        // Null clumps array -> ArgumentNullException
        Assert.Throws<ArgumentNullException>(() => new Collis_JSPINFO().HIJSPCollisionBuild(null));

        void AssertInvalidData(params Clump_0010[] clumps)
        {
            var ex = Assert.Throws<InvalidDataException>(() => new Collis_JSPINFO().HIJSPCollisionBuild(clumps));
            Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        }

        // Null clump entry
        AssertInvalidData((Clump_0010)null);

        // Null atomicList
        var nullAtomicList = CreateJspClump(vertices, triangles);
        nullAtomicList.atomicList = null;
        AssertInvalidData(nullAtomicList);

        // Null geometryList
        var nullGeomListSection = CreateJspClump(vertices, triangles);
        nullGeomListSection.geometryList = null;
        AssertInvalidData(nullGeomListSection);

        // Null geometryList.geometryList
        var nullGeomArray = CreateJspClump(vertices, triangles);
        nullGeomArray.geometryList.geometryList = null;
        AssertInvalidData(nullGeomArray);

        // Empty geometryList.geometryList
        var emptyGeomArray = CreateJspClump(vertices, triangles);
        emptyGeomArray.geometryList.geometryList = [];
        AssertInvalidData(emptyGeomArray);

        // Null geometry entry
        var nullGeomEntry = CreateJspClump(vertices, triangles);
        nullGeomEntry.geometryList.geometryList = [null];
        AssertInvalidData(nullGeomEntry);

        // Missing morphTargets
        var nullMorphTargets = CreateJspClump(vertices, triangles);
        nullMorphTargets.geometryList.geometryList[0].geometryStruct.morphTargets = null;
        AssertInvalidData(nullMorphTargets);

        // Empty vertices
        var emptyVerts = CreateJspClump(vertices, triangles);
        emptyVerts.geometryList.geometryList[0].geometryStruct.morphTargets[0].vertices = [];
        AssertInvalidData(emptyVerts);

        // Null atomic entry
        var nullAtomicEntry = CreateJspClump(vertices, triangles);
        nullAtomicEntry.atomicList = [null];
        AssertInvalidData(nullAtomicEntry);

        // Null atomicStruct
        var nullAtomicStruct = CreateJspClump(vertices, triangles);
        nullAtomicStruct.atomicList[0].atomicStruct = null;
        AssertInvalidData(nullAtomicStruct);

        // Negative geometryIndex
        var negativeGeomIdx = CreateJspClump(vertices, triangles);
        negativeGeomIdx.atomicList[0].atomicStruct.geometryIndex = -1;
        AssertInvalidData(negativeGeomIdx);

        // Out-of-range geometryIndex
        var oobGeomIdx = CreateJspClump(vertices, triangles);
        oobGeomIdx.atomicList[0].atomicStruct.geometryIndex = 5;
        AssertInvalidData(oobGeomIdx);

        // Negative BinMeshPLG.numMeshes
        var negativeNumMeshes = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = -1,
            totalIndexCount = 0,
            binMeshList = [],
        };
        AssertInvalidData(CreateClump([CreateGeometry(vertices, triangles, negativeNumMeshes)], [AtomicFlags.Render | AtomicFlags.CollisionTest]));

        // Negative BinMesh.indexCount
        var negativeIndexCount = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = 0,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = 0,
                    indexCount = -1,
                    vertexIndices = [0, 1, 2],
                },
            ],
        };
        AssertInvalidData(CreateClump([CreateGeometry(vertices, triangles, negativeIndexCount)], [AtomicFlags.Render | AtomicFlags.CollisionTest]));

        // Out-of-range BinMesh vertex index (within ushort range, exceeding vertex count)
        var oobBinMeshVert = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = 3,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = 0,
                    indexCount = 3,
                    vertexIndices = [0, 1, 99],
                },
            ],
        };
        AssertInvalidData(CreateClump([CreateGeometry(vertices, triangles, oobBinMeshVert)], [AtomicFlags.Render | AtomicFlags.CollisionTest]));
    }

    private static (Geometry_000F geometry, float minX, float maxX) CreateLocalizedJspGeometry(
        float xStart,
        int triangleCount,
        int materialIndex = 0)
    {
        var vertices = new Vertex3[triangleCount * 3];
        var triangles = new Triangle[triangleCount];
        var indices = new int[triangleCount * 3];

        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;

        for (int i = 0; i < triangleCount; i++)
        {
            float y = i * 0.25f;
            float z = (i % 2) * 0.25f;
            int baseIdx = i * 3;
            vertices[baseIdx] = new Vertex3(xStart, y, z);
            vertices[baseIdx + 1] = new Vertex3(xStart + 1f, y, z);
            vertices[baseIdx + 2] = new Vertex3(xStart, y + 0.2f, z + 0.2f);

            minX = Math.Min(minX, xStart);
            maxX = Math.Max(maxX, xStart + 1f);

            triangles[i] = new Triangle((ushort)materialIndex, (ushort)baseIdx, (ushort)(baseIdx + 1), (ushort)(baseIdx + 2));
            indices[baseIdx] = baseIdx;
            indices[baseIdx + 1] = baseIdx + 1;
            indices[baseIdx + 2] = baseIdx + 2;
        }

        var binMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
            numMeshes = 1,
            totalIndexCount = indices.Length,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = materialIndex,
                    indexCount = indices.Length,
                    vertexIndices = indices,
                },
            ],
        };

        return (CreateGeometry(vertices, triangles, binMesh), minX, maxX);
    }

    private static Clump_0010 CreateMappedClump(
        Geometry_000F[] geometries,
        int[] atomicGeometryIndices,
        AtomicFlags[] atomicFlags = null)
    {
        var geometryList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geometryList.geometryList = geometries;

        var atomics = new Atomic_0014[atomicGeometryIndices.Length];
        for (int i = 0; i < atomicGeometryIndices.Length; i++)
        {
            var atomicStruct = (AtomicStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicStruct_0001));
            atomicStruct.frameIndex = i;
            atomicStruct.geometryIndex = atomicGeometryIndices[i];
            atomicStruct.flags = atomicFlags != null
                ? atomicFlags[i]
                : (AtomicFlags.Render | AtomicFlags.CollisionTest);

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

    private static void AssertJspBspSpatialBindings(
        HI_Tags_BEEF01 result,
        IReadOnlyDictionary<ushort, (float minX, float maxX)> expectedAtomicXBounds,
        IReadOnlyList<(float minX, float maxX)> forbiddenXBounds = null)
    {
        Assert.NotEmpty(result.branchNodes);
        var visitedTriangles = new HashSet<int>();
        var distinctRegions = expectedAtomicXBounds.Values.Distinct().ToArray();

        void VisitNode(ClumpCollType nodeType, int nodeIndex, float boundMinX, float boundMaxX)
        {
            if (nodeType == ClumpCollType.Leaf)
            {
                int i = nodeIndex;
                while (true)
                {
                    Assert.True(visitedTriangles.Add(i), $"Triangle {i} was visited more than once.");
                    xClumpCollBSPTriangle tri = result.triangles[i];
                    Assert.True(expectedAtomicXBounds.TryGetValue(tri.atomIndex, out var expected), $"Unexpected atomIndex {tri.atomIndex}.");

                    // Leaf BSP X-interval must intersect the atomic's true geometry X-bounds.
                    Assert.True(
                        boundMinX <= expected.maxX + 1e-3f && boundMaxX >= expected.minX - 1e-3f,
                        $"Triangle with atomIndex {tri.atomIndex} expected in X [{expected.minX}, {expected.maxX}], but landed in leaf X [{boundMinX}, {boundMaxX}].");

                    // Leaf BSP X-interval must not overlap the interior of any other spatially separated cluster.
                    foreach (var other in distinctRegions)
                    {
                        if (Math.Abs(other.minX - expected.minX) < 1e-3f && Math.Abs(other.maxX - expected.maxX) < 1e-3f)
                            continue;

                        bool overlapsOtherInterior = boundMinX < other.maxX - 1e-3f && boundMaxX > other.minX + 1e-3f;
                        Assert.False(
                            overlapsOtherInterior,
                            $"Leaf X [{boundMinX}, {boundMaxX}] for atomIndex {tri.atomIndex} overlaps unrelated region [{other.minX}, {other.maxX}].");
                    }

                    if ((tri.flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT) == 0)
                        break;
                    i++;
                }

                return;
            }

            xClumpCollBSPBranchNode branch = result.branchNodes[nodeIndex];
            if (forbiddenXBounds != null && branch.LeftAxis == ClumpAxis.X)
            {
                foreach (var forbidden in forbiddenXBounds)
                {
                    Assert.False(
                        branch.LeftValue >= forbidden.minX - 1e-3f && branch.LeftValue <= forbidden.maxX + 1e-3f,
                        $"Split plane LeftValue {branch.LeftValue} landed inside omitted geometry X [{forbidden.minX}, {forbidden.maxX}].");
                    Assert.False(
                        branch.RightValue >= forbidden.minX - 1e-3f && branch.RightValue <= forbidden.maxX + 1e-3f,
                        $"Split plane RightValue {branch.RightValue} landed inside omitted geometry X [{forbidden.minX}, {forbidden.maxX}].");
                }
            }

            float leftMaxX = branch.LeftAxis == ClumpAxis.X ? Math.Min(boundMaxX, branch.LeftValue) : boundMaxX;
            float rightMinX = branch.RightAxis == ClumpAxis.X ? Math.Max(boundMinX, branch.RightValue) : boundMinX;

            VisitNode(branch.LeftType, branch.LeftIndex, boundMinX, leftMaxX);
            VisitNode(branch.RightType, branch.RightIndex, rightMinX, boundMaxX);
        }

        VisitNode(ClumpCollType.Branch, 0, float.NegativeInfinity, float.PositiveInfinity);
        Assert.Equal(result.triangles.Length, visitedTriangles.Count);
    }

    [Fact]
    public void CollisJspInfo_ReorderedAtomics_BindsTrianglesToGeometryVertices()
    {
        var (geo0, minX0, maxX0) = CreateLocalizedJspGeometry(0f, triangleCount: 3, materialIndex: 0);
        var (geo1, minX1, maxX1) = CreateLocalizedJspGeometry(100f, triangleCount: 5, materialIndex: 1);
        var (geo2, minX2, maxX2) = CreateLocalizedJspGeometry(200f, triangleCount: 4, materialIndex: 2);

        // Non-identity mapping: atomic 0 -> geo 2, atomic 1 -> geo 0, atomic 2 -> geo 1.
        var clump = CreateMappedClump([geo0, geo1, geo2], [2, 0, 1]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        Assert.Equal(3 + 5 + 4, result.triangles.Length);
        Assert.Equal(4, result.triangles.Count(t => t.atomIndex == 0));
        Assert.Equal(3, result.triangles.Count(t => t.atomIndex == 1));
        Assert.Equal(5, result.triangles.Count(t => t.atomIndex == 2));

        AssertJspBspSpatialBindings(
            result,
            new Dictionary<ushort, (float minX, float maxX)>
            {
                [0] = (minX2, maxX2),
                [1] = (minX0, maxX0),
                [2] = (minX1, maxX1),
            });
    }

    [Fact]
    public void CollisJspInfo_SharedGeometryAcrossAtomics_ReusesGeometryVertexOffset()
    {
        var (geo0, minX0, maxX0) = CreateLocalizedJspGeometry(0f, triangleCount: 4, materialIndex: 0);
        var (geo1, minX1, maxX1) = CreateLocalizedJspGeometry(100f, triangleCount: 5, materialIndex: 1);

        // Atomics 1 and 2 both reference geo 1; atomic 0 references geo 0.
        var clump = CreateMappedClump([geo0, geo1], [0, 1, 1]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        Assert.Equal(4 + 5 + 5, result.triangles.Length);
        Assert.Equal(4, result.triangles.Count(t => t.atomIndex == 0));
        Assert.Equal(5, result.triangles.Count(t => t.atomIndex == 1));
        Assert.Equal(5, result.triangles.Count(t => t.atomIndex == 2));

        AssertJspBspSpatialBindings(
            result,
            new Dictionary<ushort, (float minX, float maxX)>
            {
                [0] = (minX0, maxX0),
                [1] = (minX1, maxX1),
                [2] = (minX1, maxX1),
            });
    }

    [Fact]
    public void CollisJspInfo_AtomicCountDiffersFromGeometryCountWithOmittedGeometry_PreservesOffsets()
    {
        var (geo0, minX0, maxX0) = CreateLocalizedJspGeometry(0f, triangleCount: 4, materialIndex: 0);
        var (geo1Omitted, minX1, maxX1) = CreateLocalizedJspGeometry(100f, triangleCount: 5, materialIndex: 1);
        var (geo2, minX2, maxX2) = CreateLocalizedJspGeometry(200f, triangleCount: 3, materialIndex: 2);

        // geo1Omitted is not referenced by any atomic.
        var clump = CreateMappedClump([geo0, geo1Omitted, geo2], [0, 2]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        Assert.Equal(4 + 3, result.triangles.Length);
        Assert.Equal(4, result.triangles.Count(t => t.atomIndex == 0));
        Assert.Equal(3, result.triangles.Count(t => t.atomIndex == 1));

        AssertJspBspSpatialBindings(
            result,
            new Dictionary<ushort, (float minX, float maxX)>
            {
                [0] = (minX0, maxX0),
                [1] = (minX2, maxX2),
            },
            forbiddenXBounds: [(minX1, maxX1)]);
    }

    [Fact]
    public void CollisJspInfo_MismatchedNumVertices_UsesMorphTargetVertexLength()
    {
        // Case 1: Deflated numVertices on geo1 (which is appended first in reverse geometry order).
        var (geo0Deflated, minX0, maxX0) = CreateLocalizedJspGeometry(0f, triangleCount: 4, materialIndex: 0);
        var (geo1Deflated, minX1, maxX1) = CreateLocalizedJspGeometry(100f, triangleCount: 4, materialIndex: 1);
        geo0Deflated.geometryStruct.numVertices = 999;
        geo1Deflated.geometryStruct.numVertices = 3;

        var deflatedClump = CreateMappedClump([geo0Deflated, geo1Deflated], [0, 1]);
        HI_Tags_BEEF01 deflatedResult = new Collis_JSPINFO().HIJSPCollisionBuild(deflatedClump);

        Assert.Equal(8, deflatedResult.triangles.Length);
        AssertJspBspSpatialBindings(
            deflatedResult,
            new Dictionary<ushort, (float minX, float maxX)>
            {
                [0] = (minX0, maxX0),
                [1] = (minX1, maxX1),
            });

        // Case 2: Inflated numVertices on geo1 (previously pushed geo0 indices out of range).
        var (geo0Inflated, minX2, maxX2) = CreateLocalizedJspGeometry(0f, triangleCount: 4, materialIndex: 0);
        var (geo1Inflated, minX3, maxX3) = CreateLocalizedJspGeometry(100f, triangleCount: 4, materialIndex: 1);
        geo0Inflated.geometryStruct.numVertices = 1;
        geo1Inflated.geometryStruct.numVertices = 500;

        var inflatedClump = CreateMappedClump([geo0Inflated, geo1Inflated], [0, 1]);
        HI_Tags_BEEF01 inflatedResult = new Collis_JSPINFO().HIJSPCollisionBuild(inflatedClump);

        Assert.Equal(8, inflatedResult.triangles.Length);
        AssertJspBspSpatialBindings(
            inflatedResult,
            new Dictionary<ushort, (float minX, float maxX)>
            {
                [0] = (minX2, maxX2),
                [1] = (minX3, maxX3),
            });
    }

    [Fact]
    public void CollisJspInfo_ThreeClumps_ReverseTraversalWithNonIdentityMappingsAndOmittedGeometries()
    {
        // Clump 0: reordered atomics (atomIndex 0 -> c0g1 @ 0, atomIndex 1 -> c0g0 @ 100)
        var (c0g0, c0Min0, c0Max0) = CreateLocalizedJspGeometry(100f, triangleCount: 3, materialIndex: 0);
        var (c0g1, c0Min1, c0Max1) = CreateLocalizedJspGeometry(0f, triangleCount: 4, materialIndex: 1);
        var clump0 = CreateMappedClump([c0g0, c0g1], [1, 0]);

        // Clump 1: omitted middle geometry (atomIndex 2 -> c1g0 @ 200; c1g1 @ 300 omitted)
        var (c1g0, c1Min0, c1Max0) = CreateLocalizedJspGeometry(200f, triangleCount: 4, materialIndex: 0);
        var (c1g1Omitted, c1Min1, c1Max1) = CreateLocalizedJspGeometry(300f, triangleCount: 5, materialIndex: 1);
        var clump1 = CreateMappedClump([c1g0, c1g1Omitted], [0]);

        // Clump 2: shared geometry + mismatched numVertices (atomIndex 3 -> c2g0 @ 400, atomIndex 4 -> c2g0 @ 400)
        var (c2g0, c2Min0, c2Max0) = CreateLocalizedJspGeometry(400f, triangleCount: 3, materialIndex: 0);
        c2g0.geometryStruct.numVertices = 42;
        var clump2 = CreateMappedClump([c2g0], [0, 0]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump0, clump1, clump2);

        Assert.Equal(4 + 3 + 4 + 3 + 3, result.triangles.Length);
        AssertJspBspSpatialBindings(
            result,
            new Dictionary<ushort, (float minX, float maxX)>
            {
                [0] = (c0Min1, c0Max1),
                [1] = (c0Min0, c0Max0),
                [2] = (c1Min0, c1Max0),
                [3] = (c2Min0, c2Max0),
                [4] = (c2Min0, c2Max0),
            },
            forbiddenXBounds: [(c1Min1, c1Max1)]);
    }

    [Fact]
    public void CollisShared_BuildData_Vertex3Constructor_MatchesVector3ConstructorAndValidatesInputs()
    {
        var vertex3s = new Vertex3[]
        {
            new(-12.5f, 3.25f, 0.5f),
            new(4.0f, -8.75f, 19.25f),
            new(1.5f, 6.0f, -2.0f),
        };
        var vector3s = vertex3s.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray();
        var triangles = new[] { new Triangle(0, 0, 1, 2) };

        var fromVertex3 = ExposedCollisShared.CreateBuildDataFromVertex3(vertex3s, triangles);
        var fromVector3 = ExposedCollisShared.CreateBuildData(vector3s, triangles);

        Assert.Equal(fromVector3.numVertices, fromVertex3.numVertices);
        Assert.Equal(fromVector3.numPolygons, fromVertex3.numPolygons);
        Assert.Equal(fromVector3.bbox.Minimum, fromVertex3.bbox.Minimum);
        Assert.Equal(fromVector3.bbox.Maximum, fromVertex3.bbox.Maximum);
        for (int i = 0; i < vertex3s.Length; i++)
            Assert.Equal(fromVector3.vertices[i].pos, fromVertex3.vertices[i].pos);

        Assert.Throws<ArgumentNullException>(() => ExposedCollisShared.CreateBuildDataFromVertex3(null, []));
        Assert.Throws<ArgumentNullException>(() => ExposedCollisShared.CreateBuildDataFromVertex3(vertex3s, null));
        Assert.Throws<InvalidDataException>(() => ExposedCollisShared.CreateBuildDataFromVertex3(Array.Empty<Vertex3>(), []));
        Assert.Throws<InvalidDataException>(() => ExposedCollisShared.CreateBuildDataFromVertex3(vertex3s, [new Triangle(0, 0, 1, 5)]));

        var emptyTriData = ExposedCollisShared.CreateBuildDataFromVertex3(vertex3s, []);
        Assert.Equal(3, emptyTriData.numVertices);
        Assert.Equal(0, emptyTriData.numPolygons);
    }

    [Fact]
    public void Collis36_DenseAndSmallMeshes_SortTrianglesTrueAndFalse_PreserveExactTreeAndBounds()
    {
        foreach (var (vertices, originalTriangles) in new[] { CreateRegularGridMesh(32), CreateGridMesh(3) })
        {
            var expected = new ReferenceFullScanCollis36().Build(vertices, originalTriangles);

            var geomTrianglesUnsorted = (Triangle[])originalTriangles.Clone();
            var geomUnsorted = CreateGeometry(vertices, geomTrianglesUnsorted);
            var actualGeomUnsorted = GetColTreeStruct(new Collis_36().RpCollisionGeometryBuildData(geomUnsorted, sortTriangles: false));
            AssertCollis36ExactParity(expected, actualGeomUnsorted);
            Assert.Equal(originalTriangles, geomTrianglesUnsorted);

            var atomicTrianglesUnsorted = (Triangle[])originalTriangles.Clone();
            var atomicUnsorted = CreateAtomicSector(vertices, atomicTrianglesUnsorted);
            var actualAtomicUnsorted = GetColTreeStruct(new Collis_36().RpCollisionAtomicBuildData(atomicUnsorted, sortTriangles: false));
            AssertCollis36ExactParity(expected, actualAtomicUnsorted);
            Assert.Equal(originalTriangles, atomicTrianglesUnsorted);

            var geomTrianglesSorted = (Triangle[])originalTriangles.Clone();
            var geomSorted = CreateGeometry(vertices, geomTrianglesSorted);
            var actualGeomSorted = GetColTreeStruct(new Collis_36().RpCollisionGeometryBuildData(geomSorted, sortTriangles: true));
            Assert.Equal(0, actualGeomSorted.useMap);
            Assert.Null(actualGeomSorted.triangleArray);
            Assert.Equal(expected.numTriangles, actualGeomSorted.numTriangles);
            Assert.Equal(expected.numSplits, actualGeomSorted.numSplits);
            Assert.Equal(expected.boxMinimum.X, actualGeomSorted.boxMinimum.X);
            Assert.Equal(expected.boxMinimum.Y, actualGeomSorted.boxMinimum.Y);
            Assert.Equal(expected.boxMinimum.Z, actualGeomSorted.boxMinimum.Z);
            Assert.Equal(expected.boxMaximum.X, actualGeomSorted.boxMaximum.X);
            Assert.Equal(expected.boxMaximum.Y, actualGeomSorted.boxMaximum.Y);
            Assert.Equal(expected.boxMaximum.Z, actualGeomSorted.boxMaximum.Z);
            Assert.Equal(expected.splitArray.Length, actualGeomSorted.splitArray.Length);
            for (int i = 0; i < expected.splitArray.Length; i++)
            {
                Assert.Equal(expected.splitArray[i].negativeSector.type, actualGeomSorted.splitArray[i].negativeSector.type);
                Assert.Equal(expected.splitArray[i].negativeSector.triangleAmount, actualGeomSorted.splitArray[i].negativeSector.triangleAmount);
                Assert.Equal(expected.splitArray[i].negativeSector.referenceIndex, actualGeomSorted.splitArray[i].negativeSector.referenceIndex);
                Assert.Equal(expected.splitArray[i].negativeSector.splitPosition, actualGeomSorted.splitArray[i].negativeSector.splitPosition);
                Assert.Equal(expected.splitArray[i].positiveSector.type, actualGeomSorted.splitArray[i].positiveSector.type);
                Assert.Equal(expected.splitArray[i].positiveSector.triangleAmount, actualGeomSorted.splitArray[i].positiveSector.triangleAmount);
                Assert.Equal(expected.splitArray[i].positiveSector.referenceIndex, actualGeomSorted.splitArray[i].positiveSector.referenceIndex);
                Assert.Equal(expected.splitArray[i].positiveSector.splitPosition, actualGeomSorted.splitArray[i].positiveSector.splitPosition);
            }
            for (int i = 0; i < originalTriangles.Length; i++)
                Assert.Equal(originalTriangles[expected.triangleArray[i]], geomTrianglesSorted[i]);

            var atomicTrianglesSorted = (Triangle[])originalTriangles.Clone();
            var atomicSorted = CreateAtomicSector(vertices, atomicTrianglesSorted);
            var actualAtomicSorted = GetColTreeStruct(new Collis_36().RpCollisionAtomicBuildData(atomicSorted, sortTriangles: true));
            Assert.Equal(0, actualAtomicSorted.useMap);
            Assert.Null(actualAtomicSorted.triangleArray);
            Assert.Equal(geomTrianglesSorted, atomicTrianglesSorted);
        }
    }

    [Fact]
    public void CollisJspInfo_TriangleStripWithDegenerates_PreservesReverseFlagsAndExactCount()
    {
        var vertices = new Vertex3[]
        {
            new(0f, 0f, 0f),
            new(2f, 0f, 0f),
            new(0f, 2f, 0f),
            new(2f, 2f, 0f),
            new(4f, 0f, 0f),
            new(4f, 2f, 0f),
            new(6f, 0f, 0f),
            new(6f, 2f, 0f),
            new(8f, 0f, 0f),
            new(8f, 2f, 0f),
        };

        // Strip with two degenerate connectors (3,3,4 and 3,4,4) between two quad strips.
        int[] stripIndices = [0, 1, 2, 3, 3, 4, 4, 5, 6, 7, 8, 9];
        var binMesh = new BinMeshPLG_050E
        {
            binMeshHeaderFlags = BinMeshHeaderFlags.TriangleStrip,
            numMeshes = 1,
            totalIndexCount = stripIndices.Length,
            binMeshList =
            [
                new BinMesh
                {
                    materialIndex = 2,
                    indexCount = stripIndices.Length,
                    vertexIndices = stripIndices,
                }
            ]
        };

        var geometry = CreateGeometry(vertices, Array.Empty<Triangle>(), binMesh);
        var clump = CreateClump([geometry], [AtomicFlags.Render | AtomicFlags.CollisionTest]);

        HI_Tags_BEEF01 result = new Collis_JSPINFO().HIJSPCollisionBuild(clump);

        // Non-degenerate windows in stripIndices:
        // idx 0: (0,1,2) even -> not reverse
        // idx 1: (1,2,3) odd  -> reverse
        // idx 2: (2,3,3) degen
        // idx 3: (3,3,4) degen
        // idx 4: (3,4,4) degen
        // idx 5: (4,4,5) degen
        // idx 6: (4,5,6) even -> not reverse
        // idx 7: (5,6,7) odd  -> reverse
        // idx 8: (6,7,8) even -> not reverse
        // idx 9: (7,8,9) odd  -> reverse
        int[] expectedVertIndices = [0, 1, 6, 7, 8, 9];
        Assert.Equal(expectedVertIndices.Length, result.triangles.Length);
        Assert.Equal(expectedVertIndices, result.triangles.Select(t => t.rawIdx).OrderBy(x => x).ToArray());

        foreach (var tri in result.triangles)
        {
            Assert.Equal((short)2, tri.matIndex);
            bool expectedReverse = (tri.rawIdx & 1) != 0;
            bool actualReverse = (tri.flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISREVERSE) != 0;
            Assert.Equal(expectedReverse, actualReverse);
            Assert.True((tri.flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISVISIBLE) != 0);
            Assert.True((tri.flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISSOLID) != 0);
        }

        int leafChainEnds = result.triangles.Count(t => (t.flags & ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT) == 0);
        Assert.Equal(result.branchNodes.Length + 1, leafChainEnds);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void CollisAllBuilders_Dense64x64Grid_AllocationBoundsConfirmReducedHeapChurn()
    {
        var (vertices, triangles) = CreateRegularGridMesh(64);
        var geometry = CreateGeometry(vertices, triangles);
        var clump = CreateJspClump(vertices, triangles);

        static (double medianMs, long minAllocBytes) Measure(Action action, Action beforeEach = null)
        {
            const int warmups = 3;
            const int trials = 5;

            for (int i = 0; i < warmups; i++)
            {
                beforeEach?.Invoke();
                action();
            }

            double[] elapsedMs = new double[trials];
            long minAllocated = long.MaxValue;

            for (int i = 0; i < trials; i++)
            {
                beforeEach?.Invoke();
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                action();
                long elapsed = Stopwatch.GetTimestamp() - start;
                long allocAfter = GC.GetAllocatedBytesForCurrentThread();

                elapsedMs[i] = elapsed * 1000.0 / Stopwatch.Frequency;
                long allocated = allocAfter - allocBefore;
                if (allocated < minAllocated)
                    minAllocated = allocated;
            }

            Array.Sort(elapsedMs);
            return (elapsedMs[trials / 2], minAllocated);
        }

        var (c31Ms, c31Alloc) = Measure(() => new Collis_31().RpCollisionGeometryBuildData(geometry));
        var (c36UnsortedMs, c36UnsortedAlloc) = Measure(() => new Collis_36().RpCollisionGeometryBuildData(geometry, sortTriangles: false));

        var sortableTriangles = new Triangle[triangles.Length];
        var sortableGeometry = CreateGeometry(vertices, sortableTriangles);
        var (c36SortedMs, c36SortedAlloc) = Measure(
            () => new Collis_36().RpCollisionGeometryBuildData(sortableGeometry, sortTriangles: true),
            beforeEach: () => Array.Copy(triangles, sortableTriangles, triangles.Length));

        var (jspMs, jspAlloc) = Measure(() => new Collis_JSPINFO().HIJSPCollisionBuild(clump));

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"64x64 Grid allocation bounds (V={vertices.Length}, P={triangles.Length}):");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"  Collis_31:                  median={c31Ms:F2} ms, minAlloc={c31Alloc:N0} B");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"  Collis_36 (unsorted):       median={c36UnsortedMs:F2} ms, minAlloc={c36UnsortedAlloc:N0} B");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"  Collis_36 (sortTriangles):  median={c36SortedMs:F2} ms, minAlloc={c36SortedAlloc:N0} B");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"  Collis_JSPINFO:             median={jspMs:F2} ms, minAlloc={jspAlloc:N0} B");

        Assert.True(c31Ms >= 0 && c36UnsortedMs >= 0 && c36SortedMs >= 0 && jspMs >= 0);

        // Baselines before allocation optimization on 64x64 grid:
        //   Collis_31 ~1.59 MB, Collis_36 ~4.75 MB, Collis_JSPINFO ~1.79 MB.
        // Assert generous upper bounds well below legacy baselines and robust against JIT/CI variance.
        Assert.InRange(c31Alloc, 1, 1_000_000);
        Assert.InRange(c36UnsortedAlloc, 1, 3_500_000);
        Assert.InRange(c36SortedAlloc, 1, 3_500_000);
        Assert.InRange(jspAlloc, 1, 1_100_000);
    }
}
