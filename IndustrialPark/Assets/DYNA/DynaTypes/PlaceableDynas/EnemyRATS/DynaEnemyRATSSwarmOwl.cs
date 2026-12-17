using HipHopFile;
using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyRATSSwarmOwl : DynaEnemyRATSSwarm
{
    public override string TypeString => "Enemy:RATS:Swarm:Owl";
    protected override short constVersion => 1;

    public DynaEnemyRATSSwarmOwl(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyRATSSwarmOwl, position) { }
    public DynaEnemyRATSSwarmOwl(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.EnemyRATSSwarmOwl, reader) { }

}