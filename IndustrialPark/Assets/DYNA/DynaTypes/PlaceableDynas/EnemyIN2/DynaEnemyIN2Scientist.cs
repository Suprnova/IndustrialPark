using HipHopFile;
using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Scientist : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Scientist";
    protected override short constVersion => 1;

    public DynaEnemyIN2Scientist(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Scientist, position) { }
    public DynaEnemyIN2Scientist(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.EnemyIN2Scientist, reader) { }

    protected override void SerializeDyna(EndianBinaryWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

    public static bool dontRender = false;
    public override bool DontRender => dontRender;
}
