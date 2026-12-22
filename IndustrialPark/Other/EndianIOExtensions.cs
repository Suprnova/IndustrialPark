using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace IndustrialPark;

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

    public static byte[] ReadPadding(this EndianReader reader, long start, long end)
    {
        int length = (int)((4 - (reader.BaseStream.Position - start) % 4) % 4);
        reader.RequireBytes(end, length);
        return reader.ReadBytes(length);
    }

    public static string ReadString(this EndianReader reader, int length) =>
        Encoding1252.GetString(reader.ReadBytes(length));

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
        byte[] bytes = Encoding1252.GetBytes(value);
        writer.BaseStream.Write(bytes);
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
        if (magic.Length != 4)
            throw new ArgumentException("Magic word must have 4 characters");

        var chars = magic.ToCharArray();
        writer.Write(writer.Endianness == EvilHop.Primitives.Endianness.Little ? chars : chars.Reverse().ToArray());
    }

    public static void WritePaddedString(this EndianWriter writer, string text, int count)
    {
        for (int i = 0; i < count; i++)
            writer.Write((byte)(i < text.Length ? text[i] : 0));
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
