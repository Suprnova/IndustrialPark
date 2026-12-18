
namespace IndustrialPark.Assets;

public class DynaEnemyRATSLeftArm : DynaEnemyRATS
{
    public override string TypeString => "Enemy:RATS:LeftArm";
    protected override short constVersion => 1;

    public DynaEnemyRATSLeftArm(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyRATSLeftArm, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyRATS(writer);
    }

}