using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Buffer11 = SharpDX.Direct3D11.Buffer;

namespace IndustrialPark.Rendering;

public class SharpMesh : IDisposable
{
    private Buffer11 VertexBuffer;
    private Buffer11 IndexBuffer;
    private int VertexSize;
    public List<SharpSubSet> SubSets { get; private set; }
    private int IndexCount;
    private PrimitiveTopology primitiveTopology;

    private bool isTriStrip = false;
#if DEBUG
    public int VerticesAmount = 0;
#endif

    public void Draw(SharpDevice Device)
    {
        Device.SetPrimitiveTopology(primitiveTopology);
        Device.SetVertexBuffer(VertexBuffer, VertexSize, 0);
        Device.SetIndexBuffer(IndexBuffer, Format.R32_UInt, 0);
        if (Device.TestDrawCallback != null)
        {
            Device.TestDrawCallback(this, 0);
            return;
        }
        Device.DeviceContext.DrawIndexed(IndexCount, 0, 0);
#if DEBUG
        SharpRenderer.TotalVerticesDrawn += VerticesAmount;
        SharpRenderer.TotalDrawCalls++;
#endif
    }

    // indexed with subsets
    public static SharpMesh Create<VType>(SharpDevice device, VType[] vertices, int[] indices, List<SharpSubSet> SubSets, PrimitiveTopology topology = PrimitiveTopology.TriangleList) where VType : struct
    {
        return CreateIndexed(device, vertices, indices, SubSets, 0, topology);
    }

    // indexed with subsets (span)
    public static SharpMesh Create<VType>(SharpDevice device, ReadOnlySpan<VType> vertices, ReadOnlySpan<int> indices, List<SharpSubSet> SubSets, PrimitiveTopology topology = PrimitiveTopology.TriangleList) where VType : struct
    {
        return CreateIndexed(device, vertices, indices, SubSets, 0, topology);
    }

    // unindexed with subsets
    public static SharpMesh Create<VType>(SharpDevice device, VType[] vertices, List<SharpSubSet> SubSets, PrimitiveTopology topology = PrimitiveTopology.TriangleStrip) where VType : struct
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(vertices);
        if (vertices.Length == 0)
            throw new ArgumentException("Vertex array must not be empty.", nameof(vertices));

        return new SharpMesh()
        {
#if DEBUG
            VerticesAmount = vertices.Length,
#endif
            VertexBuffer = Buffer11.Create<VType>(device.Device, BindFlags.VertexBuffer, vertices),
            IndexBuffer = null,
            isTriStrip = true,
            VertexSize = Utilities.SizeOf<VType>(),
            SubSets = SubSets,
            IndexCount = 0,
            primitiveTopology = topology
        };
    }

    // unindexed with subsets (span)
    public static SharpMesh Create<VType>(SharpDevice device, ReadOnlySpan<VType> vertices, List<SharpSubSet> SubSets, PrimitiveTopology topology = PrimitiveTopology.TriangleStrip) where VType : struct
    {
        ArgumentNullException.ThrowIfNull(device);
        if (vertices.IsEmpty)
            throw new ArgumentException("Vertex span must not be empty.", nameof(vertices));

        int vertexSize = Utilities.SizeOf<VType>();
        return new SharpMesh()
        {
#if DEBUG
            VerticesAmount = vertices.Length,
#endif
            VertexBuffer = Buffer11.Create(device.Device, BindFlags.VertexBuffer, ref MemoryMarshal.GetReference(vertices), checked(vertices.Length * vertexSize)),
            IndexBuffer = null,
            isTriStrip = true,
            VertexSize = vertexSize,
            SubSets = SubSets,
            IndexCount = 0,
            primitiveTopology = topology
        };
    }

    // indexed without subsets
    public static SharpMesh Create<VType>(SharpDevice device, VType[] vertices, int[] indices, PrimitiveTopology topology = PrimitiveTopology.TriangleList) where VType : struct
    {
        return CreateIndexed(device, vertices, indices, null, indices?.Length ?? 0, topology);
    }

    // indexed without subsets (span)
    public static SharpMesh Create<VType>(SharpDevice device, ReadOnlySpan<VType> vertices, ReadOnlySpan<int> indices, PrimitiveTopology topology = PrimitiveTopology.TriangleList) where VType : struct
    {
        return CreateIndexed(device, vertices, indices, null, indices.Length, topology);
    }

    private static SharpMesh CreateIndexed<VType>(SharpDevice device, VType[] vertices, int[] indices,
        List<SharpSubSet> subSets, int indexCount, PrimitiveTopology topology) where VType : struct
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(indices);
        if (vertices.Length == 0)
            throw new ArgumentException("Vertex array must not be empty.", nameof(vertices));
        if (indices.Length == 0)
            throw new ArgumentException("Index array must not be empty.", nameof(indices));

        var mesh = new SharpMesh
        {
#if DEBUG
            VerticesAmount = vertices.Length,
#endif
            VertexSize = Utilities.SizeOf<VType>(),
            SubSets = subSets,
            IndexCount = indexCount,
            primitiveTopology = topology,
        };
        try
        {
            mesh.VertexBuffer = Buffer11.Create(device.Device, BindFlags.VertexBuffer, vertices);
            mesh.IndexBuffer = Buffer11.Create(device.Device, BindFlags.IndexBuffer, indices);
            return mesh;
        }
        catch
        {
            mesh.Dispose();
            throw;
        }
    }

    private static SharpMesh CreateIndexed<VType>(SharpDevice device, ReadOnlySpan<VType> vertices, ReadOnlySpan<int> indices,
        List<SharpSubSet> subSets, int indexCount, PrimitiveTopology topology) where VType : struct
    {
        ArgumentNullException.ThrowIfNull(device);
        if (vertices.IsEmpty)
            throw new ArgumentException("Vertex span must not be empty.", nameof(vertices));
        if (indices.IsEmpty)
            throw new ArgumentException("Index span must not be empty.", nameof(indices));

        int vertexSize = Utilities.SizeOf<VType>();
        var mesh = new SharpMesh
        {
#if DEBUG
            VerticesAmount = vertices.Length,
#endif
            VertexSize = vertexSize,
            SubSets = subSets,
            IndexCount = indexCount,
            primitiveTopology = topology,
        };
        try
        {
            mesh.VertexBuffer = Buffer11.Create(device.Device, BindFlags.VertexBuffer, ref MemoryMarshal.GetReference(vertices), checked(vertices.Length * vertexSize));
            mesh.IndexBuffer = Buffer11.Create(device.Device, BindFlags.IndexBuffer, ref MemoryMarshal.GetReference(indices), checked(indices.Length * sizeof(int)));
            return mesh;
        }
        catch
        {
            mesh.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Set all buffer and topology property to speed up rendering
    /// </summary>
    public void Begin(SharpDevice Device)
    {
        Device.SetPrimitiveTopology(primitiveTopology);
        Device.SetVertexBuffer(VertexBuffer, VertexSize, 0);
        Device.SetIndexBuffer(IndexBuffer, Format.R32_UInt, 0);
    }

    public void Draw(SharpDevice Device, int subset, ShaderResourceView defaultTexture = null)
    {
        ShaderResourceView diffuseMap = SubSets[subset].DiffuseMap;
        ShaderResourceView resource = Device.RenderTextures && diffuseMap != null && !diffuseMap.IsDisposed
            ? diffuseMap
            : (defaultTexture ?? Device.WhiteDefault);
        Device.SetPixelShaderResource(0, resource);
        if (Device.TestDrawCallback != null)
        {
            Device.TestDrawCallback(this, subset);
            return;
        }
        if (isTriStrip)
            Device.DeviceContext.Draw(SubSets[subset].IndexCount, SubSets[subset].StartIndex);
        else
            Device.DeviceContext.DrawIndexed(SubSets[subset].IndexCount, SubSets[subset].StartIndex, 0);
#if DEBUG
        SharpRenderer.TotalDrawCalls++;
#endif
    }

    public void DrawPoints(SharpDevice Device, int count = int.MaxValue)
    {
        Device.SetPrimitiveTopology(PrimitiveTopology.PointList);
        Device.SetVertexBuffer(VertexBuffer, VertexSize, 0);
        Device.SetIndexBuffer(IndexBuffer, Format.R32_UInt, 0);
        Device.DeviceContext.DrawIndexed(Math.Min(count, SubSets[0].IndexCount), 0, 0);
#if DEBUG
        SharpRenderer.TotalDrawCalls++;
#endif
    }

    public void Dispose()
    {
        Utilities.Dispose(ref VertexBuffer);
        Utilities.Dispose(ref IndexBuffer);
    }
}