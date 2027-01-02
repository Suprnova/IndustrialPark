using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets;

public enum XboxFormat : short
{
    PCM = 1,
    XboxADPCM = 105,
    Unknown_IncPC = 106
}

public class EntrySoundInfo_XBOX : GenericAssetDataContainer
{
    public XboxFormat wFormatTag { get; set; }
    public short nChannels { get; set; }
    public int nSamplesPerSec { get; set; }
    public int nAvgBytesPerSec { get; set; }
    public short nBlockAlign { get; set; }
    public short wBitsPerSample { get; set; }
    public short cbSize { get; set; }
    public short NibblesPerBlock { get; set; }
    public int dataSize { get; set; }
    [ValidReferenceRequired]
    public AssetID Sound { get; set; }
    public FlagBitmask Flags { get; set; } = IntFlagsDescriptor("Looped");
    public int UnknownIncrediblesPC { get; set; }

    public static int StructSize = 0x2C;

    public EntrySoundInfo_XBOX() { }
    public EntrySoundInfo_XBOX(EndianReader reader)
    {
        Read(reader);
    }

    private void Read(EndianReader reader)
    {
        wFormatTag = (XboxFormat)reader.ReadInt16();
        nChannels = reader.ReadInt16();
        nSamplesPerSec = reader.ReadInt32();
        nAvgBytesPerSec = reader.ReadInt32();
        nBlockAlign = reader.ReadInt16();
        wBitsPerSample = reader.ReadInt16();
        cbSize = reader.ReadInt16();
        NibblesPerBlock = reader.ReadInt16();
        dataSize = reader.ReadInt32();
        Sound = reader.ReadUInt32();
        Flags.FlagValueInt = reader.ReadUInt32();
        UnknownIncrediblesPC = reader.ReadInt32();

        reader.BaseStream.Position += 8;
    }

    public override void Serialize(EndianWriter writer) { }

    public byte[] Serialize()
    {
        List<byte> array = new List<byte>();

        array.AddRange(BitConverter.GetBytes((short)wFormatTag));
        array.AddRange(BitConverter.GetBytes(nChannels));
        array.AddRange(BitConverter.GetBytes(nSamplesPerSec));
        array.AddRange(BitConverter.GetBytes(nAvgBytesPerSec));
        array.AddRange(BitConverter.GetBytes(nBlockAlign));
        array.AddRange(BitConverter.GetBytes(wBitsPerSample));
        array.AddRange(BitConverter.GetBytes(cbSize));
        array.AddRange(BitConverter.GetBytes(NibblesPerBlock));
        array.AddRange(BitConverter.GetBytes(dataSize));
        array.AddRange(BitConverter.GetBytes(Sound));
        array.AddRange(BitConverter.GetBytes(Flags.FlagValueInt));
        array.AddRange(BitConverter.GetBytes(UnknownIncrediblesPC));
        array.AddRange(new byte[8]);

        return array.ToArray();
    }

    public byte[] SoundHeader
    {
        get => Serialize();
        set => Read(EndianIO.CreateReader(value, Endianness.Little));
    }

    public override string ToString()
    {
        return HexUIntTypeConverter.StringFromAssetID(Sound);
    }
}

public class EntrySoundInfo_GCN_V1 : GenericAssetDataContainer
{
    public uint num_samples { get; set; }
    public uint num_adpcm_nibbles { get; set; }
    public uint sample_rate { get; set; }
    public bool Loop { get; set; }
    public ushort format { get; set; }
    public uint loop_start_offset { get; set; }
    public uint loop_end_offset { get; set; }
    public uint initial_offset_value { get; set; }
    public short[] coefs { get; set; } = new short[16];
    public ushort gain_factor { get; set; }
    public ushort pred_scale { get; set; }
    public ushort yn1 { get; set; }
    public ushort yn2 { get; set; }
    public ushort loop_pred_scale { get; set; }
    public ushort loop_yn1 { get; set; }
    public ushort loop_yn2 { get; set; }
    public byte[] pad { get; set; } = new byte[22];
    [ValidReferenceRequired]
    public AssetID Sound { get; set; }

    public EntrySoundInfo_GCN_V1()
    {
    }

    public EntrySoundInfo_GCN_V1(EndianReader reader)
    {
        Read(reader);
        Sound = reader.ReadUInt32();
    }

    private void Read(EndianReader reader)
    {
        num_samples = reader.ReadUInt32();
        num_adpcm_nibbles = reader.ReadUInt32();
        sample_rate = reader.ReadUInt32();
        Loop = Convert.ToBoolean(reader.ReadUInt16());
        format = reader.ReadUInt16();
        loop_start_offset = reader.ReadUInt32();
        loop_end_offset = reader.ReadUInt32();
        initial_offset_value = reader.ReadUInt32();
        coefs = new short[16];
        for (int i = 0; i < coefs.Length; i++)
            coefs[i] = reader.ReadInt16();
        gain_factor = reader.ReadUInt16();
        pred_scale = reader.ReadUInt16();
        yn1 = reader.ReadUInt16();
        yn2 = reader.ReadUInt16();
        loop_pred_scale = reader.ReadUInt16();
        loop_yn1 = reader.ReadUInt16();
        loop_yn2 = reader.ReadUInt16();
        pad = new byte[22];
        for (int i = 0; i < pad.Length; i++)
            pad[i] = reader.ReadByte();
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.Write(SoundHeader);
        writer.Write(Sound);
    }

    public byte[] SoundHeader
    {
        get
        {
            using var writer = EndianIO.CreateWriter(Endianness.Big);

            writer.Write(num_samples);
            writer.Write(num_adpcm_nibbles);
            writer.Write(sample_rate);
            writer.Write(Convert.ToUInt16(Loop));
            writer.Write(format);
            writer.Write(loop_start_offset);
            writer.Write(loop_end_offset);
            writer.Write(initial_offset_value);
            foreach (var coef in coefs)
                writer.Write(coef);
            writer.Write(gain_factor);
            writer.Write(pred_scale);
            writer.Write(yn1);
            writer.Write(yn2);
            writer.Write(loop_pred_scale);
            writer.Write(loop_yn1);
            writer.Write(loop_yn2);
            foreach (var b in pad)
                writer.Write(b);
            return writer.ToArray();
        }
        set => Read(EndianIO.CreateReader(value, Endianness.Big));
    }

    public override string ToString()
    {
        return HexUIntTypeConverter.StringFromAssetID(Sound);
    }
}

public class EntrySoundInfo_PS2 : GenericAssetDataContainer
{
    public byte[] magic = new byte[4] { (byte)'V', (byte)'A', (byte)'G', (byte)'p' };

    [ReadOnly(true)]
    public uint Version { get; set; }

    public AssetID SoundAssetID { get; set; }

    [ReadOnly(true)]
    public uint DataSize { get; set; }

    public uint SampleRate { get; set; }

    public uint StreamInterleaveSize { get; set; }

    public uint StreamInterleaveCount { get; set; }

    public uint reserved2 { get; set; }

    public string TrackName { get; set; } = "";

    public static int StructSize => Ps2AdpcmHelper.StructSize;

    public EntrySoundInfo_PS2() { }
    public EntrySoundInfo_PS2(EndianReader reader)
    {
        Read(reader);
    }

    public EntrySoundInfo_PS2 Clone()
    {
        return new EntrySoundInfo_PS2
        {
            magic = magic != null ? (byte[])magic.Clone() : null,
            Version = Version,
            SoundAssetID = SoundAssetID,
            DataSize = DataSize,
            SampleRate = SampleRate,
            StreamInterleaveSize = StreamInterleaveSize,
            StreamInterleaveCount = StreamInterleaveCount,
            reserved2 = reserved2,
            TrackName = TrackName
        };
    }

    private void Read(EndianReader reader)
    {
        magic = reader.ReadBytes(4);
        Version = reader.ReadUInt32();
        SoundAssetID = reader.ReadUInt32();
        DataSize = reader.ReadUInt32();
        SampleRate = reader.ReadUInt32();
        StreamInterleaveSize = reader.ReadUInt32();
        StreamInterleaveCount = reader.ReadUInt32();
        reserved2 = reader.ReadUInt32();
        TrackName = Encoding.Latin1.GetString(reader.ReadBytes(16)).TrimEnd('\0');
    }

    public EntrySoundInfo_PS2(byte[] data)
    {
        Read(data);
    }

    private void Read(byte[] data)
    {
        using var reader = EndianIO.CreateReader(data, Endianness.Little);
        Read(reader);
    }

    public byte[] Serialize()
    {
        using var writer = EndianIO.CreateWriter(Endianness.Little);
        Serialize(writer);
        return writer.ToArray();
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.Write(magic);
        writer.Write(Version);
        writer.Write(SoundAssetID);
        writer.Write(DataSize);
        writer.Write(SampleRate);
        writer.Write(StreamInterleaveSize);
        writer.Write(StreamInterleaveCount);
        writer.Write(reserved2);
        byte[] nameBytes = new byte[16];
        byte[] encoded = Encoding.Latin1.GetBytes(TrackName ?? "");
        Buffer.BlockCopy(encoded, 0, nameBytes, 0, Math.Min(encoded.Length, nameBytes.Length));
        writer.Write(nameBytes);
    }

    public byte[] SoundHeader
    {
        get => Serialize();
        set => Read(value);
    }

    public override string ToString()
    {
        return HexUIntTypeConverter.StringFromAssetID(SoundAssetID);
    }
}
