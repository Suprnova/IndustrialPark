using SharpDX.Direct3D11;
using SharpDX;
using System;
using System.Runtime.CompilerServices;

namespace IndustrialPark;

using Buffer = SharpDX.Direct3D11.Buffer;
public class ConstantBuffer<T> : IDisposable where T : unmanaged
{
    private readonly Device _device;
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
        _device = device;
        _dataSize = Unsafe.SizeOf<T>();
        _buffer = new Buffer(device, CreateBufferDescription(_dataSize));
    }

    public void UpdateValue(in T value)
    {
        ObjectDisposedException.ThrowIf(_buffer == null, this);

        var context = _device.ImmediateContext;
        DataBox dataBox = context.MapSubresource(_buffer, 0, MapMode.WriteDiscard, MapFlags.None);
        try
        {
            Utilities.Write(dataBox.DataPointer, ref Unsafe.AsRef(in value));
        }
        finally
        {
            context.UnmapSubresource(_buffer, 0);
        }
    }

    public void Dispose()
    {
        Utilities.Dispose(ref _buffer);
    }
}
