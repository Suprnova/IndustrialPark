using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Other;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Rendering;

[Collection("Asset reference display")]
public class JspV5ScalingAndNodeTreeTests
{
    private const float DefaultMinSplit = -1.0E38f;
    private const float DefaultMaxSplit = 1.0E38f;

    private static AssetJSP_INFO CreateVersion5JspInfo(Platform platform = Platform.GameCube)
    {
        var info = new AssetJSP_INFO("TEST_V5_JSP_INFO", GameVersion.TSSM, platform);
        info.Section1.branchNodes =
        [
            new xClumpCollBSPBranchNode { LeftAxis = ClumpAxis.X, LeftValue = -2f, RightValue = 4f },
            new xClumpCollBSPBranchNode { LeftAxis = ClumpAxis.Y, LeftValue = 1.5f, RightValue = -3f },
            new xClumpCollBSPBranchNode { LeftAxis = ClumpAxis.Z, LeftValue = 5f, RightValue = 10f },
        ];
        info.Section2.Version = 5;
        info.Section2.jspNodeList =
        [
            new xJSPNodeInfo { originalMatIndex = 0, nodeFlags = 1, sortOrder = 2 },
            new xJSPNodeInfo { originalMatIndex = 1, nodeFlags = 3, sortOrder = -1 },
        ];
        info.Section2.branchNodes =
        [
            new xJSPNodeTreeBranch { coord = 0, leftValue = -1f, rightValue = 2f, leftNode = 0, rightNode = 1, leftType = 1, rightType = 1 },
            new xJSPNodeTreeBranch { coord = 4, leftValue = 3f, rightValue = 6f, leftNode = 0, rightNode = 1, leftType = 1, rightType = 1 },
            new xJSPNodeTreeBranch { coord = 8, leftValue = -4f, rightValue = 8f, leftNode = 0, rightNode = 1, leftType = 1, rightType = 1 },
        ];
        info.Section2.leafNodes =
        [
            new xJSPNodeTreeLeaf
            {
                nodeIndex = 0,
                leafCount = 1,
                inf = new Vector3(-2f, 1f, -3f),
                sup = new Vector3(4f, 5f, 6f),
            },
            new xJSPNodeTreeLeaf
            {
                nodeIndex = 1,
                leafCount = 1,
                inf = new Vector3(10f, -20f, 0f),
                sup = new Vector3(15f, -5f, 8f),
            },
        ];
        info.Section2.stripVecList =
        [
            new Vertex3(1f, -2f, 3f),
            new Vertex3(-4f, 5f, -6f),
        ];
        return info;
    }

    private static Clump_0010 CreateClumpWithGeometries(params Geometry_000F[] geometries)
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

    private static NativeDataPLG_0510 CreateNativeDataPlg(NativeDataType dataType, NativeDataGC gcData = null, NativeDataPS2 ps2Data = null)
    {
        var plg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        var dataStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        dataStruct.nativeDataType = dataType;
        dataStruct.nativeData = gcData;
        dataStruct.nativeDataPs2 = ps2Data;
        plg.nativeDataStruct = dataStruct;
        return plg;
    }

    private static NativeDataPS2 CreatePs2NativeData(List<Cluster> clusters)
    {
        var ps2 = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));
        ps2.Batches = clusters == null
            ? new List<Batch>()
            : new List<Batch>
            {
                new Batch
                {
                    Clusters = clusters,
                    EndCluster = new Cluster()
                }
            };
        return ps2;
    }

    private static Geometry_000F CreateGeometryWithExtension(RWSection[] extensionSections, MorphTarget[] morphTargets = null)
    {
        var geoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
            numTriangles = 0,
            numVertices = 0,
            numMorphTargets = morphTargets?.Length ?? 0,
            triangles = Array.Empty<Triangle>(),
            morphTargets = morphTargets
        };

        return new Geometry_000F(
            new MaterialList_0008(Array.Empty<Material_0007>()),
            geoStruct,
            new Extension_0003(extensionSections));
    }

    private static AssetJSP CreateSyntheticSingleAtomicJsp(string assetName)
    {
        var geo = CreateGeometryWithExtension(
            Array.Empty<RWSection>(),
            [
                new MorphTarget
                {
                    hasVertices = 1,
                    vertices = [new Vertex3(0f, 0f, 0f)]
                }
            ]);
        var clump = CreateClumpWithGeometries(geo);
        byte[] data = RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
        return new AssetJSP(assetName, AssetType.JSP, data);
    }

    [Fact]
    public void ApplyScale_Version5_PositiveScale_ScalesBranchesLeavesAndStripVecList()
    {
        AssetJSP_INFO info = CreateVersion5JspInfo();
        var factor = new Vector3(2f, 3f, 0.5f);

        info.ApplyScale(factor);

        Assert.Equal(-4f, info.Section1.branchNodes[0].LeftValue);
        Assert.Equal(8f, info.Section1.branchNodes[0].RightValue);
        Assert.Equal(4.5f, info.Section1.branchNodes[1].LeftValue);
        Assert.Equal(-9f, info.Section1.branchNodes[1].RightValue);
        Assert.Equal(2.5f, info.Section1.branchNodes[2].LeftValue);
        Assert.Equal(5f, info.Section1.branchNodes[2].RightValue);

        Assert.Equal(-2f, info.Section2.branchNodes[0].leftValue);
        Assert.Equal(4f, info.Section2.branchNodes[0].rightValue);
        Assert.Equal(9f, info.Section2.branchNodes[1].leftValue);
        Assert.Equal(18f, info.Section2.branchNodes[1].rightValue);
        Assert.Equal(-2f, info.Section2.branchNodes[2].leftValue);
        Assert.Equal(4f, info.Section2.branchNodes[2].rightValue);

        Assert.Equal(new Vector3(-4f, 3f, -1.5f), info.Section2.leafNodes[0].inf);
        Assert.Equal(new Vector3(8f, 15f, 3f), info.Section2.leafNodes[0].sup);
        Assert.Equal(new Vector3(20f, -60f, 0f), info.Section2.leafNodes[1].inf);
        Assert.Equal(new Vector3(30f, -15f, 4f), info.Section2.leafNodes[1].sup);

        Assert.Equal(2f, info.Section2.stripVecList[0].X);
        Assert.Equal(-6f, info.Section2.stripVecList[0].Y);
        Assert.Equal(1.5f, info.Section2.stripVecList[0].Z);
        Assert.Equal(-8f, info.Section2.stripVecList[1].X);
        Assert.Equal(15f, info.Section2.stripVecList[1].Y);
        Assert.Equal(-3f, info.Section2.stripVecList[1].Z);
    }

    [Fact]
    public void ApplyScale_Version5_NegativeScale_NormalizesLeafMinMaxAndScalesStripVecList()
    {
        AssetJSP_INFO info = CreateVersion5JspInfo();
        var factor = new Vector3(-2f, 3f, -0.5f);

        info.ApplyScale(factor);

        // Leaf 0: inf=(-2, 1, -3), sup=(4, 5, 6) -> scaledInf=(4, 3, 1.5), scaledSup=(-8, 15, -3)
        Assert.Equal(new Vector3(-8f, 3f, -3f), info.Section2.leafNodes[0].inf);
        Assert.Equal(new Vector3(4f, 15f, 1.5f), info.Section2.leafNodes[0].sup);

        // Leaf 1: inf=(10, -20, 0), sup=(15, -5, 8) -> scaledInf=(-20, -60, 0), scaledSup=(-30, -15, -4)
        Assert.Equal(new Vector3(-30f, -60f, -4f), info.Section2.leafNodes[1].inf);
        Assert.Equal(new Vector3(-20f, -15f, 0f), info.Section2.leafNodes[1].sup);

        foreach (var leaf in info.Section2.leafNodes)
        {
            Assert.True(leaf.inf.X <= leaf.sup.X);
            Assert.True(leaf.inf.Y <= leaf.sup.Y);
            Assert.True(leaf.inf.Z <= leaf.sup.Z);
        }

        Assert.Equal(-2f, info.Section2.stripVecList[0].X);
        Assert.Equal(-6f, info.Section2.stripVecList[0].Y);
        Assert.Equal(-1.5f, info.Section2.stripVecList[0].Z);
        Assert.Equal(8f, info.Section2.stripVecList[1].X);
        Assert.Equal(15f, info.Section2.stripVecList[1].Y);
        Assert.Equal(3f, info.Section2.stripVecList[1].Z);
    }

    [Theory]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.PlayStation2)]
    public void ApplyScale_Version5_RoundTripsThroughSerialization(Platform platform)
    {
        Endianness endianness = platform.Endianness();
        AssetJSP_INFO info = CreateVersion5JspInfo(platform);

        info.ApplyScale(new Vector3(-2f, 4f, -0.5f));

        byte[] serialized = info.Serialize(endianness);
        Assert.NotEmpty(serialized);
        AssetRecord record = AssetService.BuildAssetRecord(info, platform);
        var parsed = Assert.IsType<AssetJSP_INFO>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Equal(5, parsed.Section2.Version);
        Assert.Equal(info.Section2.branchNodes.Length, parsed.Section2.branchNodes.Length);
        Assert.Equal(info.Section2.leafNodes.Length, parsed.Section2.leafNodes.Length);
        Assert.Equal(info.Section2.stripVecList.Length, parsed.Section2.stripVecList.Length);

        for (int i = 0; i < info.Section2.branchNodes.Length; i++)
        {
            Assert.Equal(info.Section2.branchNodes[i].leftValue, parsed.Section2.branchNodes[i].leftValue);
            Assert.Equal(info.Section2.branchNodes[i].rightValue, parsed.Section2.branchNodes[i].rightValue);
        }

        for (int i = 0; i < info.Section2.leafNodes.Length; i++)
        {
            Assert.Equal(info.Section2.leafNodes[i].inf, parsed.Section2.leafNodes[i].inf);
            Assert.Equal(info.Section2.leafNodes[i].sup, parsed.Section2.leafNodes[i].sup);
        }

        for (int i = 0; i < info.Section2.stripVecList.Length; i++)
        {
            Assert.Equal(info.Section2.stripVecList[i].X, parsed.Section2.stripVecList[i].X);
            Assert.Equal(info.Section2.stripVecList[i].Y, parsed.Section2.stripVecList[i].Y);
            Assert.Equal(info.Section2.stripVecList[i].Z, parsed.Section2.stripVecList[i].Z);
        }
    }

    [Fact]
    public void ApplyScale_Version3_PreservesBfbbBehaviorAndDoesNotScaleVersion5Fields()
    {
        var info = new AssetJSP_INFO("TEST_V3_JSP_INFO", GameVersion.BFBB, Platform.GameCube);
        info.Section1.branchNodes =
        [
            new xClumpCollBSPBranchNode { LeftAxis = ClumpAxis.X, LeftValue = 2f, RightValue = 4f }
        ];
        info.Section2.Version = 3;
        info.Section2.leafNodes =
        [
            new xJSPNodeTreeLeaf { inf = new Vector3(1f, 2f, 3f), sup = new Vector3(4f, 5f, 6f) }
        ];
        info.Section2.stripVecList = [new Vertex3(7f, 8f, 9f)];
        info.Section3 = new HI_Tags_BEEF03 { vertexList = [new Vertex3(1f, -2f, 3f)] };

        info.ApplyScale(new Vector3(2f, 3f, 4f));

        Assert.Equal(4f, info.Section1.branchNodes[0].LeftValue);
        Assert.Equal(8f, info.Section1.branchNodes[0].RightValue);
        Assert.Equal(2f, info.Section3.vertexList[0].X);
        Assert.Equal(-6f, info.Section3.vertexList[0].Y);
        Assert.Equal(12f, info.Section3.vertexList[0].Z);

        // Version 3 must not touch Version 5 fields
        Assert.Equal(new Vector3(1f, 2f, 3f), info.Section2.leafNodes[0].inf);
        Assert.Equal(new Vector3(4f, 5f, 6f), info.Section2.leafNodes[0].sup);
        Assert.Equal(7f, info.Section2.stripVecList[0].X);
        Assert.Equal(8f, info.Section2.stripVecList[0].Y);
        Assert.Equal(9f, info.Section2.stripVecList[0].Z);
    }

    [Fact]
    public void ApplyScale_NullSectionsAndArrays_DoesNotThrow()
    {
        var allNullSections = new AssetJSP_INFO("NULL_SECTIONS", GameVersion.TSSM, Platform.GameCube)
        {
            Section1 = null,
            Section2 = null,
            Section3 = null,
        };
        allNullSections.ApplyScale(new Vector3(2f, 2f, 2f));

        var nullArrays = new AssetJSP_INFO("NULL_ARRAYS", GameVersion.TSSM, Platform.GameCube);
        nullArrays.Section1.branchNodes = null;
        nullArrays.Section2.Version = 5;
        nullArrays.Section2.branchNodes = null;
        nullArrays.Section2.leafNodes = null;
        nullArrays.Section2.stripVecList = null;
        nullArrays.ApplyScale(new Vector3(-1f, 2f, -3f));
    }

    [Fact]
    public void SetJspAssets_NullSection2OrJspNodeList_DoesNotThrowAndYieldsEmpty()
    {
        AssetJSP jsp = CreateSyntheticSingleAtomicJsp("JSP_GUARD_TEST");

        var nullSection2 = new AssetJSP_INFO("NULL_S2", GameVersion.TSSM, Platform.GameCube)
        {
            Section2 = null
        };
        Assert.Empty(nullSection2.SetJspAssets([jsp]).ToArray());
        Assert.Single(nullSection2.JSP_AssetIDs);

        var nullNodeList = new AssetJSP_INFO("NULL_NODELIST", GameVersion.TSSM, Platform.GameCube);
        nullNodeList.Section2.jspNodeList = null;
        Assert.Empty(nullNodeList.SetJspAssets([jsp]).ToArray());
        Assert.Single(nullNodeList.JSP_AssetIDs);
    }

    [Fact]
    public void NodeTreeBuild_Ps2FallbackToFlagVertices_ComputesExpectedBounds()
    {
        var flagCluster = new Cluster<Vertex4>(
            new Cluster
            {
                VIFCode4 = new VIFCode
                {
                    VIFInstruct = VIFInstruction.UNPACK,
                    UnpackDataType = DataType.V4_32
                }
            },
            new List<Vertex4>
            {
                new Vertex4(-5f, 2f, 10f, 1),
                new Vertex4(7f, -3f, 1f, 1),
            });

        NativeDataPS2 ps2Data = CreatePs2NativeData(new List<Cluster> { flagCluster });
        NativeDataPLG_0510 plg = CreateNativeDataPlg(NativeDataType.PS2, ps2Data: ps2Data);
        Geometry_000F geometry = CreateGeometryWithExtension([plg]);
        Clump_0010 clump = CreateClumpWithGeometries(geometry);

        var section2 = new HI_Tags_BEEF02 { Version = 5 };
        section2.xJSPNodeTreeBuild(clump);

        Assert.Single(section2.leafNodes);
        Assert.Equal(new Vector3(-5f, -3f, 1f), section2.leafNodes[0].inf);
        Assert.Equal(new Vector3(7f, 2f, 10f), section2.leafNodes[0].sup);
    }

    [Fact]
    public void NodeTreeBuild_Ps2NullOrBothEmptyVertices_KeepsDefaultBoundingBox()
    {
        // Case 1: nativeDataPs2 is null (simulates null vertex arrays)
        NativeDataPLG_0510 nullPs2Plg = CreateNativeDataPlg(NativeDataType.PS2, ps2Data: null);
        // Case 2: nativeDataPs2 has empty batches (both GetLinearVerticesList and GetLinearVerticesFlagList empty)
        NativeDataPLG_0510 emptyPs2Plg = CreateNativeDataPlg(NativeDataType.PS2, ps2Data: CreatePs2NativeData(null));

        Clump_0010 clump = CreateClumpWithGeometries(
            CreateGeometryWithExtension([nullPs2Plg]),
            CreateGeometryWithExtension([emptyPs2Plg]));

        var section2 = new HI_Tags_BEEF02 { Version = 5 };
        section2.xJSPNodeTreeBuild(clump);

        Assert.Equal(2, section2.leafNodes.Length);
        foreach (var leaf in section2.leafNodes)
        {
            Assert.Equal(new Vector3(DefaultMinSplit), leaf.inf);
            Assert.Equal(new Vector3(DefaultMaxSplit), leaf.sup);
        }
    }

    [Fact]
    public void NodeTreeBuild_GameCubeNullOrEmptyVertices_KeepsDefaultBoundingBox()
    {
        var emptyGc = new NativeDataGC { attr = Array.Empty<VertexAttribute>() };
        var emptyPosEntriesGc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(Array.Empty<Vertex3>(), rwGCNVertexAttribute.rwGCNVA_POS)
            ]
        };

        Clump_0010 clump = CreateClumpWithGeometries(
            CreateGeometryWithExtension([CreateNativeDataPlg(NativeDataType.GameCube, gcData: null)]),
            CreateGeometryWithExtension([CreateNativeDataPlg(NativeDataType.GameCube, gcData: emptyGc)]),
            CreateGeometryWithExtension([CreateNativeDataPlg(NativeDataType.GameCube, gcData: emptyPosEntriesGc)]));

        var section2 = new HI_Tags_BEEF02 { Version = 5 };
        section2.xJSPNodeTreeBuild(clump);

        Assert.Equal(3, section2.leafNodes.Length);
        foreach (var leaf in section2.leafNodes)
        {
            Assert.Equal(new Vector3(DefaultMinSplit), leaf.inf);
            Assert.Equal(new Vector3(DefaultMaxSplit), leaf.sup);
        }
    }

    [Fact]
    public void NodeTreeBuild_NullExtensionOrEmptyMorphTargetsOrVertices_DoesNotThrow()
    {
        var nullExtensionListGeo = CreateGeometryWithExtension(null, null);
        var emptyMorphTargetsGeo = CreateGeometryWithExtension(Array.Empty<RWSection>(), Array.Empty<MorphTarget>());
        var nullMorphVerticesGeo = CreateGeometryWithExtension(
            Array.Empty<RWSection>(),
            [new MorphTarget { hasVertices = 0, vertices = null }]);
        var emptyMorphVerticesGeo = CreateGeometryWithExtension(
            Array.Empty<RWSection>(),
            [new MorphTarget { hasVertices = 1, vertices = Array.Empty<Vertex3>() }]);

        Clump_0010 clump = CreateClumpWithGeometries(
            nullExtensionListGeo,
            emptyMorphTargetsGeo,
            nullMorphVerticesGeo,
            emptyMorphVerticesGeo);

        var section2 = new HI_Tags_BEEF02 { Version = 5 };
        section2.xJSPNodeTreeBuild(clump);

        Assert.Equal(4, section2.leafNodes.Length);
        foreach (var leaf in section2.leafNodes)
        {
            Assert.Equal(new Vector3(DefaultMinSplit), leaf.inf);
            Assert.Equal(new Vector3(DefaultMaxSplit), leaf.sup);
        }
    }

    [Fact]
    public void NodeTreeBuild_NullEmptyOrZeroAtomicClumps_DoesNotThrow()
    {
        var section2 = new HI_Tags_BEEF02 { Version = 5 };

        section2.xJSPNodeTreeBuild(null);
        Assert.Empty(section2.branchNodes);
        Assert.Empty(section2.leafNodes);

        section2.xJSPNodeTreeBuild(Array.Empty<Clump_0010>());
        Assert.Empty(section2.branchNodes);
        Assert.Empty(section2.leafNodes);

        Clump_0010 zeroAtomicClump = CreateClumpWithGeometries(Array.Empty<Geometry_000F>());
        section2.xJSPNodeTreeBuild(zeroAtomicClump);
        Assert.Empty(section2.branchNodes);
        Assert.Empty(section2.leafNodes);
    }
}
