using HipHopFile;
using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Rat : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Rat";
    protected override short constVersion => 1;

    public DynaEnemyIN2Rat(string assetName, Vector3 position) : base(assetName, DynamicKind.Unknown3, position) { }
    public DynaEnemyIN2Rat(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.Unknown3, reader) { }

    protected override void SerializeDyna(EndianBinaryWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

    public static bool dontRender = false;
    public override bool DontRender => dontRender;
}
