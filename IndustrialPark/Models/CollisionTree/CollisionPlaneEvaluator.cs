using SharpDX;
using System;
using System.Buffers;

namespace IndustrialPark.Models.CollisionTree;

/// <summary>
/// Evaluates candidate dividing planes, sweep statistics, and split scores for collision-tree construction.
/// </summary>
internal static class CollisionPlaneEvaluator
{
    private const int StackAllocCandidateLimit = 128;

    internal static bool FindDividingPlane(
        Collis_Shared.BuildData data,
        int maxClosestCheck,
        float rangeEps,
        ref int plane,
        ref float value)
    {
        int numSortVerts = data.numSortVerts;
        int numPolygons = data.numPolygons;
        int maxCandidates = maxClosestCheck;
        if (numSortVerts == 0 || numPolygons == 0 || maxCandidates <= 0)
            return false;

        float bestScore = float.MaxValue;
        int bestPlane = 0;
        float bestValue = 0;
        Vector3 vSize = data.bbox.Size;

        int maxExtentPlane = 0;
        for (int tryPlane = 0; tryPlane < 12; tryPlane += 4)
        {
            if (Collis_Shared.GetCoord(vSize, tryPlane) > Collis_Shared.GetCoord(vSize, maxExtentPlane))
                maxExtentPlane = tryPlane;
        }

        float maxExtent = Collis_Shared.GetCoord(vSize, maxExtentPlane);
        float minIqrThreshold = rangeEps * maxExtent;

        Collis_Shared.BuildVertex[] vertices = data.vertices;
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
                float extentScore = FuzzyExtentScore(Collis_Shared.GetCoord(vSize, tryPlane), maxExtent);

                for (int nI = 0; nI < numSortVerts; nI++)
                {
                    sortCoords[nI] = Collis_Shared.GetCoord(vertices[sortVertIndices[nI]].pos, tryPlane);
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
                        Collis_Shared.ClipStats stats = new Collis_Shared.ClipStats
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

    internal static void EvaluateCandidatesSweep(
        Collis_Shared.BuildData data,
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

        Collis_Shared.BuildVertex[] vertices = data.vertices;
        Collis_Shared.BuildPoly[] polygons = data.polygons;
        int endPoly = data.polygonOffset + data.numPolygons;

        for (int iPoly = data.polygonOffset; iPoly < endPoly; iPoly++)
        {
            RenderWareFile.Triangle poly = polygons[iPoly].poly;
            float c0 = Collis_Shared.GetCoord(vertices[poly.vertex2].pos, plane);
            float c1 = Collis_Shared.GetCoord(vertices[poly.vertex1].pos, plane);
            float c2 = Collis_Shared.GetCoord(vertices[poly.vertex3].pos, plane);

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

    internal static float DivisionScore(Collis_Shared.BuildData data, Collis_Shared.ClipStats stats, int plane)
    {
        float sectorExtent = Collis_Shared.GetCoord(data.bbox.Maximum, plane) - Collis_Shared.GetCoord(data.bbox.Minimum, plane);
        float leftExtent = stats.leftValue - Collis_Shared.GetCoord(data.bbox.Minimum, plane);
        float rightExtent = Collis_Shared.GetCoord(data.bbox.Maximum, plane) - stats.rightValue;

        return (leftExtent * AverageTreeDepth(stats.nLeft) + rightExtent * AverageTreeDepth(stats.nRight)) / sectorExtent;
    }

    internal static float AverageTreeDepth(int numLeaves)
    {
        if (numLeaves <= 0)
            throw new Exception();

        int depth = -1;
        int temp = numLeaves;
        while (temp != 0)
        {
            depth++;
            temp >>= 1;
        }

        return (depth + 2f) - (float)(1 << (depth + 1)) / numLeaves;
    }

    internal static float FuzzyExtentScore(float extent, float maxExtent)
    {
        float value = extent / maxExtent;
        return (value > 0.5f) ? 1f : 1f / (0.5f + value);
    }
}
