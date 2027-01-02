using EvilHop.Assets;
using IndustrialPark.Archives;
using System.Collections.Generic;
using System.ComponentModel;
using IndustrialPark.Other;

namespace IndustrialPark.Assets;

public class AssetGeneric : Asset, IPayloadBackedAsset
{
    private const string categoryName = "Generic Asset";

    private readonly EvilHopPayloadAsset payload;
    private byte[] rawData;
    private Endianness endianness;

    internal PayloadAsset Payload => payload;

    PayloadAsset IPayloadBackedAsset.BackingPayloadAsset => payload;

    public override string AssetInfo => !assetType.IsKnownAssetType() ? assetType.GetCode().TrimEnd(' ') : base.AssetInfo;

    [Category(categoryName)]
    public byte[] Data
    {
        get => payload != null
            ? (payload.IsNull ? null : payload.GetBytes())
            : rawData;
        set
        {
            if (payload != null)
                payload.SetBytes(value);
            else
                rawData = value;
        }
    }

    public AssetGeneric(string assetName, AssetType assetType, byte[] data) : base(assetName, assetType)
    {
        if (ShouldUsePayloadBacking(AssetKind))
            payload = new EvilHopPayloadAsset(assetType, data);
        else
            rawData = data;
    }

    public AssetGeneric(AssetRecord record) : base(record)
    {
        if (ShouldUsePayloadBacking(AssetKind))
            payload = new EvilHopPayloadAsset(record.AssetType, record.Data);
        else
            rawData = record.Data;
        endianness = record.Platform.Endianness();
    }

    public override void Serialize(EndianWriter writer)
    {
        if (payload != null)
            payload.SaveTo(writer.BaseStream);
        else
            writer.Write(rawData ?? []);
    }

    private static bool ShouldUsePayloadBacking(AssetKind kind) =>
        !kind.IsDynamic &&
        !kind.IsJspInfo &&
        kind.AssetType.IsKnownAssetType() &&
        AssetSupport.Of(kind.AssetType, GameVersion.BFBB) == SupportState.Payload;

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