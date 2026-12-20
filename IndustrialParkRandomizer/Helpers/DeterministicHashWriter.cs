using System;
using System.Buffers.Binary;
using System.Text;

namespace IndustrialPark.Randomizer
{
    internal interface IDeterministicHashable
    {
        void WriteDeterministicHash(ref DeterministicHashWriter hasher);
    }

    internal struct DeterministicHashWriter
    {
        private const uint OffsetBasis = 2166136261u;
        private const uint Prime = 16777619u;

        private uint _hash;

        public DeterministicHashWriter()
        {
            _hash = OffsetBasis;
        }

        private DeterministicHashWriter(uint seed)
        {
            _hash = seed;
        }

        public static DeterministicHashWriter Create() => new(OffsetBasis);

        public void AddByte(byte value)
        {
            unchecked
            {
                _hash ^= value;
                _hash *= Prime;
            }
        }

        public void AddBytes(ReadOnlySpan<byte> bytes)
        {
            unchecked
            {
                uint hash = _hash;
                for (int i = 0; i < bytes.Length; i++)
                {
                    hash ^= bytes[i];
                    hash *= Prime;
                }
                _hash = hash;
            }
        }

        public void Add(bool value) => AddByte(value ? (byte)1 : (byte)0);

        public void Add(int value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
            AddBytes(buffer);
        }

        public void Add(float value)
        {
            float normalized = value == 0f ? 0f : (float.IsNaN(value) ? float.NaN : value);
            Add(BitConverter.SingleToInt32Bits(normalized));
        }

        public void Add(string value)
        {
            if (value == null)
            {
                AddByte(0);
                return;
            }

            AddByte(1);
            int byteCount = Encoding.UTF8.GetByteCount(value);
            Add(byteCount);
            if (byteCount == 0)
                return;

            if (byteCount <= 256)
            {
                Span<byte> buffer = stackalloc byte[byteCount];
                Encoding.UTF8.GetBytes(value, buffer);
                AddBytes(buffer);
            }
            else
            {
                AddBytes(Encoding.UTF8.GetBytes(value));
            }
        }

        public void Add(string[] values)
        {
            if (values == null)
            {
                AddByte(0);
                return;
            }

            AddByte(1);
            Add(values.Length);
            for (int i = 0; i < values.Length; i++)
                Add(values[i]);
        }

        public void Add<T>(T value) where T : class, IDeterministicHashable
        {
            if (value == null)
            {
                AddByte(0);
                return;
            }

            AddByte(1);
            value.WriteDeterministicHash(ref this);
        }

        public readonly uint ToUInt32() => _hash;

        public readonly int ToInt32() => unchecked((int)_hash);
    }
}
