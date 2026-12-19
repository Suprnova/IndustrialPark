using SharpDX;
using System;
using System.Buffers;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Models;

using Triangle = RenderWareFile.Triangle;

public enum CollTreeVersion
{
    NONE,
    COLLTREE_31,
    COLLTREE_36,
    COLLTREE_36_SORTTRIANGLES
}

public abstract class Collis_Shared
{
    protected const int CLIPVERTEXLEFT = 1;
    protected const int CLIPVERTEXRIGHT = 2;
    protected const int CLIPPOLYGONLEFT = 1;
    protected const int CLIPPOLYGONRIGHT = 2;

    protected readonly int rpCOLLTREE_MIN_POLYGONS_FOR_SPLIT;
    protected readonly int rpCOLLTREE_MAXDEPTH;
    protected readonly int MAXCLOSESTCHECK;
    protected readonly float RANGEEPS;

    private const int StackAllocCandidateLimit = 128;

    internal int SetSortVerticesCallCount { get; private set; }
    internal long SetSortVerticesVertexVisits { get; private set; }
    internal int SetClipCodesCallCount { get; private set; }

    protected sealed class VisitStampCounter
    {
        public int value;
    }

    protected class BuildSector
    {
        public int type;

        public BuildSector(int type)
        {
            this.type = type;
        }
    }

    protected class BuildPolySector : BuildSector
    {
        public ushort numPolygons;
        public ushort iFirstPolygon;

        public BuildPolySector(ushort numPolygons, ushort iFirstPolygon) : base(-1)
        {
            this.numPolygons = numPolygons;
            this.iFirstPolygon = iFirstPolygon;
        }
    }

    protected class BuildPlaneSector : BuildSector
    {
        public BuildSector leftSubTree;
        public BuildSector rightSubTree;
        public float leftValue;
        public float rightValue;

        public BuildPlaneSector(int type, float left, float right) : base(type)
        {
            leftValue = left;
            rightValue = right;
        }
    }

    protected class BuildData
    {
        public int numVertices;
        public BuildVertex[] vertices;
        public BuildPoly[] polygons;

        public int bspDepth;
        public BoundingBox bbox;
        public int numPolygons;
        public int polygonOffset;

        public int numSortVerts;
        public int[] sortVertIndices;
        public float[] sortCoords;
        public VisitStampCounter visitStampCounter = new VisitStampCounter();

        public BuildData() { }

        public BuildData(Vector3[] vertices, RenderWareFile.Triangle[] polygons)
        {
            numVertices = vertices.Length;
            this.vertices = new BuildVertex[numVertices];
            for (int i = 0; i < numVertices; i++)
            {
                this.vertices[i].pos = vertices[i];
            }
            this.polygons = new BuildPoly[polygons.Length];
            for (int i = 0; i < polygons.Length; i++)
            {
                this.polygons[i] = new BuildPoly() { poly = polygons[i], origIndex = i };
            }
            bspDepth = 0;
            bbox = BoundingBox.FromPoints(vertices);
            numPolygons = polygons.Length;
            polygonOffset = 0;
            sortVertIndices = new int[numVertices];
            sortCoords = new float[numVertices];
        }

        public BuildData Clone()
        {
            return (BuildData)MemberwiseClone();
        }
    }

    protected struct BuildVertex
    {
        public Vector3 pos;
        public int flags;
        public int visitStamp;
    }
    protected struct BuildPoly
    {
        public RenderWareFile.Triangle poly;
        public int flags;
        public int origIndex;
    }

    protected struct ClipStats
    {
        public int nLeft;
        public int nRight;
        public float leftValue;
        public float rightValue;
    }

    public Collis_Shared(int minPolygonsForSplit = 4, int maxDepth = 32, int maxClosestCheck = 50, float rangeEps = 0.0001f)
    {
        rpCOLLTREE_MIN_POLYGONS_FOR_SPLIT = minPolygonsForSplit;
        rpCOLLTREE_MAXDEPTH = maxDepth;
        MAXCLOSESTCHECK = maxClosestCheck;
        RANGEEPS = rangeEps;
    }

    protected bool FindDividingPlane(BuildData data, ref int plane, ref float value)
    {
        int numSortVerts = data.numSortVerts;
        int numPolygons = data.numPolygons;
        int maxCandidates = MAXCLOSESTCHECK;
        if (numSortVerts == 0 || numPolygons == 0 || maxCandidates <= 0)
            return false;

        float bestScore = float.MaxValue;
        int bestPlane = 0;
        float bestValue = 0;
        Vector3 vSize = data.bbox.Size;

        int maxExtentPlane = 0;
        for (int tryPlane = 0; tryPlane < 12; tryPlane += 4)
        {
            if (GETCOORD(vSize, tryPlane) > GETCOORD(vSize, maxExtentPlane))
                maxExtentPlane = tryPlane;
        }

        float maxExtent = GETCOORD(vSize, maxExtentPlane);
        float minIqrThreshold = RANGEEPS * maxExtent;

        BuildVertex[] vertices = data.vertices;
        int[] sortVertIndices = data.sortVertIndices;
        float[] sortCoords = data.sortCoords;

        float[] rentedCandidates = null;
        int[] rentedOrder = null;
        int[] rentedLeftCount = null;
        float[] rentedLeftMax = null;
        float[] rentedRightMin = null;

        Span<float> candidateBuf = maxCandidates <= StackAllocCandidateLimit
            ? stackalloc float[maxCandidates]
            : (rentedCandidates = ArrayPool<float>.Shared.Rent(maxCandidates)).AsSpan(0, maxCandidates);
        Span<int> orderBuf = maxCandidates <= StackAllocCandidateLimit
            ? stackalloc int[maxCandidates]
            : (rentedOrder = ArrayPool<int>.Shared.Rent(maxCandidates)).AsSpan(0, maxCandidates);
        Span<int> leftCountBuf = maxCandidates <= StackAllocCandidateLimit
            ? stackalloc int[maxCandidates]
            : (rentedLeftCount = ArrayPool<int>.Shared.Rent(maxCandidates)).AsSpan(0, maxCandidates);
        Span<float> leftMaxBuf = maxCandidates <= StackAllocCandidateLimit
            ? stackalloc float[maxCandidates]
            : (rentedLeftMax = ArrayPool<float>.Shared.Rent(maxCandidates)).AsSpan(0, maxCandidates);
        Span<float> rightMinBuf = maxCandidates <= StackAllocCandidateLimit
            ? stackalloc float[maxCandidates]
            : (rentedRightMin = ArrayPool<float>.Shared.Rent(maxCandidates)).AsSpan(0, maxCandidates);

        try
        {
            for (int tryPlane = 0; tryPlane < 12; tryPlane += 4)
            {
                float extentScore = FuzzyExtentScore(GETCOORD(vSize, tryPlane), maxExtent);

                for (int nI = 0; nI < numSortVerts; nI++)
                {
                    sortCoords[nI] = GETCOORD(vertices[sortVertIndices[nI]].pos, tryPlane);
                }

                Array.Sort(sortCoords, 0, numSortVerts);

                int mid = numSortVerts >> 1;
                float median = sortCoords[mid];
                int lowerQuartile = numSortVerts >> 2;
                int upperQuartile = mid + lowerQuartile;

                float interQuartileRange = sortCoords[upperQuartile] - sortCoords[lowerQuartile];

                int k = 0;
                if (interQuartileRange < minIqrThreshold)
                {
                    candidateBuf[0] = median;
                    orderBuf[0] = 0;
                    k = 1;
                }
                else
                {
                    float quantThresh = maxCandidates / interQuartileRange;
                    int lastquantValue = -1;

                    // Two-pointer outward merge from mid across [lowerQuartile, upperQuartile].
                    // Picking left on distLeft <= distRight guarantees equal values are contiguous.
                    int leftIdx = mid - 1;
                    int rightIdx = mid + 1;

                    // First check median (distance 0)
                    int quantValue = (int)(median * quantThresh);
                    if (quantValue != lastquantValue)
                    {
                        candidateBuf[k] = median;
                        orderBuf[k] = k;
                        k++;
                        lastquantValue = quantValue;
                    }

                    while (k < maxCandidates && (leftIdx >= lowerQuartile || rightIdx <= upperQuartile))
                    {
                        float tryValue;
                        if (rightIdx > upperQuartile)
                        {
                            tryValue = sortCoords[leftIdx--];
                        }
                        else if (leftIdx < lowerQuartile)
                        {
                            tryValue = sortCoords[rightIdx++];
                        }
                        else
                        {
                            float distLeft = median - sortCoords[leftIdx];
                            float distRight = sortCoords[rightIdx] - median;
                            if (distLeft <= distRight)
                                tryValue = sortCoords[leftIdx--];
                            else
                                tryValue = sortCoords[rightIdx++];
                        }

                        quantValue = (int)(tryValue * quantThresh);
                        if (quantValue != lastquantValue)
                        {
                            candidateBuf[k] = tryValue;
                            orderBuf[k] = k;
                            k++;
                            lastquantValue = quantValue;
                        }
                    }
                }

                if (k == 0)
                    continue;

                Span<float> sortedCandidates = candidateBuf.Slice(0, k);
                Span<int> sortedOrder = orderBuf.Slice(0, k);
                if (k > 1)
                    sortedCandidates.Sort(sortedOrder);

                Span<int> leftCount = leftCountBuf.Slice(0, k);
                Span<float> leftMax = leftMaxBuf.Slice(0, k);
                Span<float> rightMin = rightMinBuf.Slice(0, k);

                EvaluateCandidatesSweep(data, tryPlane, sortedCandidates, leftCount, leftMax, rightMin);

                float axisBestScore = float.MaxValue;
                int axisBestOrder = int.MaxValue;
                float axisBestValue = 0f;

                float runningMin = float.PositiveInfinity;
                for (int j = k - 1; j >= 0; j--)
                {
                    if (rightMin[j] < runningMin)
                        runningMin = rightMin[j];

                    int nLeft = leftCount[j];
                    int nRight = numPolygons - nLeft;
                    if (nLeft != 0 && nRight != 0)
                    {
                        float c = sortedCandidates[j];
                        float overlapLeft = leftMax[j] > c ? leftMax[j] - c : 0f;
                        float overlapRight = runningMin < c ? -(runningMin - c) : 0f;
                        ClipStats stats = new ClipStats
                        {
                            nLeft = nLeft,
                            nRight = nRight,
                            leftValue = c + overlapLeft,
                            rightValue = c - overlapRight,
                        };

                        float score = DivisionScore(data, stats, tryPlane) * extentScore;
                        if (score < axisBestScore || (score == axisBestScore && sortedOrder[j] < axisBestOrder))
                        {
                            axisBestScore = score;
                            axisBestOrder = sortedOrder[j];
                            axisBestValue = c;
                        }
                    }
                }

                if (axisBestScore < bestScore)
                {
                    bestScore = axisBestScore;
                    bestPlane = tryPlane;
                    bestValue = axisBestValue;
                }
            }
        }
        finally
        {
            if (rentedCandidates != null) ArrayPool<float>.Shared.Return(rentedCandidates);
            if (rentedOrder != null) ArrayPool<int>.Shared.Return(rentedOrder);
            if (rentedLeftCount != null) ArrayPool<int>.Shared.Return(rentedLeftCount);
            if (rentedLeftMax != null) ArrayPool<float>.Shared.Return(rentedLeftMax);
            if (rentedRightMin != null) ArrayPool<float>.Shared.Return(rentedRightMin);
        }

        if (bestScore < float.MaxValue)
        {
            plane = bestPlane;
            value = bestValue;
            return true;
        }
        return false;
    }

    protected static void EvaluateCandidatesSweep(
        BuildData data,
        int plane,
        ReadOnlySpan<float> sortedCandidates,
        Span<int> leftCount,
        Span<float> leftMax,
        Span<float> rightMin)
    {
        int k = sortedCandidates.Length;
        leftCount.Clear();
        leftMax.Fill(float.NegativeInfinity);
        rightMin.Fill(float.PositiveInfinity);

        BuildVertex[] vertices = data.vertices;
        BuildPoly[] polygons = data.polygons;
        int endPoly = data.polygonOffset + data.numPolygons;

        for (int iPoly = data.polygonOffset; iPoly < endPoly; iPoly++)
        {
            RenderWareFile.Triangle poly = polygons[iPoly].poly;
            float c0 = GETCOORD(vertices[poly.vertex2].pos, plane);
            float c1 = GETCOORD(vertices[poly.vertex1].pos, plane);
            float c2 = GETCOORD(vertices[poly.vertex3].pos, plane);

            float pMin = c0;
            float pMax = c0;
            if (c1 < pMin) pMin = c1;
            else if (c1 > pMax) pMax = c1;
            if (c2 < pMin) pMin = c2;
            else if (c2 > pMax) pMax = c2;

            int lo = 0;
            int hi = k;
            if (pMin == pMax)
            {
                // Coplanar triangle (CLIPVERTEXLEFT | CLIPVERTEXRIGHT) classifies as CLIPPOLYGONRIGHT;
                // it goes left only when candidate > pMin.
                while (lo < hi)
                {
                    int midIdx = (lo + hi) >> 1;
                    if (sortedCandidates[midIdx] > pMin)
                        hi = midIdx;
                    else
                        lo = midIdx + 1;
                }
            }
            else
            {
                while (lo < hi)
                {
                    int midIdx = (lo + hi) >> 1;
                    float c = sortedCandidates[midIdx];
                    float distLeft = -(pMin - c);
                    float distRight = pMax - c;
                    if (!(distRight > distLeft))
                        hi = midIdx;
                    else
                        lo = midIdx + 1;
                }
            }

            int splitIdx = lo;
            if (splitIdx < k)
            {
                leftCount[splitIdx]++;
                if (pMax > leftMax[splitIdx])
                    leftMax[splitIdx] = pMax;
            }
            if (splitIdx > 0)
            {
                int rightBucket = splitIdx - 1;
                if (pMin < rightMin[rightBucket])
                    rightMin[rightBucket] = pMin;
            }
        }

        // Prefix sweep for leftCount (nLeft) and leftMax (running max pMax of left triangles)
        int runningLeftCount = 0;
        float runningMax = float.NegativeInfinity;
        for (int j = 0; j < k; j++)
        {
            runningLeftCount += leftCount[j];
            leftCount[j] = runningLeftCount;
            if (leftMax[j] > runningMax)
                runningMax = leftMax[j];
            leftMax[j] = runningMax;
        }
    }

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
            BuildData subdata;

            data.bspDepth++;

            SetClipCodes(data, plane, value);
            GetClipStats(data, plane, value, out ClipStats stats);
            SortPolygons(data);

            BuildPlaneSector planeSector = new BuildPlaneSector(plane, stats.leftValue, stats.rightValue);

            subdata = data.Clone();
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
    }

    protected void SetClipCodes(BuildData data, int plane, float value)
    {
        SetClipCodesCallCount++;

        int numVert = data.numSortVerts;
        int[] sortVertIndices = data.sortVertIndices;
        BuildVertex[] vertices = data.vertices;

        for (int iVert = 0; iVert < numVert; iVert++)
        {
            ref BuildVertex vert = ref vertices[sortVertIndices[iVert]];
            float test = GETCOORD(vert.pos, plane) - value;

            int flags = 0;

            if (test <= 0)
                flags |= CLIPVERTEXLEFT;

            if (test >= 0)
                flags |= CLIPVERTEXRIGHT;

            vert.flags = flags;
        }
    }

    protected void GetClipStats(BuildData data, int plane, float value, out ClipStats stats)
    {
        float overlapLeft = 0;
        float overlapRight = 0;
        int nLeft = 0;
        int nRight = 0;

        int pidx = data.polygonOffset;

        for (int numPolygons = data.numPolygons; --numPolygons >= 0; pidx++)
        {
            int clip = CLIPVERTEXLEFT | CLIPVERTEXRIGHT;
            float distLeft = 0;
            float distRight = 0;

            RenderWareFile.Triangle poly = data.polygons[pidx].poly;
            UpdateVertexClip(in data.vertices[poly.vertex2], plane, value, ref clip, ref distLeft, ref distRight);
            UpdateVertexClip(in data.vertices[poly.vertex1], plane, value, ref clip, ref distLeft, ref distRight);
            UpdateVertexClip(in data.vertices[poly.vertex3], plane, value, ref clip, ref distLeft, ref distRight);

            switch (clip & (CLIPVERTEXLEFT | CLIPVERTEXRIGHT))
            {
                case CLIPVERTEXLEFT:
                    data.polygons[pidx].flags = CLIPPOLYGONLEFT;
                    nLeft++;
                    break;
                case CLIPVERTEXLEFT | CLIPVERTEXRIGHT:
                case CLIPVERTEXRIGHT:
                    data.polygons[pidx].flags = CLIPPOLYGONRIGHT;
                    nRight++;
                    break;
                default:
                    if (distRight > distLeft)
                    {
                        nRight++;
                        data.polygons[pidx].flags = CLIPPOLYGONRIGHT;
                        if (distLeft > overlapRight)
                        {
                            overlapRight = distLeft;
                        }
                    }
                    else
                    {
                        nLeft++;
                        data.polygons[pidx].flags = CLIPPOLYGONLEFT;
                        if (distRight > overlapLeft)
                        {
                            overlapLeft = distRight;
                        }
                    }
                    break;
            }
        }

        stats = new ClipStats()
        {
            nLeft = nLeft,
            nRight = nRight,
            leftValue = value + overlapLeft,
            rightValue = value - overlapRight,
        };
    }

    private static void UpdateVertexClip(in BuildVertex vertex, int plane, float value, ref int clip, ref float distLeft, ref float distRight)
    {
        float dist = GETCOORD(vertex.pos, plane) - value;
        float mdist = -dist;

        clip &= vertex.flags;

        if (mdist > distLeft)
            distLeft = mdist;
        else if (dist > distRight)
            distRight = dist;
    }

    private float DivisionScore(BuildData data, ClipStats stats, int plane)
    {
        float sectorExtent = GETCOORD(data.bbox.Maximum, plane) - GETCOORD(data.bbox.Minimum, plane);
        float leftExtent = stats.leftValue - GETCOORD(data.bbox.Minimum, plane);
        float rightExtent = GETCOORD(data.bbox.Maximum, plane) - stats.rightValue;

        return (leftExtent * AverageTreeDepth(stats.nLeft) + rightExtent * AverageTreeDepth(stats.nRight)) / sectorExtent;
    }

    private float AverageTreeDepth(int numLeaves)
    {
        Assert(numLeaves > 0);

        int depth = -1;
        int temp = numLeaves;
        while (temp != 0)
        {
            depth++;
            temp >>= 1;
        }

        return (depth + 2f) - (float)(1 << (depth + 1)) / numLeaves;
    }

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

        int currentStamp = data.visitStampCounter.value;
        if (currentStamp == int.MaxValue)
        {
            for (int iVert = 0; iVert < data.numVertices; iVert++)
                data.vertices[iVert].visitStamp = 0;
            SetSortVerticesVertexVisits += data.numVertices;
            currentStamp = 1;
        }
        else
        {
            currentStamp++;
        }
        data.visitStampCounter.value = currentStamp;

        int iSort = 0;
        int endPoly = data.polygonOffset + data.numPolygons;
        BuildVertex[] vertices = data.vertices;
        int[] sortVertIndices = data.sortVertIndices;
        BuildPoly[] polygons = data.polygons;

        for (int iPoly = data.polygonOffset; iPoly < endPoly; iPoly++)
        {
            RenderWareFile.Triangle poly = polygons[iPoly].poly;

            int idx2 = poly.vertex2;
            if (vertices[idx2].visitStamp != currentStamp)
            {
                vertices[idx2].visitStamp = currentStamp;
                sortVertIndices[iSort++] = idx2;
            }

            int idx1 = poly.vertex1;
            if (vertices[idx1].visitStamp != currentStamp)
            {
                vertices[idx1].visitStamp = currentStamp;
                sortVertIndices[iSort++] = idx1;
            }

            int idx3 = poly.vertex3;
            if (vertices[idx3].visitStamp != currentStamp)
            {
                vertices[idx3].visitStamp = currentStamp;
                sortVertIndices[iSort++] = idx3;
            }
        }

        SetSortVerticesVertexVisits += data.numPolygons * 3L;
        data.numSortVerts = iSort;
    }

    private float FuzzyExtentScore(float extent, float maxExtent)
    {
        float value = extent / maxExtent;
        return (value > 0.5f) ? 1f : 1f / (0.5f + value);
    }

    protected void SortPolygons(BuildData data)
    {
        int pidx = data.polygonOffset;
        int leftCount = 0;

        for (int iPoly = 0; iPoly < data.numPolygons; iPoly++)
        {
            if (data.polygons[pidx + iPoly].flags == CLIPPOLYGONLEFT)
            {
                if (iPoly > leftCount)
                {
                    BuildPoly swap = data.polygons[pidx + leftCount];
                    data.polygons[pidx + leftCount] = data.polygons[pidx + iPoly];
                    data.polygons[pidx + iPoly] = swap;
                }

                leftCount++;
            }
        }
    }
    protected static ushort ToUInt16Checked(int value, string name)
    {
        if ((uint)value > ushort.MaxValue)
            throw new OverflowException($"{name} ({value}) must be between 0 and {ushort.MaxValue}.");
        return (ushort)value;
    }

    protected void Assert(bool condition)
    {
        if (!condition)
            throw new Exception();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float GETCOORD(Vector3 v, int size)
    {
        return size switch
        {
            0 => v.X,
            4 => v.Y,
            8 => v.Z,
            _ => v[size / 4],
        };
    }

    protected void SETCOORD(ref Vector3 v, int size, float value)
    {
        v[size / 4] = value;
    }

}
