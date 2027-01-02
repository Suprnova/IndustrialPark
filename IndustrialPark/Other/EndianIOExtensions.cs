using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System;
using System.Buffers;
using System.IO;
using System.Text;

namespace IndustrialPark.Other;

public static class EndianIO
{
    public static EndianReader CreateReader(byte[] data, Endianness endianness) =>
        new(new MemoryStream(data), endianness.ToEvilHopEndianness());

    public static EndianReader CreateReader(byte[] data, Platform platform) =>
        new(new MemoryStream(data), platform.ToEvilHopEndianness());

    public static EndianReader CreateReader(byte[] data, Platform? platform) =>
        new(new MemoryStream(data), platform.ToEvilHopEndianness());

    public static EndianReader CreateReader(byte[] data, EvilHop.Primitives.Endianness endianness) =>
        new(new MemoryStream(data), endianness);

    public static EndianReader CreateReader(Stream stream, Endianness endianness, bool leaveOpen = true) =>
        new(stream, endianness.ToEvilHopEndianness(), leaveOpen);

    public static EndianReader CreateReader(Stream stream, EvilHop.Primitives.Endianness endianness, bool leaveOpen = true) =>
        new(stream, endianness, leaveOpen);

    public static EndianWriter CreateWriter(Endianness endianness) =>
        new(new MemoryStream(), endianness.ToEvilHopEndianness());

    public static EndianWriter CreateWriter(Platform platform) =>
        new(new MemoryStream(), platform.ToEvilHopEndianness());

    public static EndianWriter CreateWriter(EvilHop.Primitives.Endianness endianness) =>
        new(new MemoryStream(), endianness);

    public static EndianWriter CreateWriter(Stream stream, Endianness endianness, bool leaveOpen = true) =>
        new(stream, endianness.ToEvilHopEndianness(), leaveOpen);

    public static EndianWriter CreateWriter(Stream stream, EvilHop.Primitives.Endianness endianness, bool leaveOpen = true) =>
        new(stream, endianness, leaveOpen);
}

public static class EndianIOExtensions
{
    private const int StackAllocByteLimit = 256;
    private const int NonSeekableReadChunkSize = 65536;
    private static readonly Encoding Encoding1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    public static EvilHop.Primitives.Endianness ToEvilHopEndianness(this Endianness endianness) =>
        endianness == Endianness.Little
            ? EvilHop.Primitives.Endianness.Little
            : EvilHop.Primitives.Endianness.Big;

    public static EvilHop.Primitives.Endianness ToEvilHopEndianness(this Platform platform) =>
        platform.Endianness().ToEvilHopEndianness();

    public static EvilHop.Primitives.Endianness ToEvilHopEndianness(this Platform? platform) =>
        platform.Endianness().ToEvilHopEndianness();

    public static Endianness ToIndustrialParkEndianness(this EvilHop.Primitives.Endianness endianness) =>
        endianness == EvilHop.Primitives.Endianness.Big
            ? Endianness.Big
            : Endianness.Little;

    public static bool IsEndOfStream(this EndianReader reader) =>
        reader.BaseStream.Position == reader.BaseStream.Length;

    public static uint PeekUInt32(this EndianReader reader)
    {
        uint value = reader.ReadUInt32();
        reader.BaseStream.Position -= 4;
        return value;
    }

    public static bool ReadByteBool(this EndianReader reader) => reader.ReadByte() != 0;

    public static bool ReadInt16Bool(this EndianReader reader) => reader.ReadInt16() != 0;

    public static bool ReadInt32Bool(this EndianReader reader) => reader.ReadInt32() != 0;

    public static int ReadCount(this EndianReader reader)
    {
        int count = reader.ReadInt32();
        if (count < 0)
            throw new InvalidDataException("Binary data contains a negative array count.");
        return count;
    }

    /// <summary>
    /// Checks that the rest of the stream can hold <paramref name="count"/> entries, so a garbage count fails before
    /// anything is allocated for it.
    /// </summary>
    /// <param name="reader">The reader, positioned at or before the first entry.</param>
    /// <param name="count">The number of entries the data declares.</param>
    /// <param name="minimumSize">The fewest bytes an entry can take.</param>
    /// <returns><paramref name="count"/>.</returns>
    /// <exception cref="InvalidDataException">
    /// <paramref name="count"/> is negative, or that many entries don't fit in the rest of the stream.
    /// </exception>
    public static int RequireEntries(this BinaryReader reader, long count, int minimumSize)
    {
        long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
        if (count < 0 || count * minimumSize > remaining)
            throw new InvalidDataException($"The data declares {count} entries, but only {remaining} bytes are left.");
        return (int)count;
    }

    public static void RequireBytes(this EndianReader reader, long end, long count)
    {
        if (count < 0)
            throw new InvalidDataException("Binary data contains a negative byte count.");

        long position = reader.BaseStream.Position;
        if (position > end || count > end - position)
            throw new InvalidDataException("Binary data is truncated or contains an invalid array count.");
    }

    /// <summary>
    /// Validates that <paramref name="count"/> bytes fit in the remaining stream before reading them, so a crafted or
    /// truncated length fails before allocating a buffer.
    /// </summary>
    /// <param name="reader">The reader, positioned at the start of the byte range.</param>
    /// <param name="count">The number of bytes to read.</param>
    /// <returns>The <paramref name="count"/> bytes read from <paramref name="reader"/>.</returns>
    /// <exception cref="InvalidDataException">
    /// <paramref name="count"/> is negative, exceeds <see cref="int.MaxValue"/>, or exceeds the remaining stream bytes.
    /// </exception>
    public static byte[] ReadBytesChecked(this BinaryReader reader, long count)
    {
        ArgumentNullException.ThrowIfNull(reader);

        long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
        if (count < 0 || count > int.MaxValue || count > remaining)
            throw new InvalidDataException($"The data declares {count} bytes, but only {remaining} bytes are left.");

        return reader.ReadBytes((int)count);
    }

    public static byte[] ReadPadding(this EndianReader reader, long start, long end)
    {
        int length = (int)((4 - (reader.BaseStream.Position - start) % 4) % 4);
        reader.RequireBytes(end, length);
        return reader.ReadBytes(length);
    }

    public static string ReadString(this EndianReader reader, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length == 0)
            return string.Empty;

        Stream stream = reader.BaseStream;
        if (stream.CanSeek)
        {
            long remaining = stream.Length - stream.Position;
            if (remaining <= 0)
                return string.Empty;

            length = (int)Math.Min(length, remaining);
        }

        if (length <= StackAllocByteLimit)
        {
            Span<byte> buffer = stackalloc byte[length];
            return ReadStringIntoSpan(stream, buffer);
        }

        if (!stream.CanSeek && length > NonSeekableReadChunkSize)
            return ReadStringChunked(stream, length);

        return ReadStringPooled(stream, length);
    }

    private static string ReadStringPooled(Stream stream, int length)
    {
        byte[] rented = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            return ReadStringIntoSpan(stream, rented.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static string ReadStringChunked(Stream stream, int length)
    {
        byte[] byteBuffer = ArrayPool<byte>.Shared.Rent(NonSeekableReadChunkSize);
        char[] charBuffer = null;
        StringBuilder builder = null;
        try
        {
            int remaining = length;
            while (remaining > 0)
            {
                int toRead = Math.Min(remaining, NonSeekableReadChunkSize);
                int chunkRead = ReadChunk(stream, byteBuffer.AsSpan(0, toRead));
                if (chunkRead == 0)
                    break;

                remaining -= chunkRead;

                if (builder == null && (chunkRead < toRead || remaining == 0))
                    return Encoding1252.GetString(byteBuffer.AsSpan(0, chunkRead));

                if (builder == null)
                {
                    builder = new StringBuilder(chunkRead);
                    charBuffer = ArrayPool<char>.Shared.Rent(Encoding1252.GetMaxCharCount(NonSeekableReadChunkSize));
                }

                int charCount = Encoding1252.GetChars(byteBuffer.AsSpan(0, chunkRead), charBuffer);
                builder.Append(charBuffer, 0, charCount);

                if (chunkRead < toRead)
                    break;
            }

            return builder == null ? string.Empty : builder.ToString();
        }
        finally
        {
            if (charBuffer != null)
                ArrayPool<char>.Shared.Return(charBuffer);
            ArrayPool<byte>.Shared.Return(byteBuffer);
        }
    }

    private static string ReadStringIntoSpan(Stream stream, Span<byte> buffer)
    {
        int totalRead = ReadChunk(stream, buffer);
        return totalRead == 0
            ? string.Empty
            : Encoding1252.GetString(buffer.Slice(0, totalRead));
    }

    private static int ReadChunk(Stream stream, Span<byte> buffer)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int bytesRead = stream.Read(buffer.Slice(totalRead));
            if (bytesRead == 0)
                break;
            totalRead += bytesRead;
        }

        return totalRead;
    }

    public static AssetColor ReadColor(this EndianReader reader) =>
        new(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());

    public static EndianReader WithEndianness(this EndianReader reader, Endianness endianness) =>
        new(reader.BaseStream, endianness.ToEvilHopEndianness(), leaveOpen: true);

    public static EndianReader WithEndianness(this EndianReader reader, EvilHop.Primitives.Endianness endianness) =>
        new(reader.BaseStream, endianness, leaveOpen: true);

    public static byte[] ToArray(this EndianWriter writer)
    {
        writer.Flush();
        return ((MemoryStream)writer.BaseStream).ToArray();
    }

    public static void WriteRawString(this EndianWriter writer, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0)
            return;

        int maxByteCount = Encoding1252.GetMaxByteCount(value.Length);
        if (maxByteCount <= StackAllocByteLimit)
        {
            Span<byte> buffer = stackalloc byte[maxByteCount];
            int bytesWritten = Encoding1252.GetBytes(value.AsSpan(), buffer);
            writer.BaseStream.Write(buffer.Slice(0, bytesWritten));
            return;
        }

        WriteRawStringPooled(writer, value, maxByteCount);
    }

    private static void WriteRawStringPooled(EndianWriter writer, string value, int maxByteCount)
    {
        byte[] rented = ArrayPool<byte>.Shared.Rent(maxByteCount);
        try
        {
            int bytesWritten = Encoding1252.GetBytes(value.AsSpan(), rented.AsSpan(0, maxByteCount));
            writer.BaseStream.Write(rented.AsSpan(0, bytesWritten));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    public static void WriteColor(this EndianWriter writer, AssetColor color)
    {
        writer.Write(color.R);
        writer.Write(color.G);
        writer.Write(color.B);
        writer.Write(color.A);
    }

    public static void WriteMagic(this EndianWriter writer, string magic)
    {
        if (magic == null || magic.Length != 4)
            throw new ArgumentException("Magic word must have 4 characters");

        char c0 = magic[0];
        char c1 = magic[1];
        char c2 = magic[2];
        char c3 = magic[3];
        bool isLittleEndian = writer.Endianness == EvilHop.Primitives.Endianness.Little;

        if ((c0 | c1 | c2 | c3) <= 0x7F)
        {
            Span<byte> bytes = stackalloc byte[4];
            if (isLittleEndian)
            {
                bytes[0] = (byte)c0;
                bytes[1] = (byte)c1;
                bytes[2] = (byte)c2;
                bytes[3] = (byte)c3;
            }
            else
            {
                bytes[0] = (byte)c3;
                bytes[1] = (byte)c2;
                bytes[2] = (byte)c1;
                bytes[3] = (byte)c0;
            }

            writer.BaseStream.Write(bytes);
            return;
        }

        Span<char> chars = stackalloc char[4];
        if (isLittleEndian)
        {
            chars[0] = c0;
            chars[1] = c1;
            chars[2] = c2;
            chars[3] = c3;
        }
        else
        {
            chars[0] = c3;
            chars[1] = c2;
            chars[2] = c1;
            chars[3] = c0;
        }

        writer.Write((ReadOnlySpan<char>)chars);
    }

    public static void WritePaddedString(this EndianWriter writer, string text, int count)
    {
        if (count <= 0)
            return;

        if (count <= StackAllocByteLimit)
        {
            Span<byte> buffer = stackalloc byte[count];
            WritePaddedStringIntoSpan(writer, text, buffer);
            return;
        }

        WritePaddedStringPooled(writer, text, count);
    }

    private static void WritePaddedStringPooled(EndianWriter writer, string text, int count)
    {
        byte[] rented = ArrayPool<byte>.Shared.Rent(count);
        try
        {
            WritePaddedStringIntoSpan(writer, text, rented.AsSpan(0, count));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static void WritePaddedStringIntoSpan(EndianWriter writer, string text, Span<byte> buffer)
    {
        int copyLength = Math.Min(text.Length, buffer.Length);
        for (int i = 0; i < copyLength; i++)
            buffer[i] = (byte)text[i];

        if (copyLength < buffer.Length)
            buffer.Slice(copyLength).Clear();

        writer.BaseStream.Write(buffer);
    }

    public static void WritePadding(this EndianWriter writer, long start, int count, byte[] original)
    {
        if (count == 0)
            return;

        int length = (int)((4 - (writer.BaseStream.Position - start) % 4) % 4);
        for (int i = 0; i < length; i++)
            writer.Write(original != null && i < original.Length ? original[i] : (byte)0);
    }

    public static EndianWriter WithEndianness(this EndianWriter writer, Endianness endianness) =>
        new(writer.BaseStream, endianness.ToEvilHopEndianness(), leaveOpen: true);

    public static EndianWriter WithEndianness(this EndianWriter writer, EvilHop.Primitives.Endianness endianness) =>
        new(writer.BaseStream, endianness, leaveOpen: true);
}
