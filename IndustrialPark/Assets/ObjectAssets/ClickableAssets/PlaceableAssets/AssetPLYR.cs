using HipHopFile;
using SharpDX;
using System.ComponentModel;

namespace IndustrialPark.Assets;

public class AssetPLYR : EntityAsset
{
    [Category("Player References")]
    public AssetID LightKit { get; set; }

    public AssetPLYR(string assetName, Vector3 position, GameVersion game) : base(assetName, AssetType.Player, BaseAssetType.Player, position)
    {
        BaseFlags = 0x0D;
        SolidityFlags.FlagValueByte = 0;

        ColorAlpha = 0;
        ColorAlphaSpeed = 0;
        if (game == GameVersion.BFBB)
            Model = 0x003FE4D5;
        else if (game == GameVersion.N100F)
            Model = 0x96E7F1D5;
    }

    public AssetPLYR(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
    {
        if (game != GameVersion.N100F)
        {
            reader.BaseStream.Position = reader.BaseStream.Length - 4;
            LightKit = reader.ReadUInt32();
        }
    }

    public override void Serialize(EndianBinaryWriter writer)
    {
        base.Serialize(writer);
        SerializeLinks(writer);
        if (game != GameVersion.N100F)
            writer.Write(LightKit);
    }

    public static bool dontRender = false;

    public override bool DontRender => dontRender;

    public override void SetDynamicProperties(DynamicTypeDescriptor dt)
    {
        if (game == GameVersion.N100F)
            dt.RemoveProperty("LightKit");

        base.SetDynamicProperties(dt);
    }
}