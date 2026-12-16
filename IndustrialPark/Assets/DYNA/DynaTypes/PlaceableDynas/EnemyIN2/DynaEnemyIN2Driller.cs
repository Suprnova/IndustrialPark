using HipHopFile;
using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Driller : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Driller";
    protected override short constVersion => 1;

    public DynaEnemyIN2Driller(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Driller, position) { }
    public DynaEnemyIN2Driller(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.EnemyIN2Driller, reader) { }

    protected override void SerializeDyna(EndianBinaryWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

    public static bool dontRender = false;
    public override bool DontRender => dontRender;
}
