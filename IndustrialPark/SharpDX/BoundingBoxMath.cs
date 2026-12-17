using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public static class BoundingBoxMath
{
    public static float DistanceSquaredToBoundingBox(Vector3 point, in BoundingBox box)
    {
        float minX = box.Minimum.X <= box.Maximum.X ? box.Minimum.X : box.Maximum.X;
        float maxX = box.Minimum.X <= box.Maximum.X ? box.Maximum.X : box.Minimum.X;
        float minY = box.Minimum.Y <= box.Maximum.Y ? box.Minimum.Y : box.Maximum.Y;
        float maxY = box.Minimum.Y <= box.Maximum.Y ? box.Maximum.Y : box.Minimum.Y;
        float minZ = box.Minimum.Z <= box.Maximum.Z ? box.Minimum.Z : box.Maximum.Z;
        float maxZ = box.Minimum.Z <= box.Maximum.Z ? box.Maximum.Z : box.Minimum.Z;

        float clampedX = point.X < minX ? minX : (point.X > maxX ? maxX : point.X);
        float clampedY = point.Y < minY ? minY : (point.Y > maxY ? maxY : point.Y);
        float clampedZ = point.Z < minZ ? minZ : (point.Z > maxZ ? maxZ : point.Z);

        float dx = point.X - clampedX;
        float dy = point.Y - clampedY;
        float dz = point.Z - clampedZ;
        return dx * dx + dy * dy + dz * dz;
    }

    public static float DistanceToBoundingBox(Vector3 point, in BoundingBox box) =>
        MathF.Sqrt(DistanceSquaredToBoundingBox(point, in box));

    public static float DistanceToBoundingBoxOrOrigin(Vector3 point, in BoundingBox box, Vector3 origin)
    {
        float boxDistSq = DistanceSquaredToBoundingBox(point, in box);
        float originDistSq = Vector3.DistanceSquared(point, origin);
        return MathF.Sqrt(boxDistSq < originDistSq ? boxDistSq : originDistSq);
    }

    public static BoundingBox ComputeBoundingBox(IReadOnlyList<Vector3> vertices, int startIndex, int count, out bool hasGeometry)
    {
        if (vertices == null || count <= 0 || startIndex < 0 || startIndex >= vertices.Count)
        {
            hasGeometry = false;
            return default;
        }

        int end = startIndex + count;
        if (end > vertices.Count)
            end = vertices.Count;

        if (end <= startIndex)
        {
            hasGeometry = false;
            return default;
        }

        Vector3 first = vertices[startIndex];
        float minX = first.X, minY = first.Y, minZ = first.Z;
        float maxX = first.X, maxY = first.Y, maxZ = first.Z;

        for (int i = startIndex + 1; i < end; i++)
        {
            Vector3 v = vertices[i];
            if (v.X < minX) minX = v.X;
            else if (v.X > maxX) maxX = v.X;

            if (v.Y < minY) minY = v.Y;
            else if (v.Y > maxY) maxY = v.Y;

            if (v.Z < minZ) minZ = v.Z;
            else if (v.Z > maxZ) maxZ = v.Z;
        }

        hasGeometry = true;
        return new BoundingBox(new Vector3(minX, minY, minZ), new Vector3(maxX, maxY, maxZ));
    }

    public static BoundingBox ComputeBoundingBox(IReadOnlyList<Vector3> vertices) =>
        ComputeBoundingBox(vertices, 0, vertices?.Count ?? 0, out _);
}
