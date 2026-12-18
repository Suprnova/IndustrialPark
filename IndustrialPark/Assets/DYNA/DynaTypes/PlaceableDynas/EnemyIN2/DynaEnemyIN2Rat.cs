using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2Rat : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:Rat";
    protected override short constVersion => 1;

    public DynaEnemyIN2Rat(string assetName, Vector3 position) : base(assetName, DynamicKind.Unknown3, position) { }
    public DynaEnemyIN2Rat(AssetRecord record, EndianReader reader) : base(record, DynamicKind.Unknown3, reader) { }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

}
