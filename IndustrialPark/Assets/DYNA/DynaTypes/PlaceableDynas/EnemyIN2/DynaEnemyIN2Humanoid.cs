using HipHopFile;
using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Humanoid : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Humanoid";
    protected override short constVersion => 1;

    public DynaEnemyIN2Humanoid(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Humanoid, position) { }
    public DynaEnemyIN2Humanoid(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.EnemyIN2Humanoid, reader) { }

    protected override void SerializeDyna(EndianBinaryWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

    public static bool dontRender = false;
    public override bool DontRender => dontRender;
}
