using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets;

public class DynaGeneric : AssetDYNA
{
    private const string dynaCategoryName = "Generic Dynamic";

    private Endianness endianness;

    public override string AssetInfo => !Type.IsKnownDynamicKind() ? $"0x{(uint)Type:X8}" : base.AssetInfo;
    public override string TypeString => !Type.IsKnownDynamicKind() ? Archives.AssetTypeContainer.AssetTypeToString(AssetKind) : base.TypeString;

    public DynaGeneric(AssetRecord record, DynamicKind type, EndianReader reader) : base(record, type, reader)
    {
        int len = record.Data.Length > 0 ? record.Data.Length : (int)reader.BaseStream.Length;
        Data = reader.ReadBytes(len - 16 - _links.Length * Link.sizeOfStruct);
        this.endianness = reader.Endianness.ToIndustrialParkEndianness();
    }

    [Category(dynaCategoryName)]
    public byte[] Data { get; set; }

    [Category(dynaCategoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public AssetID[] Data_AsHex
    {
        get
        {
            var values = new List<AssetID>();
            using var reader = EndianIO.CreateReader(Data, endianness);
            while (!reader.IsEndOfStream())
                values.Add(reader.ReadUInt32());
            return values.ToArray();
        }
        set
        {
            using var writer = EndianIO.CreateWriter(endianness);
            foreach (var f in value)
                writer.Write(f);
            Data = writer.ToArray();
        }
    }

    [Category(dynaCategoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public AssetSingle[] Data_AsFloat
    {
        get
        {
            var values = new List<AssetSingle>();
            using var reader = EndianIO.CreateReader(Data, endianness);
            while (!reader.IsEndOfStream())
                values.Add(reader.ReadSingle());
            return values.ToArray();
        }
        set
        {
            using var writer = EndianIO.CreateWriter(endianness);
            foreach (var f in value)
                writer.Write(f);
            Data = writer.ToArray();
        }
    }

    protected override void SerializeDyna(EndianWriter writer)
    {
        writer.Write(Data);
    }
}