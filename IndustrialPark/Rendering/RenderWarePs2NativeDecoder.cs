using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace IndustrialPark.Rendering;

/// <summary>
/// Decodes PS2 RenderWare native geometry data into GPU meshes, picking triangles, and subsets.
/// </summary>
internal static class RenderWarePs2NativeDecoder
{
    private readonly struct Ps2VertexCounts
    {
        public readonly int V4Count;
        public readonly int V4OutputCount;
        public readonly int V3Count;

        public Ps2VertexCounts(int v4Count, int v4OutputCount, int v3Count)
        {
            V4Count = v4Count;
            V4OutputCount = v4OutputCount;
            V3Count = v3Count;
        }

        public int OutputVertexCount => V4Count > 0 ? V4OutputCount : V3Count;
    }

    private struct ClusterCursor<T>
    {
        private readonly List<Batch> _batches;
        private readonly bool _filterByDataType;
        private readonly DataType _expectedDataType;
        private int _batchIndex;
        private int _clusterIndex;
        private List<T> _currentList;
        private int _entryIndex;

        public ClusterCursor(List<Batch> batches, bool filterByDataType = false, DataType expectedDataType = default)
        {
            _batches = batches;
            _filterByDataType = filterByDataType;
            _expectedDataType = expectedDataType;
            _batchIndex = 0;
            _clusterIndex = 0;
            _currentList = null;
            _entryIndex = 0;
        }

        public bool TryReadNext(out T value)
        {
            if (_currentList != null && _entryIndex < _currentList.Count)
            {
                value = _currentList[_entryIndex++];
                return true;
            }

            return TryAdvanceAndRead(out value);
        }

        private bool TryAdvanceAndRead(out T value)
        {
            _currentList = null;
            if (_batches == null)
            {
                value = default;
                return false;
            }

            while (_batchIndex < _batches.Count)
            {
                List<Cluster> clusters = _batches[_batchIndex].Clusters;
                if (clusters != null)
                {
                    while (_clusterIndex < clusters.Count)
                    {
                        Cluster cluster = clusters[_clusterIndex++];
                        if (cluster is Cluster<T> typed &&
                            (!_filterByDataType || typed.VIFCode4?.GetUnpackDataType() == _expectedDataType) &&
                            typed.entryList is { Count: > 0 } entries)
                        {
                            _currentList = entries;
                            _entryIndex = 1;
                            value = entries[0];
                            return true;
                        }
                    }
                }

                _batchIndex++;
                _clusterIndex = 0;
            }

            value = default;
            return false;
        }
    }

    private static Ps2VertexCounts CountVertices(NativeDataPS2 nativeps2)
    {
        List<Batch> batches = nativeps2?.Batches;
        if (batches == null || batches.Count == 0)
            return default;

        int v4Count = 0;
        int v4OutputCount = 0;
        bool previousWasRestartStart = false;
        int v3Count = 0;

        for (int b = 0; b < batches.Count; b++)
        {
            List<Cluster> clusters = batches[b].Clusters;
            if (clusters == null)
                continue;

            for (int c = 0; c < clusters.Count; c++)
            {
                Cluster cluster = clusters[c];
                if (cluster is Cluster<Vertex4> v4Cluster && v4Cluster.entryList is { Count: > 0 } v4Entries)
                {
                    for (int i = 0; i < v4Entries.Count; i++)
                    {
                        bool isRestartFlag = (v4Entries[i].W & 0xffff) == 0x8000;
                        bool startsNewStrip = isRestartFlag && !previousWasRestartStart;
                        if (startsNewStrip && v4OutputCount != 0)
                            v4OutputCount += (v4OutputCount & 1) != 0 ? 3 : 2;
                        v4OutputCount++;
                        v4Count++;
                        previousWasRestartStart = startsNewStrip;
                    }
                }
                else if (cluster is Cluster<Vertex3> v3Cluster &&
                    v3Cluster.VIFCode4?.GetUnpackDataType() == DataType.V3_32 &&
                    v3Cluster.entryList is { Count: > 0 } v3Entries)
                {
                    v3Count += v3Entries.Count;
                }
            }
        }

        return new Ps2VertexCounts(v4Count, v4OutputCount, v3Count);
    }

    internal static List<VertexColoredTexturedNormalized> DecodePS2NativeGeometry(
        NativeDataPS2 nativeps2,
        Matrix transformMatrix,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset)
    {
        Ps2VertexCounts counts = CountVertices(nativeps2);
        int outputVertexCount = counts.OutputVertexCount;
        if (outputVertexCount == 0)
            return new List<VertexColoredTexturedNormalized>(0);

        var vertexList = new List<VertexColoredTexturedNormalized>(outputVertexCount);
        CollectionsMarshal.SetCount(vertexList, outputVertexCount);

        DecodePS2NativeVerticesCore(
            nativeps2,
            in counts,
            transformMatrix,
            CollectionsMarshal.AsSpan(vertexList),
            vertexListG,
            triangleList,
            ref triangleListOffset);

        return vertexList;
    }

    private static void DecodePS2NativeVerticesCore(
        NativeDataPS2 nativeps2,
        in Ps2VertexCounts counts,
        Matrix transformMatrix,
        Span<VertexColoredTexturedNormalized> destination,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset)
    {
        int outputVertexCount = counts.OutputVertexCount;
        if (outputVertexCount == 0)
            return;

        int vertexStart = vertexListG.Count;
        vertexListG.EnsureCapacity(vertexStart + outputVertexCount);
        if (outputVertexCount >= 3)
            triangleList.EnsureCapacity(triangleList.Count + (outputVertexCount - 2));

        List<Batch> batches = nativeps2.Batches;
        var colorCursor = new ClusterCursor<RenderWareFile.Color>(batches);
        var texCoordCursor = new ClusterCursor<Vertex2>(batches);
        var normalCursor = new ClusterCursor<Vertex3>(batches, filterByDataType: true, expectedDataType: DataType.V3_8);

        int outIndex = 0;

        if (counts.V4Count == 0)
        {
            for (int b = 0; b < batches.Count; b++)
            {
                List<Cluster> clusters = batches[b].Clusters;
                if (clusters == null)
                    continue;

                for (int c = 0; c < clusters.Count; c++)
                {
                    if (clusters[c] is Cluster<Vertex3> v3Cluster &&
                        v3Cluster.VIFCode4?.GetUnpackDataType() == DataType.V3_32 &&
                        v3Cluster.entryList is { Count: > 0 } entries)
                    {
                        for (int i = 0; i < entries.Count; i++)
                        {
                            Vertex3 v = entries[i];
                            Vector3 position = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
                            SharpDX.Color color = colorCursor.TryReadNext(out RenderWareFile.Color rawColor)
                                ? new SharpDX.Color(rawColor.R, rawColor.G, rawColor.B, rawColor.A)
                                : new SharpDX.Color(255, 255, 255, 255);
                            Vector2 texcoord = texCoordCursor.TryReadNext(out Vertex2 rawTexCoord)
                                ? new Vector2(rawTexCoord.X, rawTexCoord.Y)
                                : Vector2.Zero;
                            Vector3 normal = normalCursor.TryReadNext(out Vertex3 rawNormal)
                                ? RenderWareTriangleHelpers.TransformNormal(new Vector3(rawNormal.X, rawNormal.Y, rawNormal.Z), transformMatrix)
                                : Vector3.Zero;

                            destination[outIndex++] = new VertexColoredTexturedNormalized(position, texcoord, color, normal, texcoord);
                            vertexListG.Add(position);
                        }
                    }
                }
            }
        }
        else
        {
            Vector3 lastPosition = default;
            bool previousWasRestartStart = false;

            for (int b = 0; b < batches.Count; b++)
            {
                List<Cluster> clusters = batches[b].Clusters;
                if (clusters == null)
                    continue;

                for (int c = 0; c < clusters.Count; c++)
                {
                    if (clusters[c] is Cluster<Vertex4> v4Cluster &&
                        v4Cluster.entryList is { Count: > 0 } entries)
                    {
                        for (int i = 0; i < entries.Count; i++)
                        {
                            Vertex4 v = entries[i];
                            Vector3 position = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
                            SharpDX.Color color = colorCursor.TryReadNext(out RenderWareFile.Color rawColor)
                                ? new SharpDX.Color(rawColor.R * 2, rawColor.G * 2, rawColor.B * 2, rawColor.A * 2)
                                : new SharpDX.Color(255, 255, 255, 255);
                            Vector2 texcoord = texCoordCursor.TryReadNext(out Vertex2 rawTexCoord)
                                ? new Vector2(rawTexCoord.X, rawTexCoord.Y)
                                : Vector2.Zero;
                            Vector3 normal = normalCursor.TryReadNext(out Vertex3 rawNormal)
                                ? RenderWareTriangleHelpers.TransformNormal(new Vector3(rawNormal.X, rawNormal.Y, rawNormal.Z), transformMatrix)
                                : Vector3.Zero;

                            var current = new VertexColoredTexturedNormalized(position, texcoord, color, normal, texcoord);
                            bool isRestartFlag = (v.W & 0xffff) == 0x8000;
                            bool startsNewStrip = isRestartFlag && !previousWasRestartStart;

                            if (startsNewStrip && outIndex != 0)
                            {
                                bool isOddLocalCount = (outIndex & 1) != 0;
                                VertexColoredTexturedNormalized last = destination[outIndex - 1];
                                destination[outIndex++] = last;
                                vertexListG.Add(lastPosition);
                                if (isOddLocalCount)
                                {
                                    destination[outIndex++] = last;
                                    vertexListG.Add(lastPosition);
                                }
                                destination[outIndex++] = current;
                                vertexListG.Add(position);
                            }

                            destination[outIndex++] = current;
                            vertexListG.Add(position);
                            lastPosition = position;
                            previousWasRestartStart = startsNewStrip;
                        }
                    }
                }
            }
        }

        if (outIndex > 0)
        {
            int triangleIndexOffset = triangleListOffset - vertexStart;
            RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
                triangleList,
                vertexListG,
                vertexStart,
                outIndex,
                triangleIndexOffset);

            triangleListOffset += outIndex;
        }
    }

    private static void DecodePS2HeadlessPositions(
        NativeDataPS2 nativeps2,
        in Ps2VertexCounts counts,
        Matrix transformMatrix,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset)
    {
        int outputVertexCount = counts.OutputVertexCount;
        if (outputVertexCount == 0)
            return;

        int vertexStart = vertexListG.Count;
        vertexListG.EnsureCapacity(vertexStart + outputVertexCount);
        if (outputVertexCount >= 3)
            triangleList.EnsureCapacity(triangleList.Count + (outputVertexCount - 2));

        List<Batch> batches = nativeps2.Batches;
        if (counts.V4Count == 0)
        {
            for (int b = 0; b < batches.Count; b++)
            {
                List<Cluster> clusters = batches[b].Clusters;
                if (clusters == null)
                    continue;

                for (int c = 0; c < clusters.Count; c++)
                {
                    if (clusters[c] is Cluster<Vertex3> v3Cluster &&
                        v3Cluster.VIFCode4?.GetUnpackDataType() == DataType.V3_32 &&
                        v3Cluster.entryList is { Count: > 0 } entries)
                    {
                        for (int i = 0; i < entries.Count; i++)
                        {
                            Vertex3 v = entries[i];
                            vertexListG.Add(Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix));
                        }
                    }
                }
            }
        }
        else
        {
            Vector3 lastPosition = default;
            bool previousWasRestartStart = false;

            for (int b = 0; b < batches.Count; b++)
            {
                List<Cluster> clusters = batches[b].Clusters;
                if (clusters == null)
                    continue;

                for (int c = 0; c < clusters.Count; c++)
                {
                    if (clusters[c] is Cluster<Vertex4> v4Cluster &&
                        v4Cluster.entryList is { Count: > 0 } entries)
                    {
                        for (int i = 0; i < entries.Count; i++)
                        {
                            Vertex4 v = entries[i];
                            Vector3 position = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
                            bool isRestartFlag = (v.W & 0xffff) == 0x8000;
                            bool startsNewStrip = isRestartFlag && !previousWasRestartStart;
                            int localCount = vertexListG.Count - vertexStart;

                            if (startsNewStrip && localCount != 0)
                            {
                                vertexListG.Add(lastPosition);
                                if ((localCount & 1) != 0)
                                    vertexListG.Add(lastPosition);
                                vertexListG.Add(position);
                            }

                            vertexListG.Add(position);
                            lastPosition = position;
                            previousWasRestartStart = startsNewStrip;
                        }
                    }
                }
            }
        }

        int addedCount = vertexListG.Count - vertexStart;
        if (addedCount > 0)
        {
            int triangleIndexOffset = triangleListOffset - vertexStart;
            RenderWareTriangleHelpers.AppendNonDegenerateStripTriangles(
                triangleList,
                vertexListG,
                vertexStart,
                addedCount,
                triangleIndexOffset);

            triangleListOffset += addedCount;
        }
    }

    internal static void AddPS2NativeData(
        RenderWareGeometryBuilder builder,
        SharpDevice device,
        Extension_0003 extension,
        List<Material_0007> materialStream,
        Matrix transformMatrix,
        NativeDataPS2 nativeps2,
        RWSection geo)
    {
        Material_0007 material = RenderWareTriangleHelpers.GetMaterialAt(materialStream, 0, "PS2 native data");
        var model = builder.Model;
        int vertexStart = model.vertexListG.Count;
        int triangleStart = model.triangleList.Count;

        Ps2VertexCounts counts = CountVertices(nativeps2);

        if (device == null)
        {
            int headlessOffset = builder.TriangleListOffset;
            DecodePS2HeadlessPositions(
                nativeps2,
                in counts,
                transformMatrix,
                model.vertexListG,
                model.triangleList,
                ref headlessOffset);
            builder.TriangleListOffset = headlessOffset;

            RenderWareModelFile.AtomicBounds headlessBounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                vertexStart,
                model.vertexListG.Count - vertexStart,
                triangleStart,
                model.triangleList.Count - triangleStart);
            model.AddToMeshList(null, headlessBounds);
            return;
        }

        int outputVertexCount = counts.OutputVertexCount;
        if (outputVertexCount == 0)
        {
            RenderWareModelFile.AtomicBounds emptyBounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                vertexStart,
                0,
                triangleStart,
                0);
            model.AddToMeshList(null, emptyBounds);
            return;
        }

        var (useLights, usePrelight, modulateMaterialColor) = RenderWareSubSetFactory.GetRenderFlags(geo);

        var vertices = new VertexColoredTexturedNormalized[outputVertexCount];
        int triangleListOffset = builder.TriangleListOffset;
        DecodePS2NativeVerticesCore(
            nativeps2,
            in counts,
            transformMatrix,
            vertices.AsSpan(),
            model.vertexListG,
            model.triangleList,
            ref triangleListOffset);
        builder.TriangleListOffset = triangleListOffset;

        List<SharpSubSet> subSetList = new List<SharpSubSet>(1)
        {
            RenderWareSubSetFactory.CreateSubSet(
                startIndex: 0,
                indexCount: vertices.Length,
                material,
                builder.TextureProvider,
                modulateMaterialColor,
                requireTextureForColor: geo is World_000B,
                enablePrelight: usePrelight,
                enableLights: useLights,
                useMaterialSurfaceMultipliers: true,
                includeLightmap: false)
        };

        RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
            model.vertexListG,
            vertexStart,
            model.vertexListG.Count - vertexStart,
            triangleStart,
            model.triangleList.Count - triangleStart);

        model.AddToMeshList(SharpMesh.Create(device, vertices, subSetList), bounds);
    }
}
