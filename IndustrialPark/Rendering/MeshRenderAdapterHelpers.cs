using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace IndustrialPark.Rendering;

/// <summary>
/// Shared static mesh geometry validation, DTRK UV seam splitting, and GPU upload/release helpers
/// used by both legacy (<see cref="NgmsRenderAdapter"/>, <see cref="GrsmRenderAdapter"/>, <see cref="DtrkRenderAdapter"/>)
/// and EvilHop (<see cref="EvilHopNgmsRenderAdapter"/>, <see cref="EvilHopGrsmRenderAdapter"/>, <see cref="EvilHopDtrkRenderAdapter"/>)
/// mesh render adapters.
/// </summary>
internal static class MeshRenderAdapterHelpers
{
    public static bool IsTriangleInRange(int a, int b, int c, int vertexCount) =>
        (uint)a < (uint)vertexCount &&
        (uint)b < (uint)vertexCount &&
        (uint)c < (uint)vertexCount;

    public static bool TryAppendTriangleIndices(
        List<int> indices,
        int offset,
        int a,
        int b,
        int c,
        int vertexCount)
    {
        if (!IsTriangleInRange(a, b, c, vertexCount))
            return false;

        indices.Add(offset + a);
        indices.Add(offset + b);
        indices.Add(offset + c);
        return true;
    }

    public static int ResolveDtrkCornerVertex(
        List<VertexColoredTextured> verticesCT,
        ushort vertexIndex,
        float u,
        float vCoord)
    {
        var v = verticesCT[vertexIndex];
        if (v.Color.A == 0)
        {
            v.TextureCoordinate.X = u;
            v.TextureCoordinate.Y = vCoord;
            v.Color.A = 255;
            verticesCT[vertexIndex] = v;
            return vertexIndex;
        }

        if (v.TextureCoordinate.X != u || v.TextureCoordinate.Y != vCoord)
        {
            v.TextureCoordinate.X = u;
            v.TextureCoordinate.Y = vCoord;
            int splitIndex = verticesCT.Count;
            verticesCT.Add(v);
            return splitIndex;
        }

        return vertexIndex;
    }

    public static void TrackCurrentMeshIfUnset(
        ref GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId,
        GpuResourceRegistry fallbackRegistry = null)
    {
        gpuResources ??= fallbackRegistry;
        if (Volatile.Read(ref registeredMesh) == null)
            Volatile.Write(ref registeredMesh, gpuResources?.PeekMesh(assetId));
    }

    public static void ReleaseOwnedMesh(
        GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId)
    {
        var ownedMesh = Interlocked.Exchange(ref registeredMesh, null);
        if (ownedMesh != null)
            gpuResources?.ReleaseMeshIfMatches(assetId, ownedMesh);
    }

    public static bool IsOwnedMeshRegistered(
        GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId)
    {
        var ownedMesh = Volatile.Read(ref registeredMesh);
        return ownedMesh != null && ReferenceEquals(gpuResources?.PeekMesh(assetId), ownedMesh);
    }

    public static void UploadOrReleaseTriangleListMesh(
        SharpRenderer renderer,
        ref GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId,
        List<VertexColoredTextured> vertices,
        List<int> indices,
        ShaderResourceView texture)
    {
        UploadOrReleaseTriangleListMesh(
            renderer,
            ref gpuResources,
            ref registeredMesh,
            assetId,
            vertices != null ? CollectionsMarshal.AsSpan(vertices) : ReadOnlySpan<VertexColoredTextured>.Empty,
            indices != null ? CollectionsMarshal.AsSpan(indices) : ReadOnlySpan<int>.Empty,
            texture);
    }

    public static void UploadOrReleaseTriangleListMesh(
        SharpRenderer renderer,
        ref GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId,
        VertexColoredTextured[] vertices,
        int[] indices,
        ShaderResourceView texture)
    {
        UploadOrReleaseTriangleListMesh(
            renderer,
            ref gpuResources,
            ref registeredMesh,
            assetId,
            vertices != null ? vertices.AsSpan() : ReadOnlySpan<VertexColoredTextured>.Empty,
            indices != null ? indices.AsSpan() : ReadOnlySpan<int>.Empty,
            texture);
    }

    public static void UploadOrReleaseTriangleListMesh(
        SharpRenderer renderer,
        ref GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId,
        ReadOnlySpan<VertexColoredTextured> vertices,
        ReadOnlySpan<int> indices,
        ShaderResourceView texture)
    {
        if (renderer?.device == null)
            return;

        gpuResources = renderer.GpuResources ?? gpuResources;
        if (!indices.IsEmpty && !vertices.IsEmpty)
        {
            var mesh = SharpMesh.Create(
                renderer.device,
                vertices,
                indices,
                new List<SharpSubSet> { new SharpSubSet(0, indices.Length, texture) },
                SharpDX.Direct3D.PrimitiveTopology.TriangleList);
            renderer.GpuResources.SetMesh(assetId, mesh);
            Volatile.Write(ref registeredMesh, mesh);
        }
        else
        {
            ReleaseOwnedMesh(gpuResources, ref registeredMesh, assetId);
        }
    }

    public static void UploadOrReleaseTriangleListMesh(
        SharpRenderer renderer,
        ref GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId,
        List<VertexColoredTextured> vertices,
        List<PickingTriangle> triangles,
        ShaderResourceView texture)
    {
        UploadOrReleaseTriangleListMesh(
            renderer,
            ref gpuResources,
            ref registeredMesh,
            assetId,
            vertices != null ? CollectionsMarshal.AsSpan(vertices) : ReadOnlySpan<VertexColoredTextured>.Empty,
            triangles != null ? CollectionsMarshal.AsSpan(triangles) : ReadOnlySpan<PickingTriangle>.Empty,
            texture);
    }

    public static void UploadOrReleaseTriangleListMesh(
        SharpRenderer renderer,
        ref GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId,
        ReadOnlySpan<VertexColoredTextured> vertices,
        ReadOnlySpan<PickingTriangle> triangles,
        ShaderResourceView texture)
    {
        if (renderer?.device == null)
            return;

        if (!triangles.IsEmpty && !vertices.IsEmpty)
        {
            int indexCount = checked(triangles.Length * 3);
            int[] indices = ArrayPool<int>.Shared.Rent(indexCount);
            try
            {
                int writeIndex = 0;
                for (int i = 0; i < triangles.Length; i++)
                {
                    var t = triangles[i];
                    indices[writeIndex++] = t.Vertex1;
                    indices[writeIndex++] = t.Vertex2;
                    indices[writeIndex++] = t.Vertex3;
                }

                UploadOrReleaseTriangleListMesh(
                    renderer,
                    ref gpuResources,
                    ref registeredMesh,
                    assetId,
                    vertices,
                    indices.AsSpan(0, indexCount),
                    texture);
            }
            finally
            {
                ArrayPool<int>.Shared.Return(indices);
            }
        }
        else
        {
            UploadOrReleaseTriangleListMesh(
                renderer,
                ref gpuResources,
                ref registeredMesh,
                assetId,
                vertices,
                ReadOnlySpan<int>.Empty,
                texture);
        }
    }

    public static void UploadOrReleaseTriangleListMesh(
        SharpRenderer renderer,
        ref GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId,
        List<VertexColoredTextured> vertices,
        List<Triangle> triangles,
        ShaderResourceView texture)
    {
        UploadOrReleaseTriangleListMesh(
            renderer,
            ref gpuResources,
            ref registeredMesh,
            assetId,
            vertices != null ? CollectionsMarshal.AsSpan(vertices) : ReadOnlySpan<VertexColoredTextured>.Empty,
            triangles,
            texture);
    }

    public static void UploadOrReleaseTriangleListMesh(
        SharpRenderer renderer,
        ref GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId,
        VertexColoredTextured[] vertices,
        List<Triangle> triangles,
        ShaderResourceView texture)
    {
        UploadOrReleaseTriangleListMesh(
            renderer,
            ref gpuResources,
            ref registeredMesh,
            assetId,
            vertices != null ? vertices.AsSpan() : ReadOnlySpan<VertexColoredTextured>.Empty,
            triangles,
            texture);
    }

    public static void UploadOrReleaseTriangleListMesh(
        SharpRenderer renderer,
        ref GpuResourceRegistry gpuResources,
        ref SharpMesh registeredMesh,
        uint assetId,
        ReadOnlySpan<VertexColoredTextured> vertices,
        List<Triangle> triangles,
        ShaderResourceView texture)
    {
        if (renderer?.device == null)
            return;

        gpuResources = renderer.GpuResources ?? gpuResources;
        if (triangles != null && triangles.Count > 0 && !vertices.IsEmpty)
        {
            int indexCount = checked(triangles.Count * 3);
            int[] indices = ArrayPool<int>.Shared.Rent(indexCount);
            try
            {
                int writeIndex = 0;
                for (int i = 0; i < triangles.Count; i++)
                {
                    var t = triangles[i];
                    indices[writeIndex++] = t.vertex1;
                    indices[writeIndex++] = t.vertex2;
                    indices[writeIndex++] = t.vertex3;
                }

                var mesh = SharpMesh.Create(
                    renderer.device,
                    vertices,
                    indices.AsSpan(0, indexCount),
                    new List<SharpSubSet> { new SharpSubSet(0, indexCount, texture) },
                    SharpDX.Direct3D.PrimitiveTopology.TriangleList);
                renderer.GpuResources.SetMesh(assetId, mesh);
                Volatile.Write(ref registeredMesh, mesh);
            }
            finally
            {
                ArrayPool<int>.Shared.Return(indices);
            }
        }
        else
        {
            ReleaseOwnedMesh(gpuResources, ref registeredMesh, assetId);
        }
    }

    public static void DrawTintedTransparentMesh(
        SharpRenderer renderer,
        SharpMesh mesh,
        bool isSelected,
        float? alphaOverride = null,
        bool useOverlay = false)
    {
        if (renderer?.device == null || mesh == null)
            return;

        var renderData = new RenderData.UvAnimRenderData
        {
            worldViewProjection = renderer.viewProjection,
            UvAnimOffset = Vector4.Zero,
            Color = isSelected ? renderer.selectedObjectColor : Vector4.One
        };
        if (alphaOverride.HasValue)
            renderData.Color.W = alphaOverride.Value;

        renderer.UpdateTintedBuffer(in renderData);
        renderer.device.SetVertexShaderConstantBuffer(renderer.tintedBuffer.Buffer);
        renderer.tintedShader.Apply();

        renderer.device.SetCullModeNone();
        renderer.device.ApplyRasterState();
        renderer.device.SetDefaultDepthState();
        renderer.device.SetDefaultSamplerState();
        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.UpdateAllStates();

        if (useOverlay)
            renderer.device.DrawOverlayMesh(mesh, renderer.WireframeWidgets && !renderer.isDrawingSelectionMask && !isSelected);
        else
            DrawSingleSubsetMesh(mesh, renderer.device);
    }

    public static void DrawSingleSubsetMesh(SharpMesh mesh, SharpDevice device) =>
        DrawSingleSubsetMesh(
            mesh,
            device,
            static (m, d) => m.Begin(d),
            static (m, d, subset) => m.Draw(d, subset));

    internal static void DrawSingleSubsetMesh(
        SharpMesh mesh,
        SharpDevice device,
        Action<SharpMesh, SharpDevice> begin,
        Action<SharpMesh, SharpDevice, int> drawSubset)
    {
        if (mesh == null || device == null || mesh.SubSets == null || mesh.SubSets.Count == 0)
            return;

        begin(mesh, device);
        drawSubset(mesh, device, 0);
    }
}
