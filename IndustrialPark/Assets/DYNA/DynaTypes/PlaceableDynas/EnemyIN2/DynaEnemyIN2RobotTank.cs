using SharpDX;
using System.ComponentModel;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2RobotTank : DynaEnemyIN2
{
    private const string dynaCategoryName = "Enemy:IN2:RobotTank";
    public override string TypeString => dynaCategoryName;
    protected override short constVersion => 1;

    [Category(dynaCategoryName)]
    public uint Unknown78 { get; set; }

    public DynaEnemyIN2RobotTank(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2RobotTank, position) { }
    public DynaEnemyIN2RobotTank(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyIN2RobotTank, reader)
    {
        Unknown78 = reader.ReadUInt32();
    }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
        writer.Write(Unknown78);
    }

}
