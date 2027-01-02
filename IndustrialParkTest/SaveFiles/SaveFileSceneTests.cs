using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.SaveFile;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.SaveFiles;

public class SaveFileSceneTests
{
    private static Archive CreateArchive(bool autoLayers = false) =>
        new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "test", autoLayers, false, false);

    private sealed class SceneAsset : BaseAsset
    {
        public SceneAsset(string name, AssetType type, uint id, bool persistent = true)
            : base(name, type, BaseAssetType.Unknown_Other)
        {
            assetID = id;
            StateIsPersistent = persistent;
        }
    }

    private sealed class SerialFixture
    {
        private readonly List<bool> bits = new List<bool>();

        public void Bits(uint value, int count)
        {
            for (int i = 0; i < count; i++)
                bits.Add((value & (1u << i)) != 0);
        }

        public void Bytes(params byte[] values)
        {
            foreach (byte value in values)
                Bits(value, 8);
        }

        public void Header()
        {
            Bits(1, 1);
            Bytes(0x3F, 0xC0, 0, 0, 0xC0, 0, 0, 0);
        }

        public byte[] Data(int size = 400, Endianness endian = Endianness.Big)
        {
            var data = new byte[size];
            for (int i = 0; i < bits.Count; i++)
            {
                int byteInWord = (i % 32) / 8;
                int index = (i / 32) * 4 + (endian == Endianness.Big ? 3 - byteInWord : byteInWord);
                if (bits[i])
                    data[index] |= (byte)(1 << (i % 8));
            }
            return data;
        }
    }

    [Fact]
    public void ReadsGameCubeHeaderFromGoldenWords()
    {
        byte[] golden = { 0, 1, 0x80, 0x7F, 0, 0, 1, 0x80, 0, 0, 0, 0 };
        var reader = new BitReader(golden, Endianness.Big);

        Assert.True(reader.ReadBit());
        Assert.Equal(1.5f, reader.ReadFloat());
        Assert.Equal(-2f, reader.ReadFloat());
        Assert.Equal(65, reader.BitPosition);

        var fixture = new SerialFixture();
        fixture.Header();
        Assert.Equal(golden, fixture.Data(12));
    }

    [Theory]
    [InlineData(Endianness.Big)]
    [InlineData(Endianness.Little)]
    public void ReadsMemoryValuesAtEveryWordAlignment(Endianness endian)
    {
        for (int alignment = 0; alignment < 32; alignment++)
        {
            var fixture = new SerialFixture();
            fixture.Bits(0, alignment);
            fixture.Bits(0x55, 7);
            fixture.Bytes(0xA6);
            fixture.Bytes(endian == Endianness.Big ? new byte[] { 0x81, 0x23 } : new byte[] { 0x23, 0x81 });
            fixture.Bytes(endian == Endianness.Big ? new byte[] { 0xFB, 0x2E } : new byte[] { 0x2E, 0xFB });
            fixture.Bytes(endian == Endianness.Big ? new byte[] { 0xFE, 0xDC, 0xBA, 0x98 } : new byte[] { 0x98, 0xBA, 0xDC, 0xFE });
            fixture.Bytes(endian == Endianness.Big ? new byte[] { 0x41, 0x48, 0, 0 } : new byte[] { 0, 0, 0x48, 0x41 });
            var reader = new BitReader(fixture.Data(endian: endian), endian);

            reader.ReadBits(alignment);
            Assert.Equal(0x55u, reader.ReadB7());
            Assert.Equal((byte)0xA6, reader.ReadByte());
            Assert.Equal((ushort)0x8123, reader.ReadUInt16());
            Assert.Equal((short)-1234, reader.ReadInt16());
            Assert.Equal(0xFEDCBA98u, reader.ReadUInt32());
            Assert.Equal(12.5f, reader.ReadFloat());
            Assert.Equal(alignment + 111, reader.BitPosition);
        }
    }

    [Fact]
    public void RejectsInvalidAndTruncatedReadsWithoutAdvancing()
    {
        Assert.Throws<ArgumentNullException>(() => new BitReader(null));
        Assert.Throws<ArgumentException>(() => new BitReader(new byte[3]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BitReader(new byte[4], Endianness.Unknown));
        var reader = new BitReader(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, Endianness.Big);
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.ReadBits(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.ReadBits(33));
        Assert.Equal(0u, reader.ReadBits(0));
        Assert.Equal(0x7FFFFFFFu, reader.ReadBits(31));
        Assert.Throws<EndOfStreamException>(() => reader.ReadUInt32());
        Assert.Equal(31, reader.BitPosition);
        Assert.True(reader.ReadBit());
        Assert.Throws<EndOfStreamException>(() => reader.ReadBit());
        Assert.Equal(32, reader.BitPosition);
    }

    [Fact]
    public void IntegerFieldValuesEnforceBitWidthsAndPreserveSignedAndFloatBits()
    {
        var archive = CreateArchive();
        int layer = archive.AddLayer();
        archive.AddNewAsset(new SceneAsset("pickup", AssetType.Pickup, 1), layer);
        archive.AddNewAsset(new SceneAsset("destructible", AssetType.DestructibleObject, 2), layer);
        archive.AddNewAsset(new SceneAsset("timer", AssetType.Timer, 3), layer);
        archive.AddNewAsset(new SceneAsset("counter", AssetType.Counter, 4), layer);
        var fixture = new SerialFixture();
        fixture.Header();
        var state = SaveFileScene.Read(archive, Platform.GameCube, fixture.Data());
        var fields = state.Assets.SelectMany(a => a.Fields).ToArray();
        Assert.Contains(fields, f => f.Type == DataType.Bit7);
        Assert.Contains(fields, f => f.Type == DataType.U32);
        foreach (var field in fields)
        {
            long min = field.Type == DataType.S16 ? short.MinValue : 0;
            long max = field.Type == DataType.S16 ? short.MaxValue : (1L << field.BitWidth) - 1;
            field.IntegerValue = max;
            Assert.Equal(max, field.IntegerValue);
            Assert.Throws<ArgumentOutOfRangeException>(() => field.IntegerValue = max + 1);
            Assert.Equal(max, field.IntegerValue);
            field.IntegerValue = min;
            Assert.Equal(min, field.IntegerValue);
            Assert.Throws<ArgumentOutOfRangeException>(() => field.IntegerValue = min - 1);
            Assert.Equal(min, field.IntegerValue);
        }
        var signed = fields.Single(f => f.Type == DataType.S16);
        signed.IntegerValue = -32768;
        Assert.Equal(short.MinValue, signed.Value);
        var floating = fields.Single(f => f.Type == DataType.Float);
        floating.IntegerValue = 0xC1480000L;
        Assert.Equal(-12.5f, floating.Value);
    }

    [Theory]
    [InlineData(16, 16, 400)]
    [InlineData(400, 16, 400)]
    [InlineData(400, 401, 400)]
    [InlineData(400, 400, 399)]
    public void RejectsSceneSectionsThatCannotContainTheirRoomBuffer(int blockSize, int used, int available)
    {
        var gci = new List<byte>(new byte[0x6040]);
        gci.AddRange(new byte[] { (byte)'J', (byte)'F', (byte)'0', (byte)'1' });
        foreach (int value in new[] { blockSize, used })
            gci.AddRange(new byte[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value });
        gci.AddRange(new byte[available]);
        var manager = new SaveFileManager();

        Assert.Throws<InvalidDataException>(() => manager.ReadFile(gci.ToArray(), SaveFileGame.BFBB, Platform.GameCube));
    }

    private static bool[] UnpackReferenceBits(byte[] data, Endianness endian)
    {
        var bits = new bool[data.Length * 8];
        int pos = 0;
        for (int offset = 0; offset < data.Length; offset += 4)
        {
            uint word = endian == Endianness.Big
                ? ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3]
                : data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);
            for (int i = 0; i < 32; i++)
                bits[pos++] = (word & (1u << i)) != 0;
        }
        return bits;
    }

    private static uint ReadReferenceBits(bool[] bits, ref int pos, int count)
    {
        uint value = 0;
        for (int i = 0; i < count; i++)
            if (bits[pos++])
                value |= 1u << i;
        return value;
    }

    private static ushort ReadReferenceUInt16(bool[] bits, ref int pos, Endianness endian)
    {
        byte b0 = (byte)ReadReferenceBits(bits, ref pos, 8);
        byte b1 = (byte)ReadReferenceBits(bits, ref pos, 8);
        return endian == Endianness.Big
            ? (ushort)((b0 << 8) | b1)
            : (ushort)(b0 | (b1 << 8));
    }

    private static uint ReadReferenceUInt32(bool[] bits, ref int pos, Endianness endian)
    {
        byte b0 = (byte)ReadReferenceBits(bits, ref pos, 8);
        byte b1 = (byte)ReadReferenceBits(bits, ref pos, 8);
        byte b2 = (byte)ReadReferenceBits(bits, ref pos, 8);
        byte b3 = (byte)ReadReferenceBits(bits, ref pos, 8);
        return endian == Endianness.Big
            ? ((uint)b0 << 24) | ((uint)b1 << 16) | ((uint)b2 << 8) | b3
            : b0 | ((uint)b1 << 8) | ((uint)b2 << 16) | ((uint)b3 << 24);
    }

    private static void WriteReferenceViaSerialBits(SceneField field, byte[] data, Endianness order)
    {
        string serialBits = field.SerialBits(order);
        for (int i = 0; i < serialBits.Length; i++)
        {
            int position = field.BitOffset + i;
            int byteInWord = position % 32 / 8;
            int index = position / 32 * 4 + (order == Endianness.Big ? 3 - byteInWord : byteInWord);
            byte mask = (byte)(1 << (position % 8));
            if (serialBits[i] == '1')
                data[index] |= mask;
            else
                data[index] &= (byte)~mask;
        }
    }

    private static byte[] CreateDeterministicBytes(int length, int seed)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    [Theory]
    [InlineData(Endianness.Big)]
    [InlineData(Endianness.Little)]
    public void BitReaderMatchesReferenceAcrossAllAlignmentsAndMethods(Endianness endian)
    {
        byte[] data = CreateDeterministicBytes(64, seed: 4242);
        bool[] expectedBits = UnpackReferenceBits(data, endian);
        var reader = new BitReader(data, endian);

        Assert.Equal(data.Length * 8, reader.TotalBits);

        int[] bitCounts = { 0, 1, 5, 7, 8, 13, 16, 23, 31, 32 };
        for (int alignment = 0; alignment < 32; alignment++)
        {
            reader.Seek(alignment);
            int refPos = alignment;
            Assert.Equal(alignment, reader.BitPosition);

            Assert.Equal(expectedBits[refPos++], reader.ReadBit());
            Assert.Equal(ReadReferenceBits(expectedBits, ref refPos, 1), reader.ReadB1());
            Assert.Equal(ReadReferenceBits(expectedBits, ref refPos, 7), reader.ReadB7());
            Assert.Equal((byte)ReadReferenceBits(expectedBits, ref refPos, 8), reader.ReadByte());
            Assert.Equal(ReadReferenceUInt16(expectedBits, ref refPos, endian), reader.ReadUInt16());
            Assert.Equal(unchecked((short)ReadReferenceUInt16(expectedBits, ref refPos, endian)), reader.ReadInt16());
            Assert.Equal(ReadReferenceUInt32(expectedBits, ref refPos, endian), reader.ReadUInt32());
            Assert.Equal(
                BitConverter.UInt32BitsToSingle(ReadReferenceUInt32(expectedBits, ref refPos, endian)),
                reader.ReadFloat());
            Assert.Equal(refPos, reader.BitPosition);

            foreach (int count in bitCounts)
            {
                reader.Seek(alignment);
                int countPos = alignment;
                Assert.Equal(ReadReferenceBits(expectedBits, ref countPos, count), reader.ReadBits(count));
                Assert.Equal(countPos, reader.BitPosition);
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Seek(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Seek(reader.TotalBits + 1));
        reader.Seek(reader.TotalBits);
        Assert.Equal(reader.TotalBits, reader.BitPosition);
        Assert.Throws<EndOfStreamException>(() => reader.ReadBit());
        Assert.Equal(reader.TotalBits, reader.BitPosition);

        bool[] materialized = reader.Buffer;
        Assert.Equal(expectedBits, materialized);
        Assert.Same(materialized, reader.Buffer);
    }

    [Theory]
    [InlineData(Endianness.Big)]
    [InlineData(Endianness.Little)]
    public void SaveFileFieldsConvertToMatchesReferenceForCntrAndPlyr(Endianness sourceEndian)
    {
        Endianness targetEndian = sourceEndian == Endianness.Big ? Endianness.Little : Endianness.Big;
        Platform sourcePlatform = sourceEndian == Endianness.Big ? Platform.GameCube : Platform.PlayStation2;
        Platform targetPlatform = targetEndian == Endianness.Big ? Platform.GameCube : Platform.PlayStation2;

        // Section_CNTR: 118 conversion fields over 480 bytes
        byte[] cntrSourceData = CreateDeterministicBytes(0x1E0, seed: 1001);
        var cntrSource = new Section_CNTR(cntrSourceData) { SavePlatform = sourcePlatform };
        var cntrFields = cntrSource.CreateFields();
        byte[] cntrConverted = cntrFields.ConvertTo(targetEndian);

        var cntrTarget = new Section_CNTR(cntrConverted) { SavePlatform = targetPlatform };
        var cntrTargetFields = cntrTarget.CreateFields();
        byte[] cntrRoundTrip = cntrTargetFields.ConvertTo(sourceEndian);
        Assert.Equal(cntrSourceData, cntrRoundTrip);

        // Verify every property value matches across source and converted CNTR
        AssertFieldsEqual(cntrFields, cntrTargetFields);

        // Section_PLYR: 58 conversion fields over 328 bytes
        byte[] plyrSourceData = CreateDeterministicBytes(0x148, seed: 2002);
        var plyrSource = new Section_PLYR { SavePlatform = sourcePlatform, Data = plyrSourceData.ToArray() };
        var plyrFields = plyrSource.CreateFields();
        byte[] plyrConverted = plyrFields.ConvertTo(targetEndian);

        var plyrTarget = new Section_PLYR { SavePlatform = targetPlatform, Data = plyrConverted.ToArray() };
        var plyrTargetFields = plyrTarget.CreateFields();
        byte[] plyrRoundTrip = plyrTargetFields.ConvertTo(sourceEndian);
        Assert.Equal(plyrSourceData, plyrRoundTrip);

        AssertFieldsEqual(plyrFields, plyrTargetFields);
    }

    private static void AssertFieldsEqual(SaveFileFields expected, SaveFileFields actual)
    {
        var expectedProps = expected.Properties;
        var actualProps = actual.Properties;
        Assert.Equal(expectedProps.Count, actualProps.Count);
        for (int i = 0; i < expectedProps.Count; i++)
        {
            object left = expectedProps[i].GetValue(expected);
            object right = actualProps[i].GetValue(actual);
            if (left is SaveFileFields leftGroup && right is SaveFileFields rightGroup)
                AssertFieldsEqual(leftGroup, rightGroup);
            else
                Assert.Equal(left, right);
        }
    }

    [Theory]
    [InlineData(Endianness.Big)]
    [InlineData(Endianness.Little)]
    public void SceneFieldWriteToMatchesSerialBitsAcrossAllTypesAndAlignments(Endianness endian)
    {
        (DataType Type, uint Bits)[] cases =
        {
            (DataType.Bit1, 0u),
            (DataType.Bit1, 1u),
            (DataType.Bit7, 0x5Au),
            (DataType.U8, 0xA6u),
            (DataType.U16, 0x8123u),
            (DataType.S16, 0xFB2Eu),
            (DataType.U32, 0xFEDCBA98u),
            (DataType.Float, BitConverter.SingleToUInt32Bits(-12.5f)),
        };

        foreach (byte fill in new byte[] { 0x00, 0xFF })
        {
            for (int alignment = 0; alignment < 32; alignment++)
            {
                foreach (var (type, bits) in cases)
                {
                    var field = new SceneField("test", type, alignment, bits, endian);
                    byte[] expected = Enumerable.Repeat(fill, 12).ToArray();
                    byte[] actual = Enumerable.Repeat(fill, 12).ToArray();

                    WriteReferenceViaSerialBits(field, expected, endian);
                    field.WriteTo(actual, endian);

                    Assert.Equal(expected, actual);
                }
            }
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void SceneFieldWriteToAllocatesZeroBytesAfterWarmup()
    {
        var types = new[] { DataType.Bit1, DataType.Bit7, DataType.U8, DataType.U16, DataType.S16, DataType.U32, DataType.Float };
        var fields = new List<SceneField>();
        int offset = 0;
        for (int i = 0; i < 64; i++)
        {
            var type = types[i % types.Length];
            uint bits = type switch
            {
                DataType.Bit1 => (uint)(i & 1),
                DataType.Bit7 => (uint)(i & 0x7F),
                DataType.U8 => (uint)(i & 0xFF),
                DataType.U16 or DataType.S16 => (uint)((i * 257) & 0xFFFF),
                _ => (uint)(i * 0x01020304)
            };
            fields.Add(new SceneField("f", type, offset, bits, Endianness.Big));
            offset += SaveFileScene.BitWidth(type);
        }

        byte[] buffer = new byte[256];
        AllocationAssert.ZeroBytes(() =>
        {
            for (int i = 0; i < fields.Count; i++)
            {
                fields[i].WriteTo(buffer, Endianness.Big);
                fields[i].WriteTo(buffer, Endianness.Little);
            }
        });
    }

    [Theory]
    [InlineData(Endianness.Big)]
    [InlineData(Endianness.Little)]
    public void StaticReadBitAndCountSetBitsFromMatchReference(Endianness endian)
    {
        byte[] data = CreateDeterministicBytes(16, seed: 7777);
        bool[] expectedBits = UnpackReferenceBits(data, endian);
        var reader = new BitReader(data, endian);

        for (int i = 0; i < expectedBits.Length; i++)
            Assert.Equal(expectedBits[i], BitReader.ReadBit(data, i, endian));

        for (int offset = 0; offset <= expectedBits.Length; offset++)
        {
            int expectedCount = expectedBits.Skip(offset).Count(b => b);
            Assert.Equal(expectedCount, BitReader.CountSetBitsFrom(data, offset, endian));
            Assert.Equal(expectedCount, reader.CountSetBitsFrom(offset));
        }

        Assert.Throws<ArgumentNullException>(() => BitReader.ReadBit(null, 0, endian));
        Assert.Throws<ArgumentException>(() => BitReader.ReadBit(new byte[3], 0, endian));
        Assert.Throws<ArgumentOutOfRangeException>(() => BitReader.ReadBit(data, 0, Endianness.Unknown));
        Assert.Throws<ArgumentOutOfRangeException>(() => BitReader.ReadBit(data, -1, endian));
        Assert.Throws<EndOfStreamException>(() => BitReader.ReadBit(data, expectedBits.Length, endian));
        Assert.Throws<EndOfStreamException>(() => BitReader.ReadBit(Array.Empty<byte>(), 0, endian));
        Assert.Throws<ArgumentOutOfRangeException>(() => BitReader.CountSetBitsFrom(data, -1, endian));
        Assert.Throws<ArgumentOutOfRangeException>(() => BitReader.CountSetBitsFrom(data, expectedBits.Length + 1, endian));
    }

    [Theory]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.PlayStation2)]
    public void GenerateReportCountsTrailingSetBitsAcrossPlatforms(Platform platform)
    {
        var archive = CreateArchive();
        var endian = platform.Endianness();

        // Case 1: Only header written (65 bits), no trailing set bits
        var cleanFixture = new SerialFixture();
        cleanFixture.Header();
        byte[] cleanData = cleanFixture.Data(16, endian);
        var cleanState = SaveFileScene.Read(archive, platform, cleanData);
        string cleanReport = SaveFileScene.GenerateReport(cleanState);
        Assert.Contains("Unmapped/padding: 63 bits starting at bit 65; 0 set.", cleanReport);
        Assert.DoesNotContain("WARNING: Nonzero bits remain beyond the mapped layout.", cleanReport);

        // Case 2: Trailing set bits in both the partial word (bits 65..95) and the next full word (bits 96..127)
        var dirtyFixture = new SerialFixture();
        dirtyFixture.Header();
        dirtyFixture.Bits(0b10101u, 5); // 3 set bits in partial word
        dirtyFixture.Bits(0u, 26);      // pad to bit 96
        dirtyFixture.Bits(0x00FF000Fu, 32); // 12 set bits in next word => total 15 trailing set bits
        byte[] dirtyData = dirtyFixture.Data(16, endian);
        var dirtyState = SaveFileScene.Read(archive, platform, dirtyData);
        string dirtyReport = SaveFileScene.GenerateReport(dirtyState);
        Assert.Contains("Unmapped/padding: 63 bits starting at bit 65; 15 set.", dirtyReport);
        Assert.Contains("WARNING: Nonzero bits remain beyond the mapped layout.", dirtyReport);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void BitReaderSequentialReadsAndStaticHelpersAvoidArrayAllocations()
    {
        byte[] data = CreateDeterministicBytes(480, seed: 9001);

        // Warmup to settle tiered JIT
        for (int w = 0; w < 200; w++)
        {
            var r = new BitReader(data, Endianness.Big);
            _ = r.ReadBit();
            _ = r.ReadB7();
            _ = r.ReadByte();
            _ = r.ReadUInt16();
            _ = r.ReadInt16();
            _ = r.ReadUInt32();
            _ = r.ReadFloat();
            _ = BitReader.ReadBit(data, 0, Endianness.Big);
            _ = BitReader.CountSetBitsFrom(data, 65, Endianness.Big);
        }

        long beforeReader = GC.GetAllocatedBytesForCurrentThread();
        var reader = new BitReader(data, Endianness.Big);
        uint acc = 0;
        acc += reader.ReadB1();
        acc += reader.ReadB7();
        for (int i = 0; i < 20; i++) acc += reader.ReadByte();
        for (int i = 0; i < 40; i++) acc += reader.ReadUInt16();
        for (int i = 0; i < 90; i++) acc += reader.ReadUInt32();
        long readerAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeReader;

        // Only the BitReader instance itself (~40 bytes) should be allocated — no bool[3840] or per-integer byte[].
        Assert.True(readerAllocated <= 128, $"Expected <= 128 bytes allocated for BitReader + sequential reads, got {readerAllocated}.");
        Assert.True(acc >= 0);

        bool visited = false;
        int trailing = 0;
        AllocationAssert.ZeroBytes(() =>
        {
            visited = BitReader.ReadBit(data, 0, Endianness.Big);
            trailing = BitReader.CountSetBitsFrom(data, 65, Endianness.Big);
        });
        Assert.True(trailing >= 0 || visited);
    }
}
