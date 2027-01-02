using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Rendering;

public class JspNodeTreeBuildTests
{
    private const float MaxSplit = 1.0E38f;
    private const float MinSplit = -1.0E38f;

    private static NativeDataPLG_0510 CreateNativeDataPlg(
        NativeDataType dataType,
        NativeDataGC gcData = null,
        NativeDataPS2 ps2Data = null)
    {
        var plg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        var dataStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        dataStruct.nativeDataType = dataType;
        dataStruct.nativeData = gcData;
        dataStruct.nativeDataPs2 = ps2Data;
        plg.nativeDataStruct = dataStruct;
        return plg;
    }

    private static NativeDataPS2 CreatePs2NativeData(params Cluster[] clusters)
    {
        var ps2 = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));
        ps2.Batches = clusters == null || clusters.Length == 0
            ? new List<Batch>()
            : new List<Batch>
            {
                new Batch
                {
                    Clusters = new List<Cluster>(clusters),
                    EndCluster = new Cluster()
                }
            };
        return ps2;
    }

    private static Geometry_000F CreateMorphGeometry(Vertex3[] vertices)
    {
        var geoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
            numTriangles = 0,
            numVertices = vertices?.Length ?? 0,
            numMorphTargets = 1,
            triangles = Array.Empty<Triangle>(),
            morphTargets =
            [
                new MorphTarget
                {
                    hasVertices = vertices is { Length: > 0 } ? 1 : 0,
                    vertices = vertices
                }
            ]
        };

        return new Geometry_000F(
            new MaterialList_0008(Array.Empty<Material_0007>()),
            geoStruct,
            new Extension_0003(Array.Empty<RWSection>()));
    }

    private static Geometry_000F CreateGameCubeGeometry(Vertex3[] vertices)
    {
        var gc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(vertices ?? Array.Empty<Vertex3>(), rwGCNVertexAttribute.rwGCNVA_POS)
            ]
        };
        var plg = CreateNativeDataPlg(NativeDataType.GameCube, gcData: gc);

        var geoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYNATIVE,
            triangles = Array.Empty<Triangle>()
        };

        return new Geometry_000F(
            new MaterialList_0008(Array.Empty<Material_0007>()),
            geoStruct,
            new Extension_0003([plg]));
    }

    private static Geometry_000F CreatePs2PrimaryGeometry(List<Vertex3> primaryVertices, List<Vertex4> flagVertices = null)
    {
        var clusters = new List<Cluster>();
        if (primaryVertices != null)
        {
            clusters.Add(new Cluster<Vertex3>(
                new Cluster
                {
                    VIFCode4 = new VIFCode
                    {
                        VIFInstruct = VIFInstruction.UNPACK,
                        UnpackDataType = DataType.V3_32
                    }
                },
                primaryVertices));
        }
        if (flagVertices != null)
        {
            clusters.Add(new Cluster<Vertex4>(
                new Cluster
                {
                    VIFCode4 = new VIFCode
                    {
                        VIFInstruct = VIFInstruction.UNPACK,
                        UnpackDataType = DataType.V4_32
                    }
                },
                flagVertices));
        }

        var ps2 = CreatePs2NativeData(clusters.ToArray());
        var plg = CreateNativeDataPlg(NativeDataType.PS2, ps2Data: ps2);

        var geoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYNATIVE,
            triangles = Array.Empty<Triangle>()
        };

        return new Geometry_000F(
            new MaterialList_0008(Array.Empty<Material_0007>()),
            geoStruct,
            new Extension_0003([plg]));
    }

    private static Clump_0010 CreateClump(params Geometry_000F[] geometries)
    {
        var atomics = new Atomic_0014[geometries.Length];
        for (int i = 0; i < geometries.Length; i++)
        {
            atomics[i] = new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, i, AtomicFlags.None),
                atomicExtension = new Extension_0003(Array.Empty<RWSection>())
            };
        }

        return new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(geometries),
            atomics,
            new Extension_0003(Array.Empty<RWSection>()));
    }

    private static Clump_0010[] CreateSyntheticClumps(
        int clumpCount,
        int atomicsPerClump,
        int verticesPerAtomic,
        Func<Vertex3[], Geometry_000F> geometryFactory,
        int seed = 12345)
    {
        var rng = new Random(seed);
        var clumps = new Clump_0010[clumpCount];
        for (int c = 0; c < clumpCount; c++)
        {
            var geos = new Geometry_000F[atomicsPerClump];
            for (int a = 0; a < atomicsPerClump; a++)
            {
                float cx = (float)(rng.NextDouble() * 400.0 - 200.0);
                float cy = (float)(rng.NextDouble() * 400.0 - 200.0);
                float cz = (float)(rng.NextDouble() * 400.0 - 200.0);
                var verts = new Vertex3[verticesPerAtomic];
                for (int v = 0; v < verticesPerAtomic; v++)
                {
                    verts[v] = new Vertex3(
                        cx + (float)(rng.NextDouble() * 20.0 - 10.0),
                        cy + (float)(rng.NextDouble() * 20.0 - 10.0),
                        cz + (float)(rng.NextDouble() * 20.0 - 10.0));
                }
                geos[a] = geometryFactory(verts);
            }
            clumps[c] = CreateClump(geos);
        }
        return clumps;
    }

    private static void AssertTreesBitIdentical(
        xJSPNodeTreeBranch[] expectedBranches,
        xJSPNodeTreeLeaf[] expectedLeaves,
        xJSPNodeTreeBranch[] actualBranches,
        xJSPNodeTreeLeaf[] actualLeaves)
    {
        Assert.Equal(expectedBranches.Length, actualBranches.Length);
        for (int i = 0; i < expectedBranches.Length; i++)
        {
            Assert.Equal(expectedBranches[i].leftNode, actualBranches[i].leftNode);
            Assert.Equal(expectedBranches[i].rightNode, actualBranches[i].rightNode);
            Assert.Equal(expectedBranches[i].leftType, actualBranches[i].leftType);
            Assert.Equal(expectedBranches[i].rightType, actualBranches[i].rightType);
            Assert.Equal(expectedBranches[i].coord, actualBranches[i].coord);
            Assert.Equal(
                BitConverter.SingleToInt32Bits(expectedBranches[i].leftValue),
                BitConverter.SingleToInt32Bits(actualBranches[i].leftValue));
            Assert.Equal(
                BitConverter.SingleToInt32Bits(expectedBranches[i].rightValue),
                BitConverter.SingleToInt32Bits(actualBranches[i].rightValue));
        }

        Assert.Equal(expectedLeaves.Length, actualLeaves.Length);
        for (int i = 0; i < expectedLeaves.Length; i++)
        {
            Assert.Equal(expectedLeaves[i].nodeIndex, actualLeaves[i].nodeIndex);
            Assert.Equal(expectedLeaves[i].leafCount, actualLeaves[i].leafCount);
            Assert.Equal(
                BitConverter.SingleToInt32Bits(expectedLeaves[i].inf.X),
                BitConverter.SingleToInt32Bits(actualLeaves[i].inf.X));
            Assert.Equal(
                BitConverter.SingleToInt32Bits(expectedLeaves[i].inf.Y),
                BitConverter.SingleToInt32Bits(actualLeaves[i].inf.Y));
            Assert.Equal(
                BitConverter.SingleToInt32Bits(expectedLeaves[i].inf.Z),
                BitConverter.SingleToInt32Bits(actualLeaves[i].inf.Z));
            Assert.Equal(
                BitConverter.SingleToInt32Bits(expectedLeaves[i].sup.X),
                BitConverter.SingleToInt32Bits(actualLeaves[i].sup.X));
            Assert.Equal(
                BitConverter.SingleToInt32Bits(expectedLeaves[i].sup.Y),
                BitConverter.SingleToInt32Bits(actualLeaves[i].sup.Y));
            Assert.Equal(
                BitConverter.SingleToInt32Bits(expectedLeaves[i].sup.Z),
                BitConverter.SingleToInt32Bits(actualLeaves[i].sup.Z));
        }
    }

    [Fact]
    public void NodeTreeBuild_MorphTargetGameCubeAndPs2_ProduceBitIdenticalTrees()
    {
        Clump_0010[] morphClumps = CreateSyntheticClumps(3, 12, 48, CreateMorphGeometry);
        Clump_0010[] gcClumps = CreateSyntheticClumps(3, 12, 48, CreateGameCubeGeometry);
        Clump_0010[] ps2PrimaryClumps = CreateSyntheticClumps(
            3, 12, 48,
            verts => CreatePs2PrimaryGeometry(new List<Vertex3>(verts)));
        Clump_0010[] ps2FallbackClumps = CreateSyntheticClumps(
            3, 12, 48,
            verts => CreatePs2PrimaryGeometry(
                null,
                verts.Select(v => new Vertex4(v.X, v.Y, v.Z, 1)).ToList()));

        var (refBranches, refLeaves) = ReferenceJspNodeTreeBuilder.Build(morphClumps);

        var morphSection = new HI_Tags_BEEF02 { Version = 5 };
        morphSection.xJSPNodeTreeBuild(morphClumps);
        AssertTreesBitIdentical(refBranches, refLeaves, morphSection.branchNodes, morphSection.leafNodes);

        var gcSection = new HI_Tags_BEEF02 { Version = 5 };
        gcSection.xJSPNodeTreeBuild(gcClumps);
        AssertTreesBitIdentical(refBranches, refLeaves, gcSection.branchNodes, gcSection.leafNodes);

        var ps2PrimarySection = new HI_Tags_BEEF02 { Version = 5 };
        ps2PrimarySection.xJSPNodeTreeBuild(ps2PrimaryClumps);
        AssertTreesBitIdentical(refBranches, refLeaves, ps2PrimarySection.branchNodes, ps2PrimarySection.leafNodes);

        var ps2FallbackSection = new HI_Tags_BEEF02 { Version = 5 };
        ps2FallbackSection.xJSPNodeTreeBuild(ps2FallbackClumps);
        AssertTreesBitIdentical(refBranches, refLeaves, ps2FallbackSection.branchNodes, ps2FallbackSection.leafNodes);
    }

    [Fact]
    public void NodeTreeBuild_Ps2PrimaryNonEmpty_DoesNotUseFlagVerticesFallback()
    {
        var primary = new List<Vertex3>
        {
            new Vertex3(-2f, -3f, -4f),
            new Vertex3(5f, 6f, 7f),
        };
        var distantFlagFallback = new List<Vertex4>
        {
            new Vertex4(-999f, -999f, -999f, 1),
            new Vertex4(999f, 999f, 999f, 1),
        };

        Clump_0010 clump = CreateClump(CreatePs2PrimaryGeometry(primary, distantFlagFallback));

        var section = new HI_Tags_BEEF02 { Version = 5 };
        section.xJSPNodeTreeBuild(clump);

        Assert.Empty(section.branchNodes);
        Assert.Single(section.leafNodes);
        Assert.Equal(new Vector3(-2f, -3f, -4f), section.leafNodes[0].inf);
        Assert.Equal(new Vector3(5f, 6f, 7f), section.leafNodes[0].sup);
    }

    [Fact]
    public void NodeTreeBuild_SingleAtomicClump_ProducesSingleLeafAndNoBranches()
    {
        Clump_0010 clump = CreateClump(CreateMorphGeometry(
        [
            new Vertex3(1.5f, -2.5f, 3.25f),
            new Vertex3(-4.5f, 6.75f, 0.5f),
        ]));

        var section = new HI_Tags_BEEF02 { Version = 5 };
        section.xJSPNodeTreeBuild(clump);

        Assert.Empty(section.branchNodes);
        Assert.Single(section.leafNodes);
        Assert.Equal(0, section.leafNodes[0].nodeIndex);
        Assert.Equal(1, section.leafNodes[0].leafCount);
        Assert.Equal(new Vector3(-4.5f, -2.5f, 0.5f), section.leafNodes[0].inf);
        Assert.Equal(new Vector3(1.5f, 6.75f, 3.25f), section.leafNodes[0].sup);
    }

    [Fact]
    public void NodeTreeBuild_DuplicateVertices_MatchesReferenceBitForBit()
    {
        var duplicated = new[]
        {
            new Vertex3(1f, 2f, 3f),
            new Vertex3(1f, 2f, 3f),
            new Vertex3(-5f, 4f, -1f),
            new Vertex3(-5f, 4f, -1f),
            new Vertex3(10f, -8f, 12f),
            new Vertex3(10f, -8f, 12f),
        };

        Clump_0010[] clumps =
        [
            CreateClump(
                CreateMorphGeometry(duplicated),
                CreateGameCubeGeometry(duplicated),
                CreatePs2PrimaryGeometry(new List<Vertex3>(duplicated)),
                CreatePs2PrimaryGeometry(null, duplicated.Select(v => new Vertex4(v.X, v.Y, v.Z, 1)).ToList()))
        ];

        var (refBranches, refLeaves) = ReferenceJspNodeTreeBuilder.Build(clumps);
        var section = new HI_Tags_BEEF02 { Version = 5 };
        section.xJSPNodeTreeBuild(clumps);

        AssertTreesBitIdentical(refBranches, refLeaves, section.branchNodes, section.leafNodes);
    }

    [Fact]
    public void NodeTreeBuild_EmptyClumpsAndEmptyVertexStreams_HandledSafely()
    {
        var section = new HI_Tags_BEEF02 { Version = 5 };

        section.xJSPNodeTreeBuild(null);
        Assert.Empty(section.branchNodes);
        Assert.Empty(section.leafNodes);

        section.xJSPNodeTreeBuild(Array.Empty<Clump_0010>());
        Assert.Empty(section.branchNodes);
        Assert.Empty(section.leafNodes);

        Clump_0010 emptyStreamClump = CreateClump(
            CreateMorphGeometry(Array.Empty<Vertex3>()),
            CreateGameCubeGeometry(Array.Empty<Vertex3>()),
            CreatePs2PrimaryGeometry(new List<Vertex3>(), new List<Vertex4>()));

        section.xJSPNodeTreeBuild(emptyStreamClump);
        Assert.Equal(3, section.leafNodes.Length);
        foreach (var leaf in section.leafNodes)
        {
            Assert.Equal(new Vector3(MinSplit), leaf.inf);
            Assert.Equal(new Vector3(MaxSplit), leaf.sup);
        }
    }

    [Fact]
    public void NodeTreeBuild_UnknownNativeDataType_ThrowsExpectedException()
    {
        NativeDataPLG_0510 unknownPlg = CreateNativeDataPlg((NativeDataType)999);
        var geoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYNATIVE,
            triangles = Array.Empty<Triangle>()
        };
        var geo = new Geometry_000F(
            new MaterialList_0008(Array.Empty<Material_0007>()),
            geoStruct,
            new Extension_0003([unknownPlg]));
        Clump_0010 clump = CreateClump(geo);

        var section = new HI_Tags_BEEF02 { Version = 5 };
        var ex = Assert.Throws<Exception>(() => section.xJSPNodeTreeBuild(clump));
        Assert.Equal("Unknown native data platform", ex.Message);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void NodeTreeBuild_MorphTargetAndGameCube_AvoidPerVertexHeapAllocations()
    {
        // 4 clumps * 50 atomics * 500 vertices = 100,000 vertices.
        // Baseline allocated ~1.27 MB (MorphTarget) and ~9.58 MB (GameCube) per build;
        // optimized path allocates only output arrays + flat TempSplit struct array (~17 KB / ~44 KB).
        Clump_0010[] morphClumps = CreateSyntheticClumps(4, 50, 500, CreateMorphGeometry);
        Clump_0010[] gcClumps = CreateSyntheticClumps(4, 50, 500, CreateGameCubeGeometry);
        var section = new HI_Tags_BEEF02 { Version = 5 };

        for (int i = 0; i < 3; i++)
        {
            section.xJSPNodeTreeBuild(morphClumps);
            section.xJSPNodeTreeBuild(gcClumps);
        }

        long minMorphBytes = MeasureMinAllocatedBytes(() => section.xJSPNodeTreeBuild(morphClumps));
        long minGcBytes = MeasureMinAllocatedBytes(() => section.xJSPNodeTreeBuild(gcClumps));

        Assert.True(
            minMorphBytes < 64_000,
            $"Expected MorphTarget xJSPNodeTreeBuild to allocate < 64,000 bytes (no per-vertex buffers), but allocated {minMorphBytes:N0} bytes.");
        Assert.True(
            minGcBytes < 128_000,
            $"Expected GameCube xJSPNodeTreeBuild to allocate < 128,000 bytes (no per-vertex Distinct/ToArray buffers), but allocated {minGcBytes:N0} bytes.");
    }

    private static long MeasureMinAllocatedBytes(Action action, int trials = 5)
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

    /// <summary>
    /// Reference implementation of the original LINQ + class-based xJSPNodeTreeBuild algorithm
    /// used to verify bit-for-bit identical branchNodes and leafNodes output.
    /// </summary>
    private sealed class ReferenceJspNodeTreeBuilder
    {
        private sealed class RefSplit
        {
            public RefSplitChild leftChild { get; } = new();
            public RefSplitChild rightChild { get; } = new();
            public int leftCount;
            public int rightCount;
            public int axis;
            public float leftValue;
            public float rightValue;
        }

        private sealed class RefSplitChild
        {
            public int node;
            public int type;
        }

        private RefSplit[] tempSplits;
        private int currSplitIndex;

        public static (xJSPNodeTreeBranch[] branches, xJSPNodeTreeLeaf[] leaves) Build(params Clump_0010[] clumps)
        {
            var builder = new ReferenceJspNodeTreeBuilder();
            return builder.BuildInternal(clumps);
        }

        private (xJSPNodeTreeBranch[], xJSPNodeTreeLeaf[]) BuildInternal(Clump_0010[] clumps)
        {
            currSplitIndex = 0;
            if (clumps == null || clumps.Length == 0)
                return ([], []);

            int totalAtomics = clumps.Sum(c => c?.atomicList?.Length ?? 0);
            if (totalAtomics == 0)
                return ([], []);

            var tleaf = new xJSPNodeTreeLeaf[totalAtomics];
            tempSplits = Enumerable.Range(0, tleaf.Length).Select(_ => new RefSplit()).ToArray();

            int atomCount = 0;
            foreach (var clump in clumps.Reverse())
            {
                if (clump?.atomicList == null || clump.atomicList.Length == 0)
                    continue;

                Geometry_000F[] geometries = clump.geometryList?.geometryList;
                foreach (var atomic in clump.atomicList.ToArray().Reverse())
                {
                    Geometry_000F geometry = null;
                    if (atomic?.atomicStruct != null && geometries != null)
                    {
                        int geometryIndex = atomic.atomicStruct.geometryIndex;
                        if (geometryIndex >= 0 && geometryIndex < geometries.Length)
                            geometry = geometries[geometryIndex];
                    }

                    NativeDataPLG_0510 nativePLG = geometry?.geometryExtension?.extensionSectionList?.OfType<NativeDataPLG_0510>().FirstOrDefault();

                    BoundingBox bbox = new BoundingBox(new Vector3(MinSplit), new Vector3(MaxSplit));
                    if (nativePLG?.nativeDataStruct != null)
                    {
                        switch (nativePLG.nativeDataStruct.nativeDataType)
                        {
                            case NativeDataType.GameCube:
                                NativeDataGC nativeDataGc = nativePLG.nativeDataStruct.nativeData;
                                Vector3[] gcVertices = nativeDataGc?.attr != null
                                    ? nativeDataGc.GetLinearVertices()?.Select(v => new Vector3(v.X, v.Y, v.Z)).Distinct().ToArray()
                                    : null;
                                if (gcVertices is { Length: > 0 })
                                    bbox = BoundingBox.FromPoints(gcVertices);
                                break;
                            case NativeDataType.PS2:
                                NativeDataPS2 nativeDataPs2 = nativePLG.nativeDataStruct.nativeDataPs2;
                                Vector3[] vertices = nativeDataPs2?.Batches != null
                                    ? nativeDataPs2.GetLinearVerticesList()?.Select(v => new Vector3(v.X, v.Y, v.Z)).Distinct().ToArray()
                                    : null;
                                Vector3[] ps2Points = vertices is { Length: > 0 }
                                    ? vertices
                                    : (nativeDataPs2?.Batches != null
                                        ? nativeDataPs2.GetLinearVerticesFlagList()?.Select(v => new Vector3(v.X, v.Y, v.Z)).Distinct().ToArray()
                                        : null);
                                if (ps2Points is { Length: > 0 })
                                    bbox = BoundingBox.FromPoints(ps2Points);
                                break;
                            default:
                                throw new Exception("Unknown native data platform");
                        }
                    }
                    else if (geometry?.geometryStruct?.morphTargets is { Length: > 0 } morphTargets &&
                             morphTargets[0].vertices is { Length: > 0 } morphVertices)
                    {
                        bbox = BoundingBox.FromPoints(morphVertices.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray());
                    }

                    tleaf[atomCount].nodeIndex = atomCount;
                    tleaf[atomCount].sup = bbox.Maximum;
                    tleaf[atomCount].inf = bbox.Minimum;
                    atomCount++;
                }
            }

            if (atomCount > 0)
                RecurseSplit(tleaf, atomCount, null, 0);

            var branchNodes = new xJSPNodeTreeBranch[currSplitIndex];
            for (int i = 0; i < currSplitIndex; i++)
            {
                branchNodes[i].leftNode = (ushort)tempSplits[i].leftChild.node;
                branchNodes[i].leftType = (byte)tempSplits[i].leftChild.type;
                branchNodes[i].rightNode = (ushort)tempSplits[i].rightChild.node;
                branchNodes[i].rightType = (byte)tempSplits[i].rightChild.type;
                branchNodes[i].coord = (ushort)(tempSplits[i].axis * 4);
                branchNodes[i].leftValue = tempSplits[i].leftValue;
                branchNodes[i].rightValue = tempSplits[i].rightValue;
            }

            return (branchNodes, tleaf);
        }

        private static float GetSplitVolumeSum(xJSPNodeTreeLeaf[] tleaf, int tleafIndex, int count, int axis, float coord)
        {
            int numLeft = 0;
            int numRight = 0;
            BoundingBox leftbox = new();
            BoundingBox rightbox = new();

            for (int i = 0; i < count; i++)
            {
                if (tleaf[tleafIndex + i].inf[axis] < coord)
                {
                    if (numLeft == 0)
                        leftbox = new BoundingBox(tleaf[tleafIndex + i].inf, tleaf[tleafIndex + i].sup);
                    else
                    {
                        if (tleaf[tleafIndex + i].inf.X < leftbox.Minimum.X)
                            leftbox.Minimum.X = tleaf[tleafIndex + i].inf.X;
                        if (tleaf[tleafIndex + i].inf.Y < leftbox.Minimum.Y)
                            leftbox.Minimum.Y = tleaf[tleafIndex + i].inf.Y;
                        if (tleaf[tleafIndex + i].inf.Z < leftbox.Minimum.Z)
                            leftbox.Minimum.Z = tleaf[tleafIndex + i].inf.Z;
                        if (leftbox.Maximum.X <= tleaf[tleafIndex + i].sup.X)
                            leftbox.Maximum.X = tleaf[tleafIndex + i].sup.X;
                        if (leftbox.Maximum.Y <= tleaf[tleafIndex + i].sup.Y)
                            leftbox.Maximum.Y = tleaf[tleafIndex + i].sup.Y;
                        if (leftbox.Maximum.Z <= tleaf[tleafIndex + i].sup.Z)
                            leftbox.Maximum.Z = tleaf[tleafIndex + i].sup.Z;
                    }
                    numLeft++;
                }

                if (coord < tleaf[tleafIndex + i].sup[axis] || coord == tleaf[tleafIndex + i].inf[axis])
                {
                    if (numRight == 0)
                        rightbox = new BoundingBox(tleaf[tleafIndex + i].inf, tleaf[tleafIndex + i].sup);
                    else
                    {
                        if (tleaf[tleafIndex + i].inf.X < rightbox.Minimum.X)
                            rightbox.Minimum.X = tleaf[tleafIndex + i].inf.X;
                        if (tleaf[tleafIndex + i].inf.Y < rightbox.Minimum.Y)
                            rightbox.Minimum.Y = tleaf[tleafIndex + i].inf.Y;
                        if (tleaf[tleafIndex + i].inf.Z < rightbox.Minimum.Z)
                            rightbox.Minimum.Z = tleaf[tleafIndex + i].inf.Z;
                        if (rightbox.Maximum.X <= tleaf[tleafIndex + i].sup.X)
                            rightbox.Maximum.X = tleaf[tleafIndex + i].sup.X;
                        if (rightbox.Maximum.Y <= tleaf[tleafIndex + i].sup.Y)
                            rightbox.Maximum.Y = tleaf[tleafIndex + i].sup.Y;
                        if (rightbox.Maximum.Z <= tleaf[tleafIndex + i].sup.Z)
                            rightbox.Maximum.Z = tleaf[tleafIndex + i].sup.Z;
                    }
                    numRight++;
                }
            }

            if (numLeft != count && numRight != count)
                return (leftbox.Size.X * leftbox.Size.Y * leftbox.Size.Z) + (rightbox.Size.X * rightbox.Size.Y * rightbox.Size.Z);
            return MaxSplit;
        }

        private static bool ChooseSplit(xJSPNodeTreeLeaf[] tleaf, int count, int tleafIndex, out int bestaxis, out float bestcoord)
        {
            Vector3 mean = new();
            float bestvolume = MaxSplit;
            float[] testarray = new float[3];
            bestaxis = 0;
            bestcoord = 0;

            for (int i = 0; i < count; i++)
                mean += tleaf[tleafIndex + i].inf + tleaf[tleafIndex + i].sup;
            mean /= count << 1;

            for (int axis = 0; axis < 3; axis++)
            {
                testarray[1] = mean[axis];
                testarray[0] = MinSplit;
                testarray[2] = MaxSplit;

                for (int i = 0; i < count; i++)
                {
                    float coord = tleaf[tleafIndex + i].inf[axis];
                    if (coord <= testarray[1] && testarray[0] < coord)
                        testarray[0] = coord;
                    if (coord < testarray[2] && testarray[1] <= coord)
                        testarray[2] = coord;
                }

                for (int i = 0; i < 3; i++)
                {
                    float coord = GetSplitVolumeSum(tleaf, tleafIndex, count, axis, testarray[i]);
                    if (coord < bestvolume)
                    {
                        bestaxis = axis;
                        bestcoord = testarray[i];
                        bestvolume = coord;
                    }
                }
            }

            return MaxSplit == bestvolume;
        }

        private void RecurseSplit(xJSPNodeTreeLeaf[] tleaf, int count, RefSplitChild child, int tleafIndex)
        {
            if (count < 2 || ChooseSplit(tleaf, count, tleafIndex, out int bestaxis, out float bestcoord))
            {
                if (child != null)
                {
                    child.node = tleafIndex;
                    child.type = 1;
                }
                tleaf[tleafIndex].leafCount = count;
            }
            else
            {
                int lastright = count;
                for (int i = 0; i < lastright; i++)
                {
                    if (bestcoord <= 0.5 * (tleaf[tleafIndex + i].inf[bestaxis] + tleaf[tleafIndex + i].sup[bestaxis]))
                    {
                        lastright--;
                        xJSPNodeTreeLeaf templeaf = tleaf[tleafIndex + i];
                        tleaf[tleafIndex + i] = tleaf[tleafIndex + lastright];
                        tleaf[tleafIndex + lastright] = templeaf;
                        i--;
                    }
                }

                if (lastright == count || lastright == 0)
                {
                    if (child != null)
                    {
                        child.node = tleafIndex;
                        child.type = 1;
                    }
                    tleaf[tleafIndex].leafCount = count;
                }
                else
                {
                    tempSplits[currSplitIndex].axis = bestaxis;
                    tempSplits[currSplitIndex].rightCount = count - lastright;
                    tempSplits[currSplitIndex].leftCount = lastright;
                    tempSplits[currSplitIndex].rightValue = MaxSplit;
                    tempSplits[currSplitIndex].leftValue = MinSplit;

                    for (int i = 0; i < lastright; i++)
                    {
                        if (tempSplits[currSplitIndex].leftValue <= tleaf[tleafIndex + i].sup[bestaxis])
                            tempSplits[currSplitIndex].leftValue = tleaf[tleafIndex + i].sup[bestaxis];
                    }

                    for (int i = lastright; i < count; i++)
                    {
                        if (tleaf[tleafIndex + i].inf[bestaxis] <= tempSplits[currSplitIndex].rightValue)
                            tempSplits[currSplitIndex].rightValue = tleaf[tleafIndex + i].inf[bestaxis];
                    }

                    if (child != null)
                    {
                        child.node = currSplitIndex;
                        child.type = 2;
                    }

                    int splitIndex = currSplitIndex++;
                    RecurseSplit(tleaf, lastright, tempSplits[splitIndex].leftChild, tleafIndex);
                    RecurseSplit(tleaf, count - lastright, tempSplits[splitIndex].rightChild, tleafIndex + lastright);
                }
            }
        }
    }
}
