using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Driller : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Driller";
    protected override short constVersion => 1;

    public DynaEnemyIN2Driller(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Driller, position) { }
    public DynaEnemyIN2Driller(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyIN2Driller, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

}
