using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IndustrialPark.Assets;

public static class RenderWareGeometryTransformService
{
    public static (byte[] Data, RWVersion RenderWareVersion) ApplyScaleData(
        byte[] data,
        Vector3 factor,
        CancellationToken cancellationToken = default)
    {
        var matrix = Matrix.Scaling(factor);
        return ApplyTransformationData(data, in matrix, cancellationToken);
    }

    public static (byte[] Data, RWVersion RenderWareVersion) ApplyRotationData(
        byte[] data,
        float yaw,
        float pitch,
        float roll,
        CancellationToken cancellationToken = default)
    {
        var matrix = Matrix.RotationYawPitchRoll(yaw, pitch, roll);
        return ApplyTransformationData(data, in matrix, cancellationToken);
    }

    public static (byte[] Data, RWVersion RenderWareVersion) ApplyTransformationData(
        byte[] data,
        in Matrix matrix,
        CancellationToken cancellationToken = default)
    {
        var (sections, renderWareVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(data, cancellationToken);

        foreach (RWSection rws in sections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (rws is Clump_0010 clump)
            {
                StripClump(clump);
                if (clump.geometryList?.geometryList != null)
                    foreach (Geometry_000F geo in clump.geometryList.geometryList)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        ApplyTransformation(in matrix, geo);
                    }
            }
            else if (rws is World_000B world)
            {
                if (world.firstWorldChunk is AtomicSector_0009 atomic)
                    ApplyTransformation(in matrix, atomic);
                else if (world.firstWorldChunk is PlaneSector_000A plane)
                    ApplyTransformation(in matrix, plane);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (RenderWareModelSectionUtility.ExportSections(sections, renderWareVersion, treatStuffAsByteArray: false), renderWareVersion);
    }

    public static (byte[] Data, RWVersion RenderWareVersion) ApplyTransformationData(
        byte[] data,
        Func<float, float, float, Vertex3> transform,
        CancellationToken cancellationToken = default)
    {
        var (sections, renderWareVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(data, cancellationToken);

        foreach (RWSection rws in sections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (rws is Clump_0010 clump)
            {
                StripClump(clump);
                if (clump.geometryList?.geometryList != null)
                    foreach (Geometry_000F geo in clump.geometryList.geometryList)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        ApplyTransformation(transform, geo);
                    }
            }
            else if (rws is World_000B world)
            {
                if (world.firstWorldChunk is AtomicSector_0009 atomic)
                    ApplyTransformation(transform, atomic);
                else if (world.firstWorldChunk is PlaneSector_000A plane)
                    ApplyTransformation(transform, plane);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (RenderWareModelSectionUtility.ExportSections(sections, renderWareVersion, treatStuffAsByteArray: false), renderWareVersion);
    }

    public static void StripClump(Clump_0010 clump)
    {
        if (clump == null)
            return;

        if (clump.frameList?.extensions != null)
            foreach (var extension in clump.frameList.extensions)
                if (extension?.extensionSectionList != null)
                    extension.RemoveAll(ex => ex != null && ex.sectionIdentifier == RenderWareFile.Section.HAnimPLG);
        if (clump.geometryList?.geometryList != null)
            foreach (var geo in clump.geometryList.geometryList)
                if (geo?.geometryExtension?.extensionSectionList != null)
                    geo.geometryExtension.RemoveAll(ex => ex != null && (ex.sectionIdentifier == RenderWareFile.Section.MorphPLG || ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG));
    }

    public static void ApplyTransformation(in Matrix matrix, Geometry_000F geo)
    {
        if (geo?.geometryStruct == null)
            return;

        Matrix m = matrix;

        if ((geo.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYNATIVE) == 0)
        {
            MorphTarget[] morphTargets = geo.geometryStruct.morphTargets;
            if (morphTargets == null)
                return;

            int totalCount = 0;
            int nonEmptyMorphCount = 0;
            for (int i = 0; i < morphTargets.Length; i++)
            {
                Vertex3[] vertices = morphTargets[i].vertices;
                if (morphTargets[i].hasVertices != 0 && vertices != null && vertices.Length > 0)
                {
                    totalCount += vertices.Length;
                    nonEmptyMorphCount++;
                }
            }

            if (totalCount == 0)
            {
                for (int i = 0; i < morphTargets.Length; i++)
                {
                    morphTargets[i].sphereCenter = new Vertex3(0f, 0f, 0f);
                    morphTargets[i].radius = 0f;
                }
                return;
            }

            Vector3[] buffer = ArrayPool<Vector3>.Shared.Rent(totalCount);
            try
            {
                int writeIndex = 0;
                BoundingSphere singleMorphBounds = default;

                for (int i = 0; i < morphTargets.Length; i++)
                {
                    BoundingSphere localBounds = new BoundingSphere();
                    Vertex3[] vertices = morphTargets[i].vertices;
                    if (morphTargets[i].hasVertices != 0 && vertices != null && vertices.Length > 0)
                    {
                        int start = writeIndex;
                        for (int j = 0; j < vertices.Length; j++)
                        {
                            var pv = new Vector3(vertices[j].X, vertices[j].Y, vertices[j].Z);
                            Vector3.Transform(ref pv, ref m, out Vector4 t);
                            vertices[j] = new Vertex3(t.X, t.Y, t.Z);
                            buffer[writeIndex++] = new Vector3(t.X, t.Y, t.Z);
                        }

                        BoundingSphere.FromPoints(buffer, start, vertices.Length, out localBounds);
                        if (nonEmptyMorphCount == 1)
                            singleMorphBounds = localBounds;
                    }

                    morphTargets[i].sphereCenter = new Vertex3(localBounds.Center.X, localBounds.Center.Y, localBounds.Center.Z);
                    morphTargets[i].radius = localBounds.Radius;
                }

                BoundingSphere boundingSphere;
                if (nonEmptyMorphCount == 1)
                    boundingSphere = singleMorphBounds;
                else
                    BoundingSphere.FromPoints(buffer, 0, writeIndex, out boundingSphere);

                geo.geometryStruct.sphereCenterX = boundingSphere.Center.X;
                geo.geometryStruct.sphereCenterY = boundingSphere.Center.Y;
                geo.geometryStruct.sphereCenterZ = boundingSphere.Center.Z;
                geo.geometryStruct.sphereRadius = boundingSphere.Radius;
            }
            finally
            {
                ArrayPool<Vector3>.Shared.Return(buffer);
            }
        }
        else if (geo.geometryExtension?.extensionSectionList != null)
        {
            RWSection[] extensions = geo.geometryExtension.extensionSectionList;
            int totalCount = 0;
            for (int e = 0; e < extensions.Length; e++)
            {
                if (extensions[e] is NativeDataPLG_0510 { nativeDataStruct.nativeDataType: NativeDataType.GameCube } nativeData)
                {
                    VertexAttribute[] attributes = nativeData.nativeDataStruct.nativeData?.attr;
                    if (attributes == null)
                        continue;

                    for (int i = 0; i < attributes.Length; i++)
                        if (attributes[i] is VertexAttribute<Vertex3> { attr: rwGCNVertexAttribute.rwGCNVA_POS, entries: { } entries })
                            totalCount += entries.Count;
                }
            }

            if (totalCount == 0)
                return;

            Vector3[] buffer = ArrayPool<Vector3>.Shared.Rent(totalCount);
            try
            {
                int writeIndex = 0;
                for (int e = 0; e < extensions.Length; e++)
                {
                    if (extensions[e] is NativeDataPLG_0510 { nativeDataStruct.nativeDataType: NativeDataType.GameCube } nativeData)
                    {
                        VertexAttribute[] attributes = nativeData.nativeDataStruct.nativeData?.attr;
                        if (attributes == null)
                            continue;

                        for (int i = 0; i < attributes.Length; i++)
                        {
                            if (attributes[i] is VertexAttribute<Vertex3> { attr: rwGCNVertexAttribute.rwGCNVA_POS, entries: { } entries })
                            {
                                for (int j = 0; j < entries.Count; j++)
                                {
                                    Vertex3 entry = entries[j];
                                    var pv = new Vector3(entry.X, entry.Y, entry.Z);
                                    Vector3.Transform(ref pv, ref m, out Vector4 t);
                                    entries[j] = new Vertex3(t.X, t.Y, t.Z);
                                    buffer[writeIndex++] = new Vector3(t.X, t.Y, t.Z);
                                }
                            }
                        }
                    }
                }

                BoundingSphere.FromPoints(buffer, 0, writeIndex, out BoundingSphere boundingSphere);
                geo.geometryStruct.sphereCenterX = boundingSphere.Center.X;
                geo.geometryStruct.sphereCenterY = boundingSphere.Center.Y;
                geo.geometryStruct.sphereCenterZ = boundingSphere.Center.Z;
                geo.geometryStruct.sphereRadius = boundingSphere.Radius;
            }
            finally
            {
                ArrayPool<Vector3>.Shared.Return(buffer);
            }
        }
    }

    public static void ApplyTransformation(in Matrix matrix, AtomicSector_0009 atomic)
    {
        if (atomic?.atomicSectorStruct == null)
            return;

        Matrix m = matrix;
        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float minZ = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;
        float maxZ = float.MinValue;
        bool hasTransformedVertices = false;

        if (atomic.atomicSectorStruct.isNativeData)
        {
            RWSection[] extensions = atomic.atomicSectorExtension?.extensionSectionList;
            if (extensions != null)
            {
                for (int e = 0; e < extensions.Length; e++)
                {
                    if (extensions[e] is NativeDataPLG_0510 { nativeDataStruct.nativeDataType: NativeDataType.GameCube } nativeData)
                    {
                        VertexAttribute[] attributes = nativeData.nativeDataStruct.nativeData?.attr;
                        if (attributes == null)
                            continue;

                        for (int i = 0; i < attributes.Length; i++)
                        {
                            if (attributes[i] is VertexAttribute<Vertex3> { attr: rwGCNVertexAttribute.rwGCNVA_POS, entries: { Count: > 0 } entries })
                            {
                                for (int j = 0; j < entries.Count; j++)
                                {
                                    Vertex3 entry = entries[j];
                                    var pv = new Vector3(entry.X, entry.Y, entry.Z);
                                    Vector3.Transform(ref pv, ref m, out Vector4 t);
                                    entries[j] = new Vertex3(t.X, t.Y, t.Z);
                                    if (t.X < minX) minX = t.X;
                                    if (t.Y < minY) minY = t.Y;
                                    if (t.Z < minZ) minZ = t.Z;
                                    if (t.X > maxX) maxX = t.X;
                                    if (t.Y > maxY) maxY = t.Y;
                                    if (t.Z > maxZ) maxZ = t.Z;
                                }
                                hasTransformedVertices = true;
                            }
                        }
                    }
                }
            }
        }
        else
        {
            Vertex3[] vertexArray = atomic.atomicSectorStruct.vertexArray;
            if (vertexArray != null && vertexArray.Length > 0)
            {
                for (int i = 0; i < vertexArray.Length; i++)
                {
                    var pv = new Vector3(vertexArray[i].X, vertexArray[i].Y, vertexArray[i].Z);
                    Vector3.Transform(ref pv, ref m, out Vector4 t);
                    vertexArray[i] = new Vertex3(t.X, t.Y, t.Z);
                    if (t.X < minX) minX = t.X;
                    if (t.Y < minY) minY = t.Y;
                    if (t.Z < minZ) minZ = t.Z;
                    if (t.X > maxX) maxX = t.X;
                    if (t.Y > maxY) maxY = t.Y;
                    if (t.Z > maxZ) maxZ = t.Z;
                }
                hasTransformedVertices = true;
            }
        }

        if (hasTransformedVertices)
        {
            atomic.atomicSectorStruct.boxMaximum = new Vertex3(maxX, maxY, maxZ);
            atomic.atomicSectorStruct.boxMinimum = new Vertex3(minX, minY, minZ);
        }
    }

    public static void ApplyTransformation(in Matrix matrix, PlaneSector_000A plane)
    {
        if (plane == null)
            return;

        if (plane.leftSection is AtomicSector_0009 atomicL)
            ApplyTransformation(in matrix, atomicL);
        else if (plane.leftSection is PlaneSector_000A planeL)
            ApplyTransformation(in matrix, planeL);
        if (plane.rightSection is AtomicSector_0009 atomicR)
            ApplyTransformation(in matrix, atomicR);
        else if (plane.rightSection is PlaneSector_000A planeR)
            ApplyTransformation(in matrix, planeR);
    }

    public static void ApplyTransformation(Func<float, float, float, Vertex3> transform, Geometry_000F geo)
    {
        if (geo?.geometryStruct == null)
            return;

        var allVertices = new List<Vector3>();

        if ((geo.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYNATIVE) == 0)
        {
            ApplyTransformation(transform, geo.geometryStruct, ref allVertices);
        }
        else if (geo.geometryExtension?.extensionSectionList != null)
        {
            foreach (var ex in geo.geometryExtension.extensionSectionList)
                if (ex is NativeDataPLG_0510 { nativeDataStruct.nativeDataType: NativeDataType.GameCube } nativeData)
                    ApplyTransformation(transform, nativeData, ref allVertices);
        }

        if (allVertices.Count > 0)
        {
            var boundingSphere = BoundingSphere.FromPoints(allVertices.ToArray());

            geo.geometryStruct.sphereCenterX = boundingSphere.Center.X;
            geo.geometryStruct.sphereCenterY = boundingSphere.Center.Y;
            geo.geometryStruct.sphereCenterZ = boundingSphere.Center.Z;
            geo.geometryStruct.sphereRadius = boundingSphere.Radius;
        }
    }

    public static void ApplyTransformation(Func<float, float, float, Vertex3> transform, GeometryStruct_0001 geometryStruct, ref List<Vector3> allVertices)
    {
        if (geometryStruct?.morphTargets == null)
            return;

        for (int i = 0; i < geometryStruct.morphTargets.Length; i++)
        {
            BoundingSphere localBounds = new BoundingSphere();
            Vertex3[] vertices = geometryStruct.morphTargets[i].vertices;
            if (geometryStruct.morphTargets[i].hasVertices != 0 && vertices != null && vertices.Length > 0)
            {
                for (int j = 0; j < vertices.Length; j++)
                    vertices[j] = transform(vertices[j].X, vertices[j].Y, vertices[j].Z);
                var points = vertices.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray();
                if (points.Length > 0)
                {
                    localBounds = BoundingSphere.FromPoints(points);
                    allVertices.AddRange(points);
                }
            }
            geometryStruct.morphTargets[i].sphereCenter = new Vertex3(localBounds.Center.X, localBounds.Center.Y, localBounds.Center.Z);
            geometryStruct.morphTargets[i].radius = localBounds.Radius;
        }
    }

    public static void ApplyTransformation(Func<float, float, float, Vertex3> transform, NativeDataPLG_0510 nativeData, ref List<Vector3> allVertices)
    {
        VertexAttribute[] attributes = nativeData?.nativeDataStruct?.nativeData?.attr;
        if (attributes == null)
            return;

        for (int i = 0; i < attributes.Length; i++)
            if (attributes[i] is VertexAttribute<Vertex3> { attr: rwGCNVertexAttribute.rwGCNVA_POS, entries: { } entries })
            {
                for (int j = 0; j < entries.Count; j++)
                    entries[j] = transform(entries[j].X, entries[j].Y, entries[j].Z);

                allVertices.AddRange(entries.Select(v => new Vector3(v.X, v.Y, v.Z)));
            }
    }

    public static void ApplyTransformation(Func<float, float, float, Vertex3> transform, AtomicSector_0009 atomic)
    {
        if (atomic?.atomicSectorStruct == null)
            return;

        BoundingBox boundingBox = default;
        bool hasTransformedVertices = false;

        if (atomic.atomicSectorStruct.isNativeData)
        {
            var allVertices = new List<Vector3>();

            if (atomic.atomicSectorExtension?.extensionSectionList != null)
                foreach (var ex in atomic.atomicSectorExtension.extensionSectionList)
                    if (ex is NativeDataPLG_0510 { nativeDataStruct.nativeDataType: NativeDataType.GameCube } nativeData)
                        ApplyTransformation(transform, nativeData, ref allVertices);

            if (allVertices.Count > 0)
            {
                boundingBox = BoundingBox.FromPoints(allVertices.ToArray());
                hasTransformedVertices = true;
            }
        }
        else
        {
            Vertex3[] vertexArray = atomic.atomicSectorStruct.vertexArray;
            if (vertexArray != null && vertexArray.Length > 0)
            {
                for (int i = 0; i < vertexArray.Length; i++)
                    vertexArray[i] = transform(vertexArray[i].X, vertexArray[i].Y, vertexArray[i].Z);

                boundingBox = BoundingBox.FromPoints(vertexArray.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray());
                hasTransformedVertices = true;
            }
        }

        if (hasTransformedVertices)
        {
            atomic.atomicSectorStruct.boxMaximum = new Vertex3(boundingBox.Maximum.X, boundingBox.Maximum.Y, boundingBox.Maximum.Z);
            atomic.atomicSectorStruct.boxMinimum = new Vertex3(boundingBox.Minimum.X, boundingBox.Minimum.Y, boundingBox.Minimum.Z);
        }
    }

    public static void ApplyTransformation(Func<float, float, float, Vertex3> transform, PlaneSector_000A plane)
    {
        if (plane == null)
            return;

        if (plane.leftSection is AtomicSector_0009 atomicL)
            ApplyTransformation(transform, atomicL);
        else if (plane.leftSection is PlaneSector_000A planeL)
            ApplyTransformation(transform, planeL);
        if (plane.rightSection is AtomicSector_0009 atomicR)
            ApplyTransformation(transform, atomicR);
        else if (plane.rightSection is PlaneSector_000A planeR)
            ApplyTransformation(transform, planeR);
    }
}
