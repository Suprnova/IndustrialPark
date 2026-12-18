using SharpDX;
using System.ComponentModel;

namespace IndustrialPark.Assets;

public class DynaEnemyRATSWaiter : DynaEnemyRATS
{
    private const string dynaCategoryName = "Enemy:RATS:Waiter";
    public override string TypeString => dynaCategoryName;
    protected override short constVersion => 2;

    [Category(dynaCategoryName)]
    public AssetID FirstMovePoint { get; set; }

    public DynaEnemyRATSWaiter(string assetName, Vector3 position, uint mvptAssetID) : base(assetName, DynamicKind.EnemyRATSWaiter, position)
    {
        FirstMovePoint = mvptAssetID;
    }

    public DynaEnemyRATSWaiter(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyRATSWaiter, reader)
    {
        FirstMovePoint = reader.ReadUInt32();
    }

    protected override void SerializeDyna(EndianWriter writer)
    {
        SerializeDynaEnemyRATS(writer);
        writer.Write(FirstMovePoint);
    }


}