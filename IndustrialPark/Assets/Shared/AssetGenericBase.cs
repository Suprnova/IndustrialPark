using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;

namespace IndustrialPark.Assets;

public class AssetGenericBase : BaseAsset
{
    private const string categoryName = "Generic Base Asset";

    private Endianness endianness;

    [Category(categoryName)]
    public byte[] Data { get; set; }

    public AssetGenericBase(AssetRecord record, EndianReader reader) : base(record, reader)
    {
        int len = record.Data.Length > 0 ? record.Data.Length : (int)reader.BaseStream.Length;
        Data = reader.ReadBytes(len - 8 - _links.Length * Link.sizeOfStruct);
        this.endianness = reader.Endianness.ToIndustrialParkEndianness();
    }

    public override void Serialize(EndianWriter writer)
    {
        base.Serialize(writer);
        writer.Write(Data);
        SerializeLinks(writer);
    }

    [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public AssetID[] Data_AsHex
    {
        get
        {
            var values = new List<AssetID>();
            var reader = EndianIO.CreateReader(Data, endianness);
            while (!reader.IsEndOfStream())
                values.Add(reader.ReadUInt32());
            return values.ToArray();
        }
        set
        {
            using (var writer = EndianIO.CreateWriter(endianness))
            {
                foreach (var f in value)
                    writer.Write(f);
                Data = writer.ToArray();
            }
        }
    }

    [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public AssetSingle[] Data_AsFloat
    {
        get
        {
            var values = new List<AssetSingle>();
            var reader = EndianIO.CreateReader(Data, endianness);
            while (!reader.IsEndOfStream())
                values.Add(reader.ReadSingle());
            return values.ToArray();
        }
        set
        {
            using (var writer = EndianIO.CreateWriter(endianness))
            {
                foreach (var f in value)
                    writer.Write(f);
                Data = writer.ToArray();
            }
        }
    }
}