using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest.Rendering;

[Collection("Asset reference display")]
public class JSPServiceConversionTests
{
    private static AssetJSP CreateSyntheticJsp(
        string assetName,
        int[] geometryIndexCounts,
        int? atomicCountOverride = null,
        int missingBinMeshGeoIndex = -1)
    {
        int geoCount = geometryIndexCounts.Length;
        int atomicCount = atomicCountOverride ?? geoCount;

        var geometries = new Geometry_000F[geoCount];
        for (int g = 0; g < geoCount; g++)
        {
            var geoStruct = new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                numTriangles = 0,
                numVertices = 1,
                numMorphTargets = 1,
                triangles = Array.Empty<Triangle>(),
                morphTargets =
                [
                    new MorphTarget
                    {
                        hasVertices = 1,
                        vertices = [new Vertex3(g * 2f, g, 0f)]
                    }
                ]
            };

            RWSection[] extensionSections = g == missingBinMeshGeoIndex
                ? Array.Empty<RWSection>()
                :
                [
                    new BinMeshPLG_050E
                    {
                        binMeshHeaderFlags = BinMeshHeaderFlags.TriangleList,
                        numMeshes = 0,
                        totalIndexCount = geometryIndexCounts[g],
                        binMeshList = Array.Empty<BinMesh>()
                    }
                ];

            geometries[g] = new Geometry_000F(
                new MaterialList_0008(Array.Empty<Material_0007>()),
                geoStruct,
                new Extension_0003(extensionSections));
        }

        var atomics = new Atomic_0014[atomicCount];
        for (int a = 0; a < atomicCount; a++)
        {
            int geoIdx = geoCount > 0 ? Math.Min(a, geoCount - 1) : 0;
            atomics[a] = new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, geoIdx, AtomicFlags.None),
                atomicExtension = new Extension_0003(Array.Empty<RWSection>())
            };
        }

        var clump = new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(geometries),
            atomics,
            new Extension_0003(Array.Empty<RWSection>()));

        byte[] data = RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
        return new AssetJSP(assetName, AssetType.JSP, data);
    }

    private static (AssetJSP_INFO info, Func<uint, Asset> lookup) CreateBfbbJspInfo(
        AssetJSP[] jsps,
        xClumpCollBSPTriangle[] triangles)
    {
        var map = new Dictionary<uint, Asset>(jsps.Length);
        var ids = new AssetID[jsps.Length];
        for (int i = 0; i < jsps.Length; i++)
        {
            map[jsps[i].assetID] = jsps[i];
            ids[i] = new AssetID(jsps[i].assetID);
        }

        var info = new AssetJSP_INFO("TEST_JSP_INFO", GameVersion.BFBB, Platform.GameCube)
        {
            JSP_AssetIDs = ids
        };
        info.Section1.triangles = triangles;
        info.Section2.Version = 3;
        info.Section3 = new HI_Tags_BEEF03 { vertexList = [new Vertex3(1f, 2f, 3f)] };
        return (info, id => map[id]);
    }

    private static (AssetJSP_INFO info, Func<uint, Asset> lookup) CreateTssmJspInfo(
        AssetJSP[] jsps,
        xClumpCollBSPTriangle[] triangles)
    {
        var map = new Dictionary<uint, Asset>(jsps.Length);
        var ids = new AssetID[jsps.Length];
        for (int i = 0; i < jsps.Length; i++)
        {
            map[jsps[i].assetID] = jsps[i];
            ids[i] = new AssetID(jsps[i].assetID);
        }

        var info = new AssetJSP_INFO("TEST_JSP_INFO", GameVersion.TSSM, Platform.GameCube)
        {
            JSP_AssetIDs = ids
        };
        info.Section1.triangles = triangles;
        info.Section2.Version = 5;
        info.Section2.stripVecList = [new Vertex3(4f, 5f, 6f)];
        return (info, id => map[id]);
    }

    [Fact]
    public void ConvertToNewerFormat_SingleClump_ComputesExpectedOffsetsAndMetadata()
    {
        // Geometries in reverse order: geo 2 (count 30) -> atomic 2 @ offset 0
        //                              geo 1 (count 20) -> atomic 1 @ offset 30
        //                              geo 0 (count 10) -> atomic 0 @ offset 50
        AssetJSP jsp = CreateSyntheticJsp("JSP_SINGLE", [10, 20, 30]);
        var triangles = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 2, meshVertIndex = 0 },
            new() { atomIndex = 2, meshVertIndex = 29 },
            new() { atomIndex = 1, meshVertIndex = 5 },
            new() { atomIndex = 0, meshVertIndex = 9 },
        };

        var (info, lookup) = CreateBfbbJspInfo([jsp], triangles);
        JSPService.ConvertJSPINFOToNewerFormat(info, lookup, Platform.GameCube);

        Assert.Equal(5, info.Section2.Version);
        Assert.Null(info.Section3);
        Assert.NotNull(info.Section4);
        Assert.Single(info.Section2.stripVecList);

        Assert.Equal((ushort)0x8000, info.Section1.triangles[0].atomIndex);
        Assert.Equal(0, info.Section1.triangles[0].rawIdx);

        Assert.Equal((ushort)0x8000, info.Section1.triangles[1].atomIndex);
        Assert.Equal(29, info.Section1.triangles[1].rawIdx);

        Assert.Equal((ushort)0x8000, info.Section1.triangles[2].atomIndex);
        Assert.Equal(35, info.Section1.triangles[2].rawIdx);

        Assert.Equal((ushort)0x8000, info.Section1.triangles[3].atomIndex);
        Assert.Equal(59, info.Section1.triangles[3].rawIdx);
    }

    [Fact]
    public void ConvertToLegacyFormat_SingleClump_MapsOffsetsAndResetsFlags()
    {
        // Reverse order: geo 2 -> [0, 30), geo 1 -> [30, 50), geo 0 -> [50, 60)
        AssetJSP jsp = CreateSyntheticJsp("JSP_SINGLE_LEGACY", [10, 20, 30]);
        var triangles = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 0, meshVertIndex = 0 },
            new() { atomIndex = 0, meshVertIndex = 29 },
            new() { atomIndex = 0, meshVertIndex = 30 },
            new() { atomIndex = 0, meshVertIndex = 49 },
            new() { atomIndex = 0, meshVertIndex = 50 },
            new() { atomIndex = 0, meshVertIndex = 59 },
        };

        var (info, lookup) = CreateTssmJspInfo([jsp], triangles);
        JSPService.ConvertJSPINFOToLegacyFormat(info, lookup);

        Assert.Equal(3, info.Section2.Version);
        Assert.NotNull(info.Section3);
        Assert.Single(info.Section3.vertexList);
        Assert.Null(info.Section4);

        Assert.Equal((ushort)2, info.Section1.triangles[0].atomIndex);
        Assert.Equal((ushort)0, info.Section1.triangles[0].meshVertIndex);

        Assert.Equal((ushort)2, info.Section1.triangles[1].atomIndex);
        Assert.Equal((ushort)29, info.Section1.triangles[1].meshVertIndex);

        Assert.Equal((ushort)1, info.Section1.triangles[2].atomIndex);
        Assert.Equal((ushort)0, info.Section1.triangles[2].meshVertIndex);

        Assert.Equal((ushort)1, info.Section1.triangles[3].atomIndex);
        Assert.Equal((ushort)19, info.Section1.triangles[3].meshVertIndex);

        Assert.Equal((ushort)0, info.Section1.triangles[4].atomIndex);
        Assert.Equal((ushort)0, info.Section1.triangles[4].meshVertIndex);

        Assert.Equal((ushort)0, info.Section1.triangles[5].atomIndex);
        Assert.Equal((ushort)9, info.Section1.triangles[5].meshVertIndex);
    }

    [Fact]
    public void ConvertBothDirections_MultiClump_MatchesExactClumpAndLocalGeometryIndices()
    {
        // Clump 0: geos [10, 20] (2 atomics)
        // Clump 1: geos [30, 40, 50] (3 atomics)
        // Total atomics = 5. Reverse traversal:
        //   Clump 1 geo 2 (50): offset 0,   atomicOffset 4
        //   Clump 1 geo 1 (40): offset 50,  atomicOffset 3
        //   Clump 1 geo 0 (30): offset 90,  atomicOffset 2
        //   Clump 0 geo 1 (20): offset 120, atomicOffset 1
        //   Clump 0 geo 0 (10): offset 140, atomicOffset 0
        AssetJSP jsp0 = CreateSyntheticJsp("JSP_CLUMP_0", [10, 20]);
        AssetJSP jsp1 = CreateSyntheticJsp("JSP_CLUMP_1", [30, 40, 50]);

        var toNewerTris = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 4, meshVertIndex = 7 },
            new() { atomIndex = 3, meshVertIndex = 12 },
            new() { atomIndex = 2, meshVertIndex = 3 },
            new() { atomIndex = 1, meshVertIndex = 15 },
            new() { atomIndex = 0, meshVertIndex = 9 },
        };

        var (newerInfo, newerLookup) = CreateBfbbJspInfo([jsp0, jsp1], toNewerTris);
        JSPService.ConvertJSPINFOToNewerFormat(newerInfo, newerLookup, Platform.GameCube);

        int[] expectedRawIdx = [7, 62, 93, 135, 149];
        for (int i = 0; i < expectedRawIdx.Length; i++)
        {
            Assert.Equal((ushort)0x8000, newerInfo.Section1.triangles[i].atomIndex);
            Assert.Equal(expectedRawIdx[i], newerInfo.Section1.triangles[i].rawIdx);
        }

        // Convert to legacy: triangles in later clumps (earlier in array) map to their local geo index
        var toLegacyTris = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 0, meshVertIndex = 7 },   // Clump 1 geo 2 -> local 7
            new() { atomIndex = 0, meshVertIndex = 62 },  // Clump 1 geo 1 -> local 12
            new() { atomIndex = 0, meshVertIndex = 93 },  // Clump 1 geo 0 -> local 3
            new() { atomIndex = 0, meshVertIndex = 135 }, // Clump 0 geo 1 -> local 15
            new() { atomIndex = 0, meshVertIndex = 149 }, // Clump 0 geo 0 -> local 9
        };

        var (legacyInfo, legacyLookup) = CreateTssmJspInfo([jsp0, jsp1], toLegacyTris);
        JSPService.ConvertJSPINFOToLegacyFormat(legacyInfo, legacyLookup);

        (ushort expectedGeo, ushort expectedLocalVert)[] expectedLegacy =
        [
            (2, 7),
            (1, 12),
            (0, 3),
            (1, 15),
            (0, 9),
        ];

        for (int i = 0; i < expectedLegacy.Length; i++)
        {
            Assert.Equal(expectedLegacy[i].expectedGeo, legacyInfo.Section1.triangles[i].atomIndex);
            Assert.Equal(expectedLegacy[i].expectedLocalVert, legacyInfo.Section1.triangles[i].meshVertIndex);
        }
    }

    [Fact]
    public void ConvertBothDirections_EmptyGeometries_SkipsZeroSpansWithoutBreakingSearch()
    {
        // Reverse order:
        //   geo 3 (0):  offset 0,  atomicOffset 3
        //   geo 2 (15): offset 0,  atomicOffset 2 -> [0, 15)
        //   geo 1 (0):  offset 15, atomicOffset 1
        //   geo 0 (10): offset 15, atomicOffset 0 -> [15, 25)
        AssetJSP jsp = CreateSyntheticJsp("JSP_EMPTY_GEOS", [10, 0, 15, 0]);

        var toNewerTris = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 3, meshVertIndex = 2 },
            new() { atomIndex = 2, meshVertIndex = 4 },
            new() { atomIndex = 1, meshVertIndex = 1 },
            new() { atomIndex = 0, meshVertIndex = 6 },
        };

        var (newerInfo, newerLookup) = CreateBfbbJspInfo([jsp], toNewerTris);
        JSPService.ConvertJSPINFOToNewerFormat(newerInfo, newerLookup, Platform.GameCube);

        Assert.Equal(2, newerInfo.Section1.triangles[0].rawIdx);
        Assert.Equal(4, newerInfo.Section1.triangles[1].rawIdx);
        Assert.Equal(16, newerInfo.Section1.triangles[2].rawIdx);
        Assert.Equal(21, newerInfo.Section1.triangles[3].rawIdx);

        var toLegacyTris = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 0, meshVertIndex = 0 },  // geo 2, local 0 (geo 3 has 0 indices so cannot match)
            new() { atomIndex = 0, meshVertIndex = 14 }, // geo 2, local 14
            new() { atomIndex = 0, meshVertIndex = 15 }, // geo 0, local 0 (geo 1 has 0 indices so cannot match)
            new() { atomIndex = 0, meshVertIndex = 24 }, // geo 0, local 9
            new() { atomIndex = 0, meshVertIndex = 25 }, // out of range
        };

        var (legacyInfo, legacyLookup) = CreateTssmJspInfo([jsp], toLegacyTris);
        JSPService.ConvertJSPINFOToLegacyFormat(legacyInfo, legacyLookup);

        Assert.Equal((ushort)2, legacyInfo.Section1.triangles[0].atomIndex);
        Assert.Equal((ushort)0, legacyInfo.Section1.triangles[0].meshVertIndex);

        Assert.Equal((ushort)2, legacyInfo.Section1.triangles[1].atomIndex);
        Assert.Equal((ushort)14, legacyInfo.Section1.triangles[1].meshVertIndex);

        Assert.Equal((ushort)0, legacyInfo.Section1.triangles[2].atomIndex);
        Assert.Equal((ushort)0, legacyInfo.Section1.triangles[2].meshVertIndex);

        Assert.Equal((ushort)0, legacyInfo.Section1.triangles[3].atomIndex);
        Assert.Equal((ushort)9, legacyInfo.Section1.triangles[3].meshVertIndex);

        Assert.Equal((ushort)0, legacyInfo.Section1.triangles[4].atomIndex);
        Assert.Equal((ushort)25, legacyInfo.Section1.triangles[4].meshVertIndex);
    }

    [Fact]
    public void ConvertToLegacyFormat_AllZeroIndexGeometries_LeavesTrianglesUnmodifiedAndClearsFlags()
    {
        AssetJSP jsp = CreateSyntheticJsp("JSP_ALL_ZERO", [0, 0]);
        var triangles = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 5, meshVertIndex = 0 },
            new() { atomIndex = 0x8007, meshVertIndex = 12 },
        };

        var (info, lookup) = CreateTssmJspInfo([jsp], triangles);
        JSPService.ConvertJSPINFOToLegacyFormat(info, lookup);

        Assert.Equal((ushort)5, info.Section1.triangles[0].atomIndex);
        Assert.Equal((ushort)0, info.Section1.triangles[0].meshVertIndex);

        Assert.Equal((ushort)7, info.Section1.triangles[1].atomIndex);
        Assert.Equal((ushort)12, info.Section1.triangles[1].meshVertIndex);
    }

    [Fact]
    public void ConvertBothDirections_OutOfRangeAndPreFlaggedTriangles_PreserveExactSemantics()
    {
        AssetJSP jsp = CreateSyntheticJsp("JSP_EDGE", [10, 20]);

        var toNewerTris = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 0x8001, meshVertIndex = 5, rawIdx = 999 }, // pre-flagged: skipped
            new() { atomIndex = 2, meshVertIndex = 5, rawIdx = 777 },      // out of range (>= totalAtomics): skipped
            new() { atomIndex = 1, meshVertIndex = 4, rawIdx = 0 },        // valid: offset 0 + 4 = 4
        };

        var (newerInfo, newerLookup) = CreateBfbbJspInfo([jsp], toNewerTris);
        JSPService.ConvertJSPINFOToNewerFormat(newerInfo, newerLookup, Platform.GameCube);

        Assert.Equal((ushort)0x8001, newerInfo.Section1.triangles[0].atomIndex);
        Assert.Equal(999, newerInfo.Section1.triangles[0].rawIdx);

        Assert.Equal((ushort)2, newerInfo.Section1.triangles[1].atomIndex);
        Assert.Equal(777, newerInfo.Section1.triangles[1].rawIdx);

        Assert.Equal((ushort)0x8000, newerInfo.Section1.triangles[2].atomIndex);
        Assert.Equal(4, newerInfo.Section1.triangles[2].rawIdx);

        var toLegacyTris = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 0x8003, meshVertIndex = 5 }, // pre-flagged: keep meshVertIndex=5, clear 0x8000 -> atomIndex=3
            new() { atomIndex = 4, meshVertIndex = 30 },     // out of range (== total 30): keep atomIndex=4, meshVertIndex=30
            new() { atomIndex = 9, meshVertIndex = 500 },    // out of range (> total 30): keep atomIndex=9, meshVertIndex=500
            new() { atomIndex = 0, meshVertIndex = 25 },     // valid: geo 0 @ offset 20 -> local 5
        };

        var (legacyInfo, legacyLookup) = CreateTssmJspInfo([jsp], toLegacyTris);
        JSPService.ConvertJSPINFOToLegacyFormat(legacyInfo, legacyLookup);

        Assert.Equal((ushort)3, legacyInfo.Section1.triangles[0].atomIndex);
        Assert.Equal((ushort)5, legacyInfo.Section1.triangles[0].meshVertIndex);

        Assert.Equal((ushort)4, legacyInfo.Section1.triangles[1].atomIndex);
        Assert.Equal((ushort)30, legacyInfo.Section1.triangles[1].meshVertIndex);

        Assert.Equal((ushort)9, legacyInfo.Section1.triangles[2].atomIndex);
        Assert.Equal((ushort)500, legacyInfo.Section1.triangles[2].meshVertIndex);

        Assert.Equal((ushort)0, legacyInfo.Section1.triangles[3].atomIndex);
        Assert.Equal((ushort)5, legacyInfo.Section1.triangles[3].meshVertIndex);
    }

    [Fact]
    public void ConvertBothDirections_EmptyTriangleArray_Succeeds()
    {
        AssetJSP jsp = CreateSyntheticJsp("JSP_EMPTY_TRIS", [10, 20]);

        var (newerInfo, newerLookup) = CreateBfbbJspInfo([jsp], Array.Empty<xClumpCollBSPTriangle>());
        JSPService.ConvertJSPINFOToNewerFormat(newerInfo, newerLookup, Platform.GameCube);
        Assert.Equal(5, newerInfo.Section2.Version);
        Assert.Empty(newerInfo.Section1.triangles);

        var (legacyInfo, legacyLookup) = CreateTssmJspInfo([jsp], Array.Empty<xClumpCollBSPTriangle>());
        JSPService.ConvertJSPINFOToLegacyFormat(legacyInfo, legacyLookup);
        Assert.Equal(3, legacyInfo.Section2.Version);
        Assert.Empty(legacyInfo.Section1.triangles);
    }

    [Fact]
    public void ConvertToNewerFormat_AtomicCountMismatch_MatchesOriginalLoopBounds()
    {
        // Case 1: Fewer geometries (2) than atomics (4)
        // atomicOffset starts at 3: geo 1 -> atomic 3 @ offset 0; geo 0 -> atomic 2 @ offset 20.
        // Atomics 0 and 1 are never visited, so triangles with atomIndex 0 or 1 stay unmodified.
        AssetJSP fewerGeosJsp = CreateSyntheticJsp("JSP_FEWER_GEOS", [10, 20], atomicCountOverride: 4);
        var fewerTris = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 3, meshVertIndex = 2, rawIdx = -1 },
            new() { atomIndex = 2, meshVertIndex = 3, rawIdx = -1 },
            new() { atomIndex = 1, meshVertIndex = 4, rawIdx = -1 },
            new() { atomIndex = 0, meshVertIndex = 5, rawIdx = -1 },
        };

        var (fewerInfo, fewerLookup) = CreateBfbbJspInfo([fewerGeosJsp], fewerTris);
        JSPService.ConvertJSPINFOToNewerFormat(fewerInfo, fewerLookup, Platform.GameCube);

        Assert.Equal((ushort)0x8000, fewerInfo.Section1.triangles[0].atomIndex);
        Assert.Equal(2, fewerInfo.Section1.triangles[0].rawIdx);

        Assert.Equal((ushort)0x8000, fewerInfo.Section1.triangles[1].atomIndex);
        Assert.Equal(23, fewerInfo.Section1.triangles[1].rawIdx);

        Assert.Equal((ushort)1, fewerInfo.Section1.triangles[2].atomIndex);
        Assert.Equal(-1, fewerInfo.Section1.triangles[2].rawIdx);

        Assert.Equal((ushort)0, fewerInfo.Section1.triangles[3].atomIndex);
        Assert.Equal(-1, fewerInfo.Section1.triangles[3].rawIdx);

        // Case 2: More geometries (4) than atomics (2)
        // atomicOffset starts at 1: geo 3 -> atomic 1 @ offset 0; geo 2 -> atomic 0 @ offset 40;
        // geo 1 -> atomicOffset -1 (ignored); geo 0 -> atomicOffset -2 (ignored).
        AssetJSP moreGeosJsp = CreateSyntheticJsp("JSP_MORE_GEOS", [10, 20, 30, 40], atomicCountOverride: 2);
        var moreTris = new xClumpCollBSPTriangle[]
        {
            new() { atomIndex = 1, meshVertIndex = 5, rawIdx = -1 },
            new() { atomIndex = 0, meshVertIndex = 6, rawIdx = -1 },
            new() { atomIndex = 2, meshVertIndex = 7, rawIdx = -1 },
        };

        var (moreInfo, moreLookup) = CreateBfbbJspInfo([moreGeosJsp], moreTris);
        JSPService.ConvertJSPINFOToNewerFormat(moreInfo, moreLookup, Platform.GameCube);

        Assert.Equal((ushort)0x8000, moreInfo.Section1.triangles[0].atomIndex);
        Assert.Equal(5, moreInfo.Section1.triangles[0].rawIdx);

        Assert.Equal((ushort)0x8000, moreInfo.Section1.triangles[1].atomIndex);
        Assert.Equal(46, moreInfo.Section1.triangles[1].rawIdx);

        Assert.Equal((ushort)2, moreInfo.Section1.triangles[2].atomIndex);
        Assert.Equal(-1, moreInfo.Section1.triangles[2].rawIdx);
    }

    [Fact]
    public void ConvertBothDirections_MissingBinMeshPLG_ThrowsNullReferenceException()
    {
        AssetJSP brokenJsp = CreateSyntheticJsp("JSP_MISSING_BINMESH", [10, 20], missingBinMeshGeoIndex: 0);

        var (newerInfo, newerLookup) = CreateBfbbJspInfo(
            [brokenJsp],
            [new xClumpCollBSPTriangle { atomIndex = 0, meshVertIndex = 1 }]);

        var newerEx = Assert.Throws<NullReferenceException>(
            () => JSPService.ConvertJSPINFOToNewerFormat(newerInfo, newerLookup, Platform.GameCube));
        Assert.Equal("BinMesh PLG not present", newerEx.Message);

        var (legacyInfo, legacyLookup) = CreateTssmJspInfo(
            [brokenJsp],
            [new xClumpCollBSPTriangle { atomIndex = 0, meshVertIndex = 1 }]);

        var legacyEx = Assert.Throws<NullReferenceException>(
            () => JSPService.ConvertJSPINFOToLegacyFormat(legacyInfo, legacyLookup));
        Assert.Equal("BinMesh PLG not present", legacyEx.Message);
    }

    [Fact]
    public void BuildJSPInfoData_PreservesTreatStuffAsByteArray()
    {
        AssetJSP jsp = CreateSyntheticJsp("JSP_PRESERVE_FLAG", [3]);

        bool original = ReadFileMethods.treatStuffAsByteArray;
        try
        {
            ReadFileMethods.treatStuffAsByteArray = true;
            var result = JSPService.BuildJSPInfoData(
                GameVersion.BFBB,
                Platform.GameCube,
                [jsp.Data],
                TestContext.Current.CancellationToken);

            Assert.NotNull(result);
            Assert.True(ReadFileMethods.treatStuffAsByteArray);
        }
        finally
        {
            ReadFileMethods.treatStuffAsByteArray = original;
        }
    }
}
