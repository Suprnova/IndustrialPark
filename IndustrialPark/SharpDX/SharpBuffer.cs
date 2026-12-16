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
    private DataStream _dataStream;
    private readonly int _dataSize;

    public Buffer Buffer
    {
        get { return _buffer; }
    }

    public ConstantBuffer(Device device)
    {
        _device = device;

        _dataSize = Unsafe.SizeOf<T>();
        int bufferSize = (_dataSize + 15) & ~15;

        _buffer = new Buffer(device, new BufferDescription
        {
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ConstantBuffer,
            SizeInBytes = bufferSize,
            CpuAccessFlags = CpuAccessFlags.None,
            OptionFlags = ResourceOptionFlags.None,
            StructureByteStride = 0
        });

        _dataStream = new DataStream(bufferSize, true, true);
    }

    public void UpdateValue(in T value)
    {
        ObjectDisposedException.ThrowIf(_buffer == null || _dataStream == null, this);

        Utilities.Write(_dataStream.DataPointer, ref Unsafe.AsRef(in value));

        var dataBox = new DataBox(_dataStream.DataPointer, 0, 0);
        _device.ImmediateContext.UpdateSubresource(dataBox, _buffer, 0);
    }

    public void Dispose()
    {
        Utilities.Dispose(ref _dataStream);
        Utilities.Dispose(ref _buffer);
    }
}
