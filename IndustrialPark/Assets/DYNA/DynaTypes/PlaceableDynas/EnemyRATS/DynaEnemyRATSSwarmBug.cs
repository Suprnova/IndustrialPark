using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyRATSSwarmBug : DynaEnemyRATSSwarm
{
    public override string TypeString => "Enemy:RATS:Swarm:Bug";
    protected override short constVersion => 1;

    public DynaEnemyRATSSwarmBug(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyRATSSwarmBug, position) { }
    public DynaEnemyRATSSwarmBug(AssetRecord record, EndianReader reader) : base(record, DynamicKind.EnemyRATSSwarmBug, reader) { }

}