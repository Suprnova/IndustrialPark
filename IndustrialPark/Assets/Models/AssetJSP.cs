using HipHopFile;
using RenderWareFile;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark.Assets;

public class AssetJSP : AssetRenderWareModel
{
    public AssetJSP(string assetName, AssetType assetType, byte[] data) : base(assetName, assetType, data) { }

    public AssetJSP(Section_AHDR AHDR) : base(AHDR) { }

    public static float? RaycastAtomics(
        Ray ray,
        ref BoundingBox wholeBounds,
        IReadOnlyList<Vector3> vertices,
        IReadOnlyList<PickingTriangle> triangles,
        IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds)
    {
        if (vertices == null || triangles == null || vertices.Count == 0 || triangles.Count == 0)
            return null;

        if (!ray.Intersects(ref wholeBounds))
            return null;

        float? smallestDistance = null;
        int vertexCount = vertices.Count;

        if (atomicBounds == null || atomicBounds.Count == 0)
        {
            for (int i = 0; i < triangles.Count; i++)
            {
                PickingTriangle t = triangles[i];
                if ((uint)t.Vertex1 >= (uint)vertexCount ||
                    (uint)t.Vertex2 >= (uint)vertexCount ||
                    (uint)t.Vertex3 >= (uint)vertexCount)
                    continue;

                Vector3 v1 = vertices[t.Vertex1];
                Vector3 v2 = vertices[t.Vertex2];
                Vector3 v3 = vertices[t.Vertex3];

                if (ray.Intersects(ref v1, ref v2, ref v3, out float distance))
                    if (!smallestDistance.HasValue || distance < smallestDistance.Value)
                        smallestDistance = distance;
            }

            return smallestDistance;
        }

        for (int a = 0; a < atomicBounds.Count; a++)
        {
            var bounds = atomicBounds[a];
            if (!bounds.HasGeometry || bounds.TriangleCount <= 0)
                continue;

            BoundingBox atomicBox = bounds.BoundingBox;
            if (!ray.Intersects(ref atomicBox, out float boxDistance))
                continue;

            if (smallestDistance.HasValue && boxDistance > smallestDistance.Value)
                continue;

            long rawStart = bounds.TriangleStart;
            long rawEnd = rawStart + bounds.TriangleCount;
            if (rawEnd <= 0 || rawStart >= triangles.Count)
                continue;

            int start = rawStart < 0 ? 0 : (int)rawStart;
            int end = rawEnd > triangles.Count ? triangles.Count : (int)rawEnd;

            for (int i = start; i < end; i++)
            {
                PickingTriangle t = triangles[i];
                if ((uint)t.Vertex1 >= (uint)vertexCount ||
                    (uint)t.Vertex2 >= (uint)vertexCount ||
                    (uint)t.Vertex3 >= (uint)vertexCount)
                    continue;

                Vector3 v1 = vertices[t.Vertex1];
                Vector3 v2 = vertices[t.Vertex2];
                Vector3 v3 = vertices[t.Vertex3];

                if (ray.Intersects(ref v1, ref v2, ref v3, out float distance))
                    if (!smallestDistance.HasValue || distance < smallestDistance.Value)
                        smallestDistance = distance;
            }
        }

        return smallestDistance;
    }
}
