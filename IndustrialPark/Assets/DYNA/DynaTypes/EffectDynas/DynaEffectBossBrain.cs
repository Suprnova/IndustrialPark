using System.Collections.Generic;
using System.ComponentModel;
using SharpDX;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets;

public class DynaEffectBossBrain : RenderableDynaBase
{
    private const string dynaCategoryName = "effect:Boss Brain";
    public override string TypeString => dynaCategoryName;
    public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(Attach);
    protected override short constVersion => 1;

    [Category(dynaCategoryName)]
    public FlagBitmask Flags { get; set; } = IntFlagsDescriptor("Start on");
    [Category(dynaCategoryName)]
    public AssetID Attach { get; set; }
    [Category(dynaCategoryName)]
    public int AttachBone { get; set; }
    [Category(dynaCategoryName)]
    public int NumCards { get; set; }
    [Category(dynaCategoryName)]
    public AssetSingle CardTime { get; set; }
    [Category(dynaCategoryName)]
    public AssetSingle Scale { get; set; }
    [Category(dynaCategoryName)]
    public AssetID Raster { get; set; }
    [Category(dynaCategoryName)]
    public AssetID Dome { get; set; }

    public DynaEffectBossBrain(AssetRecord record, EndianReader reader)
        : base(record, DynamicKind.Unknown5, reader)
    {
        Flags.FlagValueInt = reader.ReadUInt32();
        PositionX = reader.ReadSingle();
        PositionY = reader.ReadSingle();
        PositionZ = reader.ReadSingle();
        Attach = reader.ReadUInt32();
        AttachBone = reader.ReadInt32();
        NumCards = reader.ReadInt32();
        CardTime = reader.ReadSingle();
        Scale = reader.ReadSingle();
        Raster = reader.ReadUInt32();
        Dome = reader.ReadUInt32();
    }

    protected override void SerializeDyna(EndianWriter writer)
    {
        writer.Write(Flags.FlagValueInt);
        writer.Write(PositionX);
        writer.Write(PositionY);
        writer.Write(PositionZ);
        writer.Write(Attach);
        writer.Write(AttachBone);
        writer.Write(NumCards);
        writer.Write(CardTime);
        writer.Write(Scale);
        writer.Write(Raster);
        writer.Write(Dome);
    }





}
