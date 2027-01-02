using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.IO;

namespace IndustrialPark.Models.CollisionTree;

internal static class CollisionMeshValidator
{
    public static void ValidateGeometry(
        Geometry_000F geometry,
        out Vertex3[] vertices,
        out RenderWareFile.Triangle[] triangles)
    {
        ArgumentNullException.ThrowIfNull(geometry);

        vertices = ValidateGeometryVertices(geometry, "Geometry");

        triangles = geometry.geometryStruct.triangles;
        if (triangles == null)
            throw new InvalidDataException("Geometry has a null triangle array.");

        ValidateTriangleIndices(triangles, vertices.Length);
    }

    public static Vertex3[] ValidateGeometryVertices(Geometry_000F geometry, string context = "Geometry")
    {
        if (geometry == null)
            throw new InvalidDataException($"{context} is null.");

        GeometryStruct_0001 geometryStruct = geometry.geometryStruct;
        if (geometryStruct == null)
            throw new InvalidDataException($"{context} is missing a GeometryStruct_0001 section.");

        MorphTarget[] morphTargets = geometryStruct.morphTargets;
        if (morphTargets == null || morphTargets.Length == 0)
            throw new InvalidDataException($"{context} is missing morph target data.");

        Vertex3[] vertices = morphTargets[0].vertices;
        if (vertices == null || vertices.Length == 0)
            throw new InvalidDataException($"{context} has a null or empty vertex array.");

        return vertices;
    }

    public static void ValidateAtomicSector(
        AtomicSector_0009 atomic,
        out Vertex3[] vertices,
        out RenderWareFile.Triangle[] triangles)
    {
        ArgumentNullException.ThrowIfNull(atomic);

        AtomicSectorStruct_0001 atomicStruct = atomic.atomicSectorStruct;
        if (atomicStruct == null)
            throw new InvalidDataException("AtomicSector is missing an AtomicSectorStruct_0001 section.");

        vertices = atomicStruct.vertexArray;
        if (vertices == null || vertices.Length == 0)
            throw new InvalidDataException("AtomicSector has a null or empty vertex array.");

        triangles = atomicStruct.triangleArray;
        if (triangles == null)
            throw new InvalidDataException("AtomicSector has a null triangle array.");

        ValidateTriangleIndices(triangles, vertices.Length);
    }

    public static void ValidateClumps(Clump_0010[] clumps)
    {
        ArgumentNullException.ThrowIfNull(clumps);

        for (int clumpIndex = 0; clumpIndex < clumps.Length; clumpIndex++)
        {
            Clump_0010 clump = clumps[clumpIndex];
            if (clump == null)
                throw new InvalidDataException($"Clump at index {clumpIndex} is null.");

            if (clump.atomicList == null)
                throw new InvalidDataException($"Clump at index {clumpIndex} has a null atomicList.");

            Geometry_000F[] geometries = clump.geometryList?.geometryList;
            if (geometries == null || geometries.Length == 0)
                throw new InvalidDataException($"Clump at index {clumpIndex} is missing a non-empty GeometryList_001A section.");

            for (int geoIndex = 0; geoIndex < geometries.Length; geoIndex++)
            {
                ValidateGeometryVertices(geometries[geoIndex], $"Clump {clumpIndex} geometry {geoIndex}");
            }

            for (int atomIndex = 0; atomIndex < clump.atomicList.Length; atomIndex++)
            {
                Atomic_0014 atomic = clump.atomicList[atomIndex];
                if (atomic?.atomicStruct == null)
                    throw new InvalidDataException($"Clump {clumpIndex} atomic {atomIndex} is missing an AtomicStruct_0001 section.");

                int geometryIndex = atomic.atomicStruct.geometryIndex;
                if (geometryIndex < 0 || geometryIndex >= geometries.Length)
                {
                    throw new InvalidDataException(
                        $"Clump {clumpIndex} atomic {atomIndex} references out-of-range geometryIndex {geometryIndex} (geometry count: {geometries.Length}).");
                }
            }
        }
    }

    public static void ValidateTriangleIndices(RenderWareFile.Triangle[] triangles, int vertexCount)
    {
        ArgumentNullException.ThrowIfNull(triangles);

        if (vertexCount <= 0)
            throw new InvalidDataException("Collision mesh must contain at least one vertex.");

        for (int i = 0; i < triangles.Length; i++)
        {
            RenderWareFile.Triangle tri = triangles[i];
            if (tri.vertex1 >= vertexCount || tri.vertex2 >= vertexCount || tri.vertex3 >= vertexCount)
            {
                throw new InvalidDataException(
                    $"Triangle {i} references out-of-range vertex index ({tri.vertex1}, {tri.vertex2}, {tri.vertex3}) for vertex count {vertexCount}.");
            }
        }
    }
}
