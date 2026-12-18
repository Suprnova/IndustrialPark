using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets;

public class AssetGeneric : Asset
{
    private const string categoryName = "Generic Asset";

    private Endianness endianness;

    public override string AssetInfo => !assetType.IsKnownAssetType() ? assetType.GetCode().TrimEnd(' ') : base.AssetInfo;

    [Category(categoryName)]
    public byte[] Data { get; set; }

    public AssetGeneric(string assetName, AssetType assetType, byte[] data) : base(assetName, assetType)
    {
        Data = data;
    }

    public AssetGeneric(AssetRecord record) : base(record)
    {
        Data = record.Data;
        endianness = record.Platform.Endianness();
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.Write(Data);
    }

    [Category(categoryName)]
    public AssetID[] Data_AsHex
    {
        get
        {
            try
            {
                var values = new List<AssetID>();
                using var reader = EndianIO.CreateReader(Data, endianness);
                while (!reader.IsEndOfStream())
                    values.Add(reader.ReadUInt32());
                return values.ToArray();
            }
            catch { return []; }
        }
        set
        {
            using var writer = EndianIO.CreateWriter(endianness);
            foreach (var f in value)
                writer.Write(f);
            Data = writer.ToArray();
        }
    }

    [Category(categoryName)]
    public AssetSingle[] Data_AsFloat
    {
        get
        {
            try
            {
                var values = new List<AssetSingle>();
                using var reader = EndianIO.CreateReader(Data, endianness);
                while (!reader.IsEndOfStream())
                    values.Add(reader.ReadSingle());
                return values.ToArray();
            }
            catch { return []; }
        }
        set
        {
            using var writer = EndianIO.CreateWriter(endianness);
            foreach (var f in value)
                writer.Write(f);
            Data = writer.ToArray();
        }
    }
}