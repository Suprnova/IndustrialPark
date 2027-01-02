using SharpDX.Direct3D11;
using SharpDX;
using System;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Rendering;

using Buffer = SharpDX.Direct3D11.Buffer;
public class ConstantBuffer<T> : IDisposable where T : unmanaged
{
    private readonly DeviceContext _immediateContext;
    private Buffer _buffer;
    private readonly int _dataSize;

    public Buffer Buffer
    {
        get { return _buffer; }
    }

    internal static BufferDescription CreateBufferDescription(int dataSize)
    {
        int bufferSize = (dataSize + 15) & ~15;
        return new BufferDescription
        {
            Usage = ResourceUsage.Dynamic,
            BindFlags = BindFlags.ConstantBuffer,
            SizeInBytes = bufferSize,
            CpuAccessFlags = CpuAccessFlags.Write,
            OptionFlags = ResourceOptionFlags.None,
            StructureByteStride = 0
        };
    }

    public ConstantBuffer(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _immediateContext = device.ImmediateContext;
        _dataSize = Unsafe.SizeOf<T>();
        _buffer = new Buffer(device, CreateBufferDescription(_dataSize));
    }

    internal ConstantBuffer(Buffer buffer)
    {
        _buffer = buffer;
        _dataSize = Unsafe.SizeOf<T>();
    }

    public void UpdateValue(in T value)
    {
        ObjectDisposedException.ThrowIf(_buffer == null, this);

        DataBox dataBox = _immediateContext.MapSubresource(_buffer, 0, MapMode.WriteDiscard, MapFlags.None);
        try
        {
            Utilities.Write(dataBox.DataPointer, ref Unsafe.AsRef(in value));
        }
        finally
        {
            _immediateContext.UnmapSubresource(_buffer, 0);
        }
    }

    public void Dispose()
    {
        Utilities.Dispose(ref _buffer);
    }
}
