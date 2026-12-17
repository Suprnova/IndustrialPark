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
        IReadOnlyList<Triangle> triangles,
        IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds)
    {
        if (vertices == null || triangles == null || triangles.Count == 0)
            return null;

        if (!ray.Intersects(ref wholeBounds))
            return null;

        float? smallestDistance = null;

        if (atomicBounds == null || atomicBounds.Count == 0)
        {
            for (int i = 0; i < triangles.Count; i++)
            {
                Triangle t = triangles[i];
                Vector3 v1 = vertices[t.vertex1];
                Vector3 v2 = vertices[t.vertex2];
                Vector3 v3 = vertices[t.vertex3];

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

            int end = bounds.TriangleStart + bounds.TriangleCount;
            if (end > triangles.Count)
                end = triangles.Count;

            for (int i = bounds.TriangleStart; i < end; i++)
            {
                Triangle t = triangles[i];
                Vector3 v1 = vertices[t.vertex1];
                Vector3 v2 = vertices[t.vertex2];
                Vector3 v3 = vertices[t.vertex3];

                if (ray.Intersects(ref v1, ref v2, ref v3, out float distance))
                    if (!smallestDistance.HasValue || distance < smallestDistance.Value)
                        smallestDistance = distance;
            }
        }

        return smallestDistance;
    }
}
