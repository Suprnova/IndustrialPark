using IndustrialPark.Archives;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Xunit;

namespace IndustrialParkTest.Rendering;

public class TextureIOHelperTests
{
    private static byte[] CreateExpectedBgraPixels(int width, int height)
    {
        byte[] expected = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = (y * width + x) * 4;
                expected[offset + 0] = (byte)((x * 17 + y * 31 + 1) & 0xFF); // B
                expected[offset + 1] = (byte)((x * 23 + y * 43 + 2) & 0xFF); // G
                expected[offset + 2] = (byte)((x * 29 + y * 59 + 3) & 0xFF); // R
                expected[offset + 3] = (byte)((x * 37 + y * 71 + 4) & 0xFF); // A
            }
        }

        return expected;
    }

    private static byte[] CreateStridedBuffer(byte[] topDownPixels, int width, int height, int stride, byte paddingByte = 0xCC)
    {
        int rowBytes = width * 4;
        int absStride = Math.Abs(stride);
        byte[] buffer = new byte[height * absStride];
        Array.Fill(buffer, paddingByte);

        for (int y = 0; y < height; y++)
        {
            int dstRow = stride > 0 ? y : (height - 1 - y);
            Buffer.BlockCopy(topDownPixels, y * rowBytes, buffer, dstRow * absStride, rowBytes);
        }

        return buffer;
    }

    [Fact]
    public void PackBgra32Scanlines_TightStride_PreservesBgraByteOrder()
    {
        const int width = 3;
        const int height = 2;
        byte[] source =
        [
            // Row 0: (B,G,R,A) for x=0,1,2
            0x11, 0x22, 0x33, 0x44,  0x55, 0x66, 0x77, 0x88,  0x99, 0xAA, 0xBB, 0xCC,
            // Row 1: (B,G,R,A) for x=0,1,2
            0x10, 0x20, 0x30, 0x40,  0x50, 0x60, 0x70, 0x80,  0x90, 0xA0, 0xB0, 0xC0,
        ];

        byte[] result = TextureIOHelper.PackBgra32Scanlines(source, width, height, width * 4);

        Assert.Equal(source, result);
        Assert.NotSame(source, result);
    }

    [Fact]
    public void PackBgra32Scanlines_PaddedPositiveStride_StripsRowPadding()
    {
        const int width = 5;
        const int height = 4;
        int stride = width * 4 + 12;
        byte[] expected = CreateExpectedBgraPixels(width, height);
        byte[] source = CreateStridedBuffer(expected, width, height, stride, paddingByte: 0xEE);

        byte[] result = TextureIOHelper.PackBgra32Scanlines(source, width, height, stride);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void PackBgra32Scanlines_NegativeBottomUpStride_ReordersRowsTopDown(int rowPadding)
    {
        const int width = 4;
        const int height = 3;
        int stride = -(width * 4 + rowPadding);
        byte[] expected = CreateExpectedBgraPixels(width, height);
        byte[] source = CreateStridedBuffer(expected, width, height, stride, paddingByte: 0xDD);

        byte[] result = TextureIOHelper.PackBgra32Scanlines(source, width, height, stride);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void PackBgra32Scanlines_EdgeAndInvalidArguments_HandledCorrectly()
    {
        Assert.Empty(TextureIOHelper.PackBgra32Scanlines(ReadOnlySpan<byte>.Empty, 0, 4, 0));
        Assert.Empty(TextureIOHelper.PackBgra32Scanlines(ReadOnlySpan<byte>.Empty, 4, 0, 16));

        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.PackBgra32Scanlines(new byte[16], -1, 1, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.PackBgra32Scanlines(new byte[16], 1, -1, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.PackBgra32Scanlines(new byte[16], 2, 2, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.PackBgra32Scanlines(new byte[16], 2, 2, -4));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.PackBgra32Scanlines(new byte[16], 2, 2, int.MinValue));
        Assert.Throws<ArgumentException>(() => TextureIOHelper.PackBgra32Scanlines(new byte[12], 2, 2, 8));
    }

    [Fact]
    public void CopyBgra32Scanlines_TightStride_CopiesFromPinnedBuffer()
    {
        const int width = 6;
        const int height = 5;
        int stride = width * 4;
        byte[] expected = CreateExpectedBgraPixels(width, height);
        CancellationToken ct = TestContext.Current.CancellationToken;

        GCHandle handle = GCHandle.Alloc(expected, GCHandleType.Pinned);
        try
        {
            byte[] result = TextureIOHelper.CopyBgra32Scanlines(handle.AddrOfPinnedObject(), width, height, stride, ct);
            Assert.Equal(expected, result);
            Assert.NotSame(expected, result);
        }
        finally
        {
            handle.Free();
        }
    }

    [Fact]
    public void CopyBgra32Scanlines_PaddedPositiveStride_StripsRowPadding()
    {
        const int width = 7;
        const int height = 5;
        int stride = width * 4 + 16;
        byte[] expected = CreateExpectedBgraPixels(width, height);
        byte[] source = CreateStridedBuffer(expected, width, height, stride, paddingByte: 0xAA);
        CancellationToken ct = TestContext.Current.CancellationToken;

        GCHandle handle = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            byte[] result = TextureIOHelper.CopyBgra32Scanlines(handle.AddrOfPinnedObject(), width, height, stride, ct);
            Assert.Equal(expected, result);
        }
        finally
        {
            handle.Free();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    public void CopyBgra32Scanlines_NegativeBottomUpStride_ReordersRowsTopDown(int rowPadding)
    {
        const int width = 5;
        const int height = 4;
        int absStride = width * 4 + rowPadding;
        int stride = -absStride;
        byte[] expected = CreateExpectedBgraPixels(width, height);
        byte[] source = CreateStridedBuffer(expected, width, height, stride, paddingByte: 0xBB);
        CancellationToken ct = TestContext.Current.CancellationToken;

        GCHandle handle = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            // For bottom-up DIBs, GDI+ BitmapData.Scan0 points to the first (top) row at the end of the buffer.
            IntPtr scan0 = IntPtr.Add(handle.AddrOfPinnedObject(), (height - 1) * absStride);
            byte[] result = TextureIOHelper.CopyBgra32Scanlines(scan0, width, height, stride, ct);
            Assert.Equal(expected, result);
        }
        finally
        {
            handle.Free();
        }
    }

    [Fact]
    public void CopyBgra32Scanlines_EdgeAndInvalidArguments_HandledCorrectly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Assert.Empty(TextureIOHelper.CopyBgra32Scanlines(IntPtr.Zero, 0, 4, 0, ct));
        Assert.Empty(TextureIOHelper.CopyBgra32Scanlines(IntPtr.Zero, 4, 0, 16, ct));

        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.CopyBgra32Scanlines(new IntPtr(1), -1, 1, 4, ct));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.CopyBgra32Scanlines(new IntPtr(1), 1, -1, 4, ct));
        Assert.Throws<ArgumentException>(() => TextureIOHelper.CopyBgra32Scanlines(IntPtr.Zero, 2, 2, 8, ct));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.CopyBgra32Scanlines(new IntPtr(1), 2, 2, 4, ct));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.CopyBgra32Scanlines(new IntPtr(1), 2, 2, -4, ct));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextureIOHelper.CopyBgra32Scanlines(new IntPtr(1), 2, 2, int.MinValue, ct));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    public void CopyBgra32Scanlines_CancelledToken_ThrowsOperationCanceledException(int rowPadding)
    {
        const int width = 8;
        const int height = 4;
        int stride = width * 4 + rowPadding;
        byte[] source = new byte[height * stride];

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        GCHandle handle = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                TextureIOHelper.CopyBgra32Scanlines(handle.AddrOfPinnedObject(), width, height, stride, cts.Token));
        }
        finally
        {
            handle.Free();
        }
    }

    [Theory]
    [Trait("Category", "Allocation")]
    [InlineData(0)]
    [InlineData(16)]
    public void PackBgra32Scanlines_AllocatesSingleOutputBufferPerTexture(int rowPadding)
    {
        const int width = 256;
        const int height = 256;
        int stride = width * 4 + rowPadding;
        int expectedBytes = width * height * 4;
        byte[] source = new byte[height * stride];

        // Warm up JIT before measuring allocations.
        for (int i = 0; i < 8; i++)
            _ = TextureIOHelper.PackBgra32Scanlines(source, width, height, stride);

        long minAllocated = MeasureMinAllocatedBytes(() =>
        {
            byte[] output = TextureIOHelper.PackBgra32Scanlines(source, width, height, stride);
            Assert.Equal(expectedBytes, output.Length);
        });

        Assert.InRange(minAllocated, expectedBytes, expectedBytes + 4096);
    }

    [Theory]
    [Trait("Category", "Allocation")]
    [InlineData(0)]
    [InlineData(16)]
    public void CopyBgra32Scanlines_AllocatesSingleOutputBufferPerTexture(int rowPadding)
    {
        const int width = 256;
        const int height = 256;
        int stride = width * 4 + rowPadding;
        int expectedBytes = width * height * 4;
        byte[] source = new byte[height * stride];
        CancellationToken ct = TestContext.Current.CancellationToken;

        GCHandle handle = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            IntPtr scan0 = handle.AddrOfPinnedObject();

            // Warm up JIT before measuring allocations.
            for (int i = 0; i < 8; i++)
                _ = TextureIOHelper.CopyBgra32Scanlines(scan0, width, height, stride, ct);

            long minAllocated = MeasureMinAllocatedBytes(() =>
            {
                byte[] output = TextureIOHelper.CopyBgra32Scanlines(scan0, width, height, stride, ct);
                Assert.Equal(expectedBytes, output.Length);
            });

            Assert.InRange(minAllocated, expectedBytes, expectedBytes + 4096);
        }
        finally
        {
            handle.Free();
        }
    }

    private static long MeasureMinAllocatedBytes(Action action, int measuredTrials = 8)
    {
        long minAllocated = long.MaxValue;
        for (int trial = 0; trial < measuredTrials; trial++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        return minAllocated;
    }
}
