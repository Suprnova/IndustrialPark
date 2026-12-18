using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2BossUnderminerDrill : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:BossUnderminerDrill";
    protected override short constVersion => 1;

    public DynaEnemyIN2BossUnderminerDrill(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2BossUnderminerDrill, position) { }
    public DynaEnemyIN2BossUnderminerDrill(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyIN2BossUnderminerDrill, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

}
