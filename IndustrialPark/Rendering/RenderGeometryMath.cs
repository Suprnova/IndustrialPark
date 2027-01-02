using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public static class RenderGeometryMath
{
    public static BoundingBox CreateBoundingBox(List<Vector3> vertexList, Matrix world, float multiplier = 1f)
    {
        if (vertexList == null || vertexList.Count == 0)
            return new BoundingBox();

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);

        for (int i = 0; i < vertexList.Count; i++)
        {
            var transformed = Vector3.TransformCoordinate(vertexList[i] * multiplier, world);
            min = Vector3.Min(min, transformed);
            max = Vector3.Max(max, transformed);
        }

        return new BoundingBox(min, max);
    }

    public static float? TriangleIntersection(Ray r, List<RenderWareFile.Triangle> triangles, List<Vector3> vertices, Matrix world)
    {
        if (triangles == null || vertices == null || triangles.Count == 0 || vertices.Count == 0)
            return null;

        if (!PickingMath.TryTransformRayToLocal(r, world, out Ray localRay))
            return null;

        float? smallestLocalDist = null;

        int vertexCount = vertices.Count;
        for (int i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            if (t.vertex1 >= vertexCount || t.vertex2 >= vertexCount || t.vertex3 >= vertexCount)
                continue;

            Vector3 v1 = vertices[t.vertex1];
            Vector3 v2 = vertices[t.vertex2];
            Vector3 v3 = vertices[t.vertex3];

            if (localRay.Intersects(ref v1, ref v2, ref v3, out float distance) && (smallestLocalDist == null || distance < smallestLocalDist))
                smallestLocalDist = distance;
        }

        if (smallestLocalDist == null)
            return null;

        // Convert local hit distance back to accurate world-space distance
        Vector3 localHit = localRay.Position + localRay.Direction * smallestLocalDist.Value;
        Vector3 worldHit = Vector3.TransformCoordinate(localHit, world);
        float worldDistance = Vector3.Distance(r.Position, worldHit);
        return float.IsFinite(worldDistance) ? worldDistance : null;
    }

    public static float? TriangleIntersection(Ray r, IReadOnlyList<PickingTriangle> triangles, IReadOnlyList<Vector3> vertices, Matrix world)
    {
        if (triangles == null || vertices == null || triangles.Count == 0 || vertices.Count == 0)
            return null;

        if (!PickingMath.TryTransformRayToLocal(r, world, out Ray localRay))
            return null;

        float? smallestLocalDist = null;

        int vertexCount = vertices.Count;
        for (int i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            if ((uint)t.Vertex1 >= (uint)vertexCount ||
                (uint)t.Vertex2 >= (uint)vertexCount ||
                (uint)t.Vertex3 >= (uint)vertexCount)
                continue;

            Vector3 v1 = vertices[t.Vertex1];
            Vector3 v2 = vertices[t.Vertex2];
            Vector3 v3 = vertices[t.Vertex3];

            if (localRay.Intersects(ref v1, ref v2, ref v3, out float distance) && (smallestLocalDist == null || distance < smallestLocalDist))
                smallestLocalDist = distance;
        }

        if (smallestLocalDist == null)
            return null;

        // Convert local hit distance back to accurate world-space distance
        Vector3 localHit = localRay.Position + localRay.Direction * smallestLocalDist.Value;
        Vector3 worldHit = Vector3.TransformCoordinate(localHit, world);
        float worldDistance = Vector3.Distance(r.Position, worldHit);
        return float.IsFinite(worldDistance) ? worldDistance : null;
    }
}
