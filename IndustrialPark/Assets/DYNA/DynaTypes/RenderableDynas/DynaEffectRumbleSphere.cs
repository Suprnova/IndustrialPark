using HipHopFile;
using SharpDX;
using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets;

public class DynaEffectRumbleSphere : RenderableDynaBase
{
    private const string dynaCategoryName = "effect:Rumble Spherical Emitter";
    public override string TypeString => dynaCategoryName;
    public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(Rumble);

    protected override short constVersion => 1;

    [Category(dynaCategoryName), ValidReferenceRequired]
    public AssetID Rumble { get; set; }
    [Category(dynaCategoryName)]
    public AssetSingle Radius { get; set; }
    [Category(dynaCategoryName)]
    public AssetByte OnlyRumbleOnY { get; set; }
    [Category(dynaCategoryName)]
    public AssetByte FallOff { get; set; }
    [Category(dynaCategoryName)]
    public AssetByte OnlyOnFloor { get; set; }

    public DynaEffectRumbleSphere(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.EffectRumbleSphericalEmitter, reader)
    {
        Rumble = reader.ReadUInt32();
        Radius = reader.ReadSingle();
        _position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        OnlyRumbleOnY = reader.ReadByte();
        FallOff = reader.ReadByte();
        OnlyOnFloor = reader.ReadByte();
    }

    protected override void SerializeDyna(EndianBinaryWriter writer)
    {
        writer.Write(Rumble);
        writer.Write(Radius);
        writer.Write(PositionX);
        writer.Write(PositionY);
        writer.Write(PositionZ);
        writer.Write(OnlyRumbleOnY);
        writer.Write(FallOff);
        writer.Write(OnlyOnFloor);
        writer.Write((byte)0);
    }
}