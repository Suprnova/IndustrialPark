using RenderWareFile;
using SharpDX;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using IndustrialPark.Rendering;

namespace IndustrialPark.Assets;

public class AssetJSP : AssetRenderWareModel
{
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

    public AssetJSP(string assetName, AssetType assetType, byte[] data) : base(assetName, assetType, data) { }

    public AssetJSP(AssetRecord record) : base(record) { }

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
        int triangleCount = triangles.Count;

        if (atomicBounds == null || atomicBounds.Count == 0)
        {
            if (vertices is List<Vector3> vertexList && triangles is List<PickingTriangle> triangleList)
            {
                PickingMath.RaycastTriangleRange(
                    ray,
                    CollectionsMarshal.AsSpan(vertexList),
                    CollectionsMarshal.AsSpan(triangleList),
                    0,
                    triangleCount,
                    ref smallestDistance);
            }
            else
            {
                PickingMath.RaycastTriangleRange(ray, vertices, triangles, 0, triangleCount, ref smallestDistance);
            }

            return smallestDistance;
        }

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
                    TryCollectAtomicCandidate(in atomicSpan[a], ray, triangleCount, candidates, ref candidateCount);
            }
            else
            {
                for (int a = 0; a < atomicCount; a++)
                {
                    RenderWareModelFile.AtomicBounds bounds = atomicBounds[a];
                    TryCollectAtomicCandidate(in bounds, ray, triangleCount, candidates, ref candidateCount);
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
                    if (smallestDistance.HasValue && candidate.BoxDistance > smallestDistance.Value)
                        break;

                    PickingMath.RaycastTriangleRange(ray, vertexSpan, triangleSpan, candidate.Start, candidate.End, ref smallestDistance);
                }
            }
            else
            {
                for (int i = 0; i < candidateCount; i++)
                {
                    ref readonly AtomicCandidate candidate = ref candidates[i];
                    if (smallestDistance.HasValue && candidate.BoxDistance > smallestDistance.Value)
                        break;

                    PickingMath.RaycastTriangleRange(ray, vertices, triangles, candidate.Start, candidate.End, ref smallestDistance);
                }
            }
        }
        finally
        {
            if (rented != null)
                ArrayPool<AtomicCandidate>.Shared.Return(rented);
        }

        return smallestDistance;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void TryCollectAtomicCandidate(
        in RenderWareModelFile.AtomicBounds bounds,
        Ray ray,
        int triangleCount,
        Span<AtomicCandidate> candidates,
        ref int candidateCount)
    {
        if (!bounds.HasGeometry || bounds.TriangleCount <= 0)
            return;

        BoundingBox atomicBox = bounds.BoundingBox;
        if (!ray.Intersects(ref atomicBox, out float boxDistance))
            return;

        long rawStart = bounds.TriangleStart;
        long rawEnd = rawStart + bounds.TriangleCount;
        if (rawEnd <= 0 || rawStart >= triangleCount)
            return;

        int start = rawStart < 0 ? 0 : (int)rawStart;
        int end = rawEnd > triangleCount ? triangleCount : (int)rawEnd;
        candidates[candidateCount++] = new AtomicCandidate(boxDistance, start, end);
    }
}
