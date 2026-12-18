
namespace IndustrialPark.Assets;

public class DynaEnemyRATSRightArm : DynaEnemyRATS
{
    public override string TypeString => "Enemy:RATS:RightArm";
    protected override short constVersion => 1;

    public DynaEnemyRATSRightArm(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyRATSRightArm, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyRATS(writer);
    }

}