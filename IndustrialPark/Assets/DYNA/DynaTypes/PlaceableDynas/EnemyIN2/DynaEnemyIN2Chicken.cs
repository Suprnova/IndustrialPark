using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Chicken : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Chicken";
    protected override short constVersion => 1;

    public DynaEnemyIN2Chicken(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Chicken, position) { }
    public DynaEnemyIN2Chicken(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyIN2Chicken, reader) { }
    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

}
