using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;

namespace IndustrialPark.Models.CollisionTree;

public sealed class Collis_36 : Collis_Shared
{
    private const int rpCOLLSECTOR_CONTENTS_MAXCOUNT = 0xef;
    private const int rpCOLLSECTOR_CONTENTS_SPLIT = 0xff;
    private const int rpCOLLSECTOR_TYPE_NEG = 0x1;

    public Collis_36() : base() { }

    public CollisionPLG_011D RpCollisionGeometryBuildData(Geometry_000F geometry, bool sortTriangles = false)
    {
        CollisionMeshValidator.ValidateGeometry(geometry, out var sourceVertices, out var sourceTriangles);
        return BuildCollisionPLG(sourceVertices, sourceTriangles, sortTriangles);
    }

    public CollisionPLG_011D RpCollisionAtomicBuildData(AtomicSector_0009 atomic, bool sortTriangles = false)
    {
        CollisionMeshValidator.ValidateAtomicSector(atomic, out var sourceVertices, out var sourceTriangles);
        return BuildCollisionPLG(sourceVertices, sourceTriangles, sortTriangles);
    }

    private CollisionPLG_011D BuildCollisionPLG(Vertex3[] sourceVertices, RenderWareFile.Triangle[] sourceTriangles, bool sortTriangles)
    {
        ToUInt16Checked(sourceVertices.Length, "vertexCount");
        ToUInt16Checked(sourceTriangles.Length, "triangleCount");

        BuildData buildData = new BuildData(sourceVertices, sourceTriangles);
        BuildSector rootSector = BuildTreeGenerate(buildData);
        ColTreeStruct_0001 colTreeStruct = CreateColTreeStructFromBuildTree(buildData, rootSector, sortTriangles);

        if (sortTriangles)
        {
            for (int i = 0; i < buildData.numPolygons; i++)
                sourceTriangles[i] = buildData.polygons[i].poly;
        }

        return new CollisionPLG_011D()
        {
            version = 0x37002,
            colTree = new ColTree_002C()
            {
                colTreeStruct = colTreeStruct
            }
        };
    }

    private ColTreeStruct_0001 CreateColTreeStructFromBuildTree(BuildData buildData, BuildSector rootSector, bool sortTriangles)
    {
        int numSplits = BuildTreeCountLeafNodes(rootSector) - 1;
        bool useMap = !sortTriangles;

        ushort numEntries = ToUInt16Checked(buildData.numPolygons, nameof(buildData.numPolygons));
        ushort splitCount = ToUInt16Checked(numSplits, nameof(numSplits));
        Assert(buildData.numPolygons > 0, "Collision tree build requires at least one polygon.");

        Split[] splitArray = splitCount == 0 ? Array.Empty<Split>() : new Split[splitCount];
        for (int i = 0; i < splitCount; i++)
            splitArray[i] = new Split();

        ushort[] triangleArray = null;
        if (useMap)
        {
            triangleArray = new ushort[buildData.numPolygons];
            for (int iTri = 0; iTri < buildData.numPolygons; iTri++)
                triangleArray[iTri] = ToUInt16Checked(buildData.polygons[iTri].origIndex, "triangleMapIndex");
        }

        if (rootSector.type >= 0)
        {
            int iSplit = 0;
            int totalNumpolys = 0;
            ProcessSector(rootSector, splitArray, null, ref iSplit, ref totalNumpolys);

            Assert(iSplit == splitCount, $"Split count mismatch: expected {splitCount}, got {iSplit}.");
            Assert(totalNumpolys == buildData.numPolygons, $"Total polygon count mismatch: expected {buildData.numPolygons}, got {totalNumpolys}.");
        }

        return new ColTreeStruct_0001()
        {
            useMap = useMap ? 1 : 0,
            boxMaximum = new Vertex3(buildData.bbox.Maximum.X, buildData.bbox.Maximum.Y, buildData.bbox.Maximum.Z),
            boxMinimum = new Vertex3(buildData.bbox.Minimum.X, buildData.bbox.Minimum.Y, buildData.bbox.Minimum.Z),
            numTriangles = numEntries,
            numSplits = splitCount,
            splitArray = splitArray,
            triangleArray = triangleArray
        };
    }

    private void ProcessSector(BuildSector sector, Split[] splitArray, Sector reff, ref int iSplit, ref int totalNumpolys)
    {
        Split split = splitArray[iSplit];
        BuildPlaneSector planeSector = (BuildPlaneSector)sector;

        Assert(sector.type >= 0, $"Expected a branch sector (type >= 0), got {sector.type}.");

        if (reff != null)
            reff.referenceIndex = ToUInt16Checked(iSplit, nameof(iSplit));
        iSplit++;

        Sector positiveSector = split.positiveSector;
        Sector negativeSector = split.negativeSector;

        positiveSector.type = (SectorAxis)(byte)planeSector.type;
        negativeSector.type = (SectorAxis)(byte)(planeSector.type | rpCOLLSECTOR_TYPE_NEG);
        negativeSector.splitPosition = planeSector.leftValue;
        positiveSector.splitPosition = planeSector.rightValue;

        if (planeSector.rightSubTree.type < 0)
        {
            BuildPolySector polySector = (BuildPolySector)planeSector.rightSubTree;
            Assert(polySector.numPolygons <= rpCOLLSECTOR_CONTENTS_MAXCOUNT,
                $"Right leaf polygon count ({polySector.numPolygons}) exceeds maximum ({rpCOLLSECTOR_CONTENTS_MAXCOUNT}).");
            positiveSector.triangleAmount = (byte)polySector.numPolygons;
            positiveSector.referenceIndex = polySector.iFirstPolygon;
            totalNumpolys += positiveSector.triangleAmount;
        }
        else
        {
            positiveSector.triangleAmount = rpCOLLSECTOR_CONTENTS_SPLIT;
            ProcessSector(planeSector.rightSubTree, splitArray, positiveSector, ref iSplit, ref totalNumpolys);
        }

        if (planeSector.leftSubTree.type < 0)
        {
            BuildPolySector polySector = (BuildPolySector)planeSector.leftSubTree;
            Assert(polySector.numPolygons <= rpCOLLSECTOR_CONTENTS_MAXCOUNT,
                $"Left leaf polygon count ({polySector.numPolygons}) exceeds maximum ({rpCOLLSECTOR_CONTENTS_MAXCOUNT}).");
            negativeSector.triangleAmount = (byte)polySector.numPolygons;
            negativeSector.referenceIndex = polySector.iFirstPolygon;
            totalNumpolys += negativeSector.triangleAmount;
        }
        else
        {
            negativeSector.triangleAmount = rpCOLLSECTOR_CONTENTS_SPLIT;
            ProcessSector(planeSector.leftSubTree, splitArray, negativeSector, ref iSplit, ref totalNumpolys);
        }
    }

    protected override BuildSector BuildTreeGenerate(BuildData data)
    {
        int plane = 0;
        float value = 0;
        ClipStats stats;

        if (data.numPolygons < rpCOLLTREE_MIN_POLYGONS_FOR_SPLIT)
        {
            return new BuildPolySector(
                ToUInt16Checked(data.numPolygons, nameof(data.numPolygons)),
                ToUInt16Checked(data.polygonOffset, nameof(data.polygonOffset)));
        }
        else if (data.bspDepth < rpCOLLTREE_MAXDEPTH)
        {
            SetSortVertices(data);

            if (FindDividingPlane(data, ref plane, ref value))
            {
                SetClipCodes(data, plane, value);
                GetClipStats(data, plane, value, out stats);
                SortPolygons(data);
            }
            else
            {
                if (data.numPolygons <= rpCOLLSECTOR_CONTENTS_MAXCOUNT)
                {
                    return new BuildPolySector(
                        ToUInt16Checked(data.numPolygons, nameof(data.numPolygons)),
                        ToUInt16Checked(data.polygonOffset, nameof(data.polygonOffset)));
                }
                else
                {
                    plane = 0;
                    stats = new ClipStats()
                    {
                        leftValue = data.bbox.Maximum.X,
                        rightValue = data.bbox.Minimum.X,
                        nLeft = data.numPolygons >> 1,
                        nRight = data.numPolygons - (data.numPolygons >> 1),
                    };
                }
            }
        }
        else
        {
            if (data.numPolygons <= rpCOLLSECTOR_CONTENTS_MAXCOUNT)
            {
                return new BuildPolySector(
                    ToUInt16Checked(data.numPolygons, nameof(data.numPolygons)),
                    ToUInt16Checked(data.polygonOffset, nameof(data.polygonOffset)));
            }
            else
            {
                throw new InvalidOperationException("Max tree depth reached with too many triangles remaining for a leaf node.");
            }
        }

        int savedDepth = data.bspDepth;
        BoundingBox savedBbox = data.bbox;
        int savedNumPolygons = data.numPolygons;
        int savedPolygonOffset = data.polygonOffset;

        BuildPlaneSector planeSector = new BuildPlaneSector(plane, stats.leftValue, stats.rightValue);

        data.bspDepth = savedDepth + 1;
        try
        {
            data.numPolygons = stats.nLeft;
            SETCOORD(ref data.bbox.Maximum, plane, stats.leftValue);
            planeSector.leftSubTree = BuildTreeGenerate(data);

            data.bbox = savedBbox;
            data.numPolygons = stats.nRight;
            data.polygonOffset = savedPolygonOffset + stats.nLeft;
            SETCOORD(ref data.bbox.Minimum, plane, stats.rightValue);
            planeSector.rightSubTree = BuildTreeGenerate(data);
        }
        finally
        {
            data.bspDepth = savedDepth;
            data.bbox = savedBbox;
            data.numPolygons = savedNumPolygons;
            data.polygonOffset = savedPolygonOffset;
        }

        return planeSector;
    }

}
