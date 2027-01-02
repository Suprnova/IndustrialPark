namespace IndustrialPark.Models.CollisionTree;

/// <summary>
/// Performs vertex clip classification, polygon clip statistics, active vertex collection,
/// and in-place polygon partitioning for collision-tree construction.
/// </summary>
internal static class CollisionPolygonClipper
{
    internal const int ClipVertexLeft = 1;
    internal const int ClipVertexRight = 2;
    internal const int ClipPolygonLeft = 1;
    internal const int ClipPolygonRight = 2;

    internal static void SetClipCodes(Collis_Shared.BuildData data, int plane, float value)
    {
        int numVert = data.numSortVerts;
        int[] sortVertIndices = data.sortVertIndices;
        Collis_Shared.BuildVertex[] vertices = data.vertices;

        for (int iVert = 0; iVert < numVert; iVert++)
        {
            ref Collis_Shared.BuildVertex vert = ref vertices[sortVertIndices[iVert]];
            float test = Collis_Shared.GetCoord(vert.pos, plane) - value;

            int flags = 0;

            if (test <= 0)
                flags |= ClipVertexLeft;

            if (test >= 0)
                flags |= ClipVertexRight;

            vert.flags = flags;
        }
    }

    internal static void GetClipStats(Collis_Shared.BuildData data, int plane, float value, out Collis_Shared.ClipStats stats)
    {
        float overlapLeft = 0;
        float overlapRight = 0;
        int nLeft = 0;
        int nRight = 0;

        int pidx = data.polygonOffset;

        for (int numPolygons = data.numPolygons; --numPolygons >= 0; pidx++)
        {
            int clip = ClipVertexLeft | ClipVertexRight;
            float distLeft = 0;
            float distRight = 0;

            RenderWareFile.Triangle poly = data.polygons[pidx].poly;
            UpdateVertexClip(in data.vertices[poly.vertex2], plane, value, ref clip, ref distLeft, ref distRight);
            UpdateVertexClip(in data.vertices[poly.vertex1], plane, value, ref clip, ref distLeft, ref distRight);
            UpdateVertexClip(in data.vertices[poly.vertex3], plane, value, ref clip, ref distLeft, ref distRight);

            switch (clip & (ClipVertexLeft | ClipVertexRight))
            {
                case ClipVertexLeft:
                    data.polygons[pidx].flags = ClipPolygonLeft;
                    nLeft++;
                    break;
                case ClipVertexLeft | ClipVertexRight:
                case ClipVertexRight:
                    data.polygons[pidx].flags = ClipPolygonRight;
                    nRight++;
                    break;
                default:
                    if (distRight > distLeft)
                    {
                        nRight++;
                        data.polygons[pidx].flags = ClipPolygonRight;
                        if (distLeft > overlapRight)
                        {
                            overlapRight = distLeft;
                        }
                    }
                    else
                    {
                        nLeft++;
                        data.polygons[pidx].flags = ClipPolygonLeft;
                        if (distRight > overlapLeft)
                        {
                            overlapLeft = distRight;
                        }
                    }
                    break;
            }
        }

        stats = new Collis_Shared.ClipStats()
        {
            nLeft = nLeft,
            nRight = nRight,
            leftValue = value + overlapLeft,
            rightValue = value - overlapRight,
        };
    }

    internal static void UpdateVertexClip(
        in Collis_Shared.BuildVertex vertex,
        int plane,
        float value,
        ref int clip,
        ref float distLeft,
        ref float distRight)
    {
        float dist = Collis_Shared.GetCoord(vertex.pos, plane) - value;
        float mdist = -dist;

        clip &= vertex.flags;

        if (mdist > distLeft)
            distLeft = mdist;
        else if (dist > distRight)
            distRight = dist;
    }

    internal static void SetSortVertices(Collis_Shared.BuildData data, out long vertexVisits)
    {
        vertexVisits = 0;
        int currentStamp = data.visitStampCounter.value;
        if (currentStamp == int.MaxValue)
        {
            for (int iVert = 0; iVert < data.numVertices; iVert++)
                data.vertices[iVert].visitStamp = 0;
            vertexVisits += data.numVertices;
            currentStamp = 1;
        }
        else
        {
            currentStamp++;
        }
        data.visitStampCounter.value = currentStamp;

        int iSort = 0;
        int endPoly = data.polygonOffset + data.numPolygons;
        Collis_Shared.BuildVertex[] vertices = data.vertices;
        int[] sortVertIndices = data.sortVertIndices;
        Collis_Shared.BuildPoly[] polygons = data.polygons;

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

        vertexVisits += data.numPolygons * 3L;
        data.numSortVerts = iSort;
    }

    internal static void SortPolygons(Collis_Shared.BuildData data)
    {
        int pidx = data.polygonOffset;
        int leftCount = 0;

        for (int iPoly = 0; iPoly < data.numPolygons; iPoly++)
        {
            if (data.polygons[pidx + iPoly].flags == ClipPolygonLeft)
            {
                if (iPoly > leftCount)
                {
                    Collis_Shared.BuildPoly swap = data.polygons[pidx + leftCount];
                    data.polygons[pidx + leftCount] = data.polygons[pidx + iPoly];
                    data.polygons[pidx + iPoly] = swap;
                }

                leftCount++;
            }
        }
    }
}
