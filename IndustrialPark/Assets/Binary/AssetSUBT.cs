using HipHopFile;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace IndustrialPark.Assets;

public class SubtitleLine : GenericAssetDataContainer
{
    public AssetSingle StartTime { get; set; }
    public AssetSingle StopTime { get; set; }
    public string Text { get; set; } = "";

    public SubtitleLine() { }

    public SubtitleLine(EndianBinaryReader reader)
        : this(reader, reader.BaseStream.Position + 12, null) { }

    internal SubtitleLine(EndianBinaryReader reader, long stringTableStart, int? stringTableLength)
    {
        StartTime = reader.ReadSingle();
        StopTime = reader.ReadSingle();
        uint offset = reader.ReadUInt32();

        reader.BaseStream.Position = stringTableStart + offset;

        var bytes = new List<byte>();
        long remaining = stringTableLength.HasValue ? stringTableLength.Value - (long)offset : long.MaxValue;
        while (remaining-- > 0)
        {
            byte value = reader.ReadByte();
            if (value == 0)
            {
                Text = Encoding.Latin1.GetString(CollectionsMarshal.AsSpan(bytes));
                return;
            }
            bytes.Add(value);
        }
        throw new InvalidDataException("Subtitle string is not null-terminated.");
    }

    public override void Serialize(EndianBinaryWriter writer)
    {
        WriteRecord(writer, 0);
        WriteText(writer);
    }

    internal void WriteRecord(EndianBinaryWriter writer, uint offset)
    {
        writer.Write(StartTime);
        writer.Write(StopTime);
        writer.Write(offset);
    }

    internal void WriteText(EndianBinaryWriter writer)
    {
        writer.Write(Encoding.Latin1.GetBytes(Text ?? ""));
        writer.Write((byte)0);
    }

    public override string ToString() => Text;
}

public class AssetSUBT : BaseAsset
{
    public override string AssetInfo => ItemsString(Lines.Length, "line");

    [Category("Subtitles"), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public SubtitleLine[] Lines { get; set; }

    public AssetSUBT(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
    {
        int count = reader.ReadUInt16();
        int byteCount = reader.ReadUInt16();

        int descriptorBytes = count * 12;
        if (byteCount < descriptorBytes)
            throw new InvalidDataException($"Subtitle byte count ({byteCount}) is smaller than descriptor table size ({descriptorBytes}).");

        int stringTableLength = byteCount - descriptorBytes;
        long headerTableStart = reader.BaseStream.Position;
        long stringTableStart = headerTableStart + descriptorBytes;

        Lines = new SubtitleLine[count];
        for (int i = 0; i < Lines.Length; i++)
        {
            reader.BaseStream.Position = headerTableStart + i * 12L;
            Lines[i] = new SubtitleLine(reader, stringTableStart, stringTableLength);
        }
    }

    public override void Serialize(EndianBinaryWriter writer)
    {
        var lines = Lines ?? [];
        var encodedTexts = new byte[lines.Length][];
        int stringPoolBytes = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            encodedTexts[i] = Encoding.Latin1.GetBytes(lines[i].Text ?? "");
            stringPoolBytes += encodedTexts[i].Length + 1;
        }

        int padBytes = (4 - (stringPoolBytes % 4)) % 4;
        ushort byteCount = (ushort)(lines.Length * 12 + stringPoolBytes + padBytes);

        base.Serialize(writer);

        writer.Write((ushort)lines.Length);
        writer.Write(byteCount);

        uint offset = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i].WriteRecord(writer, offset);
            offset += (uint)encodedTexts[i].Length + 1;
        }
        for (int i = 0; i < lines.Length; i++)
        {
            writer.Write(encodedTexts[i]);
            writer.Write((byte)0);
        }
        for (int i = 0; i < padBytes; i++)
            writer.Write((byte)0);

        SerializeLinks(writer);
    }
}
