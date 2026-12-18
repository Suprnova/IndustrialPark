using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Scientist : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Scientist";
    protected override short constVersion => 1;

    public DynaEnemyIN2Scientist(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2Scientist, position) { }
    public DynaEnemyIN2Scientist(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyIN2Scientist, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

}
