using HipHopFile;
using SharpDX;
using System.ComponentModel;

namespace IndustrialPark.Assets;

public class AssetUI : EntityAsset
{
    private const string categoryName = "User Interface";

    public override string AssetInfo
    {
        get
        {
            if (!(this is AssetUIFT) && Texture == 0)
                return base.AssetInfo;
            return HexUIntTypeConverter.StringFromAssetID(Texture);
        }
    }

    [Category(categoryNameReferences)]
    public AssetID Sound
    {
        get => Animation;
        set => Animation = value;
    }

    [Category(categoryName)]
    public FlagBitmask UIFlags { get; set; } = IntFlagsDescriptor(
        "Focus sets Select",
        null,
        "Screen Space",
        null,
        "Visible Allowed",
        "Invisible Allowed");

    private short _width;
    [Category(categoryName)]
    public short Width
    {
        get => _width;
        set => _width = value;
    }

    private short _height;
    [Category(categoryName)]
    public short Height
    {
        get => _height;
        set => _height = value;
    }

    [Category(categoryName)]
    public AssetID Texture { get; set; }
    [Category(categoryName)]
    public AssetSingle TextCoordTopLeftX { get; set; }
    [Category(categoryName)]
    public AssetSingle TextCoordTopLeftY { get; set; }
    [Category(categoryName)]
    public AssetSingle TextCoordTopRightX { get; set; }
    [Category(categoryName)]
    public AssetSingle TextCoordTopRightY { get; set; }
    [Category(categoryName)]
    public AssetSingle TextCoordBottomRightX { get; set; }
    [Category(categoryName)]
    public AssetSingle TextCoordBottomRightY { get; set; }
    [Category(categoryName)]
    public AssetSingle TextCoordBottomLeftX { get; set; }
    [Category(categoryName)]
    public AssetSingle TextCoordBottomLeftY { get; set; }

    public AssetUI(string assetName, Vector3 position) : this(assetName, AssetType.UI, BaseAssetType.UI, position)
    {
    }

    public AssetUI(string assetName, AssetType assetType, BaseAssetType baseAssetType, Vector3 position) :
        base(assetName, assetType, baseAssetType, position)
    {
        UIFlags.FlagValueInt = 0x34;
        TextCoordTopRightX = 1f;
        TextCoordBottomRightX = 1f;
        TextCoordBottomRightY = 1f;
        TextCoordBottomLeftY = 1f;
    }

    public AssetUI(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
    {
        UIFlags.FlagValueInt = reader.ReadUInt32();
        _width = reader.ReadInt16();
        Height = reader.ReadInt16();

        Texture = reader.ReadUInt32();
        TextCoordTopLeftX = reader.ReadSingle();
        TextCoordTopLeftY = reader.ReadSingle();
        TextCoordTopRightX = reader.ReadSingle();
        TextCoordTopRightY = reader.ReadSingle();
        TextCoordBottomRightX = reader.ReadSingle();
        TextCoordBottomRightY = reader.ReadSingle();
        TextCoordBottomLeftX = reader.ReadSingle();
        TextCoordBottomLeftY = reader.ReadSingle();
    }

    public override void Serialize(EndianBinaryWriter writer)
    {
        SerializeUI(writer);
        SerializeLinks(writer);
    }

    protected void SerializeUI(EndianBinaryWriter writer)
    {
        base.Serialize(writer);
        writer.Write(UIFlags.FlagValueInt);
        writer.Write(Width);
        writer.Write(Height);
        writer.Write(Texture);
        writer.Write(TextCoordTopLeftX);
        writer.Write(TextCoordTopLeftY);
        writer.Write(TextCoordTopRightX);
        writer.Write(TextCoordTopRightY);
        writer.Write(TextCoordBottomRightX);
        writer.Write(TextCoordBottomRightY);
        writer.Write(TextCoordBottomLeftX);
        writer.Write(TextCoordBottomLeftY);
    }

    public static bool dontRender = false;

    public override bool DontRender => dontRender;
}