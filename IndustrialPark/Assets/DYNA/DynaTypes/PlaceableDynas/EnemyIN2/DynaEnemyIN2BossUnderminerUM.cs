using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2BossUnderminerUM : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:BossUnderminerUM";
    protected override short constVersion => 1;

    public DynaEnemyIN2BossUnderminerUM(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2BossUnderminerUM, position) { }
    public DynaEnemyIN2BossUnderminerUM(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyIN2BossUnderminerUM, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

}
