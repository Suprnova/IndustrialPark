using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using IndustrialPark.Other;

namespace IndustrialPark.SaveFile;

public class BitReader
{
    private readonly byte[] data;
    private readonly Endianness endian;
    private bool[] buffer;
    private int bitPosition;

    public BitReader(byte[] buffer, Endianness endian = Endianness.Little)
    {
        ValidateArguments(buffer, endian);
        _ = checked(buffer.Length * 8);

        this.data = buffer;
        this.endian = endian;
    }

    public bool[] Buffer => buffer ??= UnpackBuffer();
    public int TotalBits => data.Length * 8;
    public int BitPosition => bitPosition;

    private static void ValidateArguments(byte[] buffer, Endianness endian)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (buffer.Length % 4 != 0)
            throw new ArgumentException("Serial buffers must contain complete 32-bit words.", nameof(buffer));
        if (endian != Endianness.Little && endian != Endianness.Big)
            throw new ArgumentOutOfRangeException(nameof(endian));
    }

    private static uint ReadWord(byte[] data, int byteOffset, Endianness endian) =>
        endian == Endianness.Big
            ? BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(byteOffset, 4))
            : BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(byteOffset, 4));

    private bool[] UnpackBuffer()
    {
        var unpacked = new bool[TotalBits];
        int position = 0;
        for (int offset = 0; offset < data.Length; offset += 4)
        {
            uint value = ReadWord(data, offset, endian);
            for (int i = 0; i < 32; i++)
                unpacked[position++] = (value & (1u << i)) != 0;
        }
        return unpacked;
    }

    private void EnsureAvailable(int count)
    {
        int totalBits = TotalBits;
        if (count > totalBits - bitPosition)
            throw new EndOfStreamException($"Cannot read {count} bits at bit {bitPosition}; {totalBits - bitPosition} remain.");
    }

    public void Seek(int bitOffset)
    {
        if (bitOffset < 0 || bitOffset > TotalBits)
            throw new ArgumentOutOfRangeException(nameof(bitOffset));
        bitPosition = bitOffset;
    }

    public bool ReadBit()
    {
        EnsureAvailable(1);
        int pos = bitPosition++;
        int byteInWord = (pos & 31) >> 3;
        int byteIndex = ((pos >> 5) << 2) + (endian == Endianness.Big ? 3 - byteInWord : byteInWord);
        return (data[byteIndex] & (1 << (pos & 7))) != 0;
    }

    public static bool ReadBit(byte[] buffer, int bitOffset, Endianness endian = Endianness.Little)
    {
        ValidateArguments(buffer, endian);
        int totalBits = checked(buffer.Length * 8);
        if (bitOffset < 0)
            throw new ArgumentOutOfRangeException(nameof(bitOffset));
        if (bitOffset >= totalBits)
            throw new EndOfStreamException($"Cannot read 1 bits at bit {bitOffset}; {totalBits - bitOffset} remain.");

        int byteInWord = (bitOffset & 31) >> 3;
        int byteIndex = ((bitOffset >> 5) << 2) + (endian == Endianness.Big ? 3 - byteInWord : byteInWord);
        return (buffer[byteIndex] & (1 << (bitOffset & 7))) != 0;
    }

    public uint ReadBits(int count)
    {
        if (count < 0 || count > 32)
            throw new ArgumentOutOfRangeException(nameof(count));
        EnsureAvailable(count);
        if (count == 0)
            return 0;

        int pos = bitPosition;
        int wordIndex = pos >> 5;
        int bitInWord = pos & 31;
        int bitsInFirstWord = 32 - bitInWord;

        uint value = ReadWord(data, wordIndex << 2, endian) >> bitInWord;
        if (count > bitsInFirstWord)
            value |= ReadWord(data, (wordIndex + 1) << 2, endian) << bitsInFirstWord;
        if (count < 32)
            value &= (1u << count) - 1;

        bitPosition = pos + count;
        return value;
    }

    public int CountSetBitsFrom(int bitOffset) => CountSetBitsFrom(data, bitOffset, endian);

    public static int CountSetBitsFrom(byte[] buffer, int bitOffset, Endianness endian = Endianness.Little)
    {
        ValidateArguments(buffer, endian);
        int totalBits = checked(buffer.Length * 8);
        if (bitOffset < 0 || bitOffset > totalBits)
            throw new ArgumentOutOfRangeException(nameof(bitOffset));
        if (bitOffset == totalBits)
            return 0;

        int count = 0;
        int wordByteOffset = (bitOffset >> 5) << 2;
        int bitInWord = bitOffset & 31;

        if (bitInWord != 0)
        {
            uint firstWord = ReadWord(buffer, wordByteOffset, endian) >> bitInWord;
            count += BitOperations.PopCount(firstWord);
            wordByteOffset += 4;
        }

        for (; wordByteOffset < buffer.Length; wordByteOffset += 4)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(wordByteOffset, 4));
            count += BitOperations.PopCount(word);
        }

        return count;
    }

    public byte ReadByte() => (byte)ReadBits(8);

    public ushort ReadUInt16()
    {
        ushort value = (ushort)ReadBits(16);
        return endian == Endianness.Big
            ? BinaryPrimitives.ReverseEndianness(value)
            : value;
    }

    public short ReadInt16() => unchecked((short)ReadUInt16());

    public uint ReadUInt32()
    {
        uint value = ReadBits(32);
        return endian == Endianness.Big
            ? BinaryPrimitives.ReverseEndianness(value)
            : value;
    }

    public float ReadFloat() => BitConverter.UInt32BitsToSingle(ReadUInt32());
    public uint ReadB1() => ReadBits(1);
    public uint ReadB7() => ReadBits(7);
}