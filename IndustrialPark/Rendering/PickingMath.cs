using RenderWareFile;
using SharpDX;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace IndustrialPark.Rendering;

public static class PickingMath
{
    private const float SingularEpsilon = 1e-24f;
    private const int StackAllocAtomicLimit = 64;

    private readonly struct AtomicCandidate : IComparable<AtomicCandidate>
    {
        public readonly float BoxDistance;
        public readonly int Start;
        public readonly int End;

        public AtomicCandidate(float boxDistance, int start, int end)
        {
            BoxDistance = boxDistance;
            Start = start;
            End = end;
        }

        public int CompareTo(AtomicCandidate other) => BoxDistance.CompareTo(other.BoxDistance);
    }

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
        int triangleCount = triangles.Count;

        if (atomicBounds == null || atomicBounds.Count == 0)
        {
            if (vertices is List<Vector3> vertexList && triangles is List<PickingTriangle> triangleList)
            {
                RaycastTriangleRange(
                    localRay,
                    CollectionsMarshal.AsSpan(vertexList),
                    CollectionsMarshal.AsSpan(triangleList),
                    0,
                    triangleCount,
                    ref smallestLocalDistance);
            }
            else
            {
                RaycastTriangleRange(localRay, vertices, triangles, 0, triangleCount, ref smallestLocalDistance);
            }
        }
        else
        {
            int atomicCount = atomicBounds.Count;
            AtomicCandidate[] rented = atomicCount > StackAllocAtomicLimit
                ? ArrayPool<AtomicCandidate>.Shared.Rent(atomicCount)
                : null;
            Span<AtomicCandidate> candidates = rented != null
                ? rented.AsSpan(0, atomicCount)
                : stackalloc AtomicCandidate[StackAllocAtomicLimit];

            try
            {
                int candidateCount = 0;
                if (atomicBounds is List<RenderWareModelFile.AtomicBounds> atomicList)
                {
                    ReadOnlySpan<RenderWareModelFile.AtomicBounds> atomicSpan = CollectionsMarshal.AsSpan(atomicList);
                    for (int a = 0; a < atomicSpan.Length; a++)
                        TryCollectTransformedAtomicCandidate(in atomicSpan[a], localRay, triangleCount, candidates, ref candidateCount);
                }
                else
                {
                    for (int a = 0; a < atomicCount; a++)
                    {
                        RenderWareModelFile.AtomicBounds bounds = atomicBounds[a];
                        TryCollectTransformedAtomicCandidate(in bounds, localRay, triangleCount, candidates, ref candidateCount);
                    }
                }

                if (candidateCount > 1)
                    candidates.Slice(0, candidateCount).Sort();

                if (vertices is List<Vector3> vertexList && triangles is List<PickingTriangle> triangleList)
                {
                    ReadOnlySpan<Vector3> vertexSpan = CollectionsMarshal.AsSpan(vertexList);
                    ReadOnlySpan<PickingTriangle> triangleSpan = CollectionsMarshal.AsSpan(triangleList);
                    for (int i = 0; i < candidateCount; i++)
                    {
                        ref readonly AtomicCandidate candidate = ref candidates[i];
                        if (smallestLocalDistance.HasValue && candidate.BoxDistance >= smallestLocalDistance.Value)
                            break;

                        RaycastTriangleRange(localRay, vertexSpan, triangleSpan, candidate.Start, candidate.End, ref smallestLocalDistance);
                    }
                }
                else
                {
                    for (int i = 0; i < candidateCount; i++)
                    {
                        ref readonly AtomicCandidate candidate = ref candidates[i];
                        if (smallestLocalDistance.HasValue && candidate.BoxDistance >= smallestLocalDistance.Value)
                            break;

                        RaycastTriangleRange(localRay, vertices, triangles, candidate.Start, candidate.End, ref smallestLocalDistance);
                    }
                }
            }
            finally
            {
                if (rented != null)
                    ArrayPool<AtomicCandidate>.Shared.Return(rented);
            }
        }

        if (!smallestLocalDistance.HasValue)
            return null;

        Vector3 localHit = localRay.Position + localRay.Direction * smallestLocalDistance.Value;
        Vector3 worldHit = Vector3.TransformCoordinate(localHit, worldTransform);
        float worldDistance = Vector3.Distance(worldRay.Position, worldHit);
        return float.IsFinite(worldDistance) ? worldDistance : null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void TryCollectTransformedAtomicCandidate(
        in RenderWareModelFile.AtomicBounds bounds,
        Ray localRay,
        int triangleCount,
        Span<AtomicCandidate> candidates,
        ref int candidateCount)
    {
        if (!bounds.HasGeometry || bounds.TriangleCount <= 0)
            return;

        float boxDistance;
        BoundingBox atomicBox = bounds.BoundingBox;
        if (IsValidBoundingBox(in atomicBox))
        {
            if (!localRay.Intersects(ref atomicBox, out boxDistance))
                return;
        }
        else
        {
            boxDistance = float.NegativeInfinity;
        }

        long rawStart = bounds.TriangleStart;
        long rawEnd = rawStart + bounds.TriangleCount;
        if (rawEnd <= 0 || rawStart >= triangleCount)
            return;

        int start = rawStart < 0 ? 0 : (int)rawStart;
        int end = rawEnd > triangleCount ? triangleCount : (int)rawEnd;
        candidates[candidateCount++] = new AtomicCandidate(boxDistance, start, end);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void RaycastTriangleRange(
        Ray ray,
        ReadOnlySpan<Vector3> vertices,
        ReadOnlySpan<PickingTriangle> triangles,
        int start,
        int end,
        ref float? smallestDistance)
    {
        uint vertexCount = (uint)vertices.Length;
        for (int i = start; i < end; i++)
        {
            PickingTriangle t = triangles[i];
            if ((uint)t.Vertex1 >= vertexCount ||
                (uint)t.Vertex2 >= vertexCount ||
                (uint)t.Vertex3 >= vertexCount)
                continue;

            Vector3 v1 = vertices[t.Vertex1];
            Vector3 v2 = vertices[t.Vertex2];
            Vector3 v3 = vertices[t.Vertex3];

            if (ray.Intersects(ref v1, ref v2, ref v3, out float distance) &&
                (!smallestDistance.HasValue || distance < smallestDistance.Value))
            {
                smallestDistance = distance;
            }
        }
    }

    internal static void RaycastTriangleRange(
        Ray ray,
        IReadOnlyList<Vector3> vertices,
        IReadOnlyList<PickingTriangle> triangles,
        int start,
        int end,
        ref float? smallestDistance)
    {
        uint vertexCount = (uint)vertices.Count;
        for (int i = start; i < end; i++)
        {
            PickingTriangle t = triangles[i];
            if ((uint)t.Vertex1 >= vertexCount ||
                (uint)t.Vertex2 >= vertexCount ||
                (uint)t.Vertex3 >= vertexCount)
                continue;

            Vector3 v1 = vertices[t.Vertex1];
            Vector3 v2 = vertices[t.Vertex2];
            Vector3 v3 = vertices[t.Vertex3];

            if (ray.Intersects(ref v1, ref v2, ref v3, out float distance) &&
                (!smallestDistance.HasValue || distance < smallestDistance.Value))
            {
                smallestDistance = distance;
            }
        }
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
