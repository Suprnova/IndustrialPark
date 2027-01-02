using System;
using System.Buffers;
using System.IO;

namespace IndustrialPark.Other
{
    public static class Extensions
    {
        private const int StackAllocCharLimit = 128;

        public static Endianness Endianness(this Platform platform) =>
            platform == Platform.GameCube ? IndustrialPark.Other.Endianness.Big : IndustrialPark.Other.Endianness.Little;

        public static Endianness Endianness(this Platform? platform) =>
            platform == Platform.GameCube ? IndustrialPark.Other.Endianness.Big : IndustrialPark.Other.Endianness.Little;

        public static string ReadNullTerminatedString(BinaryReader reader)
        {
            Span<char> stackBuffer = stackalloc char[StackAllocCharLimit];
            int count = 0;

            while (true)
            {
                byte b = reader.ReadByte();
                if (b == 0)
                    break;

                if (count == StackAllocCharLimit)
                    return ReadNullTerminatedStringPooled(reader, stackBuffer, (char)b);

                stackBuffer[count++] = (char)b;
            }

            if (count % 2 == 0)
                reader.BaseStream.Position += 1;

            return count == 0 ? string.Empty : new string(stackBuffer.Slice(0, count));
        }

        private static string ReadNullTerminatedStringPooled(BinaryReader reader, ReadOnlySpan<char> prefix, char nextChar)
        {
            char[] rented = ArrayPool<char>.Shared.Rent(StackAllocCharLimit * 2);
            int count = prefix.Length;

            try
            {
                prefix.CopyTo(rented);
                rented[count++] = nextChar;

                while (true)
                {
                    byte b = reader.ReadByte();
                    if (b == 0)
                        break;

                    if (count == rented.Length)
                    {
                        char[] grown = ArrayPool<char>.Shared.Rent(rented.Length * 2);
                        rented.AsSpan(0, count).CopyTo(grown);
                        ArrayPool<char>.Shared.Return(rented);
                        rented = grown;
                    }

                    rented[count++] = (char)b;
                }

                if (count % 2 == 0)
                    reader.BaseStream.Position += 1;

                return new string(rented, 0, count);
            }
            finally
            {
                ArrayPool<char>.Shared.Return(rented);
            }
        }

        public static System.Drawing.Color ToColor(this SharpDX.Vector4 color) =>
            System.Drawing.Color.FromArgb((int)(color.W * 255), (int)(color.X * 255), (int)(color.Y * 255), (int)(color.Z * 255));
    }
}
