using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Enforcer : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Enforcer";
    protected override short constVersion => 1;

    public DynaEnemyIN2Enforcer(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Enforcer, position) { }
    public DynaEnemyIN2Enforcer(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyIN2Enforcer, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

}
