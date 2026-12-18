using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public static class PickingMath
{
    private const float SingularEpsilon = 1e-24f;

    public static float GetMaxPickDistance(bool isDrawingUI, float farPlane) =>
        isDrawingUI ? 2f * farPlane + 1f : farPlane + 1f;

    public static bool TryNormalizeRay(Ray ray, out Ray normalizedRay)
    {
        if (!IsFinite(ray.Position) || !IsFinite(ray.Direction))
        {
            normalizedRay = default;
            return false;
        }

        float dirLengthSquared = ray.Direction.LengthSquared();
        if (!float.IsFinite(dirLengthSquared) || dirLengthSquared <= SingularEpsilon)
        {
            normalizedRay = default;
            return false;
        }

        Vector3 normalizedDirection = ray.Direction / MathF.Sqrt(dirLengthSquared);
        if (!IsFinite(normalizedDirection))
        {
            normalizedRay = default;
            return false;
        }

        normalizedRay = new Ray(ray.Position, normalizedDirection);
        return true;
    }

    public static bool TryTransformRayToLocal(Ray worldRay, Matrix worldTransform, out Ray localRay)
    {
        if (!IsFinite(worldRay.Position) || !IsFinite(worldRay.Direction))
        {
            localRay = default;
            return false;
        }

        float determinant = worldTransform.Determinant();
        if (!float.IsFinite(determinant) || MathF.Abs(determinant) <= SingularEpsilon)
        {
            localRay = default;
            return false;
        }

        Matrix.Invert(ref worldTransform, out Matrix inverseTransform);
        if (!float.IsFinite(inverseTransform.M11) || !float.IsFinite(inverseTransform.M22) ||
            !float.IsFinite(inverseTransform.M33) || !float.IsFinite(inverseTransform.M44))
        {
            localRay = default;
            return false;
        }

        Vector3 localOrigin = Vector3.TransformCoordinate(worldRay.Position, inverseTransform);
        Vector3 localDirection = Vector3.TransformNormal(worldRay.Direction, inverseTransform);
        if (!IsFinite(localOrigin) || !IsFinite(localDirection))
        {
            localRay = default;
            return false;
        }

        float dirLengthSquared = localDirection.LengthSquared();
        if (!float.IsFinite(dirLengthSquared) || dirLengthSquared <= SingularEpsilon)
        {
            localRay = default;
            return false;
        }

        localDirection /= MathF.Sqrt(dirLengthSquared);
        if (!IsFinite(localDirection))
        {
            localRay = default;
            return false;
        }

        localRay = new Ray(localOrigin, localDirection);
        return true;
    }

    public static bool IsValidBoundingBox(in BoundingBox box)
    {
        if (!IsFinite(box.Minimum) || !IsFinite(box.Maximum))
            return false;

        if (box.Minimum.X > box.Maximum.X ||
            box.Minimum.Y > box.Maximum.Y ||
            box.Minimum.Z > box.Maximum.Z)
            return false;

        return box.Minimum != box.Maximum;
    }

    public static bool CanPruneBoundingBox(Ray normalizedRay, in BoundingBox box, float? maxDistance)
    {
        if (!IsValidBoundingBox(in box))
            return false;

        BoundingBox localBox = box;
        if (!normalizedRay.Intersects(ref localBox, out float boxDistance))
            return true;

        return maxDistance.HasValue && boxDistance >= maxDistance.Value;
    }

    public static float? RaycastTransformedAtomics(
        Ray worldRay,
        Matrix worldTransform,
        IReadOnlyList<Vector3> vertices,
        IReadOnlyList<PickingTriangle> triangles,
        IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds)
    {
        if (vertices == null || triangles == null || vertices.Count == 0 || triangles.Count == 0)
            return null;

        if (!TryTransformRayToLocal(worldRay, worldTransform, out Ray localRay))
            return null;

        float? smallestLocalDistance = null;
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

                if (localRay.Intersects(ref v1, ref v2, ref v3, out float distance) &&
                    (!smallestLocalDistance.HasValue || distance < smallestLocalDistance.Value))
                {
                    smallestLocalDistance = distance;
                }
            }
        }
        else
        {
            for (int a = 0; a < atomicBounds.Count; a++)
            {
                var bounds = atomicBounds[a];
                if (!bounds.HasGeometry || bounds.TriangleCount <= 0)
                    continue;

                BoundingBox atomicBox = bounds.BoundingBox;
                if (IsValidBoundingBox(in atomicBox))
                {
                    if (!localRay.Intersects(ref atomicBox, out float boxDistance))
                        continue;

                    if (smallestLocalDistance.HasValue && boxDistance >= smallestLocalDistance.Value)
                        continue;
                }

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

                    if (localRay.Intersects(ref v1, ref v2, ref v3, out float distance) &&
                        (!smallestLocalDistance.HasValue || distance < smallestLocalDistance.Value))
                    {
                        smallestLocalDistance = distance;
                    }
                }
            }
        }

        if (!smallestLocalDistance.HasValue)
            return null;

        Vector3 localHit = localRay.Position + localRay.Direction * smallestLocalDistance.Value;
        Vector3 worldHit = Vector3.TransformCoordinate(localHit, worldTransform);
        float worldDistance = Vector3.Distance(worldRay.Position, worldHit);
        return float.IsFinite(worldDistance) ? worldDistance : null;
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
