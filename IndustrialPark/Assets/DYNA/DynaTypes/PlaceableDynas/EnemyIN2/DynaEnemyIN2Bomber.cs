using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Bomber : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Bomber";
    protected override short constVersion => 1;

    public DynaEnemyIN2Bomber(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Bomber, position) { }
    public DynaEnemyIN2Bomber(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyIN2Bomber, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

}
