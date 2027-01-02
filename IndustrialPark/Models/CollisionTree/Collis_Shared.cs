using SharpDX;
using System;

namespace IndustrialPark.Models.CollisionTree;

public abstract partial class Collis_Shared
{
    protected const int CLIPVERTEXLEFT = CollisionPolygonClipper.ClipVertexLeft;
    protected const int CLIPVERTEXRIGHT = CollisionPolygonClipper.ClipVertexRight;
    protected const int CLIPPOLYGONLEFT = CollisionPolygonClipper.ClipPolygonLeft;
    protected const int CLIPPOLYGONRIGHT = CollisionPolygonClipper.ClipPolygonRight;

    protected readonly int rpCOLLTREE_MIN_POLYGONS_FOR_SPLIT;
    protected readonly int rpCOLLTREE_MAXDEPTH;
    protected readonly int MAXCLOSESTCHECK;
    protected readonly float RANGEEPS;

    internal int SetSortVerticesCallCount { get; private set; }
    internal long SetSortVerticesVertexVisits { get; private set; }
    internal int SetClipCodesCallCount { get; private set; }

    public Collis_Shared(int minPolygonsForSplit = 4, int maxDepth = 32, int maxClosestCheck = 50, float rangeEps = 0.0001f)
    {
        rpCOLLTREE_MIN_POLYGONS_FOR_SPLIT = minPolygonsForSplit;
        rpCOLLTREE_MAXDEPTH = maxDepth;
        MAXCLOSESTCHECK = maxClosestCheck;
        RANGEEPS = rangeEps;
    }

    protected bool FindDividingPlane(BuildData data, ref int plane, ref float value) =>
        CollisionPlaneEvaluator.FindDividingPlane(data, MAXCLOSESTCHECK, RANGEEPS, ref plane, ref value);

    protected static void EvaluateCandidatesSweep(
        BuildData data,
        int plane,
        ReadOnlySpan<float> sortedCandidates,
        Span<int> leftCount,
        Span<float> leftMax,
        Span<float> rightMin) =>
        CollisionPlaneEvaluator.EvaluateCandidatesSweep(data, plane, sortedCandidates, leftCount, leftMax, rightMin);

    protected virtual BuildSector BuildTreeGenerate(BuildData data)
    {
        if (data.bspDepth >= rpCOLLTREE_MAXDEPTH || data.numPolygons < rpCOLLTREE_MIN_POLYGONS_FOR_SPLIT)
        {
            return new BuildPolySector(
                ToUInt16Checked(data.numPolygons, nameof(data.numPolygons)),
                ToUInt16Checked(data.polygonOffset, nameof(data.polygonOffset)));
        }

        int plane = 0;
        float value = 0;

        SetSortVertices(data);

        if (!FindDividingPlane(data, ref plane, ref value))
        {
            return new BuildPolySector(
                ToUInt16Checked(data.numPolygons, nameof(data.numPolygons)),
                ToUInt16Checked(data.polygonOffset, nameof(data.polygonOffset)));
        }
        else
        {
            int savedDepth = data.bspDepth;
            BoundingBox savedBbox = data.bbox;
            int savedNumPolygons = data.numPolygons;
            int savedPolygonOffset = data.polygonOffset;

            SetClipCodes(data, plane, value);
            GetClipStats(data, plane, value, out ClipStats stats);
            SortPolygons(data);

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

    protected void SetClipCodes(BuildData data, int plane, float value)
    {
        SetClipCodesCallCount++;
        CollisionPolygonClipper.SetClipCodes(data, plane, value);
    }

    protected void GetClipStats(BuildData data, int plane, float value, out ClipStats stats) =>
        CollisionPolygonClipper.GetClipStats(data, plane, value, out stats);

    protected int BuildTreeCountLeafNodes(BuildSector tree)
    {
        if (tree.type < 0)
            return 1;

        BuildPlaneSector sector = (BuildPlaneSector)tree;
        return BuildTreeCountLeafNodes(sector.leftSubTree) + BuildTreeCountLeafNodes(sector.rightSubTree);
    }

    protected void SetSortVertices(BuildData data)
    {
        SetSortVerticesCallCount++;
        CollisionPolygonClipper.SetSortVertices(data, out long vertexVisits);
        SetSortVerticesVertexVisits += vertexVisits;
    }

    protected void SortPolygons(BuildData data) =>
        CollisionPolygonClipper.SortPolygons(data);

    protected static ushort ToUInt16Checked(int value, string name)
    {
        if ((uint)value > ushort.MaxValue)
            throw new OverflowException($"{name} ({value}) must be between 0 and {ushort.MaxValue}.");
        return (ushort)value;
    }

    protected void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(message)
                ? "Collision tree internal invariant failed."
                : message);
    }

    protected void SETCOORD(ref Vector3 v, int size, float value) =>
        SetCoord(ref v, size, value);
}
