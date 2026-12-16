using HipHopFile;
using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Chicken : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Chicken";
    protected override short constVersion => 1;

    public DynaEnemyIN2Chicken(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Chicken, position) { }
    public DynaEnemyIN2Chicken(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.EnemyIN2Chicken, reader) { }
    protected override void SerializeDyna(EndianBinaryWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

    public static bool dontRender = false;
    public override bool DontRender => dontRender;
}
