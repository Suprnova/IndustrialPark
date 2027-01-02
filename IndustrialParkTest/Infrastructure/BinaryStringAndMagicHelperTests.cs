#nullable enable
using System;
using System.IO;
using System.Text;
using IndustrialPark;
using Xunit;
using IndustrialPark.Other;
using Endianness = IndustrialPark.Other.Endianness;

namespace IndustrialParkTest.Infrastructure;

public class BinaryStringAndMagicHelperTests
{
    private static readonly Encoding Encoding1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private static string BuildWindows1252Pattern(int length)
    {
        const string alphabet = "Caf\u00e9 \u20ac \u00f1 \u2014 0123456789ABCDEF";
        var chars = new char[length];
        for (int i = 0; i < length; i++)
            chars[i] = alphabet[i % alphabet.Length];
        return new string(chars);
    }

    private static long ExpectedManagedStringBytes(int length)
    {
        if (length == 0)
            return 0;

        // 64-bit .NET string layout: object header + MethodTable (16B) + length (4B) + (length + 1) * 2B, 8-byte aligned.
        long raw = (IntPtr.Size * 2) + sizeof(int) + ((long)(length + 1) * sizeof(char));
        long align = IntPtr.Size;
        return (raw + align - 1) & ~(align - 1);
    }

    [Theory]
    [InlineData(Endianness.Little, 0)]
    [InlineData(Endianness.Big, 0)]
    [InlineData(Endianness.Little, 1)]
    [InlineData(Endianness.Big, 1)]
    [InlineData(Endianness.Little, 32)]
    [InlineData(Endianness.Big, 32)]
    [InlineData(Endianness.Little, 255)]
    [InlineData(Endianness.Little, 256)]
    [InlineData(Endianness.Big, 256)]
    [InlineData(Endianness.Little, 257)]
    [InlineData(Endianness.Little, 512)]
    [InlineData(Endianness.Big, 512)]
    public void ReadString_And_WriteRawString_RoundTrip_AcrossStackAndPooledBoundaries(Endianness endianness, int length)
    {
        string expected = BuildWindows1252Pattern(length);

        byte[] writtenBytes;
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            writer.WriteRawString(expected);
            writtenBytes = writer.ToArray();
        }

        byte[] legacyBytes;
        using (var legacyWriter = new EndianBinaryWriter(endianness))
        {
            legacyWriter.Write(expected);
            legacyBytes = legacyWriter.ToArray();
        }

        Assert.Equal(legacyBytes, writtenBytes);
        Assert.Equal(Encoding1252.GetBytes(expected), writtenBytes);

        using var reader = EndianIO.CreateReader(writtenBytes, endianness);
        string actual = reader.ReadString(writtenBytes.Length);
        Assert.Equal(expected, actual);
        Assert.True(reader.IsEndOfStream());
    }

    [Fact]
    public void ReadString_ThrowsArgumentOutOfRangeException_OnNegativeLength()
    {
        using var reader = EndianIO.CreateReader([0x41, 0x42], Endianness.Little);
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.ReadString(-1));
    }

    [Theory]
    [InlineData(Endianness.Little, 16, 5)]
    [InlineData(Endianness.Big, 16, 5)]
    [InlineData(Endianness.Little, 512, 300)]
    [InlineData(Endianness.Big, 512, 0)]
    public void ReadString_MatchesPartialReadEofBehavior_OfBinaryReaderReadBytes(
        Endianness endianness,
        int requestedLength,
        int availableLength)
    {
        string source = BuildWindows1252Pattern(availableLength);
        byte[] bytes = Encoding1252.GetBytes(source);

        using var reader = EndianIO.CreateReader(bytes, endianness);
        string actual = reader.ReadString(requestedLength);

        Assert.Equal(source, actual);
        Assert.True(reader.IsEndOfStream());
    }

    [Theory]
    [InlineData(32)]
    [InlineData(256)]
    [InlineData(512)]
    public void ReadString_ReadsAllBytes_FromChunkedStream(int length)
    {
        string expected = BuildWindows1252Pattern(length);
        byte[] bytes = Encoding1252.GetBytes(expected);

        using var chunked = new ChunkedReadStream(bytes, maxChunkSize: 7);
        using var reader = EndianIO.CreateReader(chunked, Endianness.Little, leaveOpen: true);

        string actual = reader.ReadString(length);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(64 * 1024 * 1024)]
    public void ReadString_Seekable_OversizedLength_ClampsToRemainingBytes(int requestedLength)
    {
        byte[] payload = [(byte)'T', (byte)'E', (byte)'S', (byte)'T'];
        using var ms = new MemoryStream(payload);
        using var reader = EndianIO.CreateReader(ms, Endianness.Little, leaveOpen: true);

        Assert.Equal("TEST", reader.ReadString(requestedLength));
        Assert.True(reader.IsEndOfStream());
    }

    [Theory]
    [Trait("Category", "Allocation")]
    [InlineData(int.MaxValue)]
    [InlineData(64 * 1024 * 1024)]
    public void ReadString_Seekable_OversizedLength_ClampsToRemainingBytesWithBoundedAllocation(int requestedLength)
    {
        byte[] payload = [(byte)'T', (byte)'E', (byte)'S', (byte)'T'];
        using var ms = new MemoryStream(payload);
        using var reader = EndianIO.CreateReader(ms, Endianness.Little, leaveOpen: true);

        // Warm up JIT, encoding, and stream path before measuring allocations.
        for (int i = 0; i < 32; i++)
        {
            ms.Position = 0;
            Assert.Equal("TEST", reader.ReadString(requestedLength));
            Assert.True(reader.IsEndOfStream());
        }

        long minAllocated = long.MaxValue;
        for (int trial = 0; trial < 8; trial++)
        {
            ms.Position = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            string actual = reader.ReadString(requestedLength);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal("TEST", actual);
            Assert.True(reader.IsEndOfStream());
            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        Assert.InRange(minAllocated, 1, 4096);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(64 * 1024 * 1024)]
    public void ReadString_NonSeekable_OversizedLength_ReadsInBoundedChunks(int requestedLength)
    {
        byte[] payload = [(byte)'T', (byte)'E', (byte)'S', (byte)'T'];
        using var chunked = new ChunkedReadStream(payload, maxChunkSize: 2);
        using var reader = EndianIO.CreateReader(chunked, Endianness.Little, leaveOpen: true);

        Assert.Equal("TEST", reader.ReadString(requestedLength));
    }

    [Theory]
    [Trait("Category", "Allocation")]
    [InlineData(int.MaxValue)]
    [InlineData(64 * 1024 * 1024)]
    public void ReadString_NonSeekable_OversizedLength_ReadsInBoundedChunksWithBoundedAllocation(int requestedLength)
    {
        byte[] payload = [(byte)'T', (byte)'E', (byte)'S', (byte)'T'];

        // Warm up JIT, encoding, and ArrayPool bucket before measuring allocations.
        for (int i = 0; i < 32; i++)
        {
            using var warmupStream = new ChunkedReadStream(payload, maxChunkSize: 2);
            using var warmupReader = EndianIO.CreateReader(warmupStream, Endianness.Little, leaveOpen: true);
            Assert.Equal("TEST", warmupReader.ReadString(requestedLength));
        }

        long minAllocated = long.MaxValue;
        for (int trial = 0; trial < 8; trial++)
        {
            using var chunked = new ChunkedReadStream(payload, maxChunkSize: 2);
            using var reader = EndianIO.CreateReader(chunked, Endianness.Little, leaveOpen: true);

            long before = GC.GetAllocatedBytesForCurrentThread();
            string actual = reader.ReadString(requestedLength);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal("TEST", actual);
            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        // Upper bound stays far below 64 MiB while remaining resilient even if ArrayPool misses under CI load.
        Assert.InRange(minAllocated, 1, 128 * 1024);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(512)]
    [InlineData(int.MaxValue)]
    public void ReadString_Seekable_PositionPastLength_ReturnsEmpty(int requestedLength)
    {
        byte[] payload = [(byte)'T', (byte)'E', (byte)'S', (byte)'T'];
        using var ms = new MemoryStream(payload);
        ms.Position = payload.Length + 16;
        using var reader = EndianIO.CreateReader(ms, Endianness.Little, leaveOpen: true);

        string actual = reader.ReadString(requestedLength);
        Assert.Equal(string.Empty, actual);
        Assert.Equal(payload.Length + 16, ms.Position);
    }

    [Fact]
    public void ReadString_NonSeekable_EmptyStream_OversizedLength_ReturnsEmpty()
    {
        using var chunked = new ChunkedReadStream([], maxChunkSize: 7);
        using var reader = EndianIO.CreateReader(chunked, Endianness.Little, leaveOpen: true);

        string actual = reader.ReadString(int.MaxValue);
        Assert.Equal(string.Empty, actual);
    }

    [Theory]
    [InlineData(65536, 65536)]
    [InlineData(65536, int.MaxValue)]
    [InlineData(70000, 70000)]
    [InlineData(70000, int.MaxValue)]
    [InlineData(150000, 150000)]
    [InlineData(150000, int.MaxValue)]
    public void ReadString_NonSeekable_MultiChunkWindows1252_DecodesAcrossChunkBoundaries(
        int availableLength,
        int requestedLength)
    {
        string expected = BuildWindows1252Pattern(availableLength);
        byte[] bytes = Encoding1252.GetBytes(expected);

        using var chunked = new ChunkedReadStream(bytes, maxChunkSize: 4093);
        using var reader = EndianIO.CreateReader(chunked, Endianness.Little, leaveOpen: true);

        string actual = reader.ReadString(requestedLength);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void WriteRawString_ThrowsArgumentNullException_OnNullInput()
    {
        using var writer = EndianIO.CreateWriter(Endianness.Little);
        Assert.Throws<ArgumentNullException>(() => writer.WriteRawString(null!));
    }

    [Theory]
    [InlineData(Endianness.Little, "PORT")]
    [InlineData(Endianness.Big, "PORT")]
    [InlineData(Endianness.Little, "SKB1")]
    [InlineData(Endianness.Big, "SKB1")]
    public void WriteMagic_MatchesLegacyEndianBinaryWriter_ForAscii(Endianness endianness, string magic)
    {
        byte[] legacyBytes;
        using (var legacyWriter = new EndianBinaryWriter(endianness))
        {
            legacyWriter.WriteMagic(magic);
            legacyBytes = legacyWriter.ToArray();
        }

        byte[] newBytes;
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            writer.WriteMagic(magic);
            newBytes = writer.ToArray();
        }

        Assert.Equal(legacyBytes, newBytes);
    }

    [Theory]
    [InlineData(Endianness.Little, "Caf\u00e9")]
    [InlineData(Endianness.Big, "Caf\u00e9")]
    [InlineData(Endianness.Little, "\u20acABC")]
    [InlineData(Endianness.Big, "\u20acABC")]
    public void WriteMagic_MatchesEndianWriterCharArrayWrite_ForNonAscii(Endianness endianness, string magic)
    {
        byte[] expectedBytes;
        using (var baselineWriter = EndianIO.CreateWriter(endianness))
        {
            char[] chars = magic.ToCharArray();
            if (endianness == Endianness.Big)
                Array.Reverse(chars);
            baselineWriter.Write(chars);
            expectedBytes = baselineWriter.ToArray();
        }

        byte[] actualBytes;
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            writer.WriteMagic(magic);
            actualBytes = writer.ToArray();
        }

        Assert.Equal(expectedBytes, actualBytes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABC")]
    [InlineData("ABCDE")]
    public void WriteMagic_ThrowsArgumentException_WhenNullOrLengthNotFour(string? magic)
    {
        using var writer = EndianIO.CreateWriter(Endianness.Little);
        Assert.Throws<ArgumentException>(() => writer.WriteMagic(magic!));
    }

    [Theory]
    [InlineData(Endianness.Little, "", 0)]
    [InlineData(Endianness.Little, "ABC", -4)]
    [InlineData(Endianness.Little, "", 8)]
    [InlineData(Endianness.Big, "", 8)]
    [InlineData(Endianness.Little, "HELLO", 8)]
    [InlineData(Endianness.Big, "HELLO", 8)]
    [InlineData(Endianness.Little, "EXACT8CH", 8)]
    [InlineData(Endianness.Little, "TRUNCATED_LONGER_STRING", 8)]
    [InlineData(Endianness.Little, "Caf\u00e9\u20ac", 10)]
    [InlineData(Endianness.Little, "BOUNDARY_TEXT", 256)]
    [InlineData(Endianness.Big, "BOUNDARY_TEXT", 256)]
    [InlineData(Endianness.Little, "POOLED_TEXT", 512)]
    [InlineData(Endianness.Big, "POOLED_TEXT", 512)]
    public void WritePaddedString_MatchesLegacyEndianBinaryWriter_Parity(Endianness endianness, string text, int count)
    {
        byte[] legacyBytes;
        using (var legacyWriter = new EndianBinaryWriter(endianness))
        {
            legacyWriter.WritePaddedString(text, count);
            legacyBytes = legacyWriter.ToArray();
        }

        byte[] newBytes;
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            writer.WritePaddedString(text, count);
            newBytes = writer.ToArray();
        }

        Assert.Equal(legacyBytes, newBytes);
    }

    [Fact]
    public void WritePaddedString_LongerThanPooledCount_TruncatesIdenticallyToLegacy()
    {
        string text = new('X', 600);

        byte[] legacyBytes;
        using (var legacyWriter = new EndianBinaryWriter(Endianness.Little))
        {
            legacyWriter.WritePaddedString(text, 512);
            legacyBytes = legacyWriter.ToArray();
        }

        byte[] newBytes;
        using (var writer = EndianIO.CreateWriter(Endianness.Little))
        {
            writer.WritePaddedString(text, 512);
            newBytes = writer.ToArray();
        }

        Assert.Equal(legacyBytes, newBytes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(256)]
    [InlineData(300)]
    public void ReadNullTerminatedString_PreservesContentAndEvenLengthAlignmentSkip(int charCount)
    {
        // Include high bytes (>= 0x80) to verify exact (char)byte Latin-1 cast semantics.
        byte[] payload = new byte[charCount + 4];
        var expectedChars = new char[charCount];
        for (int i = 0; i < charCount; i++)
        {
            byte b = (byte)(1 + (i % 255));
            payload[i] = b;
            expectedChars[i] = (char)b;
        }
        payload[charCount] = 0; // null terminator
        payload[charCount + 1] = 0xAA; // alignment pad if even, or next field if odd
        payload[charCount + 2] = 0xBB;
        payload[charCount + 3] = 0xCC;

        using var ms = new MemoryStream(payload);
        using var reader = new BinaryReader(ms);

        string actual = Extensions.ReadNullTerminatedString(reader);
        Assert.Equal(new string(expectedChars), actual);

        long expectedPosition = charCount + 1 + (charCount % 2 == 0 ? 1 : 0);
        Assert.Equal(expectedPosition, ms.Position);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(128)]
    [InlineData(200)]
    public void ReadNullTerminatedString_ThrowsEndOfStreamException_OnTruncatedStream(int nonNullBytes)
    {
        byte[] truncated = new byte[nonNullBytes];
        Array.Fill(truncated, (byte)'A');

        using var ms = new MemoryStream(truncated);
        using var reader = new BinaryReader(ms);

        Assert.Throws<EndOfStreamException>(() => Extensions.ReadNullTerminatedString(reader));
    }

    [Theory]
    [Trait("Category", "Allocation")]
    [InlineData(Endianness.Little)]
    [InlineData(Endianness.Big)]
    public void WriteRawString_ShortInput_ZeroSteadyStateAllocations(Endianness endianness)
    {
        const string sample = "Caf\u00e9 \u20ac \u00f1 \u2014 0123456789ABCDEF01234";
        using var ms = new MemoryStream(64);
        using var writer = EndianIO.CreateWriter(ms, endianness, leaveOpen: true);

        AllocationAssert.ZeroBytes(
            action: () => writer.WriteRawString(sample),
            beforeEach: () => ms.Position = 0);
    }

    [Theory]
    [Trait("Category", "Allocation")]
    [InlineData(Endianness.Little, "PORT")]
    [InlineData(Endianness.Big, "PORT")]
    [InlineData(Endianness.Little, "Caf\u00e9")]
    [InlineData(Endianness.Big, "Caf\u00e9")]
    public void WriteMagic_ZeroSteadyStateAllocations(Endianness endianness, string magic)
    {
        using var ms = new MemoryStream(16);
        using var writer = EndianIO.CreateWriter(ms, endianness, leaveOpen: true);

        AllocationAssert.ZeroBytes(
            action: () => writer.WriteMagic(magic),
            beforeEach: () => ms.Position = 0);
    }

    [Theory]
    [Trait("Category", "Allocation")]
    [InlineData(Endianness.Little)]
    [InlineData(Endianness.Big)]
    public void WritePaddedString_ShortInput_ZeroSteadyStateAllocations(Endianness endianness)
    {
        using var ms = new MemoryStream(64);
        using var writer = EndianIO.CreateWriter(ms, endianness, leaveOpen: true);

        AllocationAssert.ZeroBytes(
            action: () => writer.WritePaddedString("SAMPLE_SOUND_01", 30),
            beforeEach: () => ms.Position = 0);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ReadString_Empty_ZeroSteadyStateAllocations()
    {
        using var ms = new MemoryStream([0x41, 0x42]);
        using var reader = EndianIO.CreateReader(ms, Endianness.Little, leaveOpen: true);

        AllocationAssert.ZeroBytes(
            action: () => _ = reader.ReadString(0),
            beforeEach: () => ms.Position = 0);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ReadString_ShortInput_AllocatesOnlyReturnedString()
    {
        const string sample = "Caf\u00e9 \u20ac \u00f1 \u2014 0123456789ABCDEF01234";
        byte[] bytes = Encoding1252.GetBytes(sample);
        using var ms = new MemoryStream(bytes);
        using var reader = EndianIO.CreateReader(ms, Endianness.Little, leaveOpen: true);

        // Warmup
        for (int i = 0; i < 32; i++)
        {
            ms.Position = 0;
            Assert.Equal(sample, reader.ReadString(bytes.Length));
        }

        long expectedMax = ExpectedManagedStringBytes(sample.Length);
        long minAllocated = long.MaxValue;
        for (int trial = 0; trial < 8; trial++)
        {
            ms.Position = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            string result = reader.ReadString(bytes.Length);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(sample.Length, result.Length);
            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        Assert.InRange(minAllocated, 1, expectedMax);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ReadNullTerminatedString_Empty_ZeroSteadyStateAllocations()
    {
        using var ms = new MemoryStream([0x00, 0x00]);
        using var reader = new BinaryReader(ms);

        AllocationAssert.ZeroBytes(
            action: () => _ = Extensions.ReadNullTerminatedString(reader),
            beforeEach: () => ms.Position = 0);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ReadNullTerminatedString_ShortInput_AllocatesOnlyReturnedString()
    {
        const string sample = "IndustrialParkCreditsTxt";
        byte[] bytes = Encoding.ASCII.GetBytes(sample + "\0\0");
        using var ms = new MemoryStream(bytes);
        using var reader = new BinaryReader(ms);

        // Warmup
        for (int i = 0; i < 32; i++)
        {
            ms.Position = 0;
            Assert.Equal(sample, Extensions.ReadNullTerminatedString(reader));
        }

        long expectedMax = ExpectedManagedStringBytes(sample.Length);
        long minAllocated = long.MaxValue;
        for (int trial = 0; trial < 8; trial++)
        {
            ms.Position = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            string result = Extensions.ReadNullTerminatedString(reader);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(sample.Length, result.Length);
            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        Assert.InRange(minAllocated, 1, expectedMax);
    }

    private sealed class ChunkedReadStream(byte[] data, int maxChunkSize) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int remaining = data.Length - _position;
            if (remaining <= 0)
                return 0;

            int toCopy = Math.Min(Math.Min(buffer.Length, maxChunkSize), remaining);
            data.AsSpan(_position, toCopy).CopyTo(buffer);
            _position += toCopy;
            return toCopy;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
