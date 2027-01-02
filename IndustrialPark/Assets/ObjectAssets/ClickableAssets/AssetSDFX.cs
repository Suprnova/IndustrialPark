using IndustrialPark.ArchiveEditors;
using SharpDX;
using System;
using System.ComponentModel;

namespace IndustrialPark.Assets;

public class AssetSDFX : BaseAsset, IPositionableAsset, IAssetCopyPasteTransformation
{
    private const string categoryName = "SDFX";
    public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(SoundGroup);

    private uint _soundGroup;
    [Category(categoryName), ValidReferenceRequired]
    public AssetID SoundGroup
    {
        get => _soundGroup;
        set => _soundGroup = value;
    }

    [Category(categoryName)]
    public AssetID Emitter { get; set; }
    private Vector3 _position;
    [Category(categoryName)]
    public AssetSingle PositionX
    {
        get => _position.X;
        set => _position.X = value;
    }
    [Category(categoryName)]
    public AssetSingle PositionY
    {
        get => _position.Y;
        set => _position.Y = value;
    }
    [Category(categoryName)]
    public AssetSingle PositionZ
    {
        get => _position.Z;
        set => _position.Z = value;
    }

    [Category(categoryName)]
    public FlagBitmask SDFXFlags { get; set; } = IntFlagsDescriptor(
        null,
        null,
        "Play from Entity");

    public Func<uint, (float InnerRadius, float OuterRadius)?> GetSGRP;

    public AssetSDFX(string assetName, Vector3 position) : base(assetName, AssetType.SoundEffect, BaseAssetType.SDFX)
    {
        _position = position;
    }

    public AssetSDFX(AssetRecord record, EndianReader reader) : base(record, reader)
    {
        _soundGroup = reader.ReadUInt32();
        Emitter = reader.ReadUInt32();
        _position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        SDFXFlags.FlagValueInt = reader.ReadUInt32();
    }

    public override void Serialize(EndianWriter writer)
    {
        base.Serialize(writer);
        writer.Write(_soundGroup);
        writer.Write(Emitter);
        writer.Write(_position.X);
        writer.Write(_position.Y);
        writer.Write(_position.Z);
        writer.Write(SDFXFlags.FlagValueInt);
        SerializeLinks(writer);
    }

    public AssetTransformation GetTransformation() => new AssetTransformation()
    {
        _positionX = _position.X,
        _positionY = _position.Y,
        _positionZ = _position.Z,
    };

    public void SetTransformation(AssetTransformation transformation)
    {
        _position.X = transformation._positionX;
        _position.Y = transformation._positionY;
        _position.Z = transformation._positionZ;
    }
}