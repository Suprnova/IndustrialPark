using System.Numerics;
using IndustrialPark.Other;

namespace IndustrialPark.Assets;

public class HI_Tags_BEEF04 : GenericAssetDataContainer
{
    public int RenderWareVersion;
    private Platform platform;

    private Vector3 BoundsUpper;
    private Vector3 BoundsLower;

    public AssetSingle Maximum_X
    {
        get => BoundsUpper.X;
        set { BoundsUpper.X = value; }
    }

    public AssetSingle Maximum_Y
    {
        get => BoundsUpper.Y;
        set { BoundsUpper.Y = value; }
    }

    public AssetSingle Maximum_Z
    {
        get => BoundsUpper.Z;
        set { BoundsUpper.Z = value; }
    }

    public AssetSingle Minimum_X
    {
        get => BoundsLower.X;
        set { BoundsLower.X = value; }
    }

    public AssetSingle Minimum_Y
    {
        get => BoundsLower.Y;
        set { BoundsLower.Y = value; }
    }

    public AssetSingle Minimum_Z
    {
        get => BoundsLower.Z;
        set { BoundsLower.Z = value; }
    }

    public HI_Tags_BEEF04(EndianReader reader, Endianness endianness)
    {
        using (var leReader = reader.WithEndianness(Endianness.Little))
        {
            leReader.BaseStream.Position += 8;
            RenderWareVersion = leReader.ReadInt32();
        }

        using var dataReader = reader.WithEndianness(platform == Platform.GameCube ? Endianness.Big : endianness);
        dataReader.ReadChars(4);

        BoundsUpper = new Vector3(dataReader.ReadSingle(), dataReader.ReadSingle(), dataReader.ReadSingle());
        BoundsLower = new Vector3(dataReader.ReadSingle(), dataReader.ReadSingle(), dataReader.ReadSingle());
    }

    public HI_Tags_BEEF04(Platform platform)
    {
        this.platform = platform;
        BoundsUpper = new Vector3(-431602080f);
        BoundsLower = new Vector3(-431602080f);
    }

    public override void Serialize(EndianWriter writer)
    {
        var filestart = writer.BaseStream.Position;
        writer.Write(new byte[12]);

        writer.WriteRawString("JSPX");
        writer.Write(BoundsUpper.X);
        writer.Write(BoundsUpper.Y);
        writer.Write(BoundsUpper.Z);
        writer.Write(BoundsLower.X);
        writer.Write(BoundsLower.Y);
        writer.Write(BoundsLower.Z);

        var fileEnd = writer.BaseStream.Position;

        writer.BaseStream.Position = filestart;
        using var leWriter = writer.WithEndianness(Endianness.Little);

        leWriter.Write((int)RenderWareFile.Section.HI_TAGS_BEEF04);
        leWriter.Write(0x1C);
        leWriter.Write(RenderWareVersion);

        writer.BaseStream.Position = fileEnd;
    }
}
