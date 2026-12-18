using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Humanoid : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Humanoid";
    protected override short constVersion => 1;

    public DynaEnemyIN2Humanoid(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Humanoid, position) { }
    public DynaEnemyIN2Humanoid(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyIN2Humanoid, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

}
